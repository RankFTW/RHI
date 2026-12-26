// MainWindow.DriverUpdate.cs -- NVIDIA driver update dialogs: the "new driver" pop-up, the install flow (backup question,
// install type, download, install) and the "restore your profiles?" question after the new driver is running.
// Sequential dialogs only (no nesting). Service: Services/NvidiaDriverUpdateService*.cs. Plan: docs/nvidia-driver-updates-plan.md.

using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    private bool _driverStartupDone;
    private int _driverBusy; // 1 while a pop-up, question or the install flow is on screen

    /// <summary>Same file as Settings › Profiles Backup / Restore.</summary>
    private static string NvidiaProfilesBackupPath => RhiPaths.Combine("nvidia_profiles_backup.json");

    private INvidiaDriverUpdateService DriverSvc => App.Services.GetRequiredService<INvidiaDriverUpdateService>();

    /// <summary>Called once from the constructor: a later check that finds a new driver tells the user too.</summary>
    private void SetUpDriverUpdateHooks()
    {
        ViewModel.DriverUpdateChanged += () =>
        {
            if (IsShuttingDown) return;
            if (DispatcherQueue.HasThreadAccess)
                _detailPanelBuilder?.RefreshDriverUpdateIfShown();
            else
                DispatcherQueue.TryEnqueue(() => { if (!IsShuttingDown) _detailPanelBuilder?.RefreshDriverUpdateIfShown(); });

            if (!_driverStartupDone) return;
            _ = ShowDriverPopupIfNeededAsync(waitForDialogs: false);
        };
    }

    // ── After the first scan ─────────────────────────────────────────────────────

    /// <summary>Called from AfterScanAsync once per run: restore question, then the driver check and pop-up.</summary>
    private async Task DriverCheckAfterScanAsync()
    {
        if (_driverStartupDone) return;
        _driverStartupDone = true;
        try
        {
            // An Express driver install can leave NVIDIA's idle shader compile task on the old driver's NvOSC.exe
            _ = Task.Run(() => NvShaderCompilerService.RepairIdleTaskAsync(LifetimeToken));
            var svc = DriverSvc;
            // NVAPI may still be starting: the check waits for the version, the restore question needs it first
            await ViewModel.RunDriverUpdateCheckAsync("startup");
            var installed = svc.InstalledVersion;
            if (string.IsNullOrEmpty(installed) || IsShuttingDown) return;

            await AskRestoreAfterUpdateAsync(svc, installed);
            svc.CleanDownloads(all: false);
            await ShowDriverPopupIfNeededAsync(waitForDialogs: true);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.DriverCheckAfterScanAsync] {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>True once no dialog is open and the library finished loading (up to about two minutes).</summary>
    private async Task<bool> WaitForQuietWindowAsync()
    {
        for (int i = 0; i < 60; i++)
        {
            if (IsShuttingDown) return false;
            if (!ViewModel.IsLoading && !DialogService.IsDialogOpen) return true;
            await Task.Delay(2000, LifetimeToken).ConfigureAwait(true);
        }
        return false;
    }

    private async Task AskRestoreAfterUpdateAsync(INvidiaDriverUpdateService svc, string installed)
    {
        var last = ViewModel.Settings.LastSeenDriverVersion;
        if (string.Equals(last, installed, StringComparison.OrdinalIgnoreCase)) return;
        ViewModel.SetDriverUpdateOption("LastSeenDriver", installed);
        if (string.IsNullOrEmpty(last)) return; // first start with this feature

        var pending = svc.ReadPending();
        if (pending == null) return; // an update done outside RHI: no question
        // Offer the backup when the user asked for one: the one just made, or the last one when there was nothing to
        // back up this time (no working driver, e.g. after a failed install wiped the profiles). Install without
        // backup = no question.
        var backupPath = NvidiaProfilesBackupPath;
        bool haveBackup = File.Exists(backupPath);
        if (!(pending.BackupMade || pending.BackupRequested) || !haveBackup
            || string.Equals(pending.From, installed, StringComparison.OrdinalIgnoreCase))
        {
            CrashReporter.Log($"[MainWindow.AskRestoreAfterUpdateAsync] No question (made={pending.BackupMade}, requested={pending.BackupRequested}, file={haveBackup}, from={pending.From}, now={installed})");
            svc.DeletePending();
            if (!string.Equals(pending.From, installed, StringComparison.OrdinalIgnoreCase)) svc.CleanDownloads(all: true);
            return;
        }
        svc.CleanDownloads(all: true);
        var backupWhen = File.GetLastWriteTime(backupPath);
        if (!await WaitForQuietWindowAsync()) return;
        if (Interlocked.Exchange(ref _driverBusy, 1) == 1) return;
        try
        {
            var when = backupWhen.ToString("g", System.Globalization.CultureInfo.CurrentCulture);
            var text = L("Driver updated {0} → {1}. Restore your driver profile settings from the backup made on {2}?", pending.From, installed, when)
                + "\n\n" + L("This will overwrite your current NVIDIA driver profile settings with the saved backup. This cannot be undone.");
            if (!VulkanLayerService.IsRunningAsAdmin())
                text += "\n\n" + L("You are not running as admin. Settings that require elevated privileges (e.g. ReBAR) will not be restored. Run RHI as admin to import all settings.");
            var result = await DialogService.ShowSafeAsync(new ContentDialog
            {
                Title = L("Restore driver profiles"),
                Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 13 },
                PrimaryButtonText = L("Restore"),
                CloseButtonText = L("Not now"),
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = Content.XamlRoot,
                RequestedTheme = ElementTheme.Dark,
            });
            svc.DeletePending(); // asked once
            CrashReporter.Log($"[MainWindow.AskRestoreAfterUpdateAsync] {pending.From} → {installed}: {result}");
            if (result == ContentDialogResult.Primary && !IsShuttingDown)
                await RestoreNvidiaProfilesAsync(Content.XamlRoot, confirm: false);
        }
        finally { Interlocked.Exchange(ref _driverBusy, 0); }
    }

    // ── "New driver" pop-up ──────────────────────────────────────────────────────

    private async Task ShowDriverPopupIfNeededAsync(bool waitForDialogs)
    {
        try
        {
            var svc = DriverSvc;
            var settings = ViewModel.Settings;
            if (!settings.DriverUpdateNotify || !svc.UpdateAvailable || svc.Latest is not { } latest) return;
            if (string.Equals(settings.DriverUpdateSeenVersion, latest.Version, StringComparison.OrdinalIgnoreCase)) return;
            if (waitForDialogs) { if (!await WaitForQuietWindowAsync()) return; }
            else if (ViewModel.IsLoading || DialogService.IsDialogOpen) return;
            if (Interlocked.Exchange(ref _driverBusy, 1) == 1) return;
            bool install = false;
            try
            {
                // Seen as soon as it shows: OK, Download and install and a crash all count
                ViewModel.SetDriverUpdateOption("SeenVersion", latest.Version);
                var panel = new StackPanel { Spacing = 10 };
                panel.Children.Add(new TextBlock
                {
                    Text = L("NVIDIA driver {0} is available (you have {1}).", latest.Version, svc.InstalledVersion)
                        + (latest.Released is { } d ? " " + L("Released {0}.", d.ToLocalTime().ToString("d", System.Globalization.CultureInfo.CurrentCulture)) : ""),
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 13,
                });
                if (!string.IsNullOrEmpty(latest.DetailsUrl))
                    panel.Children.Add(MakeReleaseNotesLink());
                var result = await DialogService.ShowSafeAsync(new ContentDialog
                {
                    Title = L("New NVIDIA driver"),
                    Content = panel,
                    PrimaryButtonText = L("Download and install"),
                    CloseButtonText = L("OK"),
                    DefaultButton = ContentDialogButton.Close,
                    XamlRoot = Content.XamlRoot,
                    RequestedTheme = ElementTheme.Dark,
                });
                install = result == ContentDialogResult.Primary;
            }
            finally { Interlocked.Exchange(ref _driverBusy, 0); }
            if (install && !IsShuttingDown) await RunDriverUpdateFlowAsync(Content.XamlRoot);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.ShowDriverPopupIfNeededAsync] {ex.GetType().Name}: {ex.Message}");
        }
    }

    private HyperlinkButton MakeReleaseNotesLink()
    {
        var link = new HyperlinkButton { Content = L("Release notes"), Padding = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Left };
        link.Click += (s, e) => OpenDriverReleaseNotes();
        return link;
    }

    /// <summary>Opens NVIDIA's page for the newest driver in the browser.</summary>
    internal void OpenDriverReleaseNotes()
    {
        var url = DriverSvc.Latest?.DetailsUrl;
        if (string.IsNullOrEmpty(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) return;
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            CrashReporter.Log($"[MainWindow.OpenDriverReleaseNotes] {ex.Message}");
        }
    }

    // ── Install flow ─────────────────────────────────────────────────────────────

    /// <summary>Entry point for every Download and install button (UI event handlers).</summary>
    internal Task StartDriverUpdateFlowAsync(XamlRoot? xamlRoot)
        => RunDriverUpdateFlowAsync(xamlRoot ?? Content.XamlRoot);

    private ContentDialog NewDriverDialog(string title, FrameworkElement content, XamlRoot root) => new()
    {
        Title = title,
        Content = content,
        XamlRoot = root,
        RequestedTheme = ElementTheme.Dark,
    };

    private async Task RunDriverUpdateFlowAsync(XamlRoot root)
    {
        if (Interlocked.Exchange(ref _driverBusy, 1) == 1) return;
        string? finalNote = null;
        try
        {
            var svc = DriverSvc;
            if (await Task.Run(svc.IsNvidiaInstallerRunning))
            {
                await ShowDriverMessageAsync(root, L("NVIDIA driver"), L("An NVIDIA installer is already open. Finish or close it first, then try again."));
                return;
            }
            if (!svc.UpdateAvailable) await svc.CheckAsync(true, LifetimeToken);
            if (svc.Latest is not { } latest || !svc.UpdateAvailable)
            {
                await ShowDriverMessageAsync(root, L("NVIDIA driver"), L("No newer NVIDIA driver was found."));
                return;
            }
            var settings = ViewModel.Settings;
            var from = svc.InstalledVersion;

            // 1. Backup question
            var ask = NewDriverDialog(L("Install NVIDIA driver {0}", latest.Version),
                new TextBlock
                {
                    Text = L("Installing a new driver can reset your NVIDIA driver profile settings (DLSS presets, render scale, VSync and more). RHI can back them up first and offer to restore them once the new driver is running.")
                        + "\n\n" + L("RHI closes when NVIDIA's installer starts. Open it again once the driver is installed."),
                    TextWrapping = TextWrapping.Wrap, FontSize = 13,
                }, root);
            ask.PrimaryButtonText = L("Back up and install");
            ask.SecondaryButtonText = L("Install without backup");
            ask.CloseButtonText = L("Cancel");
            ask.DefaultButton = ContentDialogButton.Primary;
            var askResult = await DialogService.ShowSafeAsync(ask);
            if (askResult == ContentDialogResult.None) return;
            bool backupMade = false;
            DateTime? backupUtc = null;
            if (askResult == ContentDialogResult.Primary)
            {
                backupMade = await BackupNvidiaProfilesAsync(root, showResult: false);
                if (backupMade) backupUtc = DateTime.UtcNow;
                CrashReporter.Log($"[MainWindow.RunDriverUpdateFlowAsync] Profile backup made: {backupMade}");
            }

            // 2. Install type
            var choice = await AskDriverInstallTypeAsync(root, svc.IsLaptop);
            if (choice == null) return;
            var (mode, components, clean) = choice.Value;
            ViewModel.SetDriverUpdateOption("Mode", mode);
            ViewModel.SetDriverUpdateOption("Components", NvidiaDriverHelpers.ComponentIdsToSetting(components));
            ViewModel.SetDriverUpdateOption("Clean", clean ? "true" : "false");

            // 3-5. Download, check, unpack (one progress dialog with Cancel)
            string? runExe = null, workDir = null;
            bool full = mode == "Full";
            while (true)
            {
                var prepared = await DownloadAndPrepareAsync(svc, latest, root, full, components);
                if (prepared.Cancelled) return;
                if (prepared.Exe != null) { runExe = prepared.Exe; workDir = prepared.WorkDir; break; }
                if (prepared.OfferFull && !full)
                {
                    var fb = NewDriverDialog(L("Driver only install isn't possible"),
                        new TextBlock { Text = L(prepared.Error) + "\n\n" + L("Run NVIDIA's full installer instead?"), TextWrapping = TextWrapping.Wrap, FontSize = 13 }, root);
                    fb.PrimaryButtonText = L("Run full installer");
                    fb.CloseButtonText = L("Cancel");
                    if (await DialogService.ShowSafeAsync(fb) != ContentDialogResult.Primary) return;
                    full = true;
                    continue;
                }
                await ShowDriverMessageAsync(root, L("NVIDIA driver"), L(prepared.Error));
                return;
            }

            // 6. Pending record, then start the installer and close RHI (never a second installer)
            if (await Task.Run(svc.IsNvidiaInstallerRunning))
            {
                await ShowDriverMessageAsync(root, L("NVIDIA driver"), L("An NVIDIA installer is already open. Finish or close it first, then try again."));
                return;
            }
            svc.WritePending(new DriverInstallPending { From = from, To = latest.Version, BackupMade = backupMade, BackupRequested = askResult == ContentDialogResult.Primary, BackupUtc = backupUtc, StartedUtc = DateTime.UtcNow });
            if (!svc.LaunchInstaller(runExe!, workDir, clean, out var err, out var cancelled))
            {
                svc.DeletePending();
                if (!cancelled) await ShowDriverMessageAsync(root, L("NVIDIA driver"), L("The installer couldn't be started: {0}", err));
                else finalNote = L("The NVIDIA installer wasn't started.");
                return;
            }
            svc.ClearDevVersion();
            CrashReporter.Log($"[MainWindow.RunDriverUpdateFlowAsync] Installer started ({(full ? "full" : "components " + string.Join(",", components))}, clean={clean}) — closing RHI");
            ShowStatusBarMessage(L("NVIDIA's installer is running. RHI is closing so the driver can be replaced; open it again afterwards."), TimeSpan.FromSeconds(10));
            Interlocked.Exchange(ref _driverBusy, 0);
            await Task.Delay(2500);
            if (!IsShuttingDown) RequestExit();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            CrashReporter.Log($"[MainWindow.RunDriverUpdateFlowAsync] {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
        }
        finally
        {
            Interlocked.Exchange(ref _driverBusy, 0);
            if (finalNote != null) ShowStatusBarMessage(finalNote, TimeSpan.FromSeconds(6));
        }
    }

    private async Task ShowDriverMessageAsync(XamlRoot root, string title, string text)
    {
        var d = NewDriverDialog(title, new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 13, IsTextSelectionEnabled = true }, root);
        d.CloseButtonText = L("OK");
        await DialogService.ShowSafeAsync(d);
    }

    /// <summary>Install type dialog: Driver only / Full / Choose components, plus Clean install. Null = cancelled.</summary>
    private async Task<(string Mode, List<string> Components, bool Clean)?> AskDriverInstallTypeAsync(XamlRoot root, bool laptop)
    {
        var settings = ViewModel.Settings;
        var saved = NvidiaDriverHelpers.ComponentIdsFromSetting(settings.DriverInstallComponents, laptop);
        var panel = new StackPanel { Spacing = 10, MinWidth = 380 };
        var radios = new RadioButtons();
        radios.Items.Add(L("Driver only (recommended)"));
        radios.Items.Add(L("Full NVIDIA installer"));
        radios.Items.Add(L("Choose components..."));
        radios.SelectedIndex = settings.DriverInstallMode switch { "Full" => 1, "Custom" => 2, _ => 0 };
        panel.Children.Add(radios);

        var compPanel = new StackPanel { Spacing = 4, Margin = new Thickness(24, 0, 0, 0) };
        var boxes = new List<(CheckBox Box, NvidiaDriverComponent C)>();
        foreach (var c in NvidiaDriverHelpers.Components)
        {
            if (c.LaptopOnly && !laptop) continue;
            var label = L(c.Label) + (string.IsNullOrEmpty(c.Note) ? "" : " (" + L(c.Note) + ")");
            var box = new CheckBox { Content = label, IsChecked = c.LockedOn || saved.Contains(c.Id, StringComparer.OrdinalIgnoreCase), IsEnabled = !c.LockedOn, MinWidth = 0 };
            compPanel.Children.Add(box);
            boxes.Add((box, c));
        }
        panel.Children.Add(compPanel);
        var clean = new CheckBox { Content = L("Clean install"), IsChecked = settings.DriverCleanInstall, MinWidth = 0 };
        ToolTipService.SetToolTip(clean, L("NVIDIA's own clean install: resets the driver's settings and removes the old driver files first. Your driver profile backup can bring game settings back."));
        panel.Children.Add(clean);
        // Opacity (not Collapsed) so the dialog doesn't change size
        void Sync() { compPanel.Opacity = radios.SelectedIndex == 2 ? 1 : 0.35; foreach (var (b, c) in boxes) b.IsEnabled = radios.SelectedIndex == 2 && !c.LockedOn; }
        radios.SelectionChanged += (s, e) => Sync();
        Sync();

        var dlg = NewDriverDialog(L("Install type"), panel, root);
        dlg.PrimaryButtonText = L("Download");
        dlg.CloseButtonText = L("Cancel");
        dlg.DefaultButton = ContentDialogButton.Primary;
        if (await DialogService.ShowSafeAsync(dlg) != ContentDialogResult.Primary) return null;

        string mode = radios.SelectedIndex switch { 1 => "Full", 2 => "Custom", _ => "DriverOnly" };
        List<string> comps = mode == "Custom"
            ? boxes.Where(b => b.Box.IsChecked == true || b.C.LockedOn).Select(b => b.C.Id).ToList()
            : NvidiaDriverHelpers.DefaultComponentIds(laptop);
        if (mode == "Custom") comps = NvidiaDriverHelpers.EffectiveComponents(comps, laptop).ToList();
        return (mode, comps, clean.IsChecked == true);
    }

    private sealed record DriverPrepared(string? Exe, string? WorkDir, bool Cancelled, bool OfferFull, string Error);

    /// <summary>Progress dialog with Cancel: download, signature check, unpack. Closes before returning.</summary>
    private async Task<DriverPrepared> DownloadAndPrepareAsync(INvidiaDriverUpdateService svc, NvidiaDriverInfo latest, XamlRoot root, bool full, IReadOnlyCollection<string> components)
    {
        var text = new TextBlock { Text = L("Downloading NVIDIA driver {0}...", latest.Version), TextWrapping = TextWrapping.Wrap, FontSize = 13 };
        var bar = new ProgressBar { Minimum = 0, Maximum = 100, Height = 6, MinWidth = 380 };
        var dlg = NewDriverDialog(L("NVIDIA driver"), new StackPanel { Spacing = 12, Children = { text, bar } }, root);
        dlg.CloseButtonText = L("Cancel");

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(LifetimeToken);
        bool finished = false;
        await using var session = await DialogService.ShowProgressAsync(dlg);
        if (session == null) return new DriverPrepared(null, null, true, false, "");
        _ = session.Completion.ContinueWith(_ => { if (!finished) cts.Cancel(); }, TaskScheduler.Default);

        var progress = new Progress<(long Done, long Total)>(p =>
        {
            if (p.Total > 0) { bar.IsIndeterminate = false; bar.Value = Math.Min(100, p.Done * 100.0 / p.Total); }
            text.Text = L("Downloading NVIDIA driver {0}...", latest.Version) + "  " + (p.Done / 1048576) + (p.Total > 0 ? " / " + (p.Total / 1048576) : "") + " MB";
        });
        try
        {
            var exe = await svc.DownloadAsync(latest, progress, cts.Token);
            if (exe == null)
            {
                finished = true;
                return cts.IsCancellationRequested ? new DriverPrepared(null, null, true, false, "")
                    : new DriverPrepared(null, null, false, false, L("The download failed: {0}", L(svc.LastError)));
            }
            if (full) { finished = true; return new DriverPrepared(exe, Path.GetDirectoryName(exe), false, false, ""); }

            text.Text = L("Preparing the driver files...");
            bar.IsIndeterminate = true;
            var prep = await svc.PrepareComponentInstallAsync(exe, latest.Version, components, cts.Token);
            finished = true;
            if (prep.Ok) return new DriverPrepared(prep.ExePath, prep.WorkDir, false, false, "");
            return new DriverPrepared(null, null, false, prep.NeedFullInstaller, prep.Error);
        }
        catch (OperationCanceledException)
        {
            finished = true;
            return new DriverPrepared(null, null, true, false, "");
        }
        finally { finished = true; }
    }
}
