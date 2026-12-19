// QuickSwitch.cpp -- Official ReShade add-on (RHI.QuickSwitch.addon64 / .addon32) for RHI Quick Switch.
// Uses ReShade's native addon_event callbacks (zero dummy D3D12 device, zero vtable patching)
// to track DX12 gpu_only resources + DX11/DX10 IDXGIDevice3, evict VRAM cleanly on RHI "EVICT",
// and restore residency on RHI "RESUME".
//
// Pipe protocol: \\.\pipe\RHI_QuickSwitch_<pid>
//   "EVICT\n"  -> parks render thread at Present, waits for GPU idle, calls ID3D12Device::Evict / IDXGIDevice3::Trim
//   "RESUME\n" -> calls ID3D12Device::MakeResident on all evicted resources, unparks Present
//   "PING\n"   -> replies "PONG api=... tracked=... evicted=...\n"

#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <d3d12.h>
#include <d3d11.h>
#include <dxgi1_3.h>
#include <reshade.hpp>

#include <algorithm>
#include <atomic>
#include <condition_variable>
#include <cstdio>
#include <mutex>
#include <string>
#include <tuple>
#include <unordered_map>
#include <vector>

#pragma comment(lib, "dxgi.lib")

extern "C" __declspec(dllexport) const char* NAME = "RHI Quick Switch";
extern "C" __declspec(dllexport) const char* DESCRIPTION =
    "Evicts DX12/DX11 VRAM when RHI Quick Switch suspends a game and restores residency on resume.";

namespace {

enum class EvictState : int {
    Running  = 0,
    Evicting = 1,
    Evicted  = 2,
};

struct TrackedResource {
    ID3D12Device* d3d12Device;
    UINT64 estBytes;
};

struct DeviceInfo {
    reshade::api::device_api api;
    ID3D12Device* d3d12Device;
    IUnknown* dxgiOwnerDevice; // non-owning; QueryInterface(IDXGIDevice3) only on demand during EVICT
};

std::mutex g_trackMutex;
std::unordered_map<reshade::api::device*, DeviceInfo> g_devices;
std::unordered_map<ID3D12Pageable*, TrackedResource> g_liveResources;
std::vector<std::pair<ID3D12Device*, ID3D12Pageable*>> g_evictedResources;

reshade::api::command_queue* g_graphicsQueue = nullptr;

std::mutex g_stateMutex;
std::condition_variable g_stateCv;
std::condition_variable g_parkedCv;
std::atomic<int> g_state{ static_cast<int>(EvictState::Running) };
std::atomic<bool> g_renderParked{ false };
std::atomic<bool> g_shutdown{ false };
std::mutex g_workerMutex;
HANDLE g_workerThread = nullptr;
HANDLE g_stopEvent = nullptr;

static DWORD WINAPI PipeServerThread(LPVOID);

static void StartPipeServerOnce() {
    std::lock_guard<std::mutex> lk(g_workerMutex);
    if (g_workerThread != nullptr) return;
    g_shutdown.store(false, std::memory_order_release);
    g_stopEvent = CreateEventW(nullptr, TRUE, FALSE, nullptr);
    g_workerThread = CreateThread(nullptr, 0, PipeServerThread, nullptr, 0, nullptr);
}

static void StopPipeServer() {
    HANDLE thread = nullptr;
    HANDLE stopEvt = nullptr;
    {
        std::lock_guard<std::mutex> lk(g_workerMutex);
        g_shutdown.store(true, std::memory_order_release);
        thread = g_workerThread;
        stopEvt = g_stopEvent;
        g_workerThread = nullptr;
        g_stopEvent = nullptr;
    }
    if (stopEvt) SetEvent(stopEvt);
    g_state.store(static_cast<int>(EvictState::Running), std::memory_order_release);
    g_stateCv.notify_all();
    g_parkedCv.notify_all();
    if (thread) {
        WaitForSingleObject(thread, 1500);
        CloseHandle(thread);
    }
    if (stopEvt) CloseHandle(stopEvt);
}

void LogMsg(const char* fmt, ...) {
    char buf[512];
    va_list ap;
    va_start(ap, fmt);
    vsnprintf(buf, sizeof(buf), fmt, ap);
    va_end(ap);

    char path[MAX_PATH];
    if (GetEnvironmentVariableA("LOCALAPPDATA", path, MAX_PATH) > 0) {
        char logPath[MAX_PATH];
        snprintf(logPath, sizeof(logPath), "%s\\RHI\\Logs\\quick_switch_%lu.log", path, GetCurrentProcessId());
        FILE* f = nullptr;
        if (fopen_s(&f, logPath, "a") == 0 && f) {
            SYSTEMTIME st;
            GetLocalTime(&st);
            fprintf(f, "[%02d:%02d:%02d.%03d] %s\n", st.wHour, st.wMinute, st.wSecond, st.wMilliseconds, buf);
            fclose(f);
        }
    }
}

static UINT64 EstimateBytes(const reshade::api::resource_desc& desc) {
    if (desc.type == reshade::api::resource_type::buffer)
        return desc.buffer.size;
    UINT64 w = desc.texture.width > 0 ? desc.texture.width : 1;
    UINT64 h = desc.texture.height > 0 ? desc.texture.height : 1;
    UINT64 d = desc.texture.depth_or_layers > 0 ? desc.texture.depth_or_layers : 1;
    return w * h * d * 4ULL;
}

static void OnInitDevice(reshade::api::device* device) {
    if (!device) return;
    auto api = device->get_api();
    DeviceInfo info{ api, nullptr, nullptr };
    if (api == reshade::api::device_api::d3d12) {
        info.d3d12Device = reinterpret_cast<ID3D12Device*>(device->get_native());
        LogMsg("init_device: D3D12 (%p)", info.d3d12Device);
    } else if (api == reshade::api::device_api::d3d11 || api == reshade::api::device_api::d3d10) {
        // Store non-owning pointer only — holding an AddRef'd IDXGIDevice3 prevents the game's
        // D3D11/D3D10 device refcount from reaching 0 on exit and stalls shutdown.
        info.dxgiOwnerDevice = reinterpret_cast<IUnknown*>(device->get_native());
        LogMsg("init_device: %s (%p)",
               api == reshade::api::device_api::d3d11 ? "D3D11" : "D3D10", info.dxgiOwnerDevice);
    } else {
        LogMsg("init_device: api=%d", static_cast<int>(api));
    }
    std::lock_guard<std::mutex> lock(g_trackMutex);
    g_devices[device] = info;
}

static void OnDestroyDevice(reshade::api::device* device) {
    bool allGone = false;
    {
        std::lock_guard<std::mutex> lock(g_trackMutex);
        auto it = g_devices.find(device);
        if (it != g_devices.end()) {
            ID3D12Device* deadD12 = it->second.d3d12Device;
            g_devices.erase(it);
            if (deadD12) {
                for (auto rit = g_liveResources.begin(); rit != g_liveResources.end(); ) {
                    if (rit->second.d3d12Device == deadD12) rit = g_liveResources.erase(rit);
                    else ++rit;
                }
                g_evictedResources.erase(
                    std::remove_if(g_evictedResources.begin(), g_evictedResources.end(),
                        [deadD12](const auto& p) { return p.first == deadD12; }),
                    g_evictedResources.end());
            }
        }
        allGone = g_devices.empty();
        if (allGone) {
            g_graphicsQueue = nullptr;
            g_liveResources.clear();
            g_evictedResources.clear();
        }
    }
    // Only stop the pipe server when the LAST ReShade device in the process is destroyed
    // (a temporary secondary D3D11 video/overlay device closing must never kill the pipe
    // while the main D3D12 game device is still running).
    if (allGone) StopPipeServer();
}

static void OnInitCommandQueue(reshade::api::command_queue* queue) {
    if (!queue) return;
    if ((queue->get_type() & reshade::api::command_queue_type::graphics) != reshade::api::command_queue_type::graphics)
        return;
    bool captured = false;
    {
        std::lock_guard<std::mutex> lock(g_trackMutex);
        if (g_graphicsQueue == nullptr) {
            g_graphicsQueue = queue;
            captured = true;
        }
    }
    if (captured) {
        LogMsg("init_command_queue: graphics queue captured (%p)", queue);
        StartPipeServerOnce();
    }
}

static void OnDestroyCommandQueue(reshade::api::command_queue* queue) {
    std::lock_guard<std::mutex> lock(g_trackMutex);
    if (g_graphicsQueue == queue)
        g_graphicsQueue = nullptr;
}

static void OnInitResource(
    reshade::api::device* device,
    const reshade::api::resource_desc& desc,
    const reshade::api::subresource_data*,
    reshade::api::resource_usage,
    reshade::api::resource resource)
{
    if (!device || resource.handle == 0) return;
    if (device->get_api() != reshade::api::device_api::d3d12) return;
    if (desc.heap != reshade::api::memory_heap::gpu_only) return;

    UINT64 est = EstimateBytes(desc);
    // Only track >= 256 KB allocations (covers ~98% of VRAM while skipping tens of thousands of tiny UE5 buffers)
    if (est < 256ULL * 1024ULL) return;

    auto* d12 = reinterpret_cast<ID3D12Device*>(device->get_native());
    auto* pageable = reinterpret_cast<ID3D12Pageable*>(resource.handle);
    if (!d12 || !pageable) return;

    std::lock_guard<std::mutex> lock(g_trackMutex);
    g_liveResources[pageable] = { d12, est };
}

static void OnDestroyResource(reshade::api::device*, reshade::api::resource resource) {
    if (resource.handle == 0) return;
    auto* pageable = reinterpret_cast<ID3D12Pageable*>(resource.handle);
    std::lock_guard<std::mutex> lock(g_trackMutex);
    g_liveResources.erase(pageable);
}

static void OnPresent(
    reshade::api::command_queue*,
    reshade::api::swapchain*,
    const reshade::api::rect*,
    const reshade::api::rect*,
    uint32_t,
    const reshade::api::rect*)
{
    if (g_state.load(std::memory_order_acquire) == static_cast<int>(EvictState::Running))
        return;

    std::unique_lock<std::mutex> lk(g_stateMutex);
    g_renderParked.store(true, std::memory_order_release);
    g_parkedCv.notify_all();
    g_stateCv.wait(lk, [] {
        return g_state.load(std::memory_order_acquire) == static_cast<int>(EvictState::Running)
            || g_shutdown.load(std::memory_order_acquire);
    });
    g_renderParked.store(false, std::memory_order_release);
}

std::string HandleEvictCommand() {
    if (g_state.load(std::memory_order_acquire) == static_cast<int>(EvictState::Evicted))
        return "OK evicted=0 tracked=0 mb=0 note=already_evicted\n";

    ULONGLONG t0 = GetTickCount64();
    LogMsg("EVICT requested (tracked=%zu)", g_liveResources.size());

    // 1. Determine active graphics APIs across all live devices.
    // Prefer D3D12 eviction when any D3D12 device is live (even if a secondary D3D11 helper
    // device also exists for video playback / overlays).
    bool hasD3d12 = false;
    std::vector<std::pair<reshade::api::device_api, IDXGIDevice3*>> dxgiDevices;
    {
        std::lock_guard<std::mutex> lock(g_trackMutex);
        for (const auto& [_, info] : g_devices) {
            if (info.api == reshade::api::device_api::d3d12) hasD3d12 = true;
            if (info.dxgiOwnerDevice) {
                IDXGIDevice3* dxgi3 = nullptr;
                if (SUCCEEDED(info.dxgiOwnerDevice->QueryInterface(IID_PPV_ARGS(&dxgi3))) && dxgi3)
                    dxgiDevices.emplace_back(info.api, dxgi3);
            }
        }
    }

    // Call IDXGIDevice3::Trim() on any live D3D11/D3D10 devices BEFORE parking OnPresent()
    // (avoids ABBA deadlock with D3D11 device lock in wrappers like GD3D11).
    if (!dxgiDevices.empty()) {
        reshade::api::device_api primaryDxgiApi = dxgiDevices[0].first;
        for (auto& [_, dxgi3] : dxgiDevices) {
            dxgi3->Trim();
            dxgi3->Release();
        }
        if (!hasD3d12) {
            {
                std::unique_lock<std::mutex> lk(g_stateMutex);
                g_state.store(static_cast<int>(EvictState::Evicting), std::memory_order_release);
                g_parkedCv.wait_for(lk, std::chrono::milliseconds(400), [] {
                    return g_renderParked.load(std::memory_order_acquire) || g_shutdown.load(std::memory_order_acquire);
                });
            }
            g_state.store(static_cast<int>(EvictState::Evicted), std::memory_order_release);
            const char* apiTag = (primaryDxgiApi == reshade::api::device_api::d3d10) ? "d3d10" : "d3d11";
            LogMsg("EVICT (%s): IDXGIDevice3::Trim() called in %llu ms", apiTag, GetTickCount64() - t0);
            char reply[96];
            snprintf(reply, sizeof(reply), "OK api=%s trimmed=1\n", apiTag);
            return reply;
        }
    }

    // 2. DX12 / DX9 / GL / Vulkan path: park Present() at a clean frame boundary (wait up to 400 ms).
    // NOTE: Do NOT call queue->wait_idle() while OnPresent is parked — ReShade's Present holds
    // the queue lock, which would deadlock. D3D12's ID3D12Device::Evict() safely defers physical
    // eviction until any in-flight GPU fence completes.
    {
        std::unique_lock<std::mutex> lk(g_stateMutex);
        g_state.store(static_cast<int>(EvictState::Evicting), std::memory_order_release);
        g_parkedCv.wait_for(lk, std::chrono::milliseconds(400), [] {
            return g_renderParked.load(std::memory_order_acquire) || g_shutdown.load(std::memory_order_acquire);
        });
    }

    // 3b. DX12 path: Evict tracked gpu_only resources in batches of 64 (fallback 1-by-1 if a batch fails,
    // e.g. placed resources whose residency is owned by their parent ID3D12Heap)
    std::unordered_map<ID3D12Device*, std::vector<std::pair<ID3D12Pageable*, UINT64>>> byDevice;
    size_t totalTracked = 0;
    {
        std::lock_guard<std::mutex> lock(g_trackMutex);
        totalTracked = g_liveResources.size();
        for (const auto& kv : g_liveResources)
            byDevice[kv.second.d3d12Device].emplace_back(kv.first, kv.second.estBytes);
    }

    size_t evictedCount = 0;
    size_t failedCount = 0;
    HRESULT firstFailHr = S_OK;
    UINT64 evictedBytes = 0;
    std::vector<std::pair<ID3D12Device*, ID3D12Pageable*>> newlyEvicted;
    newlyEvicted.reserve(totalTracked);

    const size_t batch = 64;
    ID3D12Pageable* batchPtrs[batch];
    for (auto& [dev, list] : byDevice) {
        if (!dev) continue;
        for (size_t i = 0; i < list.size(); i += batch) {
            // Hard safety ceiling: never let EVICT run longer than 2.5 seconds
            if (GetTickCount64() - t0 > 2500) break;

            UINT n = static_cast<UINT>(std::min(batch, list.size() - i));
            for (UINT j = 0; j < n; j++) batchPtrs[j] = list[i + j].first;
            HRESULT hr = dev->Evict(n, batchPtrs);
            if (SUCCEEDED(hr)) {
                for (UINT j = 0; j < n; j++) {
                    newlyEvicted.emplace_back(dev, list[i + j].first);
                    evictedCount++;
                    evictedBytes += list[i + j].second;
                }
            } else {
                if (firstFailHr == S_OK) firstFailHr = hr;
                for (UINT j = 0; j < n; j++) {
                    ID3D12Pageable* one[1] = { list[i + j].first };
                    HRESULT hr1 = dev->Evict(1, one);
                    if (SUCCEEDED(hr1)) {
                        newlyEvicted.emplace_back(dev, list[i + j].first);
                        evictedCount++;
                        evictedBytes += list[i + j].second;
                    } else {
                        if (firstFailHr == S_OK) firstFailHr = hr1;
                        failedCount++;
                    }
                }
            }
        }
    }

    {
        std::lock_guard<std::mutex> lock(g_trackMutex);
        g_evictedResources = std::move(newlyEvicted);
    }

    g_state.store(static_cast<int>(EvictState::Evicted), std::memory_order_release);

    UINT64 mb = evictedBytes / (1024ULL * 1024ULL);
    ULONGLONG elapsed = GetTickCount64() - t0;
    LogMsg("EVICT (D3D12): %zu/%zu evicted (~%llu MB), %zu skipped (firstFail=0x%08X, parked=%d, %llu ms)",
           evictedCount, totalTracked, mb, failedCount, (unsigned)firstFailHr, g_renderParked.load() ? 1 : 0, elapsed);

    char reply[192];
    snprintf(reply, sizeof(reply), "OK api=d3d12 evicted=%zu tracked=%zu mb=%llu ms=%llu\n",
             evictedCount, totalTracked, mb, elapsed);
    return reply;
}

std::string HandleResumeCommand() {
    std::vector<std::pair<ID3D12Device*, ID3D12Pageable*>> toRestore;
    {
        std::lock_guard<std::mutex> lock(g_trackMutex);
        toRestore.swap(g_evictedResources);
    }

    size_t restored = 0;
    size_t failed = 0;

    std::unordered_map<ID3D12Device*, std::vector<ID3D12Pageable*>> byDevice;
    {
        std::lock_guard<std::mutex> lock(g_trackMutex);
        for (const auto& [dev, pageable] : toRestore) {
            if (g_liveResources.find(pageable) != g_liveResources.end())
                byDevice[dev].push_back(pageable);
        }
    }

    for (auto& [dev, list] : byDevice) {
        const size_t batch = 64;
        for (size_t i = 0; i < list.size(); i += batch) {
            UINT n = static_cast<UINT>(std::min(batch, list.size() - i));
            HRESULT hr = dev->MakeResident(n, &list[i]);
            if (SUCCEEDED(hr)) {
                restored += n;
            } else {
                for (UINT j = 0; j < n; j++) {
                    if (SUCCEEDED(dev->MakeResident(1, &list[i + j]))) restored++;
                    else failed++;
                }
            }
        }
    }

    {
        std::lock_guard<std::mutex> lk(g_stateMutex);
        g_state.store(static_cast<int>(EvictState::Running), std::memory_order_release);
    }
    g_stateCv.notify_all();

    LogMsg("RESUME done: %zu restored, %zu failed", restored, failed);
    char reply[128];
    snprintf(reply, sizeof(reply), "OK restored=%zu failed=%zu\n", restored, failed);
    return reply;
}

DWORD WINAPI PipeServerThread(LPVOID) {
    LogMsg("RHI.QuickSwitch pipe server started in PID %lu", GetCurrentProcessId());

    char pipeName[128];
    snprintf(pipeName, sizeof(pipeName), "\\\\.\\pipe\\RHI_QuickSwitch_%lu", GetCurrentProcessId());

    HANDLE ioEvt = CreateEventW(nullptr, TRUE, FALSE, nullptr);
    if (!ioEvt) return 0;

    while (!g_shutdown.load(std::memory_order_acquire)) {
        HANDLE hPipe = CreateNamedPipeA(
            pipeName,
            PIPE_ACCESS_DUPLEX | FILE_FLAG_OVERLAPPED,
            PIPE_TYPE_BYTE | PIPE_READMODE_BYTE | PIPE_WAIT,
            1, 1024, 1024, 0, nullptr);

        if (hPipe == INVALID_HANDLE_VALUE) {
            if (g_stopEvent && WaitForSingleObject(g_stopEvent, 250) == WAIT_OBJECT_0) break;
            continue;
        }

        ResetEvent(ioEvt);
        OVERLAPPED ov = {};
        ov.hEvent = ioEvt;
        BOOL connected = ConnectNamedPipe(hPipe, &ov);
        if (!connected) {
            DWORD err = GetLastError();
            if (err == ERROR_IO_PENDING) {
                HANDLE waits[2] = { ioEvt, g_stopEvent };
                DWORD waitCount = g_stopEvent ? 2 : 1;
                DWORD wr = WaitForMultipleObjects(waitCount, waits, FALSE, INFINITE);
                if (wr == WAIT_OBJECT_0) {
                    DWORD dummy = 0;
                    connected = GetOverlappedResult(hPipe, &ov, &dummy, FALSE);
                } else {
                    CancelIo(hPipe);
                    CloseHandle(hPipe);
                    break;
                }
            } else if (err == ERROR_PIPE_CONNECTED) {
                connected = TRUE;
            }
        }

        if (connected && !g_shutdown.load(std::memory_order_acquire)) {
            char req[128] = {};
            DWORD bytesRead = 0;
            ResetEvent(ioEvt);
            OVERLAPPED rov = {};
            rov.hEvent = ioEvt;
            BOOL rok = ReadFile(hPipe, req, sizeof(req) - 1, &bytesRead, &rov);
            if (!rok && GetLastError() == ERROR_IO_PENDING) {
                HANDLE waits[2] = { ioEvt, g_stopEvent };
                DWORD wr = WaitForMultipleObjects(g_stopEvent ? 2 : 1, waits, FALSE, 2000);
                if (wr == WAIT_OBJECT_0)
                    rok = GetOverlappedResult(hPipe, &rov, &bytesRead, FALSE);
                else
                    CancelIo(hPipe);
            }

            if (rok && bytesRead > 0) {
                std::string cmd(req, bytesRead);
                while (!cmd.empty() && (cmd.back() == '\r' || cmd.back() == '\n' || cmd.back() == ' '))
                    cmd.pop_back();

                std::string reply;
                if (cmd == "EVICT") {
                    reply = HandleEvictCommand();
                } else if (cmd == "RESUME") {
                    reply = HandleResumeCommand();
                } else if (cmd == "PING") {
                    std::lock_guard<std::mutex> lock(g_trackMutex);
                    int primaryApi = 0;
                    for (const auto& [_, info] : g_devices) {
                        if (info.api == reshade::api::device_api::d3d12) { primaryApi = static_cast<int>(info.api); break; }
                        if (primaryApi == 0) primaryApi = static_cast<int>(info.api);
                    }
                    char buf[128];
                    snprintf(buf, sizeof(buf), "PONG api=%d devices=%zu tracked=%zu evicted=%zu\n",
                             primaryApi, g_devices.size(), g_liveResources.size(), g_evictedResources.size());
                    reply = buf;
                } else {
                    reply = "ERR unknown\n";
                }

                DWORD written = 0;
                ResetEvent(ioEvt);
                OVERLAPPED wov = {};
                wov.hEvent = ioEvt;
                if (!WriteFile(hPipe, reply.data(), static_cast<DWORD>(reply.size()), &written, &wov)
                    && GetLastError() == ERROR_IO_PENDING) {
                    WaitForSingleObject(ioEvt, 2000);
                    GetOverlappedResult(hPipe, &wov, &written, FALSE);
                }
                FlushFileBuffers(hPipe);
            }
        }

        DisconnectNamedPipe(hPipe);
        CloseHandle(hPipe);
    }

    CloseHandle(ioEvt);
    LogMsg("RHI.QuickSwitch pipe server exited cleanly");
    return 0;
}

} // namespace

BOOL WINAPI DllMain(HINSTANCE hinst, DWORD reason, LPVOID) {
    if (reason == DLL_PROCESS_ATTACH) {
        DisableThreadLibraryCalls(hinst);
        if (!reshade::register_addon(hinst))
            return FALSE;
        reshade::register_event<reshade::addon_event::init_device>(OnInitDevice);
        reshade::register_event<reshade::addon_event::destroy_device>(OnDestroyDevice);
        reshade::register_event<reshade::addon_event::init_command_queue>(OnInitCommandQueue);
        reshade::register_event<reshade::addon_event::destroy_command_queue>(OnDestroyCommandQueue);
        reshade::register_event<reshade::addon_event::init_resource>(OnInitResource);
        reshade::register_event<reshade::addon_event::destroy_resource>(OnDestroyResource);
        reshade::register_event<reshade::addon_event::present>(OnPresent);
    } else if (reason == DLL_PROCESS_DETACH) {
        g_shutdown.store(true, std::memory_order_release);
        if (g_stopEvent) SetEvent(g_stopEvent);
        g_state.store(static_cast<int>(EvictState::Running), std::memory_order_release);
        g_stateCv.notify_all();
        g_parkedCv.notify_all();
        reshade::unregister_addon(hinst);
    }
    return TRUE;
}
