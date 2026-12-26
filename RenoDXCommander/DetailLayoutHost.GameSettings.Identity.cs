// DetailLayoutHost.GameSettings.Identity.cs — game settings ⚙ rows that came from Game Overrides (v2.9.6; the section
// was removed in 2.9.6.3): Game name, Bitness and Graphics API at the top, Reset at the bottom. The logic is in
// DetailPanelBuilder.Overrides.GameShared.cs / ApiShared.cs.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

internal sealed partial class DetailLayoutHost
{
    private void AddIdentityRows(StackPanel rows, GameCardViewModel card)
    {
        var dp = _window.DetailPanelBuilderInstance;
        string name = card.GameName;
        var status = new TextBlock
        {
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Foreground = TabsTheme.B(TabsTheme.TextSecondary),
            Visibility = Visibility.Collapsed,
        };
        void Status(string text) { status.Text = text; status.Visibility = Visibility.Visible; }

        // ── Game name: box + Reset ──
        var nameBox = new TextBox { Text = name, FontSize = 12, Width = 280 };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(nameBox, L("Game name"));
        void SaveName()
        {
            var newName = nameBox.Text?.Trim() ?? "";
            if (newName.Length == 0) { nameBox.Text = name; return; }
            if (dp.RenameGameTo(name, newName, card.Source))
            {
                name = newName;
                Status(L("Renamed to {0}. Its settings came along.", newName));
            }
        }
        nameBox.KeyDown += (s, e) => { if (e.Key == Windows.System.VirtualKey.Enter) { e.Handled = true; SaveName(); } };
        nameBox.LostFocus += (s, e) => SaveName();
        var resetNameBtn = new Button { Content = L("Reset"), Padding = new Thickness(14, 0, 14, 0) };
        TabsTheme.Apply(resetNameBtn, TabsTheme.IconButton, height: 32, fontSize: 12);
        ToolTipService.SetToolTip(resetNameBtn, L("Back to the name the store detected"));
        resetNameBtn.Click += (s, e) =>
        {
            var original = dp.GetOriginalGameName(name);
            nameBox.Text = original;
            if (dp.RenameGameTo(name, original, card.Source))
            {
                name = original;
                Status(L("Back to {0}.", original));
            }
        };
        var nameRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        nameRow.Children.Add(nameBox);
        nameRow.Children.Add(resetNameBtn);
        AddGameSettingRow(rows, L("Game name"),
            L("The name RHI shows and uses for this game (its settings move with it). Press Enter to rename; Reset goes back to the store's name."),
            nameRow);

        // ── Bitness ──
        // Items are values ("Auto" is saved / compared in English): shown translated, picked by index
        var bitness = new ComboBox
        {
            ItemsSource = DetailPanelBuilder.BitnessItems.Select(v => L(v)).ToList(),
            SelectedIndex = Array.IndexOf(DetailPanelBuilder.BitnessItems, dp.GetBitnessDisplay(card)),
            MinWidth = 140,
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(bitness, L("Bitness"));
        bitness.SelectionChanged += async (s, e) =>
        {
            try
            {
                if (bitness.SelectedIndex < 0 || DetailPanelBuilder.BitnessItems[bitness.SelectedIndex] is not { } sel
                    || sel == dp.GetBitnessDisplay(card)) return;
                bitness.IsEnabled = false;
                var change = await DetailPanelBuilder.CheckGraphicsOverridesAsync(card.InstallPath,
                    bitness: sel, savedBitness: dp.GetBitnessDisplay(card));
                if (change.Blocked)
                {
                    bitness.SelectedIndex = Array.IndexOf(DetailPanelBuilder.BitnessItems, dp.GetBitnessDisplay(card));
                    Status(AuxInstallService.BridgeReShadeMessage);
                    return;
                }
                bool removed = dp.ApplyBitnessOverride(card, name, sel, rebuildNow: false, out var error);
                if (error != null)
                {
                    bitness.SelectedIndex = Array.IndexOf(DetailPanelBuilder.BitnessItems, dp.GetBitnessDisplay(card));
                    Status(error);
                    return;
                }
                Status(removed
                    ? L("Bitness set to {0}. The game's bitness changed, so its components were uninstalled: install them again.", L(sel))
                    : L("Bitness set to {0}.", L(sel)));
            }
            catch (Exception ex) { CrashReporter.Log($"[DetailLayoutHost.GameSettings] Bitness for '{name}' — {ex.Message}"); }
            finally { bitness.IsEnabled = true; }
        };
        AddGameSettingRow(rows, L("Bitness"),
            L("Auto uses the bitness RHI detected from the game's exe. Changing it when it changes the game's bitness uninstalls every component in this game."),
            bitness);

        // ── Graphics API ──
        var api = new ComboBox
        {
            ItemsSource = DetailPanelBuilder.ApiItems.Select(v => L(v)).ToList(),
            SelectedIndex = Array.IndexOf(DetailPanelBuilder.ApiItems, dp.GetApiDisplay(card)),
            MinWidth = 140,
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(api, L("Graphics API"));
        api.SelectionChanged += async (s, e) =>
        {
            try
            {
                if (api.SelectedIndex < 0 || DetailPanelBuilder.ApiItems[api.SelectedIndex] is not { } sel
                    || sel == dp.GetApiDisplay(card)) return;
                api.IsEnabled = false;
                var (removed, error) = await dp.PickApiOverrideAsync(card, name, sel);
                if (error != null)
                {
                    api.SelectedIndex = Array.IndexOf(DetailPanelBuilder.ApiItems, dp.GetApiDisplay(card));
                    Status(error);
                    return;
                }
                Status(removed
                    ? L("Graphics API set to {0}. ReShade was removed because the game moved between DirectX and Vulkan: install it again.", L(sel))
                    : L("Graphics API set to {0}.", L(sel)));
            }
            catch (Exception ex) { CrashReporter.Log($"[DetailLayoutHost.GameSettings] Graphics API for '{name}' — {ex.Message}"); }
            finally { api.IsEnabled = true; }
        };
        AddGameSettingRow(rows, L("Graphics API"),
            L("The graphics API RHI treats this game as using. Auto uses the detected one. Switching between DirectX and Vulkan removes the ReShade install of the other kind."),
            api);
        rows.Children.Add(status);
    }

    /// <summary>Reset (DetailPanelBuilder.ResetGameSettingsAsync). Two clicks: the first asks.</summary>
    private void AddResetRow(StackPanel rows, GameCardViewModel card)
    {
        var dp = _window.DetailPanelBuilderInstance;
        var btn = new Button { Content = L("Reset"), Padding = new Thickness(14, 0, 14, 0) };
        TabsTheme.Apply(btn, TabsTheme.DangerButton, height: 32, fontSize: 12);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(btn, L("Reset this game's settings"));
        bool armed = false;
        btn.Click += async (s, e) =>
        {
            try
            {
                if (!armed)
                {
                    armed = true;
                    btn.Content = L("Click again to reset");
                    return;
                }
                armed = false;
                btn.IsEnabled = false;
                btn.Content = L("Resetting...");
                if (await dp.ResetGameSettingsAsync(card) is { } error)
                {
                    btn.Content = L("Reset");
                    btn.IsEnabled = true;
                    _window.ShowStatusBarMessage(error, TimeSpan.FromSeconds(10));
                    return;
                }
                btn.Content = L("Reset done");
            }
            catch (Exception ex)
            {
                btn.Content = L("Reset");
                btn.IsEnabled = true;
                CrashReporter.Log($"[DetailLayoutHost.GameSettings] Reset for '{card.GameName}' — {ex.Message}");
            }
        };
        AddGameSettingRow(rows, L("Reset this game's settings"),
            L("Puts this game's per-game settings back to their defaults: name, bitness, Graphics API, ReShade channel, shaders and addons, DLL names, "
            + "launch options, update inclusion, DXVK, DLSS presets, display modes and the overlay. Click twice."),
            btn);
    }
}
