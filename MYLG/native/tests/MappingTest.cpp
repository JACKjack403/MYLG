// In-process bridge for Tools/test_mapping146.py. Excluded from the sender.
#include "../Mapping.h"
#include <algorithm>

struct Harness {
    std::string feedback;
    mylg::Mapping mapper;
    Harness(int hz, const wchar_t* file, bool studio, bool noGaze, bool legacy)
        : mapper(hz, 4, file, studio, noGaze, legacy,
                 [this](const std::string& line) { feedback = line; }) {}
};

extern "C" {
__declspec(dllexport) Harness* start(int hz, const wchar_t* file, int studio, int noGaze, int legacy) {
    return new Harness(hz, file, studio, noGaze, legacy);
}

__declspec(dllexport) void stop(Harness* h) { delete h; }

__declspec(dllexport) const char* tick(Harness* h, double now, const char* commands, int received,
                                      const float* m, int n, const char** names, const double* scores,
                                      int* active, int* length, float* values) {
    h->feedback.clear();
    for (auto cmd = commands; *cmd; ++cmd) h->mapper.command(*cmd);
    mylg::Face face;
    if (m) {
        std::copy_n(m, 16, face.matrix.begin());
        for (int i = 0; i < n; ++i) face.scores.emplace(names[i], scores[i]);
    }
    auto p = h->mapper.tick(now, m ? &face : nullptr, received);
    *active = int(h->mapper.calibrating());
    *length = int(p.count * sizeof(float));
    std::copy_n(p.values.begin(), p.count, values);
    return h->feedback.c_str();
}
}
