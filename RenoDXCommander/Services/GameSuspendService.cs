// GameSuspendService.cs -- Same-session Suspend & Resume for single-player PC games:
//   1. Hides visible top-level windows with ShowWindowAsync (never blocking on a frozen message queue).
//   2. Freezes the game's process tree with ntdll!NtSuspendProcess (0% CPU / GPU compute).
//   3. Flushes physical RAM pages out to pagefile.sys via psapi!EmptyWorkingSet so the next game gets full RAM.
//   4. Persists PID + process start-time ticks to suspended_games.json so a crashed/killed RHI thaws them on next start.
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.Services;

public sealed class GameSuspendService : IGameSuspendService
{
    private const uint PROCESS_SUSPEND_RESUME    = 0x0800;
    private const uint PROCESS_SET_QUOTA         = 0x0100;
    private const uint PROCESS_SET_INFORMATION   = 0x0200;
    private const uint PROCESS_QUERY_INFORMATION = 0x0400;
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    private const int ProcessMemoryPriority      = 0;
    private const uint MEMORY_PRIORITY_VERY_LOW  = 1;
    private const uint MEMORY_PRIORITY_NORMAL    = 5;
    private const int D3DKMT_SCHEDULINGPRIORITYCLASS_IDLE   = 0;
    private const int D3DKMT_SCHEDULINGPRIORITYCLASS_NORMAL = 2;
    private const int SW_HIDE     = 0;
    private const int SW_RESTORE  = 9;
    private const int SW_SHOW     = 5;
    private const int SW_MINIMIZE = 6;
    private const int ERROR_ACCESS_DENIED = 5;

    // Background/overlay/utility apps that must never be suspended even if launched alongside a game
    internal static readonly HashSet<string> NeverSuspendProcessNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "RHI", "RHI.DropHelper", "RHI.Cli",
        "LosslessScaling", "RTSS", "RTSSHooksLoader64", "MSIAfterburner",
        "SpecialK", "SKIF", "obs64", "obs32", "BorderlessGaming",
        "ZeroHook", "hsf-dlssg-helper64", "hsf-dlssg-helper32", "hsf-helper", "hsf-helper64",
        "steam", "steamwebhelper", "EpicGamesLauncher",
        "EADesktop", "EABackgroundService", "upc", "GalaxyClient",
        "Battle.net", "Launcher", "RockstarService", "SocialClubHelper",
    };

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint desiredAccess, bool inheritHandle, int processId);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageNameW(IntPtr hProcess, uint flags, System.Text.StringBuilder exeName, ref uint size);

    /// <summary>Returns the directory containing the process's executable, or null if inaccessible.</summary>
    internal static string? TryGetProcessDirectory(int pid)
    {
        if (pid <= 0) return null;
        var h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (h == IntPtr.Zero) return null;
        try
        {
            var sb = new System.Text.StringBuilder(1024);
            uint size = (uint)sb.Capacity;
            if (!QueryFullProcessImageNameW(h, 0, sb, ref size)) return null;
            return Path.GetDirectoryName(sb.ToString());
        }
        finally
        {
            NativeInterop.CloseHandle(h);
        }
    }

    /// <summary>
    /// The anti-cheats found for a game about to be frozen (comma-separated), else null. <paramref name="dir"/> = its exe
    /// folder; <paramref name="storeFolder"/> = the whole game's folder, where the anti-cheat often is. Reads the disk.
    /// </summary>
    internal static string? DetectAntiCheatForDirectory(string? dir, string? storeFolder)
    {
        if (string.IsNullOrEmpty(dir)) return null;
        var found = AntiCheatDetector.Find(dir, storeFolder, lookAgain: true);
        return found.Count > 0 ? string.Join(", ", found) : null;
    }

    /// <summary>Why a game with anti-cheat isn't suspended. <paramref name="antiCheat"/> null = it's on RHI's anti-cheat list.</summary>
    internal static string AntiCheatRefusal(string gameName, string? antiCheat) => antiCheat != null
        ? L("Cannot suspend {0}: {1} detected. Suspending an anti-cheat game can trigger bans or disconnects.", gameName, antiCheat)
        : L("Cannot suspend {0}: it's on RHI's anti-cheat list. Suspending an anti-cheat game can trigger bans or disconnects.", gameName);

    /// <summary>
    /// Sends Quick Switch RESUME to every PID for which eviction was attempted and that did not end up frozen.
    /// Prevents leaving OnPresent() parked indefinitely on total or partial suspend failure.
    /// </summary>
    internal static IReadOnlyList<int> RollbackEvictedPids(
        IEnumerable<int> evictAttemptedPids,
        IReadOnlySet<int> frozenPids,
        Func<int, string?> makeResident)
    {
        var rolledBack = new List<int>();
        foreach (var pid in evictAttemptedPids.Distinct())
        {
            if (frozenPids.Contains(pid)) continue;
            try
            {
                var reply = makeResident(pid);
                CrashReporter.Log($"[GameSuspendService.RollbackEvictedPids] RESUME sent to PID {pid} → {reply ?? "(no reply)"}");
                rolledBack.Add(pid);
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[GameSuspendService.RollbackEvictedPids] Failed to send RESUME to PID {pid} — {ex.Message}");
            }
        }
        return rolledBack;
    }

    [DllImport("ntdll.dll")]
    private static extern int NtSuspendProcess(IntPtr processHandle);

    [DllImport("ntdll.dll")]
    private static extern int NtResumeProcess(IntPtr processHandle);

    [DllImport("psapi.dll", SetLastError = true)]
    private static extern bool EmptyWorkingSet(IntPtr processHandle);

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORY_PRIORITY_INFORMATION
    {
        public uint MemoryPriority;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessInformation(
        IntPtr hProcess, int processInformationClass, ref MEMORY_PRIORITY_INFORMATION processInformation, uint processInformationSize);

    [DllImport("gdi32.dll")]
    private static extern int D3DKMTSetProcessSchedulingPriorityClass(IntPtr hProcess, int priority);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextLengthW(IntPtr hWnd);

    private const uint GW_OWNER = 4;

    [DllImport("user32.dll")]
    private static extern bool ShowWindowAsync(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    // PDH (Performance Data Helper) for per-process Dedicated VRAM (\GPU Process Memory(pid_<id>_*)\Dedicated Usage)
    private const uint PDH_FMT_LARGE = 0x00000400;
    private const uint PDH_MORE_DATA = 0x800007D2;

    [StructLayout(LayoutKind.Sequential)]
    private struct PDH_FMT_COUNTERVALUE
    {
        public uint CStatus;
        public long LargeValue;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PDH_FMT_COUNTERVALUE_ITEM
    {
        public IntPtr SzName;
        public PDH_FMT_COUNTERVALUE FmtValue;
    }

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhOpenQueryW(string? dataSource, IntPtr userData, out IntPtr query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhAddEnglishCounterW(IntPtr query, string fullCounterPath, IntPtr userData, out IntPtr counter);

    [DllImport("pdh.dll")]
    private static extern uint PdhCollectQueryData(IntPtr query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhGetFormattedCounterArrayW(
        IntPtr counter, uint format, ref uint bufferSize, out uint itemCount, IntPtr itemBuffer);

    [DllImport("pdh.dll")]
    private static extern uint PdhCloseQuery(IntPtr query);

    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    private readonly object _gate = new();
    private readonly Dictionary<string, SuspendedGameEntry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly string _stateFilePath;

    public event Action<string, bool>? SuspendedStateChanged;

    public GameSuspendService() : this(RhiPaths.Combine("suspended_games.json")) { }

    internal GameSuspendService(string stateFilePath)
    {
        _stateFilePath = stateFilePath;
    }

    public bool IsSuspended(string gameKey)
    {
        if (string.IsNullOrEmpty(gameKey)) return false;
        lock (_gate) return _entries.ContainsKey(gameKey);
    }

    public SuspendedGameEntry? GetEntry(string gameKey)
    {
        if (string.IsNullOrEmpty(gameKey)) return null;
        lock (_gate) return _entries.TryGetValue(gameKey, out var e) ? e : null;
    }

    public IReadOnlyList<SuspendedGameEntry> GetAll()
    {
        lock (_gate) return _entries.Values.ToList();
    }

    public long GetTotalParkedVramBytes()
    {
        lock (_gate) return _entries.Values.Sum(e => Math.Max(0, e.VramBytes));
    }

    private static long _cachedGpuTotalVram = -1;

    /// <summary>
    /// Reads the largest GPU's dedicated VRAM (bytes) from the Windows display adapter registry
    /// (HardwareInformation.qwMemorySize — 64-bit, unlike WMI's 32-bit AdapterRAM which caps at 4 GB).
    /// </summary>
    public long GetGpuTotalVramBytes()
    {
        if (_cachedGpuTotalVram >= 0) return _cachedGpuTotalVram;
        long max = 0;
        try
        {
            using var classKey = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            if (classKey != null)
            {
                foreach (var subName in classKey.GetSubKeyNames())
                {
                    if (subName.Length != 4 || !subName.All(char.IsDigit)) continue;
                    try
                    {
                        using var sub = classKey.OpenSubKey(subName);
                        var val = sub?.GetValue("HardwareInformation.qwMemorySize");
                        long bytes = val switch
                        {
                            long l => l,
                            ulong ul => (long)ul,
                            int i => (uint)i,
                            byte[] b when b.Length >= 8 => BitConverter.ToInt64(b, 0),
                            _ => 0,
                        };
                        if (bytes > max) max = bytes;
                    }
                    catch (Exception) { /* inaccessible adapter subkey */ }
                }
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[GameSuspendService.GetGpuTotalVramBytes] Failed — {ex.Message}");
        }
        _cachedGpuTotalVram = max;
        return max;
    }

    internal static bool IsProtectedProcessName(string? processName)
    {
        if (string.IsNullOrWhiteSpace(processName)) return true;
        var clean = processName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? processName[..^4] : processName;
        return NeverSuspendProcessNames.Contains(clean);
    }

    internal static bool IsSameProcess(int pid, long expectedStartTicks)
    {
        if (pid <= 0 || expectedStartTicks <= 0) return false;
        try
        {
            using var p = Process.GetProcessById(pid);
            return p.StartTime.ToUniversalTime().Ticks == expectedStartTicks;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    /// <summary>Maximum number of games allowed to be suspended simultaneously (2 suspended + 1 active = 3 total).</summary>
    public int MaxSuspendedGames { get; set; } = 2;

    /// <summary>When true (default), suspending a game requires RHI.VramEvict.addon64 to be loaded and respond to EVICT.</summary>
    public bool RequireVramEvictAddon { get; set; } = true;

    public SuspendOpResult Suspend(string gameKey, string gameName, string store, IReadOnlyList<int> pids, string? storeFolder)
    {
        if (string.IsNullOrEmpty(gameKey))
            return new SuspendOpResult(false, "Missing game key.");

        var candidatePids = pids.Where(p => p > 0).Distinct().ToList();
        if (candidatePids.Count == 0)
            return new SuspendOpResult(false, "No running game processes were found.");

        lock (_gate)
        {
            if (_entries.ContainsKey(gameKey))
                return new SuspendOpResult(true, ProcessCount: _entries[gameKey].Processes.Count);
            if (_entries.Count >= MaxSuspendedGames)
            {
                var existing = _entries.Values.First();
                return new SuspendOpResult(false,
                    MaxSuspendedGames == 1
                        ? $"'{existing.GameName}' is already suspended. Only 1 game can be suspended at a time — resume or close it first."
                        : $"Up to {MaxSuspendedGames} games can be suspended at a time. Resume or close one first.");
            }
        }

        // Filter out protected helper/overlay/launcher processes
        var targetProcs = new List<(int Pid, long StartTicks, long WorkingSetBefore)>();
        foreach (var pid in candidatePids)
        {
            try
            {
                using var proc = Process.GetProcessById(pid);
                if (IsProtectedProcessName(proc.ProcessName)) continue;
                var startTicks = proc.StartTime.ToUniversalTime().Ticks;
                long ws = 0;
                try { ws = proc.WorkingSet64; } catch (Exception) { /* best-effort metric */ }
                targetProcs.Add((pid, startTicks, ws));
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                CrashReporter.Log($"[GameSuspendService.Suspend] Skipping PID {pid} — {ex.Message}");
            }
        }

        if (targetProcs.Count == 0)
            return new SuspendOpResult(false, "No suspendable game processes were found.");

        foreach (var (pid, _, _) in targetProcs)
        {
            var antiCheat = DetectAntiCheatForDirectory(TryGetProcessDirectory(pid), storeFolder);
            if (antiCheat != null)
            {
                CrashReporter.Log($"[GameSuspendService.Suspend] Refused '{gameName}' (PID {pid}) — anti-cheat detected: {antiCheat}");
                return new SuspendOpResult(false, AntiCheatRefusal(gameName, antiCheat));
            }
        }

        var pidSet = targetProcs.Select(t => (uint)t.Pid).ToHashSet();
        long vramBefore = ReadDedicatedVramBytes(targetProcs.Select(t => t.Pid));

        // 0. Quick PING check (< 1 ms) when the Quick Switch add-on is required, so we refuse
        // cleanly without ever hiding the game's window if the add-on isn't loaded.
        if (RequireVramEvictAddon)
        {
            bool pingedAny = false;
            foreach (var (pid, _, _) in targetProcs)
            {
                var pong = VramEvictClient.TryPing(pid);
                if (!string.IsNullOrEmpty(pong) && pong.StartsWith("PONG", StringComparison.OrdinalIgnoreCase))
                    pingedAny = true;
            }
            if (!pingedAny)
            {
                CrashReporter.Log($"[GameSuspendService.Suspend] Refused '{gameName}' — RHI.QuickSwitch add-on did not respond to PING (not installed or game needs a restart)");
                return new SuspendOpResult(false,
                    $"Quick Switch isn't active in {gameName}. Install ReShade, turn Quick Switch on (in Settings → Overlay, Quick Switch & Achievements or this game's ReShade ⚙), and restart the game before suspending.");
            }
        }

        // 1. Collect and hide visible top-level windows BEFORE TryEvict() and BEFORE NtSuspendProcess.
        // TryEvict() parks the game's render thread inside OnPresent(); in games where the render
        // thread is also the main Win32 message-loop thread, hiding AFTER TryEvict() leaves SW_HIDE
        // unread in the message queue so the game stays visible in fullscreen and on the taskbar.
        var hiddenHwnds = CollectVisibleWindows(pidSet);
        foreach (var hwnd in hiddenHwnds)
            ShowWindowAsync(new IntPtr(hwnd), SW_HIDE);

        if (hiddenHwnds.Count > 0)
        {
            var deadline = Environment.TickCount64 + 150;
            while (Environment.TickCount64 < deadline)
            {
                bool anyVisible = false;
                foreach (var hwnd in hiddenHwnds)
                {
                    var ptr = new IntPtr(hwnd);
                    if (IsWindow(ptr) && IsWindowVisible(ptr)) { anyVisible = true; break; }
                }
                if (!anyVisible) break;
                Thread.Sleep(5);
            }
        }

        // 2. Evict DX12/DX11/DX10 VRAM via RHI.QuickSwitch before NtSuspendProcess.
        var evictAttemptedPids = new List<int>();
        bool evictedAny = false;
        foreach (var (pid, _, _) in targetProcs)
        {
            evictAttemptedPids.Add(pid);
            var reply = VramEvictClient.TryEvict(pid);
            if (!string.IsNullOrEmpty(reply) && reply.StartsWith("OK", StringComparison.OrdinalIgnoreCase))
                evictedAny = true;
        }
        if (RequireVramEvictAddon && !evictedAny)
        {
            // Unpark any PID whose TryEvict timed out after parking OnPresent()
            RollbackEvictedPids(evictAttemptedPids, new HashSet<int>(), pid => VramEvictClient.TryMakeResident(pid));
            foreach (var hwnd in hiddenHwnds)
            {
                var ptr = new IntPtr(hwnd);
                if (IsWindow(ptr)) { ShowWindowAsync(ptr, SW_SHOW); ShowWindowAsync(ptr, SW_RESTORE); }
            }
            CrashReporter.Log($"[GameSuspendService.Suspend] Refused '{gameName}' — RHI.QuickSwitch add-on did not respond to EVICT");
            return new SuspendOpResult(false,
                $"Quick Switch isn't active in {gameName}. Install ReShade, turn Quick Switch on (in Settings → Overlay, Quick Switch & Achievements or this game's ReShade ⚙), and restart the game before suspending.");
        }

        // 2. Suspend each process and flush its working set to pagefile.sys
        var frozen = new List<SuspendedProcessInfo>();
        long ramBefore = 0;
        long ramAfter = 0;
        bool accessDenied = false;

        foreach (var (pid, startTicks, wsBefore) in targetProcs)
        {
            ramBefore += wsBefore;
            var handle = OpenProcess(PROCESS_SUSPEND_RESUME | PROCESS_SET_QUOTA | PROCESS_SET_INFORMATION | PROCESS_QUERY_INFORMATION, false, pid);
            if (handle == IntPtr.Zero)
            {
                int err = Marshal.GetLastWin32Error();
                if (err == ERROR_ACCESS_DENIED) accessDenied = true;
                // Fallback: try minimal access without quota/priority changes
                handle = OpenProcess(PROCESS_SUSPEND_RESUME, false, pid);
                if (handle == IntPtr.Zero)
                {
                    CrashReporter.Log($"[GameSuspendService.Suspend] OpenProcess failed for PID {pid} (err={err})");
                    continue;
                }
            }

            try
            {
                int status = NtSuspendProcess(handle);
                if (status != 0)
                {
                    CrashReporter.Log($"[GameSuspendService.Suspend] NtSuspendProcess failed for PID {pid} (0x{status:X8})");
                    continue;
                }

                // Demote GPU scheduling priority (WDDM evicts this process's VRAM first under pressure)
                // and memory priority (keeps paged-out RAM/VRAM in pagefile.sys). In-memory per-PID only.
                SetGpuAndMemoryPriority(handle, pid, parked: true);

                // Actively push physical RAM pages out to pagefile.sys on SSD
                if (!EmptyWorkingSet(handle))
                {
                    int err = Marshal.GetLastWin32Error();
                    CrashReporter.Log($"[GameSuspendService.Suspend] EmptyWorkingSet returned false for PID {pid} (err={err})");
                }

                frozen.Add(new SuspendedProcessInfo(pid, startTicks));
            }
            finally
            {
                NativeInterop.CloseHandle(handle);
            }

            try
            {
                using var pAfter = Process.GetProcessById(pid);
                ramAfter += pAfter.WorkingSet64;
            }
            catch (Exception) { /* best-effort metric */ }
        }

        // Roll back Quick Switch eviction for any PID that wasn't kept frozen (total or partial failure)
        var frozenPids = frozen.Select(f => f.Pid).ToHashSet();
        if (evictAttemptedPids.Count > 0 && evictAttemptedPids.Any(p => !frozenPids.Contains(p)))
            RollbackEvictedPids(evictAttemptedPids, frozenPids, pid => VramEvictClient.TryMakeResident(pid));

        if (frozen.Count == 0)
        {
            // Restore any windows we hid since nothing was actually frozen
            foreach (var hwnd in hiddenHwnds)
            {
                var ptr = new IntPtr(hwnd);
                if (IsWindow(ptr)) ShowWindowAsync(ptr, SW_SHOW);
            }
            return new SuspendOpResult(false, accessDenied
                ? "Access denied — this game may be running as administrator. Enable Admin Mode in RHI to suspend it."
                : "Could not suspend the game process.");
        }

        long vramAfter = ReadDedicatedVramBytes(frozen.Select(f => f.Pid));
        var entry = new SuspendedGameEntry(gameKey, gameName, store, DateTime.UtcNow, frozen, hiddenHwnds, vramAfter);
        List<SuspendedGameEntry> othersSnapshot;
        lock (_gate)
        {
            _entries[gameKey] = entry;
            othersSnapshot = _entries.Values.Where(e => !e.GameKey.Equals(gameKey, StringComparison.OrdinalIgnoreCase)).ToList();
            SaveStateLocked();
        }

        // Refresh live Dedicated VRAM for previously suspended games so logs & UI show WDDM eviction in real time
        if (othersSnapshot.Count > 0)
        {
            var refreshedSummary = new List<string>();
            lock (_gate)
            {
                foreach (var o in othersSnapshot)
                {
                    if (!_entries.TryGetValue(o.GameKey, out var cur)) continue;
                    long nowVram = ReadDedicatedVramBytes(cur.Processes.Select(p => p.Pid));
                    if (nowVram >= 0)
                    {
                        _entries[o.GameKey] = cur with { VramBytes = nowVram };
                        refreshedSummary.Add($"{cur.GameName}: {cur.VramBytes / (1024 * 1024)}→{nowVram / (1024 * 1024)} MB");
                    }
                }
                SaveStateLocked();
            }
            if (refreshedSummary.Count > 0)
                CrashReporter.Log($"[GameSuspendService.ParkedVram] {string.Join(", ", refreshedSummary)}");
        }

        CrashReporter.Log($"[GameSuspendService.Suspend] Suspended '{gameName}' ({frozen.Count} proc(s), {hiddenHwnds.Count} window(s), RAM {ramBefore / (1024 * 1024)} MB → {ramAfter / (1024 * 1024)} MB, VRAM {vramBefore / (1024 * 1024)} MB → {vramAfter / (1024 * 1024)} MB)");
        SuspendedStateChanged?.Invoke(gameKey, true);
        return new SuspendOpResult(true, null, ramBefore, ramAfter, frozen.Count, vramBefore, vramAfter);
    }

    public SuspendOpResult Resume(string gameKey)
    {
        SuspendedGameEntry? entry;
        lock (_gate)
        {
            if (!_entries.TryGetValue(gameKey, out entry))
                return new SuspendOpResult(false, "Game is not suspended.");
            _entries.Remove(gameKey);
            SaveStateLocked();
        }

        long vramBeforeResume = ReadDedicatedVramBytes(entry.Processes.Select(p => p.Pid));
        int resumed = ResumeEntryCore(entry, focusWindow: true);
        if (StillFrozen(entry, resumed))
        {
            // Running but out of reach (usually RHI without Admin Mode): keep it, or nothing could resume it again
            lock (_gate)
            {
                _entries[gameKey] = entry;
                SaveStateLocked();
            }
            CrashReporter.Log($"[GameSuspendService.Resume] '{entry.GameName}' couldn't be resumed — kept as suspended");
            return new SuspendOpResult(false, L("Access denied — this game may be running as administrator. Turn on Admin Mode in RHI and try again."));
        }
        CrashReporter.Log($"[GameSuspendService.Resume] Resumed '{entry.GameName}' ({resumed}/{entry.Processes.Count} proc(s), VRAM {vramBeforeResume / (1024 * 1024)} MB)");
        SuspendedStateChanged?.Invoke(gameKey, false);
        return resumed > 0
            ? new SuspendOpResult(true, ProcessCount: resumed, VramBeforeBytes: vramBeforeResume)
            : new SuspendOpResult(false, "The suspended game process is no longer running.");
    }

    /// <summary>True when nothing was resumed although one of the game's processes is still there.</summary>
    internal static bool StillFrozen(SuspendedGameEntry entry, int resumed) =>
        resumed == 0 && entry.Processes.Any(p => IsSameProcess(p.Pid, p.StartTimeTicks));

    public void ClearIfExited(string gameKey)
    {
        bool removed;
        lock (_gate)
        {
            removed = _entries.Remove(gameKey);
            if (removed) SaveStateLocked();
        }
        if (removed)
        {
            CrashReporter.Log($"[GameSuspendService.ClearIfExited] Cleared exited suspended game '{gameKey}'");
            SuspendedStateChanged?.Invoke(gameKey, false);
        }
    }

    public int RestoreOnStartup()
    {
        var saved = LoadStateFromDisk();
        if (saved.Count == 0) return 0;

        var alive = new List<SuspendedGameEntry>();
        foreach (var entry in saved)
        {
            var liveProcs = entry.Processes.Where(p => IsSameProcess(p.Pid, p.StartTimeTicks)).ToList();
            if (liveProcs.Count == 0) continue;

            long vram = ReadDedicatedVramBytes(liveProcs.Select(p => p.Pid));
            var updated = entry with { Processes = liveProcs, VramBytes = vram > 0 ? vram : entry.VramBytes };
            alive.Add(updated);
            CrashReporter.Log($"[GameSuspendService.RestoreOnStartup] Restored suspended '{updated.GameName}' ({liveProcs.Count} proc(s), VRAM {updated.VramBytes / (1024 * 1024)} MB)");
        }

        lock (_gate)
        {
            _entries.Clear();
            foreach (var e in alive) _entries[e.GameKey] = e;
            SaveStateLocked();
        }

        foreach (var e in alive)
            SuspendedStateChanged?.Invoke(e.GameKey, true);

        return alive.Count;
    }

    public void ResumeAllOnExit()
    {
        List<SuspendedGameEntry> snapshot;
        lock (_gate)
        {
            if (_entries.Count == 0) return;
            snapshot = _entries.Values.ToList();
            _entries.Clear();
            DeleteStateFileLocked();
        }

        for (int i = 0; i < snapshot.Count; i++)
        {
            var entry = snapshot[i];
            int n = ResumeEntryCore(entry, focusWindow: false);
            CrashReporter.Log($"[GameSuspendService.ResumeAllOnExit] Resumed '{entry.GameName}' ({n} proc(s)) on RHI exit");
            if (StillFrozen(entry, n))
            {
                // Saved again, so the next start of RHI (with Admin Mode) can still resume it
                CrashReporter.Log($"[GameSuspendService.ResumeAllOnExit] '{entry.GameName}' couldn't be resumed — kept for the next start");
                lock (_gate)
                {
                    _entries[entry.GameKey] = entry;
                    SaveStateLocked();
                }
            }
            // Stagger multiple resumes so several heavy DX12 games don't slam the GPU simultaneously
            if (i + 1 < snapshot.Count && n > 0)
                Thread.Sleep(1500);
        }
    }

    // ── Internals ─────────────────────────────────────────────────────────────

    private static void SetGpuAndMemoryPriority(IntPtr handle, int pid, bool parked)
    {
        try
        {
            var memInfo = new MEMORY_PRIORITY_INFORMATION
            {
                MemoryPriority = parked ? MEMORY_PRIORITY_VERY_LOW : MEMORY_PRIORITY_NORMAL,
            };
            SetProcessInformation(handle, ProcessMemoryPriority, ref memInfo, (uint)Marshal.SizeOf<MEMORY_PRIORITY_INFORMATION>());
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException)
        {
            CrashReporter.Log($"[GameSuspendService] SetProcessInformation unavailable for PID {pid} — {ex.Message}");
        }

        try
        {
            int gpuPriority = parked ? D3DKMT_SCHEDULINGPRIORITYCLASS_IDLE : D3DKMT_SCHEDULINGPRIORITYCLASS_NORMAL;
            int ntStatus = D3DKMTSetProcessSchedulingPriorityClass(handle, gpuPriority);
            if (ntStatus != 0)
                CrashReporter.Log($"[GameSuspendService] D3DKMTSetProcessSchedulingPriorityClass(PID={pid}, parked={parked}) returned 0x{ntStatus:X8}");
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException)
        {
            CrashReporter.Log($"[GameSuspendService] D3DKMTSetProcessSchedulingPriorityClass unavailable for PID {pid} — {ex.Message}");
        }
    }

    /// <summary>
    /// Reads total Dedicated GPU Memory (bytes) across all adapters for the given PIDs via Windows PDH.
    /// Returns 0 if the counter is unavailable.
    /// </summary>
    internal static long ReadDedicatedVramBytes(IEnumerable<int> pids)
    {
        var pidList = pids.Where(p => p > 0).Distinct().ToList();
        if (pidList.Count == 0) return 0;

        IntPtr query = IntPtr.Zero;
        try
        {
            if (PdhOpenQueryW(null, IntPtr.Zero, out query) != 0 || query == IntPtr.Zero)
                return 0;

            var counters = new List<IntPtr>(pidList.Count);
            foreach (var pid in pidList)
            {
                if (PdhAddEnglishCounterW(query, $@"\GPU Process Memory(pid_{pid}_*)\Dedicated Usage", IntPtr.Zero, out var counter) == 0
                    && counter != IntPtr.Zero)
                    counters.Add(counter);
            }
            if (counters.Count == 0) return 0;

            if (PdhCollectQueryData(query) != 0) return 0;

            long total = 0;
            foreach (var counter in counters)
            {
                uint bufSize = 0;
                uint status = PdhGetFormattedCounterArrayW(counter, PDH_FMT_LARGE, ref bufSize, out uint count, IntPtr.Zero);
                if (status != PDH_MORE_DATA || bufSize == 0 || count == 0) continue;

                var buffer = Marshal.AllocHGlobal((int)bufSize);
                try
                {
                    if (PdhGetFormattedCounterArrayW(counter, PDH_FMT_LARGE, ref bufSize, out count, buffer) == 0)
                    {
                        int itemSize = Marshal.SizeOf<PDH_FMT_COUNTERVALUE_ITEM>();
                        for (int i = 0; i < count; i++)
                        {
                            var item = Marshal.PtrToStructure<PDH_FMT_COUNTERVALUE_ITEM>(IntPtr.Add(buffer, i * itemSize));
                            if (item.FmtValue.CStatus == 0 && item.FmtValue.LargeValue > 0)
                                total += item.FmtValue.LargeValue;
                        }
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }
            return total;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or AccessViolationException)
        {
            CrashReporter.Log($"[GameSuspendService.ReadDedicatedVramBytes] Failed — {ex.Message}");
            return 0;
        }
        finally
        {
            if (query != IntPtr.Zero) PdhCloseQuery(query);
        }
    }

    private static int ResumeEntryCore(SuspendedGameEntry entry, bool focusWindow)
    {
        int resumed = 0;
        foreach (var proc in entry.Processes)
        {
            if (!IsSameProcess(proc.Pid, proc.StartTimeTicks)) continue;
            var h = OpenProcess(PROCESS_SUSPEND_RESUME | PROCESS_SET_INFORMATION, false, proc.Pid);
            if (h == IntPtr.Zero) h = OpenProcess(PROCESS_SUSPEND_RESUME, false, proc.Pid);
            if (h == IntPtr.Zero) continue;
            try
            {
                // Restore Normal GPU scheduling & memory priority before thawing
                SetGpuAndMemoryPriority(h, proc.Pid, parked: false);
                if (NtResumeProcess(h) == 0)
                {
                    resumed++;
                    // If RHI.VramEvict.addon64 evicted VRAM before suspend, restore residency & unblock GPU queue
                    VramEvictClient.TryMakeResident(proc.Pid);
                }
            }
            finally
            {
                NativeInterop.CloseHandle(h);
            }
        }

        var liveHwnds = new List<IntPtr>();
        foreach (var hwndVal in entry.HiddenHwnds)
        {
            var ptr = new IntPtr(hwndVal);
            if (!IsWindow(ptr)) continue;
            liveHwnds.Add(ptr);
            ShowWindowAsync(ptr, IsIconic(ptr) ? SW_RESTORE : SW_SHOW);
        }

        // Thawed processes paged out to pagefile.sys may take a moment before their message loop
        // processes the first ShowWindowAsync; poll up to 500 ms and re-send SW_SHOW until visible.
        if (liveHwnds.Count > 0)
        {
            var deadline = Environment.TickCount64 + 500;
            int retries = 0;
            while (Environment.TickCount64 < deadline)
            {
                bool allVisible = true;
                foreach (var ptr in liveHwnds)
                {
                    if (!IsWindow(ptr)) continue;
                    if (!IsWindowVisible(ptr))
                    {
                        allVisible = false;
                        if (retries > 0 && retries % 5 == 0)
                            ShowWindowAsync(ptr, IsIconic(ptr) ? SW_RESTORE : SW_SHOW);
                    }
                }
                if (allVisible) break;
                retries++;
                Thread.Sleep(10);
            }

            int visibleCount = liveHwnds.Count(p => IsWindow(p) && IsWindowVisible(p));
            if (visibleCount < liveHwnds.Count)
                CrashReporter.Log($"[GameSuspendService.ResumeEntryCore] '{entry.GameName}': only {visibleCount}/{liveHwnds.Count} window(s) became visible within 500 ms");
        }

        IntPtr primary = liveHwnds.FirstOrDefault(p => IsWindow(p) && IsWindowVisible(p));
        if (primary == IntPtr.Zero && liveHwnds.Count > 0) primary = liveHwnds[0];

        if (focusWindow && primary != IntPtr.Zero)
            NativeInterop.ForceToForeground(primary);

        return resumed;
    }

    private static List<long> CollectVisibleWindows(HashSet<uint> pids)
    {
        var hwnds = new List<long>();
        EnumWindows((hWnd, _) =>
        {
            if (!IsWindowVisible(hWnd)) return true;
            GetWindowThreadProcessId(hWnd, out uint wpid);
            if (pids.Contains(wpid))
                hwnds.Add(hWnd.ToInt64());
            return true;
        }, IntPtr.Zero);
        return hwnds;
    }

    private static List<long> CollectHiddenTopLevelWindows(HashSet<uint> pids)
    {
        var hwnds = new List<long>();
        EnumWindows((hWnd, _) =>
        {
            if (IsWindowVisible(hWnd)) return true;
            GetWindowThreadProcessId(hWnd, out uint wpid);
            if (!pids.Contains(wpid)) return true;
            // Only unowned titled top-level windows so we don't unhide hidden message/helper windows
            if (GetWindow(hWnd, GW_OWNER) == IntPtr.Zero && GetWindowTextLengthW(hWnd) > 0)
                hwnds.Add(hWnd.ToInt64());
            return true;
        }, IntPtr.Zero);
        return hwnds;
    }

    /// <summary>Returns true when any PID in <paramref name="pids"/> currently has a visible top-level window.</summary>
    internal static bool HasVisibleWindow(IEnumerable<int> pids)
    {
        var pidSet = pids.Where(p => p > 0).Select(p => (uint)p).ToHashSet();
        return pidSet.Count > 0 && CollectVisibleWindows(pidSet).Count > 0;
    }

    /// <summary>Brings the first visible top-level window of any PID in <paramref name="pids"/> to the foreground,
    /// falling back to unhiding an unowned titled top-level window if the game got stuck hidden.</summary>
    internal static bool FocusProcessWindow(IEnumerable<int> pids)
    {
        var pidSet = pids.Where(p => p > 0).Select(p => (uint)p).ToHashSet();
        if (pidSet.Count == 0) return false;
        var hwnds = CollectVisibleWindows(pidSet);
        if (hwnds.Count == 0)
            hwnds = CollectHiddenTopLevelWindows(pidSet);
        if (hwnds.Count == 0) return false;
        var ptr = new IntPtr(hwnds[0]);
        if (!IsWindow(ptr)) return false;
        ShowWindowAsync(ptr, IsIconic(ptr) ? SW_RESTORE : SW_SHOW);
        NativeInterop.ForceToForeground(ptr);
        return true;
    }

    internal void SaveEntriesForTest(IEnumerable<SuspendedGameEntry> entries)
    {
        lock (_gate)
        {
            _entries.Clear();
            foreach (var e in entries) _entries[e.GameKey] = e;
            SaveStateLocked();
        }
    }

    internal List<SuspendedGameEntry> LoadStateFromDisk()
    {
        try
        {
            if (!File.Exists(_stateFilePath)) return new List<SuspendedGameEntry>();
            var json = File.ReadAllText(_stateFilePath);
            return JsonSerializer.Deserialize<List<SuspendedGameEntry>>(json) ?? new List<SuspendedGameEntry>();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            CrashReporter.Log($"[GameSuspendService.LoadStateFromDisk] Failed — {ex.Message}");
            return new List<SuspendedGameEntry>();
        }
    }

    private void SaveStateLocked()
    {
        try
        {
            if (_entries.Count == 0)
            {
                DeleteStateFileLocked();
                return;
            }
            var dir = Path.GetDirectoryName(_stateFilePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var json = JsonSerializer.Serialize(_entries.Values.ToList(), JsonOpts);
            FileHelper.WriteAllTextAtomic(_stateFilePath, json, "GameSuspendService.SaveState");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[GameSuspendService.SaveStateLocked] Failed — {ex.Message}");
        }
    }

    private void DeleteStateFileLocked()
    {
        try
        {
            if (File.Exists(_stateFilePath)) File.Delete(_stateFilePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[GameSuspendService.DeleteStateFileLocked] Failed — {ex.Message}");
        }
    }
}
