using System.IO;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public partial class DetailPanelBuilder
{
    private void BuildControllerRow(GameCardViewModel card, StackPanel body, bool gyro)
    {
        string id = gyro ? ExtraIds.Gyro : ExtraIds.AntiDeadzone;
        string name = ExtraLabel(id);
        bool installed = gyro ? card.IsGyro4AllInstalled : card.AntiDeadzoneDll != null;
        string tip = gyro ? L("Aim with your controller's motion sensors in supported games.")
            : L("Reduce the movement needed to register a stick input. Set each stick separately in the cog or RHI Overlay.");
        var row = new Grid { ColumnSpacing = 8 };
        foreach (double width in new[] { 120d, 80, 36, PanelColW(1, 0, 350, _window.ExtrasContainer.ActualWidth), 36, 36 })
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(width) });
        void Put(int col, FrameworkElement element, string tooltip)
        {
            Grid.SetColumn(element, col);
            element.VerticalAlignment = VerticalAlignment.Center;
            ToolTipService.SetToolTip(element, tooltip);
            row.Children.Add(element);
        }
        Put(0, new TextBlock { Text = name, FontSize = 12, Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush) }, tip);
        string status = gyro && card.Gyro4AllUpdateAvailable ? L("Update available") : installed ? L("Installed") : L("Ready");
        Put(1, new TextBlock { Text = status, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center,
            Foreground = UIFactory.GetBrush(installed ? "#5ECB7D" : "#A0AABB") },
            (gyro ? card.Gyro4AllRecord?.DllName : card.AntiDeadzoneDll) ?? status);
        var info = CogDialog.StyledButton(L("Info"), CogButtonKind.Primary, compact: true);
        info.Width = 36;
        info.Height = 32;
        info.FontSize = 11;
        info.Padding = new Thickness(6, 2, 6, 2);
        info.Click += (_, _) => _ = Windows.System.Launcher.LaunchUriAsync(new Uri(gyro ? Gyro4AllService.GamesUrl :
            "https://github.com/RicardoMercy/Anti-Deadzone-Manager"));
        Put(2, info, gyro ? L("Supported games") : "RicardoMercy · Anti-Deadzone Manager");
        var action = CogDialog.StyledButton(installed ? (gyro && card.Gyro4AllUpdateAvailable ? L("Update") : L("Settings"))
            : L("Install") + " " + name, CogButtonKind.Primary);
        action.HorizontalAlignment = HorizontalAlignment.Stretch;
        action.Height = 32;
        var cog = CogDialog.MakeCogButton(name);
        bool blocked = !installed && (card.IsDxvkBlacklisted || string.IsNullOrWhiteSpace(card.InstallPath)
            || XboxPaths.IsWindowsApps(card.InstallPath));
        action.IsEnabled = !blocked;
        Put(3, action, blocked ? L("Not available here") : tip);
        Put(4, cog, name);
        var remove = CogDialog.StyledButton("✕", CogButtonKind.Danger, compact: true);
        remove.Width = 36;
        remove.Padding = new Thickness(0);
        remove.IsEnabled = installed;
        remove.Opacity = installed ? 1 : 0;
        Put(5, remove, gyro ? L("Deletes the DLL and the Gyro4All folder from the game folder, including its settings.") : L("Uninstall"));
        body.Children.Add(row);

        async Task OpenAsync()
        {
            var dialog = new CogDialog(name, _window.Content.XamlRoot);
            if (gyro)
            {
                dialog.AddSection(name);
                Layout.AddGyro4AllRow(dialog.Body, card);
            }
            else
            {
                var dir = card.InstallPath ?? "";
                dialog.AddIntro(L("For offline games only. Increase anti-deadzone until small movements register. Raise the buffer if the stick drifts."));
                dialog.AddNote(L("Use the XInput DLL the game loads, dinput8.dll for DirectInput games, or version.dll for Windows.Gaming.Input and native DualSense / DualShock 4 games (USB & Bluetooth). Close the game before installing or removing."));
                var profile = await Task.Run(() => AntiDeadzoneService.Read(dir));
                string dll = profile?.Dll ?? (blocked ? AntiDeadzoneService.Names[0] : await Task.Run(() => AntiDeadzoneService.Suggest(dir)));
                var selector = CogDialog.MakeCombo(AntiDeadzoneService.Names, Array.IndexOf(AntiDeadzoneService.Names, dll), profile == null);
                dialog.AddRow(L("DLL name"), selector);
                dialog.AddSection(L("Controller"));
                var editor = new AntiDeadzoneEditor(profile?.Settings ?? _window.ViewModel.Settings.GetDefaultAntiDeadzoneSettings(), profile == null ? null : dir);
                dialog.Body.Children.Add(editor.Body);
                if (profile == null)
                {
                    if (blocked) dialog.AddWarning(card.IsDxvkBlacklisted ? L("Anti-cheat game") : L("Not available here"));
                    else dialog.UseApplyButton(L("Install"));
                }
                dialog.AddNote("Anti-Deadzone Manager · © 2026 RicardoMercy · MIT");
                AddHideExtraSection(dialog, id);
                if (await dialog.ShowAsync() == ContentDialogResult.Primary && profile == null && !blocked)
                {
                    var problem = await _window.ViewModel.ChangeAntiDeadzoneAsync(card, (string)selector.SelectedItem, editor.Value);
                    if (problem != null) await ShowErrorAsync(problem);
                }
                RequestExtrasRebuild(card);
                return;
            }
            AddHideExtraSection(dialog, id);
            await dialog.ShowAsync();
            RequestExtrasRebuild(card);
        }

        Task ShowErrorAsync(string message) => DialogService.ShowSafeAsync(new ContentDialog
        {
            Title = name, Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
            CloseButtonText = L("OK"), XamlRoot = _window.Content.XamlRoot, RequestedTheme = ElementTheme.Dark,
        });

        async Task RunAsync(bool uninstall)
        {
            row.IsHitTestVisible = false;
            try
            {
                if (!uninstall) { await OpenAsync(); return; }
                var error = gyro ? await _window.ViewModel.UninstallGyro4AllAsync(card)
                    : await _window.ViewModel.ChangeAntiDeadzoneAsync(card, remove: true);
                if (error != null) await ShowErrorAsync(error);
                if (gyro && ReferenceEquals(_window.ViewModel.SelectedGame, card))
                {
                    UpdateGyro4AllBadge(_window, card);
                    Layout.RefreshHeader();
                    _window.ViewModel.NotifyUpdateButtonChanged();
                }
                RequestExtrasRebuild(card);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
            {
                CrashReporter.Log($"[BuildControllerRow] {name}: {ex.Message}");
                await ShowErrorAsync(ex.Message);
            }
            finally { row.IsHitTestVisible = true; }
        }
        action.Click += (_, _) => UIFactory.Safe(() => RunAsync(false));
        cog.Click += (_, _) => UIFactory.Safe(() => RunAsync(false));
        remove.Click += (_, _) => UIFactory.Safe(() => RunAsync(true));
    }
}
