// File-only helper for video_check.py. Compiling the implementation here lets
// us connect the actual camera sink to a local AVI without a test camera mode
// or a replacement source in the shipping sender.
#include "../Video.cpp"
#include <iostream>

namespace mylg {
void exercise(const std::filesystem::path& path, bool directShow, const std::filesystem::path& output) {
    if (!std::filesystem::is_regular_file(path)) throw std::runtime_error("Expected local fixture");
    Frame frame;
    if (directShow) {
        Camera sink;
        ComPtr<IBaseFilter> source;
        check(sink.graph->AddSourceFilter(path.c_str(), L"AVI fixture", &source), "AVI source");
        sink.connect(source.Get(), nullptr, nullptr);
        sink.read(frame);
    } else {
        Video reader(-1, 30, path);
        if (!reader.read(frame)) throw std::runtime_error("Missing frame");
        if (path.extension() == L".bgr24" && frame.bgrReady <= 0)
            throw std::runtime_error("Missing conversion timestamp");
        Frame next;
        int count = 1;
        while (reader.read(next)) ++count;
        if (count != 3) throw std::runtime_error("Incorrect frame count");
    }
    std::ofstream pixels(output, std::ios::binary);
    pixels.write(reinterpret_cast<const char*>(frame.rgb.data()), frame.rgb.size());
    if (!pixels) throw std::runtime_error("Writing RGB failed");

    ComPtr<IWICImagingFactory> factory;
    check(CoCreateInstance(CLSID_WICImagingFactory, nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&factory)), "WIC");
    Preview preview;
    preview.report(jpeg(factory.Get(), frame));
    preview.finish();
}
} // namespace mylg

int wmain(int argc, wchar_t** argv) {
    if (argc != 4 || FAILED(CoInitializeEx(nullptr, COINIT_MULTITHREADED))) return 2;
    int result = 0;
    try { mylg::exercise(argv[1], !wcscmp(argv[2], L"dshow"), argv[3]); }
    catch (const std::exception& ex) {
        std::cerr << ex.what() << '\n';
        result = 1;
    }
    CoUninitialize();
    return result;
}
