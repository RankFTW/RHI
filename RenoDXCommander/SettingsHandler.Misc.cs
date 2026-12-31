// SettingsHandler.Misc.cs — Settings › Miscellaneous page (under MODS): default Anti-Deadzone stick settings
// and future per-game mod defaults. Built in C# (XAML constraint: no new controls in MainWindow.xaml).

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public partial class SettingsHandler
{
    private AntiDeadzoneEditor? _antiDeadzoneDefaultsEditor;

    private void BuildMiscSettingsContent(StackPanel pagePanel)
    {
        var card = new Border { Style = FindStyle("SettingsCardStyle") };
        PolishCardContainer(card);
        var body = new StackPanel { Spacing = 12 };
        card.Child = body;

        body.Children.Add(MakeCardHead(
            AntiDeadzoneService.Name,
            L("Default stick settings applied automatically whenever you install Anti-Deadzone into a game (including via Tune Presets). Because Anti-Deadzone is a per-game DLL, it is only installed where you choose.")));

        _antiDeadzoneDefaultsEditor = new AntiDeadzoneEditor(
            ViewModel.Settings.GetDefaultAntiDeadzoneSettings(),
            folder: null,
            onChanged: OnAntiDeadzoneDefaultsChanged,
            showEnabledToggle: false);
        _antiDeadzoneDefaultsEditor.Body.MaxWidth = 460;
        _antiDeadzoneDefaultsEditor.Body.HorizontalAlignment = HorizontalAlignment.Left;
        body.Children.Add(_antiDeadzoneDefaultsEditor.Body);

        var applyAll = MakeCustomFoldersButton(
            L("Apply to all installed games"),
            primary: true,
            L("Writes these default stick settings into RHI.AntiDeadzone.ini for every game that already has Anti-Deadzone installed, keeping each game's DLL name and Enabled state. Skips hidden games and games that are running."));
        applyAll.HorizontalAlignment = HorizontalAlignment.Left;
        applyAll.Click += async (_, _) =>
        {
            applyAll.IsEnabled = false;
            try { await WriteAntiDeadzoneDefaultsToAllAsync(); }
            catch (Exception ex) { CrashReporter.Log($"[SettingsHandler.WriteAntiDeadzoneDefaultsToAll] Unhandled error — {ex.Message}"); }
            finally { applyAll.IsEnabled = true; }
        };
        body.Children.Add(applyAll);

        pagePanel.Children.Add(card);
    }

    internal void RefreshMiscSettingsCard()
    {
        _antiDeadzoneDefaultsEditor?.SetValue(ViewModel.Settings.GetDefaultAntiDeadzoneSettings());
    }

    private void OnAntiDeadzoneDefaultsChanged(StickSettings next)
    {
        ViewModel.Settings.SetDefaultAntiDeadzoneSettings(next);
        ViewModel.SaveSettingsPublic();
        CrashReporter.Log($"[SettingsHandler.AntiDeadzoneDefaults] Saved: shape={next.Shape}, L={next.Left:0.##}/{next.LeftBuffer:0.##}, R={next.Right:0.##}/{next.RightBuffer:0.##}");
    }

    private async Task WriteAntiDeadzoneDefaultsToAllAsync()
    {
        var (written, skipped) = await ViewModel.WriteAntiDeadzoneDefaultsToAllAsync();
        string message = written == 0 && skipped == 0
            ? L("No game has Anti-Deadzone installed yet.")
            : (written == 1
                ? L("Anti-Deadzone defaults applied to {0} game.", written)
                : L("Anti-Deadzone defaults applied to {0} games.", written))
              + (skipped > 0 ? " " + L("{0} skipped (running, or RHI.AntiDeadzone.ini couldn't be written).", skipped) : "");
        await DialogService.ShowSafeAsync(new ContentDialog
        {
            Title = AntiDeadzoneService.Name,
            Content = message,
            CloseButtonText = L("OK"),
            XamlRoot = _window.Content.XamlRoot,
            RequestedTheme = ElementTheme.Dark,
        });
    }
}
