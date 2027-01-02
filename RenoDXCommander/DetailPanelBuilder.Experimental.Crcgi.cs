// DetailPanelBuilder.Experimental.Crcgi.cs -- Experimental › Global Illumination row for CRCGI (screen-space global
// illumination for ReShade; compute build with its Compute Offload add-on, or the pixel shader build). Per game. Install /
// remove go through MainViewModel.Crcgi.cs (the shaders through the shader sync, its technique ticked in the game's
// preset), files and staging through CrcgiService. The ⚙ (DetailPanelBuilder.Experimental.CrcgiSettings.cs) has the
// build and the main settings.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

public partial class DetailPanelBuilder
{
    private void BuildCrcgiRow(GameCardViewModel card, StackPanel body)
    {
        var vm          = _window.ViewModel;
        var installPath = card.InstallPath ?? "";
        bool isInstalled = CrcgiService.IsInstalledIn(installPath);
        bool isOurs      = isInstalled && CrcgiService.IsRhiInstalled(installPath);
        bool pulled      = FeatureFlags.IsExperimentalHidden(FeatureFlags.ExperimentalCrcgi);
        // Taken out by the manifest: only shown where it's installed, and only to be removed
        var block = pulled
            ? (L("Not offered right now"), L("CRCGI has been taken out of RHI for now. You can still remove it from this game."))
            : isInstalled ? null : vm.CrcgiBlock(card);

        string statusText  = !isInstalled ? L("Ready")
                           : !isOurs ? L("Manual")
                           : CrcgiService.InstalledVersion(installPath) is { } v ? "v" + v : L("Installed");
        string statusColor = !isInstalled ? "#A0AABB" : isOurs ? "#5ECB7D" : "#E8C46A";

        var row = new Grid { ColumnSpacing = 8 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(PanelColW(1, 0, 350, _window.ExperimentalContainer.ActualWidth)) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });

        var label = new TextBlock
        {
            Text = "CRCGI",
            FontSize = 12,
            Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var tip = L("CRCGI by FlibbertigibbetLollygagger adds global illumination (bounced light, sky light and soft contact shadows) to the game "
            + "as a ReShade effect, built on radiance cascades. Two builds: compute (faster, through its Compute Offload add-on) "
            + "and pixel shader (a plain effect that works everywhere). RHI picks one per game; change it in the ⚙.") + "\n"
            + L("Game") + ": " + L("single player only; never use it online.") + "\n"
            + L("API") + ": " + L("compute build: DirectX 11, 12 or Vulkan (older DirectX through DXVK). Pixel shader build: DirectX 10 or newer, Vulkan or OpenGL. ReShade 6.9 or newer.");
        if (isInstalled && !isOurs) tip += "\n\n" + L("A CRCGI add-on is in this game's add-on folder, but RHI didn't install it. Install replaces it with the latest release (the file there is kept as a backup).");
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
            var releaseUrl = CrcgiService.ReleaseNotesUrl(CrcgiService.InstalledVersion(installPath));
            ToolTipService.SetToolTip(statusBlock, L("Click to open GitHub releases"));
            statusBlock.PointerPressed += (_, _) => _ = Windows.System.Launcher.LaunchUriAsync(new Uri(releaseUrl));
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
        ToolTipService.SetToolTip(infoBtn, L("Open CRCGI's GitHub page"));
        infoBtn.Click += (_, _) => _ = Windows.System.Launcher.LaunchUriAsync(new Uri(CrcgiService.RepoUrl));
        Grid.SetColumn(infoBtn, 2);
        row.Children.Add(infoBtn);

        bool btnEnabled = block == null;
        var installBtn = new Button
        {
            Content = !btnEnabled ? "⚠  " + block!.Value.Item1
                    : isOurs ? "↺  " + L("Reinstall CRCGI") : "⬇  " + L("Install CRCGI"),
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
            // Disabled buttons show no tooltip: put the reason on the label too
            ToolTipService.SetToolTip(label, $"{tip}\n\n{block.Value.Item2}");
        }
        else
            ToolTipService.SetToolTip(installBtn, L("Install CRCGI in this game: the effect in reshade-shaders (and CRCGI's add-on next to ReShade, if the game's ReShade supports add-ons), "
                + "ReShade's Generic Depth add-on on, and the effect turned on in the game's ReShade preset."));

        installBtn.Click += (_, _) => UIFactory.Safe(async () => {
            if (string.IsNullOrEmpty(installPath)) return;
            try
            {
                if (card.IsRunning)
                {
                    ToolTipService.SetToolTip(installBtn, L("Close the game first: its files are in use."));
                    return;
                }
                var xamlRoot = installBtn.XamlRoot ?? _window.Content.XamlRoot;
                installBtn.IsEnabled = false;
                installBtn.Content = L("Downloading...");
                var error = await vm.InstallCrcgiAsync(card);
                if (error != null)
                {
                    installBtn.Content = L("Install failed");
                    installBtn.IsEnabled = true;
                    ToolTipService.SetToolTip(installBtn, error);
                    await DialogService.ShowSafeAsync(new ContentDialog
                    {
                        Title = L("CRCGI wasn't installed"),
                        Content = new TextBlock { Text = error, TextWrapping = TextWrapping.Wrap },
                        CloseButtonText = L("OK"),
                        XamlRoot = xamlRoot,
                        RequestedTheme = ElementTheme.Dark,
                    });
                    return;
                }
                RequestExperimentalRebuild(card);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
                                          or HttpRequestException or TaskCanceledException or System.Runtime.InteropServices.COMException)
            {
                CrashReporter.Log($"[BuildCrcgiRow] Install failed — {ex.Message}");
                installBtn.Content = L("Install failed");
                installBtn.IsEnabled = true;
            }
        });
        Grid.SetColumn(installBtn, 3);
        row.Children.Add(installBtn);

        var cogBtn = CogDialog.MakeCogButton(L("CRCGI settings"));
        cogBtn.Click += async (_, _) =>
        {
            try { await ShowCrcgiSettingsAsync(card); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
                                          or System.Runtime.InteropServices.COMException)
            {
                CrashReporter.Log($"[BuildCrcgiRow] Settings dialog failed — {ex.Message}");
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
            Opacity = isOurs ? 1.0 : 0,
            IsHitTestVisible = isOurs,
        };
        ToolTipService.SetToolTip(removeBtn, L("Remove CRCGI from this game (the effect, and the add-on if there is one)"));
        removeBtn.Click += (_, _) => UIFactory.Safe(async () => {
            if (string.IsNullOrEmpty(installPath)) return;
            if (card.IsRunning)
            {
                ToolTipService.SetToolTip(removeBtn, L("Close the game first: its files are in use."));
                return;
            }
            try
            {
                removeBtn.IsEnabled = false;
                await vm.UninstallCrcgiAsync(card);
                RequestExperimentalRebuild(card);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                CrashReporter.Log($"[BuildCrcgiRow] Remove failed — {ex.Message}");
                removeBtn.IsEnabled = true;
            }
        });
        Grid.SetColumn(removeBtn, 5);
        row.Children.Add(removeBtn);

        body.Children.Add(row);
    }
}
