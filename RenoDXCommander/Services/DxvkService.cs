using System.Text;
using RenoDXCommander.Models;
using RenoDXCommander.ViewModels;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.Services;

/// <summary>
/// Manages DXVK lifecycle: download, staging, install, uninstall,
/// update detection, dxvk.conf management, binary signature detection,
/// OptiScaler coexistence, and variant selection.
/// Implemented as a partial class — staging, install, and tracking
/// logic live in separate partial files.
/// </summary>
public partial class DxvkService : IDxvkService
{
    // ── Constants ──────────────────────────────────────────────────────

    // Separate staging directories for each variant (coexist simultaneously)
    private static readonly string StagingDirDevelopment = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "RHI", "dxvk-development");

    private static readonly string StagingDirStable = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "RHI", "dxvk-stable");

    private static readonly string StagingDirLilium = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "RHI", "dxvk-lilium");

    /// <summary>
    /// The active staging directory — resolves based on the currently selected variant.
    /// All staging operations use this property.
    /// </summary>
    private string StagingDir => GetStagingDirForVariant(_selectedVariant);

    private static readonly string DbPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "RHI", "dxvk_installed.json");

    private static readonly string ConfTemplatePath = Path.Combine(
        AuxInstallService.InisDir, "dxvk.conf");

    private static readonly string NightlyLinkUrl =
        "https://nightly.link/doitsujin/dxvk/workflows/artifacts/master";

    private static readonly string StandardGitHubApi =
        "https://api.github.com/repos/doitsujin/dxvk/releases/latest";

    private static readonly string LiliumGitHubApi =
        "https://api.github.com/repos/EndlesslyFlowering/dxvk/releases/latest";

    // ── Binary signature markers ──────────────────────────────────────
    // Unique strings embedded in DXVK DLLs that distinguish them from
    // other proxy DLLs. Checked via binary scan of the first ~2 MB.
    private static readonly byte[][] DxvkSignatures =
    [
        Encoding.ASCII.GetBytes("dxvk"),
        Encoding.ASCII.GetBytes("DXVK_"),
    ];

    // ── Dependencies (injected via DI) ────────────────────────────────
    private readonly HttpClient _http;
    private readonly IAuxInstallService _auxInstaller;
    private readonly IOptiScalerService _optiScalerService;
    private readonly GitHubETagCache _etagCache;

    // ── Backing fields ────────────────────────────────────────────────
    private bool _hasUpdate;
    private bool _firstTimeWarningAcknowledged;
    private DxvkVariant _selectedVariant = DxvkVariant.LiliumHdr;
    private int _liliumPresetIndex = 0;

    public DxvkService(
        HttpClient http,
        IAuxInstallService auxInstaller,
        IOptiScalerService optiScalerService,
        GitHubETagCache etagCache)
    {
        _http = http;
        _auxInstaller = auxInstaller;
        _optiScalerService = optiScalerService;
        _etagCache = etagCache;
    }

    // ── Properties ────────────────────────────────────────────────────

    /// <inheritdoc />
    public bool IsStagingReady =>
        IsStagingReadyForVariant(_selectedVariant);

    /// <summary>
    /// Pure logic for staging readiness: returns true only when
    /// the staging directory exists, the version file exists, and the
    /// reference DLL file exists. Extracted as a static helper for testability.
    /// </summary>
    internal static bool CheckStagingReady(string stagingDir, string versionFilePath, string dllCheckPath) =>
        Directory.Exists(stagingDir)
        && File.Exists(versionFilePath)
        && File.Exists(dllCheckPath);

    /// <inheritdoc />
    public bool HasUpdate
    {
        get => _hasUpdate;
        private set => _hasUpdate = value;
    }

    /// <inheritdoc />
    public string? StagedVersion
    {
        get => GetStagedVersionForVariant(_selectedVariant);
    }

    /// <inheritdoc />
    public bool FirstTimeWarningAcknowledged
    {
        get => _firstTimeWarningAcknowledged;
        set => _firstTimeWarningAcknowledged = value;
    }

    /// <inheritdoc />
    public DxvkVariant SelectedVariant
    {
        get => _selectedVariant;
        set => _selectedVariant = value;
    }

    /// <summary>Lilium HDR DX9 conf preset index (0=Safest, 5=Experimental). Set before InstallAsync.</summary>
    public int LiliumPresetIndex
    {
        get => _liliumPresetIndex;
        set => _liliumPresetIndex = value;
    }

    // ── Pure helpers ─────────────────────────────────────────────────

    /// <summary>
    /// Returns the architecture subfolder and the list of DXVK DLL filenames
    /// required for the given graphics API and bitness.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// Thrown when <paramref name="api"/> is not one of DX8/DX9/DX10/DX11.
    /// </exception>
    public static (string archFolder, List<string> dllNames) DetermineRequiredDlls(
        GraphicsApiType api, bool is32Bit)
    {
        var arch = is32Bit ? "x32" : "x64";
        var dlls = api switch
        {
            GraphicsApiType.DirectX8  => new List<string> { "d3d8.dll" },
            GraphicsApiType.DirectX9  => new List<string> { "d3d9.dll" },
            GraphicsApiType.DirectX10 => new List<string> { "d3d10core.dll", "dxgi.dll" },
            GraphicsApiType.DirectX11 => new List<string> { "d3d11.dll", "dxgi.dll" },
            _ => throw new InvalidOperationException(
                $"DXVK does not support {api}. Only DX8/9/10/11 are supported.")
        };
        return (arch, dlls);
    }

    /// <summary>
    /// Returns the staging directory for the given DXVK variant.
    /// </summary>
    public static string GetStagingDirForVariant(DxvkVariant variant) => variant switch
    {
        DxvkVariant.Stable => StagingDirStable,
        DxvkVariant.LiliumHdr => StagingDirLilium,
        _ => StagingDirDevelopment,
    };

    /// <summary>
    /// Returns the version file path for the given DXVK variant.
    /// </summary>
    public static string GetVersionFileForVariant(DxvkVariant variant) =>
        Path.Combine(GetStagingDirForVariant(variant), "version.txt");

    /// <summary>
    /// Returns the staged version tag for the given variant, or null if not staged.
    /// </summary>
    public static string? GetStagedVersionForVariant(DxvkVariant variant)
    {
        var vf = GetVersionFileForVariant(variant);
        try { return File.Exists(vf) ? File.ReadAllText(vf).Trim() : null; }
        catch { return null; }
    }

    /// <summary>
    /// Returns true if the given variant's staging directory is ready (has DLLs).
    /// </summary>
    public static bool IsStagingReadyForVariant(DxvkVariant variant)
    {
        var dir = GetStagingDirForVariant(variant);
        var vf = GetVersionFileForVariant(variant);
        var dllCheck = Path.Combine(dir, "x64", "d3d9.dll");
        // Every DLL in both architectures: antivirus often deletes only the 32-bit ones,
        // which used to leave staging "ready" and installs failing later.
        return CheckStagingReady(dir, vf, dllCheck)
            && GetExpectedStagedFiles(variant).All(File.Exists);
    }

    /// <summary>DLLs every DXVK variant ships for both x64 and x32.</summary>
    internal static readonly string[] StagedDllNames = { "d3d8.dll", "d3d9.dll", "d3d10core.dll", "d3d11.dll", "dxgi.dll" };

    /// <summary>Full paths of the DLLs a complete staging folder for <paramref name="variant"/> holds.</summary>
    internal static IEnumerable<string> GetExpectedStagedFiles(DxvkVariant variant)
    {
        var dir = GetStagingDirForVariant(variant);
        foreach (var arch in new[] { "x64", "x32" })
            foreach (var dll in StagedDllNames)
                yield return Path.Combine(dir, arch, dll);
    }

    /// <summary>Name used for DXVK in <see cref="AntivirusGuard"/>.</summary>
    internal const string AntivirusComponentName = "DXVK";

    /// <summary>
    /// Lilium HDR DX9 dxvk.conf presets — 6 tiers from safest to experimental.
    /// Each tier adds progressively more aggressive HDR upgrades.
    /// Async is always enabled (RHI is Windows-only).
    /// These are deployed as the COMPLETE dxvk.conf (no base lines prepended).
    /// </summary>
    public static readonly (string Name, string Content)[] LiliumD3d9Presets =
    [
        (N("Safest"), """
        dxvk.enableAsync                          = true
        dxvk.gplAsyncCache                        = true
        d3d9.enableSwapChainUpgrade               = true
        d3d9.upgradeSwapChainFormatTo             = rgba16_sfloat
        d3d9.upgradeSwapChainColorSpaceTo         = scRGB
        d3d9.enforceWindowModeInternally          = disabled
        """),
        (N("2nd Safest"), """
        dxvk.enableAsync                          = true
        dxvk.gplAsyncCache                        = true
        d3d9.enableBackBufferUpgrade              = true
        d3d9.upgradeBackBufferTo                  = rgba16_unorm
        d3d9.enableSwapChainUpgrade               = true
        d3d9.upgradeSwapChainFormatTo             = rgba16_sfloat
        d3d9.upgradeSwapChainColorSpaceTo         = scRGB
        d3d9.enforceWindowModeInternally          = disabled
        """),
        (N("Slightly Unsafe"), """
        dxvk.enableAsync                          = true
        dxvk.gplAsyncCache                        = true
        d3d9.enableSwapChainUpgrade               = true
        d3d9.upgradeSwapChainFormatTo             = rgba16_sfloat
        d3d9.upgradeSwapChainColorSpaceTo         = scRGB
        d3d9.enableBackBufferUpgrade              = true
        d3d9.upgradeBackBufferTo                  = rgba16_sfloat
        d3d9.enforceWindowModeInternally          = disabled
        """),
        (N("Unsafer"), """
        dxvk.enableAsync                          = true
        dxvk.gplAsyncCache                        = true
        d3d9.enableRenderTargetUpgrades           = true
        d3d9.upgrade_B5G6R5_UNORM_renderTargetTo  = rgba16_unorm
        d3d9.upgrade_BGR5A1_UNORM_renderTargetTo  = rgba16_unorm
        d3d9.upgrade_BGR5X1_UNORM_renderTargetTo  = rgba16_unorm
        d3d9.upgrade_BGRA4_UNORM_renderTargetTo   = rgba16_unorm
        d3d9.upgrade_BGRX4_UNORM_renderTargetTo   = rgba16_unorm
        d3d9.upgrade_RGBA8_UNORM_renderTargetTo   = rgba16_unorm
        d3d9.upgrade_RGBX8_UNORM_renderTargetTo   = rgba16_unorm
        d3d9.upgrade_BGRA8_UNORM_renderTargetTo   = rgba16_unorm
        d3d9.upgrade_BGRX8_UNORM_renderTargetTo   = rgba16_unorm
        d3d9.upgrade_RGB10A2_UNORM_renderTargetTo = rgba16_unorm
        d3d9.upgrade_BGR10A2_UNORM_renderTargetTo = rgba16_unorm
        d3d9.upgrade_RGBA16_UNORM_renderTargetTo  = rgba16_unorm
        d3d9.enableBackBufferUpgrade              = true
        d3d9.upgradeBackBufferTo                  = rgba16_unorm
        d3d9.enableSwapChainUpgrade               = true
        d3d9.upgradeSwapChainFormatTo             = rgba16_sfloat
        d3d9.upgradeSwapChainColorSpaceTo         = scRGB
        d3d9.enforceWindowModeInternally          = disabled
        """),
        (N("Even Unsafer"), """
        dxvk.enableAsync                          = true
        dxvk.gplAsyncCache                        = true
        d3d9.enableRenderTargetUpgrades           = true
        d3d9.upgrade_B5G6R5_UNORM_renderTargetTo  = rgba16_unorm
        d3d9.upgrade_BGR5A1_UNORM_renderTargetTo  = rgba16_unorm
        d3d9.upgrade_BGR5X1_UNORM_renderTargetTo  = rgba16_unorm
        d3d9.upgrade_BGRA4_UNORM_renderTargetTo   = rgba16_unorm
        d3d9.upgrade_BGRX4_UNORM_renderTargetTo   = rgba16_unorm
        d3d9.upgrade_RGBA8_UNORM_renderTargetTo   = rgba16_unorm
        d3d9.upgrade_RGBX8_UNORM_renderTargetTo   = rgba16_unorm
        d3d9.upgrade_BGRA8_UNORM_renderTargetTo   = rgba16_unorm
        d3d9.upgrade_BGRX8_UNORM_renderTargetTo   = rgba16_unorm
        d3d9.upgrade_RGB10A2_UNORM_renderTargetTo = rgba16_unorm
        d3d9.upgrade_BGR10A2_UNORM_renderTargetTo = rgba16_unorm
        d3d9.upgrade_RGBA16_UNORM_renderTargetTo  = rgba16_unorm
        d3d9.enableBackBufferUpgrade              = true
        d3d9.upgradeBackBufferTo                  = rgba16_sfloat
        d3d9.enableSwapChainUpgrade               = true
        d3d9.upgradeSwapChainFormatTo             = rgba16_sfloat
        d3d9.upgradeSwapChainColorSpaceTo         = scRGB
        d3d9.enforceWindowModeInternally          = disabled
        """),
        (N("Experimental"), """
        dxvk.enableAsync                          = true
        dxvk.gplAsyncCache                        = true
        d3d9.enableRenderTargetUpgrades           = true
        d3d9.upgrade_B5G6R5_UNORM_renderTargetTo  = rgba16_sfloat
        d3d9.upgrade_BGR5A1_UNORM_renderTargetTo  = rgba16_sfloat
        d3d9.upgrade_BGR5X1_UNORM_renderTargetTo  = rgba16_sfloat
        d3d9.upgrade_BGRA4_UNORM_renderTargetTo   = rgba16_sfloat
        d3d9.upgrade_BGRX4_UNORM_renderTargetTo   = rgba16_sfloat
        d3d9.upgrade_RGBA8_UNORM_renderTargetTo   = rgba16_sfloat
        d3d9.upgrade_RGBX8_UNORM_renderTargetTo   = rgba16_sfloat
        d3d9.upgrade_BGRA8_UNORM_renderTargetTo   = rgba16_sfloat
        d3d9.upgrade_BGRX8_UNORM_renderTargetTo   = rgba16_sfloat
        d3d9.upgrade_RGB10A2_UNORM_renderTargetTo = rgba16_sfloat
        d3d9.upgrade_BGR10A2_UNORM_renderTargetTo = rgba16_sfloat
        d3d9.upgrade_RGBA16_UNORM_renderTargetTo  = rgba16_sfloat
        d3d9.enableBackBufferUpgrade              = true
        d3d9.upgradeBackBufferTo                  = rgba16_sfloat
        d3d9.enableSwapChainUpgrade               = true
        d3d9.upgradeSwapChainFormatTo             = rgba16_sfloat
        d3d9.upgradeSwapChainColorSpaceTo         = scRGB
        d3d9.enforceWindowModeInternally          = disabled
        """),
    ];

    /// <summary>
    /// Gets the Lilium HDR D3D9 conf content for the given preset index (0-5).
    /// Falls back to safest (0) for invalid indices.
    /// </summary>
    public static string GetLiliumD3d9ConfContent(int presetIndex)
    {
        if (presetIndex < 0 || presetIndex >= LiliumD3d9Presets.Length)
            presetIndex = 0;
        return LiliumD3d9Presets[presetIndex].Content;
    }

    /// <summary>
    /// Lilium HDR DX10/DX11 dxvk.conf presets — 7 tiers from safest to fully experimental.
    /// Uses d3d11.* prefix (DXVK translates DX10 through the DX11 layer).
    /// Deployed as the COMPLETE dxvk.conf (no base lines prepended).
    /// </summary>
    public static readonly (string Name, string Content)[] LiliumD3d11Presets =
    [
        (N("Safest"), """
        dxvk.enableAsync                              = true
        dxvk.gplAsyncCache                            = true
        d3d11.enableSwapChainUpgrade                  = true
        d3d11.upgradeSwapChainFormatTo                = rgba16_sfloat
        d3d11.upgradeSwapChainColorSpaceTo            = scRGB
        """),
        (N("2nd Safest"), """
        dxvk.enableAsync                              = true
        dxvk.gplAsyncCache                            = true
        d3d11.enableBackBufferUpgrade                 = true
        d3d11.upgradeBackBufferTo                     = rgba16_unorm
        d3d11.enableSwapChainUpgrade                  = true
        d3d11.upgradeSwapChainFormatTo                = rgba16_sfloat
        d3d11.upgradeSwapChainColorSpaceTo            = scRGB
        """),
        (N("Slightly Unsafe"), """
        dxvk.enableAsync                              = true
        dxvk.gplAsyncCache                            = true
        d3d11.enableBackBufferUpgrade                 = true
        d3d11.upgradeBackBufferTo                     = rgba16_sfloat
        d3d11.enableSwapChainUpgrade                  = true
        d3d11.upgradeSwapChainFormatTo                = rgba16_sfloat
        d3d11.upgradeSwapChainColorSpaceTo            = scRGB
        """),
        (N("Unsafer"), """
        dxvk.enableAsync                              = true
        dxvk.gplAsyncCache                            = true
        d3d11.enableRenderTargetUpgrades              = true
        d3d11.upgrade_RGBA8_UNORM_renderTargetTo      = rgba16_unorm
        d3d11.upgrade_BGRA8_UNORM_renderTargetTo      = rgba16_unorm
        d3d11.upgrade_BGRX8_UNORM_renderTargetTo      = rgba16_unorm
        d3d11.upgrade_RGBA8_UNORM_SRGB_renderTargetTo = rgba16_unorm
        d3d11.upgrade_BGRA8_UNORM_SRGB_renderTargetTo = rgba16_unorm
        d3d11.upgrade_BGRX8_UNORM_SRGB_renderTargetTo = rgba16_unorm
        d3d11.upgrade_RGBA8_TYPELESS_renderTargetTo   = rgba16_typeless
        d3d11.upgrade_BGRA8_TYPELESS_renderTargetTo   = rgba16_typeless
        d3d11.upgrade_BGRX8_TYPELESS_renderTargetTo   = rgba16_typeless
        d3d11.upgrade_RGB10A2_UNORM_renderTargetTo    = rgba16_unorm
        d3d11.upgrade_RGB10A2_TYPELESS_renderTargetTo = rgba16_typeless
        d3d11.enableBackBufferUpgrade                 = true
        d3d11.upgradeBackBufferTo                     = rgba16_unorm
        d3d11.enableSwapChainUpgrade                  = true
        d3d11.upgradeSwapChainFormatTo                = rgba16_sfloat
        d3d11.upgradeSwapChainColorSpaceTo            = scRGB
        """),
        (N("Even Unsafer"), """
        dxvk.enableAsync                              = true
        dxvk.gplAsyncCache                            = true
        d3d11.enableRenderTargetUpgrades              = true
        d3d11.upgrade_RGBA8_UNORM_renderTargetTo      = rgba16_unorm
        d3d11.upgrade_BGRA8_UNORM_renderTargetTo      = rgba16_unorm
        d3d11.upgrade_BGRX8_UNORM_renderTargetTo      = rgba16_unorm
        d3d11.upgrade_RGBA8_UNORM_SRGB_renderTargetTo = rgba16_unorm
        d3d11.upgrade_BGRA8_UNORM_SRGB_renderTargetTo = rgba16_unorm
        d3d11.upgrade_BGRX8_UNORM_SRGB_renderTargetTo = rgba16_unorm
        d3d11.upgrade_RGBA8_TYPELESS_renderTargetTo   = rgba16_typeless
        d3d11.upgrade_BGRA8_TYPELESS_renderTargetTo   = rgba16_typeless
        d3d11.upgrade_BGRX8_TYPELESS_renderTargetTo   = rgba16_typeless
        d3d11.upgrade_RGB10A2_UNORM_renderTargetTo    = rgba16_unorm
        d3d11.upgrade_RGB10A2_TYPELESS_renderTargetTo = rgba16_typeless
        d3d11.enableBackBufferUpgrade                 = true
        d3d11.upgradeBackBufferTo                     = rgba16_sfloat
        d3d11.enableSwapChainUpgrade                  = true
        d3d11.upgradeSwapChainFormatTo                = rgba16_sfloat
        d3d11.upgradeSwapChainColorSpaceTo            = scRGB
        """),
        (N("Slightly Experimental"), """
        dxvk.enableAsync                              = true
        dxvk.gplAsyncCache                            = true
        d3d11.enableRenderTargetUpgrades              = true
        d3d11.upgrade_RGBA8_UNORM_renderTargetTo      = rgba16_sfloat
        d3d11.upgrade_BGRA8_UNORM_renderTargetTo      = rgba16_sfloat
        d3d11.upgrade_BGRX8_UNORM_renderTargetTo      = rgba16_sfloat
        d3d11.upgrade_RGBA8_UNORM_SRGB_renderTargetTo = rgba16_sfloat
        d3d11.upgrade_BGRA8_UNORM_SRGB_renderTargetTo = rgba16_sfloat
        d3d11.upgrade_BGRX8_UNORM_SRGB_renderTargetTo = rgba16_sfloat
        d3d11.upgrade_RGBA8_TYPELESS_renderTargetTo   = rgba16_typeless
        d3d11.upgrade_BGRA8_TYPELESS_renderTargetTo   = rgba16_typeless
        d3d11.upgrade_BGRX8_TYPELESS_renderTargetTo   = rgba16_typeless
        d3d11.upgrade_RGB10A2_UNORM_renderTargetTo    = rgba16_sfloat
        d3d11.upgrade_RGB10A2_TYPELESS_renderTargetTo = rgba16_typeless
        d3d11.enableBackBufferUpgrade                 = true
        d3d11.upgradeBackBufferTo                     = rgba16_sfloat
        d3d11.enableSwapChainUpgrade                  = true
        d3d11.upgradeSwapChainFormatTo                = rgba16_sfloat
        d3d11.upgradeSwapChainColorSpaceTo            = scRGB
        """),
        (N("Fully Experimental"), """
        dxvk.enableAsync                              = true
        dxvk.gplAsyncCache                            = true
        d3d11.enableRenderTargetUpgrades              = true
        d3d11.upgrade_RGBA8_UNORM_renderTargetTo      = rgba16_sfloat
        d3d11.upgrade_BGRA8_UNORM_renderTargetTo      = rgba16_sfloat
        d3d11.upgrade_BGRX8_UNORM_renderTargetTo      = rgba16_sfloat
        d3d11.upgrade_RGBA8_UNORM_SRGB_renderTargetTo = rgba16_sfloat
        d3d11.upgrade_BGRA8_UNORM_SRGB_renderTargetTo = rgba16_sfloat
        d3d11.upgrade_BGRX8_UNORM_SRGB_renderTargetTo = rgba16_sfloat
        d3d11.upgrade_RGBA8_TYPELESS_renderTargetTo   = rgba16_typeless
        d3d11.upgrade_BGRA8_TYPELESS_renderTargetTo   = rgba16_typeless
        d3d11.upgrade_BGRX8_TYPELESS_renderTargetTo   = rgba16_typeless
        d3d11.upgrade_RGB10A2_UNORM_renderTargetTo    = rgba16_sfloat
        d3d11.upgrade_RGB10A2_TYPELESS_renderTargetTo = rgba16_typeless
        d3d11.upgrade_RG11B10_UFLOAT_renderTargetTo   = rgba16_sfloat
        d3d11.upgrade_RGBA16_UNORM_renderTargetTo     = rgba16_sfloat
        d3d11.enableBackBufferUpgrade                 = true
        d3d11.upgradeBackBufferTo                     = rgba16_sfloat
        d3d11.enableSwapChainUpgrade                  = true
        d3d11.upgradeSwapChainFormatTo                = rgba16_sfloat
        d3d11.upgradeSwapChainColorSpaceTo            = scRGB
        """),
    ];

    /// <summary>
    /// Gets the Lilium HDR DX10/DX11 conf content for the given preset index (0-6).
    /// Falls back to safest (0) for invalid indices.
    /// </summary>
    public static string GetLiliumD3d11ConfContent(int presetIndex)
    {
        if (presetIndex < 0 || presetIndex >= LiliumD3d11Presets.Length)
            presetIndex = 0;
        return LiliumD3d11Presets[presetIndex].Content;
    }

    /// <summary>
    /// Formats the staged version tag for display. For Lilium HDR, extracts just the
    /// mod version (e.g. "v2.7.1-HDR-mod-v0.3.3" → "0.3.3"). For others, returns as-is.
    /// </summary>
    public string FormatVersionForDisplay(string? stagedVersion)
    {
        if (string.IsNullOrEmpty(stagedVersion)) return "unknown";

        if (_selectedVariant == DxvkVariant.LiliumHdr)
        {
            // Extract the mod version from "v2.7.1-HDR-mod-v0.3.3"
            var modIdx = stagedVersion.LastIndexOf("-v", StringComparison.Ordinal);
            if (modIdx >= 0 && modIdx + 2 < stagedVersion.Length)
                return stagedVersion[(modIdx + 2)..];
        }

        return stagedVersion;
    }

    /// <summary>
    /// Validates that the given path is a safe deployment target for DXVK DLLs.
    /// Rejects paths under protected system directories:
    /// <c>%SystemRoot%</c>, <c>%SystemRoot%\System32</c>,
    /// <c>%SystemRoot%\SysWOW64</c>, and <c>%ProgramFiles%\WindowsApps</c>.
    /// </summary>
    /// <param name="path">The candidate deployment path to validate.</param>
    /// <returns>
    /// <c>true</c> if the path is a valid game directory outside protected
    /// locations; <c>false</c> if the path is null, empty, or under a
    /// protected system directory.
    /// </returns>
    public static bool IsValidDeploymentPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return false;

        string normalizedPath;
        try
        {
            // Expand any environment variables (e.g. %SystemRoot%) and normalize
            var expanded = Environment.ExpandEnvironmentVariables(path);
            normalizedPath = Path.GetFullPath(expanded).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        catch
        {
            // Invalid path characters or other path parsing failures
            return false;
        }

        // Build the list of protected directory prefixes
        var systemRoot = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);

        var protectedPaths = new[]
        {
            systemRoot,                                                     // %SystemRoot%
            Path.Combine(systemRoot, "System32"),                           // %SystemRoot%\System32
            Path.Combine(systemRoot, "SysWOW64"),                           // %SystemRoot%\SysWOW64
            Path.Combine(programFiles, "WindowsApps"),                      // %ProgramFiles%\WindowsApps
        };

        foreach (var protectedDir in protectedPaths)
        {
            if (string.IsNullOrEmpty(protectedDir))
                continue;

            var normalizedProtected = protectedDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

            // Reject if the path IS the protected directory or is a subdirectory of it
            if (string.Equals(normalizedPath, normalizedProtected, StringComparison.OrdinalIgnoreCase))
                return false;

            if (normalizedPath.StartsWith(normalizedProtected + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                return false;
        }

        return true;
    }

    // ── OptiScaler coexistence ────────────────────────────────────────

    /// <summary>
    /// Partitions the required DXVK DLLs into those that go to the game
    /// root directory and those that must be routed to the OptiScaler
    /// plugins folder due to a filename conflict with OptiScaler.
    /// </summary>
    /// <param name="requiredDlls">DLL filenames that DXVK needs to deploy.</param>
    /// <param name="installPath">The game's resolved install directory.</param>
    /// <returns>
    /// A tuple of (rootDlls, pluginDlls) where rootDlls go to the game
    /// directory and pluginDlls go to OptiScaler's plugins folder
    /// (<see cref="OptiScalerService.GetPluginsDir"/>).
    /// </returns>
    internal (List<string> rootDlls, List<string> pluginDlls) ResolveDeploymentPaths(
        List<string> requiredDlls, string installPath)
    {
        var rootDlls = new List<string>();
        var pluginDlls = new List<string>();

        // Check if OptiScaler is installed and get its filename
        var osInstalledFile = _optiScalerService.DetectInstallation(installPath);

        foreach (var dll in requiredDlls)
        {
            if (osInstalledFile != null &&
                string.Equals(dll, osInstalledFile, StringComparison.OrdinalIgnoreCase))
            {
                // Filename conflict — route to OptiScaler plugins folder
                pluginDlls.Add(dll);
            }
            else
            {
                rootDlls.Add(dll);
            }
        }

        return (rootDlls, pluginDlls);
    }

    /// <summary>
    /// Where DXVK's copy of <paramref name="dll"/> that was moved aside for OptiScaler now is: the plugins
    /// folder of the installed OptiScaler build first (<see cref="OptiScalerService.GetPluginsDir"/>:
    /// OptiScaler\plugins on 10 builds, &lt;game&gt;\plugins on 0.9), then the other one (an older RHI put
    /// it in OptiScaler\plugins on 0.9 too, or the OptiScaler version changed). A copy in the root plugins
    /// folder only counts when it's a DXVK file: that folder can belong to the game. Null when there's none.
    /// </summary>
    internal static string? FindPluginCopy(string gameDir, string dll)
    {
        foreach (var dir in PluginCopyDirs(gameDir))
        {
            var path = FileHelper.SafeCombine(dir, dll);
            if (path == null || !File.Exists(path)) continue;
            if (IsRootPluginsDir(gameDir, dir) && !IsDxvkFileStatic(path)) continue;
            return path;
        }
        return null;
    }

    /// <summary>Both folders a DXVK coexistence copy can be in, the installed OptiScaler build's first.</summary>
    internal static string[] PluginCopyDirs(string gameDir)
    {
        var osPlugins   = Path.Combine(gameDir, "OptiScaler", "plugins");
        var rootPlugins = Path.Combine(gameDir, "plugins");
        return IsRootPluginsDir(gameDir, OptiScalerService.GetPluginsDir(gameDir))
            ? new[] { rootPlugins, osPlugins }
            : new[] { osPlugins, rootPlugins };
    }

    /// <summary>
    /// After DXVK's copy at <paramref name="removedPath"/> left the root plugins folder, removes that folder
    /// when it's now empty (as OptiScaler's uninstall does). OptiScaler\plugins is left to OptiScaler.
    /// </summary>
    internal static void RemoveEmptyRootPlugins(string gameDir, string removedPath)
    {
        var dir = Path.GetDirectoryName(removedPath);
        if (dir == null || !IsRootPluginsDir(gameDir, dir)) return;
        try
        {
            if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any())
            {
                Directory.Delete(dir);
                CrashReporter.Log($"[DxvkService.RemoveEmptyRootPlugins] Removed empty plugins folder in '{gameDir}'");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[DxvkService.RemoveEmptyRootPlugins] Couldn't remove empty plugins folder in '{gameDir}' — {ex.Message}");
        }
    }

    internal static bool IsRootPluginsDir(string gameDir, string dir) =>
        string.Equals(Path.TrimEndingDirectorySeparator(dir), Path.Combine(gameDir, "plugins"), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// False when <paramref name="pluginPath"/> holds a file that isn't DXVK (the game's or another mod's):
    /// DXVK must not overwrite it. A missing file or an earlier DXVK copy is fine.
    /// </summary>
    internal static bool CanWritePluginCopy(string pluginPath) =>
        !File.Exists(pluginPath) || IsDxvkFileStatic(pluginPath);

    // ── Stub methods (implemented in partial files) ───────────────────
    // Real implementations live in:
    //   DxvkService.Staging.cs   — EnsureStagingAsync, CheckForUpdateAsync, ClearStaging
    //   DxvkService.Install.cs   — InstallAsync, Uninstall, UpdateAsync, CopyConfToGame, DetectInstallation
    //   DxvkService.Tracking.cs  — LoadAllRecords, FindRecord, SaveRecord, RemoveRecord

    /// <inheritdoc />
    public bool IsDxvkFile(string filePath)
    {
        return IsDxvkFileStatic(filePath);
    }

    /// <summary>
    /// Static version of <see cref="IsDxvkFile"/> for use by the foreign DLL
    /// protection system.
    /// Reads the first ~2 MB of a DLL file and scans for DXVK binary signatures.
    /// </summary>
    public static bool IsDxvkFileStatic(string filePath)
    {
        try
        {
            if (!File.Exists(filePath)) return false;

            using var stream = File.OpenRead(filePath);
            var bufferSize = (int)Math.Min(stream.Length, 2 * 1024 * 1024);
            var buffer = new byte[bufferSize];
            int totalRead = 0;
            while (totalRead < bufferSize)
            {
                int read = stream.Read(buffer, totalRead, bufferSize - totalRead);
                if (read == 0) break;
                totalRead += read;
            }

            foreach (var signature in DxvkSignatures)
            {
                if (ContainsSequence(buffer, totalRead, signature))
                    return true;
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DxvkService.IsDxvkFile] Error scanning '{filePath}' — {ex.Message}");
        }
        return false;
    }

    /// <summary>
    /// Searches for a byte sequence within a buffer using a simple sliding-window scan.
    /// </summary>
    private static bool ContainsSequence(byte[] buffer, int bufferLength, byte[] sequence)
    {
        if (sequence.Length == 0 || bufferLength < sequence.Length) return false;
        var limit = bufferLength - sequence.Length;
        for (int i = 0; i <= limit; i++)
        {
            bool match = true;
            for (int j = 0; j < sequence.Length; j++)
            {
                if (buffer[i + j] != sequence[j])
                {
                    match = false;
                    break;
                }
            }
            if (match) return true;
        }
        return false;
    }
}
