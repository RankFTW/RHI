// RHI Anti-Deadzone DirectInput 8 proxy (dinput8.dll).
// Proxies System32\dinput8.dll and hooks IDirectInput8::CreateDevice -> IDirectInputDevice8::GetDeviceState
// via COM vtable slots (no inline code patching). Leaves keyboards and mice completely untouched.
#define DIRECTINPUT_VERSION 0x0800
#include "Controller.h"
#include <dinput.h>

namespace {

using PFN_DirectInput8Create = HRESULT(WINAPI*)(HINSTANCE, DWORD, REFIID, LPVOID*, LPUNKNOWN);
using PFN_DllCanUnloadNow = HRESULT(WINAPI*)();
using PFN_DllGetClassObject = HRESULT(WINAPI*)(REFCLSID, REFIID, LPVOID*);
using PFN_DllRegisterServer = HRESULT(WINAPI*)();
using PFN_DllUnregisterServer = HRESULT(WINAPI*)();
using PFN_GetdfDIJoystick = LPCDIDATAFORMAT(WINAPI*)();

using CreateDeviceFn = HRESULT(STDMETHODCALLTYPE*)(void*, REFGUID, void**, LPUNKNOWN);
using GetDeviceStateFn = HRESULT(STDMETHODCALLTYPE*)(void*, DWORD, LPVOID);

struct CreateEntry {
    void** table;
    CreateDeviceFn fn;
};

struct StateEntry {
    void** table;
    GetDeviceStateFn fn;
};

struct DeviceRange {
    void* device;
    bool isSony; // DualShock 4 / DualSense put right stick on lZ/lRz; Xbox/generic put it on lRx/lRy
    LONG minVal;
    LONG maxVal;
};

INIT_ONCE g_diInit = INIT_ONCE_STATIC_INIT;
HMODULE g_realDi = nullptr;
PFN_DirectInput8Create g_pDirectInput8Create = nullptr;
PFN_DllCanUnloadNow g_pDllCanUnloadNow = nullptr;
PFN_DllGetClassObject g_pDllGetClassObject = nullptr;
PFN_DllRegisterServer g_pDllRegisterServer = nullptr;
PFN_DllUnregisterServer g_pDllUnregisterServer = nullptr;
PFN_GetdfDIJoystick g_pGetdfDIJoystick = nullptr;

SRWLOCK g_diLock = SRWLOCK_INIT;
CreateEntry g_createEntries[8]{};
unsigned g_createCount = 0;
StateEntry g_stateEntries[8]{};
unsigned g_stateCount = 0;
DeviceRange g_devices[16]{};
unsigned g_deviceCount = 0;

BOOL CALLBACK LoadRealDInput8(PINIT_ONCE, PVOID, PVOID*) {
    g_realDi = adz::SystemDll(L"dinput8.dll");
    if (g_realDi) {
        g_pDirectInput8Create = reinterpret_cast<PFN_DirectInput8Create>(GetProcAddress(g_realDi, "DirectInput8Create"));
        g_pDllCanUnloadNow = reinterpret_cast<PFN_DllCanUnloadNow>(GetProcAddress(g_realDi, "DllCanUnloadNow"));
        g_pDllGetClassObject = reinterpret_cast<PFN_DllGetClassObject>(GetProcAddress(g_realDi, "DllGetClassObject"));
        g_pDllRegisterServer = reinterpret_cast<PFN_DllRegisterServer>(GetProcAddress(g_realDi, "DllRegisterServer"));
        g_pDllUnregisterServer = reinterpret_cast<PFN_DllUnregisterServer>(GetProcAddress(g_realDi, "DllUnregisterServer"));
        g_pGetdfDIJoystick = reinterpret_cast<PFN_GetdfDIJoystick>(GetProcAddress(g_realDi, "GetdfDIJoystick"));
    }
    return TRUE;
}

void EnsureDInput8() {
    InitOnceExecuteOnce(&g_diInit, LoadRealDInput8, nullptr, nullptr);
}

void TransformAxisPair(LONG& rawX, LONG& rawY, LONG minVal, LONG maxVal, adz::Stick stick, adz::Shape shape) {
    if (stick.anti <= 0 || maxVal <= minVal) return;
    const double mid = (static_cast<double>(minVal) + static_cast<double>(maxVal)) * 0.5;
    const double half = (static_cast<double>(maxVal) - static_cast<double>(minVal)) * 0.5;
    if (half <= 0) return;
    double nx = std::clamp((static_cast<double>(rawX) - mid) / half, -1., 1.);
    double ny = std::clamp((static_cast<double>(rawY) - mid) / half, -1., 1.);
    adz::Transform(nx, ny, stick, shape);
    rawX = static_cast<LONG>(std::clamp(std::round(mid + nx * half), static_cast<double>(minVal), static_cast<double>(maxVal)));
    rawY = static_cast<LONG>(std::clamp(std::round(mid + ny * half), static_cast<double>(minVal), static_cast<double>(maxVal)));
}

void TransformDInputState(DWORD cbData, LPVOID lpvData, bool isSony, LONG minVal, LONG maxVal) {
    if (!lpvData || (cbData != sizeof(DIJOYSTATE) && cbData != sizeof(DIJOYSTATE2))) return;
    const auto cfg = adz::CurrentProfile();
    if (!cfg.enabled) return;
    auto* js = static_cast<DIJOYSTATE*>(lpvData); // DIJOYSTATE2 begins with the exact same fields as DIJOYSTATE
    TransformAxisPair(js->lX, js->lY, minVal, maxVal, cfg.left, cfg.shape);
    if (isSony) {
        TransformAxisPair(js->lZ, js->lRz, minVal, maxVal, cfg.right, cfg.shape);
    } else {
        TransformAxisPair(js->lRx, js->lRy, minVal, maxVal, cfg.right, cfg.shape);
    }
}

void QueryDeviceRange(void* device, LONG& minVal, LONG& maxVal, bool& isSony) {
    minVal = 0;
    maxVal = 65535;
    isSony = false;
    auto* dev = static_cast<IDirectInputDevice8W*>(device);
    DIPROPRANGE range{};
    range.diph.dwSize = sizeof(range);
    range.diph.dwHeaderSize = sizeof(DIPROPHEADER);
    range.diph.dwObj = DIJOFS_X;
    range.diph.dwHow = DIPH_BYOFFSET;
    if (SUCCEEDED(dev->GetProperty(DIPROP_RANGE, &range.diph)) && range.lMax > range.lMin) {
        minVal = range.lMin;
        maxVal = range.lMax;
    }
    DIPROPDWORD vidpid{};
    vidpid.diph.dwSize = sizeof(vidpid);
    vidpid.diph.dwHeaderSize = sizeof(DIPROPHEADER);
    vidpid.diph.dwObj = 0;
    vidpid.diph.dwHow = DIPH_DEVICE;
    if (SUCCEEDED(dev->GetProperty(DIPROP_VIDPID, &vidpid.diph))) {
        const WORD vid = LOWORD(vidpid.dwData);
        isSony = (vid == 0x054C);
    }
}

HRESULT STDMETHODCALLTYPE HookGetDeviceState(void* device, DWORD cbData, LPVOID lpvData) {
    auto** table = *reinterpret_cast<void***>(device);
    GetDeviceStateFn original = nullptr;
    bool tracked = false;
    bool isSony = false;
    LONG minVal = 0, maxVal = 65535;

    AcquireSRWLockShared(&g_diLock);
    for (unsigned i = 0; i < g_stateCount; ++i) {
        if (g_stateEntries[i].table == table) {
            original = g_stateEntries[i].fn;
            break;
        }
    }
    for (unsigned i = 0; i < g_deviceCount; ++i) {
        if (g_devices[i].device == device) {
            tracked = true;
            isSony = g_devices[i].isSony;
            minVal = g_devices[i].minVal;
            maxVal = g_devices[i].maxVal;
            break;
        }
    }
    ReleaseSRWLockShared(&g_diLock);

    if (!original) return E_UNEXPECTED;
    static thread_local bool nested = false;
    if (nested) return original(device, cbData, lpvData);
    nested = true;
    HRESULT hr = original(device, cbData, lpvData);
    nested = false;

    if (SUCCEEDED(hr) && tracked && (cbData == sizeof(DIJOYSTATE) || cbData == sizeof(DIJOYSTATE2))) {
        // Re-check range cheaply in case the game called SetProperty(DIPROP_RANGE) after CreateDevice.
        auto* dev = static_cast<IDirectInputDevice8W*>(device);
        DIPROPRANGE range{};
        range.diph.dwSize = sizeof(range);
        range.diph.dwHeaderSize = sizeof(DIPROPHEADER);
        range.diph.dwObj = DIJOFS_X;
        range.diph.dwHow = DIPH_BYOFFSET;
        if (SUCCEEDED(dev->GetProperty(DIPROP_RANGE, &range.diph)) && range.lMax > range.lMin) {
            minVal = range.lMin;
            maxVal = range.lMax;
        }
        TransformDInputState(cbData, lpvData, isSony, minVal, maxVal);
    }
    return hr;
}

void AttachDInputDevice(void* device) {
    if (!device) return;
    LONG minVal = 0, maxVal = 65535;
    bool isSony = false;
    QueryDeviceRange(device, minVal, maxVal, isSony);

    void** table = *reinterpret_cast<void***>(device);
    void** slot = &table[9]; // IDirectInputDevice8::GetDeviceState
    AcquireSRWLockExclusive(&g_diLock);
    bool seenDev = false;
    for (unsigned i = 0; i < g_deviceCount; ++i) {
        if (g_devices[i].device == device) {
            g_devices[i] = {device, isSony, minVal, maxVal};
            seenDev = true;
            break;
        }
    }
    if (!seenDev && g_deviceCount < _countof(g_devices)) {
        g_devices[g_deviceCount++] = {device, isSony, minVal, maxVal};
    }

    auto original = *slot;
    bool seenTable = false;
    for (unsigned i = 0; i < g_stateCount; ++i) seenTable |= g_stateEntries[i].table == table;
    auto replacement = reinterpret_cast<void*>(&HookGetDeviceState);
    DWORD prev{};
    if (!seenTable && g_stateCount < _countof(g_stateEntries) && original && original != replacement &&
        VirtualProtect(slot, sizeof(*slot), PAGE_READWRITE, &prev)) {
        if (InterlockedCompareExchangePointer(slot, replacement, original) == original)
            g_stateEntries[g_stateCount++] = {table, reinterpret_cast<GetDeviceStateFn>(original)};
        VirtualProtect(slot, sizeof(*slot), prev, &prev);
    }
    ReleaseSRWLockExclusive(&g_diLock);
}

HRESULT STDMETHODCALLTYPE HookCreateDevice(void* di, REFGUID rguid, void** outDevice, LPUNKNOWN outer) {
    auto** table = *reinterpret_cast<void***>(di);
    CreateDeviceFn original = nullptr;
    AcquireSRWLockShared(&g_diLock);
    for (unsigned i = 0; i < g_createCount; ++i) {
        if (g_createEntries[i].table == table) {
            original = g_createEntries[i].fn;
            break;
        }
    }
    ReleaseSRWLockShared(&g_diLock);
    if (!original) return E_UNEXPECTED;

    HRESULT hr = original(di, rguid, outDevice, outer);
    if (SUCCEEDED(hr) && outDevice && *outDevice &&
        !IsEqualGUID(rguid, GUID_SysKeyboard) && !IsEqualGUID(rguid, GUID_SysMouse)) {
        AttachDInputDevice(*outDevice);
    }
    return hr;
}

void AttachDirectInput(void* di) {
    if (!di) return;
    void** table = *reinterpret_cast<void***>(di);
    void** slot = &table[3]; // IDirectInput8::CreateDevice
    AcquireSRWLockExclusive(&g_diLock);
    auto original = *slot;
    bool seen = false;
    for (unsigned i = 0; i < g_createCount; ++i) seen |= g_createEntries[i].table == table;
    auto replacement = reinterpret_cast<void*>(&HookCreateDevice);
    DWORD prev{};
    if (!seen && g_createCount < _countof(g_createEntries) && original && original != replacement &&
        VirtualProtect(slot, sizeof(*slot), PAGE_READWRITE, &prev)) {
        if (InterlockedCompareExchangePointer(slot, replacement, original) == original)
            g_createEntries[g_createCount++] = {table, reinterpret_cast<CreateDeviceFn>(original)};
        VirtualProtect(slot, sizeof(*slot), prev, &prev);
    }
    ReleaseSRWLockExclusive(&g_diLock);
}

DWORD WINAPI WatchDInputProfile(LPVOID data) {
    return adz::WatchProfile(static_cast<HMODULE>(data));
}

} // namespace

extern "C" {

HRESULT WINAPI DirectInput8Create(HINSTANCE hinst, DWORD dwVersion, REFIID riidltf, LPVOID* ppvOut, LPUNKNOWN punkOuter) {
    EnsureDInput8();
    if (!g_pDirectInput8Create) return E_FAIL;
    HRESULT hr = g_pDirectInput8Create(hinst, dwVersion, riidltf, ppvOut, punkOuter);
    if (SUCCEEDED(hr) && ppvOut && *ppvOut &&
        (IsEqualGUID(riidltf, IID_IDirectInput8W) || IsEqualGUID(riidltf, IID_IDirectInput8A))) {
        AttachDirectInput(*ppvOut);
    }
    return hr;
}

HRESULT WINAPI DllCanUnloadNow() {
    EnsureDInput8();
    return g_pDllCanUnloadNow ? g_pDllCanUnloadNow() : S_FALSE;
}

HRESULT WINAPI DllGetClassObject(REFCLSID rclsid, REFIID riid, LPVOID* ppv) {
    EnsureDInput8();
    return g_pDllGetClassObject ? g_pDllGetClassObject(rclsid, riid, ppv) : CLASS_E_CLASSNOTAVAILABLE;
}

HRESULT WINAPI DllRegisterServer() {
    EnsureDInput8();
    return g_pDllRegisterServer ? g_pDllRegisterServer() : E_FAIL;
}

HRESULT WINAPI DllUnregisterServer() {
    EnsureDInput8();
    return g_pDllUnregisterServer ? g_pDllUnregisterServer() : E_FAIL;
}

LPCDIDATAFORMAT WINAPI GetdfDIJoystick() {
    EnsureDInput8();
    return g_pGetdfDIJoystick ? g_pGetdfDIJoystick() : nullptr;
}

} // extern "C"

#ifndef ADZ_TESTS
BOOL APIENTRY DllMain(HMODULE module, DWORD reason, LPVOID) {
    if (reason == DLL_PROCESS_ATTACH) {
        DisableThreadLibraryCalls(module);
        adz::StartWorker(module, WatchDInputProfile);
    }
    return TRUE;
}
#endif
