// DetailPanelBuilder.Extras.Unlocks.cs — Extras section: MFG Ada unlock and DLSS Enabler rows, DLSS Enabler DLL picker.

using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;
using RenoDXCommander.ViewModels;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Windows.Foundation;

namespace RenoDXCommander;

public partial class DetailPanelBuilder
{
    private void BuildMfgAdaUnlockRow(GameCardViewModel card, StackPanel body)
    {
        _window.ViewModel.SetLastUiAction($"BuildMfgAdaUnlockRow({card.GameName})");
        var gameName    = card.GameName;
        var store       = card.Source ?? "";
        var installPath = card.InstallPath ?? "";

        // Use cached state from card instead of File.Exists on UI thread
        bool isInstalled   = card.MfgAdaInstalled;
        var  blocker       = ExtraBlocker(card, ExtraKind.MfgUnlockAddon);
        var  mfgUnlockSvc  = App.Services.GetRequiredService<MfgUnlockService>();
        var  detected      = isInstalled && !string.IsNullOrEmpty(installPath)
            ? MfgUnlockService.DetectInstall(installPath)
            : new MfgUnlockInstallInfo(MfgUnlockInstallKind.None, null, null);

        var   addonVersion = detected.Version
            ?? (detected.Kind == MfgUnlockInstallKind.Standalone ? mfgUnlockSvc.StandaloneStagedVersion
                : detected.Kind == MfgUnlockInstallKind.Helper32 ? mfgUnlockSvc.Helper32StagedVersion
                : AddonPackService.LoadAddonVersion("MFG Ada Unlock"));
        string statusText  = isInstalled ? (string.IsNullOrEmpty(addonVersion) ? L("Installed") : $"v{addonVersion}") : L("Ready");
        string statusColor = isInstalled ? "#5ECB7D" : "#A0AABB";

        var row = new Grid { ColumnSpacing = 8 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(PanelColW(1, 0, 350, _window.ExtrasContainer.ActualWidth)) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });

        // Col 0 — label
        var label = new TextBlock
        {
            Text = "MFG Unlock",
            FontSize = 12,
            Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush),
            VerticalAlignment = VerticalAlignment.Center,
        };
        ToolTipService.SetToolTip(label, L("MFG Unlock — DLSS multi frame generation (3x to 6x) on RTX 40, DLSS frame generation on RTX 20 and 30 (experimental), Intel XeSS multi frame generation (XeMFG, 2x to 6x) on RTX 20 to 50, and NVIDIA's DLSS 5 neural rendering.") + "\n"
            + L("Install modes: installs as a ReShade add-on when ReShade is already in the game, or as a standalone DLL (no ReShade needed) when it isn't. For 32-bit DirectX 9/11 games, installs the 32-bit helper package (requires DXVK).") + "\n"
            + L("Methods: DLSS-G (NVIDIA's generator), XeMFG DLSS-G (Intel's model inside the game's DLSS frame generation) and XeMFG (Intel's model with its own presentation).") + "\n"
            + L("Game") + ": " + L("Games with DLSS Frame Generation, 64-bit DirectX 11/12 and Vulkan games without DLSS (Add frame generation, experimental), and 32-bit DirectX 9/11 games with DXVK (experimental). DLSS 5 works in 64-bit DirectX 12 and Vulkan games.") + "\n"
            + L("API") + ": " + L("64-bit DirectX 11, DirectX 12 and Vulkan; 32-bit DirectX 9 and DirectX 11 (via DXVK). Not for games with anti-cheat."));
        Grid.SetColumn(label, 0);
        row.Children.Add(label);

        // Col 1 — status
        var statusBlock = new TextBlock
        {
            Text = statusText,
            FontSize = 12,
            Foreground = UIFactory.GetBrush(statusColor),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalTextAlignment = Microsoft.UI.Xaml.TextAlignment.Center,
            TextDecorations = isInstalled ? Windows.UI.Text.TextDecorations.Underline : Windows.UI.Text.TextDecorations.None,
        };
        if (isInstalled)
        {
            string modeNote = detected.Kind switch
            {
                MfgUnlockInstallKind.Standalone => L("Installed as standalone DLL ({0}, no ReShade)", detected.DeployedDllName ?? ""),
                MfgUnlockInstallKind.Helper32   => L("Installed as 32-bit helper (requires DXVK)"),
                _                               => L("Installed as ReShade add-on"),
            };
            ToolTipService.SetToolTip(statusBlock, modeNote + "\n" + L("Click to open GitHub releases"));
            statusBlock.PointerPressed += (s, e) =>
                _ = Windows.System.Launcher.LaunchUriAsync(new Uri("https://github.com/mavismmg/MFGAdaUnlock-RenoDx/releases"));
            AttachLinkCursor(statusBlock);
        }
        Grid.SetColumn(statusBlock, 1);
        row.Children.Add(statusBlock);

        // Col 2 — Info button (always blue)
        var infoBtn = new Button
        {
            Content = L("Info"),
            FontSize = 11,
            Padding = new Thickness(6, 2, 6, 2),
            Width = 36,
            Height = 32,
            Background = UIFactory.Brush(ResourceKeys.AccentBlueBgBrush),
            Foreground = UIFactory.Brush(ResourceKeys.AccentBlueBrush),
            BorderBrush = UIFactory.Brush(ResourceKeys.AccentBlueBorderBrush),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
        };
        ToolTipService.SetToolTip(infoBtn, L("Open MFG Unlock GitHub page"));
        infoBtn.Click += (s, e) =>
            _ = Windows.System.Launcher.LaunchUriAsync(new Uri("https://github.com/mavismmg/MFGAdaUnlock-RenoDx"));
        Grid.SetColumn(infoBtn, 2);
        row.Children.Add(infoBtn);

        // Col 3 — Install button
        // 32-bit games: supported for DirectX 9 and DirectX 11 (via DXVK + mfgunlock-32bit.zip).
        var rowApis = new HashSet<GraphicsApiType>(card.DetectedApis ?? new HashSet<GraphicsApiType>()) { card.GraphicsApi };
        bool is32BitUnsupported = card.Is32Bit
            && !rowApis.Contains(GraphicsApiType.DirectX9)
            && !rowApis.Contains(GraphicsApiType.DirectX11)
            && card.GraphicsApi != GraphicsApiType.Unknown;
        string unsupported32BitText = L("32-bit MFG Unlock works in DirectX 9 and DirectX 11 games (with DXVK) only.");
        string btnLabel;
        bool btnEnabled = true;
        if (is32BitUnsupported)
        {
            btnLabel   = L("DX9 / DX11 only");
            btnEnabled = false;
        }
        else
        {
            btnLabel = isInstalled ? "↺  " + L("Reinstall") + " MFG Unlock" : "⬇  " + L("Install") + " MFG Unlock";
        }

        var installBtn = new Button
        {
            Content = btnLabel,
            FontSize = 12,
            Height = 32,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            CornerRadius = new CornerRadius(8),
            Background = isInstalled ? UIFactory.GetBrush("#182840") : UIFactory.Brush(ResourceKeys.AccentBlueBgBrush),
            Foreground = isInstalled ? UIFactory.GetBrush("#7AACDD") : UIFactory.Brush(ResourceKeys.AccentBlueBrush),
            BorderBrush = isInstalled ? UIFactory.GetBrush("#2A4468") : UIFactory.Brush(ResourceKeys.AccentBlueBorderBrush),
            BorderThickness = new Thickness(1),
            IsEnabled = btnEnabled,
            Opacity = btnEnabled ? 1.0 : 0.35,
        };

        if (is32BitUnsupported)
        {
            ToolTipService.SetToolTip(installBtn, unsupported32BitText);
            ToolTipService.SetToolTip(label, $"{ToolTipService.GetToolTip(label)}\n\n{unsupported32BitText}");
        }
        else if (blocker is { } mfgBlocker)
            ApplyExtraBlock(installBtn, label, ExtraKind.MfgUnlockAddon, mfgBlocker);

        installBtn.Click += (s, e) => UIFactory.Safe(async () => {
            if (string.IsNullOrEmpty(installPath) || is32BitUnsupported) return;
            await InstallMfgAdaCoreAsync(card, installBtn, btnLabel, installBtn.XamlRoot);
        });
        Grid.SetColumn(installBtn, 3);
        row.Children.Add(installBtn);

        // Col 4 — Cog
        var cogBtn = CogDialog.MakeCogButton(L("MFG Unlock settings"));
        if (is32BitUnsupported)
        {
            cogBtn.IsEnabled = false;
            cogBtn.Opacity   = 0.35;
        }
        cogBtn.Click += async (s, e) =>
        {
            try
            {
                var cog = new CogDialog("MFG Unlock", _window.Content.XamlRoot);
                Func<Task>? postCloseAction = null;
                BuildMfgAdaCogContent(cog, card, action =>
                {
                    postCloseAction = action;
                    cog.Dialog?.Hide();
                });
                AddHideExtraSection(cog, ExtraIds.MfgUnlock);
                await cog.ShowAsync();
                if (postCloseAction != null)
                    await postCloseAction();
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[BuildMfgAdaUnlockRow] Settings dialog failed — {ex.Message}");
            }
        };
        Grid.SetColumn(cogBtn, 4);
        row.Children.Add(cogBtn);

        // Col 5 — Remove button
        var removeBtn = new Button
        {
            Width = 36,
            Height = 32,
            Padding = new Thickness(0),
            Background = UIFactory.Brush(ResourceKeys.AccentRedBgBrush),
            Foreground = UIFactory.Brush(ResourceKeys.AccentRedBrush),
            BorderBrush = UIFactory.Brush(ResourceKeys.AccentPurpleBorderBrush),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Content = new TextBlock { Text = "✕", FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, Foreground = UIFactory.Brush(ResourceKeys.AccentRedBrush) },
            Opacity = isInstalled ? 1.0 : 0,
            IsHitTestVisible = isInstalled,
        };
        ToolTipService.SetToolTip(removeBtn, L("Remove MFG Unlock from this game"));
        removeBtn.Click += (s, e) =>
        {
            if (string.IsNullOrEmpty(installPath)) return;
            UninstallMfgAdaCore(card);
        };
        Grid.SetColumn(removeBtn, 5);
        row.Children.Add(removeBtn);

        body.Children.Add(row);
    }

    private const string MfgAdaDeployFileName = "renodx-mfgunlock.addon64";

    private static string MfgAdaStagedPath => RhiPaths.Combine("addons", "MFG Ada Unlock.addon64");

    /// <summary>
    /// The MFG Unlock install button's work (shared with Tune presets):
    /// - 32-bit DX9/DX11 games: deploys mfgunlock-32bit.zip (vulkan-1.dll + MFGUnlock-Helper64\) without ReShade.
    /// - 64-bit games: if ReShade is already installed (or requestedOption == "addon"), installs renodx-mfgunlock.addon64;
    ///   otherwise installs mfgunlock-standalone.dll (no ReShade required!).
    /// Never leaves both the ReShade add-on and standalone DLL installed at the same time.
    /// </summary>
    private async Task<string?> InstallMfgAdaCoreAsync(GameCardViewModel card, Button? installBtn, string btnLabel, XamlRoot? xamlRoot, string? requestedOption = null)
    {
        const string DeployFileName = MfgAdaDeployFileName;
        var stagedPath   = MfgAdaStagedPath;
        var installPath  = card.InstallPath ?? "";
        var mfgUnlockSvc = App.Services.GetRequiredService<MfgUnlockService>();
        // Anti-cheat games: warn (Continue / Cancel), don't block
        if (!await ConfirmAntiCheatAsync(card, "MFG Unlock", AntiCheatNoticeKey.MfgUnlock, xamlRoot)) return TuneCancelled;
        if (installBtn != null)
        {
            installBtn.IsEnabled = false;
            installBtn.Content   = L("Downloading...");
        }
        try
        {
            // ── 32-bit DX9/DX11 helper package (mfgunlock-32bit.zip + DXVK + Streamline + XeSS) ──
            if (card.Is32Bit)
            {
                // Auto-install DXVK x32 if missing so 32-bit MFG Unlock is a true 1-click install
                if (!card.IsDxvkInstalled && card.IsDxvkToggleVisible && card.IsDxvkToggleEnabled)
                {
                    if (installBtn != null) _window.DispatcherQueue?.TryEnqueue(() => installBtn.Content = L("Installing DXVK..."));
                    var dxvkErr = await InstallDxvkForTuneAsync(card, "", xamlRoot);
                    if (dxvkErr == TuneCancelled)
                    {
                        if (installBtn != null) _window.DispatcherQueue?.TryEnqueue(() => { installBtn.Content = btnLabel; installBtn.IsEnabled = true; });
                        return TuneCancelled;
                    }
                    if (dxvkErr != null)
                        CrashReporter.Log($"[BuildMfgAdaUnlockRow] 32-bit DXVK auto-install note: {dxvkErr}");
                }

                if (installBtn != null) _window.DispatcherQueue?.TryEnqueue(() => installBtn.Content = L("Downloading..."));
                if (!await mfgUnlockSvc.EnsureHelper32StagedAsync().ConfigureAwait(false))
                {
                    var err = mfgUnlockSvc.LastError ?? L("MFG Unlock 32-bit couldn't be downloaded. Try again.");
                    if (installBtn != null) _window.DispatcherQueue?.TryEnqueue(() => { installBtn.Content = btnLabel; installBtn.IsEnabled = true; });
                    return err;
                }
                if (installBtn != null) _window.DispatcherQueue?.TryEnqueue(() => installBtn.Content = L("Installing..."));
                if (!mfgUnlockSvc.InstallHelper32(installPath))
                {
                    if (installBtn != null) _window.DispatcherQueue?.TryEnqueue(() => { installBtn.Content = btnLabel; installBtn.IsEnabled = true; });
                    return L("MFG Unlock 32-bit couldn't be installed.");
                }

                // Deploy NVIDIA Streamline 2.14.16 + DLSS/DLSS-G into MFGUnlock-Helper64\MFGUnlock-Streamline\
                var helperDir = Path.Combine(installPath, MfgUnlockService.Helper32Folder);
                if (!MfgUnlockService.HasStreamlineRuntime(helperDir))
                {
                    if (installBtn != null) _window.DispatcherQueue?.TryEnqueue(() => installBtn.Content = L("Installing Streamline files..."));
                    await MfgUnlockService.DeployStreamlineRuntimeAsync(helperDir, _dlssStreamlineService).ConfigureAwait(false);
                }

                // Deploy Intel XeSS files into MFGUnlock-Helper64\ for XeMFG
                if (installBtn != null) _window.DispatcherQueue?.TryEnqueue(() => installBtn.Content = L("Installing XeSS files..."));
                var mfgSvc32 = App.Services.GetRequiredService<Rtx40MfgService>();
                await mfgSvc32.EnsureXessStagingAsync().ConfigureAwait(false);
                mfgSvc32.DeployAdaXessFiles(helperDir);

                _window.DispatcherQueue?.TryEnqueue(() =>
                {
                    card.SetMfgState(mfgAdaInstalled: true, mfgAdaRtx40Conflict: card.Rtx40MfgInstalled, rtx40MfgInstalled: card.Rtx40MfgInstalled);
                    RequestExtrasRebuild(card);
                });
                return null;
            }

            // ── 64-bit: choose ReShade add-on vs Standalone DLL ───────────────
            var existing = MfgUnlockService.DetectInstall(installPath);
            bool hasReShade = card.RsStatus is GameStatus.Installed or GameStatus.UpdateAvailable;
            bool wantAddon;
            string? explicitProxy = null;
            if (string.Equals(requestedOption, "addon", StringComparison.OrdinalIgnoreCase))
                wantAddon = true;
            else if (string.Equals(requestedOption, "standalone", StringComparison.OrdinalIgnoreCase))
                wantAddon = false;
            else if (!string.IsNullOrEmpty(requestedOption)
                     && MfgUnlockService.StandaloneProxyNames.Contains(requestedOption, StringComparer.OrdinalIgnoreCase))
            {
                wantAddon = false;
                explicitProxy = requestedOption;
            }
            else if (existing.Kind == MfgUnlockInstallKind.Standalone)
                wantAddon = false; // preserve existing Standalone install on Reinstall
            else if (existing.Kind == MfgUnlockInstallKind.Addon)
                wantAddon = true;  // preserve existing Add-on install on Reinstall
            else
                wantAddon = hasReShade; // Auto: ReShade add-on if ReShade is already there, else Standalone (no ReShade!)

            if (!wantAddon)
            {
                // Standalone DLL (no ReShade install!)
                if (!await mfgUnlockSvc.EnsureStandaloneStagedAsync().ConfigureAwait(false))
                {
                    var err = mfgUnlockSvc.LastError ?? L("MFG Unlock couldn't be downloaded. Try again.");
                    if (installBtn != null) _window.DispatcherQueue?.TryEnqueue(() => { installBtn.Content = btnLabel; installBtn.IsEnabled = true; });
                    return err;
                }
                // Upstream: never leave both renodx-mfgunlock.addon64 and mfgunlock-standalone.dll installed
                RemoveMfgAdaAddonFiles(installPath);

                bool isVulkan = card.GraphicsApi == GraphicsApiType.Vulkan
                    && !(card.DetectedApis?.Contains(GraphicsApiType.DirectX12) == true)
                    && !(card.DetectedApis?.Contains(GraphicsApiType.DirectX11) == true);
                var rhiOwnedMap = UltimateAsiLoaderService.FixedRhiDllOwners(card);
                var rhiOwned = rhiOwnedMap.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
                string proxyName = explicitProxy
                    ?? (existing.Kind == MfgUnlockInstallKind.Standalone ? existing.DeployedDllName : null)
                    ?? MfgUnlockService.PickBestStandaloneProxy(installPath, isVulkan, rhiOwned);

                if (installBtn != null) _window.DispatcherQueue?.TryEnqueue(() => installBtn.Content = L("Installing..."));
                if (!mfgUnlockSvc.InstallStandalone(installPath, proxyName, rhiOwnedMap))
                {
                    if (installBtn != null) _window.DispatcherQueue?.TryEnqueue(() => { installBtn.Content = btnLabel; installBtn.IsEnabled = true; });
                    return mfgUnlockSvc.LastError ?? L("MFG Unlock standalone couldn't be installed.");
                }
            }
            else
            {
                // ReShade add-on mode: ensure ReShade is present, remove any standalone copy
                if (!await _window.ViewModel.EnsureReShadePrerequisiteAsync(card, m =>
                    { if (installBtn != null) _window.DispatcherQueue?.TryEnqueue(() => installBtn.Content = m); }))
                {
                    if (installBtn != null) _window.DispatcherQueue?.TryEnqueue(() => { installBtn.Content = btnLabel; installBtn.IsEnabled = true; });
                    return L("ReShade install failed or was cancelled.");
                }
                mfgUnlockSvc.UninstallStandalone(installPath);

                // Download on demand if not yet staged
                if (!File.Exists(stagedPath))
                {
                    var addonSvc = _window.ViewModel.AddonPackServiceInstance;
                    var entry = addonSvc.AvailablePacks.FirstOrDefault(p =>
                        p.PackageName.Equals("MFG Ada Unlock", StringComparison.OrdinalIgnoreCase));
                    if (entry != null)
                        await addonSvc.DownloadAddonAsync(entry).ConfigureAwait(false);
                }

                if (!File.Exists(stagedPath))
                {
                    CrashReporter.Log("[BuildMfgAdaUnlockRow] Staged file still not found after download attempt");
                    if (installBtn != null) _window.DispatcherQueue?.TryEnqueue(() => { installBtn.Content = btnLabel; installBtn.IsEnabled = true; });
                    return L("MFG Unlock couldn't be downloaded. Try again.");
                }

                // Follow reshade.ini AddonPath; ReShade ignores addons in the game folder when it is set
                var deployDir = ModInstallService.GetAddonDeployPath(installPath);
                var dest = Path.Combine(deployDir, DeployFileName);
                File.Copy(stagedPath, dest, overwrite: true);
                // Track it so addon updates are copied here too
                AddonPackService.TrackAddonDeployment(deployDir, DeployFileName);
                RemoveMfgAdaRootCopy(installPath, deployDir);
                CrashReporter.Log($"[BuildMfgAdaUnlockRow] Installed '{DeployFileName}' to '{deployDir}'");
            }

            // For games without native DLSS-G (or with AddFrameGeneration=1), deploy NVIDIA Streamline 2.14.16 + DLSS/DLSS-G
            // into MFGUnlock-Streamline\ right now so Add frame generation works on first launch without an in-game download.
            bool addFgAlreadyOn = Dlssg20_30Service.ReadIniValue(Path.Combine(installPath, MfgAdaIniName), "DLSSG", "AddFrameGeneration") == "1";
            if ((!card.HasDlssg || addFgAlreadyOn) && !MfgUnlockService.HasStreamlineRuntime(installPath))
            {
                if (installBtn != null) _window.DispatcherQueue?.TryEnqueue(() => installBtn.Content = L("Installing Streamline files..."));
                await MfgUnlockService.DeployStreamlineRuntimeAsync(installPath, _dlssStreamlineService).ConfigureAwait(false);
            }

            // Intel's XeSS files for the mod's XeMFG modes, in the game's exe folder.
            // Not fatal: DLSS-G works without them.
            if (installBtn != null) _window.DispatcherQueue?.TryEnqueue(() => installBtn.Content = L("Installing XeSS files..."));
            var mfgSvc = App.Services.GetRequiredService<Rtx40MfgService>();
            await mfgSvc.EnsureXessStagingAsync().ConfigureAwait(false);
            if (!mfgSvc.DeployAdaXessFiles(installPath))
                CrashReporter.Log($"[BuildMfgAdaUnlockRow] XeSS files not deployed to '{installPath}' (download failed or folder not writable)");
            await _window.ViewModel.ReconcileMfgLatewarpAsync(card).ConfigureAwait(false); // Frame Warp left on from before
            _window.DispatcherQueue?.TryEnqueue(() =>
            {
                card.SetMfgState(mfgAdaInstalled: true, mfgAdaRtx40Conflict: card.Rtx40MfgInstalled, rtx40MfgInstalled: card.Rtx40MfgInstalled);
                RequestExtrasRebuild(card);
            });
            return null;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[BuildMfgAdaUnlockRow] Install failed — {ex.Message}");
            if (installBtn != null) _window.DispatcherQueue?.TryEnqueue(() => { installBtn.IsEnabled = true; installBtn.Content = btnLabel; });
            return L("MFG Unlock couldn't be installed: {0}", ex.Message);
        }
    }

    private static void RemoveMfgAdaAddonFiles(string installPath)
    {
        if (string.IsNullOrEmpty(installPath)) return;
        var deployDir = ModInstallService.GetAddonDeployPath(installPath);
        foreach (var dir in new[] { deployDir, installPath }.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var dest = Path.Combine(dir, MfgAdaDeployFileName);
            if (File.Exists(dest)) File.Delete(dest);
            AddonPackService.UntrackAddonDeployment(dir, MfgAdaDeployFileName);
        }
    }

    /// <summary>The MFG Unlock remove button's work (shared with Tune presets). Returns null, or the error.</summary>
    private string? UninstallMfgAdaCore(GameCardViewModel card)
    {
        var installPath = card.InstallPath ?? "";
        try
        {
            RemoveMfgAdaAddonFiles(installPath);
            var mfgUnlockSvc = App.Services.GetRequiredService<MfgUnlockService>();
            mfgUnlockSvc.UninstallStandalone(installPath);
            mfgUnlockSvc.UninstallHelper32(installPath);
            MfgUnlockService.RemoveStreamlineRuntime(installPath);
            CrashReporter.Log($"[BuildMfgAdaUnlockRow] Removed MFG Unlock from '{installPath}'");

            // RHI's copies of Intel's XeSS files (hashing runs off the UI thread)
            var mfgSvc = App.Services.GetRequiredService<Rtx40MfgService>();
            _ = Task.Run(() =>
            {
                mfgSvc.RemoveAdaXessFiles(installPath);
                mfgSvc.RemoveNrDll(installPath, Rtx40MfgService.MfgUnlockNrOwnerName); // DLSS 5's NR DLL, if RHI installed it for the mod
                _window.ViewModel.RemoveMfgLatewarp(card); // Frame Warp's nvngx_latewarp.dll, likewise
            });

            // Also remove from addon selections so SyncGameFolder doesn't redeploy it.
            // MFG Ada Unlock installed via Extras greys out the picker toggle — the user
            // can't deselect it there, so we must clean up the selection here.
            const string PackName = "MFG Ada Unlock";

            // Global selection
            var globalAddons = _window.ViewModel.Settings.EnabledGlobalAddons;
            if (globalAddons.Remove(PackName))
            {
                _window.ViewModel.SaveSettingsPublic();
                CrashReporter.Log($"[BuildMfgAdaUnlockRow] Removed '{PackName}' from global addon selection");
            }

            // Per-game selection (composite key first, then legacy name-only)
            var gameNameService = _window.ViewModel.GameNameServiceInstance;
            var compositeKey = Models.GameKey.FromCard(card.GameName, card.Source).ToKey();
            bool perGameChanged = false;
            if (gameNameService.PerGameAddonSelection.TryGetValue(compositeKey, out var perGame))
                perGameChanged = perGame.Remove(PackName);
            if (!perGameChanged && gameNameService.PerGameAddonSelection.TryGetValue(card.GameName, out var perGameLegacy))
                perGameChanged = perGameLegacy.Remove(PackName);
            if (perGameChanged)
            {
                _window.ViewModel.SaveSettingsPublic();
                CrashReporter.Log($"[BuildMfgAdaUnlockRow] Removed '{PackName}' from per-game addon selection for '{card.GameName}'");
            }

            card.SetMfgState(mfgAdaInstalled: false, mfgAdaRtx40Conflict: card.Rtx40MfgInstalled, rtx40MfgInstalled: card.Rtx40MfgInstalled);
            RequestExtrasRebuild(card);
            return null;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[BuildMfgAdaUnlockRow] Remove failed — {ex.Message}");
            return L("MFG Unlock couldn't be removed: {0}", ex.Message);
        }
    }

    private static readonly string[] DeDllNames =
        { "dxgi.dll", "version.dll", "winmm.dll", "dbghelp.dll", "psapi.dll", "winhttp.dll" }; // the Nexus page's order: dxgi usual, the rest fallbacks

    /// <summary>
    /// After installing MFG Ada Unlock into a reshade.ini AddonPath folder, removes the copy older
    /// installs left in the game folder. ReShade doesn't load it there, and it would go stale.
    /// </summary>
    private static void RemoveMfgAdaRootCopy(string installPath, string deployDir)
    {
        const string fileName = "renodx-mfgunlock.addon64";
        if (string.Equals(Path.TrimEndingDirectorySeparator(deployDir), Path.TrimEndingDirectorySeparator(installPath),
                StringComparison.OrdinalIgnoreCase))
            return;
        var oldCopy = Path.Combine(installPath, fileName);
        try
        {
            if (File.Exists(oldCopy))
            {
                File.Delete(oldCopy);
                CrashReporter.Log($"[BuildMfgAdaUnlockRow] Removed old '{fileName}' from '{installPath}' (AddonPath is '{deployDir}')");
            }
            AddonPackService.UntrackAddonDeployment(installPath, fileName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[BuildMfgAdaUnlockRow] Could not remove old '{fileName}' from '{installPath}' — {ex.Message}");
        }
    }

    // ── MFG Ada Unlock ⚙ ──────────────────────────────────────────────────────
    // The mod keeps its settings in MFGAdaUnlock.ini beside the game's exe (it uses the exe's folder,
    // not the addon folder). Frame generation method = the mod's General › Frame generation method:
    //   DLSS-G        → [Backend] Selected=DLSSG, [DLSSG] XmxGenerator=0
    //   XeMFG         → [Backend] Selected=XeMFG, [DLSSG] XmxGenerator=0
    //   XeMFG DLSS-G  → [Backend] Selected=DLSSG, [DLSSG] XmxGenerator=1
    // The mod renamed the methods in 1.10.0 (XMX → XeMFG DLSS-G, "XeMFG (CUDA)" → XeMFG); the ini keys kept
    // their names. A missing ini or unknown value means DLSS-G, as in the mod.
    // Add frame generation (1.10.0) = [DLSSG] AddFrameGeneration=0/1 in the same ini.

    private const string MfgAdaIniName = MfgUnlockLatewarp.IniName;
    private static readonly string[] MfgAdaFgMethods = { "DLSS-G", "XeMFG", "XeMFG DLSS-G" };

    private static int ReadMfgAdaFgMethod(string iniPath)
    {
        var selected = Dlssg20_30Service.ReadIniValue(iniPath, "Backend", "Selected");
        if (string.Equals(selected, "XeMFG", StringComparison.OrdinalIgnoreCase)) return 1;
        return Dlssg20_30Service.ReadIniValue(iniPath, "DLSSG", "XmxGenerator") == "1" ? 2 : 0;
    }

    private static void WriteMfgAdaFgMethod(string iniPath, int method)
    {
        Dlssg20_30Service.WriteIniValue(iniPath, "Backend", "Selected", method == 1 ? "XeMFG" : "DLSSG");
        Dlssg20_30Service.WriteIniValue(iniPath, "DLSSG", "XmxGenerator", method == 2 ? "1" : "0");
    }

    private static string ApiDisplayName(GraphicsApiType main, HashSet<GraphicsApiType> apis)
    {
        var api = main != GraphicsApiType.Unknown ? main : apis.FirstOrDefault(a => a != GraphicsApiType.Unknown);
        return api switch
        {
            GraphicsApiType.DirectDraw => "DirectDraw",
            GraphicsApiType.Glide      => "Glide",
            GraphicsApiType.DirectX8   => "DirectX 8",
            GraphicsApiType.DirectX9   => "DirectX 9",
            GraphicsApiType.DirectX10  => "DirectX 10",
            GraphicsApiType.DirectX11  => "DirectX 11",
            GraphicsApiType.OpenGL     => "OpenGL",
            _ => L("an older graphics API"),
        };
    }

    private void BuildMfgAdaCogContent(CogDialog cog, GameCardViewModel card, Action<Func<Task>>? runAfterClose = null)
    {
        var installPath  = card.InstallPath ?? "";
        var mfgUnlockSvc = App.Services.GetRequiredService<MfgUnlockService>();
        var detected     = !string.IsNullOrEmpty(installPath)
            ? MfgUnlockService.DetectInstall(installPath)
            : new MfgUnlockInstallInfo(MfgUnlockInstallKind.None, null, null);
        var iniPath      = MfgUnlockService.GetIniPath(installPath, card.Is32Bit);

        cog.AddIntro(L("MFG Unlock unlocks DLSS multi frame generation (3x to 6x) on RTX 40 Series GPUs, " +
                     "brings DLSS frame generation (DLSS-G and XeMFG DLSS-G) to RTX 20 and 30 Series GPUs (experimental), " +
                     "runs Intel XeSS multi frame generation (XeMFG, 2x to 6x) on RTX 20 to RTX 50 Series GPUs, " +
                     "and can run NVIDIA's DLSS 5 neural rendering on the game's frames (64-bit DX12/Vulkan)."));

        // Graphics API & architecture notes
        var apis = new HashSet<GraphicsApiType>(card.DetectedApis ?? new HashSet<GraphicsApiType>()) { card.GraphicsApi };
        if (card.Is32Bit)
        {
            if (!card.IsDxvkInstalled)
                cog.AddWarning(L("32-bit MFG Unlock requires DXVK (x32) to be installed in this game first. Install DXVK in the Extras section, then click Run 32-bit helper setup below once to download NVIDIA's Streamline files."));
            else
                cog.AddNote(L("32-bit mode uses a 64-bit helper alongside DXVK (no ReShade needed). Open MFGUnlockHelper64.exe once via the button below to download NVIDIA's Streamline files, then press Ctrl+Home in game for the panel."));
        }
        else if (apis.Contains(GraphicsApiType.DirectX12)) { }
        else if (apis.Contains(GraphicsApiType.DirectX11))
            cog.AddNote(L("This is a DirectX 11 game. In MFG Unlock 2.0+, turn on Add frame generation below (experimental) to add DLSS/DLAA and frame generation. DLSS 5 is DirectX 12 and Vulkan only."));
        else if (apis.Contains(GraphicsApiType.Vulkan))
            cog.AddWarning(L("This is a Vulkan game. Vulkan support in MFG Unlock is experimental: works with the game's own DLSS, or in games without DLSS when Add frame generation is turned on. " +
                           "In Standalone mode on Vulkan, use winmm.dll or version.dll (not dxgi.dll or dinput8.dll)."));
        else if (apis.Overlaps(new[] { GraphicsApiType.DirectDraw, GraphicsApiType.Glide, GraphicsApiType.DirectX8,
                                       GraphicsApiType.DirectX9, GraphicsApiType.DirectX10, GraphicsApiType.OpenGL }))
            cog.AddWarning(L("This game uses {0}. 64-bit MFG Unlock works in DirectX 11, DirectX 12 and Vulkan games, so it won't work here.", ApiDisplayName(card.GraphicsApi, apis)));

        // ── Install method (64-bit: ReShade add-on vs Standalone DLL; 32-bit: Helper setup) ──
        if (!card.Is32Bit && !string.IsNullOrEmpty(installPath))
        {
            cog.AddSection(L("Install method"));
            string currentModeDesc = detected.Kind switch
            {
                MfgUnlockInstallKind.Standalone => L("Currently installed as Standalone DLL ({0}) — no ReShade needed. Press Ctrl+Home in game for MFG Unlock's panel.", detected.DeployedDllName ?? ""),
                MfgUnlockInstallKind.Addon      => L("Currently installed as ReShade add-on (renodx-mfgunlock.addon64)."),
                _                               => card.RsStatus is GameStatus.Installed or GameStatus.UpdateAvailable
                    ? L("ReShade is installed, so clicking Install will use the ReShade add-on. You can also install Standalone below if you don't want ReShade.")
                    : L("ReShade isn't installed, so clicking Install will use Standalone DLL (no ReShade needed)."),
            };
            cog.AddNote(currentModeDesc);

            if (detected.Kind == MfgUnlockInstallKind.Standalone && !string.IsNullOrEmpty(detected.DeployedDllName))
            {
                int curProxyIdx = Array.FindIndex(MfgUnlockService.StandaloneProxyNames,
                    n => n.Equals(detected.DeployedDllName, StringComparison.OrdinalIgnoreCase));
                if (curProxyIdx < 0) curProxyIdx = 0;
                cog.AddCombo(L("Standalone DLL name"),
                    L("Which proxy DLL name mfgunlock-standalone.dll is deployed as. On Vulkan games, use winmm.dll or version.dll."),
                    MfgUnlockService.StandaloneProxyNames, curProxyIdx,
                    i =>
                    {
                        var targetName = MfgUnlockService.StandaloneProxyNames[i];
                        var rhiOwnedMap = UltimateAsiLoaderService.FixedRhiDllOwners(card);
                        if (!mfgUnlockSvc.RenameStandaloneProxy(installPath, targetName, rhiOwnedMap))
                        {
                            cog.SetError(mfgUnlockSvc.LastError ?? L("Couldn't rename the standalone DLL to {0}.", targetName));
                            return false;
                        }
                        cog.SetSuccess(L("Renamed standalone DLL to {0}.", targetName));
                        RequestExtrasRebuild(card);
                        return true;
                    });
            }

            var modeBtns = new List<Button>();
            if (detected.Kind != MfgUnlockInstallKind.Standalone)
            {
                modeBtns.Add(cog.MakeButton(
                    detected.Kind == MfgUnlockInstallKind.Addon ? L("Switch to Standalone (no ReShade)") : L("Install Standalone (no ReShade)"),
                    CogButtonKind.Secondary,
                    () =>
                    {
                        Func<Task> work = async () =>
                        {
                            var err = await InstallMfgAdaCoreAsync(card, null, "", _window.Content.XamlRoot, requestedOption: "standalone");
                            if (err != null && err != TuneCancelled)
                                await DialogService.ShowSafeAsync(new ContentDialog
                                {
                                    Title = L("MFG Unlock"),
                                    Content = new TextBlock { Text = err, TextWrapping = TextWrapping.Wrap },
                                    CloseButtonText = L("OK"),
                                    XamlRoot = _window.Content.XamlRoot,
                                });
                        };
                        if (runAfterClose != null) { runAfterClose(work); return Task.CompletedTask; }
                        return work();
                    }));
            }
            if (detected.Kind != MfgUnlockInstallKind.Addon)
            {
                modeBtns.Add(cog.MakeButton(
                    detected.Kind == MfgUnlockInstallKind.Standalone ? L("Switch to ReShade add-on") : L("Install ReShade add-on"),
                    CogButtonKind.Secondary,
                    () =>
                    {
                        Func<Task> work = async () =>
                        {
                            var err = await InstallMfgAdaCoreAsync(card, null, "", _window.Content.XamlRoot, requestedOption: "addon");
                            if (err != null && err != TuneCancelled)
                                await DialogService.ShowSafeAsync(new ContentDialog
                                {
                                    Title = L("MFG Unlock"),
                                    Content = new TextBlock { Text = err, TextWrapping = TextWrapping.Wrap },
                                    CloseButtonText = L("OK"),
                                    XamlRoot = _window.Content.XamlRoot,
                                });
                        };
                        if (runAfterClose != null) { runAfterClose(work); return Task.CompletedTask; }
                        return work();
                    }));
            }
            if (modeBtns.Count > 0) cog.AddButtons(modeBtns.ToArray());
        }
        else if (card.Is32Bit && !string.IsNullOrEmpty(installPath))
        {
            cog.AddSection(L("32-bit helper setup"));
            bool helperPresent = detected.Kind == MfgUnlockInstallKind.Helper32;
            var helperBtn = cog.MakeButton(L("Run 32-bit helper setup"), CogButtonKind.Secondary, () =>
            {
                var err = MfgUnlockService.LaunchHelper32Setup(installPath);
                if (err != null) cog.SetError(err);
                else cog.SetSuccess(L("Launched MFGUnlockHelper64.exe — follow its prompt to download NVIDIA Streamline files."));
                return Task.CompletedTask;
            });
            helperBtn.IsEnabled = helperPresent;
            cog.AddButtons(helperBtn);
        }

        cog.AddSection(L("Frame generation"));
        Button? openIniBtn = null;
        ComboBox? dlssSrCombo = null;
        int current = string.IsNullOrEmpty(iniPath) ? 0 : ReadMfgAdaFgMethod(iniPath);
        cog.AddCombo(L("Frame generation method"),
            L("DLSS-G: NVIDIA's frame generation, 3x to 6x on RTX 40 Series and, experimentally, on RTX 20 and 30 Series (needs a DLSS Frame Generation DLL 310 or newer; " +
            "on RTX 20 and 30, start the game twice the first time and keep hardware-accelerated GPU scheduling on). " +
            "XeMFG DLSS-G: Intel's model generates the frames inside the game's DLSS frame generation, 2x to 6x; the mod recommends it for games with DLSS frame generation. " +
            "XeMFG: Intel's frame generation with its own presentation, 2x to 6x on RTX 20 to RTX 50 Series, for games without DLSS frame generation; it needs borderless or windowed mode. " +
            "Restart the game after changing this, and turn frame generation on in the game's own menu."),
            MfgAdaFgMethods, current,
            i =>
            {
                if (string.IsNullOrEmpty(iniPath)) return false;
                WriteMfgAdaFgMethod(iniPath, i);
                if (openIniBtn != null) openIniBtn.IsEnabled = true; // the ini may not have existed before
                if (dlssSrCombo != null) dlssSrCombo.IsEnabled = i == 1; // DLSS-SR input is an XeMFG option
                CrashReporter.Log($"[MfgAdaCog] '{card.GameName}': frame generation method = {MfgAdaFgMethods[i]}");
                cog.SetSuccess(L("Saved. Restart the game if it's running."));
                return true;
            },
            isEnabled: !string.IsNullOrEmpty(iniPath));

        // [DLSSG] AddFrameGeneration (2.0.0): DLSS/DLAA and frame generation in games without DLSS Frame Generation
        // (DLSS SR only, FSR 2+/XeSS, or no upscaler at all; DX11/DX12/Vulkan, plus 2D games).
        bool addFgOn = !string.IsNullOrEmpty(iniPath) && Dlssg20_30Service.ReadIniValue(iniPath, "DLSSG", "AddFrameGeneration") == "1";
        cog.AddCombo(L("Add frame generation"),
            L("Adds frame generation (and DLSS or DLAA where supported) to DirectX 11, DirectX 12 and Vulkan games without DLSS Frame Generation — including games with FSR 2+, XeSS, DLSS Super Resolution only, or no upscaler at all. " +
            "RHI automatically deploys NVIDIA's Streamline and DLSS files into MFGUnlock-Streamline when you turn this on."),
            new[] { L("Off"), L("On (experimental)") }, addFgOn ? 1 : 0,
            i =>
            {
                if (string.IsNullOrEmpty(iniPath)) return false;
                Directory.CreateDirectory(Path.GetDirectoryName(iniPath)!);
                Dlssg20_30Service.WriteIniValue(iniPath, "DLSSG", "AddFrameGeneration", i == 1 ? "1" : "0");
                if (openIniBtn != null) openIniBtn.IsEnabled = true;
                CrashReporter.Log($"[MfgAdaCog] '{card.GameName}': Add frame generation = {(i == 1 ? "On" : "Off")}");
                if (i == 1)
                {
                    var slParent = card.Is32Bit ? Path.Combine(installPath, MfgUnlockService.Helper32Folder) : installPath;
                    if (!MfgUnlockService.HasStreamlineRuntime(slParent))
                    {
                        cog.SetSuccess(L("Saved. Deploying NVIDIA Streamline & DLSS files into MFGUnlock-Streamline..."));
                        _ = Task.Run(async () =>
                        {
                            bool ok = await MfgUnlockService.DeployStreamlineRuntimeAsync(slParent, _dlssStreamlineService).ConfigureAwait(false);
                            _window.DispatcherQueue?.TryEnqueue(() => cog.SetSuccess(ok
                                ? L("Saved and deployed NVIDIA Streamline & DLSS files. Restart the game if it's running.")
                                : L("Saved. Couldn't deploy Streamline files automatically — use Install / update Streamline files in the mod's panel.")));
                        });
                        return true;
                    }
                }
                cog.SetSuccess(L("Saved. Restart the game if it's running."));
                return true;
            },
            isEnabled: !string.IsNullOrEmpty(iniPath));

        // [Adapters] DlssSr: lets XeMFG work in games with DLSS Super Resolution but no frame generation
        bool dlssSrOn = !string.IsNullOrEmpty(iniPath) && Dlssg20_30Service.ReadIniValue(iniPath, "Adapters", "DlssSr") == "1";
        dlssSrCombo = cog.AddCombo(L("DLSS-SR input (experimental)"),
            L("For games that use DLSS Super Resolution but have no frame generation of their own. " +
            "The camera is assumed and the HUD is interpolated with the scene. Only used with XeMFG, and not in games with DLSS, FSR 3.1 or XeSS frame generation. " +
            "Restart the game after changing it."),
            new[] { L("Off"), L("On") }, dlssSrOn ? 1 : 0,
            i =>
            {
                if (string.IsNullOrEmpty(iniPath)) return false;
                Dlssg20_30Service.WriteIniValue(iniPath, "Adapters", "DlssSr", i == 1 ? "1" : "0");
                if (openIniBtn != null) openIniBtn.IsEnabled = true;
                CrashReporter.Log($"[MfgAdaCog] '{card.GameName}': DLSS-SR input = {(i == 1 ? "On" : "Off")}");
                cog.SetSuccess(L("Saved. Restart the game if it's running."));
                return true;
            },
            isEnabled: !string.IsNullOrEmpty(iniPath) && current == 1);

        // Intel XeSS files used by both XeMFG methods (32-bit helper deploys them inside MFGUnlock-Helper64\)
        var xessCheckDir = card.Is32Bit ? Path.Combine(installPath, MfgUnlockService.Helper32Folder) : installPath;
        switch (Rtx40MfgService.GetAdaXessState(xessCheckDir, out var xessDetail))
        {
            case Rtx40MfgService.AdaXessState.Ready:
                cog.AddNote(L("Intel XeSS files (libxess_fg.dll and libxell.dll) are in the game folder, so XeMFG and XeMFG DLSS-G are ready."));
                break;
            case Rtx40MfgService.AdaXessState.WrongVersion:
                cog.AddWarning(L("The game folder has a version of Intel's XeSS files that MFG Unlock doesn't accept ({0}). " +
                               "Reinstall MFG Unlock to replace them. The game's own copies are kept as a backup and put back if you remove the mod.", xessDetail));
                break;
            default:
                cog.AddWarning(L("Intel XeSS files are missing from the game folder ({0}). XeMFG and XeMFG DLSS-G need them. " +
                               "Reinstall MFG Unlock to add them.", xessDetail));
                break;
        }
        cog.AddNote(L("If XeMFG doesn't start, other copies of Intel's libxess_fg.dll or libxell.dll elsewhere in the game folder may be a " +
                    "different version: use Install / update files in the mod's panel."));

        // [SceneFeed] Jitter (2.1.1): sub-pixel jitter for DLSS/DLAA in 32-bit DXVK games (default on; off avoids UI shimmer)
        if (card.Is32Bit)
        {
            bool jitterOff = !string.IsNullOrEmpty(iniPath) && Dlssg20_30Service.ReadIniValue(iniPath, "SceneFeed", "Jitter") == "0";
            cog.AddCombo(L("Sub-pixel jitter (DLSS/DLAA)"),
                L("Smooths edges with DLSS/DLAA in 32-bit games (on by default in 2.1.1). Turn off if text, icons, or thin UI lines shimmer."),
                new[] { L("On (default)"), L("Off (less UI shimmer)") }, jitterOff ? 1 : 0,
                i =>
                {
                    if (string.IsNullOrEmpty(iniPath)) return false;
                    Directory.CreateDirectory(Path.GetDirectoryName(iniPath)!);
                    Dlssg20_30Service.WriteIniValue(iniPath, "SceneFeed", "Jitter", i == 1 ? "0" : "1");
                    if (openIniBtn != null) openIniBtn.IsEnabled = true;
                    CrashReporter.Log($"[MfgAdaCog] '{card.GameName}': SceneFeed Jitter = {(i == 1 ? "0" : "1")}");
                    cog.SetSuccess(L("Saved. Restart the game if it's running."));
                    return true;
                },
                isEnabled: !string.IsNullOrEmpty(iniPath));
        }

        // [DLSS5] (1.12.0): NVIDIA's DLSS 5 neural rendering, plus the NR DLL it needs (64-bit only)
        if (!card.Is32Bit)
        {
            AddMfgUnlockDlss5Section(cog, card, iniPath, apis);
            AddMfgUnlockFrameWarpSection(cog, card);
        }

        cog.AddSection(L("Files"));
        cog.AddNote(L("Other settings are in the mod's panel (press Ctrl+Home in game, or inside the ReShade overlay)."));
        openIniBtn = cog.MakeOpenFileButton(L("Open MFGAdaUnlock.ini"), string.IsNullOrEmpty(iniPath) ? null : iniPath);
        cog.AddButtons(
            openIniBtn,
            cog.MakeButton(L("Open GitHub page"), CogButtonKind.Secondary,
                async () => { await Windows.System.Launcher.LaunchUriAsync(new Uri("https://github.com/mavismmg/MFGAdaUnlock-RenoDx")); }));
    }

    private void BuildDlssEnablerRow(GameCardViewModel card, StackPanel body)
    {
        _window.ViewModel.SetLastUiAction($"BuildDlssEnablerRow({card.GameName})");
        var deSvc       = App.Services.GetRequiredService<DlssEnablerService>();
        var gameName    = card.GameName;
        var store       = card.Source ?? "";
        var installPath = card.InstallPath ?? "";

        var currentDllName = _window.ViewModel.GetDeInstalledAs(gameName, store);
        _window.ViewModel.SetLastUiAction($"BuildDlssEnablerRow:IsInstalled({card.GameName})");
        bool isInstalled   = deSvc.IsStandaloneInstalledIn(installPath, currentDllName);

        // Can't go in with OptiScaler (it includes DLSS Enabler) or the other extras in the conflict table
        var  blocker    = ExtraBlocker(card, ExtraKind.DlssEnabler);
        bool osConflict = blocker == ExtraKind.OptiScaler;

        _window.ViewModel.SetLastUiAction($"BuildDlssEnablerRow:StagedVersion({card.GameName})");
        // Status text
        string statusText  = isInstalled ? (deSvc.StagedVersion ?? L("Installed")) : L("Ready");
        string statusColor = isInstalled ? "#5ECB7D" : "#A0AABB";

        _window.ViewModel.SetLastUiAction($"BuildDlssEnablerRow:BuildGrid({card.GameName})");
        // ── Row grid matching Components section exactly ───────────────────────
        // Col 0: label (120)  Col 1: status (80)  Col 2: Info (36)
        // Col 3: install (*)  Col 4: cog (36)     Col 5: delete (36)
        var row = new Grid { ColumnSpacing = 8 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(PanelColW(1, 0, 350, _window.ExtrasContainer.ActualWidth)) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });

        // Col 0 — label
        var label = new TextBlock
        {
            Text = "DLSS Enabler",
            FontSize = 12,
            Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush),
            VerticalAlignment = VerticalAlignment.Center,
        };
        ToolTipService.SetToolTip(label, L("DLSS Enabler — standalone install: multi frame generation (2x to 6x) on any DirectX 12 GPU in games with DLSS Frame Generation (the other way to use DLSS Enabler is through OptiScaler).") + "\n"
            + L("GPU") + ": " + L("RTX 50 (native MFG, plus forced 5x / 6x), RTX 40 (hybrid MFG), RTX 20 and 30, GTX 10 and 16 (DP4a), AMD Radeon RDNA1 and newer, Intel Arc.") + "\n"
            + L("Game") + ": " + L("DirectX 12 with native DLSS Frame Generation (it answers the game's DLSS-G calls). 5x and 6x need the game's Streamline 2.11 or newer. Games with only DLSS upscaling need the OptiScaler route instead.") + "\n"
            + L("API") + ": " + L("DirectX 12. In game: ~ opens its menu, Insert the OptiScaler menu built into it, Ctrl+1 to Ctrl+6 switch the multiplier. Two separate ways to use it: this standalone install (one DLL; dxgi.dll is the usual name), or OptiScaler's Streamline/DLSS Enabler option. Use one or the other: with OptiScaler installed, the standalone install isn't offered."));
        Grid.SetColumn(label, 0);
        row.Children.Add(label);

        // Col 1 — status
        var statusBlock = new TextBlock
        {
            Text = statusText,
            FontSize = 12,
            Foreground = UIFactory.GetBrush(statusColor),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalTextAlignment = Microsoft.UI.Xaml.TextAlignment.Center,
            TextDecorations = isInstalled ? Windows.UI.Text.TextDecorations.Underline : Windows.UI.Text.TextDecorations.None,
        };
        if (isInstalled)
        {
            ToolTipService.SetToolTip(statusBlock, L("Installed as: {0}\nClick to open GitHub releases", currentDllName));
            statusBlock.PointerPressed += (s, e) =>
                _ = Windows.System.Launcher.LaunchUriAsync(new Uri("https://github.com/RankFTW/rhi-repo/releases"));
            AttachLinkCursor(statusBlock);
        }
        Grid.SetColumn(statusBlock, 1);
        row.Children.Add(statusBlock);

        // Col 2 — Info button
        var infoBtn = new Button
        {
            Content = L("Info"),
            FontSize = 11,
            Padding = new Thickness(6, 2, 6, 2),
            Width = 36,
            Height = 32,
            Background = UIFactory.Brush(ResourceKeys.AccentBlueBgBrush),
            Foreground = UIFactory.Brush(ResourceKeys.AccentBlueBrush),
            BorderBrush = UIFactory.Brush(ResourceKeys.AccentBlueBorderBrush),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
        };
        ToolTipService.SetToolTip(infoBtn, L("Open DLSS Enabler Nexus page"));
        infoBtn.Click += (s, e) =>
            _ = Windows.System.Launcher.LaunchUriAsync(new Uri("https://www.nexusmods.com/site/mods/757"));
        Grid.SetColumn(infoBtn, 2);
        row.Children.Add(infoBtn);

        // Col 3 — Install button
        string installBtnLabel;
        if (osConflict)
            installBtnLabel = L("Installed via OptiScaler");
        else
            installBtnLabel = isInstalled ? "↺  " + L("Reinstall") + " DLSS Enabler" : "⬇  " + L("Install") + " DLSS Enabler";

        var installBtn = new Button
        {
            Content = installBtnLabel,
            FontSize = 12,
            Height = 32,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            CornerRadius = new CornerRadius(8),
            Background = isInstalled
                ? UIFactory.GetBrush("#182840")
                : UIFactory.Brush(ResourceKeys.AccentBlueBgBrush),
            Foreground = isInstalled
                ? UIFactory.GetBrush("#7AACDD")
                : UIFactory.Brush(ResourceKeys.AccentBlueBrush),
            BorderBrush = isInstalled
                ? UIFactory.GetBrush("#2A4468")
                : UIFactory.Brush(ResourceKeys.AccentBlueBorderBrush),
            BorderThickness = new Thickness(1),
        };

        if (osConflict)
        {
            installBtn.IsEnabled = false;
            installBtn.IsHitTestVisible = false;
            installBtn.Opacity = 0.35;
            ToolTipService.SetToolTip(installBtn, L("Cannot install alongside OptiScaler — DLSS Enabler is already included within OptiScaler"));
        }
        else if (blocker is { } deBlocker)
        {
            ApplyExtraBlock(installBtn, label, ExtraKind.DlssEnabler, deBlocker);
        }
        else
        {
            ToolTipService.SetToolTip(installBtn, isInstalled
                ? L("Reinstall DLSS Enabler (currently '{0}')", currentDllName)
                : L("Install DLSS Enabler — choose which DLL name to use"));

            installBtn.Click += (s, e) => UIFactory.Safe(async () => {
                if (string.IsNullOrEmpty(installPath)) return;
                var chosen = await ShowDeDllPickerAsync(card, currentDllName);
                if (chosen == null) return;
                await InstallDeCoreAsync(card, chosen, currentDllName, installBtn);
            });
        }
        Grid.SetColumn(installBtn, 3);
        row.Children.Add(installBtn);

        // Col 4 — Cog button
        var cogBtn = CogDialog.MakeCogButton(osConflict ? L("Cannot install alongside OptiScaler") : L("DLSS Enabler settings"));
        cogBtn.IsEnabled = !osConflict;
        cogBtn.IsHitTestVisible = !osConflict;
        cogBtn.Opacity = osConflict ? 0.35 : 1.0;
        cogBtn.Click += async (s, e) =>
        {
            try
            {
                await ShowDlssEnablerSettingsAsync(card, deSvc, installPath, isInstalled);
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[BuildDlssEnablerRow] Settings dialog failed — {ex.Message}");
            }
        };
        Grid.SetColumn(cogBtn, 4);
        row.Children.Add(cogBtn);

        // Col 5 — Remove button (hidden when not installed)
        var removeBtn = new Button
        {
            Width = 36,
            Height = 32,
            Padding = new Thickness(0),
            Background = UIFactory.Brush(ResourceKeys.AccentRedBgBrush),
            Foreground = UIFactory.Brush(ResourceKeys.AccentRedBrush),
            BorderBrush = UIFactory.Brush(ResourceKeys.AccentPurpleBorderBrush),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Content = new TextBlock { Text = "✕", FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, Foreground = UIFactory.Brush(ResourceKeys.AccentRedBrush) },
            Opacity = isInstalled ? 1.0 : 0,
            IsHitTestVisible = isInstalled,
        };
        ToolTipService.SetToolTip(removeBtn, L("Remove standalone DLSS Enabler from this game"));
        removeBtn.Click += (s, e) =>
        {
            if (string.IsNullOrEmpty(installPath) || string.IsNullOrEmpty(currentDllName)) return;
            if (UninstallDeCore(card, currentDllName) is { } error)
                _window.ShowStatusBarMessage(error, TimeSpan.FromSeconds(8));
        };
        Grid.SetColumn(removeBtn, 5);
        row.Children.Add(removeBtn);

        body.Children.Add(row);
        _window.ViewModel.SetLastUiAction($"BuildDlssEnablerRow:Done({card.GameName})");
    }

    /// <summary>
    /// The DLSS Enabler install button's work after the name pick (shared with Tune presets).
    /// <paramref name="installBtn"/> is the row's button (null from Tune). Returns null on success, else an error.
    /// </summary>
    private async Task<string?> InstallDeCoreAsync(GameCardViewModel card, string chosen, string? currentDllName, Button? installBtn)
    {
        var deSvc       = App.Services.GetRequiredService<DlssEnablerService>();
        var gameName    = card.GameName;
        var store       = card.Source ?? "";
        var installPath = card.InstallPath ?? "";
        if (installBtn != null)
        {
            installBtn.IsEnabled = false;
            installBtn.Content   = L("Installing...");
        }
        try
        {
            bool ok = await deSvc.InstallStandaloneAsync(gameName, installPath, store, chosen, currentDllName);
            if (ok)
            {
                _window.ViewModel.SetDeInstalledAs(gameName, chosen, store);
                RequestExtrasRebuild(card);
                return null;
            }
            if (installBtn != null)
            {
                installBtn.Content   = L("Install failed");
                installBtn.IsEnabled = true;
            }
            return L("DLSS Enabler couldn't be installed. See the log for details.");
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[BuildDlssEnablerRow] Install failed — {ex.Message}");
            if (installBtn != null)
            {
                installBtn.Content   = L("Install failed");
                installBtn.IsEnabled = true;
            }
            return L("DLSS Enabler couldn't be installed: {0}", ex.Message);
        }
    }

    /// <summary>The DLSS Enabler remove button's work (shared with Tune presets). Returns null, or why it was kept.</summary>
    private string? UninstallDeCore(GameCardViewModel card, string currentDllName)
    {
        var deSvc = App.Services.GetRequiredService<DlssEnablerService>();
        if (!deSvc.UninstallStandalone(card.InstallPath ?? "", currentDllName))
        {
            // Kept: the file there isn't DLSS Enabler any more, or it's in use. The record stays.
            return L("Couldn't remove DLSS Enabler: {0} isn't DLSS Enabler or is in use (close the game and try again)", currentDllName);
        }
        _window.ViewModel.SetDeInstalledAs(card.GameName, null, card.Source ?? "");
        RequestExtrasRebuild(card);
        return null;
    }

    private async Task<string?> ShowDeDllPickerAsync(GameCardViewModel card, string? currentDllName)
    {
        if (string.IsNullOrEmpty(card.InstallPath)) return null;

        string? chosen = null;

        var listPanel    = new StackPanel { Spacing = 4 };
        var scrollViewer = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            MaxHeight = 420,
            Content   = listPanel,
        };

        foreach (var option in GetExtraDllOptions(card, DeDllNames, currentDllName))
        {
            var name           = option.Name;
            bool isRecommended = option.IsRecommended;
            bool isRhiOwned    = option.BlockedBy != null;
            bool isDxgiConflict = string.Equals(name, "dxgi.dll", StringComparison.OrdinalIgnoreCase)
                               && !string.IsNullOrEmpty(card.RsInstalledFile);
            bool isCurrent     = option.IsCurrent;

            var btn = new Button
            {
                HorizontalAlignment        = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding         = new Thickness(10, 6, 10, 6),
                CornerRadius    = new CornerRadius(6),
                BorderThickness = new Thickness(1),
                IsEnabled       = !isRhiOwned,
                Opacity         = isRhiOwned ? 0.4 : 1.0,
            };

            if (isCurrent)
            {
                btn.Background  = UIFactory.Brush(ResourceKeys.AccentBlueBgBrush);
                btn.BorderBrush = UIFactory.Brush(ResourceKeys.AccentBlueBorderBrush);
            }
            else
            {
                btn.Background  = UIFactory.Brush(ResourceKeys.SurfaceOverlayBrush);
                btn.BorderBrush = UIFactory.Brush(ResourceKeys.BorderDefaultBrush);
            }

            var contentRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            contentRow.Children.Add(new TextBlock
            {
                Text = name,
                FontSize = 12,
                Foreground = isRhiOwned
                    ? UIFactory.Brush(ResourceKeys.TextTertiaryBrush)
                    : UIFactory.Brush(ResourceKeys.TextPrimaryBrush),
                VerticalAlignment = VerticalAlignment.Center,
            });

            if (isRecommended)
                contentRow.Children.Add(MakeBadge(L("Recommended"), "#1A3A20", "#6AE87A", "#2A5A30"));
            AddExtraDllBadges(contentRow, btn, option, "DLSS Enabler");
            if (!isRhiOwned && isDxgiConflict)
                contentRow.Children.Add(MakeBadge(L("May conflict with ReShade/OS"), "#2A1A10", "#CC9955", "#5A3A18"));
            if (isCurrent)
                contentRow.Children.Add(MakeBadge(L("Current"), "#182840", "#7AACDD", "#2A4468"));

            btn.Content = contentRow;

            if (!isRhiOwned && isDxgiConflict)
                ToolTipService.SetToolTip(btn, L("dxgi.dll may conflict with ReShade or OS components if they also use this name."));

            btn.Tag    = name;
            btn.Click += (s, ev) =>
            {
                chosen = (s as Button)?.Tag as string;
                if (s is FrameworkElement fe)
                {
                    var dialog = FindParentContentDialog(fe);
                    dialog?.Hide();
                }
            };

            listPanel.Children.Add(btn);
        }

        var pickerDialog = new ContentDialog
        {
            Title = L("Choose DLSS Enabler DLL name"),
            Content = new StackPanel
            {
                Spacing = 8,
                Children =
                {
                    new TextBlock
                    {
                        Text = L("Select the filename for the standalone DLSS Enabler DLL. Most games work with version.dll."),
                        FontSize = 11,
                        Foreground = UIFactory.Brush(ResourceKeys.TextTertiaryBrush),
                        TextWrapping = TextWrapping.Wrap,
                    },
                    scrollViewer,
                }
            },
            CloseButtonText = L("Cancel"),
            XamlRoot        = _window.Content.XamlRoot,
        };

        await DialogService.ShowSafeAsync(pickerDialog);
        return chosen;
    }
}
