// Adapted from RicardoMercy's Anti-Deadzone Manager (MIT, see LICENSE).
// WGI gamepads report named axes. Leave raw HIDs alone: the first four axes
// of a wheel, a flight stick or even a generic HID pad need not be two sticks.
#include "Controller.h"
#include <windows.gaming.input.h>
#include <wrl.h>
#include <wrl/wrappers/corewrappers.h>

using namespace ABI::Windows::Foundation;
using namespace ABI::Windows::Foundation::Collections;
using namespace ABI::Windows::Gaming::Input;
using namespace Microsoft::WRL;
using namespace Microsoft::WRL::Wrappers;

namespace {

using ReadFn = HRESULT(STDMETHODCALLTYPE*)(IGamepad*, GamepadReading*);
struct Entry {
    void** table;
    ReadFn read;
};

SRWLOCK tableLock = SRWLOCK_INIT;
Entry entries[8]{};
unsigned entryCount = 0;

HRESULT STDMETHODCALLTYPE ReadGamepad(IGamepad* pad, GamepadReading* out) {
    auto table = *reinterpret_cast<void***>(pad);
    ReadFn read = nullptr;
    AcquireSRWLockShared(&tableLock);
    for (unsigned i = 0; i < entryCount; ++i) {
        if (entries[i].table == table) {
            read = entries[i].read;
            break;
        }
    }
    ReleaseSRWLockShared(&tableLock);
    if (!read) return E_UNEXPECTED;

    // A wrapped gamepad may itself read a second IGamepad. Apply only once.
    static thread_local bool nested = false;
    if (nested) return read(pad, out);
    nested = true;
    HRESULT hr = read(pad, out);
    nested = false;
    if (FAILED(hr) || !out || !out->Timestamp) return hr;
    const auto cfg = adz::CurrentProfile();
    if (cfg.enabled) {
        adz::Transform(out->LeftThumbstickX, out->LeftThumbstickY, cfg.left, cfg.shape);
        adz::Transform(out->RightThumbstickX, out->RightThumbstickY, cfg.right, cfg.shape);
    }
    return hr;
}

void AttachGamepad(IGamepad* pad) {
    if (!pad) return;
    void** table = *reinterpret_cast<void***>(pad);
    // IInspectable, get_Vibration, put_Vibration, GetCurrentReading.
    void** slot = &table[8];
    AcquireSRWLockExclusive(&tableLock);
    auto original = *slot;
    bool seen = false;
    for (unsigned i = 0; i < entryCount; ++i) seen |= entries[i].table == table;
    auto replacement = reinterpret_cast<void*>(&ReadGamepad);
    DWORD previous{};
    if (!seen && entryCount < _countof(entries) && original && original != replacement &&
        VirtualProtect(slot, sizeof(*slot), PAGE_READWRITE, &previous)) {
        // Avoid losing another wrapper's newly installed function. Only replace
        // this interface slot, never overlay code or another module's detour.
        if (InterlockedCompareExchangePointer(slot, replacement, original) == original)
            entries[entryCount++] = {table, reinterpret_cast<ReadFn>(original)};
        VirtualProtect(slot, sizeof(*slot), previous, &previous);
    }
    ReleaseSRWLockExclusive(&tableLock);
}

} // namespace

void AttachPlayStationInput();

DWORD WINAPI WatchGamepads(LPVOID data) {
    AttachPlayStationInput();
    RoInitializeWrapper init(RO_INIT_MULTITHREADED);
    if (FAILED(init)) return 0;
    ComPtr<IGamepadStatics> pads;
    if (FAILED(RoGetActivationFactory(
        HStringReference(RuntimeClass_Windows_Gaming_Input_Gamepad).Get(), IID_PPV_ARGS(&pads)))) return 0;
    auto added = Callback<IEventHandler<Gamepad*>>([](IInspectable*, IGamepad* pad) -> HRESULT {
        AttachGamepad(pad);
        return S_OK;
    });
    EventRegistrationToken token{};
    if (added) pads->add_GamepadAdded(added.Get(), &token);
    ComPtr<IVectorView<Gamepad*>> list;
    UINT32 size = 0;
    if (SUCCEEDED(pads->get_Gamepads(&list)) && list && SUCCEEDED(list->get_Size(&size))) {
        for (UINT32 i = 0; i < size; ++i) {
            ComPtr<IGamepad> pad;
            if (SUCCEEDED(list->GetAt(i, &pad))) AttachGamepad(pad.Get());
        }
    }
    list.Reset();
    // Re-scan once after a short delay for delay-loaded SDL2/SDL3/libScePad modules
    Sleep(1200);
    AttachPlayStationInput();
    return adz::WatchProfile(static_cast<HMODULE>(data));
}
