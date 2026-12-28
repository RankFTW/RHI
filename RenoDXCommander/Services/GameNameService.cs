using System.Text.Json;
using RenoDXCommander.Models;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander.Services;

/// <summary>
/// Owns name mappings, game renames, wiki exclusions, and settings persistence.
/// Extracted from MainViewModel per Requirement 1.5.
/// </summary>
public partial class GameNameService : IGameNameService
{
    private readonly IGameDetectionService _gameDetectionService;
    private readonly IModInstallService _installer;
    private readonly IAuxInstallService _auxInstaller;
    private readonly ILumaService _lumaService;

    // ── Persisted data ────────────────────────────────────────────────────────
    private Dictionary<string, string> _nameMappings = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Tracks which name mappings were injected by the remote manifest (not user-set).</summary>
    private readonly HashSet<string> _manifestNameMappingKeys = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, string> _gameRenames = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// What each renamed game was called by its store, so the rename is found again when the store moves the game to
    /// another folder (_gameRenames is keyed by folder). Older renames have none until the game is renamed again.
    /// </summary>
    internal sealed class RenameOrigin
    {
        public string StoreName { get; set; } = "";
        public string Store { get; set; } = "";
        public string NewName { get; set; } = "";
        public List<string> Folders { get; set; } = new();
    }

    private List<RenameOrigin> _renameOrigins = new();
    private HashSet<string> _wikiExclusions = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string> _hiddenGames = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string> _favouriteGames = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Games removed from RHI ("GameName|Store"); restored from Settings › Troubleshooting.</summary>
    private HashSet<string> _removedGames = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string> _ueExtendedGames = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Games where the user has explicitly opted OUT of UE-Extended (wants standard generic UE addon).</summary>
    private HashSet<string> _ueExtendedOptOutGames = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string> _updateAllExcludedReShade = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string> _updateAllExcludedRenoDx = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string> _updateAllExcludedUl = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string> _updateAllExcludedDc = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string> _updateAllExcludedOs = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string> _updateAllExcludedRef = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string> _updateAllExcludedLuma = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, string> _perGameShaderMode = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, List<string>> _perGameShaderSelection = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, string> _perGameAddonMode = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, List<string>> _perGameAddonSelection = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string> _lumaEnabledGames = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string> _lumaDisabledGames = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Games where Luma TAA Engine.ini settings are enabled (r.DefaultFeature.AntiAliasing=2, r.PostProcessAAQuality=4).</summary>
    private HashSet<string> _lumaTaaEnabled = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string> _normalReShadeGames = new(StringComparer.OrdinalIgnoreCase);
    // "Game|Store" keys the manifest's noAddonReShadeGames default was applied to (once each; the user's choice then sticks)
    private HashSet<string> _manifestNoAddonApplied = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Games where RHI should NOT automatically re-merge reshade.ini. Composite-keyed "GameName|Store".</summary>
    private HashSet<string> _rsIniLockedGames = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string> _rsAsiGames = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, string> _folderOverrides = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, string> _vulkanRenderingPaths = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, string> _bitnessOverrides = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, List<string>> _apiOverrides = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, string> _reShadeChannelOverrides = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, string> _dxvkVariantOverrides = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, int> _liliumPresetOverrides = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Per-game OptiScaler variant override. Key = "GameName|Store", Value = "Stable", "Nightly", or "DlssNr".</summary>
    private Dictionary<string, string> _osVariantOverrides = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Per-game pinned nightly build date. Key = "GameName|Store", Value = date string e.g. "20261008". Absent = "Latest" (always auto-update).</summary>
    private Dictionary<string, string> _osNightlyBuild = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Per-game pinned ReLimiter version. Key = "GameName|Store", Value = release tag e.g. "v3.3.4". Absent = Latest (auto-update).</summary>
    private Dictionary<string, string> _ulPinnedVersion = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Per-game custom screenshot folder (Spotlight's Screenshots panel, RHI overlay). Key = "GameName|Store", Value = folder path. Absent = ReShade's folder.</summary>
    private Dictionary<string, string> _screenshotFolderOverrides = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, string> _gammaOverrides = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Per-game ReLimiter major version choice. Key = "GameName|Store", Value = "3" or "4". Absent = Automatic (v4 where it qualifies).</summary>
    private Dictionary<string, string> _ulMajorChoice = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Per-game NR runtime version override. Key = "GameName|Store", Value = e.g. "310.8.2" or "310.8.SF-v2". Absent = default (310.8.2).</summary>
    private Dictionary<string, string> _osNrRuntime = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Per-game Neural Rendering method override. Key = "GameName|Store", Value = "DLSS5Tool", "DLSS5ToolBridge", "ShortFuse", or "Feeder". Absent = auto-detect.</summary>
    private Dictionary<string, string> _nrMethodOverrides = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Per-game GITC Uplift iMMERSE Launchpad choice. Key = "GameName|Store". Absent = default (on in games without DLSS).</summary>
    private Dictionary<string, bool> _upliftLaunchpad = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Per-game VRAM Evict ReShade add-on override (for Game Suspend). Key = "GameName|Store". Absent = use global setting.</summary>
    private Dictionary<string, bool> _vramEvictAddonOverrides = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>RTX Encore: keep the game's own Intel XeSS files (true) or replace them (false). Absent = manifest default.</summary>
    private Dictionary<string, bool> _rtxEncoreKeepGameIntel = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Per-game NR addon version override. Key = "GameName|Store", Value = version string e.g. "5.2.1" / "0.55". Absent = use latest.</summary>
    private Dictionary<string, string> _nrAddonVersion = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Per-game NR DLL version override. Key = "GameName|Store", Value = version string e.g. "310.8.0". Absent = use latest.</summary>
    private Dictionary<string, string> _nrDllVersion = new(StringComparer.OrdinalIgnoreCase);
    // NR Nexus private SR: absent = bundled, "Latest" = follow stable SR, otherwise pinned.
    private Dictionary<string, string> _nrNexusSrVersion = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Per-game NR pack version override (Feeder or Bridge). Key = "GameName|Store", Value = version tag e.g. "v1.16.0-beta.4". Absent = use latest.</summary>
    private Dictionary<string, string> _nrPackVersion = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Per-game HDR auto-toggle overrides. Key = game name, Value = "On" or "Off". Absent = use global default.</summary>
    private Dictionary<string, string> _hdrToggleOverrides = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Per-game Resolution auto-toggle overrides. Key = game name, Value = "On" or "Off". Absent = use global default.</summary>
    private Dictionary<string, string> _resToggleOverrides = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Per-game display layout on launch (DisplayLayoutService values). Key = game name. Absent = use Settings.</summary>
    private Dictionary<string, string> _displayLayoutOverrides = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Per-game launch executable overrides. Key = game name, Value = absolute exe path.</summary>
    private Dictionary<string, string> _launchExeOverrides = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Per-game launch arguments. Key = game name, Value = arguments string.</summary>
    private Dictionary<string, string> _launchArgsOverrides = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Per-game engine version overrides. Key = game name, Value = hint string (e.g. "Unreal Engine 4", "Unreal Engine 5", "Unreal Engine 5.7"). Only applied when auto-detection produces a versionless result.</summary>
    private Dictionary<string, string> _engineVersionOverrides = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Per-game custom ReShade DLL selection. Key = game name, Value = DLL filename (not full path). The DLL resides in Custom\ReShade\ folder.</summary>
    private Dictionary<string, string> _customReShadeSelection = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Games with RTX HDR enabled via NVIDIA driver profile.</summary>
    private HashSet<string> _rtxHdrGames = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Games with Windows Auto HDR forced via registry. Name-only (not composite-keyed).</summary>
    private HashSet<string> _autoHdrGames = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Per-game AutoHDRStrength value (0–100). Key = game name (name-only).</summary>
    private Dictionary<string, int> _autoHdrStrengths = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Per-game Windows HDR launch toggle for Auto HDR games. "On" = enable HDR on launch and restore on exit. Absent = leave HDR alone.</summary>

    /// <summary>Games where Streamline should be deployed to the OptiScaler subfolder. Composite-keyed "GameName|Store".</summary>
    private HashSet<string> _osDeployStreamline = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Games where dgVoodoo2 has been standalone-installed (not via Luma or Feeder). Composite-keyed "GameName|Store".</summary>
    private HashSet<string> _dgVoodooStandaloneGames = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Per-game dgVoodoo2 version override. Key = "GameName|Store", Value = version string e.g. "2.87.3". Absent = use latest.</summary>
    private Dictionary<string, string> _dgVoodooVersionOverride = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Games where DLSS Enabler should be deployed to the OptiScaler subfolder. Composite-keyed "GameName|Store".</summary>
    private HashSet<string> _osDeployDlssEnabler = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Games where Dilated Motion Vectors should be disabled (Off) in Engine.ini. Composite-keyed "GameName|Store".</summary>
    private HashSet<string> _osDilatedMotionVectorsOff = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>FSR crash fix level per game. Key = "GameName|Store", Value = "FSR2", "FSR3", or "FSR3.1". Absent = None.</summary>
    private Dictionary<string, string> _osFsrCrashFix = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Per-game FG Input override. Key = "GameName|Store", Value = INI string. Absent = "auto".</summary>
    private Dictionary<string, string> _osFgInput = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Per-game OptiScaler.ini edits from the cog's All Settings view. Key = "GameName|Store",
    /// value = "Section|Key" → value. Written back after a reinstall or update.
    /// </summary>
    private Dictionary<string, Dictionary<string, string>> _osIniEdits = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Per-game saved OptiScaler.ini (OsIniLibrary name) the game uses. Key = "GameName|Store". Absent = RHI's template.</summary>
    private Dictionary<string, string> _osIniProfile = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Per-game FG Output override. Key = "GameName|Store", Value = INI string. Absent = "auto".</summary>
    private Dictionary<string, string> _osFgOutput = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Per-game FG Nvngx Replacement. Key = "GameName|Store", Value = INI string. Absent = "None".</summary>
    private Dictionary<string, string> _osFgNvngxReplacement = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Games where FSR-FG swapchain override is enabled in Engine.ini. Composite-keyed "GameName|Store".</summary>
    private HashSet<string> _osFsrFgSwapchain = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Games where upscaler plugin is enabled via Engine.ini. Composite-keyed "GameName|Store".</summary>
    private HashSet<string> _osUpscalerPlugin = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Per-game Streamline version override. Key = "GameName|Store", Value = version string. Absent = use default.</summary>
    private Dictionary<string, string> _osStreamlineVersion = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Per-game Ultimate ASI Loader installed DLL name. Key = "GameName|Store", Value = dll filename. Absent = not installed.</summary>
    private Dictionary<string, string> _ualInstalledAs = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Per-game standalone DLSS Enabler installed DLL name. Key = "GameName|Store", Value = dll filename. Absent = not installed.</summary>
    private Dictionary<string, string> _deInstalledAs = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Games where ShortFuse auto-config is DISABLED. Composite-keyed. Legacy — kept for migration only.</summary>
    /// <summary>Games where ShortFuse auto-config is ENABLED. Composite-keyed "GameName|Store". Absent = disabled (default).</summary>
    private HashSet<string> _sfAutoConfigEnabled = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string> _dlssNrCostScalerEnabled = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Games where the ShortFuse addon is deployed as zzz_renodx-dlss.addon64 for load order control. Composite-keyed "GameName|Store".</summary>
    private HashSet<string> _sfZzzMode = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Games set to the Foveated build of the DLSS5 Tool (maximedgoulet/FoveatedDLSS5). Composite-keyed "GameName|Store".</summary>
    private HashSet<string> _nrFoveated = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Games with the RHI overlay switched off (Spotlight's Game settings panel). Composite-keyed "GameName|Store".</summary>
    private HashSet<string> _overlayDisabledGames = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, string> _rtx40MfgInstalledAs = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, string> _dlssg2030InstalledAs = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, string> _bfiPresenterInstalledAs = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, string> _hdrBridgeInstalledAs = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Per-game RTX Encore installed DLL name. Key = "GameName|Store", Value = dll filename. Absent = not installed.</summary>
    private Dictionary<string, string> _rtxEncoreInstalledAs = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Games where RTX Encore's nvngx_dlssnr.dll has been deployed. Composite-keyed "GameName|Store".</summary>
    private HashSet<string> _rtxEncoreNrDllDeployed = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Maps current (renamed) game name → original store-detected name.</summary>
    private Dictionary<string, string> _originalDetectedNames = new(StringComparer.OrdinalIgnoreCase);

    // ── Public accessors for MainViewModel ────────────────────────────────────
    public Dictionary<string, string> NameMappings => _nameMappings;
    public Dictionary<string, string> GameRenames => _gameRenames;
    public HashSet<string> WikiExclusions => _wikiExclusions;
    public HashSet<string> HiddenGames => _hiddenGames;
    public HashSet<string> FavouriteGames => _favouriteGames;
    public HashSet<string> RemovedGames => _removedGames;
    public HashSet<string> UeExtendedGames => _ueExtendedGames;
    /// <summary>Games where the user has explicitly opted out of UE-Extended.</summary>
    public HashSet<string> UeExtendedOptOutGames => _ueExtendedOptOutGames;
    public HashSet<string> UpdateAllExcludedReShade => _updateAllExcludedReShade;
    public HashSet<string> UpdateAllExcludedRenoDx => _updateAllExcludedRenoDx;
    public HashSet<string> UpdateAllExcludedUl => _updateAllExcludedUl;
    public HashSet<string> UpdateAllExcludedDc => _updateAllExcludedDc;
    public HashSet<string> UpdateAllExcludedOs => _updateAllExcludedOs;
    public HashSet<string> UpdateAllExcludedRef => _updateAllExcludedRef;
    public HashSet<string> UpdateAllExcludedLuma => _updateAllExcludedLuma;
    public Dictionary<string, string> PerGameShaderMode => _perGameShaderMode;
    public Dictionary<string, List<string>> PerGameShaderSelection => _perGameShaderSelection;
    public Dictionary<string, string> PerGameAddonMode => _perGameAddonMode;
    public Dictionary<string, List<string>> PerGameAddonSelection => _perGameAddonSelection;
    public HashSet<string> LumaEnabledGames => _lumaEnabledGames;
    public HashSet<string> LumaDisabledGames => _lumaDisabledGames;
    /// <summary>Games where Luma TAA Engine.ini settings are deployed.</summary>
    public HashSet<string> LumaTaaEnabled => _lumaTaaEnabled;
    public HashSet<string> NormalReShadeGames => _normalReShadeGames;
    public HashSet<string> ManifestNoAddonApplied => _manifestNoAddonApplied;
    /// <summary>Games where reshade.ini auto-update is locked (Keep ReShade.ini Updated = No).</summary>
    public HashSet<string> RsIniLockedGames => _rsIniLockedGames;
    public HashSet<string> RsAsiGames => _rsAsiGames;
    public Dictionary<string, string> FolderOverrides => _folderOverrides;
    /// <summary>Per-game Vulkan rendering path preferences. Key = game name, Value = "DirectX" or "Vulkan".</summary>
    public Dictionary<string, string> VulkanRenderingPaths => _vulkanRenderingPaths;
    /// <summary>Per-game bitness overrides. Key = game name, Value = "32" or "64". Absent = auto-detect.</summary>
    public Dictionary<string, string> BitnessOverrides => _bitnessOverrides;
    /// <summary>Per-game API overrides. Key = game name, Value = list of GraphicsApiType names that are ON. Absent = auto-detect.</summary>
    public Dictionary<string, List<string>> ApiOverrides => _apiOverrides;
    /// <summary>Per-game ReShade channel overrides. Key = game name, Value = "Stable" or "Nightly". Absent = use global default.</summary>
    public Dictionary<string, string> ReShadeChannelOverrides => _reShadeChannelOverrides;
    /// <summary>Per-game DXVK variant overrides. Key = game name, Value = "Development", "Stable", or "LiliumHdr". Absent = use global default.</summary>
    public Dictionary<string, string> DxvkVariantOverrides => _dxvkVariantOverrides;
    /// <summary>Per-game Lilium HDR DXVK preset index. 0=Safest (default), 5=Experimental. Absent = 0.</summary>
    public Dictionary<string, int> LiliumPresetOverrides => _liliumPresetOverrides;
    /// <summary>Per-game OptiScaler variant override. Key = "GameName|Store", Value = "Stable", "Nightly", or "DlssNr".</summary>
    public Dictionary<string, string> OsVariantOverrides => _osVariantOverrides;
    /// <summary>Per-game pinned nightly build date. Key = "GameName|Store", Value = date string e.g. "20261008". Absent = "Latest".</summary>
    public Dictionary<string, string> OsNightlyBuild => _osNightlyBuild;
    /// <summary>Per-game pinned ReLimiter version. Key = "GameName|Store", Value = release tag. Absent = Latest.</summary>
    public Dictionary<string, string> UlPinnedVersion => _ulPinnedVersion;
    /// <summary>Per-game custom screenshot folder. Key = "GameName|Store", Value = folder path. Absent = ReShade's folder.</summary>
    public Dictionary<string, string> ScreenshotFolderOverrides => _screenshotFolderOverrides;
    public Dictionary<string, string> GammaOverrides => _gammaOverrides;
    /// <summary>Per-game ReLimiter major version choice ("3" / "4"). Absent = Automatic.</summary>
    public Dictionary<string, string> UlMajorChoice => _ulMajorChoice;
    /// <summary>Per-game NR runtime version override. Key = "GameName|Store", Value e.g. "310.8.2". Absent = default.</summary>
    public Dictionary<string, string> OsNrRuntime => _osNrRuntime;
    /// <summary>Per-game Neural Rendering method override. Key = "GameName|Store", Value = "DLSS5Tool", "DLSS5ToolBridge", "ShortFuse", or "Feeder". Absent = auto-detect.</summary>
    public Dictionary<string, string> NrMethodOverrides => _nrMethodOverrides;
    /// <summary>Per-game GITC Uplift iMMERSE Launchpad choice. Key = "GameName|Store". Absent = default (on in games without DLSS).</summary>
    public Dictionary<string, bool> UpliftLaunchpad => _upliftLaunchpad;
    /// <summary>Per-game VRAM Evict ReShade add-on override (for Game Suspend). Key = "GameName|Store". Absent = use global.</summary>
    public Dictionary<string, bool> VramEvictAddonOverrides => _vramEvictAddonOverrides;
    public Dictionary<string, bool> RtxEncoreKeepGameIntel => _rtxEncoreKeepGameIntel;
    /// <summary>Per-game NR addon version override. Key = "GameName|Store", Value = version string e.g. "5.2.1". Absent = use latest.</summary>
    public Dictionary<string, string> NrAddonVersion => _nrAddonVersion;
    /// <summary>Per-game NR DLL version override.</summary>
    public Dictionary<string, string> NrDllVersion => _nrDllVersion;
    public Dictionary<string, string> NrNexusSrVersion => _nrNexusSrVersion;
    /// <summary>Per-game NR pack (Feeder/Bridge) version override. Key = "GameName|Store", Value = version tag. Absent = use latest.</summary>
    public Dictionary<string, string> NrPackVersion => _nrPackVersion;
    /// <summary>Per-game HDR auto-toggle overrides. "On" or "Off". Absent = use global.</summary>
    public Dictionary<string, string> HdrToggleOverrides => _hdrToggleOverrides;
    /// <summary>Per-game Resolution auto-toggle overrides. "On" or "Off". Absent = use global.</summary>
    public Dictionary<string, string> ResToggleOverrides => _resToggleOverrides;
    /// <summary>Per-game display layout on launch (DisplayLayoutService values). Absent = use Settings.</summary>
    public Dictionary<string, string> DisplayLayoutOverrides => _displayLayoutOverrides;
    /// <summary>Per-game launch executable overrides. Key = game name, Value = absolute exe path.</summary>
    public Dictionary<string, string> LaunchExeOverrides => _launchExeOverrides;
    /// <summary>Per-game launch arguments. Key = game name, Value = arguments string.</summary>
    public Dictionary<string, string> LaunchArgsOverrides => _launchArgsOverrides;
    /// <summary>Per-game engine version overrides. Only applied when auto-detection fails to determine version.</summary>
    public Dictionary<string, string> EngineVersionOverrides => _engineVersionOverrides;
    /// <summary>Per-game custom ReShade DLL selection. Key = game name, Value = DLL filename.</summary>
    public Dictionary<string, string> CustomReShadeSelection => _customReShadeSelection;
    /// <summary>Games with RTX HDR enabled via NVIDIA driver profile.</summary>
    public HashSet<string> RtxHdrGames => _rtxHdrGames;
    /// <summary>Games with Windows Auto HDR forced via registry. Name-only.</summary>
    public HashSet<string> AutoHdrGames => _autoHdrGames;
    /// <summary>Per-game AutoHDRStrength (0–100). Name-only key.</summary>
    public Dictionary<string, int> AutoHdrStrengths => _autoHdrStrengths;
    public Dictionary<string, string> OriginalDetectedNames => _originalDetectedNames;

    /// <summary>Games where Streamline should be deployed. Composite-keyed "GameName|Store".</summary>
    public HashSet<string> OsDeployStreamline => _osDeployStreamline;

    /// <summary>Games where dgVoodoo2 has been standalone-installed via the Extras panel. Composite-keyed "GameName|Store".</summary>
    public HashSet<string> DgVoodooStandaloneGames => _dgVoodooStandaloneGames;

    /// <summary>Per-game dgVoodoo2 version override. Key = "GameName|Store", Value = version string. Absent = use latest.</summary>
    public Dictionary<string, string> DgVoodooVersionOverride => _dgVoodooVersionOverride;

    /// <summary>Games where DLSS Enabler should be deployed. Composite-keyed "GameName|Store".</summary>
    public HashSet<string> OsDeployDlssEnabler => _osDeployDlssEnabler;

    /// <summary>Games where Dilated Motion Vectors are set to Off in Engine.ini. Composite-keyed "GameName|Store".</summary>
    public HashSet<string> OsDilatedMotionVectorsOff => _osDilatedMotionVectorsOff;

    /// <summary>FSR crash fix level per game. Value = "FSR2", "FSR3", or "FSR3.1". Absent = None.</summary>
    public Dictionary<string, string> OsFsrCrashFix => _osFsrCrashFix;

    /// <summary>Per-game FG Input override. Key = "GameName|Store", Value = INI string. Absent = "auto".</summary>
    public Dictionary<string, string> OsFgInput => _osFgInput;
    public Dictionary<string, Dictionary<string, string>> OsIniEdits => _osIniEdits;
    public Dictionary<string, string> OsIniProfile => _osIniProfile;

    /// <summary>Per-game FG Output override. Key = "GameName|Store", Value = INI string. Absent = "auto".</summary>
    public Dictionary<string, string> OsFgOutput => _osFgOutput;

    /// <summary>Per-game FG Nvngx Replacement. Key = "GameName|Store", Value = INI string. Absent = "None".</summary>
    public Dictionary<string, string> OsFgNvngxReplacement => _osFgNvngxReplacement;

    /// <summary>Games where FSR-FG swapchain override is enabled. Composite-keyed "GameName|Store".</summary>
    public HashSet<string> OsFsrFgSwapchain => _osFsrFgSwapchain;

    /// <summary>Games where upscaler plugin is enabled via Engine.ini. Composite-keyed "GameName|Store".</summary>
    public HashSet<string> OsUpscalerPlugin => _osUpscalerPlugin;

    /// <summary>Per-game Streamline version override. Key = "GameName|Store", Value = version string. Absent = use default.</summary>
    public Dictionary<string, string> OsStreamlineVersion => _osStreamlineVersion;
    /// <summary>Per-game Ultimate ASI Loader installed DLL name. Composite-keyed "GameName|Store".</summary>
    public Dictionary<string, string> UalInstalledAs => _ualInstalledAs;
    /// <summary>Per-game standalone DLSS Enabler installed DLL name. Composite-keyed "GameName|Store".</summary>
    public Dictionary<string, string> DeInstalledAs => _deInstalledAs;
    /// <summary>Games where ShortFuse auto-config is disabled. Legacy — kept for migration only.</summary>
    /// <summary>Games where ShortFuse auto-config is explicitly enabled. Composite-keyed "GameName|Store". Absent = disabled.</summary>
    public HashSet<string> SfAutoConfigEnabled => _sfAutoConfigEnabled;
    public HashSet<string> DlssNrCostScalerEnabled => _dlssNrCostScalerEnabled;
    /// <summary>Games where the ShortFuse addon is deployed as zzz_renodx-dlss.addon64. Composite-keyed "GameName|Store".</summary>
    public HashSet<string> SfZzzMode => _sfZzzMode;
    /// <summary>Games set to the Foveated build of the DLSS5 Tool. Composite-keyed "GameName|Store".</summary>
    public HashSet<string> NrFoveated => _nrFoveated;
    /// <summary>Games with the RHI overlay switched off. Composite-keyed "GameName|Store".</summary>
    public HashSet<string> OverlayDisabledGames => _overlayDisabledGames;
    public Dictionary<string, string> Rtx40MfgInstalledAs => _rtx40MfgInstalledAs;
    /// <summary>Per-game 20/30 FG Unlock installed DLL name. Key = "GameName|Store", Value = DLL filename.</summary>
    public Dictionary<string, string> Dlssg2030InstalledAs => _dlssg2030InstalledAs;
    /// <summary>Per-game BFI Presenter install: the file RHI placed, relative to the install folder (the add-on, or
    /// BFIPresenter.ini next to the exe for the Vulkan layer). Key = "GameName|Store".</summary>
    public Dictionary<string, string> BfiPresenterInstalledAs => _bfiPresenterInstalledAs;
    public Dictionary<string, string> HdrBridgeInstalledAs => _hdrBridgeInstalledAs;

    /// <summary>Per-game RTX Encore installed DLL name. Composite-keyed "GameName|Store".</summary>
    public Dictionary<string, string> RtxEncoreInstalledAs => _rtxEncoreInstalledAs;
    /// <summary>Games where RTX Encore has deployed nvngx_dlssnr.dll. Composite-keyed "GameName|Store".</summary>
    public HashSet<string> RtxEncoreNrDllDeployed => _rtxEncoreNrDllDeployed;

    // ── Debounce infrastructure for SaveNameMappings ─────────────────────────
    private Timer? _saveDebounceTimer;
    private int _failedSaves;
    private readonly object _saveLock = new();

    // Set when settings.json existed but couldn't be read at startup; blocks saves for the session.
    private volatile bool _settingsLoadFailed;
    private readonly object _saveWriterLock = new();
    private sealed record PendingSave(IDllOverrideService Dll, SettingsViewModel Settings,
        string FilterMode, List<CustomFilter> Filters);
    private PendingSave? _pendingSave;
    private volatile bool _hasSettingsSaveError;
    public bool HasSettingsSaveError => _hasSettingsSaveError;
    public event Action? SettingsSaveErrorChanged;

    public GameNameService(
        IGameDetectionService gameDetectionService,
        IModInstallService installer,
        IAuxInstallService auxInstaller,
        ILumaService lumaService)
    {
        _gameDetectionService = gameDetectionService;
        _installer = installer;
        _auxInstaller = auxInstaller;
        _lumaService = lumaService;
    }

    // ── Load / Save ───────────────────────────────────────────────────────────

    /// <summary>
    /// Loads all name mappings and settings from the persisted settings file.
    /// Returns the loaded settings dictionary for further processing by callers.
    /// </summary>
    public Dictionary<string, string> LoadNameMappings(
        IDllOverrideService dllOverrideService,
        SettingsViewModel settingsViewModel,
        Action<string> setFilterMode,
        Action<List<CustomFilter>> setCustomFilters)
    {
        _nameMappings              = new(StringComparer.OrdinalIgnoreCase);
        _wikiExclusions            = new(StringComparer.OrdinalIgnoreCase);
        _ueExtendedGames           = new(StringComparer.OrdinalIgnoreCase);
        _ueExtendedOptOutGames     = new(StringComparer.OrdinalIgnoreCase);
        _updateAllExcludedReShade  = new(StringComparer.OrdinalIgnoreCase);
        _updateAllExcludedRenoDx   = new(StringComparer.OrdinalIgnoreCase);
        _updateAllExcludedUl       = new(StringComparer.OrdinalIgnoreCase);
        _updateAllExcludedDc       = new(StringComparer.OrdinalIgnoreCase);
        _updateAllExcludedOs       = new(StringComparer.OrdinalIgnoreCase);
        _updateAllExcludedRef      = new(StringComparer.OrdinalIgnoreCase);
        _updateAllExcludedLuma     = new(StringComparer.OrdinalIgnoreCase);
        _perGameShaderMode         = new(StringComparer.OrdinalIgnoreCase);
        _perGameShaderSelection    = new(StringComparer.OrdinalIgnoreCase);
        _perGameAddonMode          = new(StringComparer.OrdinalIgnoreCase);
        _perGameAddonSelection     = new(StringComparer.OrdinalIgnoreCase);
        _gameRenames            = new(StringComparer.OrdinalIgnoreCase);
        _renameOrigins          = new();
        _folderOverrides        = new(StringComparer.OrdinalIgnoreCase);
        _vulkanRenderingPaths   = new(StringComparer.OrdinalIgnoreCase);
        _bitnessOverrides       = new(StringComparer.OrdinalIgnoreCase);
        _apiOverrides           = new(StringComparer.OrdinalIgnoreCase);
        _reShadeChannelOverrides = new(StringComparer.OrdinalIgnoreCase);
        _dxvkVariantOverrides = new(StringComparer.OrdinalIgnoreCase);
        _nrMethodOverrides = new(StringComparer.OrdinalIgnoreCase);
        _upliftLaunchpad = new(StringComparer.OrdinalIgnoreCase);
        _vramEvictAddonOverrides = new(StringComparer.OrdinalIgnoreCase);
        _lumaEnabledGames       = new(StringComparer.OrdinalIgnoreCase);
        _lumaDisabledGames      = new(StringComparer.OrdinalIgnoreCase);
        _normalReShadeGames     = new(StringComparer.OrdinalIgnoreCase);
        _manifestNoAddonApplied = new(StringComparer.OrdinalIgnoreCase);
        _rsIniLockedGames       = new(StringComparer.OrdinalIgnoreCase);
        _rsAsiGames             = new(StringComparer.OrdinalIgnoreCase);
        _hiddenGames            ??= new(StringComparer.OrdinalIgnoreCase);
        _favouriteGames         ??= new(StringComparer.OrdinalIgnoreCase);
        _removedGames           ??= new(StringComparer.OrdinalIgnoreCase);

        var s = new Dictionary<string, string>(SettingsFile.Snapshot(out var loadStatus), StringComparer.OrdinalIgnoreCase);
        // If the file exists but couldn't be read, our in-memory state is all defaults.
        // Saving that would replace the user's settings, so block saves until a load succeeds.
        _settingsLoadFailed = loadStatus == SafeJsonFile.LoadStatus.Unreadable;
        if (_settingsLoadFailed)
        {
            CrashReporter.Log("[GameNameService.LoadNameMappings] Settings file unreadable — saves disabled this session to protect it");
            return new(StringComparer.OrdinalIgnoreCase);
        }

        T Load<T>(string key, T fallback)
        {
            try
            {
                if (s.TryGetValue(key, out var v) && !string.IsNullOrEmpty(v))
                    return JsonSerializer.Deserialize<T>(v) ?? fallback;
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[GameNameService.LoadNameMappings] Key '{key}' failed — {ex.Message}");
            }
            return fallback;
        }

        _nameMappings = new(Load<Dictionary<string, string>>("NameMappings",
            new(StringComparer.OrdinalIgnoreCase)), StringComparer.OrdinalIgnoreCase);

        _wikiExclusions = new HashSet<string>(
            Load<List<string>>("WikiExclusions", new()), StringComparer.OrdinalIgnoreCase);

        _ueExtendedGames = new HashSet<string>(
            Load<List<string>>("UeExtendedGames", new()), StringComparer.OrdinalIgnoreCase);

        _ueExtendedOptOutGames = new HashSet<string>(
            Load<List<string>>("UeExtendedOptOutGames", new()), StringComparer.OrdinalIgnoreCase);

        _updateAllExcludedReShade = new HashSet<string>(
            Load<List<string>>("UpdateAllExcludedReShade", new()),
            StringComparer.OrdinalIgnoreCase);
        _updateAllExcludedRenoDx = new HashSet<string>(
            Load<List<string>>("UpdateAllExcludedRenoDx", new()),
            StringComparer.OrdinalIgnoreCase);
        _updateAllExcludedUl = new HashSet<string>(
            Load<List<string>>("UpdateAllExcludedUl", new()),
            StringComparer.OrdinalIgnoreCase);
        _updateAllExcludedDc = new HashSet<string>(
            Load<List<string>>("UpdateAllExcludedDc", new()),
            StringComparer.OrdinalIgnoreCase);
        _updateAllExcludedOs = new HashSet<string>(
            Load<List<string>>("UpdateAllExcludedOs", new()),
            StringComparer.OrdinalIgnoreCase);
        _updateAllExcludedRef = new HashSet<string>(
            Load<List<string>>("UpdateAllExcludedRef", new()),
            StringComparer.OrdinalIgnoreCase);
        _updateAllExcludedLuma = new HashSet<string>(
            Load<List<string>>("UpdateAllExcludedLuma", new()),
            StringComparer.OrdinalIgnoreCase);

        // Legacy migration: if old key exists and new sets are empty, copy legacy entries
        var legacy = Load<List<string>>("UpdateAllExcluded", new());
        if (legacy.Count > 0 && _updateAllExcludedReShade.Count == 0
            && _updateAllExcludedRenoDx.Count == 0)
        {
            foreach (var name in legacy)
            {
                _updateAllExcludedReShade.Add(name);
                _updateAllExcludedRenoDx.Add(name);
            }
        }

        var pgsmDict = Load<Dictionary<string, string>?>("PerGameShaderMode", null);
        _perGameShaderMode = new(StringComparer.OrdinalIgnoreCase);
        if (pgsmDict != null)
        {
            foreach (var kv in pgsmDict)
                _perGameShaderMode[kv.Key] = kv.Value;
        }

        var pgssDict = Load<Dictionary<string, List<string>>?>("PerGameShaderSelection", null);
        if (pgssDict != null)
        {
            _perGameShaderSelection = new(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in pgssDict)
                _perGameShaderSelection[kv.Key] = kv.Value;
        }

        var pgamDict = Load<Dictionary<string, string>?>("PerGameAddonMode", null);
        _perGameAddonMode = new(StringComparer.OrdinalIgnoreCase);
        if (pgamDict != null)
        {
            foreach (var kv in pgamDict)
                _perGameAddonMode[kv.Key] = kv.Value;
        }

        var pgasDict = Load<Dictionary<string, List<string>>?>("PerGameAddonSelection", null);
        if (pgasDict != null)
        {
            // Migration: rename "RenoDX DLSS5" to "DLSS5 Tool" in all per-game selections
            foreach (var key in pgasDict.Keys.ToList())
            {
                var list = pgasDict[key];
                for (int i = 0; i < list.Count; i++)
                    if (list[i].Equals("RenoDX DLSS5", StringComparison.OrdinalIgnoreCase))
                        list[i] = "DLSS5 Tool";
                // Migration: remove NR addons that moved out of the addon picker
                list.RemoveAll(a => a.Equals("DLSS5 Tool",           StringComparison.OrdinalIgnoreCase)
                                 || a.Equals("DLSS Tool (ShortFuse)", StringComparison.OrdinalIgnoreCase)
                                 || a.Equals("MFG Ada Unlock",        StringComparison.OrdinalIgnoreCase)
                                 || a.Equals("DLSS5 Feeder",          StringComparison.OrdinalIgnoreCase)
                                 || a.Equals("DLSS5 DX11 Bridge",     StringComparison.OrdinalIgnoreCase));
                if (list.Count == 0) pgasDict.Remove(key);
            }
            _perGameAddonSelection = new(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in pgasDict)
            {
                // Load all selections — don't require a matching mode entry.
                // A selection without a mode entry is fine; the mode just defaults to Global.
                _perGameAddonSelection[kv.Key] = kv.Value;
            }
        }

        settingsViewModel.LoadSettingsFromDict(s);

        _lumaEnabledGames = new HashSet<string>(
            Load<List<string>>("LumaEnabledGames", new()),
            StringComparer.OrdinalIgnoreCase);

        _lumaDisabledGames = new HashSet<string>(
            Load<List<string>>("LumaDisabledGames", new()),
            StringComparer.OrdinalIgnoreCase);

        _normalReShadeGames = new HashSet<string>(
            Load<List<string>>("NormalReShadeGames", new()),
            StringComparer.OrdinalIgnoreCase);
        _manifestNoAddonApplied = new HashSet<string>(
            Load<List<string>>("ManifestNoAddonApplied", new()),
            StringComparer.OrdinalIgnoreCase);

        _rsIniLockedGames = new HashSet<string>(
            Load<List<string>>("RsIniLockedGames", new()),
            StringComparer.OrdinalIgnoreCase);

        _rsAsiGames = new HashSet<string>(
            Load<List<string>>("RsAsiGames", new()),
            StringComparer.OrdinalIgnoreCase);

        _gameRenames = new(Load<Dictionary<string, string>>("GameRenames",
            new(StringComparer.OrdinalIgnoreCase)), StringComparer.OrdinalIgnoreCase);
        _renameOrigins = Load<List<RenameOrigin>>("GameRenameOrigins", new())
            .Where(o => o is { StoreName.Length: > 0, NewName.Length: > 0, Folders.Count: > 0 }).ToList();

        var dllOverrides = new Dictionary<string, DllOverrideConfig>(Load<Dictionary<string, DllOverrideConfig>>("DllOverrides",
            new(StringComparer.OrdinalIgnoreCase)), StringComparer.OrdinalIgnoreCase);
        var manifestOptOuts = new HashSet<string>(
            Load<List<string>>("ManifestDllOptOuts", new()), StringComparer.OrdinalIgnoreCase);
        dllOverrideService.SetOverridesFromSettings(dllOverrides, manifestOptOuts);

        var folderOvDict = Load<Dictionary<string, string>>("FolderOverrides",
            new(StringComparer.OrdinalIgnoreCase));
        _folderOverrides = new(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in folderOvDict)
            _folderOverrides[kv.Key] = kv.Value;

        var vulkanPathsDict = Load<Dictionary<string, string>>("VulkanRenderingPaths",
            new(StringComparer.OrdinalIgnoreCase));
        _vulkanRenderingPaths = new(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in vulkanPathsDict)
            _vulkanRenderingPaths[kv.Key] = kv.Value;

        var bitnessOvDict = Load<Dictionary<string, string>>("BitnessOverrides",
            new(StringComparer.OrdinalIgnoreCase));
        _bitnessOverrides = new(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in bitnessOvDict)
            _bitnessOverrides[kv.Key] = kv.Value;

        var apiOvDict = Load<Dictionary<string, List<string>>?>("ApiOverrides", null);
        _apiOverrides = new(StringComparer.OrdinalIgnoreCase);
        if (apiOvDict != null)
        {
            foreach (var kv in apiOvDict)
                _apiOverrides[kv.Key] = kv.Value;
        }

        var rsChannelOvDict = Load<Dictionary<string, string>>("ReShadeChannelOverrides",
            new(StringComparer.OrdinalIgnoreCase));
        _reShadeChannelOverrides = new(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in rsChannelOvDict)
            _reShadeChannelOverrides[kv.Key] = kv.Value;

        // ── Migration: global Nightly → per-game Nightly ──────────────────────────
        // The global ReShade channel setting has been removed. Users who had Nightly
        // globally now get per-game "Nightly" overrides for all games without an
        // existing per-game channel override.
        if (string.Equals(settingsViewModel.ReShadeChannel, "Nightly", StringComparison.OrdinalIgnoreCase)
            && !_reShadeChannelOverrides.ContainsKey("__nightly_migration_done"))
        {
            // We can't enumerate all game names here (not loaded yet), so we set a
            // sentinel that MainViewModel will check after cards are built.
            // For now just flag it — the actual migration runs in InitializeAsync.
            _reShadeChannelOverrides["__nightly_migration_pending"] = "true";
            settingsViewModel.ReShadeChannel = "Stable";
            CrashReporter.Log("[GameNameService.LoadNameMappings] Nightly migration flagged — global channel reset to Stable");
        }

        var dxvkVariantOvDict = Load<Dictionary<string, string>>("DxvkVariantOverrides",
            new(StringComparer.OrdinalIgnoreCase));
        _dxvkVariantOverrides = new(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in dxvkVariantOvDict)
            _dxvkVariantOverrides[kv.Key] = kv.Value;

        var osVariantOvDict = Load<Dictionary<string, string>>("OsVariantOverrides",
            new(StringComparer.OrdinalIgnoreCase));
        _osVariantOverrides = new(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in osVariantOvDict) _osVariantOverrides[kv.Key] = kv.Value;

        var osNightlyBuildDict = Load<Dictionary<string, string>>("OsNightlyBuild",
            new(StringComparer.OrdinalIgnoreCase));
        _osNightlyBuild = new(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in osNightlyBuildDict) _osNightlyBuild[kv.Key] = kv.Value;

        var ulPinnedDict = Load<Dictionary<string, string>>("UlPinnedVersion",
            new(StringComparer.OrdinalIgnoreCase));
        _ulPinnedVersion = new(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in ulPinnedDict) _ulPinnedVersion[kv.Key] = kv.Value;

        var shotFolderDict = Load<Dictionary<string, string>>("ScreenshotFolderOverrides",
            new(StringComparer.OrdinalIgnoreCase));
        _screenshotFolderOverrides = new(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in shotFolderDict) _screenshotFolderOverrides[kv.Key] = kv.Value;

        var gammaDict = Load<Dictionary<string, string>>("GammaOverrides",
            new(StringComparer.OrdinalIgnoreCase));
        _gammaOverrides = new(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in gammaDict) if (kv.Value is "Always" or "Never") _gammaOverrides[kv.Key] = kv.Value;

        var ulMajorDict = Load<Dictionary<string, string>>("UlMajorChoice",
            new(StringComparer.OrdinalIgnoreCase));
        _ulMajorChoice = new(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in ulMajorDict) _ulMajorChoice[kv.Key] = kv.Value;

        var osNrRuntimeDict = Load<Dictionary<string, string>>("OsNrRuntime",
            new(StringComparer.OrdinalIgnoreCase));
        _osNrRuntime = new(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in osNrRuntimeDict) _osNrRuntime[kv.Key] = kv.Value;

        var nrMethodOvDict = Load<Dictionary<string, string>>("NrMethodOverrides",
            new(StringComparer.OrdinalIgnoreCase));
        _nrMethodOverrides = new(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in nrMethodOvDict) _nrMethodOverrides[kv.Key] = kv.Value;

        var upliftLaunchpadDict = Load<Dictionary<string, bool>>("UpliftLaunchpad",
            new(StringComparer.OrdinalIgnoreCase));
        _upliftLaunchpad = new(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in upliftLaunchpadDict) _upliftLaunchpad[kv.Key] = kv.Value;

        var vramEvictOvDict = Load<Dictionary<string, bool>>("VramEvictAddonOverrides",
            new(StringComparer.OrdinalIgnoreCase));
        _vramEvictAddonOverrides = new(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in vramEvictOvDict) _vramEvictAddonOverrides[kv.Key] = kv.Value;

        var encoreKeepIntelDict = Load<Dictionary<string, bool>>("RtxEncoreKeepGameIntel",
            new(StringComparer.OrdinalIgnoreCase));
        _rtxEncoreKeepGameIntel = new(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in encoreKeepIntelDict) _rtxEncoreKeepGameIntel[kv.Key] = kv.Value;

        var nrAddonVersionDict = Load<Dictionary<string, string>>("NrAddonVersion",
            new(StringComparer.OrdinalIgnoreCase));
        _nrAddonVersion = new(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in nrAddonVersionDict) _nrAddonVersion[kv.Key] = kv.Value;

        var nrDllVersionDict = Load<Dictionary<string, string>>("NrDllVersion",
            new(StringComparer.OrdinalIgnoreCase));
        _nrDllVersion = new(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in nrDllVersionDict) _nrDllVersion[kv.Key] = kv.Value;

        var nrNexusSrVersionDict = Load<Dictionary<string, string>>("NrNexusSrVersion",
            new(StringComparer.OrdinalIgnoreCase));
        _nrNexusSrVersion = new(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in nrNexusSrVersionDict) _nrNexusSrVersion[kv.Key] = kv.Value;

        var nrPackVersionDict = Load<Dictionary<string, string>>("NrPackVersion",
            new(StringComparer.OrdinalIgnoreCase));
        _nrPackVersion = new(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in nrPackVersionDict) _nrPackVersion[kv.Key] = kv.Value;

        var liliumPresetOvDict = Load<Dictionary<string, int>>("LiliumPresetOverrides",
            new(StringComparer.OrdinalIgnoreCase));
        _liliumPresetOverrides = new(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in liliumPresetOvDict)
            _liliumPresetOverrides[kv.Key] = kv.Value;

        var hdrToggleOvDict = Load<Dictionary<string, string>>("HdrToggleOverrides",
            new(StringComparer.OrdinalIgnoreCase));
        _hdrToggleOverrides = new(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in hdrToggleOvDict)
            _hdrToggleOverrides[kv.Key] = kv.Value;

        var resToggleOvDict = Load<Dictionary<string, string>>("ResToggleOverrides",
            new(StringComparer.OrdinalIgnoreCase));
        _resToggleOverrides = new(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in resToggleOvDict)
            _resToggleOverrides[kv.Key] = kv.Value;

        var layoutOvDict = Load<Dictionary<string, string>>("DisplayLayoutOverrides",
            new(StringComparer.OrdinalIgnoreCase));
        _displayLayoutOverrides = new(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in layoutOvDict)
            _displayLayoutOverrides[kv.Key] = kv.Value;

        _lumaTaaEnabled = new(StringComparer.OrdinalIgnoreCase);
        foreach (var g in Load<List<string>>("LumaTaaEnabled", new()))
            _lumaTaaEnabled.Add(g);

        var launchExeOvDict = Load<Dictionary<string, string>>("LaunchExeOverrides",
            new(StringComparer.OrdinalIgnoreCase));
        _launchExeOverrides = new(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in launchExeOvDict)
            _launchExeOverrides[kv.Key] = kv.Value;

        var launchArgsOvDict = Load<Dictionary<string, string>>("LaunchArgsOverrides",
            new(StringComparer.OrdinalIgnoreCase));
        _launchArgsOverrides = new(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in launchArgsOvDict)
            _launchArgsOverrides[kv.Key] = kv.Value;

        var engineVersionOvDict = Load<Dictionary<string, string>>("EngineVersionOverrides",
            new(StringComparer.OrdinalIgnoreCase));
        _engineVersionOverrides = new(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in engineVersionOvDict)
            _engineVersionOverrides[kv.Key] = kv.Value;

        var customReShadeSelDict = Load<Dictionary<string, string>>("CustomReShadeSelection",
            new(StringComparer.OrdinalIgnoreCase));
        _customReShadeSelection = new(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in customReShadeSelDict)
            _customReShadeSelection[kv.Key] = kv.Value;

        _hiddenGames = new HashSet<string>(
            Load<List<string>>("HiddenGames", _hiddenGames?.ToList() ?? new()),
            StringComparer.OrdinalIgnoreCase);

        _removedGames = new HashSet<string>(
            Load<List<string>>("RemovedGames", _removedGames?.ToList() ?? new()),
            StringComparer.OrdinalIgnoreCase);

        LoadCustomGameFolders(key => Load<List<string>>(key, new()));

        _favouriteGames = new HashSet<string>(
            Load<List<string>>("FavouriteGames", _favouriteGames?.ToList() ?? new()),
            StringComparer.OrdinalIgnoreCase);
        LoadGameCollections(s);
        LoadDisplayModes(s);
        LoadTunePresets(s);

        _rtxHdrGames = new HashSet<string>(
            Load<List<string>>("RtxHdrGames", _rtxHdrGames?.ToList() ?? new()), StringComparer.OrdinalIgnoreCase);

        _autoHdrGames = new HashSet<string>(
            Load<List<string>>("AutoHdrGames", _autoHdrGames?.ToList() ?? new()), StringComparer.OrdinalIgnoreCase);
        var autoHdrStrengthsRaw = Load<Dictionary<string, int>>("AutoHdrStrengths", new());
        _autoHdrStrengths = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in autoHdrStrengthsRaw) _autoHdrStrengths[kv.Key] = kv.Value;

        _osDeployStreamline = new HashSet<string>(
            Load<List<string>>("OsDeployStreamline", new()), StringComparer.OrdinalIgnoreCase);

        _dgVoodooStandaloneGames = new HashSet<string>(
            Load<List<string>>("DgVoodooStandaloneGames", new()), StringComparer.OrdinalIgnoreCase);

        var dgVoodooVersionDict = Load<Dictionary<string, string>>("DgVoodooVersionOverride", new(StringComparer.OrdinalIgnoreCase));
        _dgVoodooVersionOverride = new(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in dgVoodooVersionDict) _dgVoodooVersionOverride[kv.Key] = kv.Value;

        _osDeployDlssEnabler = new HashSet<string>(
            Load<List<string>>("OsDeployDlssEnabler", new()), StringComparer.OrdinalIgnoreCase);

        _osDilatedMotionVectorsOff = new HashSet<string>(
            Load<List<string>>("OsDilatedMotionVectorsOff", new()), StringComparer.OrdinalIgnoreCase);

        var osFsrCrashFixDict = Load<Dictionary<string, string>>("OsFsrCrashFix", new(StringComparer.OrdinalIgnoreCase));
        _osFsrCrashFix = new(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in osFsrCrashFixDict) _osFsrCrashFix[kv.Key] = kv.Value;

        var osIniEditsDict = Load<Dictionary<string, Dictionary<string, string>>>("OsIniEdits", new(StringComparer.OrdinalIgnoreCase));
        _osIniEdits = new(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in osIniEditsDict)
            if (kv.Value is { Count: > 0 }) _osIniEdits[kv.Key] = new(kv.Value, StringComparer.OrdinalIgnoreCase);

        var osIniProfileDict = Load<Dictionary<string, string>>("OsIniProfile", new(StringComparer.OrdinalIgnoreCase));
        _osIniProfile = new(osIniProfileDict, StringComparer.OrdinalIgnoreCase);

        var osFgInputDict = Load<Dictionary<string, string>>("OsFgInput", new(StringComparer.OrdinalIgnoreCase));
        _osFgInput = new(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in osFgInputDict) _osFgInput[kv.Key] = kv.Value;

        var osFgOutputDict = Load<Dictionary<string, string>>("OsFgOutput", new(StringComparer.OrdinalIgnoreCase));
        _osFgOutput = new(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in osFgOutputDict) _osFgOutput[kv.Key] = kv.Value;

        var osFgNvngxDict = Load<Dictionary<string, string>>("OsFgNvngxReplacement", new(StringComparer.OrdinalIgnoreCase));
        _osFgNvngxReplacement = new(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in osFgNvngxDict) _osFgNvngxReplacement[kv.Key] = kv.Value;

        _osFsrFgSwapchain = new HashSet<string>(
            Load<List<string>>("OsFsrFgSwapchain", new()), StringComparer.OrdinalIgnoreCase);

        _osUpscalerPlugin = new HashSet<string>(
            Load<List<string>>("OsUpscalerPlugin", new()), StringComparer.OrdinalIgnoreCase);

        var osStreamlineVersionDict = Load<Dictionary<string, string>>("OsStreamlineVersion", new(StringComparer.OrdinalIgnoreCase));
        _osStreamlineVersion = new(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in osStreamlineVersionDict) _osStreamlineVersion[kv.Key] = kv.Value;

        var ualInstalledAsDict = Load<Dictionary<string, string>>("UalInstalledAs", new(StringComparer.OrdinalIgnoreCase));
        _ualInstalledAs = new(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in ualInstalledAsDict) _ualInstalledAs[kv.Key] = kv.Value;

        var deInstalledAsDict = Load<Dictionary<string, string>>("DeInstalledAs", new(StringComparer.OrdinalIgnoreCase));
        _deInstalledAs = new(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in deInstalledAsDict) _deInstalledAs[kv.Key] = kv.Value;
        _sfAutoConfigEnabled = new HashSet<string>(
            Load<List<string>>("SfAutoConfigEnabled", new()), StringComparer.OrdinalIgnoreCase);
        _dlssNrCostScalerEnabled = new HashSet<string>(
            Load<List<string>>("DlssNrCostScalerEnabled", new()), StringComparer.OrdinalIgnoreCase);
        _sfZzzMode = new HashSet<string>(
            Load<List<string>>("SfZzzMode", new()), StringComparer.OrdinalIgnoreCase);
        _nrFoveated = new HashSet<string>(
            Load<List<string>>("NrFoveated", new()), StringComparer.OrdinalIgnoreCase);
        _overlayDisabledGames = new HashSet<string>(
            Load<List<string>>("OverlayDisabledGames", new()), StringComparer.OrdinalIgnoreCase);
        _rtx40MfgInstalledAs = new Dictionary<string, string>(
            Load<Dictionary<string, string>>("Rtx40MfgInstalledAs", new()),
            StringComparer.OrdinalIgnoreCase);
        _dlssg2030InstalledAs = new Dictionary<string, string>(
            Load<Dictionary<string, string>>("Dlssg2030InstalledAs", new()),
            StringComparer.OrdinalIgnoreCase);
        _bfiPresenterInstalledAs = new Dictionary<string, string>(
            Load<Dictionary<string, string>>("BfiPresenterInstalledAs", new()),
            StringComparer.OrdinalIgnoreCase);
        _hdrBridgeInstalledAs = new Dictionary<string, string>(
            Load<Dictionary<string, string>>("HdrBridgeInstalledAs", new()),
            StringComparer.OrdinalIgnoreCase);

        var rtxEncoreInstalledAsDict = Load<Dictionary<string, string>>("RtxEncoreInstalledAs", new(StringComparer.OrdinalIgnoreCase));
        _rtxEncoreInstalledAs = new(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in rtxEncoreInstalledAsDict) _rtxEncoreInstalledAs[kv.Key] = kv.Value;
        _rtxEncoreNrDllDeployed = new HashSet<string>(
            Load<List<string>>("RtxEncoreNrDllDeployed", new()), StringComparer.OrdinalIgnoreCase);

        if (s.TryGetValue("FilterMode", out var fmVal) && !string.IsNullOrWhiteSpace(fmVal))
            setFilterMode(fmVal);

        var customFilters = Load<List<CustomFilter>>("CustomFilters", new());
        setCustomFilters(customFilters);

        CrashReporter.Log($"[GameNameService.LoadNameMappings] Loaded {_gameRenames.Count} renames, {dllOverrides.Count} DLL overrides, {_folderOverrides.Count} folder overrides");

        return s;
    }

    /// <summary>Persists all settings to disk.</summary>
    public void SaveNameMappings(
        IDllOverrideService dllOverrideService,
        SettingsViewModel settingsViewModel,
        bool isLoadingSettings,
        string filterMode,
        List<CustomFilter> customFilters)
    {
        if (isLoadingSettings) return;

        // Capture latest parameters for the debounced save
        lock (_saveLock)
        {
            _pendingSave = new(dllOverrideService, settingsViewModel, filterMode, customFilters.ToList());
            _failedSaves = 0;
            _saveDebounceTimer ??= new Timer(_ => WritePendingSave(flush: false));
            _saveDebounceTimer.Change(250, Timeout.Infinite);
        }
    }

    public void FlushPendingSave()
    {
        lock (_saveLock)
        {
            _saveDebounceTimer?.Dispose();
            _saveDebounceTimer = null;
        }
        WritePendingSave(flush: true);
    }

    // Serialize the snapshot AND write so an already queued timer cannot finish after
    // shutdown with stale parameters. UI edits can still queue while disk I/O runs.
    private void WritePendingSave(bool flush)
    {
        lock (_saveWriterLock)
        {
            PendingSave? save;
            lock (_saveLock)
            {
                if (!flush && _saveDebounceTimer == null) return;
                save = _pendingSave;
            }
            if (save == null) return;

            bool saved = TrySaveNameMappings(save.Dll, save.Settings, save.FilterMode, save.Filters);
            // A flush also runs before a data folder move. Give transient errors one
            // more bounded attempt here, without leaving a retry timer behind.
            if (flush && !saved && !_settingsLoadFailed)
                saved = TrySaveNameMappings(save.Dll, save.Settings, save.FilterMode, save.Filters);

            lock (_saveLock)
            {
                if (!ReferenceEquals(save, _pendingSave)) return; // newer edit has its own debounce
                if (saved)
                {
                    _pendingSave = null;
                    _failedSaves = 0;
                    if (!_hasSettingsSaveError) return;
                    _hasSettingsSaveError = false;
                }
                else
                {
                    if (!flush && _saveDebounceTimer == null) return; // flush waiting for us
                    if (!flush && !_settingsLoadFailed && ++_failedSaves <= 5)
                    {
                        _saveDebounceTimer?.Change(1000, Timeout.Infinite);
                        return;
                    }
                    CrashReporter.Log("[GameNameService.SaveNameMappings] Settings remain unsaved. Retaining changes for the next save or flush.");
                    if (_hasSettingsSaveError) return;
                    _hasSettingsSaveError = true;
                }
            }
        }

        // Listeners read the current state so a queued notification cannot revive a resolved error.
        SettingsSaveErrorChanged?.Invoke();
    }

    private bool TrySaveNameMappings(
        IDllOverrideService dllOverrideService,
        SettingsViewModel settingsViewModel,
        string filterMode,
        List<CustomFilter> customFilters)
    {
        if (_settingsLoadFailed)
        {
            CrashReporter.Log("[GameNameService.SaveNameMappings] Skipped — settings couldn't be read at startup, saving would overwrite them");
            return false;
        }

        // The timer runs on a pool thread while the UI may still be changing these collections,
        // so serializing can hit "collection was modified". Retry; the next pass sees a stable copy.
        // File locking, .bak and partial-write protection are handled by SettingsFile.Update.
        const int attempts = 5;
        for (int attempt = 0; attempt < attempts; attempt++)
        {
            try
            {
                return SettingsViewModel.UpdateSettingsFile(s => {
                s["NameMappings"]    = JsonSerializer.Serialize(
                    _nameMappings
                        .Where(kv => !_manifestNameMappingKeys.Contains(kv.Key))
                        .ToDictionary(kv => kv.Key, kv => kv.Value));
                s["WikiExclusions"]  = JsonSerializer.Serialize(_wikiExclusions.ToList());
                s["UeExtendedGames"] = JsonSerializer.Serialize(_ueExtendedGames.ToList());
                s["UeExtendedOptOutGames"] = JsonSerializer.Serialize(_ueExtendedOptOutGames.ToList());
                s.Remove("DcModeLevel");
                s.Remove("DcModeEnabled");
                s.Remove("DcDllFileName");
                s.Remove("PerGameDcModeOverride");
                s.Remove("DcCustomDllFileNames");
                s.Remove("DcLegacyMode");
                s["UpdateAllExcludedReShade"] = JsonSerializer.Serialize(_updateAllExcludedReShade.ToList());
                s["UpdateAllExcludedRenoDx"]  = JsonSerializer.Serialize(_updateAllExcludedRenoDx.ToList());
                s["UpdateAllExcludedUl"]      = JsonSerializer.Serialize(_updateAllExcludedUl.ToList());
                s["UpdateAllExcludedDc"]      = JsonSerializer.Serialize(_updateAllExcludedDc.ToList());
                s["UpdateAllExcludedOs"]      = JsonSerializer.Serialize(_updateAllExcludedOs.ToList());
                s["UpdateAllExcludedRef"]     = JsonSerializer.Serialize(_updateAllExcludedRef.ToList());
                s["UpdateAllExcludedLuma"]    = JsonSerializer.Serialize(_updateAllExcludedLuma.ToList());
                s.Remove("UpdateAllExcluded");
                s["PerGameShaderMode"]    = JsonSerializer.Serialize(_perGameShaderMode);
                s["PerGameShaderSelection"] = JsonSerializer.Serialize(_perGameShaderSelection);
                s["PerGameAddonMode"]     = JsonSerializer.Serialize(_perGameAddonMode);
                s["PerGameAddonSelection"] = JsonSerializer.Serialize(_perGameAddonSelection);
                settingsViewModel.SaveSettingsToDict(s);
                s["LumaEnabledGames"]   = JsonSerializer.Serialize(_lumaEnabledGames.ToList());
                s["LumaDisabledGames"]  = JsonSerializer.Serialize(_lumaDisabledGames.ToList());
                s["NormalReShadeGames"] = JsonSerializer.Serialize(_normalReShadeGames.ToList());
                s["ManifestNoAddonApplied"] = JsonSerializer.Serialize(_manifestNoAddonApplied.ToList());
                s["RsIniLockedGames"]   = JsonSerializer.Serialize(_rsIniLockedGames.ToList());
                s["RsAsiGames"]         = JsonSerializer.Serialize(_rsAsiGames.ToList());
                s["GameRenames"]         = JsonSerializer.Serialize(_gameRenames);
                s["GameRenameOrigins"]   = JsonSerializer.Serialize(_renameOrigins);
                s["DllOverrides"]        = JsonSerializer.Serialize(dllOverrideService.GetUserOverridesForSave());
                s["ManifestDllOptOuts"]  = JsonSerializer.Serialize(dllOverrideService.ManifestDllOverrideOptOuts.ToList());
                s["FolderOverrides"]     = JsonSerializer.Serialize(_folderOverrides);
                s["VulkanRenderingPaths"] = JsonSerializer.Serialize(_vulkanRenderingPaths);
                s["BitnessOverrides"]    = JsonSerializer.Serialize(_bitnessOverrides);
                s["ApiOverrides"]        = JsonSerializer.Serialize(_apiOverrides);
                s["ReShadeChannelOverrides"] = JsonSerializer.Serialize(_reShadeChannelOverrides);
                s["DxvkVariantOverrides"] = JsonSerializer.Serialize(_dxvkVariantOverrides);
                s["LiliumPresetOverrides"] = JsonSerializer.Serialize(_liliumPresetOverrides);
                s["OsVariantOverrides"] = JsonSerializer.Serialize(_osVariantOverrides);
                if (_osNightlyBuild.Count > 0) s["OsNightlyBuild"] = JsonSerializer.Serialize(_osNightlyBuild);
                else s.Remove("OsNightlyBuild");
                if (_ulPinnedVersion.Count > 0) s["UlPinnedVersion"] = JsonSerializer.Serialize(_ulPinnedVersion);
                else s.Remove("UlPinnedVersion");
                if (_screenshotFolderOverrides.Count > 0) s["ScreenshotFolderOverrides"] = JsonSerializer.Serialize(_screenshotFolderOverrides);
                else s.Remove("ScreenshotFolderOverrides");
                if (_gammaOverrides.Count > 0) s["GammaOverrides"] = JsonSerializer.Serialize(_gammaOverrides);
                else s.Remove("GammaOverrides");
                if (_ulMajorChoice.Count > 0) s["UlMajorChoice"] = JsonSerializer.Serialize(_ulMajorChoice);
                else s.Remove("UlMajorChoice");
                s["NrMethodOverrides"] = JsonSerializer.Serialize(_nrMethodOverrides);
                if (_upliftLaunchpad.Count > 0) s["UpliftLaunchpad"] = JsonSerializer.Serialize(_upliftLaunchpad);
                else s.Remove("UpliftLaunchpad");
                if (_vramEvictAddonOverrides.Count > 0) s["VramEvictAddonOverrides"] = JsonSerializer.Serialize(_vramEvictAddonOverrides);
                else s.Remove("VramEvictAddonOverrides");
                if (_rtxEncoreKeepGameIntel.Count > 0) s["RtxEncoreKeepGameIntel"] = JsonSerializer.Serialize(_rtxEncoreKeepGameIntel);
                else s.Remove("RtxEncoreKeepGameIntel");
                if (_nrAddonVersion.Count > 0) s["NrAddonVersion"] = JsonSerializer.Serialize(_nrAddonVersion);
                else s.Remove("NrAddonVersion");
                if (_nrDllVersion.Count > 0) s["NrDllVersion"] = JsonSerializer.Serialize(_nrDllVersion);
                else s.Remove("NrDllVersion");
                if (_nrNexusSrVersion.Count > 0) s["NrNexusSrVersion"] = JsonSerializer.Serialize(_nrNexusSrVersion);
                else s.Remove("NrNexusSrVersion");
                if (_nrPackVersion.Count > 0) s["NrPackVersion"] = JsonSerializer.Serialize(_nrPackVersion);
                else s.Remove("NrPackVersion");
                s["HdrToggleOverrides"] = JsonSerializer.Serialize(_hdrToggleOverrides);
                s["ResToggleOverrides"] = JsonSerializer.Serialize(_resToggleOverrides);
                if (_displayLayoutOverrides.Count > 0) s["DisplayLayoutOverrides"] = JsonSerializer.Serialize(_displayLayoutOverrides);
                else s.Remove("DisplayLayoutOverrides");
                s["LaunchExeOverrides"] = JsonSerializer.Serialize(_launchExeOverrides);
                s["LaunchArgsOverrides"] = JsonSerializer.Serialize(_launchArgsOverrides);
                s["EngineVersionOverrides"] = JsonSerializer.Serialize(_engineVersionOverrides);
                s["LumaTaaEnabled"] = JsonSerializer.Serialize(_lumaTaaEnabled.ToList());
                s["CustomReShadeSelection"] = JsonSerializer.Serialize(_customReShadeSelection);
                s["HiddenGames"]         = JsonSerializer.Serialize(_hiddenGames?.ToList() ?? new List<string>());
                s["FavouriteGames"]      = JsonSerializer.Serialize(_favouriteGames?.ToList() ?? new List<string>());
                SaveGameCollections(s);
                SaveDisplayModes(s);
                SaveTunePresets(s);
                s["RemovedGames"]        = JsonSerializer.Serialize(_removedGames?.ToList() ?? new List<string>());
                SaveCustomGameFolders(s);
                s["RtxHdrGames"]         = JsonSerializer.Serialize(_rtxHdrGames?.ToList() ?? new List<string>());
                s["AutoHdrGames"]        = JsonSerializer.Serialize(_autoHdrGames?.ToList() ?? new List<string>());
                if (_autoHdrStrengths.Count > 0)
                    s["AutoHdrStrengths"] = JsonSerializer.Serialize(_autoHdrStrengths);
                else
                    s.Remove("AutoHdrStrengths");
                s.Remove("AutoHdrLaunchToggle"); // legacy — no longer written
                s["OsDeployStreamline"]  = JsonSerializer.Serialize(_osDeployStreamline.ToList());
                if (_dgVoodooStandaloneGames.Count > 0) s["DgVoodooStandaloneGames"] = JsonSerializer.Serialize(_dgVoodooStandaloneGames.ToList());
                else s.Remove("DgVoodooStandaloneGames");
                if (_dgVoodooVersionOverride.Count > 0) s["DgVoodooVersionOverride"] = JsonSerializer.Serialize(_dgVoodooVersionOverride);
                else s.Remove("DgVoodooVersionOverride");
                s["OsDeployDlssEnabler"] = JsonSerializer.Serialize(_osDeployDlssEnabler.ToList());
                s["OsDilatedMotionVectorsOff"] = JsonSerializer.Serialize(_osDilatedMotionVectorsOff.ToList());
                s["OsFsrCrashFix"] = JsonSerializer.Serialize(_osFsrCrashFix);
                s["OsFgInput"] = JsonSerializer.Serialize(_osFgInput);
                s["OsIniEdits"] = JsonSerializer.Serialize(_osIniEdits);
                s["OsIniProfile"] = JsonSerializer.Serialize(_osIniProfile);
                s["OsFgOutput"] = JsonSerializer.Serialize(_osFgOutput);
                s["OsFgNvngxReplacement"] = JsonSerializer.Serialize(_osFgNvngxReplacement);
                s["OsFsrFgSwapchain"] = JsonSerializer.Serialize(_osFsrFgSwapchain.ToList());
                s["OsUpscalerPlugin"] = JsonSerializer.Serialize(_osUpscalerPlugin.ToList());
                if (_osStreamlineVersion.Count > 0) s["OsStreamlineVersion"] = JsonSerializer.Serialize(_osStreamlineVersion);
                else s.Remove("OsStreamlineVersion");
                if (_osNrRuntime.Count > 0) s["OsNrRuntime"] = JsonSerializer.Serialize(_osNrRuntime);
                else s.Remove("OsNrRuntime");
                if (_ualInstalledAs.Count > 0) s["UalInstalledAs"] = JsonSerializer.Serialize(_ualInstalledAs);
                else s.Remove("UalInstalledAs");
                if (_deInstalledAs.Count > 0) s["DeInstalledAs"] = JsonSerializer.Serialize(_deInstalledAs);
                else s.Remove("DeInstalledAs");
                if (_sfAutoConfigEnabled.Count > 0) s["SfAutoConfigEnabled"] = JsonSerializer.Serialize(_sfAutoConfigEnabled.ToList());
                else s.Remove("SfAutoConfigEnabled");
                if (_dlssNrCostScalerEnabled.Count > 0) s["DlssNrCostScalerEnabled"] = JsonSerializer.Serialize(_dlssNrCostScalerEnabled.ToList());
                else s.Remove("DlssNrCostScalerEnabled");
                if (_sfZzzMode.Count > 0) s["SfZzzMode"] = JsonSerializer.Serialize(_sfZzzMode.ToList());
                else s.Remove("SfZzzMode");
                if (_nrFoveated.Count > 0) s["NrFoveated"] = JsonSerializer.Serialize(_nrFoveated.ToList());
                else s.Remove("NrFoveated");
                if (_overlayDisabledGames.Count > 0) s["OverlayDisabledGames"] = JsonSerializer.Serialize(_overlayDisabledGames.ToList());
                else s.Remove("OverlayDisabledGames");
                if (_rtx40MfgInstalledAs.Count > 0) s["Rtx40MfgInstalledAs"] = JsonSerializer.Serialize(_rtx40MfgInstalledAs);
                else s.Remove("Rtx40MfgInstalledAs");
                if (_dlssg2030InstalledAs.Count > 0) s["Dlssg2030InstalledAs"] = JsonSerializer.Serialize(_dlssg2030InstalledAs);
                else s.Remove("Dlssg2030InstalledAs");
                s.Remove("Dlssg2030GpuGen"); // removed setting: 20/30 FG Unlock now picks the GPU path itself
                if (_bfiPresenterInstalledAs.Count > 0) s["BfiPresenterInstalledAs"] = JsonSerializer.Serialize(_bfiPresenterInstalledAs);
                else s.Remove("BfiPresenterInstalledAs");
                if (_hdrBridgeInstalledAs.Count > 0) s["HdrBridgeInstalledAs"] = JsonSerializer.Serialize(_hdrBridgeInstalledAs);
                else s.Remove("HdrBridgeInstalledAs");
                if (_rtxEncoreInstalledAs.Count > 0) s["RtxEncoreInstalledAs"] = JsonSerializer.Serialize(_rtxEncoreInstalledAs);
                else s.Remove("RtxEncoreInstalledAs");
                if (_rtxEncoreNrDllDeployed.Count > 0) s["RtxEncoreNrDllDeployed"] = JsonSerializer.Serialize(_rtxEncoreNrDllDeployed.ToList());
                else s.Remove("RtxEncoreNrDllDeployed");
                s.Remove("Rtx40MfgInstalled"); // remove legacy key
                s.Remove("SfAutoConfigDisabled"); // legacy — no longer written
                s.Remove("ViewLayout"); // legacy — Compact view was removed, nothing reads it
                s["FilterMode"]          = filterMode;
                s["CustomFilters"]       = JsonSerializer.Serialize(customFilters);
                }, "GameNameService.SaveNameMappings");
            }
            catch (InvalidOperationException ex) when (attempt < attempts - 1)
            {
                CrashReporter.Log($"[GameNameService.SaveNameMappings] Retry {attempt + 1} — {ex.Message}");
                Thread.Sleep(20 * (attempt + 1)); // let the change that got in the way finish
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[GameNameService.SaveNameMappings] Failed to save settings — {ex.Message}");
                return false;
            }
        }
        return false;
    }

    // ── Name mapping CRUD ─────────────────────────────────────────────────────

    public void AddNameMapping(string detectedName, string wikiKey)
    {
        if (string.IsNullOrWhiteSpace(detectedName) || string.IsNullOrWhiteSpace(wikiKey)) return;
        _nameMappings[detectedName] = wikiKey;
        // User explicitly set this — remove manifest-origin mark so it persists to settings
        _manifestNameMappingKeys.Remove(detectedName);
    }

    public string? GetNameMapping(string detectedName)
    {
        if (string.IsNullOrWhiteSpace(detectedName)) return null;
        if (_nameMappings.TryGetValue(detectedName, out var v)) return v;
        var norm = _gameDetectionService.NormalizeName(detectedName);
        foreach (var kv in _nameMappings)
            if (_gameDetectionService.NormalizeName(kv.Key) == norm) return kv.Value;
        return null;
    }

    /// <summary>Returns the user-set name mapping only (excludes manifest-injected mappings).</summary>
    public string? GetUserNameMapping(string detectedName)
    {
        if (string.IsNullOrWhiteSpace(detectedName)) return null;
        if (_manifestNameMappingKeys.Contains(detectedName)) return null;
        if (_nameMappings.TryGetValue(detectedName, out var v)) return v;
        var norm = _gameDetectionService.NormalizeName(detectedName);
        foreach (var kv in _nameMappings)
        {
            if (_gameDetectionService.NormalizeName(kv.Key) == norm)
                return _manifestNameMappingKeys.Contains(kv.Key) ? null : kv.Value;
        }
        return null;
    }

    /// <summary>Marks a name mapping key as manifest-origin (not user-set).</summary>
    public void MarkManifestNameMapping(string key) => _manifestNameMappingKeys.Add(key);

    public void RemoveNameMapping(string detectedName)
    {
        if (string.IsNullOrWhiteSpace(detectedName)) return;
        // Don't remove manifest-origin mappings — they're managed remotely
        if (_manifestNameMappingKeys.Contains(detectedName)) return;
        _nameMappings.Remove(detectedName);
        var norm = _gameDetectionService.NormalizeName(detectedName);
        var toRemove = _nameMappings.Keys
            .Where(k => !_manifestNameMappingKeys.Contains(k) && _gameDetectionService.NormalizeName(k) == norm).ToList();
        foreach (var k in toRemove) _nameMappings.Remove(k);
    }

    // ── Game renames ──────────────────────────────────────────────────────────

    /// <summary>
    /// Renames a game everywhere: card, detected game, all settings HashSets/Dicts,
    /// persisted install records, and library file. With <paramref name="store"/> it renames that store's
    /// copy; another store's copy of the same game keeps its name and settings.
    /// </summary>
    public void RenameGame(string oldName, string newName,
        List<GameCardViewModel> allCards,
        List<DetectedGame> manualGames,
        IDllOverrideService dllOverrideService,
        string? store = null)
    {
        if (string.IsNullOrWhiteSpace(oldName) || string.IsNullOrWhiteSpace(newName)) return;
        if (oldName.Equals(newName, StringComparison.OrdinalIgnoreCase)) return;

        var card = FindCardToRename(allCards, oldName, store);
        var others = allCards.Where(c => !ReferenceEquals(c, card)
            && c.GameName.Equals(oldName, StringComparison.OrdinalIgnoreCase)).ToList();
        var rename = new GameRename(oldName, newName, card == null ? store : card.Source ?? "",
            OtherCopy: others.Count > 0,
            SameStoreCopy: card != null && others.Any(c => (c.Source ?? "").Equals(card.Source ?? "", StringComparison.OrdinalIgnoreCase)));
        CrashReporter.Log($"[GameNameService.RenameGame] '{oldName}' → '{newName}' (store '{rename.Store ?? "any"}', other copies: {others.Count})");

        if (card != null)
        {
            SaveGameRename(card, oldName, newName);
            card.GameName = newName;
            if (card.DetectedGame != null)
                card.DetectedGame.Name = newName;
        }

        // Migrate composite-keyed HashSets (independent per store)
        rename.MoveKeys(_hiddenGames);
        rename.MoveKeys(_favouriteGames);
        _collections.MigrateGameRename(rename);
        _displayModes.MigrateGameRename(rename);
        _tunePresets.MigrateGameRename(rename);
        GameJournalStore.MigrateGameRename(rename); // overlay notes and playtime
        PlaySessionStore.MigrateGameRename(rename);
        GameChangeLog.MigrateGameRename(rename);
        rename.MoveKeys(_removedGames);
        rename.MoveKeys(_updateAllExcludedReShade);
        rename.MoveKeys(_updateAllExcludedRenoDx);
        rename.MoveKeys(_updateAllExcludedUl);
        rename.MoveKeys(_updateAllExcludedDc);
        rename.MoveKeys(_updateAllExcludedOs);
        rename.MoveKeys(_updateAllExcludedRef);
        rename.MoveKeys(_updateAllExcludedLuma);
        rename.MoveKeys(_lumaEnabledGames);
        rename.MoveKeys(_lumaDisabledGames);
        rename.MoveKeys(_normalReShadeGames);
        rename.MoveKeys(_manifestNoAddonApplied);
        rename.MoveKeys(_rsIniLockedGames);
        rename.MoveKeys(_rsAsiGames);
        rename.MoveKeys(_osDeployStreamline);
        rename.MoveKeys(_dgVoodooStandaloneGames);
        rename.MoveKeys(_dgVoodooVersionOverride);
        rename.MoveKeys(_osDeployDlssEnabler);
        rename.MoveKeys(_osDilatedMotionVectorsOff);
        rename.MoveKeys(_osFsrCrashFix);
        rename.MoveKeys(_osFgInput);
        rename.MoveKeys(_osIniEdits);
        rename.MoveKeys(_osIniProfile);
        rename.MoveKeys(_osFgOutput);
        rename.MoveKeys(_osFgNvngxReplacement);
        rename.MoveKeys(_osFsrFgSwapchain);
        rename.MoveKeys(_osUpscalerPlugin);
        rename.MoveKeys(_osStreamlineVersion);
        rename.MoveKeys(_osNrRuntime);
        rename.MoveKeys(_ualInstalledAs);
        rename.MoveKeys(_deInstalledAs);
        rename.MoveKeys(_sfAutoConfigEnabled);
        rename.MoveKeys(_dlssNrCostScalerEnabled);
        rename.MoveKeys(_sfZzzMode);
        rename.MoveKeys(_nrFoveated);
        rename.MoveKeys(_overlayDisabledGames);
        rename.MoveKeys(_rtx40MfgInstalledAs);
        rename.MoveKeys(_dlssg2030InstalledAs);
        rename.MoveKeys(_bfiPresenterInstalledAs);
        rename.MoveKeys(_hdrBridgeInstalledAs);
        rename.MoveKeys(_rtxEncoreInstalledAs);
        rename.MoveKeys(_rtxEncoreNrDllDeployed);

        // Migrate name-only HashSets (shared across stores)
        rename.MoveName(_wikiExclusions);
        rename.MoveName(_ueExtendedGames);
        rename.MoveName(_ueExtendedOptOutGames);
        rename.MoveName(_rtxHdrGames);
        rename.MoveName(_autoHdrGames);
        rename.MoveName(_lumaTaaEnabled);
        rename.MoveName(_autoHdrStrengths);

        // Migrate composite-keyed Dictionaries (independent per store)
        rename.MoveKeys(_perGameShaderMode);
        rename.MoveKeys(_perGameShaderSelection);
        rename.MoveKeys(_perGameAddonMode);
        rename.MoveKeys(_perGameAddonSelection);
        rename.MoveKeys(_folderOverrides);
        rename.MoveKeys(_vulkanRenderingPaths);
        rename.MoveKeys(_bitnessOverrides);
        rename.MoveKeys(_apiOverrides);
        rename.MoveKeys(_reShadeChannelOverrides);
        rename.MoveKeys(_dxvkVariantOverrides);
        rename.MoveKeys(_liliumPresetOverrides);
        rename.MoveKeys(_customReShadeSelection);
        rename.MoveKeys(_osVariantOverrides);
        rename.MoveKeys(_osNightlyBuild);
        rename.MoveKeys(_ulPinnedVersion);
        rename.MoveKeys(_screenshotFolderOverrides);
        rename.MoveKeys(_gammaOverrides);
        rename.MoveKeys(_ulMajorChoice);
        rename.MoveKeys(_rtxEncoreKeepGameIntel);
        rename.MoveKeys(_nrMethodOverrides);
        rename.MoveKeys(_upliftLaunchpad);
        rename.MoveKeys(_vramEvictAddonOverrides);
        rename.MoveKeys(_nrAddonVersion);
        rename.MoveKeys(_nrDllVersion);
        rename.MoveKeys(_nrNexusSrVersion);
        rename.MoveKeys(_nrPackVersion);
        // These four are name-only (not per-store) — use name-only migration
        rename.MoveName(_hdrToggleOverrides);
        rename.MoveName(_resToggleOverrides);
        rename.MoveName(_displayLayoutOverrides);
        rename.MoveName(_launchExeOverrides);
        rename.MoveName(_launchArgsOverrides);
        rename.MoveName(_engineVersionOverrides);

        // Migrate name-only Dictionaries (shared across stores)
        rename.MoveName(_nameMappings);

        // Migrate DLL override config
        dllOverrideService.MigrateOverride(rename);

        // Migrate manual games list
        var manualGame = card is { IsManuallyAdded: false } ? null : manualGames.FirstOrDefault(g =>
            g.Name.Equals(oldName, StringComparison.OrdinalIgnoreCase));
        if (manualGame != null)
            manualGame.Name = newName;

        // Update persisted install records (RenoDX mod)
        if (card?.InstalledRecord != null)
        {
            _installer.RemoveRecord(card.InstalledRecord);
            card.InstalledRecord.GameName = newName;
            _installer.SaveRecordPublic(card.InstalledRecord);
        }

        // Update persisted aux records (ReShade)
        if (card?.RsRecord != null)
        {
            _auxInstaller.RemoveRecord(card.RsRecord);
            card.RsRecord.GameName = newName;
            _auxInstaller.SaveAuxRecord(card.RsRecord);
        }

        // Every other aux record (OptiScaler, Display Commander, ASI Loader...). Only this copy's folder
        // when the same game is still listed under the old name from another store.
        string? recordPath = rename.OtherCopy ? card?.InstallPath : null;
        _auxInstaller.RenameRecords(oldName, newName, recordPath);

        // Update persisted Luma record
        if (card?.LumaRecord != null)
        {
            _lumaService.RemoveLumaRecord(card.LumaRecord.GameName, card.LumaRecord.InstallPath);
            card.LumaRecord.GameName = newName;
            _lumaService.SaveLumaRecord(card.LumaRecord);
        }

        card?.NotifyAll();
    }

    /// <summary>
    /// Remembers the new name under every folder this copy can be reported with. ApplyGameRenames compares with the
    /// store's folder: that's the detected game's, not the card's, which can be a subfolder of it (Binaries\Win64) —
    /// a rename saved only there was lost at the next scan. With a picked install folder it's the saved original.
    /// </summary>
    internal void SaveGameRename(GameCardViewModel card, string oldName, string newName)
    {
        var folders = new List<string>();
        bool renamedBefore = false;
        void Save(string? folder)
        {
            if (string.IsNullOrEmpty(folder)) return;
            var key = folder.TrimEnd(Path.DirectorySeparatorChar);
            if (folders.Contains(key, StringComparer.OrdinalIgnoreCase)) return; // this rename just saved it
            renamedBefore |= _gameRenames.ContainsKey(key);
            _gameRenames[key] = newName;
            folders.Add(key);
        }
        Save(card.InstallPath);
        Save(card.DetectedGame?.InstallPath);
        if (_folderOverrides.TryGetValue(GameKey.FromCard(oldName, card.Source).ToKey(), out var stored)
            || _folderOverrides.TryGetValue(oldName, out stored)) // legacy key without a store
        {
            var parts = stored.Split('|');
            Save(parts.Length > 1 ? parts[1] : null);
        }
        if (!card.IsManuallyAdded) SaveRenameOrigin(card.Source ?? "", oldName, newName, folders, renamedBefore);
    }

    private void SaveRenameOrigin(string store, string oldName, string newName, List<string> folders, bool renamedBefore)
    {
        if (folders.Count == 0) return;
        var known = _renameOrigins.FirstOrDefault(o => o.Store.Equals(store, StringComparison.OrdinalIgnoreCase)
            && o.Folders.Any(f => folders.Any(x => SameFolder(x, f))));
        if (known != null)
        {
            // Renamed again, or back to the store's name
            known.NewName = newName;
            known.Folders = folders;
            return;
        }
        // Renamed earlier without the store's name being saved: the last scan may have seen it, else it isn't known
        var storeName = _originalDetectedNames.TryGetValue(oldName, out var detected) ? detected : renamedBefore ? null : oldName;
        if (!string.IsNullOrEmpty(storeName))
            _renameOrigins.Add(new RenameOrigin { StoreName = storeName, Store = store, NewName = newName, Folders = folders });
    }

    /// <summary>The card a rename is about: the copy from <paramref name="store"/>, or the first with the name when no store is given.</summary>
    internal static GameCardViewModel? FindCardToRename(IEnumerable<GameCardViewModel> cards, string name, string? store) =>
        cards.FirstOrDefault(c => c.GameName.Equals(name, StringComparison.OrdinalIgnoreCase)
            && (store == null || (c.Source ?? "").Equals(store, StringComparison.OrdinalIgnoreCase)));

    public string? GetOriginalStoreName(string currentName)
    {
        if (_originalDetectedNames.TryGetValue(currentName, out var orig))
            return orig;
        return null;
    }

    public void RemoveGameRename(string gameName, List<GameCardViewModel> allCards)
    {
        var card = allCards.FirstOrDefault(c =>
            c.GameName.Equals(gameName, StringComparison.OrdinalIgnoreCase));
        if (card == null) return;

        var keysToRemove = _gameRenames
            .Where(kv => kv.Value.Equals(gameName, StringComparison.OrdinalIgnoreCase))
            .Select(kv => kv.Key).ToList();
        foreach (var k in keysToRemove)
            _gameRenames.Remove(k);
        _renameOrigins.RemoveAll(o => o.NewName.Equals(gameName, StringComparison.OrdinalIgnoreCase));
    }

    // ── Apply methods ─────────────────────────────────────────────────────────

    public int ApplyGameRenames(List<DetectedGame> games, bool fromStoreScan = false)
    {
        if (_gameRenames.Count == 0) return 0;
        int moved = fromStoreScan ? FollowMovedRenames(games) : 0;
        foreach (var g in games)
        {
            var key = g.InstallPath.TrimEnd(Path.DirectorySeparatorChar);
            if (_gameRenames.TryGetValue(key, out var newName))
            {
                if (!g.Name.Equals(newName, StringComparison.OrdinalIgnoreCase))
                    _originalDetectedNames[newName] = g.Name;
                g.Name = newName;
            }
        }
        return moved;
    }

    /// <summary>
    /// A renamed game whose store moved it (Steam: Move install folder) is reported under its store name in a folder
    /// without a rename: the rename is saved for the new folder too. Only when exactly one rename fits, and its old
    /// folders are gone from the scan and hold no game any more (mod files can stay behind). Returns how many moved.
    /// </summary>
    private int FollowMovedRenames(List<DetectedGame> scanned)
    {
        int moved = 0;
        foreach (var g in scanned)
        {
            if (string.IsNullOrEmpty(g.InstallPath)) continue;
            var key = g.InstallPath.TrimEnd(Path.DirectorySeparatorChar);
            if (_gameRenames.ContainsKey(key)) continue;
            var fits = _renameOrigins.Where(o => o.StoreName.Equals(g.Name, StringComparison.OrdinalIgnoreCase)
                && o.Store.Equals(g.Source ?? "", StringComparison.OrdinalIgnoreCase)).ToList();
            if (fits.Count != 1 || fits[0].NewName.Equals(g.Name, StringComparison.OrdinalIgnoreCase)) continue;
            var origin = fits[0];
            if (origin.Folders.Any(f => scanned.Any(s => SameFolder(s.InstallPath ?? "", f)) || StillHoldsGame(f))) continue;

            CrashReporter.Log($"[GameNameService.FollowMovedRenames] '{g.Name}' ({g.Source}) moved from '{string.Join("', '", origin.Folders)}' to '{key}' — still named '{origin.NewName}'");
            _gameRenames[key] = origin.NewName;
            origin.Folders = new List<string> { key };
            moved++;
        }
        return moved;
    }

    /// <summary>
    /// True when a game exe is left anywhere in the folder, or it can't be read. A store leaves files it didn't install
    /// (ReShade, add-ons, ini files) behind when it moves a game.
    /// </summary>
    internal static bool StillHoldsGame(string folder)
    {
        if (!Directory.Exists(folder)) return false;
        try
        {
            var everywhere = new EnumerationOptions
            {
                RecurseSubdirectories = true, IgnoreInaccessible = false, AttributesToSkip = FileAttributes.ReparsePoint,
            };
            return Directory.EnumerateFiles(folder, "*.exe", everywhere).Any(f => !CustomGameExeScorer.IsNeverGameExe(f));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[GameNameService.StillHoldsGame] Couldn't read '{folder}' — {ex.Message}");
            return true;
        }
    }

    public int ApplyFolderOverrides(List<DetectedGame> games, bool fromStoreScan = false)
    {
        if (_folderOverrides.Count == 0) return 0;
        int corrected = 0;
        foreach (var g in games)
        {
            // Try composite key first (name|store), fall back to name-only for legacy entries
            var compositeKey = Models.GameKey.From(g.Name, g.Source ?? "").ToKey();
            var key = compositeKey;
            if (!_folderOverrides.TryGetValue(compositeKey, out var stored)
                && _folderOverrides.TryGetValue(g.Name, out stored))
                key = g.Name;

            if (stored != null)
            {
                var parts = stored.Split('|');
                var overridePath = parts[0];
                if (string.IsNullOrEmpty(overridePath)) continue;

                // A fresh store scan still has the store's own folder here (cached games already carry the
                // override). That is the folder Reset install folder must go back to: the saved original
                // could be a folder picked earlier (pick, reset, pick again kept copying it forward).
                if (fromStoreScan && !string.IsNullOrEmpty(g.InstallPath)
                    && !SameFolder(g.InstallPath, overridePath)
                    && (parts.Length < 2 || !SameFolder(parts[1], g.InstallPath)))
                {
                    CrashReporter.Log($"[GameNameService.ApplyFolderOverrides] '{key}': detected folder is '{g.InstallPath}' — "
                        + $"Reset install folder now goes back there (was '{(parts.Length > 1 ? parts[1] : "")}')");
                    _folderOverrides[key] = $"{overridePath}|{g.InstallPath}";
                    corrected++;
                }
                g.InstallPath = overridePath;
            }
        }
        return corrected;
    }

    private static bool SameFolder(string a, string b) =>
        string.Equals(a.Replace('/', '\\').TrimEnd('\\'), b.Replace('/', '\\').TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
}
