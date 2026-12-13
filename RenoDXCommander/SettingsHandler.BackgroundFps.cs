// SettingsHandler.BackgroundFps.cs -- the ⚙ beside Settings › Driver Settings › FPS Limit (and the
// shared dialog used by the per-game Driver Settings › FPS Limit ⚙): NVIDIA Background Application
// Max Frame Rate (0x10835005). Built in C# (XAML constraint).

using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public partial class SettingsHandler
{
    private Button? _backgroundFpsCog;

    /// <summary>
    /// Adds the ⚙ to the global FPS Limit row once, right of the dropdown (same pattern as G-Sync ⚙).
    /// </summary>
    private void EnsureBackgroundFpsCog()
    {
        if (_backgroundFpsCog != null) return;
        var combo = _window.FpsLimitCombo;
        if (combo.Parent is not Grid row) return;

        var cog = new Button
        {
            Content = "⚙",
            Style = (Style)Application.Current.Resources["SettingsIconButtonStyle"],
            Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["SettingsLabelBrush"],
        };
        ToolTipService.SetToolTip(cog, L("Background Application Max Frame Rate (global)."));
        cog.Click += async (_, _) =>
        {
            try
            {
                var xamlRoot = _window.Content.XamlRoot;
                if (xamlRoot == null) return;
                await ShowBackgroundFpsDialogAsync(
                    xamlRoot,
                    App.Services.GetRequiredService<DlssPresetService>(),
                    gameName: null,
                    installPath: null,
                    onChanged: newGlobal =>
                    {
                        uint v = newGlobal ?? 0;
                        ToolTipService.SetToolTip(cog, v == 0
                            ? L("Background Application Max Frame Rate: Off")
                            : L("Background Application Max Frame Rate: {0} FPS", v));
                    });
            }
            catch (Exception ex) { CrashReporter.Log($"[SettingsHandler.BackgroundFpsCog] {ex}"); }
        };

        var inner = new Grid { ColumnSpacing = 6 };
        inner.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        inner.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(inner, 1);
        row.Children.Remove(combo);
        Grid.SetColumn(combo, 0);
        inner.Children.Add(combo);
        Grid.SetColumn(cog, 1);
        inner.Children.Add(cog);
        row.Children.Add(inner);

        _backgroundFpsCog = cog;
    }

    /// <summary>
    /// Shows the Background Application Max Frame Rate (0x10835005) CogDialog.
    /// When <paramref name="gameName"/> is null, edits the global base profile.
    /// When <paramref name="gameName"/> is provided, reads the live global setting, shows "Global (…)"
    /// as the first option, and edits/clears the game's own profile override.
    /// </summary>
    internal static async Task ShowBackgroundFpsDialogAsync(
        XamlRoot xamlRoot,
        DlssPresetService presetSvc,
        string? gameName,
        string? installPath,
        Action<uint?>? onChanged = null)
    {
        bool isPerGame = !string.IsNullOrEmpty(gameName);

        var (globalBgFps, perGameBgFps) = await Task.Run(() =>
        {
            uint g = presetSvc.GetGlobalBackgroundFpsLimit();
            uint? p = isPerGame ? presetSvc.GetPerGameBackgroundFpsLimit(gameName!, installPath ?? "") : null;
            return (g, p);
        });

        var cog = new CogDialog(L("Background FPS"), xamlRoot);
        cog.AddIntro(isPerGame
            ? L("Limits this game's frame rate when it is not the active window (minimised or in the background). Global follows the setting in Settings › Driver Settings.")
            : L("Limits the frame rate of games and 3D applications when they are not the active window (minimised or in the background)."));

        var presets = DlssPresetService.BackgroundFpsLimiterPresets;
        var globalItem = globalBgFps == 0 ? L("Global (Off)") : L("Global ({0} FPS)", globalBgFps);

        (string[] Items, int Index) BuildItems(uint? value)
        {
            var list = new List<string>();
            if (isPerGame) list.Add(globalItem);
            list.AddRange(presets.Select(o => L(o.Name)));

            if (isPerGame && value == null)
                return (list.ToArray(), 0);

            uint target = value ?? 0;
            int presetIdx = Array.FindIndex(presets, o => o.Value == target && o.Value != uint.MaxValue);
            if (presetIdx >= 0)
                return (list.ToArray(), isPerGame ? presetIdx + 1 : presetIdx);

            // Custom value (not in preset list) — insert just above "Custom..."
            list.Insert(list.Count - 1, L("{0} FPS (Custom)", target));
            return (list.ToArray(), list.Count - 2);
        }

        uint? currentValue = isPerGame ? perGameBgFps : globalBgFps;
        var (initialItems, initialIdx) = BuildItems(currentValue);

        var combo = CogDialog.MakeCombo(initialItems, initialIdx);
        combo.MaxDropDownHeight = 300;

        // Inline custom FPS input (shown when "Custom..." is selected — avoids nested ContentDialog)
        var customBox = CogDialog.MakeTextBox(
            currentValue is uint cv && cv >= 5 && cv <= 1000 ? cv.ToString() : "",
            "5–1000");
        var customSetBtn = CogDialog.StyledButton(L("Set"), CogButtonKind.Primary, compact: true);
        var customRow = CogDialog.Inline(customBox, customSetBtn);
        customRow.Visibility = Visibility.Collapsed;

        bool suppress = false;

        async Task ApplyValueAsync(uint? newValue)
        {
            bool ok = await Task.Run(() =>
            {
                if (!isPerGame)
                    return presetSvc.SetGlobalBackgroundFpsLimit(newValue ?? 0);
                if (newValue == null)
                    return presetSvc.ClearPerGameBackgroundFpsLimit(gameName!, installPath ?? "");
                return presetSvc.SetPerGameBackgroundFpsLimit(gameName!, installPath ?? "", newValue.Value);
            });

            if (ok)
            {
                currentValue = newValue;
                onChanged?.Invoke(newValue);
                if (isPerGame && newValue == null)
                    cog.SetSuccess(L("Following global setting ({0}).", globalBgFps == 0 ? L("Off") : L("{0} FPS", globalBgFps)));
                else if ((newValue ?? 0) == 0)
                    cog.SetSuccess(L("Background FPS limit set to Off."));
                else
                    cog.SetSuccess(L("Background FPS limit set to {0} FPS.", newValue!.Value));
            }
            else
            {
                cog.SetError(L("Could not save Background FPS limit to the NVIDIA driver profile."));
            }
        }

        combo.SelectionChanged += (_, _) => UIFactory.Safe(async () => {
            if (suppress) return;
            try
            {
                var items = (string[])combo.ItemsSource;
                int i = combo.SelectedIndex;
                if (i < 0 || i >= items.Length) return;
                var selected = items[i];

                if (isPerGame && i == 0)
                {
                    customRow.Visibility = Visibility.Collapsed;
                    await ApplyValueAsync(null);
                    return;
                }

                int presetIdx = Array.FindIndex(presets, o => L(o.Name) == selected);
                if (presetIdx < 0)
                {
                    customRow.Visibility = Visibility.Collapsed;
                    return;
                }

                if (presets[presetIdx].Value == uint.MaxValue)
                {
                    customRow.Visibility = Visibility.Visible;
                    customBox.Focus(FocusState.Programmatic);
                    return;
                }

                customRow.Visibility = Visibility.Collapsed;
                await ApplyValueAsync(presets[presetIdx].Value);
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[SettingsHandler.BackgroundFps] Selection error — {ex.Message}");
            }
        });

        async Task ApplyCustomAsync()
        {
            if (!uint.TryParse((customBox.Text ?? "").Trim(), out var fps) || fps < 5 || fps > 1000)
            {
                cog.SetError(L("Enter a number between 5 and 1000."));
                return;
            }
            customRow.Visibility = Visibility.Collapsed;
            await ApplyValueAsync(fps);
            var (newItems, newIdx) = BuildItems(currentValue);
            suppress = true;
            combo.ItemsSource = newItems;
            combo.SelectedIndex = newIdx;
            suppress = false;
        }

        customSetBtn.Click += (_, _) => UIFactory.Safe(async () => await ApplyCustomAsync());
        customBox.KeyDown += (_, e) => UIFactory.Safe(async () => {
            if (e.Key == Windows.System.VirtualKey.Enter)
            {
                e.Handled = true;
                await ApplyCustomAsync();
            }
        });

        var controlStack = new StackPanel { Spacing = 8 };
        controlStack.Children.Add(combo);
        controlStack.Children.Add(customRow);

        cog.AddRow(
            L("Background FPS limit"),
            controlStack,
            isPerGame
                ? L("Global is currently {0}. Choose Off to disable the background limit for this game even when a global cap is set.",
                    globalBgFps == 0 ? L("Off") : L("{0} FPS", globalBgFps))
                : L("Applies to all games unless a game sets its own override in Driver Settings."));

        await cog.ShowAsync();
    }
}
