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
        svc.MaxSuspendedGames = 2; // Hard cap: 2 suspended + 1 active = 3 games total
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
                if (entry != null) WatchSuspendedGameWithoutLaunch(card);
                card.SuspendedVramBytes = entry?.VramBytes ?? 0;
                if (ReferenceEquals(ViewModel.SelectedGame, card))
                    _detailPanelBuilder?.Layout.RefreshHeader();
            }
        }
    }

    private static bool CanSuspendCard(GameCardViewModel card)
        => !card.UseNormalReShade && VramEvictClient.IsAddonInstalled(card.InstallPath, card.Is32Bit, card.RequiresVulkanInstall);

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
        var othersSuspended = GameSuspend.GetAll()
            .Where(e => !e.GameKey.Equals(key, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (!CanSuspendCard(card))
        {
            suspendItem.IsEnabled = false;
            ToolTipService.SetToolTip(suspendItem,
                L("Requires ReShade (with add-ons) and Quick Switch enabled in Settings → Overlay, Quick Switch & Achievements or this game's ReShade ⚙."));
        }
        else if (othersSuspended.Count >= GameSuspend.MaxSuspendedGames)
        {
            suspendItem.IsEnabled = false;
            ToolTipService.SetToolTip(suspendItem,
                L("Up to {0} games can be suspended at a time. Resume or close one first.", GameSuspend.MaxSuspendedGames));
        }
        else
        {
            ToolTipService.SetToolTip(suspendItem, L("Freezes the running game (0% CPU/GPU), flushes its RAM to your SSD pagefile and hides its window so you can play another game."));
            suspendItem.Click += (_, _) => SuspendGameAsync(card).SafeFireAndForget("MainWindow.SuspendGame");
        }
        return suspendItem;
    }

    /// <param name="next">The game that comes to the front instead: resumed, or launched when <paramref name="nextIsLaunched"/>.</param>
    internal async Task<SuspendOpResult> SuspendGameAsync(GameCardViewModel card, bool skipPrompt = false, int? knownPid = null,
        GameCardViewModel? next = null, bool nextIsLaunched = false)
    {
        var key = GameKey.FromCard(card.GameName, card.Source).ToKey();
        if (GameSuspend.IsSuspended(key))
            return new SuspendOpResult(true);

        if (!CanSuspendCard(card))
        {
            var addonMsg = L("Requires ReShade (with add-ons) and Quick Switch enabled in Settings → Overlay, Quick Switch & Achievements or this game's ReShade ⚙.");
            ShowStatusBarMessage(addonMsg, TimeSpan.FromSeconds(8));
            return new SuspendOpResult(false, addonMsg);
        }

        var othersSuspended = GameSuspend.GetAll()
            .Where(e => !e.GameKey.Equals(key, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (othersSuspended.Count >= GameSuspend.MaxSuspendedGames)
        {
            var limitMsg = L("Up to {0} games can be suspended at a time. Resume or close one first.", GameSuspend.MaxSuspendedGames);
            ShowStatusBarMessage(limitMsg, TimeSpan.FromSeconds(8));
            return new SuspendOpResult(false, limitMsg);
        }

        // The whole game's folder, not just the exe's: anti-cheat is usually further up (<game>\EasyAntiCheat)
        var storeFolder = ViewModel.StoreFolderOf(card);
        string? detectedAntiCheat = card.IsVacProtected
            ? "Valve Anti-Cheat (VAC)"
            : await Task.Run(() => GameSuspendService.DetectAntiCheatForDirectory(card.InstallPath, storeFolder));
        if (detectedAntiCheat != null || card.IsDxvkBlacklisted)
        {
            var acMsg = GameSuspendService.AntiCheatRefusal(card.GameName, detectedAntiCheat);
            CrashReporter.Log($"[MainWindow.SuspendGameAsync] Refused '{card.GameName}' — {detectedAntiCheat ?? "anti-cheat list"}");
            if (!skipPrompt) ShowStatusBarMessage(acMsg, TimeSpan.FromSeconds(10));
            return new SuspendOpResult(false, acMsg);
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

        var result = await Task.Run(() => GameSuspend.Suspend(key, card.GameName, card.Source ?? "", pids, storeFolder));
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

            // Put Display layout / resolution / HDR back when no other game is active: for the desktop, or so the next
            // game doesn't run with this game's settings
            if (!OtherGameActive(card))
                await RestoreDesktopDisplayForSuspendAsync(card, next, nextIsLaunched);
        }
        else if (!skipPrompt && !string.IsNullOrEmpty(result.Error))
        {
            ShowStatusBarMessage(L("Couldn't suspend {0}: {1}", card.GameName, result.Error), TimeSpan.FromSeconds(10));
        }

        return result;
    }

    /// <summary>True while a game other than <paramref name="card"/> is running and not suspended.</summary>
    private bool OtherGameActive(GameCardViewModel? card) => ViewModel.AllCards.Any(c =>
        c.IsRunning && !ReferenceEquals(c, card) && !c.IsSuspended
        && !GameSuspend.IsSuspended(GameKey.FromCard(c.GameName, c.Source).ToKey()));

    private Overlay.SwitchTransitionWindow? _switchTransition;

    private Overlay.SwitchTransitionWindow GetOrCreateSwitchTransition()
    {
        return _switchTransition ??= new Overlay.SwitchTransitionWindow();
    }

    private void DestroySwitchTransition()
    {
        try
        {
            _switchTransition?.Destroy();
            _switchTransition = null;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.DestroySwitchTransition] {ex.Message}");
        }
    }

    private string? ResolveHeroArtForTransition(GameCardViewModel? card)
    {
        if (card == null) return null;
        try
        {
            var key = GameKey.FromCard(card.GameName, card.Source).ToKey();
            int? appId = DetailPanelBuilder.ResolveCommunityAppId(card, ViewModel.Manifest);
            var source = new SteamArtworkService.ArtSource(
                key, appId, card.GameName, card.InstallPath,
                UseLibrary: ViewModel.Settings.UseSteamLibraryArt,
                AutoSteamGridDb: SteamGridDbService.HasKey);
            return SteamArtworkService.TryResolveNow(source, SteamArtworkService.Kind.Hero)
                ?? SteamArtworkService.TryResolveNow(source, SteamArtworkService.Kind.Cover);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.ResolveHeroArtForTransition] {ex.Message}");
            return null;
        }
    }

    internal async Task<SuspendOpResult> ResumeGameAsync(GameCardViewModel card, bool showTransition = true, bool skipActiveCheck = false)
    {
        // If another game is actively running (not suspended), suspend/prompt for it first so we never
        // resume a second game on top of an active one.
        if (!skipActiveCheck && !await ConfirmSwitchRunningGameBeforeLaunchAsync(card, isResuming: true))
            return new SuspendOpResult(false, L("Cancelled."));

        var key = GameKey.FromCard(card.GameName, card.Source).ToKey();
        Overlay.SwitchTransitionWindow? curtain = null;
        if (showTransition)
        {
            curtain = GetOrCreateSwitchTransition();
            var entry = GameSuspend.GetEntry(key);
            var refHwnd = entry?.HiddenHwnds.FirstOrDefault() is long h && h != 0
                ? new IntPtr(h)
                : _windowStateManager.Hwnd;
            await curtain.FadeInAsync(refHwnd, card.GameName, L("Resuming game"), ResolveHeroArtForTransition(card));
        }

        bool resumedOk = false;
        try
        {
            // Re-apply this game's per-game HDR / resolution settings before bringing its window back
            bool displayApplied = await ApplyDisplaySettingsForResumeAsync(card);

            var result = await Task.Run(() => GameSuspend.Resume(key));
            resumedOk = result.Success;
            card.IsSuspended = GameSuspend.IsSuspended(key); // still suspended when RHI wasn't allowed to resume it
            if (!card.IsSuspended) card.SuspendedVramBytes = 0;
            _detailPanelBuilder?.Layout.RefreshHeader();
            // Closed meanwhile, or RHI wasn't allowed to resume it
            if (!result.Success && displayApplied && !OtherGameActive(card))
                await RestoreDesktopDisplayForSuspendAsync(card);

            if (result.Success)
            {
                ShowStatusBarMessage(L("Resumed {0}", card.GameName), TimeSpan.FromSeconds(5));
                if (curtain != null) await Task.Delay(130);
            }
            else if (!string.IsNullOrEmpty(result.Error))
            {
                ShowStatusBarMessage(L("Couldn't resume {0}: {1}", card.GameName, result.Error), TimeSpan.FromSeconds(8));
            }

            return result;
        }
        finally
        {
            if (curtain != null)
            {
                await curtain.FadeOutAsync();
                if (resumedOk) await FocusRunningGameAsync(card);
            }
        }
    }

    /// <summary>
    /// Returns the 5 most recently played library games for the Overlay's "Recently played" card,
    /// excluding the currently running game and any currently suspended game (shown in Quick switch).
    /// </summary>
    internal IReadOnlyList<GameCardViewModel> GetRecentlyPlayedGamesForOverlay(GameCardViewModel? currentCard)
    {
        var currentKey = currentCard != null ? GameKey.FromCard(currentCard.GameName, currentCard.Source).ToKey() : "";
        var suspendedKeys = GameSuspend.GetAll()
            .Select(e => e.GameKey)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        return ViewModel.AllCards
            .Where(c => !c.IsHidden && !string.IsNullOrEmpty(c.InstallPath))
            .Where(c =>
            {
                var k = GameKey.FromCard(c.GameName, c.Source).ToKey();
                return !k.Equals(currentKey, StringComparison.OrdinalIgnoreCase) && !suspendedKeys.Contains(k);
            })
            .Select(c => (Card: c, LastPlayed: GameLastPlayed.Get(c)))
            .Where(x => x.LastPlayed.HasValue)
            .OrderByDescending(x => x.LastPlayed!.Value)
            .Take(5)
            .Select(x => x.Card)
            .ToList();
    }

    /// <summary>
    /// Launches a recently played game picked from the RHI Overlay. If no other game is suspended,
    /// suspends the current game first so you can quick-switch back to it later.
    /// </summary>
    internal void LaunchRecentGameFromOverlay(GameCardViewModel currentCard, int currentPid, GameCardViewModel targetCard)
    {
        DispatcherQueue?.TryEnqueue(() => LaunchRecentGameFromOverlayCoreAsync(currentCard, currentPid, targetCard)
            .SafeFireAndForget("MainWindow.LaunchRecentFromOverlay"));
    }

    private async Task LaunchRecentGameFromOverlayCoreAsync(GameCardViewModel currentCard, int currentPid, GameCardViewModel targetCard)
    {
        var currentKey = GameKey.FromCard(currentCard.GameName, currentCard.Source).ToKey();
        var othersSuspended = GameSuspend.GetAll()
            .Where(e => !e.GameKey.Equals(currentKey, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (!CanSuspendCard(currentCard) || othersSuspended.Count >= GameSuspend.MaxSuspendedGames)
        {
            // Can't suspend the current game (missing add-on or at the 2-suspended cap): show RHI cleanly
            BringToFront();
            await LaunchGameAsync(targetCard);
            return;
        }

        // Mask the desktop with the full-screen console-style splash while suspending the current game
        // and waiting for the newly launched game's window to appear (up to 25 s, or Esc to dismiss early).
        var curtain = GetOrCreateSwitchTransition();
        var refHwnd = NativeInterop.GetForegroundWindow();
        if (refHwnd == IntPtr.Zero) refHwnd = _windowStateManager.Hwnd;
        await curtain.FadeInAsync(refHwnd, targetCard.GameName, L("Launching game"), ResolveHeroArtForTransition(targetCard));

        try
        {
            await SuspendGameAsync(currentCard, skipPrompt: true, knownPid: currentPid, next: targetCard, nextIsLaunched: true);
            await LaunchGameAsync(targetCard);

            // Wait for the launched game's visible window to appear behind the splash
            var installPath = targetCard.InstallPath;
            bool windowAppeared = await Task.Run(async () =>
            {
                var deadline = Environment.TickCount64 + 25_000;
                while (!IsShuttingDown && Environment.TickCount64 < deadline)
                {
                    await Task.Delay(200);
                    if ((GetAsyncKeyState(0x1B) & 0x8000) != 0) // VK_ESCAPE dismisses splash early
                        return false;
                    var pids = FindSuspendTargetPids(installPath, knownPid: null);
                    if (pids.Count > 0 && GameSuspendService.HasVisibleWindow(pids))
                        return true;
                }
                return false;
            });

            if (windowAppeared)
                await Task.Delay(300); // let the first frame render cleanly behind the splash
        }
        finally
        {
            await curtain.FadeOutAsync();
        }
    }

    /// <summary>
    /// Called when a running game exits while another game is suspended: automatically resumes the
    /// suspended game with the full-screen fade transition instead of dropping back to the desktop.
    /// </summary>
    internal async Task AutoResumeSuspendedAfterExitAsync(string targetGameKey, string closedGameName)
    {
        try
        {
            if (IsShuttingDown) return;
            if (!GameSuspend.IsSuspended(targetGameKey)) return;

            // Brief pause so the closed game finishes tearing down its window / swapchain
            await Task.Delay(350, LifetimeToken);
            if (IsShuttingDown || !GameSuspend.IsSuspended(targetGameKey)) return;
            // Never on top of a game that is still being played ("Run both", or a suspended game ended by hand)
            if (_quickSwitchInProgress || OtherGameActive(null))
            {
                _crashReporter.Log($"[MainWindow.AutoResumeAfterExit] '{closedGameName}' closed — '{targetGameKey}' stays suspended (another game is running)");
                return;
            }

            var targetCard = ViewModel.AllCards.FirstOrDefault(c =>
                GameKey.FromCard(c.GameName, c.Source).ToKey().Equals(targetGameKey, StringComparison.OrdinalIgnoreCase));
            var targetName = targetCard?.GameName ?? GameSuspend.GetEntry(targetGameKey)?.GameName ?? targetGameKey;
            _crashReporter.Log($"[MainWindow.AutoResumeAfterExit] '{closedGameName}' closed — automatically resuming suspended '{targetName}'");

            if (targetCard != null)
                await ResumeGameAsync(targetCard);
            else
                await Task.Run(() => GameSuspend.Resume(targetGameKey));
        }
        catch (OperationCanceledException) when (IsShuttingDown) { /* Expected */ }
        catch (Exception ex)
        {
            _crashReporter.Log($"[MainWindow.AutoResumeAfterExit] Failed — {ex.Message}");
        }
    }

    /// <summary>
    /// One-click switch from the RHI Overlay: suspends the current game and immediately resumes the target parked game.
    /// </summary>
    internal void SwitchToSuspendedGameFromOverlay(GameCardViewModel currentCard, int currentPid, string targetGameKey)
    {
        DispatcherQueue?.TryEnqueue(() => SwitchToSuspendedGameCoreAsync(currentCard, currentPid, targetGameKey)
            .SafeFireAndForget("MainWindow.SwitchFromOverlay"));
    }

    /// <summary>
    /// Syncs RHI.VramEvict.addon64 across all ReShade games (with add-ons enabled), respecting
    /// each game's per-game override (On / Off / Global).
    /// </summary>
    internal void ApplyQuickSwitchVramAddonSetting(bool syncFiles = true)
    {
        GameSuspend.MaxSuspendedGames = 2;
        if (!syncFiles) return;

        bool globalOn = ViewModel.Settings.QuickSwitchVramAddon;
        var rsCards = ViewModel.AllCards
            .Where(c => !c.IsHidden && !string.IsNullOrWhiteSpace(c.InstallPath)
                        && !c.UseNormalReShade
                        && c.RsStatus is GameStatus.Installed or GameStatus.UpdateAvailable)
            .ToList();

        var toEnable = rsCards
            .Where(c => ViewModel.ResolveVramEvictAddon(c.GameName, c.Source ?? ""))
            .Select(c => (c.InstallPath, c.Is32Bit, c.RequiresVulkanInstall))
            .ToList();
        var toDisable = rsCards
            .Where(c => !ViewModel.ResolveVramEvictAddon(c.GameName, c.Source ?? ""))
            .Select(c => (c.InstallPath, c.Is32Bit, c.RequiresVulkanInstall))
            .ToList();

        _ = Task.Run(() =>
        {
            var (installed, failOn) = VramEvictClient.SyncAddonToTargets(toEnable, enable: true);
            var (removed, failOff) = VramEvictClient.SyncAddonToTargets(toDisable, enable: false);
            DispatcherQueue?.TryEnqueue(() =>
            {
                if (globalOn)
                {
                    var msg = failOn > 0
                        ? L("Quick Switch add-on installed in {0} game(s) ({1} skipped — close running games to update).", installed, failOn)
                        : L("Quick Switch enabled for {0} game(s). Up to 2 games can be suspended (3 total).", installed);
                    ShowStatusBarMessage(msg, TimeSpan.FromSeconds(8));
                }
                else if (removed > 0)
                {
                    ShowStatusBarMessage(L("Quick Switch disabled for {0} game(s). Games opted in per-game keep it.", removed), TimeSpan.FromSeconds(8));
                }
            });
        });
    }

    private async Task SwitchToSuspendedGameCoreAsync(GameCardViewModel currentCard, int currentPid, string targetGameKey)
    {
        var targetCard = ViewModel.AllCards.FirstOrDefault(c =>
            GameKey.FromCard(c.GameName, c.Source).ToKey().Equals(targetGameKey, StringComparison.OrdinalIgnoreCase));
        var targetEntry = GameSuspend.GetEntry(targetGameKey);
        var targetName = targetCard?.GameName ?? targetEntry?.GameName ?? targetGameKey;

        // Phase in the full-screen console-style transition curtain over the game's monitor,
        // EVICT & SUSPEND the outgoing game FIRST (freeing its VRAM before the incoming game calls
        // MakeResident, preventing VRAM spikes/lockups while the curtain hides any desktop flash),
        // then resume the incoming game and phase out into it.
        var curtain = GetOrCreateSwitchTransition();
        var refHwnd = NativeInterop.GetForegroundWindow();
        if (refHwnd == IntPtr.Zero) refHwnd = _windowStateManager.Hwnd;
        await curtain.FadeInAsync(refHwnd, targetName, L("Quick switch"), ResolveHeroArtForTransition(targetCard));

        try
        {
            // Temporarily allow +1 slot during swap so we can suspend outgoing before resuming incoming
            // even when already at MaxSuspendedGames.
            int prevMax = GameSuspend.MaxSuspendedGames;
            GameSuspend.MaxSuspendedGames = prevMax + 1;
            SuspendOpResult suspendRes;
            try
            {
                suspendRes = await SuspendGameAsync(currentCard, skipPrompt: true, knownPid: currentPid, next: targetCard);
            }
            finally
            {
                GameSuspend.MaxSuspendedGames = prevMax;
            }

            if (!suspendRes.Success)
            {
                // Outgoing game refused to suspend — abort the switch instead of resuming a second
                // game on top of it (which would leave both games running simultaneously).
                CrashReporter.Log($"[MainWindow.SwitchToSuspendedGame] Aborted — failed to suspend '{currentCard.GameName}': {suspendRes.Error}");
                return;
            }

            if (targetCard != null)
                await ResumeGameAsync(targetCard, showTransition: false, skipActiveCheck: true);
            else
                await Task.Run(() => GameSuspend.Resume(targetGameKey));

            // Give the incoming game a moment to present a fresh frame behind the curtain
            await Task.Delay(120);
        }
        finally
        {
            await curtain.FadeOutAsync();
            if (targetCard != null) await FocusRunningGameAsync(targetCard);
        }
    }

    /// <summary>
    /// Before launching or resuming a second game while another game is actively running (not suspended),
    /// asks whether to suspend the running game first, run both, or cancel.
    /// Returns false only if the user cancelled.
    /// </summary>
    internal async Task<bool> ConfirmSwitchRunningGameBeforeLaunchAsync(GameCardViewModel launchingCard, bool isResuming = false)
    {
        var activeGames = ViewModel.AllCards
            .Where(c => c.IsRunning && !c.IsSuspended && !ReferenceEquals(c, launchingCard) && CanSuspendCard(c))
            .ToList();
        if (activeGames.Count == 0) return true;

        var pref = ViewModel.Settings.SwitchRunningGameAction;
        if (string.Equals(pref, "RunBoth", StringComparison.OrdinalIgnoreCase))
            return true;

        var launchingKey = GameKey.FromCard(launchingCard.GameName, launchingCard.Source).ToKey();
        var othersAlreadySuspended = GameSuspend.GetAll()
            .Where(e => !e.GameKey.Equals(launchingKey, StringComparison.OrdinalIgnoreCase))
            .ToList();
        // When resuming a suspended game, it is about to leave the suspended list, so its slot frees up.
        if (!isResuming && othersAlreadySuspended.Count >= GameSuspend.MaxSuspendedGames)
        {
            var xamlRootLimit = Content?.XamlRoot;
            if (xamlRootLimit == null) return true;

            var runningNames = string.Join(", ", activeGames.Select(g => g.GameName));
            var limitBody = new StackPanel { Spacing = 8, MaxWidth = 440 };
            limitBody.Children.Add(new TextBlock
            {
                Text = L("Up to {0} games can be suspended at a time. Suspended: {1}. Running now: {2}.",
                    GameSuspend.MaxSuspendedGames, string.Join(", ", othersAlreadySuspended.Select(e => e.GameName)), runningNames),
                TextWrapping = TextWrapping.Wrap,
                FontSize = 13,
            });
            limitBody.Children.Add(new TextBlock
            {
                Text = L("Resume or close one of them first to switch cleanly, or launch {0} alongside {1}.", launchingCard.GameName, runningNames),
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

        async Task SuspendActiveAsync()
        {
            int prevMax = GameSuspend.MaxSuspendedGames;
            if (isResuming) GameSuspend.MaxSuspendedGames = prevMax + 1;
            try
            {
                await SuspendGameAsync(activeGames[0], skipPrompt: true, next: launchingCard, nextIsLaunched: !isResuming);
            }
            finally
            {
                if (isResuming) GameSuspend.MaxSuspendedGames = prevMax;
            }
        }

        if (string.Equals(pref, "Suspend", StringComparison.OrdinalIgnoreCase))
        {
            await SuspendActiveAsync();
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
            Text = isResuming
                ? L("{0} is currently running. Do you want to suspend it before resuming {1}?", activeNames, launchingCard.GameName)
                : L("{0} is currently running. Do you want to suspend it before launching {1}?", activeNames, launchingCard.GameName),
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
            PrimaryButtonText = isResuming ? L("Suspend & resume") : L("Suspend & launch"),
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
            await SuspendActiveAsync();
            return true;
        }

        if (rememberBox.IsChecked == true)
        {
            ViewModel.Settings.SwitchRunningGameAction = "RunBoth";
            ViewModel.SaveSettingsPublic();
        }
        return true;
    }

    /// <summary>
    /// Restores the desktop's pre-launch HDR, resolution and display layout when suspending the last
    /// active game. Keeps the <see cref="LaunchSession"/> intact so normal exit
    /// cleanup still works if the game is later resumed or closed.
    /// With a <paramref name="next"/> game, what it sets itself is left alone to avoid an extra display change. A launch
    /// still gets the real resolution and layout first, because it notes them as the state to go back to.
    /// </summary>
    private async Task RestoreDesktopDisplayForSuspendAsync(GameCardViewModel card, GameCardViewModel? next = null, bool nextIsLaunched = false)
    {
        try
        {
            var sessions = LaunchSessionStore.Default.GetAll();
            var session = sessions.LastOrDefault(s => s.Matches(card.GameName, card.Source));
            if (session == null || (!session.HdrToggled && !session.ResToggled && !session.LayoutToggled))
                return;

            var nextPlan = next == null ? null : nextIsLaunched ? ResolveDisplayPlan(next) : ResolveResumeDisplayPlan(next);
            bool hdr = session.HdrToggled && !(nextPlan is { Hdr: true }
                && (nextPlan.HdrTargets ?? new()).ToHashSet().SetEquals(session.HdrTargets ?? new()));
            bool resolution = session.ResToggled && (nextIsLaunched || nextPlan?.Resolution == null);
            bool layout = session.LayoutToggled && session.LayoutToRestore != null
                && (nextIsLaunched || nextPlan?.Layout == null
                    || !nextPlan.Layout.Equals(ViewModel.ResolveDisplayLayout(card).Value, StringComparison.OrdinalIgnoreCase));
            if (!hdr && !resolution && !layout) return;

            await Task.Run(() =>
            {
                if (hdr)
                    HdrToggleService.DisableHdr(session.HdrTargets);

                if (resolution)
                {
                    var res = ResolutionToggleService.DisplayResolution.Parse(session.ResolutionToRestore);
                    if (res != null) ResolutionToggleService.SetResolution(res);
                    else ResolutionToggleService.RestoreResolution();
                }

                string layoutLog = "";
                if (layout && session.LayoutToRestore != null)
                {
                    var lr = DisplayLayoutService.Restore(session.LayoutToRestore);
                    layoutLog = lr.Error == null
                        ? $" — display layout put back ({session.LayoutToRestore.Summary})"
                        : $" — display layout NOT put back: {lr.Error}";
                }

                _crashReporter.Log($"[MainWindow.SuspendGameAsync] Restored desktop display for '{card.GameName}'{(hdr ? " — HDR disabled" : "")}{(resolution ? " — resolution restored" : "")}{layoutLog}");
            });
            if (layout && next != null) await Task.Delay(1500); // let Windows settle before the next game's changes
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[MainWindow.RestoreDesktopDisplayForSuspendAsync] Failed for '{card.GameName}' — {ex.Message}");
        }
    }

    /// <summary>What a game's display settings ask for: layout, HDR and resolution. Null / false = leave that as it is.</summary>
    private sealed record GameDisplayPlan(string? Layout, string LayoutSource, bool Hdr, List<uint>? HdrTargets,
        ResolutionToggleService.DisplayResolution? Resolution);

    /// <summary>Works the plan out from the game's display mode, its own settings and Settings, as a launch does.</summary>
    private GameDisplayPlan ResolveDisplayPlan(GameCardViewModel card)
    {
        var gameName = card.GameName;
        var (layoutValue, layoutSource) = ViewModel.ResolveDisplayLayout(card);

        var hdrOverride = _gameNameService.HdrToggleOverrides.TryGetValue(gameName, out var hov) ? hov : null;
        bool shouldToggleHdr = hdrOverride != null
            ? string.Equals(hdrOverride, "On", StringComparison.OrdinalIgnoreCase)
            : ViewModel.Settings.HdrAutoToggle;
        if (ViewModel.DisplayModeHdrOn(card) is bool modeHdr)
            shouldToggleHdr = modeHdr;
        var hdrTargets = ViewModel.DisplayModeHdrTargets(card) ?? ViewModel.Settings.HdrTargetDisplays;

        ResolutionToggleService.DisplayResolution? resolution = null;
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
            if (shouldToggleRes) resolution = ResolutionToggleService.DisplayResolution.Parse(resolutionTargetKey);
        }

        return new GameDisplayPlan(DisplayLayoutService.IsActive(layoutValue) ? layoutValue : null, layoutSource,
            shouldToggleHdr, hdrTargets.Count > 0 ? hdrTargets.ToList() : null, resolution);
    }

    /// <summary>
    /// What resuming this game sets again: only what its launch from RHI changed, because only that is put back when it
    /// closes. Null = it wasn't launched from RHI, so the display is left alone.
    /// </summary>
    private GameDisplayPlan? ResolveResumeDisplayPlan(GameCardViewModel card)
    {
        var session = LaunchSessionStore.Default.GetAll().LastOrDefault(s => s.Matches(card.GameName, card.Source));
        if (session == null || (!session.HdrToggled && !session.ResToggled && !session.LayoutToggled)) return null;
        var plan = ResolveDisplayPlan(card);
        return plan with
        {
            Layout = session.LayoutToggled ? plan.Layout : null,
            Hdr = plan.Hdr && session.HdrToggled,
            Resolution = session.ResToggled ? plan.Resolution : null,
        };
    }

    /// <summary>
    /// Re-applies a game's display layout, HDR and resolution settings when resuming it from suspended state.
    /// False = the display is left alone (the game wasn't launched from RHI with any of these).
    /// </summary>
    private async Task<bool> ApplyDisplaySettingsForResumeAsync(GameCardViewModel card)
    {
        try
        {
            var gameName = card.GameName;
            if (ResolveResumeDisplayPlan(card) is not { } plan) return false;

            // Display layout first (HDR can only be turned on once the target display is active)
            if (plan.Layout is { } layout)
            {
                var layoutResult = await Task.Run(() => DisplayLayoutService.Apply(layout));
                _crashReporter.Log($"[MainWindow.ResumeGameAsync] Display layout '{layout}' ({plan.LayoutSource}) for '{gameName}': changed={layoutResult.Changed}{(layoutResult.Error != null ? $", error: {layoutResult.Error}" : "")}");
                if (layoutResult.Changed)
                    await Task.Delay(1500); // let Windows settle before HDR / resolution changes
            }

            if (plan.Hdr)
                await Task.Run(() => HdrToggleService.EnableHdr(plan.HdrTargets));

            if (plan.Resolution is { } targetRes)
            {
                var cur = ResolutionToggleService.GetCurrentResolution();
                if (cur == null || cur.Width != targetRes.Width || cur.Height != targetRes.Height || cur.RefreshRate != targetRes.RefreshRate)
                {
                    _crashReporter.Log($"[MainWindow.ResumeGameAsync] Re-applying resolution {targetRes.Label} for '{gameName}'");
                    await Task.Run(() => ResolutionToggleService.SetResolution(targetRes));
                }
            }
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[MainWindow.ResumeGameAsync] Display settings re-apply failed for '{card.GameName}' — {ex.Message}");
        }
        return true;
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
