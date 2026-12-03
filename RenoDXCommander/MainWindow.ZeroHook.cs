// MainWindow.ZeroHook.cs — the top bar's ZeroHook item (after Shaders & Addons). ZeroHook (GS-ZeroHook/ZeroHook) is a
// third-party tool that blocks overlay hooks and background bloat machine-wide and shows which DLLs a running game has
// loaded; it isn't per game, so it lives in the top bar (it was an Experimental row until v2.9.6.4 Beta 6).
// Clicking it shows a one-time friendly introduction (Settings.ZeroHookNoticeSeen; RHI endorses ZeroHook, so no scary warning), then downloads the author's release
// script if needed and runs it in Windows PowerShell as administrator (ZeroHookService). Shown while
// Settings.ShowZeroHookInTopBar is on and the manifest hasn't pulled it (featureFlags.experimentalHidden "zerohook").
// Settings › Tools › ZeroHook (SettingsHandler.ZeroHook.cs) has the switch, automatic updates, version and Remove.

using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    private Button? _navZeroHook;
    private bool _zeroHookBusy;

    /// <summary>Shows or hides the top bar's ZeroHook item (setting + manifest pull). Safe before the top bar exists.</summary>
    internal void RefreshZeroHookNavItem()
    {
        if (_navZeroHook == null) return;
        bool show = ViewModel.Settings.ShowZeroHookInTopBar
                    && !FeatureFlags.IsExperimentalHidden(FeatureFlags.ExperimentalZeroHook);
        var vis = show ? Visibility.Visible : Visibility.Collapsed;
        if (_navZeroHook.Visibility != vis) _navZeroHook.Visibility = vis;
    }

    /// <summary>Top bar click: notice the first time, then download if needed and open ZeroHook.</summary>
    private async Task OpenZeroHookFromTopBarAsync(Button sender)
    {
        if (_zeroHookBusy) return;
        _zeroHookBusy = true;
        var xamlRoot = sender.XamlRoot ?? Content.XamlRoot;
        try
        {
            if (FeatureFlags.IsExperimentalHidden(FeatureFlags.ExperimentalZeroHook))
            {
                RefreshZeroHookNavItem();
                return;
            }
            if (!ViewModel.Settings.ZeroHookNoticeSeen)
            {
                if (!await ShowZeroHookNoticeAsync(xamlRoot)) return;
                ViewModel.Settings.ZeroHookNoticeSeen = true;
                ViewModel.SaveSettingsPublic();
                CrashReporter.Log("[MainWindow.ZeroHook] Third-party notice accepted");
            }
            await DownloadAndOpenZeroHookAsync(xamlRoot);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
                                      or HttpRequestException or TaskCanceledException or System.Runtime.InteropServices.COMException)
        {
            CrashReporter.Log($"[MainWindow.ZeroHook] Download / open failed — {ex.Message}");
        }
        finally { _zeroHookBusy = false; }
    }

    /// <summary>Downloads ZeroHook when it isn't there yet (progress in the status bar), then opens it as administrator.
    /// Shared with Settings › Tools › ZeroHook's Open button.</summary>
    internal async Task DownloadAndOpenZeroHookAsync(XamlRoot? xamlRoot)
    {
        var svc = App.Services.GetRequiredService<IZeroHookService>();
        if (!svc.HasScript) // not downloaded, or only the old ZeroHook.exe
        {
            ShowStatusBarMessage(L("Downloading ZeroHook..."), TimeSpan.FromSeconds(30));
            // Created on the UI thread, so the reports come back on it
            var progress = new Progress<double>(f => ShowStatusBarMessage(L("Downloading ZeroHook {0:P0}", f), TimeSpan.FromSeconds(30)));
            bool ok = await Task.Run(() => svc.EnsureDownloadedAsync(progress));
            if (!ok)
            {
                ShowStatusBarMessage(L("ZeroHook wasn't downloaded"), TimeSpan.FromSeconds(5));
                await ShowZeroHookMessageAsync(xamlRoot, L("ZeroHook wasn't downloaded"),
                    svc.LastError ?? L("Couldn't download ZeroHook. Try again later."));
                return;
            }
        }
        ShowStatusBarMessage(L("Opening ZeroHook..."), TimeSpan.FromSeconds(4));
        var (result, error) = await Task.Run(() => svc.Launch());
        if ((result is ZeroHookLaunchResult.Failed or ZeroHookLaunchResult.NotDownloaded) && error != null)
            await ShowZeroHookMessageAsync(xamlRoot, L("ZeroHook didn't open"), error);
    }

    /// <summary>The one-time "About ZeroHook" introduction (friendly on purpose: RHI endorses ZeroHook). True = Open ZeroHook.</summary>
    private static async Task<bool> ShowZeroHookNoticeAsync(XamlRoot? xamlRoot)
    {
        if (xamlRoot == null) return false;
        var body = new StackPanel { Spacing = 10, MaxWidth = 480 };
        void Para(string text) => body.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap });
        Para(L("ZeroHook is made by GS. It's a separate app rather than part of RHI, but RHI has supported it from the start and fully recommends it."));
        Para(L("It stops overlays (Steam, Discord, NVIDIA and AMD capture, RTSS and others) and background bloat from hooking into your games, and shows which DLLs a running game has loaded."));
        Para(L("Good to know: what you block applies to the whole PC, and ZeroHook's Restore buttons undo it. Blocking NVIDIA's capture also turns off the NVIDIA overlay features that need it, such as Instant Replay and RTX HDR."));
        Para(L("Windows asks for permission when ZeroHook opens, unless RHI runs in Admin Mode."));
        var dialog = new ContentDialog
        {
            Title = L("About ZeroHook"),
            Content = body,
            PrimaryButtonText = L("Open ZeroHook"),
            CloseButtonText = L("Not now"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = xamlRoot,
            RequestedTheme = ElementTheme.Dark,
        };
        return await DialogService.ShowSafeAsync(dialog) == ContentDialogResult.Primary;
    }

    internal static async Task ShowZeroHookMessageAsync(XamlRoot? xamlRoot, string title, string text)
    {
        if (xamlRoot == null) return;
        await DialogService.ShowSafeAsync(new ContentDialog
        {
            Title = title,
            Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 460 },
            CloseButtonText = L("OK"),
            XamlRoot = xamlRoot,
            RequestedTheme = ElementTheme.Dark,
        });
    }
}
