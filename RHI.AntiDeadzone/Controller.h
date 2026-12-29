// RHI Anti-Deadzone. Derived from RicardoMercy's Anti-Deadzone Manager (MIT, see LICENSE).
#pragma once
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <algorithm>
#include <charconv>
#include <cmath>
#include <string_view>

namespace adz {

enum class Shape { Circle, Cross, Square };

struct Stick {
    double anti = 0;
    double buffer = 0;
};

struct Profile {
    bool enabled = false;
    Shape shape = Shape::Circle;
    Stick left;
    Stick right;
};

// Normalise both XInput and WGI to [-1, 1]. Upstream's linear remap between
// the minimum output and full deflection simplifies to anti + (1 - anti) * magnitude.
inline void Transform(double& x, double& y, Stick stick, Shape shape) {
    if (stick.anti <= 0) return;
    auto boost = [stick](double magnitude) {
        return stick.anti + (1 - stick.anti) * (std::min)(magnitude, 1.);
    };
    if (shape == Shape::Circle) {
        double length = std::sqrt(x * x + y * y);
        if (length == 0 || length < stick.buffer) {
            x = y = 0;
            return;
        }
        const double scale = boost(length) / length;
        x = std::clamp(x * scale, -1., 1.);
        y = std::clamp(y * scale, -1., 1.);
    } else {
        // Cross and Square use the same per-axis path in the upstream formula.
        auto axis = [&](double value) {
            const double magnitude = std::abs(value);
            return magnitude <= stick.buffer ? 0. : std::copysign(boost(magnitude), value);
        };
        x = axis(x);
        y = axis(y);
    }
}

inline void Transform(SHORT& x, SHORT& y, Stick stick, Shape shape) {
    if (stick.anti <= 0) return; // Preserve -32768 exactly on untouched axes.
    constexpr double maxStick = 32767.;
    double normX = (std::max)(-1., x / maxStick);
    double normY = (std::max)(-1., y / maxStick);
    Transform(normX, normY, stick, shape);
    x = static_cast<SHORT>(std::round(normX * maxStick));
    y = static_cast<SHORT>(std::round(normY * maxStick));
}

inline std::string_view Trim(std::string_view s) {
    size_t start = s.find_first_not_of(" \t\r");
    if (start == s.npos) return {};
    return s.substr(start, s.find_last_not_of(" \t\r") - start + 1);
}

inline bool Equal(std::string_view a, std::string_view b) {
    return a.size() == b.size() && _strnicmp(a.data(), b.data(), a.size()) == 0;
}

inline double Percent(std::string_view s) {
    double p = 0;
    const auto end = s.data() + s.size();
    auto result = std::from_chars(s.data(), end, p);
    if (result.ec != std::errc{} || result.ptr != end || !std::isfinite(p)) return 0;
    return std::clamp(p, 0., 100.) / 100.;
}

inline Profile ParseProfile(std::string_view text) {
    Profile value{};
    bool inSection = false;
    if (text.starts_with("\xEF\xBB\xBF")) text.remove_prefix(3);
    while (!text.empty()) {
        auto end = text.find('\n');
        auto line = Trim(text.substr(0, end));
        text.remove_prefix(end == text.npos ? text.size() : end + 1);
        if (line.empty() || line.front() == ';' || line.front() == '#') continue;
        if (line.front() == '[') {
            inSection = Equal(line, "[AntiDeadzone]");
            continue;
        }
        auto split = line.find('=');
        if (!inSection || split == line.npos) continue;
        auto key = Trim(line.substr(0, split));
        auto item = Trim(line.substr(split + 1));
        if (item.empty()) continue;
        if (Equal(key, "Enabled")) value.enabled = item == "1";
        else if (Equal(key, "LeftAntiDeadzone")) value.left.anti = Percent(item);
        else if (Equal(key, "LeftBuffer")) value.left.buffer = Percent(item);
        else if (Equal(key, "RightAntiDeadzone")) value.right.anti = Percent(item);
        else if (Equal(key, "RightBuffer")) value.right.buffer = Percent(item);
        else if (Equal(key, "Shape")) {
            value.shape = Equal(item, "cross") ? Shape::Cross :
                          Equal(item, "square") ? Shape::Square : Shape::Circle;
        }
    }
    return value;
}

inline SRWLOCK profileLock = SRWLOCK_INIT;
inline Profile profile{};

inline Profile CurrentProfile() {
    AcquireSRWLockShared(&profileLock);
    auto snapshot = profile;
    ReleaseSRWLockShared(&profileLock);
    return snapshot;
}

inline void Reload(const wchar_t* path) {
    // One open, one snapshot, even when RHI atomically replaces the file.
    HANDLE file = CreateFileW(path, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
                              nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
    Profile next{};
    if (file == INVALID_HANDLE_VALUE) {
        if (GetLastError() != ERROR_FILE_NOT_FOUND) return;
    } else {
        char bytes[4096];
        DWORD size = 0;
        BOOL ok = ReadFile(file, bytes, sizeof(bytes), &size, nullptr);
        CloseHandle(file);
        if (ok && size < sizeof(bytes)) next = ParseProfile({bytes, size});
    }
    AcquireSRWLockExclusive(&profileLock);
    profile = next;
    ReleaseSRWLockExclusive(&profileLock);
}

// The worker is pinned for the host process lifetime. No config I/O or file
// attribute calls occur in the game's input polling loop. A directory notification
// catches same-size replacements even on volumes with coarse timestamps.
inline DWORD WatchProfile(HMODULE module) {
    wchar_t directory[32768];
    const auto length = GetModuleFileNameW(module, directory, _countof(directory));
    if (!length || length >= _countof(directory)) return 0;
    auto slash = wcsrchr(directory, L'\\');
    if (!slash) return 0;
    slash[1] = 0;
    wchar_t file[32768];
    if (_snwprintf_s(file, _countof(file), _TRUNCATE, L"%sRHI.AntiDeadzone.ini", directory) < 0) return 0;
    HANDLE change = FindFirstChangeNotificationW(directory, FALSE,
        FILE_NOTIFY_CHANGE_FILE_NAME | FILE_NOTIFY_CHANGE_LAST_WRITE);
    for (;;) {
        Reload(file);
        if (change == INVALID_HANDLE_VALUE) {
            Sleep(250);
            continue;
        }
        if (WaitForSingleObject(change, INFINITE) != WAIT_OBJECT_0 || !FindNextChangeNotification(change)) {
            FindCloseChangeNotification(change);
            change = INVALID_HANDLE_VALUE;
        }
        Sleep(25); // Coalesce bursts of slider changes and unrelated writes in the game folder.
    }
}

// Use an absolute path even when the host loaded the proxy under the same basename.
inline HMODULE SystemDll(const wchar_t* name) {
    wchar_t path[MAX_PATH];
    const auto length = GetSystemDirectoryW(path, _countof(path));
    if (!length || length + wcslen(name) + 2 > _countof(path)) return nullptr;
    path[length] = L'\\';
    wcscpy_s(path + length + 1, _countof(path) - length - 1, name);
    return LoadLibraryExW(path, nullptr, LOAD_LIBRARY_SEARCH_SYSTEM32);
}

inline void StartWorker(HMODULE module, LPTHREAD_START_ROUTINE worker) {
    // Worker startup is deferred by Windows until DllMain returns. Never wait here.
    HMODULE pinned = nullptr;
    if (!GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_PIN,
                           reinterpret_cast<LPCWSTR>(module), &pinned)) return;
    HANDLE thread = CreateThread(nullptr, 1024 * 1024, worker, pinned, STACK_SIZE_PARAM_IS_A_RESERVATION, nullptr);
    if (thread) CloseHandle(thread);
}

} // namespace adz
