// MainWindow.Events.Settings.cs — Settings page button click and ComboBox change handlers.

using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    // ── Settings handlers ─────────────────────────────────────────────────────────

    private void SettingsButton_Click(object sender, RoutedEventArgs e)
        => _settingsHandler.SettingsButton_Click(sender, e);

    private async void StatusBarVersion_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var updateInfo = await _dialogService.CheckForUpdateAndReturnAsync(ViewModel.BetaOptIn);
            if (updateInfo == null)
            {
                var dlg = new ContentDialog
                {
                    Title = L("RHI is up to date"),
                    Content = L("You're running v{0} — no updates available.", Services.CrashReporter.AppVersion),
                    CloseButtonText = L("OK"),
                    XamlRoot = Content.XamlRoot,
                    RequestedTheme = ElementTheme.Dark,
                };
                await DialogService.ShowSafeAsync(dlg);
            }
            else
            {
                await _dialogService.ShowUpdateDialogAsync(updateInfo);
            }
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[MainWindow.StatusBarVersion_Click] Update check error — {ex.Message}");
        }
    }

    private async void PatchNotesLink_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await ShowPatchNotesDialogAsync();
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[MainWindow.PatchNotesLink_Click] Patch notes dialog error — {ex.Message}");
        }
    }

    private async void MotdButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await _dialogService.ShowMotdDialogAsync();
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[MainWindow.MotdButton_Click] MOTD dialog error — {ex.Message}");
        }
    }

    private void UpdateLogButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_updateLogWindow == null)
            {
                var svc = App.Services.GetRequiredService<IUpdateLogService>();
                _updateLogWindow = new UpdateLogWindow(svc);
                _updateLogWindow.Closed += (_, _) => _updateLogWindow = null;
                _updateLogWindow.Activate();
            }
            else
            {
                var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(_updateLogWindow);
                NativeInterop.ForceToForeground(hwnd);
            }
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[MainWindow.UpdateLogButton_Click] {ex.Message}");
        }
    }

    private void OpenLogsFolder_Click(object sender, RoutedEventArgs e)
        => _settingsHandler.OpenLogsFolder_Click(sender, e);

    private void CopyLogsArchive_Click(object sender, RoutedEventArgs e)
        => _settingsHandler.CopyLogsArchive_Click(sender, e);

    private void ExportGameData_Click(object sender, RoutedEventArgs e)
        => _settingsHandler.ExportGameData_Click(sender, e);

    private void PurgeCachedFiles_Click(object sender, RoutedEventArgs e)
        => _settingsHandler.PurgeCachedFiles_Click(sender, e);

    private void AdminModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        => _settingsHandler.AdminModeCombo_SelectionChanged(sender, e);

    private void OpenAppDataFolder_Click(object sender, RoutedEventArgs e)
        => _settingsHandler.OpenAppDataFolder_Click(sender, e);

    private void OpenCustomFolder_Click(object sender, RoutedEventArgs e)
        => _settingsHandler.OpenCustomFolder_Click(sender, e);

    private void OpenDownloadsFolder_Click(object sender, RoutedEventArgs e)
        => _settingsHandler.OpenDownloadsFolder_Click(sender, e);

    private void CustomShadersCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        => _settingsHandler.CustomShadersCombo_SelectionChanged(sender, e);

    private void ApplyScreenshotPath_Click(object sender, RoutedEventArgs e)
        => _settingsHandler.ApplyScreenshotPath_Click(sender, e);

    private void ApplyPeakNitsToAll_Click(object sender, RoutedEventArgs e)
        => _settingsHandler.ApplyPeakNitsToAll_Click(sender, e);

    private void HotkeyBox_PreviewKeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
        => _settingsHandler.HotkeyBox_PreviewKeyDown(sender, e);

    private void ScreenshotHotkeyBox_PreviewKeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
        => _settingsHandler.ScreenshotHotkeyBox_PreviewKeyDown(sender, e);

    private void ResetScreenshotHotkey_Click(object sender, RoutedEventArgs e)
        => _settingsHandler.ResetScreenshotHotkey_Click(sender, e);

    private void UlHotkeyBox_PreviewKeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
        => _settingsHandler.UlHotkeyBox_PreviewKeyDown(sender, e);

    private void ApplyUlOsdHotkey_Click(object sender, RoutedEventArgs e)
        => _settingsHandler.ApplyUlOsdHotkey_Click(sender, e);

    private void UlSharedPresetsCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        => _settingsHandler.UlSharedPresetsCombo_SelectionChanged(sender, e);

    private void UlDlssHooksCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        => _settingsHandler.UlDlssHooksCombo_SelectionChanged(sender, e);

    private void UlTargetFpsCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        => _settingsHandler.UlTargetFpsCombo_SelectionChanged(sender, e);

    private void OsHotkeyCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        => _settingsHandler.OsHotkeyCombo_SelectionChanged(sender, e);

    private void OsGpuCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        => _settingsHandler.OsGpuCombo_SelectionChanged(sender, e);

    private void OsDlssInputsCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        => _settingsHandler.OsDlssInputsCombo_SelectionChanged(sender, e);

    private async void GlobalUpdateInclusion_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await _settingsHandler.GlobalUpdateInclusion_ClickAsync(sender, e);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.GlobalUpdateInclusion_Click] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    private void CacheAllShadersCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        => _settingsHandler.CacheAllShadersCombo_SelectionChanged(sender, e);

    private void ApplyOsHotkey_Click(object sender, RoutedEventArgs e)
        => _settingsHandler.ApplyOsHotkey_Click(sender, e);

    private void MassDeployRsIni_Click(object sender, RoutedEventArgs e)
        => _massDeployHandler.MassDeployRsIni_Click(sender, e);

    private void MassDeployUlIni_Click(object sender, RoutedEventArgs e)
        => _massDeployHandler.MassDeployUlIni_Click(sender, e);

    private void MassDeployDcIni_Click(object sender, RoutedEventArgs e)
        => _massDeployHandler.MassDeployDcIni_Click(sender, e);

    private void MassDeployOsIni_Click(object sender, RoutedEventArgs e)
        => _massDeployHandler.MassDeployOsIni_Click(sender, e);

    private async void MassPresetInstall_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await _massDeployHandler.MassPresetInstall_ClickAsync(Content.XamlRoot);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.MassPresetInstall_Click] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    private async void MassDlssDeploy_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var dlssService = App.Services.GetRequiredService<IDlssStreamlineService>();
            var dialog = new MassDlssDeployDialog(ViewModel, dlssService, Content.XamlRoot, onComplete: () =>
            {
                // Rebuild the detail panel for the currently selected game so versions update
                if (ViewModel.SelectedGame is { } selectedCard)
                {
                    PopulateDetailPanel(selectedCard);
                    BuildOverridesPanel(selectedCard);
                }
            });
            await dialog.ShowAsync();
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.MassDlssDeploy_Click] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    private async void DlssDefaults_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var dlssService = App.Services.GetRequiredService<IDlssStreamlineService>();
            var presetService = App.Services.GetRequiredService<DlssPresetService>();
            await DlssDefaultsDialog.ShowAsync(ViewModel, dlssService, presetService, Content.XamlRoot);
            RefreshDlssDefaultsSummary();

            // Rebuild the detail panel so Quick Apply button reflects new defaults state
            if (ViewModel.SelectedGame is { } selectedCard)
            {
                PopulateDetailPanel(selectedCard);
                BuildOverridesPanel(selectedCard);
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.DlssDefaults_Click] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    internal void RefreshDlssDefaultsSummary()
    {
        var s = ViewModel.Settings;
        DlssDefaultsSummaryPanel.Children.Clear();

        bool hasAny = !string.IsNullOrEmpty(s.DefaultDlssVersion) || !string.IsNullOrEmpty(s.DefaultDlssdVersion)
            || !string.IsNullOrEmpty(s.DefaultDlssgVersion) || !string.IsNullOrEmpty(s.DefaultStreamlineVersion)
            || s.DefaultSrPreset != 0 || s.DefaultRrPreset != 0 || s.DefaultFgPreset != 0
            || s.DefaultSrRenderScale != 0 || s.DefaultRrRenderScale != 0
            || s.DefaultSrDriverOverride || s.DefaultRrDriverOverride || s.DefaultFgDriverOverride;

        if (!hasAny)
        {
            DlssDefaultsSummaryPanel.Children.Add(new TextBlock
            {
                Text = L("No defaults configured yet."),
                FontSize = 11,
                Foreground = UIFactory.Brush(ResourceKeys.TextTertiaryBrush),
            });
            return;
        }

        // Build a 4-column grid matching the dialog layout
        var grid = new Grid { ColumnSpacing = 16 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var srCol = new StackPanel { Spacing = 2 };
        srCol.Children.Add(new TextBlock { Text = "DLSS", FontSize = 10, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush) });
        if (s.DefaultSrDriverOverride) srCol.Children.Add(MakeSummaryText(L("NVIDIA Override")));
        else if (!string.IsNullOrEmpty(s.DefaultDlssVersion)) srCol.Children.Add(MakeSummaryText(s.DefaultDlssVersion));
        if (s.DefaultSrPreset != 0) srCol.Children.Add(MakeSummaryText(L("Preset {0}", L(DlssPresetService.SrPresets.FirstOrDefault(p => p.Value == s.DefaultSrPreset).Name ?? "?"))));
        if (s.DefaultSrRenderScale != 0) srCol.Children.Add(MakeSummaryText($"{s.DefaultSrRenderScale}%"));
        Grid.SetColumn(srCol, 0);
        grid.Children.Add(srCol);

        grid.Children.Add(MakeSummaryDivider(1));

        var rrCol = new StackPanel { Spacing = 2 };
        rrCol.Children.Add(new TextBlock { Text = "RR", FontSize = 10, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush) });
        if (s.DefaultRrDriverOverride) rrCol.Children.Add(MakeSummaryText(L("NVIDIA Override")));
        else if (!string.IsNullOrEmpty(s.DefaultDlssdVersion)) rrCol.Children.Add(MakeSummaryText(s.DefaultDlssdVersion));
        if (s.DefaultRrPreset != 0) rrCol.Children.Add(MakeSummaryText(L("Preset {0}", L(DlssPresetService.RrPresets.FirstOrDefault(p => p.Value == s.DefaultRrPreset).Name ?? "?"))));
        if (s.DefaultRrRenderScale != 0) rrCol.Children.Add(MakeSummaryText($"{s.DefaultRrRenderScale}%"));
        Grid.SetColumn(rrCol, 2);
        grid.Children.Add(rrCol);

        grid.Children.Add(MakeSummaryDivider(3));

        var fgCol = new StackPanel { Spacing = 2 };
        fgCol.Children.Add(new TextBlock { Text = "FG", FontSize = 10, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush) });
        if (s.DefaultFgDriverOverride) fgCol.Children.Add(MakeSummaryText(L("NVIDIA Override")));
        else if (!string.IsNullOrEmpty(s.DefaultDlssgVersion)) fgCol.Children.Add(MakeSummaryText(s.DefaultDlssgVersion));
        if (s.DefaultFgPreset != 0) fgCol.Children.Add(MakeSummaryText(L("Preset {0}", L(DlssPresetService.FgPresets.FirstOrDefault(p => p.Value == s.DefaultFgPreset).Name ?? "?"))));
        Grid.SetColumn(fgCol, 4);
        grid.Children.Add(fgCol);

        grid.Children.Add(MakeSummaryDivider(5));

        var slCol = new StackPanel { Spacing = 2 };
        slCol.Children.Add(new TextBlock { Text = "SL", FontSize = 10, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush) });
        if (!string.IsNullOrEmpty(s.DefaultStreamlineVersion)) slCol.Children.Add(MakeSummaryText(s.DefaultStreamlineVersion));
        Grid.SetColumn(slCol, 6);
        grid.Children.Add(slCol);

        DlssDefaultsSummaryPanel.Children.Add(grid);
    }

    private static TextBlock MakeSummaryText(string text) => new TextBlock
    {
        Text = text,
        FontSize = 10,
        Foreground = UIFactory.Brush(ResourceKeys.TextTertiaryBrush),
    };

    private static Border MakeSummaryDivider(int column)
    {
        var div = new Border { Width = 1, Background = UIFactory.Brush(ResourceKeys.BorderSubtleBrush), VerticalAlignment = VerticalAlignment.Stretch };
        Grid.SetColumn(div, column);
        return div;
    }

    internal bool _dlssIndicatorInitializing = true;

    internal bool _shaderCacheComboInit = true;

    private void ShaderCacheSizeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_shaderCacheComboInit) return;
        if (sender is not ComboBox combo || combo.SelectedIndex < 0) return;
        var options = DlssPresetService.ShaderCacheSizeOptions;
        if (combo.SelectedIndex < options.Length)
        {
            var value = options[combo.SelectedIndex].Value;
            var presetService = App.Services.GetRequiredService<DlssPresetService>();
            _ = Task.Run(() => presetService.SetShaderCacheSize(value));
        }
    }

    private void ShaderPrecompileCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_shaderCacheComboInit) return;
        if (sender is not ComboBox combo || combo.SelectedIndex < 0) return;
        var options = DlssPresetService.ShaderPrecompileOptions;
        if (combo.SelectedIndex < options.Length)
        {
            var value = options[combo.SelectedIndex].Value;
            var presetService = App.Services.GetRequiredService<DlssPresetService>();
            _ = Task.Run(() => presetService.SetShaderPrecompile(value));
        }
    }

    private void GSyncModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_shaderCacheComboInit) return;
        if (sender is not ComboBox combo || combo.SelectedIndex < 0) return;
        var options = DlssPresetService.GSyncModeOptions;
        if (combo.SelectedIndex < options.Length)
        {
            var value = options[combo.SelectedIndex].Value;
            var presetService = App.Services.GetRequiredService<DlssPresetService>();
            _ = Task.Run(() => presetService.SetGSyncMode(value));
        }
    }

    private void GSyncEnableCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_shaderCacheComboInit) return;
        if (sender is not ComboBox combo || combo.SelectedIndex < 0) return;
        var options = DlssPresetService.GSyncEnableOptions;
        if (combo.SelectedIndex < options.Length)
        {
            var value = options[combo.SelectedIndex].Value;
            var presetService = App.Services.GetRequiredService<DlssPresetService>();
            _ = Task.Run(() => presetService.SetGlobalGSyncEnabled(value));
        }
    }

    private void FpsLimitCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_shaderCacheComboInit) return;
        if (sender is not ComboBox combo || combo.SelectedIndex < 0) return;

        // "Custom..." is always the last item (language-independent check)
        if (combo.SelectedIndex == combo.Items.Count - 1)
        {
            FpsLimitCombo_CustomAsync(combo).SafeFireAndForget("MainWindow.FpsLimitCombo_Custom");
            return;
        }

        var presets = DlssPresetService.FpsLimiterPresets;
        // An inserted "<n> FPS (Custom)" item sits just before "Custom...": it is already the saved value
        if (combo.Items.Count > presets.Length && combo.SelectedIndex == combo.Items.Count - 2) return;
        if (combo.SelectedIndex < presets.Length)
        {
            var value = presets[combo.SelectedIndex].Value;
            var presetService = App.Services.GetRequiredService<DlssPresetService>();
            _ = Task.Run(() =>
            {
                presetService.SetGlobalFpsLimit(value);
                if (value > 0) DisableFpsLimitForFrameLimiterGames(presetService);
            });
        }
    }

    /// <summary>
    /// Writes FPS Limiter = Off to all games that have ReLimiter or DC installed,
    /// preventing the global driver cap from conflicting with the software limiter.
    /// </summary>
    private void DisableFpsLimitForFrameLimiterGames(DlssPresetService presetService)
    {
        // Settings › Components › ReLimiter "Driver FPS limit on install" = Leave alone: per-game limits stay as they are
        if (!ViewModel.Settings.LimiterTurnsOffDriverFps) return;
        _ = Task.Run(() =>
        {
            foreach (var card in ViewModel.AllCards)
            {
                if (string.IsNullOrEmpty(card.InstallPath)) continue;
                if (card.IsHidden) continue; // hidden games are left alone
                if (card.UlStatus == Models.GameStatus.Installed || card.DcStatus == Models.GameStatus.Installed)
                {
                    try { presetService.SetPerGameFpsLimit(card.GameName, card.InstallPath, 0); }
                    catch (Exception) { /* Safe to ignore: per-game loop over the whole library; a failure just leaves that game's FPS limit unchanged. */ }
                }
            }
        });
    }

    private async Task FpsLimitCombo_CustomAsync(ComboBox combo)
    {
        try
        {
            // Show a simple input dialog for custom FPS value
            var textBox = new TextBox { PlaceholderText = "20-1000", FontSize = 13 };
            var dialog = new ContentDialog
            {
                Title = L("Custom FPS Limit"),
                Content = textBox,
                PrimaryButtonText = L("Set"),
                CloseButtonText = L("Cancel"),
                XamlRoot = this.Content.XamlRoot,
                RequestedTheme = Microsoft.UI.Xaml.ElementTheme.Dark,
            };
            var result = await DialogService.ShowSafeAsync(dialog);
            if (result == ContentDialogResult.Primary && uint.TryParse(textBox.Text, out var fps) && fps >= 20 && fps <= 1000)
            {
                var presetService = App.Services.GetRequiredService<DlssPresetService>();
                _ = Task.Run(() =>
                {
                    presetService.SetGlobalFpsLimit(fps);
                    DisableFpsLimitForFrameLimiterGames(presetService);
                });

                // Add the custom value to the combo and select it
                _shaderCacheComboInit = true;
                var items = DlssPresetService.FpsLimiterPresets.Select(o => L(o.Name)).ToList();
                items.Insert(items.Count - 1, L("{0} FPS (Custom)", fps)); // before "Custom...", which stays last
                combo.ItemsSource = items.ToArray();
                combo.SelectedIndex = items.Count - 2;
                _shaderCacheComboInit = false;
            }
            else
            {
                // Revert to previous selection
                _shaderCacheComboInit = true;
                var currentFps = App.Services.GetRequiredService<DlssPresetService>().GetGlobalFpsLimit();
                var idx = Array.FindIndex(DlssPresetService.FpsLimiterPresets, o => o.Value == currentFps);
                combo.SelectedIndex = idx >= 0 ? idx : 0;
                _shaderCacheComboInit = false;
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.FpsLimitCombo_Custom] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    private void PreferredRefreshRateCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_shaderCacheComboInit) return;
        if (sender is not ComboBox combo || combo.SelectedIndex < 0) return;
        var options = DlssPresetService.PreferredRefreshRateOptions;
        if (combo.SelectedIndex < options.Length)
        {
            var value = options[combo.SelectedIndex].Value;
            var presetService = App.Services.GetRequiredService<DlssPresetService>();
            _ = Task.Run(() => presetService.SetPreferredRefreshRate(value));
        }
    }

    private void DmfgFrameCountCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_shaderCacheComboInit) return;
        if (sender is not ComboBox combo || combo.SelectedIndex < 0) return;
        var options = DlssPresetService.DmfgFrameCountOptions;
        if (combo.SelectedIndex < options.Length)
        {
            var value = options[combo.SelectedIndex].Value;
            var presetService = App.Services.GetRequiredService<DlssPresetService>();
            _ = Task.Run(() => presetService.SetGlobalDmfgFrameCount(value));
        }
    }

    private void DmfgTargetFpsCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_shaderCacheComboInit) return;
        if (sender is not ComboBox combo || combo.SelectedIndex < 0) return;

        // "Custom..." is always the last item (language-independent check)
        if (combo.SelectedIndex == combo.Items.Count - 1)
        {
            DmfgTargetFpsCombo_CustomAsync(combo).SafeFireAndForget("MainWindow.DmfgTargetFpsCombo_Custom");
            return;
        }

        var options = DlssPresetService.DmfgTargetFpsOptions;
        // An inserted "<n> FPS (Custom)" item sits just before "Custom...": it is already the saved value
        if (combo.Items.Count > options.Length && combo.SelectedIndex == combo.Items.Count - 2) return;
        if (combo.SelectedIndex < options.Length)
        {
            var value = options[combo.SelectedIndex].Value;
            var presetService = App.Services.GetRequiredService<DlssPresetService>();
            _ = Task.Run(() => presetService.SetGlobalDmfgTargetFps(value));
        }
    }

    private async Task DmfgTargetFpsCombo_CustomAsync(ComboBox combo)
    {
        try
        {
            var textBox = new TextBox { PlaceholderText = "20-1000", FontSize = 13 };
            var dialog = new ContentDialog
            {
                Title = L("Custom DMFG Target FPS"),
                Content = textBox,
                PrimaryButtonText = L("Set"),
                CloseButtonText = L("Cancel"),
                XamlRoot = this.Content.XamlRoot,
                RequestedTheme = Microsoft.UI.Xaml.ElementTheme.Dark,
            };
            var result = await DialogService.ShowSafeAsync(dialog);
            if (result == ContentDialogResult.Primary && uint.TryParse(textBox.Text, out var fps) && fps >= 20 && fps <= 1000)
            {
                var presetService = App.Services.GetRequiredService<DlssPresetService>();
                _ = Task.Run(() => presetService.SetGlobalDmfgTargetFps(fps));

                _shaderCacheComboInit = true;
                var items = DlssPresetService.DmfgTargetFpsOptions.Select(o => L(o.Name)).ToList();
                items.Insert(items.Count - 1, L("{0} FPS (Custom)", fps));
                combo.ItemsSource = items.ToArray();
                combo.SelectedIndex = items.Count - 2;
                _shaderCacheComboInit = false;
            }
            else
            {
                _shaderCacheComboInit = true;
                var currentFps = App.Services.GetRequiredService<DlssPresetService>().GetGlobalDmfgTargetFps();
                var idx = Array.FindIndex(DlssPresetService.DmfgTargetFpsOptions, o => o.Value == currentFps);
                combo.SelectedIndex = idx >= 0 ? idx : 0;
                _shaderCacheComboInit = false;
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.DmfgTargetFpsCombo_Custom] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    private void GlobalReBarEnableCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_shaderCacheComboInit) return;
        if (sender is not ComboBox combo || combo.SelectedIndex < 0) return;
        var presetService = App.Services.GetRequiredService<DlssPresetService>();
        // 0=Auto(Default), 1=Off, 2=On → driver values: Auto=1, Off=0, On=2
        uint mode = combo.SelectedIndex switch { 1 => 0u, 2 => 2u, _ => 1u };
        _ = Task.Run(() => presetService.SetGlobalReBarEnableMode(mode));
        bool reBarOn = mode == 2; // Only On enables size; Auto and Off grey it
        GlobalReBarSizeCombo.IsEnabled = reBarOn;
        GlobalReBarSizeCombo.Opacity = reBarOn ? 1.0 : 0.4;
        if (!reBarOn)
            GlobalReBarSizeCombo.SelectedIndex = 1; // Reset to 1GB (Default)
        // Force detail panel rebuild if a game is selected and the detail panel is visible.
        // Skip while Settings is open — triggering a rebuild here cancels in-flight NVAPI scans
        // and starts new ones that compete on _sessionLock with the settings-page NVAPI reads.
        if (ViewModel.SelectedGame != null && SettingsPanel.Visibility != Microsoft.UI.Xaml.Visibility.Visible)
            DispatcherQueue?.TryEnqueue(() => _detailPanelBuilder?.BuildOverridesPanel(ViewModel.SelectedGame));
    }

    private void GlobalReBarSizeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_shaderCacheComboInit) return;
        if (sender is not ComboBox combo || combo.SelectedIndex < 0) return;
        var options = DlssPresetService.ReBarSizeLimits;
        if (combo.SelectedIndex < options.Length)
        {
            var value = options[combo.SelectedIndex].Value;
            var presetService = App.Services.GetRequiredService<DlssPresetService>();
            _ = Task.Run(() => presetService.SetGlobalReBarSizeLimit(value));
        }
        // Force detail panel rebuild if a game is selected and the detail panel is visible.
        // Skip while Settings is open — triggering a rebuild here cancels in-flight NVAPI scans
        // and starts new ones that compete on _sessionLock with the settings-page NVAPI reads.
        if (ViewModel.SelectedGame != null && SettingsPanel.Visibility != Microsoft.UI.Xaml.Visibility.Visible)
            DispatcherQueue?.TryEnqueue(() => _detailPanelBuilder?.BuildOverridesPanel(ViewModel.SelectedGame));
    }

    private void GlobalVSyncCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_shaderCacheComboInit) return;
        if (sender is not ComboBox combo || combo.SelectedIndex < 0) return;
        var options = DlssPresetService.VSyncModeOptions;
        if (combo.SelectedIndex < options.Length)
        {
            var value = options[combo.SelectedIndex].Value;
            var presetService = App.Services.GetRequiredService<DlssPresetService>();
            _ = Task.Run(() => presetService.SetGlobalVSyncMode(value));
        }
        // Force detail panel rebuild if a game is selected and the detail panel is visible.
        // Skip while Settings is open — triggering a rebuild here cancels in-flight NVAPI scans
        // and starts new ones that compete on _sessionLock with the settings-page NVAPI reads.
        if (ViewModel.SelectedGame != null && SettingsPanel.Visibility != Microsoft.UI.Xaml.Visibility.Visible)
            DispatcherQueue?.TryEnqueue(() => _detailPanelBuilder?.BuildOverridesPanel(ViewModel.SelectedGame));
    }

    private void GlobalPowerModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_shaderCacheComboInit) return;
        if (sender is not ComboBox combo || combo.SelectedIndex < 0) return;
        var options = DlssPresetService.PowerManagementOptions;
        if (combo.SelectedIndex < options.Length)
        {
            var value = options[combo.SelectedIndex].Value;
            var presetService = App.Services.GetRequiredService<DlssPresetService>();
            _ = Task.Run(() => presetService.SetGlobalPowerMode(value));
        }
    }

    private async void CreateMissingNvidiaProfiles_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var presetService = App.Services.GetRequiredService<DlssPresetService>();
            if (!presetService.IsSupported) return;

            var confirm = new ContentDialog
            {
                Title = L("Create missing profiles?"),
                Content = L("RHI will create an NVIDIA driver profile for every game in your library that doesn't have one. Hidden games are skipped and existing profiles are not changed."),
                PrimaryButtonText = L("Create"),
                CloseButtonText = L("Cancel"),
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = Content.XamlRoot,
                RequestedTheme = ElementTheme.Dark,
            };
            if (await DialogService.ShowSafeAsync(confirm) != ContentDialogResult.Primary) return;

            // Copy card data for background thread
            var cardData = ViewModel.AllCards
                .Where(c => !c.IsHidden && !string.IsNullOrEmpty(c.InstallPath))
                .Select(c => (c.GameName, c.InstallPath))
                .ToList();

            // Run profile creation on background thread — may involve exe scanning
            var created = await Task.Run(() =>
            {
                var list = new List<string>();
                foreach (var (gameName, installPath) in cardData)
                {
                    if (presetService.EnsureProfileExists(gameName, installPath))
                        list.Add(gameName);
                }
                return list;
            });

            var content = created.Count > 0
                ? L("Created {0} profile(s):", created.Count) + "\n\n• " + string.Join("\n• ", created)
                : L("All games already have NVIDIA profiles.");

            var dialog = new ContentDialog
            {
                Title = L("Create Missing Profiles"),
                Content = new ScrollViewer
                {
                    Content = new TextBlock { Text = content, TextWrapping = TextWrapping.Wrap, FontSize = 12 },
                    MaxHeight = 400,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                },
                CloseButtonText = L("OK"),
                XamlRoot = Content.XamlRoot,
                RequestedTheme = ElementTheme.Dark,
            };
            await DialogService.ShowSafeAsync(dialog);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.CreateMissingNvidiaProfiles_Click] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    /// <summary>
    /// Text for a DLDSR failure. DLDSR writes its state to C:\ProgramData\RHI and the driver's registry keys, which
    /// need admin rights: without them every apply fails, so say that instead of "check logs".
    /// </summary>
    private static string DldsrFailureText(string action) =>
        VulkanLayerService.IsRunningAsAdmin()
            ? L("RHI couldn't {0}. The log (Settings › Tools & Maintenance › Logs) has the details.", action)
            : L("RHI couldn't {0} because it isn't running as administrator. DLDSR changes need admin rights.", action) + "\n\n"
            + L("Turn on Admin Mode in Settings › General (one Windows prompt, then RHI always starts with admin rights), "
            + "or close RHI and start it with Run as administrator, then try again.");

    private async void ExportNvidiaProfiles_Click(object sender, RoutedEventArgs e)
    {
        try { await BackupNvidiaProfilesAsync(Content.XamlRoot, showResult: true); }
        catch (Exception ex) { CrashReporter.Log($"[MainWindow.ExportNvidiaProfiles_Click] {ex.GetType().Name}: {ex.Message}"); }
    }

    /// <summary>
    /// Writes the NVIDIA driver profile backup (%LocalAppData%/RHI/nvidia_profiles_backup.json). Shared by Settings › Profiles
    /// Backup and the driver update flow. With showResult false it shows nothing. True when a backup was written.
    /// </summary>
    internal async Task<bool> BackupNvidiaProfilesAsync(XamlRoot xamlRoot, bool showResult)
    {
        try
        {
            var presetService = App.Services.GetRequiredService<DlssPresetService>();
            var games = ViewModel.AllCards
                .Where(c => !string.IsNullOrEmpty(c.InstallPath))
                .Select(c => (c.GameName, c.InstallPath))
                .ToList();

            // Run on background thread — FindProfile does exe scanning per game
            var data = await Task.Run(() => presetService.ExportProfiles(games));

            if (data.Count == 0)
            {
                CrashReporter.Log("[MainWindow.BackupNvidiaProfilesAsync] No custom profile settings to back up");
                if (showResult) await DialogService.ShowSafeAsync(new ContentDialog
                {
                    Title = L("Export"),
                    Content = L("No custom profile settings found to export."),
                    CloseButtonText = L("OK"),
                    XamlRoot = xamlRoot,
                    RequestedTheme = ElementTheme.Dark,
                });
                return false;
            }

            var json = System.Text.Json.JsonSerializer.Serialize(data, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
            var path = RhiPaths.Combine("nvidia_profiles_backup.json");
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            System.IO.File.WriteAllText(path, json);

            CrashReporter.Log($"[MainWindow.BackupNvidiaProfilesAsync] Backed up {data.Count} profile(s)");
            if (showResult) await DialogService.ShowSafeAsync(new ContentDialog
            {
                Title = L("Export Complete"),
                Content = L("Exported {0} profile(s) to:", data.Count) + "\n" + path,
                CloseButtonText = L("OK"),
                XamlRoot = xamlRoot,
                RequestedTheme = ElementTheme.Dark,
            });
            return true;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.BackupNvidiaProfilesAsync] Error: {ex.GetType().Name}: {ex.Message}");
            if (showResult) await DialogService.ShowSafeAsync(new ContentDialog
            {
                Title = L("Export Failed"),
                Content = L("An error occurred during export:") + "\n" + ex.Message,
                CloseButtonText = L("OK"),
                XamlRoot = xamlRoot,
                RequestedTheme = ElementTheme.Dark,
            });
        }
        return false;
    }

    private async void ImportNvidiaProfiles_Click(object sender, RoutedEventArgs e)
    {
        try { await RestoreNvidiaProfilesAsync(Content.XamlRoot, confirm: true); }
        catch (Exception ex) { CrashReporter.Log($"[MainWindow.ImportNvidiaProfiles_Click] {ex.GetType().Name}: {ex.Message}"); }
    }

    /// <summary>
    /// Imports nvidia_profiles_backup.json into the driver profiles. Shared by Settings › Profiles Restore and the driver
    /// update flow (which asks its own question first: confirm false). True when the import ran.
    /// </summary>
    internal async Task<bool> RestoreNvidiaProfilesAsync(XamlRoot xamlRoot, bool confirm)
    {
        try
        {
            var path = RhiPaths.Combine("nvidia_profiles_backup.json");

            if (!System.IO.File.Exists(path))
            {
                await DialogService.ShowSafeAsync(new ContentDialog
                {
                    Title = L("Import"),
                    Content = L("No backup file found at:") + "\n" + path + "\n\n" + L("Backup profiles first."),
                    CloseButtonText = L("OK"),
                    XamlRoot = xamlRoot,
                    RequestedTheme = ElementTheme.Dark,
                });
                return false;
            }

            var json = System.IO.File.ReadAllText(path);
            var data = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, object>>(json);
            if (data == null || data.Count == 0) return false;

            // Confirm before proceeding — importing overwrites driver profile settings irreversibly
            bool isAdmin = VulkanLayerService.IsRunningAsAdmin();
            var warningText = L("This will overwrite your current NVIDIA driver profile settings with the saved backup. This cannot be undone.");
            if (!isAdmin)
                warningText += "\n\n" + L("You are not running as admin. Settings that require elevated privileges (e.g. ReBAR) will not be restored. Run RHI as admin to import all settings.");

            if (confirm)
            {
            var confirmResult = await DialogService.ShowSafeAsync(new ContentDialog
            {
                Title = L("Restore Profiles"),
                Content = new TextBlock
                {
                    Text = warningText,
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 12,
                },
                PrimaryButtonText = L("Import"),
                CloseButtonText = L("Cancel"),
                XamlRoot = xamlRoot,
                RequestedTheme = ElementTheme.Dark,
            });
            if (confirmResult != ContentDialogResult.Primary) return false;
            }

            // Show progress dialog
            var progressText = new TextBlock
            {
                Text = L("Importing profiles..."),
                FontSize = 12,
                Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush),
                TextWrapping = TextWrapping.Wrap,
            };
            var progressPanel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
            progressPanel.Children.Add(new ProgressRing { IsActive = true, Width = 20, Height = 20 });
            progressPanel.Children.Add(progressText);

            var progressDialog = new ContentDialog
            {
                Title = L("Importing..."),
                Content = progressPanel,
                XamlRoot = xamlRoot,
                RequestedTheme = ElementTheme.Dark,
            };

            await using var progressSession = await DialogService.ShowProgressAsync(progressDialog);
            if (progressSession == null) return false;

            var presetService = App.Services.GetRequiredService<DlssPresetService>();
            var count = await Task.Run(() => presetService.ImportProfiles(data));

            await progressSession.DisposeAsync();

            // Refresh settings page to reflect imported global values
            await _settingsHandler.RefreshGlobalNvidiaSettingsAsync();

            await DialogService.ShowSafeAsync(new ContentDialog
            {
                Title = L("Import Complete"),
                Content = L("Imported {0} profile(s) from backup.", count),
                CloseButtonText = L("OK"),
                XamlRoot = xamlRoot,
                RequestedTheme = ElementTheme.Dark,
            });
            return true;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.RestoreNvidiaProfilesAsync] Unhandled error — {ex.Message}\n{ex.StackTrace}");
            return false;
        }
    }

    private async void DigitalVibrance_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var displays = DigitalVibranceService.EnumerateDisplays();
            if (displays.Count == 0)
            {
                await DialogService.ShowSafeAsync(new ContentDialog
                {
                    Title = L("Digital Vibrance"),
                    Content = L("No NVIDIA displays detected. Digital Vibrance requires an NVIDIA GPU with compatible drivers."),
                    CloseButtonText = L("OK"),
                    XamlRoot = Content.XamlRoot,
                    RequestedTheme = ElementTheme.Dark,
                });
                return;
            }

            var settings = ViewModel.Settings;
            var panel = new StackPanel { Spacing = 16, MinWidth = 320 };

            // Display selector
            var displayCombo = new ComboBox
            {
                FontSize = 12,
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            foreach (var d in displays)
                displayCombo.Items.Add(d.Name);
            displayCombo.SelectedIndex = 0;

            var displayLabel = new TextBlock
            {
                Text = L("Monitor"),
                FontSize = 11,
                Foreground = UIFactory.Brush(ResourceKeys.InlineDescriptionBrush),
            };

            // Slider + value display
            var sliderValueText = new TextBlock
            {
                FontSize = 13,
                Foreground = UIFactory.Brush(ResourceKeys.TextPrimaryBrush),
                HorizontalAlignment = HorizontalAlignment.Right,
            };
            var slider = new Slider
            {
                Minimum = 0,
                Maximum = 100,
                StepFrequency = 1,
                Value = 50,
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            sliderValueText.Text = $"{(int)slider.Value}%";

            var sliderLabel = new TextBlock
            {
                Text = L("Digital Vibrance (0 = desaturated, 50 = neutral, 100 = maximum)"),
                FontSize = 11,
                Foreground = UIFactory.Brush(ResourceKeys.InlineDescriptionBrush),
                TextWrapping = TextWrapping.Wrap,
            };

            // Load current level for the first display
            var currentLevel = DigitalVibranceService.GetLevel(displays[0].Index);
            slider.Value = currentLevel;
            sliderValueText.Text = $"{currentLevel}%";

            // Slider change — apply immediately
            slider.ValueChanged += (s, args) =>
            {
                var level = (int)args.NewValue;
                sliderValueText.Text = $"{level}%";
                var selectedIdx = displayCombo.SelectedIndex;
                if (selectedIdx >= 0 && selectedIdx < displays.Count)
                    DigitalVibranceService.SetLevel(displays[selectedIdx].Index, level);
            };

            // Display combo change — load the level for the newly selected display
            displayCombo.SelectionChanged += (s, args) =>
            {
                var idx = displayCombo.SelectedIndex;
                if (idx >= 0 && idx < displays.Count)
                {
                    var level = DigitalVibranceService.GetLevel(displays[idx].Index);
                    slider.Value = level;
                    sliderValueText.Text = $"{level}%";
                }
            };

            // Buttons row
            var saveBtn = new Button
            {
                Content = L("Save"),
                Background = UIFactory.Brush(ResourceKeys.AccentBlueBgBrush),
                Foreground = UIFactory.Brush(ResourceKeys.AccentBlueBrush),
                BorderBrush = UIFactory.Brush(ResourceKeys.AccentBlueBorderBrush),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(16, 6, 16, 6),
                FontSize = 12,
            };
            var resetBtn = new Button
            {
                Content = L("Reset to 50"),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(16, 6, 16, 6),
                FontSize = 12,
            };
            var btnRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            btnRow.Children.Add(saveBtn);
            btnRow.Children.Add(resetBtn);

            var statusText = new TextBlock
            {
                FontSize = 11,
                Foreground = UIFactory.Brush(ResourceKeys.InlineDescriptionBrush),
            };

            // Save button — persist current slider value for the selected display
            saveBtn.Click += (s, args) =>
            {
                var idx = displayCombo.SelectedIndex;
                if (idx >= 0 && idx < displays.Count)
                {
                    var level = (int)slider.Value;
                    settings.DigitalVibranceSettings[displays[idx].Index.ToString()] = level;
                    ViewModel.SaveSettingsPublic();
                    statusText.Text = L("Saved: Display {0} = {1}%", displays[idx].Name, level);
                    CrashReporter.Log($"[DigitalVibrance_Click] Saved display {displays[idx].Index} ({displays[idx].Name}) = {level}");
                }
            };

            // Reset button — set slider to 50, apply, and persist
            resetBtn.Click += (s, args) =>
            {
                slider.Value = 50;
                var idx = displayCombo.SelectedIndex;
                if (idx >= 0 && idx < displays.Count)
                {
                    DigitalVibranceService.SetLevel(displays[idx].Index, 50);
                    settings.DigitalVibranceSettings[displays[idx].Index.ToString()] = 50;
                    ViewModel.SaveSettingsPublic();
                    statusText.Text = L("Reset: Display {0} = 50% (neutral)", displays[idx].Name);
                }
            };

            // Build the panel
            panel.Children.Add(displayLabel);
            panel.Children.Add(displayCombo);
            panel.Children.Add(sliderLabel);

            var sliderRow = new Grid();
            sliderRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            sliderRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(slider, 0);
            Grid.SetColumn(sliderValueText, 1);
            sliderRow.Children.Add(slider);
            sliderRow.Children.Add(sliderValueText);
            panel.Children.Add(sliderRow);

            panel.Children.Add(btnRow);
            panel.Children.Add(statusText);

            var dialog = new ContentDialog
            {
                Title = L("Digital Vibrance"),
                Content = panel,
                CloseButtonText = L("Close"),
                XamlRoot = Content.XamlRoot,
                RequestedTheme = ElementTheme.Dark,
            };

            await DialogService.ShowSafeAsync(dialog);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DigitalVibrance_Click] Error — {ex.GetType().Name}: {ex.Message}");
        }
    }

    private async void ResetAllNvidiaProfiles_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var confirmDialog = new ContentDialog
            {
                Title = L("Reset all game profiles?"),
                Content = new TextBlock
                {
                    Text = L("This will remove ALL per-game NVIDIA driver profile overrides (DLSS/Streamline versions, presets, render scales, ReBAR, VSync, Smooth Motion, Low Latency, Power Mode — everything) AND reset global settings (Shader Cache, G-Sync, Refresh Rate, ReBAR) to defaults.\n\nAll profiles will return to NVIDIA factory defaults. This cannot be undone."),
                    TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap,
                    FontSize = 13,
                },
                PrimaryButtonText = L("Reset All"),
                CloseButtonText = L("Cancel"),
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = Content.XamlRoot,
                RequestedTheme = ElementTheme.Dark,
            };
            var result = await DialogService.ShowSafeAsync(confirmDialog);
            if (result != ContentDialogResult.Primary) return;

            try
            {
                var presetSvc = _dlssPresetService;
                var gamesList = ViewModel.AllCards
                    .Where(c => !string.IsNullOrEmpty(c.InstallPath))
                    .Select(c => (c.GameName, c.InstallPath!))
                    .ToList();

                // Show progress dialog
                var progressPanel = new StackPanel { Spacing = 8 };
                var progressRing = new ProgressRing { IsActive = true, Width = 20, Height = 20 };
                var progressText = new TextBlock { Text = L("Preparing..."), FontSize = 13, Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush) };
                var progressRow = new StackPanel { Orientation = Microsoft.UI.Xaml.Controls.Orientation.Horizontal, Spacing = 12 };
                progressRow.Children.Add(progressRing);
                progressRow.Children.Add(progressText);
                progressPanel.Children.Add(progressRow);

                var progressDialog = new ContentDialog
                {
                    Title = L("Resetting..."),
                    Content = progressPanel,
                    XamlRoot = Content.XamlRoot,
                    RequestedTheme = ElementTheme.Dark,
                };

                await using var progressSession = await DialogService.ShowProgressAsync(progressDialog);
                if (progressSession == null) return;

                int resetCount = 0;
                await Task.Run(() =>
                {
                    for (int i = 0; i < gamesList.Count; i++)
                    {
                        var (gameName, installPath) = gamesList[i];
                        DispatcherQueue?.TryEnqueue(() =>
                            progressText.Text = $"[{i + 1}/{gamesList.Count}] {gameName}");
                        try
                        {
                            if (presetSvc.RestoreProfileDefaults(gameName, installPath))
                                resetCount++;
                        }
                        catch (Exception) { /* Safe to ignore: per-game loop over the whole library; failures are reflected in the reset count shown to the user. */ }
                    }

                    // Reset global profile
                    DispatcherQueue?.TryEnqueue(() =>
                        progressText.Text = L("Resetting global settings..."));
                    presetSvc.ResetGlobalProfile();
                });

                await progressSession.DisposeAsync();

                // Refresh all cards so the detail panel reflects cleared presets
                foreach (var card in ViewModel.AllCards)
                    card.NotifyAll();

                // Rebuild the detail panel for the selected game to refresh NVIDIA section
                if (ViewModel.SelectedGame != null)
                {
                    PopulateDetailPanel(ViewModel.SelectedGame);
                    _detailPanelBuilder.BuildOverridesPanel(ViewModel.SelectedGame);
                }

                // Re-initialize the Global Nvidia Settings combos to reflect cleared values
                await _settingsHandler.RefreshGlobalNvidiaSettingsAsync();

                await DialogService.ShowSafeAsync(new ContentDialog
                {
                    Title = L("Profiles Reset"),
                    Content = L("Reset {0} game profile(s) and global settings to factory defaults.", resetCount),
                    CloseButtonText = L("OK"),
                    XamlRoot = Content.XamlRoot,
                    RequestedTheme = ElementTheme.Dark,
                });
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[ResetAllNvidiaProfiles_Click] Error: {ex.GetType().Name}: {ex.Message}");
                await DialogService.ShowSafeAsync(new ContentDialog
                {
                    Title = L("Reset Failed"),
                    Content = L("Error: {0}", ex.Message),
                    CloseButtonText = L("OK"),
                    XamlRoot = Content.XamlRoot,
                    RequestedTheme = ElementTheme.Dark,
                });
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.ResetAllNvidiaProfiles_Click] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    private async void ClearNvidiaShaderCache_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var confirmDialog = new ContentDialog
            {
                Title = L("Clear NVIDIA Shader Cache"),
                Content = L("This will permanently delete the NVIDIA DXCache and GLCache folders. This cannot be undone.\n\nAll games will need to rebuild their shader caches on next launch, which may cause brief stuttering or longer load times the first time. This can fix shader corruption, persistent stuttering, or graphical issues after driver updates."),
                PrimaryButtonText = L("Clear"),
                CloseButtonText = L("Cancel"),
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = Content.XamlRoot,
                RequestedTheme = ElementTheme.Dark,
            };

            var result = await DialogService.ShowSafeAsync(confirmDialog);
            if (result != ContentDialogResult.Primary) return;

            int filesDeleted = 0;
            int filesFailed = 0;
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var cachePaths = new[]
            {
                Path.Combine(localAppData, "NVIDIA", "DXCache"),
                Path.Combine(localAppData, "NVIDIA", "GLCache"),
            };

            foreach (var path in cachePaths)
            {
                if (!Directory.Exists(path)) continue;
                try
                {
                    foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                    {
                        try { File.Delete(file); filesDeleted++; }
                        catch { filesFailed++; }
                    }
                    // Try to remove empty subdirectories
                    foreach (var dir in Directory.EnumerateDirectories(path, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length))
                    {
                        try { Directory.Delete(dir); } catch (Exception) { /* Safe to ignore: per-directory cleanup loop; non-empty or locked directories are expected and left in place. */ }
                    }
                }
                catch (Exception ex)
                {
                    CrashReporter.Log($"[ClearNvidiaShaderCache] Error enumerating '{path}': {ex.Message}");
                }
            }

            var message = filesFailed > 0
                ? L("Shader cache folders cleared. {0} files deleted, {1} files skipped (in use by running games). Shaders will recompile on next game launch.", filesDeleted, filesFailed)
                : L("Shader cache folders cleared. {0} files deleted. Shaders will recompile on next game launch.", filesDeleted);

            await DialogService.ShowSafeAsync(new ContentDialog
            {
                Title = L("Shader Cache Cleared"),
                Content = message,
                CloseButtonText = L("OK"),
                XamlRoot = Content.XamlRoot,
                RequestedTheme = ElementTheme.Dark,
            });
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.ClearNvidiaShaderCache_Click] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    private async void DlssIndicatorCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        try
        {
            if (_dlssIndicatorInitializing) return;
            if (sender is not ComboBox combo || combo.SelectedIndex < 0) return;

            // 0 = Off (0x0), 1 = On (0x400)
            uint value = combo.SelectedIndex == 1 ? 0x400u : 0u;

            try
            {
                // Writing to HKLM requires admin — use a reg.exe process with elevation
                var regValue = value.ToString();
                var psi = new System.Diagnostics.ProcessStartInfo("reg.exe",
                    $"add \"HKLM\\SOFTWARE\\NVIDIA Corporation\\Global\\NGXCore\" /v ShowDlssIndicator /t REG_DWORD /d {regValue} /f")
                {
                    UseShellExecute = true,
                    Verb = "runas",
                    CreateNoWindow = true,
                };
                var proc = System.Diagnostics.Process.Start(psi);
                if (proc != null)
                {
                    await proc.WaitForExitAsync();
                    _crashReporter.Log($"[DlssIndicatorCombo] Set ShowDlssIndicator to {value} (exit code: {proc.ExitCode})");
                }
            }
            catch (System.ComponentModel.Win32Exception)
            {
                // User cancelled UAC — revert the combo without re-triggering the handler
                _crashReporter.Log("[DlssIndicatorCombo] UAC cancelled — reverting selection");
                _dlssIndicatorInitializing = true;
                combo.SelectedIndex = combo.SelectedIndex == 0 ? 1 : 0;
                _dlssIndicatorInitializing = false;
            }
            catch (Exception ex)
            {
                _crashReporter.Log($"[DlssIndicatorCombo] Failed to set registry — {ex.Message}");
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.DlssIndicatorCombo_SelectionChanged] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    private void GSyncIndicatorCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_dlssIndicatorInitializing) return;
        if (sender is not ComboBox combo || combo.SelectedIndex < 0) return;
        bool enabled = combo.SelectedIndex == 1; // 0=Off, 1=On
        var presetService = App.Services.GetRequiredService<DlssPresetService>();
        _ = Task.Run(() => presetService.SetGSyncIndicator(enabled));
    }

    private void AutoUpdateDlssCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not ComboBox combo || combo.SelectedIndex < 0) return;
        ViewModel.Settings.AutoUpdateDlss = combo.SelectedIndex == 1;
        ViewModel.SaveSettingsPublic();
    }

    private void AutoUpdateStreamlineCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not ComboBox combo || combo.SelectedIndex < 0) return;
        ViewModel.Settings.AutoUpdateStreamline = combo.SelectedIndex == 1;
        ViewModel.SaveSettingsPublic();
    }

    private void AutoUpdateComponentsCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not ComboBox combo || combo.SelectedIndex < 0) return;
        ViewModel.Settings.AutoUpdateComponents = combo.SelectedIndex == 1;
        ViewModel.SaveSettingsPublic();
    }

    private void BackgroundUpdateChecksCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not ComboBox combo || combo.SelectedIndex < 0) return;
        ViewModel.Settings.BackgroundUpdateChecks = combo.SelectedIndex == 1 ? "Minimal" : "On";
        ViewModel.SaveSettingsPublic();
    }

    private void HdrAutoToggleCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not ComboBox combo || combo.SelectedIndex < 0) return;
        ViewModel.Settings.HdrAutoToggle = combo.SelectedIndex == 1;
        ViewModel.SaveSettingsPublic();
    }

    private async void HdrSelectMonitors_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var displays = HdrToggleService.GetAllDisplays();
            if (displays.Count == 0) return;

            var currentSelection = ViewModel.Settings.HdrTargetDisplays;
            var panel = new StackPanel { Spacing = 8 };
            var checkBoxes = new List<(CheckBox cb, uint targetId)>();

            foreach (var display in displays)
            {
                var cb = new CheckBox
                {
                    Content = display.Name + (display.HdrSupported ? "" : " " + L("(no HDR)")),
                    IsChecked = currentSelection.Contains(display.TargetId),
                    IsEnabled = display.HdrSupported,
                    FontSize = 13,
                };
                checkBoxes.Add((cb, display.TargetId));
                panel.Children.Add(cb);
            }

            panel.Children.Add(new TextBlock
            {
                Text = L("Leave all unchecked to enable HDR on the primary display only."),
                FontSize = 11,
                Foreground = UIFactory.Brush(ResourceKeys.InlineDescriptionBrush),
                Margin = new Thickness(0, 4, 0, 0),
            });

            var dialog = new ContentDialog
            {
                Title = L("Select HDR Monitors"),
                Content = panel,
                PrimaryButtonText = L("Save"),
                CloseButtonText = L("Cancel"),
                XamlRoot = Content.XamlRoot,
                RequestedTheme = ElementTheme.Dark,
            };

            var result = await DialogService.ShowSafeAsync(dialog);
            if (result != ContentDialogResult.Primary) return;

            var selected = checkBoxes
                .Where(x => x.cb.IsChecked == true)
                .Select(x => x.targetId)
                .ToList();

            ViewModel.Settings.HdrTargetDisplays = selected;
            ViewModel.SaveSettingsPublic();
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.HdrSelectMonitors_Click] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    private void PerGameScreenshotCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not ComboBox combo || combo.SelectedIndex < 0) return;
        ViewModel.Settings.PerGameScreenshotFolders = combo.SelectedIndex == 1;
        ViewModel.SaveSettingsPublic();
    }

    private void RsVariableListUseTabsCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not ComboBox combo || combo.SelectedIndex < 0) return;
        // 0 = Tabs (true), 1 = Tree (false)
        ViewModel.Settings.RsVariableListUseTabs = combo.SelectedIndex == 0;
        ViewModel.SaveSettingsPublic();
    }

    private void DropHelperCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not ComboBox combo || combo.SelectedIndex < 0) return;
        if (_dlssIndicatorInitializing) return; // Don't fire during init
        ViewModel.Settings.DropHelperEnabled = combo.SelectedIndex == 1;
        ViewModel.SaveSettingsPublic();
    }

    private void CloseToTrayCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ViewModel?.Settings == null || ViewModel.Settings.IsLoadingSettings || TrayComboInitializing) return;
        var closeToTray = ((ComboBox)sender).SelectedIndex == 1;
        if (closeToTray == ViewModel.Settings.CloseToTray) return;
        ViewModel.Settings.CloseToTray = closeToTray;
        ViewModel.SaveSettingsPublic();

        // Initialize tray icon immediately if enabling and not yet created
        if (ViewModel.Settings.CloseToTray && !TrayIconService.IsInitialized)
        {
            TrayIconService.Initialize(
                _windowStateManager.Hwnd,
                onShowWindow: () => { BringToFront(); },
                onExit: () => { _forceClose = true; this.Close(); },
                onLaunchGame: (name) =>
                {
                    var card = ViewModel.AllCards.FirstOrDefault(c =>
                        c.GameName.Equals(name, StringComparison.OrdinalIgnoreCase));
                    if (card != null)
                        DispatcherQueue.TryEnqueue(async () => await LaunchGameAsync(card));
                });
            TrayIconService.UpdateRecentGames(ViewModel.Settings.RecentGamesMenu ? ViewModel.Settings.RecentLaunches : new List<string>());
        }
    }

    private void RecentGamesCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ViewModel?.Settings == null || ViewModel.Settings.IsLoadingSettings || TrayComboInitializing) return;
        var recentGames = ((ComboBox)sender).SelectedIndex == 1;
        if (recentGames == ViewModel.Settings.RecentGamesMenu) return;
        ViewModel.Settings.RecentGamesMenu = recentGames;
        ViewModel.SaveSettingsPublic();
        // Update jump list immediately
        if (ViewModel.Settings.RecentGamesMenu)
            _ = Task.Run(() => TrayIconService.UpdateJumpList(ViewModel.Settings.RecentLaunches));
        else
            _ = Task.Run(() => TrayIconService.ClearJumpList());
    }

    private void StartWithWindowsCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ViewModel?.Settings == null || ViewModel.Settings.IsLoadingSettings || TrayComboInitializing) return;
        var enabled = ((ComboBox)sender).SelectedIndex == 1;
        // Ignore if the value matches what's already persisted — guards against WinUI
        // delivering queued SelectionChanged events after async continuations resume.
        if (enabled == ViewModel.Settings.StartWithWindows) return;
        ViewModel.Settings.StartWithWindows = enabled;
        ViewModel.SaveSettingsPublic();

        // Update registry Run key
        try
        {
            const string keyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
            const string valueName = "RHI";
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(keyPath, writable: true);
            if (key == null) return;

            if (enabled)
            {
                var exePath = Environment.ProcessPath ?? System.Reflection.Assembly.GetExecutingAssembly().Location;
                key.SetValue(valueName, $"\"{exePath}\" --minimized");
                CrashReporter.Log("[StartWithWindows] Registry Run key added");
            }
            else
            {
                key.DeleteValue(valueName, throwOnMissingValue: false);
                CrashReporter.Log("[StartWithWindows] Registry Run key removed");
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[StartWithWindows] Failed to update registry: {ex.Message}");
        }
    }

    private void HdrToggle_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not GameCardViewModel card) return;
        if (ToggleHdrForDisplayMode(card)) return; // its display mode sets HDR: flip it for the current mode

        var overrides = _gameNameService.HdrToggleOverrides;
        var current = overrides.TryGetValue(card.GameName, out var v) ? v : null;

        // Resolve current effective state and flip it
        bool currentlyActive = current != null
            ? string.Equals(current, "On", StringComparison.OrdinalIgnoreCase)
            : ViewModel.Settings.HdrAutoToggle;

        string newValue = currentlyActive ? "Off" : "On";
        overrides[card.GameName] = newValue;

        ViewModel.SaveSettingsPublic();

        // Update button visual
        bool hdrActive = string.Equals(newValue, "On", StringComparison.OrdinalIgnoreCase);
        DetailHdrToggleText.Text = "HDR";
        DetailHdrToggleBtn.Background = hdrActive
            ? UIFactory.Brush(ResourceKeys.AccentPurpleBgBrush)
            : UIFactory.Brush(ResourceKeys.SurfaceOverlayBrush);
        DetailHdrToggleBtn.BorderBrush = hdrActive
            ? UIFactory.Brush(ResourceKeys.AccentPurpleBorderBrush)
            : UIFactory.Brush(ResourceKeys.BorderSubtleBrush);
        DetailHdrToggleText.Foreground = hdrActive
            ? UIFactory.Brush(ResourceKeys.AccentPurpleBrush)
            : UIFactory.Brush(ResourceKeys.ChipTextBrush);
        ToolTipService.SetToolTip(DetailHdrToggleBtn, DetailPanelBuilder.HdrToggleTooltip(hdrActive, isOverride: true));
    }

    // ── Resolution Auto-Toggle handlers ───────────────────────────────────────

    private void ResAutoToggleCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not ComboBox combo || combo.SelectedIndex < 0) return;
        ViewModel.Settings.ResolutionAutoToggle = combo.SelectedIndex == 1;
        ViewModel.SaveSettingsPublic();
    }

    private bool _colorDisplayComboInit;

    private async void ColorDisplayCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        try
        {
            if (_colorDisplayComboInit) return;
            if (sender is not ComboBox combo) return;
            if (combo.SelectedItem is not NvColorService.NvDisplay display) return;

            var displayId = display.DisplayId;
            // Read current colour settings off the UI thread (raw NVAPI call)
            var colorData = await Task.Run(() => NvColorService.GetColorData(displayId));
            if (IsShuttingDown || combo.SelectedItem is not NvColorService.NvDisplay current || current.DisplayId != displayId)
                return;

            _colorDisplayComboInit = true;
            if (colorData != null)
            {
                string[] depthItems = { "8 bpc", "10 bpc", "12 bpc" };
                string[] rangeItems = { "Full", "Limited" };
                var depthLabel = NvColorService.BpcToLabel(colorData.Bpc);
                var rangeLabel = NvColorService.DynamicRangeToLabel(colorData.DynamicRange);
                int di = Array.IndexOf(depthItems, depthLabel);
                int ri = Array.IndexOf(rangeItems, rangeLabel);
                ColorDepthCombo.SelectedIndex = di >= 0 ? di : 1;  // default 10 bpc
                ColorRangeCombo.SelectedIndex = ri >= 0 ? ri : 0;  // default Full
            }
            _colorDisplayComboInit = false;
        }
        catch (Exception ex)
        {
            _colorDisplayComboInit = false;
            CrashReporter.Log($"[MainWindow.ColorDisplayCombo_SelectionChanged] {ex.Message}");
        }
    }

    /// <summary>Explains why the driver refused the colour settings, from its NVAPI status.</summary>
    private static string ColorApplyFailureText(string displayName, string depth, string range, int status) => status switch
    {
        NvColorService.NVAPI_NOT_SUPPORTED or NvColorService.NVAPI_INVALID_ARGUMENT =>
            L("{0} doesn't support {1} with {2} range at its current resolution and refresh rate. "
            + "Pick a lower colour depth, or lower the refresh rate if the monitor only offers it at lower ones.", displayName, depth, range),
        NvColorService.NVAPI_INVALID_USER_PRIVILEGE =>
            L("Couldn't apply colour settings to {0}: the NVIDIA driver needs RHI to run as administrator. Turn on Admin Mode in Settings.", displayName),
        NvColorService.StatusNotAvailable =>
            L("Couldn't apply colour settings to {0}: the NVIDIA driver interface isn't available.", displayName),
        _ => L("The NVIDIA driver couldn't apply {0}, {1} to {2} (error {3}).", depth, range, displayName, status),
    };

    private async void ColorApplyBtn_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (ColorDisplayCombo.SelectedItem is not NvColorService.NvDisplay display) return;

            var depthLabel = (ColorDepthCombo.SelectedItem as ComboBoxItem)?.Content as string
                          ?? ColorDepthCombo.SelectedItem as string ?? "10 bpc";
            var rangeLabel = (ColorRangeCombo.SelectedItem as ComboBoxItem)?.Content as string
                          ?? ColorRangeCombo.SelectedItem as string ?? "Full";

            byte bpc = NvColorService.LabelToBpc(depthLabel);
            byte dr  = NvColorService.LabelToDynamicRange(rangeLabel);

            var (ok, status) = await Task.Run(() =>
            {
                bool applied = NvColorService.SetColorData(display.DisplayId, bpc, dr, out int s);
                return (applied, s);
            });

            var dialog = new ContentDialog
            {
                Title   = L("Output Colour Settings"),
                Content = ok
                    ? L("Applied to {0}: {1}, {2}.", display.Name, depthLabel, rangeLabel)
                    : ColorApplyFailureText(display.Name, depthLabel, rangeLabel, status),
                CloseButtonText = L("OK"),
                XamlRoot        = Content.XamlRoot,
                RequestedTheme  = ElementTheme.Dark,
            };
            await DialogService.ShowSafeAsync(dialog);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.ColorApplyBtn_Click] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    private async void ResSelectMonitors_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var displays = HdrToggleService.GetAllDisplays();
            if (displays.Count == 0) return;

            var currentSelection = ViewModel.Settings.ResTargetDisplays;
            var panel = new StackPanel { Spacing = 8 };
            var checkBoxes = new List<(CheckBox cb, uint targetId)>();

            foreach (var display in displays)
            {
                var cb = new CheckBox
                {
                    Content = display.Name,
                    IsChecked = currentSelection.Contains(display.TargetId),
                    FontSize = 13,
                };
                checkBoxes.Add((cb, display.TargetId));
                panel.Children.Add(cb);
            }

            panel.Children.Add(new TextBlock
            {
                Text = L("Leave all unchecked to change resolution on the primary display only."),
                FontSize = 11,
                Foreground = UIFactory.Brush(ResourceKeys.InlineDescriptionBrush),
                Margin = new Thickness(0, 4, 0, 0),
            });

            var dialog = new ContentDialog
            {
                Title = L("Select Resolution Monitors"),
                Content = panel,
                PrimaryButtonText = L("Save"),
                CloseButtonText = L("Cancel"),
                XamlRoot = Content.XamlRoot,
                RequestedTheme = ElementTheme.Dark,
            };

            var result = await DialogService.ShowSafeAsync(dialog);
            if (result != ContentDialogResult.Primary) return;

            var selected = checkBoxes
                .Where(x => x.cb.IsChecked == true)
                .Select(x => x.targetId)
                .ToList();

            ViewModel.Settings.ResTargetDisplays = selected;
            ViewModel.SaveSettingsPublic();
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.ResSelectMonitors_Click] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    private void ResolutionTargetCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not ComboBox combo) return;
        var key = (combo.SelectedItem as ResolutionToggleService.DisplayResolution)?.Key
               ?? combo.SelectedItem as string;
        if (string.IsNullOrEmpty(key)) return;
        ViewModel.Settings.ResolutionTarget = key;
        ViewModel.SaveSettingsPublic();
    }

    private void ResToggle_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not GameCardViewModel card) return;
        if (ToggleResForDisplayMode(card)) return;

        var overrides = _gameNameService.ResToggleOverrides;
        var current = overrides.TryGetValue(card.GameName, out var v) ? v : null;

        bool currentlyActive = current != null
            ? string.Equals(current, "On", StringComparison.OrdinalIgnoreCase)
            : ViewModel.Settings.ResolutionAutoToggle;

        string newValue = currentlyActive ? "Off" : "On";
        overrides[card.GameName] = newValue;
        ViewModel.SaveSettingsPublic();

        bool resActive = string.Equals(newValue, "On", StringComparison.OrdinalIgnoreCase);
        DetailResToggleText.Text = "RES";
        DetailResToggleBtn.Background = resActive
            ? UIFactory.Brush(ResourceKeys.AccentPurpleBgBrush)
            : UIFactory.Brush(ResourceKeys.SurfaceOverlayBrush);
        DetailResToggleBtn.BorderBrush = resActive
            ? UIFactory.Brush(ResourceKeys.AccentPurpleBorderBrush)
            : UIFactory.Brush(ResourceKeys.BorderSubtleBrush);
        DetailResToggleText.Foreground = resActive
            ? UIFactory.Brush(ResourceKeys.AccentPurpleBrush)
            : UIFactory.Brush(ResourceKeys.ChipTextBrush);
        ToolTipService.SetToolTip(DetailResToggleBtn, DetailPanelBuilder.ResToggleTooltip(resActive, isOverride: true));
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // DLDSR Control Handlers
    // ═══════════════════════════════════════════════════════════════════════════

    private async void DldsrInfoBtn_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var content = new StackPanel { Spacing = 12, MaxWidth = 480 };

            content.Children.Add(new TextBlock
            {
                Text = L("How DLDSR Control Works"),
                FontSize = 14,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = UIFactory.Brush(ResourceKeys.TextPrimaryBrush),
            });

            content.Children.Add(new TextBlock
            {
                Text = L("DLDSR (Deep Learning Dynamic Super Resolution) renders games at higher resolutions and downscales with AI for sharper image quality. This feature lets you switch DLDSR presets without opening NVIDIA Control Panel.\n\n" +
                       "DLDSR uses a Lanczos algorithm — less jaggies, more stable, but can look slightly painterly. Standard DSR uses a Gaussian filter — more natural but with more aliasing. DLDSR is generally sharper than DSR at equivalent settings.\n\n" +
                       "Recommended factors: DLDSR 2.25x offers the best balance of quality and performance. DSR 4.00x uses significantly more VRAM. DLDSR 1.78x is the most VRAM-friendly option."),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush),
            });

            content.Children.Add(new TextBlock
            {
                Text = L("Initial Setup (One Time)"),
                FontSize = 13,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = UIFactory.Brush(ResourceKeys.AccentTealBrush),
                Margin = new Thickness(0, 4, 0, 0),
            });

            content.Children.Add(new TextBlock
            {
                Text = L("1. Open NVIDIA Control Panel → Manage 3D Settings → Global Settings\n" +
                       "2. Find \"DSR - Factors\" and enable the DLDSR factors you want (e.g. 1.78x DL, 2.25x DL)\n" +
                       "3. Click Apply and wait for the ~15 second display blackout\n" +
                       "4. Come back here and click \"Capture Current\" to save this state\n" +
                       "5. Repeat steps 2-4 for each DLDSR configuration you want to save (e.g. \"Off\", \"2.25x only\", \"1.78x + 2.25x\")"),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush),
            });

            content.Children.Add(new TextBlock
            {
                Text = L("Daily Use"),
                FontSize = 13,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = UIFactory.Brush(ResourceKeys.AccentTealBrush),
                Margin = new Thickness(0, 4, 0, 0),
            });

            content.Children.Add(new TextBlock
            {
                Text = L("Select a saved state from the dropdown and click Apply. RHI writes the registry values directly and triggers a display reset (~15 seconds of blackout while the driver reinitializes)."),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush),
            });

            content.Children.Add(new TextBlock
            {
                Text = L("DSR Smoothness"),
                FontSize = 13,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = UIFactory.Brush(ResourceKeys.AccentTealBrush),
                Margin = new Thickness(0, 4, 0, 0),
            });

            content.Children.Add(new TextBlock
            {
                Text = L("Controls the sharpening/smoothing applied during downscale. 100 = no sharpening (pure Lanczos downscale). Lower values add sharpening — the image gets progressively sharper as you reduce it.\n\n" +
                       "Recommended DLDSR smoothness values (from r/MotionClarity):\n" +
                       "  • 100 — No sharpening\n" +
                       "  • 80 — Sharp without artifacts\n" +
                       "  • 75 — Clear\n" +
                       "  • 65 — Clearer\n" +
                       "  • 55-65 — Similar clarity to DSR 4.00x at 0% (recommended range)\n" +
                       "  • 45 — As sharp as DSR 4.00x everywhere\n\n" +
                       "Note: DLDSR uses a Lanczos algorithm — it is naturally much sharper than standard DSR (Gaussian), so it requires higher smoothness values for a comparable look.\n\n" +
                       "Changing smoothness causes the same ~15 second display blackout as applying a full state. Tip: set smoothness first, then click Apply — both will apply together in a single restart."),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush),
            });

            var scrollViewer = new ScrollViewer
            {
                Content = content,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                MaxHeight = 520,
                Padding = new Thickness(0, 0, 16, 0),
            };

            var dialog = new ContentDialog
            {
                Title = L("DLDSR Control"),
                Content = scrollViewer,
                CloseButtonText = L("Got it"),
                XamlRoot = Content.XamlRoot,
            };
            await DialogService.ShowSafeAsync(dialog);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.DldsrInfoBtn_Click] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    private async void DldsrApplyBtn_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (DldsrStateCombo.SelectedItem is not string selectedLabel || string.IsNullOrEmpty(selectedLabel))
                return;

            var confirm = new ContentDialog
            {
                Title = L("Apply DLDSR state?"),
                Content = new TextBlock
                {
                    Text = L("Your screen will go black for about 15 seconds while the driver applies '{0}'.", selectedLabel) + "\n\n"
                        + GSyncMonitorService.OverclockResetNote,
                    TextWrapping = TextWrapping.Wrap,
                },
                PrimaryButtonText = L("Apply"),
                CloseButtonText = L("Cancel"),
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = Content.XamlRoot,
                RequestedTheme = ElementTheme.Dark,
            };
            if (await DialogService.ShowSafeAsync(confirm) != ContentDialogResult.Primary) return;

            DldsrApplyBtn.IsEnabled = false;
            DldsrApplyBtn.Content = L("Applying...");

            try
            {
                var dldsrService = App.Services.GetRequiredService<IDldsrService>();
                var success = await dldsrService.ApplyStateAsync(selectedLabel, smoothnessOverride: (int)DldsrSmoothnessSlider.Value);
                if (success)
                {
                    _crashReporter.Log($"[DLDSR] Applied state '{selectedLabel}'");
                    // Give the driver a moment to fully initialize and write registry values
                    await Task.Delay(500);
                    // Refresh the DLDSR current state
                    _settingsHandler.RefreshDldsrCurrentState();
                    // Also refresh the resolution dropdown in case DLDSR factors appeared
                    if (ResolutionTargetCombo != null)
                    {
                        var resolutions = ResolutionToggleService.GetSupportedResolutions();
                        ResolutionTargetCombo.ItemsSource = resolutions;
                        var stored = ViewModel.Settings.ResolutionTarget;
                        if (!string.IsNullOrEmpty(stored))
                        {
                            var match = resolutions.FirstOrDefault(r => r.Key == stored);
                            if (match != null) ResolutionTargetCombo.SelectedItem = match;
                        }
                    }
                }
                else
                {
                    _crashReporter.Log($"[DLDSR] Failed to apply state '{selectedLabel}'");
                    var dlg = new ContentDialog
                    {
                        Title = L("DLDSR Apply Failed"),
                        Content = DldsrFailureText(L("apply this DLDSR setting")),
                        CloseButtonText = L("OK"),
                        XamlRoot = Content.XamlRoot,
                    };
                    await DialogService.ShowSafeAsync(dlg);
                }
            }
            catch (Exception ex)
            {
                _crashReporter.Log($"[DLDSR] Exception applying state — {ex.Message}");
                var dlg = new ContentDialog
                {
                    Title = L("DLDSR Apply Failed"),
                    Content = ex.Message,
                    CloseButtonText = L("OK"),
                    XamlRoot = Content.XamlRoot,
                };
                await DialogService.ShowSafeAsync(dlg);
            }
            finally
            {
                DldsrApplyBtn.IsEnabled = true;
                DldsrApplyBtn.Content = L("Apply");
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.DldsrApplyBtn_Click] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    private async void DldsrCaptureBtn_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            // Show input dialog to get a label for the capture
            var inputBox = new TextBox
            {
                PlaceholderText = L("e.g. DLDSR 2.25x + 1.78x"),
                FontSize = 12,
                Width = 300,
            };
            var dialog = new ContentDialog
            {
                Title = L("Capture DLDSR State"),
                Content = new StackPanel
                {
                    Spacing = 8,
                    Children =
                    {
                        new TextBlock
                        {
                            Text = L("Enter a label for this DLDSR configuration.\nFirst enable the DLDSR factors you want in NVIDIA Control Panel, then capture here."),
                            FontSize = 12,
                            TextWrapping = TextWrapping.Wrap,
                            Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush),
                        },
                        inputBox,
                    },
                },
                PrimaryButtonText = L("Capture"),
                CloseButtonText = L("Cancel"),
                XamlRoot = Content.XamlRoot,
            };

            var result = await DialogService.ShowSafeAsync(dialog);
            if (result != ContentDialogResult.Primary) return;

            var label = inputBox.Text?.Trim();
            if (string.IsNullOrEmpty(label))
            {
                var errDlg = new ContentDialog
                {
                    Title = L("Invalid Label"),
                    Content = L("Please enter a label for the capture."),
                    CloseButtonText = L("OK"),
                    XamlRoot = Content.XamlRoot,
                };
                await DialogService.ShowSafeAsync(errDlg);
                return;
            }

            try
            {
                var dldsrService = App.Services.GetRequiredService<IDldsrService>();
                dldsrService.CaptureCurrentState(label);
                _crashReporter.Log($"[DLDSR] Captured state as '{label}'");
                _settingsHandler.RefreshDldsrStateCombo();
                _settingsHandler.RefreshDldsrCurrentState();
            }
            catch (Exception ex)
            {
                _crashReporter.Log($"[DLDSR] Failed to capture state — {ex.Message}");
                var errDlg = new ContentDialog
                {
                    Title = L("DLDSR Capture Failed"),
                    Content = ex.Message,
                    CloseButtonText = L("OK"),
                    XamlRoot = Content.XamlRoot,
                };
                await DialogService.ShowSafeAsync(errDlg);
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.DldsrCaptureBtn_Click] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    private async void DldsrDeleteBtn_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (DldsrStateCombo.SelectedItem is not string selectedLabel || string.IsNullOrEmpty(selectedLabel))
                return;

            var confirm = new ContentDialog
            {
                Title = L("Delete DLDSR Capture"),
                Content = L("Delete the capture '{0}'?", selectedLabel),
                PrimaryButtonText = L("Delete"),
                CloseButtonText = L("Cancel"),
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = Content.XamlRoot,
            };

            var result = await DialogService.ShowSafeAsync(confirm);
            if (result != ContentDialogResult.Primary) return;

            try
            {
                var dldsrService = App.Services.GetRequiredService<IDldsrService>();
                dldsrService.DeleteCapture(selectedLabel);
                _crashReporter.Log($"[DLDSR] Deleted capture '{selectedLabel}'");
                _settingsHandler.RefreshDldsrStateCombo();
            }
            catch (Exception ex)
            {
                _crashReporter.Log($"[DLDSR] Failed to delete capture — {ex.Message}");
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.DldsrDeleteBtn_Click] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    private void DldsrRefreshBtn_Click(object sender, RoutedEventArgs e)
    {
        _settingsHandler.RefreshDldsrCurrentState();
        _settingsHandler.RefreshDldsrStateCombo();
    }

    private async void DldsrSmoothnessApplyBtn_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var smoothness = (int)DldsrSmoothnessSlider.Value;

            // This restarts the graphics driver too (SetSmoothnessAsync), so ask first like DLDSR Apply does
            var confirm = new ContentDialog
            {
                Title = L("Apply DLDSR smoothness?"),
                Content = new TextBlock
                {
                    Text = L("Your screen will go black for about 15 seconds while the driver applies {0}% smoothness.", smoothness) + "\n\n"
                        + GSyncMonitorService.OverclockResetNote,
                    TextWrapping = TextWrapping.Wrap,
                },
                PrimaryButtonText = L("Apply"),
                CloseButtonText = L("Cancel"),
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = Content.XamlRoot,
                RequestedTheme = ElementTheme.Dark,
            };
            if (await DialogService.ShowSafeAsync(confirm) != ContentDialogResult.Primary) return;

            DldsrSmoothnessApplyBtn.IsEnabled = false;
            DldsrSmoothnessApplyBtn.Content = L("Setting...");

            try
            {
                var dldsrService = App.Services.GetRequiredService<IDldsrService>();
                var success = await dldsrService.SetSmoothnessAsync(smoothness);
                if (success)
                {
                    _crashReporter.Log($"[DLDSR] Set smoothness to {smoothness}%");
                    // Give the driver a moment to fully initialize and write registry values
                    await Task.Delay(500);
                    // Refresh the DLDSR current state and smoothness display
                    _settingsHandler.RefreshDldsrCurrentState();
                }
                else
                {
                    _crashReporter.Log($"[DLDSR] Failed to set smoothness to {smoothness}%");
                    var dlg = new ContentDialog
                    {
                        Title = L("Smoothness Apply Failed"),
                        Content = DldsrFailureText(L("set DSR smoothness")),
                        CloseButtonText = L("OK"),
                        XamlRoot = Content.XamlRoot,
                    };
                    await DialogService.ShowSafeAsync(dlg);
                }
            }
            catch (Exception ex)
            {
                _crashReporter.Log($"[DLDSR] Exception setting smoothness — {ex.Message}");
                var dlg = new ContentDialog
                {
                    Title = L("Smoothness Apply Failed"),
                    Content = ex.Message,
                    CloseButtonText = L("OK"),
                    XamlRoot = Content.XamlRoot,
                };
                await DialogService.ShowSafeAsync(dlg);
            }
            finally
            {
                DldsrSmoothnessApplyBtn.IsEnabled = true;
                DldsrSmoothnessApplyBtn.Content = L("Set");
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.DldsrSmoothnessApplyBtn_Click] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    private async void BrowseScreenshotPath_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var folder = await PickFolderAsync(ScreenshotPathBox.Text?.Trim());
            if (!string.IsNullOrEmpty(folder))
            {
                ScreenshotPathBox.Text = folder;
                ViewModel.Settings.ScreenshotPath = folder;
                ViewModel.SaveSettingsPublic();
            }
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[MainWindow.BrowseScreenshotPath_Click] Folder picker failed — {ex.Message}");
        }
    }

    private void OpenScreenshotFolder_Click(object sender, RoutedEventArgs e)
    {
        var path = ScreenshotPathBox.Text?.Trim() ?? "";
        if (string.IsNullOrEmpty(path) || !System.IO.Directory.Exists(path))
        {
            _crashReporter.Log($"[MainWindow.OpenScreenshotFolder_Click] Path does not exist: '{path}'");
            return;
        }
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = path,
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[MainWindow.OpenScreenshotFolder_Click] Failed to open folder — {ex.Message}");
        }
    }

    private async void PeakNitsAuto_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var devices = await Windows.Devices.Enumeration.DeviceInformation.FindAllAsync(
                Windows.Devices.Display.DisplayMonitor.GetDeviceSelector());
            if (devices.Count == 0) return;

            float maxNitsFound = 0;
            foreach (var device in devices)
            {
                try
                {
                    var mon = await Windows.Devices.Display.DisplayMonitor.FromInterfaceIdAsync(device.Id);
                    if (mon.MaxLuminanceInNits > maxNitsFound)
                        maxNitsFound = mon.MaxLuminanceInNits;
                }
                catch (Exception ex) { CrashReporter.Log($"[MainWindow.PeakNitsAuto_Click] Failed to read monitor peak luminance — {ex.Message}"); }
            }
            var peakNits = (int)maxNitsFound;
            if (peakNits <= 0) return;

            PeakNitsBox.Text = peakNits.ToString();
            ViewModel.Settings.PeakNits = peakNits;
            AuxInstallService.GlobalPeakNits = peakNits;
            ViewModel.SaveSettingsPublic();
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[MainWindow.PeakNitsAuto_Click] Failed — {ex.Message}");
        }
    }

    private void PeakNitsBox_KeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Enter)
        {
            if (sender is Microsoft.UI.Xaml.Controls.TextBox box && TrySavePeakNitsFromBox(box))
            {
                box.IsEnabled = false;
                box.IsEnabled = true;
            }
            e.Handled = true;
        }
    }

    private async void PeakNitsCog_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var settings = ViewModel.Settings;
            var content = new StackPanel { Spacing = 12 };

            // Enable/Disable toggle
            var enablePanel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            enablePanel.Children.Add(new TextBlock
            {
                Text = L("Auto-apply peak nits on deploy"),
                FontSize = 12,
                Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush),
                VerticalAlignment = VerticalAlignment.Center,
            });
            var enableCombo = new ComboBox { FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            enableCombo.Items.Add(L("Off")); // read back by SelectedIndex
            enableCombo.Items.Add(L("On"));
            enableCombo.SelectedIndex = settings.PeakNitsEnabled ? 1 : 0;
            enablePanel.Children.Add(enableCombo);
            content.Children.Add(enablePanel);

            // Preset checkboxes
            content.Children.Add(new TextBlock
            {
                Text = L("Apply to presets:"),
                FontSize = 12,
                Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush),
                Margin = new Thickness(0, 4, 0, 0),
            });

            var cb1 = new CheckBox { Content = L("Preset {0}", 1), IsChecked = settings.PeakNitsPresets.Contains(1), FontSize = 12 };
            var cb2 = new CheckBox { Content = L("Preset {0}", 2), IsChecked = settings.PeakNitsPresets.Contains(2), FontSize = 12 };
            var cb3 = new CheckBox { Content = L("Preset {0}", 3), IsChecked = settings.PeakNitsPresets.Contains(3), FontSize = 12 };
            content.Children.Add(cb1);
            content.Children.Add(cb2);
            content.Children.Add(cb3);

            content.Children.Add(new TextBlock
            {
                Text = L("Unchecked presets keep their existing per-preset values."),
                FontSize = 11,
                Foreground = UIFactory.Brush(ResourceKeys.InlineDescriptionBrush),
                TextWrapping = TextWrapping.Wrap,
            });

            var dialog = new ContentDialog
            {
                Title = L("Peak Nits Settings"),
                Content = content,
                PrimaryButtonText = L("Save"),
                CloseButtonText = L("Cancel"),
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = (sender as FrameworkElement)?.XamlRoot ?? Content.XamlRoot,
                RequestedTheme = ElementTheme.Dark,
            };

            var result = await DialogService.ShowSafeAsync(dialog);
            if (result != ContentDialogResult.Primary) return;

            // Persist settings
            settings.PeakNitsEnabled = enableCombo.SelectedIndex == 1;
            var presets = new HashSet<int>();
            if (cb1.IsChecked == true) presets.Add(1);
            if (cb2.IsChecked == true) presets.Add(2);
            if (cb3.IsChecked == true) presets.Add(3);
            settings.PeakNitsPresets = presets;

            // Sync to static cache
            AuxInstallService.GlobalPeakNitsEnabled = settings.PeakNitsEnabled;
            AuxInstallService.GlobalPeakNitsPresets = settings.PeakNitsPresets;

            ViewModel.SaveSettingsPublic();
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.PeakNitsCog_Click] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    private void SettingsBack_Click(object sender, RoutedEventArgs e)
        => _settingsHandler.SettingsBack_Click(sender, e);

    private void AboutButton_Click(object sender, RoutedEventArgs e)
    {
        AboutVersionText.Text = L("v{0}  ·  Simplified PC Gaming by RankFTW", CrashReporter.AppVersion);
        // Show installed Windows App Runtime version — scan WindowsApps for the installed runtime folder
        try
        {
            var runtimeVersion = App.GetWindowsAppRuntimeVersion();
            CrashReporter.Log($"[About] Runtime version: '{runtimeVersion}'");
        }
        catch (Exception ex) { CrashReporter.Log($"[MainWindow.AboutButton_Click] Failed to read Windows App Runtime version — {ex.Message}"); }
        ViewModel.NavigateToAboutCommand.Execute(null);
    }

    private void AboutBack_Click(object sender, RoutedEventArgs e)
        => ViewModel.NavigateToGameViewCommand.Execute(null);

    private async void NewModsButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var newWikiMods = ViewModel.NewWikiMods;
            var newUltraPlusMods = ViewModel.NewUltraPlusMods;
            var newLumaMods = ViewModel.NewLumaMods;
            if (newWikiMods.Count == 0 && newUltraPlusMods.Count == 0 && newLumaMods.Count == 0) return;

            var contentPanel = new StackPanel { Spacing = 16 };

            // RenoDX section
            if (newWikiMods.Count > 0)
            {
                var wikiListPanel = new StackPanel { Spacing = 4 };
                foreach (var modName in newWikiMods.Take(30))
                {
                    wikiListPanel.Children.Add(new TextBlock
                    {
                        Text = $"• {modName}",
                        FontSize = 12,
                        Foreground = (SolidColorBrush)Application.Current.Resources["TextSecondaryBrush"],
                    });
                }
                if (newWikiMods.Count > 30)
                {
                    wikiListPanel.Children.Add(new TextBlock
                    {
                        Text = L("... and {0} more", newWikiMods.Count - 30),
                        FontSize = 12,
                        FontStyle = Windows.UI.Text.FontStyle.Italic,
                        Foreground = (SolidColorBrush)Application.Current.Resources["TextTertiaryBrush"],
                    });
                }

                var wikiSection = new StackPanel { Spacing = 8 };
                wikiSection.Children.Add(new TextBlock
                {
                    Text = "🖥️ " + Plural(newWikiMods.Count, "1 new RenoDX mod:", "{0} new RenoDX mods:"),
                    FontSize = 13,
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    Foreground = (SolidColorBrush)Application.Current.Resources["TextPrimaryBrush"],
                });
                wikiSection.Children.Add(new ScrollViewer
                {
                    Content = wikiListPanel,
                    MaxHeight = newUltraPlusMods.Count > 0 ? 150 : 300,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                });
                contentPanel.Children.Add(wikiSection);
            }

            // Ultra+ section
            if (newUltraPlusMods.Count > 0)
            {
                var ultraPlusListPanel = new StackPanel { Spacing = 4 };
                foreach (var modName in newUltraPlusMods.Take(30))
                {
                    ultraPlusListPanel.Children.Add(new TextBlock
                    {
                        Text = $"• {modName}",
                        FontSize = 12,
                        Foreground = (SolidColorBrush)Application.Current.Resources["TextSecondaryBrush"],
                    });
                }
                if (newUltraPlusMods.Count > 30)
                {
                    ultraPlusListPanel.Children.Add(new TextBlock
                    {
                        Text = L("... and {0} more", newUltraPlusMods.Count - 30),
                        FontSize = 12,
                        FontStyle = Windows.UI.Text.FontStyle.Italic,
                        Foreground = (SolidColorBrush)Application.Current.Resources["TextTertiaryBrush"],
                    });
                }

                var ultraPlusSection = new StackPanel { Spacing = 8 };
                
                // Header with U+ icon
                var ultraPlusHeader = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                ultraPlusHeader.Children.Add(new Image
                {
                    Source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri("ms-appx:///Assets/icons/Ultra+.png")),
                    Width = 16,
                    Height = 16,
                    VerticalAlignment = VerticalAlignment.Center,
                });
                ultraPlusHeader.Children.Add(new TextBlock
                {
                    Text = Plural(newUltraPlusMods.Count, "1 new Ultra+ mod:", "{0} new Ultra+ mods:"),
                    FontSize = 13,
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    Foreground = (SolidColorBrush)Application.Current.Resources["TextPrimaryBrush"],
                    VerticalAlignment = VerticalAlignment.Center,
                });
                ultraPlusSection.Children.Add(ultraPlusHeader);
                ultraPlusSection.Children.Add(new ScrollViewer
                {
                    Content = ultraPlusListPanel,
                    MaxHeight = (newWikiMods.Count > 0 || newLumaMods.Count > 0) ? 150 : 300,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                });
                contentPanel.Children.Add(ultraPlusSection);
            }

            // Luma section
            if (newLumaMods.Count > 0)
            {
                var lumaListPanel = new StackPanel { Spacing = 4 };
                foreach (var modName in newLumaMods.Take(30))
                {
                    lumaListPanel.Children.Add(new TextBlock
                    {
                        Text = $"• {modName}",
                        FontSize = 12,
                        Foreground = (SolidColorBrush)Application.Current.Resources["TextSecondaryBrush"],
                    });
                }
                if (newLumaMods.Count > 30)
                {
                    lumaListPanel.Children.Add(new TextBlock
                    {
                        Text = L("... and {0} more", newLumaMods.Count - 30),
                        FontSize = 12,
                        FontStyle = Windows.UI.Text.FontStyle.Italic,
                        Foreground = (SolidColorBrush)Application.Current.Resources["TextTertiaryBrush"],
                    });
                }

                var lumaSection = new StackPanel { Spacing = 8 };
                lumaSection.Children.Add(new TextBlock
                {
                    Text = "🌙 " + Plural(newLumaMods.Count, "1 new Luma mod:", "{0} new Luma mods:"),
                    FontSize = 13,
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    Foreground = (SolidColorBrush)Application.Current.Resources["TextPrimaryBrush"],
                });
                lumaSection.Children.Add(new ScrollViewer
                {
                    Content = lumaListPanel,
                    MaxHeight = (newWikiMods.Count > 0 || newUltraPlusMods.Count > 0) ? 150 : 300,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                });
                contentPanel.Children.Add(lumaSection);
            }

            var totalCount = newWikiMods.Count + newUltraPlusMods.Count + newLumaMods.Count;
            var dialog = new ContentDialog
            {
                Title = L("New Mods Available"),
                Content = contentPanel,
                PrimaryButtonText = L("Dismiss"),
                CloseButtonText = L("Close"),
                XamlRoot = Content.XamlRoot,
                RequestedTheme = ElementTheme.Dark,
            };

            var result = await DialogService.ShowSafeAsync(dialog);

            // "Dismiss" marks as seen and hides button; "Close" just closes (button stays visible)
            if (result == ContentDialogResult.Primary)
            {
                ViewModel.DismissAllNewMods();
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.NewModsButton_Click] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    private void FaqButton_Click(object sender, RoutedEventArgs e)
    {
        BuildFaqContent();
        ViewModel.NavigateToFaqCommand.Execute(null);
    }

    private void FaqBack_Click(object sender, RoutedEventArgs e)
        => ViewModel.NavigateToGameViewCommand.Execute(null);

    // ── Available Mods dialog ─────────────────────────────────────────────────

    private const string RenoDxWikiModsUrl = "https://github.com/clshortfuse/renodx/wiki/Mods";
    private const string LumaWikiUrl       = "https://github.com/Filoppi/Luma-Framework/wiki";
    private const string UltraPlusGamesUrl = "https://theultraplace.com/games/";

    private async void HdrModsListBtn_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var allEntries = ViewModel.GetAllHdrMods();

            // ── Search box ────────────────────────────────────────────────────────
            var searchBox = new TextBox
            {
                PlaceholderText = L("Search games, or type RenoDX, Luma or Ultra+ to filter…"),
                FontSize        = 13,
                Margin          = new Thickness(0, 0, 0, 10),
            };

            // ── Column header row ─────────────────────────────────────────────────
            var headerGrid = new Grid { Margin = new Thickness(0, 0, 0, 4), Width = 500 };
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });

            void AddHeader(string text, int col, bool isUltraPlus = false)
            {
                var tb = new TextBlock
                {
                    Text                = text,
                    FontSize            = 11,
                    FontWeight          = Microsoft.UI.Text.FontWeights.SemiBold,
                    Foreground          = UIFactory.Brush(ResourceKeys.TextSecondaryBrush),
                    HorizontalAlignment = col == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Center,
                    VerticalAlignment   = VerticalAlignment.Center,
                };
                if (isUltraPlus)
                    ToolTipService.SetToolTip(tb, L("Games with an Ultra+ graphics mod on theultraplace.com."));
                Grid.SetColumn(tb, col);
                headerGrid.Children.Add(tb);
            }
            AddHeader(L("Game"), 0);
            AddHeader("RenoDX", 1);
            AddHeader("Luma",   2);
            AddHeader("Ultra+", 3, isUltraPlus: true);

            // ── Virtualised ListView — only renders visible rows ──────────────────
            var listView = new ListView
            {
                SelectionMode        = ListViewSelectionMode.None,
                IsItemClickEnabled   = false,
                ItemContainerStyle   = null,
                Height               = 480,
                Width                = 500,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
            };

            // Remove default item container padding/hover highlight
            listView.ItemContainerStyle = BuildFlatItemStyle();

            // Adds a ✓ / 🔨 / ✗ cell. Available mods with a valid URL become a link to the mod's page.
            void AddTick(Grid row, int col, string? status, string? url, string doneColor, string modName)
            {
                var tick = new TextBlock
                {
                    Text                = status == "Done" ? "✓" : status == "WIP" ? "🔨" : "✗",
                    FontSize            = 13,
                    Foreground          = status == "Done" ? UIFactory.GetBrush(doneColor)
                                        : status == "WIP"  ? UIFactory.GetBrush("#D4A856")
                                        : UIFactory.Brush(ResourceKeys.TextSecondaryBrush),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment   = VerticalAlignment.Center,
                };

                var statusTip = status == "Done" ? L("{0} mod available.", modName)
                              : status == "WIP"  ? L("{0} mod work in progress.", modName)
                              : L("{0} mod not available.", modName);

                FrameworkElement cell = tick;
                if (status != null && !string.IsNullOrEmpty(url)
                    && Uri.TryCreate(url, UriKind.Absolute, out var uri)
                    && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp))
                {
                    var link = new HyperlinkButton
                    {
                        Content             = tick,
                        NavigateUri         = uri,
                        Padding             = new Thickness(6, 0, 6, 0),
                        MinHeight           = 0,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment   = VerticalAlignment.Center,
                    };
                    var path = uri.AbsolutePath;
                    bool isDirectDownload = path.EndsWith(".addon64", StringComparison.OrdinalIgnoreCase)
                                         || path.EndsWith(".addon32", StringComparison.OrdinalIgnoreCase)
                                         || path.EndsWith(".addon", StringComparison.OrdinalIgnoreCase)
                                         || path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                                         || path.EndsWith(".7z", StringComparison.OrdinalIgnoreCase)
                                         || path.Contains("/releases/download/", StringComparison.OrdinalIgnoreCase);
                    ToolTipService.SetToolTip(link, statusTip + " " + (isDirectDownload ? L("Click to download.") : L("Click to open its page.")));
                    cell = link;
                }
                else
                {
                    ToolTipService.SetToolTip(tick, statusTip);
                }
                Grid.SetColumn(cell, col);
                row.Children.Add(cell);
            }

            Grid MakeRowGrid(RenoDXCommander.Models.HdrModEntry entry)
            {
                var row = new Grid { ColumnSpacing = 8, Padding = new Thickness(0, 2, 0, 2) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });

                var nameBlock = new TextBlock
                {
                    Text              = entry.Name,
                    FontSize          = 12,
                    Foreground        = UIFactory.Brush(ResourceKeys.TextPrimaryBrush),
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming      = TextTrimming.CharacterEllipsis,
                };
                ToolTipService.SetToolTip(nameBlock, entry.Name);
                Grid.SetColumn(nameBlock, 0);
                row.Children.Add(nameBlock);

                // Each tick links directly to that mod's download (or its page for external-only mods).
                AddTick(row, 1, entry.RenoDXStatus, entry.HasRenoDX ? entry.RenoDXUrl : null, "#5ECB7D", "RenoDX");
                AddTick(row, 2, entry.LumaStatus, entry.LumaUrl, "#B898E8", "Luma");
                AddTick(row, 3, entry.HasUltraPlus ? "Done" : null, entry.UltraPlusUrl, "#6FB7E8", "Ultra+");

                return row;
            }

            // ListView with virtualisation — DataTemplate is a plain border so WinUI doesn't
            // render the record's ToString(). ContainerContentChanging then populates the real grid.
            listView.ItemTemplate = (DataTemplate)Microsoft.UI.Xaml.Markup.XamlReader.Load(
                "<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'><Border/></DataTemplate>");

            listView.ContainerContentChanging += (lv, args) =>
            {
                if (args.Phase == 0 && args.Item is RenoDXCommander.Models.HdrModEntry entry)
                {
                    if (args.ItemContainer.ContentTemplateRoot is Border border)
                        border.Child = MakeRowGrid(entry);
                }
            };

            // A leading "renodx", "luma" or "ultra+" keeps only games with that mod;
            // any text after it still searches by name (e.g. "luma dead").
            void ApplyFilter(string filter)
            {
                filter = filter.Trim();
                Func<RenoDXCommander.Models.HdrModEntry, bool>? modFilter = null;
                var firstWord = filter.Split(' ', 2)[0];
                if (firstWord.Equals("renodx", StringComparison.OrdinalIgnoreCase))
                    modFilter = m => m.HasRenoDX;
                else if (firstWord.Equals("luma", StringComparison.OrdinalIgnoreCase))
                    modFilter = m => m.HasLuma;
                else if (firstWord.Equals("ultra+", StringComparison.OrdinalIgnoreCase)
                      || firstWord.Equals("ultra", StringComparison.OrdinalIgnoreCase)
                      || firstWord.Equals("ultraplus", StringComparison.OrdinalIgnoreCase))
                    modFilter = m => m.HasUltraPlus;

                var nameFilter = modFilter != null
                    ? (filter.Length > firstWord.Length ? filter[firstWord.Length..].Trim() : "")
                    : filter;

                IEnumerable<RenoDXCommander.Models.HdrModEntry> filtered = allEntries;
                if (modFilter != null)
                    filtered = filtered.Where(modFilter);
                if (!string.IsNullOrEmpty(nameFilter))
                    filtered = filtered.Where(e => e.Name.Contains(nameFilter, StringComparison.OrdinalIgnoreCase));
                listView.ItemsSource = filtered.ToList();
            }

            // Initial populate
            ApplyFilter("");

            searchBox.TextChanged += (s, _) => ApplyFilter(searchBox.Text);

            // ── Assemble dialog content ───────────────────────────────────────────
            HyperlinkButton MakeWikiCountLink(string label, string url, string tooltip)
            {
                var btn = new HyperlinkButton
                {
                    Content         = label,
                    NavigateUri     = new Uri(url),
                    FontSize        = 11,
                    Padding         = new Thickness(0),
                    MinHeight       = 0,
                    Foreground      = UIFactory.Brush(ResourceKeys.AccentBlueBrush),
                    VerticalAlignment = VerticalAlignment.Center,
                };
                ToolTipService.SetToolTip(btn, tooltip);
                return btn;
            }
            TextBlock MakeDot() => new()
            {
                Text              = "·",
                FontSize          = 11,
                Foreground        = UIFactory.Brush(ResourceKeys.TextTertiaryBrush),
                VerticalAlignment = VerticalAlignment.Center,
            };

            var countRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing     = 6,
                Margin      = new Thickness(0, 0, 0, 10),
            };
            countRow.Children.Add(MakeWikiCountLink(
                L("{0} RenoDX Mods", allEntries.Count(m => m.HasRenoDX)),
                RenoDxWikiModsUrl,
                L("Open the RenoDX Mods wiki.")));
            countRow.Children.Add(MakeDot());
            countRow.Children.Add(MakeWikiCountLink(
                L("{0} Luma Mods", allEntries.Count(m => m.HasLuma)),
                LumaWikiUrl,
                L("Open the Luma Framework wiki.")));
            countRow.Children.Add(MakeDot());
            countRow.Children.Add(MakeWikiCountLink(
                L("{0} Ultra+ Mods", allEntries.Count(m => m.HasUltraPlus)),
                UltraPlusGamesUrl,
                L("Open the Ultra+ games page.")));

            var content = new StackPanel { Spacing = 0, MinWidth = 480, MaxWidth = 520 };
            content.Children.Add(countRow);
            content.Children.Add(searchBox);
            content.Children.Add(headerGrid);
            content.Children.Add(new Border
            {
                Height     = 1,
                Background = UIFactory.Brush(ResourceKeys.BorderDefaultBrush),
                Margin     = new Thickness(0, 0, 0, 6),
            });
            content.Children.Add(listView);

            var dlg = new ContentDialog
            {
                Title           = L("Available Mods"),
                Content         = content,
                CloseButtonText = L("Close"),
                XamlRoot        = Content.XamlRoot,
                RequestedTheme  = ElementTheme.Dark,
                DefaultButton   = ContentDialogButton.Close,
                
            };

            await DialogService.ShowSafeAsync(dlg);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.HdrModsListBtn_Click] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    private static Style BuildFlatItemStyle()
    {
        var style = new Style(typeof(ListViewItem));
        style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(0)));
        style.Setters.Add(new Setter(Control.MarginProperty, new Thickness(0)));
        style.Setters.Add(new Setter(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Stretch));
        style.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
        return style;
    }

}