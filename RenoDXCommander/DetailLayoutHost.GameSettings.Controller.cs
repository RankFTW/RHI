// DetailLayoutHost.GameSettings.Controller.cs -- Game settings › Controller: Gyro4All (native gyro aiming mod).
using System.ComponentModel;
using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

internal sealed partial class DetailLayoutHost
{
    /// <summary>
    /// Gyro4All install row: DLL name (winmm.dll or version.dll), Install / Update, Uninstall, Open folder and a link
    /// to the supported games. The DLL name can only change while the mod isn't installed.
    /// </summary>
    private void AddGyro4AllRow(StackPanel rows, GameCardViewModel card)
    {
        var vm = _window.ViewModel;
        const double width = 330;
        Grid? descRow = null;

        // State read from the game folder (RefreshDiskAsync): a hand-installed copy, the log, an ASI loader
        Gyro4AllManualInstall? manual = null;
        bool comboInit = true;

        var nameCombo = new ComboBox { MinWidth = 120, FontSize = 12 };
        ComboBoxItem? asiItem = null;
        foreach (var n in Gyro4AllService.InstallNames)
        {
            var item = new ComboBoxItem { Content = n };
            if (n == Gyro4AllService.AsiName)
            {
                asiItem = item;
                ToolTipService.SetToolTip(item, L("Loaded by an ASI loader in the game folder (install ASI Loader from Extras). Use it when both DLL names are taken or don't load."));
            }
            nameCombo.Items.Add(item);
        }
        int IndexOfName(string? name)
            => Math.Max(0, Array.FindIndex(Gyro4AllService.InstallNames, n => n.Equals(name, StringComparison.OrdinalIgnoreCase)));
        nameCombo.SelectedIndex = IndexOfName(card.Gyro4AllRecord?.DllName);
        comboInit = false;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(nameCombo, L("Gyro4All DLL name"));
        ToolTipService.SetToolTip(nameCombo, L("The name Gyro4All loads under. Use version.dll if winmm.dll doesn't load or is taken, or gyro4all.asi with an ASI loader. Changing it moves an installed copy (restart the game)."));

        var installBtn = new Button { Padding = new Thickness(14, 0, 14, 0) };
        TabsTheme.Apply(installBtn, TabsTheme.BlueButton, height: 32, fontSize: 12);
        var uninstallBtn = new Button { Content = L("Uninstall"), Padding = new Thickness(14, 0, 14, 0) };
        TabsTheme.Apply(uninstallBtn, TabsTheme.DangerButton, height: 32, fontSize: 12);
        ToolTipService.SetToolTip(uninstallBtn, L("Deletes the DLL and the Gyro4All folder from the game folder, including its settings."));
        var gamesLink = new HyperlinkButton
        {
            Content = L("Supported games"),
            NavigateUri = new Uri(Gyro4AllService.GamesUrl),
            FontSize = 12,
            Padding = new Thickness(4, 0, 4, 0),
        };
        ToolTipService.SetToolTip(gamesLink, L("Open the list of games Gyro4All supports."));

        var status = new TextBlock
        {
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Foreground = TabsTheme.B(TabsTheme.TextSecondary),
            Visibility = Visibility.Collapsed,
        };

        // The game's own old Visual C++ runtime (GyroLib crashes with it, Gyro4All turns gyro off): offer the rename
        var runtimeText = new TextBlock
        {
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Foreground = TabsTheme.B(TabsTheme.TextSecondary),
        };
        var renameBtn = new Button { Content = L("Rename them"), Padding = new Thickness(14, 0, 14, 0) };
        TabsTheme.Apply(renameBtn, TabsTheme.BlueButton, height: 32, fontSize: 12);
        ToolTipService.SetToolTip(renameBtn, L("Renames the game's old Visual C++ files so Windows' newer ones load. Uninstalling Gyro4All puts them back."));
        var redistLink = new HyperlinkButton
        {
            Content = L("Download Visual C++ Redistributable"),
            NavigateUri = new Uri("https://aka.ms/vs/17/release/vc_redist.x64.exe"),
            FontSize = 12,
            Padding = new Thickness(4, 0, 4, 0),
        };
        var runtimeButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        runtimeButtons.Children.Add(renameBtn);
        runtimeButtons.Children.Add(redistLink);
        var runtimePanel = new StackPanel { Spacing = 6, Visibility = Visibility.Collapsed };
        runtimePanel.Children.Add(runtimeText);
        runtimePanel.Children.Add(runtimeButtons);

        var row1 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row1.Children.Add(nameCombo);
        row1.Children.Add(installBtn);
        row1.Children.Add(uninstallBtn);
        var row2 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row2.Children.Add(gamesLink);
        // Did it load last session (Gyro4All.log), and this game's line in Gyro4All's own games list
        TextBlock InfoText() => new()
        {
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Foreground = TabsTheme.B(TabsTheme.TextSecondary),
            Visibility = Visibility.Collapsed,
        };
        var logInfo = InfoText();
        var gamesInfo = InfoText();

        var panel = new StackPanel { Spacing = 8, Width = width };
        panel.Children.Add(row1);
        panel.Children.Add(row2);
        panel.Children.Add(status);
        panel.Children.Add(logInfo);
        panel.Children.Add(runtimePanel);
        panel.Children.Add(gamesInfo);

        async Task RefreshGamesInfoAsync()
        {
            try
            {
                var list = await vm.Gyro4AllSvc.GetGamesListAsync();
                if (list.Count == 0) return; // couldn't load: say nothing
                var entry = Gyro4AllService.FindGame(list, card.GameName);
                if (entry == null)
                    gamesInfo.Text = L("Not on Gyro4All's games list. Many games still work, especially Unreal Engine ones: if the camera doesn't follow the gyro, Gyro4All says so on screen.");
                else
                {
                    var parts = new[] { entry.Engine, entry.Arch }.Where(p => !string.IsNullOrEmpty(p));
                    var text = L("Gyro4All's games list: {0}", entry.Status);
                    if (parts.Any()) text += " (" + string.Join(", ", parts) + ")";
                    if (!string.IsNullOrEmpty(entry.Notes)) text += "\n" + L("What to know: {0}", entry.Notes);
                    gamesInfo.Text = text;
                }
                gamesInfo.Visibility = Visibility.Visible;
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException)
            {
                CrashReporter.Log($"[DetailLayoutHost.GameSettings.Controller] Gyro4All games list failed — {ex.Message}");
            }
        }

        async Task RefreshDiskAsync()
        {
            try
            {
                var disk = await vm.ReadGyro4AllDiskStateAsync(card);
                manual = disk.Manual;
                if (asiItem != null)
                    asiItem.IsEnabled = disk.HasAsiLoader
                        || card.Gyro4AllRecord?.DllName.Equals(Gyro4AllService.AsiName, StringComparison.OrdinalIgnoreCase) == true;
                if (card.Gyro4AllRecord == null && manual != null)
                {
                    comboInit = true;
                    nameCombo.SelectedIndex = IndexOfName(manual.DllName);
                    comboInit = false;
                }

                // Log: the mod rewrites it every session, so no log = it never loaded under this name
                if (card.Gyro4AllRecord is { } rec && disk.Log is { } log)
                {
                    var other = rec.DllName.Equals(Gyro4AllService.DefaultDllName, StringComparison.OrdinalIgnoreCase)
                        ? Gyro4AllService.AlternateDllName : Gyro4AllService.DefaultDllName;
                    logInfo.Text = log.LastWriteLocal is { } t
                        ? L("Gyro4All last ran {0}.", t.ToString("g"))
                        : L("Gyro4All hasn't run yet. If the game has started since installing and nothing happened, Gyro4All didn't load: pick {0} above.", other);
                    logInfo.Visibility = Visibility.Visible;
                }
                else logInfo.Visibility = Visibility.Collapsed;
                UpdateState();

                var rt = disk.Runtimes;
                if (rt == null || rt.Old.Count == 0) { runtimePanel.Visibility = Visibility.Collapsed; return; }
                var files = string.Join(", ", rt.Old.Select(o => $"{o.Name} {o.Version}"));
                bool x86 = card.Is32Bit;
                redistLink.NavigateUri = new Uri(x86 ? "https://aka.ms/vs/17/release/vc_redist.x86.exe"
                                                     : "https://aka.ms/vs/17/release/vc_redist.x64.exe");
                if (rt.SystemOk)
                {
                    runtimeText.Text = L("This game ships an old Visual C++ runtime ({0}), so Gyro4All turns gyro off to avoid a crash. Renaming these files makes the game use Windows' newer copies.", files);
                    renameBtn.Visibility = Visibility.Visible;
                    redistLink.Visibility = Visibility.Collapsed;
                }
                else
                {
                    runtimeText.Text = L("This game ships an old Visual C++ runtime ({0}), so Gyro4All turns gyro off to avoid a crash. Windows' own copy is missing or too old too: install the latest Visual C++ Redistributable, then RHI can rename the game's files.", files);
                    renameBtn.Visibility = Visibility.Collapsed;
                    redistLink.Visibility = Visibility.Visible;
                }
                runtimePanel.Visibility = Visibility.Visible;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                CrashReporter.Log($"[DetailLayoutHost.GameSettings.Controller] Gyro4All runtime check failed — {ex.Message}");
                runtimePanel.Visibility = Visibility.Collapsed;
            }
        }

        string DescriptionNow()
        {
            string state;
            var rec = card.Gyro4AllRecord;
            var block = vm.Gyro4AllBlockReason(card);
            if (rec == null && manual != null)
                state = L("Gyro4All {0} was installed by hand (as {1}). Manage with RHI to update and uninstall it here.", manual.Version, manual.DllName);
            else if (rec == null) state = block ?? L("Not installed.");
            else if (card.Gyro4AllUpdateAvailable)
                state = L("Installed v{0}, update available v{1}.", rec.InstalledVersion, card.Gyro4AllLatestVersion ?? "?");
            else state = L("Installed v{0}.", rec.InstalledVersion);
            return L("Native gyro aiming: the controller's gyro turns the game's own camera, alongside the sticks. Offline single-player games only. In game, F10 or Start + Select opens its settings.") + " " + state;
        }

        void UpdateState()
        {
            var rec = card.Gyro4AllRecord;
            bool busy = card.Gyro4AllIsInstalling;
            bool blocked = vm.Gyro4AllBlockReason(card) != null;
            bool adopt = rec == null && manual != null;
            installBtn.Content = adopt ? L("Manage with RHI") : rec == null ? L("Install") : card.Gyro4AllUpdateAvailable ? L("Update") : L("Reinstall");
            ToolTipService.SetToolTip(installBtn, adopt
                ? L("Let RHI manage the Gyro4All copy already in the game folder. No files change; RHI then updates and uninstalls it.")
                : rec == null
                ? L("Download Gyro4All and install it into the game folder.")
                : L("Install the latest Gyro4All over the current files. Your Gyro4All settings are kept."));
            // The name can change before installing and on RHI's copy (moved); a hand-installed copy keeps its name
            nameCombo.IsEnabled = !busy && !adopt;
            if (rec != null)
            {
                comboInit = true;
                nameCombo.SelectedIndex = IndexOfName(rec.DllName);
                comboInit = false;
            }
            // Dim only the button (the row and link stay usable); anti-cheat blocks installing, never uninstalling
            installBtn.IsEnabled = !busy && !(blocked && rec == null);
            installBtn.Opacity = installBtn.IsEnabled ? 1.0 : 0.5;
            uninstallBtn.IsEnabled = rec != null && !busy;
            uninstallBtn.Opacity = uninstallBtn.IsEnabled ? 1.0 : 0.5;
            if (rows.Children.Count > 0 && FindDescription(descRow) is { } d) d.Text = DescriptionNow();
        }

        void ShowStatus(string? text)
        {
            status.Text = text ?? "";
            status.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        }

        AddGameSettingRow(rows, "Gyro4All", DescriptionNow(), panel);
        descRow = rows.Children[^1] as Grid;
        UpdateState();
        _ = RefreshDiskAsync();
        _ = RefreshGamesInfoAsync();

        // Progress messages from the install, only while this row is on screen
        PropertyChangedEventHandler onChanged = (s, e) =>
        {
            if (e.PropertyName == nameof(GameCardViewModel.Gyro4AllActionMessage))
                DispatcherQueue_TryEnqueue(() => { if (card.Gyro4AllIsInstalling) ShowStatus(card.Gyro4AllActionMessage); });
        };
        card.PropertyChanged += onChanged;
        panel.Unloaded += (s, e) => card.PropertyChanged -= onChanged;

        async Task RunAsync(Func<Task<string?>> work, string doneText)
        {
            try
            {
                ShowStatus(null);
                UpdateState();
                var error = await work();
                UpdateState();
                ShowStatus(error ?? doneText);
                await RefreshDiskAsync();
                DetailPanelBuilder.UpdateGyro4AllBadge(_window, card); // Classic header
                RefreshHeader();                                       // Tabs / Spotlight header
                _window.ViewModel.NotifyUpdateButtonChanged();
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
            {
                CrashReporter.Log($"[DetailLayoutHost.GameSettings.Controller] Gyro4All action failed — {ex.Message}");
                ShowStatus(ex.Message);
                UpdateState();
            }
        }

        installBtn.Click += (s, e) => UIFactory.Safe(async () => {
            if (card.Gyro4AllRecord == null && manual != null)
            {
                await RunAsync(() => vm.AdoptGyro4AllAsync(card), L("RHI now manages this Gyro4All copy."));
                return;
            }
            var dll = Gyro4AllService.InstallNames[Math.Max(0, nameCombo.SelectedIndex)];
            if (card.Gyro4AllRecord != null) dll = card.Gyro4AllRecord.DllName;
            bool wasInstalled = card.Gyro4AllRecord != null;
            await RunAsync(() => vm.InstallGyro4AllAsync(card, dll), wasInstalled ? L("Gyro4All updated.") : L("Gyro4All installed."));
        });
        nameCombo.SelectionChanged += (s, e) => UIFactory.Safe(async () => {
            if (comboInit || nameCombo.SelectedIndex < 0) return;
            var newName = Gyro4AllService.InstallNames[nameCombo.SelectedIndex];
            // Before installing it's only the choice; RHI's installed copy is moved to the new name
            if (card.Gyro4AllRecord is not { } rec || rec.DllName.Equals(newName, StringComparison.OrdinalIgnoreCase)) return;
            await RunAsync(() => vm.SwitchGyro4AllNameAsync(card, newName), L("Gyro4All now loads as {0}. Restart the game.", newName));
        });
        uninstallBtn.Click += (s, e) => UIFactory.Safe(async () => await RunAsync(() => vm.UninstallGyro4AllAsync(card), L("Gyro4All removed.")));
        renameBtn.Click += (s, e) => UIFactory.Safe(async () => {
            renameBtn.IsEnabled = false;
            await RunAsync(() => vm.RenameGyro4AllRuntimesAsync(card), L("Renamed. Restart the game to use gyro."));
            renameBtn.IsEnabled = true;
        });
        static TextBlock? FindDescription(Grid? row)
            => row != null && row.Children.Count > 0 && row.Children[0] is StackPanel sp && sp.Children.Count > 1
                ? sp.Children[1] as TextBlock : null;
        void DispatcherQueue_TryEnqueue(Action a) => _window.DispatcherQueue.TryEnqueue(() => a());
    }
}
