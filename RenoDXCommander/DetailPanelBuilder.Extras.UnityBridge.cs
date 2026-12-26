// DetailPanelBuilder.Extras.UnityBridge.cs — Extras row and ⚙ for Unity Upscaler Bridge (cdozdil/UnityUpscalerBridge): an
// OptiScaler plugin that gives Unity games without DLSS / FSR / XeSS an upscaler to use. Unity games only, under
// OptiScaler's row. Files and updates: UnityBridgeService.

using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

public partial class DetailPanelBuilder
{
    internal static bool IsUnityGame(GameCardViewModel card) =>
        card.EngineHint?.Contains("Unity", StringComparison.OrdinalIgnoreCase) == true
        || (!string.IsNullOrEmpty(card.InstallPath) && File.Exists(Path.Combine(card.InstallPath, "UnityPlayer.dll")));

    /// <summary>Why the bridge can't be installed in this game (the row is greyed with it), or null when it can.</summary>
    internal static string? UnityBridgeBlocked(GameCardViewModel card)
    {
        var installPath = card.InstallPath ?? "";
        if (string.IsNullOrEmpty(installPath)) return L("This game has no install folder.");
        if (XboxPaths.IsWindowsApps(installPath)) return L("Not available for Game Pass / Microsoft Store (WindowsApps) folders.");
        if (!IsUnityGame(card)) return L("Unity Upscaler Bridge is for Unity games only.");
        if (card.Is32Bit) return L("Unity Upscaler Bridge works in 64-bit games only.");
        // Tune looks for OptiScaler's name in this one: a preset that installs OptiScaler first can still use the bridge
        if (!card.IsOsInstalled) return L("Install an OptiScaler Nightly build first: Unity Upscaler Bridge is a plugin for OptiScaler 0.10 / Nightly.");
        if (!Directory.Exists(Path.Combine(installPath, "OptiScaler")))
            return L("Unity Upscaler Bridge requires an OptiScaler Nightly build — it doesn't work with OptiScaler 0.9 Stable. Switch OptiScaler's channel to Nightly in its ⚙.");
        return null;
    }

    private static string UnityBridgeGameRunningText => L("Close the game first: its files are in use.");

    private void BuildUnityBridgeRow(GameCardViewModel card, StackPanel body)
    {
        var installPath  = card.InstallPath ?? "";
        var svc          = App.Services.GetRequiredService<UnityBridgeService>();
        bool isInstalled = IsUnityBridgeInstalledCached(card);
        string? blocked  = isInstalled ? null : UnityBridgeBlocked(card);
        bool canInstall  = blocked == null;
        var version      = isInstalled ? UnityBridgeService.InstalledVersion(installPath) : svc.StagedVersion;

        var row = new Grid { ColumnSpacing = 8 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(PanelColW(1, 0, 350, _window.ExtrasContainer.ActualWidth)) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });

        var label = new TextBlock
        {
            Text = "Unity Bridge",
            FontSize = 12,
            Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush),
            VerticalAlignment = VerticalAlignment.Center,
        };
        // "Game: " / "API: " prefixes are read back by DetailLayoutHost.RequirementLines (English or L("Game") + ": ")
        var tip = L("Unity Upscaler Bridge by cdozdil: lets Unity games that only have TAA, or no TAA at all, use DLSS, FSR or XeSS through OptiScaler. "
            + "Many games get better anti-aliasing at native resolution (DLAA) rather than more FPS.") + "\n"
            + L("Game") + ": " + L("Unity 2019 or newer, 64-bit, with an OptiScaler Nightly build installed. Click Info for the list of tested games.") + "\n"
            + L("API") + ": " + L("DirectX 11, DirectX 12 and Vulkan.");
        ToolTipService.SetToolTip(label, tip);
        Grid.SetColumn(label, 0);
        row.Children.Add(label);

        var statusBlock = new TextBlock
        {
            Text = version != null ? "v" + version : isInstalled ? L("Installed") : L("Ready"),
            FontSize = 12,
            Foreground = UIFactory.GetBrush(isInstalled ? "#5ECB7D" : "#A0AABB"),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalTextAlignment = TextAlignment.Center,
            TextDecorations = Windows.UI.Text.TextDecorations.Underline,
        };
        ToolTipService.SetToolTip(statusBlock, L("Click to open the Unity Upscaler Bridge GitHub page"));
        statusBlock.PointerPressed += (_, _) => _ = Windows.System.Launcher.LaunchUriAsync(new Uri(UnityBridgeService.RepoUrl));
        AttachLinkCursor(statusBlock);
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
        ToolTipService.SetToolTip(infoBtn, L("Open the list of tested games"));
        infoBtn.Click += (_, _) => _ = Windows.System.Launcher.LaunchUriAsync(new Uri(UnityBridgeService.CompatUrl));
        Grid.SetColumn(infoBtn, 2);
        row.Children.Add(infoBtn);

        var installBtn = new Button
        {
            Content = !canInstall ? "⚠  " + L("Not available here")
                    : isInstalled ? "↺  " + L("Reinstall") + " Unity Bridge"
                    : "⬇  " + L("Install") + " Unity Bridge",
            FontSize = 12, Height = 32, HorizontalAlignment = HorizontalAlignment.Stretch, CornerRadius = new CornerRadius(8),
            Background  = isInstalled ? UIFactory.GetBrush("#182840") : UIFactory.Brush(ResourceKeys.AccentBlueBgBrush),
            Foreground  = isInstalled ? UIFactory.GetBrush("#7AACDD") : UIFactory.Brush(ResourceKeys.AccentBlueBrush),
            BorderBrush = isInstalled ? UIFactory.GetBrush("#2A4468") : UIFactory.Brush(ResourceKeys.AccentBlueBorderBrush),
            BorderThickness = new Thickness(1),
            IsEnabled = canInstall,
            Opacity = canInstall ? 1.0 : 0.35,
        };
        if (isInstalled && canInstall)
        {
            var capturedGen = _extrasRebuildGen;
            var capturedCard = card;
            var capturedPath = installPath;
            _ = Task.Run(() =>
            {
                bool hasUpdate = svc.NeedsUpdate(capturedPath);
                if (!hasUpdate) return;
                _window.DispatcherQueue?.TryEnqueue(() =>
                {
                    if (capturedGen != _extrasRebuildGen || !ReferenceEquals(_window.ViewModel.SelectedGame, capturedCard))
                        return;
                    statusBlock.Text = L("Update available");
                    statusBlock.Foreground = UIFactory.GetBrush("#E8B84A");
                    installBtn.Content = "⬇  " + L("Update") + " Unity Bridge";
                });
            });
        }
        if (blocked != null)
        {
            ToolTipService.SetToolTip(installBtn, blocked);
            // Disabled buttons show no tooltip: put the reason on the label too
            ToolTipService.SetToolTip(label, $"{tip}\n\n{blocked}");
        }
        else
            ToolTipService.SetToolTip(installBtn, L("Install Unity Upscaler Bridge in this game's OptiScaler plugins folder"));

        installBtn.Click += (_, _) => UIFactory.Safe(async () =>
        {
            var xamlRoot = installBtn.XamlRoot ?? _window.Content.XamlRoot;
            var error = await InstallUnityBridgeCoreAsync(card, installBtn, xamlRoot);
            if (error == null) return;
            RequestExtrasRebuild(card);
            if (error == TuneCancelled) return;
            await DialogService.ShowSafeAsync(new ContentDialog
            {
                Title = L("Unity Upscaler Bridge wasn't installed"),
                Content = new TextBlock { Text = error, TextWrapping = TextWrapping.Wrap },
                CloseButtonText = L("OK"),
                XamlRoot = xamlRoot,
                RequestedTheme = ElementTheme.Dark,
            });
        });
        Grid.SetColumn(installBtn, 3);
        row.Children.Add(installBtn);

        var cogBtn = CogDialog.MakeCogButton(L("Unity Upscaler Bridge settings"));
        cogBtn.Click += (_, _) => UIFactory.Safe(() => ShowUnityBridgeSettingsAsync(card));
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
            Opacity = isInstalled ? 1.0 : 0,
            IsHitTestVisible = isInstalled,
        };
        ToolTipService.SetToolTip(removeBtn, L("Remove Unity Upscaler Bridge and its settings from this game"));
        removeBtn.Click += (_, _) => UIFactory.Safe(async () =>
        {
            if (UninstallUnityBridgeCore(card) is not { } error) return;
            await DialogService.ShowSafeAsync(new ContentDialog
            {
                Title = L("Unity Upscaler Bridge wasn't removed"),
                Content = new TextBlock { Text = error, TextWrapping = TextWrapping.Wrap },
                CloseButtonText = L("OK"),
                XamlRoot = removeBtn.XamlRoot ?? _window.Content.XamlRoot,
                RequestedTheme = ElementTheme.Dark,
            });
        });
        Grid.SetColumn(removeBtn, 5);
        row.Children.Add(removeBtn);

        body.Children.Add(row);
    }

    /// <summary>The remove button's work (shared with Tune presets). Returns null, or why it wasn't removed.</summary>
    private string? UninstallUnityBridgeCore(GameCardViewModel card)
    {
        if (card.IsRunning) return UnityBridgeGameRunningText;
        if (string.IsNullOrEmpty(card.InstallPath) || !UnityBridgeService.Uninstall(card.InstallPath))
            return L("Unity Upscaler Bridge couldn't be removed. Close the game and try again.");
        RequestExtrasRebuild(card);
        return null;
    }

    /// <summary>
    /// Downloads (when needed) and installs the bridge, shared by the row and Tune presets. <paramref name="installBtn"/>
    /// shows the progress. Returns null, "Cancelled" or an error message.
    /// </summary>
    private async Task<string?> InstallUnityBridgeCoreAsync(GameCardViewModel card, Button? installBtn, XamlRoot? xamlRoot)
    {
        var installPath = card.InstallPath ?? "";
        if (string.IsNullOrEmpty(installPath)) return L("This game has no install folder.");
        bool installed = UnityBridgeService.IsInstalledIn(installPath);
        if (!installed && UnityBridgeBlocked(card) is { } blocked) return blocked;
        if (card.IsRunning) return UnityBridgeGameRunningText;
        if (!installed && !await ConfirmAntiCheatAsync(card, UnityBridgeService.DisplayName, AntiCheatNoticeKey.UnityBridge, xamlRoot))
            return TuneCancelled;

        if (installBtn != null)
        {
            installBtn.IsEnabled = false;
            installBtn.Content = L("Downloading...");
        }
        var svc = App.Services.GetRequiredService<UnityBridgeService>();
        var error = await Task.Run(async () =>
        {
            await svc.CheckForUpdateAsync().ConfigureAwait(false);
            if (!await svc.EnsureStagingAsync().ConfigureAwait(false))
                return L("Unity Upscaler Bridge couldn't be downloaded. Check your connection and try again.");
            return svc.Install(installPath) ? null
                : L("Couldn't copy the plugin into OptiScaler's plugins folder. Close the game and check the folder isn't read-only.");
        });
        if (error == null) RequestExtrasRebuild(card);
        return error;
    }

    // ── ⚙ ────────────────────────────────────────────────────────────────────

    internal async Task ShowUnityBridgeSettingsAsync(GameCardViewModel card)
    {
        var installPath = card.InstallPath ?? "";
        bool installed  = UnityBridgeService.IsInstalledIn(installPath);
        var iniPath     = installed ? UnityBridgeService.IniPathOf(installPath) : null;

        var cog = new CogDialog(UnityBridgeService.DisplayName, _window.Content.XamlRoot);
        cog.AddIntro(L("Hands the game's TAA to OptiScaler, so you can pick DLSS, FSR or XeSS in OptiScaler's menu. In the game's graphics settings choose TAA, or DLSS / FSR if it offers them. Auto uses what the plugin's author set up for the game."));
        if (!installed)
            cog.AddNote(L("Install Unity Upscaler Bridge to change these settings."));
        if (card.IsRunning)
            cog.AddWarning(L("The game is running: restart it for changes made here to apply, or use the Unity Bridge tab in OptiScaler's menu."));

        void Setting(string label, string help, string key, IReadOnlyList<(string Value, string Label)> known)
        {
            var values = known.ToList();
            var current = (iniPath != null ? Dlssg20_30Service.ReadIniValue(iniPath, UnityBridgeService.IniSection, key) : null) is { Length: > 0 } v ? v : "auto";
            int index = values.FindIndex(c => c.Value.Equals(current, StringComparison.OrdinalIgnoreCase));
            if (index < 0) { values.Add((current, current)); index = values.Count - 1; } // set by hand: show it as it is
            cog.AddCombo(label, help, values.Select(c => c.Label).ToList(), index, i =>
            {
                if (iniPath == null) return false;
                try { Dlssg20_30Service.WriteIniValue(iniPath, UnityBridgeService.IniSection, key, values[i].Value); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    CrashReporter.Log($"[UnityBridgeCog] '{card.GameName}': {key} — {ex.Message}");
                    cog.SetError(L("Couldn't save the setting: {0}", ex.Message));
                    return false;
                }
                CrashReporter.Log($"[UnityBridgeCog] '{card.GameName}': {key} = {values[i].Value}");
                cog.SetSuccess(L("Saved."));
                return true;
            }, isEnabled: installed);
        }
        var onOff = new[] { ("auto", L("Auto")), ("true", L("On")), ("false", L("Off")) };

        cog.AddSection(L("Anti-aliasing and upscaling"));
        Setting(L("Force TAA"), L("For games without a TAA option: turns TAA on so the upscaler has something to replace. It changes how the game looks."), "ForceTaa", onOff);
        Setting(L("Render scale"), L("Renders at a lower resolution and lets the upscaler bring it back up, for more FPS. Only some Unity games (URP) support it. Auto keeps the native resolution."), "UrpRenderScale", new[]
        {
            ("auto", L("Auto")), ("0.67", L("Quality") + " (67%)"), ("0.58", L("Balanced") + " (58%)"),
            ("0.5", L("Performance") + " (50%)"), ("0.33", L("Ultra Performance") + " (33%)"),
        });
        Setting(L("Object motion"), L("Experimental: works out how moving characters and objects move. Try it if they smear or leave trails."), "ObjectMotion", onOff);
        Setting(L("Smooth transparents"), L("Includes particles, water and glass in the anti-aliasing. Turn it off if they shimmer."), "JitterTransparents", onOff);

        cog.AddSection(L("Latency and frame generation"));
        Setting("Reflex", L("Experimental: adds NVIDIA Reflex (or OptiScaler's low latency options) to the game. DirectX 11 and 12."), "Reflex", onOff);
        Setting("Hudless", L("Experimental: gives OptiScaler's frame generation a picture without the HUD, so the HUD doesn't smear. DirectX 11 and 12, not with HDR."), "Hudless", onOff);

        cog.AddSection(L("Files"));
        cog.AddButtons(
            cog.MakeOpenFileButton(L("Open {0}", UnityBridgeService.IniName), iniPath),
            cog.MakeOpenFileButton(L("Open {0}", UnityBridgeService.LogName), installed ? UnityBridgeService.LogPathOf(installPath) : null),
            cog.MakeButton(L("Tested games"), CogButtonKind.Secondary, async () => { await Windows.System.Launcher.LaunchUriAsync(new Uri(UnityBridgeService.CompatUrl)); }),
            cog.MakeButton(L("Open GitHub page"), CogButtonKind.Secondary, async () => { await Windows.System.Launcher.LaunchUriAsync(new Uri(UnityBridgeService.RepoUrl)); }));

        AddHideExtraSection(cog, ExtraIds.UnityBridge);
        await cog.ShowAsync();
    }
}
