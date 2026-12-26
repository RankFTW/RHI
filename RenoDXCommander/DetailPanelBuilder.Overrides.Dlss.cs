// DetailPanelBuilder.Overrides.Dlss.cs — DLSS/Streamline column builder helpers.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

public partial class DetailPanelBuilder
{
    /// <summary>
    /// Builds the ordered ComboBox values and selected index for a DLSS / Streamline version picker.
    /// Pure helper for unit testing without WinUI.
    /// </summary>
    internal static (List<string> Items, int SelectedIndex) BuildDlssComboModel(
        bool isPresent,
        IReadOnlyList<string> availableVersions,
        string? installedVersion,
        string? originalVersion,
        bool driverOverrideActive,
        bool supportsDriverOverride)
    {
        var items = new List<string>();

        if (!isPresent && installedVersion == null && !supportsDriverOverride)
        {
            // Game truly doesn't have this component — show "None"
            items.Add("None");
            return (items, 0);
        }

        string? formattedOriginal = DlssStreamlineService.IsUsableFileVersion(originalVersion)
            ? DlssStreamlineService.FormatVersion(originalVersion)
            : null;

        foreach (var ver in availableVersions)
            items.Add(ver);
        items.Add("Custom");

        // Add a "Default (x.x.x)" entry at the top so the user can restore the original.
        // When originalVersion is null/unknown (e.g. unreadable backup), show plain "Default"
        // instead of masquerading the active swapped DLL as original.
        if (formattedOriginal != null)
            items.Insert(0, $"Default ({formattedOriginal})");
        else
            items.Insert(0, "Default");

        if (supportsDriverOverride)
            items.Add("NVIDIA Override");

        int selectedIndex = 0;
        if (driverOverrideActive && supportsDriverOverride)
        {
            selectedIndex = items.Count - 1;
        }
        else if (installedVersion != null && (isPresent || supportsDriverOverride))
        {
            if (installedVersion.Equals("Custom", StringComparison.OrdinalIgnoreCase))
            {
                selectedIndex = supportsDriverOverride ? items.Count - 2 : items.Count - 1;
            }
            else
            {
                bool matched = false;
                for (int i = 0; i < items.Count; i++)
                {
                    var itemBase = items[i];
                    if (itemBase.StartsWith("Default (", StringComparison.OrdinalIgnoreCase))
                        itemBase = itemBase.Substring("Default (".Length).TrimEnd(')');

                    if (installedVersion.Equals(itemBase, StringComparison.OrdinalIgnoreCase))
                    {
                        selectedIndex = i;
                        matched = true;
                        break;
                    }
                }

                if (!matched)
                {
                    var insertIdx = supportsDriverOverride ? items.Count - 2 : items.Count - 1;
                    items.Insert(insertIdx, installedVersion);
                    selectedIndex = insertIdx;
                }
            }
        }

        return (items, selectedIndex);
    }

    /// <summary>
    /// Builds a single DLSS/Streamline column with label, version ComboBox, optional preset ComboBox, and optional render scale ComboBox.
    /// </summary>
    private StackPanel BuildDlssColumn(string label, bool isPresent,
        IReadOnlyList<string> availableVersions, string? installedVersion,
        (string Name, uint Value)[]? presets, uint currentPreset,
        Func<string, Task> onVersionSelected, Action<uint>? onPresetSelected,
        uint currentRenderScale = 0, Action<uint>? onRenderScaleSelected = null,
        string? originalVersion = null, bool driverOverrideActive = false,
        Func<bool, Task<bool>>? onDriverOverrideToggled = null)
    {
        var col = new StackPanel { Spacing = 4, Opacity = isPresent ? 1.0 : 0.4 };

        var columnLabel = new TextBlock
        {
            Text = L(label), // the caller passes N("...") English; label stays English for the tooltip switch below
            FontSize = 11,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = UIFactory.Brush(ResourceKeys.TextPrimaryBrush),
        };
        // The column is dimmed (and its version combo usually disabled) when the DLL is
        // missing or is 1.x. Disabled controls show no tooltip, so the reason goes on the label.
        if (!isPresent)
            ToolTipService.SetToolTip(columnLabel,
                installedVersion?.StartsWith("1.") == true
                    ? L("DLSS / Streamline 1.x can't be swapped to 2.x or newer.")
                    : L("This game doesn't include this DLL."));
        col.Children.Add(columnLabel);

        // Version ComboBox
        var versionLabel = new TextBlock { Text = L("Version"), FontSize = 10, Foreground = UIFactory.Brush(ResourceKeys.TextTertiaryBrush), Margin = new Thickness(0, 2, 0, 0) };
        col.Children.Add(versionLabel);

        // Build items list and selected index with (Default) marker on the game's original/default version
        var (items, selectedIndex) = BuildDlssComboModel(
            isPresent, availableVersions, installedVersion, originalVersion,
            driverOverrideActive, supportsDriverOverride: onDriverOverrideToggled != null);

        // items are values ("Default", "Custom", "NVIDIA Override", versions): shown translated, picked by index
        static string Shown(string v) =>
            v.StartsWith("Default (", StringComparison.Ordinal) ? L("Default ({0})", v.Substring("Default (".Length).TrimEnd(')'))
            : v is "None" or "Custom" or "NVIDIA Override" or "Default" ? L(v)
            : v;
        var versionCombo = new ComboBox
        {
            ItemsSource = items.Select(Shown).ToList(),
            SelectedIndex = selectedIndex,
            FontSize = 11,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            IsEnabled = isPresent || (onDriverOverrideToggled != null),
            Opacity = 1.0,
            MaxDropDownHeight = 300,
        };

        if (driverOverrideActive)
            ToolTipService.SetToolTip(versionCombo, L("NVIDIA Override is active — the driver is injecting its own latest DLL for this game. Select any other version to disable the override and deploy that version instead."));
        else if (onDriverOverrideToggled != null)
            ToolTipService.SetToolTip(versionCombo, L("Selects which DLL version is copied into the game folder. Default restores the original game DLL. Custom uses your own file from %LocalAppData%\\RHI\\Custom\\DLSS\\. NVIDIA Override lets the driver inject its own latest version instead of a file on disk — equivalent to enabling DLSS Override in NVIDIA App or Profile Inspector."));
        else
            ToolTipService.SetToolTip(versionCombo, L("Selects which DLL version is copied into the game folder. Default restores the original game DLL. Custom uses your own file from %LocalAppData%\\RHI\\Custom\\DLSS\\."));

        col.Children.Add(versionCombo);

        bool versionInit = true;
        bool isDriverOverride = driverOverrideActive;
        int lastVersionIdx = selectedIndex;
        versionCombo.SelectionChanged += (s, ev) => UIFactory.Safe(async () => {
            if (versionInit) return;
            int idx = versionCombo.SelectedIndex;
            if (idx < 0 || idx >= items.Count) return;
            var selected = items[idx];
            var previous = lastVersionIdx >= 0 && lastVersionIdx < items.Count ? items[lastVersionIdx] : null;
            var prevIdx = lastVersionIdx;
            if (string.IsNullOrEmpty(selected)) return;

            if (selected == "NVIDIA Override")
            {
                if (onDriverOverrideToggled == null) return;
                versionCombo.IsEnabled = false;
                try
                {
                    bool ok = await onDriverOverrideToggled(true);
                    if (ok)
                    {
                        isDriverOverride = true;
                        lastVersionIdx = idx;
                    }
                    else
                    {
                        versionInit = true;
                        versionCombo.SelectedIndex = prevIdx;
                        versionInit = false;
                    }
                }
                finally
                {
                    versionCombo.IsEnabled = isPresent || (onDriverOverrideToggled != null);
                }
                return;
            }

            // If we were on NVIDIA Override and switched away, disable it first and wait for confirmation
            bool disabledOverride = false;
            versionCombo.IsEnabled = false;
            try
            {
                if ((isDriverOverride || previous == "NVIDIA Override") && onDriverOverrideToggled != null)
                {
                    bool offOk = await onDriverOverrideToggled(false);
                    if (!offOk)
                    {
                        versionInit = true;
                        versionCombo.SelectedIndex = prevIdx;
                        versionInit = false;
                        return;
                    }
                    isDriverOverride = false;
                    disabledOverride = true;
                }

                // If it's the (Default) item, treat as "Default" (restore original)
                if (selected.StartsWith("Default", StringComparison.OrdinalIgnoreCase))
                    await onVersionSelected("Default");
                else
                    await onVersionSelected(selected);
                lastVersionIdx = idx;
            }
            catch (DlssSwapException ex)
            {
                CrashReporter.Log($"[DetailPanelBuilder.BuildDlssColumn] {label} swap to '{selected}' failed — {ex.Message}");
                // Roll back the driver override if we turned it off before the failed DLL swap
                if (disabledOverride && onDriverOverrideToggled != null)
                {
                    bool restored = await onDriverOverrideToggled(true);
                    isDriverOverride = restored;
                }
                // Put the dropdown back to what is actually on disk / in the profile
                if (previous != null)
                {
                    versionInit = true;
                    versionCombo.SelectedIndex = lastVersionIdx = prevIdx;
                    versionInit = false;
                }
                await ShowDlssSwapErrorAsync(ex.Message);
            }
            finally
            {
                versionCombo.IsEnabled = isPresent || (onDriverOverrideToggled != null);
            }
        });
        versionInit = false;

        // Preset ComboBox (only for SR, RR, FG)
        if (presets != null && isPresent)
        {
            col.Children.Add(new TextBlock { Text = L("Preset"), FontSize = 10, Foreground = UIFactory.Brush(ResourceKeys.TextTertiaryBrush), Margin = new Thickness(0, 2, 0, 0) });

            var presetItems = presets.Select(p => L(p.Name)).ToList(); // names are N() values; picked by index
            int presetIdx = 0;
            for (int i = 0; i < presets.Length; i++)
            {
                if (presets[i].Value == currentPreset) { presetIdx = i; break; }
            }

            var presetCombo = new ComboBox
            {
                ItemsSource = presetItems,
                SelectedIndex = presetIdx,
                FontSize = 11,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                IsEnabled = isPresent,
                MaxDropDownHeight = 300,
            };

            // Add tooltip explaining presets
            string presetTooltip = label switch
            {
                "DLSS Super Resolution" => L("Override the DLSS upscaling model. J/K use the 1st-gen transformer (DLSS 4.0). L/M use the 2nd-gen transformer (DLSS 4.5) with better temporal stability. NVIDIA Recommended uses NVIDIA's per-resolution preset selection."),
                "Ray Reconstruction" => L("Override the Ray Reconstruction denoising model. Higher presets are newer model iterations. NVIDIA Recommended uses NVIDIA's per-resolution preset selection."),
                "Frame Generation" => L("Override the Frame Generation interpolation model. Higher presets are newer model iterations. NVIDIA Recommended uses NVIDIA's per-resolution preset selection."),
                _ => ""
            };
            if (!string.IsNullOrEmpty(presetTooltip))
                ToolTipService.SetToolTip(presetCombo, presetTooltip);

            bool presetInit = true;
            presetCombo.SelectionChanged += (s, ev) =>
            {
                if (presetInit) return;
                var idx = presetCombo.SelectedIndex;
                if (idx >= 0 && idx < presets.Length)
                    onPresetSelected?.Invoke(presets[idx].Value);
            };
            presetInit = false;
            col.Children.Add(presetCombo);
        }

        // Render Scale ComboBox (only for SR and RR)
        if (onRenderScaleSelected != null && isPresent)
        {
            col.Children.Add(new TextBlock { Text = L("Render Scale"), FontSize = 10, Foreground = UIFactory.Brush(ResourceKeys.TextTertiaryBrush), Margin = new Thickness(0, 2, 0, 0) });
            var rsOptions = DlssPresetService.RenderScaleOptions;
            var rsItems = rsOptions.Select(o => L(o.Name)).ToList(); // names are N() values; picked by index

            // Determine current selection
            int rsIdx = 0; // Off
            if (currentRenderScale > 0)
            {
                // Check if it matches a named option
                int namedIdx = Array.FindIndex(rsOptions, o => o.Value == currentRenderScale);
                if (namedIdx >= 0)
                    rsIdx = namedIdx;
                else
                    rsIdx = rsItems.Count - 1; // Custom
            }

            // If Custom is selected, show the percentage in the item text
            if (rsIdx == rsItems.Count - 1 && currentRenderScale > 0)
                rsItems[^1] = $"Custom ({currentRenderScale}%)";

            var rsCombo = new ComboBox
            {
                ItemsSource = rsItems,
                SelectedIndex = rsIdx,
                FontSize = 11,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                IsEnabled = isPresent,
                MaxDropDownHeight = 300,
            };
            ToolTipService.SetToolTip(rsCombo,
                L("Override the DLSS render resolution scale. Off = game controls the scale.\nNamed presets set a fixed percentage. Custom lets you enter any value from 33-100%."));

            bool rsInit = true;
            rsCombo.SelectionChanged += (s, ev) =>
            {
                if (rsInit) return;
                var idx = rsCombo.SelectedIndex;
                if (idx < 0 || idx >= rsOptions.Length) return;

                if (rsOptions[idx].Name == "Custom")
                {
                    // Show a TextBox inline — replace the combo temporarily
                    var parent = rsCombo.Parent as StackPanel;
                    if (parent == null) return;
                    uint applied = currentRenderScale; // the last scale applied: Esc goes back to it
                    var comboIdx = parent.Children.IndexOf(rsCombo);
                    var inputBox = new TextBox
                    {
                        PlaceholderText = "33-100",
                        FontSize = 11,
                        HorizontalAlignment = HorizontalAlignment.Stretch,
                        MaxLength = 3,
                    };
                    ToolTipService.SetToolTip(inputBox,
                        L("Render scale as a percentage of output resolution (33 to 100). Enter to apply, Esc to cancel."));
                    bool committed = false;
                    inputBox.KeyDown += (ks, ke) =>
                    {
                        if (ke.Key == Windows.System.VirtualKey.Enter)
                        {
                            ke.Handled = true;
                            if (committed) return;
                            committed = true;
                            // Invalid = Off.
                            applied = ParseCustomRenderScale(inputBox.Text) ?? 0;
                            // Defocus the TextBox by briefly disabling it — WinUI 3 has no
                            // direct "clear focus" API, and FocusManager.TryMoveFocus is
                            // unreliable in imperative panel contexts.
                            inputBox.IsEnabled = false;
                            inputBox.IsEnabled = true;
                            onRenderScaleSelected(applied);
                        }
                        else if (ke.Key == Windows.System.VirtualKey.Escape)
                        {
                            ke.Handled = true;
                            if (committed) return;
                            committed = true;
                            // Cancel: put the last applied value back before defocusing
                            inputBox.Text = applied == 0 ? "" : applied.ToString();
                            inputBox.IsEnabled = false;
                            inputBox.IsEnabled = true;
                            onRenderScaleSelected(applied);
                        }
                    };
                    inputBox.LostFocus += (ls, le) =>
                    {
                        if (committed) return;
                        committed = true;
                        applied = ParseCustomRenderScale(inputBox.Text) ?? applied; // invalid: keep the last one
                        onRenderScaleSelected(applied);
                    };
                    parent.Children[comboIdx] = inputBox;
                    inputBox.Focus(FocusState.Programmatic);
                }
                else
                {
                    onRenderScaleSelected(rsOptions[idx].Value);
                }
            };
            rsInit = false;
            col.Children.Add(rsCombo);
        }

        return col;
    }

    /// <summary>A typed custom render scale (33 to 100 percent), or null when it isn't one.</summary>
    internal static uint? ParseCustomRenderScale(string? text) =>
        uint.TryParse(text, out var val) && val is >= 33 and <= 100 ? val : null;

    private static Border MakeDlssDivider(int column)
    {
        var divider = new Border
        {
            Width = 1,
            Background = UIFactory.Brush(ResourceKeys.BorderDefaultBrush),
            VerticalAlignment = VerticalAlignment.Stretch,
            Margin = new Thickness(0, 0, 0, 0),
        };
        Grid.SetColumn(divider, column);
        return divider;
    }

    /// <summary>Tells the user "Default" left a DLL alone because another RHI component placed or uses it.</summary>
    private Task ShowDlssRestoreRefusedAsync(string dllPath, string? installPath)
    {
        var reason = DlssStreamlineService.RestoreBlockedReason(dllPath, installPath);
        CrashReporter.Log($"[DetailPanelBuilder.ShowDlssRestoreRefusedAsync] Default refused for '{dllPath}' — {reason ?? "no reason found"}");
        return ShowDlssSwapErrorAsync(
            L("{0} was left as it is because another RHI component placed or uses it ({1}). "
            + "Uninstall that component to put the game's own file back.", Path.GetFileName(dllPath), reason ?? L("unknown")));
    }

    /// <summary>Tells the user why a DLSS / Streamline swap couldn't be applied.</summary>
    private async Task ShowDlssSwapErrorAsync(string message)
    {
        var xamlRoot = _window.Content?.XamlRoot;
        if (xamlRoot == null) return;
        await DialogService.ShowSafeAsync(new ContentDialog
        {
            Title = L("Couldn't change DLSS files"),
            Content = new TextBlock { Text = L(message), TextWrapping = TextWrapping.Wrap },
            CloseButtonText = L("OK"),
            XamlRoot = xamlRoot,
        });
    }
}