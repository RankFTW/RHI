// SettingsHandler.Luma.cs -- "Luma" card at the end of Settings › ReShade, RenoDX & Luma (beside RenoDX; its peak brightness is shared), for standalone Luma builds
// (docs/luma-standalone-plan.md): Install ReShade with Luma (Settings.LumaInstallsReShade) and Luma's menu key
// ([Luma] OverlayKey in Luma.toml, Settings.LumaMenuKey, 0 = Luma's default Insert) + "Write key to all Luma games".
// Shown with FeatureFlags.LumaStandalone, or once a game has standalone Luma. Built in C# (XAML constraint).

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public partial class SettingsHandler
{
    private Border? _lumaCard;
    private ComboBox? _lumaRepoCombo;
    private TextBox? _lumaKeyBox;
    private ComboBox? _lumaReShadeCombo;
    private bool _lumaCardFailed;

    private static string LumaRepoTip => L(
        "Choose which GitHub repository RHI downloads Luma Framework builds and checks for updates from.\n\n"
        + "Official (Filoppi/Luma-Framework) is the standard release repository. "
        + "Izueh (Izueh/Luma-Framework) uses Izueh's experimental fork builds (including standalone Luma).");

    private static string LumaKeyTip => L(
        "The key that opens Luma's own menu in game, for Luma builds that run without ReShade. "
        + "Click the box and press a key; Backspace or the ↺ button sets it back to Luma's default (Insert).\n\n"
        + "RHI writes it into Luma.toml when it installs Luma. Insert is also OptiScaler's and RTX Encore's menu key, "
        + "so pick another key if a game has one of those.");

    private static string LumaReShadeTip => L(
        "Newer Luma builds are dxgi.dll themselves and run without ReShade. With this on, RHI also installs ReShade "
        + "beside Luma (as ReShade64.dll or ReShade32.dll, which Luma loads), so ReShade effects and add-ons such as "
        + "RenoDX and ReLimiter work in that game. Off installs Luma alone; a ReShade RHI already installed in the "
        + "game is always kept and moved beside Luma.");

    private static string LumaKeyText(int vk) =>
        vk <= 0 ? L("Default (Insert)") : HotkeyManager.FormatHotkeyDisplay($"{vk},0,0,0");

    private void EnsureLumaSettingsCard()
    {
        if (_lumaCard != null)
        {
            _lumaCard.Visibility = Visibility.Visible;
            if (_lumaRepoCombo != null)
                _lumaRepoCombo.SelectedIndex = string.Equals(ViewModel.Settings.LumaRepo, LumaSource.IzuehRepo, StringComparison.OrdinalIgnoreCase) ? 1 : 0;
            if (_lumaKeyBox != null) _lumaKeyBox.Text = LumaKeyText(ViewModel.Settings.LumaMenuKey);
            if (_lumaReShadeCombo != null) _lumaReShadeCombo.SelectedIndex = ViewModel.Settings.LumaInstallsReShade ? 1 : 0;
            return;
        }
        if (_lumaCardFailed) return;
        try
        {
            StackPanel? section = null;
            foreach (var child in _window.SettingsCardsPanel.Children)
                if (child is StackPanel sp && sp.Tag is string t && t == "Section:ReShade") { section = sp; break; }
            if (section == null)
            {
                _lumaCardFailed = true;
                CrashReporter.Log("[SettingsHandler.EnsureLumaSettingsCard] ReShade section not found — card not added");
                return;
            }

            var card = new Border { Style = FindStyle("SettingsCardStyle") };
            var body = new StackPanel { Spacing = 9 };
            card.Child = body;
            body.Children.Add(new TextBlock { Text = "Luma", Style = FindStyle("SettingsCardTitleStyle") });
            body.Children.Add(new TextBlock
            {
                Text = L("For Luma builds that run without ReShade (Luma is the game's dxgi.dll). Luma's peak brightness is the one above, shared with RenoDX."),
                Style = FindStyle("SettingsCardDescStyle"),
                TextWrapping = TextWrapping.Wrap,
            });

            // Two columns like the other cards: ReShade choice | menu key
            var cols = new Grid { ColumnSpacing = 0 };
            cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            cols.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var left = new StackPanel { Spacing = 9, Margin = new Thickness(0, 0, 20, 0) };
            var divider = new Border { Width = 1, Background = UIFactory.Brush(ResourceKeys.BorderDefaultBrush) };
            var right = new StackPanel { Spacing = 9, Margin = new Thickness(20, 0, 0, 0) };
            Grid.SetColumn(divider, 1);
            Grid.SetColumn(right, 2);
            cols.Children.Add(left);
            cols.Children.Add(divider);
            cols.Children.Add(right);
            body.Children.Add(cols);

            // ── Luma repository ─────────────────────────────────────────────────
            var repoRow = MakeLumaRow(L("Luma repository"), LumaRepoTip, out var repoCell);
            var repoCombo = new ComboBox { Style = FindStyle("SettingsComboStyle") };
            repoCombo.Items.Add(L("Official (Filoppi)"));
            repoCombo.Items.Add(L("Izueh (experimental)"));
            repoCombo.SelectedIndex = string.Equals(ViewModel.Settings.LumaRepo, LumaSource.IzuehRepo, StringComparison.OrdinalIgnoreCase) ? 1 : 0;
            ToolTipService.SetToolTip(repoCombo, LumaRepoTip);
            repoCombo.SelectionChanged += (s, e) =>
            {
                var chosen = repoCombo.SelectedIndex == 1 ? LumaSource.IzuehRepo : LumaSource.DefaultRepo;
                if (string.Equals(ViewModel.Settings.LumaRepo, chosen, StringComparison.OrdinalIgnoreCase)) return;
                ViewModel.Settings.LumaRepo = chosen;
                LumaSource.SetConfiguredRepo(chosen);
                ViewModel.SaveSettingsPublic();
                CrashReporter.Log($"[SettingsHandler.LumaRepo] Changed to '{chosen}'");
                _window.ShowStatusBarMessage(L("Luma repository set to {0}. Refresh or check for updates to load builds from it.", chosen), TimeSpan.FromSeconds(8));
            };
            repoCell.Child = repoCombo;
            left.Children.Add(repoRow);

            // ── Install ReShade with Luma ───────────────────────────────────────
            var rsRow = MakeLumaRow(L("Install ReShade with Luma"), LumaReShadeTip, out var rsCell);
            var combo = new ComboBox { Style = FindStyle("SettingsComboStyle") };
            combo.Items.Add(L("Off"));
            combo.Items.Add(L("On"));
            combo.SelectedIndex = ViewModel.Settings.LumaInstallsReShade ? 1 : 0;
            ToolTipService.SetToolTip(combo, LumaReShadeTip);
            combo.SelectionChanged += (s, e) =>
            {
                bool on = combo.SelectedIndex == 1;
                if (ViewModel.Settings.LumaInstallsReShade == on) return;
                ViewModel.Settings.LumaInstallsReShade = on;
                ViewModel.SaveSettingsPublic();
                CrashReporter.Log($"[SettingsHandler.LumaInstallsReShade] {(on ? "On" : "Off")}");
            };
            rsCell.Child = combo;
            left.Children.Add(rsRow);

            // ── Luma menu key ───────────────────────────────────────────────────
            var keyRow = MakeLumaRow(L("Luma menu key"), LumaKeyTip, out var keyCell);
            var inner = new Grid { ColumnSpacing = 6 };
            inner.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            inner.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var box = new TextBox
            {
                Style = FindStyle("SettingsTextBoxStyle"),
                IsReadOnly = true,
                PlaceholderText = L("Press a key..."),
                FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Consolas"),
                Text = LumaKeyText(ViewModel.Settings.LumaMenuKey),
            };
            ToolTipService.SetToolTip(box, LumaKeyTip);
            box.PreviewKeyDown += (s, e) =>
            {
                var key = e.Key;
                // One key, no modifiers (Luma reads a single virtual-key code); Tab / Enter / Esc keep their normal job
                if (key is Windows.System.VirtualKey.Control or Windows.System.VirtualKey.Shift or Windows.System.VirtualKey.Menu
                        or Windows.System.VirtualKey.LeftControl or Windows.System.VirtualKey.RightControl
                        or Windows.System.VirtualKey.LeftShift or Windows.System.VirtualKey.RightShift
                        or Windows.System.VirtualKey.LeftMenu or Windows.System.VirtualKey.RightMenu
                    || (int)key is 91 or 92
                    || IsHotkeyBoxPassThroughKey(key))
                    return;
                int vk = key == Windows.System.VirtualKey.Back ? 0 : (int)key;
                if (vk > 254) return;
                SetLumaKey(box, vk);
                e.Handled = true;
            };
            Grid.SetColumn(box, 0);
            inner.Children.Add(box);
            var clear = new Button { Content = "↺", Style = FindStyle("SettingsIconButtonStyle"), Foreground = UIFactory.Brush(ResourceKeys.SettingsLabelBrush) };
            ToolTipService.SetToolTip(clear, L("Luma's default key (Insert)"));
            clear.Click += (s, e) => SetLumaKey(box, 0);
            Grid.SetColumn(clear, 1);
            inner.Children.Add(clear);
            keyCell.Child = inner;
            right.Children.Add(keyRow);

            var write = MakeCustomFoldersButton(L("Write key to all Luma games"), primary: true,
                L("Writes the key into Luma.toml in every game where RHI installed a Luma build that runs without ReShade. "
                + "Default removes RHI's key so Luma uses Insert. Skips hidden games and games that are running."));
            write.HorizontalAlignment = HorizontalAlignment.Left;
            write.Click += async (s, e) =>
            {
                try { await WriteLumaKeyToAllAsync(); }
                catch (Exception ex) { CrashReporter.Log($"[SettingsHandler.WriteLumaKeyToAll] Unhandled error — {ex.Message}"); }
            };
            right.Children.Add(write);

            section.Children.Add(card);
            _lumaCard = card;
            _lumaRepoCombo = repoCombo;
            _lumaKeyBox = box;
            _lumaReShadeCombo = combo;
        }
        catch (Exception ex)
        {
            _lumaCardFailed = true;
            CrashReporter.Log($"[SettingsHandler.EnsureLumaSettingsCard] Failed — {ex.Message}");
        }
    }

    /// <summary>"Label | control" in the usual half-width settings row.</summary>
    private Grid MakeLumaRow(string labelText, string tip, out Border cell)
    {
        var row = new Grid { ColumnSpacing = 10 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MaxWidth = 210 });
        var label = new TextBlock { Text = labelText, Style = FindStyle("SettingsLabelStyle"), VerticalAlignment = VerticalAlignment.Center };
        ToolTipService.SetToolTip(label, tip);
        row.Children.Add(label);
        cell = new Border();
        Grid.SetColumn(cell, 1);
        row.Children.Add(cell);
        return row;
    }

    private void SetLumaKey(TextBox box, int vk)
    {
        box.Text = LumaKeyText(vk);
        if (ViewModel.Settings.LumaMenuKey == vk) return;
        ViewModel.Settings.LumaMenuKey = vk;
        ViewModel.SaveSettingsPublic();
        CrashReporter.Log($"[SettingsHandler.LumaMenuKey] Saved: {(vk == 0 ? "default" : vk.ToString())}");
    }

    private async Task WriteLumaKeyToAllAsync()
    {
        // On the UI thread: it walks the card list (a few small file writes)
        var (written, skipped) = ViewModel.WriteLumaMenuKeyToAll();
        int vk = ViewModel.Settings.LumaMenuKey;
        var message = written == 0 && skipped == 0
            ? L("No game has a Luma build that runs without ReShade yet.")
            : (written == 1 ? L("Luma menu key set to {0} in {1} game.", LumaKeyText(vk), written)
                            : L("Luma menu key set to {0} in {1} games.", LumaKeyText(vk), written))
              + (skipped > 0 ? " " + L("{0} skipped (running, or Luma.toml couldn't be written).", skipped) : "");
        await DialogService.ShowSafeAsync(new ContentDialog
        {
            Title = "Luma",
            Content = message,
            CloseButtonText = L("OK"),
            XamlRoot = _window.Content.XamlRoot,
            RequestedTheme = ElementTheme.Dark,
        });
    }
}
