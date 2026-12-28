using RenoDXCommander.Models;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander.Services;

/// <summary>
/// Defines the contract for game name mappings, renames, wiki exclusions,
/// and settings persistence. Manages all game-name-keyed data stores.
/// </summary>
public interface IGameNameService
{
    // ── Public accessors ──────────────────────────────────────────────────────

    /// <summary>Maps detected game names to wiki keys.</summary>
    Dictionary<string, string> NameMappings { get; }

    /// <summary>Maps install-path keys to renamed game names.</summary>
    Dictionary<string, string> GameRenames { get; }

    /// <summary>Games excluded from wiki lookups.</summary>
    HashSet<string> WikiExclusions { get; }

    /// <summary>Games hidden from the main game list.</summary>
    HashSet<string> HiddenGames { get; }

    /// <summary>Games marked as favourites.</summary>
    HashSet<string> FavouriteGames { get; }

    /// <summary>The user's game collections ("GameName|Store" keys) and the active one.</summary>
    GameCollectionStore Collections { get; }

    /// <summary>Display modes (Monitor / TV / ...): the modes, the default swap list and each game's state ("GameName|Store").</summary>
    DisplayModeStore DisplayModes { get; }
    TunePresetStore TunePresets { get; }

    /// <summary>Games removed from RHI ("GameName|Store"); left out of the game list until restored.</summary>
    HashSet<string> RemovedGames { get; }

    /// <summary>Custom game folders scanned for non-store games (absolute, normalized paths). Global, not per game.</summary>
    IReadOnlyList<string> CustomGameFolders { get; }

    /// <summary>Candidate folders from the custom folder scan the user chose to ignore (normalized, case-insensitive).</summary>
    IReadOnlySet<string> IgnoredCustomGameFolders { get; }

    /// <summary>Replaces the custom game folder list. Call SaveNameMappings afterwards.</summary>
    void SetCustomGameFolders(IEnumerable<string> folders);

    /// <summary>Adds candidate folders to the ignored set. Call SaveNameMappings afterwards.</summary>
    void AddIgnoredCustomGameFolders(IEnumerable<string> folders);

    /// <summary>Forgets every ignored candidate folder. Call SaveNameMappings afterwards.</summary>
    void ClearIgnoredCustomGameFolders();

    /// <summary>Games with UE extended mode enabled.</summary>
    HashSet<string> UeExtendedGames { get; }

    /// <summary>Games where the user has explicitly opted out of UE-Extended.</summary>
    HashSet<string> UeExtendedOptOutGames { get; }

    /// <summary>Games excluded from batch ReShade updates.</summary>
    HashSet<string> UpdateAllExcludedReShade { get; }

    /// <summary>Games excluded from batch RenoDX updates.</summary>
    HashSet<string> UpdateAllExcludedRenoDx { get; }

    /// <summary>Games excluded from batch ReLimiter updates.</summary>
    HashSet<string> UpdateAllExcludedUl { get; }

    /// <summary>Games excluded from batch Display Commander updates.</summary>
    HashSet<string> UpdateAllExcludedDc { get; }

    /// <summary>Games excluded from batch OptiScaler updates.</summary>
    HashSet<string> UpdateAllExcludedOs { get; }

    /// <summary>Games excluded from batch RE Framework updates.</summary>
    HashSet<string> UpdateAllExcludedRef { get; }

    /// <summary>Games excluded from batch Luma updates.</summary>
    HashSet<string> UpdateAllExcludedLuma { get; }

    /// <summary>Per-game shader mode settings.</summary>
    Dictionary<string, string> PerGameShaderMode { get; }

    /// <summary>Per-game shader pack selections for Select mode. Key = game name, Value = list of selected pack IDs.</summary>
    Dictionary<string, List<string>> PerGameShaderSelection { get; }

    /// <summary>Per-game addon mode settings. Key = game name, Value = "Global" or "Select".</summary>
    Dictionary<string, string> PerGameAddonMode { get; }

    /// <summary>Per-game addon selections for Select mode. Key = game name, Value = list of selected addon PackageNames.</summary>
    Dictionary<string, List<string>> PerGameAddonSelection { get; }

    /// <summary>Games with Luma explicitly enabled.</summary>
    HashSet<string> LumaEnabledGames { get; }

    /// <summary>Games with Luma explicitly disabled.</summary>
    HashSet<string> LumaDisabledGames { get; }

    /// <summary>Games where Luma TAA Engine.ini settings are deployed.</summary>
    HashSet<string> LumaTaaEnabled { get; }

    /// <summary>Games configured to use normal (non-addon) ReShade.</summary>
    HashSet<string> NormalReShadeGames { get; }

    /// <summary>Games the manifest's noAddonReShadeGames default was applied to (once each).</summary>
    HashSet<string> ManifestNoAddonApplied { get; }

    /// <summary>Games where reshade.ini auto-update is locked. Composite-keyed "GameName|Store".</summary>
    HashSet<string> RsIniLockedGames { get; }

    /// <summary>Games where ReShade is installed as ReShade64.asi / ReShade32.asi (loaded by an ASI loader). Composite-keyed "GameName|Store".</summary>
    HashSet<string> RsAsiGames { get; }

    /// <summary>Per-game install folder overrides.</summary>
    Dictionary<string, string> FolderOverrides { get; }

    /// <summary>Per-game Vulkan rendering path preferences. Key = game name, Value = "DirectX" or "Vulkan".</summary>
    Dictionary<string, string> VulkanRenderingPaths { get; }

    /// <summary>Per-game bitness overrides. Key = game name, Value = "32" or "64". Absent = auto-detect.</summary>
    Dictionary<string, string> BitnessOverrides { get; }

    /// <summary>Per-game API overrides. Key = game name, Value = list of GraphicsApiType names that are ON. Absent = auto-detect.</summary>
    Dictionary<string, List<string>> ApiOverrides { get; }

    /// <summary>Per-game ReShade channel overrides. Key = game name, Value = "Stable" or "Nightly". Absent = use global default.</summary>
    Dictionary<string, string> ReShadeChannelOverrides { get; }

    /// <summary>Per-game DXVK variant overrides. Key = game name, Value = "Development", "Stable", or "LiliumHdr". Absent = use global default.</summary>
    Dictionary<string, string> DxvkVariantOverrides { get; }

    /// <summary>Per-game Lilium HDR DXVK preset index. 0=Safest (default), 5=Experimental. Absent = 0.</summary>
    Dictionary<string, int> LiliumPresetOverrides { get; }

    /// <summary>Per-game OptiScaler variant override. Key = "GameName|Store", Value = "Stable", "Nightly", or "DlssNr".</summary>
    Dictionary<string, string> OsVariantOverrides { get; }
    /// <summary>Per-game pinned nightly build date. Key = "GameName|Store", Value = date string e.g. "20261008". Absent = "Latest".</summary>
    Dictionary<string, string> OsNightlyBuild { get; }
    /// <summary>Per-game pinned ReLimiter version. Key = "GameName|Store", Value = release tag. Absent = Latest.</summary>
    Dictionary<string, string> UlPinnedVersion { get; }
    /// <summary>Per-game custom screenshot folder. Key = "GameName|Store", Value = folder path. Absent = ReShade's folder.</summary>
    Dictionary<string, string> GammaOverrides { get; }
    Dictionary<string, string> ScreenshotFolderOverrides { get; }
    /// <summary>Per-game ReLimiter major version choice ("3" / "4"). Absent = Automatic.</summary>
    Dictionary<string, string> UlMajorChoice { get; }
    /// <summary>Per-game NR runtime version override. Key = "GameName|Store", Value e.g. "310.8.2". Absent = default.</summary>
    Dictionary<string, string> OsNrRuntime { get; }

    /// <summary>Per-game Neural Rendering method override. Key = "GameName|Store", Value = "DLSS5Tool", "DLSS5ToolBridge", "ShortFuse", or "Feeder". Absent = auto-detect.</summary>
    Dictionary<string, string> NrMethodOverrides { get; }

    /// <summary>Per-game GITC Uplift iMMERSE Launchpad choice. Key = "GameName|Store". Absent = default (on in games without DLSS).</summary>
    Dictionary<string, bool> UpliftLaunchpad { get; }
    /// <summary>Per-game VRAM Evict ReShade add-on override (for Game Suspend). Key = "GameName|Store". Absent = use global.</summary>
    Dictionary<string, bool> VramEvictAddonOverrides { get; }
    Dictionary<string, bool> RtxEncoreKeepGameIntel { get; }

    /// <summary>Per-game NR addon version override. Key = "GameName|Store", Value = version string e.g. "5.2.1". Absent = use latest.</summary>
    Dictionary<string, string> NrAddonVersion { get; }

    /// <summary>Per-game NR DLL version override.</summary>
    Dictionary<string, string> NrDllVersion { get; }

    /// <summary>NR Nexus private SR version: absent = bundled, Latest or a pinned version.</summary>
    Dictionary<string, string> NrNexusSrVersion { get; }

    /// <summary>Per-game NR pack (Feeder/Bridge) version override. Key = "GameName|Store", Value = version tag. Absent = use latest.</summary>
    Dictionary<string, string> NrPackVersion { get; }

    /// <summary>Per-game HDR auto-toggle overrides. "On" or "Off". Absent = use global.</summary>
    Dictionary<string, string> HdrToggleOverrides { get; }

    /// <summary>Per-game Resolution auto-toggle overrides. "On" or "Off". Absent = use global.</summary>
    Dictionary<string, string> ResToggleOverrides { get; }

    /// <summary>Per-game display layout on launch (DisplayLayoutService values). Absent = use Settings.</summary>
    Dictionary<string, string> DisplayLayoutOverrides { get; }

    /// <summary>Per-game launch executable overrides. Key = game name, Value = absolute exe path.</summary>
    Dictionary<string, string> LaunchExeOverrides { get; }

    /// <summary>Per-game launch arguments. Key = game name, Value = arguments string.</summary>
    Dictionary<string, string> LaunchArgsOverrides { get; }

    /// <summary>Per-game engine version overrides. Key = game name, Value = engine hint string. Only applied when auto-detection fails to determine version.</summary>
    Dictionary<string, string> EngineVersionOverrides { get; }

    /// <summary>Per-game custom ReShade DLL selection. Key = game name, Value = DLL filename (not full path). The DLL resides in Custom\ReShade\ folder.</summary>
    Dictionary<string, string> CustomReShadeSelection { get; }

    /// <summary>Maps current (renamed) game name to original store-detected name.</summary>
    Dictionary<string, string> OriginalDetectedNames { get; }

    /// <summary>Games with RTX HDR enabled via NVIDIA driver profile.</summary>
    HashSet<string> RtxHdrGames { get; }

    /// <summary>Games with Windows Auto HDR forced via registry. Name-only.</summary>
    HashSet<string> AutoHdrGames { get; }

    /// <summary>Per-game AutoHDRStrength (0–100). Name-only key.</summary>
    Dictionary<string, int> AutoHdrStrengths { get; }

    /// <summary>Games where Streamline should be deployed to the OptiScaler subfolder. Composite-keyed "GameName|Store".</summary>
    HashSet<string> OsDeployStreamline { get; }

    /// <summary>Games where dgVoodoo2 has been standalone-installed via the Extras panel. Composite-keyed "GameName|Store".</summary>
    HashSet<string> DgVoodooStandaloneGames { get; }

    /// <summary>Per-game dgVoodoo2 version override. Key = "GameName|Store", Value = version string. Absent = use latest.</summary>
    Dictionary<string, string> DgVoodooVersionOverride { get; }

    /// <summary>Games where DLSS Enabler should be deployed to the OptiScaler subfolder. Composite-keyed "GameName|Store".</summary>
    HashSet<string> OsDeployDlssEnabler { get; }

    /// <summary>Games where Dilated Motion Vectors are set to Off in Engine.ini. Composite-keyed "GameName|Store".</summary>
    HashSet<string> OsDilatedMotionVectorsOff { get; }

    /// <summary>FSR crash fix level per game. Value = "FSR2", "FSR3", or "FSR3.1". Absent = None.</summary>
    Dictionary<string, string> OsFsrCrashFix { get; }

    /// <summary>Per-game FG Input override. Key = "GameName|Store", Value = INI string. Absent = "auto".</summary>
    Dictionary<string, string> OsFgInput { get; }

    /// <summary>Per-game OptiScaler.ini edits (All Settings). Key = "GameName|Store", value = "Section|Key" → value.</summary>
    Dictionary<string, Dictionary<string, string>> OsIniEdits { get; }

    /// <summary>Per-game saved OptiScaler.ini name (OsIniLibrary). Key = "GameName|Store".</summary>
    Dictionary<string, string> OsIniProfile { get; }

    /// <summary>Per-game FG Output override. Key = "GameName|Store", Value = INI string. Absent = "auto".</summary>
    Dictionary<string, string> OsFgOutput { get; }

    /// <summary>Per-game FG Nvngx Replacement. Key = "GameName|Store", Value = INI string. Absent = "None".</summary>
    Dictionary<string, string> OsFgNvngxReplacement { get; }

    /// <summary>Games where FSR-FG swapchain override is enabled. Composite-keyed "GameName|Store".</summary>
    HashSet<string> OsFsrFgSwapchain { get; }

    /// <summary>Games where upscaler plugin is enabled via Engine.ini. Composite-keyed "GameName|Store".</summary>
    HashSet<string> OsUpscalerPlugin { get; }

    /// <summary>Per-game Streamline version override. Key = "GameName|Store", Value = version string. Absent = use default.</summary>
    Dictionary<string, string> OsStreamlineVersion { get; }
    /// <summary>Per-game UAL installed DLL name. Composite-keyed "GameName|Store".</summary>
    Dictionary<string, string> UalInstalledAs { get; }
    /// <summary>Per-game standalone DLSS Enabler installed DLL name. Composite-keyed "GameName|Store".</summary>
    Dictionary<string, string> DeInstalledAs { get; }
    /// <summary>Legacy — games where ShortFuse auto-config was disabled. Kept for migration only.</summary>
    /// <summary>Games where ShortFuse auto-config is explicitly enabled. Absent = disabled.</summary>
    HashSet<string> SfAutoConfigEnabled { get; }
    HashSet<string> DlssNrCostScalerEnabled { get; }
    /// <summary>Games where the ShortFuse addon is deployed as zzz_renodx-dlss.addon64. Composite-keyed.</summary>
    HashSet<string> SfZzzMode { get; }
    /// <summary>Games set to the Foveated build of the DLSS5 Tool. Composite-keyed.</summary>
    HashSet<string> NrFoveated { get; }
    /// <summary>Games with the RHI overlay switched off. Composite-keyed.</summary>
    HashSet<string> OverlayDisabledGames { get; }
    /// <summary>Per-game RTX 40 MFG installed DLL name. Key = "GameName|Store", Value = DLL filename (e.g. "version.dll").</summary>
    Dictionary<string, string> Rtx40MfgInstalledAs { get; }
    /// <summary>Per-game 20/30 FG Unlock installed DLL name. Key = "GameName|Store", Value = DLL filename.</summary>
    Dictionary<string, string> Dlssg2030InstalledAs { get; }
    Dictionary<string, string> BfiPresenterInstalledAs { get; }
    Dictionary<string, string> HdrBridgeInstalledAs { get; }

    /// <summary>Per-game RTX Encore installed DLL name. Composite-keyed "GameName|Store".</summary>
    Dictionary<string, string> RtxEncoreInstalledAs { get; }
    /// <summary>Games where RTX Encore has deployed nvngx_dlssnr.dll. Composite-keyed "GameName|Store".</summary>
    HashSet<string> RtxEncoreNrDllDeployed { get; }

    // ── Load / Save ───────────────────────────────────────────────────────────

    /// <summary>
    /// Loads all name mappings and settings from the persisted settings file.
    /// Returns the loaded settings dictionary for further processing by callers.
    /// </summary>
    Dictionary<string, string> LoadNameMappings(
        IDllOverrideService dllOverrideService,
        SettingsViewModel settingsViewModel,
        Action<string> setFilterMode,
        Action<List<CustomFilter>> setCustomFilters);

    /// <summary>Persists all settings to disk (debounced — 250ms delay coalesces rapid calls).</summary>
    void SaveNameMappings(
        IDllOverrideService dllOverrideService,
        SettingsViewModel settingsViewModel,
        bool isLoadingSettings,
        string filterMode,
        List<CustomFilter> customFilters);

    /// <summary>
    /// Flushes any pending debounced save immediately. Call on app shutdown.
    /// </summary>
    void FlushPendingSave();

    /// <summary>True after a failed flush or exhausted retries, until the latest settings save succeeds.</summary>
    bool HasSettingsSaveError { get; }
    event Action? SettingsSaveErrorChanged;

    // ── Name mapping CRUD ─────────────────────────────────────────────────────

    /// <summary>Adds or updates a name mapping from detected name to wiki key.</summary>
    void AddNameMapping(string detectedName, string wikiKey);

    /// <summary>Returns the wiki key for a detected name, or null if not mapped.</summary>
    string? GetNameMapping(string detectedName);

    /// <summary>Returns the user-set name mapping only (excludes manifest-injected mappings).</summary>
    string? GetUserNameMapping(string detectedName);

    /// <summary>Marks a name mapping key as manifest-origin (not user-set).</summary>
    void MarkManifestNameMapping(string key);

    /// <summary>Removes the name mapping for a detected name (including normalized matches).</summary>
    void RemoveNameMapping(string detectedName);

    // ── Game renames ──────────────────────────────────────────────────────────

    /// <summary>
    /// Renames a game everywhere: card, detected game, all settings HashSets/Dicts,
    /// persisted install records, and library file.
    /// </summary>
    void RenameGame(string oldName, string newName,
        List<GameCardViewModel> allCards,
        List<DetectedGame> manualGames,
        IDllOverrideService dllOverrideService,
        string? store = null);

    /// <summary>Returns the original store-detected name for a renamed game, or null.</summary>
    string? GetOriginalStoreName(string currentName);

    /// <summary>Removes rename entries for a game.</summary>
    void RemoveGameRename(string gameName, List<GameCardViewModel> allCards);

    // ── Apply methods ─────────────────────────────────────────────────────────

    /// <summary>
    /// Applies persisted game renames to a list of detected games. With <paramref name="fromStoreScan"/>, a renamed game
    /// its store moved to another folder keeps its name. Returns how many moved (the settings need saving then).
    /// </summary>
    int ApplyGameRenames(List<DetectedGame> games, bool fromStoreScan = false);

    /// <summary>
    /// Applies persisted folder overrides to a list of detected games. With <paramref name="fromStoreScan"/>,
    /// a game whose path differs from its override is taken as the store's detected root and the override's
    /// saved original (Reset install folder's target) is corrected to it. Returns how many were corrected.
    /// </summary>
    int ApplyFolderOverrides(List<DetectedGame> games, bool fromStoreScan = false);
}
