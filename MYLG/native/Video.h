#pragma once

#include <filesystem>
#include <memory>
#include <string>
#include <vector>

namespace mylg {

// Top-down sRGB, three packed bytes per pixel. No preview transformations here.
struct Frame {
    int width = 0, height = 0;
    std::vector<unsigned char> rgb;
    double bgrReady = 0; // QPC seconds before RGB conversion for .bgr24 benchmark inputs
};

// Construct and destroy on the capture thread with COM initialized.
class Video {
    struct Impl;
    std::unique_ptr<Impl> impl;
public:
    Video(int cameraIndex, int hz, const std::filesystem::path& video);
    ~Video();
    bool read(Frame& frame); // false only at end of file
};

class Preview {
    struct Impl;
    std::shared_ptr<Impl> impl;
public:
    Preview();
    ~Preview();
    Preview(const Preview&) = delete;
    Preview& operator=(const Preview&) = delete;
    void show(bool enabled);
    void report(const std::string& line);
    void submit(double nowSec, const Frame& frame);
    void finish(); // drain status lines before a separate replay trace
};

} // namespace mylg
