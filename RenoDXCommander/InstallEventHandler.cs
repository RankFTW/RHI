using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

/// <summary>
/// Encapsulates detail-panel install/uninstall button click handlers and related path-picking logic.
/// Extracted from MainWindow code-behind to reduce file size.
/// </summary>
public class InstallEventHandler
{
    private readonly MainWindow _window;
    private readonly Func<string?, Task<string?>> _pickFolderAsync;
    private readonly IOptiScalerService _optiScalerService;
    private readonly IREFrameworkService _reFrameworkService;
    private readonly IShaderPackService _shaderPackService;
    private readonly IDlssStreamlineService _dlssStreamlineService;

    public InstallEventHandler(MainWindow window, Func<string?, Task<string?>> pickFolderAsync)
    {
        _window = window;
        _pickFolderAsync = pickFolderAsync;
        _optiScalerService = App.Services.GetRequiredService<IOptiScalerService>();
        _reFrameworkService = App.Services.GetRequiredService<IREFrameworkService>();
        _shaderPackService = App.Services.GetRequiredService<IShaderPackService>();
        _dlssStreamlineService = App.Services.GetRequiredService<IDlssStreamlineService>();
    }

    private MainViewModel ViewModel => _window.ViewModel;

    /// <summary>
    /// The game's dinput8.dll can be swapped for the PD-Upscaler REFramework build only when it isn't
    /// another RHI component's file (ASI Loader, 20/30 FG Unlock, ...): RE Framework or untracked.
    /// </summary>
    private bool DinputIsReFramework(GameCardViewModel card)
    {
        if (!ViewModel.GetRhiDllOwners(card).TryGetValue("dinput8.dll", out var owner)
            || owner.Equals("RE Framework", StringComparison.OrdinalIgnoreCase))
            return true;
        CrashReporter.Log($"[InstallEventHandler.DinputIsReFramework] '{card.GameName}': dinput8.dll is used by {owner} — PD-Upscaler swap skipped");
        return false;
    }

    public async void InstallButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            // If this is an external-only game, open the external URL instead
            var checkCard = GetCardFromSender(sender);
            if (checkCard?.IsExternalOnly == true)
            {
                _window.ExternalLink_Click(sender, e);
                return;
            }

            // If RTX HDR is active, open the RTX HDR configuration dialog
            if (checkCard?.IsRtxHdrEnabled == true)
            {
                _window.RtxHdrConfigButton_Click(sender, e);
                return;
            }

            // If Auto HDR is active, open the Auto HDR configuration dialog
            if (checkCard?.IsAutoHdrEnabled == true)
            {
                _window.AutoHdrConfigButton_Click(sender, e);
                return;
            }

            if (sender is not Button btn || btn.Tag is not GameCardViewModel card) return;

            // Warn when installing RenoDX alongside an already-installed Luma mod
            if (card.IsLumaInstalled && !ViewModel.Settings.LumaRenodxCombinedWarningDismissed)
            {
                if (!await ShowLumaRenodxCombinedWarning(sender)) return;
            }

            await EnsurePathAndInstall(card, () => ViewModel.InstallModCommand.ExecuteAsync(card), sender);
        }
        catch (Exception unhandledEx)
        {
            CrashReporter.Log($"[InstallEventHandler.InstallButton_Click] Unhandled error — {unhandledEx.Message}\n{unhandledEx.StackTrace}");
        }
    }

    public async Task EnsurePathAndInstall(GameCardViewModel card, Func<Task> installAction, object? sender = null)
    {
        if (!await EnsureGameFolderAsync(card, sender)) return;
        await installAction();
    }

    /// <summary>
    /// Makes sure the game's folder exists before installing. A game found by a store scan
    /// whose folder has gone was usually updated or moved (Game Pass makes a new folder on
    /// every update), so offer a Refresh to find it instead of going straight to a folder picker.
    /// Returns true when the install can go ahead.
    /// </summary>
    private async Task<bool> EnsureGameFolderAsync(GameCardViewModel card, object? sender)
    {
        if (!string.IsNullOrEmpty(card.InstallPath) && System.IO.Directory.Exists(card.InstallPath))
            return await _window.ConfirmVacAsync(card, (sender as FrameworkElement)?.XamlRoot);

        var xamlRoot = (sender as FrameworkElement)?.XamlRoot ?? _window.Content?.XamlRoot;
        if (!card.IsManuallyAdded && !string.IsNullOrEmpty(card.InstallPath) && xamlRoot != null)
        {
            CrashReporter.Log($"[InstallEventHandler.EnsureGameFolderAsync] Folder missing for '{card.GameName}' ({card.Source}): '{card.InstallPath}'");
            var dialog = new ContentDialog
            {
                Title = L("Game folder not found"),
                Content = L("{0} is no longer in the folder RHI last saw. This usually means the game was updated or moved "
                        + "(Game Pass games get a new folder with every update).\n\n"
                        + "Refresh the game list to find it, then try again.", card.GameName),
                PrimaryButtonText = L("Refresh"),
                SecondaryButtonText = L("Choose folder..."),
                CloseButtonText = L("Cancel"),
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = xamlRoot,
                RequestedTheme = ElementTheme.Dark,
            };
            var result = await DialogService.ShowSafeAsync(dialog);
            if (result == ContentDialogResult.Primary)
            {
                CrashReporter.Log($"[InstallEventHandler.EnsureGameFolderAsync] Refreshing to find '{card.GameName}'");
                await _window.RefreshWithScrollRestore();
                _window.ShowStatusBarMessage(L("Game list refreshed. Try {0} again.", card.GameName), TimeSpan.FromSeconds(8));
                return false;
            }
            if (result != ContentDialogResult.Secondary) return false;
        }

        var folder = await _pickFolderAsync(null);
        if (folder == null) return false;
        card.InstallPath = folder;
        ViewModel.SaveLibraryPublic();
        return true;
    }

    public void UninstallButton_Click(object sender, RoutedEventArgs e)
    {
        if (GetCardFromSender(sender) is not { } card) return;
        try { ViewModel.UninstallModCommand.Execute(card); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[InstallEventHandler.UninstallButton_Click] {card.GameName}: {ex.Message}");
            card.ActionMessage = L("Uninstall failed: {0}", ex.Message);
            _window.ShowStatusBarMessage(card.ActionMessage, TimeSpan.FromSeconds(10));
        }
    }

    public async void InstallRsButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var card = (sender as FrameworkElement)?.Tag as GameCardViewModel;
            if (card == null) return;
            if (!await EnsureGameFolderAsync(card, sender)) return;
            await ViewModel.InstallReShadeCommand.ExecuteAsync(card);
        }
        catch (Exception unhandledEx)
        {
            CrashReporter.Log($"[InstallEventHandler.InstallRsButton_Click] Unhandled error — {unhandledEx.Message}\n{unhandledEx.StackTrace}");
        }
    }

    public void UninstallRsButton_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is GameCardViewModel card)
        {
            if (card.RequiresVulkanInstall)
                ViewModel.UninstallVulkanReShadeCommand.Execute(card);
            else
                ViewModel.UninstallReShadeCommand.Execute(card);
        }
    }

    // Games whose ReLimiter Install click is still in its checks: the button only disables once UlIsInstalling
    // is set, after awaited checks (release lookup, NVAPI read), so a double-click could start two installs
    private readonly HashSet<GameCardViewModel> _ulClickBusy = new();

    public async void InstallUlButton_Click(object sender, RoutedEventArgs e)
    {
        var card = (sender as FrameworkElement)?.Tag as GameCardViewModel;
        if (card == null) return;
        if (card.UlIsInstalling || !_ulClickBusy.Add(card)) return;
        try
        {
            if (!await EnsureGameFolderAsync(card, sender)) return;
            if (!await ConfirmUlV4WarningsAsync(card, sender)) return;
            if (!card.IsUlInstalled && !await ConfirmLimiterWithFrameWarpAsync(card, sender, "ReLimiter")) return;
            await ViewModel.InstallUlAsync(card);
        }
        catch (Exception unhandledEx)
        {
            CrashReporter.Log($"[InstallEventHandler.InstallUlButton_Click] Unhandled error — {unhandledEx.Message}\n{unhandledEx.StackTrace}");
        }
        finally
        {
            _ulClickBusy.Remove(card);
        }
    }

    /// <summary>
    /// Before an install that would put ReLimiter v4 in a game: NVIDIA Dynamic MFG on = warning (Install anyway / Cancel);
    /// any Extras MFG mod installed (Universal MFG Unlocker, MFG Ada Unlock, 20/30 FG Unlock, DLSS Enabler) = one shared
    /// notice (Continue / Cancel / Don't show this again). True = go ahead.
    /// </summary>
    internal async Task<bool> ConfirmUlV4WarningsAsync(GameCardViewModel card, object sender)
    {
        if (!await ViewModel.UlInstallWillBeV4Async(card)) return true;
        bool noticeDismissed = ViewModel.Settings.UlMfgModsNoticeDismissed;
        var (dmfgOn, mods) = await Task.Run(() => (ViewModel.IsDmfgOn(card),
            noticeDismissed ? new List<string>() : ViewModel.InstalledMfgModsForUl(card)));
        if (!dmfgOn && mods.Count == 0) return true;

        CrashReporter.Log($"[InstallEventHandler.ConfirmUlV4WarningsAsync] '{card.GameName}': ReLimiter v4 install with "
            + $"DMFG={(dmfgOn ? "on" : "off")}, MFG mods=[{string.Join(", ", mods)}]");
        var xamlRoot = (sender as FrameworkElement)?.XamlRoot ?? _window.Content?.XamlRoot;
        if (xamlRoot == null) return true;

        if (dmfgOn)
        {
            var dmfgDialog = new ContentDialog
            {
                Title = L("Dynamic MFG is on"),
                Content = new TextBlock { Text = MainViewModel.UlDmfgWarning, TextWrapping = TextWrapping.Wrap, MaxWidth = 460 },
                PrimaryButtonText = L("Install anyway"),
                CloseButtonText = L("Cancel"),
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = xamlRoot,
                RequestedTheme = ElementTheme.Dark,
            };
            bool goDmfg = await DialogService.ShowSafeAsync(dmfgDialog) == ContentDialogResult.Primary;
            CrashReporter.Log($"[InstallEventHandler.ConfirmUlV4WarningsAsync] '{card.GameName}': DMFG warning — {(goDmfg ? "installing anyway" : "cancelled")}");
            if (!goDmfg) return false;
        }

        if (mods.Count == 0) return true;
        var content = new StackPanel { Spacing = 8, MaxWidth = 460 };
        content.Children.Add(new TextBlock { Text = MainViewModel.UlMfgModsNotice, TextWrapping = TextWrapping.Wrap });
        var dontShow = new CheckBox { Content = L("Don't show this again"), FontSize = 12, Margin = new Thickness(0, 4, 0, 0) };
        content.Children.Add(dontShow);
        var dialog = new ContentDialog
        {
            Title = L("ReLimiter and frame generation mods"),
            Content = content,
            PrimaryButtonText = L("Continue"),
            CloseButtonText = L("Cancel"),
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = xamlRoot,
            RequestedTheme = ElementTheme.Dark,
        };
        bool go = await DialogService.ShowSafeAsync(dialog) == ContentDialogResult.Primary;
        if (go && dontShow.IsChecked == true)
        {
            ViewModel.Settings.UlMfgModsNoticeDismissed = true;
            ViewModel.SaveSettingsPublic();
        }
        CrashReporter.Log($"[InstallEventHandler.ConfirmUlV4WarningsAsync] '{card.GameName}': MFG mods notice — {(go ? "continue" : "cancelled")}"
            + (go && dontShow.IsChecked == true ? " (won't show again)" : ""));
        return go;
    }

    /// <summary>
    /// FrameWarp (Experimental) paces the game itself and asks for frame rate limiters to be off. A fresh ReLimiter /
    /// Display Commander install in a game that has it asks first (Install anyway / Cancel). True = go ahead.
    /// </summary>
    internal async Task<bool> ConfirmLimiterWithFrameWarpAsync(GameCardViewModel card, object sender, string limiter)
    {
        if (string.IsNullOrEmpty(card.InstallPath) || !FrameWarpService.IsInstalledIn(card.InstallPath)) return true;
        var xamlRoot = (sender as FrameworkElement)?.XamlRoot ?? _window.Content?.XamlRoot;
        if (xamlRoot == null) return true;
        var dialog = new ContentDialog
        {
            Title = L("FrameWarp is installed in this game"),
            Content = new TextBlock
            {
                Text = L("FrameWarp paces the game itself and asks for frame rate limiters to be off. With {0}, reprojection may not reach your refresh rate: "
                     + "keep {0}'s frame rate cap off, or remove FrameWarp (Experimental).", limiter),
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 460,
            },
            PrimaryButtonText = L("Install anyway"),
            CloseButtonText = L("Cancel"),
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = xamlRoot,
            RequestedTheme = ElementTheme.Dark,
        };
        bool go = await DialogService.ShowSafeAsync(dialog) == ContentDialogResult.Primary;
        CrashReporter.Log($"[InstallEventHandler.ConfirmLimiterWithFrameWarpAsync] '{card.GameName}': {limiter} with FrameWarp — {(go ? "installing anyway" : "cancelled")}");
        return go;
    }

    public void UninstallUlButton_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is GameCardViewModel card)
            ViewModel.UninstallUl(card);
    }

    public async void InstallDcButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var card = (sender as FrameworkElement)?.Tag as GameCardViewModel;
            if (card == null) return;
            if (!await EnsureGameFolderAsync(card, sender)) return;
            if (!card.IsDcInstalled && !await ConfirmLimiterWithFrameWarpAsync(card, sender, "Display Commander")) return;
            await ViewModel.InstallDcAsync(card);
        }
        catch (Exception unhandledEx)
        {
            CrashReporter.Log($"[InstallEventHandler.InstallDcButton_Click] Unhandled error — {unhandledEx.Message}\n{unhandledEx.StackTrace}");
        }
    }

    public void UninstallDcButton_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is GameCardViewModel card)
            ViewModel.UninstallDc(card);
    }

    public async void InstallOsButton_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not GameCardViewModel card) return;
        await InstallOptiScalerAsync(card, sender);
    }

    /// <summary>The OptiScaler install behind the button; awaitable for the backup restore (MainWindow.Restore.cs) and control pipe.</summary>
    public async Task InstallOptiScalerAsync(GameCardViewModel card, object? sender, bool skipDialogs = false)
    {
        try
        {
            if (!skipDialogs)
            {
                if (!await EnsureGameFolderAsync(card, sender)) return;

                // ── First-time OptiScaler warning ──────────────────────────────
                if (!await ViewModel.CheckInstallWarningAsync(card, "optiscaler")) return;

                if (!ViewModel.Settings.OsFirstTimeWarningDismissed)
                {
                    var xamlRoot = (sender as FrameworkElement)?.XamlRoot ?? _window.Content?.XamlRoot;
                    if (xamlRoot != null)
                    {
                        var warningDialog = new ContentDialog
                        {
                            Title = L("⚠ OptiScaler Setup"),
                            Content = L("Before installing OptiScaler, please configure your GPU type and DLSS input (AMD/Intel only) settings in Settings → Components → OptiScaler.\n\nThis ensures OptiScaler is configured correctly for your hardware."),
                            PrimaryButtonText = L("Continue"),
                            CloseButtonText = L("Cancel"),
                            XamlRoot = xamlRoot,
                            RequestedTheme = ElementTheme.Dark,
                        };

                        var result = await DialogService.ShowSafeAsync(warningDialog);
                        if (result != ContentDialogResult.Primary) return;

                        ViewModel.Settings.OsFirstTimeWarningDismissed = true;
                        ViewModel.SaveSettingsPublic();
                    }
                }
            }

            // ── Read GPU/DLSS settings from persisted preferences ──────────
            var gpuType = ViewModel.Settings.OsGpuType;
            var useDlssInputs = ViewModel.Settings.OsDlssInputs;
            var osVariant = ViewModel.GetOsVariant(card.GameName, card.Source ?? "");

            card.OsIsInstalling = true;
            card.OsActionMessage = L("Installing OptiScaler...");
            card.OsProgress = 0;
            AuxInstalledRecord? osRecord = null;
            try
            {
                osRecord = await _optiScalerService.InstallAsync(card,
                    new Progress<(string message, double percent)>(p =>
                    {
                        card.OsActionMessage = p.message;
                        card.OsProgress = p.percent;
                    }),
                    gpuType,
                    useDlssInputs,
                    ViewModel.Settings.OsHotkey,
                    osVariant,
                    nightlyBuildHint: osVariant == "Nightly" || OsReleaseService.SupportsPinning(osVariant) ? (ViewModel.GetOsNightlyBuild(card.GameName, card.Source ?? "") is { Length: > 0 } b ? b : null) : null);

                if (osRecord == null)
                {
                    // Install failed (e.g. staging unavailable due to GitHub rate limit).
                    // OsActionMessage already set by InstallAsync progress report.
                    card.OsIsInstalling = false;
                    card.NotifyAll();
                    return;
                }

                // ── PD-Upscaler REFramework swap for compatible RE Engine games ──
                if (ViewModel.Manifest?.PdUpscalerGames != null
                    && ViewModel.Manifest.PdUpscalerGames.TryGetValue(card.GameName, out var pdArtifact)
                    && File.Exists(Path.Combine(card.InstallPath, "dinput8.dll"))
                    && DinputIsReFramework(card))
                {
                    try
                    {
                        card.OsActionMessage = L("Installing PD-Upscaler REFramework...");
                        await _reFrameworkService.InstallPdUpscalerAsync(
                            card.GameName, card.InstallPath, pdArtifact,
                            new Progress<(string message, double percent)>(p =>
                            {
                                card.OsActionMessage = p.message;
                                card.OsProgress = p.percent;
                            }));
                        card.RefInstalledVersion = "PD-Upscaler";
                        card.NotifyAll();
                    }
                    catch (Exception pdEx)
                    {
                        // PD-Upscaler failure is non-fatal — OptiScaler is already installed
                        CrashReporter.Log($"[InstallEventHandler] PD-Upscaler install failed (non-fatal): {pdEx.Message}");
                    }
                }

                card.OsActionMessage = L("✅ OptiScaler installed!");
                card.OsStatus = GameStatus.Installed;
                card.NotifyAll();
                card.FadeMessage(m => card.OsActionMessage = m, card.OsActionMessage);

                // Clear the DLSS skip cache for this game — OptiScaler just deployed nvngx_dlss.dll
                // and/or Streamline, so the next Refresh must scan it rather than skipping it.
                _dlssStreamlineService.RecordDlssFound(card.GameName);

                // ── Post-install: Deploy Streamline and DLSS Enabler if pre-enabled ──
                if (OsVariants.IsOs10(osVariant) && !string.IsNullOrEmpty(card.InstallPath))
                {
                    if (ViewModel.GetOsDeployStreamline(card.GameName, card.Source ?? ""))
                    {
                        try
                        {
                            // Deploy directly to the correct version — no swap needed, no .original backups
                            var selectedSlVersion = ViewModel.GetOsStreamlineVersion(card.GameName, card.Source ?? "");
                            _optiScalerService.DeployStreamlineToGame(card.InstallPath, selectedSlVersion);
                        }
                        catch (Exception ex) { CrashReporter.Log($"[InstallEventHandler] Streamline post-install deploy failed — {ex.Message}"); }
                    }
                    if (ViewModel.GetOsDeployDlssEnabler(card.GameName, card.Source ?? ""))
                    {
                        try
                        {
                            var dlssEnablerService = App.Services.GetRequiredService<DlssEnablerService>();
                            var optiScalerDir = Path.Combine(card.InstallPath, "OptiScaler");
                            _ = dlssEnablerService.InstallAsync(optiScalerDir);
                        }
                        catch (Exception ex) { CrashReporter.Log($"[InstallEventHandler] DLSS Enabler post-install deploy failed — {ex.Message}"); }
                    }

                    // Apply persisted FG settings to the newly deployed OptiScaler.ini
                    var fgInput2 = ViewModel.GetOsFgInput(card.GameName, card.Source ?? "");
                    var fgOutput2 = ViewModel.GetOsFgOutput(card.GameName, card.Source ?? "");
                    var fgNvngx2 = ViewModel.GetOsFgNvngxReplacement(card.GameName, card.Source ?? "");
                    if (fgInput2 != "auto" || fgOutput2 != "auto")
                        OptiScalerService.ApplyFgSettings(card.InstallPath, fgInput2, fgOutput2, fgNvngx2);
                }

                // The saved ini the game uses, then edits made in the cog's All Settings view,
                // survive a reinstall / version switch
                if (osRecord != null && !string.IsNullOrEmpty(card.InstallPath))
                {
                    var profile = ViewModel.GetOsIniProfile(card.GameName, card.Source ?? "");
                    if (OsIniLibrary.Exists(profile))
                        OsIniLibrary.Deploy(profile!, card.InstallPath, ViewModel.Settings.OsHotkey);
                    OsIniEditor.ApplySaved(card.InstallPath, ViewModel.GetOsIniEdits(card.GameName, card.Source ?? ""));
                }
            }
            catch (Exception ex)
            {
                card.OsActionMessage = L("❌ Install failed: {0}", ex.Message);
            }
            finally
            {
                card.OsIsInstalling = false;
                // Update installed version from the record — shows the actual build date rather than latest staged
                if (osRecord != null && osVariant == "Nightly" && !string.IsNullOrEmpty(osRecord.OsNightlyBuild))
                    card.OsInstalledVersion = osRecord.OsNightlyBuild;
                _window.DispatcherQueue?.TryEnqueue(() =>
                {
                    card.NotifyAll();
                    _window.PopulateDetailPanel(card);
                });
            }
        }
        catch (Exception unhandledEx)
        {
            CrashReporter.Log($"[InstallEventHandler.InstallOptiScalerAsync] Unhandled error — {unhandledEx.Message}\n{unhandledEx.StackTrace}");
        }
    }

    public void UninstallOsButton_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not GameCardViewModel card) return;
        UninstallOptiScaler(card);
    }

    public void UninstallOptiScaler(GameCardViewModel card)
    {
        try
        {
            if (!_optiScalerService.Uninstall(card, out var leftBehind))
            {
                // Still installed: the game's OptiScaler settings and the plugin set aside for it stay
                card.OsActionMessage = L("❌ Uninstall failed: {0}", L("Couldn't remove {0} (is the game running?). Nothing was changed.", "OptiScaler"));
                _window.DispatcherQueue?.TryEnqueue(() =>
                {
                    card.NotifyAll();
                    _window.PopulateDetailPanel(card);
                });
                return;
            }
            UnityBridgeService.ForgetKept(card.InstallPath); // removed by the user, not a version change

            // ── Restore standard REFramework if pd-upscaler was swapped in ──
            if (ViewModel.Manifest?.PdUpscalerGames != null
                && ViewModel.Manifest.PdUpscalerGames.ContainsKey(card.GameName))
            {
                _reFrameworkService.RestoreStandardREFramework(
                    card.GameName, card.InstallPath);
                // Restore the version display to the standard REFramework version
                if (card.RefRecord != null)
                    card.RefInstalledVersion = card.RefRecord.InstalledVersion;
                card.NotifyAll();
            }

            // Clear all per-game OptiScaler cog settings so they reset to defaults on next open
            try
            {
                var gn = card.GameName; var st = card.Source ?? "";
                // Remove Engine.ini keys written by cog settings (UE games)
                if (!string.IsNullOrEmpty(card.InstallPath))
                {
                    if (ViewModel.GetOsDilatedMotionVectorsOff(gn, st))
                        try { AuxInstallService.RemoveEngineIniCustomKeys(card.InstallPath, new[] { "r.NGX.DLSS.DilateMotionVectors", "r.Streamline.DilateMotionVectors" }, card.EngineIniProjectOverride, gn, card.Source); } catch (Exception ex) { CrashReporter.Log($"[InstallEventHandler.UninstallOptiScaler] Failed to remove DilateMotionVectors Engine.ini keys — {ex.Message}"); }
                    var fsrFix = ViewModel.GetOsFsrCrashFix(gn, st);
                    if (!string.IsNullOrEmpty(fsrFix) && fsrFix != "None")
                        try { AuxInstallService.RemoveEngineIniCustomKeys(card.InstallPath, new[] { "r.FidelityFX.FSR2.UseNativeDX12", "r.FidelityFX.FSR3.UseNativeDX12", "r.FidelityFX.FSR3.UseRHI" }, card.EngineIniProjectOverride, gn, card.Source); } catch (Exception ex) { CrashReporter.Log($"[InstallEventHandler.UninstallOptiScaler] Failed to remove FSR crash-fix Engine.ini keys — {ex.Message}"); }
                    if (ViewModel.GetOsFsrFgSwapchain(gn, st))
                        try { AuxInstallService.RemoveEngineIniCustomKeys(card.InstallPath, new[] { "r.FidelityFX.FI.OverrideSwapChainDX12" }, card.EngineIniProjectOverride, gn, card.Source); } catch (Exception ex) { CrashReporter.Log($"[InstallEventHandler.UninstallOptiScaler] Failed to remove FSR FG swapchain Engine.ini keys — {ex.Message}"); }
                    if (ViewModel.GetOsUpscalerPlugin(gn, st))
                        try { AuxInstallService.RemoveEngineIniCustomKeys(card.InstallPath, new[] { "r.AntiAliasingMethod", "r.TemporalAA.Upscaler" }, card.EngineIniProjectOverride, gn, card.Source); } catch (Exception ex) { CrashReporter.Log($"[InstallEventHandler.UninstallOptiScaler] Failed to remove upscaler plugin Engine.ini keys — {ex.Message}"); }
                }
                // Clear persisted per-game settings
                ViewModel.SetOsDeployStreamline(gn, false, st);
                ViewModel.SetOsDeployDlssEnabler(gn, false, st);
                ViewModel.SetOsFgInput(gn, null, st);
                ViewModel.SetOsIniEdits(gn, null, st);
                ViewModel.SetOsIniProfile(gn, null, st);
                ViewModel.SetOsFgOutput(gn, null, st);
                ViewModel.SetOsFgNvngxReplacement(gn, null, st);
                ViewModel.SetOsDilatedMotionVectorsOff(gn, false, st);
                ViewModel.SetOsFsrCrashFix(gn, null, st);
                ViewModel.SetOsFsrFgSwapchain(gn, false, st);
                ViewModel.SetOsUpscalerPlugin(gn, false, st);
                ViewModel.SetOsStreamlineVersion(gn, null, st);
            }
            catch (Exception cleanEx) { CrashReporter.Log($"[InstallEventHandler.UninstallOptiScaler] Settings cleanup failed — {cleanEx.Message}"); }

            card.OsActionMessage = leftBehind.Count > 0
                ? L("OptiScaler removed, but {0} is in use and is still in the game folder. Close the game and any program using it, then install OptiScaler and remove it again to finish.", string.Join(", ", leftBehind))
                : L("✖ OptiScaler removed.");
            card.OsStatus = GameStatus.Available;
            card.NotifyAll();
            card.FadeMessage(m => card.OsActionMessage = m, card.OsActionMessage, leftBehind.Count > 0 ? 15000 : 4000);
        }
        catch (Exception ex)
        {
            card.OsActionMessage = L("❌ Uninstall failed: {0}", ex.Message);
        }

        _window.DispatcherQueue?.TryEnqueue(() =>
        {
            card.NotifyAll();
            _window.PopulateDetailPanel(card);
        });
    }

    public async void InstallRefButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var card = (sender as FrameworkElement)?.Tag as GameCardViewModel;
            if (card == null) return;
            if (!await EnsureGameFolderAsync(card, sender)) return;
            await ViewModel.InstallREFrameworkCommand.ExecuteAsync(card);
        }
        catch (Exception unhandledEx)
        {
            CrashReporter.Log($"[InstallEventHandler.InstallRefButton_Click] Unhandled error — {unhandledEx.Message}\n{unhandledEx.StackTrace}");
        }
    }

    public void UninstallRefButton_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is GameCardViewModel card)
            ViewModel.UninstallREFrameworkCommand.Execute(card);
    }

    public async void InstallLumaButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var card = (sender as FrameworkElement)?.Tag as GameCardViewModel;
            if (card == null) return;
            // Discord-only Luma mods just open Discord — no files are written yet
            if (card.LumaIsDiscordOnly)
            {
                await ViewModel.InstallLumaAsync(card);
                return;
            }
            if (!await _window.ConfirmVacAsync(card, (sender as FrameworkElement)?.XamlRoot)) return;

            // Warn when installing Luma alongside an already-installed RenoDX mod
            if (card.IsRdxInstalled && !ViewModel.Settings.LumaRenodxCombinedWarningDismissed)
            {
                if (!await ShowLumaRenodxCombinedWarning(sender)) return;
            }

            await ViewModel.InstallLumaAsync(card);
        }
        catch (Exception unhandledEx)
        {
            CrashReporter.Log($"[InstallEventHandler.InstallLumaButton_Click] Unhandled error — {unhandledEx.Message}\n{unhandledEx.StackTrace}");
        }
    }

    public void UninstallLumaButton_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is GameCardViewModel card)
            ViewModel.UninstallLumaCommand.Execute(card);
    }

    public async void ChooseShadersButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var result = await ShaderPopupHelper.ShowAsync(
                _window.Content.XamlRoot,
                _shaderPackService,
                ViewModel.Settings.SelectedShaderPacks,
                ShaderPopupHelper.PopupContext.Global);

            if (result != null)
            {
                ViewModel.Settings.SelectedShaderPacks = result;
                ViewModel.SaveSettingsPublic();
                ViewModel.DeployAllShaders();
            }
        }
        catch (Exception unhandledEx)
        {
            CrashReporter.Log($"[InstallEventHandler.ChooseShadersButton_Click] Unhandled error — {unhandledEx.Message}\n{unhandledEx.StackTrace}");
        }
    }

    public void LumaToggle_Click(object sender, RoutedEventArgs e)
    {
        if (_window.DetailPanelBuilderInstance.CurrentDetailCard != null)
        {
            var card = _window.DetailPanelBuilderInstance.CurrentDetailCard;
            ViewModel.ToggleLumaMode(card);
            // Rebuild detail panel to update author badges
            _window.PopulateDetailPanel(card);
            _window.BuildOverridesPanel(card);
        }
    }

    // ── Helpers ───────────────────────────────────────────────────────────────────

    private static GameCardViewModel? GetCardFromSender(object sender) => sender switch
    {
        Button btn          when btn.Tag  is GameCardViewModel c => c,
        MenuFlyoutItem item when item.Tag is GameCardViewModel c => c,
        _ => null
    };

    /// <summary>Looks up a SolidColorBrush from the merged theme resource dictionaries.</summary>
    private static SolidColorBrush Brush(string key) =>
        (SolidColorBrush)Application.Current.Resources[key];

    /// <summary>
    /// Shows the "Installing both RenoDX and Luma" compatibility warning dialog.
    /// Returns true if the user chose to continue, false if cancelled.
    /// Persists dismissal if the user checks "Don't show again".
    /// </summary>
    private async Task<bool> ShowLumaRenodxCombinedWarning(object sender)
    {
        var xamlRoot = (sender as FrameworkElement)?.XamlRoot ?? _window.Content.XamlRoot;
        if (xamlRoot == null) return true;

        var dontShowCheck = new CheckBox
        {
            Content = L("Don't show this again"),
            FontSize = 12,
            Margin = new Thickness(0, 12, 0, 0),
        };

        var messageText = new TextBlock
        {
            Text = L("Heads up — you're installing both RenoDX and Luma on this game.\n\n" +
                   "There's no guarantee they'll work well together. If you're using RenoDX for HDR and just want Luma for DLAA, make sure to disable HDR in the Luma mod settings to avoid conflicts.\n\n" +
                   "If something doesn't look right, uninstalling one of them is the first thing to try. We can't offer support for issues that come from running both together."),
            TextWrapping = TextWrapping.Wrap,
            FontSize = 13,
            LineHeight = 22,
            Foreground = Brush(ResourceKeys.TextPrimaryBrush),
        };

        var content = new StackPanel { Spacing = 4 };
        content.Children.Add(messageText);
        content.Children.Add(dontShowCheck);

        var dialog = new ContentDialog
        {
            Title = L("Installing both RenoDX and Luma"),
            Content = content,
            PrimaryButtonText = L("Continue"),
            CloseButtonText = L("Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = xamlRoot,
            RequestedTheme = ElementTheme.Dark,
        };

        var result = await DialogService.ShowSafeAsync(dialog);

        if (dontShowCheck.IsChecked == true)
        {
            ViewModel.Settings.LumaRenodxCombinedWarningDismissed = true;
            ViewModel.SaveSettingsPublic();
        }

        return result == ContentDialogResult.Primary;
    }
}
