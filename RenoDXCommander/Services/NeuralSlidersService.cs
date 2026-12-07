using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

namespace RenoDXCommander.Services;

/// <summary>
/// Manages DLSS 5 Neural Sliders (speedlemur/dlss5-neural-sliders) — download, staging,
/// per-game toggle install/uninstall, and silent auto-updates.
///
/// Works alongside every 64-bit Neural Rendering method RHI manages (GITC Uplift, ShortFuse DLSS Tool,
/// DLSS5 Tool, DLSS5 Tool + DX11 Bridge, DLSS5 Feeder). Deploys <see cref="AddonFileName"/> into
/// ReShade's addon folder (<see cref="ModInstallService.GetAddonDeployPath"/>).
/// </summary>
public class NeuralSlidersService
{
    private const string GitHubApiUrl = "https://api.github.com/repos/speedlemur/dlss5-neural-sliders/releases/latest";
    public const string ReleasesPage  = "https://github.com/speedlemur/dlss5-neural-sliders";
    public const string AddonFileName = "renodx-dlss5sliders.addon64";
    private const string HistoryName  = "DLSS 5 Neural Sliders";

    private readonly HttpClient      _http;
    private readonly ICrashReporter  _crashReporter;
    private readonly GitHubETagCache _etagCache;
    private readonly string          _stagingDir;
    private readonly string          _versionFile;

    public NeuralSlidersService(HttpClient http, ICrashReporter crashReporter, GitHubETagCache etagCache)
    {
        _http          = http;
        _crashReporter = crashReporter;
        _etagCache     = etagCache;
        _stagingDir    = RhiPaths.Combine("dlss5-neural-sliders");
        _versionFile   = Path.Combine(_stagingDir, "version.txt");
    }

    public string StagedFilePath => Path.Combine(_stagingDir, AddonFileName);

    public string? StagedVersion => File.Exists(_versionFile)
        ? File.ReadAllText(_versionFile).Trim() : null;

    public bool IsStagingReady => File.Exists(StagedFilePath);

    public bool HasUpdate        { get; private set; }
    public string? LatestVersion { get; private set; }

    /// <summary>Returns true if <see cref="AddonFileName"/> is deployed in the game's addon folder.</summary>
    public static bool IsInstalled(string installPath)
    {
        if (string.IsNullOrEmpty(installPath)) return false;
        var deployDir = ModInstallService.GetAddonDeployPath(installPath);
        if (File.Exists(Path.Combine(deployDir, AddonFileName))) return true;
        return !deployDir.Equals(installPath, StringComparison.OrdinalIgnoreCase)
            && File.Exists(Path.Combine(installPath, AddonFileName));
    }

    // ── Staging & update check ────────────────────────────────────────────────

    public async Task CheckForUpdateAsync()
    {
        var (version, _) = await FetchLatestReleaseInfoAsync().ConfigureAwait(false);
        if (string.IsNullOrEmpty(version)) return;

        LatestVersion = version;
        var current = StagedVersion;
        HasUpdate = !string.Equals(current, version, StringComparison.OrdinalIgnoreCase)
            && !PulledReleases.Holds(HistoryName, current, version);
        _crashReporter.Log($"[NeuralSlidersService.CheckForUpdate] Cached={current ?? "(none)"}, Remote={version}, HasUpdate={HasUpdate}");
    }

    public async Task EnsureStagingAsync()
    {
        if (IsStagingReady && !HasUpdate)
        {
            _crashReporter.Log("[NeuralSlidersService.EnsureStaging] Already up to date");
            return;
        }

        Directory.CreateDirectory(_stagingDir);

        var (version, downloadUrl) = await FetchLatestReleaseInfoAsync().ConfigureAwait(false);
        if (string.IsNullOrEmpty(version) || string.IsNullOrEmpty(downloadUrl))
        {
            _crashReporter.Log("[NeuralSlidersService.EnsureStaging] Could not resolve latest release");
            return;
        }

        var previousVersion = StagedVersion;
        if (IsStagingReady && PulledReleases.Holds(HistoryName, previousVersion, version))
            return;

        try
        {
            var bytes = await _http.GetByteArrayAsync(downloadUrl).ConfigureAwait(false);
            if (downloadUrl.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
                var entry = zip.Entries.FirstOrDefault(e =>
                    string.Equals(Path.GetFileName(e.FullName), AddonFileName, StringComparison.OrdinalIgnoreCase))
                    ?? zip.Entries.FirstOrDefault(e =>
                        e.Name.EndsWith(".addon64", StringComparison.OrdinalIgnoreCase));
                if (entry == null)
                {
                    _crashReporter.Log($"[NeuralSlidersService.EnsureStaging] '{AddonFileName}' not found in zip");
                    return;
                }
                await FileHelper.WriteStreamAtomicAsync(entry.Open, StagedFilePath, entry.Length).ConfigureAwait(false);
            }
            else
            {
                await FileHelper.WriteBytesAtomicAsync(StagedFilePath, bytes).ConfigureAwait(false);
            }

            File.WriteAllText(_versionFile, version);
            LatestVersion = version;
            HasUpdate = false;
            _crashReporter.Log($"[NeuralSlidersService.EnsureStaging] Staged {version} ({new FileInfo(StagedFilePath).Length} bytes)");
            UpdateHistory.Record("Neural Rendering", HistoryName, previousVersion, version);
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[NeuralSlidersService.EnsureStaging] Download failed — {ex.Message}");
        }
    }

    private async Task<(string? version, string? downloadUrl)> FetchLatestReleaseInfoAsync()
    {
        try
        {
            var json = await _etagCache.GetWithETagAsync(_http, GitHubApiUrl).ConfigureAwait(false);
            if (json == null) return (null, null);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            var tag = root.TryGetProperty("tag_name", out var tagProp) ? tagProp.GetString() : null;
            if (string.IsNullOrEmpty(tag)) return (null, null);

            if (!root.TryGetProperty("assets", out var assets)) return (tag, null);
            string? zipFallback = null;
            foreach (var asset in assets.EnumerateArray())
            {
                var assetName = asset.TryGetProperty("name", out var np) ? np.GetString() : null;
                var url = asset.TryGetProperty("browser_download_url", out var up) ? up.GetString() : null;
                if (string.IsNullOrEmpty(assetName) || string.IsNullOrEmpty(url)) continue;

                if (assetName.Equals(AddonFileName, StringComparison.OrdinalIgnoreCase)
                    || assetName.EndsWith(".addon64", StringComparison.OrdinalIgnoreCase))
                    return (tag, url);

                if (zipFallback == null && assetName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                    zipFallback = url;
            }
            return (tag, zipFallback);
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[NeuralSlidersService.FetchRelease] {ex.Message}");
            return (null, null);
        }
    }

    // ── Install / Uninstall / Auto-update ─────────────────────────────────────

    /// <summary>Stages on demand if needed and deploys <see cref="AddonFileName"/> into the game's addon folder.</summary>
    public async Task<bool> InstallAsync(string installPath)
    {
        if (string.IsNullOrEmpty(installPath)) return false;
        if (!IsStagingReady)
            await EnsureStagingAsync().ConfigureAwait(false);
        if (!IsStagingReady) return false;

        try
        {
            var deployDir = ModInstallService.GetAddonDeployPath(installPath);
            Directory.CreateDirectory(deployDir);
            var dest = Path.Combine(deployDir, AddonFileName);
            File.Copy(StagedFilePath, dest, overwrite: true);
            _crashReporter.Log($"[NeuralSlidersService.Install] Deployed '{AddonFileName}' to '{deployDir}'");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _crashReporter.Log($"[NeuralSlidersService.Install] Failed for '{installPath}' — {ex.Message}");
            return false;
        }
    }

    /// <summary>Removes <see cref="AddonFileName"/> from the game's addon folder (and root if different).</summary>
    public bool Uninstall(string installPath)
    {
        if (string.IsNullOrEmpty(installPath)) return true;
        bool ok = true;
        var deployDir = ModInstallService.GetAddonDeployPath(installPath);
        ok &= TryDelete(Path.Combine(deployDir, AddonFileName));
        if (!deployDir.Equals(installPath, StringComparison.OrdinalIgnoreCase))
            ok &= TryDelete(Path.Combine(installPath, AddonFileName));
        return ok;
    }

    /// <summary>Updates an already-installed copy in place if it differs from the staged version.</summary>
    public void UpdateIfInstalled(string installPath)
    {
        if (string.IsNullOrEmpty(installPath) || !IsStagingReady) return;
        try
        {
            var deployDir = ModInstallService.GetAddonDeployPath(installPath);
            var dest = Path.Combine(deployDir, AddonFileName);
            if (File.Exists(dest) && !VulkanLayerService.FilesIdentical(StagedFilePath, dest))
            {
                File.Copy(StagedFilePath, dest, overwrite: true);
                _crashReporter.Log($"[NeuralSlidersService.UpdateIfInstalled] Updated '{dest}' to {StagedVersion ?? "latest"}");
            }
            if (!deployDir.Equals(installPath, StringComparison.OrdinalIgnoreCase))
            {
                var rootDest = Path.Combine(installPath, AddonFileName);
                if (File.Exists(rootDest) && !VulkanLayerService.FilesIdentical(StagedFilePath, rootDest))
                {
                    File.Copy(StagedFilePath, rootDest, overwrite: true);
                    _crashReporter.Log($"[NeuralSlidersService.UpdateIfInstalled] Updated '{rootDest}' to {StagedVersion ?? "latest"}");
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _crashReporter.Log($"[NeuralSlidersService.UpdateIfInstalled] Failed for '{installPath}' — {ex.Message}");
        }
    }

    private bool TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
                _crashReporter.Log($"[NeuralSlidersService.Uninstall] Deleted '{path}'");
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _crashReporter.Log($"[NeuralSlidersService.Uninstall] Delete failed '{path}' — {ex.Message}");
            return false;
        }
    }
}
