using System;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading.Tasks;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.Services;

public readonly record struct DofInstallation(bool Installed, string? Version, bool Pending);
public readonly record struct DofDeployment(bool Success, string? Version);

/// <summary>
/// Manages the Universal UE DOF Fix addon — download, staging, install, uninstall, and update detection.
/// Targets UE 5.0–5.6 games only. Hosted on RankFTW/rhi-repo GitHub releases.
/// </summary>
public class DofFixService : IDofFixService
{
    private const string AddonFileName = "renodx-universal_ue-dof-fix.addon64";
    private const string TagPrefix = "ue-dof-fix-";
    private const string GitHubApiUrl = "https://api.github.com/repos/RankFTW/rhi-repo/releases?per_page=100";
    private const string DefaultDownloadBaseUrl = "https://github.com/RankFTW/rhi-repo/releases/download";

    private readonly HttpClient _http;
    private readonly IGitHubReleaseClient _releases;
    private readonly ICrashReporter _crashReporter;
    private readonly string _stagingDir;
    private readonly string _versionFile;

    /// <summary>Games to skip DOF Fix eligibility for (set from manifest).</summary>
    private List<string>? _skipGames;

    /// <summary>Games to force-enable DOF Fix eligibility regardless of engine detection.</summary>
    private List<string>? _forceGames;

    public DofFixService(HttpClient http, ICrashReporter crashReporter, IGitHubReleaseClient releases)
    {
        _http = http;
        _releases = releases;
        _crashReporter = crashReporter;
        _stagingDir = RhiPaths.Combine("ue-dof-fix");
        _versionFile = Path.Combine(_stagingDir, "version.txt");
    }

    /// <summary>The addon filename deployed to game folders.</summary>
    public static string FileName => AddonFileName;

    /// <summary>The currently staged version (from version.txt), or null if not staged.</summary>
    public string? StagedVersion => File.Exists(_versionFile) ? File.ReadAllText(_versionFile).Trim() : null;

    /// <summary>Whether the staging directory has the addon ready for deployment.</summary>
    public bool IsStagingReady => File.Exists(Path.Combine(_stagingDir, AddonFileName));

    /// <summary>Whether an update is available (set after CheckForUpdateAsync).</summary>
    public bool HasUpdate { get; private set; }

    /// <summary>The latest remote version tag (set after CheckForUpdateAsync).</summary>
    public string? LatestVersion { get; private set; }

    /// <summary>The release body/notes from the latest version (set after CheckForUpdateAsync or FetchReleaseNotes).</summary>
    public string? ReleaseNotes { get; private set; }

    /// <summary>Optional manifest URL override.</summary>
    public string? ManifestUrlOverride { get; set; }

    /// <summary>
    /// Sets the skip list from manifest data.
    /// </summary>
    public void SetSkipGames(List<string>? skipGames) => _skipGames = skipGames;

    /// <summary>Sets the force-eligible list from manifest data.</summary>
    public void SetForceGames(List<string>? forceGames) => _forceGames = forceGames;

    /// <summary>Returns true if the game is in the manifest dofFixForceGames list.</summary>
    public bool IsForceEligible(string? gameName)
        => !string.IsNullOrEmpty(gameName) && _forceGames != null
           && _forceGames.Contains(gameName, StringComparer.OrdinalIgnoreCase);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private string StagedFile => Path.Combine(_stagingDir, AddonFileName);
    private string StagedHashPath => Path.Combine(_stagingDir, "version.sha256");
    private bool MatchesStaging(string hash) => !File.Exists(StagedHashPath)
        || string.Equals(File.ReadAllText(StagedHashPath).Trim(), hash, StringComparison.OrdinalIgnoreCase);

    private string Receipt(string digest) => Path.Combine(_stagingDir, "builds", digest + ".txt");
    private static string HashFile(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    // Keep old build identities across staging replacements without adding files to game directories.
    private void Remember(string hash, string version)
    {
        var path = Receipt(hash);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        FileHelper.WriteAllTextAtomic(path, version, "DofFixService.Remember");
        if (File.ReadAllText(path) != version) throw new IOException("DOF Fix build receipt was not saved.");
    }

    public DofInstallation Inspect(string installPath)
    {
        if (!IsInstalledIn(installPath)) return default;
        try
        {
            var hash = HashFile(Path.Combine(installPath, AddonFileName));
            var receipt = Receipt(hash);
            string? installed = File.Exists(receipt) ? File.ReadAllText(receipt) : null;
            var staged = IsStagingReady ? StagedVersion : null;
            // Older installations have no receipts. Only identical bytes justify a version label.
            if (installed == null && staged != null && MatchesStaging(hash) && hash == HashFile(StagedFile)) installed = staged;
            var target = LatestVersion ?? staged;
            bool pending = !string.IsNullOrEmpty(target) && !string.Equals(installed, target, StringComparison.OrdinalIgnoreCase)
                && (installed == null || !ReleaseVersions.IsOlder(target, installed) || HasUpdate);
            return new(true, installed, pending);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _crashReporter.Log($"[DofFixService.Inspect] {installPath}: {ex.Message}");
            return new(true, null, false);
        }
    }

    public async Task<DofDeployment> EnsureStagingAsync(IProgress<(string message, double percent)>? progress = null)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var staged = await StageAsync(false, progress).ConfigureAwait(false);
            if (staged.Success) progress?.Report((L("DOF Fix ready"), 100));
            return staged;
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[DofFixService.EnsureStagingAsync] {ex.Message}");
            return default;
        }
        finally { _gate.Release(); }
    }

    private async Task<DofDeployment> StageAsync(bool update, IProgress<(string message, double percent)>? progress)
    {
        var previous = StagedVersion;
        bool ready = IsStagingReady && new FileInfo(StagedFile).Length > 0
            && (!File.Exists(StagedHashPath) || (previous != null && MatchesStaging(HashFile(StagedFile))));
        if (ready && !HasUpdate && (!update || (LatestVersion != null && previous == LatestVersion)))
            return new(true, previous);

        progress?.Report((L("Downloading DOF Fix..."), 10));
        var (version, downloadUrl, body, asset) = await FetchLatestReleaseInfoAsync().ConfigureAwait(false);
        if (string.IsNullOrEmpty(version) || string.IsNullOrEmpty(downloadUrl)
            || (HasUpdate && LatestVersion != null && ReleaseVersions.IsOlder(version, LatestVersion)))
        {
            _crashReporter.Log("[DofFixService] Could not resolve requested release");
            return default;
        }
        if (PulledReleases.Holds("UE DOF Fix", previous, version)) return default;
        LatestVersion = version;
        ReleaseNotes = body;
        if (ready && version == previous)
        {
            HasUpdate = false;
            return new(true, version);
        }
        HasUpdate = true;
        progress?.Report((L("Downloading DOF Fix..."), 30));
        var bytes = await _http.GetByteArrayAsync(downloadUrl).ConfigureAwait(false);
        var hash = Convert.ToHexString(SHA256.HashData(bytes));
        if (bytes.Length == 0 || (asset?.Size > 0 && asset.Size != bytes.Length)
            || (asset?.Sha256 is string digest && !hash.Equals(digest, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("DOF Fix download did not match the release asset.");

        Directory.CreateDirectory(_stagingDir);
        if (ready && !string.IsNullOrEmpty(previous))
        {
            var oldHash = HashFile(StagedFile);
            if (!File.Exists(Receipt(oldHash))) Remember(oldHash, previous);
        }
        // A failed metadata write must never leave a new binary labelled with the previous version.
        File.Delete(_versionFile);
        await FileHelper.WriteBytesAtomicAsync(StagedFile, bytes).ConfigureAwait(false);
        if (HashFile(StagedFile) != hash) throw new IOException("DOF Fix staging failed.");
        Remember(hash, version);
        FileHelper.WriteAllTextAtomic(StagedHashPath, hash, "DofFixService.StageAsync");
        if (File.ReadAllText(StagedHashPath) != hash) throw new IOException("DOF Fix digest was not saved.");
        FileHelper.WriteAllTextAtomic(_versionFile, version, "DofFixService.StageAsync");
        if (StagedVersion != version) throw new IOException("DOF Fix version was not saved.");
        HasUpdate = false;
        UpdateHistory.Record("Addon", "UE DOF Fix", previous, version, bytes.Length);
        return new(true, version);
    }

    public async Task CheckForUpdateAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var (version, _, body, _) = await FetchLatestReleaseInfoAsync().ConfigureAwait(false);
            if (string.IsNullOrEmpty(version)) return;
            ReleaseNotes = body;
            var current = StagedVersion;
            LatestVersion = PulledReleases.Holds("UE DOF Fix", current, version) ? current : version;
            HasUpdate = !string.Equals(current, LatestVersion, StringComparison.OrdinalIgnoreCase);
        }
        finally { _gate.Release(); }
    }

    public Task<DofDeployment> InstallAsync(string installPath, IProgress<(string message, double percent)>? progress = null,
        bool update = false) => Task.Run(() => DeployAsync(installPath, progress, update));

    private async Task<DofDeployment> DeployAsync(string installPath, IProgress<(string message, double percent)>? progress, bool update)
    {
        if (!Directory.Exists(installPath)) return default;
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var staged = await StageAsync(update, progress).ConfigureAwait(false);
            if (!staged.Success || (update && string.IsNullOrEmpty(staged.Version))) return default;
            progress?.Report((L("Deploying DOF Fix..."), 70));
            var bytes = await File.ReadAllBytesAsync(StagedFile).ConfigureAwait(false);
            if (bytes.Length == 0) return default;
            var hash = Convert.ToHexString(SHA256.HashData(bytes));
            if (!MatchesStaging(hash)) return default;
            if (!string.IsNullOrEmpty(staged.Version))
            {
                if (!File.Exists(StagedHashPath))
                    FileHelper.WriteAllTextAtomic(StagedHashPath, hash, "DofFixService.InstallAsync");
                if (File.Exists(Receipt(hash)) && File.ReadAllText(Receipt(hash)) != staged.Version) return default;
                if (!File.Exists(Receipt(hash))) Remember(hash, staged.Version);
            }
            var dest = Path.Combine(installPath, AddonFileName);
            await FileHelper.WriteBytesAtomicAsync(dest, bytes).ConfigureAwait(false);
            if (HashFile(dest) != hash) return default;
            _crashReporter.Log($"[DofFixService.InstallAsync] Deployed {staged.Version} to {installPath}");
            progress?.Report((L("DOF Fix installed!"), 100));
            return staged;
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[DofFixService.InstallAsync] Deploy failed — {ex.Message}");
            return default;
        }
        finally { _gate.Release(); }
    }

    /// <summary>
    /// Uninstalls the DOF Fix addon from a game folder.
    /// </summary>
    public bool Uninstall(string installPath)
    {
        if (string.IsNullOrEmpty(installPath)) return false;
        var filePath = Path.Combine(installPath, AddonFileName);
        try
        {
            if (File.Exists(filePath))
            {
                File.Delete(filePath);
                _crashReporter.Log($"[DofFixService.Uninstall] Removed from {installPath}");
            }
            return true;
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[DofFixService.Uninstall] Failed — {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Detects if the DOF Fix is installed in a game folder.
    /// </summary>
    public bool IsInstalledIn(string installPath)
        => !string.IsNullOrEmpty(installPath) && File.Exists(Path.Combine(installPath, AddonFileName));

    /// <summary>
    /// Detects if the DOF Fix is installed in a game folder (static helper).
    /// </summary>
    public static bool IsInstalled(string installPath)
        => !string.IsNullOrEmpty(installPath) && File.Exists(Path.Combine(installPath, AddonFileName));

    /// <summary>
    /// Returns the release page URL for a given version tag.
    /// </summary>
    public string GetReleaseUrl(string version)
        => $"https://github.com/RankFTW/rhi-repo/releases/tag/{TagPrefix}{version}";

    /// <summary>
    /// Determines if a game is eligible for DOF Fix based on engine hint.
    /// Must be Unreal Engine 5.0–5.6 (not 5.7+, not UE4, not non-UE), 64-bit, and not in skip list.
    /// </summary>
    public bool IsGameEligible(string? engineHint, bool is32Bit, string? gameName)
    {
        if (is32Bit) return false;

        // Force-eligible games bypass all engine detection
        if (!string.IsNullOrEmpty(gameName) && _forceGames != null
            && _forceGames.Contains(gameName, StringComparer.OrdinalIgnoreCase))
            return true;

        if (string.IsNullOrEmpty(engineHint)) return false;
        if (!engineHint.Contains("Unreal Engine 5")) return false;

        // Check skip list
        if (!string.IsNullOrEmpty(gameName) && _skipGames != null
            && _skipGames.Contains(gameName, StringComparer.OrdinalIgnoreCase))
            return false;

        // Engine hint format: "Unreal Engine 5.x.y" or "Unreal Engine 5.x" or just "Unreal Engine 5"
        // Extract the minor version after "5."
        var idx = engineHint.IndexOf("5.", StringComparison.Ordinal);
        if (idx < 0) return true; // Just "Unreal Engine 5" with no minor version — assume eligible
        var afterFive = engineHint.Substring(idx + 2);
        // Get the minor version number
        var dotIdx = afterFive.IndexOf('.');
        var minorStr = dotIdx >= 0 ? afterFive.Substring(0, dotIdx) : afterFive.TrimEnd(' ', ')');
        if (int.TryParse(minorStr, out var minor))
            return minor >= 0 && minor <= 6; // 5.0 through 5.6
        // If we can't parse (just "Unreal Engine 5" with no minor), assume eligible
        return true;
    }

    // ── Private helpers ───────────────────────────────────────────────────────

    private async Task<(string? version, string? downloadUrl, string? body, GitHubAsset? asset)> FetchLatestReleaseInfoAsync()
    {
        try
        {
            var releases = await _releases.GetReleasesAsync(GitHubApiUrl).ConfigureAwait(false);
            if (releases == null)
            {
                _crashReporter.Log($"[DofFixService] GitHub API request failed");
                return (null, null, null, null);
            }

            // Collect all matching releases, then pick the highest version
            var candidates = new List<(string version, string? downloadUrl, string? body, Version parsed, GitHubAsset? asset)>();

            foreach (var release in releases)
            {
                var tag = release.Tag;
                if (!tag.StartsWith(TagPrefix, StringComparison.OrdinalIgnoreCase)) continue;

                var version = tag.Substring(TagPrefix.Length);
                var body = release.Body;

                // Find the addon asset download URL (exact, case-sensitive name, as before)
                var asset = release.FindAsset(a => a.Name == AddonFileName);
                string? downloadUrl = asset?.Url;

                // Use manifest URL override or construct default
                if (!string.IsNullOrEmpty(ManifestUrlOverride))
                    downloadUrl = ManifestUrlOverride.Replace("{version}", version);
                else if (downloadUrl == null)
                    downloadUrl = $"{DefaultDownloadBaseUrl}/{tag}/{AddonFileName}";

                Version.TryParse(version, out var parsed);
                candidates.Add((version, downloadUrl, body, parsed ?? new Version(0, 0), asset));
            }

            if (candidates.Count == 0)
            {
                _crashReporter.Log("[DofFixService] No release found with ue-dof-fix- tag");
                return (null, null, null, null);
            }

            var best = candidates.OrderByDescending(c => c.parsed).First();
            return (best.version, best.downloadUrl, best.body, best.asset);
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[DofFixService] FetchLatestReleaseInfo failed — {ex.Message}");
            return (null, null, null, null);
        }
    }
}
