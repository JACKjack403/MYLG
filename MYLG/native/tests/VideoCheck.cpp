// File-only helper for video_check.py. Compiling the implementation here lets
// us connect the actual camera sink to a local AVI without a test camera mode
// or a replacement source in the shipping sender.
#include "../Video.cpp"
#include <iostream>

namespace mylg {
void checks() {
    for (int target : {15,20,30,60}) {
        for (double rate : {15.,20.,23.976,24.,25.,29.97,30.,50.,59.94,60.,90.,120.}) {
            CameraCadence clock(target);
            int n=0;
            for (int i=0;i<rate*60;++i)
                if (clock.admit(i/rate)) ++n;
            if (std::abs(n-60*std::min(rate,double(target)))>1.01)
                throw std::runtime_error("Rate drift");
        }
        CameraCadence clock(target);
        for (int i=0;i<1000;++i)
            if (!clock.admit(i/double(target) + .002*std::sin(1.9*i)))
                throw std::runtime_error("Dropped jittered input");
        if (!clock.admit(100) || clock.admit(100.0001))
            throw std::runtime_error("Backlog after stall");
        CameraCadence batched(target);
        if (!batched.admit(0) || !batched.admit(1.59/target) ||
            batched.admit(1.61/target) || !batched.admit(2.35/target) ||
            !batched.admit(3./target))
            throw std::runtime_error("Batch burst or lost cadence after delayed frame");
    }
    // Every vector tail, unaligned input/output, both scan directions, guards.
    for (int w=1;w<=640;++w) for (int channels : {3,4}) {
        int stride=(w*channels+3)&~3;
        std::vector<BYTE> bytes(3*stride+1);
        for (size_t i=0;i<bytes.size();++i) bytes[i]=BYTE(i*131+i/256);
        for (int sign : {-1,1}) {
            std::vector<BYTE> result(w*9+2,213);
            auto* top=bytes.data()+1+(sign<0 ? stride*2 : 0);
            convertRows(result.data()+1,top,sign*stride,w,3,channels);
            for (int y=0;y<3;++y) for (int x=0;x<w;++x) for(int c=0;c<3;++c)
                if (result[1+3*(y*w+x)+c]!=top[y*sign*stride+x*channels+2-c])
                    throw std::runtime_error("Pixel mismatch");
            if (result.front()!=213 || result.back()!=213) throw std::runtime_error("Overrun");
        }
    }
    LatestSample sink(5,2,16,60);
    BYTE dib[32]={};
    dib[0]=7; dib[16]=11;
    std::vector<BYTE> first;
    sink.BufferCB(0,dib,sizeof dib);
    dib[0]=0;
    sink.take(first);
    if (first.size()!=30 || first[2]!=11 || first[17]!=7)
        throw std::runtime_error("Borrowed sample lifetime or padding");
    sink.BufferCB(0,dib,31);
    try { sink.take(first); }
    catch (const std::runtime_error&) { return; }
    throw std::runtime_error("Accepted truncated camera sample");
}

void exercise(const std::filesystem::path& path, bool directShow, const std::filesystem::path& output) {
    if (!std::filesystem::is_regular_file(path)) throw std::runtime_error("Expected local fixture");
    Frame frame;
    if (directShow) {
        Camera sink;
        ComPtr<IBaseFilter> source;
        check(sink.graph->AddSourceFilter(path.c_str(), L"AVI fixture", &source), "AVI source");
        sink.connect(source.Get(), nullptr, nullptr, 30);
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
    try {
        if (!wcscmp(argv[2], L"check")) mylg::checks();
        else mylg::exercise(argv[1], !wcscmp(argv[2], L"dshow"), argv[3]);
    }
    catch (const std::exception& ex) {
        std::cerr << ex.what() << '\n';
        result = 1;
    }
    CoUninitialize();
    return result;
}
