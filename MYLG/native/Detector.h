#pragma once
#include "Mapping.h"
#include "Video.h"
#include <filesystem>
#include <memory>

namespace mylg {
// Keep all MediaPipe handles on the thread that created them.
class Detector {
    struct State;
    std::unique_ptr<State> impl;
public:
    explicit Detector(const std::filesystem::path& tools);
    ~Detector();
    bool detect(const Frame&, int64_t timestampMs, Face&);
};
}
