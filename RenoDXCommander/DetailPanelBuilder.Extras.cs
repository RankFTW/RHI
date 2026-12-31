// DetailPanelBuilder.Extras.cs — Extras section: Ultimate ASI Loader and future extras.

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
    public void BuildExtrasSection(GameCardViewModel card)
    {
        _extrasRebuildGen++;
        _extrasRebuildPending = false;
        _window.ViewModel.SetLastUiAction($"BuildExtrasSection({card.GameName})");
        var __exSw = System.Diagnostics.Stopwatch.StartNew();
        _window.ExtrasPanel.Children.Clear();
        Layout.ShowSection("Extras");

        // ── Collapsible header ────────────────────────────────────────────────
        const string extrasSectionKey = "Extras";
        bool exCollapsed = Layout.IsCollapsed(extrasSectionKey);

        var exArrow = new TextBlock
        {
            Text      = exCollapsed ? "▶" : "▼",
            FontSize  = 10,
            Foreground = UIFactory.Brush(ResourceKeys.TextTertiaryBrush),
            VerticalAlignment = VerticalAlignment.Center,
            Margin    = new Thickness(0, 0, 6, 0),
        };
        var exTitle = new TextBlock
        {
            Text       = L("Extras"),
            FontSize   = 13,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = UIFactory.Brush(ResourceKeys.TextPrimaryBrush),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var exHeaderRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 0 };
        ToolTipService.SetToolTip(exArrow, SectionHeaderTooltip);
        ToolTipService.SetToolTip(exTitle, SectionHeaderTooltip);
        exHeaderRow.Children.Add(MakeDragHandle(_window.ExtrasContainer));
        exHeaderRow.Children.Add(exArrow);
        exHeaderRow.Children.Add(exTitle);
        _window.ExtrasPanel.Children.Add(exHeaderRow);
        Layout.RegisterHeader(extrasSectionKey, exHeaderRow);

        var exBody = new StackPanel { Spacing = 10, Visibility = exCollapsed ? Visibility.Collapsed : Visibility.Visible };
        _window.ExtrasPanel.Children.Add(exBody);

        exHeaderRow.PointerEntered += (s, e) => exTitle.Foreground = UIFactory.Brush(ResourceKeys.AccentTealBrush);
        exHeaderRow.PointerExited  += (s, e) => exTitle.Foreground = UIFactory.Brush(ResourceKeys.TextPrimaryBrush);
        var exHandCursor  = HandCursor;
        var exArrowCursor = ArrowCursor;
        var exCursorProp  = DetailPanelBuilder.CursorProp;
        exHeaderRow.PointerEntered += (s, e) => exCursorProp?.SetValue(exHeaderRow, exHandCursor);
        exHeaderRow.PointerExited  += (s, e) => exCursorProp?.SetValue(exHeaderRow, exArrowCursor);

        // ── Collapsed summary + memoize Extras conflict checks once for this whole section build ──
        BeginExtrasConflictBatch(card);
        try
        {
        var vm = _window.ViewModel;
        var gn = card.GameName;
        var gs = card.Source ?? "";
        var installPath = card.InstallPath ?? "";
        var installedExtras = GetInstalledExtras(card);
        bool hsfInstalled = installedExtras.Contains(ExtraKind.Hsf);
        bool encoreInstalled = installedExtras.Contains(ExtraKind.RtxEncore);
        bool unityBridgeInstalled = IsUnityBridgeInstalledCached(card);
        var dgSvc = App.Services.GetRequiredService<DgVoodooService>();
        bool legacyInstalled = !string.IsNullOrEmpty(installPath) && DgVoodooService.HasLegacyInstall(installPath);
        bool dgvInstalled = !legacyInstalled && !string.IsNullOrEmpty(installPath) && dgSvc.IsDeployed(installPath);
        var exSummaryEntries = new List<(string, string?)>();
        // ASI Loader: the install record is what the row goes by; the saved name can be missing (loaders adopted by older versions)
        var ualAs = (string.IsNullOrEmpty(installPath) ? null
            : _auxInstallService.FindRecord(gn, installPath, UltimateAsiLoaderService.AddonType)?.InstalledAs) ?? vm.GetUalInstalledAs(gn, gs);
        if (!string.IsNullOrEmpty(ualAs))                                                  exSummaryEntries.Add(("ASI Loader", ualAs));
        if (vm.GetRtx40MfgInstalled(gn, gs))                                               exSummaryEntries.Add(("Universal MFG", L("On")));
        if (card.MfgAdaInstalled)                                                          exSummaryEntries.Add(("MFG Unlock", L("On")));
        if (vm.GetDlssg2030Installed(gn, gs))                                              exSummaryEntries.Add(("DLSSG for SM86", L("On")));
        if (card.IsOsInstalled)
            exSummaryEntries.Add(("OptiScaler", ComponentOverrideNotes.Line(vm, card, "Os") is { } osNotes
                ? $"{card.OsInstalledVersion ?? L("Installed")} ({osNotes.Replace(" · ", ", ")})" : card.OsInstalledVersion));
        if (unityBridgeInstalled)                                                          exSummaryEntries.Add(("Unity Bridge", L("On")));
        if (hsfInstalled)                                                                  exSummaryEntries.Add(("HSF", L("On")));
        if (encoreInstalled)                                                               exSummaryEntries.Add(("RTX Encore", L("On")));
        if (installedExtras.Contains(ExtraKind.AnrStandalone))                             exSummaryEntries.Add((AnrStandaloneService.ShortName, AnrStandaloneService.ReadVersion(installPath) ?? L("On")));
        if (!string.IsNullOrEmpty(vm.GetDeInstalledAs(gn, gs)))                            exSummaryEntries.Add(("DLSS Enabler", L("On")));
        if (card.IsDxvkInstalled)                                                           exSummaryEntries.Add(("DXVK", card.DxvkInstalledVersion ?? L("On")));
        if (legacyInstalled) exSummaryEntries.Add((L("API conversion"), DgVoodooService.HasPendingLegacy(installPath) ? L("Interrupted") : L("Installed")));
        if (dgvInstalled)                                                                   exSummaryEntries.Add(("dgVoodoo2", vm.GetDgVoodooVersion(gn, gs) ?? _window.ViewModel.Manifest?.DgVoodooVersions?.Keys.FirstOrDefault()));
        if (vm.GetBfiPresenterInstalledAs(gn, gs) != null)                                  exSummaryEntries.Add(("BFI Presenter", L("On")));
        if (card.AntiDeadzoneDll != null) exSummaryEntries.Add(("Anti-Deadzone", L("On")));
        if (card.IsGyro4AllInstalled) exSummaryEntries.Add(("Gyro4All", L("On")));
        if (vm.GetHdrBridgeInstalledAs(gn, gs) != null)                                     exSummaryEntries.Add(("HDR Bridge", L("On")));
        if (vm.CustomDlls.GetRecords(gn, gs) is { Count: > 0 } customDllRecs)               exSummaryEntries.Add((L("Custom DLLs"), customDllRecs.Count.ToString()));
        var exSummary = DetailPanelBuilder.MakeSectionSummaryInlines(exSummaryEntries, L("Extras installed for this game."));
        if (exSummary != null)
        {
            exSummary.Visibility = exCollapsed ? Visibility.Visible : Visibility.Collapsed;
            exHeaderRow.Children.Add(exSummary);
        }

        exHeaderRow.PointerPressed += (s, e) =>
        {
            bool nowCollapsed = exBody.Visibility == Visibility.Visible;
            exBody.Visibility = nowCollapsed ? Visibility.Collapsed : Visibility.Visible;
            exArrow.Text = nowCollapsed ? "▶" : "▼";
            if (exSummary != null)
                exSummary.Visibility = nowCollapsed ? Visibility.Visible : Visibility.Collapsed;
            Layout.SetCollapsed(extrasSectionKey, nowCollapsed);
        };

        // ── Rows ──────────────────────────────────────────────────────────────
        // Each row goes through AddExtraRow (DetailPanelBuilder.Extras.Hidden.cs), which leaves out hidden components;
        // a group's separator (Tabs / Spotlight: card title) is only added when the group shows a row.
        BeginExtraRows(exBody);
        AddExtraRow(card, ExtraIds.AsiLoader, true, !string.IsNullOrEmpty(ualAs), BuildUalRow);
        AddExtraRow(card, ExtraIds.OptiScaler, card.OsRowVisibility == Visibility.Visible, card.IsOsInstalled, BuildOsRow);
        // Unity Upscaler Bridge: an OptiScaler plugin, Unity games only
        AddExtraRow(card, ExtraIds.UnityBridge, IsUnityGame(card) || unityBridgeInstalled, unityBridgeInstalled, BuildUnityBridgeRow);

        // Frame gen for any game: adds frame generation itself (no DLSS-G of its own needed).
        // Universal MFG Unlocker (1.8+) and MFG Unlock (2.0+) also unlock/enhance games that ship DLSS-G.
        BeginExtraGroup(L("Frame Gen for Any Game"));
        // HSF: manifest flag "hsf"; always shown where HSF is already installed, so it can be removed
        AddExtraRow(card, ExtraIds.Hsf, FeatureFlags.Hsf || hsfInstalled, hsfInstalled, BuildHsfRow);
        AddExtraRow(card, ExtraIds.RtxEncore, true, encoreInstalled, BuildRtxEncoreRow);
        AddExtraRow(card, ExtraIds.UniversalMfg, true, vm.GetRtx40MfgInstalled(gn, gs), BuildRtx40MfgRow);
        AddExtraRow(card, ExtraIds.MfgUnlock, true, card.MfgAdaInstalled, BuildMfgAdaUnlockRow);

        // Games with DLSS frame gen: unlock more multipliers / older RTX cards / other GPUs in the game's own DLSS-G.
        // DLSS Enabler standalone belongs here: it answers the game's DLSS Frame Generation calls (Nexus page, 4.x).
        BeginExtraGroup(L("Games With DLSS Frame Gen"));
        AddExtraRow(card, ExtraIds.AnrStandalone, true, installedExtras.Contains(ExtraKind.AnrStandalone), BuildAnrStandaloneRow);
        AddExtraRow(card, ExtraIds.DlssEnabler, true, !string.IsNullOrEmpty(vm.GetDeInstalledAs(gn, gs)), BuildDlssEnablerRow);
        AddExtraRow(card, ExtraIds.Dlssg2030, true, vm.GetDlssg2030Installed(gn, gs), BuildDlssg2030Row);

        // Motion clarity: BFI Presenter (per game; DX add-on or Vulkan layer)
        BeginExtraGroup(L("Motion Clarity"));
        AddExtraRow(card, ExtraIds.BfiPresenter, true, vm.GetBfiPresenterInstalledAs(gn, gs) != null, BuildBfiPresenterRow);

        // HDR for SDR monitors: HDR Bridge (per game; ReShade add-on, DirectX 11 and 12)
        BeginExtraGroup(L("HDR on SDR Monitors"));
        AddExtraRow(card, ExtraIds.HdrBridge, true, vm.GetHdrBridgeInstalledAs(gn, gs) != null, BuildHdrBridgeRow);

        BeginExtraGroup(L("Controller"));
        AddExtraRow(card, ExtraIds.AntiDeadzone, true, card.AntiDeadzoneDll != null, (c, body) => BuildControllerRow(c, body, false));
        AddExtraRow(card, ExtraIds.Gyro, true, card.IsGyro4AllInstalled, (c, body) => BuildControllerRow(c, body, true));

        // API upgrades: DXVK, dgVoodoo2, and legacy graphics wrappers (keep managed wrapper accessible even after detected API changes)
        BeginExtraGroup(L("API Upgrades"));
        AddExtraRow(card, ExtraIds.Dxvk, card.IsDxvkToggleVisible, card.IsDxvkInstalled, BuildDxvkRow);
        AddExtraRow(card, ExtraIds.DgVoodoo, legacyInstalled || dgvInstalled || IsLegacyInput(card.GraphicsApi)
            || card.DetectedApis.Any(IsLegacyInput), legacyInstalled || dgvInstalled,
            legacyInstalled || (!dgvInstalled && card.GraphicsApi != GraphicsApiType.DirectX9)
                ? BuildLegacyGraphicsRow : BuildDgVoodooRow);

        // Other: the user's own DLLs from Custom\DLLs\ (every game)
        BeginExtraGroup(L("Other"));
        AddExtraRow(card, ExtraIds.CustomDlls, true, vm.CustomDlls.GetRecords(gn, gs).Count > 0, BuildCustomDllsRow);
        EndExtraRows();
        if (!Layout.IsTabs && MakeShowHiddenExtrasButton(card) is { } showHidden)
        {
            // Classic+: in the heading (Tabs / Spotlight put it beside Detailed / Compact)
            showHidden.Visibility = exCollapsed ? Visibility.Collapsed : Visibility.Visible;
            exHeaderRow.Children.Add(showHidden);
            exHeaderRow.PointerPressed += (_, _) => showHidden.Visibility = exBody.Visibility;
        }

        // Tabs (mockup A): the same rows as one list card
        if (Layout.IsTabs) Layout.ArrangeExtras(exBody, MakeShowHiddenExtrasButton(card));

        UpdateOsFeedback(card);
        // Tabs / Spotlight: refresh the tiles. Extras is built last in BuildOverridesPanel, so this
        // also covers the Management summary after a full rebuild.
        Layout.SummaryChanged();
        __exSw.Stop();
        CrashReporter.Log($"[BuildExtrasSection] Total: {__exSw.ElapsedMilliseconds}ms '{card.GameName}'");
        }
        finally
        {
            EndExtrasConflictBatch();
        }
    }

    
    public void OnExtrasCardPropertyChanged(GameCardViewModel card, string? propertyName)
    {
        UpdateOsFeedback(card);

        if (propertyName is "IsOsInstalled" or "OsActionLabel" or "OsStatusText"
            or "OsStatusColor" or "OsDeleteVisibility" or "OsRowVisibility"
            or "OsInstallEnabled" or "OsBtnBackground" or "OsInstalledFile" or "Is32Bit"
            // Installed state the Extras conflict checks read (MFG Unlock can be added from the addon picker)
            or "MfgAdaInstalled" or "Rtx40MfgInstalled"
            or "DxvkIsInstalling" or "IsDxvkInstalled" or "DxvkStatus")
        {
            RequestExtrasRebuild(card);
        }
    }

    
    public void UpdateOsFeedback(GameCardViewModel card)
    {
        _window.DetailOsProgress.Visibility = card.OsRowVisibility == Visibility.Visible ? card.OsProgressVisibility : Visibility.Collapsed;
        _window.DetailOsProgress.Value = card.OsProgress;
        _window.DetailOsMessage.Visibility = card.OsRowVisibility == Visibility.Visible ? card.OsMessageVisibility : Visibility.Collapsed;
        _window.DetailOsMessage.Text = card.OsActionMessage;
        _window.DetailOsMessage.Foreground = UIFactory.GetBrush(GetMessageColor(card.OsActionMessage));
    }

    
    private bool _extrasRebuildPending;
    private int _extrasRebuildGen;

    /// <summary>
    /// After an Extras ⚙ adds or removes nvngx_dlssnr.dll (Universal MFG Unlocker, MFG Unlock DLSS 5, RTX Encore):
    /// re-detect the game's DLSS files as the Neural Rendering installer does, then rebuild the DLSS / Streamline and
    /// Neural Rendering sections for the shown game. Without it the NR column stayed greyed out with "None" and the NR
    /// section had no ✓ until switching games (issue #174).
    /// </summary>
    internal async Task RefreshDlssAfterNrDllChangeAsync(GameCardViewModel card)
    {
        var dlssSvc = App.Services.GetRequiredService<IDlssStreamlineService>();
        var path = card.InstallPath ?? "";
        if (path.Length == 0) return;
        var detection = await Task.Run(() => dlssSvc.Detect(path));
        if (detection.HasAny)
        {
            dlssSvc.RecordDlssFound(card.GameName);
            dlssSvc.RecordTrustedPath(card.GameName, detection);
        }
        _window.DispatcherQueue?.TryEnqueue(() =>
        {
            card.DlssDetection = detection;
            card.ApplyDlssDetection(detection);
            card.RefreshDlssVersions(dlssSvc);
            if (_currentDetailCard != card) return;
            BuildNvidiaProfileSection(card, card.GameName);
            BuildNeuralRenderingSection(card);
        });
    }

    public void RequestExtrasRebuild(GameCardViewModel card)
    {
        if (Layout.IsTabs && !_builtOverrideSections.Contains("Extras"))
        {
            Layout.SummaryChanged();
            return;
        }
        if (_extrasRebuildPending) return;
        _extrasRebuildPending = true;
        var gen = _extrasRebuildGen;
        _window.DispatcherQueue.TryEnqueue(() =>
        {
            _extrasRebuildPending = false;
            if (gen != _extrasRebuildGen || _currentDetailCard != card) return;
            BuildExtrasSection(card);
        });
    }

    /// <summary>Hand cursor over an underlined (clickable) version label, like the Components section.</summary>
    private void AttachLinkCursor(TextBlock statusBlock)
    {
        statusBlock.PointerEntered += (s, e) => _window.LinkText_PointerEntered(s, e);
        statusBlock.PointerExited  += (s, e) => _window.LinkText_PointerExited(s, e);
    }

    private Grid MakeExtrasSeparator(string label, Border? container = null)
    {
        container ??= _window.ExtrasContainer;
        var grid = new Grid { ColumnSpacing = 8, Margin = new Thickness(0, 4, 0, 2) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
        // Same width as the rows' button column, so the label centres over the buttons
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(PanelColW(1, 0, 350, container.ActualWidth)) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });

        var text = new TextBlock
        {
            Text = $"———  {label}  ———",
            FontSize = 11,
            Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(text, 3);
        grid.Children.Add(text);
        return grid;
    }

    private void BuildOsRow(GameCardViewModel card, StackPanel body)
    {
        _window.ViewModel.SetLastUiAction($"BuildOsRow({card.GameName})");
        // Only add the row when it should be visible
        if (card.OsRowVisibility != Visibility.Visible) return;

        bool osGreyed = card.Is32Bit;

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
            Text = "OptiScaler",
            FontSize = 12,
            Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush),
            VerticalAlignment = VerticalAlignment.Center,
            TextDecorations = osGreyed ? Windows.UI.Text.TextDecorations.Strikethrough : Windows.UI.Text.TextDecorations.None,
            Opacity = osGreyed ? 0.35 : 1.0,
            Tag = card,
        };
        // osGreyed == 32-bit: the install button and cog are disabled (no tooltips), so say why here.
        // The game's OptiScaler overrides (DLL name, Update All) as a Game: line, shown under the name in Tabs / Spotlight
        var osNotes2 = ComponentOverrideNotes.For(_window.ViewModel, card, "Os");
        var osNoteLine = osNotes2.Count == 0 ? ""
            : "\n" + L("Game") + ": " + string.Join(" · ", osNotes2.Select(n => n.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".asi", StringComparison.OrdinalIgnoreCase) ? L("installs as {0}", n) : n));
        ToolTipService.SetToolTip(label, osGreyed
            ? L("OptiScaler: upscaler and frame generation injector.\nNot available for 32-bit games.") + osNoteLine
            : L("OptiScaler: upscaler and frame generation injector.") + osNoteLine);
        Grid.SetColumn(label, 0);
        row.Children.Add(label);

        // Col 1 — status
        var statusBlock = new TextBlock
        {
            Text = L(card.OsStatusText),
            FontSize = 12,
            Foreground = UIFactory.GetBrush(card.OsStatusColor),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalTextAlignment = Microsoft.UI.Xaml.TextAlignment.Center,
            TextDecorations = osGreyed
                ? Windows.UI.Text.TextDecorations.Strikethrough
                : (card.IsOsInstalled ? Windows.UI.Text.TextDecorations.Underline : Windows.UI.Text.TextDecorations.None),
            Opacity = osGreyed ? 0.35 : 1.0,
        };
        if (card.IsOsInstalled && !osGreyed)
        {
            var osVariant = _window.ViewModel.GetOsVariant(card.GameName, card.Source ?? "");
            var osWikiUrl = OsForkService.Get(osVariant)?.RepoUrl is { } forkRepo
                ? forkRepo + "/releases"
                : osVariant == "DlssNr"
                ? "https://github.com/wilsjo2/OptiScaler-DLSSNR-PreSR-Multipass/releases"
                : osVariant == "F5"
                ? "https://github.com/janblade/OptiScaler-F5-DLSSNR-Multipass/releases"
                : osVariant == "Nightly"
                ? "https://github.com/optiscaler/OptiScaler-nightly/releases"
                : "https://github.com/optiscaler/OptiScaler/wiki";
            if (OsVariants.IsCustom(osVariant) && OsCustomBuildService.Get(osVariant) is { } customOs)
            {
                // Custom build: no releases page, open its folder instead
                ToolTipService.SetToolTip(statusBlock, L("{0}{1}. Click to open its folder.", customOs.Label, customOs.DllVersion != null ? $" ({customOs.DllVersion})" : ""));
                var dir = customOs.Dir;
                statusBlock.PointerPressed += (s, e) =>
                {
                    try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true }); }
                    catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
                    { CrashReporter.Log($"[DetailPanelBuilder.Extras] Open custom build folder — {ex.Message}"); }
                };
            }
            else
            {
                ToolTipService.SetToolTip(statusBlock, L("Click to open OptiScaler releases"));
                statusBlock.PointerPressed += (s, e) => UIFactory.Safe(async () => await Windows.System.Launcher.LaunchUriAsync(new Uri(osWikiUrl)));
            }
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
            CornerRadius = new CornerRadius(8),
            Tag = card,
            DataContext = AddonType.OptiScaler,
        };
        ApplyInfoButtonStyle(infoBtn, card, AddonType.OptiScaler);
        var osVariantForInfo = _window.ViewModel.GetOsVariant(card.GameName, card.Source ?? "");
        if (OsForkService.Get(osVariantForInfo) is { RepoUrl: { } forkPage } forkInfo)
        {
            ToolTipService.SetToolTip(infoBtn, L("Open {0} GitHub page", forkInfo.Label));
            infoBtn.Click += (s, e) => _ = Windows.System.Launcher.LaunchUriAsync(new Uri(forkPage));
        }
        else if (osVariantForInfo == "DlssNr" || osVariantForInfo == "F5" || osVariantForInfo == "Nightly")
        {
            var forkUrl = osVariantForInfo == "F5"
                ? "https://github.com/janblade/OptiScaler-F5-DLSSNR-Multipass"
                : osVariantForInfo == "DlssNr"
                ? "https://github.com/wilsjo2/OptiScaler-DLSSNR-PreSR-Multipass"
                : "https://github.com/optiscaler/OptiScaler-nightly";
            var forkLabel = osVariantForInfo == "F5" ? "F5 DLSSNR" : osVariantForInfo == "DlssNr" ? "DLSS NR" : "OptiScaler Nightly";
            ToolTipService.SetToolTip(infoBtn, L("Open {0} GitHub page", forkLabel));
            infoBtn.Click += (s, e) => _ = Windows.System.Launcher.LaunchUriAsync(new Uri(forkUrl));
        }
        else
        {
            infoBtn.Click += (s, e) => _window.InfoButton_Click(s, e);
        }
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
            Background = UIFactory.GetBrush(card.OsBtnBackground),
            Foreground = UIFactory.GetBrush(card.OsBtnForeground),
            BorderBrush = UIFactory.GetBrush(card.OsBtnBorderBrush),
            BorderThickness = new Thickness(1),
            Tag = card,
            IsEnabled = card.OsInstallEnabled && !osGreyed,
            Opacity = osGreyed ? 0.35 : 1.0,
            IsHitTestVisible = !osGreyed,
        };
        // Tabs / Spotlight: plain "Install" / "Update" / "Reinstall" like the other rows there
        // (the button is narrower, and the row's label already says OptiScaler)
        var osLabel = Layout.IsTabs
            ? card.OsActionLabel.Replace(" OptiScaler", "").TrimStart('↺', '⬆', '⬇', ' ')
            : card.OsActionLabel;
        // No "◄ see Info" marker in Tabs / Spotlight: it crowds the narrower button, and the Info button is beside it
        installBtn.Content = WithInfoArrow(osLabel, !Layout.IsTabs && HasRealInfoContent(card, AddonType.OptiScaler), card.OsStatus == GameStatus.UpdateAvailable, installBtn);
        installBtn.Click += (s, e) => _window.InstallOsButton_Click(s, e);
        if (!osGreyed && ExtraBlocker(card, ExtraKind.OptiScaler) is { } osBlocker)
            ApplyExtraBlock(installBtn, label, ExtraKind.OptiScaler, osBlocker);
        Grid.SetColumn(installBtn, 3);
        row.Children.Add(installBtn);

        // Col 4 — Cog (⚙) button
        var cogBtn = CogDialog.MakeCogButton(L("OptiScaler settings"));
        cogBtn.Tag = card;
        cogBtn.IsEnabled = !osGreyed;
        cogBtn.Opacity = osGreyed ? 0.35 : 1.0;
        cogBtn.Click += (s, e) => _window.OsCogButton_ClickInternal(s, e);
        Grid.SetColumn(cogBtn, 4);
        row.Children.Add(cogBtn);

        // Col 5 — Delete (✕) button
        bool osShow = card.OsDeleteVisibility == Visibility.Visible;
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
            Opacity = (osGreyed || !osShow) ? 0 : 1.0,
            IsHitTestVisible = osShow && !osGreyed,
        };
        ToolTipService.SetToolTip(deleteBtn, L("Remove OptiScaler"));
        deleteBtn.Click += (s, e) => _window.UninstallOsButton_Click(s, e);
        Grid.SetColumn(deleteBtn, 5);
        row.Children.Add(deleteBtn);

        body.Children.Add(row);
    }

    /// <summary>Walks up the visual tree to find the parent ContentDialog.</summary>
    private static ContentDialog? FindParentContentDialog(DependencyObject element)
    {
        var parent = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(element);
        while (parent != null)
        {
            if (parent is ContentDialog d) return d;
            parent = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(parent);
        }
        return null;
    }

    private static Border MakeBadge(string text, string bg, string fg, string border)
    {
        return new Border
        {
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(5, 1, 5, 1),
            Background = UIFactory.GetBrush(bg),
            BorderBrush = UIFactory.GetBrush(border),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = text,
                FontSize = 10,
                Foreground = UIFactory.GetBrush(fg),
            },
        };
    }
}
