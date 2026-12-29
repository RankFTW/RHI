// DetailPanelBuilder.Extras.Hsf.cs — Extras section (MFG Unlocks): HSF (Hunter's Sloppy Frames) row, its install
// notice and its ⚙ dialog. The work is in MainViewModel.Hsf.cs / HsfService.

using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;
using RenoDXCommander.ViewModels;
using System;
using System.IO;
using System.Threading.Tasks;

namespace RenoDXCommander;

public partial class DetailPanelBuilder
{
    private static string HsfTooltip =>
        L("HSF (Hunter's Sloppy Frames) — RHI's recommended frame generation mod: DLSS Frame Generation, Intel XeMFG, and optional Apex Compute ANR (up to 6x), plus optional NVIDIA Reflex 2 Frame Warp (beta, DirectX 12), as a ReShade add-on.") + "\n"
        + L("GPU") + ": " + L("RTX 20 or newer, up to 6x with DLSS-G or XeMFG on tensor cores (HSF unlocks 2x to 6x on RTX 20, 30 and 40 by itself).") + "\n"
        + L("Game") + ": " + L("Needs no frame generation of its own. Uses the game's DLSS data in DirectX 12 games with DLSS, and optical flow from iMMERSE LaunchPad everywhere else. Includes HSF Monitor. Single-player games only.") + "\n"
        + L("API") + ": " + L("DirectX 9, 11, 12, Vulkan, and OpenGL (experimental), 32-bit and 64-bit. Needs ReShade with add-on support.");

    private void BuildHsfRow(GameCardViewModel card, StackPanel body)
    {
        _window.ViewModel.SetLastUiAction($"BuildHsfRow({card.GameName})");
        var svc         = App.Services.GetRequiredService<HsfService>();
        var installPath = card.InstallPath ?? "";

        bool isInstalled  = HsfService.IsInstalledIn(installPath, card.Is32Bit);
        bool rhiInstalled = isInstalled && HsfService.IsRhiInstalled(installPath);
        var installedVer  = rhiInstalled ? HsfService.ReadMarker(installPath).Version : null;
        var betaLabel     = rhiInstalled ? HsfService.ReadBeta(installPath).Label : null;
        var block         = MainViewModel.HsfBlock(card);

        string statusText  = !isInstalled ? L("Ready") : betaLabel != null ? L("Beta") : rhiInstalled ? (installedVer ?? L("Installed")) : L("Manual");
        string statusColor = isInstalled ? "#5ECB7D" : "#A0AABB";

        var row = new Grid { ColumnSpacing = 8 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(PanelColW(1, 0, 350, _window.ExtrasContainer.ActualWidth)) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });

        // Col 0 — label
        var label = new TextBlock
        {
            Text = "HSF",
            FontSize = 12,
            Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush),
            VerticalAlignment = VerticalAlignment.Center,
        };
        // URTI (Experimental) doesn't draw while HSF is in the game: say so on the row ("Game:" lines show in Tabs / Spotlight)
        var hsfTip = HsfTooltip;
        if (MainViewModel.HsfIsOpenGl(card))
        {
            if (svc.OpenGlAvailable(card.Is32Bit))
                hsfTip += "\n" + L("API") + ": " + L("OpenGL too (experimental), in windowed or borderless mode.");
            else
                _ = CheckHsfOpenGlAsync(card, svc);
        }
        if (UrtiService.IsInstalledIn(installPath)) hsfTip += "\n" + UrtiHsfClashLine;
        ToolTipService.SetToolTip(label, hsfTip);
        Grid.SetColumn(label, 0);
        row.Children.Add(label);

        // Col 1 — status
        var statusBlock = new TextBlock
        {
            Text = statusText,
            FontSize = 12,
            Foreground = UIFactory.GetBrush(statusColor),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalTextAlignment = Microsoft.UI.Xaml.TextAlignment.Center,
            TextDecorations = isInstalled ? Windows.UI.Text.TextDecorations.Underline : Windows.UI.Text.TextDecorations.None,
        };
        if (isInstalled)
        {
            ToolTipService.SetToolTip(statusBlock, rhiInstalled
                ? L("HSF {0} installed by RHI\nClick to open HSF's GitHub page", installedVer)
                : L("HSF was installed by hand. Reinstall it with RHI to get updates.\nClick to open HSF's GitHub page"));
            statusBlock.PointerPressed += (s, e) => _ = Windows.System.Launcher.LaunchUriAsync(new Uri(HsfService.ReleasesPage));
            AttachLinkCursor(statusBlock);
        }
        Grid.SetColumn(statusBlock, 1);
        row.Children.Add(statusBlock);

        // Col 2 — Info button
        var infoBtn = new Button
        {
            Content = L("Info"),
            FontSize = 11,
            Padding = new Thickness(6, 2, 6, 2),
            Width = 36,
            Height = 32,
            Background = UIFactory.Brush(ResourceKeys.AccentBlueBgBrush),
            Foreground = UIFactory.Brush(ResourceKeys.AccentBlueBrush),
            BorderBrush = UIFactory.Brush(ResourceKeys.AccentBlueBorderBrush),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
        };
        ToolTipService.SetToolTip(infoBtn, L("Open HSF's GitHub page"));
        infoBtn.Click += (s, e) => _ = Windows.System.Launcher.LaunchUriAsync(new Uri(HsfService.ReleasesPage));
        Grid.SetColumn(infoBtn, 2);
        row.Children.Add(infoBtn);

        // Col 3 — Install button
        var installBtn = new Button
        {
            Content = isInstalled ? "↺  " + L("Reinstall") + " HSF" : "⬇  " + L("Install") + " HSF",
            FontSize = 12,
            Height = 32,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            CornerRadius = new CornerRadius(8),
            Background = isInstalled ? UIFactory.GetBrush("#182840") : UIFactory.Brush(ResourceKeys.AccentBlueBgBrush),
            Foreground = isInstalled ? UIFactory.GetBrush("#7AACDD") : UIFactory.Brush(ResourceKeys.AccentBlueBrush),
            BorderBrush = isInstalled ? UIFactory.GetBrush("#2A4468") : UIFactory.Brush(ResourceKeys.AccentBlueBorderBrush),
            BorderThickness = new Thickness(1),
        };
        if (block is { } b)
        {
            installBtn.IsEnabled = false;
            installBtn.Opacity   = 0.35;
            installBtn.Content   = b.Short;
            // Disabled buttons show no tooltip: the label carries the reason too
            ToolTipService.SetToolTip(label, $"{hsfTip}\n\n{b.Long}");
        }
        else
        {
            var versionNote = MainViewModel.HsfReShadeVersionNote(card);
            ToolTipService.SetToolTip(installBtn, (isInstalled
                ? betaLabel != null
                    ? L("Reinstall HSF (newest release) in place of the test build '{0}'. Your HSF settings are kept.", betaLabel)
                    : L("Reinstall HSF (newest release). Your HSF settings are kept.")
                : L("Install HSF: the add-on, its HSF_streamline folder (with HSF's licence files), HSF.ini and HSF.fx, plus iMMERSE LaunchPad for optical flow."))
                + (versionNote != null ? "\n\n" + versionNote : ""));
            if (ExtraBlocker(card, ExtraKind.Hsf) is { } hsfBlocker)
                ApplyExtraBlock(installBtn, label, ExtraKind.Hsf, hsfBlocker);
        }

        installBtn.Click += async (s, e) =>
        {
            try
            {
                if (string.IsNullOrEmpty(installPath)) return;
                if (!await ShowHsfNoticeAsync(card, installBtn.XamlRoot)) return;

                installBtn.IsEnabled = false;
                installBtn.Content   = L("Installing...");
                var error = await InstallHsfCoreAsync(card);
                if (error == null)
                {
                    if (HsfService.IsMonitorOutdated(installPath) && HsfService.IsMonitorOpen(installPath))
                        await ShowHsfErrorAsync(L("HSF is installed, but HSF Monitor is open, so its window stays on the old version for now. Close it and RHI updates it at its next check."),
                            installBtn.XamlRoot, L("Close HSF Monitor"));
                    RequestExtrasRebuild(card);
                    RequestExperimentalRebuild(card); // URTI's HSF warning
                    return;
                }
                installBtn.Content   = L("Install failed");
                installBtn.IsEnabled = true;
                statusBlock.Text = L("Failed");
                statusBlock.Foreground = UIFactory.Brush(ResourceKeys.AccentRedBrush);
                ToolTipService.SetToolTip(statusBlock, error);
                await ShowHsfErrorAsync(error, installBtn.XamlRoot);
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[BuildHsfRow] Install failed — {ex.Message}");
                installBtn.Content   = L("Install failed");
                installBtn.IsEnabled = true;
            }
        };
        Grid.SetColumn(installBtn, 3);
        row.Children.Add(installBtn);

        // Col 4 — Cog button
        var cogBtn = CogDialog.MakeCogButton(L("HSF settings"));
        cogBtn.Click += async (s, e) =>
        {
            try { await ShowHsfSettingsAsync(card, isInstalled, rhiInstalled, svc); }
            catch (Exception ex) { CrashReporter.Log($"[BuildHsfRow] Settings dialog failed — {ex.Message}"); }
        };
        Grid.SetColumn(cogBtn, 4);
        row.Children.Add(cogBtn);

        // Col 5 — Remove button
        var removeBtn = new Button
        {
            Width = 36, Height = 32, Padding = new Thickness(0),
            Background = UIFactory.Brush(ResourceKeys.AccentRedBgBrush),
            Foreground = UIFactory.Brush(ResourceKeys.AccentRedBrush),
            BorderBrush = UIFactory.Brush(ResourceKeys.AccentPurpleBorderBrush),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Content = new TextBlock { Text = "✕", FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, Foreground = UIFactory.Brush(ResourceKeys.AccentRedBrush) },
            Opacity = isInstalled ? 1.0 : 0,
            IsHitTestVisible = isInstalled,
        };
        ToolTipService.SetToolTip(removeBtn, L("Remove HSF from this game (add-on, HSF.ini, HSF_streamline and HSF.fx)"));
        removeBtn.Click += async (s, e) =>
        {
            try
            {
                removeBtn.IsEnabled = false;
                if (await UninstallHsfCoreAsync(card) is { } error)
                {
                    await ShowHsfErrorAsync(error, removeBtn.XamlRoot, L("HSF wasn't removed"));
                    removeBtn.IsEnabled = true;
                }
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[BuildHsfRow] Remove failed — {ex.Message}");
                removeBtn.IsEnabled = true;
            }
        };
        Grid.SetColumn(removeBtn, 5);
        row.Children.Add(removeBtn);

        body.Children.Add(row);
    }

    /// <summary>An OpenGL game is shown and RHI knows of no HSF release for it: look for one, and redraw the row if it's out.</summary>
    private async Task CheckHsfOpenGlAsync(GameCardViewModel card, HsfService svc)
    {
        try
        {
            if (!await svc.CheckForOpenGlAsync(card.Is32Bit)) return;
            _window.DispatcherQueue?.TryEnqueue(() =>
            {
                if (ReferenceEquals(_window.ViewModel.SelectedGame, card)) RequestExtrasRebuild(card);
            });
        }
        catch (Exception ex) { CrashReporter.Log($"[DetailPanelBuilder.CheckHsfOpenGl] {ex.Message}"); }
    }

    /// <summary>
    /// The HSF install itself, after the notice (shared with Tune presets). Reinstall keeps the game's LaunchPad
    /// choice; a new install starts with it on. Returns null on success, else HSF's error.
    /// </summary>
    private Task<string?> InstallHsfCoreAsync(GameCardViewModel card)
    {
        var installPath = card.InstallPath ?? "";
        bool launchpad = !HsfService.IsRhiInstalled(installPath) || HsfService.ReadMarker(installPath).LaunchpadOn;
        return _window.ViewModel.InstallHsfAsync(card, launchpad);
    }

    /// <summary>The HSF remove button's work (shared with Tune presets). Returns an error (nothing removed), or null.</summary>
    private async Task<string?> UninstallHsfCoreAsync(GameCardViewModel card)
    {
        if (await _window.ViewModel.UninstallHsfAsync(card) is { } error) return error;
        RequestExtrasRebuild(card);
        RequestExperimentalRebuild(card); // URTI's HSF warning
        return null;
    }

    /// <summary>
    /// Shown before an install: anti-cheat, the game's own / OptiScaler frame generation, and how to open
    /// HSF's menu. "Don't show this again" hides it, except when OptiScaler is installed in the game.
    /// Returns true to continue.
    /// </summary>
    private async Task<bool> ShowHsfNoticeAsync(GameCardViewModel card, XamlRoot? xamlRoot)
    {
        xamlRoot ??= _window.Content.XamlRoot;
        bool osInstalled = card.IsOsInstalled;
        bool urtiInstalled = UrtiService.IsInstalledIn(card.InstallPath ?? "");
        if (xamlRoot == null || (_window.ViewModel.Settings.HsfNoticeDismissed && !osInstalled && !urtiInstalled)) return true;

        var content = new StackPanel { Spacing = 8 };
        void Para(string text) => content.Children.Add(new TextBlock
        {
            Text = text,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 13,
            LineHeight = 20,
            Foreground = UIFactory.Brush(ResourceKeys.TextPrimaryBrush),
        });
        Para(L("Never use HSF in a game with online anti-cheat: it can get your account banned."));
        Para(L("If the game has its own DLSS Frame Generation, turn it on and the game's FPS limit off — HSF still sets the multiplier. HSF's menu is a tab in ReShade's overlay (Home key): set the multiplier there and turn FRAME GEN on."));
        if (osInstalled)
            Para(L("OptiScaler is installed in this game. HSF and OptiScaler's frame generation can clash: use only one of them, and if the game crashes, remove OptiScaler and try HSF alone."));
        if (urtiInstalled)
            Para(UrtiHsfClashText);
        var dontShow = new CheckBox { Content = L("Don't show this again"), FontSize = 12, Margin = new Thickness(0, 4, 0, 0) };
        if (!osInstalled && !urtiInstalled) content.Children.Add(dontShow);

        var dialog = new ContentDialog
        {
            Title = L("Before installing HSF"),
            Content = content,
            PrimaryButtonText = L("Install"),
            CloseButtonText = L("Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = xamlRoot,
            RequestedTheme = ElementTheme.Dark,
        };
        var result = await DialogService.ShowSafeAsync(dialog);
        if (dontShow.IsChecked == true)
        {
            _window.ViewModel.Settings.HsfNoticeDismissed = true;
            _window.ViewModel.SaveSettingsPublic();
        }
        return result == ContentDialogResult.Primary;
    }

    private static async Task ShowHsfErrorAsync(string error, XamlRoot? xamlRoot, string? title = null)
    {
        if (xamlRoot == null) return;
        title ??= L("HSF wasn't installed");
        await DialogService.ShowSafeAsync(new ContentDialog
        {
            Title = title,
            Content = new TextBlock { Text = error, TextWrapping = TextWrapping.Wrap, FontSize = 13 },
            CloseButtonText = L("OK"),
            XamlRoot = xamlRoot,
            RequestedTheme = ElementTheme.Dark,
        });
    }

    /// <summary>
    /// The ⚙'s Keys section: this game's HSF hotkeys, written straight to its HSF.ini (HSF picks them up while the game
    /// runs). ↺ puts back the key from Settings › Components › HSF, or HSF's default when none is set there.
    /// </summary>
    private void AddHsfKeybindRows(CogDialog cog, string installPath, HsfService svc)
    {
        cog.AddSection(L("Keys"));
        cog.AddIntro(L("HSF's keys in this game. Click a box and press a key; Backspace sets None. They're also in the KEYBINDS section "
            + "of HSF's menu. Frame gen and overlay keys need an HSF version with KEYBINDS in its menu (newer than 0.9.8.6)."));
        var boxes = new Dictionary<string, Grid>();
        // A key another HSF key had is set to None in HSF.ini: show that in its box too
        void RefreshOthers(string changed)
        {
            foreach (var other in HsfService.Keybinds)
                if (other.IniKey != changed && boxes.TryGetValue(other.IniKey, out var g) && g.Children.OfType<TextBox>().FirstOrDefault() is { } box)
                    box.Text = SingleKeyBox.Text(HsfService.ReadKeybind(installPath, other));
        }
        int Write(HsfService.Keybind bind, int vk)
        {
            if (svc.WriteKeybind(installPath, bind, vk))
            {
                RefreshOthers(bind.IniKey);
                cog.SetSuccess(L("{0} set to {1}.", L(bind.Label), SingleKeyBox.Text(vk)));
                return vk;
            }
            cog.SetError(L("Couldn't change HSF.ini. Close the game and try again."));
            return HsfService.ReadKeybind(installPath, bind);
        }
        var globals = _window.ViewModel.GlobalHsfKeybinds();
        foreach (var bind in HsfService.Keybinds)
        {
            var b = bind;
            var keyBox = SingleKeyBox.Create(HsfService.ReadKeybind(installPath, b),
                vk => Write(b, vk),
                () => Write(b, globals.TryGetValue(b.IniKey, out var g) && g > 0 ? g : b.Default),
                L(b.Help), L("Back to the key from Settings › Components › HSF, or HSF's default"));
            keyBox.MaxWidth = 260;
            keyBox.HorizontalAlignment = HorizontalAlignment.Left;
            boxes[b.IniKey] = keyBox;
            cog.AddRow(L(b.Label), keyBox, L(b.Help));
        }
    }

    private async Task ShowHsfSettingsAsync(GameCardViewModel card, bool isInstalled, bool rhiInstalled, HsfService svc)
    {
        var installPath = card.InstallPath ?? "";
        var cog = new CogDialog("HSF", _window.Content.XamlRoot);
        cog.AddIntro(L("HSF adds DLSS Frame Generation to the game. Open ReShade's overlay (Home key) and go to the HSF tab: "
            + "turn FRAME GEN on and pick the multiplier. Set an FPS cap there for smoother frames. The in-game keys are under Keys below."));

        cog.AddSection(L("This game"));
        if (UrtiService.IsInstalledIn(installPath)) cog.AddWarning(UrtiHsfClashText);
        if (!isInstalled)
            cog.AddNote(L("HSF isn't installed in this game."));
        else
        {
            var beta = rhiInstalled ? HsfService.ReadBeta(installPath).Label : null;
            cog.AddNote(beta != null
                ? L("Installed: HSF test build '{0}' (dropped on RHI). RHI keeps it until the next HSF release, then updates the game to that. Reinstall HSF in the Extras section to go back to the release now.", beta)
                : rhiInstalled
                    ? L("Installed: HSF {0}. RHI updates it when a new release comes out.", HsfService.ReadMarker(installPath).Version ?? L("(unknown version)"))
                    : L("Installed by hand. Reinstall it with RHI to get updates."));
            if (!MainViewModel.HsfIsOpenGl(card)) cog.AddNote(L("DirectX 12 route: {0}.", HsfService.RouteText(installPath)));
        }

        if (isInstalled) AddHsfFgEngineSection(cog, card, svc, isInstalled, rhiInstalled);

        // D3D12 route: HSF can only start it before the game makes its device, so on its own it asks for a restart
        // after the first DirectX 12 run. Setting it here (RHI does it by itself for DirectX 12 games) avoids that.
        if (isInstalled && !card.Is32Bit && !MainViewModel.HsfIsVulkan(card) && !MainViewModel.HsfIsOpenGl(card))
        {
            cog.AddSection(L("DirectX 12"));
            cog.AddIntro(L("In DirectX 12 games HSF's frame generation has to start before the game does. HSF sets it up on the first "
                + "DirectX 12 run and then asks for a restart. RHI sets it up at install for games it knows run DirectX 12 "
                + "(it follows the Rendering API override), so the first launch already generates. Set it here if this game runs "
                + "DirectX 12 and RHI didn't. HSF takes it back by itself after a DirectX 11 run."));
            bool routeOn = HsfService.IsRouteSet(installPath);
            cog.AddCombo(L("Ready before launch"),
                L("On: frame generation starts in DirectX 12 with no restart. HSF decides: HSF sets it up on the first DirectX 12 run and asks for one restart."),
                new[] { L("On"), L("HSF decides") }, routeOn ? 0 : 1,
                i =>
                {
                    bool on = i == 0;
                    _ = Task.Run(async () =>
                    {
                        bool ok = await _window.ViewModel.SetHsfRouteAsync(card, on);
                        _window.DispatcherQueue.TryEnqueue(() =>
                        {
                            if (ok) cog.SetSuccess(on ? L("DirectX 12 route set: the next DirectX 12 launch generates without a restart.")
                                                      : L("DirectX 12 route cleared: HSF sets it up itself."));
                            else cog.SetError(on ? L("Couldn't set the route (HSF has no DirectX 12 route for Streamline 1.x games). Check the log.")
                                                 : L("Couldn't change HSF.ini. Close the game and try again."));
                        });
                    });
                });
        }
        // Reflex 2 (HSF 0.13, BETA): NVIDIA's Latewarp, which HSF doesn't ship; RHI places it (MainViewModel.HsfLatewarp.cs)
        if (isInstalled && !card.Is32Bit && !MainViewModel.HsfIsVulkan(card) && !MainViewModel.HsfIsOpenGl(card))
        {
            var latewarpFolder = await Task.Run(() => _window.ViewModel.HsfLatewarpFolder(card));
            bool hasLatewarp = latewarpFolder != null && await Task.Run(() => HsfService.HasLatewarp(latewarpFolder));
            cog.AddSection("Reflex 2");
            cog.AddIntro(L("HSF's Reflex 2 (NVIDIA Frame Warp, beta) turns each picture, generated ones too, to your newest mouse or controller "
                + "input right before it's shown. DirectX 12 games with DLSS only. It's off by default: turn on REFLEX 2 BETA in HSF's menu."));
            cog.AddNote(latewarpFolder == null
                ? L("Reflex 2 needs a DirectX 12 game with DLSS and an RTX card, so RHI didn't add NVIDIA's Latewarp file here.")
                : hasLatewarp
                    ? L("NVIDIA's Latewarp file is in place: {0}", latewarpFolder)
                    : L("NVIDIA's Latewarp file isn't in place yet. RHI adds it at the next update check, or reinstall HSF to add it now."));
            if (card.IsUlInstalled && IsReLimiterOlderThan(card.UlInstalledVersion, new Version(4, 1, 17)))
                cog.AddWarning(L("Reflex 2 with ReLimiter needs ReLimiter 4.1.17 or newer — older versions can cause very low FPS. Update ReLimiter if you turn REFLEX 2 on."));
        }
        if (isInstalled) AddHsfKeybindRows(cog, installPath, svc);
        if (MainViewModel.HsfReShadeVersionNote(card) is { } rsNote) cog.AddWarning(rsNote);
        if (MainViewModel.HsfBlockReason(card) is { } reason) cog.AddWarning(reason);

        cog.AddSection(L("Motion"));
        cog.AddIntro(L("DirectX 12 games that run DLSS give HSF their own motion data. Every other game (DirectX 9, 11 and Vulkan) needs optical flow "
            + "from a ReShade effect: RHI installs iMMERSE LaunchPad with HSF. LumeniteFX Kernel also works (with its include folder); "
            + "pick it in HSF's FLOW FROM row if it's in your shaders."));
        if (rhiInstalled)
        {
            bool lpOn = HsfService.ReadMarker(installPath).LaunchpadOn;
            cog.AddCombo("iMMERSE LaunchPad",
                L("Off only if this game always gives HSF its own DLSS data, or you use LumeniteFX instead. Without a flow source, DirectX 9, 11 and Vulkan games say \"no motion vectors\"."),
                new[] { L("On"), L("Off") }, lpOn ? 0 : 1,
                i =>
                {
                    bool on = i == 0;
                    cog.SetStatus(on ? L("Adding LaunchPad...") : L("Removing LaunchPad..."));
                    _ = Task.Run(async () =>
                    {
                        bool ok = await _window.ViewModel.SetHsfLaunchpadAsync(card, on);
                        _window.DispatcherQueue.TryEnqueue(() =>
                        {
                            if (ok) cog.SetSuccess(on ? L("LaunchPad is in the game's shaders.") : L("LaunchPad removed from the game's shaders."));
                            else cog.SetError(L("Couldn't change LaunchPad. Check the log."));
                        });
                    });
                });
        }

        cog.AddSection(L("Good to know"));
        var gpu = GpuInfoService.Primary(await GpuInfoService.GetNvidiaGpusAsync());
        cog.AddNote(gpu == null
            ? L("Graphics card: no NVIDIA card found. HSF needs an NVIDIA RTX card.")
            : gpu.Family switch
            {
                GpuFamily.Rtx50 or GpuFamily.Newer => L("Graphics card: {0}. It does up to 6x by itself.", gpu.Name),
                GpuFamily.Rtx20 or GpuFamily.Rtx30 or GpuFamily.Rtx40 =>
                    L("Graphics card: {0}. HSF unlocks up to 6x on it by itself (experimental); no other mod is needed.", gpu.Name),
                _ => L("Graphics card: {0}. It isn't an RTX card, so it can't run DLSS frame generation.", gpu.Name),
            });
        if (MainViewModel.HsfIsOpenGl(card))
            cog.AddNote(L("OpenGL (experimental): play in windowed or borderless mode; HSF shows the generated frames in a window of its own over the game. It can't read DLSS data here, so keep iMMERSE LaunchPad on."));
        else
            cog.AddNote(L("DirectX 9, 11 and Vulkan games: play in windowed or borderless mode; HSF shows the generated frames in a window of its own over the game."));
        if (MainViewModel.HsfIsVulkan(card))
            cog.AddNote(L("Vulkan: HSF runs through ReShade's Vulkan layer. A DirectX copy of ReShade (dxgi.dll) in the game's folder keeps it out."));
        cog.AddNote(L("If the game has its own DLSS Frame Generation, turn it on and the game's FPS limit off (HSF still sets the multiplier). Don't use HSF together with OptiScaler's frame generation."));
        cog.AddWarning(L("Never use HSF in a game with online anti-cheat."));

        var addonDir = HsfService.AddonDir(installPath);
        cog.AddButtons(
            cog.MakeButton(L("Open GitHub page"), CogButtonKind.Secondary,
                async () => { await Windows.System.Launcher.LaunchUriAsync(new Uri(HsfService.ReleasesPage)); }),
            cog.MakeOpenFileButton(L("Open HSF.ini"), isInstalled ? Path.Combine(addonDir, HsfService.IniName) : null),
            cog.MakeOpenFileButton(L("Open helper log"), isInstalled ? Path.Combine(addonDir, HsfService.StreamlineFolder, "hsf_dlssg.log") : null));
        AddHideExtraSection(cog, ExtraIds.Hsf);
        await cog.ShowAsync();
    }

    private static bool IsReLimiterOlderThan(string? versionText, Version minVersion)
    {
        if (string.IsNullOrEmpty(versionText)) return true;
        var clean = new string(versionText.TrimStart('v', 'V').TakeWhile(c => char.IsDigit(c) || c == '.').ToArray());
        return !Version.TryParse(clean, out var v) || v < minVersion;
    }
}
