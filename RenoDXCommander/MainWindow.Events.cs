// MainWindow.Events.cs — Button click handlers and user-initiated event handlers.

using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    // ── Header buttons ────────────────────────────────────────────────────────────

    private void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        if (WaitsForSafeMode()) return;
        if (ShiftHeld())
        {
            _crashReporter.Log("[MainWindow.RefreshButton_Click] User Shift + clicked Refresh");
            _ = AskFullRefreshGameAsync(GameList.SelectedItem as GameCardViewModel);
            return;
        }
        _crashReporter.Log("[MainWindow.RefreshButton_Click] User clicked Refresh");
        // Refresh is a user check: component updates run even in Minimal mode and inside the cooldown
        // (Settings says "component checks only run when you check now, Refresh or Update All")
        ViewModel.ForceNextUpdateCheck();
        _ = RefreshWithScrollRestore();
    }

    private async void FullRefreshButton_Click(object sender, RoutedEventArgs e)
    {
        if (WaitsForSafeMode()) return;
        try
        {
            _crashReporter.Log("[MainWindow.FullRefreshButton_Click] User clicked Full Refresh");

            var dialog = new ContentDialog
            {
                Title = L("Full Refresh"),
                Content = L("This will clear all caches and re-scan everything from scratch:\n\n" +
                          "• Re-detects all games from every storefront\n" +
                          "• Re-scans DLSS/Streamline DLL paths\n" +
                          "• Re-detects graphics APIs and engine types\n" +
                          "• Rebuilds shader and addon deployment state\n\n" +
                          "Try a normal Refresh first — it handles most issues without the full rescan, and fully rescans the selected game (DLSS added or removed, for example). " +
                          "Use Full Refresh as a last resort if games are missing, paths have changed, DLSS has been added to a game, or the DLSS section is missing from a game card.\n\n" +
                          "The next couple of restarts may take a few seconds longer while caches are rebuilt.\n\n" +
                          "Do not close RHI while the refresh is in progress — closing early will result in a missing library and the scan will need to be repeated."),
                PrimaryButtonText = L("Continue"),
                CloseButtonText = L("Cancel"),
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = Content.XamlRoot,
                RequestedTheme  = ElementTheme.Dark,
            };

            var result = await DialogService.ShowSafeAsync(dialog);
            if (result != ContentDialogResult.Primary) return;

            _ = FullRefreshWithScrollRestore();
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.FullRefreshButton_Click] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    private async void CheckForUpdatesButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _crashReporter.Log("[MainWindow.CheckForUpdatesButton_Click] User clicked Check For Updates");

            // One check at a time: a second one would download the same add-ons again alongside it
            if (ViewModel.IsUpdateCheckRunning)
            {
                _crashReporter.Log("[MainWindow.CheckForUpdatesButton_Click] An update check is already running — not starting another");
                ShowStatusBarMessage(L("Already checking for updates. The status bar shows what it's waiting for."), TimeSpan.FromSeconds(6));
                return;
            }

            // Show progress dialog
            var progressPanel = new StackPanel { Spacing = 8 };
            var progressRow = new StackPanel { Orientation = Microsoft.UI.Xaml.Controls.Orientation.Horizontal, Spacing = 12 };
            var progressRing = new ProgressRing { IsActive = true, Width = 20, Height = 20 };
            var progressText = new TextBlock { Text = L("Fetching manifest..."), FontSize = 13, Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush) };
            progressRow.Children.Add(progressRing);
            progressRow.Children.Add(progressText);
            progressPanel.Children.Add(progressRow);

            var progressDialog = new ContentDialog
            {
                Title = L("Checking for updates..."),
                Content = progressPanel,
                XamlRoot = Content.XamlRoot,
                RequestedTheme = ElementTheme.Dark,
            };

            await using var progressSession = await DialogService.ShowProgressAsync(progressDialog, 5);
            if (progressSession == null) return;

            try
            {
                // Force bypass cooldown for the update check
                ViewModel.ForceNextUpdateCheck();

                // Trigger a Refresh (which fetches manifests + wiki + runs update checks)
                // A Refresh waits for a scan that's already running (e.g. the startup scan): say so
                // instead of showing "Checking components..." with nothing happening.
                if (ViewModel.IsLibraryOperationRunning)
                {
                    progressText.Text = L("Waiting for RHI's game scan to finish...");
                    _crashReporter.Log("[MainWindow.CheckForUpdatesButton_Click] A scan is running — waiting for it to finish");
                }
                else progressText.Text = L("Checking components...");
                await ViewModel.RefreshAsync(() =>
                    DispatcherQueue?.TryEnqueue(() => progressText.Text = L("Checking components...")));

                // A manual check restarts the 4-hour background countdown (shown on the Settings page)
                ViewModel.RestartPeriodicUpdateCheckTimer();

                // Trigger silent auto-install of any updates found
                ViewModel.TriggerAutoUpdate();

                // Check app update
                DispatcherQueue?.TryEnqueue(() => progressText.Text = L("Checking app version..."));
                // The update prompt needs the same modal slot; close progress first.
                await progressSession.DisposeAsync();
                await _dialogService.CheckForAppUpdateAsync();
            }
            catch (Exception ex)
            {
                _crashReporter.Log($"[CheckForUpdatesButton_Click] Error: {ex.Message}");
            }
            finally
            {
                await progressSession.DisposeAsync();
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.CheckForUpdatesButton_Click] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    private async void BrowseAddonWatchFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var folderPath = await PickFolderAsync();
            if (!string.IsNullOrEmpty(folderPath))
            {
                AddonWatchFolderBox.Text = folderPath;
                ViewModel.Settings.AddonWatchFolder = folderPath;
                _addonFileWatcher.SetWatchPath(folderPath);
                ViewModel.SaveSettingsPublic();
                _crashReporter.Log($"[MainWindow] Addon watch folder set to: {folderPath}");
            }
        }
        catch (Exception ex) { _crashReporter.Log($"[MainWindow.BrowseAddonWatchFolder] {ex.Message}"); }
    }

    private void ResetAddonWatchFolder_Click(object sender, RoutedEventArgs e)
    {
        AddonWatchFolderBox.Text = "";
        ViewModel.Settings.AddonWatchFolder = "";
        var defaultPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        _addonFileWatcher.SetWatchPath(defaultPath);
        ViewModel.SaveSettingsPublic();
        _crashReporter.Log("[MainWindow] Addon watch folder reset to default Downloads");
    }

    private async void LumaCogButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is not FrameworkElement { Tag: GameCardViewModel card }) return;

            var cog = new CogDialog("Luma", this.Content.XamlRoot);

            // ── Engine.ini Settings ───────────────────────────────────────────────
            // Only for Unreal Engine games that have a Luma mod
            if (card.LumaMod == null)
            {
                if (!card.IsLumaInstalled) cog.AddEmpty(L("There's no Luma mod for this game, so there's nothing to set here."));
            }
            else if (card.EngineHint?.Contains("Unreal") == true || card.LumaRecord?.Standalone == true)
            {
                // Standalone Luma (docs/luma-standalone-plan.md) keeps its settings in Luma.toml, for every game
                bool standalone = card.LumaRecord?.Standalone == true;
                if (standalone) AddStandaloneLumaHdrCombo(cog, card);
                bool isUnreal = card.EngineHint?.Contains("Unreal") == true;
                if (isUnreal) cog.AddSection("Unreal Engine");

                // ── HDR on First Boot ──────────────────────────────────────────────
                if (isUnreal && !standalone) {
                var currentHdr = AuxInstallService.GetLumaReshadeIniValue(card.InstallPath, "EnableHDR");
                // Default = key absent or never set by RHI; Off = "0"; On = "1"
                cog.AddCombo(L("HDR on First Boot"),
                    L("Sets EnableHDR and DisplayMode in the [Luma] section of reshade.ini. " +
                    "Default leaves both to Luma; Off sets them to 0; On sets them to 1."),
                    new[] { L("Default"), L("Off"), L("On") },
                    currentHdr == null ? 0 : currentHdr == "0" ? 1 : 2,
                    i =>
                    {
                        if (i == 0) // Default — remove keys, let Luma manage them
                        {
                            AuxInstallService.RemoveLumaReshadeIniValue(card.InstallPath, "EnableHDR");
                            AuxInstallService.RemoveLumaReshadeIniValue(card.InstallPath, "DisplayMode");
                            cog.SetSuccess(L("HDR reset to Luma default."));
                        }
                        else
                        {
                            bool hdrOn = i == 2;
                            AuxInstallService.SetLumaReshadeIniValue(card.InstallPath, "EnableHDR", hdrOn ? "1" : "0");
                            AuxInstallService.SetLumaReshadeIniValue(card.InstallPath, "DisplayMode", hdrOn ? "1" : "0");
                            cog.SetSuccess(hdrOn ? L("HDR turned on in reshade.ini.") : L("HDR turned off in reshade.ini."));
                        }
                        CrashReporter.Log($"[MainWindow.LumaCogButton_Click] HDR on First Boot = {i} for '{card.GameName}'");
                    });
                }

                // ── TAA Settings ───────────────────────────────────────────────────
                if (isUnreal)
                cog.AddCombo(L("TAA Settings"),
                    L("On writes r.DefaultFeature.AntiAliasing=2 and r.PostProcessAAQuality=4 to Engine.ini, " +
                    "forcing high-quality TAA for Luma HDR compatibility. Off removes them."),
                    new[] { L("Off"), L("On") },
                    ViewModel.IsLumaTaaEnabled(card.GameName) ? 1 : 0,
                    i =>
                    {
                        var taaKeys = new (string Section, string Key, string Value)[]
                        {
                            ("SystemSettings", "r.DefaultFeature.AntiAliasing", "2"),
                            ("SystemSettings", "r.PostProcessAAQuality", "4"),
                        };
                        if (i == 1)
                        {
                            AuxInstallService.ApplyEngineIniCustomKeys(
                                card.InstallPath, taaKeys, card.EngineIniProjectOverride, card.GameName, card.Source);
                            ViewModel.SetLumaTaaEnabled(card.GameName, true);
                            cog.SetSuccess(L("TAA settings written to Engine.ini."));
                        }
                        else
                        {
                            AuxInstallService.RemoveEngineIniCustomKeys(
                                card.InstallPath,
                                taaKeys.Select(k => k.Key),
                                card.EngineIniProjectOverride, card.GameName, card.Source);
                            ViewModel.SetLumaTaaEnabled(card.GameName, false);
                            cog.SetSuccess(L("TAA settings removed from Engine.ini."));
                        }
                        CrashReporter.Log($"[MainWindow.LumaCogButton_Click] TAA Settings = {(i == 1 ? "On" : "Off")} for '{card.GameName}'");
                    });
            }
            if (card.LumaMod != null || card.IsLumaInstalled) AddUpdateAllSection(cog, card, UpdateAllComponent.Luma);

            await cog.ShowAsync();
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.LumaCogButton_Click] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    /// <summary>Standalone Luma: HDR on First Boot = [Luma] DisplayMode in Luma.toml (0 SDR, 1 HDR; absent = Luma decides).</summary>
    private static void AddStandaloneLumaHdrCombo(CogDialog cog, GameCardViewModel card)
    {
        cog.AddSection("Luma");
        var current = LumaToml.Get(card.InstallPath, LumaToml.LumaSection, LumaToml.DisplayModeKey);
        cog.AddCombo(L("HDR on First Boot"),
            L("Sets DisplayMode in Luma.toml. Default leaves it to Luma; Off starts the game in SDR; On starts it in HDR. " +
            "You can change it in Luma's own menu in game too."),
            new[] { L("Default"), L("Off"), L("On") },
            current == null ? 0 : current == "0" ? 1 : 2,
            i =>
            {
                bool ok = i == 0
                    ? LumaToml.Remove(card.InstallPath, LumaToml.LumaSection, LumaToml.DisplayModeKey)
                    : LumaToml.Set(card.InstallPath, LumaToml.LumaSection, LumaToml.DisplayModeKey, i == 2 ? "1" : "0");
                if (!ok) cog.SetError(L("Couldn't write Luma.toml (is the game running?)."));
                else cog.SetSuccess(i == 0 ? L("HDR left to Luma.") : i == 2 ? L("HDR turned on in Luma.toml.") : L("HDR turned off in Luma.toml."));
                CrashReporter.Log($"[MainWindow.LumaCogButton_Click] Standalone HDR on First Boot = {i} for '{card.GameName}'");
            });
    }

    /// <summary>A Discord link in MainWindow.xaml (its address in Tag): the Discord app when it's installed, else the browser.</summary>
    private void DiscordLink_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is string url) _ = DiscordLinkHelper.OpenAsync(url);
    }

    private void SupportDiscord_Click(object sender, RoutedEventArgs e)
    {
        // An invite, not a channel link: a channel link shows an empty server to anyone not already in it (issue #130)
        _ = DiscordLinkHelper.OpenAsync("https://discord.gg/ultraplace");
    }

    // ── Links menu handlers ───────────────────────────────────────────────────

    private void LinkRenoDxWiki_Click(object sender, RoutedEventArgs e)
    {
        _ = Windows.System.Launcher.LaunchUriAsync(
            new Uri("https://github.com/clshortfuse/renodx/wiki/Mods"));
    }

    private void LinkLumaWiki_Click(object sender, RoutedEventArgs e)
    {
        _ = Windows.System.Launcher.LaunchUriAsync(
            new Uri("https://github.com/Filoppi/Luma-Framework/wiki"));
    }

    private void LinkRhiGithub_Click(object sender, RoutedEventArgs e)
    {
        _ = Windows.System.Launcher.LaunchUriAsync(
            new Uri("https://github.com/RankFTW/RHI"));
    }

    private void LinkReLimiterGithub_Click(object sender, RoutedEventArgs e)
    {
        _ = Windows.System.Launcher.LaunchUriAsync(
            new Uri("https://github.com/RankFTW/ReLimiter"));
    }

    // ── Donate dialog ─────────────────────────────────────────────────────────

    /// <summary>Button text for a donation link: Ko-fi, Patreon, or Donate for any other page.</summary>
    private static string DonationLinkLabel(string url) =>
        url.Contains("ko-fi.com", StringComparison.OrdinalIgnoreCase) ? "Ko-fi"
        : url.Contains("patreon.com", StringComparison.OrdinalIgnoreCase) ? "Patreon"
        : L("Donate");

    private async void DonateButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var donationUrls = GameCardViewModel.GetAllDonationUrls();
            var patreonUrls = GameCardViewModel.GetAllPatreonUrls();
            // Always prefer live manifest roles (most up to date after a fetch).
            // Fall back to the merged static dict if manifest hasn't loaded yet.
            var manifestRoles = ViewModel.Manifest?.AuthorRoles;
            var roles = (manifestRoles != null && manifestRoles.Count > 0)
                ? (IReadOnlyDictionary<string, string>)manifestRoles
                : GameCardViewModel.AuthorRoles;

            var entries = donationUrls.Keys.Concat(patreonUrls.Keys)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (entries.Count == 0)
            {
                await DialogService.ShowSafeAsync(new ContentDialog
                {
                    Title = L("Support the Mod Authors"),
                    Content = L("No donation links available."),
                    CloseButtonText = L("Close"),
                    XamlRoot = Content.XamlRoot,
                    RequestedTheme = ElementTheme.Dark,
                });
                return;
            }

            // ── Build the dialog content ──────────────────────────────────────────
            var panel = new StackPanel { Spacing = 14, Width = 680 };

            // Early-access notice: amber callout
            var warnText = new TextBlock
            {
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Foreground = TabsTheme.B("#E8D3A0"),
            };
            warnText.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run
            {
                Text = L("Early access to RenoDX mods: "),
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = TabsTheme.B(TabsTheme.AmberPill.Fg),
            });
            warnText.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run
            {
                Text = L("link your Discord account to Ko-fi before donating. Donations made without linking first can't be credited afterwards."),
            });
            panel.Children.Add(new Border
            {
                Background = TabsTheme.B(TabsTheme.AmberPill.Bg),
                BorderBrush = TabsTheme.B(TabsTheme.AmberPill.Border),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(14, 10, 14, 10),
                Child = warnText,
            });

            // One small card per author, two across
            var grid = new Controls.AutoFitGrid { MinColumnWidth = 300, MaxColumns = 2, ColumnSpacing = 10, RowSpacing = 10 };

            foreach (var name in entries)
            {
                // Ko-fi (donationUrls; may hold a Patreon link for older entries) and Patreon (patreonUrls)
                var links = new List<(string Label, string Url)>();
                if (donationUrls.TryGetValue(name, out var url) && !string.IsNullOrWhiteSpace(url))
                    links.Add((DonationLinkLabel(url), url));
                if (patreonUrls.TryGetValue(name, out var patreonUrl) && !string.IsNullOrWhiteSpace(patreonUrl)
                    && !links.Any(l => l.Label == "Patreon"))
                    links.Add(("Patreon", patreonUrl));
                if (links.Count == 0) continue;
                roles.TryGetValue(name, out var role);

                // [Name / role] [Ko-fi] [Patreon]
                var row = new Grid { ColumnSpacing = 12 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var text = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
                text.Children.Add(new TextBlock
                {
                    Text = name,
                    FontSize = 13,
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    Foreground = TabsTheme.B(TabsTheme.TextPrimary),
                    TextTrimming = TextTrimming.CharacterEllipsis,
                });
                if (!string.IsNullOrEmpty(role))
                {
                    var roleBlock = new TextBlock
                    {
                        Text = role,
                        FontSize = 11,
                        Foreground = TabsTheme.B(TabsTheme.TextMuted),
                        TextTrimming = TextTrimming.CharacterEllipsis,
                    };
                    ToolTipService.SetToolTip(roleBlock, role);
                    text.Children.Add(roleBlock);
                }
                row.Children.Add(text);

                var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
                foreach (var (label, linkUrl) in links)
                {
                    if (!Uri.TryCreate(linkUrl, UriKind.Absolute, out var uri)) continue;
                    var linkBtn = new Button { Content = label, VerticalAlignment = VerticalAlignment.Center };
                    TabsTheme.Apply(linkBtn, new TabsTheme.Look("#2A1418", "#5A2A30", "#FF8A88", "#351A1F", true), height: 32, fontSize: 12);
                    linkBtn.Padding = new Thickness(12, 0, 12, 0);
                    linkBtn.Click += (s, ev) => _ = Windows.System.Launcher.LaunchUriAsync(uri);
                    ToolTipService.SetToolTip(linkBtn, linkUrl);
                    buttons.Children.Add(linkBtn);
                }
                Grid.SetColumn(buttons, 1);
                row.Children.Add(buttons);

                var card = TabsTheme.MakeCard(row, 0);
                card.Padding = new Thickness(12, 10, 10, 10);
                grid.Children.Add(card);
            }
            panel.Children.Add(grid);

            var scroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = panel,
                MaxHeight = 540,
                Padding = new Thickness(0, 0, 16, 0),
            };

            var dialog = new ContentDialog
            {
                Title = CogDialog.MakeDialogTitle(L("Support the Mod Authors"),
                    L("The people who make the mods RHI manages. If you enjoy their work, consider supporting them.")),
                Content = scroll,
                CloseButtonText = L("Close"),
                XamlRoot = Content.XamlRoot,
                RequestedTheme = ElementTheme.Dark,
            };
            CogDialog.ApplyDialogLook(dialog, 780);

            await DialogService.ShowSafeAsync(dialog);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.DonateButton_Click] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }


    // ── Per-component install flyout click handlers ──

    internal async void CardComponentInstall_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is not Button btn || btn.Tag is not GameCardViewModel card) return;
            var component = btn.DataContext as string;

            // Ensure install path exists (same pattern as CardInstallButton_Click)
            if (string.IsNullOrEmpty(card.InstallPath) || !System.IO.Directory.Exists(card.InstallPath))
            {
                var folder = await PickFolderAsync();
                if (folder == null) return;
                card.InstallPath = folder;
                ViewModel.SaveLibraryPublic();
            }

            switch (component)
            {
                case "RDX":
                    await ViewModel.InstallModCommand.ExecuteAsync(card);
                    break;
                case "RS":
                    await ViewModel.InstallReShadeCommand.ExecuteAsync(card);
                    break;
                case "Luma":
                    await ViewModel.InstallLumaAsync(card);
                    break;
                case "UL":
                    await ViewModel.InstallUlAsync(card);
                    break;
                case "DC":
                    await ViewModel.InstallDcAsync(card);
                    break;
                case "REF":
                    await ViewModel.InstallREFrameworkCommand.ExecuteAsync(card);
                    break;
                case "OS":
                    _installEventHandler.InstallOsButton_Click(sender, e);
                    break;
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.CardComponentInstall_Click] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    internal async void CardCopyRsIni_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is not FrameworkElement { Tag: GameCardViewModel card }) return;
            if (string.IsNullOrEmpty(card.InstallPath)) return;
            try
            {
                var screenshotPath = BuildScreenshotSavePath(card.GameName);
                var overlayHotkey = ViewModel.Settings.OverlayHotkey;
                var screenshotHotkey = ViewModel.Settings.ScreenshotHotkey;
                var installPath = card.InstallPath;
                var gameName = card.GameName;
                var requiresVulkan = card.RequiresVulkanInstall;
                var useUeExtended = card.UseUeExtended;
                var status = card.Status;

                var conflict = await Task.Run(() =>
                {
                    if (AuxInstallService.HasBridgeReShade(installPath)) return AuxInstallService.BridgeReShadeMessage;
                    if (requiresVulkan)
                    {
                        AuxInstallService.MergeRsVulkanIni(installPath, gameName, screenshotPath, overlayHotkey, screenshotHotkey);
                        VulkanFootprintService.Create(installPath);
                    }
                    else
                        AuxInstallService.MergeRsIni(installPath, screenshotPath, overlayHotkey, screenshotHotkey);

                    // Apply [renodx] section if UE-Extended is installed
                    if (useUeExtended && status == GameStatus.Installed)
                        AuxInstallService.ApplyRenoDxNativeHdrSettings(installPath);
                    return null;
                });
                if (conflict != null)
                {
                    card.RsActionMessage = conflict;
                    ShowStatusBarMessage(conflict, TimeSpan.FromSeconds(10));
                    return;
                }

                // Deploy shaders for Vulkan games (no DLL install, so shaders go with INI) — on UI thread
                if (requiresVulkan)
                    await ViewModel.DeployShadersForCardAsync(card);

                card.RsActionMessage = L("✅ reshade.ini merged into game folder.");
            }
            catch (Exception ex)
            {
                card.RsActionMessage = $"❌ {ex.Message}";
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.CardCopyRsIni_Click] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    internal async void CardCopyUlIni_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is not FrameworkElement { Tag: GameCardViewModel card }) return;
            if (string.IsNullOrEmpty(card.InstallPath)) return;
            try
            {
                var installPath = card.InstallPath;
                var major = MainViewModel.UlInstalledMajor(card);
                await Task.Run(() => AuxInstallService.CopyUlIni(installPath, major));
                card.UlActionMessage = L("✅ relimiter.ini copied to game folder.");
            }
            catch (Exception ex)
            {
                card.UlActionMessage = $"❌ {ex.Message}";
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.CardCopyUlIni_Click] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    internal async void CardCopyDcIni_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is not FrameworkElement { Tag: GameCardViewModel card }) return;
            if (string.IsNullOrEmpty(card.InstallPath)) return;
            try
            {
                var installPath = card.InstallPath;
                await Task.Run(() => AuxInstallService.CopyDcIni(installPath));
                card.DcActionMessage = L("✅ DisplayCommander.ini copied to game folder.");
                card.FadeMessage(m => card.DcActionMessage = m, card.DcActionMessage);
            }
            catch (Exception ex)
            {
                card.DcActionMessage = $"❌ {ex.Message}";
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.CardCopyDcIni_Click] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    internal async void CardCopyOsIni_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is not FrameworkElement { Tag: GameCardViewModel card }) return;
            if (string.IsNullOrEmpty(card.InstallPath)) return;
            try
            {
                var sourceIni = Services.OptiScalerService.OsIniPath;
                if (!File.Exists(sourceIni))
                {
                    card.OsActionMessage = L("❌ No OptiScaler.ini found in INIs folder.");
                    return;
                }
                var installPath = card.InstallPath;
                var destIni = Path.Combine(installPath, Services.OptiScalerService.IniFileName);
                await Task.Run(() =>
                {
                    File.Copy(sourceIni, destIni, overwrite: true);
                    Services.OptiScalerService.EnforceLoadReshade(destIni);
                });
                card.OsActionMessage = L("✅ OptiScaler.ini copied to game folder.");
                card.FadeMessage(m => card.OsActionMessage = m, card.OsActionMessage);
            }
            catch (Exception ex)
            {
                card.OsActionMessage = $"❌ {ex.Message}";
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.CardCopyOsIni_Click] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    // ── Card action button handlers ───────────────────────────────────────────────

    internal async void CardInstallButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if ((sender as FrameworkElement)?.Tag is not GameCardViewModel card) return;

            // Ensure install path exists
            if (string.IsNullOrEmpty(card.InstallPath) || !System.IO.Directory.Exists(card.InstallPath))
            {
                var folder = await PickFolderAsync();
                if (folder == null) return;
                card.InstallPath = folder;
                ViewModel.SaveLibraryPublic();
            }
            // Chain: RenoDX → RE Framework → ReShade (skip components that are N/A)
            if (card.Mod?.SnapshotUrl != null)
                await ViewModel.InstallModCommand.ExecuteAsync(card);
            if (card.RefRowVisibility == Visibility.Visible)
                await ViewModel.InstallREFrameworkCommand.ExecuteAsync(card);
            if (card.ReShadeRowVisibility == Visibility.Visible)
                await ViewModel.InstallReShadeCommand.ExecuteAsync(card);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.CardInstallButton_Click] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    private void CardOpenFolder_Click(object sender, RoutedEventArgs e)
    {
        var card = GetCardFromSender(sender);
        if (card == null || string.IsNullOrEmpty(card.InstallPath)) return;
        if (System.IO.Directory.Exists(card.InstallPath))
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(card.InstallPath) { UseShellExecute = true });
    }

    internal void GameRow_RightTapped(object sender, Microsoft.UI.Xaml.Input.RightTappedRoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is GameCardViewModel card)
        {
            // Several games picked (Ctrl / Shift click) and this is one of them: one menu for all of them
            if (MultiSelectionFor(card) is { } picked) ShowBulkGameMenu(fe, picked);
            else CardMoreMenu_Click(fe, e);
        }
    }

    internal void CardMoreMenu_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement anchor || anchor.Tag is not GameCardViewModel card)
            return;

        // Don't change ViewModel.SelectedGame here: every item below acts on `card` directly,
        // and changing it left the detail panel showing one game while Launch used another.
        var menu = new MenuFlyout
        {
            Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedRight,
        };

        // ── Open Folder ──
        var openFolderItem = new MenuFlyoutItem
        {
            Text = L("Open Folder"),
            Tag = card,
        };
        openFolderItem.Click += CardOpenFolder_Click;
        menu.Items.Add(openFolderItem);

        // ── Favourite ──
        var favItem = new MenuFlyoutItem
        {
            Text = card.IsFavourite ? L("Unfavourite") : L("Favourite"),
            Tag  = card,
        };
        favItem.Click += (s, ev) => ViewModel.ToggleFavouriteCommand.Execute(card);
        menu.Items.Add(favItem);

        // ── Hide / Show ──
        var hideItem = new MenuFlyoutItem
        {
            Text = card.IsHidden ? L("Show") : L("Hide"),
            Tag = card,
        };
        hideItem.Click += (s, ev) => ViewModel.ToggleHideGameCommand.Execute(card);
        menu.Items.Add(hideItem);

        // ── Add to collection (tick per collection, New collection…) ──
        menu.Items.Add(BuildCollectionsMenu(card));

        // ── Display mode (Monitor / TV / ...; only while display modes are on) ──
        if (BuildDisplayModeMenu(card) is { } displayModeMenu)
            menu.Items.Add(displayModeMenu);

        // ── Game notes (also on the RHI overlay's Info and links page) ──
        var gameNotesItem = new MenuFlyoutItem { Text = L("Game notes…"), Tag = card };
        gameNotesItem.Click += (s, ev) => UIFactory.Safe(async () => await EditGameNotesAsync(card));
        menu.Items.Add(gameNotesItem);

        // ── Artwork (Spotlight: custom cover and banner) ──
        if (_detailPanelBuilder.Layout.IsSpotlight)
            menu.Items.Add(BuildArtworkMenu(card));

        menu.Items.Add(new MenuFlyoutSeparator());

        // ── Discussion / Instructions (conditional) ──
        if (card.HasNameUrl)
        {
            var discussionItem = new MenuFlyoutItem
            {
                Text = L("Discussion / Instructions"),
                Tag = card,
            };
            discussionItem.Click += (s, ev) => UIFactory.Safe(async () => {
                if (card.NameUrl != null)
                    await DiscordLinkHelper.OpenAsync(card.NameUrl);
            });
            menu.Items.Add(discussionItem);
        }

        // ── View Notes (conditional) ──
        if (card.HasNotes)
        {
            var notesItem = new MenuFlyoutItem
            {
                Text = L("View Notes"),
                Tag = card,
            };
            notesItem.Click += (s, ev) => UIFactory.Safe(async () => {
                // Create a temporary Button to pass through ShowAddonInfoDialogAsync
                // which expects a Button with Tag (card) and DataContext (AddonType)
                var tempBtn = new Button { Tag = card, DataContext = card.IsLumaMode ? AddonType.Luma : AddonType.RenoDX };
                await _dialogService.ShowAddonInfoDialogAsync(tempBtn, ev);
            });
            menu.Items.Add(notesItem);
        }

        // ── Suspend / Safe mode launch, Create Desktop Shortcut ──
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(BuildSuspendMenuItem(card));
        menu.Items.Add(BuildSafeModeItem(card));
        var shortcutItem = new MenuFlyoutItem
        {
            Text = L("Create Desktop Shortcut"),
            Tag  = card,
        };
        shortcutItem.Click += (s, ev) => UIFactory.Safe(async () => await CreateDesktopShortcutAsync(card));
        menu.Items.Add(shortcutItem);

        // ── Uninstall game (the store's own uninstall, then RHI's clean-up) ──
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(BuildUninstallGameItem(card));

        menu.ShowAt(anchor);
    }

    private async Task CreateDesktopShortcutAsync(GameCardViewModel card)
    {
        try
        {
            var http = App.Services.GetRequiredService<System.Net.Http.HttpClient>();
            var pcgw = App.Services.GetRequiredService<IPcgwService>();
            var lnkPath = await ShortcutService.CreateGameShortcutAsync(
                card.GameName, card, _gameNameService, ViewModel.Manifest, http, pcgw);

            var msg = lnkPath != null
                ? L("Shortcut created on Desktop for {0}", card.GameName)
                : L("Failed to create shortcut for {0}", card.GameName);
            ShowStatusBarMessage(msg, TimeSpan.FromSeconds(8));
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[MainWindow.CreateDesktopShortcutAsync] {ex.Message}");
        }
    }

    internal async void InfoButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await _dialogService.ShowAddonInfoDialogAsync(sender, e);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.InfoButton_Click] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    internal async void CardInfoLink_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var card = GetCardFromSender(sender);
            if (card?.NameUrl != null)
            {
                try { await DiscordLinkHelper.OpenAsync(card.NameUrl); }
                catch (Exception ex) { _crashReporter.Log($"[MainWindow.CardInfoLink_Click] Failed — {ex.Message}"); }
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.CardInfoLink_Click] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    internal async void ExternalLink_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var card = GetCardFromSender(sender);
            if (card == null) return;

            // When IsExternalOnly the ExternalUrl has already been resolved correctly
            // (e.g. forced to Discord or Nexus by ApplyCardOverrides). Use it directly so a
            // NexusUrl on the underlying mod can't override the intended destination.
            var url = card.IsExternalOnly ? card.ExternalUrl : (card.NexusUrl ?? card.DiscordUrl ?? card.ExternalUrl);
            bool isNexusUrl = !string.IsNullOrEmpty(url) && url.Contains("nexusmods.com", StringComparison.OrdinalIgnoreCase);

            // ── Nexus direct download intercept (premium personal API key) ────────
            if (FeatureFlags.NexusMods && isNexusUrl)
            {
                var nexusDl = App.Services.GetRequiredService<NexusDownloadService>();
                if (nexusDl.IsApiKeyConfigured && nexusDl.IsPremium)
                {
                    bool handled = await ViewModel.InstallNexusModAsync(card, url);
                    if (handled) return;
                    // Fall through to browser if Premium CDN link was refused (e.g. Premium expired)
                }
            }

            // ── Non-premium / browser path ────────────────────────────────────────
            // For Nexus URLs with a configured API key, resolve the latest MAIN file ID and open
            // directly to that file's download page so free users only click "Slow Download" once.
            // Only add &nmm=1 if RHI is registered as the nxm:// handler.
            if (isNexusUrl && FeatureFlags.NexusMods)
            {
                var nexusDl = App.Services.GetRequiredService<NexusDownloadService>();
                var parsed = NexusUpdateService.ParseNexusUrl(url);
                if (parsed.HasValue && nexusDl.IsApiKeyConfigured)
                {
                    try
                    {
                        var latestFile = await nexusDl.GetLatestMainFileAsync(parsed.Value.Domain, parsed.Value.ModId).ConfigureAwait(false);
                        if (latestFile != null)
                        {
                            url = NexusDownloadService.BuildDirectFilePageUrl(
                                parsed.Value.Domain, parsed.Value.ModId, latestFile.FileId,
                                NxmProtocolHandler.IsRegistered());
                        }
                        else if (!url!.Contains("?tab=", StringComparison.OrdinalIgnoreCase))
                        {
                            url = url.TrimEnd('/') + "?tab=files";
                        }
                    }
                    catch (Exception ex)
                    {
                        CrashReporter.Log($"[MainWindow.ExternalLink_Click] Failed to resolve latest Nexus file, using base URL — {ex.Message}");
                        if (!url!.Contains("?tab=", StringComparison.OrdinalIgnoreCase))
                            url = url.TrimEnd('/') + "?tab=files";
                    }
                }
                else if (!url!.Contains("?tab=", StringComparison.OrdinalIgnoreCase))
                {
                    url = url.TrimEnd('/') + "?tab=files";
                }
            }
            else if (isNexusUrl && !url!.Contains("?tab=", StringComparison.OrdinalIgnoreCase))
            {
                url = url.TrimEnd('/') + "?tab=files";
            }
            if (!string.IsNullOrEmpty(url))
                await DiscordLinkHelper.OpenAsync(url);

            // Reset Nexus baseline when user clicks the update button — they're acknowledging the update
            // NOTE: This runs on the UI thread (LaunchUriAsync returns on the original context).
            // The ConfigureAwait(false) above is only for the Nexus API call — after that we're back
            // on the UI thread via the await chain. But to be explicit and safe, wrap UI mutations.
            if (card.Status == GameStatus.UpdateAvailable && card.IsExternalOnly)
            {
                DispatcherQueue?.TryEnqueue(() =>
                {
                    var nexusService = App.Services.GetRequiredService<INexusUpdateService>();
                    nexusService.ResetBaseline(card.GameName);
                    card.Status = GameStatus.Installed;
                    card.NotifyAll();
                    ViewModel.NotifyUpdateButtonChanged();
                });
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.ExternalLink_Click] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    private async void PcgwLink_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var card = GetCardFromSender(sender);
            if (card?.PcgwUrl != null)
                await Windows.System.Launcher.LaunchUriAsync(new Uri(card.PcgwUrl));
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.PcgwLink_Click] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    // ── Nexus Mods button forwarders (XAML routes clicks to MainWindow) ──────────

    private void NexusConnectBtn_Click(object sender, RoutedEventArgs e)
        => _settingsHandler.NexusConnectBtn_Click(sender, e);

    private void NexusDisconnectBtn_Click(object sender, RoutedEventArgs e)
        => _settingsHandler.NexusDisconnectBtn_Click(sender, e);

    private void NxmRegisterBtn_Click(object sender, RoutedEventArgs e)
        => _settingsHandler.NxmRegisterBtn_Click(sender, e);

    // ── GitHub OAuth button forwarders ────────────────────────────────────────


    private void GitHubDisconnectBtn_Click(object sender, RoutedEventArgs e)
        => _settingsHandler.GitHubDisconnectBtn_Click(sender, e);

    private void GitHubPatSaveBtn_Click(object sender, RoutedEventArgs e)
        => _settingsHandler.GitHubPatSaveBtn_Click(sender, e);

    private void GitHubPatClearBtn_Click(object sender, RoutedEventArgs e)
        => _settingsHandler.GitHubPatClearBtn_Click(sender, e);

    private async void NexusModsLink_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var card = GetCardFromSender(sender);
            if (card?.NexusModsUrl != null)
                await Windows.System.Launcher.LaunchUriAsync(new Uri(card.NexusModsUrl));
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.NexusModsLink_Click] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    private async void UwFixLink_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var card = GetCardFromSender(sender);
            if (card?.UwFixUrl != null)
                await Windows.System.Launcher.LaunchUriAsync(new Uri(card.UwFixUrl));
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.UwFixLink_Click] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    private async void UltraPlusLink_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var card = GetCardFromSender(sender);
            if (card?.UltraPlusUrl != null)
                await Windows.System.Launcher.LaunchUriAsync(new Uri(card.UltraPlusUrl));
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.UltraPlusLink_Click] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    // ── Detail panel handlers ─────────────────────────────────────────────────────

    private void DetailScrollViewer_SizeChanged(object sender, SizeChangedEventArgs e)
        => UpdateDetailPanelWidth(e.NewSize.Width);

    /// <summary>
    /// Classic: an 850 px column (24 px padding). Tabs (mockup A): the content fills the area with
    /// 32 px side padding, capped so very wide windows stay readable.
    /// </summary>
    internal void UpdateDetailPanelWidth(double viewerWidth = -1)
    {
        _detailPanelBuilder?.Layout.ArrangeBlocks(); // Spotlight's sections
        if (viewerWidth < 0) viewerWidth = DetailScrollViewer.ActualWidth;
        viewerWidth /= PageScale; // the page is laid out at its own size, then drawn scaled
        bool tabs = _detailPanelBuilder?.Layout.IsTabs == true;
        double maxWidth = tabs ? _detailPanelBuilder!.Layout.PageMax : 850;
        DetailPanel.Padding = tabs ? new Thickness(32, 24, 32, _detailPanelBuilder!.Layout.IsSpotlight ? DetailLayoutHost.PagePadding : 32) : new Thickness(24, 18, 24, 24);
        DetailPanel.Spacing = tabs ? 20 : 16;
        var available = viewerWidth - (tabs ? 0 : 48);
        DetailPanel.HorizontalAlignment = PageAlignment();
        DetailPanel.Width = available > maxWidth ? maxWidth : (available > 0 ? available : double.NaN);
    }

    private DispatcherTimer? _searchDebounceTimer;

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        var text = SearchBox.Text;
        // Always show the clear (✕) button
        VisualStateManager.GoToState(SearchBox, "ButtonVisible", true);

        // Show/hide the save filter button based on whether there's a non-whitespace query
        SaveFilterButton.Visibility = string.IsNullOrWhiteSpace(text)
            ? Microsoft.UI.Xaml.Visibility.Collapsed
            : Microsoft.UI.Xaml.Visibility.Visible;

        // Clear immediately when emptied; debounce typing by 130 ms to avoid filtering and container churn per keystroke
        if (string.IsNullOrEmpty(text))
        {
            _searchDebounceTimer?.Stop();
            ViewModel.SearchQuery = "";
            return;
        }

        if (_searchDebounceTimer == null)
        {
            _searchDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(130) };
            _searchDebounceTimer.Tick += (_, _) =>
            {
                _searchDebounceTimer.Stop();
                ViewModel.SearchQuery = SearchBox.Text;
            };
        }
        _searchDebounceTimer.Stop();
        _searchDebounceTimer.Start();
    }

    private async void SaveFilterButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var currentQuery = SearchBox.Text?.Trim() ?? "";
            if (string.IsNullOrEmpty(currentQuery)) return;

            var nameBox = new TextBox { PlaceholderText = L("Filter name"), Text = currentQuery, Width = 350 };
            var errorText = new TextBlock
            {
                Text = "",
                Foreground = Brush(ResourceKeys.AccentRedBrush),
                Visibility = Visibility.Collapsed,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 0),
            };

            var dialog = new ContentDialog
            {
                Title = L("Save Custom Filter"),
                Content = new StackPanel
                {
                    Spacing = 8,
                    Children =
                    {
                        new TextBlock
                        {
                            Text = L("Save the current search \"{0}\" as a custom filter:", currentQuery),
                            TextWrapping = TextWrapping.Wrap,
                            Foreground = Brush(ResourceKeys.TextSecondaryBrush),
                        },
                        nameBox,
                        errorText,
                    }
                },
                PrimaryButtonText = L("Save"),
                CloseButtonText = L("Cancel"),
                XamlRoot = Content.XamlRoot,
                Background = Brush(ResourceKeys.SurfaceToolbarBrush),
                RequestedTheme = ElementTheme.Dark,
            };

            // Validate inline before closing the dialog
            dialog.PrimaryButtonClick += (s, args) =>
            {
                var name = nameBox.Text?.Trim() ?? "";
                if (string.IsNullOrEmpty(name))
                {
                    errorText.Text = L("Please enter a filter name.");
                    errorText.Visibility = Visibility.Visible;
                    args.Cancel = true;
                    return;
                }
                if (ViewModel.Filter.CustomFilterNameExists(name))
                {
                    errorText.Text = L("A filter named \"{0}\" already exists.", name);
                    errorText.Visibility = Visibility.Visible;
                    args.Cancel = true;
                    return;
                }
            };

            var result = await DialogService.ShowSafeAsync(dialog);
            if (result != ContentDialogResult.Primary) return;

            var filterName = nameBox.Text?.Trim() ?? "";
            if (string.IsNullOrEmpty(filterName)) return;

            ViewModel.Filter.AddCustomFilter(filterName, currentQuery);
            RebuildCustomFilterChips();

            // Clear search box and auto-select the new filter
            SearchBox.Text = "";
            SaveFilterButton.Visibility = Visibility.Collapsed;
            ViewModel.Filter.ActivateCustomFilter(filterName);
            RebuildCustomFilterChips();
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.SaveFilterButton_Click] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    /// <summary>
    /// Rebuilds the custom filter chip UI from <see cref="FilterViewModel.CustomFilters"/>.
    /// </summary>
    private void RebuildCustomFilterChips()
    {
        CustomFilterChipPanel.Children.Clear();

        foreach (var filter in ViewModel.Filter.CustomFilters)
        {
            var chipName = filter.Name;
            bool isActive = string.Equals(ViewModel.Filter.ActiveCustomFilterName, chipName, StringComparison.OrdinalIgnoreCase);

            var chip = new Button
            {
                Content = chipName,
                Tag = chipName,
                Background = UIFactory.Brush(isActive ? ResourceKeys.CustomChipActiveBrush : ResourceKeys.CustomChipDefaultBrush),
                Foreground = isActive
                    ? UIFactory.GetBrush("#FFFFFF")
                    : (SolidColorBrush)Application.Current.Resources[ResourceKeys.CustomChipTextBrush],
                BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(10, 5, 10, 5),
                FontSize = 11,
            };

            chip.Click += CustomFilterChip_Click;
            ToolTipService.SetToolTip(chip, string.IsNullOrWhiteSpace(filter.Query)
                ? L("Saved filter.\nRight-click to delete.")
                : L("Saved filter: \"{0}\"\nRight-click to delete.", filter.Query));

            // Right-click context menu with "Delete" option (Req 5.1–5.5)
            var flyout = new MenuFlyout();
            var deleteItem = new MenuFlyoutItem { Text = L("Delete") };
            deleteItem.Click += (s, args) =>
            {
                ViewModel.Filter.RemoveCustomFilter(chipName);
                RebuildCustomFilterChips();
            };
            flyout.Items.Add(deleteItem);
            chip.ContextFlyout = flyout;

            CustomFilterChipPanel.Children.Add(chip);
        }
    }

    private void CustomFilterChip_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string name) return;

        ViewModel.Filter.ActivateCustomFilter(name);
        RebuildCustomFilterChips();
    }

    // ── Manual add game ───────────────────────────────────────────────────────────

    /// <summary>
    /// Opens a game's page right after it was added by hand (Add Game button, exe drag-and-drop),
    /// so it doesn't have to be found in a long list. Clears the search / filter first if they
    /// hide it. Runs after the list has updated.
    /// </summary>
    private void OpenAddedGame(GameCardViewModel card)
    {
        DispatcherQueue?.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            try
            {
                if (IsShuttingDown) return;
                if (!ViewModel.DisplayedGames.Contains(card))
                {
                    if (SearchBox.Text.Length > 0) SearchBox.Text = ""; // also ends a custom filter
                    ViewModel.SetFilterCommand.Execute("Detected");
                    RefreshFilterButtonStyles();
                }
                if (!ViewModel.DisplayedGames.Contains(card))
                {
                    _crashReporter.Log($"[MainWindow.OpenAddedGame] '{card.GameName}' isn't in the list; not selected");
                    return;
                }
                GameList.SelectedItem = card;
                GameList.ScrollIntoView(card);
                _crashReporter.Log($"[MainWindow.OpenAddedGame] Opened '{card.GameName}'");
            }
            catch (Exception ex)
            {
                _crashReporter.Log($"[MainWindow.OpenAddedGame] {ex.Message}");
            }
        });
    }

    private async void AddGameButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _crashReporter.Log("[MainWindow.AddGameButton_Click] Button clicked");

            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            _crashReporter.Log($"[MainWindow.AddGameButton_Click] hwnd={hwnd}");

            // Use Win32 OpenFileDialog as primary method — WinRT FileOpenPicker has
            // COM threading issues on some systems when background work is active.
            string? filePath = null;
            try
            {
                filePath = await Task.Run(() =>
                {
                    var ofn = new NativeInterop.OpenFileName();
                    ofn.structSize = System.Runtime.InteropServices.Marshal.SizeOf(ofn);
                    ofn.hwndOwner = hwnd;
                    ofn.filter = L("Executables (*.exe)") + "\0*.exe\0" + L("All Files (*.*)") + "\0*.*\0";
                    ofn.file = new string(new char[260]);
                    ofn.maxFile = ofn.file.Length;
                    ofn.title = L("Select Game Executable");
                    ofn.flags = 0x00080000 | 0x00001000; // OFN_EXPLORER | OFN_FILEMUSTEXIST

                    return NativeInterop.GetOpenFileName(ref ofn) ? ofn.file.TrimEnd('\0') : null;
                });
            }
            catch (Exception ex)
            {
                _crashReporter.Log($"[MainWindow.AddGameButton_Click] Win32 file dialog failed — {ex.GetType().Name}: {ex.Message}");
                return;
            }

            _crashReporter.Log($"[MainWindow.AddGameButton_Click] Dialog result: {(filePath != null ? filePath : "null (cancelled)")}");
            if (string.IsNullOrEmpty(filePath)) return;

            // Use the exe's parent folder as the install path
            var folder = Path.GetDirectoryName(filePath);
            if (string.IsNullOrEmpty(folder)) return;

            // Pre-populate the game name from the folder name
            var suggestedName = Path.GetFileName(folder);

            // Step 2: Ask for the game name
            var nameBox = new TextBox { Text = suggestedName, Width = 350 };
            nameBox.SelectAll();
            var nameDialog = new ContentDialog
            {
                Title           = L("Name This Game"),
                Content         = new StackPanel
                {
                    Spacing = 10,
                    Children =
                    {
                        new TextBlock { Text = L("Selected: {0}", filePath), TextWrapping = TextWrapping.Wrap, Foreground = Brush(ResourceKeys.TextSecondaryBrush), FontSize = 11 },
                        new TextBlock { Text = L("Enter the game name:"), TextWrapping = TextWrapping.Wrap, Foreground = Brush(ResourceKeys.TextSecondaryBrush) },
                        nameBox
                    }
                },
                PrimaryButtonText   = L("Add Game"),
                CloseButtonText     = L("Cancel"),
                XamlRoot            = Content.XamlRoot,
                Background          = Brush(ResourceKeys.SurfaceToolbarBrush),
                RequestedTheme      = ElementTheme.Dark,
            };
            var result = await DialogService.ShowSafeAsync(nameDialog);
            if (result != ContentDialogResult.Primary) return;

            var gameName = nameBox.Text.Trim();
            if (string.IsNullOrEmpty(gameName)) return;
            _crashReporter.Log($"[MainWindow.AddGameButton_Click] Adding game: {gameName} at {folder}");

            var game = new DetectedGame
            {
                Name = gameName, InstallPath = folder, Source = "Manual", IsManuallyAdded = true
            };
            ViewModel.AddManualGameCommand.Execute(game);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.AddGameButton_Click] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    // ── Filter tabs ───────────────────────────────────────────────────────────────

    private void Filter_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn) return;
        ViewModel.SetFilterCommand.Execute(btn.Tag as string ?? "Detected");
        RefreshFilterButtonStyles();
    }

    internal void FavouriteButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not GameCardViewModel card) return;
        ViewModel.ToggleFavouriteCommand.Execute(card);

        // Refresh the detail panel icon to reflect the new state
        DetailPanelBuilder.ApplyFavouriteButtonStyle(DetailFavBtn, DetailFavIcon, card.IsFavourite);
    }

    // ── Card handlers ─────────────────────────────────────────────────────────────

    internal void InstallButton_Click(object sender, RoutedEventArgs e)
        => _installEventHandler.InstallButton_Click(sender, e);

    internal void UninstallButton_Click(object sender, RoutedEventArgs e)
        => _installEventHandler.UninstallButton_Click(sender, e);

    internal void InstallRsButton_Click(object sender, RoutedEventArgs e)
        => _installEventHandler.InstallRsButton_Click(sender, e);

    internal void UninstallRsButton_Click(object sender, RoutedEventArgs e)
        => _installEventHandler.UninstallRsButton_Click(sender, e);

    private void ChooseShadersButton_Click(object sender, RoutedEventArgs e)
        => _installEventHandler.ChooseShadersButton_Click(sender, e);

    private async void ReShadeAddonsButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            // Req 10.1–10.5: First-time warning dialog
            if (!ViewModel.Settings.AddonWarningDismissed)
            {
                var warningDialog = new ContentDialog
                {
                    Title = L("⚠ ReShade Addons"),
                    Content = new TextBlock
                    {
                        Text = L("ReShade addons are advanced features intended for experienced users who understand what they are.\n\n" +
                               "Addons can modify game rendering behaviour and may cause instability. " +
                               "Only proceed if you are comfortable managing ReShade addons."),
                        TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap,
                        MaxWidth = 450,
                    },
                    PrimaryButtonText = L("Continue"),
                    CloseButtonText = L("Cancel"),
                    XamlRoot = Content.XamlRoot,
                    RequestedTheme = ElementTheme.Dark,
                };

                var result = await DialogService.ShowSafeAsync(warningDialog);

                if (result != ContentDialogResult.Primary)
                    return; // Req 10.5: Cancel — don't persist flag, don't open manager

                // Req 10.4: Persist dismissal flag so warning is not shown again
                ViewModel.Settings.AddonWarningDismissed = true;
                ViewModel.SaveSettingsPublic();
            }

            // Use the ViewModel's AddonPackService (initialized on startup).
            // Only fetch Addons.ini synchronously if startup hasn't populated the list yet;
            // otherwise open immediately with the loaded list so clicking the button feels instant.
            var addonService = _addonPackService;
            if (addonService.AvailablePacks.Count == 0)
            {
                await addonService.EnsureLatestAsync();
                // Re-apply manifest overrides (EnsureLatestAsync repopulates from Addons.ini)
                addonService.ApplyManifestOverrides(ViewModel.Manifest);
            }
            await AddonManagerDialog.ShowAsync(Content.XamlRoot, addonService,
                ViewModel.Settings.EnabledGlobalAddons,
                () => { ViewModel.SaveSettingsPublic(); ViewModel.DeployAllAddons(); });
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[MainWindow.ReShadeAddonsButton_Click] Failed — {ex.Message}");
        }
    }

}
