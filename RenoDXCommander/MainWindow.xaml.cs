// MainWindow.xaml.cs — Constructor, field declarations, window lifecycle,
// addon file handling, and game list selection.

using Microsoft.UI;
using Microsoft.Extensions.DependencyInjection;
using RenoDXCommander.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using RenoDXCommander.Models;
using RenoDXCommander.ViewModels;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace RenoDXCommander;

public sealed partial class MainWindow : Window
{
    public MainViewModel ViewModel { get; }

    // Sensible default — used on first launch before any saved size exists
    private const int DefaultWidth  = 1280;
    private const int DefaultHeight = 1000;

    private readonly ICrashReporter _crashReporter;
    private readonly IGameNameService _gameNameService;
    private readonly IShaderPackService _shaderPackService;
    private readonly DlssPresetService _dlssPresetService;
    private readonly DofFixService _dofFixService;
    private readonly DlssEnablerService _dlssEnablerService;
    private readonly IOptiScalerService _optiScalerService;
    private readonly IAddonPackService _addonPackService;
    private readonly DetailPanelBuilder _detailPanelBuilder;
    private readonly DialogService _dialogService;
    private readonly SettingsHandler _settingsHandler;
    private readonly MassDeployHandler _massDeployHandler;
    private readonly InstallEventHandler _installEventHandler;
    private readonly WindowStateManager _windowStateManager;
    private readonly DragDropHandler _dragDropHandler;
    private readonly AddonFileWatcher _addonFileWatcher;

    private UpdateLogWindow? _updateLogWindow;

    /// <summary>Exposes the detail panel builder for extracted handler classes.</summary>
    internal DetailPanelBuilder DetailPanelBuilderInstance => _detailPanelBuilder;

    private string? _pendingReselect;
    // The card itself, so a game on two stores re-selects the same copy (name alone picks the first)
    private GameCardViewModel? _pendingReselectCard;
    private bool _forceClose;
    private bool _skipShutdownSaves;

    /// <summary>Set during Settings panel init to suppress SelectionChanged side-effects on tray combos.</summary>
    internal bool TrayComboInitializing;
    private FileSystemWatcher? _dataDirWatcher;
    private DispatcherTimer? _launchTimer;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _cardRebuildTimer;
    private GameCardViewModel? _pendingCardRebuild;
    private readonly CancellationTokenSource _lifetime = new();
    private ForegroundActivationTarget? _foregroundTarget;
    internal CancellationToken LifetimeToken => _lifetime.Token;
    internal bool IsShuttingDown => _lifetime.IsCancellationRequested;

    public MainWindow(MainViewModel viewModel, ICrashReporter crashReporter)
    {
        ViewModel = viewModel;
        ViewModel.InstallLifetime = LifetimeToken;
        _crashReporter = crashReporter;
        _gameNameService = App.Services.GetRequiredService<IGameNameService>();
        _shaderPackService = App.Services.GetRequiredService<IShaderPackService>();
        _dlssPresetService = App.Services.GetRequiredService<DlssPresetService>();
        _dofFixService = App.Services.GetRequiredService<DofFixService>();
        _dlssEnablerService = App.Services.GetRequiredService<DlssEnablerService>();
        _optiScalerService = App.Services.GetRequiredService<IOptiScalerService>();
        _addonPackService = viewModel.AddonPackServiceInstance;
        // Colour theme (Settings › General): recolour the shared brushes before the window is built
        var themePalette = ThemePresets.Resolve(viewModel.Settings.ColorTheme, viewModel.Settings.CustomThemeColors);
        if (themePalette != ThemePalette.Default) ThemeService.Apply(themePalette);
        InitializeComponent();
        // UI language (Services/Localization.cs): MainWindow.xaml's own text
        // (About translator credits are built lazily when AboutPanel is first opened)
        LocalizationXaml.TranslateTree(Content);
        SetUpEscapeKey();
        SetUpNavHistory();
        // Hide immediately if starting minimized — must be before any Activate() call
        if (App._startMinimized)
            AppWindow.Hide();
        InitializeSkeletons();
        _detailPanelBuilder = new DetailPanelBuilder(
            this,
            App.Services.GetRequiredService<IGameNameService>(),
            App.Services.GetRequiredService<IPeHeaderService>(),
            App.Services.GetRequiredService<DlssPresetService>(),
            App.Services.GetRequiredService<IDlssStreamlineService>(),
            App.Services.GetRequiredService<IDxvkService>(),
            App.Services.GetRequiredService<IDllOverrideService>(),
            App.Services.GetRequiredService<IAuxInstallService>(),
            App.Services.GetRequiredService<IShaderPackService>(),
            App.Services.GetRequiredService<IOptiScalerWikiService>(),
            App.Services.GetRequiredService<IHdrDatabaseService>(),
            App.Services.GetRequiredService<IOptiScalerService>());
        RecommendedMods = new(ViewModel.HttpClient, App.Services.GetRequiredService<IGitHubReleaseClient>(), RhiPaths.DataDir,
            App.Services.GetRequiredService<NexusDownloadService>());
        ViewModel.Settings.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is nameof(SettingsViewModel.NexusIsPremium) or nameof(SettingsViewModel.NexusApiKey))
                DispatcherQueue?.TryEnqueue(() =>
                {
                    if (!IsShuttingDown && ViewModel.SelectedGame is { } current &&
                        RecommendedMods.ForGame(current.GameName).Any(m => m.Source == "Nexus"))
                        _detailPanelBuilder.Layout.RefreshRecommendations(force: true);
                });
        };
        ViewModel.RefreshRecommendations += () => _ = Task.Run(() =>
            RecommendedMods.RefreshAsync(() => DispatcherQueue?.TryEnqueue(() =>
            {
                if (!IsShuttingDown && ViewModel.SelectedGame is { } game &&
                    (RecommendedMods.ForGame(game.GameName).Length > 0 || _detailPanelBuilder.Layout.GetContainer("RecommendedMods") != null))
                    _detailPanelBuilder.ApplySectionOrder();
            }), LifetimeToken));
        // Driver profile changed elsewhere (limiter install turning the driver FPS limit off): rebuild Driver Settings
        ViewModel.DriverProfileChanged += card => _detailPanelBuilder.RefreshDriverSettingsIfShown(card);
        // The game shown at startup is often built before NVAPI is ready: rebuild only its DLSS / Driver Settings once it is
        _dlssPresetService.Initialized += () => DispatcherQueue?.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            // Only when that game's page has been built (otherwise the normal selection path builds it with NVAPI ready)
            if (ViewModel.SelectedGame is { } shown && ReferenceEquals(_lastBuiltCard, shown))
            {
                CrashReporter.Log($"[MainWindow] NVAPI ready — rebuilding NVIDIA sections for '{shown.GameName}'");
                _detailPanelBuilder.RebuildNvidiaSections(shown);
            }
        });

        _dialogService = new DialogService(this);
        ViewModel.ConfirmAtomicHeartDlssFix = _dialogService.ConfirmAtomicHeartDlssFixAsync;
        _settingsHandler = new SettingsHandler(this);
        GammaService.Start(ViewModel, DispatcherQueue, hwnd => _overlayWindow?.GameBehind(hwnd));
        _massDeployHandler = new MassDeployHandler(this);
        _installEventHandler = new InstallEventHandler(this, PickFolderAsync);
        SetControlPipeEnabled(ViewModel.Settings.ControlPipeEnabled);
        AuxInstallService.EnsureInisDir();       // create inis folder on first run
        AuxInstallService.EnsureReShadeStaging(); // create staging dir (DLLs downloaded by ReShadeUpdateService)
        _ = Task.Run(() =>
        {
            try { App.Services.GetRequiredService<CustomReShadeHashService>().EnsureInitialized(); }
            catch (Exception ex) { crashReporter.Log($"[MainWindow] CustomReShadeHashService init failed — {ex.Message}"); }
        });
        App.Services.GetRequiredService<IOptiScalerService>().SeedUserInis(); // seed OptiScaler INIs if missing
        Title = "RHI";
        // Fire-and-forget: check/download shader packs in the background (always off the UI thread,
        // and after GitHub OAuth token validation so conditional requests never hit a 401 storm).
        bool cacheAllShaders = ViewModel.Settings.CacheAllShaders;
        Task shaderTask = Task.Run(async () =>
        {
            await App.GitHubTokenReadyTask.ConfigureAwait(false);
            if (cacheAllShaders)
            {
                await _shaderPackService.EnsureLatestAsync().ConfigureAwait(false);
            }
            else
            {
                crashReporter.Log("[MainWindow] CacheAllShaders=false — skipping bulk shader download, checking downloaded packs only");
                await _shaderPackService.EnsureDownloadedPacksAsync().ConfigureAwait(false);
            }
        });
        shaderTask.SafeFireAndForget("MainWindow.ShaderPack");
        ViewModel.SetShaderPackReadyTask(shaderTask);
        // Fire-and-forget: fetch the addon list early so the Addons UI has it.
        // The update check (CheckAndUpdateAllAsync) is NOT run here: the manifest isn't loaded
        // yet, so manifest-driven addons would be skipped, and the init path runs a full check
        // once the manifest is applied (background scan, or the first-launch full scan).
        Task.Run(async () =>
        {
            try
            {
                await App.GitHubTokenReadyTask.ConfigureAwait(false);
                await _addonPackService.EnsureLatestAsync();
            }
            catch (Exception ex) { crashReporter.Log($"[MainWindow] Addon pack init failed — {ex.Message}"); }
        }).SafeFireAndForget("MainWindow.AddonPack");
        _crashReporter.Log("[MainWindow.MainWindow] InitializeComponent complete");
        // Set a sensible default size immediately so the window isn't huge on first launch.
        // TryRestoreWindowBounds (called on Activated) will then override this with the
        // saved size+position from the previous session, if one exists.
        AppWindow.Resize(new Windows.Graphics.SizeInt32(DefaultWidth, DefaultHeight));

        // Enforce minimum window size and enable Win32 drag-and-drop via WindowStateManager
        var hwnd = WindowNative.GetWindowHandle(this);
        NativeInterop.EnableDarkTitleBar(hwnd);
        _dragDropHandler = new DragDropHandler(this, _crashReporter);
        _windowStateManager = new WindowStateManager(this, hwnd, _dragDropHandler, _crashReporter);
        _windowStateManager.DevicesChanged = OnDevicesChanged;
        _windowStateManager.InstallWndProcSubclass();
        bool dropHelperEnabled = ViewModel.Settings.DropHelperEnabled;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (IsShuttingDown) return;
            _windowStateManager.EnableDragAccept(dropHelperEnabled);
            _windowStateManager.LogWindowInventory("startup");
        });

        // Initialize system tray
        if (ViewModel.Settings.CloseToTray || ViewModel.Settings.RecentGamesMenu)
        {
            TrayIconService.Initialize(
                _windowStateManager.Hwnd,
                onShowWindow: () => DispatcherQueue.TryEnqueue(BringToFront),
                onExit: () => DispatcherQueue.TryEnqueue(() => { _forceClose = true; this.Close(); }),
                onLaunchGame: (name) =>
                {
                    var card = ViewModel.AllCards.FirstOrDefault(c =>
                        c.GameName.Equals(name, StringComparison.OrdinalIgnoreCase));
                    if (card != null)
                    {
                        DispatcherQueue.TryEnqueue(async () => await LaunchGameAsync(card));
                    }
                });
            TrayIconService.UpdateRecentGames(ViewModel.Settings.RecentGamesMenu ? ViewModel.Settings.RecentLaunches : new List<string>());
        }

        // Jump list (taskbar right-click) — independent of tray icon
        if (ViewModel.Settings.RecentGamesMenu && ViewModel.Settings.RecentLaunches.Count > 0)
        {
            var recentSnapshot = ViewModel.Settings.RecentLaunches.ToList();
            _crashReporter.Log($"[MainWindow] Updating jump list with {recentSnapshot.Count} games");
            _ = Task.Run(() => TrayIconService.UpdateJumpList(recentSnapshot));
        }
        else
        {
            _crashReporter.Log($"[MainWindow] Jump list skipped — RecentGamesMenu={ViewModel.Settings.RecentGamesMenu}, RecentLaunches.Count={ViewModel.Settings.RecentLaunches.Count}");
        }

        // Apply compact size and lock immediately in the constructor.
        // There may be a tiny WinUI layout adjustment on first render, but the lock
        // prevents the user from resizing the window freely.
        // Set the title bar icon (unpackaged apps need this explicitly)
        var exeDir = AppPaths.ExeDir;
        AppWindow.SetIcon(Path.Combine(exeDir, "icon.ico"));

        // Dark title bar — match our theme (and the colour theme when it changes)
        ApplyTitleBarColors();
        ThemeService.ThemeChanged += OnColorThemeChanged;
        // Restore window size & position after activation (ensure HWND is ready)
        this.Activated += MainWindow_Activated;
        ViewModel.SetDispatcher(DispatcherQueue);
        ViewModel.UiThreadNativeId = NativeInterop.GetCurrentThreadId(); // capture UI thread ID for freeze diagnostics
        ViewModel.MainWindowHwnd   = WinRT.Interop.WindowNative.GetWindowHandle(this); // for pump-responsiveness probe
        ViewModel.WindowStateManagerRef = _windowStateManager; // for sleep-resume grace period
        ViewModel.ConfirmForeignDxgiOverwrite = _dialogService.ShowForeignDxgiConfirmDialogAsync;
        ViewModel.ConfirmSourceEngineInstall = _dialogService.ShowSourceEngineInstallDialogAsync;
        ViewModel.ShowVulkanAdminRequiredDialog = _dialogService.ShowVulkanAdminRequiredDialogAsync;
        ViewModel.RequestOverridesPanelRebuild = card =>
            DispatcherQueue.TryEnqueue(() => { BuildOverridesPanel(card); _detailPanelBuilder.ApplySectionOrder(); });
        ViewModel.RequestDetailPanelRebuild = card =>
        {
            CrashReporter.RecordEnqueueAction($"[{DateTime.Now:HH:mm:ss.fff}] [Enqueue] N T{System.Threading.Thread.CurrentThread.ManagedThreadId}(bg) RequestDetailPanelRebuild({card.GameName})");
            DispatcherQueue.TryEnqueue(() =>
            {
                CrashReporter.RecordEnqueueAction($"[{DateTime.Now:HH:mm:ss.fff}] [Callback:Start] N UI RequestDetailPanelRebuild({card.GameName})");
                try
                {
                    // Re-find the card by name+store in case BuildCards replaced it concurrently
                    var live = ViewModel.AllCards.FirstOrDefault(c =>
                        c.GameName.Equals(card.GameName, StringComparison.OrdinalIgnoreCase)
                        && c.Source == card.Source)
                        ?? card;
                    PopulateDetailPanel(live);
                }
                catch (Exception ex)
                {
                    _crashReporter?.Log($"[RequestDetailPanelRebuild] Exception: {ex.Message}");
                }
                finally { CrashReporter.RecordEnqueueAction($"[{DateTime.Now:HH:mm:ss.fff}] [Callback:End] N UI RequestDetailPanelRebuild({card.GameName})"); }
            });
        };
        ViewModel.RequestCardRebuild = card =>
        {
            CrashReporter.RecordEnqueueAction($"[{DateTime.Now:HH:mm:ss.fff}] [Enqueue] N T{System.Threading.Thread.CurrentThread.ManagedThreadId}(bg) RequestCardRebuild({card.GameName})");
            DispatcherQueue.TryEnqueue(() =>
            {
                if (IsShuttingDown) return;
                _pendingCardRebuild = card;
                if (_cardRebuildTimer == null)
                {
                    _cardRebuildTimer = DispatcherQueue.CreateTimer();
                    _cardRebuildTimer.Interval = TimeSpan.FromMilliseconds(60);
                    _cardRebuildTimer.IsRepeating = false;
                    _cardRebuildTimer.Tick += (_, _) =>
                    {
                        if (IsShuttingDown) return;
                        var target = _pendingCardRebuild;
                        _pendingCardRebuild = null;
                        if (target == null) return;
                        CrashReporter.RecordEnqueueAction($"[{DateTime.Now:HH:mm:ss.fff}] [Callback:Start] N UI RequestCardRebuild({target.GameName})");
                        try
                        {
                            // Re-evaluate Luma injection for this card after an API override change.
                            ViewModel.ReevaluateLumaForCard(target);
                            PopulateDetailPanel(target);
                        }
                        finally { CrashReporter.RecordEnqueueAction($"[{DateTime.Now:HH:mm:ss.fff}] [Callback:End] N UI RequestCardRebuild({target.GameName})"); }
                    };
                }
                _cardRebuildTimer.Start();
            });
        };
        ViewModel.ShowShaderSelectionPicker = async (current) =>
            await ShaderPopupHelper.ShowAsync(Content.XamlRoot, _shaderPackService, current, ShaderPopupHelper.PopupContext.Global);
        ViewModel.ShowPerGameShaderSelectionPicker = async (gameName, current) =>
            await ShaderPopupHelper.ShowAsync(Content.XamlRoot, _shaderPackService, current, ShaderPopupHelper.PopupContext.PerGame);
        ViewModel.ScrollToSelectedGame = () =>
        {
            if (ViewModel.SelectedGame != null && GameList.Items.Contains(ViewModel.SelectedGame))
                GameList.ScrollIntoView(ViewModel.SelectedGame);
        };
        ViewModel.PeriodicAppUpdateCheck = () =>
            CheckForAppUpdateAsync().SafeFireAndForget("MainWindow.PeriodicAppUpdate");
        ViewModel.PropertyChanged += OnViewModelChanged;
        ViewModel.ManualGameAdded += OpenAddedGame;
        ViewModel.FolderMigrated += OnFolderMigrated;
        ViewModel.CardsMerged += () =>
        {
            if (ViewModel.SelectedGame is { } shown && ReferenceEquals(_lastBuiltCard, shown))
                _detailPanelBuilder.RefreshDlssSectionAfterMerge(shown);
        };
        HookAntivirusNotice();
        HookCustomGamesNotice();
        StartStatusBarTimer();
        // Admin Mode couldn't start RHI elevated (its task points elsewhere, or didn't start it): say why
        if (App.StartupNotice is { } startupNotice)
            DispatcherQueue?.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
                () => ShowStatusBarMessage(startupNotice, TimeSpan.FromSeconds(30)));
        GameList.ItemsSource = ViewModel.DisplayedGames;
        EnableGameListMultiSelect();
        // When the filtered game list changes, preserve selection if the selected game is still visible
        ViewModel.DisplayedGames.CollectionChanged += (_, _) =>
        {
            if (_pendingReselect != null)
                DispatcherQueue?.TryEnqueue(TryRestoreSelection);
        };
        // Preserve selection across filter changes — if selected game is still in the new list, reselect it
        ViewModel.Filter.PreFilterAction = () =>
        {
            if (GameList.SelectedItem is GameCardViewModel selected)
            {
                _pendingReselect = selected.GameName;
                _pendingReselectCard = selected;
            }
        };
        // Apply initial visibility
        UpdatePageVisibility();
        // Interface size (Settings › General › Windows)
        if (ViewModel.Settings.UiScale != 100) ApplyUiScale(ViewModel.Settings.UiScale);
        HookUiScaleWheel();
        // Show version in status bar
        StatusBarVersionText.Content = $"v{Services.CrashReporter.AppVersion}";
        // Always show the ✕ clear button on search box
        SearchBox.Loaded += (_, _) => VisualStateManager.GoToState(SearchBox, "ButtonVisible", false);
        SetUpRestoreAndBackupHooks(); // restore review / automatic backup once the scan is done (MainWindow.Restore.cs)
        // Queue library load right after constructor returns so MainWindow.Activate() can present frame 1 immediately
        // Mods still set aside by a safe mode launch come back first, so the scan sees them
        DispatcherQueue?.TryEnqueue(() => StartLibraryAsync().SafeFireAndForget("MainWindow.Init"));
        // Games launched from RHI before it was restarted: keep watching them / revert display changes
        ResumeLaunchSessions();
        // Thaw any game left frozen by a prior killed/crashed RHI session and hook suspend state updates
        InitGameSuspend();
        // Old single-file extraction folders in %TEMP%\.net\RHI (background, after startup)
        ExtractionCacheCleaner.RunAsync(LifetimeToken).SafeFireAndForget("MainWindow.ExtractionCacheCleaner");
        // Rebuild custom filter chips when the collection changes
        ViewModel.Filter.CustomFilters.CollectionChanged += (_, _) =>
            DispatcherQueue?.TryEnqueue(RebuildCustomFilterChips);
        // Startup prompts must not race for the same modal slot after an update.
        _dialogService.ShowStartupDialogsAsync().SafeFireAndForget("MainWindow.StartupDialogs");
        // GitHub rejecting the token later in the session (expired / revoked): tell the user once
        GitHubTokenHandler.TokenWasRejected += () => DispatcherQueue?.TryEnqueue(() =>
            _dialogService.ShowGitHubTokenNoticeIfNeededAsync().SafeFireAndForget("MainWindow.GitHubTokenNotice"));
        // Register .addon64/.addon32 file associations off the UI thread (per-user, no admin)
        _ = Task.Run(() => FileAssociationService.Register(crashReporter));
        // Watch Downloads folder for addon files
        _addonFileWatcher = new AddonFileWatcher(crashReporter);
        _addonFileWatcher.AddonFileDetected += path =>
            DispatcherQueue?.TryEnqueue(() => HandleAddonFileAsync(path).SafeFireAndForget("MainWindow.HandleAddonFile"));
        _addonFileWatcher.ArchiveFileDetected += path =>
            DispatcherQueue?.TryEnqueue(() => HandleArchiveFileAsync(path).SafeFireAndForget("MainWindow.HandleArchiveFile"));
        // Apply saved watch folder if configured (deferred past frame 1 so FileSystemWatcher init doesn't block Activate)
        var savedFolder = ViewModel.Settings.AddonWatchFolder;
        DispatcherQueue?.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (IsShuttingDown) return;
            if (!string.IsNullOrWhiteSpace(savedFolder))
                _addonFileWatcher.SetWatchPath(savedFolder);
            else
                _addonFileWatcher.Start();
        });
        this.Closed += MainWindow_Closed;

        // Handle pending launch from --launch argument
        if (!string.IsNullOrEmpty(App._pendingLaunchGame))
        {
            var name = App._pendingLaunchGame;
            App._pendingLaunchGame = null;
            LaunchByNameWhenLoaded(name); // waits for the library
        }

        // Installer shutdown signal & dev screenshot hook: FileSystemWatcher on RhiPaths.DataDir
        // (zero idle polling; reacts immediately instead of polling every 2 seconds on the UI thread).
        DispatcherQueue?.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (!IsShuttingDown) StartDataDirSignalWatcher();
        });

        // RHI overlay hotkey (works in the tray too)
        DispatcherQueue?.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, InitRhiOverlay);

        // In-app Console button in the bottom status bar + Ctrl+` toggle (MainWindow.Console.cs)
        DispatcherQueue?.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, InitConsoleDrawer);

        // Tabs layout: mockup top bar, sidebar and footer (no-op in Classic)
        DispatcherQueue?.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, ApplyTabsChrome);

        // If started with --minimized, initialize tray and stay hidden
        if (App._startMinimized)
        {
            StartMinimizedToTray();
            // WinUI may re-present the window after construction — hide again on next tick
            DispatcherQueue?.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                AppWindow.Hide();
            });
        }
        else
        {
            // Publish after construction/initial presentation. The installer discovers
            // the final window's PID, including when Admin Mode relaunches via a task.
            DispatcherQueue?.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (!IsShuttingDown)
                    _foregroundTarget = new ForegroundActivationTarget(_windowStateManager.Hwnd,
                        action => DispatcherQueue?.TryEnqueue(() => action()) == true, BringToFront);
            });
        }
    }

    /// <summary>
    /// Called when starting with --minimized flag. Initializes the app without showing the window.
    /// </summary>
    public void StartMinimizedToTray()
    {
        _crashReporter.Log("[MainWindow] StartMinimizedToTray called");
        
        // Force tray icon initialization regardless of setting (user explicitly wants to start minimized)
        TrayIconService.Initialize(
            _windowStateManager.Hwnd,
            onShowWindow: () => DispatcherQueue.TryEnqueue(BringToFront),
            onExit: () => DispatcherQueue.TryEnqueue(() => { _forceClose = true; this.Close(); }),
            onLaunchGame: (name) =>
            {
                var card = ViewModel.AllCards.FirstOrDefault(c =>
                    c.GameName.Equals(name, StringComparison.OrdinalIgnoreCase));
                if (card != null)
                {
                    DispatcherQueue.TryEnqueue(async () => await LaunchGameAsync(card));
                }
            });
        TrayIconService.UpdateRecentGames(ViewModel.Settings.RecentGamesMenu ? ViewModel.Settings.RecentLaunches : new List<string>());
        
        // Update jump list if enabled
        if (ViewModel.Settings.RecentGamesMenu && ViewModel.Settings.RecentLaunches.Count > 0)
        {
            var recentSnapshot = ViewModel.Settings.RecentLaunches.ToList();
            _ = Task.Run(() => TrayIconService.UpdateJumpList(recentSnapshot));
        }
    }

    private void MainWindow_Activated(object? sender, WindowActivatedEventArgs e)
    {
        try
        {
            // Only restore once
            this.Activated -= MainWindow_Activated;

            // Always restore saved bounds — even when starting minimized, so the
            // window has the correct size/position when the user later shows it from tray.
            _windowStateManager.TryRestoreWindowBounds();

            // If starting minimized, hide after restoring bounds
            if (App._startMinimized)
            {
                AppWindow.Hide();
                return;
            }

            // Request focus without attaching to another process's input queue.
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            NativeInterop.ForceToForeground(hwnd);

            // Apply bounds a second time deferred — on some systems (especially after reboot)
            // WinUI's layout system resizes the window after Activated fires. The deferred
            // re-apply ensures our saved size wins over the default layout size.
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                try { _windowStateManager.TryRestoreWindowBounds(); }
                catch (Exception ex) { CrashReporter.Log($"[MainWindow.MainWindow_Activated] Deferred window bounds restore failed — {ex.Message}"); }
            });
        }
        catch (Exception ex) { _crashReporter.Log($"[MainWindow.MainWindow_Activated] Failed to restore window bounds — {ex.Message}"); }
    }

    private void MainWindow_Closed(object? sender, WindowEventArgs e)
    {
        if (IsShuttingDown) return;
        if (ViewModel.Settings.CloseToTray && !_forceClose)
        {
            e.Handled = true;
            ClearSpotlightCoverCache();
            this.AppWindow.Hide();
            return;
        }
        if (!_forceClose && _gameSuspendService?.GetAll().Count > 0)
        {
            e.Handled = true;
            ConfirmCloseWithSuspendedGamesAsync().SafeFireAndForget("MainWindow.ConfirmCloseWithSuspended");
            return;
        }

        _foregroundTarget?.Dispose();
        DisposeRhiOverlay();
        _lifetime.Cancel();
        StopDataDirSignalWatcher();
        _launchTimer?.Stop();
        _selectionDebounceTimer?.Stop();
        _searchDebounceTimer?.Stop();
        StopStatusBarTimer();
        _crashReporter.Log("[Shutdown] Sequence started");
        // A step that never returns would leave RHI running without a window. Longer than every step's own time limit together.
        _ = Task.Delay(TimeSpan.FromSeconds(60)).ContinueWith(_ =>
        {
            try { CrashReporter.LogSync("[Shutdown] Still not closed after 60 s — ending the process"); }
            finally { Environment.Exit(0); }
        }, TaskScheduler.Default);
        RunShutdownStep("control pipe", ControlPipeServer.Stop);
        var gammaCleanup = GammaService.StopAsync();
        // Never auto-thaw all suspended games on RHI exit/restart (thawing multiple heavy DX12 games
        // simultaneously can lock up the GPU driver). suspended_games.json stays on disk so RHI
        // re-attaches to them automatically on next launch.
        RunShutdownStep("dialogs", DialogService.Stop);
        RunShutdownStep("background timers", ViewModel.StopBackgroundWork);
        RunShutdownStep("panel scans", _detailPanelBuilder.StopBackgroundWork);

        // An auxiliary Window keeps WinUI alive even after the main Window closes.
        RunShutdownStep("update log window", () => _updateLogWindow?.Close());
        ViewModel.PropertyChanged -= OnViewModelChanged;
        if (_detailPanelBuilder.CurrentDetailCard != null)
            _detailPanelBuilder.CurrentDetailCard.PropertyChanged -= _detailPanelBuilder.DetailCard_PropertyChanged;
        RunShutdownStep("file watcher", _addonFileWatcher.Dispose);
        RunShutdownStep("drag and drop", _windowStateManager.CleanupOleDragDrop);
        RunShutdownStep("tray", TrayIconService.Dispose);
        if (!_skipShutdownSaves)
        {
            // Save first, then flush: SaveSettingsPublic schedules a debounced write.
            RunShutdownStep("settings", () => { ViewModel.SaveSettingsPublic(); ViewModel.FlushPendingSaves(); });
            // During initialization the card list can be empty/partial. Preserve the last good library.
            if (!ViewModel.IsLoading)
                RunShutdownStep("library", () => { ViewModel.SaveLibraryPublic(); ViewModel.FlushSaveLibrary(); });
            else
                RunShutdownStep("library-flush", ViewModel.FlushSaveLibrary);
            RunShutdownStep("window bounds", _windowStateManager.SaveWindowBounds);
        }
        RunShutdownStep("HDR calibration", () => gammaCleanup.GetAwaiter().GetResult());
        RunShutdownStep("single instance", SingleInstanceService.Stop);
        _crashReporter.Log("[Shutdown] All steps complete — exiting");
        CrashReporter.Shutdown(); // flush async log channel (waits up to 2s for drain)
        Application.Current.Exit();
        // Hard fallback: if WinUI message loop doesn't terminate (e.g. fire-and-forget tasks
        // keeping thread pool alive), force process exit after a short grace period.
        // 5s > CrashReporter.Shutdown's 2s drain wait, so the log is flushed before this fires.
        _ = Task.Delay(5000).ContinueWith(_ => Environment.Exit(0));
    }

    private void StartDataDirSignalWatcher()
    {
        void CheckSignalsOnUi()
        {
            if (IsShuttingDown) return;
            var signalPath = RhiPaths.Combine("rhi_shutdown_requested");
            if (File.Exists(signalPath))
            {
                try { File.Delete(signalPath); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                StopDataDirSignalWatcher();
                _crashReporter.Log("[MainWindow] Shutdown signal received from installer — exiting");
                RequestExit();
                return;
            }
            CheckDevScreenshotRequest();
        }

        try
        {
            var dir = RhiPaths.DataDir;
            Directory.CreateDirectory(dir);
            var watcher = new FileSystemWatcher(dir)
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.CreationTime,
                IncludeSubdirectories = false,
            };
            void OnSignalEvent(object _, FileSystemEventArgs e)
            {
                var name = e.Name;
                if (string.Equals(name, "rhi_shutdown_requested", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(name, "rhi_screenshot_requested", StringComparison.OrdinalIgnoreCase))
                {
                    DispatcherQueue?.TryEnqueue(CheckSignalsOnUi);
                }
            }
            watcher.Created += OnSignalEvent;
            watcher.Changed += OnSignalEvent;
            watcher.Renamed += (s, e) => OnSignalEvent(s, e);
            watcher.EnableRaisingEvents = true;
            _dataDirWatcher = watcher;
            // Check once immediately in case a signal arrived before the watcher started
            CheckSignalsOnUi();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            _crashReporter.Log($"[MainWindow.StartDataDirSignalWatcher] Watcher failed — {ex.Message}");
        }
    }

    private void StopDataDirSignalWatcher()
    {
        var w = _dataDirWatcher;
        _dataDirWatcher = null;
        if (w != null)
        {
            try { w.EnableRaisingEvents = false; w.Dispose(); }
            catch (ObjectDisposedException) { }
        }
    }

    internal void RequestExit()
    {
        if (IsShuttingDown) return;
        _forceClose = true;
        Close();
    }

    private void RunShutdownStep(string name, Action cleanup)
    {
        try { cleanup(); }
        catch (Exception ex) { _crashReporter.Log($"[Shutdown] {name} failed — {ex.Message}"); }
    }

    // ── Addon file handling (Downloads watcher + file association) ───────────────

    /// <summary>
    /// Shows/restores the window and requests foreground activation, flashing the taskbar if refused.
    /// Must be called on the UI thread.
    /// </summary>
    internal void BringToFront()
    {
        if (IsShuttingDown) return;
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        AppWindow.Show();                               // unhide if hidden (CloseToTray / start-minimized)
        this.Activate();                                // update WinUI internal state
        NativeInterop.ForceToForeground(hwnd);
    }

    /// <summary>
    /// Waits for initialization to complete, then delegates to the drag-drop handler.
    /// </summary>
    internal async Task HandleAddonFileAsync(string filePath)
    {
        try
        {
            _crashReporter.Log($"[MainWindow.HandleAddonFile] Processing '{Path.GetFileName(filePath)}'");

            // Wait for game list to be populated before showing the picker
            while (ViewModel.IsLoading)
                await Task.Delay(200, LifetimeToken);
            if (IsShuttingDown) return;

            // Bring window to front
            NativeInterop.SetForegroundWindow(WinRT.Interop.WindowNative.GetWindowHandle(this));

            // Delete source after install only if the file is in the addon watch folder
            var watchFolder = _addonFileWatcher.CurrentWatchPath;
            var fileDir = Path.GetDirectoryName(filePath);
            bool shouldDelete = !string.IsNullOrEmpty(watchFolder) && !string.IsNullOrEmpty(fileDir)
                && string.Equals(Path.GetFullPath(fileDir), Path.GetFullPath(watchFolder), StringComparison.OrdinalIgnoreCase);

            await _dragDropHandler.ProcessDroppedAddon(filePath, deleteSourceAfterInstall: shouldDelete);
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[MainWindow.HandleAddonFile] Failed — {ex.Message}");
        }
    }

    /// <summary>
    /// Handles an incoming nxm:// URL forwarded from a second instance or from the command line.
    /// Parses the NXM link and dispatches to the ViewModel's HandleNxmLinkAsync.
    /// Dev-unlocked only — no-op for regular users.
    /// </summary>
    internal void HandleNxmUrl(string nxmUrl)
    {
        if (!FeatureFlags.NexusMods) return;

        // Strip the "nxm:" pipe-forwarding prefix if present — the pipe listener prepends it
        // to distinguish NXM messages from addon file paths, but the parser expects a raw nxm:// URL.
        if (nxmUrl.StartsWith("nxm:nxm://", StringComparison.OrdinalIgnoreCase))
            nxmUrl = nxmUrl.Substring("nxm:".Length);

        var link = NxmProtocolHandler.Parse(nxmUrl);
        if (link == null)
        {
            _crashReporter.Log($"[MainWindow.HandleNxmUrl] Failed to parse NXM URL: {nxmUrl}");
            return;
        }

        _crashReporter.Log($"[MainWindow.HandleNxmUrl] Routing NXM: {link.Domain}/mods/{link.ModId}/files/{link.FileId}");

        // Wait for initialization to complete before processing — same pattern as HandleAddonFile
        _ = Task.Run(async () =>
        {
            try
            {
                while (ViewModel.IsLoading)
                    await Task.Delay(200, LifetimeToken);
                if (IsShuttingDown) return;
                DispatcherQueue?.TryEnqueue(() =>
                {
                    if (IsShuttingDown) return;
                    BringToFront();
                    if (ViewModel.FindNxmCard(link) == null)
                        ShowStatusBarMessage(Localization.L("No RenoDX mod in RHI matches this Nexus link. Use the manual download on Nexus, then drop the file on RHI."), TimeSpan.FromSeconds(12));
                    _ = ViewModel.HandleNxmLinkAsync(link);
                });
            }
            catch (OperationCanceledException) when (IsShuttingDown) { /* Expected: the wait is cancelled because the app is shutting down. */ }
        });
    }

    internal async Task HandleArchiveFileAsync(string filePath)
    {
        try
        {
            _crashReporter.Log($"[MainWindow.HandleArchiveFile] Processing '{Path.GetFileName(filePath)}'");

            while (ViewModel.IsLoading)
                await Task.Delay(200, LifetimeToken);
            if (IsShuttingDown) return;
            NativeInterop.SetForegroundWindow(WinRT.Interop.WindowNative.GetWindowHandle(this));

            // Check if this is a Luma mod archive
            var ext = Path.GetExtension(filePath);
            if ((ext.Equals(".zip", StringComparison.OrdinalIgnoreCase) || ext.Equals(".7z", StringComparison.OrdinalIgnoreCase))
                && DragDropHandler.IsLumaArchive(filePath))
            {
                // Show game picker filtered to Luma-enabled games
                var lumaGames = ViewModel.AllCards
                    .Where(c => c.LumaFeatureEnabled && !string.IsNullOrEmpty(c.InstallPath))
                    .OrderBy(c => c.GameName, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                if (lumaGames.Count == 0)
                {
                    _crashReporter.Log("[MainWindow.HandleArchiveFile] Luma archive detected but no Luma-enabled games found");
                    return;
                }

                // Try fuzzy match by filename to pre-select in the picker
                var fileName = Path.GetFileNameWithoutExtension(filePath).ToLowerInvariant();
                var gameNames = lumaGames.Select(c => c.GameName).ToList();
                var autoMatchIndex = gameNames.FindIndex(name =>
                    fileName.Contains(name.ToLowerInvariant().Replace(":", "").Replace("™", "").Replace("®", "")));

                // Always show picker — pre-select the matched game if found
                var combo = new ComboBox
                {
                    ItemsSource = DragDropHandler.PickerNames(lumaGames),
                    SelectedIndex = autoMatchIndex >= 0 ? autoMatchIndex : 0,
                    FontSize = 12,
                    HorizontalAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Stretch,
                };
                var pickerDialog = new ContentDialog
                {
                    Title = "🌙 Install Luma Addon",
                    Content = new StackPanel
                    {
                        Spacing = 8,
                        Children =
                        {
                            new TextBlock { Text = $"Install {Path.GetFileName(filePath)} to:", TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap, FontSize = 12 },
                            combo,
                        }
                    },
                    PrimaryButtonText = "Install",
                    CloseButtonText = "Cancel",
                    XamlRoot = Content.XamlRoot,
                    RequestedTheme = Microsoft.UI.Xaml.ElementTheme.Dark,
                };
                var result = await DialogService.ShowSafeAsync(pickerDialog);
                if (result != ContentDialogResult.Primary) return;
                var selectedCard = DragDropHandler.PickedGame(lumaGames, combo.SelectedIndex);

                // Delete the source from the watch folder only once it's installed (not when cancelled, refused or failed)
                if (selectedCard != null && await _dragDropHandler.ProcessDroppedLumaArchiveAsync(filePath, selectedCard))
                    DeleteFromWatchFolder(filePath);
                return;
            }

            await _dragDropHandler.ProcessDroppedArchive(filePath);

            // Archives are not auto-deleted — the user may want to keep them
            // (they are large files, and cancelling the dialog should never delete them).
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[MainWindow.HandleArchiveFile] Failed — {ex.Message}");
        }
    }

    private void DeleteFromWatchFolder(string filePath)
    {
        var watchFolder = _addonFileWatcher.CurrentWatchPath;
        var fileDir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(watchFolder) && !string.IsNullOrEmpty(fileDir)
            && string.Equals(Path.GetFullPath(fileDir), Path.GetFullPath(watchFolder), StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                if (File.Exists(filePath))
                {
                    File.Delete(filePath);
                    _crashReporter.Log($"[MainWindow.HandleArchiveFile] Deleted source archive '{Path.GetFileName(filePath)}' from watch folder");
                }
            }
            catch (Exception delEx)
            {
                _crashReporter.Log($"[MainWindow.HandleArchiveFile] Failed to delete source archive — {delEx.Message}");
            }
        }
    }

    // ── Game list selection ──────────────────────────────────────────────────────

    private DispatcherTimer? _selectionDebounceTimer;
    private GameCardViewModel? _pendingSelectionCard;
    private GameCardViewModel? _lastBuiltCard; // tracks which card the panel was last fully built for
    private long _lastSelectionBuildTick;
    private bool _selectionImmediateQueued;

    /// <summary>True when the user has been idle long enough to rebuild on the next UI tick without debounce lag.</summary>
    internal static bool ShouldRunImmediateSelection(long nowTick, long lastBuildTick, bool alreadyQueued, long idleThresholdMs = 180)
        => !alreadyQueued && (lastBuildTick == 0 || nowTick - lastBuildTick >= idleThresholdMs);

    private void ExecutePendingSelectionRebuild()
    {
        if (IsShuttingDown) return;
        var target = _pendingSelectionCard;
        if (target == null || target != ViewModel.SelectedGame) return;
        // Skip full rebuild when the same card is selected again (e.g. background
        // merge re-fires SelectionChanged for the already-selected game). This prevents
        // duplicate TryEnqueue(Low) callbacks from accumulating and causing WinUI
        // layout hangs in the NeuralRendering / DriverProfile sections.
        if (target == _lastBuiltCard)
        {
            ApplyPendingNavPanel(target);
            _crashReporter?.Log($"[SelectionDebounce] Skipping rebuild — same card already built: '{target.GameName}'");
            return;
        }
        _lastSelectionBuildTick = Environment.TickCount64;
        _lastBuiltCard = target;
        CrashReporter.RecordEnqueueAction($"[{DateTime.Now:HH:mm:ss.fff}] [Callback:Start] N UI SelectionDebounce({target.GameName})");
        _crashReporter?.Log($"[SelectionDebounce] PopulateDetailPanel start: '{target.GameName}'");
        PopulateDetailPanel(target);
        _crashReporter?.Log($"[SelectionDebounce] PopulateDetailPanel done, BuildOverridesPanel start: '{target.GameName}'");
        DetailPanel.Visibility = Visibility.Visible;
        BuildOverridesPanel(target);
        _crashReporter?.Log($"[SelectionDebounce] BuildOverridesPanel done: '{target.GameName}'");
        if (NeuralRenderingContainer.Visibility != Visibility.Visible)  NeuralRenderingContainer.Visibility = Visibility.Visible;
        if (NvidiaProfileDlssContainer.Visibility != Visibility.Visible)   NvidiaProfileDlssContainer.Visibility = Visibility.Visible;
        if (NvidiaProfileDriverContainer.Visibility != Visibility.Visible) NvidiaProfileDriverContainer.Visibility = Visibility.Visible;
        if (ManagementContainer.Visibility != Visibility.Visible)       ManagementContainer.Visibility = Visibility.Visible;
        _detailPanelBuilder.ApplySectionOrder();
        ApplyPendingNavPanel(target);
        _crashReporter?.Log($"[SelectionDebounce] ApplySectionOrder done: '{target.GameName}'");
    }

    private void GameList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        SyncMultiSelection();
        if (GameList.SelectedItem is GameCardViewModel card)
        {
            ViewModel.SelectedGame = card;
            _pendingSelectionCard = card;

            if (_selectionDebounceTimer == null)
            {
                _selectionDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
                _selectionDebounceTimer.Tick += (s, ev) =>
                {
                    _selectionDebounceTimer.Stop();
                    ExecutePendingSelectionRebuild();
                };
            }

            // Leading-edge + trailing debounce: single clicks after >= 180 ms idle dispatch on the next
            // Normal UI tick (lets ListView highlight paint first with zero re-entrancy), while rapid
            // arrow-key / wheel browsing falls back to the 150 ms trailing debounce.
            if (ShouldRunImmediateSelection(Environment.TickCount64, _lastSelectionBuildTick, _selectionImmediateQueued)
                && DispatcherQueue != null)
            {
                _selectionDebounceTimer.Stop();
                _selectionImmediateQueued = true;
                _lastSelectionBuildTick = Environment.TickCount64;
                DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal, () =>
                {
                    _selectionImmediateQueued = false;
                    ExecutePendingSelectionRebuild();
                });
            }
            else
            {
                _selectionDebounceTimer.Stop();
                _selectionDebounceTimer.Start();
            }
        }
        else
        {
            // During a filter/search ReplaceAll reset, ListView briefly clears SelectedItem even when the
            // same game is still in DisplayedGames and TryRestoreSelection is about to re-select it on the
            // next tick. Keep the built panels intact so typing in search doesn't tear down & rebuild the UI.
            if (_pendingReselectCard != null && ReferenceEquals(_pendingReselectCard, _lastBuiltCard)
                && ViewModel.DisplayedGames.Contains(_pendingReselectCard))
            {
                return;
            }
            ClearDetailPanels();
        }
    }

    private void ClearDetailPanels()
    {
        ViewModel.SelectedGame = null;
        // The panels are cleared below, so the page is no longer built for any game. Without this,
        // re-selecting the same game (a filter change clears and restores the selection) hit the
        // "same card already built" skip and left the page blank.
        _lastBuiltCard = null;
        _selectionImmediateQueued = false;
        if (PageList)
        {
            // Keep DetailPanel visible because the movable Games list box lives inside it;
            // ArrangeBlocks hides the game-specific blocks while keeping the Games list interactive.
            DetailPanel.Visibility = Visibility.Visible;
            _detailPanelBuilder?.Layout.ArrangeBlocks();
        }
        else
        {
            DetailPanel.Visibility = Visibility.Collapsed;
        }
        NeuralRenderingPanel.Children.Clear();
        NeuralRenderingContainer.Visibility = Visibility.Collapsed;
        NvidiaProfileDlssPanel.Children.Clear();
        NvidiaProfileDlssContainer.Visibility = Visibility.Collapsed;
        NvidiaProfileDriverPanel.Children.Clear();
        NvidiaProfileDriverContainer.Visibility = Visibility.Collapsed;
        ManagementPanel.Children.Clear();
        ManagementContainer.Visibility = Visibility.Collapsed;
        ExtrasPanel.Children.Clear();
        ExtrasContainer.Visibility = Visibility.Collapsed;
        ExperimentalPanel.Children.Clear();
        ExperimentalContainer.Visibility = Visibility.Collapsed;
    }
}
