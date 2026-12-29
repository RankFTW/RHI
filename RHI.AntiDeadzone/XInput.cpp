// Derived from RicardoMercy's Anti-Deadzone Manager (MIT, see LICENSE).
#include "Controller.h"

#pragma pack(push, 1)
struct ADZ_XINPUT_GAMEPAD {
    WORD  wButtons;
    BYTE  bLeftTrigger;
    BYTE  bRightTrigger;
    SHORT sThumbLX;
    SHORT sThumbLY;
    SHORT sThumbRX;
    SHORT sThumbRY;
};

struct ADZ_XINPUT_STATE {
    DWORD              dwPacketNumber;
    ADZ_XINPUT_GAMEPAD Gamepad;
};

struct ADZ_XINPUT_STATE_EX {
    DWORD              dwPacketNumber;
    ADZ_XINPUT_GAMEPAD Gamepad;
    DWORD              dwPaddingReserved;
};
#pragma pack(pop)
typedef DWORD (WINAPI *PFN_XInputGetState)(DWORD, ADZ_XINPUT_STATE*);
typedef DWORD (WINAPI *PFN_XInputSetState)(DWORD, void*);
typedef DWORD (WINAPI *PFN_XInputGetCapabilities)(DWORD, DWORD, void*);
typedef void  (WINAPI *PFN_XInputEnable)(BOOL);
typedef DWORD (WINAPI *PFN_XInputGetDSoundAudioDeviceGuids)(DWORD, void*, void*);
typedef DWORD (WINAPI *PFN_XInputGetBatteryInformation)(DWORD, BYTE, void*);
typedef DWORD (WINAPI *PFN_XInputGetKeystroke)(DWORD, DWORD, void*);
typedef DWORD (WINAPI *PFN_XInputGetAudioDeviceIds)(DWORD, LPWSTR, UINT*, LPWSTR, UINT*);
typedef DWORD (WINAPI *PFN_XInputGetStateEx)(DWORD, ADZ_XINPUT_STATE_EX*);
typedef DWORD (WINAPI *PFN_XInputWaitForGuideButton)(DWORD, DWORD, void*);
typedef DWORD (WINAPI *PFN_XInputCancelGuideButtonWait)(DWORD);
typedef DWORD (WINAPI *PFN_XInputPowerOffController)(DWORD);
typedef DWORD (WINAPI *PFN_XInputGetBaseBusInformation)(DWORD, void*);
typedef DWORD (WINAPI *PFN_XInputGetCapabilitiesEx)(DWORD, DWORD, DWORD, void*);

static HMODULE g_module = nullptr;
static INIT_ONCE g_initOnce = INIT_ONCE_STATIC_INIT;
static PFN_XInputGetState                  g_pGetState = NULL;
static PFN_XInputSetState                  g_pSetState = NULL;
static PFN_XInputGetCapabilities           g_pGetCapabilities = NULL;
static PFN_XInputEnable                    g_pEnable = NULL;
static PFN_XInputGetDSoundAudioDeviceGuids g_pGetDSoundGuids = NULL;
static PFN_XInputGetBatteryInformation     g_pGetBatteryInfo = NULL;
static PFN_XInputGetKeystroke              g_pGetKeystroke = NULL;
static PFN_XInputGetAudioDeviceIds         g_pGetAudioDeviceIds = NULL;
static PFN_XInputGetStateEx                g_pGetStateEx = NULL;
static PFN_XInputWaitForGuideButton        g_pWaitForGuide = NULL;
static PFN_XInputCancelGuideButtonWait     g_pCancelGuideWait = NULL;
static PFN_XInputPowerOffController        g_pPowerOff = NULL;
static PFN_XInputGetBaseBusInformation     g_pGetBaseBusInfo = NULL;
static PFN_XInputGetCapabilitiesEx         g_pGetCapabilitiesEx = NULL;

static BOOL CALLBACK LoadRealXInput(PINIT_ONCE, PVOID, PVOID*) {
    static wchar_t path[32768];
    const auto length = GetModuleFileNameW(g_module, path, _countof(path));
    if (!length || length >= _countof(path)) return TRUE;
    auto name = wcsrchr(path, L'\\');
    if (!name) return TRUE;
    ++name;
    HMODULE g_realDll = nullptr;
    if (!_wcsicmp(name, L"xinput1_3.dll") || !_wcsicmp(name, L"xinput9_1_0.dll")) {
        g_realDll = adz::SystemDll(name);
    }
    // XInput 1.3 is an optional legacy DirectX runtime.
    if (!g_realDll) g_realDll = adz::SystemDll(L"xinput1_4.dll");
    if (g_realDll == g_module) return TRUE;
    if (g_realDll) {
        g_pGetState          = (PFN_XInputGetState)GetProcAddress(g_realDll, "XInputGetState");
        g_pSetState          = (PFN_XInputSetState)GetProcAddress(g_realDll, "XInputSetState");
        g_pGetCapabilities   = (PFN_XInputGetCapabilities)GetProcAddress(g_realDll, "XInputGetCapabilities");
        g_pEnable            = (PFN_XInputEnable)GetProcAddress(g_realDll, "XInputEnable");
        g_pGetDSoundGuids    = (PFN_XInputGetDSoundAudioDeviceGuids)GetProcAddress(g_realDll, "XInputGetDSoundAudioDeviceGuids");
        g_pGetBatteryInfo    = (PFN_XInputGetBatteryInformation)GetProcAddress(g_realDll, "XInputGetBatteryInformation");
        g_pGetKeystroke      = (PFN_XInputGetKeystroke)GetProcAddress(g_realDll, "XInputGetKeystroke");
        g_pGetAudioDeviceIds = (PFN_XInputGetAudioDeviceIds)GetProcAddress(g_realDll, "XInputGetAudioDeviceIds");

        g_pGetStateEx        = (PFN_XInputGetStateEx)GetProcAddress(g_realDll, MAKEINTRESOURCEA(100));
        g_pWaitForGuide      = (PFN_XInputWaitForGuideButton)GetProcAddress(g_realDll, MAKEINTRESOURCEA(101));
        g_pCancelGuideWait   = (PFN_XInputCancelGuideButtonWait)GetProcAddress(g_realDll, MAKEINTRESOURCEA(102));
        g_pPowerOff          = (PFN_XInputPowerOffController)GetProcAddress(g_realDll, MAKEINTRESOURCEA(103));
        g_pGetBaseBusInfo    = (PFN_XInputGetBaseBusInformation)GetProcAddress(g_realDll, MAKEINTRESOURCEA(104));
        g_pGetCapabilitiesEx = (PFN_XInputGetCapabilitiesEx)GetProcAddress(g_realDll, MAKEINTRESOURCEA(108));

    }
    return TRUE;
}

static void EnsureInitialized() {
    InitOnceExecuteOnce(&g_initOnce, LoadRealXInput, NULL, NULL);
}

static void TransformGamepad(ADZ_XINPUT_GAMEPAD* gp) {
    const auto cfg = adz::CurrentProfile();
    if (!cfg.enabled) return;
    adz::Transform(gp->sThumbLX, gp->sThumbLY, cfg.left, cfg.shape);
    adz::Transform(gp->sThumbRX, gp->sThumbRY, cfg.right, cfg.shape);
}

extern "C" {

// Also guard against same-thread re-entrancy in case an overlay inline-hooks the real XInput DLL.
static thread_local int t_inXInputCall = 0;

DWORD WINAPI XInputGetState(DWORD dwUserIndex, ADZ_XINPUT_STATE* pState) {
    EnsureInitialized();
    if (!g_pGetState || t_inXInputCall > 0) return ERROR_DEVICE_NOT_CONNECTED;
    t_inXInputCall++;
    DWORD res = g_pGetState(dwUserIndex, pState);
    t_inXInputCall--;
    if (res == ERROR_SUCCESS && pState) {
        TransformGamepad(&pState->Gamepad);
    }
    return res;
}

DWORD WINAPI XInputSetState(DWORD dwUserIndex, void* pVibration) {
    EnsureInitialized();
    if (!g_pSetState) return ERROR_DEVICE_NOT_CONNECTED;
    return g_pSetState(dwUserIndex, pVibration);
}

DWORD WINAPI XInputGetCapabilities(DWORD dwUserIndex, DWORD dwFlags, void* pCapabilities) {
    EnsureInitialized();
    if (!g_pGetCapabilities) return ERROR_DEVICE_NOT_CONNECTED;
    return g_pGetCapabilities(dwUserIndex, dwFlags, pCapabilities);
}

void WINAPI XInputEnable(BOOL enable) {
    EnsureInitialized();
    if (g_pEnable) g_pEnable(enable);
}

DWORD WINAPI XInputGetDSoundAudioDeviceGuids(DWORD dwUserIndex, void* pDSoundRenderGuid, void* pDSoundCaptureGuid) {
    EnsureInitialized();
    if (!g_pGetDSoundGuids) return ERROR_DEVICE_NOT_CONNECTED;
    return g_pGetDSoundGuids(dwUserIndex, pDSoundRenderGuid, pDSoundCaptureGuid);
}

DWORD WINAPI XInputGetBatteryInformation(DWORD dwUserIndex, BYTE devType, void* pBatteryInformation) {
    EnsureInitialized();
    if (!g_pGetBatteryInfo) return ERROR_DEVICE_NOT_CONNECTED;
    return g_pGetBatteryInfo(dwUserIndex, devType, pBatteryInformation);
}

DWORD WINAPI XInputGetKeystroke(DWORD dwUserIndex, DWORD dwReserved, void* pKeystroke) {
    EnsureInitialized();
    if (!g_pGetKeystroke) return ERROR_DEVICE_NOT_CONNECTED;
    return g_pGetKeystroke(dwUserIndex, dwReserved, pKeystroke);
}

DWORD WINAPI XInputGetAudioDeviceIds(DWORD dwUserIndex, LPWSTR pRenderDeviceId, UINT* pRenderCount,
                                     LPWSTR pCaptureDeviceId, UINT* pCaptureCount) {
    EnsureInitialized();
    if (!g_pGetAudioDeviceIds) return ERROR_DEVICE_NOT_CONNECTED;
    return g_pGetAudioDeviceIds(dwUserIndex, pRenderDeviceId, pRenderCount, pCaptureDeviceId, pCaptureCount);
}

DWORD WINAPI XInputGetStateEx(DWORD dwUserIndex, ADZ_XINPUT_STATE_EX* pState) {
    EnsureInitialized();
    if (!g_pGetStateEx || t_inXInputCall > 0) return ERROR_DEVICE_NOT_CONNECTED;
    t_inXInputCall++;
    DWORD res = g_pGetStateEx(dwUserIndex, pState);
    t_inXInputCall--;
    if (res == ERROR_SUCCESS && pState) {
        TransformGamepad(&pState->Gamepad);
    }
    return res;
}

DWORD WINAPI XInputWaitForGuideButton(DWORD dwUserIndex, DWORD dwFlag, void* pVoid) {
    EnsureInitialized();
    if (!g_pWaitForGuide) return ERROR_DEVICE_NOT_CONNECTED;
    return g_pWaitForGuide(dwUserIndex, dwFlag, pVoid);
}

DWORD WINAPI XInputCancelGuideButtonWait(DWORD dwUserIndex) {
    EnsureInitialized();
    if (!g_pCancelGuideWait) return ERROR_DEVICE_NOT_CONNECTED;
    return g_pCancelGuideWait(dwUserIndex);
}

DWORD WINAPI XInputPowerOffController(DWORD dwUserIndex) {
    EnsureInitialized();
    if (!g_pPowerOff) return ERROR_DEVICE_NOT_CONNECTED;
    return g_pPowerOff(dwUserIndex);
}

DWORD WINAPI XInputGetBaseBusInformation(DWORD dwUserIndex, void* pInfo) {
    EnsureInitialized();
    if (!g_pGetBaseBusInfo) return ERROR_DEVICE_NOT_CONNECTED;
    return g_pGetBaseBusInfo(dwUserIndex, pInfo);
}

DWORD WINAPI XInputGetCapabilitiesEx(DWORD dwReserved, DWORD dwUserIndex, DWORD dwFlags, void* pCapabilities) {
    EnsureInitialized();
    if (!g_pGetCapabilitiesEx) return ERROR_DEVICE_NOT_CONNECTED;
    return g_pGetCapabilitiesEx(dwReserved, dwUserIndex, dwFlags, pCapabilities);
}


} // extern "C"

static DWORD WINAPI WatchProfile(LPVOID data) {
    return adz::WatchProfile(static_cast<HMODULE>(data));
}

BOOL APIENTRY DllMain(HMODULE module, DWORD reason, LPVOID) {
    if (reason == DLL_PROCESS_ATTACH) {
        g_module = module;
        adz::StartWorker(module, WatchProfile);
    }
    return TRUE;
}
