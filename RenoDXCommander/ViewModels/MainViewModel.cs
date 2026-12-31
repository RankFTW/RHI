// MainViewModel.cs -- Core scaffolding: constructor, fields, observable properties, forwarding properties, UI callbacks, and shared helpers.

using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using RenoDXCommander.Collections;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;
using Microsoft.UI.Xaml;

namespace RenoDXCommander.ViewModels;

public partial class MainViewModel : ObservableObject
{
    private readonly HttpClient        _http;
    public HttpClient HttpClient => _http;
    private readonly IModInstallService _installer;
    private readonly IAuxInstallService _auxInstaller;
    private readonly IREFrameworkService _refService;
    private readonly ICrashReporter _crashReporter;
    private readonly IWikiService _wikiService;
    private readonly IManifestService _manifestService;
    private readonly IGameLibraryService _gameLibraryService;
    private readonly IGameDetectionService _gameDetectionService;
    private readonly IPeHeaderService _peHeaderService;
    private readonly IUpdateService _updateService;
    private readonly IShaderPackService _shaderPackService;
    private readonly SettingsViewModel _settingsViewModel;
    private readonly FilterViewModel _filterViewModel;
    private readonly IUpdateOrchestrationService _updateOrchestrationService;
    private readonly IDllOverrideService _dllOverrideService;
    private readonly IGameNameService _gameNameService;
    private readonly IGameInitializationService _gameInitializationService;
    private readonly IAddonPackService _addonPackService;
    private readonly INexusModsService _nexusModsService;
    private readonly IPcgwService _pcgwService;
    private readonly IUltrawideFixService _uwFixService;
    private readonly IUltraPlusService _ultraPlusService;
    private readonly IOptiScalerService _optiScalerService;
    private readonly IDxvkService _dxvkService;
    private readonly IOptiScalerWikiService _optiScalerWikiService;
    private readonly IHdrDatabaseService _hdrDatabaseService;
    private readonly INexusUpdateService _nexusUpdateService;
    private readonly IDlssStreamlineService _dlssStreamlineService;
    private readonly DlssPresetService _dlssPresetService;
    private readonly DofFixService _dofFixService;
    private readonly DlssNrCostScalerService _nrCostScalerService;
    private readonly NeuralSlidersService _neuralSlidersService;
    private readonly Rtx40MfgService _rtx40MfgService;
    private readonly Dlssg20_30Service _dlssg2030Service;
    private readonly UltimateAsiLoaderService _ualService;
    private readonly AutoUpdateService _autoUpdateService;
    private readonly CustomReShadeHashService _customReShadeHashService;
    private readonly SeenWikiModsService _seenWikiModsService;
    private readonly SeenUltraPlusModsService _seenUltraPlusModsService;
    private readonly SeenLumaModsService _seenLumaModsService;
    private readonly IGitHubReleaseClient _releases;
    /// <summary>
    /// Task that tracks the background shader pack download/extraction.
    /// Awaited before the post-init shader sync so packs are available.
    /// </summary>
    private Task? _shaderPackReadyTask;
    public IAddonPackService AddonPackServiceInstance => _addonPackService;
    public UltimateAsiLoaderService UalServiceInstance => _ualService;
    public SettingsViewModel Settings => _settingsViewModel;
    public FilterViewModel Filter => _filterViewModel;
    internal Dictionary<string, string> GammaOverrides => _gameNameService.GammaOverrides;
    public IGameNameService GameNameServiceInstance => _gameNameService;
    public RemoteManifest? Manifest => _manifest;

    public bool SkipUpdateCheck
    {
        get => _settingsViewModel.SkipUpdateCheck;
        set => _settingsViewModel.SkipUpdateCheck = value;
    }
    public bool BetaOptIn
    {
        get => _settingsViewModel.BetaOptIn;
        set => _settingsViewModel.BetaOptIn = value;
    }
    public bool VerboseLogging
    {
        get => _settingsViewModel.VerboseLogging;
        set => _settingsViewModel.VerboseLogging = value;
    }
    public string LastSeenVersion
    {
        get => _settingsViewModel.LastSeenVersion;
        set => _settingsViewModel.LastSeenVersion = value;
    }

    /// <summary>The games and components Update All would update, or what it does when there's nothing to update.</summary>
    public string UpdateButtonTooltip => UpdateAllItems().ToList() is { Count: > 0 } items
        ? L("Updates for:") + "\n" + UpdateAllList.Describe(items)
        : L("Update ReShade, RenoDX, ReLimiter, Display Commander, OptiScaler, RE Framework, DXVK, Luma and DOF Fix for all games");

    /// <summary>
    /// The global shader picker button is disabled while custom shaders are active.
    /// </summary>
    public bool IsGlobalShaderButtonEnabled => !Settings.UseCustomShaders;

    [ObservableProperty] private bool _lumaFeatureEnabled = true;

    [ObservableProperty] private AppPage currentPage = AppPage.GameView;
    [ObservableProperty] private GameCardViewModel? selectedGame;
    [ObservableProperty] private bool hasUpdatesAvailable;

    /// <summary>List of new wiki mods detected since last dismiss.</summary>
    [ObservableProperty] private List<string> _newWikiMods = new();

    /// <summary>List of new Ultra+ mods detected since last dismiss.</summary>
    [ObservableProperty] private List<string> _newUltraPlusMods = new();

    /// <summary>List of new Luma completed mods detected since last dismiss.</summary>
    [ObservableProperty] private List<string> _newLumaMods = new();

    public Visibility HasUpdatesAvailableVisibility =>
        HasUpdatesAvailable ? Visibility.Visible : Visibility.Collapsed;

    public Visibility NewWikiModsButtonVisibility =>
        NewWikiMods.Count > 0 || NewUltraPlusMods.Count > 0 || NewLumaMods.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

    partial void OnHasUpdatesAvailableChanged(bool value)
        => OnPropertyChanged(nameof(HasUpdatesAvailableVisibility));

    partial void OnNewWikiModsChanged(List<string> value)
        => OnPropertyChanged(nameof(NewWikiModsButtonVisibility));

    partial void OnNewUltraPlusModsChanged(List<string> value)
        => OnPropertyChanged(nameof(NewWikiModsButtonVisibility));

    partial void OnNewLumaModsChanged(List<string> value)
        => OnPropertyChanged(nameof(NewWikiModsButtonVisibility));

    /// <summary>
    /// Raised when an install would overwrite a dxgi.dll that RDXC cannot identify
    /// as ReShade or Display Commander. The UI should show a confirmation dialog
    /// <summary>
    /// Async callback set by the UI layer. Called when a foreign dxgi.dll is detected.
    /// Returns true if the user confirms overwrite, false to cancel.
    /// </summary>
    public Func<GameCardViewModel, string, Task<bool>>? ConfirmForeignDxgiOverwrite { get; set; }

    /// <summary>
    /// Async callback set by the UI layer. Called when a Vulkan install is requested
    /// but RDXC is not running as admin. Shows an info dialog explaining elevation is required.
    /// </summary>
    public Func<Task>? ShowVulkanAdminRequiredDialog { get; set; }

    /// <summary>
    /// Async callback set by the UI layer. Called before the first Vulkan layer install
    /// in a session to warn the user that the layer is global (affects all Vulkan apps).
    /// Returns true if the user chooses to proceed, false to cancel.
    /// </summary>
    public Func<Task<bool>>? ShowVulkanLayerWarningDialog { get; set; }

    // ── Testable seams for Vulkan layer operations in InstallReShadeVulkanAsync ──
    /// <summary>
    /// Delegate used by <see cref="InstallReShadeVulkanAsync"/> to check Vulkan layer status.
    /// Defaults to <see cref="VulkanLayerService.IsLayerInstalled()"/>.
    /// Tests can replace this with a custom func to control the result.
    /// </summary>
    internal Func<bool> IsVulkanLayerInstalledFunc { get; set; } = VulkanLayerService.IsLayerInstalled;

    /// <summary>
    /// Delegate used by <see cref="InstallReShadeVulkanAsync"/> to install the Vulkan layer.
    /// Defaults to <see cref="VulkanLayerService.InstallLayer()"/>.
    /// Tests can replace this with a spy/mock to track invocations.
    /// </summary>
    internal Action InstallLayerAction { get; set; } = VulkanLayerService.InstallLayer;

    /// <summary>
    /// Delegate used by <see cref="InstallReShadeVulkanAsync"/> to check admin status.
    /// Defaults to <see cref="VulkanLayerService.IsRunningAsAdmin()"/>.
    /// Tests can replace this to avoid real admin checks.
    /// </summary>
    internal Func<bool> IsRunningAsAdminFunc { get; set; } = VulkanLayerService.IsRunningAsAdmin;

    /// <summary>
    /// Delegate used by <see cref="InstallReShadeVulkanAsync"/> to dispatch UI updates.
    /// Defaults to using <see cref="DispatcherQueue"/>. Tests can replace this to run
    /// the action synchronously (e.g. <c>action => action()</c>).
    /// </summary>
    internal Action<Action>? DispatchUiAction { get; set; }

    /// <summary>
    /// Callback set by the UI layer to rebuild the overrides panel for a given card.
    /// Called after post-install changes (e.g. launch arg auto-set) so the panel reflects the new state.
    /// </summary>
    public Action<GameCardViewModel>? RequestOverridesPanelRebuild { get; set; }

    /// <summary>
    /// Callback set by the UI layer to trigger a full detail panel rebuild (Components + Overrides).
    /// Called after operations that change GraphicsApi or RS state (e.g. DXVK install/uninstall).
    /// </summary>
    public Action<GameCardViewModel>? RequestDetailPanelRebuild { get; set; }

    /// <summary>
    /// Callback set by the UI layer to trigger a single-card rebuild after API override changes.
    /// Re-evaluates Luma injection and UE5 DX11 suppression for the affected card.
    /// </summary>
    public Action<GameCardViewModel>? RequestCardRebuild { get; set; }

    /// <summary>
    /// Async callback set by the UI layer. Shows the global shader selection picker.
    /// Takes the current selection, returns the confirmed selection or null on cancel.
    /// </summary>
    public Func<List<string>?, Task<List<string>?>>? ShowShaderSelectionPicker { get; set; }

    /// <summary>
    /// Async callback set by the UI layer. Shows the per-game shader selection picker.
    /// Takes the game name and current selection, returns the confirmed selection or null on cancel.
    /// </summary>
    public Func<string, List<string>?, Task<List<string>?>>? ShowPerGameShaderSelectionPicker { get; set; }

    /// <summary>Invoked after background merge to scroll the game list to the selected game.</summary>
    public Action? ScrollToSelectedGame { get; set; }

    /// <summary>Guard flag — true while LoadNameMappings is running so that
    /// property-change handlers don't call SaveNameMappings before all fields
    /// have been loaded.</summary>
    private bool _isLoadingSettings
    {
        get => _settingsViewModel.IsLoadingSettings;
        set => _settingsViewModel.IsLoadingSettings = value;
    }

    /// <summary>
    /// Marks all current new wiki mods as "seen" and hides the notification button.
    /// Called when the user clicks "Dismiss" in the new mods dialog.
    /// </summary>
    public void DismissNewWikiMods()
    {
        if (NewWikiMods.Count == 0) return;
        _seenWikiModsService.MarkAsSeen(NewWikiMods);        NewWikiMods = new List<string>();
        _crashReporter.Log("[MainViewModel.DismissNewWikiMods] Marked new mods as seen");
    }

    /// <summary>
    /// Refreshes the bottom status bar text to reflect the current ReShade install count.
    /// Call after any operation that changes RsStatus on any card.
    /// </summary>
    public void RefreshStatusBarText()
    {
        if (!string.IsNullOrEmpty(StatusText) && (ShowsGameCount(StatusText) || IsOfflineStatus))
            StatusText = L("{0} games detected · {1} ReShade installs", _allCards.Count, InstalledCount);
    }

    public bool HasSettingsSaveError => _gameNameService.HasSettingsSaveError;

    private string? _offlineStatusText;

    /// <summary>True while the status line is the scan's "offline mode" line (any language; clears itself when the text changes).</summary>
    public bool IsOfflineStatus => _offlineStatusText != null && StatusText == _offlineStatusText;

    /// <summary>The scan's result line: the game and ReShade counts, or the offline-mode line when the mod data couldn't be fetched.</summary>
    private void SetScanStatus(int detected, bool offline)
    {
        _offlineStatusText = offline ? L("{0} games detected · offline mode (mod info unavailable)", detected) : null;
        StatusText = _offlineStatusText ?? L("{0} games detected · {1} ReShade installs", detected, InstalledCount);
    }

    /// <summary>The status bar shows the "N games detected · ..." line (English, or its translation: the words between the two numbers).</summary>
    private static bool ShowsGameCount(string text)
    {
        if (text.Contains("games detected")) return true;
        var t = L("{0} games detected · {1} ReShade installs");
        int a = t.IndexOf("{0}", StringComparison.Ordinal), b = t.IndexOf("{1}", StringComparison.Ordinal);
        if (a < 0 || b < a + 3) return false;
        var words = t.Substring(a + 3, b - a - 3).Trim();
        return words.Length > 0 && text.Contains(words, StringComparison.Ordinal);
    }

    /// <summary>
    /// Marks all current new Ultra+ mods as "seen" and hides the notification button.
    /// Called when the user clicks "Dismiss" in the new mods dialog.
    /// </summary>
    public void DismissNewUltraPlusMods()
    {
        if (NewUltraPlusMods.Count == 0) return;
        _seenUltraPlusModsService.MarkAsSeen(NewUltraPlusMods);
        NewUltraPlusMods = new List<string>();
        _crashReporter.Log("[MainViewModel.DismissNewUltraPlusMods] Marked new Ultra+ mods as seen");
    }

    /// <summary>
    /// Marks both wiki and Ultra+ mods as seen.
    /// </summary>
    public void DismissAllNewMods()
    {
        DismissNewWikiMods();
        DismissNewUltraPlusMods();
        DismissNewLumaMods();
    }

    /// <summary>
    /// Marks all current new Luma mods as "seen" and hides the notification button.
    /// </summary>
    public void DismissNewLumaMods()
    {
        if (NewLumaMods.Count == 0) return;
        _seenLumaModsService.MarkAsSeen(NewLumaMods);
        NewLumaMods = new List<string>();
        _crashReporter.Log("[MainViewModel.DismissNewLumaMods] Marked new Luma mods as seen");
    }

    /// <summary>
    /// Deploys shaders to all installed game locations.
    /// Mirrors the logic in RefreshAsync but can be triggered on demand via the ⚙ button.
    /// </summary>
    public void DeployAllShaders()
    {
        _ = Task.Run(async () =>
        {
            try
            {
                // Snapshot _allCards before entering background work — _allCards can be
                // replaced by a concurrent Refresh/merge, so enumerate a stable copy.
                var cards = _allCards.ToArray();
                // Collect all unique pack IDs needed across all games
                var allNeededPacks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var card in cards)
                {
                    if (string.IsNullOrEmpty(card.InstallPath)) continue;
                    if (card.IsHidden) continue; // hidden games are left alone
                    bool rsInstalled = card.RequiresVulkanInstall
                        ? VulkanFootprintService.Exists(card.InstallPath)
                        : card.RsStatus == GameStatus.Installed || card.RsStatus == GameStatus.UpdateAvailable;
                    if (!rsInstalled) continue;
                    var sel = ResolveShaderSelection(card.GameName, card.ShaderModeOverride, card.Source ?? "");
                    if (sel != null) allNeededPacks.UnionWith(sel);
                }

                // Ensure needed packs are downloaded (no-op if already cached)
                if (allNeededPacks.Count > 0)
                    await _shaderPackService.EnsurePacksAsync(allNeededPacks);

                foreach (var card in cards)
                {
                    if (string.IsNullOrEmpty(card.InstallPath)) continue;
                    if (card.IsHidden) continue; // hidden games are left alone

                    bool rsInstalled = card.RequiresVulkanInstall
                        ? VulkanFootprintService.Exists(card.InstallPath)
                        : card.RsStatus == GameStatus.Installed || card.RsStatus == GameStatus.UpdateAvailable;

                    var effectiveSelection = ResolveShaderSelection(card.GameName, card.ShaderModeOverride, card.Source ?? "");

                    if (rsInstalled)
                    {
                        var exclusions = effectiveSelection?
                            .Distinct(StringComparer.OrdinalIgnoreCase).ToDictionary(id => id, id => _shaderPackService.GetExcludedFiles(id),
                                StringComparer.OrdinalIgnoreCase);
                        _shaderPackService.SyncGameFolder(card.InstallPath, effectiveSelection, exclusions);
                    }
                }
            }
            catch (Exception ex)
            { _crashReporter.Log($"[MainViewModel.DeployAllShaders] Failed — {ex.Message}"); }
        });
    }

    /// <summary>Deploys shaders for this copy of the game (a name alone can match another store's copy).</summary>
    public async Task<ShaderSyncResult> DeployShadersForCardAsync(GameCardViewModel card)
    {
        if (string.IsNullOrEmpty(card.InstallPath)) return ReportShaderProblem(card, "Game folder is missing.");
        var gameName = card.GameName;

        var result = await Task.Run(async () =>
        {
            try
            {
                bool rsInstalled = card.RequiresVulkanInstall
                    ? VulkanFootprintService.Exists(card.InstallPath)
                    : card.RsStatus == GameStatus.Installed || card.RsStatus == GameStatus.UpdateAvailable;

                var effectiveSelection = ResolveShaderSelection(gameName, card.ShaderModeOverride, card.Source ?? "");
                _crashReporter.Log($"[DeployShadersForCard] '{gameName}' Source='{card.Source}' ShaderMode='{card.ShaderModeOverride}' sel={(effectiveSelection == null ? "null" : string.Join(",", effectiveSelection))}");

                // Ensure needed packs are staged and sync with retry on concurrent pack/header locks
                if (rsInstalled)
                {
                    var syncResult = await _shaderPackService.SyncGameFolderAndAwaitAsync(
                        card.InstallPath, effectiveSelection, ensurePacks: true);
                    return syncResult;
                }
                else if (effectiveSelection != null)
                {
                    await _shaderPackService.EnsurePacksAsync(effectiveSelection);
                }
                return new ShaderSyncResult();
            }
            catch (Exception ex)
            { return ShaderSyncResult.Failed(ex.Message); }
        });
        if (!result.Completed) ReportShaderProblem(card, result.FormatIncompleteReason());
        return result;
    }

    private ShaderSyncResult ReportShaderProblem(GameCardViewModel card, string reason)
    {
        _crashReporter.Log($"[DeployShadersForCard] {card.GameName} — {reason}");
        DispatcherQueue?.TryEnqueue(() => card.RsActionMessage = L("Shader deployment failed: {0}", reason));
        return ShaderSyncResult.Failed(reason);
    }

    /// <summary>
    /// Builds the effective screenshot save path for a game based on current settings.
    /// Returns null if no screenshot path is configured.
    /// </summary>
    internal string? BuildScreenshotSavePath(string? gameName)
    {
        var basePath = _settingsViewModel.ScreenshotPath;
        if (string.IsNullOrEmpty(basePath)) return null;
        if (!_settingsViewModel.PerGameScreenshotFolders || string.IsNullOrEmpty(gameName)) return basePath;
        var sanitized = AuxInstallService.SanitizeDirectoryName(gameName);
        if (string.IsNullOrEmpty(sanitized)) return basePath;
        return basePath + @"\" + sanitized;
    }

    /// <summary>Builds the RHI Pictures folder for a game (default: Pictures\RHI Pictures\&lt;Game&gt;).</summary>
    internal string BuildRhiPicturesFolder(string? gameName) =>
        CaptureProtocol.ResolvePicturesFolder(
            _settingsViewModel.CapturePicturesFolder,
            gameName,
            _settingsViewModel.CapturePerGamePicturesFolders);

    /// <summary>
    /// Syncs ReShade's KeyScreenshot in every non-hidden, non-running game with ReShade installed
    /// (respecting locked reshade.ini files). Writes "0,0,0,0" when RHI is the primary screenshot tool,
    /// or the user's configured ReShade screenshot hotkey when ReShade is primary.
    /// </summary>
    internal async Task<(int Written, int Skipped)> SyncReShadeScreenshotHotkeyToAllAsync()
    {
        var targetKey = _settingsViewModel.EffectiveReShadeScreenshotHotkey;
        var targets = _allCards
            .Where(c => !c.IsHidden && !string.IsNullOrWhiteSpace(c.InstallPath) && c.IsRsInstalled)
            .Select(c => (c.GameName, Dir: c.InstallPath!, c.IsRunning, Locked: !GetKeepRsIniUpdated(c.GameName, c.Source ?? "")))
            .ToList();

        return await Task.Run(() =>
        {
            int written = 0, skipped = 0;
            var seenDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (gameName, dir, isRunning, locked) in targets)
            {
                var norm = dir.Replace('/', '\\').TrimEnd('\\');
                if (!seenDirs.Add(norm)) continue;
                if (isRunning || locked) { skipped++; continue; }
                var iniPath = Path.Combine(dir, "reshade.ini");
                if (!File.Exists(iniPath)) continue;
                try
                {
                    AuxInstallService.ApplyScreenshotHotkey(iniPath, targetKey);
                    written++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    _crashReporter.Log($"[MainViewModel.SyncReShadeScreenshotHotkeyToAll] {gameName}: {ex.Message}");
                    skipped++;
                }
            }
            _crashReporter.Log($"[MainViewModel.SyncReShadeScreenshotHotkeyToAll] key={targetKey}, written={written}, skipped={skipped}");
            return (written, skipped);
        });
    }

    private List<GameMod> _allMods = new();
    private Dictionary<string, string> _genericNotes = new(StringComparer.OrdinalIgnoreCase);
    // ── RenoDX DB ─────────────────────────────────────────────────────────────
    private readonly IRenoDXDbService _renoDxDbService;
    /// <summary>Named mods from the last DB fetch. Empty when source is WikiOnly.</summary>
    private List<GameMod> _dbMods = new();
    /// <summary>UE-Extended entries from the last DB fetch. Empty when source is WikiOnly.</summary>
    private Dictionary<string, RenoDXDbUnrealEntry> _dbUnrealEntries =
        new(ManifestService.ManifestKeyComparer.Instance);
    /// <summary>Unity entries from the last DB fetch. Empty when source is WikiOnly or dev-locked.</summary>
    private Dictionary<string, RenoDXDbUnityEntry> _dbUnityEntries =
        new(ManifestService.ManifestKeyComparer.Instance);
    /// <summary>Source engine entries from the last DB fetch (the shared Source addon; see MainViewModel.SourceEngine.cs).</summary>
    private Dictionary<string, RenoDXDbSourceEntry> _dbSourceEntries =
        new(ManifestService.ManifestKeyComparer.Instance);
    /// <summary>
    /// Returns the effective UE-Extended db entry for a game, or null when source is WikiOnly
    /// or the game isn't in the db.
    /// </summary>
    public RenoDXDbUnrealEntry? GetDbUnrealEntry(string gameName)
    {
        if (_dbUnrealEntries.TryGetValue(gameName, out var e)) return e;
        // Strip trademark symbols and retry — detected names may include ®, ™, © that the DB omits
        var stripped = gameName.Replace("™", "").Replace("®", "").Replace("©", "").Trim();
        if (stripped != gameName && _dbUnrealEntries.TryGetValue(stripped, out e)) return e;
        return null;
    }
    /// <summary>
    /// Returns the Unity db entry for a game, or null when dev-locked or the game isn't in the db.
    /// Applies the same trademark-strip retry as GetDbUnrealEntry.
    /// </summary>
    public RenoDXDbUnityEntry? GetDbUnityEntry(string gameName)
    {
        if (_dbUnityEntries.TryGetValue(gameName, out var u)) return u;
        var stripped = gameName.Replace("™", "").Replace("®", "").Replace("©", "").Trim();
        if (stripped != gameName && _dbUnityEntries.TryGetValue(stripped, out u)) return u;
        return null;
    }

    /// <summary>
    /// Returns the named mod DB entry for a game, or null when dev-locked or the game isn't in the db.
    /// Used to show the ✓/🔨 status icon on named mod cards, same as UE-Extended games.
    /// Only returns an entry when the DB source is active (not WikiOnly).
    /// </summary>
    public GameMod? GetDbNamedMod(string gameName)
    {
        if (!DevUnlockService.IsUnlocked) return null;
        // _dbMods is the raw DB list before wiki merge — search by Name field
        var mod = _dbMods.FirstOrDefault(m => m.Name.Equals(gameName, StringComparison.OrdinalIgnoreCase));
        if (mod != null) return mod;
        var stripped = gameName.Replace("™", "").Replace("®", "").Replace("©", "").Trim();
        if (stripped != gameName)
            mod = _dbMods.FirstOrDefault(m => m.Name.Equals(stripped, StringComparison.OrdinalIgnoreCase));
        return mod;
    }

    /// <summary>
    /// Merges wiki and DB mod lists according to the current RenoDxDbSource setting.
    /// Must be called after both _allMods (wiki) and _dbMods (db) are populated.
    ///
    /// DbOnly   — _allMods replaced by db mods (default)
    /// WikiOnly — _allMods stays as wiki-sourced (fallback option)
    /// </summary>
    private void MergeDbSources()
    {
        var source = _settingsViewModel.RenoDxDbSource;

        if (string.Equals(source, "WikiOnly", StringComparison.OrdinalIgnoreCase))
        {
            // Mods remain wiki-sourced; DB Comments supplement wiki generic notes
            foreach (var (name, entry) in _dbUnrealEntries)
                if (!string.IsNullOrEmpty(entry.Comments))
                    _genericNotes[name] = entry.Comments;
            foreach (var (name, entry) in _dbUnityEntries)
                if (!string.IsNullOrEmpty(entry.Comments))
                    _genericNotes[name] = entry.Comments;
            // Publish Unity entries so UpdateOrchestrationService can access them
            AuxInstallService.GlobalUnityEntries = _dbUnityEntries;
            _crashReporter.Log("[MergeDbSources] Source=WikiOnly — using wiki mods only, DB comments merged");
            return;
        }

        // DbOnly (default) — replace wiki mods with DB mods AND replace generic
        // notes entirely with DB Comments so no wiki-scraped notes reach the info dialog
        _allMods = new List<GameMod>(_dbMods);
        _genericNotes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, entry) in _dbUnrealEntries)
            if (!string.IsNullOrEmpty(entry.Comments))
                _genericNotes[name] = entry.Comments;
        foreach (var (name, entry) in _dbUnityEntries)
            if (!string.IsNullOrEmpty(entry.Comments))
                _genericNotes[name] = entry.Comments;
        foreach (var (name, entry) in _dbSourceEntries)
            if (!string.IsNullOrEmpty(entry.Comments))
                _genericNotes[name] = entry.Comments;
        // Publish Unity entries so UpdateOrchestrationService can access them
        AuxInstallService.GlobalUnityEntries = _dbUnityEntries;
        _crashReporter.Log($"[MergeDbSources] Source=DbOnly — {_allMods.Count} mods from db, {_genericNotes.Count} generic notes from DB Comments");
    }

    // ── Available Mods List ───────────────────────────────────────────────────

    /// <summary>
    /// Returns a merged, alphabetically sorted list of all available mods
    /// from the RenoDX DB, the Luma wiki and the Ultra+ games list. Each entry shows
    /// which of RenoDX, Luma and Ultra+ a game has, plus their page URLs.
    /// Used by the "Available Mods" dialog.
    /// </summary>
    /// <summary>
    /// Builds a reverse lookup from combined multi-game wiki names (e.g. "Borderlands 2 &amp; The Pre-Sequel")
    /// to the individual game names mapped to them in <paramref name="overrides"/>, so "Available Mods"
    /// shows one clean merged row per game instead of duplicate combined rows.
    /// Single-game spelling/trademark/edition aliases (e.g. "Sekiro" / "GOTY Edition") are left unexpanded.
    /// </summary>
    private Dictionary<string, List<string>> BuildCombinedWikiExpansions(Dictionary<string, string>? overrides)
    {
        var result = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        if (overrides == null || overrides.Count == 0) return result;

        var byTarget = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (gameName, wikiName) in overrides)
        {
            if (string.IsNullOrWhiteSpace(gameName) || string.IsNullOrWhiteSpace(wikiName)) continue;
            if (!byTarget.TryGetValue(wikiName, out var list))
                byTarget[wikiName] = list = new List<string>();
            list.Add(gameName);
        }

        foreach (var (wikiName, rawNames) in byTarget)
        {
            if (rawNames.Count < 2) continue;

            // Deduplicate trademark / punctuation variants (e.g. "Far Cry 3" vs "Far Cry® 3"), preferring cleaner names
            var byNorm = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var name in rawNames.OrderBy(n => n.Contains('®') || n.Contains('™') ? 1 : 0).ThenBy(n => n.Length))
            {
                var norm = _gameDetectionService.NormalizeName(name);
                if (!string.IsNullOrEmpty(norm)) byNorm.TryAdd(norm, name);
            }
            if (byNorm.Count < 2) continue;

            // Skip edition-alias pairs where one normalized name is just a prefix of all the others
            // (e.g. "Sekiro: Shadows Die Twice" + "Sekiro: Shadows Die Twice - GOTY Edition")
            var norms = byNorm.Keys.OrderBy(k => k.Length).ToList();
            if (norms.Skip(1).All(n => n.StartsWith(norms[0], StringComparison.Ordinal))) continue;

            result[wikiName] = byNorm.Values.ToList();
        }

        return result;
    }

    public List<HdrModEntry> GetAllHdrMods()
    {
        var dict = new Dictionary<string, HdrModEntry>(StringComparer.OrdinalIgnoreCase);
        var wikiExpansions = BuildCombinedWikiExpansions(_manifest?.WikiNameOverrides);
        var lumaExpansions = BuildCombinedWikiExpansions(_manifest?.LumaNameOverrides);

        // RenoDX named mods (from DB / wiki)
        foreach (var mod in _allMods)
        {
            if (string.IsNullOrWhiteSpace(mod.Name)) continue;
            var rdxUrl    = mod.SnapshotUrl ?? mod.SnapshotUrl32 ?? mod.NexusUrl ?? mod.DiscordUrl;
            var rdxStatus = mod.Status == "🚧" ? "WIP" : "Done";
            var names = wikiExpansions.TryGetValue(mod.Name, out var expanded) ? expanded : new List<string> { mod.Name };
            foreach (var name in names)
            {
                dict[name] = new HdrModEntry(
                    Name:         name,
                    RenoDXStatus: rdxStatus,
                    RenoDXUrl:    rdxUrl,
                    LumaStatus:   null,
                    LumaUrl:      null);
            }
        }

        // UE-Extended entries — add to dict if not already covered by a named mod
        foreach (var kv in _dbUnrealEntries)
        {
            if (string.IsNullOrWhiteSpace(kv.Key)) continue;
            var ueStatus = string.Equals(kv.Value.Status, "WIP", StringComparison.OrdinalIgnoreCase)
                ? "WIP" : "Done";
            if (!dict.ContainsKey(kv.Key))
            {
                dict[kv.Key] = new HdrModEntry(
                    Name:        kv.Value.Name,
                    RenoDXStatus: ueStatus,
                    RenoDXUrl:   UeExtendedUrl,
                    LumaStatus:  null,
                    LumaUrl:     null);
            }
            // If a named mod already exists, don't overwrite it — named mod takes priority
        }

        // Unity entries — same RenoDX column (generic Unity addon is a RenoDX mod)
        foreach (var kv in _dbUnityEntries)
        {
            if (string.IsNullOrWhiteSpace(kv.Key)) continue;
            if (dict.ContainsKey(kv.Key)) continue; // named mod already covers it
            var unityStatus = string.Equals(kv.Value.Status, "WIP", StringComparison.OrdinalIgnoreCase)
                ? "WIP" : "Done";
            dict[kv.Key] = new HdrModEntry(
                Name:        kv.Value.Name,
                RenoDXStatus: unityStatus,
                RenoDXUrl:   WikiService.GenericUnityUrl64,
                LumaStatus:  null,
                LumaUrl:     null);
        }

        // Source engine entries — same RenoDX column (generic Source addon is a RenoDX mod)
        foreach (var kv in _dbSourceEntries)
        {
            if (string.IsNullOrWhiteSpace(kv.Key)) continue;
            if (dict.ContainsKey(kv.Key)) continue; // named mod already covers it
            var sourceStatus = string.Equals(kv.Value.Status, "WIP", StringComparison.OrdinalIgnoreCase)
                ? "WIP" : "Done";
            dict[kv.Key] = new HdrModEntry(
                Name:        kv.Value.Name,
                RenoDXStatus: sourceStatus,
                RenoDXUrl:   SourceEngineSetup.AddonUrl64,
                LumaStatus:  null,
                LumaUrl:     null);
        }

        // Luma mods — merge into existing entries or add new ones
        foreach (var luma in _lumaMods)
        {
            if (string.IsNullOrWhiteSpace(luma.Name) || luma.IsGenericLuma) continue;
            var lumaUrl    = luma.DownloadUrl ?? luma.NexusUrl;
            var lumaStatus = luma.Status == "🚧" ? "WIP" : "Done";
            var names = lumaExpansions.TryGetValue(luma.Name, out var expanded) ? expanded : new List<string> { luma.Name };
            foreach (var name in names)
            {
                if (dict.TryGetValue(name, out var existing))
                {
                    dict[name] = existing with { LumaStatus = lumaStatus, LumaUrl = lumaUrl };
                }
                else
                {
                    dict[name] = new HdrModEntry(
                        Name:         name,
                        RenoDXStatus: null,
                        RenoDXUrl:    null,
                        LumaStatus:   lumaStatus,
                        LumaUrl:      lumaUrl);
                }
            }
        }

        // Ultra+ mods — matched by normalized name, since Ultra+ titles can differ slightly
        // (punctuation, trademark symbols) from the RenoDX / Luma names.
        try
        {
            var byNormalized = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var key in dict.Keys)
            {
                var norm = _gameDetectionService.NormalizeName(key);
                if (!string.IsNullOrEmpty(norm)) byNormalized.TryAdd(norm, key);
            }
            foreach (var upName in _ultraPlusService.GetAllGameNames())
            {
                if (string.IsNullOrWhiteSpace(upName)) continue;
                var upUrl = _ultraPlusService.ResolveUrl(upName, _manifest);
                if (string.IsNullOrEmpty(upUrl)) continue;
                var norm = _gameDetectionService.NormalizeName(upName);
                if (!string.IsNullOrEmpty(norm) && byNormalized.TryGetValue(norm, out var existingKey))
                {
                    dict[existingKey] = dict[existingKey] with { UltraPlusUrl = upUrl };
                }
                else if (!dict.ContainsKey(upName))
                {
                    dict[upName] = new HdrModEntry(
                        Name:         upName,
                        RenoDXStatus: null,
                        RenoDXUrl:    null,
                        LumaStatus:   null,
                        LumaUrl:      null,
                        UltraPlusUrl: upUrl);
                    if (!string.IsNullOrEmpty(norm)) byNormalized.TryAdd(norm, upName);
                }
            }
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[MainViewModel.GetAllHdrMods] Ultra+ merge failed — {ex.Message}");
        }

        return dict.Values
            .OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
    // Background passes go through this without a lock: assign a new list, never Add to or Remove from this one
    private List<GameCardViewModel> _allCards = new();
    public IReadOnlyList<GameCardViewModel> AllCards => _allCards;
    private List<DetectedGame> _manualGames = new();
    private RemoteManifest? _manifest;
    private HashSet<string> _manifestNativeHdrGames = new(ManifestService.ManifestKeyComparer.Instance);
    private HashSet<string> _manifestNoUeExtendedGames = new(ManifestService.ManifestKeyComparer.Instance);
    /// <summary>Per-game UE-Extended compat config — takes priority over nativeHdrGames and ueExtendedGames.</summary>
    private Dictionary<string, UeExtendedCompatEntry> _manifestUeExtendedCompat = new(ManifestService.ManifestKeyComparer.Instance);
    private HashSet<string> _manifestBlacklist = new(ManifestService.ManifestKeyComparer.Instance);
    private List<string> _manifestBlacklistPrefixes = new();
    private HashSet<string> _manifest32BitGames = new(ManifestService.ManifestKeyComparer.Instance);
    private HashSet<string> _manifest64BitGames = new(ManifestService.ManifestKeyComparer.Instance);
    private Dictionary<string, string> _manifestEngineOverrides = new(ManifestService.ManifestKeyComparer.Instance);
    private Dictionary<string, ManifestDllNames> _manifestDllNameOverrides = new(ManifestService.ManifestKeyComparer.Instance);
    private HashSet<string> _hiddenGames => _gameNameService.HiddenGames;
    private HashSet<string> _favouriteGames => _gameNameService.FavouriteGames;
    private Dictionary<string, string> _engineTypeCache = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, string> _resolvedPathCache = new(StringComparer.OrdinalIgnoreCase);
    private bool _needsResolvedPathRefresh;
    private Dictionary<string, string> _addonFileCache = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Transient — stores Control UE install options between dialog and post-install step.</summary>
    private Services.ControlUeInstallOptions? _controlUeInstallOptions;
    private Dictionary<string, MachineType> _bitnessCache = new(StringComparer.OrdinalIgnoreCase);
    // rootPath (lower) → folder fingerprint for games cached as EngineType.Unknown (see EngineFolderStamp).
    private Dictionary<string, string> _engineFolderStamps = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Game names that have DXVK enabled (loaded from saved library).</summary>
    private HashSet<string> _dxvkEnabledGames = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Game names excluded from DXVK Update All (loaded from saved library).</summary>
    private HashSet<string> _excludeFromUpdateAllDxvk = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Maps current (renamed) game name → original store-detected name.
    /// Populated during ApplyGameRenames so the Overrides dialog can reset to the original.</summary>
    private Dictionary<string, string> _originalDetectedNames => _gameNameService.OriginalDetectedNames;

    // Settings file I/O delegated to SettingsViewModel

    [ObservableProperty] private string _statusText = L("Loading...");
    [ObservableProperty] private string _subStatusText = "";
    [ObservableProperty] private bool _isLoading = true;
    [ObservableProperty] private bool _isBackgroundScanning;
    [ObservableProperty] private string _backgroundScanStatusText = "";
    private bool _hasInitialized;
    public bool HasInitialized => _hasInitialized;
    public void MarkInitialized() => _hasInitialized = true;

    /// <summary>True when this session was started by the auto-restart after a UI freeze.</summary>
    public bool WasAutoRestarted { get; set; }

    /// <summary>
    /// The game name that was selected when the app last closed.
    /// Set from the saved library on startup; consumed by TryRestoreSelection.
    /// </summary>
    internal string? LastSelectedGameName { get; set; }

    // ── Forwarding properties — delegate to FilterViewModel, preserve UI bindings ──
    public string SearchQuery
    {
        get => _filterViewModel.SearchQuery;
        set => _filterViewModel.SearchQuery = value;
    }
    public string FilterMode
    {
        get => _filterViewModel.FilterMode;
        set => _filterViewModel.FilterMode = value;
    }
    public IReadOnlySet<string> ActiveFilters => _filterViewModel.ActiveFilters;
    public bool ShowHidden
    {
        get => _filterViewModel.ShowHidden;
        set => _filterViewModel.ShowHidden = value;
    }
    public int TotalGames
    {
        get => _filterViewModel.TotalGames;
        set => _filterViewModel.TotalGames = value;
    }
    public int InstalledCount
    {
        get => _filterViewModel.InstalledCount;
        set => _filterViewModel.InstalledCount = value;
    }
    public int HiddenCount
    {
        get => _filterViewModel.HiddenCount;
        set => _filterViewModel.HiddenCount = value;
    }
    public int FavouriteCount
    {
        get => _filterViewModel.FavouriteCount;
        set => _filterViewModel.FavouriteCount = value;
    }

    /// <summary>Pure in-memory installed Extras / unlock / Tuned tags for universal search.</summary>
    private IEnumerable<string> GetInstalledSearchTags(GameCardViewModel card)
    {
        var name = card.GameName;
        var store = card.Source ?? "";
        if (GetBfiPresenterInstalledAs(name, store) != null) { yield return "BFI"; yield return "BFI Presenter"; }
        if (GetHdrBridgeInstalledAs(name, store) != null) yield return "HDR Bridge";
        if (GetRtxEncoreInstalledAs(name, store) != null) { yield return "RTX Encore"; yield return "Encore"; }
        if (GetDeInstalledAs(name, store) != null) yield return "DLSS Enabler";
        if (GetDgVoodooStandalone(name, store)) { yield return "dgVoodoo2"; yield return "dgVoodoo"; }
        if (GetDlssg2030Installed(name, store) || GetDlssg2030InstalledAs(name, store) != null)
        { yield return "DLSSG for SM86"; yield return "20/30 FG"; yield return "20/30 FG Unlock"; yield return "DLSSG 20/30"; }
        if (GetUalInstalledAs(name, store) != null) { yield return "ASI Loader"; yield return "Ultimate ASI Loader"; yield return "UAL"; }
        if (TunedStateFor(card) != null) yield return "Tuned";
    }

    public BatchObservableCollection<GameCardViewModel> DisplayedGames { get; } = new();

    public MainViewModel(
        HttpClient http,
        IModInstallService installer,
        IAuxInstallService auxInstaller,
        ICrashReporter crashReporter,
        IWikiService wikiService,
        IManifestService manifestService,
        IGameLibraryService gameLibraryService,
        IGameDetectionService gameDetectionService,
        IPeHeaderService peHeaderService,
        IUpdateService updateService,
        IShaderPackService shaderPackService,
        IAddonPackService addonPackService,
        ILumaService lumaService,
        IReShadeUpdateService rsUpdateService,
        INormalReShadeUpdateService normalRsUpdateService,
        ReShadeNightlyService rsNightlyService,
        SettingsViewModel settingsViewModel,
        FilterViewModel filterViewModel,
        IUpdateOrchestrationService updateOrchestrationService,
        IDllOverrideService dllOverrideService,
        IGameNameService gameNameService,
        IGameInitializationService gameInitializationService,
        IREFrameworkService refService,
        INexusModsService nexusModsService,
        IPcgwService pcgwService,
        IUltrawideFixService uwFixService,
        IUltraPlusService ultraPlusService,
        IOptiScalerService optiScalerService,
        IDxvkService dxvkService,
        IOptiScalerWikiService optiScalerWikiService,
        IHdrDatabaseService hdrDatabaseService,
        INexusUpdateService nexusUpdateService,
        IDlssStreamlineService dlssStreamlineService,
        DlssPresetService dlssPresetService,
        IGitHubReleaseClient releases,
        SeenWikiModsService seenWikiModsService,
        SeenUltraPlusModsService seenUltraPlusModsService,
        SeenLumaModsService seenLumaModsService,
        IRenoDXDbService renoDxDbService)
    {
        _http = http;
        _installer = installer;
        _auxInstaller = auxInstaller;
        _refService = refService;
        _crashReporter = crashReporter;
        _wikiService = wikiService;
        _manifestService = manifestService;
        _gameLibraryService = gameLibraryService;
        _gameDetectionService = gameDetectionService;
        _peHeaderService = peHeaderService;
        _updateService = updateService;
        _shaderPackService = shaderPackService;
        _lumaService = lumaService;
        _rsUpdateService = rsUpdateService;
        _normalRsUpdateService = normalRsUpdateService;
        _rsNightlyService = rsNightlyService;
        _settingsViewModel = settingsViewModel;
        _filterViewModel = filterViewModel;
        _updateOrchestrationService = updateOrchestrationService;
        _dllOverrideService = dllOverrideService;
        _gameNameService = gameNameService;
        _gameNameService.SettingsSaveErrorChanged += () => DispatcherQueue?.TryEnqueue(() =>
            OnPropertyChanged(nameof(HasSettingsSaveError)));
        _gameInitializationService = gameInitializationService;
        _addonPackService = addonPackService;
        _nexusModsService = nexusModsService;
        _pcgwService = pcgwService;
        _uwFixService = uwFixService;
        _ultraPlusService = ultraPlusService;
        _optiScalerService = optiScalerService;
        // Old nightly builds are removed after a new one downloads when the setting is on
        _optiScalerService.NightlyCleanupKeepProvider = NightlyBuildsToKeep;
        // Hidden games are left alone by the OptiPatcher sync
        _optiScalerService.HiddenGamePathsProvider = HiddenInstallPaths;
        // OptiScaler installs / updates deploy the NR runtime picked in the game's ⚙
        OptiScalerService.NrRuntimeProvider = c => GetOsNrRuntime(c.GameName, c.Source ?? "");
        _dxvkService = dxvkService;
        _optiScalerWikiService = optiScalerWikiService;
        _hdrDatabaseService = hdrDatabaseService;
        _nexusUpdateService = nexusUpdateService;
        _dlssStreamlineService = dlssStreamlineService;
        _dlssPresetService = dlssPresetService;
        _dofFixService = App.Services.GetRequiredService<DofFixService>();
        _nrCostScalerService = App.Services.GetRequiredService<DlssNrCostScalerService>();
        _neuralSlidersService = App.Services.GetRequiredService<NeuralSlidersService>();
        _rtx40MfgService = App.Services.GetRequiredService<Rtx40MfgService>();
        _dlssg2030Service = App.Services.GetRequiredService<Dlssg20_30Service>();
        _ualService    = App.Services.GetRequiredService<UltimateAsiLoaderService>();
        _autoUpdateService = App.Services.GetRequiredService<AutoUpdateService>();
        _autoUpdateService.SetViewModel(this);
        _customReShadeHashService = App.Services.GetRequiredService<CustomReShadeHashService>();
        _seenWikiModsService = seenWikiModsService;
        _seenUltraPlusModsService = seenUltraPlusModsService;
        _seenLumaModsService = seenLumaModsService;
        _releases = releases;
        _renoDxDbService = renoDxDbService;
        // Wire up SettingsChanged so property changes trigger a full save
        _settingsViewModel.SettingsChanged = () => SaveNameMappings();
        // Wire up DllOverrideService changes to trigger save
        _dllOverrideService.OverridesChanged = () => SaveNameMappings();
        // Wire up FilterViewModel to persist filter mode on change
        _filterViewModel.FilterModeChanged = () => SaveNameMappings();
        // Wire up FilterViewModel to persist custom filters on change
        _filterViewModel.CustomFiltersChanged = () => SaveNameMappings();
        // Initialize FilterViewModel with the DisplayedGames collection
        _filterViewModel.InstalledTagsLookup = GetInstalledSearchTags;
        _filterViewModel.Initialize(DisplayedGames);
        InitCollections();
        // Forward FilterViewModel property changes so UI bindings on MainViewModel still work
        _filterViewModel.PropertyChanged += (s, e) =>
        {
            if (e.PropertyName is nameof(InstalledCount) or nameof(TotalGames)
                or nameof(HiddenCount) or nameof(FavouriteCount)
                or nameof(FilterMode) or nameof(SearchQuery) or nameof(ShowHidden))
            {
                OnPropertyChanged(e.PropertyName);
            }
        };
        // Raise IsGlobalShaderButtonEnabled when the custom-shaders toggle changes
        // and re-deploy all shaders so every installed game reflects the new setting
        _settingsViewModel.PropertyChanged += (s, e) =>
        {
            if (e.PropertyName == nameof(SettingsViewModel.UseCustomShaders))
            {
                OnPropertyChanged(nameof(IsGlobalShaderButtonEnabled));
                if (_hasInitialized && !_isLoadingSettings)
                    DeployAllShaders();
            }
            // Force a full refresh when the RenoDX data source is changed so the new
            // source takes effect immediately without requiring a manual refresh.
            if (e.PropertyName == nameof(SettingsViewModel.RenoDxDbSource) && _hasInitialized)
            {
                _crashReporter.Log($"[MainViewModel] RenoDxDbSource changed to '{_settingsViewModel.RenoDxDbSource}' — triggering refresh");
                _ = RefreshAsync();
            }
        };
        // Subscribe to installer events — on install we'll perform a full refresh
        LoadNameMappings();
        LoadThemeAndDensity();
        _nexusUpdateService.LoadBaselines();

        // Wire InstallCompleted → UpdateLogService so batch updates (AutoUpdateService)
        // are captured in the update log, not just user-initiated installs.
        _installer.InstallCompleted += record =>
        {
            try
            {
                // Read the version from the installed file — it's on disk at this point
                var version = AuxInstallService.ReadInstalledVersion(record.InstallPath, record.AddonFileName);

                // Derive a friendly mod name from the addon filename:
                // "renodx-onimusha-wots.addon64" → "onimusha-wots"
                var modId = System.IO.Path.GetFileNameWithoutExtension(record.AddonFileName ?? "");
                if (modId.StartsWith("renodx-", StringComparison.OrdinalIgnoreCase))
                    modId = modId.Substring(7);

                App.Services.GetRequiredService<IUpdateLogService>().Record(new Models.UpdateLogEntry
                {
                    Timestamp     = DateTime.UtcNow,
                    Category      = "RenoDX",
                    ComponentName = record.GameName,
                    OldVersion    = record.PreviousVersion,
                    NewVersion    = version ?? (string.IsNullOrEmpty(modId) ? record.AddonFileName ?? "" : modId),
                });
            }
            catch { /* never let update log errors surface */ }
        };
    }

    // --- persisted settings: delegated to GameNameService ---
    private Dictionary<string, string> _nameMappings => _gameNameService.NameMappings;
    /// <summary>Persisted install-path → user-chosen name.  Applied after every detection scan so renames survive Refresh.</summary>
    private Dictionary<string, string> _gameRenames => _gameNameService.GameRenames;

    private readonly ILumaService _lumaService;
    private readonly IReShadeUpdateService _rsUpdateService;
    private readonly INormalReShadeUpdateService _normalRsUpdateService;
    private readonly ReShadeNightlyService _rsNightlyService;
    private List<LumaMod> _lumaMods = new();
    private Dictionary<string, LumaGenericGameEntry> _lumaGenericEntries = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string> _lumaEnabledGames => _gameNameService.LumaEnabledGames;
    /// <summary>
    /// Games the user has explicitly disabled Luma for — prevents automatic Luma enabling
    /// from re-enabling Luma on every refresh.
    /// </summary>
    private HashSet<string> _lumaDisabledGames => _gameNameService.LumaDisabledGames;
    /// <summary>Games configured to use normal (non-addon) ReShade.</summary>
    private HashSet<string> _normalReShadeGames => _gameNameService.NormalReShadeGames;
    /// <summary>
    /// Games in this set are excluded from all wiki matching.
    /// Their cards show a Discord link instead of an install button.
    /// </summary>
    private HashSet<string> _wikiExclusions => _gameNameService.WikiExclusions;
    /// <summary>
    /// Manifest-driven unlinks: games in this set ignore their fuzzy wiki match
    /// and fall through to the generic engine addon instead.
    /// </summary>
    private HashSet<string> _manifestWikiUnlinks = new(ManifestService.ManifestKeyComparer.Instance);

    // VerboseLogging change handling delegated to SettingsViewModel

    partial void OnLumaFeatureEnabledChanged(bool value)
    {
        foreach (var c in _allCards) c.LumaFeatureEnabled = value;
    }

    partial void OnSelectedGameChanged(GameCardViewModel? oldValue, GameCardViewModel? newValue)
    {
        if (oldValue != null) oldValue.IsSelected = false;
        if (newValue != null)
        {
            newValue.IsSelected = true;
            // Only persist the selection after initial load is complete,
            // so the saved LastSelectedGameName isn't overwritten by auto-select.
            // Store as composite key: "GameName|Store"
            if (HasInitialized)
            {
                var newKey = GameKey.FromCard(newValue.GameName, newValue.Source).ToKey();
                _crashReporter.Log($"[MainViewModel.OnSelectedGameChanged] Saving selection: '{newKey}' (was: '{LastSelectedGameName}')");
                LastSelectedGameName = newKey;
            }
        }
    }

    /// <summary>Games for which the user has toggled UE-Extended ON.</summary>
    private HashSet<string> _ueExtendedGames => _gameNameService.UeExtendedGames;
    private HashSet<string> _updateAllExcludedReShade => _gameNameService.UpdateAllExcludedReShade;
    private HashSet<string> _updateAllExcludedRenoDx => _gameNameService.UpdateAllExcludedRenoDx;
    private HashSet<string> _updateAllExcludedUl => _gameNameService.UpdateAllExcludedUl;
    private HashSet<string> _updateAllExcludedDc => _gameNameService.UpdateAllExcludedDc;
    private HashSet<string> _updateAllExcludedOs => _gameNameService.UpdateAllExcludedOs;
    private HashSet<string> _updateAllExcludedRef => _gameNameService.UpdateAllExcludedRef;
    /// <summary>Games with the RHI overlay switched off. Composite-keyed "GameName|Store".</summary>
    private HashSet<string> _overlayDisabledGames => _gameNameService.OverlayDisabledGames;
    private Dictionary<string, string> _perGameShaderMode => _gameNameService.PerGameShaderMode;
    /// <summary>Per-game Vulkan rendering path preferences. Key = game name, Value = "DirectX" or "Vulkan".</summary>
    private Dictionary<string, string> _vulkanRenderingPaths => _gameNameService.VulkanRenderingPaths;
    /// <summary>Per-game bitness overrides. Key = game name, Value = "32" or "64". Absent = auto-detect.</summary>
    private Dictionary<string, string> _bitnessOverrides => _gameNameService.BitnessOverrides;
    /// <summary>Per-game API overrides. Key = game name, Value = list of GraphicsApiType names that are ON. Absent = auto-detect.</summary>
    private Dictionary<string, List<string>> _apiOverrides => _gameNameService.ApiOverrides;
    /// <summary>Per-game ReShade channel overrides. Key = game name, Value = "Stable" or "Nightly". Absent = use global default.</summary>
    private Dictionary<string, string> _reShadeChannelOverrides => _gameNameService.ReShadeChannelOverrides;
    /// <summary>Per-game DXVK variant overrides. Key = game name, Value = "Development", "Stable", or "LiliumHdr". Absent = use global default.</summary>
    private Dictionary<string, string> _dxvkVariantOverrides => _gameNameService.DxvkVariantOverrides;
    /// <summary>Session-scoped flag — true after the global Vulkan layer warning has been shown once this session.</summary>
    private bool _vulkanLayerWarningShownThisSession = false;

    /// <summary>When true, the next CheckForUpdatesAsync call bypasses the cooldown timer (e.g. Full Refresh).</summary>
    private bool _forceUpdateCheck;

    // Dispatcher reference for cross-thread UI updates
    private Microsoft.UI.Dispatching.DispatcherQueue? DispatcherQueue { get; set; }
    public void SetDispatcher(Microsoft.UI.Dispatching.DispatcherQueue dq)
    {
        DispatcherQueue = dq;
        PropagateDispatcherToCards();
    }

    /// <summary>
    /// Propagates the DispatcherQueue to all cards so FadeMessage can dispatch to the UI thread.
    /// Called after SetDispatcher and whenever _allCards is reassigned.
    /// </summary>
    private void PropagateDispatcherToCards()
    {
        if (DispatcherQueue == null) return;
        foreach (var card in _allCards)
            card.DispatcherQueue = DispatcherQueue;
    }

    /// <summary>Store the background shader-pack download task so InitializeAsync can await it.</summary>
    public void SetShaderPackReadyTask(Task task) => _shaderPackReadyTask = task;

    /// <summary>
    /// After ApplyManifestOverrides: checks manifest-added/changed shader packs for updates.
    /// Chained after the startup check (so the per-pack locks don't skip anything) and folded into
    /// _shaderPackReadyTask so SyncShaders deploys the updated files.
    /// </summary>
    private void QueueManifestShaderPackCheck()
    {
        var previous = _shaderPackReadyTask;
        var includeAll = Settings.CacheAllShaders;
        var task = Task.Run(async () =>
        {
            if (previous != null)
            {
                try { await previous; }
                catch (Exception ex) { _crashReporter.Log($"[MainViewModel.QueueManifestShaderPackCheck] Startup shader check failed — {ex.Message}"); }
            }
            try { await _shaderPackService.EnsureManifestPacksAsync(includeAll); }
            catch (Exception ex) { _crashReporter.Log($"[MainViewModel.QueueManifestShaderPackCheck] Manifest shader pack check failed — {ex.Message}"); }
        });
        _shaderPackReadyTask = task;
    }

}
