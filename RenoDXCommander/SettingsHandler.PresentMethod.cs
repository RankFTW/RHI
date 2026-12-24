// SettingsHandler.PresentMethod.cs — Global "Vulkan/OpenGL Present Method" (0x20D690F8) and
// "DXVK as Native" (0x20324987) rows in Settings › Driver Settings, added under Global Power Mode in C# (XAML constraint).

using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public partial class SettingsHandler
{
    private ComboBox? _globalPresentMethodCombo;
    private ComboBox? _globalDxvkAsNativeCombo;
    private bool _globalPresentMethodFailed;

    private void EnsureGlobalPresentMethodRow()
    {
        if (_globalPresentMethodCombo != null || _globalPresentMethodFailed) return;
        try
        {
            if (FindRowWith(_window.SettingsCardsPanel, _window.GlobalPowerModeCombo, null) is not (Grid powerRow, StackPanel column))
            {
                _globalPresentMethodFailed = true;
                CrashReporter.Log("[SettingsHandler.EnsureGlobalPresentMethodRow] GlobalPowerModeCombo row not found");
                return;
            }

            int insertAt = column.Children.IndexOf(powerRow) + 1;

            // ── Vulkan/OpenGL Present Method (0x20D690F8) ─────────────────────
            var pmRow = new Grid { ColumnSpacing = 10 };
            pmRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            pmRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MaxWidth = 210 });

            var pmLabel = new TextBlock
            {
                Text = L("Vulkan/OpenGL Present Method"),
                Style = FindStyle("SettingsLabelStyle"),
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
            };
            var pmTip = L("Controls how Vulkan and OpenGL games present frames on NVIDIA GPUs. Prefer layered on DXGI Swapchain lets fullscreen Vulkan/OpenGL games run borderless with Windows HDR and overlays without exclusive fullscreen issues. Auto is the driver default.");
            ToolTipService.SetToolTip(pmLabel, pmTip);
            pmRow.Children.Add(pmLabel);

            var pmCombo = new ComboBox { Style = FindStyle("SettingsComboStyle"), HorizontalAlignment = HorizontalAlignment.Stretch };
            ToolTipService.SetToolTip(pmCombo, pmTip);
            pmCombo.SelectionChanged += (s, e) =>
            {
                if (_window._dlssIndicatorInitializing) return;
                int idx = pmCombo.SelectedIndex;
                var opts = DlssPresetService.VulkanPresentMethodOptions;
                if (idx < 0 || idx >= opts.Length) return;
                uint val = opts[idx].Value;
                var presetSvc = App.Services.GetRequiredService<DlssPresetService>();
                _ = Task.Run(() => presetSvc.SetGlobalVulkanPresentMethod(val));
            };
            Grid.SetColumn(pmCombo, 1);
            pmRow.Children.Add(pmCombo);

            column.Children.Insert(insertAt, pmRow);
            _globalPresentMethodCombo = pmCombo;

            // ── DXVK as Native / Present Method OpenGL/DX flags (0x20324987) ──
            var dxvkRow = new Grid { ColumnSpacing = 10 };
            dxvkRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            dxvkRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MaxWidth = 210 });

            var dxvkLabel = new TextBlock
            {
                Text = L("DXVK as Native"),
                Style = FindStyle("SettingsLabelStyle"),
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
            };
            var dxvkTip = L("NVIDIA OpenGL/DX present method flags for DXVK games (used alongside Prefer layered on DXGI Swapchain). Standard treats DXVK as native; Alternative allows DXVK promotion and DirectFlip. Off is the driver default.");
            ToolTipService.SetToolTip(dxvkLabel, dxvkTip);
            dxvkRow.Children.Add(dxvkLabel);

            var dxvkCombo = new ComboBox { Style = FindStyle("SettingsComboStyle"), HorizontalAlignment = HorizontalAlignment.Stretch };
            ToolTipService.SetToolTip(dxvkCombo, dxvkTip);
            dxvkCombo.SelectionChanged += (s, e) =>
            {
                if (_window._dlssIndicatorInitializing) return;
                int idx = dxvkCombo.SelectedIndex;
                var opts = DlssPresetService.DxvkAsNativeOptions;
                if (idx < 0 || idx >= opts.Length) return;
                uint val = opts[idx].Value;
                var presetSvc = App.Services.GetRequiredService<DlssPresetService>();
                _ = Task.Run(() => presetSvc.SetGlobalVulkanPresentMethodFlags(val));
            };
            Grid.SetColumn(dxvkCombo, 1);
            dxvkRow.Children.Add(dxvkCombo);

            column.Children.Insert(insertAt + 1, dxvkRow);
            _globalDxvkAsNativeCombo = dxvkCombo;
        }
        catch (Exception ex)
        {
            _globalPresentMethodFailed = true;
            CrashReporter.Log($"[SettingsHandler.EnsureGlobalPresentMethodRow] Failed — {ex.Message}");
        }
    }

    private void ApplyGlobalPresentMethodSnapshot(NvApiSettingsSnapshot snapshot)
    {
        EnsureGlobalPresentMethodRow();
        if (_globalPresentMethodCombo != null)
        {
            var opts = DlssPresetService.VulkanPresentMethodOptions;
            _globalPresentMethodCombo.ItemsSource = opts.Select(o => L(o.Name)).ToArray();
            var idx = snapshot.VulkanPresentMethod.HasValue
                ? Array.FindIndex(opts, o => o.Value == snapshot.VulkanPresentMethod.Value)
                : 0; // Default: Auto (0x02)
            _globalPresentMethodCombo.SelectedIndex = idx >= 0 ? idx : 0;
        }
        if (_globalDxvkAsNativeCombo != null)
        {
            var opts = DlssPresetService.DxvkAsNativeOptions;
            _globalDxvkAsNativeCombo.ItemsSource = opts.Select(o => L(o.Name)).ToArray();
            var idx = snapshot.VulkanPresentMethodFlags.HasValue
                ? Array.FindIndex(opts, o => o.Value == snapshot.VulkanPresentMethodFlags.Value)
                : 0; // Default: Off (0x00)
            _globalDxvkAsNativeCombo.SelectedIndex = idx >= 0 ? idx : 0;
        }
    }
}
