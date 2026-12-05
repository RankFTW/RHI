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

        var nameCombo = new ComboBox { MinWidth = 120, FontSize = 12 };
        nameCombo.Items.Add(Gyro4AllService.DefaultDllName);
        nameCombo.Items.Add(Gyro4AllService.AlternateDllName);
        nameCombo.SelectedIndex = card.Gyro4AllRecord != null
            && card.Gyro4AllRecord.DllName.Equals(Gyro4AllService.AlternateDllName, StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(nameCombo, L("Gyro4All DLL name"));
        ToolTipService.SetToolTip(nameCombo, L("The name Gyro4All is installed under. Use version.dll if winmm.dll doesn't load or is taken."));

        var installBtn = new Button { Padding = new Thickness(14, 0, 14, 0) };
        TabsTheme.Apply(installBtn, TabsTheme.BlueButton, height: 32, fontSize: 12);
        var uninstallBtn = new Button { Content = L("Uninstall"), Padding = new Thickness(14, 0, 14, 0) };
        TabsTheme.Apply(uninstallBtn, TabsTheme.DangerButton, height: 32, fontSize: 12);
        ToolTipService.SetToolTip(uninstallBtn, L("Deletes the DLL and the Gyro4All folder from the game folder, including its settings."));
        var folderBtn = new Button { Content = L("Open folder"), Padding = new Thickness(14, 0, 14, 0) };
        TabsTheme.Apply(folderBtn, TabsTheme.BlueButton, height: 32, fontSize: 12);
        ToolTipService.SetToolTip(folderBtn, L("Open the Gyro4All folder in the game folder (profiles and settings)."));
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

        var row1 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row1.Children.Add(nameCombo);
        row1.Children.Add(installBtn);
        row1.Children.Add(uninstallBtn);
        var row2 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row2.Children.Add(folderBtn);
        row2.Children.Add(gamesLink);
        var panel = new StackPanel { Spacing = 8, Width = width };
        panel.Children.Add(row1);
        panel.Children.Add(row2);
        panel.Children.Add(status);

        string DescriptionNow()
        {
            string state;
            var rec = card.Gyro4AllRecord;
            var block = vm.Gyro4AllBlockReason(card);
            if (rec == null) state = block ?? L("Not installed.");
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
            installBtn.Content = rec == null ? L("Install") : card.Gyro4AllUpdateAvailable ? L("Update") : L("Reinstall");
            ToolTipService.SetToolTip(installBtn, rec == null
                ? L("Download Gyro4All and install it into the game folder.")
                : L("Install the latest Gyro4All over the current files. Your Gyro4All settings are kept."));
            nameCombo.IsEnabled = rec == null && !busy;
            if (rec != null)
                nameCombo.SelectedIndex = rec.DllName.Equals(Gyro4AllService.AlternateDllName, StringComparison.OrdinalIgnoreCase) ? 1 : 0;
            // Dim only the button (the row and link stay usable); anti-cheat blocks installing, never uninstalling
            installBtn.IsEnabled = !busy && !(blocked && rec == null);
            installBtn.Opacity = installBtn.IsEnabled ? 1.0 : 0.5;
            uninstallBtn.IsEnabled = rec != null && !busy;
            uninstallBtn.Opacity = uninstallBtn.IsEnabled ? 1.0 : 0.5;
            folderBtn.IsEnabled = rec != null;
            folderBtn.Opacity = folderBtn.IsEnabled ? 1.0 : 0.5;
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

        installBtn.Click += async (s, e) =>
        {
            var dll = nameCombo.SelectedIndex == 1 ? Gyro4AllService.AlternateDllName : Gyro4AllService.DefaultDllName;
            if (card.Gyro4AllRecord != null) dll = card.Gyro4AllRecord.DllName;
            bool wasInstalled = card.Gyro4AllRecord != null;
            await RunAsync(() => vm.InstallGyro4AllAsync(card, dll), wasInstalled ? L("Gyro4All updated.") : L("Gyro4All installed."));
        };
        uninstallBtn.Click += async (s, e) =>
            await RunAsync(() => vm.UninstallGyro4AllAsync(card), L("Gyro4All removed."));
        folderBtn.Click += (s, e) =>
        {
            try
            {
                var rec = card.Gyro4AllRecord;
                if (rec == null) return;
                var dir = FileHelper.SafeCombine(rec.InstallPath, Gyro4AllService.FolderName);
                if (dir == null || !Directory.Exists(dir)) { ShowStatus(L("The Gyro4All folder doesn't exist yet.")); return; }
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                CrashReporter.Log($"[DetailLayoutHost.GameSettings.Controller] Open Gyro4All folder failed — {ex.Message}");
                ShowStatus(ex.Message);
            }
        };

        static TextBlock? FindDescription(Grid? row)
            => row != null && row.Children.Count > 0 && row.Children[0] is StackPanel sp && sp.Children.Count > 1
                ? sp.Children[1] as TextBlock : null;
        void DispatcherQueue_TryEnqueue(Action a) => _window.DispatcherQueue.TryEnqueue(() => a());
    }
}
