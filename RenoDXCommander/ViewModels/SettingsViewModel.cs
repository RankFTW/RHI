using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using RenoDXCommander.Services;

namespace RenoDXCommander.ViewModels;

/// <summary>
/// Owns settings persistence (load/save settings file), theme, density,
/// verbose logging, shader pack selection, and related computed UI properties.
/// Extracted from MainViewModel per Requirement 1.1.
/// </summary>
public partial class SettingsViewModel : ObservableObject
{
    // Cached DPAPI ciphertext for unchanged NexusApiKey so repeated saves remain byte-identical.
    private string? _cachedNexusPlaintext;
    private string? _cachedNexusCiphertext;

    [ObservableProperty] private bool _skipUpdateCheck;
    [ObservableProperty] private bool _betaOptIn;
    [ObservableProperty] private bool _verboseLogging;
    [ObservableProperty] private string _lastSeenVersion = "";
    [ObservableProperty] private List<string> _selectedShaderPacks = new();
    [ObservableProperty] private string _addonWatchFolder = "";
    [ObservableProperty] private bool _useCustomShaders;
    [ObservableProperty] private bool _globalShadersOff;
    [ObservableProperty] private string _screenshotPath = "";
    [ObservableProperty] private string _overlayHotkey = "36,0,0,0";
    [ObservableProperty] private string _screenshotHotkey = "44,0,0,0";
    [ObservableProperty] private string _ulOsdHotkey = "F12";
    [ObservableProperty] private bool _ulSharedPresets = false;
    [ObservableProperty] private bool _ulDlssHooks = true;
    [ObservableProperty] private int _ulTargetFps; // 0 = off/disabled
    [ObservableProperty] private string _ulPacingPreference = UlV4Rules.DefaultPacingPreference; // v4 pacing_preference: latency | balanced | smooth
    [ObservableProperty] private string _osHotkey = "Insert";
    [ObservableProperty] private string _osGpuType = "NVIDIA";
    /// <summary>OptiScaler version for games that don't have one chosen: "Stable", "Nightly", "DlssNr" or "F5".</summary>
    [ObservableProperty] private string _osDefaultVariant = "Stable";
    /// <summary>Delete old OptiScaler Nightly builds when a new one is downloaded (keeps the newest and pinned builds).</summary>
    [ObservableProperty] private bool _osNightlyCleanup;
    /// <summary>RHI's own interface size in percent (on top of Windows scaling). 100 = normal.</summary>
    [ObservableProperty] private int _uiScale = 100;
    /// <summary>Colour theme id (ThemePresets: "Default", "OledBlack", …, or "Custom").</summary>
    [ObservableProperty] private string _colorTheme = "Default";
    /// <summary>UI language (Services/Localization.cs): a Languages file code ("fr", "zh-CN"), "en", or "" = follow Windows.
    /// Read at startup by App.OnLaunched; a change applies after a restart.</summary>
    [ObservableProperty] private string _uiLanguage = "";
    /// <summary>Colours picked for the Custom theme ("Background=#RRGGBB;Panel=…"). Empty = not set yet.</summary>
    [ObservableProperty] private string _customThemeColors = "";
    /// <summary>GitHub repository used for Luma Framework downloads and update checks ("Filoppi/Luma-Framework" or "Izueh/Luma-Framework").</summary>
    public string LumaRepo { get; set; } = Services.LumaSource.DefaultRepo;
    /// <summary>Standalone Luma (Settings › Luma): install ReShade beside Luma as ReShade64.dll / ReShade32.dll. Default on.</summary>
    public bool LumaInstallsReShade { get; set; } = true;
    /// <summary>Standalone Luma menu key ([Luma] OverlayKey in Luma.toml, a Win32 virtual-key code). 0 = Luma's default (Insert).</summary>
    public int LumaMenuKey { get; set; }
    /// <summary>Default Anti-Deadzone stick settings applied when installing Anti-Deadzone into a game (Settings › Miscellaneous).</summary>
    public string AntiDeadzoneDefaultShape { get; set; } = "circle";
    public double AntiDeadzoneDefaultLeft { get; set; }
    public double AntiDeadzoneDefaultLeftBuffer { get; set; }
    public double AntiDeadzoneDefaultRight { get; set; }
    public double AntiDeadzoneDefaultRightBuffer { get; set; }

    internal Services.StickSettings GetDefaultAntiDeadzoneSettings()
    {
        var shape = AntiDeadzoneDefaultShape is "circle" or "square" or "cross" ? AntiDeadzoneDefaultShape : "circle";
        return new Services.StickSettings(
            Enabled: true,
            Shape: shape,
            Left: Math.Clamp(AntiDeadzoneDefaultLeft, 0, 100),
            LeftBuffer: Math.Clamp(AntiDeadzoneDefaultLeftBuffer, 0, 100),
            Right: Math.Clamp(AntiDeadzoneDefaultRight, 0, 100),
            RightBuffer: Math.Clamp(AntiDeadzoneDefaultRightBuffer, 0, 100));
    }

    internal void SetDefaultAntiDeadzoneSettings(Services.StickSettings s)
    {
        AntiDeadzoneDefaultShape = s.Shape is "circle" or "square" or "cross" ? s.Shape : "circle";
        AntiDeadzoneDefaultLeft = Math.Clamp(s.Left, 0, 100);
        AntiDeadzoneDefaultLeftBuffer = Math.Clamp(s.LeftBuffer, 0, 100);
        AntiDeadzoneDefaultRight = Math.Clamp(s.Right, 0, 100);
        AntiDeadzoneDefaultRightBuffer = Math.Clamp(s.RightBuffer, 0, 100);
    }
    /// <summary>Named saved themes (Settings › Appearance › Saved themes), each a copy of Custom colours.</summary>
    public List<RenoDXCommander.Services.SavedTheme> SavedThemes { get; set; } = new();
    [ObservableProperty] private bool _osDlssInputs = true;
    [ObservableProperty] private bool _osFirstTimeWarningDismissed;
    [ObservableProperty] private bool _perGameScreenshotFolders;
    [ObservableProperty] private bool _rsVariableListUseTabs = true; // Group effect files with tabs instead of a tree
    [ObservableProperty] private string _rsOverlaySide = "Default"; // ReShade menu position in every game: Default (leave alone) | Left | Right
    [ObservableProperty] private bool _rsHideStartupBanner; // ReShade's text at the top of the screen when a game starts (ReShade 6.9+)
    [ObservableProperty] private bool _rsShippedAddonsEnabled; // false = reshade.ini disables Generic Depth + Effect Runtime Sync (RHI default)
    [ObservableProperty] private bool _addonWarningDismissed;
    [ObservableProperty] private bool _dxvkWarningDismissed;
    [ObservableProperty] private bool _mfgWarningDismissed;
    [ObservableProperty] private bool _suspendWarningDismissed;
    [ObservableProperty] private string _switchRunningGameAction = ""; // "" = Ask, "Suspend", "RunBoth"
    [ObservableProperty] private bool _engineBadgeWarningDismissed;
    [ObservableProperty] private bool _umfgReShadeWarningDismissed;
    /// <summary>"Don't show this again" on the HSF install notice (anti-cheat, other frame generation).</summary>
    [ObservableProperty] private bool _hsfNoticeDismissed;
    /// <summary>"Don't show this again" on the ReLimiter install notice about the Extras MFG mods (InstallEventHandler).</summary>
    [ObservableProperty] private bool _ulMfgModsNoticeDismissed;
    /// <summary>
    /// Frame generation mods whose anti-cheat warning was dismissed ("Don't show this again"), as a comma list of
    /// keys (UniversalMfg, MfgUnlock, Dlssg2030). See DetailPanelBuilder.Extras.AntiCheat.cs.
    /// </summary>
    [ObservableProperty] private string _antiCheatNoticesDismissed = "";
    /// <summary>Games whose one-time Valve Anti-Cheat (VAC) install warning has been dismissed (newline-separated).</summary>
    [ObservableProperty] private string _vacWarningsDismissed = "";
    /// <summary>"Don't show this again" on the closed-source notices before installing RTX Encore / 20/30 FG Unlock.</summary>
    [ObservableProperty] private bool _rtxEncoreClosedSourceDismissed;
    /// <summary>"Don't show this again" on the RTX Encore DLSS-FG + ReShade dxgi.dll warning (RTX Encore issue #133).</summary>
    [ObservableProperty] private bool _encoreDlssFgReShadeWarningDismissed;
    [ObservableProperty] private bool _dlssg2030ClosedSourceDismissed;
    [ObservableProperty] private bool _anrFgClosedSourceDismissed;
    /// <summary>GITC Uplift's NR on/off key ([Uplift] EnableKey, a Win32 virtual-key code; 0 = none, Uplift's default).</summary>
    [ObservableProperty] private int _upliftEnableKey;
    /// <summary>HSF's in-game keys (HSF.ini FrameGenKey / MfgKey / OsdKey / OsdCornerKey, Win32 virtual-key codes) RHI writes into a new HSF.ini. 0 = none: HSF's own default stays.</summary>
    [ObservableProperty] private int _hsfFrameGenKey;
    [ObservableProperty] private int _hsfMfgKey;
    [ObservableProperty] private int _hsfOsdKey;
    [ObservableProperty] private int _hsfOsdCornerKey;
    /// <summary>"Don't show this again" on the Source engine mod install dialog.</summary>
    [ObservableProperty] private bool _sourceEngineNoticeDismissed;
    /// <summary>Achievements (Spotlight panel and overlay): show the name and description of locked hidden ones.</summary>
    [ObservableProperty] private bool _showHiddenAchievements;
    /// <summary>Settings page: one tab per section instead of the long list.</summary>
    [ObservableProperty] private bool _settingsTabbed;
    [ObservableProperty] private bool _lumaRenodxCombinedWarningDismissed;
    [ObservableProperty] private List<string> _enabledGlobalAddons = new();
    [ObservableProperty] private bool _firstLaunchSetupDone;
    [ObservableProperty] private bool _globalSkipRdxUpdates;
    [ObservableProperty] private bool _globalSkipRsUpdates;
    [ObservableProperty] private bool _globalSkipUlUpdates;
    [ObservableProperty] private bool _globalSkipDcUpdates;
    [ObservableProperty] private bool _globalSkipOsUpdates;
    [ObservableProperty] private bool _globalSkipRefUpdates;
    [ObservableProperty] private bool _globalSkipDxvkUpdates;
    [ObservableProperty] private bool _globalSkipLumaUpdates;
    [ObservableProperty] private bool _cacheAllShaders = true;
    [ObservableProperty] private string _lastUpdateCheckUtc = "";
    /// <summary>Key of the Settings page section last used (jump list / scroll position), e.g. "General", "Dlss".</summary>
    [ObservableProperty] private string _settingsLastSection = "General";
    /// <summary>Game page layout: "Classic", "Tabs" (default for new users), or "Spotlight" (DetailLayoutHost / MainLayout).</summary>
    [ObservableProperty] private string _mainLayout = "Tabs";
    /// <summary>Game list order: "Name", "LastPlayed" or "Platform" (FilterViewModel.SortOrders; sort button by the search box).</summary>
    [ObservableProperty] private string _gameSortOrder = "Name";
    /// <summary>Key of the tab last shown in the Tabs layout: "Overview" or a section key.</summary>
    [ObservableProperty] private string _detailSelectedTab = "Overview";
    [ObservableProperty] private string _dxvkVariant = "LiliumHdr";
    [ObservableProperty] private string _reShadeChannel = "Stable";
    [ObservableProperty] private int _peakNits;
    [ObservableProperty] private bool _peakNitsAutoDetected;

    // The global numeric snapshot still serves RenoDX and Luma. NR Nexus only
    // treats an explicitly entered number as a peak override.
    partial void OnPeakNitsChanged(int value) => PeakNitsAutoDetected = false;

    internal void SelectAutomaticPeakNits(int detectedNits)
    {
        // A display may not report its luminance. Keep the existing RenoDX/Luma
        // snapshot in that case, but still let Nexus follow the game's display.
        if (detectedNits > 0) PeakNits = detectedNits;
        PeakNitsAutoDetected = true;
    }
    [ObservableProperty] private bool _peakNitsEnabled = true;
    [ObservableProperty] private HashSet<int> _peakNitsPresets = new() { 1, 2, 3 };

    // ── Component Auto-Update ────────────────────────────────────────────────
    /// <summary>When true, silently installs component updates in the background after an update check.</summary>
    [ObservableProperty] private bool _autoUpdateComponents;

    /// <summary>When true, defers all background update checks while a game launched through RHI is running, and runs them once it closes.</summary>
    [ObservableProperty] private bool _deferUpdatesWhileGaming;

    // ── Background Update Checks ──────────────────────────────────────────────
    /// <summary>"On" = full background checks including Nexus (default). "Minimal" = manifest fetches only; Nexus calls only on explicit user action.</summary>
    [ObservableProperty] private string _backgroundUpdateChecks = "On";

    // ── DLSS/Streamline Auto-Update ───────────────────────────────────────────
    [ObservableProperty] private bool _autoUpdateDlss;
    [ObservableProperty] private bool _autoUpdateStreamline;
    [ObservableProperty] private string _lastKnownNewestDlss = "";
    [ObservableProperty] private string _lastKnownNewestStreamline = "";
    /// <summary>Games whose automatic DLSS / Streamline update failed (DlssPendingUpdates key → version they were on),
    /// tried again at the next start. Replaced as a whole, never changed in place.</summary>
    public IReadOnlyDictionary<string, string> DlssPendingAutoUpdates { get; set; } = new Dictionary<string, string>();
    [ObservableProperty] private bool _hdrAutoToggle;
    [ObservableProperty] private List<uint> _hdrTargetDisplays = new();
    /// <summary>Display modes (Monitor / TV / ...): shows the mode switch on game pages. Modes and per-game state: GameNameService.DisplayModes.</summary>
    [ObservableProperty] private bool _displayModesEnabled;
    /// <summary>Tune button next to the game's name (Settings › Tune presets). On by default.</summary>
    [ObservableProperty] private bool _tunePresetsEnabled = true;
    // NVIDIA driver updates (docs/nvidia-driver-updates-plan.md)
    [ObservableProperty] private bool _driverUpdateNotify = true;
    /// <summary>"GameReady" or "Studio".</summary>
    [ObservableProperty] private string _driverUpdateBranch = "GameReady";
    [ObservableProperty] private string _driverUpdateSeenVersion = "";
    /// <summary>"DriverOnly", "Full" or "Custom".</summary>
    [ObservableProperty] private string _driverInstallMode = "DriverOnly";
    [ObservableProperty] private string _driverInstallComponents = "";
    [ObservableProperty] private bool _driverCleanInstall;
    [ObservableProperty] private string _lastSeenDriverVersion = "";
    // Show the HDR / Resolution launch buttons on game pages (hidden = still applied at launch)
    [ObservableProperty] private bool _showHdrLaunchButton = true;
    [ObservableProperty] private bool _showResLaunchButton = true;
    // ── Resolution Auto-Toggle ────────────────────────────────────────────────
    [ObservableProperty] private bool _resolutionAutoToggle;
    /// <summary>Target resolution key in "WxH@Hz" format. Empty = no override.</summary>
    [ObservableProperty] private string _resolutionTarget = "";

    // ── Display layout on launch (DisplayLayoutService value; "Off" = don't change) ──
    [ObservableProperty] private string _displayLayoutDefault = "Off";
    [ObservableProperty] private List<uint> _resTargetDisplays = new();
    // ── RenoDX Database source (dev-only) ─────────────────────────────────────
    /// <summary>Controls which data source feeds mod info. Values: "WikiOnly", "DbOnly", "Hybrid".</summary>
    [ObservableProperty] private string _renoDxDbSource = "DbOnly";
    [ObservableProperty] private bool _dropHelperEnabled = true;
    /// <summary>Controller support in the Spotlight layout (MainWindow.Controller.cs).</summary>
    [ObservableProperty] private bool _controllerSupport = true;
    /// <summary>Minimise RHI when it launches a game, put it back when the game closes (MainWindow.MinimiseForGame.cs).</summary>
    [ObservableProperty] private bool _minimiseWhileGameRuns;
    /// <summary>
    /// True (default): installing ReLimiter / Display Commander turns the game's NVIDIA FPS limit Off (and uninstalling
    /// clears it). False: the game's per-game driver FPS limit is left alone (SettingsHandler.LimiterDriverFps.cs).
    /// </summary>
    [ObservableProperty] private bool _limiterTurnsOffDriverFps = true;
    /// <summary>Settings › General: RHI.Cli (scripts and agents) can reach RHI over its control pipe.</summary>
    [ObservableProperty] private bool _controlPipeEnabled = true;
    /// <summary>Spotlight: show the selected Steam game's achievements (opt-in, Settings › Achievements).</summary>
    [ObservableProperty] private bool _steamAchievements;
    /// <summary>Settings › Tools › ZeroHook: the ZeroHook item in the top bar (default on).</summary>
    [ObservableProperty] private bool _showZeroHookInTopBar = true;
    /// <summary>The third-party notice shown the first time the top bar's ZeroHook is clicked has been accepted.</summary>
    [ObservableProperty] private bool _zeroHookNoticeSeen;
    /// <summary>Settings › Tools › Starlit Observatory: the Starlit Observatory item in the top bar (default on).</summary>
    [ObservableProperty] private bool _showStarlitObservatoryInTopBar = true;
    /// <summary>The third-party notice shown the first time the top bar's Starlit Observatory is clicked has been accepted.</summary>
    [ObservableProperty] private bool _starlitObservatoryNoticeSeen;
    [ObservableProperty] private bool _useSteamLibraryArt = true;   // Spotlight: the art set in the user's Steam library
    [ObservableProperty] private bool _autoSteamGridDbArt = true;   // Spotlight: SteamGridDB's top image when Steam has none (needs a key)
    /// <summary>Spotlight: show the selected Xbox game's achievements (opt-in, Settings › Achievements).</summary>
    [ObservableProperty] private bool _xboxAchievements;
    /// <summary>Backups (Settings › Tools › Backup and restore): folder the .rhibackup files go in; empty = none chosen.</summary>
    [ObservableProperty] private string _backupFolder = "";
    /// <summary>Back up automatically (at most once a day, only when something changed).</summary>
    [ObservableProperty] private bool _autoBackup;
    /// <summary>When the last backup was made (UTC, round-trip format), and the fingerprint it had.</summary>
    [ObservableProperty] private string _lastBackupUtc = "";
    [ObservableProperty] private string _lastBackupHash = "";
    /// <summary>RHI overlay: a full-screen RHI page over the game, opened with a hotkey (Settings › RHI overlay). Opt-in: off until turned on.</summary>
    [ObservableProperty] private bool _rhiOverlayEnabled;
    /// <summary>RHI overlay hotkey in ReShade's "vk,ctrl,shift,alt" format. Default Alt + ` (VK_OEM_3).</summary>
    [ObservableProperty] private string _rhiOverlayHotkey = DefaultRhiOverlayHotkey;
    public const string DefaultRhiOverlayHotkey = "192,0,0,1";
    /// <summary>
    /// Global Quick Switch hotkey in ReShade's "vk,ctrl,shift,alt" format.
    /// Empty = derived automatically from <see cref="RhiOverlayHotkey"/> + Ctrl (e.g. Alt + ` → Ctrl + Alt + `).
    /// </summary>
    [ObservableProperty] private string _quickSwitchHotkey = "";
    public const string DefaultQuickSwitchHotkey = "192,1,0,1"; // Ctrl + Alt + `
    /// <summary>Dedicated Ultra+ settings flyout hotkey in ReShade's "vk,ctrl,shift,alt" format. Default Alt + U.</summary>
    [ObservableProperty] private string _ultraPlusOverlayHotkey = DefaultUltraPlusOverlayHotkey;
    public const string DefaultUltraPlusOverlayHotkey = "85,0,0,1"; // Alt + U

    // ── Built-in Capture & Instant Replay (RHI.Capture.exe) ──────────────────
    private string _capturePreset = CapturePresets.Balanced;
    public string CapturePreset
    {
        get => _capturePreset;
        private set => SetProperty(ref _capturePreset, value);
    }

    public void ApplyCapturePreset(string name)
    {
        if (!CapturePresets.TryNormalize(name, out var preset)) return;
        if (CapturePresets.Find(preset) is { } profile)
        {
            CaptureCodec = profile.Codec;
            CaptureHdrMode = profile.Hdr;
            CaptureColorRange = CaptureProtocol.RangeLimited;
            CaptureFps = profile.Fps;
            CaptureMaxHeight = profile.Height;
            CaptureBitrateMbps = profile.Mbps;
            CaptureAudioQuality = profile.Audio;
        }
        CapturePreset = preset;
    }

    private bool MatchesCapturePreset(string name) =>
        CapturePresets.Find(name) is { } p && CaptureCodec == p.Codec && CaptureHdrMode == p.Hdr
        && CaptureColorRange == CaptureProtocol.RangeLimited && CaptureFps == p.Fps
        && CaptureMaxHeight == p.Height && CaptureBitrateMbps == p.Mbps && CaptureAudioQuality == p.Audio;

    partial void OnCaptureCodecChanged(string value) => CapturePreset = CapturePresets.Custom;
    partial void OnCaptureHdrModeChanged(string value) => CapturePreset = CapturePresets.Custom;
    partial void OnCaptureColorRangeChanged(string value) => CapturePreset = CapturePresets.Custom;
    partial void OnCaptureFpsChanged(int value) => CapturePreset = CapturePresets.Custom;
    partial void OnCaptureMaxHeightChanged(int value) => CapturePreset = CapturePresets.Custom;
    partial void OnCaptureBitrateMbpsChanged(int value) => CapturePreset = CapturePresets.Custom;
    partial void OnCaptureAudioQualityChanged(string value) => CapturePreset = CapturePresets.Custom;

    [ObservableProperty] private bool _captureEnabled;
    [ObservableProperty] private bool _captureReplayEnabled;
    [ObservableProperty] private bool _captureReplayOnlyInGame = true;
    [ObservableProperty] private int _captureReplaySeconds = 60;
    [ObservableProperty] private string _captureCodec = Services.CaptureProtocol.CodecAv1;
    [ObservableProperty] private string _captureHdrMode = Services.CaptureProtocol.HdrAuto;
    [ObservableProperty] private string _captureColorRange = Services.CaptureProtocol.RangeLimited;
    [ObservableProperty] private bool _captureFullRangeWarned;
    [ObservableProperty] private int _captureFps = 60;
    [ObservableProperty] private int _captureMaxHeight = 1440;
    [ObservableProperty] private int _captureBitrateMbps = 40;
    [ObservableProperty] private int _captureMaxFileSizeMb;
    [ObservableProperty] private string _captureMethod = Services.CaptureProtocol.MethodAuto;
    [ObservableProperty] private string _captureTarget = Services.CaptureProtocol.TargetAuto;
    [ObservableProperty] private string _captureOutputFolder = "";
    [ObservableProperty] private bool _captureIncludeCursor;
    [ObservableProperty] private bool _captureAudioEnabled = true;
    [ObservableProperty] private string _captureAudioQuality = Services.CaptureProtocol.AudioAac192;
    [ObservableProperty] private string _captureAudioChannels = Services.CaptureProtocol.AudioChannelsStereo;
    [ObservableProperty] private bool _captureMicEnabled;
    [ObservableProperty] private string _captureMicDeviceId = "";
    [ObservableProperty] private bool _captureSeparateMicTrack = true;
    [ObservableProperty] private bool _captureReplayIndicator;
    [ObservableProperty] private bool _captureRecordIndicator;
    [ObservableProperty] private string _captureIndicatorCorner = Services.CaptureProtocol.CornerBottomRight;
    [ObservableProperty] private bool _captureSoundEnabled = true;
    [ObservableProperty] private bool _captureSaveSnipToDisk = true;
    /// <summary>Primary screenshot tool: "ReShade" (default) or "RHI" (disables ReShade's KeyScreenshot so RHI owns screenshots).</summary>
    [ObservableProperty] private string _screenshotProvider = Services.CaptureProtocol.ProviderReShade;
    /// <summary>Custom folder for RHI screenshots and image snips. Empty = Pictures\RHI Pictures.</summary>
    [ObservableProperty] private string _capturePicturesFolder = "";
    /// <summary>Save RHI screenshots and image snips into a subfolder per game (default on).</summary>
    [ObservableProperty] private bool _capturePerGamePicturesFolders = true;
    /// <summary>ReShade KeyScreenshot value to write into reshade.ini ("0,0,0,0" when RHI is the main screenshot tool).</summary>
    public string EffectiveReShadeScreenshotHotkey =>
        string.Equals(ScreenshotProvider, Services.CaptureProtocol.ProviderRhi, StringComparison.OrdinalIgnoreCase)
            ? "0,0,0,0"
            : ScreenshotHotkey;
    public const string UnboundHotkey = "none";
    public const string DefaultCaptureRecordHotkey = "120,0,0,1";        // Alt + F9
    public const string DefaultCaptureReplaySaveHotkey = "121,0,0,1";    // Alt + F10
    public const string DefaultCaptureToggleReplayHotkey = "121,0,1,1";  // Shift + Alt + F10
    public const string DefaultCaptureOverlayHotkey = "90,0,0,1";        // Alt + Z
    public const string DefaultCaptureRegionRecordHotkey = "120,0,1,1";  // Shift + Alt + F9
    public const string DefaultCaptureSnipImageHotkey = "83,0,1,1";      // Shift + Alt + S
    public const string DefaultCaptureScreenshotHotkey = "112,0,0,1";    // Alt + F1
    [ObservableProperty] private string _captureRecordHotkey = DefaultCaptureRecordHotkey;
    [ObservableProperty] private string _captureReplaySaveHotkey = DefaultCaptureReplaySaveHotkey;
    [ObservableProperty] private string _captureToggleReplayHotkey = DefaultCaptureToggleReplayHotkey;
    [ObservableProperty] private string _captureOverlayHotkey = DefaultCaptureOverlayHotkey;
    [ObservableProperty] private string _captureRegionRecordHotkey = DefaultCaptureRegionRecordHotkey;
    [ObservableProperty] private string _captureSnipImageHotkey = DefaultCaptureSnipImageHotkey;
    [ObservableProperty] private string _captureScreenshotHotkey = DefaultCaptureScreenshotHotkey;

    /// <summary>
    /// Effective Quick Switch hotkey: the user's custom combo, or the Overlay hotkey with Ctrl added
    /// (or Shift added if the Overlay hotkey already uses Ctrl so they never collide).
    /// </summary>
    public string EffectiveQuickSwitchHotkey =>
        !string.IsNullOrWhiteSpace(QuickSwitchHotkey)
            ? QuickSwitchHotkey
            : DeriveDefaultQuickSwitchHotkey(RhiOverlayHotkey);

    public static string DeriveDefaultQuickSwitchHotkey(string overlayHotkey)
    {
        var (vk, shift, ctrl, alt) = HotkeyManager.ParseHotkeyString(overlayHotkey);
        if (vk <= 0) return DefaultQuickSwitchHotkey;
        return ctrl
            ? HotkeyManager.BuildHotkeyString(vk, shift: true, ctrl: true, alt: alt)
            : HotkeyManager.BuildHotkeyString(vk, shift: shift, ctrl: true, alt: alt);
    }
    /// <summary>
    /// When enabled, RHI installs RHI.QuickSwitch.addon64 into ReShade games by default so DX12 games
    /// release VRAM on suspend and can be Quick Switched (up to 2 suspended games, 3 games total).
    /// </summary>
    [ObservableProperty] private bool _quickSwitchVramAddon = false;
    [ObservableProperty] private bool _rhiOverlayController = true;
    /// <summary>RHI overlay: freeze the game's process while the overlay is open (off by default; for testing).</summary>
    [ObservableProperty] private bool _rhiOverlayPauseGame;
    /// <summary>Spotlight: where the games list (search, filters, covers) sits around the game page.</summary>
    [ObservableProperty] private SpotlightListPosition _spotlightListPosition;
    /// <summary>Spotlight: the games list is below the game page.</summary>
    public bool SpotlightShelfAtBottom => SpotlightListPosition == SpotlightListPosition.Bottom;
    /// <summary>Spotlight: the games list is a panel on the left or right of the game page.</summary>
    public bool SpotlightListAtSide => SpotlightListPosition is SpotlightListPosition.Left or SpotlightListPosition.Right;
    /// <summary>Spotlight: the games list is a movable, resizable box inside the game page.</summary>
    public bool SpotlightListInPage => SpotlightListPosition == SpotlightListPosition.Page;
    /// <summary>Spotlight: the games list uses a vertical cover grid (side panel or page box).</summary>
    public bool SpotlightListUsesGrid => SpotlightListAtSide || SpotlightListInPage;
    /// <summary>Spotlight, list at the side: where the game page sits in the space left over.</summary>
    [ObservableProperty] private SpotlightPageAlign _spotlightPageAlign;
    /// <summary>Spotlight, list at the side: covers side by side (fewer are shown when the window is too narrow).</summary>
    [ObservableProperty] private int _spotlightListColumns = SpotlightListLayout.DefaultColumns;
    /// <summary>Spotlight: keep the filter chips row always visible in the games list instead of only inside the Filters flyout.</summary>
    [ObservableProperty] private bool _spotlightFiltersAlwaysVisible;
    /// <summary>Spotlight: show the full component cards (with Install / Info / Settings buttons) directly on the page instead of compact summary tiles.</summary>
    [ObservableProperty] private bool _spotlightInlineComponents;
    /// <summary>Spotlight: user-saved named layouts (Games list cog › Saved layouts).</summary>
    public List<RenoDXCommander.Services.SavedSpotlightLayout> SavedSpotlightLayouts { get; set; } = new();
    /// <summary>Spotlight: the slide-out panel comes in from the left instead of the right.</summary>
    [ObservableProperty] private bool _spotlightPanelLeft;
    /// <summary>Spotlight: cards always shown on the game page (SpotlightCardsLayout.Parse).</summary>
    [ObservableProperty] private string _spotlightCards = "";
    /// <summary>Spotlight, from 2.9.6.10 Beta 4: width of the cards' column. Only read to convert its layout (DetailLayoutHost.PageLayout), then 0.</summary>
    [ObservableProperty] private double _spotlightCardsWidth;
    /// <summary>Spotlight: where every section goes (SpotlightPageLayout.Parse), empty = the default.</summary>
    [ObservableProperty] private string _spotlightPageLayout = "";
    /// <summary>Spotlight: the game page's width set by dragging (0 = automatic).</summary>
    [ObservableProperty] private double _spotlightPageWidth;
    /// <summary>Sizes of the window's parts, changed with Ctrl + mouse wheel over them.</summary>
    public SectionScales SectionScales { get; private set; } = new();
    /// <summary>Spotlight: the search / filters / covers strip has no panel colour of its own (it shows the page colour).</summary>
    [ObservableProperty] private bool _spotlightShelfPlain;
    /// <summary>Spotlight background mode: "Off", "Bleed", "Fullscreen", or "Custom" (static image file).</summary>
    [ObservableProperty] private string _spotlightBackdropMode = "Off";
    /// <summary>Spotlight: file path of the custom background image when SpotlightBackdropMode is "Custom".</summary>
    [ObservableProperty] private string _spotlightBackdropCustomPath = "";
    /// <summary>Spotlight: hide the game's hero banner artwork when using a custom background image.</summary>
    [ObservableProperty] private bool _spotlightBackdropCustomHideHero;
    /// <summary>Spotlight: pan/zoom transform ("panX,panY,zoom") for the global custom background image.</summary>
    [ObservableProperty] private string _spotlightBackdropCustomTransform = "";
    /// <summary>Spotlight: per-game pan/zoom transform ("panX,panY,zoom") keyed by ArtKey ("GameName|Store").</summary>
    public Dictionary<string, string> SpotlightHeroTransforms { get; } = new(StringComparer.OrdinalIgnoreCase);

    public static (double PanX, double PanY, double Zoom) ParseSpotlightArtTransform(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return (0, 0, 1.0);
        var parts = raw.Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length == 3
            && double.TryParse(parts[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var x)
            && double.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var y)
            && double.TryParse(parts[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var z))
        {
            z = Math.Clamp(z, 1.0, 3.0);
            double maxPan = 0.5 * z;
            return (Math.Clamp(x, -maxPan, maxPan), Math.Clamp(y, -maxPan, maxPan), z);
        }
        return (0, 0, 1.0);
    }

    public static string FormatSpotlightArtTransform(double panX, double panY, double zoom)
    {
        zoom = Math.Clamp(zoom, 1.0, 3.0);
        double maxPan = 0.5 * zoom;
        panX = Math.Clamp(panX, -maxPan, maxPan);
        panY = Math.Clamp(panY, -maxPan, maxPan);
        if (Math.Abs(panX) < 0.0005 && Math.Abs(panY) < 0.0005 && Math.Abs(zoom - 1.0) < 0.0005)
            return "";
        return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{panX:0.####},{panY:0.####},{zoom:0.###}");
    }

    public (double PanX, double PanY, double Zoom) GetSpotlightArtTransform(string? artKey, bool isCustomBackdrop)
    {
        if (isCustomBackdrop)
            return ParseSpotlightArtTransform(SpotlightBackdropCustomTransform);
        if (!string.IsNullOrWhiteSpace(artKey) && SpotlightHeroTransforms.TryGetValue(artKey, out var raw))
            return ParseSpotlightArtTransform(raw);
        return (0, 0, 1.0);
    }

    public void SetSpotlightArtTransform(string? artKey, bool isCustomBackdrop, double panX, double panY, double zoom)
    {
        var formatted = FormatSpotlightArtTransform(panX, panY, zoom);
        if (isCustomBackdrop)
        {
            SpotlightBackdropCustomTransform = formatted;
            return;
        }
        if (string.IsNullOrWhiteSpace(artKey)) return;
        if (string.IsNullOrEmpty(formatted))
            SpotlightHeroTransforms.Remove(artKey);
        else
            SpotlightHeroTransforms[artKey] = formatted;
    }
    /// <summary>Spotlight backdrop artwork opacity percentage (10-85, default 35).</summary>
    [ObservableProperty] private int _spotlightBackdropOpacity = 35;
    /// <summary>Spotlight card surface opacity percentage when a background mode is active (45-100, default 80).</summary>
    [ObservableProperty] private int _spotlightCardOpacity = 80;
    /// <summary>Spotlight: extend background artwork behind the top bar and bottom status bar with translucent tint (issue #284).</summary>
    [ObservableProperty] private bool _spotlightTransparentBars;
    /// <summary>Spotlight: apply translucent dark-glass surface to slide-over side panels (issue #284).</summary>
    [ObservableProperty] private bool _spotlightTransparentSidePanels;
    /// <summary>Hide visible scrollbars in the main game view, cards and side panels while keeping scrolling active (issue #285).</summary>
    [ObservableProperty] private bool _hideMainScrollbars;
    /// <summary>Extras (Tabs / Spotlight): names and buttons only, no descriptions or requirements.</summary>
    [ObservableProperty] private bool _extrasCompact;
    /// <summary>Extras components hidden from every game's list (ExtraIds). Where one is installed it still shows.</summary>
    public HashSet<string> HiddenExtras { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Spotlight banner height set by dragging its bottom edge; 0 = automatic (follows the window width).</summary>
    [ObservableProperty] private double _spotlightHeroHeight;
    /// <summary>Spotlight side panel width in layout units; 0 = automatic (62% of the page, 560-980).</summary>
    [ObservableProperty] private double _spotlightPanelWidth;
    /// <summary>Spotlight cover size set by dragging the cover strip's edge (1 = 120 x 180).</summary>
    [ObservableProperty] private double _spotlightCoverScale = 1.0;
    /// <summary>Top bar size in percent (every layout), on top of the interface size. Drag its bottom edge or Settings › General.</summary>
    [ObservableProperty] private int _topBarScale = 100;
    /// <summary>RHI's top bar takes the place of Windows' title bar (issue #246; MainWindow.TitleBarMode.cs). Off by default.</summary>
    [ObservableProperty] private bool _topBarInTitleBar;
    /// <summary>Game list size in percent (Classic+ and Tabs), on top of the interface size; its width follows. Drag its right edge or Settings › General.</summary>
    [ObservableProperty] private int _gameListScale = 100;
    /// <summary>What's New: text size (+ / - buttons) and whether the version list + search are hidden.</summary>
    [ObservableProperty] private double _patchNotesFontSize = 12;
    [ObservableProperty] private bool _patchNotesNavHidden;
    [ObservableProperty] private bool _closeToTray;
    [ObservableProperty] private bool _recentGamesMenu;
    [ObservableProperty] private bool _startWithWindows;
    [ObservableProperty] private List<string> _recentLaunches = new();

    // ── Nexus Mods integration (dev-unlocked only) ────────────────────────────
    [ObservableProperty] private string _nexusApiKey = "";
    [ObservableProperty] private bool _nexusIsPremium;
    [ObservableProperty] private string _nexusUsername = "";

    // ── GitHub OAuth (device flow) ─────────────────────────────────────────────
    /// <summary>OAuth token obtained via GitHub Device Flow. Never logged.</summary>
    [ObservableProperty] private string _gitHubOAuthToken = "";
    /// <summary>GitHub login name of the authenticated user.</summary>
    [ObservableProperty] private string _gitHubUsername = "";

    // ── Digital Vibrance ──────────────────────────────────────────────────────
    /// <summary>Per-display DVC values. Key = display index (string), Value = 0-100.</summary>
    public Dictionary<string, int> DigitalVibranceSettings { get; set; } = new();

    // ── Detail panel section collapse state ───────────────────────────────────
    /// <summary>
    /// Section keys that are currently collapsed in the detail panel.
    /// Keys: the section keys in DefaultSectionOrder
    /// Absent = expanded (default).
    /// </summary>
    public HashSet<string> CollapsedDetailSections { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    // ── Detail panel section order ────────────────────────────────────────────
    /// <summary>
    /// Ordered list of section keys for the detail panel.
    /// Default order: Components, NeuralRendering, NvidiaProfileDlss, NvidiaProfileDriver, Experimental, Management, Extras.
    /// (Game Overrides was removed in 2.9.6.3: its key is dropped from saved orders and collapse states on load.)
    /// Absent or incomplete = use default order.
    /// </summary>
    public static readonly IReadOnlyList<string> DefaultSectionOrder = new[]
        { "Components", "NeuralRendering", "NvidiaProfileDlss", "NvidiaProfileDriver", "Experimental", "Management", "Extras", "RecommendedMods" };

    public List<string> DetailSectionOrder { get; set; } = new(DefaultSectionOrder);

    // ── DLSS/Streamline Defaults ──────────────────────────────────────────────
    [ObservableProperty] private string _defaultDlssVersion = "";
    [ObservableProperty] private string _defaultDlssdVersion = "";
    [ObservableProperty] private string _defaultDlssgVersion = "";
    [ObservableProperty] private string _defaultDlssnrVersion = "";
    [ObservableProperty] private string _defaultStreamlineVersion = "";
    [ObservableProperty] private uint _defaultSrPreset = 0;
    [ObservableProperty] private uint _defaultRrPreset = 0;
    [ObservableProperty] private uint _defaultFgPreset = 0;
    [ObservableProperty] private uint _defaultNrPreset = 0;
    [ObservableProperty] private uint _defaultSrRenderScale = 0;
    [ObservableProperty] private uint _defaultRrRenderScale = 0;
    /// <summary>When true, Quick Apply / Batch Deploy will enable the NVIDIA driver DLL override for DLSS SR.</summary>
    [ObservableProperty] private bool _defaultSrDriverOverride = false;
    /// <summary>When true, Quick Apply / Batch Deploy will enable the NVIDIA driver DLL override for DLSS RR.</summary>
    [ObservableProperty] private bool _defaultRrDriverOverride = false;
    /// <summary>When true, Quick Apply / Batch Deploy will enable the NVIDIA driver DLL override for DLSS FG.</summary>
    [ObservableProperty] private bool _defaultFgDriverOverride = false;

    /// <summary>
    /// Optional callback invoked after any settings-specific property changes,
    /// so that MainViewModel can persist the full settings bundle.
    /// </summary>
    public Action? SettingsChanged { get; set; }

    /// <summary>
    /// Guard flag — true while settings are being loaded so that
    /// property-change handlers don't trigger saves mid-load.
    /// </summary>
    public bool IsLoadingSettings { get; set; }

    // ── Verbose logging ───────────────────────────────────────────────────────────

    partial void OnVerboseLoggingChanged(bool value)
    {
        CrashReporter.VerboseLogging = value;
    }

    // ── Settings file I/O ─────────────────────────────────────────────────────────

    // All settings.json access goes through SettingsFile (shared lock, .bak, corrupt-file recovery).
    public static Dictionary<string, string> LoadSettingsFile() => SettingsFile.Load();

    public static Dictionary<string, string> LoadSettingsFile(out SafeJsonFile.LoadStatus status) =>
        SettingsFile.Load(out status);

    /// <summary>Read-modify-write of settings.json under the shared lock.</summary>
    public static bool UpdateSettingsFile(Action<Dictionary<string, string>> mutate, string callerTag) =>
        SettingsFile.Update(mutate, callerTag);

    /// <summary>
    /// Loads settings-specific values (SkipUpdateCheck, VerboseLogging,
    /// LastSeenVersion, SelectedShaderPacks) from the given settings dictionary.
    /// Called by MainViewModel during LoadNameMappings.
    /// </summary>
    public void LoadSettingsFromDict(Dictionary<string, string> s)
    {
        if (s.TryGetValue("SkipUpdateCheck", out var sucVal))
            SkipUpdateCheck = sucVal == "true";

        // "Get beta updates" (rhi-beta). Saved as GetBetaUpdates: the old BetaOptIn key (RDXC-era beta
        // channel, no UI for years) is ignored on purpose so nobody is moved to betas without choosing it.
        if (s.TryGetValue("GetBetaUpdates", out var boVal))
            BetaOptIn = boVal == "true";

        if (s.TryGetValue("VerboseLogging", out var vlVal))
            VerboseLogging = vlVal == "true";

        if (s.TryGetValue("LastSeenVersion", out var lsvVal))
            LastSeenVersion = lsvVal ?? "";

        // Migration: retain SelectedShaderPacks only when the persisted mode
        // was "Select".  Any other value (or absent key) means the user was on
        // an old mode — start with an empty selection.
        var wasSelectMode = s.TryGetValue("ShaderDeployMode", out var sdm)
                            && string.Equals(sdm, "Select", StringComparison.OrdinalIgnoreCase);

        if (wasSelectMode && s.TryGetValue("SelectedShaderPacks", out var sspVal))
        {
            try
            {
                SelectedShaderPacks = JsonSerializer.Deserialize<List<string>>(sspVal) ?? new();
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[SettingsViewModel.LoadSettingsFromDict] Failed to deserialize SelectedShaderPacks — {ex.Message}");
                SelectedShaderPacks = new();
            }
        }
        else
        {
            SelectedShaderPacks = new();
        }

        // Ensure Lilium is included by default on fresh installs (no prior selection),
        // but respect the user's choice if they previously saved a selection without it.
        if (!wasSelectMode && SelectedShaderPacks.Count == 0)
        {
            if (!SelectedShaderPacks.Contains("Lilium", StringComparer.OrdinalIgnoreCase))
                SelectedShaderPacks.Add("Lilium");
        }

        if (s.TryGetValue("UseCustomShaders", out var ucsVal))
            UseCustomShaders = ucsVal == "true";

        if (s.TryGetValue("GlobalShadersOff", out var gsoffVal))
            GlobalShadersOff = gsoffVal == "true";

        if (s.TryGetValue("AddonWatchFolder", out var awfVal))
            AddonWatchFolder = awfVal ?? "";

        if (s.TryGetValue("ScreenshotPath", out var spVal))
            ScreenshotPath = spVal ?? "";

        if (s.TryGetValue("OverlayHotkey", out var ohVal))
            OverlayHotkey = ohVal ?? "36,0,0,0";

        if (s.TryGetValue("ScreenshotHotkey", out var sshVal))
            ScreenshotHotkey = sshVal ?? "44,0,0,0";

        if (s.TryGetValue("UlOsdHotkey", out var ulhVal))
            UlOsdHotkey = ulhVal ?? "F12";

        if (s.TryGetValue("UlSharedPresets", out var ulspVal))
            UlSharedPresets = ulspVal == "true";

        if (s.TryGetValue("UlDlssHooks", out var uldhVal))
            UlDlssHooks = uldhVal == "true";

        if (s.TryGetValue("UlTargetFps", out var ultfVal) && int.TryParse(ultfVal, out var ultfInt))
            UlTargetFps = ultfInt;

        if (s.TryGetValue("UlPacingPreference", out var ulppVal) && UlV4Rules.NormalizePacing(ulppVal) is { } ulpp)
            UlPacingPreference = ulpp;

        if (s.TryGetValue("OsHotkey", out var oshVal))
            OsHotkey = oshVal ?? "Insert";

        if (s.TryGetValue("OsGpuType", out var ogtVal))
            OsGpuType = ogtVal ?? "NVIDIA";
        // Forks are only known once the manifest loads: keep the saved value (GetOsVariant falls back if it's gone)
        if (s.TryGetValue("OsDefaultVariant", out var odvVal)
            && (OsVariants.IsKnown(odvVal) || OsVariants.IsFork(odvVal) || OsVariants.IsCustom(odvVal)))
            OsDefaultVariant = odvVal;
        if (s.TryGetValue("OsNightlyCleanup", out var oncVal)) OsNightlyCleanup = oncVal == "true"; // default false
        if (s.TryGetValue("UiScale", out var uisVal) && int.TryParse(uisVal, out var uis))
            UiScale = Math.Clamp(uis, 50, 200);

        if (s.TryGetValue("OsDlssInputs", out var odiVal))
            OsDlssInputs = odiVal == "true";

        if (s.TryGetValue("OsFirstTimeWarningDismissed", out var osftwVal))
            OsFirstTimeWarningDismissed = osftwVal == "true";

        if (s.TryGetValue("PerGameScreenshotFolders", out var pgsfVal))
            PerGameScreenshotFolders = pgsfVal == "true";

        if (s.TryGetValue("RsVariableListUseTabs", out var rsTabsVal))
            RsVariableListUseTabs = rsTabsVal != "false"; // default true

        if (s.TryGetValue("RsShippedAddonsEnabled", out var rsShipVal))
            RsShippedAddonsEnabled = rsShipVal == "true";

        if (s.TryGetValue("RsOverlaySide", out var rsSideVal))
            RsOverlaySide = Services.ReShadeOverlayDock.Normalize(rsSideVal);

        if (s.TryGetValue("RsHideStartupBanner", out var rsBannerVal))
            RsHideStartupBanner = rsBannerVal == "true";

        if (s.TryGetValue("AddonWarningDismissed", out var awdVal))
            AddonWarningDismissed = awdVal == "true";
        if (s.TryGetValue("SuspendWarningDismissed", out var swdVal))
            SuspendWarningDismissed = swdVal == "true";
        if (s.TryGetValue("SwitchRunningGameAction", out var swgVal))
            SwitchRunningGameAction = swgVal ?? "";

        if (s.TryGetValue("DxvkWarningDismissed", out var dwdVal))
            DxvkWarningDismissed = dwdVal == "true";

        if (s.TryGetValue("MfgWarningDismissed", out var mwdVal))
            MfgWarningDismissed = mwdVal == "true";

        if (s.TryGetValue("EngineBadgeWarningDismissed", out var ebwdVal))
            EngineBadgeWarningDismissed = ebwdVal == "true";

        if (s.TryGetValue("UmfgReShadeWarningDismissed", out var urwdVal))
            UmfgReShadeWarningDismissed = urwdVal == "true";
        if (s.TryGetValue("HsfNoticeDismissed", out var hsfndVal))
            HsfNoticeDismissed = hsfndVal == "true";
        if (s.TryGetValue("UlMfgModsNoticeDismissed", out var ulmfgVal))
            UlMfgModsNoticeDismissed = ulmfgVal == "true";
        if (s.TryGetValue("AntiCheatNoticesDismissed", out var acndVal))
            AntiCheatNoticesDismissed = acndVal ?? "";
        if (s.TryGetValue("VacWarningsDismissed", out var vacVal))
            VacWarningsDismissed = vacVal ?? "";
        if (s.TryGetValue("RtxEncoreClosedSourceDismissed", out var recsVal))
            RtxEncoreClosedSourceDismissed = recsVal == "true";
        if (s.TryGetValue("EncoreDlssFgReShadeWarningDismissed", out var edrwVal))
            EncoreDlssFgReShadeWarningDismissed = edrwVal == "true";
        if (s.TryGetValue("Dlssg2030ClosedSourceDismissed", out var d23csVal))
            Dlssg2030ClosedSourceDismissed = d23csVal == "true";
        if (s.TryGetValue("AnrFgClosedSourceDismissed", out var anrcsVal))
            AnrFgClosedSourceDismissed = anrcsVal == "true";
        foreach (var (hsfName, apply) in new (string, Action<int>)[] { ("HsfFrameGenKey", v => HsfFrameGenKey = v), ("HsfMfgKey", v => HsfMfgKey = v), ("HsfOsdKey", v => HsfOsdKey = v), ("HsfOsdCornerKey", v => HsfOsdCornerKey = v) })
            if (s.TryGetValue(hsfName, out var hsfKeyVal) && int.TryParse(hsfKeyVal, out var hsfKey) && hsfKey is >= 0 and <= 255)
                apply(hsfKey);
        if (s.TryGetValue("UpliftEnableKey", out var upKeyVal) && int.TryParse(upKeyVal, out var upKey) && upKey is >= 0 and <= 255)
            UpliftEnableKey = upKey;
        LumaRepo = s.TryGetValue("LumaRepo", out var lrVal) ? Services.LumaSource.NormalizeRepo(lrVal) : Services.LumaSource.DefaultRepo;
        Services.LumaSource.SetConfiguredRepo(LumaRepo);
        if (s.TryGetValue("LumaInstallsReShade", out var lirVal)) LumaInstallsReShade = lirVal != "false"; // default true
        if (s.TryGetValue("LumaMenuKey", out var lmkVal) && int.TryParse(lmkVal, out var lmk) && lmk is >= 0 and <= 254) LumaMenuKey = lmk;
        if (s.TryGetValue("AntiDeadzoneDefaultShape", out var adShapeVal) && adShapeVal is "circle" or "square" or "cross")
            AntiDeadzoneDefaultShape = adShapeVal;
        if (s.TryGetValue("AntiDeadzoneDefaultLeft", out var adLeftVal)
            && double.TryParse(adLeftVal, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var adLeft)
            && double.IsFinite(adLeft))
            AntiDeadzoneDefaultLeft = Math.Clamp(adLeft, 0, 100);
        if (s.TryGetValue("AntiDeadzoneDefaultLeftBuffer", out var adLeftBufVal)
            && double.TryParse(adLeftBufVal, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var adLeftBuf)
            && double.IsFinite(adLeftBuf))
            AntiDeadzoneDefaultLeftBuffer = Math.Clamp(adLeftBuf, 0, 100);
        if (s.TryGetValue("AntiDeadzoneDefaultRight", out var adRightVal)
            && double.TryParse(adRightVal, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var adRight)
            && double.IsFinite(adRight))
            AntiDeadzoneDefaultRight = Math.Clamp(adRight, 0, 100);
        if (s.TryGetValue("AntiDeadzoneDefaultRightBuffer", out var adRightBufVal)
            && double.TryParse(adRightBufVal, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var adRightBuf)
            && double.IsFinite(adRightBuf))
            AntiDeadzoneDefaultRightBuffer = Math.Clamp(adRightBuf, 0, 100);

        if (s.TryGetValue("SourceEngineNoticeDismissed", out var sendVal))
            SourceEngineNoticeDismissed = sendVal == "true";
        if (s.TryGetValue("ShowHiddenAchievements", out var shaVal))
            ShowHiddenAchievements = shaVal == "true";
        if (s.TryGetValue("SettingsTabbed", out var stVal))
            SettingsTabbed = stVal == "true";

        if (s.TryGetValue("EnabledGlobalAddons", out var egaVal))
        {
            try
            {
                var addons = JsonSerializer.Deserialize<List<string>>(egaVal) ?? new();
                // Migration: remove old "RenoDX DLSS5" name — renamed to "DLSS5 Tool"
                addons.RemoveAll(a => a.Equals("RenoDX DLSS5", StringComparison.OrdinalIgnoreCase));
                // Migration: remove NR addons that moved out of the addon picker
                addons.RemoveAll(a => a.Equals("DLSS5 Tool",           StringComparison.OrdinalIgnoreCase)
                                   || a.Equals("DLSS Tool (ShortFuse)", StringComparison.OrdinalIgnoreCase)
                                   || a.Equals("MFG Ada Unlock",        StringComparison.OrdinalIgnoreCase)
                                   || a.Equals("DLSS5 Feeder",          StringComparison.OrdinalIgnoreCase)
                                   || a.Equals("DLSS5 DX11 Bridge",     StringComparison.OrdinalIgnoreCase)
                                   || a.Equals("BFI Presenter",         StringComparison.OrdinalIgnoreCase));
                EnabledGlobalAddons = addons;
            }
            catch { EnabledGlobalAddons = new(); }
        }

        if (s.TryGetValue("FirstLaunchSetupDone", out var flsdVal))
            FirstLaunchSetupDone = flsdVal == "true";

        if (s.TryGetValue("GlobalSkipRdxUpdates", out var gsrVal)) GlobalSkipRdxUpdates = gsrVal == "true";
        if (s.TryGetValue("GlobalSkipRsUpdates", out var gssVal)) GlobalSkipRsUpdates = gssVal == "true";
        if (s.TryGetValue("GlobalSkipUlUpdates", out var gsuVal)) GlobalSkipUlUpdates = gsuVal == "true";
        if (s.TryGetValue("GlobalSkipDcUpdates", out var gsdVal)) GlobalSkipDcUpdates = gsdVal == "true";
        if (s.TryGetValue("GlobalSkipOsUpdates", out var gsoVal)) GlobalSkipOsUpdates = gsoVal == "true";
        if (s.TryGetValue("GlobalSkipRefUpdates", out var gsrefVal)) GlobalSkipRefUpdates = gsrefVal == "true";
        if (s.TryGetValue("GlobalSkipDxvkUpdates", out var gsdxVal)) GlobalSkipDxvkUpdates = gsdxVal == "true";
        if (s.TryGetValue("GlobalSkipLumaUpdates", out var gslVal)) GlobalSkipLumaUpdates = gslVal == "true";
        if (s.TryGetValue("CacheAllShaders", out var casVal)) CacheAllShaders = casVal != "false"; // default true
        if (s.TryGetValue("LastUpdateCheckUtc", out var luc)) LastUpdateCheckUtc = luc;
        if (s.TryGetValue("SettingsLastSection", out var slsVal) && !string.IsNullOrWhiteSpace(slsVal)) SettingsLastSection = slsVal;
        if (s.TryGetValue("MainLayout", out var mlVal) && !string.IsNullOrWhiteSpace(mlVal)) MainLayout = mlVal;
        if (s.TryGetValue("GameSortOrder", out var gameSortVal) && FilterViewModel.SortOrders.Contains(gameSortVal, StringComparer.OrdinalIgnoreCase))
            GameSortOrder = FilterViewModel.SortOrders.First(o => o.Equals(gameSortVal, StringComparison.OrdinalIgnoreCase));
        if (s.TryGetValue("DetailSelectedTab", out var dstVal) && !string.IsNullOrWhiteSpace(dstVal)) DetailSelectedTab = dstVal;
        if (s.TryGetValue("DxvkVariant", out var dvVal)) DxvkVariant = dvVal ?? "LiliumHdr";
        if (s.TryGetValue("ReShadeChannel", out var rscVal)) ReShadeChannel = rscVal ?? "Stable";
        if (s.TryGetValue("PeakNits", out var pnVal) && int.TryParse(pnVal, out var pnInt)) PeakNits = pnInt;
        // Older settings did not record the origin; preserve their chosen value.
        PeakNitsAutoDetected = s.TryGetValue("PeakNitsAutoDetected", out var pnaVal) && pnaVal == "true";
        if (s.TryGetValue("PeakNitsEnabled", out var pneVal)) PeakNitsEnabled = pneVal != "false"; // default true
        if (s.TryGetValue("PeakNitsPresets", out var pnpVal))
        {
            try { PeakNitsPresets = System.Text.Json.JsonSerializer.Deserialize<HashSet<int>>(pnpVal) ?? new() { 1, 2, 3 }; }
            catch { PeakNitsPresets = new() { 1, 2, 3 }; }
        }
        if (s.TryGetValue("AutoUpdateComponents", out var aucVal)) AutoUpdateComponents = aucVal == "true";
        if (s.TryGetValue("DeferUpdatesWhileGaming", out var duwgVal)) DeferUpdatesWhileGaming = duwgVal == "true";
        if (s.TryGetValue("BackgroundUpdateChecks", out var bucVal) && !string.IsNullOrEmpty(bucVal)) BackgroundUpdateChecks = bucVal;
        if (s.TryGetValue("AutoUpdateDlss", out var audVal)) AutoUpdateDlss = audVal == "true";
        if (s.TryGetValue("AutoUpdateStreamline", out var ausVal)) AutoUpdateStreamline = ausVal == "true";
        if (s.TryGetValue("LastKnownNewestDlss", out var lkndVal)) LastKnownNewestDlss = lkndVal ?? "";
        if (s.TryGetValue("LastKnownNewestStreamline", out var lknsVal)) LastKnownNewestStreamline = lknsVal ?? "";
        if (s.TryGetValue("DlssPendingAutoUpdates", out var dpauVal)) DlssPendingAutoUpdates = DlssPendingUpdates.Parse(dpauVal);
        if (s.TryGetValue("HdrAutoToggle", out var hatVal)) HdrAutoToggle = hatVal == "true";
        if (s.TryGetValue("DisplayModesEnabled", out var dmeVal)) DisplayModesEnabled = dmeVal == "true";
        TunePresetsEnabled = !s.TryGetValue("TunePresetsEnabled", out var tpeVal) || tpeVal != "false";
        DriverUpdateNotify = !s.TryGetValue("DriverUpdateNotify", out var dunVal) || dunVal != "false";
        DriverUpdateBranch = s.TryGetValue("DriverUpdateBranch", out var dubVal) && dubVal == "Studio" ? "Studio" : "GameReady";
        DriverUpdateSeenVersion = s.TryGetValue("DriverUpdateSeenVersion", out var dusVal) ? dusVal ?? "" : "";
        DriverInstallMode = s.TryGetValue("DriverInstallMode", out var dimVal) && dimVal is "Full" or "Custom" ? dimVal : "DriverOnly";
        DriverInstallComponents = s.TryGetValue("DriverInstallComponents", out var dicVal) ? dicVal ?? "" : "";
        DriverCleanInstall = s.TryGetValue("DriverCleanInstall", out var dciVal) && dciVal == "true";
        LastSeenDriverVersion = s.TryGetValue("LastSeenDriverVersion", out var lsdVal) ? lsdVal ?? "" : "";
        ShowHdrLaunchButton = !s.TryGetValue("ShowHdrLaunchButton", out var shlbVal) || shlbVal != "false";
        ShowResLaunchButton = !s.TryGetValue("ShowResLaunchButton", out var srlbVal) || srlbVal != "false";
        if (s.TryGetValue("HdrTargetDisplays", out var htdVal))
        {
            try { HdrTargetDisplays = System.Text.Json.JsonSerializer.Deserialize<List<uint>>(htdVal) ?? new(); }
            catch { HdrTargetDisplays = new(); }
        }
        if (s.TryGetValue("ResolutionAutoToggle", out var ratVal)) ResolutionAutoToggle = ratVal == "true";
        if (s.TryGetValue("ResolutionTarget", out var rtVal)) ResolutionTarget = rtVal ?? "";
        if (s.TryGetValue("DisplayLayoutDefault", out var dldVal) && !string.IsNullOrWhiteSpace(dldVal)) DisplayLayoutDefault = dldVal;
        if (s.TryGetValue("ResTargetDisplays", out var rtdVal))
        {
            try { ResTargetDisplays = System.Text.Json.JsonSerializer.Deserialize<List<uint>>(rtdVal) ?? new(); }
            catch { ResTargetDisplays = new(); }
        }
        if (s.TryGetValue("RenoDxDbSource", out var rddsVal)) RenoDxDbSource = rddsVal ?? "DbOnly";

        // One-time migration (v2.7.2): force all existing users onto RHI Database.
        // "WikiOnly" was the old default; users who never changed it have no persisted key
        // (absent = already migrates cleanly to new default "DbOnly").
        // Users who explicitly selected Wiki Only get migrated too — they can switch back.
        if (!s.ContainsKey("DbSourceMigrated"))
        {
            if (string.Equals(RenoDxDbSource, "WikiOnly", StringComparison.OrdinalIgnoreCase))
                RenoDxDbSource = "DbOnly";
            s["DbSourceMigrated"] = "1";
            // SaveSettingsFile will persist the marker and the new source on the next save
        }
        if (s.TryGetValue("DropHelperEnabled", out var dheVal)) DropHelperEnabled = dheVal != "false"; // default true
        if (s.TryGetValue("ControllerSupport", out var csVal)) ControllerSupport = csVal != "false"; // default true
        if (s.TryGetValue("MinimiseWhileGameRuns", out var mwgVal)) MinimiseWhileGameRuns = mwgVal == "true"; // default false
        if (s.TryGetValue("LimiterTurnsOffDriverFps", out var ltoVal)) LimiterTurnsOffDriverFps = ltoVal != "false"; // default true
        if (s.TryGetValue("ControlPipeEnabled", out var cpVal)) ControlPipeEnabled = cpVal != "false"; // default true
        if (s.TryGetValue("SteamAchievements", out var saVal)) SteamAchievements = saVal == "true"; // default false (opt-in)
        if (s.TryGetValue("ShowZeroHookInTopBar", out var zhtVal)) ShowZeroHookInTopBar = zhtVal != "false"; // default true
        if (s.TryGetValue("ZeroHookNoticeSeen", out var zhnVal)) ZeroHookNoticeSeen = zhnVal == "true"; // default false
        if (s.TryGetValue("ShowStarlitObservatoryInTopBar", out var sotVal)) ShowStarlitObservatoryInTopBar = sotVal != "false"; // default true
        if (s.TryGetValue("StarlitObservatoryNoticeSeen", out var sonVal)) StarlitObservatoryNoticeSeen = sonVal == "true"; // default false
        if (s.TryGetValue("UseSteamLibraryArt", out var slaVal)) UseSteamLibraryArt = slaVal != "false"; // default true
        if (s.TryGetValue("AutoSteamGridDbArt", out var asgVal)) AutoSteamGridDbArt = asgVal != "false"; // default true
        if (s.TryGetValue("XboxAchievements", out var xaVal)) XboxAchievements = xaVal == "true"; // default false (opt-in)
        if (s.TryGetValue("BackupFolder", out var bfVal)) BackupFolder = bfVal ?? "";
        if (s.TryGetValue("AutoBackup", out var abVal)) AutoBackup = abVal == "true";
        if (s.TryGetValue("LastBackupUtc", out var lbuVal)) LastBackupUtc = lbuVal ?? "";
        if (s.TryGetValue("LastBackupHash", out var lbhVal)) LastBackupHash = lbhVal ?? "";
        // Opt-in from 2.9.3 (off by default). Saved under a new key: the 2.9.3 betas saved "RhiOverlayEnabled"=true for everyone (on by default then),
        // so the old key is ignored and the overlay starts off for every user until they turn it on.
        if (s.TryGetValue("RhiOverlayOn", out var roeVal)) RhiOverlayEnabled = roeVal == "true";
        if (s.TryGetValue("RhiOverlayHotkey", out var rohVal) && !string.IsNullOrWhiteSpace(rohVal)) RhiOverlayHotkey = rohVal;
        if (s.TryGetValue("QuickSwitchHotkey", out var qshVal)) QuickSwitchHotkey = qshVal ?? "";
        if (s.TryGetValue("UltraPlusOverlayHotkey", out var upohVal) && !string.IsNullOrWhiteSpace(upohVal)) UltraPlusOverlayHotkey = upohVal;
        if (s.TryGetValue("QuickSwitchVramAddon", out var qsvaVal)) QuickSwitchVramAddon = qsvaVal == "true";
        if (s.TryGetValue("RhiOverlayController", out var rocVal)) RhiOverlayController = rocVal != "false"; // default true
        if (s.TryGetValue("RhiOverlayPauseGame", out var ropVal)) RhiOverlayPauseGame = ropVal == "true"; // default false
        if (s.TryGetValue("CaptureEnabled", out var ceVal)) CaptureEnabled = ceVal == "true";
        if (s.TryGetValue("CaptureReplayEnabled", out var creVal)) CaptureReplayEnabled = creVal == "true";
        if (s.TryGetValue("CaptureReplayOnlyInGame", out var crogVal)) CaptureReplayOnlyInGame = crogVal != "false";
        if (s.TryGetValue("CaptureReplaySeconds", out var crsVal) && int.TryParse(crsVal, out var crs)) CaptureReplaySeconds = Math.Clamp(crs, 15, 300);
        // Pre-preset installs keep even the old defaults for omitted keys.
        bool legacyCapture = !s.ContainsKey("CapturePreset") && s.Keys.Any(k => k.StartsWith("Capture", StringComparison.Ordinal));
        if (legacyCapture)
        {
            CaptureCodec = CaptureProtocol.CodecHevc;
            CaptureMaxHeight = 0;
        }
        if (s.TryGetValue("CaptureCodec", out var ccVal)) CaptureCodec = Services.CaptureProtocol.NormalizeCodec(ccVal);
        if (s.TryGetValue("CaptureHdrMode", out var chmVal)) CaptureHdrMode = Services.CaptureProtocol.NormalizeHdrMode(chmVal);
        if (s.TryGetValue("CaptureColorRange", out var ccrVal)) CaptureColorRange = Services.CaptureProtocol.NormalizeColorRange(ccrVal);
        if (s.TryGetValue("CaptureFullRangeWarned", out var cfrwVal)) CaptureFullRangeWarned = cfrwVal == "true";
        if (s.TryGetValue("CaptureFps", out var cfpsVal) && int.TryParse(cfpsVal, out var cfps) && cfps is 30 or 60 or 120) CaptureFps = cfps;
        if (s.TryGetValue("CaptureMaxHeight", out var cmhVal) && int.TryParse(cmhVal, out var cmh) && cmh is 0 or 1080 or 1440) CaptureMaxHeight = cmh;
        if (s.TryGetValue("CaptureBitrateMbps", out var cbrVal) && int.TryParse(cbrVal, out var cbr)) CaptureBitrateMbps = Math.Clamp(cbr, 5, 200);
        if (s.TryGetValue("CaptureMaxFileSizeMb", out var cmfsVal) && int.TryParse(cmfsVal, out var cmfs)) CaptureMaxFileSizeMb = Math.Clamp(cmfs, 0, 102400);
        // Ignore the retired UI selector. Only an explicit CLI/MCP override should opt out of WGC.
        CaptureMethod = Services.CaptureProtocol.NormalizeMethod(s.GetValueOrDefault("CaptureMethodOverride"));
        if (s.TryGetValue("CaptureTarget", out var capTgtVal)) CaptureTarget = Services.CaptureProtocol.NormalizeTarget(capTgtVal);
        if (s.TryGetValue("CaptureOutputFolder", out var cofVal)) CaptureOutputFolder = cofVal ?? "";
        if (s.TryGetValue("CaptureIncludeCursor", out var cicVal)) CaptureIncludeCursor = cicVal == "true";
        if (s.TryGetValue("CaptureAudioEnabled", out var caeVal)) CaptureAudioEnabled = caeVal != "false";
        if (s.TryGetValue("CaptureAudioQuality", out var caqVal)) CaptureAudioQuality = Services.CaptureProtocol.NormalizeAudioQuality(caqVal);
        if (legacyCapture)
            CapturePreset = CapturePresets.Custom;
        else if (s.TryGetValue("CapturePreset", out var savedPreset))
        {
            CapturePresets.TryNormalize(savedPreset, out var preset);
            CapturePreset = MatchesCapturePreset(preset) ? preset : CapturePresets.Custom;
        }
        if (s.TryGetValue("CaptureAudioChannels", out var cacVal)) CaptureAudioChannels = Services.CaptureProtocol.NormalizeAudioChannels(cacVal);
        if (s.TryGetValue("CaptureMicEnabled", out var cmeVal)) CaptureMicEnabled = cmeVal == "true";
        if (s.TryGetValue("CaptureMicDeviceId", out var cmdVal)) CaptureMicDeviceId = cmdVal ?? "";
        if (s.TryGetValue("CaptureSeparateMicTrack", out var csmtVal)) CaptureSeparateMicTrack = csmtVal != "false";
        if (s.TryGetValue("CaptureReplayIndicator", out var criVal)) CaptureReplayIndicator = criVal == "true";
        if (s.TryGetValue("CaptureRecordIndicator", out var creciVal)) CaptureRecordIndicator = creciVal == "true";
        if (s.TryGetValue("CaptureIndicatorCorner", out var cicorVal)) CaptureIndicatorCorner = Services.CaptureProtocol.NormalizeCorner(cicorVal);
        if (s.TryGetValue("CaptureSoundEnabled", out var csndVal)) CaptureSoundEnabled = csndVal != "false";
        if (s.TryGetValue("CaptureSaveSnipToDisk", out var csstdVal)) CaptureSaveSnipToDisk = csstdVal != "false";
        if (s.TryGetValue("ScreenshotProvider", out var spProvVal)) ScreenshotProvider = Services.CaptureProtocol.NormalizeScreenshotProvider(spProvVal);
        if (s.TryGetValue("CapturePicturesFolder", out var cpfVal)) CapturePicturesFolder = cpfVal ?? "";
        if (s.TryGetValue("CapturePerGamePicturesFolders", out var cpgpfVal)) CapturePerGamePicturesFolders = cpgpfVal != "false";
        if (s.TryGetValue("CaptureRecordHotkey", out var crhVal) && !string.IsNullOrWhiteSpace(crhVal)) CaptureRecordHotkey = crhVal;
        if (s.TryGetValue("CaptureReplaySaveHotkey", out var crshVal) && !string.IsNullOrWhiteSpace(crshVal)) CaptureReplaySaveHotkey = crshVal;
        if (s.TryGetValue("CaptureToggleReplayHotkey", out var ctrhVal) && !string.IsNullOrWhiteSpace(ctrhVal)) CaptureToggleReplayHotkey = ctrhVal;
        if (s.TryGetValue("CaptureOverlayHotkey", out var cohVal) && !string.IsNullOrWhiteSpace(cohVal)) CaptureOverlayHotkey = cohVal;
        if (s.TryGetValue("CaptureRegionRecordHotkey", out var crrhVal) && !string.IsNullOrWhiteSpace(crrhVal)) CaptureRegionRecordHotkey = crrhVal;
        if (s.TryGetValue("CaptureSnipImageHotkey", out var csihVal) && !string.IsNullOrWhiteSpace(csihVal)) CaptureSnipImageHotkey = csihVal;
        if (s.TryGetValue("CaptureScreenshotHotkey", out var cshVal) && !string.IsNullOrWhiteSpace(cshVal)) CaptureScreenshotHotkey = cshVal;
        s.TryGetValue("SpotlightShelfAtBottom", out var ssbVal); // before the side positions: top or bottom only
        if (s.TryGetValue("SpotlightListPosition", out var slpVal))
            SpotlightListPosition = SpotlightListLayout.ParsePosition(slpVal, ssbVal == "true");
        else
            SpotlightListPosition = SpotlightListLayout.ParsePosition(null, ssbVal == "true");
        if (s.TryGetValue("SpotlightFiltersAlwaysVisible", out var sfavVal)) SpotlightFiltersAlwaysVisible = sfavVal == "true";
        if (s.TryGetValue("SpotlightInlineComponents", out var sicVal)) SpotlightInlineComponents = sicVal == "true";
        if (s.TryGetValue("SavedSpotlightLayouts", out var sslVal))
            SavedSpotlightLayouts = RenoDXCommander.Services.SavedSpotlightLayouts.Parse(sslVal);
        SpotlightPanelLeft = s.TryGetValue("SpotlightPanelLeft", out var splVal) && splVal == "true"; // default false (right)
        if (s.TryGetValue("SpotlightCards", out var scaVal)) SpotlightCards = scaVal ?? "";
        if (s.TryGetValue("SpotlightCardsWidth", out var scwVal) && double.TryParse(scwVal, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var scw)) SpotlightCardsWidth = scw;
        if (s.TryGetValue("SpotlightPageLayout", out var splyVal)) SpotlightPageLayout = splyVal ?? "";
        if (s.TryGetValue("SpotlightPageWidth", out var pgwVal) && double.TryParse(pgwVal, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var pgw)) SpotlightPageWidth = pgw;
        if (s.TryGetValue("SectionScales", out var sscVal)) SectionScales = SectionScales.Parse(sscVal);
        if (s.TryGetValue("SpotlightPageAlign", out var spaVal)) SpotlightPageAlign = SpotlightListLayout.ParseAlign(spaVal);
        if (s.TryGetValue("SpotlightListColumns", out var slcVal) && int.TryParse(slcVal, out var slc)) SpotlightListColumns = Math.Clamp(slc, 1, SpotlightListLayout.MaxColumns);
        if (s.TryGetValue("SpotlightShelfPlain", out var sshpVal)) SpotlightShelfPlain = sshpVal == "true"; // default false (panel colour)
        if (s.TryGetValue("SpotlightBackdropMode", out var sbmVal) && sbmVal is "Off" or "Bleed" or "Fullscreen" or "Custom") SpotlightBackdropMode = sbmVal;
        else if (s.TryGetValue("SpotlightBackdropBleed", out var sbbVal) && sbbVal == "true") SpotlightBackdropMode = "Fullscreen";
        if (s.TryGetValue("SpotlightBackdropCustomPath", out var sbcpVal)) SpotlightBackdropCustomPath = sbcpVal ?? "";
        if (s.TryGetValue("SpotlightBackdropCustomHideHero", out var sbchVal)) SpotlightBackdropCustomHideHero = sbchVal == "true";
        if (s.TryGetValue("SpotlightBackdropCustomTransform", out var sbctVal)) SpotlightBackdropCustomTransform = sbctVal ?? "";
        SpotlightHeroTransforms.Clear();
        if (s.TryGetValue("SpotlightHeroTransforms", out var shtVal) && !string.IsNullOrWhiteSpace(shtVal))
        {
            try
            {
                var dict = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(shtVal);
                if (dict != null)
                    foreach (var kv in dict)
                        if (!string.IsNullOrWhiteSpace(kv.Key) && !string.IsNullOrWhiteSpace(kv.Value))
                            SpotlightHeroTransforms[kv.Key] = kv.Value;
            }
            catch (System.Text.Json.JsonException ex)
            {
                CrashReporter.Log($"[SettingsViewModel] Failed to parse SpotlightHeroTransforms — {ex.Message}");
            }
        }
        if (s.TryGetValue("SpotlightBackdropOpacity", out var sboVal) && int.TryParse(sboVal, out var sbo)) SpotlightBackdropOpacity = Math.Clamp(sbo, 10, 85);
        if (s.TryGetValue("SpotlightCardOpacity", out var scoVal) && int.TryParse(scoVal, out var sco)) SpotlightCardOpacity = Math.Clamp(sco, 45, 100);
        if (s.TryGetValue("SpotlightTransparentBars", out var stbVal)) SpotlightTransparentBars = stbVal == "true";
        if (s.TryGetValue("SpotlightTransparentSidePanels", out var stspVal)) SpotlightTransparentSidePanels = stspVal == "true";
        if (s.TryGetValue("HideMainScrollbars", out var hmsVal)) HideMainScrollbars = hmsVal == "true";
        if (s.TryGetValue("ExtrasCompact", out var excVal)) ExtrasCompact = excVal == "true"; // default false (detailed)
        HiddenExtras.Clear();
        if (s.TryGetValue("HiddenExtras", out var hexVal))
            HiddenExtras.UnionWith((hexVal ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        if (s.TryGetValue("SpotlightHeroHeight", out var shhVal) && double.TryParse(shhVal, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var shh)) SpotlightHeroHeight = shh;
        if (s.TryGetValue("SpotlightPanelWidth", out var spwVal) && double.TryParse(spwVal, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var spw)) SpotlightPanelWidth = spw;
        if (s.TryGetValue("PatchNotesFontSize", out var pnfVal) && double.TryParse(pnfVal, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var pnf) && pnf > 0) PatchNotesFontSize = pnf;
        if (s.TryGetValue("PatchNotesNavHidden", out var pnhVal)) PatchNotesNavHidden = pnhVal == "true";
        if (s.TryGetValue("ColorTheme", out var ctVal) && !string.IsNullOrWhiteSpace(ctVal)) ColorTheme = ctVal;
        if (s.TryGetValue("UiLanguage", out var uilVal)) UiLanguage = uilVal ?? "";
        if (s.TryGetValue("CustomThemeColors", out var cthVal)) CustomThemeColors = cthVal ?? "";
        if (s.TryGetValue("SavedThemes", out var svtVal)) SavedThemes = RenoDXCommander.Services.SavedThemes.Parse(svtVal);
        if (s.TryGetValue("TopBarScale", out var tbsVal) && int.TryParse(tbsVal, out var tbs)) TopBarScale = Math.Clamp(tbs, 50, 200);
        if (s.TryGetValue("TopBarInTitleBar", out var tbitVal)) TopBarInTitleBar = tbitVal == "true";
        if (s.TryGetValue("GameListScale", out var glsVal) && int.TryParse(glsVal, out var gls)) GameListScale = Math.Clamp(gls, 50, 200);
        if (s.TryGetValue("SpotlightCoverScale", out var scsVal) && double.TryParse(scsVal, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var scs) && scs > 0) SpotlightCoverScale = scs;
        if (s.TryGetValue("CloseToTray", out var cttVal)) CloseToTray = cttVal == "true";
        if (s.TryGetValue("RecentGamesMenu", out var rgmVal)) RecentGamesMenu = rgmVal == "true";
        if (s.TryGetValue("StartWithWindows", out var swwVal)) StartWithWindows = swwVal == "true";
        if (s.TryGetValue("RecentLaunches", out var rlVal))
        {
            try { RecentLaunches = System.Text.Json.JsonSerializer.Deserialize<List<string>>(rlVal) ?? new(); }
            catch { RecentLaunches = new(); }
        }
        // Nexus Mods (dev-unlocked only — stored but never logged)
        if (s.TryGetValue("NexusApiKey",    out var nakVal)) NexusApiKey    = SecretProtector.Unprotect(nakVal);
        if (s.TryGetValue("NexusIsPremium", out var nipVal)) NexusIsPremium = nipVal == "true";
        if (s.TryGetValue("NexusUsername",  out var nunVal)) NexusUsername  = nunVal ?? "";

        // GitHub OAuth token — never logged, applied to HttpClient after load
        if (s.TryGetValue("GitHubOAuthToken", out var ghotVal) && !string.IsNullOrEmpty(ghotVal)) GitHubOAuthToken = ghotVal;
        if (s.TryGetValue("GitHubUsername",   out var ghuVal)  && !string.IsNullOrEmpty(ghuVal))  GitHubUsername  = ghuVal;

        // DLSS/Streamline defaults
        if (s.TryGetValue("DefaultDlssVersion", out var ddv)) DefaultDlssVersion = ddv ?? "";
        if (s.TryGetValue("DefaultDlssdVersion", out var ddrv)) DefaultDlssdVersion = ddrv ?? "";
        if (s.TryGetValue("DefaultDlssgVersion", out var ddgv)) DefaultDlssgVersion = ddgv ?? "";
        if (s.TryGetValue("DefaultDlssnrVersion", out var ddnrv)) DefaultDlssnrVersion = ddnrv ?? "";
        if (s.TryGetValue("DefaultStreamlineVersion", out var dsv)) DefaultStreamlineVersion = dsv ?? "";
        if (s.TryGetValue("DefaultSrPreset", out var dsp) && uint.TryParse(dsp, out var dspVal)) DefaultSrPreset = dspVal;
        if (s.TryGetValue("DefaultRrPreset", out var drp) && uint.TryParse(drp, out var drpVal)) DefaultRrPreset = drpVal;
        if (s.TryGetValue("DefaultFgPreset", out var dfp) && uint.TryParse(dfp, out var dfpVal)) DefaultFgPreset = dfpVal;
        if (s.TryGetValue("DefaultNrPreset", out var dnrp) && uint.TryParse(dnrp, out var dnrpVal)) DefaultNrPreset = dnrpVal;
        if (s.TryGetValue("DefaultSrRenderScale", out var dsr) && uint.TryParse(dsr, out var dsrVal)) DefaultSrRenderScale = dsrVal;
        if (s.TryGetValue("DefaultRrRenderScale", out var drr) && uint.TryParse(drr, out var drrVal)) DefaultRrRenderScale = drrVal;
        if (s.TryGetValue("DefaultSrDriverOverride", out var dsdo)) DefaultSrDriverOverride = dsdo == "1";
        if (s.TryGetValue("DefaultRrDriverOverride", out var drdo)) DefaultRrDriverOverride = drdo == "1";
        if (s.TryGetValue("DefaultFgDriverOverride", out var dfdo)) DefaultFgDriverOverride = dfdo == "1";

        // Digital Vibrance per-display settings
        if (s.TryGetValue("DigitalVibrance", out var dvcVal))
        {
            try { DigitalVibranceSettings = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, int>>(dvcVal) ?? new(); }
            catch { DigitalVibranceSettings = new(); }
        }

        // Detail panel section collapse state
        if (s.TryGetValue("CollapsedDetailSections", out var cdsVal))
        {
            try
            {
                var list = System.Text.Json.JsonSerializer.Deserialize<List<string>>(cdsVal);
                CollapsedDetailSections = new HashSet<string>(list ?? new(), StringComparer.OrdinalIgnoreCase);
                // Migrate legacy "NvidiaProfile" collapse state to both new sections
                if (CollapsedDetailSections.Contains("NvidiaProfile"))
                {
                    CollapsedDetailSections.Remove("NvidiaProfile");
                    CollapsedDetailSections.Add("NvidiaProfileDlss");
                    CollapsedDetailSections.Add("NvidiaProfileDriver");
                }
                // Game Overrides was removed in 2.9.6.3
                CollapsedDetailSections.Remove("GameOverrides");
            }
            catch { CollapsedDetailSections = new(StringComparer.OrdinalIgnoreCase); }
        }

        // Detail panel section order
        if (s.TryGetValue("DetailSectionOrder", out var dsoVal))
        {
            try
            {
                var loaded = System.Text.Json.JsonSerializer.Deserialize<List<string>>(dsoVal);
                // Migrate: expand legacy "NvidiaProfile" key into the two new keys
                if (loaded != null)
                {
                    var migrIdx = loaded.IndexOf("NvidiaProfile");
                    if (migrIdx >= 0)
                    {
                        loaded.RemoveAt(migrIdx);
                        loaded.Insert(migrIdx, "NvidiaProfileDriver");
                        loaded.Insert(migrIdx, "NvidiaProfileDlss");
                    }
                }
                // Merge: keep loaded order for known keys, append any missing ones at end
                if (loaded != null)
                {
                    var known = new HashSet<string>(DefaultSectionOrder, StringComparer.OrdinalIgnoreCase);
                    var merged = loaded.Where(k => known.Contains(k)).ToList();
                    // Experimental (v2.9.6) goes just before Management in a saved order, as in the default
                    if (!merged.Contains("Experimental", StringComparer.OrdinalIgnoreCase))
                    {
                        int mgmt = merged.FindIndex(k => k.Equals("Management", StringComparison.OrdinalIgnoreCase));
                        if (mgmt >= 0) merged.Insert(mgmt, "Experimental");
                    }
                    foreach (var def in DefaultSectionOrder)
                        if (!merged.Contains(def, StringComparer.OrdinalIgnoreCase)) merged.Add(def);
                    DetailSectionOrder = merged;
                }
            }
            catch { DetailSectionOrder = new(DefaultSectionOrder); }
        }
    }

    /// <summary>
    /// Writes settings-specific values into the given settings dictionary.
    /// Called by MainViewModel during SaveNameMappings.
    /// </summary>
    public void SaveSettingsToDict(Dictionary<string, string> s)
    {
        s["SkipUpdateCheck"]   = SkipUpdateCheck ? "true" : "false";
        s["GetBetaUpdates"]    = BetaOptIn ? "true" : "false";
        s["VerboseLogging"]    = VerboseLogging ? "true" : "false";
        s["LastSeenVersion"]   = LastSeenVersion;
        s["ShaderDeployMode"]  = SelectedShaderPacks.Count > 0 ? "Select" : "Off";
        s["SelectedShaderPacks"] = JsonSerializer.Serialize(SelectedShaderPacks);
        s["UseCustomShaders"]  = UseCustomShaders ? "true" : "false";
        s["GlobalShadersOff"]  = GlobalShadersOff ? "true" : "false";
        if (!string.IsNullOrWhiteSpace(AddonWatchFolder))
            s["AddonWatchFolder"] = AddonWatchFolder;
        else s.Remove("AddonWatchFolder");
        s["ScreenshotPath"] = ScreenshotPath;
        s["OverlayHotkey"] = OverlayHotkey;
        s["ScreenshotHotkey"] = ScreenshotHotkey;
        s["UlOsdHotkey"] = UlOsdHotkey;
        s["UlSharedPresets"] = UlSharedPresets ? "true" : "false";
        s["UlDlssHooks"] = UlDlssHooks ? "true" : "false";
        s["UlPacingPreference"] = UlPacingPreference;
        if (UlTargetFps > 0) s["UlTargetFps"] = UlTargetFps.ToString();
        else s.Remove("UlTargetFps"); // 0 = off — remove stale value
        s["OsHotkey"] = OsHotkey;
        s["OsGpuType"] = OsGpuType;
        s["OsDefaultVariant"] = OsDefaultVariant;
        s["OsNightlyCleanup"] = OsNightlyCleanup ? "true" : "false";
        s["UiScale"] = UiScale.ToString(System.Globalization.CultureInfo.InvariantCulture);
        s["OsDlssInputs"] = OsDlssInputs ? "true" : "false";
        s["OsFirstTimeWarningDismissed"] = OsFirstTimeWarningDismissed ? "true" : "false";
        s["PerGameScreenshotFolders"] = PerGameScreenshotFolders ? "true" : "false";
        s["RsVariableListUseTabs"]    = RsVariableListUseTabs ? "true" : "false";
        s["RsShippedAddonsEnabled"]   = RsShippedAddonsEnabled ? "true" : "false";
        s["RsOverlaySide"]            = Services.ReShadeOverlayDock.Normalize(RsOverlaySide);
        s["RsHideStartupBanner"]      = RsHideStartupBanner ? "true" : "false";
        s["AddonWarningDismissed"] = AddonWarningDismissed ? "true" : "false";
        s["DxvkWarningDismissed"] = DxvkWarningDismissed ? "true" : "false";
        s["MfgWarningDismissed"] = MfgWarningDismissed ? "true" : "false";
        s["SuspendWarningDismissed"] = SuspendWarningDismissed ? "true" : "false";
        if (!string.IsNullOrEmpty(SwitchRunningGameAction)) s["SwitchRunningGameAction"] = SwitchRunningGameAction;
        else s.Remove("SwitchRunningGameAction");
        s["EngineBadgeWarningDismissed"] = EngineBadgeWarningDismissed ? "true" : "false";
        s["UmfgReShadeWarningDismissed"] = UmfgReShadeWarningDismissed ? "true" : "false";
        s["HsfNoticeDismissed"] = HsfNoticeDismissed ? "true" : "false";
        s["UlMfgModsNoticeDismissed"] = UlMfgModsNoticeDismissed ? "true" : "false";
        s["AntiCheatNoticesDismissed"] = AntiCheatNoticesDismissed;
        s["VacWarningsDismissed"] = VacWarningsDismissed;
        s["RtxEncoreClosedSourceDismissed"] = RtxEncoreClosedSourceDismissed ? "true" : "false";
        s["EncoreDlssFgReShadeWarningDismissed"] = EncoreDlssFgReShadeWarningDismissed ? "true" : "false";
        s["Dlssg2030ClosedSourceDismissed"] = Dlssg2030ClosedSourceDismissed ? "true" : "false";
        s["AnrFgClosedSourceDismissed"] = AnrFgClosedSourceDismissed ? "true" : "false";
        s["UpliftEnableKey"] = UpliftEnableKey.ToString(System.Globalization.CultureInfo.InvariantCulture);
        s["LumaRepo"] = Services.LumaSource.NormalizeRepo(LumaRepo);
        s["LumaInstallsReShade"] = LumaInstallsReShade ? "true" : "false";
        s["LumaMenuKey"] = LumaMenuKey.ToString(System.Globalization.CultureInfo.InvariantCulture);
        s["AntiDeadzoneDefaultShape"] = AntiDeadzoneDefaultShape is "circle" or "square" or "cross" ? AntiDeadzoneDefaultShape : "circle";
        s["AntiDeadzoneDefaultLeft"] = Math.Clamp(AntiDeadzoneDefaultLeft, 0, 100).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        s["AntiDeadzoneDefaultLeftBuffer"] = Math.Clamp(AntiDeadzoneDefaultLeftBuffer, 0, 100).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        s["AntiDeadzoneDefaultRight"] = Math.Clamp(AntiDeadzoneDefaultRight, 0, 100).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        s["AntiDeadzoneDefaultRightBuffer"] = Math.Clamp(AntiDeadzoneDefaultRightBuffer, 0, 100).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        s["HsfFrameGenKey"] = HsfFrameGenKey.ToString(System.Globalization.CultureInfo.InvariantCulture);
        s["HsfMfgKey"] = HsfMfgKey.ToString(System.Globalization.CultureInfo.InvariantCulture);
        s["HsfOsdKey"] = HsfOsdKey.ToString(System.Globalization.CultureInfo.InvariantCulture);
        s["HsfOsdCornerKey"] = HsfOsdCornerKey.ToString(System.Globalization.CultureInfo.InvariantCulture);
        s["SourceEngineNoticeDismissed"] = SourceEngineNoticeDismissed ? "true" : "false";
        s["ShowHiddenAchievements"] = ShowHiddenAchievements ? "true" : "false";
        s["SettingsTabbed"] = SettingsTabbed ? "true" : "false";
        s["EnabledGlobalAddons"] = JsonSerializer.Serialize(EnabledGlobalAddons);
        s["FirstLaunchSetupDone"] = FirstLaunchSetupDone ? "true" : "false";
        s["GlobalSkipRdxUpdates"] = GlobalSkipRdxUpdates ? "true" : "false";
        s["GlobalSkipRsUpdates"] = GlobalSkipRsUpdates ? "true" : "false";
        s["GlobalSkipUlUpdates"] = GlobalSkipUlUpdates ? "true" : "false";
        s["GlobalSkipDcUpdates"] = GlobalSkipDcUpdates ? "true" : "false";
        s["GlobalSkipOsUpdates"] = GlobalSkipOsUpdates ? "true" : "false";
        s["GlobalSkipRefUpdates"] = GlobalSkipRefUpdates ? "true" : "false";
        s["GlobalSkipDxvkUpdates"] = GlobalSkipDxvkUpdates ? "true" : "false";
        s["GlobalSkipLumaUpdates"] = GlobalSkipLumaUpdates ? "true" : "false";
        s["CacheAllShaders"] = CacheAllShaders ? "true" : "false";
        s["LastUpdateCheckUtc"] = LastUpdateCheckUtc;
        s["SettingsLastSection"] = SettingsLastSection;
        s["MainLayout"] = MainLayout;
        s["GameSortOrder"] = GameSortOrder;
        s["DetailSelectedTab"] = DetailSelectedTab;
        s["DxvkVariant"] = DxvkVariant;
        s["ReShadeChannel"] = ReShadeChannel;
        if (PeakNits > 0) s["PeakNits"] = PeakNits.ToString();
        s["PeakNitsEnabled"] = PeakNitsEnabled ? "true" : "false";
        s["PeakNitsAutoDetected"] = PeakNitsAutoDetected ? "true" : "false";
        if (PeakNitsPresets.Count < 3)
            s["PeakNitsPresets"] = System.Text.Json.JsonSerializer.Serialize(PeakNitsPresets);
        else
            s.Remove("PeakNitsPresets"); // All 3 checked = default — remove stale non-default value
        if (AutoUpdateComponents) s["AutoUpdateComponents"] = "true"; else s.Remove("AutoUpdateComponents");
        if (DeferUpdatesWhileGaming) s["DeferUpdatesWhileGaming"] = "true"; else s.Remove("DeferUpdatesWhileGaming");
        if (BackgroundUpdateChecks != "On") s["BackgroundUpdateChecks"] = BackgroundUpdateChecks; else s.Remove("BackgroundUpdateChecks"); // "On" is default — omit to keep file clean
        if (AutoUpdateDlss) s["AutoUpdateDlss"] = "true"; else s.Remove("AutoUpdateDlss");
        if (AutoUpdateStreamline) s["AutoUpdateStreamline"] = "true"; else s.Remove("AutoUpdateStreamline");
        if (!string.IsNullOrEmpty(LastKnownNewestDlss)) s["LastKnownNewestDlss"] = LastKnownNewestDlss;
        if (!string.IsNullOrEmpty(LastKnownNewestStreamline)) s["LastKnownNewestStreamline"] = LastKnownNewestStreamline;
        if (DlssPendingAutoUpdates.Count > 0) s["DlssPendingAutoUpdates"] = System.Text.Json.JsonSerializer.Serialize(DlssPendingAutoUpdates);
        else s.Remove("DlssPendingAutoUpdates");
        s["HdrAutoToggle"] = HdrAutoToggle ? "true" : "false";
        s["DisplayModesEnabled"] = DisplayModesEnabled ? "true" : "false";
        s["TunePresetsEnabled"] = TunePresetsEnabled ? "true" : "false";
        s["DriverUpdateNotify"] = DriverUpdateNotify ? "true" : "false";
        s["DriverUpdateBranch"] = DriverUpdateBranch;
        s["DriverUpdateSeenVersion"] = DriverUpdateSeenVersion;
        s["DriverInstallMode"] = DriverInstallMode;
        s["DriverInstallComponents"] = DriverInstallComponents;
        s["DriverCleanInstall"] = DriverCleanInstall ? "true" : "false";
        s["LastSeenDriverVersion"] = LastSeenDriverVersion;
        s["ShowHdrLaunchButton"] = ShowHdrLaunchButton ? "true" : "false";
        s["ShowResLaunchButton"] = ShowResLaunchButton ? "true" : "false";
        if (HdrTargetDisplays.Count > 0) s["HdrTargetDisplays"] = System.Text.Json.JsonSerializer.Serialize(HdrTargetDisplays); else s.Remove("HdrTargetDisplays");
        s["ResolutionAutoToggle"] = ResolutionAutoToggle ? "true" : "false";
        if (!string.IsNullOrEmpty(ResolutionTarget)) s["ResolutionTarget"] = ResolutionTarget; else s.Remove("ResolutionTarget");
        s["DisplayLayoutDefault"] = string.IsNullOrWhiteSpace(DisplayLayoutDefault) ? "Off" : DisplayLayoutDefault;
        if (ResTargetDisplays.Count > 0) s["ResTargetDisplays"] = System.Text.Json.JsonSerializer.Serialize(ResTargetDisplays); else s.Remove("ResTargetDisplays");
        if (RenoDxDbSource != "DbOnly") s["RenoDxDbSource"] = RenoDxDbSource;
        else s.Remove("RenoDxDbSource"); // "DbOnly" is the new default — don't persist it
        s["DbSourceMigrated"] = "1"; // persists the one-time migration marker
        if (!DropHelperEnabled) s["DropHelperEnabled"] = "false";
        else s["DropHelperEnabled"] = "true";
        s["ControllerSupport"] = ControllerSupport ? "true" : "false";
        s["MinimiseWhileGameRuns"] = MinimiseWhileGameRuns ? "true" : "false";
        s["LimiterTurnsOffDriverFps"] = LimiterTurnsOffDriverFps ? "true" : "false";
        s["ControlPipeEnabled"] = ControlPipeEnabled ? "true" : "false";
        s["SteamAchievements"] = SteamAchievements ? "true" : "false";
        s["ShowZeroHookInTopBar"] = ShowZeroHookInTopBar ? "true" : "false";
        s["ZeroHookNoticeSeen"] = ZeroHookNoticeSeen ? "true" : "false";
        s["ShowStarlitObservatoryInTopBar"] = ShowStarlitObservatoryInTopBar ? "true" : "false";
        s["StarlitObservatoryNoticeSeen"] = StarlitObservatoryNoticeSeen ? "true" : "false";
        s["UseSteamLibraryArt"] = UseSteamLibraryArt ? "true" : "false";
        s["AutoSteamGridDbArt"] = AutoSteamGridDbArt ? "true" : "false";
        s["XboxAchievements"] = XboxAchievements ? "true" : "false";
        s["BackupFolder"] = BackupFolder ?? "";
        s["AutoBackup"] = AutoBackup ? "true" : "false";
        s["LastBackupUtc"] = LastBackupUtc ?? "";
        s["LastBackupHash"] = LastBackupHash ?? "";
        s["RhiOverlayOn"] = RhiOverlayEnabled ? "true" : "false";
        s["RhiOverlayHotkey"] = RhiOverlayHotkey;
        s["QuickSwitchHotkey"] = QuickSwitchHotkey;
        s["UltraPlusOverlayHotkey"] = UltraPlusOverlayHotkey;
        s["QuickSwitchVramAddon"] = QuickSwitchVramAddon ? "true" : "false";
        s["RhiOverlayController"] = RhiOverlayController ? "true" : "false";
        s["RhiOverlayPauseGame"] = RhiOverlayPauseGame ? "true" : "false";
        s["CaptureEnabled"] = CaptureEnabled ? "true" : "false";
        s["CaptureReplayEnabled"] = CaptureReplayEnabled ? "true" : "false";
        s["CaptureReplayOnlyInGame"] = CaptureReplayOnlyInGame ? "true" : "false";
        s["CaptureReplaySeconds"] = CaptureReplaySeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
        s["CapturePreset"] = CapturePreset;
        s["CaptureCodec"] = Services.CaptureProtocol.NormalizeCodec(CaptureCodec);
        s["CaptureHdrMode"] = Services.CaptureProtocol.NormalizeHdrMode(CaptureHdrMode);
        s["CaptureColorRange"] = Services.CaptureProtocol.NormalizeColorRange(CaptureColorRange);
        s["CaptureFullRangeWarned"] = CaptureFullRangeWarned ? "true" : "false";
        s["CaptureFps"] = CaptureFps.ToString(System.Globalization.CultureInfo.InvariantCulture);
        s["CaptureMaxHeight"] = CaptureMaxHeight.ToString(System.Globalization.CultureInfo.InvariantCulture);
        s["CaptureBitrateMbps"] = CaptureBitrateMbps.ToString(System.Globalization.CultureInfo.InvariantCulture);
        s["CaptureMaxFileSizeMb"] = CaptureMaxFileSizeMb.ToString(System.Globalization.CultureInfo.InvariantCulture);
        s.Remove("CaptureMethod");
        s["CaptureMethodOverride"] = Services.CaptureProtocol.NormalizeMethod(CaptureMethod);
        s["CaptureTarget"] = Services.CaptureProtocol.NormalizeTarget(CaptureTarget);
        s["CaptureOutputFolder"] = CaptureOutputFolder ?? "";
        s["CaptureIncludeCursor"] = CaptureIncludeCursor ? "true" : "false";
        s["CaptureAudioEnabled"] = CaptureAudioEnabled ? "true" : "false";
        s["CaptureAudioQuality"] = Services.CaptureProtocol.NormalizeAudioQuality(CaptureAudioQuality);
        s["CaptureAudioChannels"] = Services.CaptureProtocol.NormalizeAudioChannels(CaptureAudioChannels);
        s["CaptureMicEnabled"] = CaptureMicEnabled ? "true" : "false";
        s["CaptureMicDeviceId"] = CaptureMicDeviceId ?? "";
        s["CaptureSeparateMicTrack"] = CaptureSeparateMicTrack ? "true" : "false";
        s["CaptureReplayIndicator"] = CaptureReplayIndicator ? "true" : "false";
        s["CaptureRecordIndicator"] = CaptureRecordIndicator ? "true" : "false";
        s["CaptureIndicatorCorner"] = Services.CaptureProtocol.NormalizeCorner(CaptureIndicatorCorner);
        s["CaptureSoundEnabled"] = CaptureSoundEnabled ? "true" : "false";
        s["CaptureSaveSnipToDisk"] = CaptureSaveSnipToDisk ? "true" : "false";
        s["ScreenshotProvider"] = Services.CaptureProtocol.NormalizeScreenshotProvider(ScreenshotProvider);
        s["CapturePicturesFolder"] = CapturePicturesFolder;
        s["CapturePerGamePicturesFolders"] = CapturePerGamePicturesFolders ? "true" : "false";
        s["CaptureRecordHotkey"] = CaptureRecordHotkey;
        s["CaptureReplaySaveHotkey"] = CaptureReplaySaveHotkey;
        s["CaptureToggleReplayHotkey"] = CaptureToggleReplayHotkey;
        s["CaptureOverlayHotkey"] = CaptureOverlayHotkey;
        s["CaptureRegionRecordHotkey"] = CaptureRegionRecordHotkey;
        s["CaptureSnipImageHotkey"] = CaptureSnipImageHotkey;
        s["CaptureScreenshotHotkey"] = CaptureScreenshotHotkey;
        s["SpotlightShelfAtBottom"] = SpotlightShelfAtBottom ? "true" : "false"; // still read by older versions
        s["SpotlightListPosition"] = SpotlightListPosition.ToString();
        if (SpotlightFiltersAlwaysVisible) s["SpotlightFiltersAlwaysVisible"] = "true"; else s.Remove("SpotlightFiltersAlwaysVisible");
        if (SpotlightInlineComponents) s["SpotlightInlineComponents"] = "true"; else s.Remove("SpotlightInlineComponents");
        if (SavedSpotlightLayouts.Count > 0) s["SavedSpotlightLayouts"] = RenoDXCommander.Services.SavedSpotlightLayouts.Serialize(SavedSpotlightLayouts);
        else s.Remove("SavedSpotlightLayouts");
        s["SpotlightPanelLeft"] = SpotlightPanelLeft ? "true" : "false";
        s["SpotlightCards"] = SpotlightCards;
        s["SpotlightCardsWidth"] = SpotlightCardsWidth.ToString("0", System.Globalization.CultureInfo.InvariantCulture);
        s["SpotlightPageLayout"] = SpotlightPageLayout;
        s["SpotlightPageWidth"] = SpotlightPageWidth.ToString("0", System.Globalization.CultureInfo.InvariantCulture);
        s["SectionScales"] = SectionScales.ToString();
        s["SpotlightPageAlign"] = SpotlightPageAlign.ToString();
        s["SpotlightListColumns"] = SpotlightListColumns.ToString(System.Globalization.CultureInfo.InvariantCulture);
        s["SpotlightShelfPlain"] = SpotlightShelfPlain ? "true" : "false";
        s["SpotlightBackdropMode"] = SpotlightBackdropMode;
        s["SpotlightBackdropCustomPath"] = SpotlightBackdropCustomPath ?? "";
        s["SpotlightBackdropCustomHideHero"] = SpotlightBackdropCustomHideHero ? "true" : "false";
        s["SpotlightBackdropCustomTransform"] = SpotlightBackdropCustomTransform ?? "";
        s["SpotlightHeroTransforms"] = SpotlightHeroTransforms.Count > 0
            ? System.Text.Json.JsonSerializer.Serialize(SpotlightHeroTransforms)
            : "";
        s["SpotlightBackdropOpacity"] = SpotlightBackdropOpacity.ToString(System.Globalization.CultureInfo.InvariantCulture);
        s["SpotlightCardOpacity"] = SpotlightCardOpacity.ToString(System.Globalization.CultureInfo.InvariantCulture);
        s["SpotlightTransparentBars"] = SpotlightTransparentBars ? "true" : "false";
        s["SpotlightTransparentSidePanels"] = SpotlightTransparentSidePanels ? "true" : "false";
        s["HideMainScrollbars"] = HideMainScrollbars ? "true" : "false";
        s["ExtrasCompact"] = ExtrasCompact ? "true" : "false";
        s["HiddenExtras"] = string.Join(",", HiddenExtras.OrderBy(x => x, StringComparer.OrdinalIgnoreCase));
        s["SpotlightHeroHeight"] = SpotlightHeroHeight.ToString("0", System.Globalization.CultureInfo.InvariantCulture);
        s["SpotlightPanelWidth"] = SpotlightPanelWidth.ToString("0", System.Globalization.CultureInfo.InvariantCulture);
        s["PatchNotesFontSize"] = PatchNotesFontSize.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
        s["PatchNotesNavHidden"] = PatchNotesNavHidden ? "true" : "false";
        s["SpotlightCoverScale"] = SpotlightCoverScale.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        s["ColorTheme"] = ColorTheme;
        s["UiLanguage"] = UiLanguage;
        s["CustomThemeColors"] = CustomThemeColors;
        s["SavedThemes"] = RenoDXCommander.Services.SavedThemes.Serialize(SavedThemes);
        s["TopBarScale"] = TopBarScale.ToString(System.Globalization.CultureInfo.InvariantCulture);
        s["TopBarInTitleBar"] = TopBarInTitleBar ? "true" : "false";
        s["GameListScale"] = GameListScale.ToString(System.Globalization.CultureInfo.InvariantCulture);
        s["CloseToTray"] = CloseToTray ? "true" : "false";
        s["RecentGamesMenu"] = RecentGamesMenu ? "true" : "false";
        s["StartWithWindows"] = StartWithWindows ? "true" : "false";
        if (RecentLaunches.Count > 0) s["RecentLaunches"] = System.Text.Json.JsonSerializer.Serialize(RecentLaunches); else s.Remove("RecentLaunches");
        // Nexus Mods — key encrypted at rest via Windows DPAPI (CurrentUser scope); removed on Disconnect.
        // Cache the protected ciphertext for unchanged plaintext so SafeJsonFile can skip identical saves.
        if (!string.IsNullOrEmpty(NexusApiKey))
        {
            if (!string.Equals(NexusApiKey, _cachedNexusPlaintext, StringComparison.Ordinal) || _cachedNexusCiphertext == null)
            {
                _cachedNexusPlaintext = NexusApiKey;
                _cachedNexusCiphertext = SecretProtector.Protect(NexusApiKey);
            }
            s["NexusApiKey"] = _cachedNexusCiphertext;
        }
        else
        {
            _cachedNexusPlaintext = null;
            _cachedNexusCiphertext = null;
            s.Remove("NexusApiKey");
        }
        if (NexusIsPremium)                        s["NexusIsPremium"] = "true";                                else s.Remove("NexusIsPremium");
        if (!string.IsNullOrEmpty(NexusUsername))  s["NexusUsername"]  = NexusUsername;                         else s.Remove("NexusUsername");

        // GitHub OAuth token — never logged
        if (!string.IsNullOrEmpty(GitHubOAuthToken)) s["GitHubOAuthToken"] = GitHubOAuthToken; else s.Remove("GitHubOAuthToken");
        if (!string.IsNullOrEmpty(GitHubUsername))   s["GitHubUsername"]   = GitHubUsername;   else s.Remove("GitHubUsername");

        // DLSS/Streamline defaults. SaveSettingsToDict edits the saved dictionary, so a cleared value must be removed.
        if (!string.IsNullOrEmpty(DefaultDlssVersion)) s["DefaultDlssVersion"] = DefaultDlssVersion; else s.Remove("DefaultDlssVersion");
        if (!string.IsNullOrEmpty(DefaultDlssdVersion)) s["DefaultDlssdVersion"] = DefaultDlssdVersion; else s.Remove("DefaultDlssdVersion");
        if (!string.IsNullOrEmpty(DefaultDlssgVersion)) s["DefaultDlssgVersion"] = DefaultDlssgVersion; else s.Remove("DefaultDlssgVersion");
        if (!string.IsNullOrEmpty(DefaultDlssnrVersion)) s["DefaultDlssnrVersion"] = DefaultDlssnrVersion; else s.Remove("DefaultDlssnrVersion");
        if (!string.IsNullOrEmpty(DefaultStreamlineVersion)) s["DefaultStreamlineVersion"] = DefaultStreamlineVersion; else s.Remove("DefaultStreamlineVersion");
        if (DefaultSrPreset != 0) s["DefaultSrPreset"] = DefaultSrPreset.ToString(); else s.Remove("DefaultSrPreset");
        if (DefaultRrPreset != 0) s["DefaultRrPreset"] = DefaultRrPreset.ToString(); else s.Remove("DefaultRrPreset");
        if (DefaultFgPreset != 0) s["DefaultFgPreset"] = DefaultFgPreset.ToString(); else s.Remove("DefaultFgPreset");
        if (DefaultNrPreset != 0) s["DefaultNrPreset"] = DefaultNrPreset.ToString(); else s.Remove("DefaultNrPreset");
        if (DefaultSrRenderScale != 0) s["DefaultSrRenderScale"] = DefaultSrRenderScale.ToString();
        else s.Remove("DefaultSrRenderScale");
        if (DefaultRrRenderScale != 0) s["DefaultRrRenderScale"] = DefaultRrRenderScale.ToString();
        else s.Remove("DefaultRrRenderScale");
        if (DefaultSrDriverOverride) s["DefaultSrDriverOverride"] = "1"; else s.Remove("DefaultSrDriverOverride");
        if (DefaultRrDriverOverride) s["DefaultRrDriverOverride"] = "1"; else s.Remove("DefaultRrDriverOverride");
        if (DefaultFgDriverOverride) s["DefaultFgDriverOverride"] = "1"; else s.Remove("DefaultFgDriverOverride");

        // Digital Vibrance per-display settings
        if (DigitalVibranceSettings.Count > 0)
            s["DigitalVibrance"] = System.Text.Json.JsonSerializer.Serialize(DigitalVibranceSettings);
        else s.Remove("DigitalVibrance");

        // Detail panel section collapse state — only save when any section is collapsed
        if (CollapsedDetailSections.Count > 0)
            s["CollapsedDetailSections"] = System.Text.Json.JsonSerializer.Serialize(CollapsedDetailSections.ToList());
        else
            s.Remove("CollapsedDetailSections");

        // Detail panel section order — only save when different from default
        if (!DetailSectionOrder.SequenceEqual(DefaultSectionOrder, StringComparer.OrdinalIgnoreCase))
            s["DetailSectionOrder"] = System.Text.Json.JsonSerializer.Serialize(DetailSectionOrder);
        else
            s.Remove("DetailSectionOrder");
    }

    public void LoadThemeAndDensity()
    {
        // Theme/density removed — no longer used
    }
}
