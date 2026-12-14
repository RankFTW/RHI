using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

public partial class SettingsHandler
{
    // ── ReLimiter Target FPS ──────────────────────────────────────────────────

    /// <summary>
    /// VRR cap presets, computed like ReLimiter from the displays' exact refresh rates (<see cref="VrrCaps"/>).
    /// Rebuilt with the combo so the selection handler indexes the same list.
    /// </summary>
    private (int Fps, string Label)[] _ulTargetFpsPresets = Array.Empty<(int, string)>();
    private HashSet<int> _ulTargetFpsPresetValues = new();

    private bool _suppressUlTargetFpsChange;

    /// <summary>ReLimiter's frame rate cap 0 (no target_fps): since ReLimiter 4.0.4 there's no Off, it holds the display's VRR cap.</summary>
    public static string UlAutoVrrLabel => L("Auto VRR");

    private void InitializeUlTargetFpsCombo()
    {
        _suppressUlTargetFpsChange = true;
        _ulTargetFpsPresets = VrrCaps.Presets().Select(p => (p.Fps, L("{0} FPS ({1}Hz VRR Cap)", p.Fps, p.Hz))).ToArray();
        _ulTargetFpsPresetValues = new(_ulTargetFpsPresets.Select(p => p.Fps));
        var combo = _window.UlTargetFpsCombo;
        combo.Items.Clear();

        combo.Items.Add(UlAutoVrrLabel); // ReLimiter 4.0.4+: 0 / no target_fps = its automatic VRR cap (no Off)
        foreach (var preset in _ulTargetFpsPresets)
            combo.Items.Add(preset.Label);

        // If current value is a custom FPS (not in presets), insert it before "Custom..."
        int currentFps = ViewModel.Settings.UlTargetFps;
        if (currentFps > 0 && !_ulTargetFpsPresetValues.Contains(currentFps))
            combo.Items.Add(L("{0} FPS (Custom)", currentFps));

        combo.Items.Add(L("Custom..."));

        // Select based on current value
        if (currentFps == 0)
            combo.SelectedIndex = 0; // Auto VRR
        else
        {
            int matchIdx = Array.FindIndex(_ulTargetFpsPresets, p => p.Fps == currentFps);
            if (matchIdx >= 0)
                combo.SelectedIndex = matchIdx + 1; // +1 for "Auto VRR" at index 0
            else
            {
                // Custom value — select the "(Custom)" item
                combo.SelectedIndex = combo.Items.Count - 2; // before "Custom..."
            }
        }

        _suppressUlTargetFpsChange = false;
    }

    public async void UlTargetFpsCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        try
        {
            if (_suppressUlTargetFpsChange) return;
            if (sender is not ComboBox combo || combo.SelectedIndex < 0) return;

            // "Custom..." (always the last item) opens a dialog for manual entry
            if (combo.SelectedIndex == combo.Items.Count - 1)
            {
                var panel = new StackPanel { Spacing = 8 };
                panel.Children.Add(new TextBlock
                {
                    Text = L("Enter a custom FPS value (20-1000):"),
                    FontSize = 12,
                });
                var inputBox = new TextBox
                {
                    PlaceholderText = L("e.g. 165"),
                    FontSize = 12,
                };
                panel.Children.Add(inputBox);

                var dialog = new ContentDialog
                {
                    Title = L("Custom Target FPS"),
                    Content = panel,
                    PrimaryButtonText = L("Set"),
                    CloseButtonText = L("Cancel"),
                    XamlRoot = _window.Content.XamlRoot,
                    RequestedTheme = ElementTheme.Dark,
                };

                var result = await DialogService.ShowSafeAsync(dialog);
                if (result == ContentDialogResult.Primary &&
                    int.TryParse(inputBox.Text, out int customFps) &&
                    customFps >= 20 && customFps <= 1000)
                {
                    ViewModel.Settings.UlTargetFps = customFps;
                    ViewModel.SaveSettingsPublic();
                    InitializeUlTargetFpsCombo(); // Refresh to show custom value
                }
                else
                {
                    // User cancelled or invalid — revert selection
                    InitializeUlTargetFpsCombo();
                }
                return;
            }

            // Handle preset/Off selection
            int newFps;
            if (combo.SelectedIndex == 0)
                newFps = 0; // Auto VRR
            else if (combo.SelectedIndex - 1 < _ulTargetFpsPresets.Length)
                newFps = _ulTargetFpsPresets[combo.SelectedIndex - 1].Fps;
            else
                return; // Custom label item — don't set

            ViewModel.Settings.UlTargetFps = newFps;
            ViewModel.SaveSettingsPublic();
        }
        catch (Exception unhandledEx)
        {
            CrashReporter.Log($"[SettingsHandler.UlTargetFpsCombo_SelectionChanged] Unhandled error — {unhandledEx.Message}\n{unhandledEx.StackTrace}");
        }
    }

    // ── OptiScaler Hotkey ─────────────────────────────────────────────────────

    public void OsGpuCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox combo && combo.SelectedItem is string selected)
        {
            ViewModel.Settings.OsGpuType = selected;
            ViewModel.SaveSettingsPublic();

            // Show DLSS inputs combo only for AMD or Intel
            bool showDlss = !string.Equals(selected, "NVIDIA", StringComparison.OrdinalIgnoreCase);
            _window.OsDlssInputsPanel.Visibility = showDlss ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    public void OsDlssInputsCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox combo && combo.SelectedIndex >= 0)
        {
            ViewModel.Settings.OsDlssInputs = combo.SelectedIndex == 1; // 0=Off, 1=On
            ViewModel.SaveSettingsPublic();
        }
    }

    public async Task GlobalUpdateInclusion_ClickAsync(object sender, RoutedEventArgs e)
    {
        var settings = ViewModel.Settings;
        var xamlRoot = (sender as FrameworkElement)?.XamlRoot ?? _window.Content.XamlRoot;
        if (xamlRoot == null) return;

        var rsCheck = new CheckBox { Content = "ReShade", IsChecked = !settings.GlobalSkipRsUpdates, FontSize = 12, Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush), Margin = new Thickness(0, 4, 0, 4) };
        var rdxCheck = new CheckBox { Content = "RenoDX", IsChecked = !settings.GlobalSkipRdxUpdates, FontSize = 12, Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush), Margin = new Thickness(0, 4, 0, 4) };
        var ulCheck = new CheckBox { Content = "ReLimiter", IsChecked = !settings.GlobalSkipUlUpdates, FontSize = 12, Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush), Margin = new Thickness(0, 4, 0, 4) };
        var dcCheck = new CheckBox { Content = "Display Commander", IsChecked = !settings.GlobalSkipDcUpdates, FontSize = 12, Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush), Margin = new Thickness(0, 4, 0, 4) };
        var osCheck = new CheckBox { Content = "OptiScaler", IsChecked = !settings.GlobalSkipOsUpdates, FontSize = 12, Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush), Margin = new Thickness(0, 4, 0, 4) };
        var refCheck = new CheckBox { Content = "RE Framework", IsChecked = !settings.GlobalSkipRefUpdates, FontSize = 12, Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush), Margin = new Thickness(0, 4, 0, 4) };
        var dxvkCheck = new CheckBox { Content = "DXVK", IsChecked = !settings.GlobalSkipDxvkUpdates, FontSize = 12, Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush), Margin = new Thickness(0, 4, 0, 4) };
        var lumaCheck = new CheckBox { Content = "Luma", IsChecked = !settings.GlobalSkipLumaUpdates, FontSize = 12, Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush), Margin = new Thickness(0, 4, 0, 4) };

        var checkPanel = new StackPanel { Spacing = 0 };
        var inclusionHeader = new TextBlock { Text = L("Include components in Update All globally:"), FontSize = 12, Foreground = UIFactory.Brush(ResourceKeys.TextPrimaryBrush), Margin = new Thickness(0, 0, 0, 8) };
        ToolTipService.SetToolTip(inclusionHeader,
            L("A component is updated in a game only when it's on here and in that game's own update inclusion.\nTurning one off here skips it for every game, whatever the per-game setting."));
        checkPanel.Children.Add(inclusionHeader);
        checkPanel.Children.Add(rsCheck);
        checkPanel.Children.Add(rdxCheck);
        checkPanel.Children.Add(ulCheck);
        checkPanel.Children.Add(dcCheck);
        checkPanel.Children.Add(osCheck);
        checkPanel.Children.Add(refCheck);
        checkPanel.Children.Add(dxvkCheck);
        checkPanel.Children.Add(lumaCheck);

        var dialog = new ContentDialog
        {
            Title = L("Global Update Inclusion"),
            Content = checkPanel,
            PrimaryButtonText = L("Save"),
            CloseButtonText = L("Cancel"),
            XamlRoot = xamlRoot,
            RequestedTheme = ElementTheme.Dark,
        };

        var result = await DialogService.ShowSafeAsync(dialog);
        if (result == ContentDialogResult.Primary)
        {
            settings.GlobalSkipRsUpdates = !(rsCheck.IsChecked == true);
            settings.GlobalSkipRdxUpdates = !(rdxCheck.IsChecked == true);
            settings.GlobalSkipUlUpdates = !(ulCheck.IsChecked == true);
            settings.GlobalSkipDcUpdates = !(dcCheck.IsChecked == true);
            settings.GlobalSkipOsUpdates = !(osCheck.IsChecked == true);
            settings.GlobalSkipRefUpdates = !(refCheck.IsChecked == true);
            settings.GlobalSkipDxvkUpdates = !(dxvkCheck.IsChecked == true);
            settings.GlobalSkipLumaUpdates = !(lumaCheck.IsChecked == true);
            ViewModel.SaveSettingsPublic();
            ViewModel.NotifyUpdateButtonChanged(); // a component left out no longer counts
            RefreshGlobalUpdateSummary();
        }
    }

    /// <summary>Components to check as two lists of four side by side. Built here: it takes the place of the XAML text line.</summary>
    private Grid? _globalUpdateSummaryGrid;

    public void RefreshGlobalUpdateSummary()
    {
        if (_globalUpdateSummaryGrid == null)
        {
            var line = _window.GlobalUpdateSummaryText;
            if (line.Parent is not Panel host) return;
            _globalUpdateSummaryGrid = new Grid { RowSpacing = 4, HorizontalAlignment = HorizontalAlignment.Left };
            for (int c = 0; c < 4; c++) // name, On / Off, name, On / Off
                _globalUpdateSummaryGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            line.Visibility = Visibility.Collapsed;
            host.Children.Insert(host.Children.IndexOf(line) + 1, _globalUpdateSummaryGrid);
        }
        var grid = _globalUpdateSummaryGrid;
        grid.Children.Clear();
        var settings = ViewModel.Settings;
        var items = new (string label, bool isOn)[]
        {
            ("ReShade", !settings.GlobalSkipRsUpdates),
            ("RenoDX", !settings.GlobalSkipRdxUpdates),
            ("ReLimiter", !settings.GlobalSkipUlUpdates),
            ("Display Commander", !settings.GlobalSkipDcUpdates),
            ("OptiScaler", !settings.GlobalSkipOsUpdates),
            ("RE Framework", !settings.GlobalSkipRefUpdates),
            ("DXVK", !settings.GlobalSkipDxvkUpdates),
            ("Luma", !settings.GlobalSkipLumaUpdates),
        };
        int rows = (items.Length + 1) / 2;
        while (grid.RowDefinitions.Count < rows)
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        for (int i = 0; i < items.Length; i++)
        {
            var (label, isOn) = items[i];
            int row = i % rows, column = i / rows * 2; // down the first list, then the second
            Add(label, ResourceKeys.SettingsLabelBrush, row, column, new Thickness(column == 0 ? 0 : 40, 0, 0, 0));
            Add(isOn ? L("On") : L("Off"), isOn ? ResourceKeys.AccentGreenBrush : ResourceKeys.AccentRedBrush, row, column + 1, new Thickness(16, 0, 0, 0));
        }

        void Add(string text, string brush, int row, int column, Thickness margin)
        {
            var block = new TextBlock { Text = text, FontSize = 12, Foreground = UIFactory.Brush(brush), Margin = margin };
            Grid.SetRow(block, row);
            Grid.SetColumn(block, column);
            grid.Children.Add(block);
        }
    }

    public void CacheAllShadersCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ViewModel.Settings.IsLoadingSettings) return;
        if (sender is ComboBox combo)
        {
            ViewModel.Settings.CacheAllShaders = combo.SelectedIndex == 1;
            ViewModel.SaveSettingsPublic();
        }
    }

    public void OsHotkeyCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox combo && combo.SelectedItem is string selected)
        {
            _currentOsHotkeyString = selected;

            // Persist immediately and write to INIs_Folder
            ViewModel.Settings.OsHotkey = _currentOsHotkeyString;
            ViewModel.SaveSettingsPublic();

            // Write ShortcutKey to the OptiScaler.ini template in INIs_Folder
            try
            {
                Directory.CreateDirectory(AuxInstallService.InisDir);
                OptiScalerService.WriteShortcutKey(OptiScalerService.OsIniPath, _currentOsHotkeyString);
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[SettingsHandler.OsHotkeyCombo_SelectionChanged] Failed to write ShortcutKey — {ex.Message}");
            }
        }
    }

    public async void ApplyOsHotkey_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            ViewModel.Settings.OsHotkey = _currentOsHotkeyString;
            ViewModel.SaveSettingsPublic();

            // Write to INIs_Folder template
            try
            {
                Directory.CreateDirectory(AuxInstallService.InisDir);
                OptiScalerService.WriteShortcutKey(OptiScalerService.OsIniPath, _currentOsHotkeyString);
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[SettingsHandler.ApplyOsHotkey_Click] Failed to write template — {ex.Message}");
            }

            // Apply to all games where OptiScaler is installed
            int updatedCount = 0;
            foreach (var card in ViewModel.AllCards)
            {
                if (string.IsNullOrEmpty(card.InstallPath)) continue;
                if (card.IsHidden) continue; // hidden games are left alone
                if (!card.IsOsInstalled) continue;

                var gameIniPath = Path.Combine(card.InstallPath, OptiScalerService.IniFileName);
                if (!File.Exists(gameIniPath)) continue;

                try
                {
                    OptiScalerService.WriteShortcutKey(gameIniPath, _currentOsHotkeyString);
                    updatedCount++;
                }
                catch (Exception ex)
                {
                    CrashReporter.Log($"[SettingsHandler.ApplyOsHotkey_Click] Failed for '{card.GameName}' — {ex.Message}");
                }
            }

            var dialog = new ContentDialog
            {
                Title = L("OptiScaler Hotkey"),
                Content = Plural(updatedCount, "Updated 1 OptiScaler.ini file.", "Updated {0} OptiScaler.ini files."),
                CloseButtonText = L("OK"),
                XamlRoot = _window.Content.XamlRoot,
                RequestedTheme = ElementTheme.Dark,
            };
            await DialogService.ShowSafeAsync(dialog);
        }
        catch (Exception unhandledEx)
        {
            CrashReporter.Log($"[SettingsHandler.ApplyOsHotkey_Click] Unhandled error — {unhandledEx.Message}\n{unhandledEx.StackTrace}");
        }
    }
}
