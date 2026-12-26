// GamePauser.cs -- optional "pause the game while the RHI overlay is open" (Settings › RHI overlay, off by default).
// Windows can't stop another program reading the controller (games read XInput directly, even in the
// background), so the only way to keep the game from reacting is to freeze its process: NtSuspendProcess
// when the overlay opens, NtResumeProcess when it closes. Every exit path resumes it, including RHI closing
// or crashing, so a game is never left frozen. Fails quietly (logged) when RHI isn't allowed to, e.g. an
// elevated game while RHI isn't in Admin Mode.
using System.Runtime.InteropServices;

using RenoDXCommander.Services;

namespace RenoDXCommander.Overlay;

internal static class GamePauser
{
    private const uint PROCESS_SUSPEND_RESUME = 0x0800;

    [DllImport("ntdll.dll")]
    private static extern int NtSuspendProcess(IntPtr process);

    [DllImport("ntdll.dll")]
    private static extern int NtResumeProcess(IntPtr process);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, int processId);

    private static readonly object Gate = new();
    private static IntPtr _handle;      // the paused game's process (open while paused)
    private static int _pid;
    private static bool _hooked;

    /// <summary>
    /// True when anti-cheat forbids pausing the game: its flags, or files in the game's folders or the running process's own.
    /// Reads the disk: not for the UI thread. Ask before every <see cref="Pause"/>.
    /// </summary>
    internal static bool IsBlockedByAntiCheat(bool isVacProtected, bool isDxvkBlacklisted, string? installPath, string? storeFolder, int pid = 0)
    {
        if (isVacProtected || isDxvkBlacklisted) return true;
        if (GameSuspendService.DetectAntiCheatForDirectory(installPath, storeFolder) != null) return true;
        var procDir = GameSuspendService.TryGetProcessDirectory(pid);
        if (string.IsNullOrEmpty(procDir)) return false;
        // Skip duplicate uncached disk scan when the running exe lives in the same installPath we just checked.
        if (!string.IsNullOrEmpty(installPath)
            && procDir.Replace('/', '\\').TrimEnd('\\').Equals(installPath.Replace('/', '\\').TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            return false;
        return GameSuspendService.DetectAntiCheatForDirectory(procDir, storeFolder) != null;
    }

    /// <summary>Freezes the process. False when it couldn't (already paused, access denied, …). Doesn't check for anti-cheat
    /// itself: only <c>OverlayWindow.PauseGameAsync</c> calls it, after <see cref="IsBlockedByAntiCheat"/>.</summary>
    internal static bool Pause(int pid)
    {
        lock (Gate)
        {
            if (_handle != IntPtr.Zero) return false;
            HookExit();
            var h = OpenProcess(PROCESS_SUSPEND_RESUME, false, pid);
            if (h == IntPtr.Zero)
            {
                CrashReporter.Log($"[GamePauser.Pause] Can't open PID {pid} (error {Marshal.GetLastWin32Error()}) — game not paused");
                return false;
            }
            int status = NtSuspendProcess(h);
            if (status != 0)
            {
                CrashReporter.Log($"[GamePauser.Pause] NtSuspendProcess failed (0x{status:X8}) — game not paused");
                NativeInterop.CloseHandle(h);
                return false;
            }
            _handle = h;
            _pid = pid;
            CrashReporter.Log($"[GamePauser.Pause] Game paused (PID {pid})");
            return true;
        }
    }

    /// <summary>Unfreezes the paused game, if any. Safe to call any number of times, from any thread.</summary>
    internal static void Resume()
    {
        lock (Gate)
        {
            if (_handle == IntPtr.Zero) return;
            int status = NtResumeProcess(_handle);
            NativeInterop.CloseHandle(_handle);
            _handle = IntPtr.Zero;
            CrashReporter.Log(status == 0
                ? $"[GamePauser.Resume] Game resumed (PID {_pid})"
                : $"[GamePauser.Resume] NtResumeProcess failed (0x{status:X8}) for PID {_pid}");
        }
    }

    /// <summary>
    /// Releases the overlay's hold on <paramref name="pid"/> without resuming it, used when the user
    /// clicks Suspend game from the overlay so closing the overlay won't immediately thaw the game.
    /// </summary>
    internal static void Detach(int pid)
    {
        lock (Gate)
        {
            if (_handle == IntPtr.Zero || _pid != pid) return;
            NativeInterop.CloseHandle(_handle);
            _handle = IntPtr.Zero;
            CrashReporter.Log($"[GamePauser.Detach] Handed PID {_pid} over to GameSuspendService");
        }
    }

    /// <summary>Resume on any way RHI goes away (close, crash), so the game never stays frozen.</summary>
    private static void HookExit()
    {
        if (_hooked) return;
        _hooked = true;
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Resume();
        AppDomain.CurrentDomain.UnhandledException += (_, _) => Resume();
    }
}
