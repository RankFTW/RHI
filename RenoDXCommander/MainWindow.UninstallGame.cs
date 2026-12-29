// MainWindow.UninstallGame.cs -- game menu › Uninstall game… (and game-uninstall on the control pipe).
// The store uninstalls the game its own way (Services/GameUninstallService.cs). RHI waits in the background until the
// store no longer has it, and only then uninstalls its components, forgets its records, takes the game off the list and
// moves what's left in the folder to the Recycle Bin. Cancelled in the store = nothing changes in RHI.
// Steam: RHI does it all itself unless the user wants Steam to (Services/SteamDirectUninstall.cs), so there is one
// question, and the components go first, while their files are still there.
// The wait is in memory only: closing RHI during it leaves the clean-up undone.

using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    private static readonly TimeSpan UninstallWaitLimit = TimeSpan.FromMinutes(30);

    /// <summary>Games whose uninstall RHI is waiting for, by "GameName|Store"; cancel = stop waiting.</summary>
    private readonly Dictionary<string, CancellationTokenSource> _gameUninstalls = new(StringComparer.OrdinalIgnoreCase);

    private GameUninstallService GameUninstalls => App.Services.GetRequiredService<GameUninstallService>();

    private MenuFlyoutItem BuildUninstallGameItem(GameCardViewModel card)
    {
        var item = new MenuFlyoutItem { Tag = card };
        if (_gameUninstalls.TryGetValue(MainViewModel.DisplayModeKey(card), out var waiting))
        {
            item.Text = L("Stop waiting for the uninstall");
            item.IsEnabled = !_tuneBusyGames.Contains(MainViewModel.DisplayModeKey(card)); // already cleaning up: past stopping
            item.Click += (_, _) => waiting.Cancel();
            return item;
        }
        item.Text = L("Uninstall game…");
        item.Click += async (_, _) =>
        {
            try { await UninstallGameAsync(card); }
            catch (Exception ex)
            {
                CrashReporter.Log($"[MainWindow.UninstallGameAsync] '{card.GameName}' — {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
                ShowStatusBarMessage(L("Couldn't uninstall {0}: {1}", card.GameName, ex.Message), TimeSpan.FromSeconds(15));
            }
        };
        return item;
    }

    /// <summary>Why the game can't be uninstalled right now, or null.</summary>
    private async Task<string?> UninstallGameBlockAsync(GameCardViewModel card)
    {
        if (ViewModel.IsLoading) return L("RHI is still loading your games. Try again in a moment.");
        if (ControlGameBusy(card) != null) return L("RHI is still changing {0}. Try again when it's done.", card.GameName);
        var path = card.InstallPath;
        bool running = card.IsRunning || (!string.IsNullOrEmpty(path) && await Task.Run(() =>
        {
            var found = FindGameProcesses(GameProcessSearchRoots(path));
            foreach (var p in found) p.Dispose();
            return found.Count > 0;
        }));
        return running ? L("{0} is running. Close it and try again.", card.GameName) : null;
    }

    private async Task UninstallGameAsync(GameCardViewModel card)
    {
        if (await UninstallGameBlockAsync(card) is { } blocked)
        {
            await ShowTuneMessageAsync(L("Uninstall {0}", card.GameName), blocked, Content.XamlRoot);
            return;
        }
        var root = ViewModel.StoreFolderOf(card);
        var store = card.Source ?? "";
        var plan = await Task.Run(() => GameUninstalls.FindPlan(card.DetectedGame, store, card.GameName, root));
        if (plan == null)
        {
            await ShowTuneMessageAsync(L("Uninstall {0}", card.GameName),
                L("RHI couldn't find an uninstaller for this game, so nothing was changed. Uninstall it where you installed it from. Management › Remove from RHI takes it off the list."),
                Content.XamlRoot);
            return;
        }

        var installed = await InstalledLabelsAsync(card);
        bool direct = await CanUninstallDirectlyAsync(card, plan, root);
        bool steamOpen = direct && await Task.Run(SteamDirectUninstall.IsSteamRunning);
        var body = new StackPanel { Spacing = 10 };
        void Line(Panel to, string text, bool dim = false) => to.Children.Add(new TextBlock
        {
            Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 13, Opacity = dim ? 0.7 : 1.0,
        });
        // Steam game: what RHI does, and a box to let Steam do it instead, which swaps in the store's way below
        var directPart = new StackPanel { Spacing = 10 };
        var storePart = new StackPanel { Spacing = 10 };
        var steamBox = new CheckBox { Content = L("Let Steam uninstall it instead (Steam asks you to confirm)"), FontSize = 13 };
        if (direct)
        {
            Line(directPart, steamOpen
                ? L("RHI uninstalls the game, its components and its folder. Steam closes while RHI does that, then opens again.")
                : L("RHI uninstalls the game, its components and its folder."));
            Line(directPart, L("The whole folder goes to the Recycle Bin, with any mods, screenshots and saves in it: {0}. Empty the bin to free the space.", root), dim: true);
            storePart.Visibility = Visibility.Collapsed;
            void ShowPart(bool bySteam)
            {
                directPart.Visibility = bySteam ? Visibility.Collapsed : Visibility.Visible;
                storePart.Visibility = bySteam ? Visibility.Visible : Visibility.Collapsed;
            }
            steamBox.Checked += (_, _) => ShowPart(true);
            steamBox.Unchecked += (_, _) => ShowPart(false);
            body.Children.Add(directPart);
            body.Children.Add(steamBox);
        }
        body.Children.Add(storePart);
        Line(storePart, plan.Kind switch
        {
            GameUninstallKind.StoreLink => L("{0} opens and asks you to confirm. If you cancel there, nothing changes.", store),
            GameUninstallKind.Uninstaller when plan.Quiet => L("RHI runs the game's uninstaller, which doesn't ask again."),
            GameUninstallKind.Uninstaller => L("The game's uninstaller opens. If you cancel there, nothing changes."),
            _ => L("Windows uninstalls the game straight away, without asking again. Saves that aren't in the cloud are deleted with it."),
        });
        Line(storePart, installed.Count > 0
            ? L("Once the game is gone, RHI also uninstalls {0} and takes the game off the list.", string.Join(", ", installed))
            : L("Once the game is gone, RHI takes it off the list."));
        var deleteBox = new CheckBox { Content = L("Delete what's left in the game folder"), IsChecked = true, FontSize = 13 };
        storePart.Children.Add(deleteBox);
        Line(storePart, L("Mods, screenshots and saves in {0} go to the Recycle Bin. Back up anything you want to keep first.", root), dim: true);
        Line(body, L("Keep RHI open until it's done. Your RHI settings and notes for the game are kept in case you install it again."), dim: true);

        var dialog = new ContentDialog
        {
            Title = L("Uninstall {0}?", card.GameName),
            Content = body,
            PrimaryButtonText = L("Uninstall"),
            CloseButtonText = L("Cancel"),
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = Content.XamlRoot,
        };
        if (await DialogService.ShowSafeAsync(dialog) != ContentDialogResult.Primary) return;
        // The dialog may have been open for a while
        if (await UninstallGameBlockAsync(card) is { } nowBlocked)
        {
            ShowStatusBarMessage(nowBlocked, TimeSpan.FromSeconds(10));
            return;
        }
        StartGameUninstall(card, plan, root, deleteBox.IsChecked == true, direct && steamBox.IsChecked != true);
    }

    /// <summary>True when RHI can uninstall the (Steam) game without Steam's window.</summary>
    private async Task<bool> CanUninstallDirectlyAsync(GameCardViewModel card, GameUninstallPlan plan, string root)
    {
        if (plan.SteamAppId == null) return false;
        var others = OtherGameFolders(card);
        var problem = await Task.Run(() => SteamDirectUninstall.Problem(plan, root, others, GetSteamExePath()));
        if (problem != null) CrashReporter.Log($"[MainWindow.CanUninstallDirectlyAsync] '{card.GameName}': left to Steam — {problem}");
        return problem == null;
    }

    private List<string> OtherGameFolders(GameCardViewModel card)
        => ViewModel.AllCards.Where(c => !ReferenceEquals(c, card))
            .SelectMany(c => new[] { c.InstallPath, c.DetectedGame?.InstallPath, ViewModel.StoreFolderOf(c) })
            .Where(p => !string.IsNullOrEmpty(p)).Select(p => p!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>What RHI has in the game, as shown to the user.</summary>
    private async Task<List<string>> InstalledLabelsAsync(GameCardViewModel card)
    {
        var names = ControlCommands.StatusComponents.Where(id => IsComponentInstalled(card, id)).Select(BackupComponents.Label).ToList();
        if (card.AntiDeadzoneDll != null) names.Add("Anti-Deadzone");
        if (card.IsGyro4AllInstalled) names.Add("Gyro4All");
        names.AddRange(await Task.Run(() => TuneExtraIds.All.Where(id => _detailPanelBuilder.TuneExtraInstalled(card, id))
            .Select(DetailPanelBuilder.TuneExtraLabel).ToList()));
        return names.Distinct().ToList();
    }

    /// <summary>Starts the store's uninstall and the wait for it. Returns at once; false when one is already waited for.</summary>
    private bool StartGameUninstall(GameCardViewModel card, GameUninstallPlan plan, string root, bool deleteFolder, bool direct)
    {
        var key = MainViewModel.DisplayModeKey(card);
        if (_gameUninstalls.ContainsKey(key)) return false;
        var cts = CancellationTokenSource.CreateLinkedTokenSource(LifetimeToken);
        _gameUninstalls[key] = cts;
        (direct ? RunDirectUninstallAsync(card, key, plan, root, cts) : RunGameUninstallAsync(card, key, plan, root, deleteFolder, cts))
            .SafeFireAndForget("MainWindow.StartGameUninstall");
        return true;
    }

    /// <summary>The whole uninstall of a Steam game by RHI: close Steam, components, folder, Steam's record, open Steam.</summary>
    private async Task RunDirectUninstallAsync(GameCardViewModel card, string key, GameUninstallPlan plan, string root, CancellationTokenSource cts)
    {
        var name = card.GameName;
        var steamExe = GetSteamExePath() ?? "";
        bool closedSteam = false, ours = false;
        try
        {
            using var activity = ViewModel.BeginActivity(L("Uninstalling {0}…", name));
            CrashReporter.Log($"[MainWindow.RunDirectUninstallAsync] '{key}': folder '{root}', '{plan.MarkerFile}'");
            // A scan rebuilds the list from what it read before
            while (ViewModel.IsLoading || ViewModel.IsBackgroundScanning) await Task.Delay(1000, cts.Token);
            if (await Task.Run(SteamDirectUninstall.IsSteamRunning))
            {
                closedSteam = true; // asked to close: make sure it's open again whatever happens next
                if (!await Task.Run(() => SteamDirectUninstall.CloseSteamAsync(steamExe, cts.Token)))
                {
                    ShowStatusBarMessage(L("Steam didn't close, so {0} wasn't uninstalled.", name), TimeSpan.FromSeconds(15));
                    return;
                }
            }
            // Steam can take a while to close: the game or the list may have changed
            card = ViewModel.AllCards.FirstOrDefault(c => MainViewModel.DisplayModeKey(c).Equals(key, StringComparison.OrdinalIgnoreCase)) ?? card;
            if (await UninstallGameBlockAsync(card) != null || !await CanUninstallDirectlyAsync(card, plan, root))
            {
                ShowStatusBarMessage(L("{0} wasn't uninstalled, so RHI left it as it is.", name), TimeSpan.FromSeconds(15));
                return;
            }
            cts.Token.ThrowIfCancellationRequested();

            ours = _tuneBusyGames.Add(key);
            await UninstallEverythingAsync(card);
            var others = OtherGameFolders(card);
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            if (await Task.Run(() => GameUninstallService.DeleteLeftovers(root, others, hwnd)) is { } kept)
            {
                CrashReporter.Log($"[MainWindow.RunDirectUninstallAsync] '{key}': folder not removed — {kept}");
                await FlushDispatcherAsync();
                RefreshAfterTune(card);
                ShowStatusBarMessage(L("{0} is still installed: its folder couldn't be moved to the Recycle Bin. Its mods were uninstalled.", name), TimeSpan.FromSeconds(20));
                return;
            }
            await Task.Run(() => SteamDirectUninstall.ForgetGame(plan));
            await TakeUninstalledGameOffListAsync(card);
            CrashReporter.Log($"[MainWindow.RunDirectUninstallAsync] '{key}' uninstalled");
            ShowStatusBarMessage(L("{0} was uninstalled.", name), TimeSpan.FromSeconds(20));
        }
        catch (OperationCanceledException) { CrashReporter.Log($"[MainWindow.RunDirectUninstallAsync] '{key}': stopped before anything was removed"); }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.RunDirectUninstallAsync] '{key}' — {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
            ShowStatusBarMessage(L("Couldn't uninstall {0}: {1}", name, ex.Message), TimeSpan.FromSeconds(15));
        }
        finally
        {
            if (ours) _tuneBusyGames.Remove(key);
            if (closedSteam) SteamDirectUninstall.StartSteam(steamExe);
            _gameUninstalls.Remove(key);
            cts.Dispose();
        }
    }

    /// <summary>Forgets the game's install records, takes it off the list and shows the game next to it.</summary>
    private async Task TakeUninstalledGameOffListAsync(GameCardViewModel card)
    {
        await Task.Run(() => ViewModel.ForgetInstallRecords(card));
        // Component uninstalls queue redraws of this game's page: let them run before the game goes
        await FlushDispatcherAsync();
        // Select it in the list and let the list's handler build the page. Building it here as well made the handler
        // skip it as "already built" and leave the page hidden (blank).
        if (ViewModel.RemoveUninstalledGame(card) is { } next && ViewModel.DisplayedGames.Contains(next))
        {
            GameList.SelectedItem = next;
            GameList.ScrollIntoView(next);
        }
        await FlushDispatcherAsync();
    }

    private async Task RunGameUninstallAsync(GameCardViewModel card, string key, GameUninstallPlan plan, string root, bool deleteFolder, CancellationTokenSource cts)
    {
        var name = card.GameName;
        bool unblocked = false, gone = false;
        try
        {
            using var activity = ViewModel.BeginActivity(L("Waiting for {0} to be uninstalled…", name));
            CrashReporter.Log($"[MainWindow.RunGameUninstallAsync] '{key}': {plan.Kind}, folder '{root}', delete leftovers: {deleteFolder}");
            var exe = await Task.Run(() =>
            {
                // "Block Steam updates" = a read-only appmanifest, which Steam has to delete
                if (plan.SteamAppId != null && plan.MarkerFile != null && SteamUpdateBlocker.IsBlocked(plan.MarkerFile))
                    unblocked = SteamUpdateBlocker.SetBlocked(plan.MarkerFile, false) == null;
                return string.IsNullOrEmpty(card.InstallPath) || !Directory.Exists(card.InstallPath) ? null
                    : App.Services.GetRequiredService<IPeHeaderService>().FindGameExe(card.InstallPath);
            });

            if (!await Task.Run(() => GameUninstalls.StartAsync(plan)))
            {
                ShowStatusBarMessage(L("{0} wasn't uninstalled, so RHI left it as it is.", name), TimeSpan.FromSeconds(15)); // admin prompt refused
                return;
            }
            gone = await Task.Run(() => GameUninstalls.WaitUntilGoneAsync(plan, UninstallWaitLimit, cts.Token));
            if (!gone)
            {
                CrashReporter.Log($"[MainWindow.RunGameUninstallAsync] '{key}': still installed after {UninstallWaitLimit.TotalMinutes:0} min — gave up");
                ShowStatusBarMessage(L("{0} wasn't uninstalled, so RHI left it as it is.", name), TimeSpan.FromSeconds(15));
                return;
            }
            CrashReporter.Log($"[MainWindow.RunGameUninstallAsync] '{key}': the store no longer has it");

            // Some uninstallers drop their entry before the files: give them a minute, then a moment to finish
            for (int i = 0; i < 30 && exe != null && await Task.Run(() => File.Exists(exe)); i++) await Task.Delay(2000, cts.Token);
            await Task.Delay(3000, cts.Token);
            // A scan rebuilds the list from what it read before: changing it now would bring the game back
            while (ViewModel.IsLoading || ViewModel.IsBackgroundScanning) await Task.Delay(1000, cts.Token);

            await CleanUpUninstalledGameAsync(card, key, root, deleteFolder, exe);
        }
        catch (OperationCanceledException)
        {
            CrashReporter.Log($"[MainWindow.RunGameUninstallAsync] '{key}': stopped waiting");
            if (!IsShuttingDown) ShowStatusBarMessage(L("RHI no longer waits for {0} to be uninstalled.", name), TimeSpan.FromSeconds(10));
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.RunGameUninstallAsync] '{key}' — {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
            ShowStatusBarMessage(L("Couldn't uninstall {0}: {1}", name, ex.Message), TimeSpan.FromSeconds(15));
        }
        finally
        {
            if (unblocked && !gone && File.Exists(plan.MarkerFile)) SteamUpdateBlocker.SetBlocked(plan.MarkerFile!, true);
            _gameUninstalls.Remove(key);
            cts.Dispose();
        }
    }

    private async Task CleanUpUninstalledGameAsync(GameCardViewModel card, string key, string root, bool deleteFolder, string? exe)
    {
        // A refresh during the wait replaces the cards, or has already dropped this one
        card = ViewModel.AllCards.FirstOrDefault(c => MainViewModel.DisplayModeKey(c).Equals(key, StringComparison.OrdinalIgnoreCase)) ?? card;
        bool ours = _tuneBusyGames.Add(key);
        try
        {
            await UninstallEverythingAsync(card);
            await TakeUninstalledGameOffListAsync(card);
        }
        finally { if (ours) _tuneBusyGames.Remove(key); }

        string? kept = null;
        if (deleteFolder)
        {
            var others = OtherGameFolders(card);
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            kept = await Task.Run(() =>
                exe != null && File.Exists(exe) ? $"the game is still there ('{exe}')"
                // Two Steam games can share a folder, and the other one may not be in RHI's list
                : SteamUpdateBlocker.FindAppManifest(root, null) is { } acf ? $"another Steam game uses it ('{Path.GetFileName(acf)}')"
                : GameUninstallService.DeleteLeftovers(root, others, hwnd));
        }
        CrashReporter.Log($"[MainWindow.CleanUpUninstalledGameAsync] '{key}' uninstalled; folder '{root}': "
            + (!deleteFolder ? "left, as asked" : kept == null ? "gone" : $"kept — {kept}"));
        ShowStatusBarMessage(kept == null
            ? L("{0} was uninstalled.", card.GameName)
            : L("{0} was uninstalled, but its folder wasn't deleted: {1}", card.GameName, root), TimeSpan.FromSeconds(20));
    }

    /// <summary>
    /// Uninstalls everything RHI has in the game, one by one; a failure doesn't stop the rest. ReShade goes first:
    /// removing Luma or DXVK while it's installed would set it up again.
    /// </summary>
    private async Task UninstallEverythingAsync(GameCardViewModel card)
    {
        async Task Step(string what, Func<Task> remove)
        {
            try { await remove(); }
            catch (Exception ex) { CrashReporter.Log($"[MainWindow.UninstallEverythingAsync] '{card.GameName}': {what} — {ex.GetType().Name}: {ex.Message}"); }
        }
        Task Now(string what, Action remove) => Step(what, () => { remove(); return Task.CompletedTask; });

        var path = card.InstallPath ?? "";
        var store = card.Source ?? "";
        if (card.IsRsInstalled)
        {
            if (card.RequiresVulkanInstall) await Step("ReShade", () => ViewModel.UninstallVulkanReShade(card)); // this game's files; the shared layer stays
            else await Now("ReShade", () => ViewModel.UninstallReShade(card));
            card.RsStatus = Models.GameStatus.NotInstalled;
        }
        if (card.LumaRecord != null) await Now("Luma", () => ViewModel.UninstallLuma(card, restoreReShade: false));
        if (card.InstalledRecord != null) await Now("RenoDX", () => ViewModel.UninstallMod(card));

        if (path.Length > 0 && await Task.Run(() => Directory.Exists(path)))
        {
            if (await Task.Run(() => DetailPanelBuilder.DetectInstalledNrMethod(path, card.Is32Bit)) is { } nr)
                await Step("Neural Rendering", () => _detailPanelBuilder.RemoveNrForTuneAsync(card, nr));
            if (await Task.Run(() => NeuralSlidersService.IsInstalled(path)))
                await Step("Neural Sliders", () => Task.Run(() => App.Services.GetRequiredService<NeuralSlidersService>().Uninstall(path)));
            if (await Task.Run(() => UrtiService.IsInstalledIn(path))) await Step("URTI", () => ViewModel.UninstallUrtiAsync(card));
            if (await Task.Run(() => FrameWarpService.IsInstalledIn(path))) await Step("FrameWarp", () => ViewModel.UninstallFrameWarpAsync(card));
            if (await Task.Run(() => Reflex2WarpService.IsInstalledIn(path))) await Step("Reflex2Warp", () => ViewModel.UninstallReflex2WarpAsync(card));
            if (await Task.Run(() => CrcgiService.IsInstalledIn(path))) await Step("CRCGI", () => ViewModel.UninstallCrcgiAsync(card));
        }
        foreach (var id in TuneExtraIds.All.Reverse())
            if (await Task.Run(() => _detailPanelBuilder.TuneExtraInstalled(card, id)))
                await Step(id, async () =>
                {
                    if (await _detailPanelBuilder.UninstallExtraForTuneAsync(card, id) is { } error)
                        CrashReporter.Log($"[MainWindow.UninstallEverythingAsync] '{card.GameName}': {id} — {error}");
                });
        foreach (var dll in await Task.Run(() => ViewModel.CustomDlls.GetRecords(card.GameName, store).ToList()))
            await Step(dll.Source, () => Task.Run(() => ViewModel.CustomDlls.Remove(MainViewModel.CustomDllGameFor(card), dll.Source)));
        if (card.AntiDeadzoneDll != null) await Step("Anti-Deadzone", async () =>
        {
            if (await ViewModel.ChangeAntiDeadzoneAsync(card, remove: true) is { } error)
                throw new InvalidOperationException(error);
        });
        if (card.IsGyro4AllInstalled) await Step("Gyro4All", () => ViewModel.UninstallGyro4AllAsync(card));

        if (card.IsOsInstalled) await Now("OptiScaler", () => _installEventHandler.UninstallOptiScaler(card));
        if (card.IsUlInstalled) await Now("ReLimiter", () => ViewModel.UninstallUl(card));
        if (card.IsDcInstalled) await Now("Display Commander", () => ViewModel.UninstallDc(card));
        if (card.IsDofFixInstalled) await Now("DOF Fix", () => UninstallForTune(card, BackupComponents.DofFix));
        if (card.IsRefInstalled) await Now("RE Framework", () => ViewModel.UninstallREFramework(card));
        CrashReporter.Log($"[MainWindow.UninstallEverythingAsync] '{card.GameName}': components uninstalled");
    }
}
