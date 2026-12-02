// ZeroHookService.cs — ZeroHook (GS-ZeroHook/ZeroHook, MIT): a third-party Windows tool that blocks overlay hook DLLs
// and background bloat machine-wide and shows which DLLs are loaded in a running game. System-wide, not per game.
//
// RHI downloads the author's release script (ZeroHook.ps1, the source the release exe is built from with PS2EXE) to
//   %LocalAppData%\RHI\zerohook\ZeroHook.ps1  + version.txt
// and runs it with Windows PowerShell, elevated (runas), console hidden. Run as a script, ZeroHook's Auto-Run copies
// itself to C:\ProgramData\ZeroHook\ZeroHook.ps1 and its scheduled task (ZeroHook_AutoBlock) points there, so RHI's
// copy can be updated or removed at any time without breaking Auto-Run. Updates: download to .tmp, verify size +
// SHA-256 digest from the API, then File.Move overwrite.
//
// Legacy (2.9.6.3 Beta 3-4): RHI used to download ZeroHook.exe to the same folder, and the exe's Auto-Run task points
// straight at that exe. CleanUpLegacyExe deletes the old exe once the script is there, but never while that task
// still starts it (the row tells the user to turn Auto-Run off and on in ZeroHook), while it runs, or when the task
// can't be read. Purge Staging Files never touches this folder for the same reason.
// Tags are inconsistent ("v1.1.0", "v.1.0.6"): NormaliseTag strips the leading "v" and ".".

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.Services;

public enum ZeroHookLaunchResult { Started, Cancelled, NotDownloaded, Failed }

/// <summary>What ZeroHook's Auto-Run scheduled task points at.</summary>
public enum ZeroHookAutoRunState { NotRegistered, OurExe, OtherExe, Unknown }

/// <summary>Result of one schtasks query: exit code, stdout (task XML) and stderr.</summary>
public readonly record struct ZeroHookTaskQuery(int ExitCode, string Output, string Error, bool TimedOut = false);

public interface IZeroHookService
{
    string Folder { get; }
    string ScriptPath { get; }
    /// <summary>True when ZeroHook.ps1 (or the old ZeroHook.exe) is downloaded.</summary>
    bool IsDownloaded { get; }
    /// <summary>True when ZeroHook.ps1 is downloaded (what Open runs).</summary>
    bool HasScript { get; }
    /// <summary>"1.1.1" from version.txt (falls back to the script's $AppVersion / the old exe's FileVersion), or null.</summary>
    string? InstalledVersion { get; }
    /// <summary>Latest release version from the last check, or null.</summary>
    string? LatestVersion { get; }
    /// <summary>True while a silent update is downloading / swapping the script.</summary>
    bool IsUpdating { get; }
    /// <summary>Why the last download failed, for the UI (null after a success).</summary>
    string? LastError { get; }
    /// <summary>The old ZeroHook.exe is still in RHI's folder.</summary>
    bool HasLegacyExe { get; }
    /// <summary>The old exe's Auto-Run task still starts it: true / false, or null when not checked yet.</summary>
    bool? LegacyAutoRunInUse { get; }
    bool IsRunning();
    Task<bool> EnsureDownloadedAsync(IProgress<double>? progress = null);
    Task UpdateIfNewerAsync(string caller);
    /// <summary>Deletes the old exe when nothing uses it any more; updates <see cref="LegacyAutoRunInUse"/>.</summary>
    Task CheckLegacyExeAsync(string caller);
    (ZeroHookLaunchResult Result, string? Error) Launch();
    /// <summary>Deletes the downloaded files. Returns why it was refused / failed, or null when removed.</summary>
    string? Remove();
}

public class ZeroHookService : IZeroHookService
{
    private const string LatestApiUrl = "https://api.github.com/repos/GS-ZeroHook/ZeroHook/releases/latest";
    public  const string RepoUrl        = "https://github.com/GS-ZeroHook/ZeroHook";
    public  const string AssetName      = "ZeroHook.ps1";
    public  const string LegacyExeName  = "ZeroHook.exe";
    public  const string ProcessName    = "ZeroHook";
    public  const string WindowTitle    = "ZeroHook";
    public  const string TaskName       = "ZeroHook_AutoBlock";

    /// <summary>The folder (%LocalAppData%\RHI\zerohook). The old exe's Auto-Run task may still point into it.</summary>
    public static string DefaultFolder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RHI", "zerohook");

    private readonly HttpClient?      _http;
    private readonly GitHubETagCache? _etagCache;
    private readonly Func<ZeroHookTaskQuery> _queryTask;
    private readonly Func<bool>? _isRunningOverride;
    private readonly SemaphoreSlim _lock = new(1, 1);

    private string? _latestVersion;
    private string? _assetUrl;
    private long _assetSize = -1;
    private string? _assetSha256;
    private volatile bool _isUpdating;
    private bool? _legacyAutoRunInUse;

    public string Folder { get; }
    public string ScriptPath => Path.Combine(Folder, AssetName);
    public string LegacyExePath => Path.Combine(Folder, LegacyExeName);
    private string VersionFile => Path.Combine(Folder, "version.txt");
    private string TmpPath => ScriptPath + ".tmp";
    private string LegacyTmpPath => LegacyExePath + ".tmp";

    public ZeroHookService(HttpClient http, GitHubETagCache etagCache)
    {
        _http      = http;
        _etagCache = etagCache;
        Folder     = DefaultFolder;
        _queryTask = RunSchtasksQuery;
    }

    /// <summary>Tests: a folder of their own, no network; the schtasks query and running check can be replaced.</summary>
    public ZeroHookService(string folder, Func<ZeroHookTaskQuery>? queryTask = null, Func<bool>? isRunning = null)
    {
        Folder = folder;
        _queryTask = queryTask ?? RunSchtasksQuery;
        _isRunningOverride = isRunning;
    }

    // ── State ─────────────────────────────────────────────────────────────────

    public bool HasScript => File.Exists(ScriptPath);
    public bool HasLegacyExe => File.Exists(LegacyExePath);
    public bool IsDownloaded => HasScript || HasLegacyExe;
    public bool IsUpdating => _isUpdating;
    public string? LatestVersion => _latestVersion;
    public string? LastError { get; private set; }
    public bool? LegacyAutoRunInUse => HasLegacyExe ? _legacyAutoRunInUse : false;

    public string? InstalledVersion
    {
        get
        {
            try
            {
                if (HasScript)
                {
                    if (File.Exists(VersionFile) && File.ReadAllText(VersionFile).Trim() is { Length: > 0 } v) return v;
                    return ParseAppVersion(File.ReadAllText(ScriptPath));
                }
                if (HasLegacyExe)
                {
                    var fv = FileVersionInfo.GetVersionInfo(LegacyExePath).FileVersion;
                    return string.IsNullOrWhiteSpace(fv) ? null : NormaliseTag(fv);
                }
                return null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                CrashReporter.Log($"[ZeroHookService.InstalledVersion] {ex.Message}");
                return null;
            }
        }
    }

    // ── Pure helpers (tests) ──────────────────────────────────────────────────

    /// <summary>"v1.1.0" → "1.1.0", "v.1.0.6" → "1.0.6", "1.2" → "1.2".</summary>
    public static string NormaliseTag(string tag)
    {
        var t = (tag ?? "").Trim();
        if (t.StartsWith("v", StringComparison.OrdinalIgnoreCase)) t = t[1..];
        if (t.StartsWith('.')) t = t[1..];
        return t.Trim();
    }

    /// <summary>The script's <c>$AppVersion = "1.1.1"</c> line, or null.</summary>
    public static string? ParseAppVersion(string? script)
    {
        if (string.IsNullOrEmpty(script)) return null;
        var m = Regex.Match(script, @"\$AppVersion\s*=\s*""(\d+(?:\.\d+)*)""");
        return m.Success ? m.Groups[1].Value : null;
    }

    private static Version? ParseVersion(string v)
    {
        var t = NormaliseTag(v);
        if (int.TryParse(t, out var major) && major >= 0) return new Version(major, 0);
        return Version.TryParse(t, out var ver) ? ver : null;
    }

    /// <summary>True when <paramref name="latest"/> is newer than <paramref name="installed"/> (as versions when both parse, otherwise when they differ).</summary>
    public static bool IsNewer(string? latest, string? installed)
    {
        if (string.IsNullOrWhiteSpace(latest)) return false;
        if (string.IsNullOrWhiteSpace(installed)) return true;
        var l = ParseVersion(latest);
        var i = ParseVersion(installed);
        if (l != null && i != null) return l > i;
        return !string.Equals(NormaliseTag(latest), NormaliseTag(installed), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>"sha256:ABC…" → lower-case hex, or null when it isn't a SHA-256 digest.</summary>
    public static string? ParseSha256Digest(string? digest)
    {
        if (string.IsNullOrWhiteSpace(digest)) return null;
        var d = digest.Trim();
        const string prefix = "sha256:";
        if (!d.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;
        var hex = d[prefix.Length..].Trim();
        return hex.Length == 64 && hex.All(Uri.IsHexDigit) ? hex.ToLowerInvariant() : null;
    }

    /// <summary>The first &lt;Command&gt; of a task's XML (XML-decoded, quotes removed, variables expanded), or null.</summary>
    public static string? ParseTaskCommand(string? xml)
    {
        if (string.IsNullOrEmpty(xml)) return null;
        var m = Regex.Match(xml, @"<Command>\s*(.*?)\s*</Command>", RegexOptions.Singleline);
        if (!m.Success) return null;
        var cmd = Environment.ExpandEnvironmentVariables(System.Net.WebUtility.HtmlDecode(m.Groups[1].Value).Trim().Trim('"'));
        return cmd.Length > 0 ? cmd : null;
    }

    /// <summary>Same file path, ignoring case, slash direction and a trailing separator.</summary>
    public static bool PathsEqual(string? a, string? b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return false;
        static string Norm(string p)
        {
            var s = p.Trim().Trim('"').Replace('/', '\\');
            try { s = Path.GetFullPath(s); }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { }
            return s.TrimEnd('\\');
        }
        return string.Equals(Norm(a), Norm(b), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Auto-Run state from a schtasks /Query /XML result, compared against <paramref name="exePath"/>.</summary>
    /// <param name="taskFileExists">Whether the task's file is in System32\Tasks (readable without admin). Decides a failed
    /// query without relying on schtasks' localised error text: no file = no task, a file = it exists but couldn't be read.
    /// Null = unknown, then the English "denied" text is the fallback.</param>
    public static ZeroHookAutoRunState AutoRunStateFrom(ZeroHookTaskQuery q, string exePath, bool? taskFileExists = null)
    {
        if (q.TimedOut) return ZeroHookAutoRunState.Unknown;
        if (q.ExitCode != 0)
        {
            if (taskFileExists is bool exists)
                return exists ? ZeroHookAutoRunState.Unknown : ZeroHookAutoRunState.NotRegistered;
            // A missing task is a non-zero exit; "Access is denied" means it may exist but can't be read
            return q.Error.Contains("denied", StringComparison.OrdinalIgnoreCase)
                ? ZeroHookAutoRunState.Unknown : ZeroHookAutoRunState.NotRegistered;
        }
        var cmd = ParseTaskCommand(q.Output);
        if (cmd == null) return ZeroHookAutoRunState.Unknown;
        return PathsEqual(cmd, exePath) ? ZeroHookAutoRunState.OurExe : ZeroHookAutoRunState.OtherExe;
    }

    /// <summary>
    /// Keeps <paramref name="tmpPath"/> as the script when its size (and SHA-256, when known) match; otherwise deletes it
    /// and leaves the current script alone. Writes version.txt on success. Never deletes the current script first.
    /// </summary>
    public bool TryInstallVerified(string tmpPath, long expectedSize, string? expectedSha256, string version)
    {
        try
        {
            var len = new FileInfo(tmpPath).Length;
            if (expectedSize > 0 && len != expectedSize)
            {
                CrashReporter.Log($"[ZeroHookService.TryInstallVerified] Size mismatch ({len} of {expectedSize} bytes) — keeping the current copy");
                DeleteQuietly(tmpPath);
                return false;
            }
            if (expectedSha256 != null)
            {
                string hash;
                using (var fs = File.OpenRead(tmpPath))
                    hash = Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
                if (!string.Equals(hash, expectedSha256, StringComparison.OrdinalIgnoreCase))
                {
                    CrashReporter.Log($"[ZeroHookService.TryInstallVerified] SHA-256 mismatch ({hash}) — keeping the current copy");
                    DeleteQuietly(tmpPath);
                    return false;
                }
            }
            else CrashReporter.Log("[ZeroHookService.TryInstallVerified] No digest in the release: checked the size only");

            File.Move(tmpPath, ScriptPath, overwrite: true);
            File.WriteAllText(VersionFile, version);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[ZeroHookService.TryInstallVerified] {ex.Message} — keeping the current copy");
            DeleteQuietly(tmpPath);
            return false;
        }
    }

    private static void DeleteQuietly(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { CrashReporter.Log($"[ZeroHookService.DeleteQuietly] Couldn't delete '{path}' — {ex.Message}"); }
    }

    // ── Running ───────────────────────────────────────────────────────────────

    /// <summary>
    /// ZeroHook's window is open (a PowerShell process with a top-level window titled "ZeroHook"; titles are readable
    /// from an elevated process, command lines aren't), or the old exe runs from our folder. Used for the row's status
    /// and to keep the old exe while it runs. A ZeroHook.exe process whose path can't be read counts as ours, to be safe.
    /// </summary>
    public bool IsRunning()
    {
        if (_isRunningOverride != null) return _isRunningOverride();
        return ScriptWindowOpen() || LegacyExeRunning();
    }

    private bool LegacyExeRunning()
    {
        if (_isRunningOverride != null) return _isRunningOverride();
        Process[] procs;
        try { procs = Process.GetProcessesByName(ProcessName); }
        catch (InvalidOperationException ex) { CrashReporter.Log($"[ZeroHookService.LegacyExeRunning] {ex.Message}"); return false; }
        try
        {
            foreach (var p in procs)
            {
                var path = GetProcessImagePath(p.Id);
                if (path == null || PathsEqual(path, LegacyExePath)) return true;
            }
            return false;
        }
        finally { foreach (var p in procs) p.Dispose(); }
    }

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextW(IntPtr hWnd, StringBuilder text, int maxCount);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    private static bool ScriptWindowOpen()
    {
        var hostPids = new HashSet<uint>();
        foreach (var name in new[] { "powershell", "pwsh" })
        {
            try
            {
                foreach (var p in Process.GetProcessesByName(name)) { hostPids.Add((uint)p.Id); p.Dispose(); }
            }
            catch (InvalidOperationException ex) { CrashReporter.Log($"[ZeroHookService.ScriptWindowOpen] {ex.Message}"); }
        }
        if (hostPids.Count == 0) return false;

        bool found = false;
        var sb = new StringBuilder(64);
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h)) return true;
            GetWindowThreadProcessId(h, out var pid);
            if (!hostPids.Contains(pid)) return true;
            sb.Clear();
            GetWindowTextW(h, sb, sb.Capacity);
            if (sb.ToString().Equals(WindowTitle, StringComparison.Ordinal)) { found = true; return false; }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, int processId);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageNameW(IntPtr hProcess, uint flags, StringBuilder exeName, ref uint size);

    private static string? GetProcessImagePath(int pid)
    {
        var h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (h == IntPtr.Zero) return null;
        try
        {
            var sb = new StringBuilder(1024);
            uint size = (uint)sb.Capacity;
            return QueryFullProcessImageNameW(h, 0, sb, ref size) ? sb.ToString() : null;
        }
        finally { NativeInterop.CloseHandle(h); }
    }

    // ── Legacy exe Auto-Run ───────────────────────────────────────────────────

    /// <summary>schtasks /Query /TN ZeroHook_AutoBlock /XML, hidden, 5 s timeout.</summary>
    private static ZeroHookTaskQuery RunSchtasksQuery()
    {
        try
        {
            var psi = new ProcessStartInfo("schtasks.exe", $"/Query /TN \"{TaskName}\" /XML")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            using var proc = Process.Start(psi);
            if (proc == null) return new ZeroHookTaskQuery(-1, "", "schtasks didn't start", TimedOut: true);
            var outTask = proc.StandardOutput.ReadToEndAsync();
            var errTask = proc.StandardError.ReadToEndAsync();
            if (!proc.WaitForExit(5000))
            {
                try { proc.Kill(); }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                { CrashReporter.Log($"[ZeroHookService.RunSchtasksQuery] Couldn't stop schtasks — {ex.Message}"); }
                CrashReporter.Log("[ZeroHookService.RunSchtasksQuery] Timed out");
                return new ZeroHookTaskQuery(-1, "", "", TimedOut: true);
            }
            return new ZeroHookTaskQuery(proc.ExitCode, outTask.GetAwaiter().GetResult(), errTask.GetAwaiter().GetResult());
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            CrashReporter.Log($"[ZeroHookService.RunSchtasksQuery] {ex.Message}");
            return new ZeroHookTaskQuery(-1, "", ex.Message, TimedOut: true);
        }
    }

    /// <summary>What the Auto-Run task points at, compared against the old exe in RHI's folder.</summary>
    public ZeroHookAutoRunState QueryLegacyAutoRun()
    {
        var q = _queryTask();
        bool? taskFile = null;
        if (q.ExitCode != 0 && !q.TimedOut)
        {
            try { taskFile = File.Exists(Path.Combine(Environment.SystemDirectory, "Tasks", TaskName)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { CrashReporter.Log($"[ZeroHookService.QueryLegacyAutoRun] Couldn't check the task file — {ex.Message}"); }
        }
        var state = AutoRunStateFrom(q, LegacyExePath, taskFile);
        if (state == ZeroHookAutoRunState.Unknown)
            CrashReporter.Log($"[ZeroHookService.QueryLegacyAutoRun] Couldn't read the {TaskName} task (exit {q.ExitCode}{(q.TimedOut ? ", timed out" : "")}): {q.Error.Trim()}");
        return state;
    }

    /// <summary>
    /// Deletes the old ZeroHook.exe once the script is downloaded, unless it runs, Auto-Run still starts it, or the task
    /// can't be read. Sets <see cref="_legacyAutoRunInUse"/>. Caller holds _lock (or is a test).
    /// </summary>
    public void CleanUpLegacyExeCore(string caller)
    {
        if (!HasLegacyExe) { _legacyAutoRunInUse = false; return; }
        var state = QueryLegacyAutoRun();
        _legacyAutoRunInUse = state == ZeroHookAutoRunState.OurExe;
        if (state is ZeroHookAutoRunState.OurExe or ZeroHookAutoRunState.Unknown)
        {
            CrashReporter.Log($"[{caller}] Old ZeroHook.exe kept: Auto-Run {(state == ZeroHookAutoRunState.OurExe ? "still starts it" : "couldn't be read")}");
            return;
        }
        if (!HasScript) return; // the script isn't downloaded yet: keep the exe so ZeroHook still works
        if (LegacyExeRunning())
        {
            CrashReporter.Log($"[{caller}] Old ZeroHook.exe kept: it's running");
            return;
        }
        try
        {
            File.Delete(LegacyExePath);
            DeleteQuietly(LegacyTmpPath);
            CrashReporter.Log($"[{caller}] Old ZeroHook.exe removed (replaced by ZeroHook.ps1)");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[{caller}] Couldn't remove the old ZeroHook.exe — {ex.Message}");
        }
    }

    public Task CheckLegacyExeAsync(string caller) => Task.Run(async () =>
    {
        if (!HasLegacyExe) return;
        await _lock.WaitAsync().ConfigureAwait(false);
        try { CleanUpLegacyExeCore(caller); }
        finally { _lock.Release(); }
    });

    // ── Release / download ────────────────────────────────────────────────────

    /// <summary>Reads the latest release (ETag-cached). True when it has a ZeroHook.ps1 asset.</summary>
    private async Task<bool> CheckLatestAsync()
    {
        if (_http == null || _etagCache == null) return false;
        try
        {
            var json = await _etagCache.GetWithETagAsync(_http, LatestApiUrl).ConfigureAwait(false);
            if (json == null)
            {
                CrashReporter.Log("[ZeroHookService.CheckLatest] Release request failed");
                return false;
            }
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var tag = root.TryGetProperty("tag_name", out var t) ? t.GetString() : null;
            string? url = null, digest = null;
            long size = -1;
            if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
                foreach (var a in assets.EnumerateArray())
                {
                    var name = a.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                    if (!name.Equals(AssetName, StringComparison.OrdinalIgnoreCase)) continue;
                    url = a.TryGetProperty("browser_download_url", out var u) ? u.GetString() : null;
                    digest = a.TryGetProperty("digest", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() : null;
                    size = a.TryGetProperty("size", out var s) && s.TryGetInt64(out var sz) ? sz : -1;
                }
            if (string.IsNullOrEmpty(tag) || url == null || !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                CrashReporter.Log($"[ZeroHookService.CheckLatest] No {AssetName} in the latest release (tag={tag ?? "null"})");
                return false;
            }
            _latestVersion = NormaliseTag(tag);
            _assetUrl = url;
            _assetSize = size;
            _assetSha256 = ParseSha256Digest(digest);
            return true;
        }
        catch (Exception ex) when (ex is JsonException or HttpRequestException or TaskCanceledException or IOException or InvalidOperationException)
        {
            CrashReporter.Log($"[ZeroHookService.CheckLatest] {ex.Message}");
            return false;
        }
    }

    /// <summary>Downloads the latest release script to .tmp and swaps it in after verification. Caller holds _lock.</summary>
    private async Task<bool> DownloadAndSwapAsync(IProgress<double>? progress)
    {
        if (_http == null || _assetUrl == null || _latestVersion == null) return false;
        Directory.CreateDirectory(Folder);
        var tmp = TmpPath;
        try
        {
            using (var response = await _http.GetAsync(_assetUrl, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false))
            {
                if (!response.IsSuccessStatusCode)
                {
                    CrashReporter.Log($"[ZeroHookService.Download] HTTP {(int)response.StatusCode} for {_assetUrl}");
                    LastError = L("Couldn't download ZeroHook (HTTP {0}).", (int)response.StatusCode);
                    return false;
                }
                long total = response.Content.Headers.ContentLength ?? _assetSize;
                await using var net  = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
                await using var file = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);
                var buffer = new byte[81920];
                long done = 0;
                int read;
                while ((read = await net.ReadAsync(buffer).ConfigureAwait(false)) > 0)
                {
                    await file.WriteAsync(buffer.AsMemory(0, read)).ConfigureAwait(false);
                    done += read;
                    if (total > 0) progress?.Report(Math.Min(1.0, (double)done / total));
                }
            }
            if (!TryInstallVerified(tmp, _assetSize, _assetSha256, _latestVersion))
            {
                LastError = L("ZeroHook's download didn't match the release (size or checksum). Try again later.");
                return false;
            }
            LastError = null;
            return true;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[ZeroHookService.Download] Failed — {ex.Message}");
            LastError = L("Couldn't download ZeroHook: {0}", ex.Message);
            DeleteQuietly(tmp);
            return false;
        }
    }

    /// <summary>Makes sure ZeroHook.ps1 is downloaded (also for users who only have the old exe).</summary>
    public async Task<bool> EnsureDownloadedAsync(IProgress<double>? progress = null)
    {
        await _lock.WaitAsync().ConfigureAwait(false);
        try
        {
            LastError = null;
            if (HasScript) return true;
            if (!await CheckLatestAsync().ConfigureAwait(false))
            {
                LastError = L("Couldn't find ZeroHook's latest release on GitHub. Try again later.");
                return false;
            }
            bool ok = await DownloadAndSwapAsync(progress).ConfigureAwait(false);
            CrashReporter.Log($"[ZeroHookService.EnsureDownloaded] {(ok ? $"Downloaded {_latestVersion}" : "Failed — " + LastError)}");
            if (ok) CleanUpLegacyExeCore("ZeroHookService.EnsureDownloaded");
            return ok;
        }
        finally { _lock.Release(); }
    }

    public Task UpdateIfNewerAsync(string caller) => Task.Run(async () =>
    {
        // No network call at all unless the user downloaded ZeroHook
        if (!IsDownloaded) return;
        if (!await _lock.WaitAsync(0).ConfigureAwait(false)) return; // a download is already under way
        try
        {
            // The script can be replaced while ZeroHook runs (PowerShell has already read it), so no running check
            if (await CheckLatestAsync().ConfigureAwait(false))
            {
                // Only the old exe: download the script (its version is the script's, not the exe's)
                var installed = HasScript ? InstalledVersion : null;
                if (!IsNewer(_latestVersion, installed))
                    CrashReporter.Log($"[{caller}] ZeroHook {installed} is current");
                else
                {
                    _isUpdating = true;
                    bool ok = await DownloadAndSwapAsync(null).ConfigureAwait(false);
                    CrashReporter.Log($"[{caller}] ZeroHook {installed ?? "(old exe)"} → {_latestVersion}: {(ok ? "updated" : "update failed, kept the current copy — " + LastError)}");
                    if (ok) UpdateHistory.Record("Experimental", "ZeroHook", installed, _latestVersion); // Component Updates window
                    if (!ok) LastError = null; // the current copy still works: don't show an error for a silent update
                }
            }
            CleanUpLegacyExeCore(caller);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            CrashReporter.Log($"[{caller}] ZeroHook update failed — {ex.Message}");
        }
        finally
        {
            _isUpdating = false;
            _lock.Release();
        }
    });

    // ── Launch / remove ───────────────────────────────────────────────────────

    /// <summary>Windows PowerShell 5.1 (ZeroHook's WPF window needs it; always present on Windows 10 / 11).</summary>
    private static string PowerShellExe => Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");

    /// <summary>The PowerShell arguments that run <paramref name="scriptPath"/>.</summary>
    public static string LaunchArguments(string scriptPath)
        => $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{scriptPath}\"";

    public (ZeroHookLaunchResult Result, string? Error) Launch()
    {
        if (!HasScript) return (ZeroHookLaunchResult.NotDownloaded, L("ZeroHook isn't downloaded."));
        try
        {
            // runas: the UAC prompt (none in Admin Mode); WindowStyle Hidden keeps the console out of sight, ZeroHook's
            // own window still shows. Started elevated straight away, so ZeroHook doesn't relaunch itself with a console.
            using var p = Process.Start(new ProcessStartInfo(PowerShellExe, LaunchArguments(ScriptPath))
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
                WorkingDirectory = Folder,
            });
            CrashReporter.Log("[ZeroHookService.Launch] Started");
            return (ZeroHookLaunchResult.Started, null);
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            CrashReporter.Log("[ZeroHookService.Launch] UAC prompt cancelled");
            return (ZeroHookLaunchResult.Cancelled, null);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            CrashReporter.Log($"[ZeroHookService.Launch] Failed — {ex.Message}");
            return (ZeroHookLaunchResult.Failed, L("Couldn't open ZeroHook: {0}", ex.Message));
        }
    }

    public static string RefuseRunningText => L("The old ZeroHook.exe is running. Close ZeroHook first, then remove it.");
    public static string RefuseAutoRunText => L(
        "ZeroHook's Auto-Run still starts the old ZeroHook.exe every time you sign in. Open ZeroHook, turn Auto-Run off "
        + "there (and on again if you want to keep it), then remove it here. (Removing it first would leave a scheduled "
        + "task pointing at a missing file.)");
    public static string RefuseUnknownText => L(
        "RHI couldn't check whether ZeroHook's Auto-Run still starts the old ZeroHook.exe, so it left ZeroHook in place. "
        + "Open ZeroHook, turn Auto-Run off (and on again if you want to keep it), then try again.");

    public string? Remove()
    {
        if (!IsDownloaded) return null;
        // Only the old exe needs guarding: Auto-Run made by the script runs ZeroHook's own copy in ProgramData
        if (HasLegacyExe)
        {
            if (LegacyExeRunning()) return RefuseRunningText;
            switch (QueryLegacyAutoRun())
            {
                case ZeroHookAutoRunState.OurExe:  CrashReporter.Log("[ZeroHookService.Remove] Refused: Auto-Run points at the old exe"); _legacyAutoRunInUse = true; return RefuseAutoRunText;
                case ZeroHookAutoRunState.Unknown: CrashReporter.Log("[ZeroHookService.Remove] Refused: Auto-Run task couldn't be read"); return RefuseUnknownText;
            }
        }
        try
        {
            // Only RHI's files: anything else in the folder stays
            if (HasLegacyExe) File.Delete(LegacyExePath);
            if (HasScript) File.Delete(ScriptPath);
            DeleteQuietly(VersionFile);
            DeleteQuietly(TmpPath);
            DeleteQuietly(LegacyTmpPath);
            _legacyAutoRunInUse = false;
            if (Directory.Exists(Folder) && !Directory.EnumerateFileSystemEntries(Folder).Any()) Directory.Delete(Folder);
            CrashReporter.Log("[ZeroHookService.Remove] Removed");
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[ZeroHookService.Remove] Failed — {ex.Message}");
            return L("Couldn't remove ZeroHook: {0}", ex.Message);
        }
    }
}
