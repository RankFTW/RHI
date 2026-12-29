// DetailPanelBuilder.Overrides.RsShared.cs — ReShade per-game settings, used by the ReShade ⚙ (they were also in Game Overrides until 2.9.6.3):
// ReShade Channel, Shaders, Addons, Select ReShade Preset and the ReShade DLL name.
// Both places read the same saved values and call these methods, so a change in one shows in the other.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

public partial class DetailPanelBuilder
{
    internal static readonly string RsChannelLegacyItem = N("Legacy...");
    /// <summary>Opens the same version picker for builds without add-on support (not for Vulkan games).</summary>
    internal static readonly string RsChannelLegacyNoAddonItem = N("Legacy No Addons...");
    internal static readonly string[] ShaderModeItems = { N("Global"), N("Custom"), N("Select"), ReShadeModes.GlobalSelectLabel, N("Off") };
    internal static readonly string[] AddonModeItems = { N("Global"), N("Select"), ReShadeModes.GlobalSelectLabel, N("Off") };

    /// <summary>
    /// After a per-game setting changed in a ⚙: rebuilds the sections below Components at low priority (several depend
    /// on the API, channel or DLL names) and refreshes the override notes. The name dates from Game Overrides.
    /// </summary>
    internal void QueueOverridesRebuild(string gameName)
    {
        // The game on the page first: another store's copy can have the same name
        var refreshCard = _window.ViewModel.SelectedGame is { } selected && selected.GameName.Equals(gameName, StringComparison.OrdinalIgnoreCase)
            ? selected
            : _window.ViewModel.AllCards.FirstOrDefault(c => c.GameName.Equals(gameName, StringComparison.OrdinalIgnoreCase));
        if (refreshCard != null)
            _window.DispatcherQueue?.TryEnqueue(
                Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
                () =>
                {
                    BuildOverridesPanel(refreshCard);
                    if (ReferenceEquals(_window.ViewModel.SelectedGame, refreshCard)) RefreshOverrideNotes(refreshCard);
                });
    }

    /// <summary>
    /// Shows a changed override where it now lives (ComponentOverrideNotes and the header tags): the API / Launch args
    /// tags, the Components summary, the Overview cards and Spotlight's What's installed tiles.
    /// </summary>
    internal void RefreshOverrideNotes(GameCardViewModel card)
    {
        try
        {
            UpdateGraphicsApiBadges(_window, card);
            if (_componentsSummaryCard == card && _componentsSummary != null)
            {
                var visibility = _componentsSummary.Visibility;
                _window.DetailComponentsHeader.Children.Remove(_componentsSummary);
                _componentsSummary = BuildComponentsSummary(card);
                if (_componentsSummary != null)
                {
                    _componentsSummary.Visibility = visibility;
                    _window.DetailComponentsHeader.Children.Add(_componentsSummary);
                }
            }
            if (Layout.IsTabs) Layout.RefreshHeader();
            Layout.RefreshOverviewCards();
            if (Layout.IsSpotlight) Layout.RefreshSpotStatus();
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            CrashReporter.Log($"[DetailPanelBuilder.RefreshOverrideNotes] {ex.Message}");
        }
    }

    /// <summary>The card to change: <paramref name="card"/> while it's still in the list (a name alone can match another
    /// store's copy), else the one that replaced it after a refresh.</summary>
    private GameCardViewModel? FindCard(GameCardViewModel card, string gameName) =>
        _window.ViewModel.AllCards.Contains(card) ? card
        : _window.ViewModel.AllCards.FirstOrDefault(c => c.GameName.Equals(gameName, StringComparison.OrdinalIgnoreCase)
              && string.Equals(c.Source, card.Source, StringComparison.OrdinalIgnoreCase));

    // ── ReShade Channel ─────────────────────────────────────────────────────────

    /// <summary>A channel change whose questions are already answered (RHI.Cli), so nothing is asked in the window:
    /// the legacy version or the custom DLL file to use. The "all Vulkan games" question counts as answered too.</summary>
    internal sealed record RsChannelPick(string? LegacyVersion = null, string? CustomFile = null);

    /// <summary>The channel dropdown's items (an active legacy version is listed before "Legacy...") and the current one.</summary>
    internal (List<string> Items, string Selected) GetRsChannelChoices(GameCardViewModel card)
    {
        var gameName = card.GameName;
        var items = new List<string> { N("Stable"), N("Nightly"), N("Async"), N("Custom"), N("No Addons"), RsChannelLegacyItem };
        // Vulkan games share one layer and are never set to No Addons, so the legacy No Addons builds aren't offered
        if (!card.RequiresVulkanInstall) items.Add(RsChannelLegacyNoAddonItem);
        // For Vulkan games, show the effective Vulkan-wide override (any Vulkan game's override applies to all)
        var current = _window.ViewModel.GetReShadeChannelOverride(gameName, card.Source ?? "");
        if (current == null && card.RequiresVulkanInstall)
        {
            current = _window.ViewModel.AllCards
                .Where(c => c.RequiresVulkanInstall && c.GameName != gameName)
                .Select(c => _window.ViewModel.GetReShadeChannelOverride(c.GameName, c.Source ?? ""))
                .FirstOrDefault(ch => ch != null);
        }

        if (card.UseNormalReShade)
        {
            // A legacy version without add-on support shows as itself ("6.3.3 (No Addons)")
            if (AuxInstallService.IsLegacyNoAddonChannel(current) && items.Contains(RsChannelLegacyNoAddonItem))
            {
                items.Insert(items.IndexOf(RsChannelLegacyNoAddonItem), current!);
                return (items, current!);
            }
            return (items, "No Addons");
        }
        if (string.Equals(current, "Custom", StringComparison.OrdinalIgnoreCase)) return (items, "Custom");
        if (MainViewModel.IsLegacyVersion(current))
        {
            items.Insert(items.IndexOf(RsChannelLegacyItem), current!);
            return (items, current!);
        }
        if (string.Equals(current, AuxInstallService.ChannelAsync, StringComparison.OrdinalIgnoreCase)) return (items, "Async");
        return (items, current == "Nightly" ? "Nightly" : "Stable");
    }

    /// <summary>True when picking this channel opens a dialog (picker or the Vulkan "apply to all" confirmation).</summary>
    internal static bool RsChannelPickNeedsDialog(GameCardViewModel card, string selected) =>
        selected == RsChannelLegacyItem || selected == RsChannelLegacyNoAddonItem || selected == "Custom"
        || (card.RequiresVulkanInstall && (selected == "Nightly" || selected == "Async"));

    // Bridge uses a private layer. Keep it out of the shared channel and status updates.
    private Task<GameCardViewModel[]> SharedVulkanCardsAsync()
    {
        var cards = _window.ViewModel.AllCards.Where(c => c.RequiresVulkanInstall).ToArray();
        return Task.Run(() => cards.Where(c => !AuxInstallService.HasBridgeReShade(c.InstallPath)).ToArray(),
            _window.LifetimeToken);
    }

    private async Task<bool> ConfirmVulkanChannelAsync(string message)
    {
        var dialog = new ContentDialog
        {
            Title = L("Vulkan ReShade Channel Override"),
            Content = L("Vulkan games share a global ReShade layer.") + "\n\n" + message,
            PrimaryButtonText = L("Apply to All Vulkan Games"),
            CloseButtonText = L("Cancel"),
            XamlRoot = _window.Content.XamlRoot,
            RequestedTheme = ElementTheme.Dark,
        };
        return await DialogService.ShowSafeAsync(dialog) == ContentDialogResult.Primary;
    }

    /// <summary>
    /// Applies a ReShade Channel pick ("Stable", "Nightly", "Custom", "No Addons", "Legacy..." or an active legacy version):
    /// shows any picker / confirmation, saves it, reinstalls ReShade where needed and queues a rebuild of the sections.
    /// Returns false when the user cancelled or nothing could be applied, so the caller puts its dropdown back.
    /// </summary>
    internal async Task<bool> ApplyRsChannelAsync(GameCardViewModel card, string capturedName, string selected, RsChannelPick? pick = null)
    {
        if (await Task.Run(() => AuxInstallService.HasBridgeReShade(card.InstallPath)))
        {
            _window.ShowStatusBarMessage(AuxInstallService.BridgeReShadeMessage, TimeSpan.FromSeconds(10));
            return false;
        }
        CrashReporter.Log($"[DetailPanelBuilder.RSChannel] '{capturedName}' selection changed to: '{selected}'");

        // ── "Legacy..." opens the version picker dialog ──
        if (selected == RsChannelLegacyItem)
        {
            var pickedVersion = pick != null ? pick.LegacyVersion : await PickLegacyVersionAsync(
                L("Select Legacy ReShade Version"),
                L("⚠ Older ReShade versions may not support newer addons.\nThe game will be excluded from automatic ReShade updates."));
            if (pickedVersion == null) return false;

            bool legacyIsVulkan = card.RequiresVulkanInstall;
            if (legacyIsVulkan && pick == null
                && !await ConfirmVulkanChannelAsync(L("Switching to ReShade {0} will change it for ALL Vulkan games.", pickedVersion)))
                return false;

            if (!AuxInstallService.IsLegacyVersionCached(pickedVersion)
                && !await AuxInstallService.DownloadLegacyReShadeAsync(pickedVersion, _window.ViewModel.HttpClient))
                return false;

            _window.ViewModel.SetReShadeChannelOverride(capturedName, pickedVersion, card.Source ?? "");
            CrashReporter.Log($"[DetailPanelBuilder.RSChannel] '{capturedName}' → legacy {pickedVersion}{(legacyIsVulkan ? " (all Vulkan games)" : "")}");
            if (legacyIsVulkan)
            {
                foreach (var vCard in await SharedVulkanCardsAsync())
                {
                    _window.ViewModel.SetReShadeChannelOverride(vCard.GameName, pickedVersion, vCard.Source ?? "");
                    if (vCard.UseNormalReShade)
                        _window.ViewModel.SetUseNormalReShade(vCard, false);
                    vCard.NotifyAll();
                }
            }

            // Clear No Addons mode if active (legacy is an addon build)
            var targetCardLegacy = FindCard(card, capturedName);
            if (targetCardLegacy != null && targetCardLegacy.UseNormalReShade)
                _window.ViewModel.SetUseNormalReShade(targetCardLegacy, false);

            if (targetCardLegacy != null)
            {
                if (legacyIsVulkan && !targetCardLegacy.IsRsInstalled)
                    await _window.ViewModel.SyncVulkanLayerAsync(targetCardLegacy);
                else
                    await _window.ViewModel.InstallReShadeCommand.ExecuteAsync(targetCardLegacy);
            }

            _window.ViewModel.NotifyUpdateButtonChanged();
            QueueOverridesRebuild(capturedName); // sections and notes follow the new channel
            return true;
        }

        // ── "Legacy No Addons..." opens the version picker for builds without add-on support ──
        if (selected == RsChannelLegacyNoAddonItem)
            return await ApplyLegacyNoAddonChannelAsync(card, capturedName, pick);

        // ── An active legacy version picked again: nothing to do ──
        if (selected != "Stable" && selected != "Nightly" && selected != "Async" && selected != "No Addons" && selected != "Custom"
            && MainViewModel.IsLegacyVersion(selected))
            return true;

        // ── "Custom" — use user-supplied ReShade DLLs ──
        if (selected == "Custom")
            return await ApplyCustomRsChannelAsync(card, capturedName, pick);

        // ── "No Addons" — switch to normal (non-addon) ReShade ──
        if (selected == "No Addons")
        {
            CrashReporter.Log($"[DetailPanelBuilder.RSChannel] '{capturedName}' → No Addons mode");
            var targetCardNoAddon = FindCard(card, capturedName);
            // Also from a legacy version without add-ons: the flag is already on, only the build changes
            bool fromLegacyNoAddon = targetCardNoAddon != null && targetCardNoAddon.UseNormalReShade
                && AuxInstallService.IsLegacyNoAddonChannel(_window.ViewModel.GetReShadeChannelOverride(capturedName, card.Source ?? ""));
            if (targetCardNoAddon != null && (!targetCardNoAddon.UseNormalReShade || fromLegacyNoAddon))
            {
                if (!targetCardNoAddon.UseNormalReShade) _window.ViewModel.SetUseNormalReShade(targetCardNoAddon, true);
                // Clear any channel override since we're switching to normal
                _window.ViewModel.SetReShadeChannelOverride(capturedName, null, card.Source ?? "");
                // Auto-install the normal (no-addon) version
                if (targetCardNoAddon.RsStatus == GameStatus.NotInstalled || targetCardNoAddon.IsRsInstalled)
                    await _window.ViewModel.InstallReShadeCommand.ExecuteAsync(targetCardNoAddon);
            }
            QueueOverridesRebuild(capturedName); // greys out the addon controls
            return true;
        }

        // ── Switching away from "No Addons" — re-enable addon ReShade ──
        var targetCard = FindCard(card, capturedName);
        if (targetCard != null && targetCard.UseNormalReShade)
        {
            CrashReporter.Log($"[DetailPanelBuilder.RSChannel] '{capturedName}' → leaving No Addons mode, re-enabling addon support");
            _window.ViewModel.SetUseNormalReShade(targetCard, false);
        }

        if (selected == "Async")
        {
            var asyncSvc = App.Services?.GetService(typeof(ReShadeAsyncService)) as ReShadeAsyncService;
            if (asyncSvc != null)
                await asyncSvc.EnsureLatestAsync();
            if (!ReShadeAsyncService.IsStaged)
            {
                CrashReporter.Log($"[DetailPanelBuilder.RSChannel] '{capturedName}': ReShade Async couldn't be downloaded — channel unchanged");
                return false;
            }
        }

        string? channelValue = selected == "Nightly" ? "Nightly"
            : selected == "Async" ? AuxInstallService.ChannelAsync
            : null; // "Stable" = default, clears the per-game override
        CrashReporter.Log($"[DetailPanelBuilder.RSChannel] '{capturedName}' → channelValue={channelValue ?? "Stable (null)"}");

        if (targetCard?.RequiresVulkanInstall == true)
        {
            // ── Vulkan game: affects ALL Vulkan games ──
            if (channelValue != null && pick == null
                && !await ConfirmVulkanChannelAsync(L("Changing the channel for this game will change it for ALL Vulkan games.")))
                return false;

            var sharedCards = await SharedVulkanCardsAsync();
            foreach (var vCard in sharedCards)
            {
                _window.ViewModel.SetReShadeChannelOverride(vCard.GameName, channelValue, vCard.Source ?? "");
                vCard.NotifyAll();
            }

            // Put the chosen channel's build into the shared layer (logs what it did)
            if (await _window.ViewModel.SyncVulkanLayerAsync(targetCard))
            {
                // Mark all Vulkan games as installed (layer updated in-place)
                foreach (var vCard in sharedCards.Where(c => c.IsRsInstalled))
                {
                    vCard.RsStatus = GameStatus.Installed;
                    vCard.NotifyAll();
                }
            }
            else targetCard.RsActionMessage = L(VulkanLayerService.LayerNotReplacedMessage);
        }
        else
        {
            // ── Non-Vulkan game: per-game only ──
            CrashReporter.Log($"[DetailPanelBuilder.RSChannel] '{capturedName}' → setting per-game override to: {channelValue ?? "(null/Global)"}");
            _window.ViewModel.SetReShadeChannelOverride(capturedName, channelValue, card.Source ?? "");

            // Auto-reinstall ReShade with the new channel if it's currently installed
            if (targetCard != null && targetCard.IsRsInstalled)
                await _window.ViewModel.InstallReShadeCommand.ExecuteAsync(targetCard);
        }

        QueueOverridesRebuild(capturedName); // reflects update inclusion changes
        _window.ViewModel.NotifyUpdateButtonChanged();
        return true;
    }

    /// <summary>
    /// "Legacy No Addons...": picks an older ReShade version without add-on support for this game. The game is set
    /// to No Addons (which removes RenoDX, ReLimiter and Display Commander, as the No Addons channel does) and
    /// pinned to that version, like a legacy version with add-ons.
    /// </summary>
    private async Task<bool> ApplyLegacyNoAddonChannelAsync(GameCardViewModel card, string capturedName, RsChannelPick? pick)
    {
        if (card.RequiresVulkanInstall) return false; // not offered for Vulkan games
        var pickedVersion = pick != null ? pick.LegacyVersion : await PickLegacyVersionAsync(
            L("Select Legacy ReShade Version (No Addons)"),
            L("An older ReShade version without add-on support, for games whose anti-cheat blocks add-ons.\n"
            + "RenoDX, ReLimiter and Display Commander need add-ons and are removed from this game.\n"
            + "The game will be excluded from automatic ReShade updates."));
        if (pickedVersion == null) return false;

        var channel = AuxInstallService.MakeLegacyNoAddonChannel(pickedVersion);
        if (!AuxInstallService.IsLegacyVersionCached(channel)
            && !await AuxInstallService.DownloadLegacyReShadeAsync(channel, _window.ViewModel.HttpClient))
        {
            CrashReporter.Log($"[DetailPanelBuilder.RSChannel] '{capturedName}': ReShade {channel} couldn't be downloaded — channel unchanged");
            return false;
        }

        var target = FindCard(card, capturedName);
        if (target == null) return false;

        CrashReporter.Log($"[DetailPanelBuilder.RSChannel] '{capturedName}' → legacy {channel}");
        bool wasInstalled = target.IsRsInstalled || target.RsStatus == GameStatus.NotInstalled;
        // Coming from a build with add-ons: the same switch as the No Addons channel (removes the add-on ReShade
        // and the components that need add-ons)
        if (!target.UseNormalReShade) _window.ViewModel.SetUseNormalReShade(target, true);
        _window.ViewModel.SetReShadeChannelOverride(capturedName, channel, card.Source ?? "");
        if (wasInstalled) await _window.ViewModel.InstallReShadeCommand.ExecuteAsync(target);

        _window.ViewModel.NotifyUpdateButtonChanged();
        QueueOverridesRebuild(capturedName); // greys out the addon controls, notes show the pinned version
        return true;
    }

    /// <summary>The "Legacy..." version picker. Null = cancelled, or the manifest lists no versions.</summary>
    private async Task<string?> PickLegacyVersionAsync(string title, string note)
    {
        var legacyVersions = _window.ViewModel.Manifest?.LegacyReShadeAvailable;
        if (legacyVersions == null || legacyVersions.Count == 0) return null;

        var radioButtons = new RadioButtons { MaxColumns = 1 };
        foreach (var ver in legacyVersions)
            radioButtons.Items.Add(ver);

        var pickerContent = new StackPanel { Spacing = 12 };
        pickerContent.Children.Add(new TextBlock
        {
            Text = note,
            TextWrapping = TextWrapping.Wrap,
            Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush),
            FontSize = 12,
        });
        pickerContent.Children.Add(radioButtons);

        var pickerDialog = new ContentDialog
        {
            Title = title,
            Content = new ScrollViewer { Content = pickerContent, MaxHeight = 400 },
            PrimaryButtonText = L("Confirm"),
            CloseButtonText = L("Cancel"),
            XamlRoot = _window.Content.XamlRoot,
            RequestedTheme = ElementTheme.Dark,
        };
        return await DialogService.ShowSafeAsync(pickerDialog) == ContentDialogResult.Primary
            ? radioButtons.SelectedItem as string : null;
    }

    /// <summary>The "Custom" file picker (RHI's custom ReShade folder). Null = cancelled, or the folder has no DLLs.</summary>
    private async Task<string?> PickCustomReShadeAsync(string customKey)
    {
        var customDir = DlssStreamlineService.RsCustomDir;
        string[] dllFiles;
        try
        {
            Directory.CreateDirectory(customDir);
            dllFiles = Directory.GetFiles(customDir, "*.dll");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[DetailPanelBuilder.RSChannel] Couldn't read '{customDir}' — {ex.Message}");
            dllFiles = Array.Empty<string>();
        }

        HyperlinkButton MakeFolderLink(double fontSize)
        {
            var link = new HyperlinkButton
            {
                Content = customDir,
                FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Consolas"),
                FontSize = fontSize,
                Padding = new Thickness(0),
            };
            link.Click += (_, _) =>
            {
                try
                {
                    Directory.CreateDirectory(customDir);
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(customDir) { UseShellExecute = true });
                }
                catch (Exception ex) { CrashReporter.Log($"[DetailPanelBuilder.RSChannel] Couldn't open '{customDir}' — {ex.Message}"); }
            };
            return link;
        }

        if (dllFiles.Length == 0)
        {
            // No custom DLLs found — warn user and revert
            var warnContent = new StackPanel { Spacing = 8 };
            warnContent.Children.Add(new TextBlock
            {
                Text = L("No custom ReShade DLLs found.\n\nPlace your .dll files in:"),
                TextWrapping = TextWrapping.Wrap,
            });
            warnContent.Children.Add(MakeFolderLink(12));

            await DialogService.ShowSafeAsync(new ContentDialog
            {
                Title = L("Custom ReShade Not Found"),
                Content = warnContent,
                CloseButtonText = L("OK"),
                XamlRoot = _window.Content.XamlRoot,
                RequestedTheme = ElementTheme.Dark,
            });
            return null;
        }

        // ── Picker dialog with all DLL files; pre-select the previous pick if it's still there ──
        string? previousSelection = null;
        if (_gameNameService.CustomReShadeSelection.TryGetValue(customKey, out var prevSel)
            && dllFiles.Any(f => Path.GetFileName(f).Equals(prevSel, StringComparison.OrdinalIgnoreCase)))
            previousSelection = prevSel;

        var pickerPanel = new StackPanel { Spacing = 8 };
        pickerPanel.Children.Add(MakeFolderLink(11));
        var radioButtons = new RadioButtons { MaxColumns = 1 };
        foreach (var dllPath in dllFiles.OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
            radioButtons.Items.Add(Path.GetFileName(dllPath));
        if (previousSelection != null)
        {
            var idx = radioButtons.Items.IndexOf(previousSelection);
            if (idx >= 0) radioButtons.SelectedIndex = idx;
        }
        pickerPanel.Children.Add(radioButtons);

        var pickerResult = await DialogService.ShowSafeAsync(new ContentDialog
        {
            Title = L("Select Custom ReShade"),
            PrimaryButtonText = L("Deploy"),
            CloseButtonText = L("Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = _window.Content.XamlRoot,
            RequestedTheme = ElementTheme.Dark,
            Content = new ScrollViewer { Content = pickerPanel, MaxHeight = 400 },
        });
        return pickerResult == ContentDialogResult.Primary && radioButtons.SelectedItem is string { Length: > 0 } picked
            ? picked : null;
    }

    private async Task<bool> ApplyCustomRsChannelAsync(GameCardViewModel card, string capturedName, RsChannelPick? pick)
    {
        CrashReporter.Log($"[DetailPanelBuilder.RSChannel] '{capturedName}' → Custom ReShade");
        var customKey = GameKey.FromCard(capturedName, card.Source ?? "").ToKey();
        var selectedFilename = pick != null ? pick.CustomFile : await PickCustomReShadeAsync(customKey);
        if (string.IsNullOrEmpty(selectedFilename)) return false;

        var targetCardCustom = FindCard(card, capturedName);

        if (targetCardCustom?.RequiresVulkanInstall == true)
        {
            // The layer is 64-bit
            if (VulkanLayerService.Is32BitDll(AuxInstallService.GetCustomReShadePathForFile(selectedFilename)))
            {
                CrashReporter.Log($"[DetailPanelBuilder.RSChannel] '{capturedName}': '{selectedFilename}' is 32-bit — not used for the Vulkan layer");
                _window.ShowStatusBarMessage(VulkanLayerService.Custom32BitMessage(selectedFilename), TimeSpan.FromSeconds(15));
                return false;
            }
            // Vulkan game: affects ALL Vulkan games
            if (pick == null && !await ConfirmVulkanChannelAsync(L("Changing the channel for this game will change it for ALL Vulkan games.")))
                return false;

            _gameNameService.CustomReShadeSelection[customKey] = selectedFilename;
            foreach (var vCard in await SharedVulkanCardsAsync())
            {
                _window.ViewModel.SetReShadeChannelOverride(vCard.GameName, "Custom", vCard.Source ?? "");
                _gameNameService.CustomReShadeSelection[GameKey.FromCard(vCard.GameName, vCard.Source ?? "").ToKey()] = selectedFilename;
                if (vCard.UseNormalReShade)
                    _window.ViewModel.SetUseNormalReShade(vCard, false);
                vCard.NotifyAll();
            }

            // Copy custom DLL to ProgramData Vulkan layer
            try
            {
                var customFilePath = AuxInstallService.GetCustomReShadePathForFile(selectedFilename);
                var layer64 = Path.Combine(VulkanLayerService.LayerDirectory, VulkanLayerService.LayerDllName);
                if (File.Exists(customFilePath) && File.Exists(layer64))
                    await Task.Run(() => AuxInstallService.CopyFileWithElevation(customFilePath, layer64));
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[DetailPanelBuilder] Failed to update Vulkan layer with custom ReShade — {ex.Message}");
            }
            _window.ViewModel.SaveSettingsPublic();
        }
        else
        {
            // Non-Vulkan: per-game only
            _gameNameService.CustomReShadeSelection[customKey] = selectedFilename;
            _window.ViewModel.SaveSettingsPublic();
            _window.ViewModel.SetReShadeChannelOverride(capturedName, "Custom", card.Source ?? "");
            if (targetCardCustom != null && targetCardCustom.UseNormalReShade)
                _window.ViewModel.SetUseNormalReShade(targetCardCustom, false);

            // Reinstall with custom DLLs
            if (targetCardCustom != null)
                await _window.ViewModel.InstallReShadeCommand.ExecuteAsync(targetCardCustom);
        }
        CrashReporter.Log($"[DetailPanelBuilder.RSChannel] '{capturedName}' → Custom ReShade selected: '{selectedFilename}'");

        _window.ViewModel.NotifyUpdateButtonChanged();
        QueueOverridesRebuild(capturedName); // reflects update inclusion changes
        return true;
    }

    // ── Shaders ─────────────────────────────────────────────────────────────────

    /// <summary>The Shaders dropdown value: the per-game mode, or the global setting when the game follows Global.</summary>
    internal string GetShaderModeDisplay(GameCardViewModel card)
    {
        var gameName = card.GameName;
        string mode = _window.ViewModel.GetPerGameShaderMode(gameName, card.Source ?? "");
        var key = GameKey.FromCard(gameName, card.Source ?? "").ToKey();
        bool hasPerGameOverride = _gameNameService.PerGameShaderMode.ContainsKey(key)
                               || _gameNameService.PerGameShaderMode.ContainsKey(gameName);
        if (mode == "Global" && !hasPerGameOverride)
        {
            if (_window.ViewModel.Settings.GlobalShadersOff) return "Off";
            if (_window.ViewModel.Settings.UseCustomShaders) return "Custom";
        }
        mode = ReShadeModes.Label(mode);
        return ShaderModeItems.Contains(mode) ? mode : "Global";
    }

    /// <summary>Applies a Shaders pick; "Select" and "Global + Select" open the per-game picker. False = cancelled.</summary>
    internal async Task<bool> ApplyShaderModeAsync(GameCardViewModel card, string capturedName, string selected)
    {
        CrashReporter.Log($"[DetailPanelBuilder.ShaderMode] '{capturedName}' selection changed to: '{selected}'");
        selected = ReShadeModes.FromLabel(selected);
        var settings = _window.ViewModel.Settings;
        // Custom file IDs are the user's own files: they don't fill a new per-game selection by themselves
        var globalPacks = settings.GlobalShadersOff || settings.UseCustomShaders ? new List<string>() : settings.SelectedShaderPacks.ToList();
        if (selected == "Select" || selected == ReShadeModes.GlobalSelect)
        {
            var store = card.Source ?? "";
            var own = _window.ViewModel.PerGameShaderPacks(capturedName, store);
            bool hadGlobal = ReShadeModes.IsGlobalSelect(_window.ViewModel.GetPerGameShaderMode(capturedName, store));
            List<string>? result;
            if (selected == "Select")
                result = await ShaderPopupHelper.ShowAsync(_window.Content.XamlRoot, _shaderPackService,
                    own != null ? (hadGlobal ? ReShadeModes.Union(globalPacks, own) : own)
                        : settings.SelectedShaderPacks
                            .Where(id => !id.StartsWith(ShaderPackService.CustomFilePackId, StringComparison.OrdinalIgnoreCase)).ToList(),
                    ShaderPopupHelper.PopupContext.PerGame);
            else
                result = await ShaderPopupHelper.ShowAsync(_window.Content.XamlRoot, _shaderPackService, own,
                    ShaderPopupHelper.PopupContext.PerGame, locked: globalPacks,
                    note: settings.GlobalShadersOff ? L("Global shaders are off, so this game gets only what you tick here.")
                        : settings.UseCustomShaders ? L("This game gets your own custom shaders, as chosen in Settings, plus what you tick here.")
                        : L("The greyed-out packs are the global ones. This game gets them plus what you tick here."));
            if (result == null) return false;
            _gameNameService.PerGameShaderSelection[GameKey.FromCard(capturedName, store).ToKey()] = result;
        }
        else if (selected != "Off" && selected != "Custom")
            selected = "Global";

        _window.ViewModel.SetPerGameShaderMode(capturedName, selected, card.Source ?? "");
        if (FindCard(card, capturedName) is { } target)
            await _window.ViewModel.DeployShadersForCardAsync(target);
        return true;
    }

    // ── Addons ──────────────────────────────────────────────────────────────────

    internal string GetAddonModeDisplay(GameCardViewModel card)
    {
        var mode = _window.ViewModel.GetPerGameAddonMode(card.GameName, card.Source ?? "");
        return AddonModeItems.Contains(ReShadeModes.Label(mode)) ? ReShadeModes.Label(mode) : "Global";
    }

    /// <summary>Applies an Addons pick; "Select" and "Global + Select" open the per-game picker. False = cancelled.</summary>
    internal async Task<bool> ApplyAddonModeAsync(GameCardViewModel card, string capturedName, string selected)
    {
        CrashReporter.Log($"[DetailPanelBuilder.AddonMode] '{capturedName}' selection changed to: '{selected}'");
        selected = ReShadeModes.FromLabel(selected);
        if (selected == "Select" || selected == ReShadeModes.GlobalSelect)
        {
            var store = card.Source ?? "";
            var own = _window.ViewModel.PerGameAddons(capturedName, store);
            bool hadGlobal = ReShadeModes.IsGlobalSelect(_window.ViewModel.GetPerGameAddonMode(capturedName, store));
            var global = _window.ViewModel.Settings.EnabledGlobalAddons;
            bool withGlobal = selected == ReShadeModes.GlobalSelect;
            var result = await AddonPopupHelper.ShowAsync(
                _window.Content.XamlRoot, _window.ViewModel.AddonPackServiceInstance,
                !withGlobal && hadGlobal ? ReShadeModes.ResolveAddons(ReShadeModes.GlobalSelect, own, global) : own,
                AddonPopupHelper.PopupContext.PerGame, card.InstallPath,
                locked: withGlobal ? ReShadeModes.GlobalAddonsBeside(own, global) : null);
            if (result == null) return false;
            _gameNameService.PerGameAddonSelection[GameKey.FromCard(capturedName, store).ToKey()] = result;
        }
        else if (selected != "Off")
            selected = "Global";

        _window.ViewModel.SetPerGameAddonMode(capturedName, selected, card.Source ?? "");
        _ = _window.ViewModel.DeployAddonsForCardAsync(FindCard(card, capturedName) ?? card);
        return true;
    }

    // ── Select ReShade Preset ───────────────────────────────────────────────────

    /// <summary>
    /// Opens the preset picker, copies the picked presets into the game folder and offers to install their shaders.
    /// Returns true when the shaders were installed (the Shaders mode becomes "Select").
    /// </summary>
    internal async Task<bool> PickReShadePresetAsync(GameCardViewModel card, string capturedName)
    {
        var selected = await PresetPopupHelper.ShowAsync(_window.Content.XamlRoot);
        if (selected == null || selected.Count == 0) return false;

        var targetCard = FindCard(card, capturedName);
        if (targetCard == null || string.IsNullOrEmpty(targetCard.InstallPath)) return false;

        var presetPaths = await Task.Run(() => PresetPopupHelper.CopyPresets(selected, targetCard.InstallPath));
        int count = presetPaths.Count;
        CrashReporter.Log($"[DetailPanelBuilder] Deployed {count} preset(s) to '{capturedName}'");
        if (count == 0) return false;

        var shaderResult = await DialogService.ShowSafeAsync(new ContentDialog
        {
            Title = L("Install Shaders?"),
            Content = L("Also install the required shaders and textures?"),
            PrimaryButtonText = L("Yes"),
            CloseButtonText = L("No"),
            XamlRoot = _window.Content.XamlRoot,
            RequestedTheme = ElementTheme.Dark,
        });
        if (shaderResult != ContentDialogResult.Primary) return false;

        await _window.ViewModel.ApplyPresetShadersAsync(targetCard, presetPaths);
        QueueOverridesRebuild(capturedName); // notes show the new "Select" mode
        return true;
    }

    // ── ReShade DLL name ────────────────────────────────────────────────────────

    /// <summary>
    /// The ReShade DLL name dropdown's items ("--------" = default name first; names used by Display Commander or
    /// OptiScaler left out) and the saved name.
    /// </summary>
    internal (string[] Items, string Selected) GetRsDllNameChoices(GameCardViewModel card)
    {
        const string sentinel = DllOverrideService.PlaceholderName;
        var cfg = _window.ViewModel.GetDllOverride(card.GameName);
        var excluded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrEmpty(cfg?.DcFileName)) excluded.Add(cfg.DcFileName);
        if (!string.IsNullOrEmpty(cfg?.OsFileName)) excluded.Add(cfg.OsFileName);
        if (!string.IsNullOrEmpty(card.OsInstalledFile)) excluded.Add(card.OsInstalledFile);

        var current = cfg?.ReShadeFileName ?? "";
        var items = ReservedDllNames.Allowed(card.GameName, DllOverrideConstants.CommonDllNames.Where(n => !excluded.Contains(n)))
            .Prepend(sentinel).ToList();
        if (string.IsNullOrEmpty(current)) return (items.ToArray(), sentinel);
        var match = items.FirstOrDefault(n => n.Equals(current, StringComparison.OrdinalIgnoreCase));
        if (match == null) { items.Add(current); match = current; }
        return (items.ToArray(), match);
    }

    /// <summary>
    /// Saves a ReShade DLL name and renames the installed DLL ("--------" = back to the default name).
    /// Returns why the name can't be used (nothing changed), or null.
    /// </summary>
    internal string? ApplyRsDllName(GameCardViewModel card, string capturedName, string rsName)
    {
        if (AuxInstallService.HasBridgeReShade(card.InstallPath)) return AuxInstallService.BridgeReShadeMessage;
        var cfg = _window.ViewModel.GetDllOverride(capturedName);
        var dcName = cfg?.DcFileName ?? "";

        // -------- = clear RS override, revert DLL to default name
        if (rsName == DllOverrideService.PlaceholderName)
        {
            // Nothing is saved when ReShade can't take its default name: it stays installed under the name it has
            if (_window.ViewModel.RevertReShadeName(card) is { } revertError) return revertError;
            // Clear RS from config — keep DC/OS if set
            _window.ViewModel.SetDllOverrideNames(card.GameName, "", dcName);
            if (!_window.ViewModel.HasDllOverride(capturedName))
                card.DllOverrideEnabled = false;
            return null;
        }

        CrashReporter.Log($"[DetailPanelBuilder] RS DLL name changed → '{rsName}' for '{capturedName}'");

        // Collision guard: block if RS name matches the installed OS name
        var osInstalledName = !string.IsNullOrEmpty(card.OsInstalledFile) ? card.OsInstalledFile : cfg?.OsFileName;
        if (!string.IsNullOrEmpty(osInstalledName) && rsName.Equals(osInstalledName, StringComparison.OrdinalIgnoreCase))
        {
            CrashReporter.Log($"[DetailPanelBuilder] Blocking RS DLL selection '{rsName}' — collides with OS name for '{capturedName}'.");
            return L("That name is used by OptiScaler in this game.");
        }
        if (CustomDllService.IsCustomDllFile(card.InstallPath, rsName))
        {
            CrashReporter.Log($"[DetailPanelBuilder] Blocking RS DLL selection '{rsName}' — a custom DLL uses it in '{capturedName}'.");
            return L("{0} is used by {1} in this game. Choose another DLL name for ReShade, or remove {1} first.", rsName, L("Custom DLLs"));
        }
        if (LumaService.HasStandaloneLuma(card.InstallPath))
        {
            // Standalone Luma loads ReShade from ReShade64.dll / ReShade32.dll; any other name wouldn't load
            CrashReporter.Log($"[DetailPanelBuilder] Blocking RS DLL selection '{rsName}' — standalone Luma loads ReShade in '{capturedName}'.");
            return L("Luma loads ReShade in this game, so ReShade has to keep the name Luma looks for.");
        }
        if (ReservedDllNames.IsReserved(card.GameName, rsName))
        {
            CrashReporter.Log($"[DetailPanelBuilder] Blocking RS DLL selection — {ReservedDllNames.Explain(card.GameName, rsName)}");
            return ReservedDllNames.Explain(card.GameName, rsName);
        }

        var error = _window.ViewModel.HasDllOverride(capturedName)
            ? _window.ViewModel.UpdateDllOverrideNames(card, rsName, dcName)
            : _window.ViewModel.EnableDllOverride(card, rsName, dcName);
        if (error != null) return error;
        card.NotifyAll();
        return null;
    }
}
