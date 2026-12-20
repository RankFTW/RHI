// ZeroHookService.cs — ZeroHook (GS-ZeroHook/ZeroHook, GPL-3.0): a third-party Windows tool that blocks overlay hook
// DLLs and background bloat machine-wide and shows which DLLs are loaded in a running game. System-wide, not per game.
//
// RHI downloads the author's release executable (ZeroHook.exe, a minimal C# launcher embedding ZeroHook.ps1) to
//   %LocalAppData%\RHI\zerohook\ZeroHook.exe  + version.txt
// and launches it elevated (runas). Updates: download to .tmp, verify size + SHA-256 digest from the GitHub release
// API, then File.Move overwrite (skipped if ZeroHook.exe is currently running, since Windows locks the running binary).
//
// Auto-Run (ZeroHook_AutoBlock): modern ZeroHook.exe copies itself to a protected admin-only copy under
// C:\ProgramData\ZeroHook\ZeroHook.exe, so RHI's copy can be updated or removed without breaking Auto-Run. Older
// ZeroHook.exe tasks may still point straight at our folder, so Remove() still refuses while ZeroHook.exe is running,
// while ZeroHook_AutoBlock points at our ExePath, or when the task can't be read. Purge Staging Files never touches
// this folder for the same reason.
//
// Migration: users upgrading from the previous ZeroHook.ps1 setup automatically download ZeroHook.exe and have the
// leftover ZeroHook.ps1 cleaned up once ZeroHook.exe is verified and in place.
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
    string ExePath { get; }
    /// <summary>True when ZeroHook.exe (or a legacy ZeroHook.ps1) is downloaded.</summary>
    bool IsDownloaded { get; }
    /// <summary>True when ZeroHook.exe is downloaded (what Open runs).</summary>
    bool HasExe { get; }
    /// <summary>"1.3.3" from the exe's version info / version.txt (falls back to legacy script's $AppVersion), or null.</summary>
    string? InstalledVersion { get; }
    /// <summary>Latest release version from the last check, or null.</summary>
    string? LatestVersion { get; }
    /// <summary>True while a silent update is downloading / swapping the executable.</summary>
    bool IsUpdating { get; }
    /// <summary>Why the last download failed, for the UI (null after a success).</summary>
    string? LastError { get; }
    bool IsRunning();
    Task<bool> EnsureDownloadedAsync(IProgress<double>? progress = null);
    Task UpdateIfNewerAsync(string caller);
    /// <summary>True when ZeroHook's own settings have it install its updates itself (then RHI doesn't update it).</summary>
    bool UpdatesItself();
    (ZeroHookLaunchResult Result, string? Error) Launch();
    /// <summary>Deletes the downloaded files. Returns why it was refused / failed, or null when removed.</summary>
    string? Remove();
}

public class ZeroHookService : IZeroHookService
{
    private const string LatestApiUrl = "https://api.github.com/repos/GS-ZeroHook/ZeroHook/releases/latest";
    public  const string RepoUrl          = "https://github.com/GS-ZeroHook/ZeroHook";
    public  const string AssetName        = "ZeroHook.exe";
    public  const string LegacyScriptName = "ZeroHook.ps1";
    public  const string ProcessName      = "ZeroHook";
    public  const string TaskName         = "ZeroHook_AutoBlock";

    /// <summary>The folder (%LocalAppData%\RHI\zerohook).</summary>
    public static string DefaultFolder { get; } = RhiPaths.Combine("zerohook");

    private readonly HttpClient?      _http;
    private readonly IGitHubReleaseClient? _releases;
    private readonly Func<ZeroHookTaskQuery> _queryTask;
    private readonly Func<bool>? _isRunningOverride;
    private readonly SemaphoreSlim _lock = new(1, 1);

    private string? _latestVersion;
    private string? _assetUrl;
    private long _assetSize = -1;
    private string? _assetSha256;
    private volatile bool _isUpdating;

    public string Folder { get; }
    public string ExePath => Path.Combine(Folder, AssetName);
    public string LegacyScriptPath => Path.Combine(Folder, LegacyScriptName);
    private string VersionFile => Path.Combine(Folder, "version.txt");
    private string TmpPath => ExePath + ".tmp";
    private string OldExePath => ExePath + ".old";
    private string LegacyScriptTmpPath => LegacyScriptPath + ".tmp";

    public ZeroHookService(HttpClient http, IGitHubReleaseClient releases)
    {
        _http      = http;
        _releases = releases;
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

    public bool HasExe => File.Exists(ExePath);
    public bool HasLegacyScript => File.Exists(LegacyScriptPath);
    public bool IsDownloaded => HasExe || HasLegacyScript;
    public bool IsUpdating => _isUpdating;
    public string? LatestVersion => _latestVersion;
    public string? LastError { get; private set; }

    public string? InstalledVersion
    {
        get
        {
            try
            {
                if (HasExe)
                {
                    string? fileVer = File.Exists(VersionFile) && File.ReadAllText(VersionFile).Trim() is { Length: > 0 } v
                        ? v : null;
                    string? exeVer = ReadExeVersion(ExePath);
                    // Prefer the binary's embedded version if ZeroHook updated itself in place ahead of version.txt
                    if (exeVer != null && (fileVer == null || IsNewer(exeVer, fileVer)))
                        return exeVer;
                    return fileVer ?? exeVer;
                }
                if (HasLegacyScript)
                {
                    if (File.Exists(VersionFile) && File.ReadAllText(VersionFile).Trim() is { Length: > 0 } v) return v;
                    return ParseAppVersion(File.ReadAllText(LegacyScriptPath));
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

    private static string? ReadExeVersion(string exePath)
    {
        try
        {
            var vi = FileVersionInfo.GetVersionInfo(exePath);
            var rawProd = vi.ProductVersion?.Split('+')[0].Trim();
            if (!string.IsNullOrWhiteSpace(rawProd))
                return NormaliseTag(rawProd);
            if (!string.IsNullOrWhiteSpace(vi.FileVersion))
                return NormaliseTag(vi.FileVersion);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FileNotFoundException)
        {
            return null;
        }
    }

    // ── ZeroHook's own updater ────────────────────────────────────────────────

    /// <summary>ZeroHook's settings file (%LocalAppData%\ZeroHook\settings.json), written by ZeroHook itself.</summary>
    public static string ZeroHookSettingsPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ZeroHook", "settings.json");

    private bool? _lastUpdatesItself;

    /// <summary>
    /// ZeroHook installs updates by itself only when "Check for updates on start" (CheckForUpdates, default on) and
    /// "Install updates automatically" (AutoInstallUpdates, default off) are both on. Otherwise RHI keeps it updated.
    /// Read on every call, so changing it in ZeroHook takes effect at RHI's next check.
    /// </summary>
    public bool UpdatesItself()
    {
        bool result;
        try
        {
            result = File.Exists(ZeroHookSettingsPath) && ParseUpdatesItself(File.ReadAllText(ZeroHookSettingsPath));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[ZeroHookService.UpdatesItself] Couldn't read ZeroHook's settings — {ex.Message}");
            result = false;
        }
        if (_lastUpdatesItself != result)
        {
            _lastUpdatesItself = result;
            CrashReporter.Log($"[ZeroHookService.UpdatesItself] ZeroHook {(result ? "installs its own updates — RHI won't update it" : "doesn't install its own updates — RHI keeps it updated")}");
        }
        return result;
    }

    /// <summary>True when ZeroHook's settings.json has both CheckForUpdates (default true) and AutoInstallUpdates (default false) on.</summary>
    public static bool ParseUpdatesItself(string? settingsJson)
    {
        if (string.IsNullOrWhiteSpace(settingsJson)) return false;
        try
        {
            using var doc = JsonDocument.Parse(settingsJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return false;
            bool check = ReadBool(doc.RootElement, "CheckForUpdates", true);
            bool install = ReadBool(doc.RootElement, "AutoInstallUpdates", false);
            return check && install;
        }
        catch (JsonException ex)
        {
            CrashReporter.Log($"[ZeroHookService.ParseUpdatesItself] Invalid settings.json — {ex.Message}");
            return false;
        }

        static bool ReadBool(JsonElement root, string name, bool fallback) =>
            root.TryGetProperty(name, out var v) ? v.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                _ => fallback,
            } : fallback;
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

    /// <summary>The legacy script's <c>$AppVersion = "1.1.1"</c> line, or null.</summary>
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
    /// Keeps <paramref name="tmpPath"/> as ZeroHook.exe when its size (and SHA-256, when known) match; otherwise deletes it
    /// and leaves the current copy alone. Writes version.txt on success. Never deletes the current copy first.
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

            File.Move(tmpPath, ExePath, overwrite: true);
            File.WriteAllText(VersionFile, version);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[ZeroHookService.TryInstallVerified] {ex.Message} — keeping the current copy");
            LastError = DownloadErrorFor(ex);
            _blockedByAntivirus = IsAntivirusBlock(ex);
            DeleteQuietly(tmpPath);
            return false;
        }
    }

    /// <summary>Name used for ZeroHook in <see cref="AntivirusGuard"/>.</summary>
    internal const string AntivirusComponentName = "ZeroHook";

    private bool _blockedByAntivirus;

    /// <summary>Windows refused the file as a virus, or the file RHI had just written is already gone.</summary>
    internal static bool IsAntivirusBlock(Exception ex) => AntivirusGuard.IsVirusError(ex) || ex is FileNotFoundException;

    internal static string AntivirusBlockedText => L(
        "Your antivirus blocked ZeroHook. It can flag ZeroHook because of how it stops other programs from hooking into games. "
        + "To use it, allow ZeroHook in your antivirus or add an exclusion for %LocalAppData%\\RHI\\zerohook (in Windows Security: "
        + "Virus & threat protection > Manage settings > Exclusions), then try again.");

    /// <summary>What to tell the user when the download couldn't be saved or checked.</summary>
    internal static string DownloadErrorFor(Exception ex) =>
        IsAntivirusBlock(ex) ? AntivirusBlockedText : L("Couldn't download ZeroHook: {0}", ex.Message);

    private static void DeleteQuietly(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { CrashReporter.Log($"[ZeroHookService.DeleteQuietly] Couldn't delete '{path}' — {ex.Message}"); }
    }

    // ── Running ───────────────────────────────────────────────────────────────

    /// <summary>
    /// True when ZeroHook.exe is running from our folder. A ZeroHook process whose image path can't be read counts as
    /// ours, to be safe (prevents overwriting or deleting a running elevated instance).
    /// </summary>
    public bool IsRunning()
    {
        if (_isRunningOverride != null) return _isRunningOverride();
        Process[] procs;
        try { procs = Process.GetProcessesByName(ProcessName); }
        catch (InvalidOperationException ex) { CrashReporter.Log($"[ZeroHookService.IsRunning] {ex.Message}"); return false; }
        try
        {
            foreach (var p in procs)
            {
                var path = GetProcessImagePath(p.Id);
                if (path == null || PathsEqual(path, ExePath)) return true;
            }
            return false;
        }
        finally { foreach (var p in procs) p.Dispose(); }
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

    // ── Auto-Run / legacy cleanup ─────────────────────────────────────────────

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

    /// <summary>What the Auto-Run task points at, compared against our ZeroHook.exe.</summary>
    public ZeroHookAutoRunState QueryAutoRun()
    {
        var q = _queryTask();
        bool? taskFile = null;
        if (q.ExitCode != 0 && !q.TimedOut)
        {
            try { taskFile = File.Exists(Path.Combine(Environment.SystemDirectory, "Tasks", TaskName)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { CrashReporter.Log($"[ZeroHookService.QueryAutoRun] Couldn't check the task file — {ex.Message}"); }
        }
        var state = AutoRunStateFrom(q, ExePath, taskFile);
        if (state == ZeroHookAutoRunState.Unknown)
            CrashReporter.Log($"[ZeroHookService.QueryAutoRun] Couldn't read the {TaskName} task (exit {q.ExitCode}{(q.TimedOut ? ", timed out" : "")}): {q.Error.Trim()}");
        return state;
    }

    /// <summary>
    /// Deletes the legacy ZeroHook.ps1 once ZeroHook.exe is in place (the script's Auto-Run copied itself to
    /// C:\ProgramData\ZeroHook\ZeroHook.ps1, so removing RHI's copy is always safe), plus any leftover .old from
    /// ZeroHook's own self-updater. Caller holds _lock (or is a test).
    /// </summary>
    public void CleanUpLegacyScriptCore(string caller)
    {
        DeleteQuietly(OldExePath);
        if (!HasExe || !HasLegacyScript) return;
        try
        {
            File.Delete(LegacyScriptPath);
            DeleteQuietly(LegacyScriptTmpPath);
            CrashReporter.Log($"[{caller}] Legacy ZeroHook.ps1 removed (replaced by ZeroHook.exe)");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[{caller}] Couldn't remove legacy ZeroHook.ps1 — {ex.Message}");
        }
    }

    // ── Release / download ────────────────────────────────────────────────────

    /// <summary>Reads the latest release (ETag-cached). True when it has a ZeroHook.exe asset.</summary>
    private async Task<bool> CheckLatestAsync()
    {
        if (_http == null || _releases == null) return false;
        try
        {
            var release = await _releases.GetReleaseAsync(LatestApiUrl).ConfigureAwait(false);
            if (release == null)
            {
                CrashReporter.Log("[ZeroHookService.CheckLatest] Release request failed");
                return false;
            }
            string? tag = release.Tag.Length > 0 ? release.Tag : null;
            // The last asset with this name wins, as before (url, digest and size all come from it).
            var asset = release.Assets.LastOrDefault(GitHubReleaseClient.Named(AssetName));
            string? url = asset?.Url;
            long size = asset?.Size ?? -1;
            if (string.IsNullOrEmpty(tag) || url == null || !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                CrashReporter.Log($"[ZeroHookService.CheckLatest] No {AssetName} in the latest release (tag={tag ?? "null"})");
                return false;
            }
            _latestVersion = NormaliseTag(tag);
            _assetUrl = url;
            _assetSize = size;
            _assetSha256 = asset?.Sha256;
            return true;
        }
        catch (Exception ex) when (ex is IOException)
        {
            CrashReporter.Log($"[ZeroHookService.CheckLatest] {ex.Message}");
            return false;
        }
    }

    /// <summary>Downloads the latest release exe to .tmp and swaps it in after verification. Caller holds _lock.</summary>
    private async Task<bool> DownloadAndSwapAsync(IProgress<double>? progress)
    {
        if (_http == null || _assetUrl == null || _latestVersion == null) return false;
        Directory.CreateDirectory(Folder);
        var tmp = TmpPath;
        LastError = null;
        _blockedByAntivirus = false;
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
                LastError ??= L("ZeroHook's download didn't match the release (size or checksum). Try again later.");
                return false;
            }
            LastError = null;
            AntivirusGuard.Clear(AntivirusComponentName);
            return true;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[ZeroHookService.Download] Failed — {ex.Message}");
            LastError = DownloadErrorFor(ex);
            _blockedByAntivirus = IsAntivirusBlock(ex);
            DeleteQuietly(tmp);
            return false;
        }
        finally
        {
            // No pop-up from here: opening ZeroHook shows LastError, and after a silent update the current copy still works
            if (_blockedByAntivirus) AntivirusGuard.Report(AntivirusComponentName, _latestVersion, ExePath, notify: false);
        }
    }

    /// <summary>Makes sure ZeroHook.exe is downloaded (also upgrades users who only have the legacy ZeroHook.ps1).</summary>
    public async Task<bool> EnsureDownloadedAsync(IProgress<double>? progress = null)
    {
        await _lock.WaitAsync().ConfigureAwait(false);
        try
        {
            LastError = null;
            if (HasExe)
            {
                CleanUpLegacyScriptCore("ZeroHookService.EnsureDownloaded");
                return true;
            }
            if (!await CheckLatestAsync().ConfigureAwait(false))
            {
                LastError = L("Couldn't find ZeroHook's latest release on GitHub. Try again later.");
                return false;
            }
            bool ok = await DownloadAndSwapAsync(progress).ConfigureAwait(false);
            CrashReporter.Log($"[ZeroHookService.EnsureDownloaded] {(ok ? $"Downloaded {_latestVersion}" : "Failed — " + LastError)}");
            if (ok) CleanUpLegacyScriptCore("ZeroHookService.EnsureDownloaded");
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
            if (HasExe && IsRunning())
            {
                CrashReporter.Log($"[{caller}] ZeroHook is running — skipping update");
                return;
            }
            if (await CheckLatestAsync().ConfigureAwait(false))
            {
                // Legacy script only: download the exe (upgrade from ZeroHook.ps1 to ZeroHook.exe)
                var installed = HasExe ? InstalledVersion : null;
                if (!IsNewer(_latestVersion, installed))
                    CrashReporter.Log($"[{caller}] ZeroHook {installed} is current");
                else if (AntivirusGuard.IsBlocked(AntivirusComponentName, _latestVersion))
                    CrashReporter.Log($"[{caller}] ZeroHook {_latestVersion} was blocked by the antivirus — not downloading it again automatically");
                else
                {
                    _isUpdating = true;
                    bool ok = await DownloadAndSwapAsync(null).ConfigureAwait(false);
                    CrashReporter.Log($"[{caller}] ZeroHook {installed ?? "(legacy script)"} → {_latestVersion}: {(ok ? "updated" : "update failed, kept the current copy — " + LastError)}");
                    if (ok) UpdateHistory.Record("Experimental", "ZeroHook", installed, _latestVersion); // Component Updates window
                    if (!ok) LastError = null; // the current copy still works: don't show an error for a silent update
                }
            }
            CleanUpLegacyScriptCore(caller);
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

    public (ZeroHookLaunchResult Result, string? Error) Launch()
    {
        if (!HasExe) return (ZeroHookLaunchResult.NotDownloaded, L("ZeroHook isn't downloaded."));
        try
        {
            // runas: triggers the UAC prompt (none in Admin Mode) so ZeroHook starts elevated directly
            using var p = Process.Start(new ProcessStartInfo(ExePath)
            {
                UseShellExecute = true,
                Verb = "runas",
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
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode is 225 or 226) // ERROR_VIRUS_INFECTED / _DELETED
        {
            CrashReporter.Log($"[ZeroHookService.Launch] Blocked by the antivirus — {ex.Message}");
            return (ZeroHookLaunchResult.Failed, AntivirusBlockedText);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            CrashReporter.Log($"[ZeroHookService.Launch] Failed — {ex.Message}");
            return (ZeroHookLaunchResult.Failed, L("Couldn't open ZeroHook: {0}", ex.Message));
        }
    }

    public static string RefuseRunningText => L("ZeroHook is running. Close ZeroHook first, then remove it.");
    public static string RefuseAutoRunText => L(
        "ZeroHook's Auto-Run still starts RHI's copy of ZeroHook.exe every time you sign in. Open ZeroHook, turn Auto-Run off "
        + "there (and on again if you want to keep it), then remove it here. (Removing it first would leave a scheduled "
        + "task pointing at a missing file.)");
    public static string RefuseUnknownText => L(
        "RHI couldn't check whether ZeroHook's Auto-Run still starts RHI's copy of ZeroHook.exe, so it left ZeroHook in place. "
        + "Open ZeroHook, turn Auto-Run off (and on again if you want to keep it), then try again.");

    public string? Remove()
    {
        if (!IsDownloaded) return null;
        if (HasExe)
        {
            if (IsRunning()) return RefuseRunningText;
            switch (QueryAutoRun())
            {
                case ZeroHookAutoRunState.OurExe:  CrashReporter.Log("[ZeroHookService.Remove] Refused: Auto-Run points at our exe"); return RefuseAutoRunText;
                case ZeroHookAutoRunState.Unknown: CrashReporter.Log("[ZeroHookService.Remove] Refused: Auto-Run task couldn't be read"); return RefuseUnknownText;
            }
        }
        try
        {
            // Only RHI's files: anything else in the folder stays
            if (HasExe) File.Delete(ExePath);
            if (HasLegacyScript) File.Delete(LegacyScriptPath);
            DeleteQuietly(VersionFile);
            DeleteQuietly(TmpPath);
            DeleteQuietly(OldExePath);
            DeleteQuietly(LegacyScriptTmpPath);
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
