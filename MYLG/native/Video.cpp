#include "Video.h"
#include <windows.h>
#include <dshow.h>
#include <qedit.h>
#include <mfapi.h>
#include <mfidl.h>
#include <mfreadwrite.h>
#include <wincodec.h>
#include <wincrypt.h>
#include <wrl/client.h>
#include <algorithm>
#include <atomic>
#include <chrono>
#include <cmath>
#include <condition_variable>
#include <cstdio>
#include <cstring>
#include <deque>
#include <fstream>
#include <mutex>
#include <stdexcept>
#include <thread>

namespace mylg {
namespace {
using Microsoft::WRL::ComPtr;
using namespace std::chrono_literals;

void check(HRESULT hr, const char* what) {
    if (FAILED(hr)) {
        char hex[24];
        std::snprintf(hex, sizeof hex, " (0x%08lX)", static_cast<unsigned long>(hr));
        throw std::runtime_error(std::string(what) + hex);
    }
}

void validateSize(unsigned w, unsigned h) {
    if (w < 1 || h < 1 || w > 16384 || h > 16384 || uint64_t(w) * h > 4096ull * 8192)
        throw std::runtime_error("Invalid frame size");
}

// For oversized inputs reproduce the half-pixel coordinates and fixed-point
// bilinear weights of the old cv2.resize(..., INTER_LINEAR) path.
struct Tap {
    int a, b, wa, wb;
    Tap(int out, int src, int dst, bool horizontal) {
        float pos = static_cast<float>((out + .5) * (double(src) / dst) - .5);
        int ix = static_cast<int>(std::floor(pos));
        float frac = pos - ix;
        a = std::clamp(ix, 0, src-1);
        b = std::clamp(ix+1, 0, src-1);
        if (horizontal && a == b) frac = 0;
        wa = static_cast<int>(std::nearbyint((1.f - frac) * 2048.f));
        wb = static_cast<int>(std::nearbyint(frac * 2048.f));
    }
};

template<int Channels>
void swapChannels(BYTE* __restrict dst, const BYTE* __restrict src, int width) {
    for (int i = 0; i < width; ++i, src += Channels, dst += 3) {
        dst[0] = src[2]; dst[1] = src[1]; dst[2] = src[0];
    }
}

// Input is a pointer to row zero, with signed pitch including any row padding.
void convert(Frame& out, const BYTE* top, int pitch, int w, int h, int channels) {
    if (!top || std::abs(int64_t(pitch)) < w * channels) throw std::runtime_error("Invalid row stride");
    out.width = std::min(640, w);
    out.height = std::max(1, int(std::nearbyint(double(out.width) * h / w)));
    out.rgb.resize(size_t(out.width) * out.height * 3);
    if (w == out.width) {
        for (int i = 0; i < h; ++i) {
            auto* dst = out.rgb.data() + i * w * 3;
            const auto* src = top + ptrdiff_t(i) * pitch;
            if (channels == 3) swapChannels<3>(dst, src, w);
            else swapChannels<4>(dst, src, w);
        }
        return;
    }
    std::vector<Tap> columns;
    columns.reserve(out.width);
    for (int i = 0; i < out.width; ++i) columns.emplace_back(i, w, out.width, true);
    BYTE* dst = out.rgb.data();
    for (int i = 0; i < out.height; ++i) {
        Tap row(i, h, out.height, false);
        const auto* r0 = top + ptrdiff_t(row.a) * pitch;
        const auto* r1 = top + ptrdiff_t(row.b) * pitch;
        for (auto col : columns) {
            for (int c = 2; c >= 0; --c) {
                int a = col.a * channels + c, b = col.b * channels + c;
                int upper = (r0[a] * col.wa + r0[b] * col.wb) >> 4;
                int lower = (r1[a] * col.wa + r1[b] * col.wb) >> 4;
                *dst++ = BYTE((((upper * row.wa) >> 16) + ((lower * row.wb) >> 16) + 2) >> 2);
            }
        }
    }
}

// Select the same moniker slot used by Launcher/CameraDevice.cs and CAP_DSHOW.
// Do not open any candidate camera while enumerating or retry another device.
ComPtr<IBaseFilter> cameraAt(int index) {
    ComPtr<ICreateDevEnum> factory;
    ComPtr<IEnumMoniker> list;
    check(CoCreateInstance(CLSID_SystemDeviceEnum, nullptr, CLSCTX_INPROC_SERVER,
                           IID_PPV_ARGS(&factory)), "DirectShow enumerator");
    if (index >= 0 && factory->CreateClassEnumerator(CLSID_VideoInputDeviceCategory, &list, 0) == S_OK) {
        ComPtr<IMoniker> moniker;
        while (list->Next(1, &moniker, nullptr) == S_OK) {
            if (index-- != 0) continue;
            ComPtr<IBaseFilter> source;
            check(moniker->BindToObject(nullptr, nullptr, IID_PPV_ARGS(&source)), "Open camera");
            return source;
        }
    }
    throw std::runtime_error("Selected camera is unavailable");
}

struct MediaType : AM_MEDIA_TYPE {
    MediaType() : AM_MEDIA_TYPE{} {}
    ~MediaType() {
        CoTaskMemFree(pbFormat);
        if (pUnk) pUnk->Release();
    }
    const VIDEOINFOHEADER& info() const {
        if (formattype != FORMAT_VideoInfo || !pbFormat || cbFormat < sizeof(VIDEOINFOHEADER))
            throw std::runtime_error("Unsupported camera format");
        return *reinterpret_cast<const VIDEOINFOHEADER*>(pbFormat);
    }
};

struct Capability {
    AM_MEDIA_TYPE* type = nullptr;
    ~Capability() {
        if (type) {
            CoTaskMemFree(type->pbFormat);
            if (type->pUnk) type->pUnk->Release();
            CoTaskMemFree(type);
        }
    }
};

// Keep the requested resolution first, then prefer formats that support the
// target frame interval. A slow fixed-rate source is still usable at its rate.
void configureCamera(ICaptureGraphBuilder2* builder, IBaseFilter* source, int hz) {
    ComPtr<IAMStreamConfig> config;
    check(builder->FindInterface(&PIN_CATEGORY_CAPTURE, &MEDIATYPE_Video, source,
                                 IID_IAMStreamConfig, reinterpret_cast<void**>(config.GetAddressOf())),
          "Camera format controls");
    int count = 0, size = 0;
    check(config->GetNumberOfCapabilities(&count, &size), "Camera capabilities");
    if (size != sizeof(VIDEO_STREAM_CONFIG_CAPS) || count <= 0 || count > 65536 || hz <= 0)
        throw std::runtime_error("Unsupported camera capabilities");
    struct Choice {
        int index;
        int distance;
        REFERENCE_TIME interval, error;
        bool compressed;
    };
    std::vector<Choice> choices;
    REFERENCE_TIME target = 10000000 / hz;
    VIDEO_STREAM_CONFIG_CAPS caps{};
    for (int i = 0; i < count; ++i) {
        Capability fmt;
        if (config->GetStreamCaps(i, &fmt.type, reinterpret_cast<BYTE*>(&caps)) != S_OK ||
            !fmt.type || fmt.type->formattype != FORMAT_VideoInfo || !fmt.type->pbFormat ||
            fmt.type->cbFormat < sizeof(VIDEOINFOHEADER)) continue;
        const auto& bmp = reinterpret_cast<VIDEOINFOHEADER*>(fmt.type->pbFormat)->bmiHeader;
        if (bmp.biWidth < 1 || bmp.biWidth > 16384 || bmp.biHeight < 1 || bmp.biHeight > 16384) continue;
        auto interval = target;
        if (caps.MinFrameInterval > 0 && caps.MaxFrameInterval >= caps.MinFrameInterval)
            interval = std::clamp(target, caps.MinFrameInterval, caps.MaxFrameInterval);
        choices.push_back({i, int(std::abs(bmp.biWidth - 640) + std::abs(bmp.biHeight - 480)),
                           interval, std::abs(interval-target), fmt.type->subtype == MEDIASUBTYPE_MJPG});
    }
    std::stable_sort(choices.begin(), choices.end(), [](auto a, auto b) {
        if (a.distance != b.distance) return a.distance < b.distance;
        if (a.error != b.error) return a.error < b.error;
        return a.compressed < b.compressed;
    });
    for (auto option : choices) {
        Capability fmt;
        if (config->GetStreamCaps(option.index, &fmt.type, reinterpret_cast<BYTE*>(&caps)) != S_OK ||
            !fmt.type || fmt.type->formattype != FORMAT_VideoInfo || !fmt.type->pbFormat ||
            fmt.type->cbFormat < sizeof(VIDEOINFOHEADER)) continue;
        auto& interval = reinterpret_cast<VIDEOINFOHEADER*>(fmt.type->pbFormat)->AvgTimePerFrame;
        auto original = interval;
        interval = option.interval;
        if (config->SetFormat(fmt.type) == S_OK) return;
        interval = original;
        if (config->SetFormat(fmt.type) == S_OK) return;
    }
    throw std::runtime_error("No usable camera format");
}

// Only one pending sample. The streaming thread never waits for inference,
// UDP, JPEG encoding or a slow window. A new sample supersedes a stale one.
class LatestSample final : public ISampleGrabberCB {
    std::atomic<ULONG> refs{1};
    std::condition_variable arrival;
    std::mutex mutex;
    std::vector<BYTE> pending;
    bool ready = false, invalid = false;
public:
    explicit LatestSample(size_t bytes) : pending(bytes) {}
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID iid, void** pp) override {
        if (!pp) return E_POINTER;
        *pp = nullptr;
        if (iid != IID_IUnknown && iid != __uuidof(ISampleGrabberCB)) return E_NOINTERFACE;
        AddRef();
        *pp = static_cast<ISampleGrabberCB*>(this);
        return S_OK;
    }
    ULONG STDMETHODCALLTYPE AddRef() override { return ++refs; }
    ULONG STDMETHODCALLTYPE Release() override {
        ULONG n = --refs;
        if (!n) delete this;
        return n;
    }
    HRESULT STDMETHODCALLTYPE SampleCB(double, IMediaSample*) override { return E_NOTIMPL; }
    HRESULT STDMETHODCALLTYPE BufferCB(double, BYTE* bytes, LONG length) override {
        {
            std::lock_guard lock(mutex);
            invalid = !bytes || length < 0 || size_t(length) != pending.size();
            if (!invalid) std::memcpy(pending.data(), bytes, pending.size());
            ready = true;
        }
        arrival.notify_one();
        return S_OK;
    }
    void take(std::vector<BYTE>& buffer) {
        std::unique_lock lock(mutex);
        if (!arrival.wait_for(lock, 3s, [&]{ return ready; }))
            throw std::runtime_error("Camera disconnected or timed out");
        if (invalid) throw std::runtime_error("Camera changed format");
        pending.swap(buffer);
        ready = false;
    }
};

struct Camera {
    ComPtr<LatestSample> sample;
    ComPtr<IGraphBuilder> graph;
    ComPtr<ICaptureGraphBuilder2> builder;
    ComPtr<IMediaControl> control;
    ComPtr<ISampleGrabber> grabber;
    int width, height, stride;
    std::vector<BYTE> buffer;

    Camera() {
        check(CoCreateInstance(CLSID_FilterGraph, nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&graph)),
              "Camera graph");
        check(CoCreateInstance(CLSID_CaptureGraphBuilder2, nullptr, CLSCTX_INPROC_SERVER,
                               IID_PPV_ARGS(&builder)), "Camera graph builder");
        check(builder->SetFiltergraph(graph.Get()), "Bind camera graph");
    }
    Camera(int index, int hz) : Camera() {
        auto source = cameraAt(index);
        check(graph->AddFilter(source.Get(), L"Camera"), "Register camera");
        configureCamera(builder.Get(), source.Get(), hz);
        connect(source.Get(), &PIN_CATEGORY_CAPTURE, &MEDIATYPE_Video);
    }
    void connect(IBaseFilter* source, const GUID* pin, const GUID* type) {
        // Same graph output as CAP_DSHOW. The renderer has no camera window.
        constexpr CLSID nullRenderer{0xc1f400a4,0x3f08,0x11d3,{0x9f,0x0b,0,0x60,8,3,0x9e,0x37}};
        ComPtr<IBaseFilter> capture, sink;
        check(CoCreateInstance(__uuidof(SampleGrabber), nullptr, CLSCTX_INPROC_SERVER,
                               IID_PPV_ARGS(&capture)), "Sample grabber");
        check(CoCreateInstance(nullRenderer, nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&sink)),
              "Null renderer");
        check(capture.As(&grabber), "Sample grabber interface");
        check(graph->AddFilter(capture.Get(), L"Sample"), "Register sample grabber");
        check(graph->AddFilter(sink.Get(), L"Sink"), "Register renderer");
        MediaType requested;
        requested.majortype = MEDIATYPE_Video;
        requested.subtype = MEDIASUBTYPE_RGB24;
        requested.formattype = FORMAT_VideoInfo;
        check(grabber->SetMediaType(&requested), "Request RGB24");
        check(builder->RenderStream(pin, type, source, capture.Get(), sink.Get()), "Connect camera");
        MediaType actual;
        check(grabber->GetConnectedMediaType(&actual), "Read negotiated format");
        const auto& bmp = actual.info().bmiHeader;
        if (actual.subtype != MEDIASUBTYPE_RGB24 || bmp.biBitCount != 24 || bmp.biCompression != BI_RGB)
            throw std::runtime_error("Camera RGB conversion unavailable");
        validateSize(bmp.biWidth, bmp.biHeight);
        width = bmp.biWidth;
        height = bmp.biHeight;
        stride = (width * 3 + 3) & ~3;
        buffer.resize(size_t(height) * stride);
        sample.Attach(new LatestSample(buffer.size()));
        check(grabber->SetBufferSamples(FALSE), "Disable sample history");
        check(grabber->SetOneShot(FALSE), "Enable continuous camera");
        check(grabber->SetCallback(sample.Get(), 1), "Camera callback");
        check(graph.As(&control), "Camera control");
        check(control->Run(), "Start camera");
    }
    ~Camera() {
        if (control) control->Stop();
        if (grabber) grabber->SetCallback(nullptr, 1);
    }
    void read(Frame& out) {
        sample->take(buffer);
        convert(out, buffer.data() + (height - 1) * stride, -stride, width, height, 3);
    }
};

// Deterministic replay fixture. Read a frame in the same layout returned by
// VideoCapture.read() without introducing any decoder-dependent YUV rounding.
struct RawReader {
    static constexpr int width = 640, height = 480;
    static constexpr size_t bytes = width * height * 3;
    std::vector<BYTE> buffer = std::vector<BYTE>(bytes);
    std::ifstream stream;
    uintmax_t remaining;
    LARGE_INTEGER frequency{};
    explicit RawReader(const std::filesystem::path& path) {
        QueryPerformanceFrequency(&frequency);
        if (!std::filesystem::is_regular_file(path)) throw std::runtime_error("Raw video file unavailable");
        const auto length = std::filesystem::file_size(path);
        if (!length || length % bytes) throw std::runtime_error("Expected whole 640x480 BGR24 frames");
        remaining = length / bytes;
        stream.open(path, std::ios::binary);
        if (!stream) throw std::runtime_error("Cannot open raw video");
    }
    bool read(Frame& out) {
        if (!remaining) return false;
        if (!stream.read(reinterpret_cast<char*>(buffer.data()), bytes))
            throw std::runtime_error("Truncated BGR24 frame");
        LARGE_INTEGER ready;
        QueryPerformanceCounter(&ready);
        out.bgrReady = double(ready.QuadPart) / frequency.QuadPart;
        --remaining;
        convert(out, buffer.data(), width * 3, width, height, 3);
        return true;
    }
};

// Keep Media Foundation initialization and teardown confined to file replay.
struct FileReader {
    struct MediaSession {
        MediaSession() { check(MFStartup(MF_VERSION), "Media Foundation"); }
        ~MediaSession() { MFShutdown(); }
    } session;
    static constexpr DWORD video = MF_SOURCE_READER_FIRST_VIDEO_STREAM;
    ComPtr<IMFSourceReader> reader;
    int width, height, stride;

    explicit FileReader(const std::filesystem::path& path) {
        if (!std::filesystem::is_regular_file(path)) throw std::runtime_error("Video file unavailable");
        ComPtr<IMFAttributes> attr;
        check(MFCreateAttributes(&attr, 1), "Video settings");
        check(attr->SetUINT32(MF_SOURCE_READER_ENABLE_VIDEO_PROCESSING, TRUE), "Video processing");
        check(MFCreateSourceReaderFromURL(std::filesystem::absolute(path).c_str(), attr.Get(), &reader),
              "Open video");
        check(reader->SetStreamSelection(MF_SOURCE_READER_ALL_STREAMS, FALSE), "Disable audio");
        check(reader->SetStreamSelection(video, TRUE), "Select video");
        ComPtr<IMFMediaType> type;
        check(MFCreateMediaType(&type), "Video format");
        check(type->SetGUID(MF_MT_MAJOR_TYPE, MFMediaType_Video), "Video type");
        check(type->SetGUID(MF_MT_SUBTYPE, MFVideoFormat_RGB32), "RGB32");
        check(reader->SetCurrentMediaType(video, nullptr, type.Get()), "Decode to RGB32");
        dimensions();
    }
    void dimensions() {
        ComPtr<IMFMediaType> type;
        check(reader->GetCurrentMediaType(video, &type), "Decoded video format");
        GUID format;
        check(type->GetGUID(MF_MT_SUBTYPE, &format), "Decoded video subtype");
        if (format != MFVideoFormat_RGB32) throw std::runtime_error("Video changed pixel format");
        UINT32 w, h;
        check(MFGetAttributeSize(type.Get(), MF_MT_FRAME_SIZE, &w, &h), "Decoded video dimensions");
        validateSize(w, h);
        width = int(w);
        height = int(h);
        // IMFMediaBuffer::Lock returns contiguous RGB rows in DIB order
        // unless an explicit default stride specifies a top-down layout.
        UINT32 pitch = 0;
        if (FAILED(type->GetUINT32(MF_MT_DEFAULT_STRIDE, &pitch))) stride = -4 * width;
        else stride = int32_t(pitch);
    }
    bool read(Frame& out) {
        ComPtr<IMFSample> sample;
        do {
            DWORD flags = 0;
            check(reader->ReadSample(video, 0, nullptr, &flags, nullptr, &sample), "Read video frame");
            if (flags & MF_SOURCE_READERF_ERROR) throw std::runtime_error("Error decoding video");
            if (flags & MF_SOURCE_READERF_CURRENTMEDIATYPECHANGED) dimensions();
            if ((flags & MF_SOURCE_READERF_ENDOFSTREAM) && !sample) return false;
        } while (!sample);
        ComPtr<IMFMediaBuffer> buf;
        check(sample->ConvertToContiguousBuffer(&buf), "Read decoded pixels");
        BYTE* data = nullptr;
        ComPtr<IMF2DBuffer> surface;
        if (SUCCEEDED(buf.As(&surface))) {
            LONG pitch = 0;
            check(surface->Lock2D(&data, &pitch), "Lock video surface");
            struct Release { IMF2DBuffer* ptr; ~Release() { ptr->Unlock2D(); } } release{surface.Get()};
            convert(out, data, pitch, width, height, 4);
        } else {
            DWORD bytes = 0;
            check(buf->Lock(&data, nullptr, &bytes), "Lock video buffer");
            struct Release { IMFMediaBuffer* ptr; ~Release() { ptr->Unlock(); } } release{buf.Get()};
            if (!data || std::abs(int64_t(stride)) * height > bytes)
                throw std::runtime_error("Truncated video buffer");
            if (stride < 0) data += ptrdiff_t(1 - height) * stride;
            convert(out, data, stride, width, height, 4);
        }
        return true;
    }
};

// Only the optional viewfinder uses WIC. The tracker never sees resized,
// mirrored or JPEG-compressed preview pixels.
std::string jpeg(IWICImagingFactory* factory, Frame& frame) {
    const UINT w = 336, h = std::max(1, int(std::nearbyint(double(w) * frame.height / frame.width)));
    if (h > 4096) return {};
    ComPtr<IWICBitmap> raw;
    check(factory->CreateBitmapFromMemory(frame.width, frame.height, GUID_WICPixelFormat24bppRGB,
                                         frame.width * 3, UINT(frame.rgb.size()), frame.rgb.data(), &raw),
          "Preview bitmap");
    ComPtr<IWICBitmapScaler> scale;
    check(factory->CreateBitmapScaler(&scale), "Preview scaler");
    check(scale->Initialize(raw.Get(), w, h, WICBitmapInterpolationModeFant), "Resize preview");
    ComPtr<IWICBitmapFlipRotator> mirror;
    check(factory->CreateBitmapFlipRotator(&mirror), "Preview mirror");
    check(mirror->Initialize(scale.Get(), WICBitmapTransformFlipHorizontal), "Mirror preview");
    ComPtr<IWICFormatConverter> pixels;
    check(factory->CreateFormatConverter(&pixels), "Preview converter");
    check(pixels->Initialize(mirror.Get(), GUID_WICPixelFormat24bppBGR, WICBitmapDitherTypeNone,
                             nullptr, 0, WICBitmapPaletteTypeCustom), "BGR preview");

    ComPtr<IStream> stream;
    ComPtr<IWICBitmapEncoder> encoder;
    ComPtr<IWICBitmapFrameEncode> output;
    ComPtr<IPropertyBag2> options;
    check(CreateStreamOnHGlobal(nullptr, TRUE, &stream), "JPEG stream");
    check(factory->CreateEncoder(GUID_ContainerFormatJpeg, nullptr, &encoder), "JPEG encoder");
    check(encoder->Initialize(stream.Get(), WICBitmapEncoderNoCache), "Initialize JPEG");
    check(encoder->CreateNewFrame(&output, &options), "JPEG frame");
    PROPBAG2 key{};
    wchar_t name[] = L"ImageQuality";
    key.pstrName = name;
    VARIANT quality{};
    quality.vt = VT_R4;
    quality.fltVal = .72f;
    check(options->Write(1, &key, &quality), "JPEG quality");
    check(output->Initialize(options.Get()), "JPEG options");
    check(output->SetSize(w, h), "JPEG dimensions");
    auto format = GUID_WICPixelFormat24bppBGR;
    check(output->SetPixelFormat(&format), "JPEG pixel format");
    check(output->WriteSource(pixels.Get(), nullptr), "Write JPEG");
    check(output->Commit(), "Finish JPEG frame");
    check(encoder->Commit(), "Finish JPEG");
    STATSTG info{};
    check(stream->Stat(&info, STATFLAG_NONAME), "JPEG size");
    if (!info.cbSize.QuadPart || info.cbSize.QuadPart > 8 * 1024 * 1024) return {};
    DWORD count = info.cbSize.LowPart;
    std::vector<BYTE> bytes(count);
    check(stream->Seek({}, STREAM_SEEK_SET, nullptr), "Seek JPEG");
    ULONG read = 0;
    check(stream->Read(bytes.data(), count, &read), "Read JPEG");
    if (read != count) return {};
    DWORD len = ((count + 2) / 3) * 4 + 1;
    std::string line("PREVIEW ");
    line.resize(8 + len);
    if (!CryptBinaryToStringA(bytes.data(), count, CRYPT_STRING_BASE64 | CRYPT_STRING_NOCRLF,
                              line.data()+8, &len)) return {};
    line.resize(8 + len);
    return line;
}

bool writeLine(std::string line) {
    line.push_back('\n');
    HANDLE pipe = GetStdHandle(STD_OUTPUT_HANDLE);
    for (size_t done = 0; done < line.size();) {
        DWORD wrote = 0;
        if (!WriteFile(pipe, line.data()+done, DWORD(line.size()-done), &wrote, nullptr) || !wrote)
            return false;
        done += wrote;
    }
    return true;
}
} // namespace

struct Video::Impl {
    std::unique_ptr<Camera> camera;
    std::unique_ptr<FileReader> file;
    std::unique_ptr<RawReader> raw;
};

Video::Video(int index, int hz, const std::filesystem::path& path) : impl(std::make_unique<Impl>()) {
    if (path.empty()) impl->camera = std::make_unique<Camera>(index, hz);
    else if (!_wcsicmp(path.extension().c_str(), L".bgr24")) impl->raw = std::make_unique<RawReader>(path);
    else impl->file = std::make_unique<FileReader>(path);
}
Video::~Video() = default;

bool Video::read(Frame& out) {
    if (impl->raw) return impl->raw->read(out);
    if (impl->file) return impl->file->read(out);
    impl->camera->read(out);
    return true;
}

struct Preview::Impl {
    std::mutex mutex;
    std::condition_variable changed;
    std::thread worker;
    Frame pending;
    std::deque<std::string> lines;
    double due = 0;
    unsigned generation = 0;
    bool enabled = false, hasFrame = false, closed = false, finished = false;

    void run() {
        HRESULT init = CoInitializeEx(nullptr, COINIT_MULTITHREADED);
        ComPtr<IWICImagingFactory> factory;
        if (SUCCEEDED(init))
            CoCreateInstance(CLSID_WICImagingFactory, nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&factory));
        Frame local;
        for (;;) {
            std::string line;
            unsigned epoch = 0;
            bool encode = false;
            {
                std::unique_lock lock(mutex);
                changed.wait(lock, [&]{ return closed || !lines.empty() || hasFrame; });
                if (!lines.empty()) {
                    line = std::move(lines.front());
                    lines.pop_front();
                } else if (closed) break;
                else {
                    epoch = generation;
                    std::swap(local, pending);
                    hasFrame = false;
                    encode = true;
                }
            }
            if (encode) {
                if (!factory) continue;
                try { line = jpeg(factory.Get(), local); }
                catch (const std::exception&) { continue; } // Only lose a viewfinder image.
                std::lock_guard lock(mutex);
                if (line.empty() || closed || generation != epoch) continue;
            }
            if (!writeLine(std::move(line))) break;
        }
        factory.Reset();
        if (SUCCEEDED(init)) CoUninitialize();
        std::lock_guard lock(mutex);
        closed = finished = true;
        changed.notify_all();
    }
};

Preview::Preview() : impl(std::make_shared<Impl>()) {}

Preview::~Preview() {
    finish();
}

void Preview::finish() {
    std::unique_lock lock(impl->mutex);
    impl->closed = true;
    impl->changed.notify_all();
    if (!impl->worker.joinable()) return;
    // A blocked parent pipe must not hold the camera open. A detached
    // writer owns its queue and no longer references the capture session.
    if (impl->changed.wait_for(lock, 250ms, [&]{ return impl->finished; })) impl->worker.join();
    else impl->worker.detach();
}

void Preview::show(bool enabled) {
    std::lock_guard lock(impl->mutex);
    ++impl->generation;
    impl->enabled = enabled && !impl->closed;
    impl->hasFrame = false;
    impl->due = 0;
}

void Preview::report(const std::string& line) {
    std::unique_lock lock(impl->mutex);
    if (impl->closed) return;
    if (!impl->worker.joinable()) {
        // Before the first preview, the capture thread is the only writer.
        lock.unlock();
        writeLine(line);
        return;
    }
    if (impl->lines.size() == 32) impl->lines.pop_front();
    impl->lines.push_back(line);
    impl->changed.notify_one();
}

void Preview::submit(double now, const Frame& frame) {
    std::lock_guard lock(impl->mutex);
    if (!impl->enabled || impl->closed || now < impl->due) return;
    if (!impl->worker.joinable()) impl->worker = std::thread([state = impl]{ state->run(); });
    impl->pending = frame;
    impl->hasFrame = true;
    impl->due = now + .16;
    impl->changed.notify_one();
}

} // namespace mylg
