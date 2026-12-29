// ReShadeAsyncService.cs — downloads and stages MohannedElfatih's ReShade Async builds
// (https://github.com/MohannedElfatih/reshade/releases) into %LocalAppData%\RHI\reshade-async\.
// Uses IGitHubReleaseClient (ETag-cached) so startup/update checks stay lightweight.

using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.Services;

public class ReShadeAsyncService
{
    internal const string LatestReleaseApiUrl =
        "https://api.github.com/repos/MohannedElfatih/reshade/releases/latest";

    private readonly string _cacheDir;
    private readonly long _minDllSize;
    private readonly HttpClient _http;
    private readonly IGitHubReleaseClient _releases;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private string StagedPath64 => Path.Combine(_cacheDir, AuxInstallService.RsStaged64);
    private string StagedPath32 => Path.Combine(_cacheDir, AuxInstallService.RsStaged32);
    private string VersionFile => Path.Combine(_cacheDir, "reshade_version.txt");

    public ReShadeAsyncService(HttpClient http, IGitHubReleaseClient releases)
        : this(http, releases, AuxInstallService.RsAsyncStagingDir, AuxInstallService.MinReShadeSize)
    {
    }

    internal ReShadeAsyncService(HttpClient http, IGitHubReleaseClient releases, string cacheDir, long minDllSize = AuxInstallService.MinReShadeSize)
    {
        _http = http;
        _releases = releases;
        _cacheDir = cacheDir;
        _minDllSize = minDllSize;
    }

    public static bool IsStaged =>
        File.Exists(AuxInstallService.RsAsyncStagedPath64)
        && new FileInfo(AuxInstallService.RsAsyncStagedPath64).Length > AuxInstallService.MinReShadeSize
        && File.Exists(AuxInstallService.RsAsyncStagedPath32)
        && new FileInfo(AuxInstallService.RsAsyncStagedPath32).Length > AuxInstallService.MinReShadeSize;

    private bool IsStagedLocal =>
        File.Exists(StagedPath64)
        && new FileInfo(StagedPath64).Length >= _minDllSize
        && File.Exists(StagedPath32)
        && new FileInfo(StagedPath32).Length >= _minDllSize;

    public static string? GetStagedVersion() => ReadVersionFile(Path.Combine(AuxInstallService.RsAsyncStagingDir, "reshade_version.txt"));

    internal string? GetStagedVersionLocal() => ReadVersionFile(VersionFile);

    private static string? ReadVersionFile(string versionFile)
    {
        try { return File.Exists(versionFile) ? File.ReadAllText(versionFile).Trim() : null; }
        catch (Exception ex)
        {
            CrashReporter.Log($"[ReShadeAsyncService.GetStagedVersion] Failed — {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// Checks MohannedElfatih/reshade for the latest release and downloads ReShade64.dll + ReShade32.dll
    /// into the dedicated reshade-async staging folder if not yet staged or if a newer tag is available.
    /// Returns true if new DLLs were staged.
    /// </summary>
    public async Task<bool> EnsureLatestAsync(IProgress<(string msg, double pct)>? progress = null, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(_cacheDir);
            progress?.Report((L("Checking for ReShade Async builds..."), 5));

            var release = await _releases.GetReleaseAsync(LatestReleaseApiUrl).ConfigureAwait(false);
            if (release == null || string.IsNullOrWhiteSpace(release.Tag))
            {
                CrashReporter.Log("[ReShadeAsyncService.EnsureLatestAsync] Could not fetch latest release (offline or rate-limited)");
                return false;
            }

            var currentTag = GetStagedVersionLocal();
            if (IsStagedLocal && string.Equals(currentTag, release.Tag, StringComparison.OrdinalIgnoreCase))
            {
                CrashReporter.Log($"[ReShadeAsyncService.EnsureLatestAsync] Already up to date ({currentTag})");
                progress?.Report((L("ReShade Async ({0}) is current", currentTag), 100));
                return false;
            }

            var asset64 = release.AssetNamed("ReShade64.dll");
            var asset32 = release.AssetNamed("ReShade32.dll");
            if (asset64 == null || asset32 == null)
            {
                CrashReporter.Log($"[ReShadeAsyncService.EnsureLatestAsync] Release '{release.Tag}' missing ReShade64.dll or ReShade32.dll");
                return false;
            }

            progress?.Report((L("Downloading ReShade Async {0} (64-bit)...", release.Tag), 20));
            long size64 = await DownloadDllAsync(asset64.Url, StagedPath64, ct).ConfigureAwait(false);
            if (size64 < _minDllSize)
            {
                CrashReporter.Log($"[ReShadeAsyncService.EnsureLatestAsync] 64-bit download failed or too small ({size64} bytes)");
                return false;
            }

            progress?.Report((L("Downloading ReShade Async {0} (32-bit)...", release.Tag), 65));
            long size32 = await DownloadDllAsync(asset32.Url, StagedPath32, ct).ConfigureAwait(false);
            if (size32 < _minDllSize)
            {
                CrashReporter.Log($"[ReShadeAsyncService.EnsureLatestAsync] 32-bit download failed or too small ({size32} bytes)");
                return false;
            }

            try { File.WriteAllText(VersionFile, release.Tag); }
            catch (Exception ex) { CrashReporter.Log($"[ReShadeAsyncService.EnsureLatestAsync] Version file write failed — {ex.Message}"); }

            UpdateHistory.Record("ReShade", "ReShade (Async)", currentTag, release.Tag, size64 + size32);
            CrashReporter.Log($"[ReShadeAsyncService.EnsureLatestAsync] Staged {release.Tag} (64-bit={size64} B, 32-bit={size32} B)");
            progress?.Report((L("ReShade Async ({0}) ready!", release.Tag), 100));
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            CrashReporter.Log($"[ReShadeAsyncService.EnsureLatestAsync] Failed — {ex.Message}");
            return false;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<long> DownloadDllAsync(string url, string destPath, CancellationToken ct)
    {
        var tempPath = destPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using var resp = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                CrashReporter.Log($"[ReShadeAsyncService] HTTP {(int)resp.StatusCode} downloading {url}");
                return 0;
            }
            await using (var net = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
            await using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                await net.CopyToAsync(fs, ct).ConfigureAwait(false);
            }
            var len = new FileInfo(tempPath).Length;
            if (len < _minDllSize)
            {
                File.Delete(tempPath);
                return 0;
            }
            File.Move(tempPath, destPath, overwrite: true);
            return len;
        }
        catch (Exception ex) when (ex is IOException or HttpRequestException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[ReShadeAsyncService.DownloadDll] Failed for '{destPath}' — {ex.Message}");
            try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch (IOException) { }
            return 0;
        }
    }
}
