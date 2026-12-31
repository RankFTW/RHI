using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander.ViewModels;

/// <summary>
/// DXVK install, uninstall, update, and configuration command handlers.
/// Requirements: 10.1, 10.2, 10.3, 10.4, 9.3, 9.4, 22.1
/// </summary>
public partial class MainViewModel
{
    internal static bool RestoreDxvkCard(GameCardViewModel card, DxvkInstalledRecord record, Func<string, bool> exists)
    {
        card.DxvkRecord = record;
        var repair = DxvkService.NeedsDx8Repair(card.InstallPath, record, exists)
            || (!DxvkService.RecordOwnsD3d8(record) && DxvkService.RecordOwnsD3d9(record)
                && DxvkService.InstallApi(card, record) == GraphicsApiType.DirectX8);
        card.DxvkStatus = repair ? GameStatus.UpdateAvailable : GameStatus.Installed;
        card.DxvkInstalledVersion = repair ? null : record.DxvkVersion;
        if (repair)
        {
            card.GraphicsApi = GraphicsApiType.DirectX8;
            card.DetectedApis.Add(GraphicsApiType.DirectX8);
            card.VulkanRenderingPath = "DirectX";
        }
        return !repair;
    }

    internal static void RememberDxvkNativeApi(GameCardViewModel card, DxvkInstalledRecord record)
    {
        // A DX8 wrapper needs d3d9.dll too. It is not evidence of a DX9 game.
        if (DxvkService.RecordOwnsD3d8(record))
            card.DetectedApis.Add(GraphicsApiType.DirectX8);
        else if (card.GraphicsApi is GraphicsApiType.DirectX8 or GraphicsApiType.DirectX9 or GraphicsApiType.DirectX10)
            card.DetectedApis.Add(card.GraphicsApi);
        else if (!card.DetectedApis.Any(a => a is GraphicsApiType.DirectX8 or GraphicsApiType.DirectX9 or GraphicsApiType.DirectX10))
            card.DetectedApis.Add(GraphicsApiType.DirectX9);
    }

    // ── DXVK Install ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Installs DXVK for the given game card.
    /// Shows a first-time warning dialog if not yet acknowledged this session.
    /// Sets <c>DxvkIsInstalling</c> during the operation to disable controls.
    /// </summary>
    public Task InstallDxvkAsync(GameCardViewModel card, Microsoft.UI.Xaml.XamlRoot? xamlRoot = null)
        => InstallDxvkCoreAsync(card, xamlRoot, null);

    // The control pipe returns both warnings before the user confirms. Don't show a second modal
    // or persist a requested variant before the paired installation actually succeeds.
    internal Task InstallConfirmedDxvkAsync(GameCardViewModel card, DxvkVariant variant)
        => InstallDxvkCoreAsync(card, null, variant);

    private async Task InstallDxvkCoreAsync(GameCardViewModel card, Microsoft.UI.Xaml.XamlRoot? xamlRoot, DxvkVariant? confirmedVariant)
    {
        if (string.IsNullOrEmpty(card.InstallPath)) return;

        // Check for manifest-driven install warning
        if (confirmedVariant == null && !await CheckInstallWarningAsync(card, "dxvk")) return;

        // ── DXVK warning (shown unless user has opted out via checkbox) ─────────
        if (xamlRoot != null && !_settingsViewModel.DxvkWarningDismissed)
        {
            var dontShowAgain = new CheckBox
            {
                Content = L("Don't show this warning again"),
                Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush),
                Margin = new Microsoft.UI.Xaml.Thickness(0, 8, 0, 0),
            };

            var contentPanel = new StackPanel();
            contentPanel.Children.Add(new TextBlock
            {
                Text = L("⚠ ADVANCED FEATURE — USE AT YOUR OWN RISK\n\n"
                    + "DXVK is an unofficial DirectX-to-Vulkan translation layer.\n"
                    + "No support will be provided if a game is not compatible.\n\n"
                    + "WHO SHOULD USE THIS:\n"
                    + "• Primarily benefits older DX8/DX9 games (e.g. FFXIV, Morrowind)\n"
                    + "• Enables ReShade compute shaders on games that don't support them natively\n"
                    + "• Can reduce CPU-bound stuttering in older titles\n\n"
                    + "IMPORTANT WARNINGS:\n"
                    + "• Anti-cheat games may ban players using DXVK\n"
                    + "• Game overlays (Steam, NVIDIA, RTSS) may conflict or stop working\n"
                    + "• Exclusive fullscreen is blocked — use borderless windowed\n"
                    + "• First launch will be slow due to shader compilation (improves on subsequent runs)\n"
                    + "• Some games may crash or have graphical glitches with DXVK\n\n"
                    + "Do you want to continue?"),
                TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap,
                Foreground = UIFactory.Brush(ResourceKeys.TextPrimaryBrush),
                FontSize = 13,
            });
            contentPanel.Children.Add(dontShowAgain);

            var warningDialog = new ContentDialog
            {
                Title = L("⚠ DXVK Warning"),
                Content = contentPanel,
                PrimaryButtonText = L("Continue"),
                CloseButtonText = L("Cancel"),
                XamlRoot = xamlRoot,
                RequestedTheme = Microsoft.UI.Xaml.ElementTheme.Dark,
            };

            var result = await DialogService.ShowSafeAsync(warningDialog);
            if (result != ContentDialogResult.Primary) return;

            if (dontShowAgain.IsChecked == true)
            {
                _settingsViewModel.DxvkWarningDismissed = true;
                SaveSettingsPublic();
            }
        }

        // ── Install ──────────────────────────────────────────────────────
        var resolvedVariant = confirmedVariant ?? ResolveDxvkVariant(card.GameName, card.Source ?? "");

        card.DxvkIsInstalling = true;
        card.DxvkActionMessage = L("Installing DXVK...");
        card.DxvkProgress = 0;
        try
        {
            // A name another component's file uses (an Extras mod, ASI Loader, ...): DXVK would replace that file,
            // and removing the other component would then delete DXVK's
            var held = DxvkService.FindHeldName(card, card.DxvkRecord ?? _dxvkService.FindRecord(card.GameName, card.InstallPath), GetRhiDllOwners(card));
            if (held is { } h)
            {
                card.DxvkActionMessage = L("{0} is used by {1} in this game. Remove it first, then install DXVK.", h.Name, h.Owner);
                _crashReporter.Log($"[MainViewModel.InstallDxvkAsync] '{card.GameName}': {h.Name} is used by {h.Owner} — not installing DXVK");
                card.NotifyAll();
                RequestDetailPanelRebuild?.Invoke(card);
                return;
            }

            bool installed = await _dxvkService.InstallAsync(card, resolvedVariant,
                GetLiliumPreset(card.GameName, card.Source ?? ""),
                new Progress<(string message, double percent)>(p =>
                {
                    card.DxvkActionMessage = p.message;
                    card.DxvkProgress = p.percent;
                }),
                screenshotSavePath: BuildScreenshotSavePath(card.GameName),
                overlayHotkey: _settingsViewModel.OverlayHotkey,
                screenshotHotkey: _settingsViewModel.EffectiveReShadeScreenshotHotkey,
                reShadeRestore: ReShadeRestoreForDxvk(card));
            if (!installed)
            {
                // The service reported why through progress. Don't mark the card as DXVK / Vulkan
                // or save the variant: nothing new was installed.
                _crashReporter.Log($"[MainViewModel.InstallDxvkAsync] DXVK install failed for '{card.GameName}' — card left as it was");
                card.NotifyAll();
                // Putting ReShade back after a failure leaves its shaders out: same as after an uninstall
                if (card.RsStatus == GameStatus.Installed && !string.IsNullOrEmpty(card.InstallPath))
                    await DeployShadersForCardAsync(card);
                // A standard-mode install may have switched ReShade before it failed; the panel is imperative
                RequestDetailPanelRebuild?.Invoke(card);
                return;
            }

            card.DxvkActionMessage = L("✅ DXVK installed!");
            card.DxvkEnabled = true; // must be set so RequiresVulkanInstall returns true for DX11
            card.NotifyAll();
            card.FadeMessage(m => card.DxvkActionMessage = m, card.DxvkActionMessage);

            // Persist the installed variant as a per-game override so future update checks
            // and Update All always use the correct variant regardless of the global setting.
            // Same pattern as OptiScaler's variantHint persistence.
            SetDxvkVariantOverride(card.GameName, resolvedVariant.ToString(), card.Source ?? "");

            SaveLibrary();

            // Persist Vulkan rendering path if direct DX9 mode switched the game to Vulkan
            // Persist Vulkan rendering path for any DXVK install that switched to Vulkan —
            // not just DX9 (d3d9.dll) but also DX10/DX11 (dxgi.dll / d3d11.dll).
            if (card.DxvkStatus == GameStatus.Installed && card.VulkanRenderingPath == "Vulkan")
                SetVulkanRenderingPath(card.GameName, "Vulkan", card.Source ?? "");

            // Deploy shaders — DXVK sets up a Vulkan ReShade environment so the
            // reshade-shaders folder is needed even when ReShade wasn't installed before.
            if (!string.IsNullOrEmpty(card.InstallPath))
                await DeployShadersForCardAsync(card);

            // Rebuild the detail panel — DXVK install changes GraphicsApi, RsStatus, and badge.
            // Clear DxvkIsInstalling first so BuildDxvkRow doesn't snapshot "Installing...".
            card.DxvkIsInstalling = false;
            RequestDetailPanelRebuild?.Invoke(card);
        }
        catch (Exception ex)
        {
            card.DxvkActionMessage = L("❌ Install failed: {0}", ex.Message);
            _crashReporter.WriteCrashReport("InstallDxvk", ex, note: $"Game: {card.GameName}");
            card.DxvkIsInstalling = false;
            RequestDetailPanelRebuild?.Invoke(card);
        }
        finally
        {
            card.DxvkIsInstalling = false;
        }
    }

    /// <summary>The ReShade a DX10/DX11 game gets back when DXVK leaves it: what a normal install in this game would use.</summary>
    private DxvkReShadeRestore ReShadeRestoreForDxvk(GameCardViewModel card) => new(
        Channel: ReShadeInstallChannel(card),
        UseNormalReShade: card.UseNormalReShade,
        FileName: ResolveRsDllNameForAsiOff(card),
        ScreenshotSavePath: BuildScreenshotSavePath(card.GameName),
        OverlayHotkey: _settingsViewModel.OverlayHotkey,
        ScreenshotHotkey: _settingsViewModel.EffectiveReShadeScreenshotHotkey);

    // ── DXVK Uninstall ────────────────────────────────────────────────────────────

    /// <summary>
    /// Uninstalls DXVK from the given game card.
    /// Removes deployed DLLs, restores backups, and cleans up the tracking record.
    /// Returns false when nothing was removed (game running, or the uninstall failed); true when it was
    /// removed or there was nothing to remove.
    /// </summary>
    /// <param name="deployShaders">False when ReShade is removed next: the shaders are copied in the background.</param>
    public async Task<bool> UninstallDxvkAsync(GameCardViewModel card, bool deployShaders = true)
    {
        if (string.IsNullOrEmpty(card.InstallPath)) return true; // no folder = nothing of DXVK's to remove

        card.DxvkIsInstalling = true;
        card.DxvkActionMessage = L("Removing DXVK...");
        try
        {
            var wasDx8 = DxvkService.RecordOwnsD3d8(card.DxvkRecord ?? _dxvkService.FindRecord(card.GameName, card.InstallPath));
            var failed = await _dxvkService.UninstallAsync(card, ReShadeRestoreForDxvk(card));
            if (failed != null)
            {
                // Record and files kept: the card stays as installed
                card.DxvkActionMessage = failed;
                card.NotifyAll();
                return false;
            }
            card.DxvkEnabled = false; // must be cleared so RequiresVulkanInstall returns false after uninstall

            // Clear persisted Vulkan rendering path
            SetVulkanRenderingPath(card.GameName, "DirectX", card.Source ?? "");

            // Re-resolve the API now that DXVK DLLs are gone — skip the Vulkan override
            // so we get the original native API (DX9, DX11, etc.) back.
            if (!string.IsNullOrEmpty(card.InstallPath))
            {
                card.DetectedApis = _DetectAllApisForCard(card.InstallPath, card.GameName, card.Source, card.DetectedGame?.SteamAppId);
                var nativeApi = DetectGraphicsApi(card.InstallPath, EngineType.Unknown, card.GameName, card.Source, card.DetectedGame?.SteamAppId);
                if (wasDx8 && GetApiOverride(card.GameName, card.Source ?? "") is not { Count: > 0 })
                {
                    card.DetectedApis.Add(GraphicsApiType.DirectX8);
                    nativeApi = GraphicsApiType.DirectX8;
                }
                card.IsDualApiGame = GraphicsApiDetector.IsDualApi(card.DetectedApis);
                card.GraphicsApi = nativeApi;
                var nativeSet = new System.Collections.Generic.HashSet<GraphicsApiType>(card.DetectedApis);
                nativeSet.Remove(GraphicsApiType.Vulkan);
                if (nativeSet.Count == 0) nativeSet.Add(nativeApi);
                CacheGameApi(card.InstallPath, nativeApi, nativeSet);
                SaveGameApiCache();
            }
            
            card.DxvkActionMessage = L("✖ DXVK removed.");
            card.NotifyAll();
            card.FadeMessage(m => card.DxvkActionMessage = m, card.DxvkActionMessage);
            SaveLibrary();

            // Deploy shaders now that ReShade is back as DX proxy
            if (deployShaders && card.RsStatus == GameStatus.Installed && !string.IsNullOrEmpty(card.InstallPath))
                await DeployShadersForCardAsync(card);

            // Rebuild the detail panel — uninstall reverts GraphicsApi and RS state.
            // Clear DxvkIsInstalling first so BuildDxvkRow doesn't snapshot "Installing...".
            card.DxvkIsInstalling = false;
            RequestDetailPanelRebuild?.Invoke(card);
            return true;
        }
        catch (Exception ex)
        {
            card.DxvkActionMessage = L("❌ Uninstall failed: {0}", ex.Message);
            _crashReporter.WriteCrashReport("UninstallDxvk", ex, note: $"Game: {card.GameName}");
            return false;
        }
        finally
        {
            card.DxvkIsInstalling = false;
        }
    }

    // Keep sync wrapper for callers that pass it as a delegate (bitness change handler etc.)
    public void UninstallDxvk(GameCardViewModel card) => _ = UninstallDxvkAsync(card);

    // ── DXVK Update ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Updates DXVK for the given game card.
    /// Re-stages the latest release if needed and re-deploys DLLs.
    /// </summary>
    public async Task UpdateDxvkAsync(GameCardViewModel card)
    {
        if (string.IsNullOrEmpty(card.InstallPath)) return;

        card.DxvkIsInstalling = true;
        card.DxvkActionMessage = L("Updating DXVK...");
        card.DxvkProgress = 0;
        try
        {
            var resolvedVariant = ResolveDxvkVariant(card.GameName, card.Source ?? "");
            bool updated = await _dxvkService.UpdateAsync(card, resolvedVariant,
                GetLiliumPreset(card.GameName, card.Source ?? ""),
                new Progress<(string message, double percent)>(p =>
                {
                    card.DxvkActionMessage = p.message;
                    card.DxvkProgress = p.percent;
                }));

            if (!updated)
            {
                // The service reported why through progress; the update stays on offer
                _crashReporter.Log($"[MainViewModel.UpdateDxvkAsync] DXVK update failed for '{card.GameName}'");
                return;
            }

            card.DxvkActionMessage = L("✅ DXVK updated!");
            card.DxvkStatus = GameStatus.Installed;
            card.NotifyAll();
            card.FadeMessage(m => card.DxvkActionMessage = m, card.DxvkActionMessage);

            // Re-persist the variant — ensures per-game override is locked in even when
            // it previously fell through to the global default.
            SetDxvkVariantOverride(card.GameName, resolvedVariant.ToString(), card.Source ?? "");

            SaveLibrary();
        }
        catch (Exception ex)
        {
            card.DxvkActionMessage = L("❌ Update failed: {0}", ex.Message);
            _crashReporter.WriteCrashReport("UpdateDxvk", ex, note: $"Game: {card.GameName}");
        }
        finally
        {
            card.DxvkIsInstalling = false;
        }
    }

    // ── DXVK Copy dxvk.conf ───────────────────────────────────────────────────────

    /// <summary>
    /// Copies the dxvk.conf template to the game directory.
    /// Returns null on success, otherwise a short reason it failed.
    /// </summary>
    public string? CopyDxvkConf(GameCardViewModel card)
    {
        if (string.IsNullOrEmpty(card.InstallPath)) return L("The game folder wasn't found.");
        var store = card.Source ?? "";
        return _dxvkService.CopyConfToGame(card, ResolveDxvkVariant(card.GameName, store), GetLiliumPreset(card.GameName, store));
    }

    // ── DXVK Toggle Handler ───────────────────────────────────────────────────────

    /// <summary>
    /// Handles the DxvkEnabled toggle change.
    /// When toggled ON, triggers the DXVK install flow.
    /// When toggled OFF, triggers the DXVK uninstall flow.
    /// </summary>
    public async Task HandleDxvkToggleAsync(GameCardViewModel card, bool enabled, Microsoft.UI.Xaml.XamlRoot? xamlRoot = null)
    {
        // RenoDX's Source engine mod runs DXVK through ReShade's proxy; RHI's DXVK install would remove that
        if (enabled && card.Mod?.IsGenericSource == true && card.InstalledRecord != null && card.DxvkRecord == null)
        {
            card.DxvkEnabled = false;
            card.DxvkActionMessage = L("The RenoDX Source mod already sets up DXVK for this game.");
            _crashReporter.Log($"[MainViewModel.HandleDxvkToggleAsync] '{card.GameName}': skipped, Source mod's DXVK proxy is installed");
            return;
        }

        card.DxvkEnabled = enabled;

        if (enabled)
        {
            await InstallDxvkAsync(card, xamlRoot);

            // If install failed (status didn't change to Installed), revert the toggle
            if (card.DxvkStatus != GameStatus.Installed && card.DxvkStatus != GameStatus.UpdateAvailable)
            {
                card.DxvkEnabled = false;
            }
        }
        else
        {
            if (!await UninstallDxvkAsync(card))
            {
                // Nothing removed (game running): DXVK is still installed, keep the toggle and API as they are
                card.DxvkEnabled = true;
                card.NotifyAll();
                return;
            }

            // UninstallDxvkAsync already restored the native API, updated its cache and deployed shaders.
        }

        SaveLibrary();

        // Rebuild the detail/overrides panel so the Update Inclusion section
        // picks up the new DxvkEnabled state immediately.
        card.NotifyAll();
    }
}
