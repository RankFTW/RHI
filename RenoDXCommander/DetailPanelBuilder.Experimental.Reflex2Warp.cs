// DetailPanelBuilder.Experimental.Reflex2Warp.cs — Experimental › Reprojection row for Reflex2Warp (JeanueOW/reflex2warp):
// NVIDIA Reflex 2 Frame Warp in DirectX 12 games with DLSS. Install / remove go through MainViewModel.Reflex2Warp.cs,
// files and staging through Reflex2WarpService. The ⚙ has the main choices of the add-on's own panel (Reflex2Warp.ini).

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

public partial class DetailPanelBuilder
{
    private void BuildReflex2WarpRow(GameCardViewModel card, StackPanel body)
    {
        var vm          = _window.ViewModel;
        var installPath = card.InstallPath ?? "";
        bool isInstalled = Reflex2WarpService.IsInstalledIn(installPath);
        bool isOurs      = Reflex2WarpService.IsRhiInstalled(installPath);
        bool pulled      = FeatureFlags.IsExperimentalHidden(FeatureFlags.ExperimentalReflex2Warp);
        var block = pulled
            ? (L("Not offered right now"), L("Reflex2Warp has been taken out of RHI for now. You can still remove it from this game."))
            : vm.Reflex2WarpBlock(card);

        string statusText  = isOurs ? Reflex2WarpService.InstalledVersion(installPath) ?? L("Installed")
                           : isInstalled ? L("Manual") : L("Ready");
        string statusColor = isOurs ? "#5ECB7D" : isInstalled ? "#E8C46A" : "#A0AABB";

        var row = new Grid { ColumnSpacing = 8 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(PanelColW(1, 0, 350, _window.ExperimentalContainer.ActualWidth)) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });

        var label = new TextBlock
        {
            Text = "Reflex2Warp",
            FontSize = 12,
            Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var tip = L("Reflex2Warp by JeanueOW brings NVIDIA's Reflex 2 Frame Warp to games with DLSS: the camera follows your mouse, gamepad and movement "
            + "at your display's refresh rate, even when the game runs at 30 fps. Works with DLSS Frame Generation and keeps the HUD still.") + "\n"
            + L("Game") + ": " + L("DLSS turned on and a borderless window. Single player only.") + "\n"
            + L("API") + ": " + L("DirectX 12, 64-bit, with ReShade 6.8 or newer (with add-on support) and a GeForce RTX card.");
        if (isInstalled && !isOurs) tip += "\n\n" + L("Reflex2Warp is in this game's add-on folder, but RHI didn't install it. Install replaces it with the latest release (the files there are kept as a backup).");
        ToolTipService.SetToolTip(label, tip);
        Grid.SetColumn(label, 0);
        row.Children.Add(label);

        var statusBlock = new TextBlock
        {
            Text = statusText,
            FontSize = 12,
            Foreground = UIFactory.GetBrush(statusColor),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalTextAlignment = TextAlignment.Center,
            TextDecorations = isOurs ? Windows.UI.Text.TextDecorations.Underline : Windows.UI.Text.TextDecorations.None,
        };
        if (isOurs)
        {
            ToolTipService.SetToolTip(statusBlock, L("Click to open GitHub releases"));
            statusBlock.PointerPressed += (_, _) => _ = Windows.System.Launcher.LaunchUriAsync(new Uri(Reflex2WarpService.ReleasesUrl));
            AttachLinkCursor(statusBlock);
        }
        Grid.SetColumn(statusBlock, 1);
        row.Children.Add(statusBlock);

        var infoBtn = new Button
        {
            Content = L("Info"), FontSize = 11, Padding = new Thickness(6, 2, 6, 2), Width = 36, Height = 32,
            Background = UIFactory.Brush(ResourceKeys.AccentBlueBgBrush),
            Foreground = UIFactory.Brush(ResourceKeys.AccentBlueBrush),
            BorderBrush = UIFactory.Brush(ResourceKeys.AccentBlueBorderBrush),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
        };
        ToolTipService.SetToolTip(infoBtn, L("Open Reflex2Warp's GitHub page"));
        infoBtn.Click += (_, _) => _ = Windows.System.Launcher.LaunchUriAsync(new Uri(Reflex2WarpService.RepoUrl));
        Grid.SetColumn(infoBtn, 2);
        row.Children.Add(infoBtn);

        bool btnEnabled = block == null;
        var installBtn = new Button
        {
            Content = !btnEnabled ? "⚠  " + block!.Value.Item1
                    : isOurs ? "↺  " + L("Reinstall Reflex2Warp") : "⬇  " + L("Install Reflex2Warp"),
            FontSize = 12, Height = 32, HorizontalAlignment = HorizontalAlignment.Stretch, CornerRadius = new CornerRadius(8),
            Background  = isOurs ? UIFactory.GetBrush("#182840") : UIFactory.Brush(ResourceKeys.AccentBlueBgBrush),
            Foreground  = isOurs ? UIFactory.GetBrush("#7AACDD") : UIFactory.Brush(ResourceKeys.AccentBlueBrush),
            BorderBrush = isOurs ? UIFactory.GetBrush("#2A4468") : UIFactory.Brush(ResourceKeys.AccentBlueBorderBrush),
            BorderThickness = new Thickness(1),
            IsEnabled = btnEnabled,
            Opacity = btnEnabled ? 1.0 : 0.35,
        };
        if (!btnEnabled)
        {
            ToolTipService.SetToolTip(installBtn, block!.Value.Item2);
            ToolTipService.SetToolTip(label, $"{tip}\n\n{block.Value.Item2}");
        }
        else
            ToolTipService.SetToolTip(installBtn, L("Install Reflex2Warp in this game: the add-on and its mouse helper next to ReShade, and NVIDIA's Frame Warp file (nvngx_latewarp.dll) next to the game's DLSS. "
                + "Turn DLSS on and run the game in a borderless window."));

        installBtn.Click += (_, _) => UIFactory.Safe(async () => {
            if (string.IsNullOrEmpty(installPath)) return;
            if (card.IsRunning)
            {
                ToolTipService.SetToolTip(installBtn, L("Close the game first: its files are in use."));
                return;
            }
            var xamlRoot = installBtn.XamlRoot ?? _window.Content.XamlRoot;
            installBtn.IsEnabled = false;
            if (!isOurs && await Task.Run(() => MainViewModel.Reflex2WarpConflictsWithFrameWarp(card)))
            {
                var choice = await DialogService.ShowSafeAsync(new ContentDialog
                {
                    Title = L("FrameWarp is installed in this game"),
                    Content = new TextBlock
                    {
                        Text = L("FrameWarp and Reflex2Warp do the same job: both move the camera between frames and show the result over the game. Use one of them, and remove FrameWarp first."),
                        TextWrapping = TextWrapping.Wrap, MaxWidth = 480,
                    },
                    PrimaryButtonText = L("Install anyway"),
                    CloseButtonText = L("Cancel"),
                    DefaultButton = ContentDialogButton.Close,
                    XamlRoot = xamlRoot,
                    RequestedTheme = ElementTheme.Dark,
                });
                if (choice != ContentDialogResult.Primary) { installBtn.IsEnabled = true; return; }
            }
            installBtn.Content = L("Downloading...");
            var error = await vm.InstallReflex2WarpAsync(card);
            if (error == null) { RequestExperimentalRebuild(card); return; }
            installBtn.Content = L("Install failed");
            installBtn.IsEnabled = true;
            ToolTipService.SetToolTip(installBtn, error);
            await DialogService.ShowSafeAsync(new ContentDialog
            {
                Title = L("Reflex2Warp wasn't installed"),
                Content = new TextBlock { Text = error, TextWrapping = TextWrapping.Wrap },
                CloseButtonText = L("OK"),
                XamlRoot = xamlRoot,
                RequestedTheme = ElementTheme.Dark,
            });
        });
        Grid.SetColumn(installBtn, 3);
        row.Children.Add(installBtn);

        var cogBtn = CogDialog.MakeCogButton(L("Reflex2Warp settings"));
        cogBtn.Click += (_, _) => UIFactory.Safe(() => ShowReflex2WarpSettingsAsync(card));
        Grid.SetColumn(cogBtn, 4);
        row.Children.Add(cogBtn);

        var removeBtn = new Button
        {
            Width = 36, Height = 32, Padding = new Thickness(0),
            Background = UIFactory.Brush(ResourceKeys.AccentRedBgBrush),
            Foreground = UIFactory.Brush(ResourceKeys.AccentRedBrush),
            BorderBrush = UIFactory.Brush(ResourceKeys.AccentPurpleBorderBrush),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
            Content = new TextBlock { Text = "✕", FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, Foreground = UIFactory.Brush(ResourceKeys.AccentRedBrush) },
            Opacity = isOurs ? 1.0 : 0,
            IsHitTestVisible = isOurs,
        };
        ToolTipService.SetToolTip(removeBtn, L("Remove Reflex2Warp from this game (the add-on, its mouse helper and settings, and the nvngx_latewarp.dll RHI added)"));
        removeBtn.Click += (_, _) => UIFactory.Safe(async () => {
            if (card.IsRunning)
            {
                ToolTipService.SetToolTip(removeBtn, L("Close the game first: its files are in use."));
                return;
            }
            removeBtn.IsEnabled = false;
            await vm.UninstallReflex2WarpAsync(card);
            RequestExperimentalRebuild(card);
        });
        Grid.SetColumn(removeBtn, 5);
        row.Children.Add(removeBtn);

        body.Children.Add(row);
    }

    internal async Task ShowReflex2WarpSettingsAsync(GameCardViewModel card)
    {
        var installPath = card.InstallPath ?? "";
        bool isInstalled = Reflex2WarpService.IsInstalledIn(installPath);
        var ini = isInstalled ? Reflex2WarpService.IniPath(installPath) : "";
        var cog = new CogDialog("Reflex2Warp", _window.Content.XamlRoot);
        cog.AddIntro(L("Reflex2Warp captures each frame and moves it to where the camera is now with NVIDIA's Reflex 2 Frame Warp, "
            + "so turning and moving look smooth at your refresh rate. Animations still run at the game's own frame rate."));
        cog.AddWarning(L("Single player only: Reflex2Warp hooks the game's NVIDIA libraries. Using it online can get your account banned."));
        cog.AddNote(L("Experimental: its author has tested the Monster Hunter Wilds: Ascendance beta, Onimusha: Way of the Sword, Vodka, Stellar Blade and Warhammer 40,000: Darktide. Others may work."));

        // ── Settings (Reflex2Warp.ini: the add-on reads it when the game starts and rewrites it from its panel) ──
        cog.AddSection(L("Settings"));
        if (!isInstalled)
            cog.AddNote(L("Install Reflex2Warp to change its settings."));
        else
        {
            var (present, character, movement) = await Task.Run(() =>
                (ReadReflex2Warp(ini, "PresentMode"), ReadReflex2Warp(ini, "ProtectCharacter"), ReadReflex2Warp(ini, "WarpMovementThirdPerson")));

            bool Write(string key, string value)
            {
                if (card.IsRunning) { cog.SetError(L("Close the game first: Reflex2Warp reads these when the game starts.")); return false; }
                try
                {
                    Dlssg20_30Service.WriteIniValue(ini, Reflex2WarpService.IniSection, key, value);
                    CrashReporter.Log($"[DetailPanelBuilder.ShowReflex2WarpSettings] '{card.GameName}': {key}={value}");
                    cog.SetSuccess(L("Saved."));
                    return true;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    CrashReporter.Log($"[DetailPanelBuilder.ShowReflex2WarpSettings] '{ini}' — {ex.Message}");
                    cog.SetError(L("Couldn't save: {0}", ex.Message));
                    return false;
                }
            }

            var offOn = new[] { L("Off"), L("On") };
            cog.AddCombo(L("Presentation"),
                L("Own presentation updates the view at your display's refresh rate. In the game's frames warps each picture once, and feels more responsive with DLSS Frame Generation."),
                new[] { L("Own presentation (default)"), L("In the game's frames") }, present == "0" ? 1 : 0,
                i => Write("PresentMode", i == 0 ? "1" : "0"));
            cog.AddCombo(L("Reduce character ghosting"),
                L("Third-person games: keeps the character steady while the camera turns. On by default."),
                offOn, character == "0" ? 0 : 1, i => Write("ProtectCharacter", i == 1 ? "1" : "0"));
            cog.AddCombo(L("Smooth background motion as you move"),
                L("Third-person games: also smooths the scenery while you walk, run or strafe, not only camera turns. Off by default."),
                offOn, movement == "1" ? 1 : 0, i => Write("WarpMovementThirdPerson", i == 1 ? "1" : "0"));

            var (latewarpOk, folders) = await Task.Run(() => MainViewModel.Reflex2WarpLatewarpState(card));
            if (latewarpOk)
                cog.AddNote(L("NVIDIA's Frame Warp file (nvngx_latewarp.dll 310.7.0) is next to the game's DLSS: {0}", string.Join(", ", folders)));
            else
                cog.AddWarning(L("NVIDIA's Frame Warp file (nvngx_latewarp.dll 310.7.0) isn't next to the game's DLSS, so Reflex2Warp can't work. Reinstall Reflex2Warp to put it back."));
        }

        // ── Using it ─────────────────────────────────────────────────────────
        cog.AddSection(L("Using it"));
        cog.AddNote(L("Turn DLSS on in the game and use a borderless window, then turn the camera with the mouse a few times so it can measure your sensitivity. DLSS Frame Generation can stay on."));
        cog.AddNote(L("F8 turns Frame Warp on and off. F9 calibrates the mouse: press it, turn exactly 360 degrees, press it again. Everything else is in ReShade's overlay (Home) > Add-ons > Reflex2Warp."));
        cog.AddNote(L("If the game keeps the graphics card fully busy, cap its frame rate: Frame Warp needs some room to keep up with your refresh rate."));

        cog.AddSection(L("Files"));
        cog.AddButtons(
            cog.MakeButton(L("Open GitHub page"), CogButtonKind.Secondary,
                async () => { await Windows.System.Launcher.LaunchUriAsync(new Uri(Reflex2WarpService.RepoUrl)); }),
            cog.MakeOpenFileButton(L("Open Reflex2Warp.ini"), ini),
            cog.MakeOpenFileButton(L("Open ReShade.log"), isInstalled ? Path.Combine(installPath, "ReShade.log") : null));
        await cog.ShowAsync();
    }

    private static string? ReadReflex2Warp(string ini, string key)
    {
        try { return Dlssg20_30Service.ReadIniValue(ini, Reflex2WarpService.IniSection, key); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[DetailPanelBuilder.ReadReflex2Warp] '{ini}' — {ex.Message}");
            return null;
        }
    }
}
