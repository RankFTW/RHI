// DetailPanelBuilder.Extras.AnrStandalone.cs — Extras row & cog dialog for Standalone ANR (_nvngx.dll + anr\).

using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public partial class DetailPanelBuilder
{
    private void BuildAnrStandaloneRow(GameCardViewModel card, StackPanel body)
    {
        var installPath = card.InstallPath ?? "";
        bool installed = AnrStandaloneService.IsInstalledIn(installPath);
        var version = installed ? AnrStandaloneService.ReadVersion(installPath) : null;
        string name = AnrStandaloneService.ShortName;
        string tip = L("Apex Neural Rendering (ANR) unified standalone drop-in (_nvngx.dll + anr\\): replaces DLSS Super Resolution, Ray Reconstruction, and Frame Generation (up to 6x) directly — no OptiScaler needed.") + "\n"
            + L("GPU") + ": " + L("NVIDIA RTX 20/30/40/50 & GTX 16, AMD RX 5000–9000 / Steam Deck / RDNA APUs, and Intel Arc & Core Ultra. If a game on Windows + NVIDIA ignores standalone _nvngx.dll (loads NVIDIA's DriverStore copy instead), or on AMD/Intel GPUs that hide the DLSS menu, use OptiScaler with the ANR preset instead.") + "\n"
            + L("Game") + ": " + L("must already have DLSS Super Resolution, Ray Reconstruction, or Frame Generation in its graphics menu. Toggle SR, RR, FG, status HUD (F11), and multiplier independently in the cog (anr\\anr.ini).") + "\n"
            + L("API") + ": " + L("64-bit DirectX 12 and Vulkan only. No ASI Loader, OptiScaler, or ReShade needed. Single-player / offline games only (not for online anti-cheat games). Use one DLSS replacement per game (not with OptiScaler, DLSS Enabler, or RTX Encore).");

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

        string status = installed ? (version ?? L("Installed")) : L("Ready");
        Put(1, new TextBlock
        {
            Text = status,
            FontSize = 12,
            HorizontalAlignment = HorizontalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = UIFactory.GetBrush(installed ? "#5ECB7D" : "#A0AABB"),
        }, installed ? (version != null ? $"ANR {version} (_nvngx.dll)" : "_nvngx.dll") : status);

        var info = CogDialog.StyledButton(L("Info"), CogButtonKind.Primary, compact: true);
        info.Width = 36;
        info.Padding = new Thickness(0);
        info.Click += (_, _) => _ = Windows.System.Launcher.LaunchUriAsync(new Uri(AnrStandaloneService.ReleasesPage));
        Put(2, info, "Apex Compute · Apex Neural Rendering (ANR)");

        var action = CogDialog.StyledButton(installed ? L("Reinstall") : L("Install") + " " + name, CogButtonKind.Primary);
        action.HorizontalAlignment = HorizontalAlignment.Stretch;
        action.Height = 32;

        var cog = CogDialog.MakeCogButton(AnrStandaloneService.DisplayName);

        string? blockTip = null;
        if (!installed)
        {
            if (ExtraBlocker(card, ExtraKind.AnrStandalone) is { } conflict)
            {
                ApplyExtraBlock(action, null, ExtraKind.AnrStandalone, conflict);
                blockTip = ExtraBlockReason(ExtraKind.AnrStandalone, conflict);
            }
            else if (card.IsDxvkBlacklisted)
            {
                action.IsEnabled = false;
                blockTip = L("Anti-cheat game");
            }
            else if (card.Is32Bit)
            {
                action.IsEnabled = false;
                blockTip = L("ANR (Standalone) requires a 64-bit DirectX 12 or Vulkan game.");
            }
            else if (string.IsNullOrWhiteSpace(installPath) || XboxPaths.IsWindowsApps(installPath))
            {
                action.IsEnabled = false;
                blockTip = L("Not available here");
            }
        }
        Put(3, action, blockTip ?? tip);
        Put(4, cog, AnrStandaloneService.DisplayName);

        var remove = CogDialog.StyledButton("✕", CogButtonKind.Danger, compact: true);
        remove.Width = 36;
        remove.Padding = new Thickness(0);
        remove.IsEnabled = installed;
        remove.Opacity = installed ? 1 : 0;
        Put(5, remove, L("Removes _nvngx.dll and the anr\\ folder from the game folder (restores any original _nvngx.dll)."));

        body.Children.Add(row);

        async Task ShowErrorAsync(string message) => await DialogService.ShowSafeAsync(new ContentDialog
        {
            Title = AnrStandaloneService.DisplayName,
            Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
            CloseButtonText = L("OK"),
            XamlRoot = _window.Content.XamlRoot,
            RequestedTheme = ElementTheme.Dark,
        });

        action.Click += (_, _) => UIFactory.Safe(async () =>
        {
            row.IsHitTestVisible = false;
            try
            {
                var st = _window.ViewModel.Settings;
                if (!installed && !await ShowClosedSourceNoticeAsync("Apex Neural Rendering (ANR)", "Apex Compute",
                        () => st.AnrFgClosedSourceDismissed, () => st.AnrFgClosedSourceDismissed = true, _window.Content.XamlRoot))
                    return;

                action.Content = L("Installing...");
                var err = await _window.ViewModel.InstallAnrStandaloneAsync(card);
                if (err != null) await ShowErrorAsync(err);
                RequestExtrasRebuild(card);
            }
            finally { row.IsHitTestVisible = true; }
        });

        cog.Click += (_, _) => UIFactory.Safe(async () =>
        {
            await ShowAnrStandaloneSettingsAsync(card);
            RequestExtrasRebuild(card);
        });

        remove.Click += (_, _) => UIFactory.Safe(async () =>
        {
            row.IsHitTestVisible = false;
            try
            {
                var err = await _window.ViewModel.UninstallAnrStandaloneAsync(card);
                if (err != null) await ShowErrorAsync(err);
                RequestExtrasRebuild(card);
            }
            finally { row.IsHitTestVisible = true; }
        });
    }

    private async Task ShowAnrStandaloneSettingsAsync(GameCardViewModel card)
    {
        var dir = card.InstallPath ?? "";
        bool installed = AnrStandaloneService.IsInstalledIn(dir);
        var dialog = new CogDialog(AnrStandaloneService.DisplayName, _window.Content.XamlRoot);

        dialog.AddIntro(L("Unified standalone drop-in (_nvngx.dll + anr\\) replacing DLSS Super Resolution, Ray Reconstruction, and Frame Generation without OptiScaler. Single-player / offline 64-bit DX12 and Vulkan games only."));
        dialog.AddNote(L("In-game hotkeys: Status HUD toggle (F11 by default, configurable below), F6 starts/stops nr-record, F7 captures an 8-frame burst. Restart the game after changing settings. If a game on Windows + NVIDIA ignores standalone _nvngx.dll (no status HUD or anr\\anr-*.log), use OptiScaler with the ANR preset instead."));

        if (installed)
        {
            var cur = await Task.Run(() => AnrStandaloneService.ReadSettings(dir));
            var version = AnrStandaloneService.ReadVersion(dir);
            if (!string.IsNullOrEmpty(version))
                dialog.AddNote(L("Installed version: {0}", version));

            dialog.AddSection(L("Features (anr\\anr.ini)"));

            var srToggle = new ToggleSwitch { IsOn = cur.Sr, OnContent = L("ANR"), OffContent = L("NVIDIA DLSS") };
            dialog.AddRow(L("Super Resolution (SR)"), srToggle);

            var rrToggle = new ToggleSwitch { IsOn = cur.Rr, OnContent = L("ANR"), OffContent = L("NVIDIA DLSS") };
            dialog.AddRow(L("Ray Reconstruction (RR)"), rrToggle);

            var fgToggle = new ToggleSwitch { IsOn = cur.Fg, OnContent = L("ANR"), OffContent = L("NVIDIA DLSS-G") };
            dialog.AddRow(L("Frame Generation (FG)"), fgToggle);

            var hudToggle = new ToggleSwitch { IsOn = cur.Overlay, OnContent = L("On"), OffContent = L("Off") };
            dialog.AddRow(L("Status HUD"), hudToggle);

            var keyValues = new List<string> { "F11", "F10", "F9", "F8", "F12", "Home", "Insert", "End", "PageUp", "PageDown", "Pause", "ScrollLock", "" };
            var keyLabels = new List<string> { "F11", "F10", "F9", "F8", "F12", "Home", "Insert", "End", "PageUp", "PageDown", "Pause", "ScrollLock", L("Off") };
            int keyIdx = keyValues.FindIndex(k => k.Equals(cur.OverlayKey, StringComparison.OrdinalIgnoreCase));
            if (keyIdx < 0)
            {
                keyValues.Insert(0, cur.OverlayKey);
                keyLabels.Insert(0, cur.OverlayKey);
                keyIdx = 0;
            }
            var hudKeyCombo = CogDialog.MakeCombo(keyLabels.ToArray(), keyIdx);
            dialog.AddRow(L("Status HUD hotkey"), hudKeyCombo);

            string[] corners = ["top right", "top left", "bottom right", "bottom left"];
            int cornerIdx = Array.FindIndex(corners, c => c.Equals(cur.OverlayCorner, StringComparison.OrdinalIgnoreCase));
            var hudCornerCombo = CogDialog.MakeCombo(
                [L("Top right"), L("Top left"), L("Bottom right"), L("Bottom left")],
                cornerIdx >= 0 ? cornerIdx : 0);
            dialog.AddRow(L("Status HUD corner"), hudCornerCombo);

            string[] maxGenLabels = ["2x (1)", "3x (2)", "4x (3)", "5x (4)", "6x (5)"];
            var maxGenCombo = CogDialog.MakeCombo(maxGenLabels, Math.Clamp(cur.MaxGenerated - 1, 0, 4));
            dialog.AddRow(L("Max frame multiplier"), maxGenCombo);

            string[] hudInputs = ["auto", "backbuffer"];
            var hudInputCombo = CogDialog.MakeCombo([L("Auto (HUD-less)"), L("Backbuffer (with HUD)")],
                cur.HudInput == "backbuffer" ? 1 : 0);
            dialog.AddRow(L("FG HUD input"), hudInputCombo);

            string[] fallbacks = ["nvidia", "none"];
            var fallbackCombo = CogDialog.MakeCombo([L("NVIDIA DLSS"), L("None")],
                cur.Fallback == "none" ? 1 : 0);
            dialog.AddRow(L("Fallback"), fallbackCombo);

            dialog.UseApplyButton(L("Save"));
            AddHideExtraSection(dialog, ExtraIds.AnrStandalone);

            if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            {
                var next = new AnrStandaloneSettings(
                    Sr: srToggle.IsOn,
                    Rr: rrToggle.IsOn,
                    Fg: fgToggle.IsOn,
                    Overlay: hudToggle.IsOn,
                    MaxGenerated: Math.Clamp(maxGenCombo.SelectedIndex + 1, 1, 5),
                    HudInput: hudInputs[Math.Clamp(hudInputCombo.SelectedIndex, 0, 1)],
                    Fallback: fallbacks[Math.Clamp(fallbackCombo.SelectedIndex, 0, 1)],
                    OverlayKey: keyValues[Math.Clamp(hudKeyCombo.SelectedIndex, 0, keyValues.Count - 1)],
                    OverlayCorner: corners[Math.Clamp(hudCornerCombo.SelectedIndex, 0, corners.Length - 1)]);
                var err = await Task.Run(() => AnrStandaloneService.WriteSettings(dir, next));
                if (err != null)
                {
                    await DialogService.ShowSafeAsync(new ContentDialog
                    {
                        Title = AnrStandaloneService.DisplayName,
                        Content = new TextBlock { Text = err, TextWrapping = TextWrapping.Wrap },
                        CloseButtonText = L("OK"),
                        XamlRoot = _window.Content.XamlRoot,
                        RequestedTheme = ElementTheme.Dark,
                    });
                }
            }
        }
        else
        {
            dialog.AddNote(L("Install ANR (Standalone) first to configure Super Resolution, Ray Reconstruction, Frame Generation, and HUD settings in anr\\anr.ini."));
            AddHideExtraSection(dialog, ExtraIds.AnrStandalone);
            await dialog.ShowAsync();
        }
    }
}
