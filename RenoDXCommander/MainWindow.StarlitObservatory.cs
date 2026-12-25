// MainWindow.StarlitObservatory.cs — the top bar's Starlit Observatory item (next to ZeroHook and UPM).
// Starlit Observatory (Kronir10/Starlit-Observatory) is a third-party Windows tool that shows what your PC is doing,
// which apps are writing to your drives (Write Trails), per-app VRAM, drive health, and a desktop widget (Stargazer).
// Clicking it shows a one-time friendly introduction (Settings.StarlitObservatoryNoticeSeen), then downloads the
// author's latest release ZIP if needed and launches Starlit Observatory.exe (StarlitObservatoryService).
// Shown while Settings.ShowStarlitObservatoryInTopBar is on and the manifest hasn't pulled it
// (featureFlags.experimentalHidden "starlit-observatory").
// Settings › Tools › Starlit Observatory (SettingsHandler.StarlitObservatory.cs) has the switch, version and Remove.

using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    private Button? _navStarlitObservatory;
    private bool _starlitObservatoryBusy;

    /// <summary>Shows or hides the top bar's Starlit Observatory item (setting + manifest pull). Safe before the top bar exists.</summary>
    internal void RefreshStarlitObservatoryNavItem()
    {
        if (_navStarlitObservatory == null) return;
        FitTopBar();
    }

    private bool StarlitObservatoryNavWanted() =>
        ViewModel.Settings.ShowStarlitObservatoryInTopBar
        && !FeatureFlags.IsExperimentalHidden(FeatureFlags.ExperimentalStarlitObservatory);

    /// <summary>Top bar click: notice the first time, then download if needed and open Starlit Observatory.</summary>
    private async Task OpenStarlitObservatoryFromTopBarAsync(Button sender)
    {
        if (_starlitObservatoryBusy) return;
        _starlitObservatoryBusy = true;
        var xamlRoot = sender.XamlRoot ?? Content.XamlRoot;
        try
        {
            if (FeatureFlags.IsExperimentalHidden(FeatureFlags.ExperimentalStarlitObservatory))
            {
                RefreshStarlitObservatoryNavItem();
                return;
            }
            if (!ViewModel.Settings.StarlitObservatoryNoticeSeen)
            {
                if (!await ShowStarlitObservatoryNoticeAsync(xamlRoot)) return;
                ViewModel.Settings.StarlitObservatoryNoticeSeen = true;
                ViewModel.SaveSettingsPublic();
                CrashReporter.Log("[MainWindow.StarlitObservatory] Third-party notice accepted");
            }
            await DownloadAndOpenStarlitObservatoryAsync(xamlRoot);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
                                      or HttpRequestException or TaskCanceledException or System.Runtime.InteropServices.COMException)
        {
            CrashReporter.Log($"[MainWindow.StarlitObservatory] Download / open failed — {ex.Message}");
        }
        finally { _starlitObservatoryBusy = false; }
    }

    /// <summary>Downloads Starlit Observatory when it isn't there yet (progress in the status bar), then opens it.
    /// Shared with Settings › Tools › Starlit Observatory's Open button.</summary>
    internal async Task DownloadAndOpenStarlitObservatoryAsync(XamlRoot? xamlRoot)
    {
        var svc = App.Services.GetRequiredService<IStarlitObservatoryService>();
        if (!svc.IsDownloaded)
        {
            ShowStatusBarMessage(L("Downloading Starlit Observatory..."), TimeSpan.FromSeconds(30));
            var progress = new Progress<double>(f => ShowStatusBarMessage(L("Downloading Starlit Observatory {0:P0}", f), TimeSpan.FromSeconds(30)));
            bool ok = await Task.Run(() => svc.EnsureDownloadedAsync(progress));
            if (!ok)
            {
                ShowStatusBarMessage(L("Starlit Observatory wasn't downloaded"), TimeSpan.FromSeconds(5));
                await ShowZeroHookMessageAsync(xamlRoot, L("Starlit Observatory wasn't downloaded"),
                    svc.LastError ?? L("Couldn't download Starlit Observatory. Try again later."));
                return;
            }
        }
        ShowStatusBarMessage(L("Opening Starlit Observatory..."), TimeSpan.FromSeconds(4));
        var (result, error) = await Task.Run(() => svc.Launch());
        if ((result is StarlitLaunchResult.Failed or StarlitLaunchResult.NotDownloaded) && error != null)
            await ShowZeroHookMessageAsync(xamlRoot, L("Starlit Observatory didn't open"), error);
    }

    private static async Task<bool> ShowStarlitObservatoryNoticeAsync(XamlRoot? xamlRoot)
    {
        if (xamlRoot == null) return false;
        var body = new StackPanel { Spacing = 10, MaxWidth = 480 };
        void Para(string text) => body.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap });
        Para(L("Starlit Observatory is a separate app by Kronir10 that RHI downloads and keeps up to date for you."));
        Para(L("It shows what your PC is doing: which apps are writing to your drives (Write Trails), per-app VRAM usage, SSD/drive health, and an optional desktop widget (Stargazer)."));
        Para(L("Good to know: it only monitors — it never closes, blocks, or changes anything. Write Trails and SATA drive health ask for administrator permission when enabled, and closing the window keeps it in the system tray."));
        var dialog = new ContentDialog
        {
            Title = L("About Starlit Observatory"),
            Content = body,
            PrimaryButtonText = L("Open Starlit Observatory"),
            CloseButtonText = L("Not now"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = xamlRoot,
            RequestedTheme = ElementTheme.Dark,
        };
        return await DialogService.ShowSafeAsync(dialog) == ContentDialogResult.Primary;
    }
}
