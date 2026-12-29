// RHI Anti-Deadzone native PlayStation (DualSense, DualSense Edge, DualShock 4) Raw Input & HID support.
// Loaded inside version.dll alongside WGI. Uses PE IAT pointer replacement only (zero inline code patching).
// Report layouts match RHI's PlayStationPad.cs (SDL_hidapi_ps4.c / SDL_hidapi_ps5.c), including Bluetooth CRC-32.
#include "Controller.h"
#include <hidsdi.h>
#include <tlhelp32.h>
#include <cstring>

namespace adz {

enum class PsKind : uint8_t { None = 0, DualShock4 = 1, DualSense = 2 };

inline PsKind IdentifySonyPid(USHORT vid, USHORT pid) {
    if (vid != 0x054C) return PsKind::None;
    switch (pid) {
    case 0x05C4: // DualShock 4 v1
    case 0x09CC: // DualShock 4 v2
    case 0x0BA0: // DualShock 4 USB wireless adaptor
        return PsKind::DualShock4;
    case 0x0CE6: // DualSense
    case 0x0DF2: // DualSense Edge
        return PsKind::DualSense;
    default:
        return PsKind::None;
    }
}

inline uint32_t BtHidCrc32(const BYTE* report, DWORD bodyLen) {
    // Standard IEEE CRC-32 seeded with Bluetooth HID input header byte 0xA1
    auto step = [](uint32_t crc, BYTE b) {
        crc ^= b;
        for (int i = 0; i < 8; ++i)
            crc = (crc & 1u) ? ((crc >> 1) ^ 0xEDB88320u) : (crc >> 1);
        return crc;
    };
    uint32_t crc = step(0xFFFFFFFFu, 0xA1);
    for (DWORD i = 0; i < bodyLen; ++i) crc = step(crc, report[i]);
    return ~crc;
}

inline void TransformStickBytePair(BYTE& rawX, BYTE& rawY, Stick stick, Shape shape) {
    if (stick.anti <= 0) return;
    constexpr double mid = 127.5;
    double nx = std::clamp((static_cast<double>(rawX) - mid) / mid, -1., 1.);
    double ny = std::clamp((static_cast<double>(rawY) - mid) / mid, -1., 1.);
    Transform(nx, ny, stick, shape);
    rawX = static_cast<BYTE>(std::clamp(std::round(mid + nx * mid), 0., 255.));
    rawY = static_cast<BYTE>(std::clamp(std::round(mid + ny * mid), 0., 255.));
}

inline bool TransformPlayStationReport(PsKind kind, BYTE* report, DWORD len) {
    if (kind == PsKind::None || !report || len < 10) return false;
    const auto cfg = CurrentProfile();
    if (!cfg.enabled || (cfg.left.anti <= 0 && cfg.right.anti <= 0)) return false;

    const BYTE id = report[0];
    DWORD offset = 0;
    bool isBtExtended = false;
    if (kind == PsKind::DualShock4) {
        if (id == 0x01) offset = 1;
        else if (id == 0x11 && len >= 12) { offset = 3; isBtExtended = true; }
        else return false;
    } else {
        if (id == 0x01) offset = 1;
        else if (id == 0x31 && len >= 12) { offset = 2; isBtExtended = true; }
        else return false;
    }
    if (offset + 4 > len) return false;

    // Check whether Bluetooth extended report carries a valid trailing CRC-32 before modifying bytes
    bool updateCrc = false;
    if (isBtExtended && len >= 78) {
        uint32_t existingCrc = 0;
        std::memcpy(&existingCrc, report + 74, sizeof(existingCrc));
        updateCrc = (existingCrc == BtHidCrc32(report, 74));
    }

    TransformStickBytePair(report[offset + 0], report[offset + 1], cfg.left, cfg.shape);
    TransformStickBytePair(report[offset + 2], report[offset + 3], cfg.right, cfg.shape);

    if (updateCrc) {
        uint32_t nextCrc = BtHidCrc32(report, 74);
        std::memcpy(report + 74, &nextCrc, sizeof(nextCrc));
    }
    return true;
}

} // namespace adz

namespace {

using PFN_GetRawInputData = UINT(WINAPI*)(HRAWINPUT, UINT, LPVOID, PUINT, UINT);
using PFN_ReadFile = BOOL(WINAPI*)(HANDLE, LPVOID, DWORD, LPDWORD, LPOVERLAPPED);
using PFN_GetOverlappedResult = BOOL(WINAPI*)(HANDLE, LPOVERLAPPED, LPDWORD, BOOL);

PFN_GetRawInputData g_origGetRawInputData = nullptr;
PFN_ReadFile g_origReadFile = nullptr;
PFN_GetOverlappedResult g_origGetOverlappedResult = nullptr;

struct RawDevCache { HANDLE dev; adz::PsKind kind; };
struct HidHandleCache { HANDLE file; adz::PsKind kind; bool known; };
struct PendingRead { HANDLE file; LPOVERLAPPED ov; BYTE* buf; adz::PsKind kind; };

SRWLOCK g_psLock = SRWLOCK_INIT;
RawDevCache g_rawCache[32]{};
unsigned g_rawCacheCount = 0;
HidHandleCache g_hidCache[64]{};
unsigned g_hidCacheCount = 0;
PendingRead g_pending[32]{};
unsigned g_pendingCursor = 0;

adz::PsKind LookupRawDevice(HANDLE hDevice) {
    if (!hDevice) return adz::PsKind::None;
    AcquireSRWLockShared(&g_psLock);
    for (unsigned i = 0; i < g_rawCacheCount; ++i) {
        if (g_rawCache[i].dev == hDevice) {
            auto k = g_rawCache[i].kind;
            ReleaseSRWLockShared(&g_psLock);
            return k;
        }
    }
    ReleaseSRWLockShared(&g_psLock);

    RID_DEVICE_INFO info{};
    info.cbSize = sizeof(info);
    UINT sz = sizeof(info);
    adz::PsKind kind = adz::PsKind::None;
    if (GetRawInputDeviceInfoW(hDevice, RIDI_DEVICEINFO, &info, &sz) != static_cast<UINT>(-1) &&
        info.dwType == RIM_TYPEHID) {
        kind = adz::IdentifySonyPid(static_cast<USHORT>(info.hid.dwVendorId),
                                    static_cast<USHORT>(info.hid.dwProductId));
    }

    AcquireSRWLockExclusive(&g_psLock);
    if (g_rawCacheCount < _countof(g_rawCache)) {
        g_rawCache[g_rawCacheCount++] = {hDevice, kind};
    } else {
        g_rawCache[0] = {hDevice, kind};
    }
    ReleaseSRWLockExclusive(&g_psLock);
    return kind;
}

adz::PsKind LookupHidHandle(HANDLE hFile) {
    if (!hFile || hFile == INVALID_HANDLE_VALUE) return adz::PsKind::None;
    AcquireSRWLockShared(&g_psLock);
    for (unsigned i = 0; i < g_hidCacheCount; ++i) {
        if (g_hidCache[i].file == hFile) {
            auto k = g_hidCache[i].kind;
            ReleaseSRWLockShared(&g_psLock);
            return k;
        }
    }
    ReleaseSRWLockShared(&g_psLock);

    adz::PsKind kind = adz::PsKind::None;
    HIDD_ATTRIBUTES attrs{};
    attrs.Size = sizeof(attrs);
    if (HidD_GetAttributes(hFile, &attrs)) {
        kind = adz::IdentifySonyPid(attrs.VendorID, attrs.ProductID);
    }

    AcquireSRWLockExclusive(&g_psLock);
    bool updated = false;
    for (unsigned i = 0; i < g_hidCacheCount; ++i) {
        if (g_hidCache[i].file == hFile) {
            g_hidCache[i].kind = kind;
            updated = true;
            break;
        }
    }
    if (!updated) {
        unsigned slot = g_hidCacheCount < _countof(g_hidCache) ? g_hidCacheCount++ : 0;
        g_hidCache[slot] = {hFile, kind, true};
    }
    ReleaseSRWLockExclusive(&g_psLock);
    return kind;
}

UINT WINAPI HookGetRawInputData(HRAWINPUT hRawInput, UINT uiCommand, LPVOID pData, PUINT pcbSize, UINT cbSizeHeader) {
    UINT res = g_origGetRawInputData ? g_origGetRawInputData(hRawInput, uiCommand, pData, pcbSize, cbSizeHeader) : static_cast<UINT>(-1);
    if (res == static_cast<UINT>(-1) || uiCommand != RID_INPUT || !pData || res < sizeof(RAWINPUTHEADER)) return res;

    auto* raw = static_cast<RAWINPUT*>(pData);
    if (raw->header.dwType != RIM_TYPEHID || raw->data.hid.dwSizeHid < 10 || raw->data.hid.dwCount == 0) return res;
    auto kind = LookupRawDevice(raw->header.hDevice);
    if (kind == adz::PsKind::None) return res;

    const DWORD stride = raw->data.hid.dwSizeHid;
    const DWORD maxBytes = (res > offsetof(RAWINPUT, data.hid.bRawData))
        ? (res - static_cast<DWORD>(offsetof(RAWINPUT, data.hid.bRawData))) : 0;
    for (DWORD i = 0; i < raw->data.hid.dwCount; ++i) {
        if ((i + 1) * stride > maxBytes) break;
        adz::TransformPlayStationReport(kind, raw->data.hid.bRawData + i * stride, stride);
    }
    return res;
}

BOOL WINAPI HookReadFile(HANDLE hFile, LPVOID lpBuffer, DWORD nNumberOfBytesToRead, LPDWORD lpNumberOfBytesRead, LPOVERLAPPED lpOverlapped) {
    BOOL ok = g_origReadFile ? g_origReadFile(hFile, lpBuffer, nNumberOfBytesToRead, lpNumberOfBytesRead, lpOverlapped) : FALSE;
    // HID gamepad input reports are always small (10..128 bytes); skip all regular disk/asset/pipe I/O immediately.
    if (!lpBuffer || nNumberOfBytesToRead < 10 || nNumberOfBytesToRead > 128) return ok;
    auto kind = LookupHidHandle(hFile);
    if (kind == adz::PsKind::None) return ok;

    if (ok) {
        DWORD got = lpNumberOfBytesRead ? *lpNumberOfBytesRead : nNumberOfBytesToRead;
        adz::TransformPlayStationReport(kind, static_cast<BYTE*>(lpBuffer), got);
    } else if (lpOverlapped && GetLastError() == ERROR_IO_PENDING) {
        AcquireSRWLockExclusive(&g_psLock);
        g_pending[g_pendingCursor++ % _countof(g_pending)] = {hFile, lpOverlapped, static_cast<BYTE*>(lpBuffer), kind};
        ReleaseSRWLockExclusive(&g_psLock);
        SetLastError(ERROR_IO_PENDING);
    }
    return ok;
}

BOOL WINAPI HookGetOverlappedResult(HANDLE hFile, LPOVERLAPPED lpOverlapped, LPDWORD lpNumberOfBytesTransferred, BOOL bWait) {
    BOOL ok = g_origGetOverlappedResult ? g_origGetOverlappedResult(hFile, lpOverlapped, lpNumberOfBytesTransferred, bWait) : FALSE;
    if (!ok || !lpOverlapped || !lpNumberOfBytesTransferred || *lpNumberOfBytesTransferred < 10) return ok;

    BYTE* buf = nullptr;
    adz::PsKind kind = adz::PsKind::None;
    AcquireSRWLockExclusive(&g_psLock);
    for (auto& p : g_pending) {
        if (p.file == hFile && p.ov == lpOverlapped && p.buf) {
            buf = p.buf;
            kind = p.kind;
            p.buf = nullptr;
            break;
        }
    }
    ReleaseSRWLockExclusive(&g_psLock);

    if (buf && kind != adz::PsKind::None) {
        adz::TransformPlayStationReport(kind, buf, *lpNumberOfBytesTransferred);
    }
    return ok;
}

void PatchIatEntry(HMODULE mod, const char* dllName, const char* funcName, void* replacement, void** savedOrig) {
    if (!mod) return;
    auto* base = reinterpret_cast<BYTE*>(mod);
    auto* dos = reinterpret_cast<IMAGE_DOS_HEADER*>(base);
    if (dos->e_magic != IMAGE_DOS_SIGNATURE) return;
    auto* nt = reinterpret_cast<IMAGE_NT_HEADERS*>(base + dos->e_lfanew);
    if (nt->Signature != IMAGE_NT_SIGNATURE) return;
    const auto& dir = nt->OptionalHeader.DataDirectory[IMAGE_DIRECTORY_ENTRY_IMPORT];
    if (!dir.VirtualAddress || !dir.Size) return;

    auto* imp = reinterpret_cast<IMAGE_IMPORT_DESCRIPTOR*>(base + dir.VirtualAddress);
    for (; imp->Name; ++imp) {
        const char* modName = reinterpret_cast<const char*>(base + imp->Name);
        if (_stricmp(modName, dllName) != 0) continue;
        if (!imp->OriginalFirstThunk || !imp->FirstThunk) continue;

        auto* orig = reinterpret_cast<IMAGE_THUNK_DATA*>(base + imp->OriginalFirstThunk);
        auto* thunk = reinterpret_cast<IMAGE_THUNK_DATA*>(base + imp->FirstThunk);
        for (; orig->u1.AddressOfData; ++orig, ++thunk) {
            if (IMAGE_SNAP_BY_ORDINAL(orig->u1.Ordinal)) continue;
            auto* byName = reinterpret_cast<IMAGE_IMPORT_BY_NAME*>(base + orig->u1.AddressOfData);
            if (std::strcmp(reinterpret_cast<const char*>(byName->Name), funcName) != 0) continue;

            void** slot = reinterpret_cast<void**>(&thunk->u1.Function);
            void* current = *slot;
            if (!current || current == replacement) continue;
            if (*savedOrig == nullptr) *savedOrig = current;
            DWORD prev{};
            if (VirtualProtect(slot, sizeof(*slot), PAGE_READWRITE, &prev)) {
                InterlockedCompareExchangePointer(slot, replacement, current);
                VirtualProtect(slot, sizeof(*slot), prev, &prev);
            }
        }
    }
}

void PatchPlayStationModules() {
    HMODULE user32 = GetModuleHandleW(L"user32.dll");
    HMODULE kernel32 = GetModuleHandleW(L"kernel32.dll");
    if (user32 && !g_origGetRawInputData)
        g_origGetRawInputData = reinterpret_cast<PFN_GetRawInputData>(GetProcAddress(user32, "GetRawInputData"));
    if (kernel32 && !g_origReadFile)
        g_origReadFile = reinterpret_cast<PFN_ReadFile>(GetProcAddress(kernel32, "ReadFile"));
    if (kernel32 && !g_origGetOverlappedResult)
        g_origGetOverlappedResult = reinterpret_cast<PFN_GetOverlappedResult>(GetProcAddress(kernel32, "GetOverlappedResult"));

    auto patchMod = [](HMODULE m) {
        if (!m) return;
        PatchIatEntry(m, "user32.dll", "GetRawInputData", reinterpret_cast<void*>(&HookGetRawInputData),
                      reinterpret_cast<void**>(&g_origGetRawInputData));
        PatchIatEntry(m, "kernel32.dll", "ReadFile", reinterpret_cast<void*>(&HookReadFile),
                      reinterpret_cast<void**>(&g_origReadFile));
        PatchIatEntry(m, "kernel32.dll", "GetOverlappedResult", reinterpret_cast<void*>(&HookGetOverlappedResult),
                      reinterpret_cast<void**>(&g_origGetOverlappedResult));
    };

    // Main game EXE + common PlayStation/SDL input libraries (never patch Windows system DLLs)
    patchMod(GetModuleHandleW(nullptr));
    static const wchar_t* const kInputDlls[] = {
        L"SDL2.dll", L"SDL3.dll", L"hidapi.dll", L"libScePad.dll", L"libScePad_x64.dll",
    };
    for (auto name : kInputDlls) {
        if (HMODULE m = GetModuleHandleW(name)) patchMod(m);
    }
}

} // namespace

void AttachPlayStationInput() {
    PatchPlayStationModules();
}
