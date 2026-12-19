#pragma once

#include <array>
#include <filesystem>
#include <functional>
#include <memory>
#include <string>
#include <unordered_map>

namespace mylg {

struct Face {
    std::array<float, 16> matrix{}; // row-major, including camera translation
    std::unordered_map<std::string, double> scores;
};

struct Packet {
    std::array<float, 22> values{};
    int count = 0; // floats in the wire format, zero if the face is missing
};

// All calls, including command(), run on the capture thread.
class Mapping {
public:
    Mapping(int hz, int mouthLevel, const std::filesystem::path& profile,
            bool studio, bool noGaze, bool legacy,
            std::function<void(const std::string&)> report);
    ~Mapping();
    void command(char cmd);
    Packet tick(double nowSec, const Face* face, bool received);
    bool calibrating() const;
    bool reporting() const;

private:
    struct State;
    std::unique_ptr<State> state;
};

} // namespace mylg
