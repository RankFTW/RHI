// MainWindow.Upm.cs — the top bar's UPM item (after ZeroHook). Ultra+ Manager (UPM) is the Ultra+ team's own mod
// manager, a separate app. Click = open it when it's installed, else offer to download it (UPM's own version.json,
// SHA-256 checked; the stable UltraPlusManager-Setup.exe link if version.json can't be read) and run its installer, which opens UPM when it finishes. Logic in Services/UltraPlusManagerLauncher.cs.
// The manifest can pull the item with featureFlags.experimentalHidden "upm".

using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    private Button? _navUpm;
    private bool _upmBusy;

    private static bool UpmNavWanted() => !FeatureFlags.IsExperimentalHidden(FeatureFlags.ExperimentalUpm);

    /// <summary>Top bar click: open UPM, or download and install it.</summary>
    private async Task OpenUpmFromTopBarAsync(Button sender)
    {
        if (_upmBusy) return;
        _upmBusy = true;
        var xamlRoot = sender.XamlRoot ?? Content.XamlRoot;
        try
        {
            var exe = await Task.Run(UltraPlusManagerLauncher.FindInstalledExe);
            if (exe != null)
            {
                ShowStatusBarMessage(L("Opening Ultra+ Manager..."), TimeSpan.FromSeconds(4));
                var err = await Task.Run(() => UltraPlusManagerLauncher.Launch(exe));
                if (err != null) await ShowZeroHookMessageAsync(xamlRoot, L("Ultra+ Manager didn't open"), err);
                return;
            }

            if (!await ConfirmUpmDownloadAsync(xamlRoot)) return;

            var http = App.Services.GetRequiredService<HttpClient>();
            var token = LifetimeToken;
            ShowStatusBarMessage(L("Downloading Ultra+ Manager..."), TimeSpan.FromSeconds(30));
            // version.json gives the hash; the stable link is the fallback when it can't be read
            var info = await UltraPlusManagerLauncher.GetInstallerInfoAsync(http, token) ?? UltraPlusManagerLauncher.StableInstaller;
            // Created on the UI thread, so the reports come back on it
            var progress = new Progress<double>(f => ShowStatusBarMessage(L("Downloading Ultra+ Manager {0:P0}", f), TimeSpan.FromSeconds(30)));
            string? installer = await Task.Run(() => UltraPlusManagerLauncher.DownloadInstallerAsync(http, info, progress, token));
            if (installer == null)
            {
                ShowStatusBarMessage(L("Ultra+ Manager wasn't downloaded"), TimeSpan.FromSeconds(5));
                await ShowZeroHookMessageAsync(xamlRoot, L("Ultra+ Manager wasn't downloaded"),
                    L("Couldn't download Ultra+ Manager. Try again later."));
                return;
            }

            ShowStatusBarMessage(L("Starting the Ultra+ Manager installer..."), TimeSpan.FromSeconds(6));
            var runErr = await Task.Run(() => UltraPlusManagerLauncher.Launch(installer));
            if (runErr != null) await ShowZeroHookMessageAsync(xamlRoot, L("The Ultra+ Manager installer didn't start"), runErr);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
                                      or HttpRequestException or TaskCanceledException or System.Runtime.InteropServices.COMException)
        {
            CrashReporter.Log($"[MainWindow.Upm] Open / download failed — {ex.Message}");
        }
        finally { _upmBusy = false; }
    }

    private static async Task<bool> ConfirmUpmDownloadAsync(XamlRoot? xamlRoot)
    {
        if (xamlRoot == null) return false;
        var body = new StackPanel { Spacing = 10, MaxWidth = 480 };
        void Para(string text) => body.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap });
        Para(L("Ultra+ Manager (UPM) is the Ultra+ team's own app for installing and setting up Ultra+ mods. It isn't installed yet."));
        Para(L("RHI can download the latest version and start its installer. Windows asks for permission while it installs, and Ultra+ Manager opens when it's done."));
        var dialog = new ContentDialog
        {
            Title = L("Install Ultra+ Manager?"),
            Content = body,
            PrimaryButtonText = L("Download and install"),
            CloseButtonText = L("Not now"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = xamlRoot,
            RequestedTheme = ElementTheme.Dark,
        };
        return await DialogService.ShowSafeAsync(dialog) == ContentDialogResult.Primary;
    }
}
