// Include the selected version at build time. This exercises only callback
// delivery and RGB preparation, without opening a device or invoking MediaPipe.
#include "Video.cpp"
#include <iostream>

namespace mylg {
int run() {
    constexpr int w=640, h=480, stride=3*w, bytes=stride*h;
    constexpr int warm=128, count=2048;
    std::vector<BYTE> inputs(bytes*16);
    for (size_t i=0; i<inputs.size(); ++i) inputs[i]=BYTE(i*131+i/65536);
    Frame frame;
#ifdef REFERENCE146
    LatestSample sink(bytes);
    std::vector<BYTE> copy(bytes);
#else
    // Let every callback through in this throughput test. The camera rate
    // gate, including jitter and stall handling, is tested in VideoCheck.
    LatestSample sink(w,h,stride,1000000000);
#endif
    LARGE_INTEGER hz, start{}, stop;
    QueryPerformanceFrequency(&hz);
    unsigned checksum=0;
    for (int i=-warm; i<count; ++i) {
        auto* dib=inputs.data()+((i+warm)%16)*bytes;
        if (!i) QueryPerformanceCounter(&start);
        sink.BufferCB(0,dib,bytes);
#ifdef REFERENCE146
        sink.take(copy);
        convert(frame,copy.data()+(h-1)*stride,-stride,w,h,3);
#else
        sink.take(frame.rgb);
#endif
        checksum+=frame.rgb[(i+warm)*311%bytes];
    }
    QueryPerformanceCounter(&stop);
    for (int i=0; i<bytes; ++i) {
        int offset=(h-1-i/stride)*stride + (i%stride)/3*3 + 2-i%3;
        if (frame.rgb[i]!=inputs[15*bytes+offset]) return 1;
    }
    std::cout << checksum << " " << (stop.QuadPart-start.QuadPart)*1.e6/hz.QuadPart/count << "\n";
    return 0;
}
}

int main() { return mylg::run(); }
