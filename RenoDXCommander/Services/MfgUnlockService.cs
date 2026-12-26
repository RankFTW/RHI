// MfgUnlockService.cs — manages MFG Unlock's (mavismmg/MFGAdaUnlock-RenoDx) Standalone 64-bit DLL
// (mfgunlock-standalone.dll, no ReShade required) and 32-bit DX9/DX11 helper package (mfgunlock-32bit.zip,
// vulkan-1.dll + MFGUnlock-Helper64\ beside DXVK x32).
// The ReShade add-on variant (renodx-mfgunlock.addon64) continues to be staged/updated by AddonPackService,
// while this service provides unified detection, staging, install, proxy-renaming, update, and uninstall
// across all three upstream delivery formats.

using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.Services;

public enum MfgUnlockInstallKind { None, Addon, Standalone, Helper32 }

public readonly record struct MfgUnlockInstallInfo(
    MfgUnlockInstallKind Kind,
    string? DeployedDllName,
    string? Version);

public class MfgUnlockService
{
    private const string LatestApiUrl = "https://api.github.com/repos/mavismmg/MFGAdaUnlock-RenoDx/releases/latest";
    public  const string RepoUrl      = "https://github.com/mavismmg/MFGAdaUnlock-RenoDx";

    public const string AddonFileName        = "renodx-mfgunlock.addon64";
    public const string StandaloneAssetName  = "mfgunlock-standalone.dll";
    public const string Helper32AssetName    = "mfgunlock-32bit.zip";

    public const string StandaloneMarkerFile = "MFGAdaUnlock.rhi-standalone.txt";
    public const string Helper32Folder       = "MFGUnlock-Helper64";
    public const string Helper32ExeName      = "MFGUnlockHelper64.exe";
    public const string Helper32WinmmName    = "winmm.dll";
    public const string Helper32VulkanDll    = "vulkan-1.dll";
    public const string Helper32MarkerName   = "MFGAdaUnlock.rhi-32bit.txt";
    public const string Helper32LogName      = "MFGUnlock32.log";
    public const string StreamlineFolderName = "MFGUnlock-Streamline";
    private const string StreamlineManagedMarker = "rhi_managed.txt";

    /// <summary>Proxy DLL names supported by mfgunlock-standalone.dll (standalone_install.hpp kNames).</summary>
    public static readonly string[] StandaloneProxyNames = { "dxgi.dll", "winmm.dll", "version.dll", "dinput8.dll", "d3d12.dll" };

    /// <summary>Streamline DLLs required inside MFGUnlock-Streamline (docs/add-frame-generation.md).</summary>
    private static readonly string[] StreamlineDllNames =
    {
        "sl.interposer.dll", "sl.common.dll", "sl.dlss_g.dll",
        "sl.reflex.dll", "sl.pcl.dll", "sl.dlss.dll",
    };

    /// <summary>Preferred Streamline / DLSS versions validated by MFG Unlock 2.x (falls back to newest in manifest).</summary>
    private const string PreferredStreamlineVersion = "2.14.16.0";
    private const string PreferredDlssVersion       = "310.9.16";
    /// <summary>SHA-256 of NVIDIA Streamline 2.14.16 SDK's nvngx_dlssg.dll (310.9.16); older cached copies are refreshed once.</summary>
    private const string ExpectedDlssg310916Sha256  = "8d59d49b36410dd6b62fef2503a5871d347415bd85d943fa0848563a95dd50c7";

    /// <summary>Proxy DLL names recommended for Vulkan games (upstream 2.0.0 notes: not dxgi.dll or dinput8.dll).</summary>
    public static readonly string[] VulkanStandaloneProxyNames = { "winmm.dll", "version.dll" };

    internal const string AntivirusComponentName = "MFG Unlock";

    private readonly HttpClient? _http;
    private readonly IGitHubReleaseClient? _releases;
    private readonly string _rootStagingDir;
    private readonly SemaphoreSlim _lock = new(1, 1);

    private string? _latestVersion;
    private GitHubAsset? _standaloneAsset;
    private GitHubAsset? _helper32Asset;

    public string StandaloneStagingDir => Path.Combine(_rootStagingDir, "standalone");
    public string StandaloneStagedDll  => Path.Combine(StandaloneStagingDir, StandaloneAssetName);
    private string StandaloneVersionFile => Path.Combine(StandaloneStagingDir, "version.txt");

    public string Helper32StagingDir   => Path.Combine(_rootStagingDir, "32bit");
    public string Helper32StagedVulkan => Path.Combine(Helper32StagingDir, Helper32VulkanDll);
    public string Helper32StagedExe    => Path.Combine(Helper32StagingDir, Helper32Folder, Helper32ExeName);
    private string Helper32VersionFile => Path.Combine(Helper32StagingDir, "version.txt");

    public MfgUnlockService(HttpClient http, IGitHubReleaseClient releases)
        : this(http, releases, RhiPaths.Combine("mfgunlock"))
    { }

    /// <summary>Tests: throwaway staging folder, no network required.</summary>
    internal MfgUnlockService(HttpClient? http, IGitHubReleaseClient? releases, string stagingDir)
    {
        _http = http;
        _releases = releases;
        _rootStagingDir = stagingDir;
    }

    public string? LatestVersion => _latestVersion;
    public string? LastError { get; private set; }

    public string? StandaloneStagedVersion => ReadVersionFile(StandaloneVersionFile);
    public string? Helper32StagedVersion   => ReadVersionFile(Helper32VersionFile);

    public bool IsStandaloneStaged => File.Exists(StandaloneStagedDll);
    public bool IsHelper32Staged   => File.Exists(Helper32StagedVulkan) && File.Exists(Helper32StagedExe);

    public bool HasStandaloneUpdate => _latestVersion != null && ZeroHookService.IsNewer(_latestVersion, StandaloneStagedVersion);
    public bool HasHelper32Update   => _latestVersion != null && ZeroHookService.IsNewer(_latestVersion, Helper32StagedVersion);

    private static string? ReadVersionFile(string path)
    {
        try
        {
            return File.Exists(path) && File.ReadAllText(path).Trim() is { Length: > 0 } v ? v : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    // ── Detection ─────────────────────────────────────────────────────────────

    public static MfgUnlockInstallInfo DetectInstall(string? installPath)
    {
        if (string.IsNullOrEmpty(installPath))
            return new MfgUnlockInstallInfo(MfgUnlockInstallKind.None, null, null);

        // 1. 32-bit helper package
        var helperMarker = Path.Combine(installPath, Helper32Folder, Helper32MarkerName);
        var helperExe    = Path.Combine(installPath, Helper32Folder, Helper32ExeName);
        var helperVulkan = Path.Combine(installPath, Helper32VulkanDll);
        if (File.Exists(helperMarker) && (File.Exists(helperExe) || File.Exists(helperVulkan)))
        {
            var ver = ReadMarkerKey(helperMarker, "version");
            return new MfgUnlockInstallInfo(MfgUnlockInstallKind.Helper32, Helper32VulkanDll, ver);
        }

        // 2. Standalone 64-bit DLL
        var standaloneMarker = Path.Combine(installPath, StandaloneMarkerFile);
        if (File.Exists(standaloneMarker))
        {
            var dll = ReadMarkerKey(standaloneMarker, "dll");
            var ver = ReadMarkerKey(standaloneMarker, "version");
            if (!string.IsNullOrWhiteSpace(dll))
            {
                var dllPath = FileHelper.SafeCombine(installPath, dll);
                if (dllPath != null && File.Exists(dllPath))
                    return new MfgUnlockInstallInfo(MfgUnlockInstallKind.Standalone, dll, ver);
            }
        }

        // 3. ReShade add-on (AddonPath or root)
        var deployDir = ModInstallService.GetAddonDeployPath(installPath);
        if (File.Exists(Path.Combine(deployDir, AddonFileName))
            || File.Exists(Path.Combine(installPath, AddonFileName)))
        {
            return new MfgUnlockInstallInfo(MfgUnlockInstallKind.Addon, AddonFileName, AddonPackService.LoadAddonVersion("MFG Ada Unlock"));
        }

        return new MfgUnlockInstallInfo(MfgUnlockInstallKind.None, null, null);
    }

    public static bool IsAnyInstalledIn(string? installPath) =>
        DetectInstall(installPath).Kind != MfgUnlockInstallKind.None;

    /// <summary>Where MFGAdaUnlock.ini lives for this game (inside MFGUnlock-Helper64\ for 32-bit installs, else beside the exe).</summary>
    public static string GetIniPath(string installPath, bool is32Bit)
    {
        if (string.IsNullOrEmpty(installPath)) return "";
        if (is32Bit || DetectInstall(installPath).Kind == MfgUnlockInstallKind.Helper32)
            return Path.Combine(installPath, Helper32Folder, MfgUnlockLatewarp.IniName);
        return Path.Combine(installPath, MfgUnlockLatewarp.IniName);
    }

    /// <summary>Picks the best free proxy DLL name for Standalone mode.</summary>
    public static string PickBestStandaloneProxy(string installPath, bool isVulkan, IReadOnlySet<string>? rhiOwnedDlls = null)
    {
        var candidates = isVulkan ? VulkanStandaloneProxyNames : StandaloneProxyNames;
        foreach (var name in candidates)
        {
            if (rhiOwnedDlls != null && rhiOwnedDlls.Contains(name)) continue;
            if (!File.Exists(Path.Combine(installPath, name))) return name;
        }
        foreach (var name in candidates)
        {
            if (rhiOwnedDlls == null || !rhiOwnedDlls.Contains(name)) return name;
        }
        return candidates[0];
    }

    private static string? ReadMarkerKey(string markerPath, string key)
    {
        try
        {
            foreach (var line in File.ReadAllLines(markerPath))
            {
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                if (line[..eq].Trim().Equals(key, StringComparison.OrdinalIgnoreCase))
                {
                    var val = line[(eq + 1)..].Trim();
                    return val.Length > 0 ? val : null;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return null;
    }

    // ── Release check & staging ───────────────────────────────────────────────

    public async Task<bool> CheckForUpdateAsync()
    {
        if (_http == null || _releases == null) return false;
        try
        {
            var release = await _releases.GetReleaseAsync(LatestApiUrl).ConfigureAwait(false);
            if (release == null || string.IsNullOrWhiteSpace(release.Tag)) return false;
            _latestVersion = ZeroHookService.NormaliseTag(release.Tag);
            _standaloneAsset = release.Assets.LastOrDefault(GitHubReleaseClient.Named(StandaloneAssetName));
            _helper32Asset   = release.Assets.LastOrDefault(GitHubReleaseClient.Named(Helper32AssetName));
            return true;
        }
        catch (Exception ex) when (ex is IOException or HttpRequestException or TaskCanceledException)
        {
            CrashReporter.Log($"[MfgUnlockService.CheckForUpdateAsync] {ex.Message}");
            return false;
        }
    }

    public async Task<bool> EnsureStandaloneStagedAsync(bool forceRefresh = false)
    {
        await _lock.WaitAsync().ConfigureAwait(false);
        try
        {
            LastError = null;
            if (IsStandaloneStaged && !forceRefresh && !HasStandaloneUpdate) return true;
            if (_standaloneAsset == null || forceRefresh)
                await CheckForUpdateAsync().ConfigureAwait(false);
            if (_standaloneAsset == null || _latestVersion == null)
            {
                LastError = L("Couldn't find MFG Unlock's standalone DLL on GitHub. Try again later.");
                return IsStandaloneStaged;
            }
            if (IsStandaloneStaged && !ZeroHookService.IsNewer(_latestVersion, StandaloneStagedVersion))
                return true;

            Directory.CreateDirectory(StandaloneStagingDir);
            var tmp = StandaloneStagedDll + ".tmp";
            if (!await DownloadAssetAsync(_standaloneAsset, tmp).ConfigureAwait(false))
                return IsStandaloneStaged;

            if (!VerifyFile(tmp, _standaloneAsset.Size, _standaloneAsset.Sha256))
            {
                DeleteQuietly(tmp);
                LastError = L("MFG Unlock's download didn't match the release (size or checksum). Try again later.");
                return IsStandaloneStaged;
            }
            File.Move(tmp, StandaloneStagedDll, overwrite: true);
            File.WriteAllText(StandaloneVersionFile, _latestVersion);
            AntivirusGuard.Clear(AntivirusComponentName);
            CrashReporter.Log($"[MfgUnlockService.EnsureStandaloneStagedAsync] Staged standalone v{_latestVersion}");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HttpRequestException or TaskCanceledException)
        {
            CrashReporter.Log($"[MfgUnlockService.EnsureStandaloneStagedAsync] Failed — {ex.Message}");
            LastError = AntivirusGuard.IsVirusError(ex)
                ? L("Your antivirus blocked mfgunlock-standalone.dll (false positive). Allow it or add an exclusion, then try again.")
                : L("Couldn't download MFG Unlock: {0}", ex.Message);
            if (AntivirusGuard.IsVirusError(ex)) AntivirusGuard.Report(AntivirusComponentName, _latestVersion, StandaloneStagedDll, notify: false);
            return false;
        }
        finally { _lock.Release(); }
    }

    public async Task<bool> EnsureHelper32StagedAsync(bool forceRefresh = false)
    {
        await _lock.WaitAsync().ConfigureAwait(false);
        try
        {
            LastError = null;
            if (IsHelper32Staged && !forceRefresh && !HasHelper32Update) return true;
            if (_helper32Asset == null || forceRefresh)
                await CheckForUpdateAsync().ConfigureAwait(false);
            if (_helper32Asset == null || _latestVersion == null)
            {
                LastError = L("Couldn't find MFG Unlock's 32-bit package on GitHub. Try again later.");
                return IsHelper32Staged;
            }
            if (IsHelper32Staged && !ZeroHookService.IsNewer(_latestVersion, Helper32StagedVersion))
                return true;

            Directory.CreateDirectory(Helper32StagingDir);
            var tmpZip = Path.Combine(Helper32StagingDir, "helper32.zip.tmp");
            if (!await DownloadAssetAsync(_helper32Asset, tmpZip).ConfigureAwait(false))
                return IsHelper32Staged;

            if (!StageVerifiedHelper32Zip(tmpZip, _helper32Asset.Size, _helper32Asset.Sha256, _latestVersion))
                return IsHelper32Staged;

            AntivirusGuard.Clear(AntivirusComponentName);
            CrashReporter.Log($"[MfgUnlockService.EnsureHelper32StagedAsync] Staged 32-bit helper v{_latestVersion}");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HttpRequestException or TaskCanceledException or InvalidDataException)
        {
            CrashReporter.Log($"[MfgUnlockService.EnsureHelper32StagedAsync] Failed — {ex.Message}");
            LastError = AntivirusGuard.IsVirusError(ex)
                ? L("Your antivirus blocked MFG Unlock's 32-bit helper (MFGUnlockHelper64.exe / winmm.dll). Allow it or add an exclusion, then try again.")
                : L("Couldn't download MFG Unlock 32-bit: {0}", ex.Message);
            if (AntivirusGuard.IsVirusError(ex)) AntivirusGuard.Report(AntivirusComponentName, _latestVersion, Helper32StagedExe, notify: false);
            return false;
        }
        finally { _lock.Release(); }
    }

    /// <summary>Verifies and extracts mfgunlock-32bit.zip into <see cref="Helper32StagingDir"/>. Used by download and tests.</summary>
    internal bool StageVerifiedHelper32Zip(string zipPath, long expectedSize, string? expectedSha256, string version)
    {
        var tempExtract = Path.Combine(_rootStagingDir, "_stage32_" + Guid.NewGuid().ToString("N"));
        try
        {
            if (!VerifyFile(zipPath, expectedSize, expectedSha256))
            {
                LastError = L("MFG Unlock's 32-bit download didn't match the release (size or checksum). Try again later.");
                return false;
            }

            Directory.CreateDirectory(tempExtract);
            using (var archive = ZipFile.OpenRead(zipPath))
            {
                foreach (var entry in archive.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name)) continue;
                    var rel = entry.FullName.Replace('\\', '/').TrimStart('/');
                    if (IsDocFile(Path.GetFileName(rel))) continue;
                    var dst = FileHelper.SafeCombine(tempExtract, rel);
                    if (dst == null) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                    entry.ExtractToFile(dst, overwrite: true);
                }
            }

            if (!File.Exists(Path.Combine(tempExtract, Helper32VulkanDll))
                || !File.Exists(Path.Combine(tempExtract, Helper32Folder, Helper32ExeName)))
            {
                LastError = L("MFG Unlock's 32-bit archive was missing expected files.");
                return false;
            }

            Directory.CreateDirectory(Helper32StagingDir);
            foreach (var srcFile in Directory.GetFiles(tempExtract, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(tempExtract, srcFile);
                var dst = FileHelper.SafeCombine(Helper32StagingDir, rel);
                if (dst == null) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                File.Move(srcFile, dst, overwrite: true);
            }
            File.WriteAllText(Helper32VersionFile, version);
            return true;
        }
        finally
        {
            DeleteQuietly(zipPath);
            DeleteDirectoryQuietly(tempExtract);
        }
    }

    private async Task<bool> DownloadAssetAsync(GitHubAsset asset, string destPath)
    {
        if (_http == null) return false;
        using var response = await _http.GetAsync(asset.Url, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            LastError = L("Couldn't download MFG Unlock (HTTP {0}).", (int)response.StatusCode);
            return false;
        }
        await using var net = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
        await using var file = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);
        await net.CopyToAsync(file).ConfigureAwait(false);
        return true;
    }

    private static bool VerifyFile(string path, long expectedSize, string? expectedSha256)
    {
        if (expectedSize > 0 && new FileInfo(path).Length != expectedSize) return false;
        if (!string.IsNullOrWhiteSpace(expectedSha256))
        {
            using var fs = File.OpenRead(path);
            var hash = Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
            if (!string.Equals(hash, expectedSha256, StringComparison.OrdinalIgnoreCase)) return false;
        }
        return true;
    }

    private static bool IsDocFile(string fileName) =>
        fileName.Equals("README.txt", StringComparison.OrdinalIgnoreCase)
        || fileName.Equals("README.md", StringComparison.OrdinalIgnoreCase)
        || fileName.Equals("LICENSES.txt", StringComparison.OrdinalIgnoreCase)
        || fileName.Equals("LICENSE.txt", StringComparison.OrdinalIgnoreCase)
        || fileName.Equals("LICENSE", StringComparison.OrdinalIgnoreCase);

    // ── Install / rename / update / uninstall ─────────────────────────────────

    private bool CheckProxySlotAvailable(string installPath, string proxyDllName, bool isOwnSlot,
        IReadOnlyDictionary<string, string>? rhiOwnedDlls)
    {
        if (rhiOwnedDlls != null && rhiOwnedDlls.TryGetValue(proxyDllName, out var owner))
        {
            LastError = L("{0} is already used by {1} in this game. Choose another DLL name.", proxyDllName, owner);
            CrashReporter.Log($"[MfgUnlockService] Refused '{proxyDllName}' in '{installPath}' — owned by {owner}");
            return false;
        }
        if (AuxInstallService.IsLegacyProxy(installPath, proxyDllName))
        {
            LastError = L("{0} is already used by a legacy graphics wrapper in this game. Choose another DLL name.", proxyDllName);
            CrashReporter.Log($"[MfgUnlockService] Refused '{proxyDllName}' in '{installPath}' — legacy proxy present");
            return false;
        }
        var dest = FileHelper.SafeCombine(installPath, proxyDllName);
        if (dest == null) return false;
        if (!isOwnSlot && File.Exists(dest) && AuxInstallService.HasRealBackup(dest))
        {
            LastError = L("{0} and {0}.original already exist in the game folder. Choose another DLL name.", proxyDllName);
            CrashReporter.Log($"[MfgUnlockService] Refused '{proxyDllName}' in '{installPath}' — foreign DLL + real .original backup exist");
            return false;
        }
        return true;
    }

    public bool InstallStandalone(string installPath, string proxyDllName,
        IReadOnlyDictionary<string, string>? rhiOwnedDlls = null)
    {
        LastError = null;
        if (string.IsNullOrEmpty(installPath) || !IsStandaloneStaged) return false;
        if (!StandaloneProxyNames.Contains(proxyDllName, StringComparer.OrdinalIgnoreCase)) return false;

        var existing = DetectInstall(installPath);
        bool replacingOwn = existing.Kind == MfgUnlockInstallKind.Standalone
            && !string.IsNullOrEmpty(existing.DeployedDllName)
            && existing.DeployedDllName.Equals(proxyDllName, StringComparison.OrdinalIgnoreCase);

        if (!CheckProxySlotAvailable(installPath, proxyDllName, replacingOwn, rhiOwnedDlls))
            return false;

        var dest = FileHelper.SafeCombine(installPath, proxyDllName);
        if (dest == null) return false;

        // If previously installed under a different proxy DLL name, restore the old slot first
        if (existing.Kind == MfgUnlockInstallKind.Standalone && !replacingOwn)
            UninstallStandalone(installPath);

        AuxInstallService.SentinelBackupReplacingOwn(dest, replacingOwn);
        try
        {
            File.Copy(StandaloneStagedDll, dest, overwrite: true);
            var ver = StandaloneStagedVersion ?? _latestVersion ?? "";
            File.WriteAllLines(Path.Combine(installPath, StandaloneMarkerFile), new[]
            {
                $"dll={proxyDllName}",
                $"version={ver}",
            });
            CrashReporter.Log($"[MfgUnlockService.InstallStandalone] Installed standalone v{ver} as '{proxyDllName}' in '{installPath}'");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (!replacingOwn) AuxInstallService.SentinelRestore(dest);
            LastError = L("Couldn't copy MFG Unlock to {0}: {1}", proxyDllName, ex.Message);
            CrashReporter.Log($"[MfgUnlockService.InstallStandalone] Copy failed for '{dest}' — {ex.Message}");
            return false;
        }
    }

    public bool RenameStandaloneProxy(string installPath, string newProxyDllName,
        IReadOnlyDictionary<string, string>? rhiOwnedDlls = null)
    {
        LastError = null;
        if (string.IsNullOrEmpty(installPath)) return false;
        if (!StandaloneProxyNames.Contains(newProxyDllName, StringComparer.OrdinalIgnoreCase)) return false;
        var existing = DetectInstall(installPath);
        if (existing.Kind != MfgUnlockInstallKind.Standalone || string.IsNullOrEmpty(existing.DeployedDllName)) return false;
        if (existing.DeployedDllName.Equals(newProxyDllName, StringComparison.OrdinalIgnoreCase)) return true;

        if (!CheckProxySlotAvailable(installPath, newProxyDllName, isOwnSlot: false, rhiOwnedDlls))
            return false;

        var oldPath = FileHelper.SafeCombine(installPath, existing.DeployedDllName);
        var newPath = FileHelper.SafeCombine(installPath, newProxyDllName);
        if (oldPath == null || newPath == null || !File.Exists(oldPath)) return false;

        AuxInstallService.SentinelBackup(newPath);
        try
        {
            File.Copy(oldPath, newPath, overwrite: true);
            AuxInstallService.SentinelRestore(oldPath);
            File.WriteAllLines(Path.Combine(installPath, StandaloneMarkerFile), new[]
            {
                $"dll={newProxyDllName}",
                $"version={existing.Version ?? StandaloneStagedVersion ?? ""}",
            });
            CrashReporter.Log($"[MfgUnlockService.RenameStandaloneProxy] Moved '{existing.DeployedDllName}' → '{newProxyDllName}' in '{installPath}'");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AuxInstallService.SentinelRestore(newPath);
            LastError = L("Couldn't rename the standalone DLL to {0}: {1}", newProxyDllName, ex.Message);
            CrashReporter.Log($"[MfgUnlockService.RenameStandaloneProxy] Copy failed '{oldPath}' → '{newPath}' — {ex.Message}");
            return false;
        }
    }

    public void UninstallStandalone(string installPath)
    {
        if (string.IsNullOrEmpty(installPath)) return;
        var markerPath = Path.Combine(installPath, StandaloneMarkerFile);
        var dllName = File.Exists(markerPath) ? ReadMarkerKey(markerPath, "dll") : null;
        if (!string.IsNullOrWhiteSpace(dllName))
        {
            var dest = FileHelper.SafeCombine(installPath, dllName);
            if (dest != null) AuxInstallService.SentinelRestore(dest);
        }
        DeleteQuietly(markerPath);
        CrashReporter.Log($"[MfgUnlockService.UninstallStandalone] Removed standalone ('{dllName ?? "none"}') from '{installPath}'");
    }

    public bool InstallHelper32(string installPath)
    {
        LastError = null;
        if (string.IsNullOrEmpty(installPath) || !IsHelper32Staged) return false;

        // Back up vulkan-1.dll if a game/mod already had one (avoid overwriting backup with our own copy on reinstall)
        var destVulkan = FileHelper.SafeCombine(installPath, Helper32VulkanDll);
        if (destVulkan == null) return false;
        bool replacingOwn = DetectInstall(installPath).Kind == MfgUnlockInstallKind.Helper32;
        AuxInstallService.SentinelBackupReplacingOwn(destVulkan, replacingOwn);

        var deployedRel = new List<string>();
        foreach (var srcFile in Directory.GetFiles(Helper32StagingDir, "*", SearchOption.AllDirectories))
        {
            if (Path.GetFileName(srcFile).Equals("version.txt", StringComparison.OrdinalIgnoreCase)) continue;
            var rel = Path.GetRelativePath(Helper32StagingDir, srcFile);
            // Never overwrite user's MFGAdaUnlock.ini
            if (Path.GetFileName(rel).Equals(MfgUnlockLatewarp.IniName, StringComparison.OrdinalIgnoreCase)) continue;
            var dst = FileHelper.SafeCombine(installPath, rel);
            if (dst == null) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
            File.Copy(srcFile, dst, overwrite: true);
            deployedRel.Add(rel);
        }

        var ver = Helper32StagedVersion ?? _latestVersion ?? "";
        var markerLines = new List<string> { $"version={ver}" };
        markerLines.AddRange(deployedRel.Select(r => $"file={r}"));
        var markerPath = Path.Combine(installPath, Helper32Folder, Helper32MarkerName);
        Directory.CreateDirectory(Path.GetDirectoryName(markerPath)!);
        File.WriteAllLines(markerPath, markerLines);

        // Mirror helper64.cpp TurnOnOnce(): enable AddFrameGeneration=1 if not already configured
        var helperIni = Path.Combine(installPath, Helper32Folder, MfgUnlockLatewarp.IniName);
        if (Dlssg20_30Service.ReadIniValue(helperIni, "DLSSG", "AddFrameGeneration") == null)
            Dlssg20_30Service.WriteIniValue(helperIni, "DLSSG", "AddFrameGeneration", "1");

        CrashReporter.Log($"[MfgUnlockService.InstallHelper32] Installed 32-bit helper v{ver} in '{installPath}'");
        return true;
    }

    public void UninstallHelper32(string installPath)
    {
        if (string.IsNullOrEmpty(installPath)) return;
        var destVulkan = FileHelper.SafeCombine(installPath, Helper32VulkanDll);
        if (destVulkan != null) AuxInstallService.SentinelRestore(destVulkan);

        RemoveStreamlineRuntime(Path.Combine(installPath, Helper32Folder));

        var markerPath = Path.Combine(installPath, Helper32Folder, Helper32MarkerName);
        if (File.Exists(markerPath))
        {
            foreach (var line in File.ReadAllLines(markerPath))
            {
                if (!line.StartsWith("file=", StringComparison.OrdinalIgnoreCase)) continue;
                var rel = line[5..].Trim();
                if (rel.Equals(Helper32VulkanDll, StringComparison.OrdinalIgnoreCase)) continue; // already handled via SentinelRestore
                var p = FileHelper.SafeCombine(installPath, rel);
                if (p != null) DeleteQuietly(p);
            }
            DeleteQuietly(markerPath);
        }
        else
        {
            DeleteQuietly(Path.Combine(installPath, Helper32Folder, Helper32ExeName));
            DeleteQuietly(Path.Combine(installPath, Helper32Folder, Helper32WinmmName));
        }

        DeleteQuietly(Path.Combine(installPath, Helper32LogName));
        var helperDir = Path.Combine(installPath, Helper32Folder);
        if (Directory.Exists(helperDir) && !Directory.EnumerateFileSystemEntries(helperDir).Any())
            DeleteDirectoryQuietly(helperDir);
        CrashReporter.Log($"[MfgUnlockService.UninstallHelper32] Removed 32-bit helper from '{installPath}'");
    }

    /// <summary>
    /// <see cref="UpdateInstalled"/> for every folder; how many were updated. A game that can't be updated now (running, no
    /// access) is logged and skipped, so it doesn't stop the others; the next update pass tries it again.
    /// </summary>
    internal static int UpdateEach(IEnumerable<string> installPaths, Func<string, bool> update)
    {
        int updated = 0;
        foreach (var path in installPaths)
        {
            try { if (update(path)) updated++; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                CrashReporter.Log($"[MfgUnlockService.UpdateEach] '{path}' skipped — {ex.Message}");
            }
        }
        return updated;
    }

    /// <summary>Updates Standalone or Helper32 in place when a newer staged build is available. Returns true if updated.</summary>
    public bool UpdateInstalled(string installPath)
    {
        var info = DetectInstall(installPath);
        if (info.Kind == MfgUnlockInstallKind.Standalone
            && IsStandaloneStaged
            && !string.IsNullOrEmpty(info.DeployedDllName)
            && ZeroHookService.IsNewer(StandaloneStagedVersion, info.Version))
        {
            return InstallStandalone(installPath, info.DeployedDllName);
        }
        if (info.Kind == MfgUnlockInstallKind.Helper32
            && IsHelper32Staged
            && ZeroHookService.IsNewer(Helper32StagedVersion, info.Version))
        {
            return InstallHelper32(installPath);
        }
        return false;
    }

    /// <summary>Launches MFGUnlock-Helper64\MFGUnlockHelper64.exe once so it downloads NVIDIA's Streamline files for 32-bit games.</summary>
    public static string? LaunchHelper32Setup(string installPath)
    {
        var exe = Path.Combine(installPath, Helper32Folder, Helper32ExeName);
        if (!File.Exists(exe)) return L("{0} wasn't found. Install MFG Unlock first.", Helper32ExeName);
        try
        {
            using var p = Process.Start(new ProcessStartInfo(exe)
            {
                UseShellExecute = true,
                WorkingDirectory = Path.Combine(installPath, Helper32Folder),
            });
            CrashReporter.Log($"[MfgUnlockService.LaunchHelper32Setup] Started '{exe}'");
            return null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            CrashReporter.Log($"[MfgUnlockService.LaunchHelper32Setup] Failed — {ex.Message}");
            return ex.Message;
        }
    }

    // ── MFGUnlock-Streamline runtime (1-click Add frame generation & 32-bit) ──

    /// <summary>True when MFGUnlock-Streamline under <paramref name="parentDir"/> has the core Streamline DLLs (matches streamline_location.hpp).</summary>
    public static bool HasStreamlineRuntime(string parentDir)
    {
        if (string.IsNullOrEmpty(parentDir)) return false;
        var dir = Path.Combine(parentDir, StreamlineFolderName);
        return File.Exists(Path.Combine(dir, "sl.interposer.dll"))
            && File.Exists(Path.Combine(dir, "sl.dlss_g.dll"))
            && File.Exists(Path.Combine(dir, "nvngx_dlssg.dll"));
    }

    /// <summary>
    /// Deploys NVIDIA Streamline 2.14.16 + nvngx_dlssg.dll + nvngx_dlss.dll from RHI's DLSS/Streamline cache into
    /// <c>&lt;parentDir&gt;\MFGUnlock-Streamline\</c>, so Add frame generation and 32-bit games work on first launch
    /// without needing MFG Unlock's in-game downloader.
    /// </summary>
    public static async Task<bool> DeployStreamlineRuntimeAsync(string parentDir, IDlssStreamlineService dlssSvc)
    {
        if (string.IsNullOrEmpty(parentDir)) return false;
        try
        {
            var slDir = await dlssSvc.EnsureSpecificStreamlineCachedAsync(PreferredStreamlineVersion).ConfigureAwait(false)
                        ?? await dlssSvc.EnsureNewestStreamlineCachedAsync().ConfigureAwait(false);
            var dlssgPath = await dlssSvc.EnsureSpecificDlssgCachedAsync(PreferredDlssVersion).ConfigureAwait(false);
            if (!string.IsNullOrEmpty(dlssgPath) && File.Exists(dlssgPath) && !VerifyFile(dlssgPath, -1, ExpectedDlssg310916Sha256))
            {
                CrashReporter.Log($"[MfgUnlockService.DeployStreamlineRuntimeAsync] Refreshing stale cached nvngx_dlssg.dll ({PreferredDlssVersion}) to match Streamline SDK hash");
                DeleteQuietly(dlssgPath);
                dlssgPath = await dlssSvc.EnsureSpecificDlssgCachedAsync(PreferredDlssVersion).ConfigureAwait(false);
            }
            dlssgPath ??= await dlssSvc.EnsureNewestDlssgCachedAsync().ConfigureAwait(false);
            var dlssPath = await dlssSvc.EnsureSpecificDlssCachedAsync(PreferredDlssVersion).ConfigureAwait(false)
                           ?? await dlssSvc.EnsureNewestDlssCachedAsync().ConfigureAwait(false);

            if (string.IsNullOrEmpty(slDir) || !Directory.Exists(slDir)
                || string.IsNullOrEmpty(dlssgPath) || !File.Exists(dlssgPath))
            {
                CrashReporter.Log($"[MfgUnlockService.DeployStreamlineRuntimeAsync] Streamline or DLSS-G cache unavailable (slDir='{slDir}', dlssg='{dlssgPath}')");
                return false;
            }

            var targetDir = Path.Combine(parentDir, StreamlineFolderName);
            Directory.CreateDirectory(targetDir);
            int copied = 0;
            foreach (var name in StreamlineDllNames)
            {
                var src = Path.Combine(slDir, name);
                if (!File.Exists(src)) continue;
                File.Copy(src, Path.Combine(targetDir, name), overwrite: true);
                copied++;
            }
            File.Copy(dlssgPath, Path.Combine(targetDir, "nvngx_dlssg.dll"), overwrite: true);
            copied++;
            if (!string.IsNullOrEmpty(dlssPath) && File.Exists(dlssPath))
            {
                File.Copy(dlssPath, Path.Combine(targetDir, "nvngx_dlss.dll"), overwrite: true);
                copied++;
            }
            File.WriteAllText(Path.Combine(targetDir, StreamlineManagedMarker), "Managed by RHI for MFG Unlock\r\n");
            CrashReporter.Log($"[MfgUnlockService.DeployStreamlineRuntimeAsync] Deployed {copied} Streamline/DLSS files to '{targetDir}'");
            return HasStreamlineRuntime(parentDir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HttpRequestException or TaskCanceledException)
        {
            CrashReporter.Log($"[MfgUnlockService.DeployStreamlineRuntimeAsync] Failed — {ex.Message}");
            return false;
        }
    }

    /// <summary>Removes <c>&lt;parentDir&gt;\MFGUnlock-Streamline\</c> if RHI deployed it.</summary>
    public static void RemoveStreamlineRuntime(string parentDir)
    {
        if (string.IsNullOrEmpty(parentDir)) return;
        var targetDir = Path.Combine(parentDir, StreamlineFolderName);
        if (!File.Exists(Path.Combine(targetDir, StreamlineManagedMarker))) return;
        DeleteDirectoryQuietly(targetDir);
        CrashReporter.Log($"[MfgUnlockService.RemoveStreamlineRuntime] Removed RHI-managed '{targetDir}'");
    }

    private static void DeleteQuietly(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static void DeleteDirectoryQuietly(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
