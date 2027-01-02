#pragma once
#define NOMINMAX
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <sddl.h>
#include <d3d11_3.h>
#include <dxgi1_6.h>
#include <mfapi.h>
#include <mfidl.h>
#include <mferror.h>
#include <mftransform.h>
#include <strmif.h>
#include <codecapi.h>
#include <audioclient.h>
#include <audioclientactivationparams.h>
#include <spatialaudioclient.h>
#include <mmdeviceapi.h>
#include <functiondiscoverykeys_devpkey.h>
#include <windows.graphics.capture.interop.h>
#include <windows.graphics.directx.direct3d11.interop.h>
#include <winrt/Windows.Foundation.h>
#include <winrt/Windows.Foundation.Collections.h>
#include <winrt/Windows.Data.Json.h>
#include <winrt/Windows.Graphics.Capture.h>
#include <winrt/Windows.Graphics.DirectX.Direct3D11.h>
#include <winrt/Windows.Foundation.Metadata.h>
#include <algorithm>
#include <array>
#include <deque>
#include <vector>
#include <map>
#include <future>
#include <chrono>
#include <iostream>
#include <filesystem>
#include <fstream>
#include <span>
#include <cmath>
#include "color_convert_cs.h"

namespace cap {
using namespace std;
using namespace std::chrono_literals;
using winrt::check_hresult;
using winrt::com_ptr;
using winrt::hstring;
using namespace winrt::Windows::Data::Json;
using namespace winrt::Windows::Graphics::Capture;
using namespace winrt::Windows::Graphics::DirectX;
using namespace winrt::Windows::Foundation::Metadata;
using Bytes = vector<uint8_t>;
using Tick = int64_t;
constexpr Tick second = 10000000;
inline Tick fromQpc(Tick ticks) {
    static const auto freq = [] {
        LARGE_INTEGER f;
        QueryPerformanceFrequency(&f);
        return f.QuadPart;
    }();
    return ticks / freq * second + (ticks % freq) * second / freq;
}
inline Tick now() {
    LARGE_INTEGER t;
    QueryPerformanceCounter(&t);
    return fromQpc(t.QuadPart);
}
struct Error {
    wstring code, message;
};
[[noreturn]] void fail(wstring code, wstring msg) {
    throw Error{code, msg};
}
void check(HRESULT hr, const wchar_t *where, const wchar_t *code = L"capture_failed") {
    if (FAILED(hr)) {
        wchar_t hex[20];
        swprintf_s(hex, L" (0x%08X)", unsigned(hr));
        fail(code, wstring(where) + hex + L" " + winrt::hresult_error(hr).message().c_str());
    }
}
void logError(const Error &e) {
    cerr << winrt::to_string(e.message) << endl;
}
Error caught() {
    try {
        throw;
    } catch (const Error &e) {
        return e;
    } catch (const winrt::hresult_error &e) {
        return {L"capture_failed", e.message().c_str()};
    } catch (const exception &e) {
        return {L"internal_error", winrt::to_hstring(e.what()).c_str()};
    } catch (...) {
        return {L"internal_error", L"Unexpected capture error"};
    }
}
struct Apartment {
    Apartment() { winrt::init_apartment(); }
    ~Apartment() { winrt::uninit_apartment(); }
};
struct Handle {
    HANDLE h = nullptr;
    Handle(HANDLE value = nullptr) : h(value) {}
    Handle(const Handle &) = delete;
    Handle(Handle &&other) noexcept : h(exchange(other.h, nullptr)) {}
    ~Handle() {
        if (h && h != INVALID_HANDLE_VALUE)
            CloseHandle(h);
    }
    operator HANDLE() const { return h; }
};
struct Options {
    wstring captureMethod = L"auto";
    wstring codec = L"hevc", hdrMode = L"auto", audioCodec = L"aac", mic, path;
    HWND hwnd = nullptr;
    int monitor = 0, fps = 60, height = 0, mbps = 40, audioBitrateKbps = 192, seconds = 60, memory = 1024, maxFileSizeMb = 0;
    int cropX = 0, cropY = 0, cropW = 0, cropH = 0;
    bool cursor = false, audio = true, microphone = false, separate = true, fullRange = false, surround = false;
};
struct Format {
    wstring codec;
    int w = 0, h = 0, fps = 0, audios = 0, audioChannels = 2;
    bool hdr = false;
    float peak = 1000, average = 400, black = 0.005f;
    wstring audioCodec = L"aac";
    int audioBitrateKbps = 192;
    Bytes flacStreamInfo, micFlacStreamInfo;
    bool fullRange = false;
};
struct Packet {
    int track = 0;
    Tick time = 0, duration = 0;
    bool key = false;
    shared_ptr<Bytes> data;
};
using Emit = function<void(Packet)>;
com_ptr<IMFMediaType> media(GUID major, GUID subtype) {
    com_ptr<IMFMediaType> mt;
    check_hresult(MFCreateMediaType(mt.put()));
    check_hresult(mt->SetGUID(MF_MT_MAJOR_TYPE, major));
    check_hresult(mt->SetGUID(MF_MT_SUBTYPE, subtype));
    return mt;
}
com_ptr<IMFSample> sample(DWORD size = 0) {
    com_ptr<IMFSample> s;
    check_hresult(MFCreateSample(s.put()));
    if (size) {
        com_ptr<IMFMediaBuffer> b;
        check_hresult(MFCreateMemoryBuffer(size, b.put()));
        check_hresult(s->AddBuffer(b.get()));
    }
    return s;
}
shared_ptr<Bytes> encoded(IMFSample *s) {
    com_ptr<IMFMediaBuffer> b;
    check_hresult(s->ConvertToContiguousBuffer(b.put()));
    BYTE *p;
    DWORD n;
    check_hresult(b->Lock(&p, nullptr, &n));
    struct Unlock {
        IMFMediaBuffer *buffer;
        ~Unlock() { buffer->Unlock(); }
    } unlock{b.get()};
    return make_shared<Bytes>(p, p + n);
}
com_ptr<IMFSample> output(IMFTransform *mft, DWORD size, bool &changed) {
    auto s = sample(size);
    MFT_OUTPUT_DATA_BUFFER out{};
    out.pSample = size ? s.get() : nullptr;
    DWORD status = 0;
    HRESULT hr = mft->ProcessOutput(0, 1, &out, &status);
    if (out.pEvents)
        out.pEvents->Release();
    if (!size)
        s.attach(out.pSample);
    changed = hr == MF_E_TRANSFORM_STREAM_CHANGE;
    if (changed || hr == MF_E_TRANSFORM_NEED_MORE_INPUT)
        return nullptr;
    check(hr, L"Encoder output", L"no_encoder");
    return s;
}
} // namespace cap
