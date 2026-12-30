// Records the picture and the sound of a game on Windows. VPX Studio starts this program beside Visual Pinball and talks
// to it in lines of text:
//   vpxstudio-record.exe PROGRAM KEY LINES QUALITY
//     PROGRAM  the game's own file, to find its process by      KEY      the number the key has on every USB keyboard
//     LINES    the most lines the picture may have              QUALITY  0 for high, 1 for smaller files
//   it is told:  start<tab>FILE | stop       (the end of the input ends the recording and the program)
//   it tells:    ready | key | started | stopped | saved<tab>FILE | failed<tab>TEXT | note<tab>TEXT
#define NOMINMAX
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <initguid.h>
#include <d3d11_4.h>
#include <dwmapi.h>
#include <dxgi1_6.h>
#include <inspectable.h>
#include <mfapi.h>
#include <mferror.h>
#include <mfidl.h>
#include <mfreadwrite.h>
#include <mmdeviceapi.h>
#include <roapi.h>
#include <tlhelp32.h>
#include <winstring.h>

// After the others, because older versions of the headers clash otherwise.
#include <audioclient.h>

#include <algorithm>
#include <atomic>
#include <cstdint>
#include <cstdio>
#include <memory>
#include <mutex>
#include <string>
#include <thread>
#include <vector>

// ---- What Windows calls these things. Only what is used here, so that any version of the headers will do.
// They can't be in the unnamed namespace: the compiler would conclude that nothing implements them.

// From codecapi.h, which can't be included with every version of the headers.
constexpr GUID RateControlMode{0x1c0608e9, 0x370c, 0x4710, {0x8a, 0x58, 0xcb, 0x61, 0x81, 0xc4, 0x24, 0x23}};
constexpr GUID MeanBitRate{0xf7222374, 0x2144, 0x4815, {0xb5, 0x50, 0xa3, 0x7f, 0x8e, 0x12, 0xee, 0x52}};
constexpr GUID GroupSize{0x95f31b26, 0x95a4, 0x41aa, {0x93, 0x03, 0x24, 0x6a, 0x7f, 0xc6, 0xee, 0xf1}};
constexpr UINT32 VariableRate = 2, HighProfile = 100;

struct SizeInt32 { INT32 Width, Height; };
struct EventToken { INT64 value; };

MIDL_INTERFACE("a37624ab-8d5f-4650-9d3e-9eae3d9bc670") IWinDevice : public IInspectable { virtual HRESULT STDMETHODCALLTYPE Trim() = 0; };
MIDL_INTERFACE("a9b3d012-3df2-4ee3-b8d1-8695f457d3c1") IDxgiAccess : public IUnknown { virtual HRESULT STDMETHODCALLTYPE GetInterface(REFIID, void**) = 0; };
MIDL_INTERFACE("30d5a829-7fa4-4026-83bb-d75bae4ea99e") IWinClosable : public IInspectable { virtual HRESULT STDMETHODCALLTYPE Close() = 0; };
MIDL_INTERFACE("79c3f95b-31f7-4ec2-a464-632ef5d30760") ICaptureItem : public IInspectable
{
    virtual HRESULT STDMETHODCALLTYPE get_DisplayName(HSTRING*) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_Size(SizeInt32*) = 0;
    virtual HRESULT STDMETHODCALLTYPE add_Closed(IUnknown*, EventToken*) = 0;
    virtual HRESULT STDMETHODCALLTYPE remove_Closed(EventToken) = 0;
};
MIDL_INTERFACE("3628e81b-3cac-4c60-b7f4-23ce0e0c3356") ICaptureItemInterop : public IUnknown
{
    virtual HRESULT STDMETHODCALLTYPE CreateForWindow(HWND, REFIID, void**) = 0;
    virtual HRESULT STDMETHODCALLTYPE CreateForMonitor(HMONITOR, REFIID, void**) = 0;
};
MIDL_INTERFACE("fa50c623-38da-4b32-acf3-fa9734ad800e") ICaptureFrame : public IInspectable
{
    virtual HRESULT STDMETHODCALLTYPE get_Surface(IInspectable**) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_SystemRelativeTime(INT64*) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_ContentSize(SizeInt32*) = 0;
};
MIDL_INTERFACE("814e42a9-f70f-4ad7-939b-fddcc6eb880d") ICaptureSession : public IInspectable { virtual HRESULT STDMETHODCALLTYPE StartCapture() = 0; };
MIDL_INTERFACE("2c39ae40-7d2e-5044-804e-8b6799d4cf9e") ICaptureSession2 : public IInspectable
{
    virtual HRESULT STDMETHODCALLTYPE get_IsCursorCaptureEnabled(boolean*) = 0;
    virtual HRESULT STDMETHODCALLTYPE put_IsCursorCaptureEnabled(boolean) = 0;
};
MIDL_INTERFACE("f2cdd966-22ae-5ea1-9596-3a289344c3be") ICaptureSession3 : public IInspectable
{
    virtual HRESULT STDMETHODCALLTYPE get_IsBorderRequired(boolean*) = 0;
    virtual HRESULT STDMETHODCALLTYPE put_IsBorderRequired(boolean) = 0;
};
struct ICapturePool;
MIDL_INTERFACE("51a947f7-79cf-5a3e-a3a5-1289cfa6dfe8") IFrameArrived : public IUnknown { virtual HRESULT STDMETHODCALLTYPE Invoke(ICapturePool*, IInspectable*) = 0; };
MIDL_INTERFACE("24eb6d22-1975-422e-82e7-780dbd8ddf24") ICapturePool : public IInspectable
{
    virtual HRESULT STDMETHODCALLTYPE Recreate(IWinDevice*, INT32, INT32, SizeInt32) = 0;
    virtual HRESULT STDMETHODCALLTYPE TryGetNextFrame(ICaptureFrame**) = 0;
    virtual HRESULT STDMETHODCALLTYPE add_FrameArrived(IFrameArrived*, EventToken*) = 0;
    virtual HRESULT STDMETHODCALLTYPE remove_FrameArrived(EventToken) = 0;
    virtual HRESULT STDMETHODCALLTYPE CreateCaptureSession(ICaptureItem*, ICaptureSession**) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_DispatcherQueue(IInspectable**) = 0;
};
MIDL_INTERFACE("589b103f-6bbc-5df5-a991-02e28b3b66d5") ICapturePoolStatics2 : public IInspectable { virtual HRESULT STDMETHODCALLTYPE CreateFreeThreaded(IWinDevice*, INT32, INT32, SizeInt32, ICapturePool**) = 0; };
MIDL_INTERFACE("94ea2b94-e9cc-49e0-c0ff-ee64ca8f5b90") IAgile : public IUnknown {};

MIDL_INTERFACE("72a22d78-cde4-431d-b8cc-843a71199b6d") ISoundOperation : public IUnknown { virtual HRESULT STDMETHODCALLTYPE GetActivateResult(HRESULT*, IUnknown**) = 0; };
MIDL_INTERFACE("41d949ab-9862-444a-80f6-c261334da5eb") ISoundHandler : public IUnknown { virtual HRESULT STDMETHODCALLTYPE ActivateCompleted(ISoundOperation*) = 0; };
// AUDIOCLIENT_ACTIVATION_PARAMS for the sound of one process and those it started.
struct LoopbackOf { INT32 kind; DWORD process; INT32 mode; };

#define OWN_UUID(type, a, b, c, d0, d1, d2, d3, d4, d5, d6, d7) __CRT_UUID_DECL(type, a, b, c, d0, d1, d2, d3, d4, d5, d6, d7)
OWN_UUID(IWinDevice, 0xa37624ab, 0x8d5f, 0x4650, 0x9d, 0x3e, 0x9e, 0xae, 0x3d, 0x9b, 0xc6, 0x70)
OWN_UUID(IDxgiAccess, 0xa9b3d012, 0x3df2, 0x4ee3, 0xb8, 0xd1, 0x86, 0x95, 0xf4, 0x57, 0xd3, 0xc1)
OWN_UUID(IWinClosable, 0x30d5a829, 0x7fa4, 0x4026, 0x83, 0xbb, 0xd7, 0x5b, 0xae, 0x4e, 0xa9, 0x9e)
OWN_UUID(ICaptureItem, 0x79c3f95b, 0x31f7, 0x4ec2, 0xa4, 0x64, 0x63, 0x2e, 0xf5, 0xd3, 0x07, 0x60)
OWN_UUID(ICaptureItemInterop, 0x3628e81b, 0x3cac, 0x4c60, 0xb7, 0xf4, 0x23, 0xce, 0x0e, 0x0c, 0x33, 0x56)
OWN_UUID(ICaptureSession2, 0x2c39ae40, 0x7d2e, 0x5044, 0x80, 0x4e, 0x8b, 0x67, 0x99, 0xd4, 0xcf, 0x9e)
OWN_UUID(ICaptureSession3, 0xf2cdd966, 0x22ae, 0x5ea1, 0x95, 0x96, 0x3a, 0x28, 0x93, 0x44, 0xc3, 0xbe)
OWN_UUID(IFrameArrived, 0x51a947f7, 0x79cf, 0x5a3e, 0xa3, 0xa5, 0x12, 0x89, 0xcf, 0xa6, 0xdf, 0xe8)
OWN_UUID(ICapturePoolStatics2, 0x589b103f, 0x6bbc, 0x5df5, 0xa9, 0x91, 0x02, 0xe2, 0x8b, 0x3b, 0x66, 0xd5)
OWN_UUID(IAgile, 0x94ea2b94, 0xe9cc, 0x49e0, 0xc0, 0xff, 0xee, 0x64, 0xca, 0x8f, 0x5b, 0x90)
OWN_UUID(ISoundHandler, 0x41d949ab, 0x9862, 0x444a, 0x80, 0xf6, 0xc2, 0x61, 0x33, 0x4d, 0xa5, 0xeb)

namespace
{
constexpr int Rate = 60, SoundRate = 48000, SoundFrame = 4, Pictures = 3, WidestPicture = 4096, TallestPicture = 2304;

// ---- Small helpers

template <typename T> class Com
{
public:
    Com() = default;
    Com(const Com& other) : _it(other._it) { if (_it) _it->AddRef(); }
    Com(Com&& other) noexcept : _it(other._it) { other._it = nullptr; }
    ~Com() { Clear(); }
    Com& operator=(Com other) noexcept { std::swap(_it, other._it); return *this; }
    void Clear() { if (T* it = _it) { _it = nullptr; it->Release(); } }
    T** Put() { Clear(); return &_it; }
    void** PutVoid() { return reinterpret_cast<void**>(Put()); }
    T* Get() const { return _it; }
    T* operator->() const { return _it; }
    explicit operator bool() const { return _it != nullptr; }
    template <typename U> Com<U> As() const { Com<U> to; if (_it) _it->QueryInterface(__uuidof(U), to.PutVoid()); return to; }

private:
    T* _it = nullptr;
};

/// What went wrong, in words for the log. The player gets something shorter.
struct Failure { std::string what; };

void Check(HRESULT result, const char* what)
{
    if (FAILED(result))
    {
        char text[200];
        snprintf(text, sizeof text, "%s failed (0x%08lX).", what, static_cast<unsigned long>(result));
        throw Failure{text};
    }
}

std::string Utf8(const std::wstring& text)
{
    std::string to(WideCharToMultiByte(CP_UTF8, 0, text.data(), static_cast<int>(text.size()), nullptr, 0, nullptr, nullptr), 0);
    WideCharToMultiByte(CP_UTF8, 0, text.data(), static_cast<int>(text.size()), to.data(), static_cast<int>(to.size()), nullptr, nullptr);
    return to;
}

std::wstring Wide(const std::string& text)
{
    std::wstring to(MultiByteToWideChar(CP_UTF8, 0, text.data(), static_cast<int>(text.size()), nullptr, 0), 0);
    MultiByteToWideChar(CP_UTF8, 0, text.data(), static_cast<int>(text.size()), to.data(), static_cast<int>(to.size()));
    return to;
}

void Tell(const std::string& line)
{
    static std::mutex gate;
    std::lock_guard lock(gate);
    DWORD written;
    const std::string all = line + "\n";
    WriteFile(GetStdHandle(STD_OUTPUT_HANDLE), all.data(), static_cast<DWORD>(all.size()), &written, nullptr);
}

void Note(const std::string& text) { Tell("note\t" + text); }

/// The time in units of 100 ns.
int64_t Now()
{
    static const int64_t frequency = [] { LARGE_INTEGER f; QueryPerformanceFrequency(&f); return f.QuadPart; }();
    LARGE_INTEGER now;
    QueryPerformanceCounter(&now);
    return now.QuadPart / frequency * 10'000'000 + now.QuadPart % frequency * 10'000'000 / frequency;
}

template <typename F> F Load(const wchar_t* library, const char* name)
{
    HMODULE module = LoadLibraryExW(library, nullptr, LOAD_LIBRARY_SEARCH_SYSTEM32);
    return module ? reinterpret_cast<F>(reinterpret_cast<void*>(GetProcAddress(module, name))) : nullptr;
}

template <typename T> Com<T> Factory(const wchar_t* name)
{
    HSTRING text = nullptr;
    Check(WindowsCreateString(name, static_cast<UINT32>(wcslen(name)), &text), "WindowsCreateString");
    Com<T> factory;
    const HRESULT result = RoGetActivationFactory(text, __uuidof(T), factory.PutVoid());
    WindowsDeleteString(text);
    Check(result, "Finding the screen capture of Windows");
    return factory;
}

/// Media Foundation, which some editions of Windows don't have. So it is only looked for when it is needed.
struct Media
{
    decltype(&MFStartup) Startup = Load<decltype(&MFStartup)>(L"mfplat.dll", "MFStartup");
    decltype(&MFShutdown) Shutdown = Load<decltype(&MFShutdown)>(L"mfplat.dll", "MFShutdown");
    decltype(&MFCreateMediaType) CreateType = Load<decltype(&MFCreateMediaType)>(L"mfplat.dll", "MFCreateMediaType");
    decltype(&MFCreateAttributes) CreateAttributes = Load<decltype(&MFCreateAttributes)>(L"mfplat.dll", "MFCreateAttributes");
    decltype(&MFCreateSample) CreateSample = Load<decltype(&MFCreateSample)>(L"mfplat.dll", "MFCreateSample");
    decltype(&MFCreateMemoryBuffer) CreateBuffer = Load<decltype(&MFCreateMemoryBuffer)>(L"mfplat.dll", "MFCreateMemoryBuffer");
    decltype(&MFCreateSinkWriterFromURL) CreateWriter = Load<decltype(&MFCreateSinkWriterFromURL)>(L"mfreadwrite.dll", "MFCreateSinkWriterFromURL");
    bool IsThere() const { return Startup && Shutdown && CreateType && CreateAttributes && CreateSample && CreateBuffer && CreateWriter; }
};

// ---- The picture

// Turns the window's picture into NV12 (BT.709, limited range), like nv12.comp does on Linux.
const char Shader[] = R"(
cbuffer Size : register(b0) { uint width, height, isHdr; float white; float4 box; float2 from, size; };
Texture2D<float4> picture : register(t0);
SamplerState smooth_ : register(s0);
RWByteAddressBuffer planes : register(u0);

// Everything up to three quarters of white stays as it is, and what is brighter is fitted in above it without changing its color.
float3 Ordinary(float3 c)
{
    if (isHdr == 0) return c;
    const float knee = 0.75, peak = max(1000.0 / white, 1.5);
    c = max(c * 80.0 / white, 0.0);
    float most = max(c.r, max(c.g, c.b));
    if (most > knee)
    {
        float x = (min(most, peak) - knee) / (1.0 - knee), end = (peak - knee) / (1.0 - knee);
        c *= (knee + (1.0 - knee) * x * (1.0 + x / (end * end)) / (1.0 + x)) / most;
    }
    return saturate(lerp(1.055 * pow(max(c, 1e-6), 1.0 / 2.4) - 0.055, c * 12.92, step(c, 0.0031308)));
}

float3 At(uint2 at)
{
    float2 p = (float2(at) + 0.5 - box.xy) / box.zw;
    return any(p < 0.0) || any(p > 1.0) ? float3(0, 0, 0) : Ordinary(picture.SampleLevel(smooth_, from + p * size, 0).rgb);
}

uint Luma(float3 c) { return uint(dot(c, float3(0.2126, 0.7152, 0.0722)) * 219.0 + 16.5); }

[numthreads(16, 16, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= width / 4 || id.y >= height / 2) return;
    float3 c[8];
    [unroll] for (uint i = 0; i < 8; i++) c[i] = At(uint2(id.x * 4 + (i & 3), id.y * 2 + (i >> 2)));
    planes.Store(id.y * 2 * width + id.x * 4, Luma(c[0]) | Luma(c[1]) << 8 | Luma(c[2]) << 16 | Luma(c[3]) << 24);
    planes.Store((id.y * 2 + 1) * width + id.x * 4, Luma(c[4]) | Luma(c[5]) << 8 | Luma(c[6]) << 16 | Luma(c[7]) << 24);
    uint uv = 0;
    [unroll] for (uint n = 0; n < 2; n++)
    {
        float3 m = (c[n * 2] + c[n * 2 + 1] + c[n * 2 + 4] + c[n * 2 + 5]) * 0.25;
        float y = dot(m, float3(0.2126, 0.7152, 0.0722));
        uint u = uint((m.b - y) / 1.8556 * 224.0 + 128.5), v = uint((m.r - y) / 1.5748 * 224.0 + 128.5);
        uv |= (u | v << 8) << (n * 16);
    }
    planes.Store(height * width + id.y * width + id.x * 4, uv);
}
)";

struct ShaderSize { UINT width, height, isHdr; float white, box[4], from[2], size[2]; };

/// Keeps the newest frame and gives back the one before it, so that the capture never runs out of room.
class Newest final : public IFrameArrived, public IAgile
{
public:
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID id, void** to) override
    {
        if (id == __uuidof(IUnknown) || id == __uuidof(IFrameArrived)) *to = static_cast<IFrameArrived*>(this);
        else if (id == __uuidof(IAgile)) *to = static_cast<IAgile*>(this);
        else { *to = nullptr; return E_NOINTERFACE; }
        AddRef();
        return S_OK;
    }
    ULONG STDMETHODCALLTYPE AddRef() override { return ++_references; }
    ULONG STDMETHODCALLTYPE Release() override { const ULONG left = --_references; if (left == 0) delete this; return left; }

    HRESULT STDMETHODCALLTYPE Invoke(ICapturePool* pool, IInspectable*) override
    {
        Com<ICaptureFrame> frame;
        if (SUCCEEDED(pool->TryGetNextFrame(frame.Put())) && frame)
        {
            std::lock_guard lock(_gate);
            std::swap(_frame, frame);
            _isNew = true;
            _count++;
        }
        Close(frame);
        return S_OK;
    }

    /// The newest frame if there is one that has not been taken yet. The caller closes it.
    Com<ICaptureFrame> Take()
    {
        std::lock_guard lock(_gate);
        _isNew = false;
        return std::move(_frame);
    }

    bool IsNew() { std::lock_guard lock(_gate); return _isNew; }
    int Count() const { return _count; }
    static void Close(Com<ICaptureFrame>& frame)
    {
        if (auto closable = frame.As<IWinClosable>()) closable->Close();
        frame.Clear();
    }

private:
    std::atomic<ULONG> _references{1};
    std::mutex _gate;
    Com<ICaptureFrame> _frame;
    bool _isNew = false;
    std::atomic<int> _count{0};
};

/// How bright Windows makes an ordinary program's white on this screen, in nits.
float WhiteOf(const wchar_t* screen)
{
    UINT32 paths = 0, modes = 0;
    if (GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS, &paths, &modes) == ERROR_SUCCESS)
    {
        std::vector<DISPLAYCONFIG_PATH_INFO> path(paths);
        std::vector<DISPLAYCONFIG_MODE_INFO> mode(modes);
        if (QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, &paths, path.data(), &modes, mode.data(), nullptr) == ERROR_SUCCESS)
        {
            for (UINT32 i = 0; i < paths; i++)
            {
                DISPLAYCONFIG_SOURCE_DEVICE_NAME name{};
                name.header = {DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME, sizeof name, path[i].sourceInfo.adapterId, path[i].sourceInfo.id};
                struct { DISPLAYCONFIG_DEVICE_INFO_HEADER header; ULONG level; } white{};
                white.header = {static_cast<DISPLAYCONFIG_DEVICE_INFO_TYPE>(11), sizeof white, path[i].targetInfo.adapterId, path[i].targetInfo.id};
                if (DisplayConfigGetDeviceInfo(&name.header) == ERROR_SUCCESS && wcscmp(name.viewGdiDeviceName, screen) == 0
                    && DisplayConfigGetDeviceInfo(&white.header) == ERROR_SUCCESS && white.level > 0)
                {
                    return std::clamp(static_cast<float>(white.level) * 80.0f / 1000.0f, 80.0f, 600.0f);
                }
            }
        }
    }
    return 203.0f;
}

/// The shader, which takes a moment to make the first time.
Com<ID3DBlob> Compiled()
{
    static std::mutex gate;
    static Com<ID3DBlob> code;
    std::lock_guard lock(gate);
    if (!code)
    {
        typedef HRESULT(WINAPI * Compile)(LPCVOID, SIZE_T, LPCSTR, const D3D_SHADER_MACRO*, ID3DInclude*, LPCSTR, LPCSTR, UINT, UINT, ID3DBlob**, ID3DBlob**);
        const auto compile = Load<Compile>(L"d3dcompiler_47.dll", "D3DCompile");
        if (!compile) throw Failure{"d3dcompiler_47.dll is missing."};
        Com<ID3DBlob> made, errors;
        const HRESULT result = compile(Shader, sizeof Shader - 1, nullptr, nullptr, nullptr, "main", "cs_5_0", 0, 0, made.Put(), errors.Put());
        if (FAILED(result) && errors) Note(std::string(static_cast<const char*>(errors->GetBufferPointer()), errors->GetBufferSize()));
        Check(result, "D3DCompile");
        code = made;
    }
    return code;
}

/// Copies what a window shows, in the size the video has.
class Picture
{
public:
    int Width = 0, Height = 0;
    bool IsHdr = false;

    Picture(HWND window, int mostLines) : _window(window)
    {
        MakeDevice();
        Com<IInspectable> made;
        const auto make = Load<HRESULT(WINAPI*)(IDXGIDevice*, IInspectable**)>(L"d3d11.dll", "CreateDirect3D11DeviceFromDXGIDevice");
        if (!make) throw Failure{"This version of Windows can't capture a window."};
        Check(make(_device.As<IDXGIDevice>().Get(), made.Put()), "CreateDirect3D11DeviceFromDXGIDevice");
        _winDevice = made.As<IWinDevice>();

        Check(Factory<ICaptureItemInterop>(L"Windows.Graphics.Capture.GraphicsCaptureItem")->CreateForWindow(window, __uuidof(ICaptureItem), _item.PutVoid()), "Capturing the window");
        Check(_item->get_Size(&_size), "The size of the window");
        const RECT inner = Inner(_size);
        const int width = inner.right - inner.left, height = inner.bottom - inner.top;
        if (width < 16 || height < 16) throw Failure{"The game's window is too small."};
        const double scale = std::min({1.0, static_cast<double>(std::min(mostLines, TallestPicture)) / height, static_cast<double>(WidestPicture) / width});
        Width = std::max(16, static_cast<int>(width * scale + 0.5) & ~3);
        Height = std::max(16, static_cast<int>(height * scale + 0.5) & ~1);
        MakeShader();

        _format = IsHdr ? DXGI_FORMAT_R16G16B16A16_FLOAT : DXGI_FORMAT_B8G8R8A8_UNORM;
        Check(Factory<ICapturePoolStatics2>(L"Windows.Graphics.Capture.Direct3D11CaptureFramePool")->CreateFreeThreaded(_winDevice.Get(), _format, Pictures, _size, _pool.Put()), "CreateFreeThreaded");
        Check(_pool->CreateCaptureSession(_item.Get(), _session.Put()), "CreateCaptureSession");
        if (auto cursor = _session.As<ICaptureSession2>()) cursor->put_IsCursorCaptureEnabled(false);
        // Windows 10 always draws its border around the window. It isn't in the picture.
        if (auto border = _session.As<ICaptureSession3>()) border->put_IsBorderRequired(false);
        *_newest.Put() = new Newest;
        Check(_pool->add_FrameArrived(_newest.Get(), &_token), "add_FrameArrived");
        Check(_session->StartCapture(), "StartCapture");
    }

    ~Picture()
    {
        if (_pool) _pool->remove_FrameArrived(_token);
        if (auto closable = _session.As<IWinClosable>()) closable->Close();
        if (auto closable = _pool.As<IWinClosable>()) closable->Close();
        if (_newest)
        {
            auto frame = _newest->Take();
            Newest::Close(frame);
        }
    }

    bool IsNew() const { return _newest->IsNew(); }
    int Count() const { return _newest->Count(); }

    /// Sends the newest frame on its way through the card, or the last one again.
    void Convert(int64_t time)
    {
        if (auto frame = _newest->Take())
        {
            SizeInt32 now{};
            Com<IInspectable> surface;
            Com<ID3D11Texture2D> texture;
            Com<ID3D11ShaderResourceView> view;
            if (SUCCEEDED(frame->get_ContentSize(&now)) && SUCCEEDED(frame->get_Surface(surface.Put())))
            {
                auto access = surface.As<IDxgiAccess>();
                if (access && SUCCEEDED(access->GetInterface(__uuidof(ID3D11Texture2D), texture.PutVoid()))
                    && SUCCEEDED(_device->CreateShaderResourceView(texture.Get(), nullptr, view.Put())))
                {
                    Draw(texture.Get(), view.Get(), now);
                }
            }
            Newest::Close(frame);
            if (now.Width > 0 && now.Height > 0 && (now.Width != _size.Width || now.Height != _size.Height))
            {
                _size = now;
                _pool->Recreate(_winDevice.Get(), _format, Pictures, now);
            }
        }

        const int slot = _sent++ % Pictures;
        _times[slot] = time;
        _context->CopyResource(_staging[slot].Get(), _planes.Get());
        _context->Flush();
    }

    /// Frames that have been sent and not read yet. The oldest has to be read before all places are taken.
    int Waiting() const { return _sent - _read; }

    /// Reads the oldest frame that was sent.
    void Read(BYTE* to)
    {
        const int slot = _read++ % Pictures;
        D3D11_MAPPED_SUBRESOURCE mapped{};
        Check(_context->Map(_staging[slot].Get(), 0, D3D11_MAP_READ, 0, &mapped), "Reading the picture");
        memcpy(to, mapped.pData, Bytes());
        _context->Unmap(_staging[slot].Get(), 0);
    }

    /// When the oldest frame that was sent was on the screen.
    int64_t NextTime() const { return _times[_read % Pictures]; }

    size_t Bytes() const { return static_cast<size_t>(Width) * Height * 3 / 2; }

private:
    /// The game's own part of the window, without the title bar and the edges.
    RECT Inner(SizeInt32 all) const
    {
        RECT outer{}, client{};
        POINT corner{};
        if (FAILED(DwmGetWindowAttribute(_window, DWMWA_EXTENDED_FRAME_BOUNDS, &outer, sizeof outer)) || !GetClientRect(_window, &client) || !ClientToScreen(_window, &corner) || client.right <= 0 || client.bottom <= 0)
        {
            return {0, 0, all.Width, all.Height};
        }
        RECT inner;
        inner.left = std::clamp<LONG>(corner.x - outer.left, 0, all.Width);
        inner.top = std::clamp<LONG>(corner.y - outer.top, 0, all.Height);
        inner.right = std::clamp<LONG>(inner.left + client.right, inner.left, all.Width);
        inner.bottom = std::clamp<LONG>(inner.top + client.bottom, inner.top, all.Height);
        return inner;
    }

    void Draw(ID3D11Texture2D* texture, ID3D11ShaderResourceView* view, SizeInt32 now)
    {
        D3D11_TEXTURE2D_DESC desc{};
        texture->GetDesc(&desc);
        const RECT inner = Inner({std::min<INT32>(now.Width, desc.Width), std::min<INT32>(now.Height, desc.Height)});
        const float width = static_cast<float>(inner.right - inner.left), height = static_cast<float>(inner.bottom - inner.top);
        if (width < 1 || height < 1) return;

        // A window that has changed its shape gets black bars, because a video keeps its size.
        ShaderSize size{static_cast<UINT>(Width), static_cast<UINT>(Height), IsHdr, _white, {0, 0, static_cast<float>(Width), static_cast<float>(Height)},
            {inner.left / static_cast<float>(desc.Width), inner.top / static_cast<float>(desc.Height)}, {width / desc.Width, height / desc.Height}};
        const float scale = std::min(Width / width, Height / height), wide = width * scale, high = height * scale;
        if (Width - wide > 4) { size.box[0] = (Width - wide) / 2; size.box[2] = wide; }
        if (Height - high > 4) { size.box[1] = (Height - high) / 2; size.box[3] = high; }
        _context->UpdateSubresource(_constants.Get(), 0, nullptr, &size, 0, 0);
        ID3D11Buffer* constants = _constants.Get();
        ID3D11SamplerState* sampler = _sampler.Get();
        ID3D11UnorderedAccessView* planes = _planesView.Get();
        _context->CSSetShader(_shader.Get(), nullptr, 0);
        _context->CSSetConstantBuffers(0, 1, &constants);
        _context->CSSetSamplers(0, 1, &sampler);
        _context->CSSetShaderResources(0, 1, &view);
        _context->CSSetUnorderedAccessViews(0, 1, &planes, nullptr);
        _context->Dispatch((Width / 4 + 15) / 16, (Height / 2 + 15) / 16, 1);
        view = nullptr;
        planes = nullptr;
        _context->CSSetShaderResources(0, 1, &view);
        _context->CSSetUnorderedAccessViews(0, 1, &planes, nullptr);
    }

    /// The card the window's screen is connected to, because that is where Windows has the picture.
    void MakeDevice()
    {
        const HMONITOR monitor = MonitorFromWindow(_window, MONITOR_DEFAULTTONEAREST);
        Com<IDXGIFactory1> factory;
        Com<IDXGIAdapter1> adapter, found;
        const auto create = Load<HRESULT(WINAPI*)(REFIID, void**)>(L"dxgi.dll", "CreateDXGIFactory1");
        if (create && SUCCEEDED(create(__uuidof(IDXGIFactory1), factory.PutVoid())))
        {
            for (UINT i = 0; !found && factory->EnumAdapters1(i, adapter.Put()) == S_OK; i++)
            {
                Com<IDXGIOutput> output;
                for (UINT n = 0; adapter->EnumOutputs(n, output.Put()) == S_OK; n++)
                {
                    DXGI_OUTPUT_DESC desc{};
                    if (FAILED(output->GetDesc(&desc)) || desc.Monitor != monitor) continue;
                    found = adapter;
                    DXGI_OUTPUT_DESC1 more{};
                    if (auto newer = output.As<IDXGIOutput6>(); newer && SUCCEEDED(newer->GetDesc1(&more)))
                    {
                        IsHdr = more.ColorSpace == DXGI_COLOR_SPACE_RGB_FULL_G2084_NONE_P2020;
                    }
                    if (IsHdr) _white = WhiteOf(desc.DeviceName);
                    break;
                }
            }
        }

        const auto device = Load<PFN_D3D11_CREATE_DEVICE>(L"d3d11.dll", "D3D11CreateDevice");
        if (!device) throw Failure{"Direct3D 11 is missing."};
        const D3D_FEATURE_LEVEL levels[] = {D3D_FEATURE_LEVEL_11_1, D3D_FEATURE_LEVEL_11_0};
        const auto on = [&](IDXGIAdapter* card, D3D_DRIVER_TYPE type) { return device(card, type, nullptr, D3D11_CREATE_DEVICE_BGRA_SUPPORT, levels, 2, D3D11_SDK_VERSION, _device.Put(), nullptr, _context.Put()); };
        if (!found || FAILED(on(found.Get(), D3D_DRIVER_TYPE_UNKNOWN)))
        {
            if (FAILED(on(nullptr, D3D_DRIVER_TYPE_HARDWARE))) Check(on(nullptr, D3D_DRIVER_TYPE_WARP), "D3D11CreateDevice");
        }
        if (auto shared = _device.As<ID3D11Multithread>()) shared->SetMultithreadProtected(TRUE);
        // The game comes first.
        if (auto dxgi = _device.As<IDXGIDevice>()) dxgi->SetGPUThreadPriority(-2);
    }

    void MakeShader()
    {
        const auto code = Compiled();
        Check(_device->CreateComputeShader(code->GetBufferPointer(), code->GetBufferSize(), nullptr, _shader.Put()), "CreateComputeShader");

        D3D11_BUFFER_DESC desc{static_cast<UINT>(Bytes()), D3D11_USAGE_DEFAULT, D3D11_BIND_UNORDERED_ACCESS, 0, D3D11_RESOURCE_MISC_BUFFER_ALLOW_RAW_VIEWS, 0};
        desc.ByteWidth = (desc.ByteWidth + 3) & ~3u;
        Check(_device->CreateBuffer(&desc, nullptr, _planes.Put()), "CreateBuffer");
        D3D11_UNORDERED_ACCESS_VIEW_DESC view{};
        view.Format = DXGI_FORMAT_R32_TYPELESS;
        view.ViewDimension = D3D11_UAV_DIMENSION_BUFFER;
        view.Buffer.NumElements = desc.ByteWidth / 4;
        view.Buffer.Flags = D3D11_BUFFER_UAV_FLAG_RAW;
        Check(_device->CreateUnorderedAccessView(_planes.Get(), &view, _planesView.Put()), "CreateUnorderedAccessView");
        desc = {desc.ByteWidth, D3D11_USAGE_STAGING, 0, D3D11_CPU_ACCESS_READ, 0, 0};
        for (auto& staging : _staging) Check(_device->CreateBuffer(&desc, nullptr, staging.Put()), "CreateBuffer");
        desc = {sizeof(ShaderSize), D3D11_USAGE_DEFAULT, D3D11_BIND_CONSTANT_BUFFER, 0, 0, 0};
        Check(_device->CreateBuffer(&desc, nullptr, _constants.Put()), "CreateBuffer");
        D3D11_SAMPLER_DESC sampler{};
        sampler.Filter = D3D11_FILTER_MIN_MAG_LINEAR_MIP_POINT;
        sampler.AddressU = sampler.AddressV = sampler.AddressW = D3D11_TEXTURE_ADDRESS_CLAMP;
        sampler.ComparisonFunc = D3D11_COMPARISON_NEVER;
        Check(_device->CreateSamplerState(&sampler, _sampler.Put()), "CreateSamplerState");
    }

    HWND _window;
    SizeInt32 _size{};
    INT32 _format = 0;
    float _white = 203.0f;
    int _sent = 0, _read = 0;
    int64_t _times[Pictures]{};
    EventToken _token{};
    Com<ID3D11Device> _device;
    Com<ID3D11DeviceContext> _context;
    Com<IWinDevice> _winDevice;
    Com<ICaptureItem> _item;
    Com<ICapturePool> _pool;
    Com<ICaptureSession> _session;
    Com<Newest> _newest;
    Com<ID3D11ComputeShader> _shader;
    Com<ID3D11Buffer> _planes, _staging[Pictures], _constants;
    Com<ID3D11UnorderedAccessView> _planesView;
    Com<ID3D11SamplerState> _sampler;
};

// ---- The sound

class SoundReady final : public ISoundHandler, public IAgile
{
public:
    HANDLE Done = CreateEventW(nullptr, TRUE, FALSE, nullptr);
    HRESULT Result = E_FAIL;
    Com<IAudioClient> Client;

    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID id, void** to) override
    {
        if (id == __uuidof(IUnknown) || id == __uuidof(ISoundHandler)) *to = static_cast<ISoundHandler*>(this);
        else if (id == __uuidof(IAgile)) *to = static_cast<IAgile*>(this);
        else { *to = nullptr; return E_NOINTERFACE; }
        AddRef();
        return S_OK;
    }
    ULONG STDMETHODCALLTYPE AddRef() override { return ++_references; }
    ULONG STDMETHODCALLTYPE Release() override
    {
        const ULONG left = --_references;
        if (left == 0) { CloseHandle(Done); delete this; }
        return left;
    }
    HRESULT STDMETHODCALLTYPE ActivateCompleted(ISoundOperation* operation) override
    {
        Com<IUnknown> made;
        HRESULT result = E_FAIL;
        if (SUCCEEDED(operation->GetActivateResult(&result, made.Put())) && SUCCEEDED(result)) Client = made.As<IAudioClient>();
        Result = Client ? S_OK : FAILED(result) ? result : E_NOINTERFACE;
        SetEvent(Done);
        return S_OK;
    }

private:
    std::atomic<ULONG> _references{1};
};

struct SoundPiece { int64_t time; std::vector<BYTE> bytes; };

/// Listens to what one process plays, and nothing else. Windows can do that since version 2004 of Windows 10.
class Sound
{
public:
    explicit Sound(DWORD process)
    {
        typedef HRESULT(WINAPI * Activate)(LPCWSTR, REFIID, PROPVARIANT*, ISoundHandler*, ISoundOperation**);
        const auto activate = Load<Activate>(L"mmdevapi.dll", "ActivateAudioInterfaceAsync");
        if (!activate) throw Failure{"This version of Windows can't listen to one program."};
        LoopbackOf loopback{1, process, 0};
        PROPVARIANT parameters{};
        parameters.vt = VT_BLOB;
        parameters.blob.cbSize = sizeof loopback;
        parameters.blob.pBlobData = reinterpret_cast<BYTE*>(&loopback);
        Com<SoundReady> ready;
        *ready.Put() = new SoundReady;
        Com<ISoundOperation> operation;
        Check(activate(L"VAD\\Process_Loopback", __uuidof(IAudioClient), &parameters, ready.Get(), operation.Put()), "Listening to the game");
        if (WaitForSingleObject(ready->Done, 5000) != WAIT_OBJECT_0) throw Failure{"Windows didn't answer when asked for the game's sound."};
        Check(ready->Result, "Listening to the game");
        _client = ready->Client;

        WAVEFORMATEX format{WAVE_FORMAT_PCM, 2, SoundRate, SoundRate * SoundFrame, SoundFrame, 16, 0};
        Check(_client->Initialize(AUDCLNT_SHAREMODE_SHARED, AUDCLNT_STREAMFLAGS_LOOPBACK | AUDCLNT_STREAMFLAGS_EVENTCALLBACK | 0x80000000u /* AUTOCONVERTPCM */, 2'000'000, 0, &format, nullptr), "The sound's format");
        Check(_client->SetEventHandle(_event), "SetEventHandle");
        Check(_client->GetService(__uuidof(IAudioCaptureClient), _capture.PutVoid()), "GetService");
        Check(_client->Start(), "Starting to listen");
        _listening = std::thread([this] { Listen(); });
    }

    ~Sound()
    {
        _isOver = true;
        SetEvent(_event);
        if (_listening.joinable()) _listening.join();
        if (_client) _client->Stop();
        _capture.Clear();
        _client.Clear();
        CloseHandle(_event);
    }

    std::vector<SoundPiece> Take()
    {
        std::lock_guard lock(_gate);
        return std::move(_pieces);
    }

private:
    void Listen()
    {
        CoInitializeEx(nullptr, COINIT_MULTITHREADED);
        while (!_isOver)
        {
            WaitForSingleObject(_event, 100);
            UINT32 frames = 0;
            while (!_isOver && SUCCEEDED(_capture->GetNextPacketSize(&frames)) && frames > 0)
            {
                BYTE* data;
                DWORD flags = 0;
                if (FAILED(_capture->GetBuffer(&data, &frames, &flags, nullptr, nullptr))) break;
                SoundPiece piece{Now() - static_cast<int64_t>(frames) * 10'000'000 / SoundRate, std::vector<BYTE>(static_cast<size_t>(frames) * SoundFrame)};
                if (!(flags & AUDCLNT_BUFFERFLAGS_SILENT)) memcpy(piece.bytes.data(), data, piece.bytes.size());
                _capture->ReleaseBuffer(frames);
                std::lock_guard lock(_gate);
                _pieces.push_back(std::move(piece));
            }
        }
        CoUninitialize();
    }

    HANDLE _event = CreateEventW(nullptr, FALSE, FALSE, nullptr);
    std::atomic<bool> _isOver{false};
    std::thread _listening;
    std::mutex _gate;
    std::vector<SoundPiece> _pieces;
    Com<IAudioClient> _client;
    Com<IAudioCaptureClient> _capture;
};

// ---- The file

class Video
{
public:
    Video(const Media& media, const std::wstring& file, int width, int height, bool isSmall, bool hasSound) : _media(media), _bytes(static_cast<DWORD>(width) * height * 3 / 2)
    {
        // The card first. When it won't do it, the processor does.
        for (int attempt = 0;; attempt++)
        {
            try
            {
                Open(file, width, height, isSmall, hasSound, attempt < 2, attempt == 0);
                Note(attempt < 2 ? "The video is made with the card's own encoder, where it has one." : "The video is made by the processor.");
                return;
            }
            catch (const Failure& failure)
            {
                _writer.Clear();
                if (attempt == 2) throw;
                Note(failure.what);
            }
        }
    }

    template <typename F> void AddPicture(int64_t time, F fill) { Add(_picture, time, 10'000'000 / Rate, _bytes, fill); }

    /// Sound that belongs right behind the sound before it. Without data it is silence.
    void AddSound(const BYTE* data, int64_t frames)
    {
        while (frames > 0)
        {
            const int64_t now = std::min<int64_t>(frames, SoundRate / 10);
            const DWORD bytes = static_cast<DWORD>(now * SoundFrame);
            Add(_sound, _soundFrames * 10'000'000 / SoundRate, now * 10'000'000 / SoundRate, bytes, [&](BYTE* to) { if (data) memcpy(to, data, bytes); else memset(to, 0, bytes); });
            _soundFrames += now;
            frames -= now;
            if (data) data += bytes;
        }
    }

    int64_t SoundFrames() const { return _soundFrames; }

    /// True when the encoder has fallen behind so far that frames have to be left out.
    bool IsBehind() const
    {
        MF_SINK_WRITER_STATISTICS state{};
        state.cb = sizeof state;
        return SUCCEEDED(_writer->GetStatistics(_picture, &state)) && state.qwNumSamplesReceived > state.qwNumSamplesEncoded + Rate / 2;
    }

    void Finish() { Check(_writer->Finalize(), "Finishing the video"); }

private:
    void Open(const std::wstring& file, int width, int height, bool isSmall, bool hasSound, bool onCard, bool isTuned)
    {
        Com<IMFAttributes> options;
        Check(_media.CreateAttributes(options.Put(), 4), "MFCreateAttributes");
        options->SetGUID(MF_TRANSCODE_CONTAINERTYPE, MFTranscodeContainerType_MPEG4);
        options->SetUINT32(MF_READWRITE_ENABLE_HARDWARE_TRANSFORMS, onCard);
        options->SetUINT32(MF_SINK_WRITER_DISABLE_THROTTLING, TRUE);
        Check(_media.CreateWriter(file.c_str(), nullptr, options.Get(), _writer.Put()), "Creating the video file");

        const double bits = static_cast<double>(width) * height * Rate * (isSmall ? 0.05 : 0.12);
        const UINT32 rate = static_cast<UINT32>(std::clamp(bits, 2'000'000.0, 80'000'000.0));
        auto to = Picture(MFVideoFormat_H264, width, height);
        to->SetUINT32(MF_MT_AVG_BITRATE, rate);
        to->SetUINT32(MF_MT_MPEG2_PROFILE, HighProfile);
        Check(_writer->AddStream(to.Get(), &_picture), "Adding the picture");
        auto from = Picture(MFVideoFormat_NV12, width, height);
        from->SetUINT32(MF_MT_DEFAULT_STRIDE, static_cast<UINT32>(width));
        from->SetUINT32(MF_MT_FIXED_SIZE_SAMPLES, TRUE);
        from->SetUINT32(MF_MT_SAMPLE_SIZE, _bytes);
        Com<IMFAttributes> tuning;
        if (isTuned)
        {
            Check(_media.CreateAttributes(tuning.Put(), 3), "MFCreateAttributes");
            tuning->SetUINT32(RateControlMode, VariableRate);
            tuning->SetUINT32(MeanBitRate, rate);
            tuning->SetUINT32(GroupSize, Rate * 2);
        }
        Check(_writer->SetInputMediaType(_picture, from.Get(), tuning.Get()), "The picture's format");

        if (hasSound)
        {
            Com<IMFMediaType> coded, plain;
            Check(_media.CreateType(coded.Put()), "MFCreateMediaType");
            Check(_media.CreateType(plain.Put()), "MFCreateMediaType");
            for (auto* type : {coded.Get(), plain.Get()})
            {
                type->SetGUID(MF_MT_MAJOR_TYPE, MFMediaType_Audio);
                type->SetUINT32(MF_MT_AUDIO_SAMPLES_PER_SECOND, SoundRate);
                type->SetUINT32(MF_MT_AUDIO_NUM_CHANNELS, 2);
                type->SetUINT32(MF_MT_AUDIO_BITS_PER_SAMPLE, 16);
            }
            coded->SetGUID(MF_MT_SUBTYPE, MFAudioFormat_AAC);
            coded->SetUINT32(MF_MT_AUDIO_AVG_BYTES_PER_SECOND, 24000);
            plain->SetGUID(MF_MT_SUBTYPE, MFAudioFormat_PCM);
            plain->SetUINT32(MF_MT_AUDIO_BLOCK_ALIGNMENT, SoundFrame);
            plain->SetUINT32(MF_MT_AUDIO_AVG_BYTES_PER_SECOND, SoundRate * SoundFrame);
            Check(_writer->AddStream(coded.Get(), &_sound), "Adding the sound");
            Check(_writer->SetInputMediaType(_sound, plain.Get(), nullptr), "The sound's format");
        }
        Check(_writer->BeginWriting(), "Starting the video");
    }

    Com<IMFMediaType> Picture(const GUID& kind, int width, int height) const
    {
        Com<IMFMediaType> type;
        Check(_media.CreateType(type.Put()), "MFCreateMediaType");
        type->SetGUID(MF_MT_MAJOR_TYPE, MFMediaType_Video);
        type->SetGUID(MF_MT_SUBTYPE, kind);
        type->SetUINT64(MF_MT_FRAME_SIZE, static_cast<UINT64>(width) << 32 | static_cast<UINT32>(height));
        type->SetUINT64(MF_MT_FRAME_RATE, static_cast<UINT64>(Rate) << 32 | 1);
        type->SetUINT64(MF_MT_PIXEL_ASPECT_RATIO, 1ull << 32 | 1);
        type->SetUINT32(MF_MT_INTERLACE_MODE, MFVideoInterlace_Progressive);
        type->SetUINT32(MF_MT_YUV_MATRIX, MFVideoTransferMatrix_BT709);
        type->SetUINT32(MF_MT_VIDEO_PRIMARIES, MFVideoPrimaries_BT709);
        type->SetUINT32(MF_MT_TRANSFER_FUNCTION, MFVideoTransFunc_709);
        type->SetUINT32(MF_MT_VIDEO_NOMINAL_RANGE, MFNominalRange_16_235);
        return type;
    }

    template <typename F> void Add(DWORD stream, int64_t time, int64_t length, DWORD bytes, F fill)
    {
        Com<IMFMediaBuffer> buffer;
        Com<IMFSample> sample;
        BYTE* to;
        Check(_media.CreateBuffer(bytes, buffer.Put()), "MFCreateMemoryBuffer");
        Check(buffer->Lock(&to, nullptr, nullptr), "Lock");
        fill(to);
        buffer->Unlock();
        buffer->SetCurrentLength(bytes);
        Check(_media.CreateSample(sample.Put()), "MFCreateSample");
        sample->AddBuffer(buffer.Get());
        sample->SetSampleTime(time);
        sample->SetSampleDuration(length);
        Check(_writer->WriteSample(stream, sample.Get()), "Writing the video");
    }

    const Media& _media;
    DWORD _bytes, _picture = 0, _sound = 0;
    int64_t _soundFrames = 0;
    Com<IMFSinkWriter> _writer;
};

// ---- One recording

struct Options { std::wstring program; int key = 0, lines = 0; bool isSmall = false; };

class Recording
{
public:
    Recording(const Media& media, HWND window, DWORD process, const Options& options, std::wstring file)
        : _media(media), _window(window), _process(process), _options(options), _file(std::move(file)), _thread([this] { Run(); }) {}
    ~Recording() { Stop(); _thread.join(); }
    void Stop() { SetEvent(_stop); }
    bool IsOver() const { return _isOver; }

private:
    void Run()
    {
        RoInitialize(RO_INIT_MULTITHREADED);
        SetThreadPriority(GetCurrentThread(), THREAD_PRIORITY_ABOVE_NORMAL);
        bool isMade = false;
        try
        {
            if (!_media.IsThere() || FAILED(_media.Startup(MF_VERSION, MFSTARTUP_LITE)))
            {
                Tell("failed\tRecording needs the Media Feature Pack, which this edition of Windows doesn't have. You can add it in the Windows settings, under Optional features.");
            }
            else
            {
                Record(isMade);
                Tell("saved\t" + Utf8(_file));
            }
        }
        catch (const Failure& failure)
        {
            Note(failure.what);
            if (isMade) DeleteFileW(_file.c_str());
            Tell("failed\tThe recording failed: " + failure.what);
        }
        _isOver = true;
        RoUninitialize();
    }

    void Record(bool& isMade)
    {
        Picture picture(_window, _options.lines);
        std::unique_ptr<Sound> sound;
        try
        {
            sound = std::make_unique<Sound>(_process);
        }
        catch (const Failure& failure)
        {
            Note("There is no sound. " + failure.what);
        }

        isMade = true;
        Video video(_media, _file, picture.Width, picture.Height, _options.isSmall, sound != nullptr);
        for (int waited = 0; !picture.IsNew(); waited += 5)
        {
            if (waited > 5000) throw Failure{"Windows gave no picture of the game's window."};
            if (WaitForSingleObject(_stop, 5) == WAIT_OBJECT_0) throw Failure{"It was stopped before it had begun."};
        }

        char text[200];
        snprintf(text, sizeof text, "The picture is %d x %d%s, %s. It took %lld ms to begin.", picture.Width, picture.Height, picture.IsHdr ? " from an HDR screen" : "", sound ? "with sound" : "without sound",
            static_cast<long long>((Now() - _asked) / 10'000));
        Note(text);
        Tell("started");

        const HANDLE timer = CreateWaitableTimerExW(nullptr, nullptr, 2 /* high resolution, since Windows 10 1803 */, TIMER_ALL_ACCESS);
        const int64_t start = Now();
        int64_t tick = 0, left = 0;
        const auto write = [&] { video.AddPicture(picture.NextTime(), [&](BYTE* to) { picture.Read(to); }); };
        for (; IsWindow(_window); tick++)
        {
            picture.Convert(tick * 10'000'000 / Rate);
            if (picture.Waiting() == Pictures) write();
            if (sound) AddSound(*sound, video, start);

            // What can't be done in time is left out, and the frames after it stay where they belong.
            const int64_t now = (Now() - start) * Rate / 10'000'000;
            if (now > tick + 1) { left += now - tick - 1; tick = now - 1; }
            bool isStopped = Wait(timer, start + (tick + 1) * 10'000'000 / Rate);
            while (!isStopped && video.IsBehind())
            {
                left++;
                tick++;
                isStopped = Wait(timer, start + (tick + 1) * 10'000'000 / Rate);
            }
            if (isStopped) break;
        }

        const int64_t length = Now() - start;
        if (timer) CloseHandle(timer);
        Tell("stopped");
        while (picture.Waiting() > 0) write();
        if (sound)
        {
            AddSound(*sound, video, start);
            if (const int64_t missing = length * SoundRate / 10'000'000 - video.SoundFrames(); missing > 0) video.AddSound(nullptr, missing);
        }
        video.Finish();
        snprintf(text, sizeof text, "%.1f seconds, %d frames from the game, %lld left out.", length / 1e7, picture.Count(), static_cast<long long>(left));
        Note(text);
    }

    /// True once the recording has to end.
    bool Wait(HANDLE timer, int64_t until)
    {
        LARGE_INTEGER time;
        time.QuadPart = -(until - Now());
        if (time.QuadPart >= 0) return WaitForSingleObject(_stop, 0) == WAIT_OBJECT_0;
        if (!timer || !SetWaitableTimer(timer, &time, 0, nullptr, nullptr, FALSE)) return WaitForSingleObject(_stop, static_cast<DWORD>(-time.QuadPart / 10'000)) == WAIT_OBJECT_0;
        const HANDLE both[] = {_stop, timer};
        return WaitForMultipleObjects(2, both, FALSE, 1000) == WAIT_OBJECT_0;
    }

    /// Puts every piece where it belongs, with silence where nothing came.
    void AddSound(Sound& sound, Video& video, int64_t start)
    {
        const auto place = [&](int64_t time) { return (time - start) * SoundRate / 10'000'000; };
        for (const auto& piece : sound.Take())
        {
            int64_t frames = static_cast<int64_t>(piece.bytes.size()) / SoundFrame, skip = 0;
            const int64_t missing = place(piece.time) - video.SoundFrames(), slack = _hasSound ? SoundRate / 10 : 0;
            if (missing > slack) video.AddSound(nullptr, missing);
            else if (missing < -slack) skip = std::min(frames, -missing);
            if (frames > skip)
            {
                _hasSound = true;
                video.AddSound(piece.bytes.data() + skip * SoundFrame, frames - skip);
            }
        }

        // The file can't be written while one of the two is far behind.
        if (const int64_t now = place(Now()); video.SoundFrames() < now - SoundRate / 2) video.AddSound(nullptr, now - SoundRate / 4 - video.SoundFrames());
    }

    const Media& _media;
    HWND _window;
    DWORD _process;
    const Options& _options;
    std::wstring _file;
    HANDLE _stop = CreateEventW(nullptr, TRUE, FALSE, nullptr);
    std::atomic<bool> _isOver{false};
    bool _hasSound = false;
    const int64_t _asked = Now();
    std::thread _thread;
};

/// Does once, while the table is still loading, what would hold up the first recording.
void GetReady(const Media& media, HWND window, DWORD process)
{
    RoInitialize(RO_INIT_MULTITHREADED);
    SetThreadPriority(GetCurrentThread(), THREAD_PRIORITY_BELOW_NORMAL);
    const int64_t start = Now();
    wchar_t folder[MAX_PATH + 1]{}, file[MAX_PATH + 1]{};
    try
    {
        if (media.IsThere() && SUCCEEDED(media.Startup(MF_VERSION, MFSTARTUP_LITE)) && GetTempPathW(MAX_PATH, folder) && GetTempFileNameW(folder, L"vpx", 0, file))
        {
            Picture picture(window, 720);
            Video video(media, file, picture.Width, picture.Height, true, true);
            Sound sound(process);
        }
    }
    catch (const Failure& failure)
    {
        // A recording will say so itself, if it matters by then.
        Note("Getting ready: " + failure.what);
    }
    if (file[0]) DeleteFileW(file);
    char text[100];
    snprintf(text, sizeof text, "Getting ready took %lld ms.", static_cast<long long>((Now() - start) / 10'000));
    Note(text);
    RoUninitialize();
}

// ---- The game and the key

/// The process that runs a program's file, or 0.
DWORD Find(const std::wstring& program)
{
    DWORD found = 0;
    const HANDLE all = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
    const size_t slash = program.find_last_of(L"\\/");
    const wchar_t* name = program.c_str() + (slash == std::wstring::npos ? 0 : slash + 1);
    PROCESSENTRY32W entry{};
    entry.dwSize = sizeof entry;
    for (BOOL more = Process32FirstW(all, &entry); more && !found; more = Process32NextW(all, &entry))
    {
        if (_wcsicmp(entry.szExeFile, name) == 0) found = entry.th32ProcessID;
    }
    CloseHandle(all);
    return found;
}

struct Search { DWORD process; HWND best; int64_t size; };

/// The window with the playfield. The backglass and the score display can have windows of their own, and be larger.
HWND WindowOf(DWORD process)
{
    Search search{process, nullptr, 0};
    EnumWindows([](HWND window, LPARAM given) -> BOOL
    {
        auto& search = *reinterpret_cast<Search*>(given);
        DWORD owner = 0;
        GetWindowThreadProcessId(window, &owner);
        RECT inner{};
        wchar_t title[200]{}, kind[64]{};
        if (owner != search.process || !IsWindowVisible(window) || IsIconic(window) || !GetClientRect(window, &inner)) return TRUE;
        GetWindowTextW(window, title, 200);
        GetClassNameW(window, kind, 64);
        for (const wchar_t* other : {L"Visual Pinball Backglass", L"Visual Pinball Score View", L"Visual Pinball Topper"})
        {
            if (wcscmp(title, other) == 0) return TRUE;
        }
        const int64_t size = static_cast<int64_t>(inner.right) * inner.bottom * (wcscmp(kind, L"SDL_app") == 0 ? 1000 : 1);
        if (size > search.size) { search.size = size; search.best = window; }
        return TRUE;
    }, reinterpret_cast<LPARAM>(&search));
    return search.best;
}

/// Where a key is on the keyboard, as Windows counts it: 0x100 is added for the keys that came later.
int PlaceOf(int key)
{
    static const short places[] = {
        /*  4 */ 0x1E, 0x30, 0x2E, 0x20, 0x12, 0x21, 0x22, 0x23, 0x17, 0x24, 0x25, 0x26, 0x32, 0x31, 0x18, 0x19, 0x10, 0x13, 0x1F, 0x14, 0x16, 0x2F, 0x11, 0x2D, 0x15, 0x2C,
        /* 30 */ 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08, 0x09, 0x0A, 0x0B, 0x1C, 0x01, 0x0E, 0x0F, 0x39, 0x0C, 0x0D, 0x1A, 0x1B, 0x2B, 0x2B, 0x27, 0x28, 0x29, 0x33, 0x34, 0x35, 0x3A,
        /* 58 */ 0x3B, 0x3C, 0x3D, 0x3E, 0x3F, 0x40, 0x41, 0x42, 0x43, 0x44, 0x57, 0x58,
        /* 70 */ 0x137, 0x46, 0x145, 0x152, 0x147, 0x149, 0x153, 0x14F, 0x151, 0x14D, 0x14B, 0x150, 0x148, 0x45, 0x135, 0x37, 0x4A, 0x4E, 0x11C,
        /* 89 */ 0x4F, 0x50, 0x51, 0x4B, 0x4C, 0x4D, 0x47, 0x48, 0x49, 0x52, 0x53};
    static const short held[] = {0x1D, 0x2A, 0x38, 0x15B, 0x11D, 0x36, 0x138, 0x15C};
    return key >= 4 && key < 4 + static_cast<int>(std::size(places)) ? places[key - 4] : key >= 224 && key < 232 ? held[key - 224] : 0;
}

constexpr UINT Command = WM_APP + 1;
int g_place;
bool g_isDown;
DWORD g_process;

bool IsKey(const RAWKEYBOARD& key)
{
    if (key.VKey == 0xFF) return false;
    if (g_place == 0x145) return key.VKey == VK_PAUSE;
    int place = (key.MakeCode & 0x7F) | (key.Flags & RI_KEY_E0 ? 0x100 : 0);
    if (key.MakeCode == 0)
    {
        const UINT code = MapVirtualKeyW(key.VKey, 4 /* MAPVK_VK_TO_VSC_EX */);
        place = static_cast<int>(code & 0x7F) | ((code >> 8) == 0xE0 ? 0x100 : 0);
    }
    return place == g_place;
}

LRESULT CALLBACK OnMessage(HWND window, UINT message, WPARAM first, LPARAM second)
{
    if (message == WM_INPUT)
    {
        RAWINPUT input{};
        UINT size = sizeof input;
        if (GetRawInputData(reinterpret_cast<HRAWINPUT>(second), RID_INPUT, &input, &size, sizeof(RAWINPUTHEADER)) != static_cast<UINT>(-1) && input.header.dwType == RIM_TYPEKEYBOARD && IsKey(input.data.keyboard))
        {
            const bool isDown = !(input.data.keyboard.Flags & RI_KEY_BREAK), wasDown = g_isDown;
            g_isDown = isDown;
            DWORD front = 0;
            GetWindowThreadProcessId(GetForegroundWindow(), &front);
            // In any other window, the key means something else.
            if (isDown && !wasDown && g_process != 0 && front == g_process) Tell("key");
        }
    }
    return DefWindowProcW(window, message, first, second);
}
}

int wmain(int count, wchar_t** given)
{
    if (count != 5)
    {
        fputs("VPX Studio starts this program by itself, to record a game.\n", stderr);
        return 2;
    }

    const auto aware = Load<BOOL(WINAPI*)(HANDLE)>(L"user32.dll", "SetProcessDpiAwarenessContext");
    if (aware) aware(reinterpret_cast<HANDLE>(-4)); // every screen in its own pixels
    RoInitialize(RO_INIT_MULTITHREADED);
    Options options;
    options.program = given[1];
    options.key = _wtoi(given[2]);
    options.lines = std::max(16, _wtoi(given[3]));
    options.isSmall = _wtoi(given[4]) == 1;
    const Media media;

    g_place = PlaceOf(options.key);
    WNDCLASSW kind{};
    kind.lpfnWndProc = OnMessage;
    kind.hInstance = GetModuleHandleW(nullptr);
    kind.lpszClassName = L"VpxStudioRecord";
    RegisterClassW(&kind);
    const HWND own = CreateWindowExW(0, kind.lpszClassName, L"", 0, 0, 0, 0, 0, HWND_MESSAGE, nullptr, kind.hInstance, nullptr);
    const RAWINPUTDEVICE keyboard{1, 6, RIDEV_INPUTSINK, own};
    if (g_place == 0 || !RegisterRawInputDevices(&keyboard, 1, sizeof keyboard)) Note("The key can't be followed.");

    const DWORD thread = GetCurrentThreadId();
    MSG message;
    PeekMessageW(&message, nullptr, 0, 0, PM_NOREMOVE);
    std::thread([thread]
    {
        std::string line;
        char bytes[512];
        DWORD read;
        while (ReadFile(GetStdHandle(STD_INPUT_HANDLE), bytes, sizeof bytes, &read, nullptr) && read > 0)
        {
            for (DWORD i = 0; i < read; i++)
            {
                if (bytes[i] == '\n')
                {
                    PostThreadMessageW(thread, Command, 0, reinterpret_cast<LPARAM>(new std::string(std::move(line))));
                    line.clear();
                }
                else if (bytes[i] != '\r') line += bytes[i];
            }
        }
        PostThreadMessageW(thread, WM_QUIT, 0, 0);
    }).detach();

    std::vector<std::unique_ptr<Recording>> recordings;
    HANDLE game = nullptr;
    HWND window = nullptr;
    std::thread preparing;
    SetTimer(nullptr, 0, 250, nullptr);
    while (GetMessageW(&message, nullptr, 0, 0) > 0)
    {
        if (message.message == WM_TIMER && !message.hwnd)
        {
            if (!game)
            {
                if (const DWORD process = Find(options.program)) { game = OpenProcess(SYNCHRONIZE, FALSE, process); g_process = game ? process : 0; }
            }
            else if (WaitForSingleObject(game, 0) == WAIT_OBJECT_0) break;
            else if (!window && (window = WindowOf(g_process)))
            {
                Tell("ready");
                preparing = std::thread([&media, window] { GetReady(media, window, g_process); });
            }
            std::erase_if(recordings, [](const auto& one) { return one->IsOver(); });
        }
        else if (message.message == Command)
        {
            const std::unique_ptr<std::string> line(reinterpret_cast<std::string*>(message.lParam));
            if (line->starts_with("start\t") && g_process)
            {
                // The loading window can have been another one than the game's.
                window = WindowOf(g_process);
                if (window) recordings.push_back(std::make_unique<Recording>(media, window, g_process, options, Wide(line->substr(6))));
                else Tell("failed\tThe game's window can't be recorded while it is minimized.");
            }
            else if (*line == "stop")
            {
                for (const auto& one : recordings) one->Stop();
            }
        }
        else
        {
            TranslateMessage(&message);
            DispatchMessageW(&message);
        }
    }

    recordings.clear();
    if (preparing.joinable()) preparing.join();
    // The thread that reads the input may still be waiting for it.
    ExitProcess(0);
}
