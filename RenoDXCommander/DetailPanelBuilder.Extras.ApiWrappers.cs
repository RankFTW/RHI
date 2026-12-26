// DetailPanelBuilder.Extras.ApiWrappers.cs — Extras section: DXVK and dgVoodoo rows.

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
    private void BuildDxvkRow(GameCardViewModel card, StackPanel body)
    {
        _window.ViewModel.SetLastUiAction($"BuildDxvkRow({card.GameName})");
        // Col 0: label (120)  Col 1: status (80)  Col 2: Info (36)
        // Col 3: install (*)  Col 4: cog (36)     Col 5: delete (36)
        var row = new Grid { ColumnSpacing = 8 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(PanelColW(1, 0, 350, _window.ExtrasContainer.ActualWidth)) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });

        bool isDisabled = !card.IsDxvkToggleEnabled;

        // Col 0 — label
        var label = new TextBlock
        {
            Text = "DXVK",
            FontSize = 12,
            Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush),
            VerticalAlignment = VerticalAlignment.Center,
            Opacity = isDisabled ? 0.35 : 1.0,
            Tag = card,
        };
        var dxvkTip = card.DxvkToggleTooltip
            ?? L("DXVK — translates DX8, DX9, DX10 and DX11 calls to Vulkan, enabling scRGB HDR with Lilium HDR shaders.");
        if (card.GraphicsApi == GraphicsApiType.DirectX8 || card.DetectedApis.Contains(GraphicsApiType.DirectX8))
            dxvkTip += "\n" + L("DirectX 8 uses d3d8.dll and d3d9.dll from the same DXVK build. ReShade uses the Vulkan layer.");
        ToolTipService.SetToolTip(label, dxvkTip);
        Grid.SetColumn(label, 0);
        row.Children.Add(label);

        // Col 1 — status
        var statusBlock = new TextBlock
        {
            Text = L(card.DxvkStatusText),
            FontSize = 12,
            Foreground = UIFactory.GetBrush(card.DxvkStatusColor),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalTextAlignment = Microsoft.UI.Xaml.TextAlignment.Center,
            TextDecorations = card.IsDxvkInstalled
                ? Windows.UI.Text.TextDecorations.Underline
                : Windows.UI.Text.TextDecorations.None,
            Opacity = isDisabled ? 0.35 : 1.0,
        };
        if (card.IsDxvkInstalled && !isDisabled)
        {
            ToolTipService.SetToolTip(statusBlock, L("Click to open DXVK releases"));
            statusBlock.PointerPressed += (s, e) => _window.DetailDxvkStatus_PointerPressed(s, e);
            statusBlock.PointerEntered += (s, e) => _window.LinkText_PointerEntered(s, e);
            statusBlock.PointerExited  += (s, e) => _window.LinkText_PointerExited(s, e);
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
            CornerRadius = new CornerRadius(8),
            Background = UIFactory.Brush(ResourceKeys.AccentBlueBgBrush),
            Foreground = UIFactory.Brush(ResourceKeys.AccentBlueBrush),
            BorderBrush = UIFactory.Brush(ResourceKeys.AccentBlueBorderBrush),
            BorderThickness = new Thickness(1),
            Tag = card,
            Opacity = isDisabled ? 0.35 : 1.0,
        };
        // Same wording as the Components Info buttons (AddonInfoResolver.GetTooltip)
        bool hasDxvkNotes = _window.ViewModel.Manifest?.DxvkGameNotes != null
            && _window.ViewModel.Manifest.DxvkGameNotes.TryGetValue(card.GameName, out var dxvkNote)
            && !string.IsNullOrWhiteSpace(dxvkNote.Notes);
        ToolTipService.SetToolTip(infoBtn, hasDxvkNotes ? L("Per-game notes available") : L("General DXVK info"));
        infoBtn.Click += (s, e) => _window.DxvkInfoButton_Click(s, e);
        Grid.SetColumn(infoBtn, 2);
        row.Children.Add(infoBtn);

        // Col 3 — Install button
        var installBtn = new Button
        {
            Height = 32,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            CornerRadius = new CornerRadius(8),
            FontSize = 12,
            Background = UIFactory.GetBrush(card.DxvkBtnBackground),
            Foreground = UIFactory.GetBrush(card.DxvkBtnForeground),
            BorderBrush = UIFactory.GetBrush(card.DxvkBtnBorderBrush),
            BorderThickness = new Thickness(1),
            Tag = card,
            IsEnabled = card.DxvkInstallEnabled && !isDisabled,
            Opacity = isDisabled ? 0.35 : 1.0,
            IsHitTestVisible = !isDisabled,
        };
        installBtn.Content = card.DxvkActionLabel;
        installBtn.Click += (s, e) => _window.InstallDxvkButton_Click(s, e);
        Grid.SetColumn(installBtn, 3);
        row.Children.Add(installBtn);

        // Col 4 — Cog button
        var cogBtn = CogDialog.MakeCogButton(L("DXVK Settings"));
        cogBtn.Tag = card;
        cogBtn.IsEnabled = !isDisabled;
        cogBtn.Opacity = isDisabled ? 0.35 : 1.0;
        cogBtn.Click += (s, e) => _window.DxvkCogButton_Click(s, e);
        Grid.SetColumn(cogBtn, 4);
        row.Children.Add(cogBtn);

        // Col 5 — Delete button
        bool showDelete = card.DxvkDeleteVisibility == Visibility.Visible;
        var deleteBtn = new Button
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
            Tag = card,
            Opacity = showDelete ? 1.0 : 0.0,
            IsHitTestVisible = showDelete,
        };
        ToolTipService.SetToolTip(deleteBtn, L("Remove DXVK"));
        deleteBtn.Click += (s, e) => _window.UninstallDxvkButton_Click(s, e);
        Grid.SetColumn(deleteBtn, 5);
        row.Children.Add(deleteBtn);

        body.Children.Add(row);
    }

    private void BuildDgVoodooRow(GameCardViewModel card, StackPanel body)
    {
        _window.ViewModel.SetLastUiAction($"BuildDgVoodooRow({card.GameName})");
        var gameName    = card.GameName;
        var store       = card.Source ?? "";
        var installPath = card.InstallPath ?? "";

        var dgSvc   = App.Services.GetRequiredService<DgVoodooService>();
        var manifest = _window.ViewModel.Manifest;

        bool isInstalled = dgSvc.IsDeployed(installPath);

        // Status: show deployed version — prefer stored per-game override, else latest from manifest
        string? latestVersion = manifest?.DgVoodooVersions?.Keys.FirstOrDefault();
        var activeVersion = _window.ViewModel.GetDgVoodooVersion(gameName, store) ?? latestVersion;
        string statusText  = isInstalled ? (activeVersion != null ? $"v{activeVersion}" : L("Installed")) : L("Ready");
        string statusColor = isInstalled ? "#5ECB7D" : "#A0AABB";

        // ── Row grid ──────────────────────────────────────────────────────────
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
            Text = "dgVoodoo2",
            FontSize = 12,
            Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush),
            VerticalAlignment = VerticalAlignment.Center,
        };
        // The install button is disabled when the manifest lists no dgVoodoo2 versions and
        // disabled buttons show no tooltip, so the reason is added to this label.
        ToolTipService.SetToolTip(label,
            L("dgVoodoo2 — translates DX9 calls to DX11, enabling ReShade compute shaders and DLSS5 Feeder on DX9 games.\nDeploys D3D9.dll + dgVoodoo.conf to the game folder.")
            + (manifest?.DgVoodooVersions?.Count > 0
                ? ""
                : "\n\n" + L("Install isn't available right now: no dgVoodoo2 versions are listed in the online data. Try Refresh later.")));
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
            ToolTipService.SetToolTip(statusBlock, L("Click to open dgVoodoo2 releases page"));
            statusBlock.PointerPressed += (s, e) =>
                _ = Windows.System.Launcher.LaunchUriAsync(new Uri("https://github.com/dege-diosg/dgVoodoo2/releases"));
            statusBlock.PointerEntered += (s, e) => _window.LinkText_PointerEntered(s, e);
            statusBlock.PointerExited  += (s, e) => _window.LinkText_PointerExited(s, e);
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
        ToolTipService.SetToolTip(infoBtn, L("Open dgVoodoo2 releases page"));
        infoBtn.Click += (s, e) =>
            _ = Windows.System.Launcher.LaunchUriAsync(new Uri("https://github.com/dege-diosg/dgVoodoo2/releases"));
        Grid.SetColumn(infoBtn, 2);
        row.Children.Add(infoBtn);

        // Col 3 — Install button
        var installBtn = new Button
        {
            Content = isInstalled ? "↺  " + L("Redeploy") + " dgVoodoo2" : "⬇  " + L("Install") + " dgVoodoo2",
            FontSize = 12,
            Height = 32,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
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
            IsEnabled = manifest?.DgVoodooVersions?.Count > 0,
        };
        ToolTipService.SetToolTip(installBtn,
            isInstalled ? L("Redeploy dgVoodoo2 — refreshes D3D9.dll and dgVoodoo.conf from staged version")
                        : L("Install dgVoodoo2 — deploys D3D9.dll and dgVoodoo.conf to the game folder"));

        installBtn.Click += (s, ev) => UIFactory.Safe(async () => {
            if (string.IsNullOrEmpty(installPath)) return;
            await InstallDgVoodooCoreAsync(card, installBtn);
        });
        Grid.SetColumn(installBtn, 3);
        row.Children.Add(installBtn);

        // Col 4 — Cog
        var cogBtn = CogDialog.MakeCogButton(isInstalled ? L("dgVoodoo2 Settings")
            : L("Choose DirectX 11 or 12 output, fullscreen mode or a dgVoodoo2 version."));
        cogBtn.Click += async (s, ev) =>
        {
            try
            {
                var cog = new CogDialog("dgVoodoo2", _window.Content.XamlRoot);
                if (!isInstalled)
                {
                    await AddLegacyGraphicsControlsAsync(cog, card);
                    cog.AddSection(L("Standard DirectX 9 install"));
                }
                else
                    cog.AddNote(L("Remove the standard installation before switching to a managed graphics converter."));

                // Build version list from live GitHub releases (+ manifest fallback for older versions)
                var versionMap = await dgSvc.ListAvailableVersionsAsync(manifest?.DgVoodooVersions);
                var versions = versionMap.Keys.ToList();
                if (versions.Count == 0)
                {
                    cog.AddEmpty(L("No dgVoodoo2 versions are available in the manifest."));
                    AddHideExtraSection(cog, ExtraIds.DgVoodoo);
                    await cog.ShowAsync();
                    return;
                }

                var currentVersion = _window.ViewModel.GetDgVoodooVersion(gameName, store) ?? versions[0];
                int currentIdx = versions.IndexOf(currentVersion);
                if (currentIdx < 0) currentIdx = 0;

                ComboBox? versionCombo = null;

                // Picking a version saves it and, if dgVoodoo2 is installed, redeploys it straight away
                async Task RedeployAsync(string selectedVersion, string versionUrl)
                {
                    if (versionCombo != null) versionCombo.IsEnabled = false;
                    cog.SetStatus(L("Deploying dgVoodoo2 v{0}...", selectedVersion));
                    try
                    {
                        await Task.Run(() => dgSvc.EnsureStagedAsync(selectedVersion, versionUrl));
                        if (await Task.Run(() => AuxInstallService.HasBridgeReShade(installPath)))
                        {
                            cog.SetError(BridgeConverterConflict());
                            return;
                        }
                        var redeployed = await Task.Run(() => dgSvc.DeployToGame(installPath, selectedVersion, is64Bit: !card.Is32Bit));
                        if (redeployed.Count > 0)
                        {
                            CrashReporter.Log($"[BuildDgVoodooRow] Redeployed dgVoodoo2 v{selectedVersion} for '{gameName}'");
                            cog.SetSuccess(L("dgVoodoo2 v{0} deployed to the game folder.", selectedVersion));
                        }
                        else
                        {
                            CrashReporter.Log($"[BuildDgVoodooRow] Redeploy of v{selectedVersion} deployed no files for '{gameName}'");
                            cog.SetError(L("dgVoodoo2 v{0} couldn't be deployed. See the log for details.", selectedVersion));
                        }
                    }
                    catch (Exception ex)
                    {
                        CrashReporter.Log($"[BuildDgVoodooRow] Redeploy failed — {ex.Message}");
                        cog.SetError(L("dgVoodoo2 v{0} couldn't be deployed: {1}", selectedVersion, ex.Message));
                    }
                    finally
                    {
                        if (versionCombo != null) versionCombo.IsEnabled = true;
                    }
                    RequestExtrasRebuild(card);
                }

                versionCombo = cog.AddCombo(L("Version"),
                    L("The dgVoodoo2 version used for this game."),
                    versions, currentIdx, i =>
                    {
                        if (AuxInstallService.HasBridgeReShade(installPath))
                        {
                            cog.SetError(BridgeConverterConflict());
                            return false;
                        }
                        var selectedVersion = versions[i];
                        _window.ViewModel.SetDgVoodooVersion(gameName, selectedVersion, store);

                        // Redeploy if already installed
                        if (isInstalled && versionMap.TryGetValue(selectedVersion, out var versionUrl))
                            _ = RedeployAsync(selectedVersion, versionUrl);
                        else
                            cog.SetSuccess(L("Version set to {0}. It will be used when you install dgVoodoo2.", selectedVersion));
                        return true;
                    });
                versionCombo.MaxDropDownHeight = 300;

                cog.AddNote(L("If dgVoodoo2 is installed on this game, picking a version redeploys it to the game folder straight away."));

                AddHideExtraSection(cog, ExtraIds.DgVoodoo);
                await cog.ShowAsync();
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[BuildDgVoodooRow] dgVoodoo2 settings dialog failed for '{gameName}' — {ex.Message}");
            }
        };
        Grid.SetColumn(cogBtn, 4);
        row.Children.Add(cogBtn);

        // Col 5 — Remove button (visible only when installed)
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
            Opacity = isInstalled ? 1.0 : 0.0,
            IsHitTestVisible = isInstalled,
        };
        ToolTipService.SetToolTip(removeBtn, L("Remove dgVoodoo2 from this game"));
        removeBtn.Click += (s, ev) =>
        {
            if (string.IsNullOrEmpty(installPath)) return;
            if (UninstallDgVoodooCore(card) is { } why)
                _window.ShowStatusBarMessage(why, TimeSpan.FromSeconds(10));
        };
        Grid.SetColumn(removeBtn, 5);
        row.Children.Add(removeBtn);

        body.Children.Add(row);
    }

    private static string BridgeConverterConflict() =>
        L("Remove NR Nexus Bridge before changing the graphics converter.");

    /// <summary>The dgVoodoo2 remove button's work (shared with Tune presets).</summary>
    private string? UninstallDgVoodooCore(GameCardViewModel card)
    {
        var gameName    = card.GameName;
        var store       = card.Source ?? "";
        var installPath = card.InstallPath ?? "";
        if (AuxInstallService.HasBridgeReShade(installPath)) return BridgeConverterConflict();
        if (DgVoodooService.HasLegacyInstall(installPath)) return LegacyPresetConflict();
        var dgSvc       = App.Services.GetRequiredService<DgVoodooService>();
        {
            // Coexistence guard: don't remove if Luma or Feeder also needs dgVoodoo2
            bool lumaNeeds    = card.LumaStatus == GameStatus.Installed;
            bool feederNeeds  = File.Exists(Path.Combine(installPath, "dlss5-feed.addon32"))
                             || File.Exists(Path.Combine(installPath, "dlss5-feed.addon64"));
            if (lumaNeeds || feederNeeds)
            {
                CrashReporter.Log($"[BuildDgVoodooRow] {(lumaNeeds ? "Luma" : "Feeder")} still installed — only clearing standalone flag for '{gameName}'");
                _window.ViewModel.SetDgVoodooStandalone(gameName, false, store);
                RequestExtrasRebuild(card);
                return null;
            }
            // RemoveFromGame can return without removing anything (ownership, lock or I/O failure).
            if (!dgSvc.IsDeployed(installPath)) return L("Couldn't verify the installed dgVoodoo2 files.");
            dgSvc.RemoveFromGame(installPath);
            if (AuxInstallService.HasBridgeReShade(installPath)) return BridgeConverterConflict();
            if (File.Exists(Path.Combine(installPath, DgVoodooService.D3D9Dll + ".original"))
                || File.Exists(Path.Combine(installPath, DgVoodooService.ConfFile)))
                return L("Couldn't remove dgVoodoo2. Close the game and check the installed files.");
            _window.ViewModel.SetDgVoodooStandalone(gameName, false, store);
            CrashReporter.Log($"[BuildDgVoodooRow] dgVoodoo2 removed for '{gameName}'");

            // ReShade ran as dxgi.dll beside dgVoodoo2: back to the game's own name and update the record, no reinstall.
            // It stays dxgi.dll when another file has that name (dgVoodoo2's backup was the game's own d3d9.dll).
            if (card.IsRsInstalled
                && card.RsInstalledFile?.Equals("dxgi.dll", StringComparison.OrdinalIgnoreCase) == true
                && _window.ViewModel.ResolveRsDllNameForAsiOff(card) is { } nativeName)
            {
                try
                {
                    var newName = DgVoodooReShade.ReturnToNativeName(installPath, nativeName, AuxInstallService.IsReShadeFileStrict);
                    if (newName != null)
                    {
                        if (card.RsRecord != null)
                        {
                            card.RsRecord.InstalledAs = newName;
                            _auxInstallService.SaveAuxRecord(card.RsRecord);
                        }
                        card.RsInstalledFile = newName;
                    }
                    CrashReporter.Log($"[BuildDgVoodooRow] ReShade is {newName ?? "still dxgi.dll"} after removing dgVoodoo2 for '{gameName}'");
                }
                catch (Exception rsEx)
                {
                    CrashReporter.Log($"[BuildDgVoodooRow] Failed to clean up dxgi.dll for '{gameName}' — {rsEx.Message}");
                }
            }

            RequestExtrasRebuild(card);
            return null;
        }
    }

    /// <summary>
    /// The dgVoodoo2 install button's work (shared with Tune presets): the per-game version (else the newest),
    /// staging, deploy, and the ReShade d3d9.dll → dxgi.dll copy. <paramref name="installBtn"/> is the row's button
    /// (null from Tune). Returns null on success, else an error.
    /// </summary>
    private async Task<string?> InstallDgVoodooCoreAsync(GameCardViewModel card, Button? installBtn)
    {
        var gameName    = card.GameName;
        var store       = card.Source ?? "";
        var installPath = card.InstallPath ?? "";
        var dgSvc       = App.Services.GetRequiredService<DgVoodooService>();
        var manifest    = _window.ViewModel.Manifest;
        if (string.IsNullOrEmpty(installPath))
            return L("No dgVoodoo2 versions are listed in the online data. Try Refresh later.");
        if (await Task.Run(() => AuxInstallService.HasBridgeReShade(installPath))) return Refuse(BridgeConverterConflict());
        if (DgVoodooService.HasLegacyInstall(installPath)) return Refuse(LegacyPresetConflict());
        // A custom DLL the user installed through RHI holds d3d9.dll: never overwrite it
        if (CustomDllService.OwnersInFolder(installPath).TryGetValue(DgVoodooService.D3D9Dll, out var customOwner))
        {
            var why = L("{0} is used by {1} in this game. Remove the custom DLL first, then install dgVoodoo2.", DgVoodooService.D3D9Dll, customOwner);
            CrashReporter.Log($"[BuildDgVoodooRow] '{gameName}': {why}");
            if (installBtn != null)
            {
                installBtn.Content = L("d3d9.dll in use");
                ToolTipService.SetToolTip(installBtn, why);
            }
            return why;
        }

        if (installBtn != null)
        {
            installBtn.IsEnabled = false;
            installBtn.Content   = L("Installing...");
        }

        // ReShade at d3d9.dll moves to dxgi.dll (dgVoodoo2's DirectX 11 output). Its file normally ends up in
        // d3d9.dll.original; when that slot is taken it's copied to a temp file first, or it would be lost.
        var d3d9Path  = Path.Combine(installPath, DgVoodooService.D3D9Dll);
        var dxgiPath  = Path.Combine(installPath, "dxgi.dll");
        string? rsTempCopy = null;
        bool dxgiBackedUp = false, rsCopied = false;
        string Refuse(string why)
        {
            CrashReporter.Log($"[BuildDgVoodooRow] '{gameName}': not installing dgVoodoo2 — {why}");
            if (installBtn != null)
            {
                installBtn.Content   = "❌ " + L("Deploy failed");
                installBtn.IsEnabled = true;
                ToolTipService.SetToolTip(installBtn, why);
                _window.ShowStatusBarMessage(why, TimeSpan.FromSeconds(10));
            }
            return why;
        }
        try
        {
            // Pick version: prefer stored per-game override, else latest live GitHub release (manifest fallback)
            var storedVersion = _window.ViewModel.GetDgVoodooVersion(gameName, store);
            var resolved = await dgSvc.ResolveVersionAsync(storedVersion, manifest?.DgVoodooVersions);
            if (resolved == null)
                return L("No dgVoodoo2 versions are listed in the online data. Try Refresh later.");
            var (resolvedVersion, resolvedUrl) = resolved.Value;

            await dgSvc.EnsureStagedAsync(resolvedVersion, resolvedUrl); // stay on the UI thread: card and button updates follow

            bool moveReShade = card.IsRsInstalled
                && card.RsInstalledFile?.Equals("d3d9.dll", StringComparison.OrdinalIgnoreCase) == true;
            bool d3d9SlotTaken = File.Exists(d3d9Path + ".original");
            if (moveReShade)
            {
                bool wouldLose = await Task.Run(() => DgVoodooReShade.WouldBeLost(d3d9Path, AuxInstallService.IsReShadeFileStrict));
                // Another RHI component's dxgi.dll (a custom DLL, OptiScaler, an Extras mod, ...) is never replaced
                string? dxgiOwner = null;
                if (File.Exists(dxgiPath))
                {
                    if (_window.ViewModel.GetRhiDllOwners(card).TryGetValue("dxgi.dll", out var owner) && owner != "ReShade")
                        dxgiOwner = owner;
                    else
                        dxgiOwner = await Task.Run(() => AuxInstallService.IdentifyDxgiFile(dxgiPath)) switch
                        {
                            AuxInstallService.DxgiFileType.OptiScaler => "OptiScaler",
                            AuxInstallService.DxgiFileType.Dxvk       => "DXVK",
                            _                                         => null,
                        };
                }
                // Without that name ReShade would stop loading, and its record would point at dgVoodoo2's d3d9.dll
                if (dxgiOwner != null)
                    return Refuse(L("{0} is used by {1} in this game. Remove {1} first.", "dxgi.dll", dxgiOwner));
                {
                    if (await Task.Run(() => AuxInstallService.HasBridgeReShade(installPath))) return Refuse(BridgeConverterConflict());
                    switch (await Task.Run(() => AuxInstallService.BackupForeignDllChecked(dxgiPath)))
                    {
                        case AuxInstallService.ForeignBackupResult.Blocked:
                            return Refuse(L("{0} in the game folder isn't ReShade, and {0}.original already holds a backup of an earlier file. " +
                                "RHI won't overwrite either. Move one of them out of the game folder and try again.", "dxgi.dll"));
                        case AuxInstallService.ForeignBackupResult.Failed:
                            return Refuse(L("Couldn't back up the existing {0} in the game folder (is the game running?). Nothing was changed.", "dxgi.dll"));
                        case AuxInstallService.ForeignBackupResult.BackedUp:
                            dxgiBackedUp = true;
                            break;
                    }
                    if (wouldLose)
                    {
                        rsTempCopy = Path.Combine(Path.GetTempPath(), $"rhi-reshade-{Guid.NewGuid():N}.dll");
                        File.Copy(d3d9Path, rsTempCopy);
                    }
                }
            }

            var deployed = await Task.Run(() =>
                dgSvc.DeployToGame(installPath, resolvedVersion, is64Bit: !card.Is32Bit));

            if (deployed.Count > 0)
            {
                _window.ViewModel.SetDgVoodooStandalone(gameName, true, store);
                CrashReporter.Log($"[BuildDgVoodooRow] dgVoodoo2 v{resolvedVersion} deployed standalone for '{gameName}'");

                // If ReShade was at d3d9.dll, dgVoodoo2's SentinelBackup has already saved it
                // as d3d9.dll.original (or it's the temp copy, when that slot held another file).
                // Copy it to dxgi.dll so ReShade hooks dgVoodoo2's DX11 output.
                // Do NOT move d3d9.dll (that's now dgVoodoo2).
                if (moveReShade)
                {
                    CrashReporter.Log($"[BuildDgVoodooRow] Copying ReShade from {(rsTempCopy != null ? "the temp copy" : "D3D9.dll.original")} → dxgi.dll for dgVoodoo2 coexistence on '{gameName}'");
                    try
                    {
                        // No sentinel needed on dxgi.dll — this is our file, not a foreign DLL.
                        var sentinelPath = d3d9Path + ".original";
                        // A slot that was already taken holds ReShade only when it says so: never copy the game's own d3d9.dll
                        var rsSource = rsTempCopy
                            ?? (AuxInstallService.HasRealBackup(d3d9Path)
                                && (!d3d9SlotTaken || AuxInstallService.IsReShadeFileStrict(sentinelPath)) ? sentinelPath : null);
                        if (rsSource != null)
                        {
                            File.Copy(rsSource, dxgiPath, overwrite: true);
                            rsCopied = true;
                            // Update ReShade tracking record
                            if (card.RsRecord != null)
                            {
                                card.RsRecord.InstalledAs = "dxgi.dll";
                                _auxInstallService.SaveAuxRecord(card.RsRecord);
                            }
                            card.RsInstalledFile = "dxgi.dll";
                            CrashReporter.Log($"[BuildDgVoodooRow] ReShade copied to dxgi.dll for '{gameName}'");
                        }
                        else
                        {
                            CrashReporter.Log($"[BuildDgVoodooRow] D3D9.dll.original isn't ReShade — skipping coexistence copy for '{gameName}'");
                        }
                    }
                    catch (Exception rsEx)
                    {
                        CrashReporter.Log($"[BuildDgVoodooRow] Failed to copy ReShade to dxgi.dll for '{gameName}' — {rsEx.Message}");
                    }
                }

                // Rebuild after everything (including ReShade reinstall) is complete
                RequestExtrasRebuild(card);
                return null;
            }
            if (installBtn != null)
            {
                installBtn.Content = "❌ " + L("Deploy failed");
                installBtn.IsEnabled = true;
            }
            return L("dgVoodoo2 v{0} couldn't be deployed. See the log for details.", resolvedVersion);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[BuildDgVoodooRow] Install failed for '{gameName}' — {ex.Message}");
            if (installBtn != null)
            {
                installBtn.Content   = "❌ " + L("Failed");
                installBtn.IsEnabled = true;
            }
            return L("dgVoodoo2 couldn't be installed: {0}", ex.Message);
        }
        finally
        {
            // ReShade didn't take dxgi.dll after all: the file that was there goes back
            if (dxgiBackedUp && !rsCopied) AuxInstallService.RestoreForeignDll(dxgiPath);
            if (rsTempCopy != null && File.Exists(rsTempCopy))
            {
                try { File.Delete(rsTempCopy); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                { CrashReporter.Log($"[BuildDgVoodooRow] Couldn't delete the temp ReShade copy — {ex.Message}"); }
            }
        }
    }
}
