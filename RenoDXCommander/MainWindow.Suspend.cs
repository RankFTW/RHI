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

    private IGameSuspendService GameSuspend =>
        _gameSuspendService ??= App.Services.GetRequiredService<IGameSuspendService>();

    private void InitGameSuspend()
    {
        if (_suspendHooked) return;
        _suspendHooked = true;

        var svc = GameSuspend;
        svc.SuspendedStateChanged += (key, suspended) =>
            DispatcherQueue?.TryEnqueue(() => ApplySuspendedStateToCards(key, suspended));

        // Thaw any game left frozen by a prior killed/crashed RHI session
        _ = Task.Run(() => svc.RecoverOnStartup());
    }

    private void ApplySuspendedStateToCards(string gameKey, bool suspended)
    {
        foreach (var card in ViewModel.AllCards)
        {
            if (GameKey.FromCard(card.GameName, card.Source).ToKey().Equals(gameKey, StringComparison.OrdinalIgnoreCase))
            {
                card.IsSuspended = suspended;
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
        ToolTipService.SetToolTip(suspendItem, L("Freezes the running game (0% CPU/GPU), flushes its RAM to your SSD pagefile and hides its window so you can play another game."));
        suspendItem.Click += (_, _) => SuspendGameAsync(card).SafeFireAndForget("MainWindow.SuspendGame");
        return suspendItem;
    }

    internal async Task<SuspendOpResult> SuspendGameAsync(GameCardViewModel card, bool skipPrompt = false, int? knownPid = null)
    {
        var key = GameKey.FromCard(card.GameName, card.Source).ToKey();
        if (GameSuspend.IsSuspended(key))
            return new SuspendOpResult(true);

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
            _detailPanelBuilder?.Layout.RefreshHeader();
            long freedMb = Math.Max(0, (result.RamBeforeBytes - result.RamAfterBytes) / (1024 * 1024));
            var statusMsg = freedMb >= 1024
                ? L("Suspended {0} ({1:0.0} GB RAM moved to pagefile)", card.GameName, freedMb / 1024.0)
                : freedMb > 0
                    ? L("Suspended {0} ({1} MB RAM moved to pagefile)", card.GameName, freedMb)
                    : L("Suspended {0}", card.GameName);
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
        var key = GameKey.FromCard(card.GameName, card.Source).ToKey();
        var result = await Task.Run(() => GameSuspend.Resume(key));
        card.IsSuspended = false;
        _detailPanelBuilder?.Layout.RefreshHeader();

        if (result.Success)
            ShowStatusBarMessage(L("Resumed {0}", card.GameName), TimeSpan.FromSeconds(5));
        else if (!string.IsNullOrEmpty(result.Error))
            ShowStatusBarMessage(L("Couldn't resume {0}: {1}", card.GameName, result.Error), TimeSpan.FromSeconds(8));

        return result;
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
