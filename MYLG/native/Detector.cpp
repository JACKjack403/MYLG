#include "Detector.h"
#include <windows.h>
#include <bcrypt.h>
#include <cmath>
#include <fstream>
#include <stdexcept>

namespace mylg {
namespace fs = std::filesystem;
namespace {
// Match the MediaPipe Tasks 1.4.0 Windows x64 C API bundled with both
// backends. A different library MUST NOT be called with these definitions.
struct Base {
    const char* buffer; uint32_t bytes; const char* path;
    int fd, delegate, environment, system;
    const char *version, *ca, *app, *appVersion, *dispatch;
    int threads; bool xnn;
    const char *gpuCache, *gpuModels, *gpuToken;
    int backend;
    uintptr_t runtime, accelerator;
    void* context;
};
struct Options {
    Base base;
    int mode, faces;
    float detection, presence, tracking;
    bool blendshapes, pose;
    void (*callback)();
    void* user;
};
struct Category { int id; float score; const char *name, *display; };
struct Matrix { uint32_t rows, cols; const float* data; };
template<class T> struct List { const T* data; uint32_t count; };
struct Result {
    List<List<void>> landmarks;
    List<List<Category>> scores;
    List<Matrix> matrices;
};
static_assert(sizeof(Base)==144 && sizeof(Options)==184 && offsetof(Options, callback)==168);
static_assert(sizeof(Category)==24 && sizeof(Matrix)==16 && sizeof(Result)==48);

void require(bool ok, const char* why) {
    if (!ok) throw std::runtime_error(why);
}

// Hold the verified file open without write/delete sharing until the module
// is loaded or the model has been opened. No path search through cwd or PATH.
struct Verified {
    HANDLE file = INVALID_HANDLE_VALUE;
    Verified(const fs::path& path, const char* expected) {
        file = CreateFileW(path.c_str(), GENERIC_READ, FILE_SHARE_READ, nullptr,
                           OPEN_EXISTING, FILE_FLAG_SEQUENTIAL_SCAN, nullptr);
        require(file!=INVALID_HANDLE_VALUE, "missing model or MediaPipe library");
        BCRYPT_HASH_HANDLE hash{};
        BCRYPT_ALG_HANDLE algorithm{};
        bool ok = BCryptOpenAlgorithmProvider(&algorithm,BCRYPT_SHA256_ALGORITHM,nullptr,0)==0 &&
                  BCryptCreateHash(algorithm, &hash, nullptr, 0, nullptr, 0, 0)==0;
        BYTE block[65536], digest[32];
        while (ok) {
            DWORD n=0;
            if (!ReadFile(file,block,sizeof block,&n,nullptr)) { ok=false; break; }
            if (!n) break;
            ok = BCryptHashData(hash,block,n,0)==0;
        }
        ok = ok && BCryptFinishHash(hash,digest,sizeof digest,0)==0;
        if (hash) BCryptDestroyHash(hash);
        if (algorithm) BCryptCloseAlgorithmProvider(algorithm,0);
        constexpr char hex[]="0123456789abcdef";
        for (unsigned i=0; ok && i<32; ++i)
            ok=expected[2*i]==hex[digest[i]>>4] && expected[2*i+1]==hex[digest[i]&15];
        if (!ok) { CloseHandle(file); throw std::runtime_error("unverified MediaPipe ABI or face model"); }
    }
    ~Verified() { CloseHandle(file); }
};

struct Library {
    HMODULE module;
    explicit Library(const fs::path& tools) {
        fs::path env=tools.parent_path()/L".venv";
        if (fs::exists(env/L"Scripts/python312._pth")) env/=L"Scripts";
        const auto path=env/L"Lib/site-packages/mediapipe/tasks/c/libmediapipe.dll";
        Verified pin(path,"ac9d4a1fd9869dfce2d66ccca5bb6f658c0b66421d75a9226d8364c28021af3d");
        module=LoadLibraryExW(path.c_str(),nullptr,LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR|LOAD_LIBRARY_SEARCH_SYSTEM32);
        require(module,"cannot load MediaPipe");
    }
    ~Library() { FreeLibrary(module); }
    template<class Fn> Fn get(const char* name) {
        auto symbol=GetProcAddress(module,name);
        require(symbol,"missing MediaPipe export");
        return reinterpret_cast<Fn>(symbol);
    }
};

template<typename T, typename Release> struct Owned {
    T value{};
    Release release;
    ~Owned() { release(value); }
};
}

struct Detector::State {
    Library lib;
    using Image = int(*)(int,int,int,const unsigned char*,int,void**,char**);
    using Create = int(*)(const Options*,void**,char**);
    using Detect = int(*)(void*,void*,const void*,int64_t,Result*,char**);
    using Close = int(*)(void*,char**);
    Image image=lib.get<Image>("MpImageCreateFromUint8Data");
    Create create=lib.get<Create>("MpFaceLandmarkerCreate");
    Detect run=lib.get<Detect>("MpFaceLandmarkerDetectForVideo");
    Close close=lib.get<Close>("MpFaceLandmarkerClose");
    auto static constexpr blendCount=52u;
    void (*freeImage)(void*)=lib.get<void(*)(void*)>("MpImageFree");
    void (*freeResult)(Result*)=lib.get<void(*)(Result*)>("MpFaceLandmarkerCloseResult");
    void (*freeError)(char*)=lib.get<void(*)(char*)>("MpErrorFree");
    void* tracker=nullptr;
    void check(int status, char*& error) {
        if (error) { freeError(error); error=nullptr; }
        require(status==0,"MediaPipe Tasks call failed");
    }
    explicit State(const fs::path& tools) : lib(tools) {
        const auto model=tools/L"face_landmarker.task";
        Verified pin(model,"64184e229b263107bc2b804c6625db1341ff2bb731874b0bcc2fe6544e0bc9ff");
        Options o{};
        o.base.fd=-1;
        o.base.delegate=1;  // CPU, same default thread count as the Python binding
        o.base.system=3;    // Windows
        std::string path, data;
        if (model.native().find_first_not_of(L"abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789 :\\/-_.()") == std::wstring::npos) {
            path=model.string();
            o.base.path=path.c_str();
        } else {
            std::ifstream f(model,std::ios::binary);
            data.resize(fs::file_size(model));
            require(bool(f.read(data.data(),data.size())),"cannot read model");
            o.base.buffer=data.data();
            o.base.bytes=static_cast<uint32_t>(data.size());
        }
        o.mode=2; // VIDEO, one synchronous call per submitted timestamp
        o.faces=1;
        o.detection=o.presence=o.tracking=.5f;
        o.blendshapes=o.pose=true;
        char* error=nullptr;
        check(create(&o,&tracker,&error),error);
        require(tracker!=nullptr,"null face landmarker");
    }
    ~State() {
        char* error=nullptr;
        close(tracker,&error);
        if (error) freeError(error);
    }
};

Detector::Detector(const fs::path& tools) : impl(std::make_unique<State>(tools)) {}
Detector::~Detector()=default;

bool Detector::detect(const Frame& frame, int64_t timestamp, Face& face) {
    auto& api=*impl;
    require(frame.width>0 && frame.height>0 && frame.rgb.size()==size_t(frame.width)*frame.height*3
        && frame.rgb.size()<=INT_MAX, "invalid RGB frame");
    char* error=nullptr;
    void* ptr=nullptr;
    api.check(api.image(1,frame.width,frame.height,frame.rgb.data(),
                        static_cast<int>(frame.rgb.size()),&ptr,&error),error);
    Owned image{ptr,api.freeImage};
    Result r{};
    api.check(api.run(api.tracker,image.value,nullptr,timestamp,&r,&error),error);
    Owned result{&r,api.freeResult};
    if (!(r.landmarks.count || r.scores.count || r.matrices.count)) return false;
    require(r.landmarks.count==1 && r.scores.count==1 && r.matrices.count==1 &&
        r.landmarks.data && r.scores.data && r.matrices.data,
        "unexpected face result");
    const auto& scores=r.scores.data[0];
    const auto& m=r.matrices.data[0];
    require(r.landmarks.data[0].count==478 && scores.count==State::blendCount && scores.data &&
        m.rows==4 && m.cols==4 && m.data, "unexpected face dimensions");
    for (int i=0;i<4;++i) for (int j=0;j<4;++j) {
        // MpMatrix is column major. Python exposes its transpose as a 4x4 array.
        float value=m.data[j*4+i];
        if (i<3 && j<3 && !std::isfinite(value)) return false;
        face.matrix[4*i+j]=value;
    }
    for (unsigned i=0;i<scores.count;++i) {
        const Category& c=scores.data[i];
        if (!c.name || !std::isfinite(c.score)) return false;
        face.scores[c.name]=c.score;
    }
    require(face.scores.size()==State::blendCount,"unexpected face labels");
    return true;
}
}
