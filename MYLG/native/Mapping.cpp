#ifndef NOMINMAX
#define NOMINMAX
#endif
#include "Mapping.h"

#include <algorithm>
#include <charconv>
#include <cmath>
#include <fstream>
#include <iomanip>
#include <limits>
#include <locale>
#include <numbers>
#include <numeric>
#include <optional>
#include <sstream>
#include <string_view>
#include <vector>
#include <windows.h>

namespace mylg {
namespace {

using std::size_t;
using std::optional;
using std::vector;
namespace fs = std::filesystem;
template<size_t N> using Numbers = std::array<double, N>;
using Eyes = Numbers<2>;
using Values = Numbers<4>; // left/right eyelid, jaw, smile
using Expression = Numbers<11>;
using Head = std::array<Numbers<3>, 3>;

template<class T>
T dot(const Numbers<3>& a, const Numbers<3>& b) {
    // Match the shipped NumPy matmul, including rounding at each step.
    T v = T(a[0]) * T(b[0]);
    v = std::fma(T(a[1]), T(b[1]), v);
    return std::fma(T(a[2]), T(b[2]), v);
}

struct Profile {
    Values floor{}, peak{};
    Eyes gaze{};
    Head head{};
    double speech = 0;
    optional<Expression> expressionFloor;

    bool valid() const {
        for (size_t i = 0; i < 4; ++i) {
            if (!(0 <= floor[i] && peak[i] - floor[i] >= .01 && peak[i] <= 1)) return false;
        }
        if (!(floor[2] < speech && speech < peak[2])) return false;
        if (expressionFloor) for (double x : *expressionFloor) if (!(0 <= x && x <= 1)) return false;
        for (double x : gaze) if (!(std::abs(x) <= 1.05)) return false;
        for (int i = 0; i < 3; ++i) {
            for (double x : head[i]) if (!(std::abs(x) <= 1.05)) return false;
            for (int j = 0; j <= i; ++j) {
                double target = i == j ? 1. : 0.;
                if (std::abs(dot<double>(head[i], head[j]) - target) > .05 + target * 1.e-5) return false;
            }
        }
        auto& [a, b, c] = head;
        double det = a[0]*(b[1]*c[2]-b[2]*c[1]) - a[1]*(b[0]*c[2]-b[2]*c[0])
                     + a[2]*(b[0]*c[1]-b[1]*c[0]);
        return det >= .95;
    }
};

// The v1 camera profile is a single object of fixed-size numeric arrays.
// Reject missing fields, ragged matrices, non-finite numbers and trailing
// tokens before letting a profile affect the live neutral pose.
class ProfileReader {
    std::string_view input;
    struct Invalid {};
    void spaces() {
        while (!input.empty() && (input.front() == ' ' || input.front() == '\n' ||
               input.front() == '\t' || input.front() == '\r')) input.remove_prefix(1);
    }
    bool eat(char c) {
        if (input.empty() || input.front() != c) return false;
        input.remove_prefix(1);
        return true;
    }
    void expect(char c) {
        spaces();
        if (!eat(c)) throw Invalid{};
    }
    std::string string() {
        expect('"');
        std::string result;
        while (!eat('"')) {
            if (input.empty() || static_cast<unsigned char>(input.front()) < 32) throw Invalid{};
            if (eat('\\')) {
                // Only ASCII keys can match the schema. Other valid escapes
                // are consumed as placeholders when skipping extra metadata.
                char c = '?';
                if (eat('u')) {
                    unsigned code = 0;
                    if (input.size() < 4) throw Invalid{};
                    auto end = input.data() + 4;
                    if (std::from_chars(input.data(), end, code, 16).ptr != end) throw Invalid{};
                    if (code < 128) c = char(code);
                    input.remove_prefix(4);
                } else {
                    if (input.find_first_of("\"\\/bfnrt") != 0) throw Invalid{};
                    input.remove_prefix(1);
                }
                result += c;
            } else {
                result += input.front();
                input.remove_prefix(1);
            }
        }
        return result;
    }
    void digits() {
        auto n = input.find_first_not_of("0123456789");
        if (n == 0) throw Invalid{};
        input.remove_prefix(std::min(n, input.size()));
    }
    void read(double& x) {
        spaces();
        auto start = input.data();
        eat('-');
        if (!eat('0')) digits();
        if (eat('.')) digits();
        if (eat('e') || eat('E')) {
            if (!eat('+')) eat('-');
            digits();
        }
        auto parsed = std::from_chars(start, input.data(), x);
        if (parsed.ec != std::errc{} || parsed.ptr != input.data() || !std::isfinite(x)) throw Invalid{};
    }
    template<class T, size_t N> void read(std::array<T, N>& a) {
        expect('[');
        for (size_t i = 0; i < N; ++i) {
            if (i) expect(',');
            read(a[i]);
        }
        expect(']');
    }
    void skip(unsigned depth = 0) {
        // Python ignores unrecognized fields on version 1. Allow the same
        // extra metadata without accepting a malformed profile.
        spaces();
        if (input.empty() || depth >= 32) throw Invalid{};
        if (input.front() == '"') { string(); return; }
        for (std::string_view word : {"null", "true", "false"}) {
            if (input.starts_with(word)) {
                input.remove_prefix(word.size());
                return;
            }
        }
        bool object = eat('{');
        if (!object && !eat('[')) {
            double unused;
            read(unused);
            return;
        }
        spaces();
        char close = object ? '}' : ']';
        if (eat(close)) return;
        do {
            if (object) { string(); expect(':'); }
            skip(depth + 1);
            spaces();
        } while (eat(','));
        expect(close);
    }
public:
    optional<Profile> parse(const std::string& file) {
        input = file;
        try {
            Profile p;
            double version = 0;
            unsigned seen = 0;
            expect('{');
            do {
                auto name = string();
                expect(':');
                if (name == "version") { read(version); seen |= 1; }
                else if (name == "floor") { read(p.floor); seen |= 2; }
                else if (name == "peak") { read(p.peak); seen |= 4; }
                else if (name == "gaze") { read(p.gaze); seen |= 8; }
                else if (name == "head") { read(p.head); seen |= 16; }
                else if (name == "speech") { read(p.speech); seen |= 32; }
                else if (name == "expressionFloor") read(p.expressionFloor.emplace());
                else skip();
                spaces();
            } while (eat(','));
            expect('}');
            spaces();
            if (input.empty() && seen == 63 && version == 1 && p.valid()) return p;
        } catch (const Invalid&) {}
        return {};
    }
};

optional<Profile> loadProfile(const fs::path& path) {
    std::ifstream f(path, std::ios::binary | std::ios::ate);
    auto length = f.tellg();
    if (length <= 0 || length > 1024 * 1024) return {};
    std::string file(static_cast<size_t>(length), '\0');
    if (!f.seekg(0).read(file.data(), length)) return {};
    if (!MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, file.data(), int(file.size()), nullptr, 0)) return {};
    return ProfileReader().parse(file);
}

template<class T, size_t N>
std::ostream& operator<<(std::ostream& out, const std::array<T, N>& a) {
    out << '[';
    for (size_t i = 0; i < N; ++i) out << (i ? "," : "") << a[i];
    return out << ']';
}

bool saveProfile(const fs::path& path, const Profile& p) {
    if (!p.valid()) return false;
    std::ostringstream out;
    out.imbue(std::locale::classic());
    out << std::setprecision(std::numeric_limits<double>::max_digits10)
        << "{\"version\":1,\"floor\":" << p.floor << ",\"peak\":" << p.peak
        << ",\"head\":" << p.head << ",\"gaze\":" << p.gaze << ",\"speech\":" << p.speech;
    if (p.expressionFloor) out << ",\"expressionFloor\":" << *p.expressionFloor;
    out << "}";
    std::string text = out.str();

    // Only aggregate values are committed, and only after the file is durable.
    std::error_code error;
    if (path.has_parent_path()) fs::create_directories(path.parent_path(), error);
    if (error) return false;
    fs::path temp = path;
    temp += L".tmp." + std::to_wstring(GetCurrentProcessId()) + L"." + std::to_wstring(GetTickCount64());
    HANDLE f = CreateFileW(temp.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_NEW, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (f == INVALID_HANDLE_VALUE) return false;
    DWORD written = 0;
    bool good = WriteFile(f, text.data(), DWORD(text.size()), &written, nullptr)
                && written == text.size() && FlushFileBuffers(f);
    CloseHandle(f);
    if (good && MoveFileExW(temp.c_str(), path.c_str(), MOVEFILE_REPLACE_EXISTING | MOVEFILE_WRITE_THROUGH)) return true;
    DeleteFileW(temp.c_str());
    return false;
}

double unit(double v) { return std::clamp(v, 0., 1.); }
double axis(double x, double dead, double span) {
    return std::copysign(unit((std::abs(x) - dead) / span), x);
}
int rounded(double v) { return int(std::nearbyint(v)); } // ties to even, as in Python

double median(vector<double>& a) {
    std::sort(a.begin(), a.end());
    const size_t m = a.size() / 2;
    return a.size() % 2 ? a[m] : (a[m - 1] + a[m]) * .5;
}

double percentile(vector<double>& a, double q) {
    std::sort(a.begin(), a.end());
    double at = (a.size() - 1) * q;
    auto i = size_t(at);
    double f = at - i;
    double low = a[i], high = a[std::min(i+1, a.size()-1)];
    return f < .5 ? low + (high-low)*f : high - (high-low)*(1-f);
}

template<size_t N>
Numbers<N> medians(const vector<Numbers<N>>& rows) {
    vector<double> col(rows.size());
    Numbers<N> out{};
    for (size_t i = 0; i < N; ++i) {
        for (size_t j = 0; j < rows.size(); ++j) col[j] = rows[j][i];
        out[i] = median(col);
    }
    return out;
}

struct Observation {
    Head head;
    Values raw;
    Eyes gaze;
    Expression features;
    optional<Eyes> origin;

    explicit Observation(const Face& face) {
        auto get = [&](const char* name) {
            auto it = face.scores.find(name);
            return it == face.scores.end() ? 0. : it->second;
        };
        for (int i = 0; i < 3; ++i)
            for (int j = 0; j < 3; ++j) head[i][j] = face.matrix[4*i + j];
        raw = {get("eyeBlinkLeft"), get("eyeBlinkRight"), get("jawOpen"),
               .5*(get("mouthSmileLeft") + get("mouthSmileRight"))};
        gaze = {.5*(get("eyeLookOutLeft") - get("eyeLookInLeft") + get("eyeLookInRight") - get("eyeLookOutRight")),
                .5*(get("eyeLookUpLeft") + get("eyeLookUpRight") - get("eyeLookDownLeft") - get("eyeLookDownRight"))};
        features = {get("mouthFunnel"), get("mouthPucker"), .5*(get("mouthStretchLeft") + get("mouthStretchRight")),
                    get("mouthClose"), get("browInnerUp"), get("browOuterUpLeft"), get("browOuterUpRight"),
                    get("browDownLeft"), get("browDownRight"),
                    .5*std::max(get("eyeSquintLeft") + get("eyeSquintRight"), get("cheekSquintLeft") + get("cheekSquintRight")),
                    .5*(get("eyeWideLeft") + get("eyeWideRight"))};
        double x = face.matrix[3], z = -face.matrix[11];
        if (z > .01 && std::isfinite(x + z)) origin = {-x / z, std::log(z)};
    }
};

struct Guide {
    static constexpr Numbers<7> duration{3., 4., 2., 2., 4., 2.5, 3.5};
    int step = 0;
    Profile data;
    double elapsed = 0;
    optional<double> last;
    bool retry = false, closed = false;
    vector<Eyes> peaks;
    vector<Numbers<15>> samples;
    vector<Expression> expressions;

    void restart(bool again) {
        elapsed = 0;
        last.reset();
        closed = false;
        retry = again;
        samples.clear();
        expressions.clear();
        peaks.clear();
    }
    void advance() {
        ++step;
        restart(false);
    }
    bool neutral() {
        const auto mid = medians(samples);
        if (std::max(mid[0], mid[1]) > .52 || mid[2] > .20 || mid[3] > .55) return false;
        // Use one real rotation, closest to the elementwise median.
        double best = std::numeric_limits<double>::infinity();
        for (const auto& s : samples) {
            double sum = 0;
            for (int i = 6; i < 15; ++i) sum += (s[i]-mid[i])*(s[i]-mid[i]);
            if (sum < best) {
                best = sum;
                for (int r = 0; r < 3; ++r) std::copy_n(s.begin()+6+3*r, 3, data.head[r].begin());
            }
        }
        for (int i = 0; i < 4; ++i) {
            vector<double> noise;
            for (auto& s : samples) noise.push_back(std::abs(s[i] - mid[i]));
            data.floor[i] = mid[i] + std::min(i == 2 ? .035 : .08, 3*median(noise) + (i == 2 ? .008 : .025));
        }
        if (!expressions.empty()) {
            data.expressionFloor = medians(expressions);
            for (auto& x : *data.expressionFloor) x = unit(x);
        }
        data.gaze = {mid[4], mid[5]};
        return true;
    }
    bool finish() {
        if (step == 0) return neutral();
        if (step == 1) {
            if (peaks.size() < 3) return false;
            auto mid = medians(peaks);
            for (int i = 0; i < 2; ++i)
                data.peak[i] = data.floor[i] + .85*(mid[i] - data.floor[i]);
            return true;
        }
        vector<double> col;
        if (step == 2 || step == 3) {
            int i = step-2;
            for (auto& s : samples) if (s[i]-s[1-i] > .12) col.push_back(s[i]);
            double low = data.floor[i];
            if (col.size() < 2 || *std::max_element(col.begin(), col.end()) < low+.15) return false;
            double peak = low + .88*(percentile(col, .90)-low);
            data.peak[i] = .7*data.peak[i] + .3*peak;
            return true;
        }
        for (auto& s : samples) col.push_back(s[step == 6 ? 3 : 2]);
        if (step == 4) {
            data.speech = percentile(col, .82);
            return data.speech >= data.floor[2]+.015;
        }
        if (step == 5) {
            double low = data.floor[2], peak = percentile(col, .90);
            if (peak < low+.10) return false;
            data.peak[2] = peak;
            data.speech = std::min(data.speech, low + .75*(peak-low));
            return true;
        }
        data.peak[3] = percentile(col, .85);
        return data.peak[3] >= data.floor[3]+.07;
    }
    bool feed(double now, const Observation& f) {
        if (step == 0 && elapsed >= .35) expressions.push_back(f.features);
        if (last) elapsed += std::min(.1, now-*last);
        last = now;
        if (elapsed < .35) return false;
        if (step == 1) {
            double diff = std::min(f.raw[0]-data.floor[0], f.raw[1]-data.floor[1]);
            if (diff > .15 && !closed) {
                peaks.push_back({f.raw[0], f.raw[1]});
                closed = true;
            }
            if (closed) for (int i = 0; i < 2; ++i) peaks.back()[i] = std::max(peaks.back()[i], f.raw[i]);
            if (diff < .07) closed = false;
            if (elapsed >= duration[1] && peaks.size() < 3) {
                // Preserve completed blinks if a short one was missed.
                elapsed = duration[1];
                retry = true;
                return false;
            }
        } else {
            auto& row = samples.emplace_back();
            std::copy(f.raw.begin(), f.raw.end(), row.begin());
            std::copy(f.gaze.begin(), f.gaze.end(), row.begin()+4);
            for (int i = 0; i < 3; ++i) std::copy(f.head[i].begin(), f.head[i].end(), row.begin()+6+3*i);
        }
        if (elapsed < duration[step]) return false;
        if ((step != 1 && samples.size() < 10) || !finish()) restart(true);
        else if (step == 6) return true;
        else advance();
        return false;
    }
};

Values remap(const optional<Profile>& p, Values v, double gain) {
    auto curve = [gain](double jaw) { return gain*jaw / (1 + (gain-1)*jaw); };
    if (!p) {
        v[2] = curve(v[2]);
        return v;
    }
    for (int i = 0; i < 4; ++i) v[i] = unit((v[i]-p->floor[i]) / (p->peak[i]-p->floor[i]));
    const double knee = (p->speech-p->floor[2]) / (p->peak[2]-p->floor[2]);
    const double level = std::clamp(knee, .40, .65);
    auto [left, right, jaw, smile] = v;
    jaw = curve(jaw <= knee ? level*jaw/knee : level + (1-level)*(jaw-knee)/(1-knee));
    smile = std::min(1., std::pow(smile, .85)*(1 + .55*jaw));
    return {left*left*(3-2*left), right*right*(3-2*right), jaw, smile};
}

// Per-profile state. On a successful save/reset, all auto-centering windows
// restart together; cancelling or failing a calibration keeps the old windows.
struct Tracker {
    optional<Head> neutral;
    optional<Eyes> gazeCenter, origin;
    optional<Expression> center;
    vector<Eyes> gazeSamples;
    vector<Numbers<13>> studioSamples;

    explicit Tracker(const optional<Profile>& profile) {
        if (profile) {
            neutral = profile->head;
            gazeCenter = profile->gaze;
            center = profile->expressionFloor;
        }
    }

    Eyes gaze(int hz, const Observation& f, const Values& values) {
        if (std::max(values[0], values[1]) > .45) return {};
        if (!gazeCenter) {
            gazeSamples.push_back(f.gaze);
            if (int(gazeSamples.size()) >= std::max(5, rounded(hz*.45))) {
                gazeCenter = medians(gazeSamples);
                gazeSamples.clear();
            }
            return {};
        }
        return {axis(f.gaze[0]-(*gazeCenter)[0], .035, .42), axis(f.gaze[1]-(*gazeCenter)[1], .045, .36)};
    }

    Numbers<13> studio(int hz, const Observation& f, double yaw) {
        constexpr Expression dead{.035,.055,.025,.06,.055,.055,.055,.05,.05,.06,.045};
        constexpr Expression span{.38,.50,.21,.36,.46,.42,.42,.36,.36,.39,.32};
        if (!origin && f.origin) {
            auto& row = studioSamples.emplace_back();
            std::copy(f.origin->begin(), f.origin->end(), row.begin());
            std::copy(f.features.begin(), f.features.end(), row.begin()+2);
            if (int(studioSamples.size()) >= std::max(6, rounded(hz*.6))) {
                auto mid = medians(studioSamples);
                origin = {mid[0], mid[1]};
                if (!center) {
                    center.emplace();
                    for (int i = 0; i < 11; ++i) (*center)[i] = std::min(mid[i+2], .30);
                }
                studioSamples.clear();
            }
        }
        Numbers<13> result{};
        if (!center) return result;
        for (int i = 0; i < 11; ++i) result[i] = unit((f.features[i]-(*center)[i]-dead[i])/span[i]);
        if (origin && f.origin) {
            result[11] = axis((*f.origin)[0]-(*origin)[0], .017, .125);
            result[12] = axis((*origin)[1]-(*f.origin)[1], .045, .21) * unit((30-std::abs(yaw))/12);
        }
        return result;
    }

    Packet pose(int hz, const Observation& f, const Values& v, bool calibrated, bool legacy, bool noGaze, bool useStudio) {
        if (!neutral) neutral = f.head;
        auto r = [&](int i, int j) -> double {
            // A saved JSON neutral is double; the first live frame is float.
            return calibrated ? dot<double>(f.head[i], (*neutral)[j]) : dot<float>(f.head[i], (*neutral)[j]);
        };
        constexpr double toDegrees = 180. / std::numbers::pi;
        const double y = r(2,1), z = r(2,2);
        const double yaw = std::atan2(-r(2,0), std::hypot(y,z))*toDegrees;
        Packet packet;
        auto& p = packet.values;
        p[0] = float(std::atan2(y,z)*toDegrees);
        p[1] = float(-yaw);
        p[2] = float(std::atan2(r(1,0),r(0,0))*toDegrees);
        std::copy(v.begin(), v.end(), p.begin()+3);
        packet.count = legacy ? 7 : useStudio ? 22 : 9;
        if (!legacy && !noGaze) {
            const auto eyes = gaze(hz, f, v);
            std::copy(eyes.begin(), eyes.end(), p.begin()+7);
        }
        if (!legacy && useStudio) {
            const auto extra = studio(hz, f, yaw);
            std::copy(extra.begin(), extra.end(), p.begin()+9);
        }
        return packet;
    }
};

} // anonymous namespace

struct Mapping::State {
    int hz, level;
    fs::path path;
    bool useStudio, noGaze, legacy;
    std::function<void(const std::string&)> report;
    const char* status = "default";
    bool monitor = false, reporting = true;
    double nextReport = 0;
    optional<Profile> profile;
    optional<Guide> guide;
    Tracker tracker;

    State(int rate, int mouth, const fs::path& file, bool studio, bool disableGaze, bool oldProtocol,
          std::function<void(const std::string&)> callback)
        : hz(rate), level(mouth), path(file), useStudio(studio), noGaze(disableGaze), legacy(oldProtocol),
          report(std::move(callback)), tracker(profile) {
        if (path.empty()) return;
        std::error_code e;
        if (fs::exists(path, e)) {
            profile = loadProfile(path);
            tracker = Tracker(profile);
            status = profile ? "loaded" : "invalid";
        } else if (e) status = "invalid";
    }

    void command(char c) {
        nextReport = 0;
        if (c >= '0' && c <= '8') level = c - '0';
        else if (c == 'Q' || c == 'U') reporting = c == 'U';
        else if (c == 'M') monitor = true;
        else if (c == 'N' || c == 'X') {
            monitor = c == 'X';
            if (guide) {
                guide.reset();
                status = "cancelled";
            }
        } else if (c == 'C' && !path.empty()) {
            monitor = true;
            guide.emplace();
            status = "running";
        } else if (c == 'S' && guide && (guide->step == 2 || guide->step == 3)) {
            guide->advance();
        } else if (c == 'R' && !path.empty() && !guide) {
            bool removed = DeleteFileW(path.c_str());
            DWORD error = removed ? ERROR_SUCCESS : GetLastError();
            if (removed || error == ERROR_FILE_NOT_FOUND || error == ERROR_PATH_NOT_FOUND) {
                if (profile) {
                    profile.reset();
                    tracker = Tracker(profile);
                }
                status = "reset";
            } else status = "error";
        }
    }

    void feedback(double now, bool detected, bool received, const Values& v) {
        if (!reporting || path.empty() || now < nextReport || !report) return;
        int step = guide ? guide->step : -1;
        int left = guide ? int(std::ceil(Guide::duration[step]-guide->elapsed)) : 0;
        const auto& duration = Guide::duration;
        int progress = guide ? rounded((std::accumulate(duration.begin(), duration.begin()+step, 0.) + guide->elapsed)
                                      *100/std::accumulate(duration.begin(), duration.end(), 0.)) : 0;
        std::ostringstream line;
        line.imbue(std::locale::classic());
        line << "CAL " << status << ' ' << bool(profile) << ' ' << detected << ' ' << received
             << ' ' << step << ' ' << left << ' ' << progress << ' ' << (guide && guide->retry)
             << ' ' << (guide ? guide->peaks.size() : 0);
        for (double x : v) line << ' ' << rounded(100 * x);
        report(line.str());
        nextReport = now + (monitor ? .08 : .5);
    }

    Packet tick(double now, const Face* face, bool received) {
        optional<Observation> f;
        if (face) f.emplace(*face);
        if (guide) {
            if (!f || !received) guide->last.reset();
            else if (guide->feed(now, *f)) {
                if (saveProfile(path, guide->data)) {
                    profile = guide->data;
                    tracker = Tracker(profile);
                    status = "saved";
                } else status = "error";
                guide.reset();
                nextReport = 0;
            }
        }
        const Values raw = f ? f->raw : Values{};
        const Values v = remap(profile, raw, 1 + level*.5);
        feedback(now, bool(f), received, guide ? raw : v);
        if (!f) return {};
        return tracker.pose(hz, *f, v, bool(profile), legacy, noGaze, useStudio);
    }
};

Mapping::Mapping(int hz, int mouthLevel, const std::filesystem::path& profile,
                 bool studio, bool noGaze, bool legacy, std::function<void(const std::string&)> report)
    : state(std::make_unique<State>(hz, mouthLevel, profile, studio, noGaze, legacy, std::move(report))) {}
Mapping::~Mapping() = default;
void Mapping::command(char c) { state->command(c); }
Packet Mapping::tick(double nowSec, const Face* face, bool received) { return state->tick(nowSec, face, received); }
bool Mapping::calibrating() const { return state->guide.has_value(); }
bool Mapping::reporting() const { return state->reporting; }

} // namespace mylg
