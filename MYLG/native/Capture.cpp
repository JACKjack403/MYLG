// Native MYLG camera sender. No CPython interpreter or cv2 in this process.
#include <winsock2.h>
#include <windows.h>
#include <objbase.h>
#include "Detector.h"
#include <algorithm>
#include <atomic>
#include <cmath>
#include <cstdio>
#include <cstring>
#include <iostream>
#include <mutex>
#include <sstream>
#include <stdexcept>
#include <thread>

namespace mylg {
namespace fs = std::filesystem;
namespace {
struct Options {
    int camera=0, hz=15, port=39540, level=4;
    bool studio=false, noGaze=false, legacy=false, pipe=false;
    bool fixedClock=false, trace=false;
    HWND window=nullptr;
    fs::path video, profile;
    std::vector<DWORD> watches;
};

Options parse(int argc,wchar_t** argv) {
    Options o;
    bool camera=false;
    for (int i=1; i<argc; ++i) {
        std::wstring_view arg=argv[i];
        auto value=[&]() -> const wchar_t* {
            if (++i>=argc || !*argv[i]) throw std::runtime_error("missing option value");
            return argv[i];
        };
        auto number=[&](uint64_t min, uint64_t max) {
            const wchar_t* text=value();
            wchar_t* end;
            errno=0;
            uint64_t n=wcstoull(text,&end,10);
            if (errno || *end || *text==L'-' || n<min || n>max) throw std::runtime_error("invalid integer option");
            return n;
        };
        if (arg==L"--camera") { o.camera=int(number(0,INT_MAX)); camera=true; }
        else if (arg==L"--video") o.video=fs::absolute(value());
        else if (arg==L"--port") o.port=int(number(1,65535));
        else if (arg==L"--profile") o.profile=fs::absolute(value());
        else if (arg==L"--mouth-level") o.level=int(number(0,8));
        else if (arg==L"--hz") o.hz=int(number(15,60));
        else if (arg==L"--watch-pid") o.watches.push_back(DWORD(number(1,MAXDWORD)));
        else if (arg==L"--preview-window") o.window=reinterpret_cast<HWND>(number(1,UINTPTR_MAX));
        else if (arg==L"--stop-on-eof") o.pipe=true;
        else if (arg==L"--studio") o.studio=true;
        else if (arg==L"--no-gaze") o.noGaze=true;
        else if (arg==L"--legacy") o.legacy=true;
        else if (arg==L"--fixed-clock") o.fixedClock=true;
        else if (arg==L"--trace") o.trace=true;
        else throw std::runtime_error("unknown capture option");
    }
    if (o.hz!=15 && o.hz!=20 && o.hz!=30 && o.hz!=60) throw std::runtime_error("invalid capture rate");
    if (camera && !o.video.empty()) throw std::runtime_error("select either camera or video");
    if (o.video.empty() && (o.fixedClock || o.trace)) throw std::runtime_error("diagnostic options require replay");
    if (o.watches.size()>MAXIMUM_WAIT_OBJECTS) throw std::runtime_error("too many watches");
    return o;
}

fs::path toolsDir() {
    wchar_t path[32768];
    DWORD n=GetModuleFileNameW(nullptr,path,32768);
    if (!n || n==32768) throw std::runtime_error("unknown program location");
    return fs::path(path).parent_path();
}

double seconds() {
    static const double freq=[] { LARGE_INTEGER v; QueryPerformanceFrequency(&v); return double(v.QuadPart); }();
    LARGE_INTEGER t; QueryPerformanceCounter(&t);
    return double(t.QuadPart)/freq;
}

double cpu() {
    FILETIME created,exited,kernel,user;
    if (!GetProcessTimes(GetCurrentProcess(),&created,&exited,&kernel,&user)) return 0;
    auto sec=[](FILETIME t){ return (double(t.dwHighDateTime)*4294967296.+t.dwLowDateTime)*1e-7; };
    return sec(kernel)+sec(user);
}

// Handles are process-local. A closed pipe or dead owner must also release a
// camera whose driver is blocked in a callback. Only the capture thread owns
// the preview, tracker, socket, settings and calibration files.
struct Control {
    HANDLE stop=CreateEventW(nullptr,TRUE,FALSE,nullptr);
    std::atomic<bool> stopping{false};
    std::mutex lock;
    std::string pending;
    ~Control() { if (stop) CloseHandle(stop); }
    // Camera frames only read an in-memory flag. A file replay can be
    // asleep in a wait and is interrupted by the same cancellation.
    bool stopped() const { return stopping.load(std::memory_order_relaxed); }
    void cancel() {
        stopping.store(true,std::memory_order_relaxed);
        SetEvent(stop);
    }
    void requestStop() {
        cancel();
        Sleep(2000);
        // Last resort if the driver did not return for a graceful shutdown.
        TerminateProcess(GetCurrentProcess(),0);
    }
    void dispatch(Preview& preview, Mapping& map) {
        std::string commands;
        { std::lock_guard guard(lock); commands.swap(pending); }
        for (char c:commands) {
            if (c=='P' || c=='H') preview.show(c=='P');
            else map.command(c);
        }
    }
};

std::shared_ptr<Control> monitor(const Options& o) {
    auto control=std::make_shared<Control>();
    if (!control->stop) throw std::runtime_error("cannot create stop signal");
    if (!o.watches.empty()) {
        std::vector<HANDLE> watches;
        for (auto pid:o.watches) {
            HANDLE proc=OpenProcess(SYNCHRONIZE,FALSE,pid);
            if (!proc) {
                for (HANDLE h:watches) CloseHandle(h);
                control->cancel();
                return control;
            }
            watches.push_back(proc);
        }
        std::thread([control,watches] {
            WaitForMultipleObjects(DWORD(watches.size()),watches.data(),FALSE,INFINITE);
            for (HANDLE h:watches) CloseHandle(h);
            control->requestStop();
        }).detach();
    }
    if (o.pipe) std::thread([control] {
        HANDLE input=GetStdHandle(STD_INPUT_HANDLE);
        char buf[128]; DWORD n;
        while (ReadFile(input,buf,sizeof buf,&n,nullptr) && n) {
            std::lock_guard guard(control->lock);
            control->pending.append(buf,n);
        }
        control->requestStop();
    }).detach();
    return control;
}

struct Pacer {
    HANDLE timer=CreateWaitableTimerExW(nullptr,nullptr,0x2,TIMER_ALL_ACCESS); // high resolution
    Pacer() {
        if (!timer) timer=CreateWaitableTimerW(nullptr,FALSE,nullptr);
        if (!timer) throw std::runtime_error("timer unavailable");
    }
    ~Pacer() { CloseHandle(timer); }
    void until(double due, HANDLE stop) {
        double delay=due-seconds();
        if (delay<=0) return;
        LARGE_INTEGER relative;
        relative.QuadPart=-std::max<LONGLONG>(1,LONGLONG(delay*1e7));
        HANDLE handles[]={stop,timer};
        if (!SetWaitableTimer(timer,&relative,0,nullptr,nullptr,FALSE) ||
                WaitForMultipleObjects(2,handles,FALSE,INFINITE)==WAIT_FAILED)
            throw std::runtime_error("timer failed");
    }
};

struct Sender {
    SOCKET fd;
    sockaddr_in dest{};
    double receipt=-1e10;
    explicit Sender(const Options& o) {
        fd=socket(AF_INET,SOCK_DGRAM,0);
        if (fd==INVALID_SOCKET) throw std::runtime_error("cannot create tracker socket");
        dest.sin_family=AF_INET;
        dest.sin_addr.s_addr=htonl(INADDR_LOOPBACK);
        if (!o.profile.empty()) {
            u_long async=1;
            if (bind(fd,reinterpret_cast<sockaddr*>(&dest),sizeof dest) || ioctlsocket(fd,FIONBIO,&async)) {
                closesocket(fd);
                throw std::runtime_error("cannot bind tracker feedback");
            }
        }
        dest.sin_port=htons(static_cast<u_short>(o.port));
    }
    ~Sender() { closesocket(fd); }
    bool feedback(double now) {
        char ack[32];
        for (int i=0;i<8;++i) {
            sockaddr_in from{};
            int len=sizeof from;
            int got=recvfrom(fd,ack,sizeof ack,0,reinterpret_cast<sockaddr*>(&from),&len);
            if (got==SOCKET_ERROR) {
                if (WSAGetLastError()==WSAECONNRESET) receipt=-1e10;
                break;
            }
            if (got==3 && !memcmp(ack,"OC1",3) && from.sin_addr.s_addr==dest.sin_addr.s_addr &&
                    from.sin_port==dest.sin_port) receipt=now;
        }
        return now-receipt<.45;
    }
    void send(const Packet& p) const {
        const int n=p.count*int(sizeof(float));
        if (sendto(fd,reinterpret_cast<const char*>(p.values.data()),n,0,
                   reinterpret_cast<const sockaddr*>(&dest),sizeof dest)!=n && WSAGetLastError()!=WSAECONNRESET)
            throw std::runtime_error("cannot send tracking data");
    }
};

struct WindowStats {
    double reportAt=3;
    int recent=0;
    std::array<float,7> lo{},hi{};
    void add(const Packet& p) {
        for (int i=0;i<7;++i) {
            float v=p.values[i];
            lo[i]=recent ? std::min(lo[i],v) : v;
            hi[i]=recent ? std::max(hi[i],v) : v;
        }
        ++recent;
    }
    void input(Preview& preview, const Frame& f) {
        double sum=0, squares=0;
        for (double v:f.rgb) { sum+=v; squares+=v*v; }
        double mean=sum/f.rgb.size();
        char buf[160];
        snprintf(buf,sizeof buf,"Input (%d, %d, 3) brightness=%.1f contrast=%.1f",
            f.height,f.width,mean,std::sqrt(std::max(0.,squares/f.rgb.size()-mean*mean)));
        preview.report(buf);
    }
    void report(Preview& preview, double t, int frames, int sent) {
        if (t<reportAt) return;
        std::ostringstream line;
        line.precision(2); line<<std::fixed<<t<<"s frames="<<frames<<" tracked="<<sent<<" recent="<<recent;
        if (recent) {
            line<<" min="; for (auto x:lo) line<<x<<" ";
            line<<"max="; for (auto x:hi) line<<x<<" ";
        }
        preview.report(line.str());
        recent=0; reportAt=t+3;
    }
};

struct Timing { double start,ready,done; int64_t stamp; bool detected, sent; };
void capture(const Options& o,const std::shared_ptr<Control>& ctl) {
    if (ctl->stopped()) return;
    const bool replay=!o.video.empty();
    Preview preview;
    Mapping map(o.hz,o.level,o.profile,o.studio,o.noGaze,o.legacy,
        [&](const std::string& line){ preview.report(line); });
    if (o.window && !IsWindow(o.window)) throw std::runtime_error("preview is unavailable");
    Detector detector(toolsDir());
    if (ctl->stopped()) return;
    Sender udp(o);
    // A real camera wakes the consumer on delivery. Only files need a
    // synthetic clock. Never arm a second timer for the same camera frame.
    std::unique_ptr<Pacer> pacer;
    if (replay && !o.fixedClock) pacer=std::make_unique<Pacer>();
    Video video(o.camera,o.hz,o.video);
    if (!replay) preview.report("Camera active. Face forward for calibration. Ctrl+C to stop.");
    preview.report("Target="+std::to_string(o.hz)+"Hz");
    // A delivery can wake us while a game thread is runnable. Let Windows
    // schedule inference at its base priority instead of boosting each wake.
    // Leave the DirectShow producer, preview and control threads alone.
    auto enabled=[](const wchar_t* key,const wchar_t* value) {
        const wchar_t* flag=_wgetenv(key);
        return flag && std::wstring_view(flag)==value;
    };
    if (!o.window && !o.fixedClock && !enabled(L"MYLG_GAME_PRIORITY",L"0") &&
        !enabled(L"MYLG_GAME_PRIORITY",L"gpu") && !enabled(L"MYLG_ORIGINAL_RENDER",L"1"))
        SetThreadPriorityBoost(GetCurrentThread(),TRUE);
    Frame frame,empty;
    Face face;
    face.scores.reserve(52);
    WindowStats window;
    int frames=0,sent=0;
    int64_t last=-1;
    bool tracking=false;
    std::vector<double> inference;
    std::vector<Timing> trace;
    double start=seconds(),due=start,nextStatus=0,retryAt=0,cpuStart=cpu();
    while (!ctl->stopped()) {
        if (o.window) {
            const double t=seconds()-start;
            if (!IsWindow(o.window) || t>=90) {
                preview.report("Preview ended. frames="+std::to_string(frames)+", tracked="+std::to_string(sent));
                return;
            }
            window.report(preview,t,frames,sent);
        }
        if (pacer) pacer->until(due,ctl->stop);
        if (ctl->stopped()) return;
        const double begin=seconds();
        if (pacer) due=std::max(due+1./o.hz,begin+.5/o.hz);
        if (!video.read(frame)) {
            if (!replay || !frames) throw std::runtime_error("no video input");
            break;
        }
        const double ready=seconds();
        const int64_t fixed=std::llround(1000.*frames/o.hz);
        ++frames;
        if (ctl->stopped()) return;
        if (o.window && frames==1) window.input(preview,frame);
        const double before=o.fixedClock ? (fixed+.1)/1000. : ready-start;
        const bool reuse=before<retryAt && !map.calibrating() && empty.width==frame.width &&
            empty.height==frame.height && empty.rgb==frame.rgb;
        bool found=false;
        if (!reuse) {
            last=std::max<int64_t>(last+1,o.fixedClock ? fixed : int64_t(1000*before));
            found=detector.detect(frame,last,face);
            if (!tracking && !found) {
                empty=frame;
                retryAt=before+.25;
            } else retryAt=0;
            tracking=found;
        }
        double now=o.fixedClock ? before : seconds()-start;
        if (ctl->stopped()) return;
        ctl->dispatch(preview,map);
        bool received=!o.profile.empty() && udp.feedback(now);
        Packet result=map.tick(now,found ? &face : nullptr,received);
        if (replay && !reuse) inference.push_back((seconds()-ready)*1000);
        if (ctl->stopped()) return;
        if (result.count) {
            udp.send(result);
            ++sent;
            if (o.window) window.add(result);
        }
        if (o.trace) trace.push_back({begin,frame.bgrReady ? frame.bgrReady : ready,
                                      seconds(),last,!reuse,result.count!=0});
        preview.submit(now,frame);
        if (!map.reporting()) nextStatus=0;
        else if (!o.watches.empty() && now>=nextStatus) {
            int rate=int(std::nearbyint(frames/std::max(.001,now+1./o.hz)));
            preview.report("INPUT "+std::to_string(rate)+(found ? " 1" : " 0"));
            nextStatus=now+.35;
        }
    }
    if (!replay || ctl->stopped()) return;
    const double elapsed=seconds()-start;
    char line[196];
    snprintf(line,sizeof line,"Frames=%d, sent=%d, elapsed=%.2fs, rate=%.2fHz",frames,sent,elapsed,frames/elapsed);
    preview.report(line);
    snprintf(line,sizeof line,"CPU seconds=%.2f",cpu()-cpuStart);
    preview.report(line);
    if (!inference.empty()) {
        std::sort(inference.begin(),inference.end());
        auto percentile=[&](double f){
            double x=f*(inference.size()-1);
            auto i=size_t(x);
            return inference[i]+(x-i)*(inference[size_t(std::ceil(x))]-inference[i]);
        };
        snprintf(line,sizeof line,"Inference p50/p95 ms: [%.2f %.2f]",percentile(.5),percentile(.95));
        preview.report(line);
    }
    // Replay only. Emit timings after measurement. Never record faces, images
    // or calibration data. No extensions to the UDP packet or camera path.
    preview.finish();
    for (const auto& t:trace)
        std::printf("TRACE %.9f %.9f %.9f %lld %d %d\n",t.start,t.ready,t.done,
                    static_cast<long long>(t.stamp),int(t.detected),int(t.sent));
}
}
}

int wmain(int argc,wchar_t** argv) {
    SetErrorMode(SEM_FAILCRITICALERRORS|SEM_NOGPFAULTERRORBOX);
    std::shared_ptr<mylg::Control> ctl;
    try {
        if (argc==2 && std::wstring_view(argv[1])==L"--help") {
            std::puts("MYLG Capture 1.4.8 [--camera INDEX | --video FILE] [--hz 15|20|30|60] [--port N]\n"
                      "  [--profile FILE] [--mouth-level 0..8] [--studio] [--no-gaze] [--legacy]\n"
                      "  [--watch-pid PID]... [--stop-on-eof] [--preview-window HWND]\n"
                      "  Replay diagnostics only: [--trace] [--fixed-clock]");
            return 0;
        }
        auto opt=mylg::parse(argc,argv);
        ctl=mylg::monitor(opt);
        WSADATA info;
        if (WSAStartup(MAKEWORD(2,2),&info)!=0) throw std::runtime_error("Winsock unavailable");
        if (FAILED(CoInitializeEx(nullptr,COINIT_MULTITHREADED))) throw std::runtime_error("COM unavailable");
        mylg::capture(opt,ctl);
        CoUninitialize();
        WSACleanup();
        return 0;
    } catch (const std::exception& e) {
        if (ctl && ctl->stopped()) return 0;
        std::fprintf(stderr,"MYLG native capture: %s\n",e.what());
        return 42; // launcher may start the unmodified Python sender once
    }
}
