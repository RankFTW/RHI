using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.UI.Dispatching;
using RenoDXCommander.ViewModels;
using RenoDXCommander.Overlay;

namespace RenoDXCommander.Services;

// The journal intentionally isn't debounced with settings.json. Recovery must be on
// disk before Windows can select a temporary profile, including during shutdown.
internal static class GammaService
{
    private static readonly object Gate = new();
    private static readonly ConcurrentDictionary<string, GammaEntry> Entries = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, GammaStatus> States = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, DateTime> Retry = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, DateTime> WhiteRetry = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> ResumeWhite = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> Recover = new(StringComparer.OrdinalIgnoreCase);
    private static DispatcherQueueTimer? _timer;
    private static DispatcherQueue? _queue;
    private static MainViewModel? _vm;
    private static string _file = "";
    private static volatile bool _closing, _loaded;
    private static bool _busy, _again;
    private static volatile bool _loading = true;
    private static IntPtr _focusHook;
    private static readonly OverlayNative.WinEventDelegate FocusCallback = (_, _, _, _, _, _, _) =>
    {
        try { _queue?.TryEnqueue(Tick); }
        catch (Exception ex) { CrashReporter.Log($"[GammaService.Focus] {ex.Message}"); }
    };

    private static void WatchFocus(bool watch)
    {
        if (watch && _focusHook == IntPtr.Zero)
        {
            _focusHook = OverlayNative.SetWinEventHook(OverlayNative.EVENT_SYSTEM_FOREGROUND,
                OverlayNative.EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, FocusCallback, 0, 0, OverlayNative.WINEVENT_OUTOFCONTEXT);
            if (_focusHook == IntPtr.Zero) CrashReporter.Log("[GammaService] Foreground hook unavailable, using timer");
        }
        else if (!watch && _focusHook != IntPtr.Zero)
        {
            OverlayNative.UnhookWinEvent(_focusHook);
            _focusHook = IntPtr.Zero;
        }
    }
    private sealed record Game(string Device, string Mode, bool Hdr);
    private static volatile Game? _foreground;

    internal static GammaOptions Get(string path) => Entries.GetValueOrDefault(path)?.Options ?? new();
    internal static string? Original(string path) => Entries.GetValueOrDefault(path)?.Lease?.Original;
    internal static GammaStatus Status(string path) => States.GetValueOrDefault(path) ?? new(_loaded ? "Off" : "Unavailable");
    private static bool Needed => Entries.Values.Any(e => e.NeedsWork);

    private static Func<IntPtr, ForegroundGame?>? _overlayGame;

    internal static void Start(MainViewModel vm, DispatcherQueue queue, Func<IntPtr, ForegroundGame?> overlayGame)
    {
        _overlayGame = overlayGame;
        _vm = vm;
        _queue = queue;
        _file = RhiPaths.Combine("gamma-displays.json");
        _timer = queue.CreateTimer();
        _timer.Interval = TimeSpan.FromSeconds(2);
        _timer.Tick += (_, _) => Tick();
        Task.Run(() =>
        {
            lock (Gate)
            {
                try
                {
                    if (File.Exists(_file))
                    {
                        var data = JsonSerializer.Deserialize<Dictionary<string, GammaEntry>>(File.ReadAllBytes(_file))
                            ?? throw new InvalidDataException("Empty gamma settings");
                        foreach (var (key, e) in data)
                        {
                            if (e?.Options == null) throw new InvalidDataException("Invalid gamma settings");
                            e.Options.Validate();
                        }
                        foreach (var (key, e) in data)
                        {
                            Entries[key] = e;
                            if (e.White != null && !e.Options.FollowWindows) ResumeWhite.Add(key);
                            if (e.Lease != null && (e.Options.RestoreOnExit || e.Options.EotfBoost || e.Lease.Boost || !e.Options.AnyEnabled)) Recover.Add(key);
                        }
                    }
                    _loaded = true;
                    if (Needed) queue.TryEnqueue(Tick);
                }
                catch (Exception ex) { CrashReporter.Log($"[GammaService.Load] {ex.Message}"); }
            }
        });
    }

    private static void Save(string path, GammaEntry value)
    {
        var next = new Dictionary<string, GammaEntry>(Entries, StringComparer.OrdinalIgnoreCase) { [path] = value };
        Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
        string temp = _file + "." + Guid.NewGuid().ToString("N");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
            {
                JsonSerializer.Serialize(stream, next);
                stream.Flush(true);
            }
            File.Move(temp, _file, true);
            Entries[path] = value;
        }
        finally { File.Delete(temp); }
    }

    internal static Task SetAsync(string path, GammaOptions options)
    {
        options.Validate();
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (_queue?.HasThreadAccess == true) Snapshot();
        return Task.Run(() =>
        {
            lock (Gate)
            {
                if (_closing || !_loaded) throw new IOException("Gamma settings unavailable");
                var old = Entries.GetValueOrDefault(path);
                Save(path, new(options, old?.Lease, options.AnyEnabled && old?.Options.AnyEnabled == true ? old.Baseline : null,
                    options.AnyEnabled && old?.Suspended == true, old?.White));
                Retry.Remove(path);
                WhiteRetry.Remove(path);
                States.TryRemove(path, out _);
                if (Entries[path].NeedsWork) Refresh(false);
                else States[path] = new("Off");
                _queue?.TryEnqueue(Tick);
            }
        });
    }

    // Snapshot only plain values on the dispatcher. No view model access in the worker.
    private static void Snapshot()
    {
        _loading = _vm == null || _vm.IsLoading;
        if (_loading || _vm == null) return;
        _foreground = Foreground(_vm);
    }

    private static void Tick()
    {
        if (_closing) return;
        if (_busy) { _again = true; return; }
        WatchFocus(Entries.Values.Any(e => e.Options.EotfBoost && !e.Suspended));
        if (!Needed) { _timer?.Stop(); return; }
        _timer?.Start();
        try { Snapshot(); }
        catch (Exception ex) { CrashReporter.Log($"[GammaService.Snapshot] {ex.Message}"); return; }
        _busy = true;
        Task.Run(() =>
        {
            try { lock (Gate) { if (!_closing) Refresh(false); } }
            catch (Exception ex) { CrashReporter.Log($"[GammaService.Refresh] {ex.Message}"); }
            finally
            {
                _queue?.TryEnqueue(() =>
                {
                    _busy = false;
                    if (_again) { _again = false; Tick(); }
                });
            }
        });
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfo
    {
        public uint Size;
        public int Left, Top, Right, Bottom, WorkLeft, WorkTop, WorkRight, WorkBottom;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfoW(IntPtr monitor, ref MonitorInfo info);

    // Only the active overlay represents the game. Validate its captured HWND before
    // using the normal game and monitor lookup, as Windows can reuse window handles.
    internal static (IntPtr Window, uint Pid) ResolveFocus(IntPtr hwnd,
        Func<IntPtr, ForegroundGame?>? overlayGame, Func<IntPtr, uint> owner)
    {
        uint pid = owner(hwnd);
        if (pid != Environment.ProcessId) return (hwnd, pid);
        var game = overlayGame?.Invoke(hwnd);
        if (game == null || game.ProcessId <= 0 || game.ProcessId == Environment.ProcessId ||
            owner(game.Hwnd) != game.ProcessId) return default;
        return (game.Hwnd, (uint)game.ProcessId);
    }

    private static Game? Foreground(MainViewModel vm)
    {
        var (hwnd, pid) = ResolveFocus(NativeInterop.GetForegroundWindow(), _overlayGame, window =>
        {
            NativeInterop.GetWindowThreadProcessId(window, out uint owner);
            return owner;
        });
        if (pid == 0 || MainWindow.GetProcessImagePath((int)pid) is not { } exe) return null;
        GameCardViewModel? match = null;
        int best = 0;
        foreach (var card in vm.AllCards)
        {
            if (string.IsNullOrWhiteSpace(card.InstallPath)) continue;
            var folder = card.InstallPath.Replace('/', '\\').AsSpan().TrimEnd('\\');
            if (folder.Length <= best || folder.Length >= exe.Length || exe[folder.Length] != '\\'
                || !exe.AsSpan().StartsWith(folder, StringComparison.OrdinalIgnoreCase)) continue;
            match = card;
            best = folder.Length;
        }
        if (match == null) return null;
        var info = new MonitorInfo { Size = (uint)Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfoW(NativeInterop.MonitorFromWindow(hwnd, 0), ref info)) return null;
        return new(info.Device, vm.GetGammaOverride(match.GameName, match.Source ?? ""),
            match.IsRdxInstalled || match.IsLumaInstalled || match.IsNativeHdrGame || match.IsRtxHdrEnabled || match.IsAutoHdrEnabled);
    }

    private static void Refresh(bool exiting)
    {
        var monitors = HdrToggleService.GetMonitors();
        var game = exiting ? null : _foreground;
        foreach (var (path, e) in Entries.ToArray())
        {
            if (!e.NeedsWork) continue;
            var target = monitors.FirstOrDefault(m => GammaEngine.Same(m.DevicePath, path));
            if (target == null || !ControlCommands.CanAdjustGamma(target, monitors))
            {
                States[path] = new("Disconnected", PaperWhiteState: e.White != null ? "RestorePending" : "Unavailable");
                continue;
            }
            var display = new ColorProfileService.WindowsGamma(target);
            void Persist(GammaEntry entry) => Save(path, entry);
            // White changes are independent of ICC availability. Re-read the entry after
            // each step so that saving the profile cannot drop a brightness recovery record.
            var white = SyncWhite(path, display, e, target.HdrOn, exiting, Persist);
            GammaStatus WithWhite(GammaStatus status) => status with
            {
                PaperWhiteState = white.State,
                WindowsWhiteNits = white.Nits > 0 ? white.Nits : status.WhiteNits
            };
            if (!exiting && Retry.GetValueOrDefault(path) > DateTime.UtcNow)
            {
                States[path] = WithWhite(Status(path));
                continue;
            }
            try
            {
                if (Recover.Contains(path))
                {
                    // A leftover lease with normal exit restoration enabled signals
                    // an interrupted session. Recover first and require a fresh opt-in.
                    var recovering = Entries[path] with { Options = Entries[path].Options with { Enabled = false, EotfBoost = false } };
                    GammaEngine.Update(display, recovering, target.HdrOn, false, true, Persist);
                    States[path] = WithWhite(new("Recovered"));
                    CrashReporter.Log($"[GammaService] Recovered interrupted session on {target.Name}");
                    Recover.Remove(path);
                    continue;
                }
                bool focused = game != null && GammaEngine.Same(game.Device, target.GdiName);
                bool pause = focused && GammaEngine.Pause(e.Options, game!.Mode, game.Hdr);
                // With no library snapshot yet we cannot safely rule out a game.
                if (_loading && e.Options.EotfBoost) pause = true;
                var status = WithWhite(GammaEngine.Update(display, Entries[path], target.HdrOn, pause, exiting, Persist, focused));
                if (Status(path) != status) CrashReporter.Log($"[GammaService] {target.Name}: {status}");
                States[path] = status;
                Retry.Remove(path);
            }
            catch (Exception ex)
            {
                string state = Entries[path].Lease != null ? "RestorePending" : ex switch
                {
                    InvalidDataException => "CalibrationRequired",
                    NotSupportedException or EntryPointNotFoundException => "Unsupported",
                    _ => "Failed"
                };
                if (Status(path).State != state || exiting) CrashReporter.Log($"[GammaService] {target.Name}: {state} — {ex.Message}");
                States[path] = WithWhite(new(state));
                Retry[path] = DateTime.UtcNow.AddSeconds(30);
            }
        }
    }

    private static (string State, double Nits) SyncWhite(string path, IWhiteDisplay display, GammaEntry entry,
        bool hdr, bool exiting, Action<GammaEntry> persist)
    {
        var previous = Status(path);
        if (entry.Options.FollowWindows && entry.White == null)
            return (previous.PaperWhiteState is "ExternalChange" or "Unavailable" ? previous.PaperWhiteState : "Windows", 0);
        if (!exiting && WhiteRetry.GetValueOrDefault(path) > DateTime.UtcNow)
            return (previous.PaperWhiteState, 0);
        try
        {
            // Wait for the first usable HDR reading, even if the monitor reconnects later.
            bool resuming = hdr && ResumeWhite.Remove(path);
            var result = PaperWhiteEngine.Update(display, entry, hdr, exiting, persist, resuming);
            WhiteRetry.Remove(path);
            if (result.State != previous.PaperWhiteState || result.Nits != previous.WindowsWhiteNits)
                CrashReporter.Log($"[GammaService.PaperWhite] {result.State} {result.Nits} nits");
            return result;
        }
        catch (Exception ex)
        {
            // A rejected manual change must not turn into repeated writes on every tick.
            // A pending restore is retried independently of ICC profile failures.
            CrashReporter.Log($"[GammaService.PaperWhite] {ex.Message}");
            var latest = Entries[path];
            WhiteRetry[path] = DateTime.UtcNow.AddSeconds(30);
            if (!entry.Options.FollowWindows && !exiting)
            {
                try
                {
                    var fallback = latest with { Options = latest.Options with { FollowWindows = true } };
                    persist(fallback);
                    if (fallback.White != null)
                        PaperWhiteEngine.Update(display, fallback, hdr, false, persist);
                }
                catch (Exception restore) { CrashReporter.Log($"[GammaService.PaperWhite] Restore pending: {restore.Message}"); }
            }
            return (Entries[path].White == null ? "Unavailable" : "RestorePending", 0);
        }
    }

    internal static Task StopAsync()
    {
        _closing = true;
        _overlayGame = null;
        WatchFocus(false);
        _timer?.Stop();
        return Task.Run(() => { lock (Gate) { if (_loaded && Needed) Refresh(true); } });
    }
}
