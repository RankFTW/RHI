// AuxInstallService.cs — Core scaffolding: constructor, constants, staging paths, INI/DB paths, and IAuxFileService implementations
using System.Diagnostics;
using RenoDXCommander.Models;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.Services;

/// <summary>
/// Installs and manages ReShade for each game.
/// Maintains its own DB (aux_installed.json) separate from RenoDX records.
/// Caches downloaded files in the same downloads folder as RenoDX.
/// </summary>
public partial class AuxInstallService : IAuxInstallService, IAuxFileService
{
    // ── Global settings cache (set from SettingsViewModel at startup) ──────────────
    /// <summary>Current peak nits setting. Used as fallback in MergeRsIni when no explicit value is passed.</summary>
    public static int GlobalPeakNits { get; set; }

    /// <summary>Whether peak nits auto-deploy is enabled. When false, ApplyPeakNits is a no-op.</summary>
    public static bool GlobalPeakNitsEnabled { get; set; } = true;

    /// <summary>Which preset numbers (1, 2, 3) should receive the global peak nits value. Empty = none.</summary>
    public static HashSet<int> GlobalPeakNitsPresets { get; set; } = new() { 1, 2, 3 };

    /// <summary>Current manifest reference for per-game INI overrides. Set during InitializeAsync.</summary>
    public static Models.RemoteManifest? GlobalManifest { get; set; }

    /// <summary>
    /// Unity DB entries published by MergeDbSources so UpdateOrchestrationService can apply
    /// per-game [renodx] upgrades without a direct reference to MainViewModel.
    /// Keyed by game name (OrdinalIgnoreCase). Empty when dev-locked or not yet fetched.
    /// </summary>
    public static Dictionary<string, Models.RenoDXDbUnityEntry> GlobalUnityEntries { get; set; }
        = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Delegate to resolve per-game custom ReShade DLL selection. Set during app initialization
    /// to read from GameNameService.CustomReShadeSelection. Returns the filename (not full path) or null.
    /// </summary>
    public static Func<string, string, string?>? CustomReShadeSelectionResolver { get; set; }

    /// <summary>
    /// Delegate (gameName, store) → true when the game has "Load ReShade as ASI" on. Set during
    /// app initialization. Every ReShade install/update then deploys as <see cref="RsAsiName"/>.
    /// </summary>
    public static Func<string, string, bool>? RsAsiModeResolver { get; set; }

    /// <summary>
    /// installPath → true when standalone Luma is (being) installed there (docs/luma-standalone-plan.md). Luma is
    /// dxgi.dll and loads ReShade from beside itself, so ReShade must be ReShade64.dll / ReShade32.dll: this wins over
    /// the ASI mode and any DLL name. Set by MainViewModel.
    /// </summary>
    public static Func<string, bool>? LumaHostsReShadeResolver { get; set; }

    /// <summary>
    /// (gameName, installPath, dllName) → the RHI component other than ReShade that holds that DLL
    /// name in the game, or null. Set by MainViewModel. OptiScaler / Display Commander are handled by
    /// <see cref="ResolveReShadeDestName"/> (ReShade64.dll) and DXVK by its own ReShade switch, so the
    /// resolver leaves them out.
    /// </summary>
    public static Func<string, string, string, string?>? OtherDllOwnerResolver { get; set; }

    /// <summary>
    /// Delegate (gameName, store) → true when the game's reshade.ini is locked ("Keep reshade.ini
    /// updated" off). Set during app initialization. ReShade uninstall then leaves reshade.ini alone.
    /// </summary>
    public static Func<string, string, bool>? RsIniLockedResolver { get; set; }

    /// <summary>
    /// True when an install or API switch must leave this game's reshade.ini as it is: "Keep reshade.ini updated" is
    /// off and there is one. The buttons that write the template on purpose don't ask this.
    /// </summary>
    public static bool IsRsIniMergeLocked(string gameName, string? store, string gameDir)
        => RsIniLockedResolver?.Invoke(gameName, store ?? "") == true && File.Exists(Path.Combine(gameDir, "reshade.ini"));

    /// <summary>ReShade's file name when loaded by an ASI loader.</summary>
    public static string RsAsiName(bool use32Bit) => use32Bit ? "ReShade32.asi" : "ReShade64.asi";

    // ── URLs & filenames ──────────────────────────────────────────────────────────

    // ReShade is bundled alongside the app exe
    // On first install the DLLs are copied into the staging folder and used from there.
    // If the staging copies are deleted, they are restored from the app bundle automatically.
    public const string RsNormalName  = "dxgi.dll";       // standard install name
    public const string RsStaged64    = "ReShade64.dll";  // filename inside staging folder
    public const string RsStaged32    = "ReShade32.dll";

    // Staging folder: %LocalAppData%\RenoDXCommander\reshade\
    public static readonly string RsStagingDir = RhiPaths.Combine("reshade");
    public static string RsStagedPath64 => Path.Combine(RsStagingDir, RsStaged64);
    public static string RsStagedPath32 => Path.Combine(RsStagingDir, RsStaged32);

    // Nightly (addon) ReShade staging folder: %LocalAppData%\RHI\reshade-nightly\
    public static readonly string RsNightlyStagingDir = RhiPaths.Combine("reshade-nightly");
    public static string RsNightlyStagedPath64 => Path.Combine(RsNightlyStagingDir, RsStaged64);
    public static string RsNightlyStagedPath32 => Path.Combine(RsNightlyStagingDir, RsStaged32);

    // Async (MohannedElfatih/reshade) ReShade staging folder: %LocalAppData%\RHI\reshade-async\
    public static readonly string RsAsyncStagingDir = RhiPaths.Combine("reshade-async");
    public static string RsAsyncStagedPath64 => Path.Combine(RsAsyncStagingDir, RsStaged64);
    public static string RsAsyncStagedPath32 => Path.Combine(RsAsyncStagingDir, RsStaged32);

    // Legacy ReShade staging base folder: %LocalAppData%\RHI\LegacyReshade\
    public static readonly string RsLegacyStagingBaseDir = RhiPaths.Combine("LegacyReshade");

    /// <summary>
    /// Returns the staged DLL path for a legacy ReShade version.
    /// </summary>
    public static string GetLegacyStagedPath(string version, bool use32Bit)
    {
        var dll = use32Bit ? RsStaged32 : RsStaged64;
        return Path.Combine(RsLegacyStagingBaseDir, version, dll);
    }

    /// <summary>
    /// Returns true if the channel value is a legacy version string (not null, not "Stable", not "Nightly", not "Async", not "Custom").
    /// </summary>
    public static bool IsLegacyVersion(string? channel)
    {
        if (string.IsNullOrEmpty(channel)) return false;
        return !string.Equals(channel, ChannelStable, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(channel, ChannelNightly, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(channel, ChannelAsync, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(channel, ChannelCustom, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// A legacy version without add-on support is the channel value "6.3.3 (No Addons)": the version plus this
    /// suffix. It is a legacy version in every other respect (pinned, never updated, staged in its own folder
    /// under LegacyReshade\), and the game's "No Addons" flag (UseNormalReShade) is on with it.
    /// </summary>
    public const string LegacyNoAddonSuffix = " (No Addons)";

    /// <summary>The channel value for <paramref name="version"/> without add-on support.</summary>
    public static string MakeLegacyNoAddonChannel(string version) => version + LegacyNoAddonSuffix;

    /// <summary>True for a legacy version without add-on support ("6.3.3 (No Addons)").</summary>
    public static bool IsLegacyNoAddonChannel(string? channel) =>
        !string.IsNullOrEmpty(channel) && channel.Length > LegacyNoAddonSuffix.Length
        && channel.EndsWith(LegacyNoAddonSuffix, StringComparison.OrdinalIgnoreCase);

    /// <summary>The plain version number of a legacy channel value ("6.3.3 (No Addons)" → "6.3.3").</summary>
    public static string LegacyVersionNumber(string channel) =>
        IsLegacyNoAddonChannel(channel) ? channel[..^LegacyNoAddonSuffix.Length] : channel;

    /// <summary>reshade.me's installer for a legacy channel value: "_Addon" builds, or the plain ones for No Addons.</summary>
    public static string LegacyDownloadUrl(string channel) =>
        $"https://reshade.me/downloads/ReShade_Setup_{LegacyVersionNumber(channel)}{(IsLegacyNoAddonChannel(channel) ? "" : "_Addon")}.exe";

    /// <summary>
    /// Returns true if the given legacy version is already cached (both DLLs present and valid).
    /// </summary>
    public static bool IsLegacyVersionCached(string version)
    {
        var path64 = GetLegacyStagedPath(version, false);
        var path32 = GetLegacyStagedPath(version, true);
        return File.Exists(path64) && new FileInfo(path64).Length > MinReShadeSize
            && File.Exists(path32) && new FileInfo(path32).Length > MinReShadeSize;
    }

    // Normal (non-addon) ReShade staging folder: %LocalAppData%\RHI\reshade-normal\
    public static readonly string RsNormalStagingDir = RhiPaths.Combine("reshade-normal");
    public static string RsNormalStagedPath64 => Path.Combine(RsNormalStagingDir, RsStaged64);
    public static string RsNormalStagedPath32 => Path.Combine(RsNormalStagingDir, RsStaged32);

    /// <summary>
    /// Ensures the staged ReShade DLLs exist. The DLLs are downloaded from reshade.me
    /// by ReShadeUpdateService — this method only verifies they are present.
    /// Returns true if staged DLLs are available, false if missing.
    /// </summary>
    /// <summary>Minimum valid size for a ReShade DLL (1 MB). Real DLLs are 4-5 MB+.</summary>
    public const long MinReShadeSize = 1_000_000;

    public static bool EnsureReShadeStaging()
    {
        Directory.CreateDirectory(RsStagingDir);
        // Verify both DLLs exist AND are large enough to be valid.
        // A corrupted/truncated file (e.g. 2-3 KB) must not pass this check.
        return File.Exists(RsStagedPath64) && new FileInfo(RsStagedPath64).Length > MinReShadeSize
            && File.Exists(RsStagedPath32) && new FileInfo(RsStagedPath32).Length > MinReShadeSize;
    }

    // Keys used in AuxInstalledRecord.AddonType
    public const string TypeReShade = "ReShade";
    public const string TypeReShadeNormal = "ReShadeNormal";

    // Channel constants
    public const string ChannelStable = "Stable";
    public const string ChannelNightly = "Nightly";
    public const string ChannelAsync = "Async";
    public const string ChannelCustom = "Custom";

    /// <summary>
    /// Returns the correct staged DLL path for the given channel and bitness.
    /// Handles "Stable", "Nightly", "Async", "Custom", and legacy version strings (e.g. "6.4.1").
    /// </summary>
    public static string GetStagedPathForChannel(string channel, bool use32Bit)
    {
        if (string.Equals(channel, ChannelNightly, StringComparison.OrdinalIgnoreCase))
            return use32Bit ? RsNightlyStagedPath32 : RsNightlyStagedPath64;
        if (string.Equals(channel, ChannelAsync, StringComparison.OrdinalIgnoreCase))
            return use32Bit ? RsAsyncStagedPath32 : RsAsyncStagedPath64;
        if (string.Equals(channel, ChannelStable, StringComparison.OrdinalIgnoreCase))
            return use32Bit ? RsStagedPath32 : RsStagedPath64;
        if (string.Equals(channel, ChannelCustom, StringComparison.OrdinalIgnoreCase))
            return GetCustomReShadePathStatic(use32Bit);
        // Legacy version string (e.g. "6.4.1")
        return GetLegacyStagedPath(channel, use32Bit);
    }

    /// <summary>
    /// Returns the path to the custom ReShade DLL for the given bitness.
    /// </summary>
    public static string GetCustomReShadePathStatic(bool use32Bit)
    {
        var dll = use32Bit ? RsStaged32 : RsStaged64;
        return Path.Combine(DlssStreamlineService.RsCustomDir, dll);
    }

    /// <summary>
    /// Returns the full path to a specific custom ReShade DLL filename in the Custom\ReShade folder.
    /// </summary>
    public static string GetCustomReShadePathForFile(string filename)
    {
        return Path.Combine(DlssStreamlineService.RsCustomDir, filename);
    }

    // ── Infrastructure ────────────────────────────────────────────────────────────
    private static readonly string DbPath = RhiPaths.Combine("aux_installed.json");

    // ── INI preset folder ─────────────────────────────────────────────────────────
    /// <summary>
    /// User-placed preset config files live here.
    /// Place reshade.ini here to enable the 📋 INI button on the ReShade row.
    /// </summary>
    public static readonly string InisDir = RhiPaths.Combine("inis");

    public static string RsIniPath => Path.Combine(InisDir, "reshade.ini");
    public static string RsVulkanIniPath => Path.Combine(InisDir, "reshade.vulkan.ini");
    public static string RsPresetIniPath => Path.Combine(InisDir, "ReShadePreset.ini");
    public static string RsRdr2IniPath => Path.Combine(InisDir, "reshade.rdr2.ini");
    public static string UlIniPath => Path.Combine(InisDir, "relimiter.ini");
    public static string DcIniPath => Path.Combine(InisDir, "DisplayCommander.ini");
    public static string DxvkConfPath => Path.Combine(InisDir, "dxvk.conf");

    /// <summary>
    /// Ensures the inis directory exists and seeds the default reshade.ini if missing.
    /// The bundled ReShade.ini is copied from the app directory on first run or whenever
    /// the file is absent — an existing user-modified reshade.ini is never overwritten.
    /// </summary>
    public static void EnsureInisDir()
    {
        Directory.CreateDirectory(InisDir);

        // Seed bundled reshade.ini if the user doesn't already have one
        if (!File.Exists(RsIniPath))
        {
            var bundled = AppPaths.InExeDir("ReShade.ini");
            if (File.Exists(bundled))
            {
                try
                {
                    File.Copy(bundled, RsIniPath, overwrite: false);
                    CrashReporter.Log("[AuxInstallService.EnsureInisDir] Seeded default reshade.ini from bundle");
                }
                catch (Exception ex)
                {
                    CrashReporter.Log($"[AuxInstallService.EnsureInisDir] Failed to seed reshade.ini — {ex.Message}");
                }
            }
        }

        // Seed bundled reshade.vulkan.ini if the user doesn't already have one
        if (!File.Exists(RsVulkanIniPath))
        {
            var bundledVulkan = AppPaths.InExeDir("reshade.vulkan.ini");
            if (File.Exists(bundledVulkan))
            {
                try
                {
                    File.Copy(bundledVulkan, RsVulkanIniPath, overwrite: false);
                    CrashReporter.Log("[AuxInstallService.EnsureInisDir] Seeded default reshade.vulkan.ini from bundle");
                }
                catch (Exception ex)
                {
                    CrashReporter.Log($"[AuxInstallService.EnsureInisDir] Failed to seed reshade.vulkan.ini — {ex.Message}");
                }
            }
        }

        // Seed bundled reshade.rdr2.ini if the user doesn't already have one
        if (!File.Exists(RsRdr2IniPath))
        {
            var bundledRdr2 = AppPaths.InExeDir("reshade.rdr2.ini");
            if (File.Exists(bundledRdr2))
            {
                try
                {
                    File.Copy(bundledRdr2, RsRdr2IniPath, overwrite: false);
                    CrashReporter.Log("[AuxInstallService.EnsureInisDir] Seeded default reshade.rdr2.ini from bundle");
                }
                catch (Exception ex)
                {
                    CrashReporter.Log($"[AuxInstallService.EnsureInisDir] Failed to seed reshade.rdr2.ini — {ex.Message}");
                }
            }
        }

        // Seed bundled relimiter.ini if the user doesn't already have one
        if (!File.Exists(UlIniPath))
        {
            var bundledUl = AppPaths.InExeDir("relimiter.ini");
            if (File.Exists(bundledUl))
            {
                try
                {
                    File.Copy(bundledUl, UlIniPath, overwrite: false);
                    CrashReporter.Log("[AuxInstallService.EnsureInisDir] Seeded default relimiter.ini from bundle");
                }
                catch (Exception ex)
                {
                    CrashReporter.Log($"[AuxInstallService.EnsureInisDir] Failed to seed relimiter.ini — {ex.Message}");
                }
            }
        }

        // Seed bundled DisplayCommander.ini if the user doesn't already have one
        if (!File.Exists(DcIniPath))
        {
            var bundledDc = AppPaths.InExeDir("DisplayCommander.ini");
            if (File.Exists(bundledDc))
            {
                try
                {
                    File.Copy(bundledDc, DcIniPath, overwrite: false);
                    CrashReporter.Log("[AuxInstallService.EnsureInisDir] Seeded default DisplayCommander.ini from bundle");
                }
                catch (Exception ex)
                {
                    CrashReporter.Log($"[AuxInstallService.EnsureInisDir] Failed to seed DisplayCommander.ini — {ex.Message}");
                }
            }
        }

        // Seed bundled dxvk.conf if the user doesn't already have one
        if (!File.Exists(DxvkConfPath))
        {
            var bundledDxvk = AppPaths.InExeDir("dxvk.conf");
            if (File.Exists(bundledDxvk))
            {
                try
                {
                    File.Copy(bundledDxvk, DxvkConfPath, overwrite: false);
                    CrashReporter.Log("[AuxInstallService.EnsureInisDir] Seeded default dxvk.conf from bundle");
                }
                catch (Exception ex)
                {
                    CrashReporter.Log($"[AuxInstallService.EnsureInisDir] Failed to seed dxvk.conf — {ex.Message}");
                }
            }
        }
    }

    // ── Directory name sanitization ──────────────────────────────────────────────

    /// <summary>
    /// Strips characters that are invalid in Windows directory names from the input.
    /// Invalid chars: &lt; &gt; : " / | ? *
    /// </summary>
    public static string SanitizeDirectoryName(string name)
    {
        char[] invalid = { '<', '>', ':', '"', '/', '|', '?', '*' };
        return string.Concat(name.Where(c => !invalid.Contains(c)));
    }

    // ── Version reading ───────────────────────────────────────────────────────────

    /// <summary>
    /// Reads the product version string from an installed file.
    /// For RenoDX addons (.addon64/.addon32), returns the full version with the
    /// leading "0." stripped (e.g. "0.12.461.2731" → "12.461.2731").
    /// For ReShade and other files, returns a short version (e.g. "6.7.3").
    /// Returns null if the file doesn't exist or has no version info.
    /// </summary>
    public static string? ReadInstalledVersion(string installPath, string fileName)
    {
        var filePath = Path.Combine(installPath, fileName);
        if (!File.Exists(filePath))
        {
            CrashReporter.Log($"[AuxInstallService.ReadInstalledVersion] File not found: '{filePath}'");
            return null;
        }
        try
        {
            var info = FileVersionInfo.GetVersionInfo(filePath);
            var ver  = info.ProductVersion?.Trim();
            if (string.IsNullOrEmpty(ver))
                ver = info.FileVersion?.Trim();
            if (string.IsNullOrEmpty(ver))
            {
                // No PE version resources — fall back to file last-modified date
                // formatted like RenoDX versions: "YY.MMDD.HHMM"
                var lastWrite = File.GetLastWriteTimeUtc(filePath);
                ver = $"{lastWrite:yy}.{lastWrite:MMdd}.{lastWrite:HHmm}";
                CrashReporter.Log($"[AuxInstallService.ReadInstalledVersion] No PE version in '{filePath}', using file date: {ver}");
                return ver;
            }

            var parts = ver.Split('.');
            var ext = Path.GetExtension(fileName);
            var isAddon = ext.Equals(".addon64", StringComparison.OrdinalIgnoreCase)
                       || ext.Equals(".addon32", StringComparison.OrdinalIgnoreCase);

            if (isAddon)
            {
                // RenoDX version format: "0.YYYY.MMDD.HHMM" — drop the leading "0.",
                // trim the year to 2 digits, keep month/day and hour/minute.
                // Example: "0.2026.0325.2215" → "26.0325.2215"
                if (parts.Length >= 2 && parts[0] == "0")
                {
                    var remaining = parts.Skip(1).ToArray();
                    // Trim 4-digit year to last 2 digits
                    if (remaining.Length > 0 && remaining[0].Length == 4)
                        remaining[0] = remaining[0].Substring(2);
                    ver = string.Join(".", remaining);
                }
            }
            else
            {
                // ReShade already ships as "6.7.3" (3 parts), so this is a no-op for it.
                // For other files with 4+ parts, trim to 3.
                if (parts.Length > 3)
                    ver = string.Join(".", parts[0], parts[1], parts[2]);

                // Nightly ReShade builds embed "UNOFFICIAL" in the PE version string.
                // Replace with "Nightly" for a cleaner display.
                if (ver.Contains("UNOFFICIAL", StringComparison.OrdinalIgnoreCase))
                    ver = ver.Replace("UNOFFICIAL", "Nightly", StringComparison.OrdinalIgnoreCase).Trim();
            }

            return ver;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[AuxInstallService.ReadInstalledVersion] Failed to read version from '{filePath}' — {ex.Message}");
            return null;
        }
    }

    private readonly HttpClient _http;
    private readonly IShaderPackService _shaderPackService;

    public AuxInstallService(HttpClient http, IShaderPackService shaderPackService)
    {
        _http = http;
        _shaderPackService = shaderPackService;
    }

    // ── IAuxFileService explicit implementations ──────────────────────────────
    bool IAuxFileService.EnsureReShadeStaging() => EnsureReShadeStaging();
    DxgiFileType IAuxFileService.IdentifyDxgiFile(string filePath) => IdentifyDxgiFile(filePath);
    bool IAuxFileService.BackupForeignDll(string dllPath) => BackupForeignDll(dllPath);
    void IAuxFileService.RestoreForeignDll(string dllPath) => RestoreForeignDll(dllPath);
    bool IAuxFileService.IsReShadeFileStrict(string filePath) => IsReShadeFileStrict(filePath);
    bool IAuxFileService.IsReShadeFile(string filePath) => IsReShadeFile(filePath);
    void IAuxFileService.EnsureInisDir() => EnsureInisDir();
    void IAuxFileService.MergeRsIni(string gameDir, string? screenshotSavePath, string? overlayHotkey, string? screenshotHotkey, string? gameName, int peakNits) => MergeRsIni(gameDir, screenshotSavePath, overlayHotkey, screenshotHotkey, gameName, peakNits);
    void IAuxFileService.MergeRsVulkanIni(string gameDir, string? gameName, string? screenshotSavePath, string? overlayHotkey, string? screenshotHotkey, int peakNits) => MergeRsVulkanIni(gameDir, gameName, screenshotSavePath, overlayHotkey, screenshotHotkey, peakNits);
    void IAuxFileService.CopyRsIni(string gameDir) => CopyRsIni(gameDir);
    void IAuxFileService.CopyRsPresetIniIfPresent(string gameDir) => CopyRsPresetIniIfPresent(gameDir);
    string? IAuxFileService.ReadInstalledVersion(string installPath, string fileName) => ReadInstalledVersion(installPath, fileName);
    bool IAuxFileService.CheckReShadeUpdateLocal(AuxInstalledRecord record) => CheckReShadeUpdateLocal(record);

    /// <summary>
    /// Downloads and extracts a legacy ReShade version to its staging folder.
    /// Uses the same extraction logic as ReShadeUpdateService.
    /// Returns true on success.
    /// </summary>
    public static async Task<bool> DownloadLegacyReShadeAsync(string version, HttpClient http, IProgress<(string msg, double pct)>? progress = null)
    {
        var destDir = Path.Combine(RsLegacyStagingBaseDir, version);
        var dest64 = Path.Combine(destDir, RsStaged64);
        var dest32 = Path.Combine(destDir, RsStaged32);

        // Already cached?
        if (IsLegacyVersionCached(version))
        {
            CrashReporter.Log($"[AuxInstallService.DownloadLegacyReShadeAsync] v{version} already cached");
            return true;
        }

        Directory.CreateDirectory(destDir);

        // "6.3.3 (No Addons)" downloads the installer without add-on support into its own folder
        var url = LegacyDownloadUrl(version);
        progress?.Report((L("Downloading ReShade {0}...", version), 10));
        CrashReporter.Log($"[AuxInstallService.DownloadLegacyReShadeAsync] Downloading {url}");

        var tempExe = Path.Combine(destDir, "ReShade_Setup.exe");
        try
        {
            using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();

            using (var netStream = await response.Content.ReadAsStreamAsync())
            using (var fileStream = File.Create(tempExe))
                await netStream.CopyToAsync(fileStream);

            progress?.Report((L("Extracting ReShade {0}...", version), 60));

            // Extract using bundled 7z.exe (same as ReShadeUpdateService)
            var sevenZipPath = AppPaths.Bundled7Zip;
            var psi = new ProcessStartInfo
            {
                FileName = sevenZipPath,
                Arguments = $"e \"{tempExe}\" -o\"{destDir}\" ReShade64.dll ReShade32.dll -y",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };

            using var proc = Process.Start(psi);
            if (proc == null)
            {
                CrashReporter.Log("[AuxInstallService.DownloadLegacyReShadeAsync] Failed to start 7z.exe");
                return false;
            }
            var (exited, _, _) = await ProcessOutput.WaitAsync(proc, TimeSpan.FromSeconds(120));
            if (!exited)
            {
                CrashReporter.Log("[AuxInstallService.DownloadLegacyReShadeAsync] 7z timed out");
                return false;
            }

            if (!File.Exists(dest64) || !File.Exists(dest32))
            {
                CrashReporter.Log($"[AuxInstallService.DownloadLegacyReShadeAsync] Extraction failed — DLLs not found after 7z");
                return false;
            }

            // Validate sizes
            if (new FileInfo(dest64).Length < MinReShadeSize || new FileInfo(dest32).Length < MinReShadeSize)
            {
                CrashReporter.Log($"[AuxInstallService.DownloadLegacyReShadeAsync] Extracted DLLs too small — invalid");
                return false;
            }

            progress?.Report((L("ReShade {0} ready!", version), 100));
            CrashReporter.Log($"[AuxInstallService.DownloadLegacyReShadeAsync] v{version} staged successfully");
            return true;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[AuxInstallService.DownloadLegacyReShadeAsync] Failed — {ex.Message}");
            return false;
        }
        finally
        {
            if (File.Exists(tempExe)) try { File.Delete(tempExe); } catch (Exception ex) { CrashReporter.Log($"[AuxInstallService.DownloadLegacyReShadeAsync] Failed to delete temp file '{tempExe}' — {ex.Message}"); }
        }
    }

    // ── Sentinel backup / restore ─────────────────────────────────────────────────

    /// <summary>
    /// Prepares a deploy target using the sentinel pattern before the caller overwrites it.
    /// Three cases:
    ///   1. File exists, no .original  → File.Move to .original (real backup of game's file)
    ///   2. File exists, .original exists → no-op (backup already captured; never replace a real .original with a sentinel)
    ///   3. File does NOT exist → write a 0-byte .original sentinel so uninstall knows RHI placed the file from scratch
    /// Throws <see cref="IOException"/> when the game's own file is still there and couldn't be moved to .original
    /// (briefly locked, e.g. by antivirus): overwriting it then would lose it for good, so the caller's copy must not run.
    /// A failed 0-byte sentinel is only logged (nothing of the game's is lost).
    /// </summary>
    public static void SentinelBackup(string destPath)
    {
        var backup = destPath + ".original";
        try
        {
            if (File.Exists(destPath))
            {
                // Real file present — back it up unless already done
                if (!File.Exists(backup))
                {
                    File.Move(destPath, backup);
                    CrashReporter.Log($"[SentinelBackup] Backed up original: {Path.GetFileName(destPath)}");
                }
                // else: backup already exists — leave it untouched
            }
            else
            {
                // File absent — write 0-byte sentinel so uninstall knows to clean up
                if (!File.Exists(backup))
                {
                    File.WriteAllBytes(backup, Array.Empty<byte>());
                    CrashReporter.Log($"[SentinelBackup] Wrote sentinel for: {Path.GetFileName(destPath)}");
                }
                // else: some backup already exists — never overwrite it
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[SentinelBackup] Failed for '{Path.GetFileName(destPath)}' — {ex.Message}");
            if (File.Exists(destPath) && !File.Exists(backup))
                throw new IOException($"Couldn't back up the game's {Path.GetFileName(destPath)} before replacing it, so it was left unchanged ({ex.Message})", ex);
        }
    }

    /// <summary>
    /// <see cref="SentinelBackup"/> for a target that may already hold RHI's own copy of the component
    /// (an update or reinstall). When <paramref name="existingIsRhiCopy"/> is true and there is no
    /// <c>.original</c> (installs from before RHI wrote sentinels, or a deleted sentinel), the file there is
    /// the mod itself, not the game's: a 0-byte sentinel is written instead of saving it as the "original",
    /// which uninstall would put back (leaving the mod in the game). Otherwise the same as SentinelBackup.
    /// </summary>
    public static void SentinelBackupReplacingOwn(string destPath, bool existingIsRhiCopy)
    {
        var backup = destPath + ".original";
        if (existingIsRhiCopy && File.Exists(destPath) && !File.Exists(backup))
        {
            try
            {
                File.WriteAllBytes(backup, Array.Empty<byte>());
                CrashReporter.Log($"[AuxInstallService.SentinelBackupReplacingOwn] '{Path.GetFileName(destPath)}' is RHI's own copy with no sentinel — wrote one instead of a backup");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                CrashReporter.Log($"[AuxInstallService.SentinelBackupReplacingOwn] Failed for '{Path.GetFileName(destPath)}' — {ex.Message}");
            }
            return;
        }
        SentinelBackup(destPath);
    }

    /// <summary>
    /// True when both files exist and have the same non-empty version-info ProductName
    /// (identifies a mod's DLL against its staged copy across versions).
    /// </summary>
    public static bool SameProductName(string path, string referencePath)
    {
        try
        {
            if (!File.Exists(path) || !File.Exists(referencePath)) return false;
            var a = FileVersionInfo.GetVersionInfo(path).ProductName?.Trim();
            var b = FileVersionInfo.GetVersionInfo(referencePath).ProductName?.Trim();
            return !string.IsNullOrEmpty(a) && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[AuxInstallService.SameProductName] Could not read '{path}' — {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Restores a file using the sentinel pattern after the deploy file has been deleted.
    /// Three cases:
    ///   No .original           → not ours; leave dest untouched
    ///   .original is 0-byte    → sentinel; delete both dest (if present) and sentinel
    ///   .original is non-zero  → real backup; delete dest (if present) and restore backup
    /// </summary>
    public static void SentinelRestore(string filePath)
    {
        var backup = filePath + ".original";
        if (!File.Exists(backup)) return; // not placed by RHI — leave untouched

        try
        {
            if (new FileInfo(backup).Length == 0)
            {
                // Sentinel — RHI placed this file; game had nothing → delete both
                try { if (File.Exists(filePath)) File.Delete(filePath); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Keep the sentinel: it is what marks the file as RHI's. Deleting it anyway (as before)
                    // left RHI's file behind looking like the game's own, so nothing would remove it later.
                    CrashReporter.Log($"[AuxInstallService.SentinelRestore] Failed to delete '{Path.GetFileName(filePath)}' (is the game running?) — sentinel kept — {ex.Message}");
                    return;
                }
                File.Delete(backup);
                CrashReporter.Log($"[SentinelRestore] Cleaned up sentinel-placed file: {Path.GetFileName(filePath)}");
            }
            else
            {
                // Real backup — restore game's original
                try { if (File.Exists(filePath)) File.Delete(filePath); } catch (Exception ex) { CrashReporter.Log($"[AuxInstallService.SentinelRestore] Failed to delete '{Path.GetFileName(filePath)}' before restore — {ex.Message}"); }
                File.Move(backup, filePath);
                CrashReporter.Log($"[SentinelRestore] Restored original: {Path.GetFileName(filePath)}");
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[SentinelRestore] Failed for '{Path.GetFileName(filePath)}' — {ex.Message}");
        }
    }

    /// <summary>
    /// Copies a file to a destination that may require admin privileges (e.g. C:\ProgramData\ReShade).
    /// Attempts a direct copy first, falls back to an elevated cmd.exe copy via UAC prompt.
    /// </summary>
    public static void CopyFileWithElevation(string source, string destination)
    {
        try
        {
            File.Copy(source, destination, overwrite: true);
        }
        catch (UnauthorizedAccessException)
        {
            CrashReporter.Log($"[AuxInstallService.CopyFileWithElevation] Direct copy denied, attempting elevated copy: {source} → {destination}");
            var psi = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c copy /y \"{source}\" \"{destination}\"",
                Verb = "runas",
                UseShellExecute = true,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
            };
            // Held open so another program can't swap the file while the UAC prompt is up
            using var hold = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var proc = Process.Start(psi);
            if (proc != null && !proc.WaitForExit(10_000))
                throw new IOException("The elevated copy didn't finish in time");
            if (proc != null && proc.ExitCode != 0)
                throw new IOException($"Elevated copy exited with code {proc.ExitCode}");
        }
    }
}
