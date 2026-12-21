// UnityBridgeService.cs -- Unity Upscaler Bridge (cdozdil/UnityUpscalerBridge, GPL-3.0): an OptiScaler plugin that hands a
// Unity game's TAA (or the TAA it forces on) to OptiScaler, so games without DLSS / FSR / XeSS can use them. 64-bit Unity 2019+.
//   - Files: UnityUpscalerBridge.asi + .ini in the plugins folder OptiScaler reads (OptiScalerService.GetPluginsDir); the
//     plugin writes UnityUpscalerBridge.log beside them. The file names are its own, so the file itself is the install
//     record: nothing is saved per game, and a copy the user put in by hand is picked up too.
//   - The .ini is the user's: written once, never replaced by an update.
//   - Changing the OptiScaler version uninstalls OptiScaler with its plugins folder. TakeOut sets the bridge aside first
//     and PutBack returns it with the next OptiScaler install; the user removing OptiScaler drops it (ForgetKept).
// Staging: %LocalAppData%\RHI\unity-upscaler-bridge\ with version.txt.

using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.DependencyInjection;

namespace RenoDXCommander.Services;

public class UnityBridgeService
{
    public  const string RepoUrl       = "https://github.com/cdozdil/UnityUpscalerBridge";
    public  const string CompatUrl     = RepoUrl + "/blob/master/COMPATIBILITY.md";
    private const string ReleasesApi   = "https://api.github.com/repos/cdozdil/UnityUpscalerBridge/releases/latest";

    public const string DisplayName = "Unity Upscaler Bridge";
    public const string AsiName     = "UnityUpscalerBridge.asi";
    public const string IniName     = "UnityUpscalerBridge.ini";
    public const string LogName     = "UnityUpscalerBridge.log";
    public const string IniSection  = "Plugin.UnityUpscalerBridge";
    private const string LicenseName = "LICENSE";

    private readonly HttpClient           _http;
    private readonly IGitHubReleaseClient _releases;
    private readonly ICrashReporter       _crashReporter;
    private readonly SemaphoreSlim        _stageLock = new(1, 1);

    private string? _latestVersion;
    private string? _assetUrl;
    private string? _assetSha256;

    public UnityBridgeService(HttpClient http, ICrashReporter crashReporter, IGitHubReleaseClient releases)
    {
        _http          = http;
        _releases      = releases;
        _crashReporter = crashReporter;
    }

    // ── Staging ───────────────────────────────────────────────────────────────

    /// <summary>Staging folder (tests use their own).</summary>
    internal string StagingDir { get; init; } = RhiPaths.Combine("unity-upscaler-bridge");

    private string VersionFile => Path.Combine(StagingDir, "version.txt");
    public string StagedAsiPath => Path.Combine(StagingDir, AsiName);
    private string StagedIniPath => Path.Combine(StagingDir, IniName);
    public bool IsStagingReady => File.Exists(StagedAsiPath) && File.Exists(StagedIniPath);

    /// <summary>Version of the staged plugin (e.g. "0.5.1"), or null if not staged.</summary>
    public string? StagedVersion
    {
        get
        {
            try { return IsStagingReady && File.Exists(VersionFile) ? File.ReadAllText(VersionFile).Trim() : null; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
        }
    }

    public bool HasUpdate =>
        _latestVersion != null && IsStagingReady
        && !string.Equals(StagedVersion, _latestVersion, StringComparison.OrdinalIgnoreCase)
        && !PulledReleases.Holds(DisplayName, StagedVersion, _latestVersion);

    /// <summary>"v0.5.1" → "0.5.1".</summary>
    internal static string VersionFromTag(string tag) => tag.Trim().TrimStart('v', 'V');

    /// <summary>The release's plugin zip ("UnityUpscalerBridge-0.5.1-1f815d0.zip"), or null.</summary>
    internal static GitHubAsset? PickAsset(GitHubRelease release) => release.FindAsset(a =>
        a.Name.StartsWith("UnityUpscalerBridge", StringComparison.OrdinalIgnoreCase)
        && a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));

    /// <summary>Reads the latest release (ETag-cached).</summary>
    public async Task<bool> CheckForUpdateAsync()
    {
        var release = await _releases.GetReleaseAsync(ReleasesApi).ConfigureAwait(false);
        var asset = release == null ? null : PickAsset(release);
        if (release == null || asset == null || string.IsNullOrEmpty(asset.Url))
        {
            _crashReporter.Log($"[UnityBridgeService.CheckForUpdate] {(release == null ? "Release request failed" : "The release has no plugin zip")}");
            return false;
        }
        _latestVersion = VersionFromTag(release.Tag);
        _assetUrl      = asset.Url;
        _assetSha256   = asset.Sha256;
        _crashReporter.Log($"[UnityBridgeService.CheckForUpdate] Latest {_latestVersion}; staged {StagedVersion ?? "(none)"}");
        return true;
    }

    /// <summary>
    /// Downloads and stages the plugin when it's missing or older than the latest release. A no-op when staged and current.
    /// The staged files are only replaced by a complete, valid download. True when staged afterwards.
    /// </summary>
    public async Task<bool> EnsureStagingAsync()
    {
        await _stageLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (IsStagingReady && !HasUpdate) return true;
            if (_latestVersion == null) await CheckForUpdateAsync().ConfigureAwait(false);
            if (_assetUrl is not { } url || _latestVersion is not { } version)
            {
                _crashReporter.Log("[UnityBridgeService.EnsureStaging] No release to download");
                return IsStagingReady;
            }
            var previous = StagedVersion;
            var bytes = await _http.GetByteArrayAsync(url).ConfigureAwait(false);
            if (_assetSha256 is { } sha && !Convert.ToHexString(SHA256.HashData(bytes)).Equals(sha, StringComparison.OrdinalIgnoreCase))
            {
                _crashReporter.Log("[UnityBridgeService.EnsureStaging] The download doesn't match GitHub's checksum, keeping the current version");
                return IsStagingReady;
            }
            if (!StageFromZip(bytes, version)) return IsStagingReady;
            try
            {
                App.Services.GetRequiredService<IUpdateLogService>().Record(new Models.UpdateLogEntry
                {
                    Timestamp     = DateTime.UtcNow,
                    Category      = DisplayName,
                    ComponentName = DisplayName,
                    OldVersion    = previous,
                    NewVersion    = version,
                    SizeBytes     = bytes.Length,
                });
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException)
            {
                _crashReporter.Log($"[UnityBridgeService.EnsureStaging] Update log failed — {ex.Message}");
            }
            return true;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException)
        {
            _crashReporter.Log($"[UnityBridgeService.EnsureStaging] Failed — {ex.Message}");
            return IsStagingReady;
        }
        finally { _stageLock.Release(); }
    }

    /// <summary>Takes the plugin, its ini and licence out of the release zip. False (staging unchanged) when the zip isn't right.</summary>
    internal bool StageFromZip(byte[] zip, string version)
    {
        byte[]? asi, ini, license;
        try
        {
            using var archive = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read);
            byte[]? Read(string name)
            {
                var entry = archive.Entries.FirstOrDefault(e => e.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                if (entry == null) return null;
                using var from = entry.Open();
                using var to = new MemoryStream();
                from.CopyTo(to);
                return to.ToArray();
            }
            (asi, ini, license) = (Read(AsiName), Read(IniName), Read(LicenseName));
        }
        catch (InvalidDataException ex)
        {
            _crashReporter.Log($"[UnityBridgeService.StageFromZip] Not a valid zip — {ex.Message}");
            return false;
        }
        if (asi is not { Length: > 64 } || asi[0] != 'M' || asi[1] != 'Z' || ini is not { Length: > 0 })
        {
            _crashReporter.Log("[UnityBridgeService.StageFromZip] The zip has no usable plugin and ini, keeping the current ones");
            return false;
        }

        Directory.CreateDirectory(StagingDir);
        // version.txt goes first and comes back last: a copy cut off in between is downloaded again
        File.Delete(VersionFile);
        void Put(string name, byte[] data)
        {
            var dest = Path.Combine(StagingDir, name);
            File.WriteAllBytes(dest + ".tmp", data);
            File.Move(dest + ".tmp", dest, overwrite: true);
        }
        Put(AsiName, asi);
        Put(IniName, ini);
        if (license != null) Put(LicenseName, license);
        File.WriteAllText(VersionFile, version);
        _crashReporter.Log($"[UnityBridgeService.StageFromZip] Staged {version}");
        return true;
    }

    // ── Per game ─────────────────────────────────────────────────────────────

    public static string AsiPathOf(string gameDir) => Path.Combine(OptiScalerService.GetPluginsDir(gameDir), AsiName);
    public static string IniPathOf(string gameDir) => Path.Combine(OptiScalerService.GetPluginsDir(gameDir), IniName);
    public static string LogPathOf(string gameDir) => Path.Combine(OptiScalerService.GetPluginsDir(gameDir), LogName);

    public static bool IsInstalledIn(string? gameDir) => !string.IsNullOrEmpty(gameDir) && File.Exists(AsiPathOf(gameDir));

    /// <summary>The version in the game's plugin file, or null.</summary>
    public static string? InstalledVersion(string gameDir) => FileVersion(AsiPathOf(gameDir));

    private static string? FileVersion(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var v = System.Diagnostics.FileVersionInfo.GetVersionInfo(path).FileVersion?.Trim();
            return string.IsNullOrEmpty(v) ? null : v;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Copies the staged plugin into the game. An ini that's already there keeps the user's settings.</summary>
    public bool Install(string gameDir)
    {
        if (!IsStagingReady) { _crashReporter.Log("[UnityBridgeService.Install] Not staged"); return false; }
        try
        {
            var asi = AsiPathOf(gameDir);
            Directory.CreateDirectory(Path.GetDirectoryName(asi)!);
            File.Copy(StagedAsiPath, asi, overwrite: true);
            if (!File.Exists(IniPathOf(gameDir))) File.Copy(StagedIniPath, IniPathOf(gameDir));
            _crashReporter.Log($"[UnityBridgeService.Install] {StagedVersion} → '{asi}'");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _crashReporter.Log($"[UnityBridgeService.Install] '{gameDir}' — {ex.Message}");
            return false;
        }
    }

    /// <summary>Removes the plugin, its ini and its log. False when a file is in use.</summary>
    public static bool Uninstall(string gameDir)
    {
        try
        {
            // The plugin first: when it's in use nothing else has gone yet
            File.Delete(AsiPathOf(gameDir));
            File.Delete(IniPathOf(gameDir));
            File.Delete(LogPathOf(gameDir));
            DxvkService.RemoveEmptyRootPlugins(gameDir, AsiPathOf(gameDir));
            CrashReporter.Log($"[UnityBridgeService.Uninstall] Removed from '{gameDir}'");
            return true;
        }
        catch (DirectoryNotFoundException) { return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[UnityBridgeService.Uninstall] '{gameDir}' — {ex.Message}");
            return false;
        }
    }

    /// <summary>True when the game's plugin differs from the staged one and isn't newer (a test build put in by hand stays).</summary>
    public bool NeedsUpdate(string gameDir)
    {
        if (!IsStagingReady || !IsInstalledIn(gameDir)) return false;
        if (IsNewer(InstalledVersion(gameDir), StagedVersion)) return false;
        return !VulkanLayerService.FilesIdentical(StagedAsiPath, AsiPathOf(gameDir));
    }

    internal static bool IsNewer(string? installed, string? staged) =>
        Version.TryParse(installed, out var a) && Version.TryParse(staged, out var b) && a > b;

    // ── OptiScaler version changes ───────────────────────────────────────────

    /// <summary>Where plugins wait between an OptiScaler uninstall and the next install (tests use their own folder).</summary>
    internal static string KeptRoot { get; set; } = RhiPaths.Combine("unity-upscaler-bridge", "kept");

    private static string KeptDir(string gameDir) => Path.Combine(KeptRoot,
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(gameDir.Replace('/', '\\').TrimEnd('\\').ToLowerInvariant())))[..16]);

    /// <summary>Before OptiScaler's files are removed: sets the plugin and its settings aside and takes them out of the game.</summary>
    public static void TakeOut(string gameDir)
    {
        if (!IsInstalledIn(gameDir)) return;
        var kept = KeptDir(gameDir);
        Directory.CreateDirectory(kept);
        File.Copy(AsiPathOf(gameDir), Path.Combine(kept, AsiName), overwrite: true);
        if (File.Exists(IniPathOf(gameDir))) File.Copy(IniPathOf(gameDir), Path.Combine(kept, IniName), overwrite: true);
        CrashReporter.Log($"[UnityBridgeService.TakeOut] Set aside for '{gameDir}'");
        Uninstall(gameDir);
    }

    /// <summary>After an OptiScaler install: puts back what <see cref="TakeOut"/> set aside.</summary>
    public static void PutBack(string gameDir)
    {
        var kept = KeptDir(gameDir);
        var asi = Path.Combine(kept, AsiName);
        if (!File.Exists(asi)) return;
        Directory.CreateDirectory(OptiScalerService.GetPluginsDir(gameDir));
        if (!IsInstalledIn(gameDir)) File.Copy(asi, AsiPathOf(gameDir));
        var ini = Path.Combine(kept, IniName);
        if (File.Exists(ini) && !File.Exists(IniPathOf(gameDir))) File.Copy(ini, IniPathOf(gameDir));
        CrashReporter.Log($"[UnityBridgeService.PutBack] Back in '{gameDir}'");
        ForgetKept(gameDir);
    }

    /// <summary>The user removed OptiScaler itself: nothing comes back with a later install.</summary>
    public static void ForgetKept(string? gameDir)
    {
        if (string.IsNullOrEmpty(gameDir)) return;
        try
        {
            var kept = KeptDir(gameDir);
            if (Directory.Exists(kept)) Directory.Delete(kept, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[UnityBridgeService.ForgetKept] '{gameDir}' — {ex.Message}");
        }
    }
}
