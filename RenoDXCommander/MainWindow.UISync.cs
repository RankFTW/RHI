// MainWindow.UISync.cs — ViewModel-to-UI synchronization, card grid rendering,
// detail panel delegation, drag-drop delegation, and dialog delegation methods.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using Windows.Storage.Pickers;
using WinRT.Interop;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    // ── ViewModel → UI sync ───────────────────────────────────────────────────────

    /// <summary>
    /// Decides what initial-load completion (!loading &amp;&amp; !hasInitialized) must do to the game view:
    /// skeletons are always removed even when startup jumped straight to Settings (e.g. after a language
    /// restart); GameViewPanel is only shown when GameView is active, and a layout rebuild is deferred
    /// when another page is active so async DLSS / Driver Settings / Neural Rendering panels skipped by
    /// the Settings freeze guard rebuild on return.
    /// </summary>
    internal static (bool RemoveSkeletons, bool ShowGameView, bool DeferLayoutRebuild)
        ComputeInitialLoadUiTransition(bool loading, bool hasInitialized, AppPage currentPage)
    {
        if (loading || hasInitialized)
            return (false, false, false);

        bool onGameView = currentPage == AppPage.GameView;
        return (RemoveSkeletons: true, ShowGameView: onGameView, DeferLayoutRebuild: !onGameView);
    }

    private void OnViewModelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            switch (e.PropertyName)
            {
                case nameof(ViewModel.IsLoading):
                    var loading = ViewModel.IsLoading;
                    // After initial boot, keep the game view visible during refreshes
                    bool silent = ViewModel.HasInitialized;
                    // A refresh replaces all card objects. Clear _lastBuiltCard so the
                    // post-refresh debounce always triggers a fresh panel build regardless
                    // of which game was selected before the refresh started.
                    if (loading) _lastBuiltCard = null;
                    var initTransition = ComputeInitialLoadUiTransition(loading, silent, ViewModel.CurrentPage);
                    if (initTransition.RemoveSkeletons)
                        RemoveSkeletons();
                    if (initTransition.ShowGameView)
                        GameViewPanel.Visibility = Visibility.Visible; // already visible, but ensure
                    if (initTransition.DeferLayoutRebuild)
                        _layoutRebuildPending = true;
                    // LoadingPanel stays Collapsed always — skeleton replaces it
                    RefreshBtn.IsEnabled = !loading;
                    // Lock Settings button during initial load so users can't navigate away
                    // before cards are built (causes broken UI state)
                    if (!silent) SettingsBtn.IsEnabled = !loading;
                    // Lock Back button during refresh from Settings page
                    SettingsBackBtn.IsEnabled = !loading;
                    RefreshStatusBar();
                    if (!silent) StatusDot.Fill = UIFactory.Brush(loading ? ResourceKeys.AccentAmberBrush : ResourceKeys.AccentGreenBrush);
                    if (!silent) ToolTipService.SetToolTip(StatusDot, loading
                        ? L("Scanning your game library…")
                        : L("Game library up to date."));
                    if (!loading)
                    {
                        if (!silent) ViewModel.MarkInitialized();
                        TryRestoreSelection();
                        RefreshFilterButtonStyles();
                        RebuildCustomFilterChips();

                        // Show one-line notice in status bar if this session was auto-restarted after a freeze
                        if (ViewModel.WasAutoRestarted)
                        {
                            ShowStatusBarMessage(L("⚠ RHI restarted after a UI freeze — check Settings → session log for details"),
                                TimeSpan.FromSeconds(12));
                        }

                        // Show one-line notice if the GitHub token was found to be expired/revoked at startup
                        if (App._gitHubTokenExpiredOnStartup)
                        {
                            ShowStatusBarMessage(L("⚠ GitHub sign-in expired — add a token in Settings → Accounts & Data to restore the download rate limit"),
                                TimeSpan.FromSeconds(15));
                        }
                        else if (RenoDXCommander.Services.GitHubTokenHandler.TokenRejected)
                        {
                            ShowStatusBarMessage(L("⚠ GitHub rejected your token (expired or revoked) — add a new one in Settings → Accounts & Data"),
                                TimeSpan.FromSeconds(15));
                        }
                        // On Refresh (silent=true), the ListView still has its old item selected
                        // so SelectionChanged never fires and PopulateDetailPanel never runs.
                        // Force a panel rebuild for the currently displayed card.
                        if (silent)
                        {
                            var selected = GameList.SelectedItem as GameCardViewModel
                                ?? ViewModel.SelectedGame;
                            if (selected != null)
                                DispatcherQueue.TryEnqueue(() =>
                                {
                                    // Re-find the card in the new list (same game, new object)
                                    var refreshed = ViewModel.DisplayedGames.FirstOrDefault(c =>
                                        c.GameName.Equals(selected.GameName, StringComparison.OrdinalIgnoreCase)
                                        && (string.IsNullOrEmpty(selected.Source) || c.Source == selected.Source));
                                    if (refreshed != null)
                                    {
                                        bool preserveShelf = _savedShelfOffset.HasValue;
                                        _suppressShelfScrollIntoView = preserveShelf;
                                        try { GameList.SelectedItem = refreshed; }
                                        finally { _suppressShelfScrollIntoView = false; }
                                        if (preserveShelf) RestoreSpotlightShelfScroll();
                                        ViewModel.SelectedGame = refreshed;
                                        if (!ReferenceEquals(refreshed, _lastBuiltCard))
                                        {
                                            _lastBuiltCard = refreshed;
                                            _lastSelectionBuildTick = Environment.TickCount64;
                                            PopulateDetailPanel(refreshed);
                                            DetailPanel.Visibility = Visibility.Visible;
                                            BuildOverridesPanel(refreshed);
                                            if (NeuralRenderingContainer.Visibility != Visibility.Visible)     NeuralRenderingContainer.Visibility = Visibility.Visible;
                                            if (NvidiaProfileDlssContainer.Visibility != Visibility.Visible)   NvidiaProfileDlssContainer.Visibility = Visibility.Visible;
                                            if (NvidiaProfileDriverContainer.Visibility != Visibility.Visible) NvidiaProfileDriverContainer.Visibility = Visibility.Visible;
                                            if (ManagementContainer.Visibility != Visibility.Visible)          ManagementContainer.Visibility = Visibility.Visible;
                                            _detailPanelBuilder?.ApplySectionOrder();
                                        }
                                    }
                                });
                        }
                    }
                    break;
                case nameof(ViewModel.StatusText):
                case nameof(ViewModel.SubStatusText):
                    LoadingTitle.Text    = ViewModel.StatusText;
                    LoadingSubtitle.Text = ViewModel.SubStatusText;
                    RefreshStatusBar();
                    break;
                case nameof(ViewModel.HasSettingsSaveError):
                case nameof(ViewModel.CurrentActivityText):
                    RefreshStatusBar();
                    break;
                case nameof(ViewModel.InstalledCount):
                    InstalledCountText.Text = L("{0} ReShade", ViewModel.InstalledCount);
                    break;
                case nameof(ViewModel.TotalGames):
                    GameCountText.Text = L("{0} shown", ViewModel.TotalGames);
                    break;
                case nameof(ViewModel.HiddenCount):
                    HiddenCountText.Text = ViewModel.HiddenCount > 0
                        ? L("· {0} hidden", ViewModel.HiddenCount) : "";
                    break;
                case nameof(ViewModel.FilterMode):
                    RefreshFilterButtonStyles();
                    break;
                case nameof(ViewModel.AnyUpdateAvailable):
                    UpdateBtn.Background  = UIFactory.GetBrush(ViewModel.UpdateAllBtnBackground);
                    UpdateBtn.Foreground  = UIFactory.GetBrush(ViewModel.UpdateAllBtnForeground);
                    UpdateBtn.BorderBrush = UIFactory.GetBrush(ViewModel.UpdateAllBtnBorder);
                    ToolTipService.SetToolTip(UpdateBtn, ViewModel.UpdateButtonTooltip);
                    // Force WinUI to re-evaluate the Normal visual state so it picks up
                    // the new brushes immediately instead of waiting for pointer interaction.
                    Microsoft.UI.Xaml.VisualStateManager.GoToState(UpdateBtn, "Normal", false);
                    break;
                case nameof(ViewModel.IsBackgroundScanning):
                    HdrModsListBtn.IsEnabled = !ViewModel.IsBackgroundScanning;
                    ToolTipService.SetToolTip(HdrModsListBtn, ViewModel.IsBackgroundScanning
                        ? L("Loading mod data, please wait...")
                        : L("Browse all games with available HDR mods"));
                    break;
                case nameof(ViewModel.CurrentPage):
                    UpdatePageVisibility();
                    break;
            }
        });
    }

    // ── Page visibility management ──────────────────────────────────────────────

    private bool _aboutCreditsBuilt;

    private void UpdatePageVisibility()
    {
        // Show the correct panel based on current page and loading state.
        // LoadingPanel stays Collapsed always — skeleton loading replaces it.
        GameViewPanel.Visibility = ViewModel.CurrentPage == AppPage.GameView ? Visibility.Visible : Visibility.Collapsed;
        SettingsPanel.Visibility = ViewModel.CurrentPage == AppPage.Settings ? Visibility.Visible : Visibility.Collapsed;
        AboutPanel.Visibility    = ViewModel.CurrentPage == AppPage.About    ? Visibility.Visible : Visibility.Collapsed;
        FaqPanel.Visibility      = ViewModel.CurrentPage == AppPage.Faq      ? Visibility.Visible : Visibility.Collapsed;
        ApplySpotlightBackdrop();
        if (!ViewModel.IsLoading && ViewModel.HasInitialized && ViewModel.CurrentPage == AppPage.GameView
            && (SkeletonDetailScrollViewer.Visibility == Visibility.Visible || SkeletonRowPanel.Visibility == Visibility.Visible))
        {
            RemoveSkeletons();
        }
        UpdateFooterWarning();

        // Defer translator credits card until the About page is actually opened (avoids startup language-file reads)
        if (ViewModel.CurrentPage == AppPage.About && !_aboutCreditsBuilt)
        {
            _aboutCreditsBuilt = true;
            LocalizationXaml.AddTranslatorCredits(AboutPanel);
        }

        // A layout change made on the Settings page rebuilds the game page now it's visible again
        if (_layoutRebuildPending && ViewModel.CurrentPage == AppPage.GameView)
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (_layoutRebuildPending && ViewModel.CurrentPage == AppPage.GameView) RebuildForLayout();
            });

        // Auto-select first game if nothing is selected
        if (GameList.SelectedItem == null && ViewModel.DisplayedGames.Count > 0)
        {
            GameList.SelectedItem = ViewModel.DisplayedGames[0];
        }
    }

    /// <summary>
    /// Syncs filter tab button styles to match the current ActiveFilters set.
    /// Called after SetFilter and also when FilterMode changes (e.g. on restore).
    /// </summary>
    private void RefreshFilterButtonStyles()
    {
        // Shared theme brushes (they follow the colour theme)
        var active     = UIFactory.Brush(ResourceKeys.ChipActiveBrush);
        var inactive   = UIFactory.Brush(ResourceKeys.ChipDefaultBrush);
        var activeFg   = UIFactory.Brush(ResourceKeys.TextPrimaryBrush);
        var inactiveFg = UIFactory.Brush(ResourceKeys.ChipTextBrush);

        foreach (var b in new[] { FilterFavourites, FilterInstalled, FilterDetected, FilterUnreal, FilterUnity, FilterOther, FilterRenoDX, FilterLuma, FilterHidden })
        {
            bool isActive = ViewModel.ActiveFilters.Contains(b.Tag as string ?? "");
            b.Background  = isActive ? active   : inactive;
            b.Foreground  = isActive ? activeFg : inactiveFg;
        }
        if (_tabsChromeBuilt) RefreshTabsChromeSoon(); // segmented filter + Filters count
    }

    private void TryRestoreSelection()
    {
        if (_pendingReselect != null)
        {
            var name = _pendingReselect;
            var card = _pendingReselectCard;
            var match = MainViewModel.FindReselect(ViewModel.DisplayedGames, name, card);
            if (match != null)
            {
                bool preserveShelf = _savedShelfOffset.HasValue;
                _suppressShelfScrollIntoView = preserveShelf;
                try { GameList.SelectedItem = match; }
                finally { _suppressShelfScrollIntoView = false; }
                if (preserveShelf) RestoreSpotlightShelfScroll();
                else GameList.ScrollIntoView(match);
                _pendingReselect = null;
                _pendingReselectCard = null;
                return;
            }
            // Pending game is no longer in DisplayedGames — clear stale panels if we deferred clearing
            _pendingReselect = null;
            _pendingReselectCard = null;
            if (GameList.SelectedItem == null && _lastBuiltCard != null)
                ClearDetailPanels();
        }

        // Restore last selected game from previous session (composite key format: "GameName|Store")
        if (GameList.SelectedItem == null && ViewModel.LastSelectedGameName != null)
        {
            var key = GameKey.Parse(ViewModel.LastSelectedGameName);
            _crashReporter.Log($"[UISync.SyncSelection] Restoring selection from LastSelectedGameName='{ViewModel.LastSelectedGameName}' → parsed key Name='{key.Name}', Store='{key.Store}'");
            
            // Prefer exact match (name + store), fallback to name-only match
            var exactMatch = ViewModel.DisplayedGames.FirstOrDefault(c => key.Matches(c.GameName, c.Source));
            var nameOnlyMatch = ViewModel.DisplayedGames.FirstOrDefault(c => key.MatchesName(c.GameName));
            
            _crashReporter.Log($"[UISync.SyncSelection] exactMatch={(exactMatch != null ? $"'{exactMatch.GameName}|{exactMatch.Source}'" : "null")}, nameOnlyMatch={(nameOnlyMatch != null ? $"'{nameOnlyMatch.GameName}|{nameOnlyMatch.Source}'" : "null")}");
            
            var lastMatch = exactMatch ?? nameOnlyMatch;
            if (lastMatch != null)
            {
                _crashReporter.Log($"[UISync.SyncSelection] Selected '{lastMatch.GameName}|{lastMatch.Source}'");
                GameList.SelectedItem = lastMatch;
                GameList.ScrollIntoView(lastMatch);
                return;
            }
        }

        // Auto-select first game if nothing is selected
        if (GameList.SelectedItem == null && ViewModel.DisplayedGames.Count > 0)
        {
            GameList.SelectedItem = ViewModel.DisplayedGames[0];
        }
    }

    // ── Card Grid removed — Detail and Compact views only ───────────────────────

    // ── Detail panel delegation ───────────────────────────────────────────────────

    internal void PopulateDetailPanel(GameCardViewModel card)
    {
        ViewModel.SetLastUiAction($"PopulateDetailPanel({card.GameName})");
        _detailPanelBuilder.PopulateDetailPanel(card);
        UpdateFooterWarning();
    }

    private void DetailCard_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => _detailPanelBuilder.DetailCard_PropertyChanged(sender, e);

    internal void BuildOverridesPanel(GameCardViewModel card)
    {
        ViewModel.SetLastUiAction($"BuildOverridesPanel({card.GameName})");
        _lastBuiltCard = card;
        _detailPanelBuilder.BuildOverridesPanel(card);
    }

    /// <summary>
    /// Re-lays out the game page after the layout changes (top bar switch). Rebuilds the shown
    /// game once, because sections are built expanded or collapsed for the layout they're in.
    /// </summary>
    internal void ApplyMainLayout()
    {
        CrashReporter.Log($"[MainWindow.ApplyMainLayout] Layout = {ViewModel.Settings.MainLayout}");
        UpdateDetailPanelWidth();
        ApplyTabsChrome();

        // The top bar switch can be used from Settings (or About / FAQ), where DLSS, Driver Settings and
        // Neural Rendering skip their background build (freeze guard). Rebuilding now would leave
        // them empty, so rebuild once the game page is showing again.
        if (ViewModel.CurrentPage != AppPage.GameView)
        {
            _layoutRebuildPending = true;
            return;
        }
        RebuildForLayout();
    }

    private bool _layoutRebuildPending;

    internal void MarkLayoutRebuildPending() => _layoutRebuildPending = true;

    private void RebuildForLayout()
    {
        _layoutRebuildPending = false;
        if (ViewModel.SelectedGame is { } card && DetailPanel.Visibility == Visibility.Visible)
        {
            PopulateDetailPanel(card);
            BuildOverridesPanel(card);

            // Classic's Extras rows size their columns from the container's width, which is still
            // the wide Tabs width at this point. Rebuild them once the narrower layout has happened.
            if (!_detailPanelBuilder.Layout.IsTabs)
            {
                void OnResized(object s, SizeChangedEventArgs e)
                {
                    ExtrasContainer.SizeChanged -= OnResized;
                    if (ReferenceEquals(ViewModel.SelectedGame, card))
                        _detailPanelBuilder.RequestExtrasRebuild(card);
                }
                ExtrasContainer.SizeChanged += OnResized;
                // Experimental's rows are the same shape
                void OnExperimentalResized(object s, SizeChangedEventArgs e)
                {
                    ExperimentalContainer.SizeChanged -= OnExperimentalResized;
                    if (ReferenceEquals(ViewModel.SelectedGame, card))
                        _detailPanelBuilder.RequestExperimentalRebuild(card);
                }
                ExperimentalContainer.SizeChanged += OnExperimentalResized;
            }
        }
        _detailPanelBuilder.ApplySectionOrder();
    }

    /// <summary>Allows DetailPanelBuilder to trigger a pending reselect after overrides save.</summary>
    /// <param name="card">The exact card, when another store's copy can have the same name.</param>
    internal void RequestReselect(string? name, GameCardViewModel? card = null)
    {
        _pendingReselect = name;
        _pendingReselectCard = card;
        DispatcherQueue.TryEnqueue(TryRestoreSelection);
    }

    // ── Dialog delegation ─────────────────────────────────────────────────────────

    private async Task CheckForAppUpdateAsync()
        => await _dialogService.CheckForAppUpdateAsync();

    /// <summary>Settings › Get beta updates turned on: look for an update (beta included) now.</summary>
    internal Task CheckForAppUpdateNowAsync() => _dialogService.CheckForAppUpdateAsync();

    /// <summary>Settings › Back to stable: fetch the latest release (beta excluded) and install it.</summary>
    internal Task BackToStableAsync() => _dialogService.BackToStableAsync();

    private async Task ShowPatchNotesDialogAsync()
        => await _dialogService.ShowPatchNotesDialogAsync();

    // ── Drag-and-drop delegation ────────────────────────────────────────────────

    private void Grid_DragOver(object sender, DragEventArgs e)
        => _dragDropHandler.Grid_DragOver(sender, e);

    private void Grid_Drop(object sender, DragEventArgs e)
        => _dragDropHandler.Grid_Drop(sender, e);

    // ── Helpers ───────────────────────────────────────────────────────────────────

    /// <summary>Looks up a SolidColorBrush from the merged theme resource dictionaries.</summary>
    private SolidColorBrush Brush(string key) =>
        (SolidColorBrush)Application.Current.Resources[key];

    /// <summary>
    /// Builds the effective screenshot save path for a game based on current settings.
    /// Returns null if no screenshot path is configured.
    /// </summary>
    internal string? BuildScreenshotSavePath(string? gameName)
    {
        var basePath = ViewModel.Settings.ScreenshotPath;
        if (string.IsNullOrEmpty(basePath)) return null;
        if (!ViewModel.Settings.PerGameScreenshotFolders || string.IsNullOrEmpty(gameName)) return basePath;
        var sanitized = AuxInstallService.SanitizeDirectoryName(gameName);
        if (string.IsNullOrEmpty(sanitized)) return basePath;
        return basePath + @"\" + sanitized;
    }

    private static GameCardViewModel? GetCardFromSender(object sender) => sender switch
    {
        Button btn          when btn.Tag  is GameCardViewModel c => c,
        MenuFlyoutItem item when item.Tag is GameCardViewModel c => c,
        _ => null
    };

    internal async Task<string?> PickFolderAsync(string? suggestedPath = null)
    {
        // WinUI 3 unpackaged FolderPicker ignores SuggestedStartLocation for arbitrary paths.
        // Use IFileOpenDialog via COM directly so we can call SetFolder() with the game directory.
        if (!string.IsNullOrEmpty(suggestedPath) && Directory.Exists(suggestedPath))
        {
            try
            {
                return await Task.Run(() =>
                {
                    var dialog = (NativeInterop.IFileOpenDialog)new NativeInterop.FileOpenDialogClass();
                    dialog.SetOptions(NativeInterop.FOS.FOS_PICKFOLDERS | NativeInterop.FOS.FOS_FORCEFILESYSTEM);

                    // Set the initial folder to the game directory
                    int hr = NativeInterop.SHCreateItemFromParsingName(suggestedPath, IntPtr.Zero,
                        ref NativeInterop.IID_IShellItem, out NativeInterop.IShellItem startFolder);
                    if (hr == 0 && startFolder != null)
                        dialog.SetFolder(startFolder);

                    var hwnd = WindowNative.GetWindowHandle(this);
                    hr = dialog.Show(hwnd);
                    if (hr != 0) return null; // user cancelled (HRESULT_FROM_WIN32(ERROR_CANCELLED))

                    dialog.GetResult(out NativeInterop.IShellItem result);
                    result.GetDisplayName(NativeInterop.SIGDN.SIGDN_FILESYSPATH, out string path);
                    return path;
                });
            }
            catch
            {
                // Fall through to standard picker on any COM failure
            }
        }

        // Standard picker for the no-suggested-path case (Add Game, etc.)
        try
        {
            var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.ComputerFolder };
            picker.FileTypeFilter.Add("*");
            var hwnd2 = WindowNative.GetWindowHandle(this);
            InitializeWithWindow.Initialize(picker, hwnd2);
            var folder = await picker.PickSingleFolderAsync();
            return folder?.Path;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.PickFolderAsync] Standard picker failed — {ex.Message}. Falling back to COM dialog.");
            // Fall back to COM dialog without a suggested path
            try
            {
                return await Task.Run(() =>
                {
                    var dialog = (NativeInterop.IFileOpenDialog)new NativeInterop.FileOpenDialogClass();
                    dialog.SetOptions(NativeInterop.FOS.FOS_PICKFOLDERS | NativeInterop.FOS.FOS_FORCEFILESYSTEM);
                    var hwnd = WindowNative.GetWindowHandle(this);
                    int hr = dialog.Show(hwnd);
                    if (hr != 0) return null;
                    dialog.GetResult(out NativeInterop.IShellItem result);
                    result.GetDisplayName(NativeInterop.SIGDN.SIGDN_FILESYSPATH, out string path);
                    return path;
                });
            }
            catch (Exception ex2)
            {
                CrashReporter.Log($"[MainWindow.PickFolderAsync] COM fallback also failed — {ex2.Message}");
                return null;
            }
        }
    }
}
