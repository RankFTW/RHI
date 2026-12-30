// MainWindow.Events.Install.cs — Update All, DXVK, DOF Fix, engine badge, game launch, and scroll restore handlers.

using System.Diagnostics;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    // ── Update All handlers ──────────────────────────────────────────────────

    private async void UpdateAllButton_Click(object sender, RoutedEventArgs e)
    {
        if (WaitsForSafeMode()) return;
        try
        {
            // Build the progress dialog
            var statusText = new TextBlock
            {
                Text = L("Preparing..."),
                FontSize = 12,
                Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush),
                TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap,
            };
            var progressBar = new ProgressBar
            {
                IsIndeterminate = true,
                Height = 3,
                CornerRadius = new CornerRadius(2),
                Margin = new Thickness(0, 8, 0, 0),
            };
            var panel = new StackPanel { Spacing = 4 };
            panel.Children.Add(statusText);
            panel.Children.Add(progressBar);

            var dialog = new ContentDialog
            {
                Title = L("Updating All Components"),
                Content = panel,
                XamlRoot = Content.XamlRoot,
                RequestedTheme = ElementTheme.Dark,
            };

            await using var progressSession = await DialogService.ShowProgressAsync(dialog);
            if (progressSession == null) return;

            try
            {
                if (!ViewModel.Settings.GlobalSkipRsUpdates)
                {
                    statusText.Text = L("Updating ReShade...");
                    await ViewModel.UpdateAllReShadeAsync();
                }
                if (!ViewModel.Settings.GlobalSkipRdxUpdates)
                {
                    statusText.Text = L("Updating RenoDX...");
                    await ViewModel.UpdateAllRenoDxAsync();
                }
                if (!ViewModel.Settings.GlobalSkipUlUpdates)
                {
                    statusText.Text = L("Updating ReLimiter...");
                    await ViewModel.UpdateAllUlAsync();
                }
                if (!ViewModel.Settings.GlobalSkipDcUpdates)
                {
                    statusText.Text = L("Updating Display Commander...");
                    await ViewModel.UpdateAllDcAsync();
                }
                if (!ViewModel.Settings.GlobalSkipOsUpdates)
                {
                    statusText.Text = L("Updating OptiScaler...");
                    await ViewModel.UpdateAllOsAsync();
                }
                if (!ViewModel.Settings.GlobalSkipRefUpdates)
                {
                    statusText.Text = L("Updating RE Framework...");
                    await ViewModel.UpdateAllRefAsync();
                }
                statusText.Text = L("Updating Gyro4All...");
                await ViewModel.UpdateAllGyro4AllAsync();
                if (!ViewModel.Settings.GlobalSkipDxvkUpdates)
                {
                    statusText.Text = L("Updating DXVK...");
                    await ViewModel.UpdateAllDxvkAsync();
                }
                if (!ViewModel.Settings.GlobalSkipLumaUpdates)
                {
                    statusText.Text = L("Updating Luma...");
                    await ViewModel.UpdateAllLumaAsync();
                }
                statusText.Text = L("Updating DOF Fix...");
                await ViewModel.UpdateAllDofFixAsync();
            }
            catch (Exception ex)
            {
                _crashReporter.Log($"[MainWindow.UpdateAllButton_Click] Error during Update All — {ex.Message}");
            }

            // Close the dialog
            await progressSession.DisposeAsync();
            await FlushDispatcherAsync(); // the last status changes are still queued
            ViewModel.NotifyUpdateButtonChanged();
            await ShowUpdatesLeftAsync();
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.UpdateAllButton_Click] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    /// <summary>After Update All: which updates weren't installed, and why when the component says so.</summary>
    private async Task ShowUpdatesLeftAsync()
    {
        var left = ViewModel.UpdateAllItems().ToList();
        if (left.Count == 0) return;
        foreach (var i in left)
            _crashReporter.Log($"[MainWindow.UpdateAllButton_Click] Not updated: {i.Card.GameName} — {i.Component} ({i.Message})");

        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(new TextBlock
        {
            Text = L("To try one again, select the game and use the component's own button."),
            FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush),
        });
        foreach (var i in left.OrderBy(i => i.Card.GameName, StringComparer.OrdinalIgnoreCase))
        {
            var row = new StackPanel { Spacing = 1 };
            row.Children.Add(new TextBlock
            {
                Text = $"{i.Card.GameName}: {i.Component}", FontSize = 13, TextWrapping = TextWrapping.Wrap,
                Foreground = UIFactory.Brush(ResourceKeys.TextPrimaryBrush),
            });
            if (!string.IsNullOrWhiteSpace(i.Message))
                row.Children.Add(new TextBlock
                {
                    Text = i.Message, FontSize = 12, TextWrapping = TextWrapping.Wrap,
                    Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush),
                });
            panel.Children.Add(row);
        }
        await DialogService.ShowSafeAsync(new ContentDialog
        {
            Title = L("Some updates weren't installed"),
            Content = new ScrollViewer { Content = panel, MaxHeight = 420 },
            CloseButtonText = L("Close"),
            XamlRoot = Content.XamlRoot,
            RequestedTheme = ElementTheme.Dark,
        });
    }

    internal void InstallUlButton_Click(object sender, RoutedEventArgs e)
        => _installEventHandler.InstallUlButton_Click(sender, e);

    internal void UninstallUlButton_Click(object sender, RoutedEventArgs e)
        => _installEventHandler.UninstallUlButton_Click(sender, e);

    internal void InstallDcButton_Click(object sender, RoutedEventArgs e)
        => _installEventHandler.InstallDcButton_Click(sender, e);

    internal void UninstallDcButton_Click(object sender, RoutedEventArgs e)
        => _installEventHandler.UninstallDcButton_Click(sender, e);

    internal void InstallOsButton_Click(object sender, RoutedEventArgs e)
        => _installEventHandler.InstallOsButton_Click(sender, e);

    internal void UninstallOsButton_Click(object sender, RoutedEventArgs e)
        => _installEventHandler.UninstallOsButton_Click(sender, e);

    internal void OsCogButton_ClickInternal(object sender, RoutedEventArgs e)
        => OsCogButton_Click(sender, e);

    internal void InstallRefButton_Click(object sender, RoutedEventArgs e)
        => _installEventHandler.InstallRefButton_Click(sender, e);

    internal void UninstallRefButton_Click(object sender, RoutedEventArgs e)
        => _installEventHandler.UninstallRefButton_Click(sender, e);

    // ── DXVK event handlers ──────────────────────────────────────────────────

    internal Task<bool> ConfirmVacAsync(GameCardViewModel card, XamlRoot? xamlRoot = null)
        => _detailPanelBuilder.ConfirmVacAsync(card, xamlRoot ?? Content?.XamlRoot);

    internal async void InstallDxvkButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is not FrameworkElement { Tag: GameCardViewModel card }) return;
            if (card.DxvkIsInstalling) return;
            if (!await ConfirmVacAsync(card, (sender as FrameworkElement)?.XamlRoot)) return;
            if (card.DxvkStatus == GameStatus.UpdateAvailable)
                await ViewModel.UpdateDxvkAsync(card);
            else if (card.DxvkStatus == GameStatus.Installed)
                await ViewModel.InstallDxvkAsync(card, Content.XamlRoot); // reinstall
            else
                await ViewModel.InstallDxvkAsync(card, Content.XamlRoot);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.InstallDxvkButton_Click] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    internal void UninstallDxvkButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: GameCardViewModel card }) return;
        ViewModel.UninstallDxvk(card);
    }

    internal async void DxvkInfoButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is not FrameworkElement { Tag: GameCardViewModel card }) return;

            // Build DXVK info content with game-specific notes from manifest
            var content = L("DXVK translates DirectX 8/9/10/11 API calls into Vulkan.\n\n"
                + "Benefits:\n"
                + "• Enables ReShade compute shaders on older DX games\n"
                + "• May improve performance and reduce shader stutter\n"
                + "• Enables HDR output via dxvk.conf\n"
                + "• Borderless fullscreen recommended over exclusive fullscreen\n\n"
                + "⚠ Anti-cheat games may ban players using DXVK.\n"
                + "⚠ Game overlays (Steam, NVIDIA, RTSS) may conflict.");

            // Append game-specific notes from manifest
            var manifest = ViewModel.Manifest;
            if (manifest?.DxvkGameNotes != null
                && manifest.DxvkGameNotes.TryGetValue(card.GameName, out var noteEntry)
                && !string.IsNullOrWhiteSpace(noteEntry.Notes))
            {
                content += "\n\n" + L("── Game Notes ──") + "\n" + noteEntry.Notes;
            }

            var dialog = new ContentDialog
            {
                Title = L("ℹ DXVK Info"),
                Content = new TextBlock
                {
                    Text = content,
                    TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap,
                    FontSize = 13,
                    Foreground = UIFactory.Brush(ResourceKeys.TextPrimaryBrush),
                },
                CloseButtonText = L("OK"),
                XamlRoot = Content.XamlRoot,
                RequestedTheme = ElementTheme.Dark,
            };
            await DialogService.ShowSafeAsync(dialog);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.DxvkInfoButton_Click] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    private void DxvkVariantCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        => _settingsHandler.DxvkVariantCombo_SelectionChanged(sender, e);

    private void ReShadeChannelCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        => _settingsHandler.ReShadeChannelCombo_SelectionChanged(sender, e);

    private async void DetailUlStatus_PointerPressed(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        try
        {
            var card = ViewModel.SelectedGame;
            if (card == null) return;

            if (card.UlStatus == Models.GameStatus.UpdateAvailable && ViewModel.LatestUlReleasePageUrl != null)
                await Windows.System.Launcher.LaunchUriAsync(new Uri(ViewModel.LatestUlReleasePageUrl));
            else if (card.UlStatus == Models.GameStatus.Installed || card.UlStatus == Models.GameStatus.UpdateAvailable)
                await Windows.System.Launcher.LaunchUriAsync(
                    new Uri("https://github.com/RankFTW/ReLimiter?tab=readme-ov-file#relimiter--comprehensive-feature-guide"));
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.DetailUlStatus_PointerPressed] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    private async void DetailDcStatus_PointerPressed(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        try
        {
            var card = ViewModel.SelectedGame;
            if (card == null) return;

            if (card.IsDcInstalled)
                await Windows.System.Launcher.LaunchUriAsync(
                    new Uri("https://github.com/pmnoxx/display-commander/releases/tag/latest_build"));
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.DetailDcStatus_PointerPressed] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    private async void DetailLumaStatus_PointerPressed(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        try
        {
            var card = ViewModel.SelectedGame;
            if (card == null) return;

            if (card.IsLumaInstalled)
                await Windows.System.Launcher.LaunchUriAsync(
                    new Uri($"https://github.com/{Services.LumaSource.Repo}/releases"));
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.DetailLumaStatus_PointerPressed] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    internal async void DetailDxvkStatus_PointerPressed(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        try
        {
            var card = ViewModel.SelectedGame;
            if (card == null || !card.IsDxvkInstalled) return;

            var variant = ViewModel.ResolveDxvkVariant(card.GameName, card.Source ?? "");
            var url = variant switch
            {
                Models.DxvkVariant.LiliumHdr => "https://github.com/EndlesslyFlowering/dxvk/releases",
                Models.DxvkVariant.Stable => "https://github.com/doitsujin/dxvk/releases",
                _ => "https://github.com/doitsujin/dxvk/releases", // Development doesn't have a stable release page
            };
            await Windows.System.Launcher.LaunchUriAsync(new Uri(url));
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.DetailDxvkStatus_PointerPressed] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    // ── DOF Fix event handlers ───────────────────────────────────────────────

    private async void InstallDofFixButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: GameCardViewModel card }) return;
        await InstallDofFixAsync(card);
    }

    /// <summary>The DOF Fix install behind the button; awaitable for the backup restore (MainWindow.Restore.cs).</summary>
    /// <param name="confirmVac">False when the caller already settled the VAC warning (control pipe).</param>
    internal async Task InstallDofFixAsync(GameCardViewModel card, bool confirmVac = true)
    {
        try
        {
            if (card.DofFixIsInstalling || string.IsNullOrEmpty(card.InstallPath)) return;
            if (confirmVac && !await ConfirmVacAsync(card)) return;

            // Auto-install ReShade (and RE Framework on RE Engine games) if missing
            if (!await ViewModel.EnsureReShadePrerequisiteAsync(card, m => card.DofFixActionMessage = m)) return;

            card.DofFixIsInstalling = true;
            card.DofFixActionMessage = L("Installing DOF Fix...");
            card.DofFixProgress = 0;
            try
            {
                var progress = new Progress<(string msg, double pct)>(p =>
                {
                    card.DofFixActionMessage = p.msg;
                    card.DofFixProgress = p.pct;
                });
                var deployed = await _dofFixService.InstallAsync(card.InstallPath, progress, update: card.DofFixStatus == Models.GameStatus.UpdateAvailable);
                if (deployed.Success)
                {
                    card.DofFixInstalledVersion = deployed.Version;
                    card.DofFixStatus = Models.GameStatus.Installed;
                    ViewModel.SaveLibraryPublic();
                    card.DofFixActionMessage = L("✅ DOF Fix installed!");
                    card.NotifyAll();
                    card.FadeMessage(m => card.DofFixActionMessage = m, card.DofFixActionMessage);
                }
                else
                {
                    card.DofFixActionMessage = L("❌ Install failed");
                }
            }
            catch (Exception ex)
            {
                card.DofFixActionMessage = $"❌ {ex.Message}";
            }
            finally
            {
                card.DofFixIsInstalling = false;
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.InstallDofFixAsync] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    private void UninstallDofFixButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: GameCardViewModel card }) return;
        if (string.IsNullOrEmpty(card.InstallPath)) return;

        var success = _dofFixService.Uninstall(card.InstallPath);
        if (success)
        {
            card.DofFixStatus = Models.GameStatus.NotInstalled;
            card.DofFixInstalledVersion = null;
            card.DofFixActionMessage = L("✖ DOF Fix removed.");
            card.NotifyAll();
            card.FadeMessage(m => card.DofFixActionMessage = m, card.DofFixActionMessage);
        }
        else
        {
            card.DofFixActionMessage = L("❌ Uninstall failed");
        }
    }

    private async void DofFixInfoButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is not FrameworkElement { Tag: GameCardViewModel card }) return;

            var notes = _dofFixService.ReleaseNotes;
            if (string.IsNullOrEmpty(notes))
            {
                await _dofFixService.CheckForUpdateAsync();
                notes = _dofFixService.ReleaseNotes;
            }

            var dialog = new ContentDialog
            {
                Title = L("UE DOF Fix — Release Notes"),
                Content = new ScrollViewer
                {
                    Content = new TextBlock
                    {
                        Text = notes ?? L("No release notes available."),
                        TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap,
                        IsTextSelectionEnabled = true,
                    },
                    MaxHeight = 400,
                },
                CloseButtonText = L("OK"),
                XamlRoot = Content.XamlRoot,
                RequestedTheme = ElementTheme.Dark,
            };
            await DialogService.ShowSafeAsync(dialog);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.DofFixInfoButton_Click] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    private async void DofFixCogButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var cog = new CogDialog("DOF Fix", Content.XamlRoot);
            cog.AddEmpty();
            await cog.ShowAsync();
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.DofFixCogButton_Click] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    private async void DetailDofFixStatus_PointerPressed(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        try
        {
            var card = ViewModel.SelectedGame;
            if (card == null || !card.IsDofFixInstalled) return;

            var version = card.DofFixInstalledVersion;
            if (!string.IsNullOrEmpty(version))
            {
                var url = _dofFixService.GetReleaseUrl(version);
                await Windows.System.Launcher.LaunchUriAsync(new Uri(url));
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.DetailDofFixStatus_PointerPressed] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    private async void DetailRsStatus_PointerPressed(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        try
        {
            // Clickable whenever the status is underlined (installed, update available, or Vulkan layer in use)
            if (sender is TextBlock tb && tb.TextDecorations == Windows.UI.Text.TextDecorations.Underline)
                await Windows.System.Launcher.LaunchUriAsync(new Uri("https://reshade.me"));
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.DetailRsStatus_PointerPressed] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    private async void DetailRefStatus_PointerPressed(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        try
        {
            if (ViewModel.SelectedGame?.IsRefInstalled == true)
                await Windows.System.Launcher.LaunchUriAsync(new Uri("https://github.com/praydog/REFramework-nightly/releases"));
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.DetailRefStatus_PointerPressed] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    private async void DetailRdxStatus_PointerPressed(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        try
        {
            var card = ViewModel.SelectedGame;
            if (card?.IsRdxInstalled == true)
            {
                string url;
                if (!string.IsNullOrEmpty(card.NameUrl))
                    url = card.NameUrl;
                else if (card.UseUeExtended)
                    url = "https://github.com/marat569/renodx/commits/main/src/games/ue-extended";
                else
                    url = "https://github.com/clshortfuse/renodx/wiki/Mods";
                await DiscordLinkHelper.OpenAsync(url);
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.DetailRdxStatus_PointerPressed] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    private void LumaToggle_Click(object sender, RoutedEventArgs e)
        => _installEventHandler.LumaToggle_Click(sender, e);

    // ── Shared cursor handlers for clickable link text ────────────────────────────
    // Created on first use (UI thread), not in MainWindow's static initializer: see PadFocusBrush.
    private static Microsoft.UI.Input.InputCursor? _handCursorCache, _arrowCursorCache;
    private static Microsoft.UI.Input.InputCursor _handCursor =>
        _handCursorCache ??= Microsoft.UI.Input.InputSystemCursor.Create(Microsoft.UI.Input.InputSystemCursorShape.Hand);
    private static Microsoft.UI.Input.InputCursor _arrowCursor =>
        _arrowCursorCache ??= Microsoft.UI.Input.InputSystemCursor.Create(Microsoft.UI.Input.InputSystemCursorShape.Arrow);

    internal void LinkText_PointerEntered(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (sender is TextBlock tb && tb.TextDecorations == Windows.UI.Text.TextDecorations.Underline)
        {
            var prop = DetailPanelBuilder.CursorProp;
            prop?.SetValue(tb, _handCursor);
        }
    }

    internal void LinkText_PointerExited(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (sender is FrameworkElement fe)
        {
            var prop = DetailPanelBuilder.CursorProp;
            prop?.SetValue(fe, _arrowCursor);
        }
    }

    // ── Engine badge click (toggle UE5 DOF Fix eligibility) ─────────────────

    private async void EngineBadge_PointerPressed(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        try
        {
            if (sender is not FrameworkElement { Tag: GameCardViewModel card }) return;

            // Games force-enabled via manifest cannot be toggled off
            if (_dofFixService.IsForceEligible(card.GameName))
                return;

            // Games with a specific engine version (from manifest or auto-detection) cannot be toggled.
            // The badge toggle is only for games with vague "Unreal Engine" (no version suffix).
            if (card.EngineHint != null && card.EngineHint != "Unreal Engine"
                && card.EngineHint != "Unreal Engine 5"
                && System.Text.RegularExpressions.Regex.IsMatch(card.EngineHint, @"Unreal Engine \d"))
                return;

            // Show first-time warning dialog
            if (!ViewModel.Settings.EngineBadgeWarningDismissed)
            {
                var dontShowCheck = new CheckBox
                {
                    Content = L("Don't show this again"),
                    FontSize = 12,
                    Margin = new Thickness(0, 8, 0, 0),
                };
                var panel = new StackPanel { Spacing = 8 };
                panel.Children.Add(new TextBlock
                {
                    Text = L("This toggles the engine version to Unreal Engine 5.0–5.6, making this game eligible for the DOF Fix addon.\n\nUse this when RHI cannot detect the UE version automatically (e.g. Game Pass games)."),
                    TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap,
                    FontSize = 12,
                });
                panel.Children.Add(dontShowCheck);

                var dialog = new ContentDialog
                {
                    Title = L("Engine Version Override"),
                    Content = panel,
                    PrimaryButtonText = L("Continue"),
                    CloseButtonText = L("Cancel"),
                    XamlRoot = Content.XamlRoot,
                    RequestedTheme = ElementTheme.Dark,
                };
                var result = await DialogService.ShowSafeAsync(dialog);

                if (dontShowCheck.IsChecked == true)
                {
                    ViewModel.Settings.EngineBadgeWarningDismissed = true;
                    ViewModel.SaveSettingsPublic();
                }

                if (result != ContentDialogResult.Primary) return;
            }

            // Toggle between "Unreal Engine" (no DOF Fix) and "Unreal Engine 5" (DOF Fix eligible)
            var current = card.EngineHint ?? "Unreal Engine";
            bool isCurrentlyUe5 = current.Contains("Unreal Engine 5", StringComparison.OrdinalIgnoreCase);
            var next = isCurrentlyUe5 ? "Unreal Engine" : "Unreal Engine 5";

            // Store or remove override
            if (next == "Unreal Engine")
            {
                _gameNameService.EngineVersionOverrides.Remove(card.GameName);

                // Uninstall DOF Fix addon if it was installed
                if (card.DofFixStatus == GameStatus.Installed && !string.IsNullOrEmpty(card.InstallPath))
                {
                    _dofFixService.Uninstall(card.InstallPath);
                    card.DofFixStatus = GameStatus.NotInstalled;
                    card.DofFixInstalledVersion = null;
                }
            }
            else
                _gameNameService.EngineVersionOverrides[card.GameName] = next;

            // Update card
            card.EngineHint = next;
            card.IsDofFixEligible = _dofFixService.IsGameEligible(next, card.Is32Bit, card.GameName);
            card.NotifyAll();

            // Persist and rebuild panel
            ViewModel.SaveSettingsPublic();
            _detailPanelBuilder?.PopulateDetailPanel(card);
            _detailPanelBuilder?.UpdateDetailComponentRows(card);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.EngineBadge_PointerPressed] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    private void EngineBadge_PointerEntered(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is GameCardViewModel)
        {
            var prop = DetailPanelBuilder.CursorProp;
            prop?.SetValue(fe, _handCursor);
        }
    }

    private void EngineBadge_PointerExited(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (sender is FrameworkElement fe)
        {
            var prop = DetailPanelBuilder.CursorProp;
            prop?.SetValue(fe, _arrowCursor);
        }
    }

    private void InstallLumaButton_Click(object sender, RoutedEventArgs e)
        => _installEventHandler.InstallLumaButton_Click(sender, e);

    private void UninstallLumaButton_Click(object sender, RoutedEventArgs e)
        => _installEventHandler.UninstallLumaButton_Click(sender, e);

    internal void HideButton_Click(object sender, RoutedEventArgs e)
    {
        if (GetCardFromSender(sender) is { } card)
            ViewModel.ToggleHideGameCommand.Execute(card);
    }

    internal async void LaunchGame_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var card = GetCardFromSender(sender) ?? ViewModel.SelectedGame;
            if (card == null) return;
            await LaunchGameAsync(card);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.LaunchGame_Click] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    private async void GameList_DoubleTapped(object sender, Microsoft.UI.Xaml.Input.DoubleTappedRoutedEventArgs e)
    {
        try
        {
            // Spamming Mouse4/Mouse5 over GameList or the Spotlight cover shelf can trigger WinUI's DoubleTapped
            if (LastPointerWasXButton) return;
            if (ViewModel.SelectedGame is { } card)
                await LaunchGameAsync(card);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.GameList_DoubleTapped] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    /// <summary>
    /// Launches the game, resumes it when it's suspended, or brings it to the front when it's running.
    /// Returns the reason when nothing was started (also shown in the status bar when RHI knows why), else null.
    /// </summary>
    internal async Task<string?> LaunchGameAsync(GameCardViewModel card)
    {
        if (card.IsSuspended)
        {
            var resumed = await ResumeGameAsync(card);
            return resumed.Success ? null : string.IsNullOrEmpty(resumed.Error) ? "Could not resume the game." : resumed.Error;
        }
        if (card.IsRunning && await FocusRunningGameAsync(card))
            return null;
        if (!await ConfirmSwitchRunningGameBeforeLaunchAsync(card))
            return L("Cancelled.");
        // Mods still set aside by an earlier safe mode launch come back first
        if (await PutModsBackForLaunchAsync(card) is { } problem)
        {
            ShowStatusBarMessage(problem, TimeSpan.FromSeconds(20));
            return problem;
        }
        string? reason = null;
        bool started = await LaunchGameCoreAsync(card, r =>
        {
            reason = r;
            ShowStatusBarMessage(r, TimeSpan.FromSeconds(20));
        });
        return started ? null : reason ?? L("RHI didn't find a way to start this game. Set its Launch executable in the game settings.");
    }

    /// <summary>
    /// Launches the game; false when nothing was started. <paramref name="onRefused"/> gets the reason when the store
    /// can't take the launch or starting it failed; it isn't called when RHI found no way to start the game.
    /// </summary>
    private async Task<bool> LaunchGameCoreAsync(GameCardViewModel card, Action<string> onRefused, bool safeMode = false)
    {
        LaunchSession? notStarted = null; // the display changes made so far, until the game has been started
        try
        {
            var gameName = card.GameName;

            var launchArgs = _gameNameService.LaunchArgsOverrides
                .TryGetValue(gameName, out var args) ? args : null;
            // Display mode: its launch arguments replace the game's own ("" = none in this mode)
            if (ViewModel.DisplayModeLaunchValue(card, DisplayModeItemKeys.LaunchArgs) is { } modeArgs)
            {
                _crashReporter.Log($"[MainWindow.LaunchGameAsync] Launch arguments from display mode '{ViewModel.ActiveDisplayModeName(card)}': '{modeArgs}'");
                launchArgs = modeArgs.Length > 0 ? modeArgs : null;
            }

            // Resolve the same EXE/store priority before changing the desktop. A rejected local
            // launch must not toggle HDR or resolution, or be recorded as a played game.
            var detected = card.DetectedGame;
            var steamAppId = detected?.SteamAppId;
            bool viaEpic = !string.IsNullOrEmpty(detected?.EpicAppName) && string.IsNullOrEmpty(launchArgs);
            bool viaStore = steamAppId > 0 || viaEpic || !string.IsNullOrEmpty(detected?.XboxAumid);
            string? installPath = card.InstallPath;
            _gameNameService.LaunchExeOverrides.TryGetValue(gameName, out var userExe);
            var manifestExe = ViewModel.Manifest?.LaunchExeOverrides?.GetValueOrDefault(gameName);
            ProcessStartInfo? direct;
            string? localLayer;
            string? localWsi;
            try
            {
                (direct, localLayer, localWsi) = await Task.Run(() =>
                {
                    var installed = safeMode || string.IsNullOrEmpty(installPath)
                        ? null : NrNexusBridgeInstall.LaunchProfile(installPath);
                    var (start, profile) = NrNexusBridgeLaunch.TargetForCard(installPath, userExe, manifestExe, viaStore, launchArgs,
                        installed, installed == null ? null : ViewModel.NexusCardError(card), detected?.InstallPath);
                    string? layer = null;
                    if (profile != null)
                        layer = NrNexusBridgeLaunch.Apply(start, profile, profile.LayerDirectory != null && App.IsRunningAsAdmin(),
                            NrNexusBridgeLaunch.CompatibilityFlags(profile.ExePath), launchArgs);
                    string? wsi = profile?.WsiDirectory is { } dir ? Path.Combine(dir, $"nexus-vulkan-wsi{profile.Bits}.dll") : null;
                    return (start, layer, wsi);
                });
            }
            catch (Exception ex)
            {
                _crashReporter.Log($"[MainWindow.LaunchGameAsync] Launch preflight for '{gameName}' failed: {ex.Message}");
                onRefused(L("Couldn't start {0}. {1}", gameName, ex.Message));
                return false;
            }

            TrackRecentLaunch(gameName);
            GameJournalStore.MarkPlayed(GameKey.FromCard(gameName, card.Source).ToKey());
            _ = Task.Run(GameJournalStore.Save);
            if (ViewModel.Settings.GameSortOrder == "LastPlayed") RefreshGameSortSoon();

            // Saved until the game exits, so a Refresh or restart of RHI still reverts these.
            // Each change is noted before it's made: a launch that fails part-way puts it back (catch below), and a game
            // that closes while this one is being prepared leaves these on and hands on what to go back to.
            var session = new LaunchSession { GameName = gameName, Store = card.Source ?? "", InstallPath = card.InstallPath };
            notStarted = session;
            LaunchSessionStore.Default.Add(session);
            void Note(Action<LaunchSession> change)
            {
                change(session);
                LaunchSessionStore.Default.Update(session.Id, change);
            }
            bool Started(System.Diagnostics.Process? proc)
            {
                notStarted = null;
                MonitorLaunch(proc, session);
                return true;
            }
            // The store runs as administrator and RHI doesn't: the link never reaches it (StoreLinkLauncher.Open = false)
            bool Refused()
            {
                notStarted = null;
                UndoFailedLaunch(session);
                var reason = L("Couldn't start {0}: its store is running as administrator, so RHI can't reach it. Close the store completely or turn on Admin Mode in RHI, then try again.", gameName);
                onRefused(reason);
                return false;
            }

            // ── Display layout (first: HDR can only be turned on once the display is on its own) ──
            bool layoutToggled = false;
            var (layoutValue, layoutSource) = ViewModel.ResolveDisplayLayout(card);
            if (DisplayLayoutService.IsActive(layoutValue))
            {
                ShowStatusBarMessage(L("Switching the display layout..."), TimeSpan.FromSeconds(5));
                var (snap, result) = await Task.Run(() =>
                {
                    var before = DisplayLayoutService.Capture();
                    if (before == null) return (before, new DisplayLayoutResult(false, "couldn't read the current layout"));
                    Note(s => { s.LayoutToggled = true; s.LayoutToRestore = before; });
                    return (before, DisplayLayoutService.Apply(layoutValue!));
                });
                _crashReporter.Log($"[MainWindow.LaunchGameAsync] Display layout '{layoutValue}' ({layoutSource}): was '{snap?.Summary}' → changed={result.Changed}{(result.Error != null ? $", error: {result.Error}" : "")}");
                if (result.Changed && snap != null)
                {
                    layoutToggled = true;
                    await Task.Delay(2000); // let Windows settle before HDR / resolution changes
                }
                else if (snap != null)
                {
                    // Already in this layout because of another game launched from RHI: this game needs it too, so it stays
                    // when that one closes, which then hands on the layout from before (LaunchSessionStore.Finish).
                    session.LayoutToggled = LaunchSessionStore.Default.KeepUnchangedLayout(session.Id, snap, inUse: result.Error == null);
                }
                if (result.Error != null)
                    ShowStatusBarMessage(L("Display layout not changed: {0}", result.Error), TimeSpan.FromSeconds(15));
            }

            // ── HDR Auto-Toggle: resolve whether to enable ──
            var hdrOverride = _gameNameService.HdrToggleOverrides
                .TryGetValue(gameName, out var hov) ? hov : null;
            bool shouldToggleHdr = hdrOverride != null
                ? string.Equals(hdrOverride, "On", StringComparison.OrdinalIgnoreCase)
                : ViewModel.Settings.HdrAutoToggle;
            if (ViewModel.DisplayModeHdrOn(card) is bool modeHdr)
            {
                shouldToggleHdr = modeHdr; // the game's display mode sets HDR
                hdrOverride = $"display mode {ViewModel.ActiveDisplayModeName(card)}";
            }

            bool hdrWasAlreadyOn = false;
            List<uint>? hdrTargets = null;
            if (shouldToggleHdr)
            {
                hdrWasAlreadyOn = HdrToggleService.IsHdrEnabled();
                _crashReporter.Log($"[MainWindow.LaunchGameAsync] HDR toggle: shouldToggle={shouldToggleHdr}, wasAlreadyOn={hdrWasAlreadyOn}, override='{hdrOverride}'");
                // Always attempt to enable — IsHdrEnabled can report false positives on some configs
                hdrTargets = ViewModel.DisplayModeHdrTargets(card) ?? ViewModel.Settings.HdrTargetDisplays;
                var noteTargets = hdrTargets.Count > 0 ? hdrTargets.ToList() : null;
                Note(s => { s.HdrToggled = true; s.HdrTargets = noteTargets; });
                HdrToggleService.EnableHdr(hdrTargets.Count > 0 ? hdrTargets : null);
                if (layoutToggled)
                    _crashReporter.Log($"[MainWindow.LaunchGameAsync] Layout after HDR on: '{await Task.Run(() => DisplayLayoutService.Capture()?.Summary)}'");
            }
            else
            {
                _crashReporter.Log($"[MainWindow.LaunchGameAsync] HDR toggle: disabled for '{gameName}' (override='{hdrOverride}', global={ViewModel.Settings.HdrAutoToggle})");
            }

            // ── Resolution Auto-Toggle (dev-only) ──
            bool shouldToggleRes = false;
            ResolutionToggleService.DisplayResolution? resolutionToRestore = null;
            if (FeatureFlags.ResolutionControl)
            {
                var resOverride = _gameNameService.ResToggleOverrides
                    .TryGetValue(gameName, out var rov) ? rov : null;
                shouldToggleRes = resOverride != null
                    ? string.Equals(resOverride, "On", StringComparison.OrdinalIgnoreCase)
                    : ViewModel.Settings.ResolutionAutoToggle;

                // Display mode: Off, On (Settings target) or its own resolution
                var resolutionTargetKey = ViewModel.Settings.ResolutionTarget;
                if (ViewModel.DisplayModeResolution(card) is { } modeRes)
                {
                    shouldToggleRes = !modeRes.Equals("Off", StringComparison.OrdinalIgnoreCase);
                    if (shouldToggleRes && !modeRes.Equals("On", StringComparison.OrdinalIgnoreCase)) resolutionTargetKey = modeRes;
                    _crashReporter.Log($"[MainWindow.LaunchGameAsync] Resolution from display mode '{ViewModel.ActiveDisplayModeName(card)}': {modeRes}");
                }

                if (shouldToggleRes && !string.IsNullOrEmpty(resolutionTargetKey))
                {
                    var targetRes = ResolutionToggleService.DisplayResolution.Parse(resolutionTargetKey);
                    if (targetRes != null)
                    {
                        resolutionToRestore = ResolutionToggleService.GetCurrentResolution();
                        _crashReporter.Log($"[MainWindow.LaunchGameAsync] Resolution toggle: switching to {targetRes.Label}, was {resolutionToRestore?.Label}");
                        var noteResolution = resolutionToRestore?.Key;
                        Note(s => { s.ResToggled = true; s.ResolutionToRestore = noteResolution; });
                        ResolutionToggleService.SetResolution(targetRes);
                    }
                }
                else if (shouldToggleRes)
                {
                    _crashReporter.Log($"[MainWindow.LaunchGameAsync] Resolution toggle: enabled but no target resolution set — skipping");
                    shouldToggleRes = false;
                }
            }

            // Epic games launched from their exe need the Epic launcher running first
            bool isEpicGame = string.Equals(card.Source, "Epic", StringComparison.OrdinalIgnoreCase)
                || !string.IsNullOrEmpty(card.DetectedGame?.EpicAppName);
            async Task EnsureEpicLauncherAsync()
            {
                if (!isEpicGame || await Task.Run(EpicLauncherHelper.IsRunning)) return;
                ShowStatusBarMessage(L("Starting Epic Games Launcher before launching the game..."), TimeSpan.FromSeconds(30));
                await EpicLauncherHelper.EnsureRunningAsync(LifetimeToken);
            }

            // User and manifest overrides outrank stores. Auto-detection only runs without a store route.
            if (direct != null)
            {
                await EnsureEpicLauncherAsync();
                _crashReporter.Log($"[MainWindow.LaunchGameAsync] Launching '{gameName}' via EXE: {direct.FileName} {launchArgs}");
                var proc = Process.Start(direct);
                if (!direct.UseShellExecute && proc == null)
                    throw new InvalidOperationException(L("Windows did not start the selected game executable."));
                if (proc != null && localLayer != null)
                    CheckNexusLayerAsync(gameName, proc, localLayer, localWsi).SafeFireAndForget("MainWindow.CheckNexusLayer");
                return Started(proc);
            }

            // 3. Steam protocol (use -applaunch when args are set for reliable arg passing)
            if (steamAppId != null && steamAppId > 0)
            {
                if (!string.IsNullOrEmpty(launchArgs))
                {
                    var steamExe = GetSteamExePath();
                    if (steamExe != null)
                    {
                        _crashReporter.Log($"[MainWindow.LaunchGameAsync] Launching '{gameName}' via Steam -applaunch {steamAppId} {launchArgs}");
                        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(steamExe)
                        {
                            Arguments = $"-applaunch {steamAppId} {launchArgs}",
                            UseShellExecute = true,
                        });
                    }
                    else
                    {
                        // Fallback: use URL protocol (args may not pass reliably)
                        var steamUri = $"steam://rungameid/{steamAppId}";
                        _crashReporter.Log($"[MainWindow.LaunchGameAsync] Launching '{gameName}' via Steam URL (args may not apply): {steamUri}");
                        if (!Services.StoreLinkLauncher.Open(steamUri, "MainWindow.LaunchGameAsync")) return Refused();
                    }
                }
                else
                {
                    var steamUri = $"steam://rungameid/{steamAppId}";
                    _crashReporter.Log($"[MainWindow.LaunchGameAsync] Launching '{gameName}' via Steam: {steamUri}");
                    if (!Services.StoreLinkLauncher.Open(steamUri, "MainWindow.LaunchGameAsync")) return Refused();
                }
                return Started(null);
            }

            // 4. Epic Games Store protocol (skip if args set — protocol doesn't support game args)
            if (viaEpic)
            {
                var dg = detected!;
                var epicUri = Services.GameDetectionService.EpicLaunchUri(dg.EpicCatalogNamespace, dg.EpicCatalogItemId, dg.EpicAppName!);
                _crashReporter.Log($"[MainWindow.LaunchGameAsync] Launching '{gameName}' via Epic protocol: {epicUri}");
                if (!Services.StoreLinkLauncher.Open(epicUri, "MainWindow.LaunchGameAsync")) return Refused();
                return Started(null);
            }

            // 5. Xbox / Game Pass — launch via shell:AppsFolder using AUMID
            // Direct exe launch fails for Game Pass games (WindowsApps paths are access-denied
            // and packaged GDK apps require activation through the AUMID, not direct Process.Start)
            if (!string.IsNullOrEmpty(detected?.XboxAumid))
            {
                var uri = $"shell:AppsFolder\\{detected.XboxAumid}";
                _crashReporter.Log($"[MainWindow.LaunchGameAsync] Launching '{gameName}' via Xbox AUMID: {detected.XboxAumid}");
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri) { UseShellExecute = true });
                return Started(null);
            }

            _crashReporter.Log($"[MainWindow.LaunchGameAsync] No launch method found for '{gameName}'");
            notStarted = null;
            UndoFailedLaunch(session);
            return false;
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[MainWindow.LaunchGameAsync] Failed to launch '{card.GameName}' — {ex.Message}");
            if (notStarted == null) return false;
            UndoFailedLaunch(notStarted); // e.g. the game's UAC prompt was cancelled
            onRefused(ex.Message);
            return false;
        }
    }

    private async Task CheckNexusLayerAsync(string gameName, Process proc, string expected, string? wsi)
    {
        var status = NrNexusBridgeLaunch.LayerStatus.Unconfirmed;
        try
        {
            var token = LifetimeToken;
            status = await Task.Run(() => NrNexusBridgeLaunch.ObserveAsync(proc, expected, token, wsi), token);
        }
        catch (OperationCanceledException) when (LifetimeToken.IsCancellationRequested) { return; }
        catch (Exception ex)
        {
            _crashReporter.Log($"[MainWindow.CheckNexusLayer] '{gameName}': {ex.Message}");
        }

        _crashReporter.Log($"[MainWindow.CheckNexusLayer] '{gameName}' expected '{expected}' '{wsi}': {status}");
        if (IsShuttingDown || status == NrNexusBridgeLaunch.LayerStatus.Local) return;
        ShowStatusBarMessage(status == NrNexusBridgeLaunch.LayerStatus.Other
            ? L("{0} loaded a different ReShade Vulkan layer. Check the game's layer settings.", gameName)
            : L("RHI couldn't confirm that {0} loaded its local NR Nexus Vulkan layer. Check the launch executable and ReShade log.", gameName),
            TimeSpan.FromSeconds(20));
    }

    /// <summary>Nothing was started: puts back the display changes made for the launch and drops it.</summary>
    private void UndoFailedLaunch(LaunchSession session)
    {
        if (!session.HdrToggled && !session.ResToggled && !session.LayoutToggled)
        {
            LaunchSessionStore.Default.Remove(session.Id);
            return;
        }
        LaunchSessionStore.Default.Add(session); // only when it couldn't be saved earlier
        RevertLaunchChanges(session, neverStarted: true);
    }

    private void TrackRecentLaunch(string gameName)
    {
        var recent = ViewModel.Settings.RecentLaunches;
        recent.Remove(gameName);
        recent.Insert(0, gameName);
        if (recent.Count > 5) recent.RemoveRange(5, recent.Count - 5);
        ViewModel.Settings.RecentLaunches = recent;
        ViewModel.SaveSettingsPublic();

        TrayIconService.UpdateRecentGames(ViewModel.Settings.RecentGamesMenu ? recent : new List<string>());
        if (ViewModel.Settings.RecentGamesMenu)
        {
            var recentSnapshot = recent.ToList();
            _ = Task.Run(() => TrayIconService.UpdateJumpList(recentSnapshot));
        }
    }

    private static string? GetSteamExePath()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Valve\Steam")
                         ?? Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Valve\Steam");
            var installPath = key?.GetValue("InstallPath") as string;
            if (!string.IsNullOrEmpty(installPath))
            {
                var exe = Path.Combine(installPath, "steam.exe");
                if (File.Exists(exe)) return exe;
            }
        }
        catch (Exception ex) { CrashReporter.Log($"[MainWindow.GetSteamExePath] Failed to read Steam install path from registry — {ex.Message}"); }
        return null;
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        var card = GetCardFromSender(sender);
        if (card == null || string.IsNullOrEmpty(card.InstallPath)) return;
        if (System.IO.Directory.Exists(card.InstallPath))
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(card.InstallPath) { UseShellExecute = true });
    }

    private void OpenAppData_Click(object sender, RoutedEventArgs e)
    {
        var card = GetCardFromSender(sender);
        if (card == null || string.IsNullOrEmpty(card.InstallPath)) return;

        // Open the exact folder where Engine.ini is deployed
        var configDir = AuxInstallService.ResolveEngineIniDir(card.InstallPath, card.EngineIniProjectOverride, card.GameName);
        if (configDir != null && System.IO.Directory.Exists(configDir))
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(configDir) { UseShellExecute = true });
            return;
        }

        // Fallback: open the project root in AppData
        var projectName = card.EngineIniProjectOverride
            ?? AuxInstallService.ResolveUeProjectName(card.InstallPath);

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrEmpty(projectName))
        {
            var appDataDir = System.IO.Path.Combine(localAppData, projectName);
            if (System.IO.Directory.Exists(appDataDir))
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(appDataDir) { UseShellExecute = true });
                return;
            }
        }
    }

    /// <summary>
    /// Management › Remove from RHI. A game you added yourself is deleted from RHI (add it again to undo);
    /// a detected game goes on the Removed games list in Settings › Tools &amp; Maintenance, where it can be restored.
    /// </summary>
    internal async void RemoveManualGame_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var card = GetCardFromSender(sender);
            if (card == null) return;

            {
                string undoNote = card.IsManuallyAdded
                    ? L("You added this game yourself. To get it back, add it again.")
                    : L("It won't come back when RHI scans your games. To undo, use Settings › Tools & Maintenance › Removed games.");
                // Build a list of installed components to show in the dialog
                var installed = new List<string>();
                if (card.RsRecord != null || card.RsStatus == Models.GameStatus.Installed) installed.Add("ReShade");
                if (card.InstalledRecord != null) installed.Add("RenoDX");
                if (card.IsUlInstalled) installed.Add("ReLimiter");
                if (card.IsDcInstalled) installed.Add("Display Commander");
                if (card.LumaRecord != null) installed.Add("Luma");
                if (card.IsRefInstalled) installed.Add("RE Framework");
                if (card.IsOsInstalled) installed.Add("OptiScaler");
                if (card.IsDxvkInstalled) installed.Add("DXVK"); // also with an update waiting

                ContentDialogResult result;
                bool uninstallComponents = false;

                if (installed.Count > 0)
                {
                    var componentList = string.Join(", ", installed);
                    var panel = new StackPanel { Spacing = 8 };
                    panel.Children.Add(new TextBlock
                    {
                        Text = L("Remove {0} from RHI?", card.GameName),
                        FontSize = 13,
                        FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                        Foreground = UIFactory.Brush(ResourceKeys.TextPrimaryBrush),
                    });
                    panel.Children.Add(new TextBlock
                    {
                        Text = undoNote,
                        TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap,
                        FontSize = 12,
                        Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush),
                    });
                    panel.Children.Add(new TextBlock
                    {
                        Text = L("Installed: {0}. If you don't uninstall them, they stay in the game folder and RHI stops updating them.", componentList),
                        TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap,
                        FontSize = 12,
                        Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush),
                    });

                    var uninstallCheck = new CheckBox
                    {
                        Content = L("Also uninstall all RHI-managed components from game folder"),
                        FontSize = 12,
                        IsChecked = false,
                    };
                    panel.Children.Add(uninstallCheck);

                    var dialog = new ContentDialog
                    {
                        Title = L("Remove Game"),
                        Content = panel,
                        PrimaryButtonText = L("Remove"),
                        CloseButtonText = L("Cancel"),
                        XamlRoot = Content.XamlRoot,
                        RequestedTheme = ElementTheme.Dark,
                    };

                    result = await DialogService.ShowSafeAsync(dialog);
                    uninstallComponents = uninstallCheck.IsChecked == true;
                }
                else
                {
                    // No components installed — simple confirm
                    var dialog = new ContentDialog
                    {
                        Title = L("Remove Game"),
                        Content = new TextBlock
                        {
                            Text = L("Remove {0} from RHI?", card.GameName) + "\n\n" + undoNote,
                            FontSize = 12,
                            TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap,
                        },
                        PrimaryButtonText = L("Remove"),
                        CloseButtonText = L("Cancel"),
                        XamlRoot = Content.XamlRoot,
                        RequestedTheme = ElementTheme.Dark,
                    };
                    result = await DialogService.ShowSafeAsync(dialog);
                }

                if (result != ContentDialogResult.Primary) return;

                // Uninstall components if requested
                if (uninstallComponents)
                {
                    await UninstallAllForRemovalAsync(card);
                }

                RemoveCardFromRhi(card);
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.RemoveManualGame_Click] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    /// <summary>Uninstalls every component before a game is removed from RHI (the dialog's tick, and RHI.Cli).</summary>
    private async Task UninstallAllForRemovalAsync(GameCardViewModel card)
    {
        try
        {
            if (card.LumaRecord != null) ViewModel.UninstallLuma(card, restoreReShade: false);
            if (card.IsOsInstalled) _installEventHandler.UninstallOptiScaler(card);
            // Awaited: it can put the game's local ReShade back, which goes further down. No shaders: they would still
            // be copied in the background while ReShade is removed
            if (card.IsDxvkInstalled) await ViewModel.UninstallDxvkAsync(card, deployShaders: false);
            if (card.IsUlInstalled) ViewModel.UninstallUl(card);
            if (card.IsDcInstalled) ViewModel.UninstallDc(card);
            if (card.IsRefInstalled) ViewModel.UninstallREFramework(card);
            if (card.InstalledRecord != null) ViewModel.UninstallMod(card);
            if (card.RsRecord != null) ViewModel.UninstallReShade(card);
            _crashReporter.Log($"[RemoveManualGame] Uninstalled all components for '{card.GameName}'");
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[RemoveManualGame] Component uninstall failed for '{card.GameName}' — {ex.Message}");
        }
    }

    /// <summary>A game you added yourself is deleted from RHI; a detected one goes on the Removed games list.</summary>
    private void RemoveCardFromRhi(GameCardViewModel card)
    {
        if (card.IsManuallyAdded)
            ViewModel.RemoveManualGameCommand.Execute(card);
        else
            ViewModel.RemoveGameFromRhi(card);
    }

    // ── Scroll restore helpers ────────────────────────────────────────────────────

    internal async Task RefreshWithScrollRestore()
    {
        var selected = GameList.SelectedItem as GameCardViewModel;
        SaveSpotlightShelfScroll();

        // The selected game also gets a full rescan (its DLSS state etc.), like Full Refresh but for one game
        await ViewModel.RefreshAsync(selected);

        RestoreScrollAndSelection(selected);

        // If Settings page is visible, refresh the global NVIDIA driver settings
        if (ViewModel.CurrentPage == AppPage.Settings)
            await _settingsHandler.RefreshGlobalNvidiaSettingsAsync();
    }

    private async Task FullRefreshWithScrollRestore()
    {
        var selected = GameList.SelectedItem as GameCardViewModel;
        SaveSpotlightShelfScroll();

        // Show progress dialog
        var progressPanel = new StackPanel { Spacing = 8 };
        var progressRow = new StackPanel { Orientation = Microsoft.UI.Xaml.Controls.Orientation.Horizontal, Spacing = 12 };
        var progressRing = new ProgressRing { IsActive = true, Width = 20, Height = 20 };
        var progressText = new TextBlock { Text = L("Clearing caches..."), FontSize = 13, Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush) };
        progressRow.Children.Add(progressRing);
        progressRow.Children.Add(progressText);
        progressPanel.Children.Add(progressRow);

        var progressDialog = new ContentDialog
        {
            Title = L("Full Refresh"),
            Content = progressPanel,
            XamlRoot = Content.XamlRoot,
            RequestedTheme = ElementTheme.Dark,
        };

        await using var progressSession = await DialogService.ShowProgressAsync(progressDialog);
        if (progressSession == null) return;

        var uiProgress = new Progress<string>(msg => DispatcherQueue?.TryEnqueue(() => progressText.Text = msg));
        await ViewModel.FullRefreshAsync(uiProgress);

        await progressSession.DisposeAsync();
        RestoreScrollAndSelection(selected);
    }

    /// <param name="selected">The card selected before the refresh (its store tells two copies of a game apart).</param>
    private void RestoreScrollAndSelection(GameCardViewModel? selected)
    {
        // Restore game list selection
        if (!string.IsNullOrEmpty(selected?.GameName))
        {
            _pendingReselect = selected.GameName;
            _pendingReselectCard = selected;
            DispatcherQueue.TryEnqueue(TryRestoreSelection);
        }
    }
}
