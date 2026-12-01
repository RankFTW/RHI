using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

/// <summary>
/// Dialog for configuring per-game Multi Frame Generation (MFG) driver profile settings.
/// Controls: FG Mode Override, Generation Factor / Dynamic Max Count, Dynamic Target FPS.
/// </summary>
public static class MfgDialog
{
    // MFG Mode values
    private const uint MODE_OFF = 0x00000000;
    private const uint MODE_FIXED = 0x00000002;
    private const uint MODE_DYNAMIC = 0x00000004;

    // Dynamic Target FPS special values
    private const uint TARGET_FPS_OFF = 0x00000000;
    private const uint TARGET_FPS_MAX_REFRESH = 0x01000000;

    /// <summary>
    /// Shows a warning dialog on first use, then the MFG configuration dialog.
    /// Returns false if the user cancelled from the warning.
    /// </summary>
    public static async Task ShowAsync(
        DlssPresetService presetService,
        SettingsViewModel settings,
        string gameName,
        string installPath,
        XamlRoot xamlRoot,
        Action saveSettings)
    {
        // First-time warning
        if (!settings.MfgWarningDismissed)
        {
            var warningPanel = new StackPanel { Spacing = 12 };
            warningPanel.Children.Add(new TextBlock
            {
                Text = L("Multi Frame Generation (MFG) and Dynamic MFG are only supported on NVIDIA 50 Series GPUs (Blackwell architecture).\n\n" +
                       "Minimum driver requirements:\n" +
                       "• MFG (Fixed): Driver 572.16+\n" +
                       "• DMFG (Dynamic): Driver 595.97+\n\n" +
                       "These settings will have no effect on 40 Series or older hardware."),
                TextWrapping = TextWrapping.Wrap,
                FontSize = 13,
                Foreground = TabsTheme.B(TabsTheme.AmberPill.Fg),
            });

            var dontShowCheck = new CheckBox
            {
                Content = L("Don't show this warning again"),
                FontSize = 12,
                Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush),
            };
            warningPanel.Children.Add(dontShowCheck);

            warningPanel.Width = 420;
            TabsTheme.Restyle(warningPanel);
            var warningDialog = new ContentDialog
            {
                Title = CogDialog.MakeDialogTitle(L("Hardware Requirement")),
                Content = TabsTheme.MakeCard(warningPanel),
                PrimaryButtonText = L("OK"),
                CloseButtonText = L("Cancel"),
                XamlRoot = xamlRoot,
                RequestedTheme = ElementTheme.Dark,
            };

            CogDialog.ApplyDialogLook(warningDialog, 560);
            var warningResult = await DialogService.ShowSafeAsync(warningDialog);
            if (warningResult != ContentDialogResult.Primary)
                return;

            if (dontShowCheck.IsChecked == true)
            {
                settings.MfgWarningDismissed = true;
                saveSettings();
            }
        }

        // Show the MFG configuration dialog
        await ShowConfigDialogAsync(presetService, gameName, installPath, xamlRoot);
    }

    private static async Task ShowConfigDialogAsync(
        DlssPresetService presetService,
        string gameName,
        string installPath,
        XamlRoot xamlRoot)
    {
        // Read current values off the UI thread — these call _sessionLock.Wait(5000) and
        // will block the UI thread if NVAPI is hung (e.g. after GPU sleep/wake).
        var (currentMode, currentFactor, currentDynamicMax, currentTargetFps) =
            await Task.Run(() => (
                presetService.GetMfgMode(gameName, installPath),
                presetService.GetMfgGenerationFactor(gameName, installPath),
                presetService.GetMfgDynamicMaxCount(gameName, installPath),
                presetService.GetMfgDynamicTargetFps(gameName, installPath)
            ));

        var panel = new StackPanel { Spacing = 8, MinWidth = 300 };

        // ── FG Mode ──
        panel.Children.Add(new TextBlock
        {
            Text = L("FG Mode"),
            FontSize = 12,
            Foreground = TabsTheme.B(TabsTheme.TextSecondary),
        });

        var modeItems = new[] { L("Default"), L("Fixed"), L("Dynamic") };
        int modeIndex = currentMode switch
        {
            MODE_FIXED => 1,
            MODE_DYNAMIC => 2,
            _ => 0,
        };
        var modeCombo = new ComboBox
        {
            ItemsSource = modeItems,
            SelectedIndex = modeIndex,
            FontSize = 11,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            CornerRadius = new CornerRadius(6),
        };
        ToolTipService.SetToolTip(modeCombo,
            L("Default = application controls frame generation. Fixed = always generate a fixed multiplier of frames. Dynamic = generate up to a target frame rate."));
        panel.Children.Add(modeCombo);

        // ── Frame Count ──
        panel.Children.Add(new TextBlock
        {
            Text = L("Frame Count"),
            FontSize = 12,
            Foreground = TabsTheme.B(TabsTheme.TextSecondary),
            Margin = new Thickness(0, 8, 0, 0),
        });

        var countCombo = new ComboBox
        {
            FontSize = 11,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            CornerRadius = new CornerRadius(6),
        };
        ToolTipService.SetToolTip(countCombo,
            L("Fixed: exact frame multiplier (2x-6x). Dynamic: maximum frames the driver may generate (Up to 3x-6x). 50 Series GPUs only for 3x+."));
        panel.Children.Add(countCombo);

        // ── Target Frame Rate ──
        panel.Children.Add(new TextBlock
        {
            Text = L("Target Frame Rate"),
            FontSize = 12,
            Foreground = TabsTheme.B(TabsTheme.TextSecondary),
            Margin = new Thickness(0, 8, 0, 0),
        });

        var fpsCombo = new ComboBox
        {
            FontSize = 11,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            CornerRadius = new CornerRadius(6),
        };
        ToolTipService.SetToolTip(fpsCombo,
            L("The target output frame rate for dynamic frame generation. Only active in Dynamic mode."));
        panel.Children.Add(fpsCombo);

        // Inline custom FPS input (shown when "Custom..." is selected)
        var customFpsPanel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Visibility = Visibility.Collapsed };
        var customFpsBox = new TextBox { PlaceholderText = "20-1000", FontSize = 13, MinWidth = 100 };
        var customFpsBtn = new Button { Content = L("Set"), FontSize = 12 };
        customFpsPanel.Children.Add(customFpsBox);
        customFpsPanel.Children.Add(customFpsBtn);
        panel.Children.Add(customFpsPanel);
        // ── Populate and wire up state ──
        bool suppressEvents = true;

        void PopulateCountCombo(int selectedModeIndex)
        {
            suppressEvents = true;
            countCombo.Items.Clear();

            if (selectedModeIndex == 1) // Fixed
            {
                countCombo.Items.Add("2x");
                countCombo.Items.Add("3x");
                countCombo.Items.Add("4x");
                countCombo.Items.Add("5x");
                countCombo.Items.Add("6x");
                countCombo.IsEnabled = true;

                // Select based on current generation factor
                int idx = currentFactor switch
                {
                    1 => 0, // 2x
                    2 => 1, // 3x
                    3 => 2, // 4x
                    4 => 3, // 5x
                    5 => 4, // 6x
                    _ => 0,
                };
                countCombo.SelectedIndex = idx;
            }
            else if (selectedModeIndex == 2) // Dynamic
            {
                countCombo.Items.Add(L("Up to {0}x", 2));
                countCombo.Items.Add(L("Up to {0}x", 3));
                countCombo.Items.Add(L("Up to {0}x", 4));
                countCombo.Items.Add(L("Up to {0}x", 5));
                countCombo.Items.Add(L("Up to {0}x", 6));
                countCombo.IsEnabled = true;

                // Select based on current dynamic max count
                // Dynamic max: 0=Off, 2=3x, 3=4x, 4=5x, 5=6x (no 2x option for dynamic)
                // But we show "Up to 2x" as index 0 (value 1)
                int idx = currentDynamicMax switch
                {
                    1 => 0, // Up to 2x
                    2 => 1, // Up to 3x
                    3 => 2, // Up to 4x
                    4 => 3, // Up to 5x
                    5 => 4, // Up to 6x
                    _ => 0,
                };
                countCombo.SelectedIndex = idx;
            }
            else // Default
            {
                countCombo.Items.Add("—");
                countCombo.SelectedIndex = 0;
                countCombo.IsEnabled = false;
            }
            suppressEvents = false;
        }

        // VRR cap values with corresponding monitor refresh rates (shown first in the list)
        var vrrCapOptions = new (uint Fps, string Label)[]
        {
            (59,  N("59 FPS (60Hz VRR Cap)")),
            (73,  N("73 FPS (75Hz VRR Cap)")),
            (97,  N("97 FPS (100Hz VRR Cap)")),
            (116, N("116 FPS (120Hz VRR Cap)")),
            (138, N("138 FPS (144Hz VRR Cap)")),
            (157, N("157 FPS (165Hz VRR Cap)")),
            (171, N("171 FPS (180Hz VRR Cap)")),
            (189, N("189 FPS (200Hz VRR Cap)")),
            (224, N("224 FPS (240Hz VRR Cap)")),
            (258, N("258 FPS (280Hz VRR Cap)")),
            (275, N("275 FPS (300Hz VRR Cap)")),
            (324, N("324 FPS (360Hz VRR Cap)")),
            (416, N("416 FPS (480Hz VRR Cap)")),
            (431, N("431 FPS (500Hz VRR Cap)")),
        };
        var vrrFpsSet = new HashSet<uint>(vrrCapOptions.Select(o => o.Fps));

        // Build the FPS items list: VRR caps only + Custom option (matches Settings page pattern)
        var fpsItemsList = new List<(uint Fps, string Label)>();
        int customItemIdx = -1; // index of "Custom..." in fpsCombo (Dynamic mode only)
        foreach (var opt in vrrCapOptions)
            fpsItemsList.Add(opt);

        void PopulateFpsCombo(int selectedModeIndex)
        {
            suppressEvents = true;
            fpsCombo.Items.Clear();
            customItemIdx = -1;

            if (selectedModeIndex == 2) // Dynamic
            {
                fpsCombo.Items.Add(L("Off"));
                fpsCombo.Items.Add(L("Max Refresh Rate"));
                foreach (var item in fpsItemsList)
                    fpsCombo.Items.Add(L(item.Label));

                // If current value is a custom FPS (not in VRR presets), insert it before Custom
                if (currentTargetFps > 0 && currentTargetFps != TARGET_FPS_MAX_REFRESH
                    && !vrrFpsSet.Contains(currentTargetFps))
                    fpsCombo.Items.Add(L("{0} FPS (Custom)", currentTargetFps));

                fpsCombo.Items.Add(L("Custom..."));
                customItemIdx = fpsCombo.Items.Count - 1;
                fpsCombo.IsEnabled = true;

                // Select based on current value
                if (currentTargetFps == TARGET_FPS_OFF)
                    fpsCombo.SelectedIndex = 0;
                else if (currentTargetFps == TARGET_FPS_MAX_REFRESH)
                    fpsCombo.SelectedIndex = 1;
                else
                {
                    int matchIdx = fpsItemsList.FindIndex(o => o.Fps == currentTargetFps);
                    if (matchIdx >= 0)
                        fpsCombo.SelectedIndex = matchIdx + 2;
                    else
                    {
                        // Custom value — select the "(Custom)" item
                        int customIdx = fpsCombo.Items.Count - 2; // before "Custom..."
                        fpsCombo.SelectedIndex = customIdx;
                    }
                }
            }
            else // Default or Fixed
            {
                fpsCombo.Items.Add("—");
                fpsCombo.SelectedIndex = 0;
                fpsCombo.IsEnabled = false;
            }
            suppressEvents = false;
        }

        // Initial population
        PopulateCountCombo(modeIndex);
        PopulateFpsCombo(modeIndex);
        suppressEvents = false;

        // ── Event handlers ──
        modeCombo.SelectionChanged += (s, ev) =>
        {
            if (suppressEvents) return;
            var idx = modeCombo.SelectedIndex;
            uint modeValue = idx switch
            {
                1 => MODE_FIXED,
                2 => MODE_DYNAMIC,
                _ => MODE_OFF,
            };

            // Reset dependent UI state on the UI thread before any NVAPI calls
            if (modeValue == MODE_OFF)
            {
                currentFactor = 0;
                currentDynamicMax = 0;
                currentTargetFps = 0;
            }
            else if (modeValue == MODE_FIXED)
            {
                currentDynamicMax = 0;
                currentTargetFps = 0;
            }
            else if (modeValue == MODE_DYNAMIC)
            {
                currentFactor = 0;
                // Re-read effective values after the NVAPI calls complete and update UI via TryEnqueue
            }

            PopulateCountCombo(idx);
            PopulateFpsCombo(idx);

            // Capture values for the lambda
            string capturedGame = gameName;
            string capturedPath = installPath;
            uint capturedMode = modeValue;
            int capturedIdx = idx;

            _ = Task.Run(() =>
            {
                presetService.SetMfgMode(capturedGame, capturedPath, capturedMode);

                if (capturedMode == MODE_OFF)
                {
                    presetService.SetMfgGenerationFactor(capturedGame, capturedPath, 0);
                    presetService.DeleteMfgDynamicMaxCount(capturedGame, capturedPath);
                    presetService.DeleteMfgDynamicTargetFps(capturedGame, capturedPath);
                }
                else if (capturedMode == MODE_FIXED)
                {
                    presetService.DeleteMfgDynamicMaxCount(capturedGame, capturedPath);
                    presetService.DeleteMfgDynamicTargetFps(capturedGame, capturedPath);
                }
                else if (capturedMode == MODE_DYNAMIC)
                {
                    presetService.SetMfgGenerationFactor(capturedGame, capturedPath, 0);
                    presetService.DeleteMfgDynamicMaxCount(capturedGame, capturedPath);
                    presetService.DeleteMfgDynamicTargetFps(capturedGame, capturedPath);
                    // Read effective inherited values and update UI combos
                    var newDynamicMax = presetService.GetMfgDynamicMaxCount(capturedGame, capturedPath);
                    var newTargetFps = presetService.GetMfgDynamicTargetFps(capturedGame, capturedPath);
                    modeCombo.DispatcherQueue?.TryEnqueue(() =>
                    {
                        currentDynamicMax = newDynamicMax;
                        currentTargetFps = newTargetFps;
                        PopulateCountCombo(capturedIdx);
                        PopulateFpsCombo(capturedIdx);
                    });
                }
            });
        };

        countCombo.SelectionChanged += (s, ev) =>
        {
            if (suppressEvents) return;
            var idx = countCombo.SelectedIndex;
            if (idx < 0) return;

            var currentModeIdx = modeCombo.SelectedIndex;
            if (currentModeIdx == 1) // Fixed → Generation Factor
            {
                // 2x=1, 3x=2, 4x=3, 5x=4, 6x=5
                uint value = (uint)(idx + 1);
                currentFactor = value;
                string capturedGame = gameName;
                string capturedPath = installPath;
                uint capturedValue = value;
                _ = Task.Run(() => presetService.SetMfgGenerationFactor(capturedGame, capturedPath, capturedValue));
            }
            else if (currentModeIdx == 2) // Dynamic → Dynamic Max Count
            {
                // Up to 2x=1, Up to 3x=2, Up to 4x=3, Up to 5x=4, Up to 6x=5
                uint value = (uint)(idx + 1);
                currentDynamicMax = value;
                string capturedGame = gameName;
                string capturedPath = installPath;
                uint capturedValue = value;
                _ = Task.Run(() => presetService.SetMfgDynamicMaxCount(capturedGame, capturedPath, capturedValue));
            }
        };

        fpsCombo.SelectionChanged += (s, ev) =>
        {
            if (suppressEvents) return;
            var idx = fpsCombo.SelectedIndex;
            if (idx < 0) return;

            // "Custom..." (last item in Dynamic mode) shows inline TextBox for manual entry
            if (idx == customItemIdx)
            {
                customFpsPanel.Visibility = Visibility.Visible;
                customFpsBox.Text = "";
                customFpsBox.Focus(FocusState.Programmatic);
                return;
            }

            customFpsPanel.Visibility = Visibility.Collapsed;

            uint value;
            if (idx == 0) value = TARGET_FPS_OFF;
            else if (idx == 1) value = TARGET_FPS_MAX_REFRESH;
            else if (idx - 2 < fpsItemsList.Count)
                value = fpsItemsList[idx - 2].Fps;
            else
                return; // Custom label item — don't set

            currentTargetFps = value;
            string capturedGame = gameName;
            string capturedPath = installPath;
            uint capturedValue = value;
            _ = Task.Run(() => presetService.SetMfgDynamicTargetFps(capturedGame, capturedPath, capturedValue));
        };

        // Custom FPS "Set" button handler
        customFpsBtn.Click += (s, ev) =>
        {
            if (uint.TryParse(customFpsBox.Text, out var customFps) && customFps >= 20 && customFps <= 1000)
            {
                currentTargetFps = customFps;
                customFpsPanel.Visibility = Visibility.Collapsed;
                PopulateFpsCombo(modeCombo.SelectedIndex);
                string capturedGame = gameName;
                string capturedPath = installPath;
                uint capturedFps = customFps;
                _ = Task.Run(() => presetService.SetMfgDynamicTargetFps(capturedGame, capturedPath, capturedFps));
            }
        };
        customFpsBox.KeyDown += (s, ev) =>
        {
            if (ev.Key == Windows.System.VirtualKey.Enter)
            {
                if (uint.TryParse(customFpsBox.Text, out var customFps) && customFps >= 20 && customFps <= 1000)
                {
                    currentTargetFps = customFps;
                    customFpsPanel.Visibility = Visibility.Collapsed;
                    PopulateFpsCombo(modeCombo.SelectedIndex);
                    string capturedGame = gameName;
                    string capturedPath = installPath;
                    uint capturedFps = customFps;
                    _ = Task.Run(() => presetService.SetMfgDynamicTargetFps(capturedGame, capturedPath, capturedFps));
                }
            }
        };

        // ── Show dialog ──
        panel.Width = 380;
        TabsTheme.Restyle(panel);
        customFpsBox.Width = 120; // Restyle stretches inputs; this one sits in a row beside its Set button
        customFpsBtn.Width = double.NaN;
        var dialog = new ContentDialog
        {
            Title = CogDialog.MakeDialogTitle(L("Multi Frame Generation"),
                L("NVIDIA driver profile settings for this game. RTX 50 Series.")),
            Content = TabsTheme.MakeCard(panel),
            CloseButtonText = L("Close"),
            XamlRoot = xamlRoot,
            RequestedTheme = ElementTheme.Dark,
        };
        CogDialog.ApplyDialogLook(dialog, 520);

        await DialogService.ShowSafeAsync(dialog);
    }
}
