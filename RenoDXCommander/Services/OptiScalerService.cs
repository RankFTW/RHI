using System.Text;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander.Services;

/// <summary>
/// Manages OptiScaler lifecycle: download, staging, install, uninstall,
/// update detection, INI management, and ReShade coexistence.
/// </summary>
public partial class OptiScalerService : IOptiScalerService
{
    // ── Constants ─────────────────────────────────────────────────────────────
    public const string DefaultDllName = "dxgi.dll";
    public const string IniFileName = "OptiScaler.ini";
    public const string ReShadeCoexistName = "ReShade64.dll";
    public const string AddonType = "OptiScaler";
    /// <summary>Name used by "Load OptiScaler as ASI" (an ASI loader loads it; OptiScaler's own setup offers it too).</summary>
    public const string AsiName = "OptiScaler.asi";

    // ── Hooks for components that live in OptiScaler\plugins (set by MainViewModel) ──

    /// <summary>
    /// Called during an OptiScaler 10 install (nightly, F5, DLSS NR), just before OptiScaler's files
    /// are copied, so a component installed as a proxy DLL can move into OptiScaler\plugins first
    /// (and OptiScaler's own DLL can never overwrite it).
    /// </summary>
    public static Action<GameCardViewModel>? BeforeV10DeployHook { get; set; }

    /// <summary>Called when an install that ran <see cref="BeforeV10DeployHook"/> fails, to move things back out.</summary>
    public static Action<GameCardViewModel>? V10InstallFailedHook { get; set; }

    /// <summary>Called during uninstall just before the OptiScaler\ folder (and its plugins) is deleted.</summary>
    public static Action<GameCardViewModel>? BeforeOptiScalerFolderRemovedHook { get; set; }

    /// <summary>
    /// Default OptiScaler DLL name for a game with no override: winmm.dll for Vulkan games
    /// (dxgi.dll doesn't load there), dxgi.dll otherwise.
    /// </summary>
    public static string GetDefaultDllName(Models.GraphicsApiType api)
        => api == Models.GraphicsApiType.Vulkan ? "winmm.dll" : DefaultDllName;

    public static readonly string[] SupportedDllNames =
    [
        "dxgi.dll", "winmm.dll", "d3d11.dll", "d3d12.dll", "dbghelp.dll",
        "version.dll", "wininet.dll", "winhttp.dll"
    ];

    public static readonly string[] CompanionFiles =
    [
        "fakenvapi.dll",
        "dlssg_to_fsr3.dll",
        // FFX SDK DLLs (exact names resolved from staging folder at runtime)
    ];

    private static readonly string StagingDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "RHI", "optiscaler");

    private static readonly string VersionFilePath = Path.Combine(StagingDir, "version.txt");

    public static readonly string OsIniPath = Path.Combine(
        AuxInstallService.InisDir, IniFileName);

    /// <summary>
    /// Returns all 6 possible user-editable INI paths in the inis folder.
    /// Used for operations that apply to all variants/GPU configs (e.g. hotkey).
    /// </summary>
    public static IEnumerable<string> AllUserIniPaths()
    {
        var dir = AuxInstallService.InisDir;
        yield return Path.Combine(dir, "OptiScaler.nvidia.ini");
        yield return Path.Combine(dir, "OptiScaler.amd-dlss.ini");
        yield return Path.Combine(dir, "OptiScaler.amd-nodlss.ini");
        yield return Path.Combine(dir, "OptiScaler_nightly.nvidia.ini");
        yield return Path.Combine(dir, "OptiScaler_nightly.amd-dlss.ini");
        yield return Path.Combine(dir, "OptiScaler_nightly.amd-nodlss.ini");
        yield return Path.Combine(dir, "OptiScaler_dlssnr.nvidia.ini");
        yield return Path.Combine(dir, "OptiScaler_dlssnr.amd-dlss.ini");
        yield return Path.Combine(dir, "OptiScaler_dlssnr.amd-nodlss.ini");
        yield return Path.Combine(dir, "OptiScaler_f5.nvidia.ini");
        yield return Path.Combine(dir, "OptiScaler_f5.amd-dlss.ini");
        yield return Path.Combine(dir, "OptiScaler_f5.amd-nodlss.ini");
    }

    /// <summary>
    /// Returns the user-editable INI path in the inis folder for the given GPU type, DLSS setting, and variant.
    /// </summary>
    /// <summary>
    /// INI template suffix for a version. Custom builds use the Nightly templates when they have the
    /// OptiScaler 10 layout, else Stable's.
    /// </summary>
    internal static string IniSuffix(string? variant) => variant switch
    {
        "Nightly" => "_nightly",
        "DlssNr"  => "_dlssnr",
        "F5"      => "_f5",
        _ when OsVariants.IsCustom(variant) || OsVariants.IsFork(variant) => OsVariants.IsOs10(variant) ? "_nightly" : "",
        _         => ""
    };

    public static string GetUserIniPath(string gpuType, bool dlssInputs, string variant = "Stable")
    {
        var suffix = IniSuffix(variant);
        var fileName = gpuType.Equals("NVIDIA", StringComparison.OrdinalIgnoreCase)
            ? $"OptiScaler{suffix}.nvidia.ini"
            : dlssInputs
                ? $"OptiScaler{suffix}.amd-dlss.ini"
                : $"OptiScaler{suffix}.amd-nodlss.ini";
        return Path.Combine(AuxInstallService.InisDir, fileName);
    }

    private static readonly string GitHubReleasesApi =
        "https://api.github.com/repos/optiscaler/OptiScaler/releases/latest";

    private static readonly string NightlyStagingRoot = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "RHI", "optiscaler-nightly");
    // Legacy flat staging dir (pre-versioned) — used only for migration detection
    private static readonly string NightlyStagingDir = NightlyStagingRoot;
    private static readonly string NightlyVersionFilePath = Path.Combine(NightlyStagingRoot, "version.txt");
    private static readonly string NightlyAvailableBuildsPath = Path.Combine(NightlyStagingRoot, "available_builds.json");
    private const string NightlyReleasesApi =
        "https://api.github.com/repos/optiscaler/OptiScaler-nightly/releases?per_page=30";

    /// <summary>Returns the versioned staging folder for a specific nightly build date (e.g. "20261008").</summary>
    private static string GetNightlyBuildDir(string buildDate) =>
        Path.Combine(NightlyStagingRoot, buildDate);

    // ── OptiPatcher constants ─────────────────────────────────────────────────
    private static readonly string OptiPatcherReleasesApi =
        "https://api.github.com/repos/optiscaler/OptiPatcher/releases/tags/rolling";
    private static readonly string OptiPatcherStagingDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "RHI", "optipatcher");
    private static readonly string OptiPatcherVersionPath = Path.Combine(OptiPatcherStagingDir, "version.txt");
    private static readonly string OptiPatcherFileName = "OptiPatcher.asi";

    // ── DLSS DLL staging constants ────────────────────────────────────────────
    /// <summary>
    /// DLSS Swapper manifest hosted on GitHub — contains structured records with
    /// direct download URLs for every known DLSS DLL version.
    /// </summary>
    private const string DlssManifestUrl =
        "https://raw.githubusercontent.com/beeradmoore/dlss-swapper-manifest-builder/main/manifest.json";
    private static readonly string DlssStagingDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "RHI", "dlss");
    private static readonly string DlssVersionPath = Path.Combine(DlssStagingDir, "version.txt");
    private const string DlssDllFileName = "nvngx_dlss.dll";
    private const string DlssdDllFileName = "nvngx_dlssd.dll";
    private const string DlssgDllFileName = "nvngx_dlssg.dll";

    /// <summary>
    /// Maps friendly key names (used in the Settings UI) to Windows Virtual Key Code
    /// hex strings (used by OptiScaler's ShortcutKey= INI setting).
    /// See: https://learn.microsoft.com/en-us/windows/win32/inputdev/virtual-key-codes
    /// </summary>
    public static readonly Dictionary<string, string> HotkeyNameToVkCode = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Insert"]    = "0x2D",
        ["Delete"]    = "0x2E",
        ["Home"]      = "0x24",
        ["End"]       = "0x23",
        ["Page Up"]   = "0x21",
        ["Page Down"] = "0x22",
        ["F1"]        = "0x70",
        ["F2"]        = "0x71",
        ["F3"]        = "0x72",
        ["F4"]        = "0x73",
        ["F5"]        = "0x74",
        ["F6"]        = "0x75",
        ["F7"]        = "0x76",
        ["F8"]        = "0x77",
        ["F9"]        = "0x78",
        ["F10"]       = "0x79",
        ["F11"]       = "0x7A",
        ["F12"]       = "0x7B",
    };

    /// <summary>
    /// Converts a friendly key name to the VK code hex string for OptiScaler's INI.
    /// Returns the input unchanged if no mapping exists (allows raw hex codes to pass through).
    /// </summary>
    public static string ResolveHotkeyToVkCode(string friendlyName)
    {
        return HotkeyNameToVkCode.TryGetValue(friendlyName, out var vkCode) ? vkCode : friendlyName;
    }

    // ── Binary signature markers ──────────────────────────────────────────────
    // Unique strings embedded in OptiScaler.dll that distinguish it from ReShade
    // and other proxy DLLs. Checked via binary scan of the full DLL (capped at 32 MB).
    //
    // IMPORTANT: OptiScaler's string data lives near the END of its ~24 MB binary
    // (PE .rdata section offset ~24 MB). The old 8 MB scan cap missed all unique
    // strings and only matched the generic "OptiScaler" reference, which is also
    // present in unrelated tools like RTX Encore. The cap is raised to 32 MB so
    // the scan always reaches the string section.
    //
    // Signatures confirmed unique to OptiScaler's own binary (not present in RTX Encore,
    // ReShade, or other proxy DLLs):
    //   "optiscaler/OptiScaler" — GitHub URL embedded in the binary (wiki links etc.)
    //   "OptiScaler_DontLoad"   — OptiScaler-specific registry escape-hatch key
    //   "optiscaler.dll"        — OptiScaler's internal self-reference
    private static readonly byte[][] OptiScalerSignatures =
    [
        Encoding.ASCII.GetBytes("optiscaler/OptiScaler"),
        Encoding.ASCII.GetBytes("OptiScaler_DontLoad"),
        Encoding.ASCII.GetBytes("optiscaler.dll"),
    ];

    // ── Dependencies (injected via DI) ────────────────────────────────────────
    private readonly HttpClient _http;
    private readonly IAuxInstallService _auxInstaller;
    private readonly IDllOverrideService _dllOverrideService;
    private readonly GitHubETagCache _etagCache;
    private readonly Lazy<IDxvkService> _dxvkServiceLazy;
    private readonly Lazy<IDlssStreamlineService> _dlssStreamlineServiceLazy;

    // ── Backing fields ────────────────────────────────────────────────────────
    private bool _hasUpdate;
    private bool _hasUpdateNightly;
    private bool _firstTimeWarningAcknowledged;

    public OptiScalerService(
        HttpClient http,
        IAuxInstallService auxInstaller,
        IDllOverrideService dllOverrideService,
        GitHubETagCache etagCache,
        Lazy<IDxvkService> dxvkServiceLazy,
        Lazy<IDlssStreamlineService> dlssStreamlineServiceLazy)
    {
        _http = http;
        _auxInstaller = auxInstaller;
        _dllOverrideService = dllOverrideService;
        _etagCache = etagCache;
        _dxvkServiceLazy = dxvkServiceLazy;
        _dlssStreamlineServiceLazy = dlssStreamlineServiceLazy;
        // Pre-populate the available builds list from the on-disk cache so the cog
        // dialog shows real entries immediately, before FetchAvailableNightlyBuildsAsync runs.
        TryLoadAvailableBuildsCache();
    }

    // ── Properties ────────────────────────────────────────────────────────────

    /// <inheritdoc />
    public bool IsStagingReady =>
        Directory.Exists(StagingDir)
        && File.Exists(VersionFilePath)
        && File.Exists(Path.Combine(StagingDir, "OptiScaler.dll"));

    /// <inheritdoc />
    public bool HasUpdate
    {
        get => _hasUpdate;
        private set => _hasUpdate = value;
    }

    /// <inheritdoc />
    public string? StagedVersion
    {
        get
        {
            try
            {
                return File.Exists(VersionFilePath)
                    ? File.ReadAllText(VersionFilePath).Trim()
                    : null;
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[OptiScalerService.StagedVersion] Failed to read version file — {ex.Message}");
                return null;
            }
        }
    }

    /// <inheritdoc />
    public bool FirstTimeWarningAcknowledged
    {
        get => _firstTimeWarningAcknowledged;
        set => _firstTimeWarningAcknowledged = value;
    }

    /// <inheritdoc />
    public bool IsStagingReadyNightly
    {
        get
        {
            // Check if ANY versioned subfolder has a valid staging (latest build available)
            var latestBuild = GetLatestStagedNightlyBuild();
            if (latestBuild == null) return false;
            var dir = GetNightlyBuildDir(latestBuild);
            return Directory.Exists(dir) && File.Exists(Path.Combine(dir, "OptiScaler.dll"));
        }
    }

    /// <inheritdoc />
    public bool HasUpdateNightly
    {
        get => _hasUpdateNightly;
        private set => _hasUpdateNightly = value;
    }

    /// <inheritdoc />
    public string? StagedVersionNightly
    {
        get
        {
            try
            {
                var latestBuild = GetLatestStagedNightlyBuild();
                return latestBuild;
            }
            catch { return null; }
        }
    }

    /// <summary>Returns the most recently staged nightly build date string, or null if no versioned builds exist.</summary>
    public string? GetLatestStagedNightlyBuild()
    {
        if (!Directory.Exists(NightlyStagingRoot)) return null;
        // Look for dated subdirs (8-digit date strings like "20261008")
        var builds = Directory.GetDirectories(NightlyStagingRoot)
            .Select(Path.GetFileName)
            .Where(d => d != null && d.Length == 8 && d.All(char.IsDigit))
            .OrderByDescending(d => d)
            .ToList();
        return builds.FirstOrDefault();
    }

    /// <summary>Returns whether a specific nightly build date is already staged and valid.</summary>
    public bool IsNightlyBuildStaged(string buildDate)
    {
        var dir = GetNightlyBuildDir(buildDate);
        return Directory.Exists(dir) && File.Exists(Path.Combine(dir, "OptiScaler.dll"));
    }

    // ── DLSS NR variant ───────────────────────────────────────────────────────

    private static readonly string DlssNrStagingDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "RHI", "optiscaler-dlssnr");
    private static readonly string DlssNrVersionFilePath = Path.Combine(DlssNrStagingDir, "version.txt");

    /// <summary>GitHub releases list URL for the DLSS NR OptiScaler fork.</summary>
    private const string DlssNrReleasesApi =
        "https://api.github.com/repos/wilsjo2/OptiScaler-DLSSNR-PreSR-Multipass/releases";

    /// <summary>The NR forwarder DLL that must be deployed alongside OptiScaler.dll for the DlssNr variant.</summary>
    public const string DlssNrForwarderName = "nvngx.dll_dlssnr.dll";

    /// <inheritdoc />
    public bool IsStagingReadyDlssNr =>
        Directory.Exists(DlssNrStagingDir)
        && File.Exists(DlssNrVersionFilePath)
        && File.Exists(Path.Combine(DlssNrStagingDir, "OptiScaler.dll"));

    private bool _hasUpdateDlssNr;

    /// <inheritdoc />
    public bool HasUpdateDlssNr
    {
        get => _hasUpdateDlssNr;
        private set => _hasUpdateDlssNr = value;
    }

    /// <inheritdoc />
    public string? StagedVersionDlssNr
    {
        get
        {
            try { return File.Exists(DlssNrVersionFilePath) ? File.ReadAllText(DlssNrVersionFilePath).Trim() : null; }
            catch { return null; }
        }
    }

    // ── F5 DLSSNR variant ─────────────────────────────────────────────────────

    private static readonly string F5StagingDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "RHI", "optiscaler-f5");
    private static readonly string F5VersionFilePath = Path.Combine(F5StagingDir, "version.txt");

    /// <summary>GitHub releases API URL for the F5 DLSSNR OptiScaler fork.</summary>
    private const string F5ReleasesApi =
        "https://api.github.com/repos/janblade/OptiScaler-F5-DLSSNR-Multipass/releases/latest";

    /// <inheritdoc />
    public bool IsStagingReadyF5 =>
        Directory.Exists(F5StagingDir)
        && File.Exists(F5VersionFilePath)
        && File.Exists(Path.Combine(F5StagingDir, "OptiScaler.dll"));

    private bool _hasUpdateF5;

    /// <inheritdoc />
    public bool HasUpdateF5
    {
        get => _hasUpdateF5;
        private set => _hasUpdateF5 = value;
    }

    /// <inheritdoc />
    public string? StagedVersionF5
    {
        get
        {
            try { return File.Exists(F5VersionFilePath) ? File.ReadAllText(F5VersionFilePath).Trim() : null; }
            catch { return null; }
        }
    }

}
