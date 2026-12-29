// Run with build.ps1 -Test. Uses a synthetic controller so no hardware is required.
// Include the proxy implementations to exercise internal dispatch without exposing
// any test-only DLL exports. The final linked binaries are checked separately.
#include "XInput.cpp"
#include "Gamepads.cpp"
#include "DualSense.cpp"
#include "DInput8.cpp"
#include <cstdio>
#include <cstdlib>
#include <vector>

#define CHECK(x) do { if (!(x)) { std::fprintf(stderr, "FAILED line %d: %s\n", __LINE__, #x); std::exit(1); } } while (false)

namespace {

constexpr wchar_t Ini[] = L"RHI.AntiDeadzone.ini";
constexpr wchar_t Temp[] = L"test.tmp";

void ReplaceProfile(const char* anti, int enabled = 1) {
    FILE* file = nullptr;
    CHECK(_wfopen_s(&file, Temp, L"wb") == 0);
    CHECK(std::fprintf(file,
        "[AntiDeadzone]\r\nRhiProxy=xinput1_4.dll\r\nBits=64\r\nEnabled=%d\r\nShape=circle\r\n"
        "LeftAntiDeadzone=%s\r\nLeftBuffer=2.5\r\nRightAntiDeadzone=0\r\nRightBuffer=0\r\n", enabled, anti) > 0);
    CHECK(std::fclose(file) == 0);
    CHECK(MoveFileExW(Temp, Ini, MOVEFILE_REPLACE_EXISTING));
}

void WaitForProfile(double anti, bool enabled = true) {
    for (int i = 0; i < 200; ++i) {
        auto cfg = adz::CurrentProfile();
        if (cfg.left.anti == anti && cfg.enabled == enabled) return;
        Sleep(10);
    }
    CHECK(false);
}

struct TestGamepad : RuntimeClass<RuntimeClassFlags<WinRt>, IGamepad> {
    InspectableClass(L"RHI.TestGamepad", BaseTrust);
    HRESULT STDMETHODCALLTYPE get_Vibration(GamepadVibration*) override { return E_NOTIMPL; }
    HRESULT STDMETHODCALLTYPE put_Vibration(GamepadVibration) override { return E_NOTIMPL; }
    HRESULT STDMETHODCALLTYPE GetCurrentReading(GamepadReading* value) override {
        *value = {};
        value->Timestamp = 12345;
        value->LeftTrigger = .35;
        value->LeftThumbstickX = .5;
        value->RightThumbstickY = -.1;
        value->Buttons = GamepadButtons_A;
        return S_OK;
    }
};

__declspec(noinline) void CheckWgi(IGamepad* device, double expected) {
    GamepadReading state{};
    CHECK(device->GetCurrentReading(&state) == S_OK);
    CHECK(state.Timestamp == 12345 && state.LeftTrigger == .35 && state.Buttons == GamepadButtons_A);
    CHECK(std::abs(state.LeftThumbstickX - expected) < 1e-9 && state.RightThumbstickY == -.1);
}

DWORD WINAPI ReadSyntheticPad(DWORD index, ADZ_XINPUT_STATE* state) {
    if (index) return ERROR_DEVICE_NOT_CONNECTED;
    *state = {42, {0x1000, 123, 21, 16384, 0, -32768, 13}};
    return ERROR_SUCCESS;
}

void CheckXInput(SHORT expected) {
    ADZ_XINPUT_STATE state{};
    CHECK(XInputGetState(0, &state) == ERROR_SUCCESS);
    CHECK(state.Gamepad.sThumbLX == expected);
    CHECK(state.Gamepad.sThumbLY == 0 && state.Gamepad.sThumbRX == -32768 && state.Gamepad.sThumbRY == 13);
    CHECK(state.dwPacketNumber == 42 && state.Gamepad.wButtons == 0x1000);
    CHECK(state.Gamepad.bLeftTrigger == 123 && state.Gamepad.bRightTrigger == 21);
    CHECK(XInputGetState(1, &state) == ERROR_DEVICE_NOT_CONNECTED);
}

void TestLiveInput() {
    auto fake = Make<TestGamepad>();
    CHECK(fake);
    AttachGamepad(fake.Get());
    AttachGamepad(fake.Get()); // Event racing enumeration must not apply twice.
    g_module = GetModuleHandleW(nullptr);
    EnsureInitialized();
    g_pGetState = ReadSyntheticPad;
    ReplaceProfile("20");
    adz::StartWorker(g_module, WatchProfile);
    WaitForProfile(.2);
    CHECK(adz::CurrentProfile().left.buffer == .025);
    CheckWgi(fake.Get(), .6);
    CheckXInput(19661);
    ReplaceProfile("40"); // same size, atomic replacement
    WaitForProfile(.4);
    CheckWgi(fake.Get(), .7);
    CheckXInput(22937);
    ReplaceProfile("40", 0);
    WaitForProfile(.4, false);
    CheckWgi(fake.Get(), .5);
    CheckXInput(16384);
    CHECK(DeleteFileW(Ini));
    WaitForProfile(0, false);
    CheckWgi(fake.Get(), .5);
    CheckXInput(16384);
}

void TestDInput8() {
    // Verify DirectInput axis transformation for both [0..65535] (DualSense lZ/lRz) and [-32768..32767] (Xbox lRx/lRy)
    ReplaceProfile("20");
    WaitForProfile(.2);
    DIJOYSTATE sony{};
    sony.lX = 49151; // +0.5 in [0..65535] -> +0.6 => ~52428
    sony.lY = 32768;
    sony.lZ = 32768;
    sony.lRz = 32768;
    TransformDInputState(sizeof(sony), &sony, true, 0, 65535);
    CHECK(std::abs(sony.lX - 52428) <= 1);
    CHECK(std::abs(sony.lY - 32768) <= 1);

    DIJOYSTATE xbox{};
    xbox.lX = 16384; // +0.5 in [-32768..32767] -> +0.6 => ~19660
    xbox.lY = 0;
    TransformDInputState(sizeof(xbox), &xbox, false, -32768, 32767);
    CHECK(std::abs(xbox.lX - 19660) <= 2);
    CHECK(std::abs(xbox.lY) <= 1);

    // Non-joystick buffer sizes (e.g. keyboard 256 bytes) must be untouched
    BYTE kb[256]{};
    kb[0] = 0x80;
    TransformDInputState(sizeof(kb), kb, false, 0, 65535);
    CHECK(kb[0] == 0x80);

    CHECK(DeleteFileW(Ini));
    WaitForProfile(0, false);
}

void TestPlayStationHid() {
    CHECK(adz::IdentifySonyPid(0x054C, 0x0CE6) == adz::PsKind::DualSense);
    CHECK(adz::IdentifySonyPid(0x054C, 0x0DF2) == adz::PsKind::DualSense);
    CHECK(adz::IdentifySonyPid(0x054C, 0x05C4) == adz::PsKind::DualShock4);
    CHECK(adz::IdentifySonyPid(0x054C, 0x09CC) == adz::PsKind::DualShock4);
    CHECK(adz::IdentifySonyPid(0x045E, 0x02EA) == adz::PsKind::None); // Xbox pad ignored

    ReplaceProfile("20");
    WaitForProfile(.2);

    // DualSense USB report 0x01: sticks at bytes 1..4
    BYTE dsUsb[64]{};
    dsUsb[0] = 0x01;
    dsUsb[1] = 191; // ~+0.5 -> ~+0.6 => ~204
    dsUsb[2] = 128;
    dsUsb[3] = 128;
    dsUsb[4] = 128;
    CHECK(adz::TransformPlayStationReport(adz::PsKind::DualSense, dsUsb, sizeof(dsUsb)));
    CHECK(std::abs(int(dsUsb[1]) - 204) <= 1);
    CHECK(std::abs(int(dsUsb[2]) - 128) <= 1);

    // DualSense Bluetooth extended report 0x31: sticks at bytes 2..5 + valid CRC-32 at 74..77
    BYTE dsBt[78]{};
    dsBt[0] = 0x31;
    dsBt[2] = 191;
    dsBt[3] = 128;
    dsBt[4] = 128;
    dsBt[5] = 128;
    uint32_t initCrc = adz::BtHidCrc32(dsBt, 74);
    std::memcpy(dsBt + 74, &initCrc, sizeof(initCrc));
    CHECK(adz::TransformPlayStationReport(adz::PsKind::DualSense, dsBt, sizeof(dsBt)));
    CHECK(std::abs(int(dsBt[2]) - 204) <= 1);
    uint32_t afterCrc = 0;
    std::memcpy(&afterCrc, dsBt + 74, sizeof(afterCrc));
    CHECK(afterCrc == adz::BtHidCrc32(dsBt, 74)); // CRC-32 updated cleanly for BT verification!

    // DualShock 4 Bluetooth extended report 0x11: sticks at bytes 3..6 + valid CRC-32 at 74..77
    BYTE ds4Bt[78]{};
    ds4Bt[0] = 0x11;
    ds4Bt[3] = 191;
    ds4Bt[4] = 128;
    ds4Bt[5] = 128;
    ds4Bt[6] = 128;
    uint32_t ds4Crc = adz::BtHidCrc32(ds4Bt, 74);
    std::memcpy(ds4Bt + 74, &ds4Crc, sizeof(ds4Crc));
    CHECK(adz::TransformPlayStationReport(adz::PsKind::DualShock4, ds4Bt, sizeof(ds4Bt)));
    CHECK(std::abs(int(ds4Bt[3]) - 204) <= 1);
    uint32_t ds4AfterCrc = 0;
    std::memcpy(&ds4AfterCrc, ds4Bt + 74, sizeof(ds4AfterCrc));
    CHECK(ds4AfterCrc == adz::BtHidCrc32(ds4Bt, 74));

    CHECK(DeleteFileW(Ini));
    WaitForProfile(0, false);
}

void TestMath() {
    auto cfg = adz::ParseProfile("\xef\xbb\xbf[AntiDeadzone]\nEnabled=0\nLeftBuffer=-20\n"
                                 "RightBuffer=118\nLeftAntiDeadzone=NaN\nShape=Cross\n");
    CHECK(!cfg.enabled && cfg.left.anti == 0 && cfg.right.buffer == 1 && cfg.left.buffer == 0);
    CHECK(cfg.shape == adz::Shape::Cross);
    CHECK(adz::ParseProfile("[AntiDeadzone]\nShape=square").shape == adz::Shape::Square);
    for (auto shape : {adz::Shape::Circle, adz::Shape::Cross, adz::Shape::Square}) {
        double x = .01, y = 0;
        adz::Transform(x, y, {.25, .02}, shape);
        CHECK(x == 0 && y == 0);
        adz::Transform(x, y, {1, 0}, shape);
        CHECK(x == 0 && y == 0);
        x = -.3;
        y = .4;
        adz::Transform(x, y, {.2, .01}, shape);
        bool radial = shape == adz::Shape::Circle;
        CHECK(std::abs(x - (radial ? -.36 : -.44)) < 1e-9);
        CHECK(std::abs(y - (radial ? .48 : .52)) < 1e-9);
    }
}

HMODULE LocalModule(const wchar_t* file) {
    wchar_t full[MAX_PATH];
    CHECK(GetFullPathNameW(file, _countof(full), full, nullptr) < _countof(full));
    HMODULE dll = LoadLibraryW(full);
    CHECK(dll != nullptr && FindResourceW(dll, MAKEINTRESOURCEW(1), RT_RCDATA));
    return dll;
}

void TestProxies() {
    for (auto name : {L"xinput1_3.dll", L"xinput1_4.dll", L"xinput9_1_0.dll"}) {
        const bool legacy = wcscmp(name, L"xinput9_1_0.dll") == 0;
        if (!legacy) CHECK(CopyFileW(L"xinput.dll", name, FALSE));
        auto dll = LocalModule(name);
        auto get = reinterpret_cast<PFN_XInputGetState>(GetProcAddress(dll, "XInputGetState"));
        CHECK(get && get == reinterpret_cast<PFN_XInputGetState>(GetProcAddress(dll, MAKEINTRESOURCEA(legacy ? 4 : 2))));
        if (!legacy) CHECK(GetProcAddress(dll, MAKEINTRESOURCEA(100)));
        auto system = adz::SystemDll(name);
        if (!system) system = adz::SystemDll(L"xinput1_4.dll");
        CHECK(system && system != dll);
        auto real = reinterpret_cast<PFN_XInputGetState>(GetProcAddress(system, "XInputGetState"));
        ADZ_XINPUT_STATE state{};
        CHECK(real && get(0, &state) == real(0, &state));
        CHECK(get(9, &state) == real(9, &state));
    }
    auto version = LocalModule(L"version.dll");
    auto size = reinterpret_cast<decltype(&GetFileVersionInfoSizeW)>(GetProcAddress(version, "GetFileVersionInfoSizeW"));
    auto info = reinterpret_cast<decltype(&GetFileVersionInfoW)>(GetProcAddress(version, "GetFileVersionInfoW"));
    auto query = reinterpret_cast<decltype(&VerQueryValueW)>(GetProcAddress(version, "VerQueryValueW"));
    CHECK(size && info && query);
    DWORD handle{};
    DWORD n = size(L"version.dll", &handle);
    CHECK(n > 0);
    std::vector<BYTE> data(n);
    CHECK(info(L"version.dll", 0, n, data.data()));
    void* value{};
    UINT length{};
    CHECK(query(data.data(), L"\\StringFileInfo\\040904B0\\ProductName", &value, &length));
    CHECK(length > 0 && wcscmp(static_cast<LPCWSTR>(value), L"RHI Anti-Deadzone") == 0);
    auto dinput8 = LocalModule(L"dinput8.dll");
    auto diCreate = GetProcAddress(dinput8, "DirectInput8Create");
    auto diJoy = GetProcAddress(dinput8, "GetdfDIJoystick");
    CHECK(diCreate && diJoy);
}

} // namespace

int main() {
    TestMath();
    TestLiveInput();
    TestDInput8();
    TestPlayStationHid();
    TestProxies();
    std::puts("Passed stick math, live XInput/WGI/DirectInput8/DualSense-DS4 readings, atomic reload, proxy ABI and forwarding.");
}
