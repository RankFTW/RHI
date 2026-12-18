// MainWindow.Suspend.cs -- Same-session Suspend & Resume for single-player games.
// Freezes the game's process tree (NtSuspendProcess), flushes physical RAM to pagefile.sys
// (EmptyWorkingSet), hides its windows (ShowWindowAsync), and restores everything on Resume.
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    private IGameSuspendService? _gameSuspendService;
    private bool _suspendHooked;
    private bool _confirmingCloseWithSuspended;

    private IGameSuspendService GameSuspend =>
        _gameSuspendService ??= App.Services.GetRequiredService<IGameSuspendService>();

    private void InitGameSuspend()
    {
        if (_suspendHooked) return;
        _suspendHooked = true;

        var svc = GameSuspend;
        svc.SuspendedStateChanged += (key, suspended) =>
            DispatcherQueue?.TryEnqueue(() => ApplySuspendedStateToCards(key, suspended));

        // Re-apply suspended badges whenever the library finishes loading/refreshing
        ViewModel.LibraryScanned += () => DispatcherQueue?.TryEnqueue(SyncAllSuspendedCards);

        // Re-attach to any games still suspended from before RHI restarted (without thawing them)
        _ = Task.Run(() =>
        {
            int restored = svc.RestoreOnStartup();
            if (restored > 0)
                DispatcherQueue?.TryEnqueue(SyncAllSuspendedCards);
        });
    }

    private void SyncAllSuspendedCards()
    {
        var all = GameSuspend.GetAll();
        if (all.Count == 0) return;
        foreach (var entry in all)
            ApplySuspendedStateToCards(entry.GameKey, true);
    }

    private void ApplySuspendedStateToCards(string gameKey, bool suspended)
    {
        var entry = suspended ? GameSuspend.GetEntry(gameKey) : null;
        foreach (var card in ViewModel.AllCards)
        {
            if (GameKey.FromCard(card.GameName, card.Source).ToKey().Equals(gameKey, StringComparison.OrdinalIgnoreCase))
            {
                card.IsSuspended = suspended;
                if (suspended) card.IsRunning = true;
                card.SuspendedVramBytes = entry?.VramBytes ?? 0;
                if (ReferenceEquals(ViewModel.SelectedGame, card))
                    _detailPanelBuilder?.Layout.RefreshHeader();
            }
        }
    }

    /// <summary>"Suspend game" / "Resume game" item for the Launch dropdown and game right-click menu.</summary>
    internal MenuFlyoutItem BuildSuspendMenuItem(GameCardViewModel card)
    {
        if (card.IsSuspended)
        {
            var resumeItem = new MenuFlyoutItem { Text = L("Resume game") };
            ToolTipService.SetToolTip(resumeItem, L("Unfreezes the game and brings its window back."));
            resumeItem.Click += (_, _) => ResumeGameAsync(card).SafeFireAndForget("MainWindow.ResumeGame");
            return resumeItem;
        }

        var suspendItem = new MenuFlyoutItem { Text = L("Suspend game") };
        var key = GameKey.FromCard(card.GameName, card.Source).ToKey();
        var otherSuspended = GameSuspend.GetAll()
            .FirstOrDefault(e => !e.GameKey.Equals(key, StringComparison.OrdinalIgnoreCase));
        if (otherSuspended != null)
        {
            suspendItem.IsEnabled = false;
            ToolTipService.SetToolTip(suspendItem,
                L("{0} is already suspended. Only 1 game can be suspended at a time — resume or close it first.", otherSuspended.GameName));
        }
        else
        {
            ToolTipService.SetToolTip(suspendItem, L("Freezes the running game (0% CPU/GPU), flushes its RAM to your SSD pagefile and hides its window so you can play another game."));
            suspendItem.Click += (_, _) => SuspendGameAsync(card).SafeFireAndForget("MainWindow.SuspendGame");
        }
        return suspendItem;
    }

    internal async Task<SuspendOpResult> SuspendGameAsync(GameCardViewModel card, bool skipPrompt = false, int? knownPid = null)
    {
        var key = GameKey.FromCard(card.GameName, card.Source).ToKey();
        if (GameSuspend.IsSuspended(key))
            return new SuspendOpResult(true);

        var otherSuspended = GameSuspend.GetAll()
            .FirstOrDefault(e => !e.GameKey.Equals(key, StringComparison.OrdinalIgnoreCase));
        if (otherSuspended != null)
        {
            var limitMsg = L("{0} is already suspended. Only 1 game can be suspended at a time — resume or close it first.", otherSuspended.GameName);
            ShowStatusBarMessage(limitMsg, TimeSpan.FromSeconds(8));
            return new SuspendOpResult(false, limitMsg);
        }

        if (!skipPrompt && !ViewModel.Settings.SuspendWarningDismissed)
        {
            bool confirmed = await ShowSuspendNoticeAsync();
            if (!confirmed) return new SuspendOpResult(false, "Cancelled.");
        }

        var pids = await Task.Run(() => FindSuspendTargetPids(card.InstallPath, knownPid));
        if (pids.Count == 0)
        {
            var msg = L("{0} doesn't appear to be running.", card.GameName);
            if (!skipPrompt) ShowStatusBarMessage(msg, TimeSpan.FromSeconds(6));
            return new SuspendOpResult(false, msg);
        }

        var result = await Task.Run(() => GameSuspend.Suspend(key, card.GameName, card.Source ?? "", pids));
        if (result.Success)
        {
            card.IsSuspended = true;
            card.IsRunning = true;
            card.SuspendedVramBytes = result.VramAfterBytes;
            _detailPanelBuilder?.Layout.RefreshHeader();
            long freedMb = Math.Max(0, (result.RamBeforeBytes - result.RamAfterBytes) / (1024 * 1024));
            var vramNote = FormatVramBudgetSuffix();
            var statusMsg = freedMb >= 1024
                ? L("Suspended {0} ({1:0.0} GB RAM moved to pagefile)", card.GameName, freedMb / 1024.0) + vramNote
                : freedMb > 0
                    ? L("Suspended {0} ({1} MB RAM moved to pagefile)", card.GameName, freedMb) + vramNote
                    : L("Suspended {0}", card.GameName) + vramNote;
            ShowStatusBarMessage(statusMsg, TimeSpan.FromSeconds(8));
        }
        else if (!skipPrompt && !string.IsNullOrEmpty(result.Error))
        {
            ShowStatusBarMessage(L("Couldn't suspend {0}: {1}", card.GameName, result.Error), TimeSpan.FromSeconds(10));
        }

        return result;
    }

    internal async Task<SuspendOpResult> ResumeGameAsync(GameCardViewModel card)
    {
        // Re-apply this game's per-game HDR / resolution settings before bringing its window back
        await ApplyDisplaySettingsForResumeAsync(card);

        var key = GameKey.FromCard(card.GameName, card.Source).ToKey();
        var result = await Task.Run(() => GameSuspend.Resume(key));
        card.IsSuspended = false;
        card.SuspendedVramBytes = 0;
        _detailPanelBuilder?.Layout.RefreshHeader();

        if (result.Success)
            ShowStatusBarMessage(L("Resumed {0}", card.GameName), TimeSpan.FromSeconds(5));
        else if (!string.IsNullOrEmpty(result.Error))
            ShowStatusBarMessage(L("Couldn't resume {0}: {1}", card.GameName, result.Error), TimeSpan.FromSeconds(8));

        return result;
    }

    /// <summary>
    /// One-click switch from the RHI Overlay: suspends the current game and immediately resumes the target parked game.
    /// </summary>
    internal void SwitchToSuspendedGameFromOverlay(GameCardViewModel currentCard, int currentPid, string targetGameKey)
    {
        DispatcherQueue?.TryEnqueue(() => SwitchToSuspendedGameCoreAsync(currentCard, currentPid, targetGameKey)
            .SafeFireAndForget("MainWindow.SwitchFromOverlay"));
    }

    private async Task SwitchToSuspendedGameCoreAsync(GameCardViewModel currentCard, int currentPid, string targetGameKey)
    {
        // Resume the target game FIRST so its window appears straight over the current game
        // (instant game → game with no desktop flash), then suspend & hide the outgoing game behind it.
        var targetCard = ViewModel.AllCards.FirstOrDefault(c =>
            GameKey.FromCard(c.GameName, c.Source).ToKey().Equals(targetGameKey, StringComparison.OrdinalIgnoreCase));
        if (targetCard != null)
            await ResumeGameAsync(targetCard);
        else
            await Task.Run(() => GameSuspend.Resume(targetGameKey));

        var suspendRes = await SuspendGameAsync(currentCard, skipPrompt: true, knownPid: currentPid);
        if (!suspendRes.Success)
            BringToFront();
    }

    /// <summary>
    /// Before launching a second game while another game is actively running (not suspended),
    /// asks whether to suspend the running game first, run both, or cancel.
    /// Respects the 1-suspended-game limit (2 games total: 1 running, 1 suspended).
    /// Returns false only if the user cancelled.
    /// </summary>
    internal async Task<bool> ConfirmSwitchRunningGameBeforeLaunchAsync(GameCardViewModel launchingCard)
    {
        var activeGames = ViewModel.AllCards
            .Where(c => c.IsRunning && !c.IsSuspended && !ReferenceEquals(c, launchingCard))
            .ToList();
        if (activeGames.Count == 0) return true;

        var pref = ViewModel.Settings.SwitchRunningGameAction;
        if (string.Equals(pref, "RunBoth", StringComparison.OrdinalIgnoreCase))
            return true;

        var launchingKey = GameKey.FromCard(launchingCard.GameName, launchingCard.Source).ToKey();
        var alreadySuspended = GameSuspend.GetAll()
            .FirstOrDefault(e => !e.GameKey.Equals(launchingKey, StringComparison.OrdinalIgnoreCase));

        if (alreadySuspended != null)
        {
            var xamlRootLimit = Content?.XamlRoot;
            if (xamlRootLimit == null) return true;

            var runningNames = string.Join(", ", activeGames.Select(g => g.GameName));
            var limitBody = new StackPanel { Spacing = 8, MaxWidth = 440 };
            limitBody.Children.Add(new TextBlock
            {
                Text = L("{0} is already suspended (only 1 game can be suspended at a time), and {1} is currently running.", alreadySuspended.GameName, runningNames),
                TextWrapping = TextWrapping.Wrap,
                FontSize = 13,
            });
            limitBody.Children.Add(new TextBlock
            {
                Text = L("Resume or close {0} first to switch cleanly, or launch {1} alongside {2}.", alreadySuspended.GameName, launchingCard.GameName, runningNames),
                TextWrapping = TextWrapping.Wrap,
                FontSize = 12.5,
                Opacity = 0.85,
            });

            var limitDlg = new ContentDialog
            {
                Title = L("Another game is already suspended"),
                Content = limitBody,
                PrimaryButtonText = L("Launch anyway"),
                CloseButtonText = L("Cancel"),
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = xamlRootLimit,
                RequestedTheme = ElementTheme.Dark,
            };
            var limitRes = await DialogService.ShowSafeAsync(limitDlg);
            return limitRes == ContentDialogResult.Primary;
        }

        if (string.Equals(pref, "Suspend", StringComparison.OrdinalIgnoreCase))
        {
            await SuspendGameAsync(activeGames[0], skipPrompt: true);
            return true;
        }

        var xamlRoot = Content?.XamlRoot;
        if (xamlRoot == null) return true;

        var activeNames = string.Join(", ", activeGames.Select(g => g.GameName));
        var rememberBox = new CheckBox
        {
            Content = L("Remember my choice"),
            FontSize = 12,
            Margin = new Thickness(0, 10, 0, 0),
        };
        var body = new StackPanel { Spacing = 8, MaxWidth = 440 };
        body.Children.Add(new TextBlock
        {
            Text = L("{0} is currently running. Do you want to suspend it before launching {1}?", activeNames, launchingCard.GameName),
            TextWrapping = TextWrapping.Wrap,
            FontSize = 13,
        });
        body.Children.Add(new TextBlock
        {
            Text = L("Suspending frees its CPU, GPU and physical RAM so {0} runs with full resources. You can resume {1} anytime from RHI.", launchingCard.GameName, activeNames),
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12.5,
            Opacity = 0.85,
        });
        body.Children.Add(rememberBox);

        var dlg = new ContentDialog
        {
            Title = L("Another game is running"),
            Content = body,
            PrimaryButtonText = L("Suspend & launch"),
            SecondaryButtonText = L("Run both"),
            CloseButtonText = L("Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = xamlRoot,
            RequestedTheme = ElementTheme.Dark,
        };

        var res = await DialogService.ShowSafeAsync(dlg);
        if (res == ContentDialogResult.None) return false;

        if (res == ContentDialogResult.Primary)
        {
            if (rememberBox.IsChecked == true)
            {
                ViewModel.Settings.SwitchRunningGameAction = "Suspend";
                ViewModel.SaveSettingsPublic();
            }
            await SuspendGameAsync(activeGames[0], skipPrompt: true);
            return true;
        }

        if (rememberBox.IsChecked == true)
        {
            ViewModel.Settings.SwitchRunningGameAction = "RunBoth";
            ViewModel.SaveSettingsPublic();
        }
        return true;
    }

    /// <summary>Re-applies a game's HDR and resolution settings when resuming it from suspended state.</summary>
    private async Task ApplyDisplaySettingsForResumeAsync(GameCardViewModel card)
    {
        try
        {
            var gameName = card.GameName;
            var hdrOverride = _gameNameService.HdrToggleOverrides.TryGetValue(gameName, out var hov) ? hov : null;
            bool shouldToggleHdr = hdrOverride != null
                ? string.Equals(hdrOverride, "On", StringComparison.OrdinalIgnoreCase)
                : ViewModel.Settings.HdrAutoToggle;
            if (ViewModel.DisplayModeHdrOn(card) is bool modeHdr)
                shouldToggleHdr = modeHdr;

            if (shouldToggleHdr)
            {
                var hdrTargets = ViewModel.DisplayModeHdrTargets(card) ?? ViewModel.Settings.HdrTargetDisplays;
                await Task.Run(() => HdrToggleService.EnableHdr(hdrTargets.Count > 0 ? hdrTargets : null));
            }

            if (FeatureFlags.ResolutionControl)
            {
                var resOverride = _gameNameService.ResToggleOverrides.TryGetValue(gameName, out var rov) ? rov : null;
                bool shouldToggleRes = resOverride != null
                    ? string.Equals(resOverride, "On", StringComparison.OrdinalIgnoreCase)
                    : ViewModel.Settings.ResolutionAutoToggle;
                var resolutionTargetKey = ViewModel.Settings.ResolutionTarget;
                if (ViewModel.DisplayModeResolution(card) is { } modeRes)
                {
                    shouldToggleRes = !modeRes.Equals("Off", StringComparison.OrdinalIgnoreCase);
                    if (shouldToggleRes && !modeRes.Equals("On", StringComparison.OrdinalIgnoreCase))
                        resolutionTargetKey = modeRes;
                }
                if (shouldToggleRes && !string.IsNullOrEmpty(resolutionTargetKey))
                {
                    var targetRes = ResolutionToggleService.DisplayResolution.Parse(resolutionTargetKey);
                    if (targetRes != null)
                    {
                        var cur = ResolutionToggleService.GetCurrentResolution();
                        if (cur == null || cur.Width != targetRes.Width || cur.Height != targetRes.Height || cur.RefreshRate != targetRes.RefreshRate)
                        {
                            _crashReporter.Log($"[MainWindow.ResumeGameAsync] Re-applying resolution {targetRes.Label} for '{gameName}'");
                            await Task.Run(() => ResolutionToggleService.SetResolution(targetRes));
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[MainWindow.ResumeGameAsync] Display settings re-apply failed for '{card.GameName}' — {ex.Message}");
        }
    }

    private string FormatVramBudgetSuffix()
    {
        long parked = GameSuspend.GetTotalParkedVramBytes();
        long total = GameSuspend.GetGpuTotalVramBytes();
        if (parked <= 0) return "";
        double parkedGb = parked / (1024.0 * 1024.0 * 1024.0);
        if (total > 0)
        {
            double totalGb = total / (1024.0 * 1024.0 * 1024.0);
            if (parked > (long)(total * 0.8))
                return " · " + L("Parked VRAM: {0:0.0} / {1:0.0} GB (high)", parkedGb, totalGb);
            return " · " + L("Parked VRAM: {0:0.0} / {1:0.0} GB", parkedGb, totalGb);
        }
        return " · " + L("Parked VRAM: {0:0.0} GB", parkedGb);
    }

    /// <summary>Asks what to do with suspended games before closing RHI (keeping them suspended is the safe default).</summary>
    internal async Task ConfirmCloseWithSuspendedGamesAsync()
    {
        if (_confirmingCloseWithSuspended) return;
        _confirmingCloseWithSuspended = true;
        try
        {
            var suspended = GameSuspend.GetAll();
            if (suspended.Count == 0)
            {
                _forceClose = true;
                Close();
                return;
            }
            var xamlRoot = Content?.XamlRoot;
            if (xamlRoot == null)
            {
                _forceClose = true;
                Close();
                return;
            }
            var names = string.Join(", ", suspended.Select(s => s.GameName));
            var dlg = new ContentDialog
            {
                Title = L("Suspended games"),
                Content = new TextBlock
                {
                    Text = suspended.Count == 1
                        ? L("1 game is currently suspended ({0}). You can keep it suspended so RHI remembers it next time you open RHI, or resume it before closing.", names)
                        : L("{0} games are currently suspended ({1}). You can keep them suspended so RHI remembers them next time you open RHI, or resume them before closing.", suspended.Count, names),
                    TextWrapping = TextWrapping.Wrap,
                    MaxWidth = 440,
                    FontSize = 13,
                },
                PrimaryButtonText = L("Keep suspended & close"),
                SecondaryButtonText = L("Resume & close"),
                CloseButtonText = L("Cancel"),
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = xamlRoot,
                RequestedTheme = ElementTheme.Dark,
            };
            var res = await DialogService.ShowSafeAsync(dlg);
            if (res == ContentDialogResult.Primary)
            {
                // Keep suspended_games.json intact so next RHI launch re-attaches seamlessly
                _forceClose = true;
                Close();
            }
            else if (res == ContentDialogResult.Secondary)
            {
                await Task.Run(() => GameSuspend.ResumeAllOnExit());
                _forceClose = true;
                Close();
            }
        }
        finally
        {
            _confirmingCloseWithSuspended = false;
        }
    }

    /// <summary>Brings an already-running game's window to the front. Returns false if the process is no longer alive.</summary>
    internal async Task<bool> FocusRunningGameAsync(GameCardViewModel card)
    {
        var pids = await Task.Run(() => FindSuspendTargetPids(card.InstallPath, null));
        if (pids.Count == 0)
        {
            card.IsRunning = false;
            _detailPanelBuilder?.Layout.RefreshHeader();
            return false;
        }
        await Task.Run(() => GameSuspendService.FocusProcessWindow(pids));
        return true;
    }

    /// <summary>Called when the user clicks "Suspend game" inside the RHI overlay.</summary>
    internal void SuspendGameFromOverlay(GameCardViewModel card, int pid)
    {
        DispatcherQueue?.TryEnqueue(() =>
        {
            // Bring RHI forward so the user can pick another game (or see the one-time notice)
            BringToFront();
            SuspendGameAsync(card, skipPrompt: false, knownPid: pid).SafeFireAndForget("MainWindow.SuspendFromOverlay");
        });
    }

    private List<int> FindSuspendTargetPids(string? installPath, int? knownPid)
    {
        var pids = new HashSet<int>();
        if (knownPid is > 0) pids.Add(knownPid.Value);
        if (!string.IsNullOrEmpty(installPath))
        {
            var roots = GameProcessSearchRoots(installPath);
            if (roots.Count > 0)
            {
                var procs = FindGameProcesses(roots);
                foreach (var p in procs)
                {
                    pids.Add(p.Id);
                    p.Dispose();
                }
            }
        }
        return pids.ToList();
    }

    private async Task<bool> ShowSuspendNoticeAsync()
    {
        var xamlRoot = Content?.XamlRoot;
        if (xamlRoot == null) return true;

        var dontShow = new CheckBox
        {
            Content = L("Don't show this again"),
            FontSize = 12,
            Margin = new Thickness(0, 12, 0, 0),
        };
        var body = new StackPanel { Spacing = 8, MaxWidth = 440 };
        body.Children.Add(new TextBlock
        {
            Text = L("Single-player games only. Suspending an online or anti-cheat game can disconnect you or trigger anti-cheat."),
            TextWrapping = TextWrapping.Wrap,
            FontSize = 13,
        });
        body.Children.Add(new TextBlock
        {
            Text = L("RHI freezes the game (0% CPU and GPU), flushes its RAM to your SSD pagefile and hides its window so you can switch to another game. Click Resume in RHI to jump back in. Suspended games don't survive a PC restart, and some engines may not resume cleanly."),
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12.5,
            Opacity = 0.85,
        });
        body.Children.Add(dontShow);

        var dlg = new ContentDialog
        {
            Title = L("Suspend game"),
            Content = body,
            PrimaryButtonText = L("Suspend"),
            CloseButtonText = L("Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = xamlRoot,
            RequestedTheme = ElementTheme.Dark,
        };

        var res = await DialogService.ShowSafeAsync(dlg);
        if (res != ContentDialogResult.Primary) return false;

        if (dontShow.IsChecked == true)
        {
            ViewModel.Settings.SuspendWarningDismissed = true;
            ViewModel.SaveSettingsPublic();
        }
        return true;
    }
}
