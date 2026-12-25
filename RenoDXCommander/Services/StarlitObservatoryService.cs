// StarlitObservatoryService.cs — Starlit Observatory (Kronir10/Starlit-Observatory): a third-party Windows tool
// that shows what your PC is doing, which apps are writing to your drives (Write Trails), per-app VRAM, drive health,
// and an optional desktop widget (Stargazer). System-wide, not per game.
//
// RHI downloads the author's release ZIP (Starlit-Observatory-<ver>.zip) from GitHub, verifies size + SHA-256 digest
// when provided, extracts its runtime files to
//   %LocalAppData%\RHI\starlit-observatory\Starlit Observatory.exe  + version.txt + installed_files.txt
// and launches it directly (no elevation required; the app asks for permission itself when Write Trails or SATA health
// is used). Updates are skipped while Starlit Observatory.exe is running (closing its window keeps it in the tray).

using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.Services;

public enum StarlitLaunchResult { Started, NotDownloaded, Failed }

public interface IStarlitObservatoryService
{
    string Folder { get; }
    string ExePath { get; }
    bool IsDownloaded { get; }
    string? InstalledVersion { get; }
    string? LatestVersion { get; }
    bool IsUpdating { get; }
    string? LastError { get; }
    bool IsRunning();
    Task<bool> EnsureDownloadedAsync(IProgress<double>? progress = null);
    Task UpdateIfNewerAsync(string caller);
    (StarlitLaunchResult Result, string? Error) Launch();
    /// <summary>Deletes the downloaded files. Returns why it was refused / failed, or null when removed.</summary>
    string? Remove();
}

public class StarlitObservatoryService : IStarlitObservatoryService
{
    private const string LatestApiUrl = "https://api.github.com/repos/Kronir10/Starlit-Observatory/releases/latest";
    public  const string RepoUrl      = "https://github.com/Kronir10/Starlit-Observatory";
    public  const string ExeName      = "Starlit Observatory.exe";
    public  const string ProcessName  = "Starlit Observatory";

    /// <summary>The folder (%LocalAppData%\RHI\starlit-observatory).</summary>
    public static string DefaultFolder { get; } = RhiPaths.Combine("starlit-observatory");

    private readonly HttpClient? _http;
    private readonly IGitHubReleaseClient? _releases;
    private readonly Func<bool>? _isRunningOverride;
    private readonly Func<bool>? _stopRunningOverride;
    private readonly Action? _relaunchOverride;
    private readonly SemaphoreSlim _lock = new(1, 1);

    private string? _latestVersion;
    private string? _assetUrl;
    private long _assetSize = -1;
    private string? _assetSha256;
    private volatile bool _isUpdating;

    public string Folder { get; }
    public string ExePath => Path.Combine(Folder, ExeName);
    private string VersionFile => Path.Combine(Folder, "version.txt");
    private string ManifestFile => Path.Combine(Folder, "installed_files.txt");
    private string TmpZipPath => Path.Combine(Folder, "starlit.zip.tmp");

    public StarlitObservatoryService(HttpClient http, IGitHubReleaseClient releases)
    {
        _http = http;
        _releases = releases;
        Folder = DefaultFolder;
    }

    /// <summary>Tests: a folder of their own, no network; the running, stop and relaunch hooks can be replaced.</summary>
    public StarlitObservatoryService(string folder, Func<bool>? isRunning = null, Func<bool>? stopRunning = null, Action? relaunch = null)
    {
        Folder = folder;
        _isRunningOverride = isRunning;
        _stopRunningOverride = stopRunning;
        _relaunchOverride = relaunch;
    }

    // ── State ─────────────────────────────────────────────────────────────────

    public bool IsDownloaded => File.Exists(ExePath);
    public bool IsUpdating => _isUpdating;
    public string? LatestVersion => _latestVersion;
    public string? LastError { get; private set; }

    public string? InstalledVersion
    {
        get
        {
            if (!IsDownloaded) return null;
            try
            {
                if (File.Exists(VersionFile) && File.ReadAllText(VersionFile).Trim() is { Length: > 0 } v)
                    return v;
                return ReadExeVersion(ExePath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                CrashReporter.Log($"[StarlitObservatoryService.InstalledVersion] {ex.Message}");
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
                return ZeroHookService.NormaliseTag(rawProd);
            if (!string.IsNullOrWhiteSpace(vi.FileVersion))
                return ZeroHookService.NormaliseTag(vi.FileVersion);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FileNotFoundException)
        {
            return null;
        }
    }

    // ── Pure helpers (tests) ──────────────────────────────────────────────────

    /// <summary>Picks the release ZIP asset (prefers Starlit-Observatory*.zip, else the last .zip asset).</summary>
    public static GitHubAsset? PickReleaseAsset(IReadOnlyList<GitHubAsset> assets) =>
        assets.LastOrDefault(a => a.Name.StartsWith("Starlit-Observatory", StringComparison.OrdinalIgnoreCase)
                               && a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        ?? assets.LastOrDefault(a => a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));

    private static bool IsDocOrMetadataFile(string fileName) =>
        fileName.Equals("README.txt", StringComparison.OrdinalIgnoreCase)
        || fileName.Equals("README.md", StringComparison.OrdinalIgnoreCase)
        || fileName.Equals("LICENSE.txt", StringComparison.OrdinalIgnoreCase)
        || fileName.Equals("LICENSE", StringComparison.OrdinalIgnoreCase)
        || fileName.Equals("LICENSE.md", StringComparison.OrdinalIgnoreCase)
        || fileName.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Verifies <paramref name="zipPath"/> (size and SHA-256 when known), extracts its runtime files into
    /// <see cref="Folder"/>, removes files that were dropped in the new release, and writes version.txt + installed_files.txt.
    /// </summary>
    public bool TryInstallVerifiedZip(string zipPath, long expectedSize, string? expectedSha256, string version)
    {
        string stageDir = Path.Combine(Folder, "_stage_" + Guid.NewGuid().ToString("N"));
        try
        {
            var len = new FileInfo(zipPath).Length;
            if (expectedSize > 0 && len != expectedSize)
            {
                CrashReporter.Log($"[StarlitObservatoryService.TryInstallVerifiedZip] Size mismatch ({len} of {expectedSize} bytes) — keeping the current copy");
                DeleteQuietly(zipPath);
                return false;
            }
            if (expectedSha256 != null)
            {
                string hash;
                using (var fs = File.OpenRead(zipPath))
                    hash = Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
                if (!string.Equals(hash, expectedSha256, StringComparison.OrdinalIgnoreCase))
                {
                    CrashReporter.Log($"[StarlitObservatoryService.TryInstallVerifiedZip] SHA-256 mismatch ({hash}) — keeping the current copy");
                    DeleteQuietly(zipPath);
                    return false;
                }
            }
            else CrashReporter.Log("[StarlitObservatoryService.TryInstallVerifiedZip] No digest in the release: checked the size only");

            Directory.CreateDirectory(stageDir);
            var stagedRelPaths = new List<string>();
            using (var archive = ZipFile.OpenRead(zipPath))
            {
                var fileEntries = archive.Entries
                    .Where(e => !string.IsNullOrEmpty(e.Name))
                    .ToList();
                // Strip a single common top-level folder (e.g. "Starlit Observatory/") when every entry shares it
                string? commonRoot = null;
                foreach (var e in fileEntries)
                {
                    var norm = e.FullName.Replace('\\', '/').TrimStart('/');
                    int slash = norm.IndexOf('/');
                    if (slash <= 0) { commonRoot = null; break; }
                    var first = norm[..slash];
                    if (commonRoot == null) commonRoot = first;
                    else if (!commonRoot.Equals(first, StringComparison.OrdinalIgnoreCase)) { commonRoot = null; break; }
                }

                foreach (var entry in fileEntries)
                {
                    var rel = entry.FullName.Replace('\\', '/').TrimStart('/');
                    if (commonRoot != null && rel.StartsWith(commonRoot + "/", StringComparison.OrdinalIgnoreCase))
                        rel = rel[(commonRoot.Length + 1)..];
                    if (string.IsNullOrWhiteSpace(rel)) continue;
                    var fileName = Path.GetFileName(rel);
                    if (IsDocOrMetadataFile(fileName)) continue;

                    var dest = FileHelper.SafeCombine(stageDir, rel);
                    if (dest == null) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    entry.ExtractToFile(dest, overwrite: true);
                    stagedRelPaths.Add(rel.Replace('/', '\\'));
                }
            }

            var stagedExe = FileHelper.SafeCombine(stageDir, ExeName);
            if (stagedExe == null || !File.Exists(stagedExe))
            {
                CrashReporter.Log($"[StarlitObservatoryService.TryInstallVerifiedZip] Archive did not contain '{ExeName}'");
                LastError = L("Starlit Observatory's archive didn't contain {0}.", ExeName);
                return false;
            }

            // Only close a running instance once the new archive is verified and staged.
            bool wasRunning = IsDownloaded && IsRunning();
            if (wasRunning && !StopRunningInstances())
            {
                CrashReporter.Log("[StarlitObservatoryService.TryInstallVerifiedZip] Starlit Observatory is running and couldn't be closed (may be elevated) — keeping the current copy");
                LastError = L("Starlit Observatory is running and couldn't be closed automatically (exit it from the system tray first, then try again).");
                return false;
            }

            var previousFiles = ReadTrackedFiles();
            Directory.CreateDirectory(Folder);
            foreach (var rel in stagedRelPaths)
            {
                var src = FileHelper.SafeCombine(stageDir, rel);
                var dst = FileHelper.SafeCombine(Folder, rel);
                if (src == null || dst == null) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                File.Move(src, dst, overwrite: true);
            }

            // Clean up any previously tracked files that aren't in the new release
            var newSet = new HashSet<string>(stagedRelPaths, StringComparer.OrdinalIgnoreCase);
            foreach (var oldRel in previousFiles)
            {
                if (newSet.Contains(oldRel)) continue;
                var oldPath = FileHelper.SafeCombine(Folder, oldRel);
                if (oldPath != null) DeleteQuietly(oldPath);
            }

            File.WriteAllLines(ManifestFile, stagedRelPaths);
            File.WriteAllText(VersionFile, version);

            if (wasRunning)
            {
                CrashReporter.Log("[StarlitObservatoryService.TryInstallVerifiedZip] Reopening Starlit Observatory after update");
                if (_relaunchOverride != null) _relaunchOverride();
                else Launch();
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            CrashReporter.Log($"[StarlitObservatoryService.TryInstallVerifiedZip] {ex.Message} — keeping the current copy");
            LastError = DownloadErrorFor(ex);
            _blockedByAntivirus = IsAntivirusBlock(ex);
            return false;
        }
        finally
        {
            DeleteQuietly(zipPath);
            DeleteDirectoryQuietly(stageDir);
        }
    }

    private List<string> ReadTrackedFiles()
    {
        try
        {
            if (!File.Exists(ManifestFile)) return new();
            return File.ReadAllLines(ManifestFile)
                .Select(l => l.Trim())
                .Where(l => l.Length > 0)
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new();
        }
    }

    /// <summary>Name used for Starlit Observatory in <see cref="AntivirusGuard"/>.</summary>
    internal const string AntivirusComponentName = "Starlit Observatory";

    private bool _blockedByAntivirus;

    internal static bool IsAntivirusBlock(Exception ex) => AntivirusGuard.IsVirusError(ex) || ex is FileNotFoundException;

    internal static string AntivirusBlockedText => L(
        "Your antivirus blocked Starlit Observatory. Because it isn't code-signed, security software can sometimes flag it. "
        + "To use it, allow it in your antivirus or add an exclusion for %LocalAppData%\\RHI\\starlit-observatory (in Windows Security: "
        + "Virus & threat protection > Manage settings > Exclusions), then try again.");

    internal static string DownloadErrorFor(Exception ex) =>
        IsAntivirusBlock(ex) ? AntivirusBlockedText : L("Couldn't download Starlit Observatory: {0}", ex.Message);

    private static void DeleteQuietly(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { CrashReporter.Log($"[StarlitObservatoryService.DeleteQuietly] Couldn't delete '{path}' — {ex.Message}"); }
    }

    private static void DeleteDirectoryQuietly(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { CrashReporter.Log($"[StarlitObservatoryService.DeleteDirectoryQuietly] Couldn't delete '{path}' — {ex.Message}"); }
    }

    // ── Running ───────────────────────────────────────────────────────────────

    /// <summary>
    /// True when Starlit Observatory.exe is running from our folder. An instance whose image path can't be read counts
    /// as ours, to be safe (prevents overwriting or deleting a running elevated instance).
    /// </summary>
    public bool IsRunning()
    {
        if (_isRunningOverride != null) return _isRunningOverride();
        Process[] procs;
        try { procs = Process.GetProcessesByName(ProcessName); }
        catch (InvalidOperationException ex) { CrashReporter.Log($"[StarlitObservatoryService.IsRunning] {ex.Message}"); return false; }
        try
        {
            foreach (var p in procs)
            {
                var path = GetProcessImagePath(p.Id);
                if (path == null || ZeroHookService.PathsEqual(path, ExePath)) return true;
            }
            return false;
        }
        finally { foreach (var p in procs) p.Dispose(); }
    }

    /// <summary>
    /// Stops any running Starlit Observatory.exe launched from our folder so it can be replaced in place.
    /// Closing its window only hides it to the system tray, so we terminate the process and wait for exit.
    /// Returns false if a matching process couldn't be closed (for example, running elevated while RHI isn't).
    /// </summary>
    private bool StopRunningInstances()
    {
        if (_stopRunningOverride != null) return _stopRunningOverride();
        Process[] procs;
        try { procs = Process.GetProcessesByName(ProcessName); }
        catch (InvalidOperationException ex) { CrashReporter.Log($"[StarlitObservatoryService.StopRunningInstances] {ex.Message}"); return false; }
        bool allStopped = true;
        try
        {
            foreach (var p in procs)
            {
                var path = GetProcessImagePath(p.Id);
                if (path != null && !ZeroHookService.PathsEqual(path, ExePath)) continue;
                try
                {
                    p.Kill();
                    if (!p.WaitForExit(4000)) allStopped = false;
                }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
                {
                    CrashReporter.Log($"[StarlitObservatoryService.StopRunningInstances] Couldn't stop PID {p.Id} — {ex.Message}");
                    if (!p.HasExited) allStopped = false;
                }
            }
        }
        finally { foreach (var p in procs) p.Dispose(); }
        if (allStopped) Thread.Sleep(150); // brief pause for Windows to release the exe handle
        return allStopped;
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

    // ── Release / download ────────────────────────────────────────────────────

    /// <summary>Reads the latest release (ETag-cached). True when it has a ZIP asset.</summary>
    private async Task<bool> CheckLatestAsync()
    {
        if (_http == null || _releases == null) return false;
        try
        {
            var release = await _releases.GetReleaseAsync(LatestApiUrl).ConfigureAwait(false);
            if (release == null)
            {
                CrashReporter.Log("[StarlitObservatoryService.CheckLatest] Release request failed");
                return false;
            }
            string? tag = release.Tag.Length > 0 ? release.Tag : null;
            var asset = PickReleaseAsset(release.Assets);
            string? url = asset?.Url;
            long size = asset?.Size ?? -1;
            if (string.IsNullOrEmpty(tag) || url == null || !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                CrashReporter.Log($"[StarlitObservatoryService.CheckLatest] No ZIP asset in the latest release (tag={tag ?? "null"})");
                return false;
            }
            _latestVersion = ZeroHookService.NormaliseTag(tag);
            _assetUrl = url;
            _assetSize = size;
            _assetSha256 = asset?.Sha256;
            return true;
        }
        catch (Exception ex) when (ex is IOException)
        {
            CrashReporter.Log($"[StarlitObservatoryService.CheckLatest] {ex.Message}");
            return false;
        }
    }

    /// <summary>Downloads the latest release ZIP to .tmp and extracts it after verification. Caller holds _lock.</summary>
    private async Task<bool> DownloadAndInstallAsync(IProgress<double>? progress)
    {
        if (_http == null || _assetUrl == null || _latestVersion == null) return false;
        Directory.CreateDirectory(Folder);
        var tmp = TmpZipPath;
        LastError = null;
        _blockedByAntivirus = false;
        try
        {
            using (var response = await _http.GetAsync(_assetUrl, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false))
            {
                if (!response.IsSuccessStatusCode)
                {
                    CrashReporter.Log($"[StarlitObservatoryService.Download] HTTP {(int)response.StatusCode} for {_assetUrl}");
                    LastError = L("Couldn't download Starlit Observatory (HTTP {0}).", (int)response.StatusCode);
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
            if (!TryInstallVerifiedZip(tmp, _assetSize, _assetSha256, _latestVersion))
            {
                LastError ??= L("Starlit Observatory's download didn't match the release (size or checksum). Try again later.");
                return false;
            }
            LastError = null;
            AntivirusGuard.Clear(AntivirusComponentName);
            return true;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[StarlitObservatoryService.Download] Failed — {ex.Message}");
            LastError = DownloadErrorFor(ex);
            _blockedByAntivirus = IsAntivirusBlock(ex);
            DeleteQuietly(tmp);
            return false;
        }
        finally
        {
            if (_blockedByAntivirus) AntivirusGuard.Report(AntivirusComponentName, _latestVersion, ExePath, notify: false);
        }
    }

    public async Task<bool> EnsureDownloadedAsync(IProgress<double>? progress = null)
    {
        await _lock.WaitAsync().ConfigureAwait(false);
        try
        {
            LastError = null;
            if (IsDownloaded) return true;
            if (!await CheckLatestAsync().ConfigureAwait(false))
            {
                LastError = L("Couldn't find Starlit Observatory's latest release on GitHub. Try again later.");
                return false;
            }
            bool ok = await DownloadAndInstallAsync(progress).ConfigureAwait(false);
            CrashReporter.Log($"[StarlitObservatoryService.EnsureDownloaded] {(ok ? $"Downloaded {_latestVersion}" : "Failed — " + LastError)}");
            return ok;
        }
        finally { _lock.Release(); }
    }

    public Task UpdateIfNewerAsync(string caller) => Task.Run(async () =>
    {
        // No network call at all unless the user downloaded Starlit Observatory
        if (!IsDownloaded) return;
        if (!await _lock.WaitAsync(0).ConfigureAwait(false)) return;
        try
        {
            if (await CheckLatestAsync().ConfigureAwait(false))
            {
                var installed = InstalledVersion;
                if (!ZeroHookService.IsNewer(_latestVersion, installed))
                    CrashReporter.Log($"[{caller}] Starlit Observatory {installed} is current");
                else if (AntivirusGuard.IsBlocked(AntivirusComponentName, _latestVersion))
                    CrashReporter.Log($"[{caller}] Starlit Observatory {_latestVersion} was blocked by the antivirus — not downloading it again automatically");
                else
                {
                    _isUpdating = true;
                    bool ok = await DownloadAndInstallAsync(null).ConfigureAwait(false);
                    CrashReporter.Log($"[{caller}] Starlit Observatory {installed} → {_latestVersion}: {(ok ? "updated" : "update failed, kept the current copy — " + LastError)}");
                    if (ok) UpdateHistory.Record("Experimental", "Starlit Observatory", installed, _latestVersion);
                    if (!ok) LastError = null;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            CrashReporter.Log($"[{caller}] Starlit Observatory update failed — {ex.Message}");
        }
        finally
        {
            _isUpdating = false;
            _lock.Release();
        }
    });

    // ── Launch / remove ───────────────────────────────────────────────────────

    public (StarlitLaunchResult Result, string? Error) Launch()
    {
        if (!IsDownloaded) return (StarlitLaunchResult.NotDownloaded, L("Starlit Observatory isn't downloaded."));
        try
        {
            using var p = Process.Start(new ProcessStartInfo(ExePath)
            {
                UseShellExecute = true,
                WorkingDirectory = Folder,
            });
            CrashReporter.Log("[StarlitObservatoryService.Launch] Started");
            return (StarlitLaunchResult.Started, null);
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode is 225 or 226)
        {
            CrashReporter.Log($"[StarlitObservatoryService.Launch] Blocked by the antivirus — {ex.Message}");
            return (StarlitLaunchResult.Failed, AntivirusBlockedText);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            CrashReporter.Log($"[StarlitObservatoryService.Launch] Failed — {ex.Message}");
            return (StarlitLaunchResult.Failed, L("Couldn't open Starlit Observatory: {0}", ex.Message));
        }
    }

    public static string RefuseRunningText => L("Starlit Observatory is running (it may be in the system tray). Exit it first, then remove it.");

    public string? Remove()
    {
        if (!IsDownloaded) return null;
        if (IsRunning()) return RefuseRunningText;
        try
        {
            foreach (var rel in ReadTrackedFiles())
            {
                var p = FileHelper.SafeCombine(Folder, rel);
                if (p != null && File.Exists(p)) File.Delete(p);
            }
            if (File.Exists(ExePath)) File.Delete(ExePath);
            DeleteQuietly(VersionFile);
            DeleteQuietly(ManifestFile);
            DeleteQuietly(TmpZipPath);
            if (Directory.Exists(Folder) && !Directory.EnumerateFileSystemEntries(Folder).Any())
                Directory.Delete(Folder);
            CrashReporter.Log("[StarlitObservatoryService.Remove] Removed");
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[StarlitObservatoryService.Remove] Failed — {ex.Message}");
            return L("Couldn't remove Starlit Observatory: {0}", ex.Message);
        }
    }
}
