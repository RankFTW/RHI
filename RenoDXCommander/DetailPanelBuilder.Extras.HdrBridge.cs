// DetailPanelBuilder.Extras.HdrBridge.cs — Extras row for HDR Bridge (danyalziakhan/hdrbridge): a ReShade add-on for SDR
// monitors. It tells the game an HDR10 display is connected so the game turns its HDR output on, then tone maps the frame
// back to SDR before ReShade's effects run. Per game, DirectX 11 and 12, 64-bit. The add-on goes next to ReShade and is
// listed in reshade.ini [ADDON] LoadFromDllMain (HdrBridgeService). The ⚙ is in DetailPanelBuilder.Extras.HdrBridgeSettings.cs.

using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

public partial class DetailPanelBuilder
{
    /// <summary>Why HDR Bridge can't be installed in this game (the row is greyed with it), or null when it can.</summary>
    internal string? HdrBridgeBlocked(GameCardViewModel card)
    {
        var installPath = card.InstallPath ?? "";
        if (string.IsNullOrEmpty(installPath)) return L("This game has no install folder.");
        if (XboxPaths.IsWindowsApps(installPath)) return L("Not available for Game Pass / Microsoft Store (WindowsApps) folders.");
        if (card.Is32Bit) return L("HDR Bridge works in 64-bit games only.");

        var apis = new HashSet<GraphicsApiType>(card.DetectedApis ?? new HashSet<GraphicsApiType>()) { card.GraphicsApi };
        apis.Remove(GraphicsApiType.Unknown);
        bool dx = apis.Contains(GraphicsApiType.DirectX11) || apis.Contains(GraphicsApiType.DirectX12);
        if (card.IsDxvkInstalled)
            return L("This game runs through DXVK (Vulkan). HDR Bridge covers DirectX 11 and 12 only.");
        if (!dx && apis.Count > 0)
            return apis.Contains(GraphicsApiType.Vulkan)
                ? L("This is a Vulkan game. HDR Bridge covers DirectX 11 and 12 only.")
                : L("HDR Bridge covers DirectX 11 and 12 only, and this game uses {0}.", ApiDisplayName(card.GraphicsApi, apis));
        if (!dx && card.RequiresVulkanInstall)
            return L("This is a Vulkan game. HDR Bridge covers DirectX 11 and 12 only.");
        if (!card.IsRsInstalled)
            return L("Install ReShade first: HDR Bridge runs inside ReShade (the build with add-on support).");
        if (card.UseNormalReShade)
            return L("This game uses the \"No Addons\" ReShade. HDR Bridge needs ReShade with add-on support.");
        return null;
    }

    private static string HdrBridgeGameRunningText => L("Close the game first: its files are in use.");

    private void BuildHdrBridgeRow(GameCardViewModel card, StackPanel body)
    {
        var vm          = _window.ViewModel;
        var gameName    = card.GameName;
        var store       = card.Source ?? "";
        var installPath = card.InstallPath ?? "";
        var svc         = App.Services.GetRequiredService<HdrBridgeService>();

        var installedAs = vm.GetHdrBridgeInstalledAs(gameName, store);
        bool isInstalled = HdrBridgeService.IsInstalledIn(installPath, installedAs);
        bool hasUpdate   = isInstalled && svc.NeedsUpdate(installPath, installedAs!);
        string? blocked  = isInstalled ? null : HdrBridgeBlocked(card);
        bool canInstall  = isInstalled || blocked == null;

        string statusText  = hasUpdate ? L("Update available")
                           : isInstalled ? (svc.StagedVersion is { } v ? "v" + v : L("Installed"))
                           : (svc.StagedVersion is { } sv ? "v" + sv : L("Ready"));
        string statusColor = hasUpdate ? "#E8B84A" : isInstalled ? "#5ECB7D" : "#A0AABB";

        var row = new Grid { ColumnSpacing = 8 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(PanelColW(1, 0, 350, _window.ExtrasContainer.ActualWidth)) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });

        var label = new TextBlock
        {
            Text = "HDR Bridge",
            FontSize = 12,
            Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush),
            VerticalAlignment = VerticalAlignment.Center,
        };
        // "Game: " / "API: " prefixes are read back by DetailLayoutHost.RequirementLines (English or L("Game") + ": ")
        var tip = L("HDR Bridge by Danyal Zia Khan: for SDR monitors. It tells the game an HDR display is connected so the game turns on its HDR output, "
            + "then tone maps the HDR picture back to SDR before ReShade's effects run. Not meant for HDR monitors.") + "\n"
            + L("Game") + ": " + L("turn on HDR in the game's display settings and use fullscreen. ReShade add-ons can count as cheating in online games with anti-cheat.") + "\n"
            + L("API") + ": " + L("DirectX 11 and 12, 64-bit, through a ReShade add-on (needs ReShade with add-on support).");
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
            TextDecorations = Windows.UI.Text.TextDecorations.Underline,
        };
        ToolTipService.SetToolTip(statusBlock, L("Click to open the HDR Bridge GitHub page"));
        statusBlock.PointerPressed += (_, _) => _ = Windows.System.Launcher.LaunchUriAsync(new Uri(HdrBridgeService.RepoUrl));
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
        ToolTipService.SetToolTip(infoBtn, L("Open HDR Bridge's GitHub page"));
        infoBtn.Click += (_, _) => _ = Windows.System.Launcher.LaunchUriAsync(new Uri(HdrBridgeService.RepoUrl));
        Grid.SetColumn(infoBtn, 2);
        row.Children.Add(infoBtn);

        string btnLabel = hasUpdate ? "⬇  " + L("Update") + " HDR Bridge"
                        : isInstalled ? "↺  " + L("Reinstall") + " HDR Bridge"
                        : "⬇  " + L("Install") + " HDR Bridge";
        var installBtn = new Button
        {
            Content = canInstall ? btnLabel : "⚠  " + L("Not available here"),
            FontSize = 12, Height = 32, HorizontalAlignment = HorizontalAlignment.Stretch, CornerRadius = new CornerRadius(8),
            Background  = isInstalled ? UIFactory.GetBrush("#182840") : UIFactory.Brush(ResourceKeys.AccentBlueBgBrush),
            Foreground  = isInstalled ? UIFactory.GetBrush("#7AACDD") : UIFactory.Brush(ResourceKeys.AccentBlueBrush),
            BorderBrush = isInstalled ? UIFactory.GetBrush("#2A4468") : UIFactory.Brush(ResourceKeys.AccentBlueBorderBrush),
            BorderThickness = new Thickness(1),
            IsEnabled = canInstall,
            Opacity = canInstall ? 1.0 : 0.35,
        };
        if (!canInstall && blocked != null)
        {
            ToolTipService.SetToolTip(installBtn, blocked);
            // Disabled buttons show no tooltip: put the reason on the label too
            ToolTipService.SetToolTip(label, $"{tip}\n\n{blocked}");
        }
        else
            ToolTipService.SetToolTip(installBtn, L("Install the HDR Bridge add-on in this game"));

        installBtn.Click += (_, _) => UIFactory.Safe(async () =>
        {
            if (string.IsNullOrEmpty(installPath)) return;
            try
            {
                var xamlRoot = installBtn.XamlRoot ?? _window.Content.XamlRoot;
                var error = await InstallHdrBridgeCoreAsync(card, installBtn);
                if (error != null)
                {
                    installBtn.Content = L("Install failed");
                    installBtn.IsEnabled = true;
                    ToolTipService.SetToolTip(installBtn, error);
                    await DialogService.ShowSafeAsync(new ContentDialog
                    {
                        Title = L("HDR Bridge wasn't installed"),
                        Content = new TextBlock { Text = error, TextWrapping = TextWrapping.Wrap },
                        CloseButtonText = L("OK"),
                        XamlRoot = xamlRoot,
                        RequestedTheme = ElementTheme.Dark,
                    });
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
                                          or HttpRequestException or TaskCanceledException or System.Runtime.InteropServices.COMException)
            {
                CrashReporter.Log($"[BuildHdrBridgeRow] Install failed — {ex.Message}");
                installBtn.Content = L("Install failed");
                installBtn.IsEnabled = true;
            }
        });
        Grid.SetColumn(installBtn, 3);
        row.Children.Add(installBtn);

        var cogBtn = CogDialog.MakeCogButton(L("HDR Bridge settings"));
        cogBtn.Click += async (_, _) =>
        {
            try { await ShowHdrBridgeSettingsAsync(card); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
                                          or System.Runtime.InteropServices.COMException)
            {
                CrashReporter.Log($"[BuildHdrBridgeRow] Settings dialog failed — {ex.Message}");
            }
        };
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
        ToolTipService.SetToolTip(removeBtn, L("Remove HDR Bridge from this game (the add-on, its hdrbridge.cfg and its entry in ReShade.ini)"));
        removeBtn.Click += (_, _) =>
        {
            if (string.IsNullOrEmpty(installPath) || string.IsNullOrEmpty(installedAs)) return;
            if (UninstallHdrBridgeCore(card, installedAs) == HdrBridgeGameRunningText)
                ToolTipService.SetToolTip(removeBtn, HdrBridgeGameRunningText);
        };
        Grid.SetColumn(removeBtn, 5);
        row.Children.Add(removeBtn);

        body.Children.Add(row);
    }

    /// <summary>The HDR Bridge remove button's work (shared with Tune presets). Returns null, or why it wasn't removed.</summary>
    private string? UninstallHdrBridgeCore(GameCardViewModel card, string installedAs)
    {
        if (card.IsRunning) return HdrBridgeGameRunningText;
        var svc = App.Services.GetRequiredService<HdrBridgeService>();
        if (!svc.Uninstall(card.InstallPath ?? "", installedAs))
            return L("HDR Bridge couldn't be removed. Close the game and try again.");
        _window.ViewModel.SetHdrBridgeInstalledAs(card.GameName, null, card.Source ?? "");
        RequestExtrasRebuild(card);
        return null;
    }

    /// <summary>
    /// Downloads (when needed) and installs HDR Bridge in the game, shared by the row and Tune presets.
    /// <paramref name="installBtn"/> shows the progress. Returns an error message, or null.
    /// </summary>
    private async Task<string?> InstallHdrBridgeCoreAsync(GameCardViewModel card, Button? installBtn)
    {
        var vm  = _window.ViewModel;
        var svc = App.Services.GetRequiredService<HdrBridgeService>();
        var installPath = card.InstallPath ?? "";
        if (string.IsNullOrEmpty(installPath)) return L("This game has no install folder.");
        var existing = vm.GetHdrBridgeInstalledAs(card.GameName, card.Source ?? "");
        if (!HdrBridgeService.IsInstalledIn(installPath, existing) && HdrBridgeBlocked(card) is { } blocked) return blocked;
        if (card.IsRunning && HdrBridgeService.IsInstalledIn(installPath, existing)) return HdrBridgeGameRunningText;

        if (installBtn != null)
        {
            installBtn.IsEnabled = false;
            installBtn.Content = L("Downloading...");
        }
        var result = await Task.Run(async () =>
        {
            await svc.CheckForUpdateAsync().ConfigureAwait(false);
            if (!await svc.EnsureStagingAsync().ConfigureAwait(false))
                return (Rel: (string?)null, Error: (string?)L("HDR Bridge couldn't be downloaded. Check your connection and try again."));
            var rel = svc.Install(installPath);
            return rel == null
                ? (null, L("Couldn't copy the add-on into the game's ReShade folder. Close the game and check the folder isn't read-only."))
                : (rel, null);
        });
        if (result.Error != null) return result.Error;

        vm.SetHdrBridgeInstalledAs(card.GameName, result.Rel, card.Source ?? "");
        CrashReporter.Log($"[InstallHdrBridge] '{card.GameName}' → '{result.Rel}'");
        RequestExtrasRebuild(card);
        return null;
    }
}
