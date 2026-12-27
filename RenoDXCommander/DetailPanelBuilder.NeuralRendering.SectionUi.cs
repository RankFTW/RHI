using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

public partial class DetailPanelBuilder
{
    private void BuildNeuralRenderingSectionWithData(
        GameCardViewModel card,
        bool dlss5Installed, bool sfInstalled,
        bool nrDllPresent, bool nrDllOwnedByRhi, string? nrDllVersion,
        bool bridgePresent, bool feederPresent, bool upliftPresent, bool nrNexusPresent, bool neuralSlidersPresent,
        double containerWidth = 0)
    {
        // Guard: if the user navigated away before the background scan finished, bail out
        if (_window.ViewModel.SelectedGame != card) return;

        // Re-clear the panel in case another card was selected while we were scanning
        _window.NeuralRenderingPanel.Children.Clear();
        _nrPanelCard = card;
        _window.ViewModel.SetLastUiAction($"NeuralRenderingSectionWithData:Init({card.GameName})");

        var installPath = card.InstallPath!;
        var gameName    = card.GameName;
        var store       = card.Source ?? "";

        var rdx5Svc     = App.Services.GetRequiredService<Renodx5AddonService>();
        var addonSvc    = _window.ViewModel.AddonPackServiceInstance;
        var dlssSvc     = _dlssStreamlineService;
        bool hasDlss  = card.HasAnyDlssStreamline;
        bool isDx12   = card.GraphicsApi == GraphicsApiType.DirectX12;

        // Mutable install state — updated after install/uninstall so UpdateInstallBtnAppearance
        // never needs to re-check the filesystem (which blocks the UI thread).
        bool _dlss5Installed        = dlss5Installed;
        bool _sfInstalled           = sfInstalled;
        bool _bridgePresent         = bridgePresent;
        bool _feederPresent         = feederPresent;
        bool _upliftPresent         = upliftPresent;
        bool _nrNexusPresent        = nrNexusPresent;
        bool? installedNexusBridge = null;
        Action? refreshNexusDescription = null;
        bool _nrDllOwnedByRhi       = nrDllOwnedByRhi;
        bool _neuralSlidersPresent  = neuralSlidersPresent;
        var upliftSvc        = App.Services.GetRequiredService<UpliftService>();
        var nrNexusSvc       = App.Services.GetRequiredService<NrNexusService>();
        var neuralSlidersSvc = App.Services.GetRequiredService<NeuralSlidersService>();
        bool isDx11   = card.GraphicsApi == GraphicsApiType.DirectX11;
        bool isVulkan = card.GraphicsApi == GraphicsApiType.Vulkan;
        bool isDx9    = card.GraphicsApi == GraphicsApiType.DirectX9;
        bool is32Bit  = card.Is32Bit;
        bool isDx964bit = isDx9 && !is32Bit; // 64-bit DX9 — Feeder not needed, renodx-dlss handles these

        // ── Infer current method from installed state (migration) ─────────────
        string? storedMethod = _window.ViewModel.GetNrMethodOverride(gameName, store);
        if (storedMethod == null)
        {
            // Infer from what's on disk
            if (sfInstalled)
                storedMethod = NrMethodShortFuse;
            else if (dlss5Installed && bridgePresent)
                storedMethod = NrMethodDlss5ToolBridge;
            else if (dlss5Installed)
                storedMethod = NrMethodDlss5Tool;
            else if (feederPresent)
                storedMethod = NrMethodFeeder;
            else if (nrNexusPresent)
                storedMethod = NrMethodNrNexus;
            else if (upliftPresent)
                storedMethod = NrMethodUplift;
        }

        // ── Retired DX11 Bridge (1 Dec 2026): only shown where it's installed, so it can be removed ──
        bool showBridge = FeatureFlags.Dx11Bridge || bridgePresent;
        if (!showBridge && storedMethod == NrMethodDlss5ToolBridge)
        {
            // Saved choice with nothing on disk: fall back to the default instead of offering a hidden method
            storedMethod = dlss5Installed ? NrMethodDlss5Tool : null;
        }

        // ── Auto-select if nothing stored/inferred: GITC Uplift (AutoNrMethod) ──
        string effectiveMethod = storedMethod ?? AutoNrMethod(card);

        // ── Build method combo items (show all, disable inapplicable) ─────────
        var methodItems = new[]
        {
            new { Name = "GITC Uplift",                Key = NrMethodUplift,          Enabled = true },
            new { Name = "NR Nexus",                   Key = NrMethodNrNexus,         Enabled = NrMethodBlocked(card, NrMethodNrNexus) == null },
            new { Name = "ShortFuse DLSS Tool",          Key = NrMethodShortFuse,       Enabled = !is32Bit && card.GraphicsApi != GraphicsApiType.OpenGL },
            new { Name = "DLSS5 Tool",                 Key = NrMethodDlss5Tool,       Enabled = hasDlss && !is32Bit },
            new { Name = "DLSS5 Tool + DX11 Bridge",   Key = NrMethodDlss5ToolBridge, Enabled = hasDlss && (isDx11 || isVulkan) && !is32Bit },
            new { Name = "DLSS5 Feeder",               Key = NrMethodFeeder,          Enabled = true },
        }.Where(m => m.Key != NrMethodDlss5ToolBridge || showBridge).ToArray();
        bool upliftSelectedAtBuild = effectiveMethod == NrMethodUplift;

        // ── Header ────────────────────────────────────────────────────────────
        const string nrSectionKey = "NeuralRendering";
        bool nrCollapsed = Layout.IsCollapsed(nrSectionKey);

        var nrArrow = new TextBlock
        {
            Text      = nrCollapsed ? "▶" : "▼",
            FontSize  = 10,
            Foreground = UIFactory.Brush(ResourceKeys.TextTertiaryBrush),
            VerticalAlignment = VerticalAlignment.Center,
            Margin    = new Thickness(0, 0, 6, 0),
        };
        var nrTitle = new TextBlock
        {
            Text       = L("Neural Rendering"),
            FontSize   = 13,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = UIFactory.Brush(ResourceKeys.TextPrimaryBrush),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var nrHeaderRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 0 };
        ToolTipService.SetToolTip(nrArrow, SectionHeaderTooltip);
        ToolTipService.SetToolTip(nrTitle, SectionHeaderTooltip);
        nrHeaderRow.Children.Add(MakeDragHandle(_window.NeuralRenderingContainer));
        nrHeaderRow.Children.Add(nrArrow);
        nrHeaderRow.Children.Add(nrTitle);
        _window.NeuralRenderingPanel.Children.Add(nrHeaderRow);
        Layout.RegisterHeader(nrSectionKey, nrHeaderRow);

        // Body wrapper — all section content goes into this
        var nrBody = new StackPanel { Spacing = 6, Visibility = nrCollapsed ? Visibility.Collapsed : Visibility.Visible };
        // Tell Tabs/Spotlight which method is actually installed on disk so its card gets an "Installed" pill
        string? installedMethodKey = sfInstalled ? NrMethodShortFuse
            : (dlss5Installed && bridgePresent)  ? NrMethodDlss5ToolBridge
            : nrNexusPresent                     ? NrMethodNrNexus
            : dlss5Installed                     ? NrMethodDlss5Tool
            : feederPresent                      ? NrMethodFeeder
            : upliftPresent                      ? NrMethodUplift
            : null;
        nrBody.Tag = installedMethodKey;
        _window.NeuralRenderingPanel.Children.Add(nrBody);

        nrHeaderRow.PointerEntered += (s, e) => nrTitle.Foreground = UIFactory.Brush(ResourceKeys.AccentTealBrush);
        nrHeaderRow.PointerExited  += (s, e) => nrTitle.Foreground = UIFactory.Brush(ResourceKeys.TextPrimaryBrush);
        var nrHandCursor  = HandCursor;
        var nrArrowCursor = ArrowCursor;
        var nrCursorProp  = DetailPanelBuilder.CursorProp;
        nrHeaderRow.PointerEntered += (s, e) => nrCursorProp?.SetValue(nrHeaderRow, nrHandCursor);
        nrHeaderRow.PointerExited  += (s, e) => nrCursorProp?.SetValue(nrHeaderRow, nrArrowCursor);

        // ── Collapsed summary ─────────────────────────────────────────────────
        bool nrAnyInstalled = dlss5Installed || sfInstalled || feederPresent || bridgePresent || upliftPresent || nrNexusPresent;
        TextBlock? nrSummary = null;
        if (nrAnyInstalled || nrDllPresent)
        {
            var nrSummaryEntries = new List<(string, string?)>();
            string methodLabel = effectiveMethod switch
            {
                NrMethodShortFuse       => "DLSS Tool (SF)",
                NrMethodDlss5Tool       => "DLSS5 Tool",
                NrMethodDlss5ToolBridge => "DLSS5 Tool + Bridge",
                NrMethodFeeder          => "Feeder",
                NrMethodUplift          => "GITC Uplift",
                NrMethodNrNexus         => "NR Nexus",
                _                       => effectiveMethod,
            };
            if (nrAnyInstalled)
                nrSummaryEntries.Add((L("NR Method"), methodLabel));
            if (nrDllPresent)
                nrSummaryEntries.Add((L("NR DLL"), nrDllVersion));
            nrSummary = DetailPanelBuilder.MakeSectionSummaryInlines(nrSummaryEntries,
                L("Installed Neural Rendering method and NR DLL (nvngx_dlssnr.dll) version.\n"
                + "DLSS Tool (SF) = ShortFuse DLSS Tool."));
            if (nrSummary != null)
            {
                nrSummary.Visibility = nrCollapsed ? Visibility.Visible : Visibility.Collapsed;
                nrHeaderRow.Children.Add(nrSummary);
            }
        }

        nrHeaderRow.PointerPressed += (s, e) =>
        {
            bool nowCollapsed = nrBody.Visibility == Visibility.Visible;
            nrBody.Visibility = nowCollapsed ? Visibility.Collapsed : Visibility.Visible;
            nrArrow.Text = nowCollapsed ? "▶" : "▼";
            if (nrSummary != null)
                nrSummary.Visibility = nowCollapsed ? Visibility.Visible : Visibility.Collapsed;
            Layout.SetCollapsed(nrSectionKey, nowCollapsed);
        };

        // ── Row 1: Method combo + Addon Version combo + NR DLL version combo ──
        // ── Row 1: Method / [Pack Version] / DLSS5 Tool Version / NR DLL Version ──
        // 3 columns for DLSS5Tool/ShortFuse; 4 columns for Feeder/Bridge (adds pack version col)
        bool isFeederOrBridge = effectiveMethod == NrMethodFeeder || effectiveMethod == NrMethodDlss5ToolBridge;
        var row1 = new Grid { ColumnSpacing = 8 };
        // Fixed-pixel column widths — star columns inside StackPanel/ScrollViewer cause WinUI infinite layout loops
        const int NrRow1Cols = 4;
        const double NrRow1Spacing = 8.0;
        const double NrSectionPadding = 28.0 + 2.0; // Border Padding="14,12" (28px) + BorderThickness="1" (2px)
        double nrColW = containerWidth > NrSectionPadding
            ? (containerWidth - NrSectionPadding - (NrRow1Cols - 1) * NrRow1Spacing) / NrRow1Cols
            : 160.0;
        row1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(nrColW) }); // Method
        row1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(nrColW) }); // Pack version (Feeder/Bridge only)
        row1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(nrColW) }); // DLSS5 Tool / SF version
        row1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(nrColW) }); // NR DLL version

        // Method combo (col 0)
        var methodStack = new StackPanel { Spacing = 2 };
        methodStack.Children.Add(new TextBlock { Text = L("Method"), FontSize = 10, Foreground = UIFactory.Brush(ResourceKeys.TextTertiaryBrush) });

        var methodCombo = new ComboBox
        {
            FontSize = 11,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            CornerRadius = new CornerRadius(6),
            MaxDropDownHeight = 300,
        };
        foreach (var item in methodItems)
        {
            var cbi = new ComboBoxItem { Content = item.Name, IsEnabled = item.Enabled };
            if (!item.Enabled) cbi.Opacity = 0.4;
            methodCombo.Items.Add(cbi);
            if (item.Key == effectiveMethod)
                methodCombo.SelectedItem = cbi;
        }
        if (methodCombo.SelectedIndex < 0) methodCombo.SelectedIndex = 0;
        // Explain greyed-out items (disabled ComboBoxItems show no tooltip of their own).
        // Reasons mirror the Enabled conditions in methodItems above.
        var greyedReasons = new List<string>();
        if (is32Bit)
            greyedReasons.Add(showBridge ? L("ShortFuse DLSS Tool, DLSS5 Tool and DX11 Bridge need a 64-bit game.") : L("ShortFuse DLSS Tool and DLSS5 Tool need a 64-bit game."));
        else
        {
            if (card.GraphicsApi == GraphicsApiType.OpenGL)
                greyedReasons.Add(L("ShortFuse DLSS Tool isn't available for OpenGL games."));
            if (!hasDlss)
                greyedReasons.Add(showBridge ? L("DLSS5 Tool and DX11 Bridge need a game with native DLSS.") : L("DLSS5 Tool needs a game with native DLSS."));
            else if (showBridge && !(isDx11 || isVulkan))
                greyedReasons.Add(L("DLSS5 Tool + DX11 Bridge needs a DX11 or Vulkan game."));
        }
        var methodTip =
            L("GITC Uplift: Neural Rendering on any game, built for ease of use and performance (also great for virtual photography).") + "\n" +
            L("NR Nexus: all-in-one DLSS 5 NR (RTX 20–50), DLSS SR/DLAA, Auto HDR, up to 8× multi-frame generation (VFG, XeSS-FG, DLSS-G, Frayxel-FG) and Reflex, covering almost all Windows game graphics APIs (32/64-bit), no native DLSS required.") + "\n" +
            L("ShortFuse DLSS Tool: alternative full-stack install for native-DLSS games.") + "\n" +
            L("DLSS5 Tool: for DX12 native-DLSS games.") + "\n" +
            (!showBridge ? ""
                : FeatureFlags.Dx11Bridge ? L("DLSS5 Tool + DX11 Bridge: for DX11/Vulkan native-DLSS games.") + "\n"
                : L("DLSS5 Tool + DX11 Bridge: no longer offered. Remove it here, or switch to GITC Uplift.") + "\n") +
            L("DLSS5 Feeder: for games with no native DLSS (DX11, DX12, Vulkan, 32-bit).");
        if (greyedReasons.Count > 0)
            methodTip += "\n\n" + L("Greyed out for this game:") + "\n" + string.Join("\n", greyedReasons);
        ToolTipService.SetToolTip(methodCombo, methodTip);
        methodStack.Children.Add(methodCombo);
        Grid.SetColumn(methodStack, 0);
        row1.Children.Add(methodStack);

        // Pack version combo (col 1) — Feeder version or Bridge version, always "Latest" (managed by AddonPackService)
        var packVersionLabel = new TextBlock { FontSize = 10, Foreground = UIFactory.Brush(ResourceKeys.TextTertiaryBrush) };
        packVersionLabel.Text = effectiveMethod == NrMethodFeeder ? L("Feeder Version") : L("Bridge Version");
        var packVersionStack = new StackPanel { Spacing = 2, Visibility = isFeederOrBridge ? Visibility.Visible : Visibility.Collapsed };
        packVersionStack.Children.Add(packVersionLabel);
        var packVersionCombo = new ComboBox
        {
            FontSize = 11,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            CornerRadius = new CornerRadius(6),
            MaxDropDownHeight = 300,
        };
        // Pack version combo — populate from staged version list, wire persistence
        bool addonSwapInProgress  = false;  // shared guard — prevents re-entrant swaps across both combo handlers
        bool packComboInitializing = true;
        SelectionChangedEventHandler? packVersionHandler = null;
        // Forward declarations — assigned later in the method before any swap handler can execute
        Button installBtn = null!;
        Button removeBtn = null!;
        var nexusProgressText = new TextBlock
        {
            FontSize = 11,
            Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush),
            TextWrapping = TextWrapping.Wrap
        };
        var nexusProgressBar = new ProgressBar { Minimum = 0, Maximum = 100, IsIndeterminate = true };
        var nexusProgressPanel = new StackPanel { Spacing = 4, Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Collapsed };
        nexusProgressPanel.Children.Add(nexusProgressText);
        nexusProgressPanel.Children.Add(nexusProgressBar);

        IProgress<(string message, double percent)> BeginNexusProgress()
        {
            nexusProgressText.Text = L("Checking {0}...", "NR Nexus");
            nexusProgressBar.IsIndeterminate = true;
            nexusProgressBar.Value = 0;
            nexusProgressPanel.Visibility = Visibility.Visible;
            return new Progress<(string message, double percent)>(p =>
            {
                nexusProgressText.Text = p.message;
                nexusProgressBar.IsIndeterminate = p.percent < 0;
                if (p.percent >= 0) nexusProgressBar.Value = p.percent;
            });
        }
        Controls.WrapPanel statusPanel = null!;
        ToggleSwitch? neuralSlidersToggle = null;
        TextBlock? neuralSlidersStatus = null;

        void PopulatePackVersionCombo(string methodKey)
        {
            packComboInitializing = true;

            // Unsubscribe the previous handler (if any) before repopulating
            if (packVersionHandler != null)
            {
                packVersionCombo.SelectionChanged -= packVersionHandler;
                packVersionHandler = null;
            }

            packVersionCombo.Items.Clear();
            var packAddonType = methodKey == NrMethodFeeder ? Renodx5AddonService.FeederSubDir : Renodx5AddonService.BridgeSubDir;
            var latestPackVer = rdx5Svc.GetLatestAvailableVersion(packAddonType);
            packVersionCombo.Items.Add(string.IsNullOrEmpty(latestPackVer) ? "Latest" : $"Latest ({latestPackVer})");
            var versions = rdx5Svc.GetAvailableVersions(packAddonType);
            foreach (var v in versions)
                packVersionCombo.Items.Add(v);

            var storedPack = _window.ViewModel.GetNrPackVersion(gameName, store);
            int packSelIdx = 0;
            if (!string.IsNullOrEmpty(storedPack))
            {
                for (int i = 1; i < packVersionCombo.Items.Count; i++)
                {
                    if (string.Equals(packVersionCombo.Items[i] as string, storedPack, StringComparison.OrdinalIgnoreCase))
                    { packSelIdx = i; break; }
                }
                // Version list may be empty (fetch not yet completed) — insert the stored version so it shows correctly
                if (packSelIdx == 0 && versions.Count == 0)
                {
                    packVersionCombo.Items.Add(storedPack);
                    packSelIdx = 1;
                }
            }
            packVersionCombo.SelectedIndex = packSelIdx;
            packVersionCombo.IsEnabled = true;
            packVersionCombo.Opacity = 1.0;
            packComboInitializing = false;

            packVersionHandler = async (s2, ev2) =>
            {
                if (packComboInitializing || addonSwapInProgress) return;
                var sel = packVersionCombo.SelectedItem as string;
                bool useLatest = string.IsNullOrEmpty(sel) || sel.StartsWith("Latest");

                // Persist the selection
                _window.ViewModel.SetNrPackVersion(gameName, useLatest ? null : sel, store);

                // If installed, swap the pack addon file in-place
                var selKey = (methodCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? effectiveMethod;
                bool packInstalled = selKey switch
                {
                    NrMethodFeeder          => File.Exists(Path.Combine(installPath, card.Is32Bit ? FeederDeployFile32 : FeederDeployFile64)),
                    NrMethodDlss5ToolBridge => File.Exists(Path.Combine(installPath, BridgeDeployFile)),
                    _                       => false,
                };
                if (!packInstalled) return;

                // 32-bit Feeder: versioned staging only has .addon64, skip in-place swap
                if (selKey == NrMethodFeeder && card.Is32Bit)
                {
                    CrashReporter.Log($"[NeuralRendering.PackSwap] 32-bit Feeder — no versioned .addon32 staging, swap skipped. Reinstall to apply v{sel ?? "Latest"}.");
                    return;
                }

                addonSwapInProgress = true;
                var prevContent = installBtn.Content;
                _window.DispatcherQueue?.TryEnqueue(() =>
                {
                    installBtn.IsEnabled = false;
                    installBtn.Content   = L("Swapping addon...");
                });

                try
                {
                    await Task.Run(async () =>
                    {
                        string? sourcePath = null;
                        string addonType   = selKey == NrMethodFeeder ? Renodx5AddonService.FeederSubDir : Renodx5AddonService.BridgeSubDir;
                        string destFile    = selKey == NrMethodFeeder ? FeederDeployFile64 : BridgeDeployFile;

                        if (useLatest)
                        {
                            // For Feeder latest use AddonPackService staging; Bridge uses versioned flat
                            if (selKey == NrMethodFeeder)
                            {
                                var bitnessExt = ".addon64";
                                sourcePath = FindStagedAddon(FeederPackageName, bitnessExt);
                                if (sourcePath == null)
                                {
                                    var entry = App.Services.GetRequiredService<IAddonPackService>()
                                        .AvailablePacks.FirstOrDefault(p =>
                                            p.PackageName.Equals(FeederPackageName, StringComparison.OrdinalIgnoreCase));
                                    if (entry != null)
                                        await App.Services.GetRequiredService<IAddonPackService>()
                                            .DownloadAddonAsync(entry).ConfigureAwait(false);
                                    sourcePath = FindStagedAddon(FeederPackageName, bitnessExt);
                                }
                            }
                            else
                            {
                                // Bridge latest — use first available versioned file or re-download
                                var latestVer = rdx5Svc.GetLatestAvailableVersion(addonType);
                                if (!string.IsNullOrEmpty(latestVer))
                                {
                                    var staged = await rdx5Svc.EnsureVersionStagedAsync(addonType, latestVer).ConfigureAwait(false);
                                    sourcePath = staged ? rdx5Svc.GetVersionedStagedFilePath(addonType, latestVer) : null;
                                }
                            }
                        }
                        else
                        {
                            var staged = await rdx5Svc.EnsureVersionStagedAsync(addonType, sel!).ConfigureAwait(false);
                            sourcePath = staged ? rdx5Svc.GetVersionedStagedFilePath(addonType, sel!) : null;
                        }

                        if (sourcePath == null || !File.Exists(sourcePath))
                        {
                            CrashReporter.Log($"[NeuralRendering.PackSwap] Source not available for v{sel ?? "Latest"} ({addonType}) — swap aborted");
                            return;
                        }

                        var destPath = Path.Combine(installPath, destFile);
                        File.Copy(sourcePath, destPath, overwrite: true);
                        CrashReporter.Log($"[NeuralRendering.PackSwap] Swapped {destFile} to v{(useLatest ? "latest" : sel)} at '{destPath}'");

                    }).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    CrashReporter.Log($"[NeuralRendering.PackSwap] Swap failed — {ex.Message}");
                }
                finally
                {
                    addonSwapInProgress = false;
                    _window.DispatcherQueue?.TryEnqueue(() =>
                    {
                        installBtn.IsEnabled = true;
                        installBtn.Content   = prevContent;
                    });
                    RefreshStatus();
                }
            };
            packVersionCombo.SelectionChanged += packVersionHandler;
        }

        if (isFeederOrBridge)
            PopulatePackVersionCombo(effectiveMethod);

        ToolTipService.SetToolTip(packVersionStack,
            effectiveMethod == NrMethodFeeder
                ? L("Version of dlss5-feed.addon64 to install.")
                : L("Version of dlss5-bridge.addon64 to install."));
        packVersionStack.Children.Add(packVersionCombo);        Grid.SetColumn(packVersionStack, 1);
        row1.Children.Add(packVersionStack);

        // Foveated build of the DLSS5 Tool (per game). Only for the DLSS5 Tool and DLSS5 Tool + Bridge methods.
        bool foveatedOn = _window.ViewModel.GetNrFoveated(gameName, store);
        StackPanel? foveatedGroup = null;  // built with the Cost Scaler row below
        StackPanel? launchpadRow = null;   // GITC Uplift only, built below the Cost Scaler row
        static bool IsDlss5ToolMethod(string key) => key == NrMethodDlss5Tool || key == NrMethodDlss5ToolBridge;
        string AddonTypeForSel(string key) =>
            foveatedOn && IsDlss5ToolMethod(key) ? Renodx5AddonService.FoveatedSubDir : AddonTypeFor(key);
        string Dlss5VersionLabel(string key) =>
            foveatedOn && IsDlss5ToolMethod(key) ? L("DLSS5 Tool Version (Foveated)") : L("DLSS5 Tool Version");

        // DLSS5 Tool / SF version combo (col 2)
        var addonVersionLabel = new TextBlock { FontSize = 10, Foreground = UIFactory.Brush(ResourceKeys.TextTertiaryBrush) };
        addonVersionLabel.Text = effectiveMethod == NrMethodShortFuse ? L("SF Version")
                                : effectiveMethod == NrMethodUplift    ? L("Uplift Version")
                                : effectiveMethod == NrMethodNrNexus   ? L("NR Nexus Version")
                                : effectiveMethod == NrMethodFeeder    ? L("DLSS5 Tool Version")
                                : Dlss5VersionLabel(effectiveMethod);
        var addonVersionStack = new StackPanel { Spacing = 2 };
        addonVersionStack.Children.Add(addonVersionLabel);

        var addonVersionCombo = new ComboBox
        {
            FontSize = 11,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            CornerRadius = new CornerRadius(6),
            MaxDropDownHeight = 300,
        };

        // Swap-in-progress guard — declared above near PackVersionCombo (shared across both handlers)

        // Helper: populate addonVersionCombo for the given addonType ("dlss5tool", "dlsstool" or "uplift")
        void PopulateAddonVersionCombo(string addonType)
        {
            bool addonComboInit = true;
            addonVersionCombo.Items.Clear();
            bool isUplift  = addonType == UpliftAddonType;
            bool isNrNexus = addonType == NrNexusAddonType;
            var customVersions = isUplift  ? upliftSvc.AvailableVersions
                               : isNrNexus ? nrNexusSvc.AvailableVersions
                               : Array.Empty<string>();
            var latestAddonVer = isUplift
                ? customVersions.FirstOrDefault() ?? upliftSvc.LatestVersion ?? upliftSvc.StagedVersion
                : isNrNexus
                    ? customVersions.FirstOrDefault() ?? nrNexusSvc.LatestVersion ?? nrNexusSvc.StagedVersion
                    : rdx5Svc.GetLatestAvailableVersion(addonType);
            addonVersionCombo.Items.Add(string.IsNullOrEmpty(latestAddonVer) ? "Latest" : $"Latest ({latestAddonVer})");
            foreach (var v in (isUplift || isNrNexus) ? customVersions : rdx5Svc.GetAvailableVersions(addonType))
                addonVersionCombo.Items.Add(v);

            // Pre-select persisted version
            var stored = _window.ViewModel.GetNrAddonVersion(gameName, store);
            int selIdx = 0;
            if (!string.IsNullOrEmpty(stored))
            {
                for (int i = 1; i < addonVersionCombo.Items.Count; i++)
                {
                    if (string.Equals(addonVersionCombo.Items[i] as string, stored, StringComparison.OrdinalIgnoreCase))
                    { selIdx = i; break; }
                }
            }
            addonVersionCombo.SelectedIndex = selIdx;
            addonComboInit = false;

            // Wire SelectionChanged after setting initial value
            addonVersionCombo.SelectionChanged -= AddonVersionCombo_SelectionChanged;
            addonVersionCombo.SelectionChanged += AddonVersionCombo_SelectionChanged;

            async void AddonVersionCombo_SelectionChanged(object s2, SelectionChangedEventArgs ev2)
            {
                try
                {
                    if (addonComboInit || addonSwapInProgress) return;
                    var sel = addonVersionCombo.SelectedItem as string;
                    bool useLatest = string.IsNullOrEmpty(sel) || sel.StartsWith("Latest");

                    var selKey = (methodCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? effectiveMethod;
                    // An installed Nexus commits the new pin only after replacing the files.
                    if (selKey != NrMethodNrNexus || !_nrNexusPresent)
                        _window.ViewModel.SetNrAddonVersion(gameName, useLatest ? null : sel, store);

                    // GITC Uplift: swap addon + helper + shaders to the picked version (Latest = auto-update)
                    if (selKey == NrMethodUplift)
                    {
                        if (!_upliftPresent) return;
                        addonSwapInProgress = true;
                        var prevUp = installBtn.Content;
                        installBtn.IsEnabled = false;
                        installBtn.Content   = L("Swapping GITC Uplift...");
                        try { await SwapUpliftVersionAsync(card, useLatest ? null : sel, upliftSvc).ConfigureAwait(false); }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
                        { CrashReporter.Log($"[NeuralRendering.AddonSwap] Uplift swap failed — {ex.Message}"); }
                        finally
                        {
                            addonSwapInProgress = false;
                            _window.DispatcherQueue?.TryEnqueue(() => { installBtn.IsEnabled = true; installBtn.Content = prevUp; });
                            RefreshStatus();
                        }
                        return;
                    }
                    // NR Nexus: swap add-on + companion folder to the picked version (Latest = auto-update)
                    if (selKey == NrMethodNrNexus)
                    {
                        if (!_nrNexusPresent) return;
                        addonSwapInProgress = true;
                        var prevNx = installBtn.Content;
                        installBtn.IsEnabled = false;
                        installBtn.Content   = L("Swapping NR Nexus...");
                        try { await SwapNrNexusVersionAsync(card, useLatest ? null : sel, nrNexusSvc, BeginNexusProgress()).ConfigureAwait(false); }
                        catch (Exception ex)
                        {
                            CrashReporter.Log($"[NeuralRendering.AddonSwap] NR Nexus swap failed — {ex.Message}");
                            _window.DispatcherQueue?.TryEnqueue(() =>
                            {
                                _window.ShowStatusBarMessage(L("NR Nexus update failed: {0}", ex.Message), TimeSpan.FromSeconds(10));
                                var previous = _window.ViewModel.GetNrAddonVersion(gameName, store);
                                addonComboInit = true;
                                try { addonVersionCombo.SelectedItem = previous ?? addonVersionCombo.Items[0]; }
                                finally { addonComboInit = false; }
                            });
                        }
                        finally
                        {
                            addonSwapInProgress = false;
                            _window.DispatcherQueue?.TryEnqueue(() => { nexusProgressPanel.Visibility = Visibility.Collapsed; installBtn.IsEnabled = true; installBtn.Content = prevNx; });
                            RefreshStatus();
                        }
                        return;
                    }
                    bool currentlyInstalled = selKey switch
                    {
                        NrMethodDlss5Tool       => rdx5Svc.IsInstalledIn(installPath),
                        NrMethodDlss5ToolBridge => rdx5Svc.IsInstalledIn(installPath),
                        NrMethodShortFuse       => rdx5Svc.IsSfInstalledIn(installPath),
                        NrMethodFeeder          => File.Exists(Path.Combine(installPath, card.Is32Bit ? FeederDeployFile32 : FeederDeployFile64)),
                        _                       => false,
                    };
                    if (!currentlyInstalled) return;

                    addonSwapInProgress = true;
                    var prevContent = installBtn.Content;
                    _window.DispatcherQueue?.TryEnqueue(() =>
                    {
                        installBtn.IsEnabled = false;
                        installBtn.Content   = L("Swapping addon...");
                    });

                    try
                    {
                        await Task.Run(async () =>
                        {
                            if (IsDlss5ToolMethod(selKey))
                            {
                                await SwapDlss5AddonAsync(installPath, foveatedOn, useLatest ? null : sel, rdx5Svc).ConfigureAwait(false);
                                return;
                            }

                            // Resolve source path
                            string? sourcePath = null;
                            if (useLatest)
                            {
                                if (selKey == NrMethodShortFuse)
                                {
                                    await rdx5Svc.EnsureSfStagingAsync().ConfigureAwait(false);
                                    sourcePath = rdx5Svc.IsSfStagingReady ? rdx5Svc.SfStagedFilePath : null;
                                }
                                else
                                {
                                    await rdx5Svc.EnsureStagingAsync().ConfigureAwait(false);
                                    sourcePath = rdx5Svc.IsStagingReady ? rdx5Svc.StagedFilePath : null;
                                }
                            }
                            else
                            {
                                var type   = selKey == NrMethodShortFuse ? "dlsstool" : "dlss5tool";
                                var staged = await rdx5Svc.EnsureVersionStagedAsync(type, sel!).ConfigureAwait(false);
                                sourcePath = staged ? rdx5Svc.GetVersionedStagedFilePath(type, sel!) : null;
                            }

                            if (sourcePath == null || !File.Exists(sourcePath))
                            {
                                CrashReporter.Log($"[NeuralRendering.AddonSwap] Source not available for version '{sel ?? "Latest"}' — swap aborted");
                                return;
                            }

                            // Destination depends on method
                            string deployDir;
                            string destFileName;
                            if (selKey == NrMethodShortFuse)
                            {
                                deployDir    = ModInstallService.GetAddonDeployPath(installPath);
                                // Use whichever name is currently on disk (zzz or normal)
                                bool zzzOnDisk = File.Exists(Path.Combine(deployDir, Renodx5AddonService.SfZzzDeployFileName));
                                destFileName = zzzOnDisk ? Renodx5AddonService.SfZzzDeployFileName : "renodx-dlss.addon64";
                            }
                            else if (selKey == NrMethodFeeder && card.Is32Bit)
                            {
                                // 32-bit: neural consumer lives in host64\
                                deployDir    = Path.Combine(installPath, "host64");
                                destFileName = "renodx-dlss5.addon64";
                            }
                            else
                            {
                                deployDir    = ModInstallService.GetAddonDeployPath(installPath);
                                destFileName = "renodx-dlss5.addon64";
                            }

                            Directory.CreateDirectory(deployDir);
                            var destPath = Path.Combine(deployDir, destFileName);
                            File.Copy(sourcePath, destPath, overwrite: true);
                            CrashReporter.Log($"[NeuralRendering.AddonSwap] Swapped {destFileName} to v{(useLatest ? "latest" : sel)} at '{destPath}'");

                        }).ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        CrashReporter.Log($"[NeuralRendering.AddonSwap] Swap failed — {ex.Message}");
                    }
                    finally
                    {
                        addonSwapInProgress = false;
                        _window.DispatcherQueue?.TryEnqueue(() =>
                        {
                            installBtn.IsEnabled = true;
                            installBtn.Content   = prevContent;
                        });
                        RefreshStatus();
                    }
                }
                catch (Exception unhandledEx)
                {
                    CrashReporter.Log($"[DetailPanelBuilder.AddonVersionCombo_SelectionChanged] Unhandled error — {unhandledEx.Message}\n{unhandledEx.StackTrace}");
                }
            }
        }

        // Determine initial addonType from effectiveMethod
        var initialAddonType = AddonTypeForSel(effectiveMethod);
        PopulateAddonVersionCombo(initialAddonType);

        // The Foveated list may not be known yet (version fetch on cooldown): fetch it, then refill the combo
        async Task RefreshFoveatedVersionsIfEmptyAsync()
        {
            try
            {
                if (!foveatedOn || rdx5Svc.GetAvailableVersions(Renodx5AddonService.FoveatedSubDir).Count > 0) return;
                await Task.Run(() => rdx5Svc.EnsureFoveatedVersionsAsync());
                var selKey = (methodCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? effectiveMethod;
                if (foveatedOn && IsDlss5ToolMethod(selKey) && _window.ViewModel.SelectedGame == card)
                    PopulateAddonVersionCombo(AddonTypeForSel(selKey));
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[NeuralRendering.RefreshFoveatedVersions] Failed — {ex.Message}");
            }
        }
        if (IsDlss5ToolMethod(effectiveMethod)) _ = RefreshFoveatedVersionsIfEmptyAsync();

        ToolTipService.SetToolTip(addonVersionCombo,
            effectiveMethod == NrMethodFeeder
                ? L("Version of renodx-dlss5.addon64 deployed as the neural consumer. The Feeder addon itself always uses the latest version.")
                : L("Addon version to install. 'Latest' always installs the newest available and auto-updates."));
        addonVersionStack.Children.Add(addonVersionCombo);
        Grid.SetColumn(addonVersionStack, 2);
        row1.Children.Add(addonVersionStack);

        // NR version combo (col 3)
        var nrVersionStack = new StackPanel { Spacing = 2 };
        nrVersionStack.Children.Add(new TextBlock { Text = L("NR DLL Version"), FontSize = 10, Foreground = UIFactory.Brush(ResourceKeys.TextTertiaryBrush) });

        var nrVersionCombo = new ComboBox
        {
            FontSize = 11,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            CornerRadius = new CornerRadius(6),
            MaxDropDownHeight = 300,
        };
        ToolTipService.SetToolTip(nrVersionCombo, L("NR DLL version to deploy. 'Latest' always uses the newest available. Change while installed to swap the NR DLL in-place."));
        nrVersionStack.Children.Add(nrVersionCombo);
        Grid.SetColumn(nrVersionStack, 3);
        row1.Children.Add(nrVersionStack);

        // NR Nexus reuses the fourth slot rather than making the existing layout wider.
        var srVersionStack = new StackPanel { Spacing = 2, Visibility = Visibility.Collapsed };
        srVersionStack.Children.Add(new TextBlock { Text = L("SR DLL Version"), FontSize = 10, Foreground = UIFactory.Brush(ResourceKeys.TextTertiaryBrush) });
        var srVersionCombo = new ComboBox
        {
            FontSize = 11,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            CornerRadius = new CornerRadius(6),
            MaxDropDownHeight = 300,
        };
        ToolTipService.SetToolTip(srVersionCombo, L("Bundled uses the SR DLL from the selected NR Nexus release. Latest follows stable SR releases. A specific version stays pinned. Changing while installed swaps only the NR Nexus SR DLL. Install NR Nexus with SR through RHI first if it was installed manually or has no managed SR DLL."));
        srVersionStack.Children.Add(srVersionCombo);
        Grid.SetColumn(srVersionStack, 3);
        row1.Children.Add(srVersionStack);

        bool srComboInit = true;
        void PopulateSrVersionCombo()
        {
            srComboInit = true;
            try
            {
                srVersionCombo.Items.Clear();
                var saved = _window.ViewModel.GetNrNexusSrVersion(gameName, store);
                void Add(string name, string value)
                {
                    var item = new ComboBoxItem { Content = name, Tag = value };
                    srVersionCombo.Items.Add(item);
                    if (saved.Equals(value, StringComparison.OrdinalIgnoreCase)) srVersionCombo.SelectedItem = item;
                }
                Add(L("Bundled"), "");
                var latest = dlssSvc.LatestStableDlssVersion;
                Add(latest == null ? L("Latest") : $"{L("Latest")} ({latest})", NrNexusService.LatestSr);
                foreach (var version in dlssSvc.DlssVersions) Add(version, version);
                if (srVersionCombo.SelectedItem == null) Add(saved, saved);
            }
            finally { srComboInit = false; }
        }
        PopulateSrVersionCombo();
        srVersionCombo.SelectionChanged += async (_, _) =>
        {
            if (srComboInit || (methodCombo.SelectedItem as ComboBoxItem)?.Tag as string != NrMethodNrNexus) return;
            var selected = (srVersionCombo.SelectedItem as ComboBoxItem)?.Tag as string;
            if (selected == null) return;
            if (addonSwapInProgress || !installBtn.IsEnabled) { PopulateSrVersionCombo(); return; }

            addonSwapInProgress = true;
            var oldStatus = installBtn.Content;
            installBtn.IsEnabled = false;
            srVersionCombo.IsEnabled = false;
            nrVersionCombo.IsEnabled = false;
            addonVersionCombo.IsEnabled = false;
            methodCombo.IsEnabled = false;
            removeBtn.IsEnabled = false;
            installBtn.Content = L("Swapping SR DLL...");
            try
            {
                await _window.ViewModel.ApplyNrNexusSrSelectionAsync(card, selected);
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[NeuralRendering.NrNexusSrSwap] '{gameName}' — {ex.Message}");
                _window.ShowStatusBarMessage(L("NR Nexus update failed: {0}", ex.Message), TimeSpan.FromSeconds(10));
                installBtn.Content = L("Install failed");
                oldStatus = installBtn.Content;
            }
            finally
            {
                PopulateSrVersionCombo();
                addonSwapInProgress = false;
                installBtn.IsEnabled = true;
                srVersionCombo.IsEnabled = true;
                nrVersionCombo.IsEnabled = true;
                addonVersionCombo.IsEnabled = true;
                methodCombo.IsEnabled = true;
                removeBtn.IsEnabled = true;
                installBtn.Content = oldStatus;
                RefreshStatus();
            }
        };

        // Helper: populate nrVersionCombo — called at build time and whenever the manifest is available
        bool nrComboInit = true;
        void PopulateNrVersionCombo()
        {
            nrComboInit = true;
            nrVersionCombo.Items.Clear();
            var versions = dlssSvc.DlssnrVersions.ToList();
            var latestVer = versions.FirstOrDefault();
            nrVersionCombo.Items.Add(string.IsNullOrEmpty(latestVer) ? "Latest" : $"Latest ({latestVer})");
            foreach (var v in versions)
                nrVersionCombo.Items.Add(v);

            // Restore persisted selection — find the item that matches the saved version
            var savedNrDllVer = _window.ViewModel.GetNrDllVersion(gameName, store);
            int selIdx = 0; // default: Latest
            if (!string.IsNullOrEmpty(savedNrDllVer))
            {
                for (int i = 1; i < nrVersionCombo.Items.Count; i++)
                {
                    if ((nrVersionCombo.Items[i] as string ?? "").Equals(savedNrDllVer, StringComparison.OrdinalIgnoreCase))
                    { selIdx = i; break; }
                }
            }
            if (selIdx == 0 && !string.IsNullOrEmpty(savedNrDllVer) &&
                ((methodCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? effectiveMethod) == NrMethodNrNexus)
            {
                // Preserve the exact selected variant even if the online list no longer offers it.
                nrVersionCombo.Items.Add(savedNrDllVer);
                selIdx = nrVersionCombo.Items.Count - 1;
            }
            nrVersionCombo.SelectedIndex = selIdx;
            nrComboInit = false;
        }
        PopulateNrVersionCombo();

        // Wire NR DLL version swap — same pattern as addon version swap
        nrVersionCombo.SelectionChanged += NrVersionCombo_SelectionChanged;
        nrComboInit = false;

        async void NrVersionCombo_SelectionChanged(object s2, SelectionChangedEventArgs ev2)
        {
            try
            {
                if (nrComboInit || addonSwapInProgress) return;
                var sel = nrVersionCombo.SelectedItem as string;
                bool useLatest = string.IsNullOrEmpty(sel) || sel.StartsWith("Latest");

                // An installed Nexus selection is committed only after the DLL replacement succeeds.
                var nrSelKey = (methodCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? effectiveMethod;
                if (nrSelKey != NrMethodNrNexus || !_nrNexusPresent)
                    _window.ViewModel.SetNrDllVersion(gameName, useLatest ? null : sel, store);

                if (nrSelKey == NrMethodUplift)
                {
                    if (!_upliftPresent) return;
                    addonSwapInProgress = true;
                    var prevUp = installBtn.Content;
                    installBtn.IsEnabled = false;
                    installBtn.Content   = L("Swapping NR DLL...");
                    try
                    {
                        var src = await ResolveNrDllSourceAsync(sel, dlssSvc).ConfigureAwait(false);
                        bool swapped = src != null && await Task.Run(() => upliftSvc.SwapNrDll(installPath, src)).ConfigureAwait(false);
                        CrashReporter.Log(swapped
                            ? $"[NeuralRendering.NrDllSwap] Uplift NR DLL → v{(useLatest ? "latest" : sel)} for '{gameName}'"
                            : $"[NeuralRendering.NrDllSwap] Uplift NR DLL not swapped for '{gameName}' (not available, or the user's own copy)");
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    { CrashReporter.Log($"[NeuralRendering.NrDllSwap] Uplift swap failed — {ex.Message}"); }
                    finally
                    {
                        addonSwapInProgress = false;
                        _window.DispatcherQueue?.TryEnqueue(() => { installBtn.IsEnabled = true; installBtn.Content = prevUp; });
                        RefreshStatus();
                    }
                    return;
                }

                if (nrSelKey == NrMethodNrNexus)
                {

                    if (!_nrNexusPresent) return;
                    addonSwapInProgress = true;
                    var prevNx = installBtn.Content;
                    var previous = _window.ViewModel.GetNrDllVersion(gameName, store);
                    bool swapped = false;
                    installBtn.IsEnabled = false;
                    nrVersionCombo.IsEnabled = false;
                    installBtn.Content = L("Swapping NR DLL...");
                    try
                    {
                        await nrNexusSvc.SelectionLock.WaitAsync().ConfigureAwait(false);
                        try
                        {
                            await Task.Run(() => _window.ViewModel.RequireNexusCard(card)).ConfigureAwait(false);
                            if (!NrNexusService.IsInstalledIn(installPath)) throw new IOException("NR Nexus is no longer installed.");
                            // "Latest" for RHI-managed Nexus means the DLL bundled with
                            // its installed release, the same choice used by install/update.
                            var installed = useLatest ? NrNexusService.ReadMarker(installPath).Installed : null;
                            if (installed != null)
                                await nrNexusSvc.ReplaceWithInstalledBundledNrDllAsync(installPath, installed).ConfigureAwait(false);
                            else
                            {
                                var src = useLatest
                                    ? await dlssSvc.EnsureNewestDlssnrCachedAsync().ConfigureAwait(false)
                                    : await GetSelectedNexusNrAsync(sel!, dlssSvc).ConfigureAwait(false);
                                if (src == null) throw new FileNotFoundException("Selected NR Nexus DLL not available.");
                                await Task.Run(() =>
                                {
                                    if (NrNexusBridgeInstall.IsPresent(installPath))
                                        NrNexusBridgeInstall.ReplaceRuntime(installPath, src, NrNexusService.NrDllName, message => CrashReporter.Log(message));
                                    else
                                        NrNexusInstallTransaction.ReplaceFile(src, NrNexusService.NrDllPath(installPath), message => CrashReporter.Log(message));
                                }).ConfigureAwait(false);
                            }
                            swapped = await DispatchAsync(_window.DispatcherQueue!, () =>
                            {
                                _window.ViewModel.SetNrDllVersion(gameName, useLatest ? null : sel, store);
                                return true;
                            }).ConfigureAwait(false);
                            CrashReporter.Log($"[NeuralRendering.NrDllSwap] NR Nexus NR DLL → v{(useLatest ? "latest" : sel)} for '{gameName}'");
                        }
                        finally { nrNexusSvc.SelectionLock.Release(); }
                    }
                    catch (Exception ex)
                    {
                        CrashReporter.Log($"[NeuralRendering.NrDllSwap] NR Nexus swap failed — {ex.Message}");
                        _window.DispatcherQueue?.TryEnqueue(() =>
                            _window.ShowStatusBarMessage(L("NR Nexus update failed: {0}", ex.Message), TimeSpan.FromSeconds(10)));
                    }
                    finally
                    {
                        _window.DispatcherQueue?.TryEnqueue(() =>
                        {
                            try
                            {
                                if (!swapped)
                                {
                                    nrComboInit = true;
                                    try
                                    {
                                        if (string.IsNullOrEmpty(previous))
                                            nrVersionCombo.SelectedIndex = 0;
                                        else
                                        {
                                            var priorItem = nrVersionCombo.Items.OfType<string>()
                                                .FirstOrDefault(v => v.Equals(previous, StringComparison.OrdinalIgnoreCase));
                                            if (priorItem == null)
                                            {
                                                nrVersionCombo.Items.Add(previous);
                                                priorItem = previous;
                                            }
                                            nrVersionCombo.SelectedItem = priorItem;
                                        }
                                    }
                                    finally { nrComboInit = false; }
                                }
                                nrVersionCombo.IsEnabled = true;
                                installBtn.IsEnabled = true;
                                installBtn.Content = swapped ? prevNx : L("Switch failed");
                            }
                            finally { addonSwapInProgress = false; }
                        });
                        RefreshStatus();
                    }
                    return;
                }

                // Check if NR DLL is currently installed
                bool nrInstalled = File.Exists(Path.Combine(installPath, "nvngx_dlssnr.dll"));
                if (!nrInstalled) return;

                addonSwapInProgress = true;
                var prevContent = installBtn.Content;
                _window.DispatcherQueue?.TryEnqueue(() =>
                {
                    installBtn.IsEnabled = false;
                    installBtn.Content   = L("Swapping NR DLL...");
                });

                try
                {
                    await Task.Run(async () =>
                    {
                        string? cachedNr;
                        if (useLatest)
                            cachedNr = await dlssSvc.EnsureNewestDlssnrCachedAsync().ConfigureAwait(false);
                        else
                        {
                            cachedNr = ResolveCachedNrDllPath(sel!) ?? "";
                            if (!File.Exists(cachedNr))
                                cachedNr = await dlssSvc.EnsureSpecificDlssnrCachedAsync(sel!).ConfigureAwait(false)
                                        ?? await dlssSvc.EnsureNewestDlssnrCachedAsync().ConfigureAwait(false);
                        }

                        if (cachedNr == null) { CrashReporter.Log($"[NeuralRendering.NrDllSwap] Version '{sel ?? "Latest"}' not available — swap aborted"); return; }

                        var destPath = Path.Combine(installPath, "nvngx_dlssnr.dll");
                        ReplaceInstalledNrDll(cachedNr, destPath);
                        CrashReporter.Log($"[NeuralRendering.NrDllSwap] Swapped nvngx_dlssnr.dll to v{(useLatest ? "latest" : sel)} at '{destPath}'");
                    }).ConfigureAwait(false);
                }
                catch (Exception ex) { CrashReporter.Log($"[NeuralRendering.NrDllSwap] Swap failed — {ex.Message}"); }
                finally
                {
                    addonSwapInProgress = false;
                    _window.DispatcherQueue?.TryEnqueue(() =>
                    {
                        installBtn.IsEnabled = true;
                        installBtn.Content   = prevContent;
                    });
                    // Refresh the card's detected DLSS versions so the DLSS/SL section also shows
                    // the updated NR DLL version — same version now in both panels.
                    var refreshCard = _window.ViewModel.AllCards
                        .FirstOrDefault(c => c.GameName.Equals(gameName, StringComparison.OrdinalIgnoreCase) &&
                                             (string.IsNullOrEmpty(store) || c.Source == store));
                    if (refreshCard != null)
                    {
                        await Task.Run(() => refreshCard.RefreshDlssVersions(dlssSvc)).ConfigureAwait(false);
                        _window.DispatcherQueue?.TryEnqueue(() => BuildNvidiaProfileSection(refreshCard, refreshCard.GameName));
                    }
                    RefreshStatus();
                }
            }
            catch (Exception unhandledEx)
            {
                CrashReporter.Log($"[DetailPanelBuilder.NrVersionCombo_SelectionChanged] Unhandled error — {unhandledEx.Message}\n{unhandledEx.StackTrace}");
            }
        }

        row1.Tag = "nr:row1";
        nrBody.Children.Add(row1);
        _window.ViewModel.SetLastUiAction($"NeuralRenderingSectionWithData:Row1({card.GameName})");

        // ── Status pills ──────────────────────────────────────────────────────
        statusPanel = new Controls.WrapPanel { HorizontalSpacing = 6, VerticalSpacing = 6, Margin = new Thickness(0, 4, 0, 0), Tag = "nr:status" };
        nrBody.Children.Add(statusPanel);
        _window.ViewModel.SetLastUiAction($"NeuralRenderingSectionWithData:StatusPanel({card.GameName})");

        string d5BuildSuffix = "";  // " (Foveated v0.4.0)" when the Foveated build is installed
        void RefreshStatus()
        {
            // Gather all file I/O on a background thread, then update UI
            var scanToken = _panelScanCts.Token;  // capture BEFORE Task.Run
            _ = Task.Run(async () =>
            {
                try { await _panelScanSemaphore.WaitAsync(scanToken).ConfigureAwait(false); }
                catch (OperationCanceledException) { CrashReporter.Log($"[NeuralRendering.RefreshStatus] Semaphore cancelled: '{card.GameName}'"); return; }
                CrashReporter.Log($"[NeuralRendering.RefreshStatus] Semaphore acquired, scanning: '{card.GameName}'");

                // Declare all result variables before try so they're accessible after finally
                bool d5i = false, sfi = false, nri = false, bri = false, fei = false;
                bool dlssi = false, dlssdi = false, dlssgi = false, hostExeOk = true;
                bool srOk = false, rrOk = false, fgOk = false, nrOk = false;
                bool ualOk = false, feedFxPresent = false, lumeniteFxPresent = false;
                int? feederMv = null;
                bool isDx9Feeder = false, dgVoodooOk = false;
                string? nrv = null, dlssv = null, dlssdv = null, dlssgv = null;
                string? srv = null, rrv = null, fgv = null, nrv2 = null;
                string? ualName = null;
                bool upi = false, upHelper = false, upDll = false, upFx = false;
                bool? upLaunchpad = null; // null = Launchpad switched off for this install
                string? upDllV = null, upVer = null, upPin = null;
                bool nxi = false, nxDll = false, nxSr = false;
                int nxBits = 0;
                GraphicsApiType nxApi = GraphicsApiType.Unknown;
                (string Game, string Carrier)? nxHosts = null;
                string? nxDllV = null, nxSrV = null, nxVer = null, nxPin = null;
                bool nsInstalled = false;
                bool scanSucceeded = false;
                string d5Suffix = "";
                try
                {
                var host64Dir = Path.Combine(installPath, "host64");
                var d5Manifest = Models.RhiInstallManifest.Read(installPath);
                if (d5Manifest?.IsFoveatedDlss5 == true)
                    d5Suffix = $" (Foveated {d5Manifest.Dlss5BuildVersion})".Replace(" )", ")");
                // For 32-bit games: DLSS5 Tool lives in host64\, not game addon folder
                d5i    = card.Is32Bit
                    ? File.Exists(Path.Combine(host64Dir, "renodx-dlss5.addon64"))
                    : rdx5Svc.IsInstalledIn(installPath);
                // For 32-bit games: NR DLL also lives in host64\
                nri    = File.Exists(Path.Combine(installPath, "nvngx_dlssnr.dll"))
                       || (card.Is32Bit && File.Exists(Path.Combine(host64Dir, "nvngx_dlssnr.dll")));
                sfi    = rdx5Svc.IsSfInstalledIn(installPath);
                bri    = File.Exists(Path.Combine(installPath, BridgeDeployFile));
                fei    = File.Exists(Path.Combine(installPath, card.Is32Bit ? FeederDeployFile32 : FeederDeployFile64));
                dlssi  = File.Exists(Path.Combine(installPath, "nvngx_dlss.dll"));
                dlssdi = File.Exists(Path.Combine(installPath, "nvngx_dlssd.dll"));
                dlssgi = File.Exists(Path.Combine(installPath, "nvngx_dlssg.dll"));
                // host64 exe presence (32-bit only)
                hostExeOk = !card.Is32Bit || File.Exists(Path.Combine(host64Dir, "dlss5-feed-host64.exe"));
                nrv    = nri    ? DlssStreamlineService.FormatVersion(dlssSvc.GetFileVersion(Path.Combine(installPath, "nvngx_dlssnr.dll"))) : null;
                dlssv  = dlssi  ? DlssStreamlineService.FormatVersion(dlssSvc.GetFileVersion(Path.Combine(installPath, "nvngx_dlss.dll")))   : null;
                dlssdv = dlssdi ? DlssStreamlineService.FormatVersion(dlssSvc.GetFileVersion(Path.Combine(installPath, "nvngx_dlssd.dll")))  : null;
                dlssgv = dlssgi ? DlssStreamlineService.FormatVersion(dlssSvc.GetFileVersion(Path.Combine(installPath, "nvngx_dlssg.dll")))  : null;

                // Pre-compute all per-method file checks on the background thread so the
                // UI thread (RefreshStatusWithData) does zero I/O.
                // DlssDetection paths (may differ from install root for deep-plugin games)
                var det = card.DlssDetection;
                var srPath = det?.DlssPath  ?? Path.Combine(installPath, "nvngx_dlss.dll");
                var rrPath = det?.DlssdPath ?? Path.Combine(installPath, "nvngx_dlssd.dll");
                var fgPath = det?.DlssgPath ?? Path.Combine(installPath, "nvngx_dlssg.dll");
                var nrPath = det?.DlssnrPath ?? Path.Combine(installPath, "nvngx_dlssnr.dll");
                srOk = File.Exists(srPath);
                rrOk = File.Exists(rrPath);
                fgOk = File.Exists(fgPath);
                nrOk = File.Exists(nrPath);
                srv   = srOk ? DlssStreamlineService.FormatVersion(dlssSvc.GetFileVersion(srPath))   : null;
                rrv   = rrOk ? DlssStreamlineService.FormatVersion(dlssSvc.GetFileVersion(rrPath))   : null;
                fgv   = fgOk ? DlssStreamlineService.FormatVersion(dlssSvc.GetFileVersion(fgPath))   : null;
                nrv2  = nrOk ? DlssStreamlineService.FormatVersion(dlssSvc.GetFileVersion(nrPath))   : null;

                // ASI Loader (ShortFuse)
                ualName = _window.ViewModel.GetUalInstalledAs(gameName, store);
                ualOk  = !string.IsNullOrEmpty(ualName)
                       && File.Exists(Path.Combine(installPath, ualName));

                // Feeder shader files
                var shadersDir = Path.Combine(installPath, ShaderPackService.GameReShadeShaders, "Shaders");
                feedFxPresent = Directory.Exists(shadersDir) &&
                    Directory.GetFiles(shadersDir, "DLSS5_Feed.fx", SearchOption.AllDirectories).Length > 0;
                lumeniteFxPresent = Directory.Exists(shadersDir) &&
                    Directory.GetFiles(shadersDir, "lumenite_Kernel.fx", SearchOption.AllDirectories).Length > 0;
                feederMv = FeederPreset.ReadGameProvider(installPath);

                // dgVoodoo2 (DX9 Feeder): the same rule the install uses (IsDx9FeederGame)
                isDx9Feeder = IsDx9FeederGame(card);
                dgVoodooOk = isDx9Feeder && App.Services.GetRequiredService<DgVoodooService>().IsDeployed(installPath);

                // GITC Uplift: addon + helper in the addon folder, NR DLL in GITC-Uplift\, shaders
                var upDir = UpliftService.AddonDir(installPath);
                upi      = UpliftService.IsInstalledIn(installPath, card.Is32Bit);
                upHelper = File.Exists(Path.Combine(upDir, UpliftService.HelperExe));
                upDll    = File.Exists(UpliftService.NrDllPath(installPath));
                upDllV   = upDll ? DlssStreamlineService.FormatVersion(dlssSvc.GetFileVersion(UpliftService.NrDllPath(installPath))) : null;
                upFx     = UpliftService.ShaderFiles.All(f => File.Exists(Path.Combine(shadersDir, f)));
                (upVer, upPin) = upi ? UpliftService.ReadMarker(installPath) : (null, null);
                if (upi && UpliftService.LaunchpadOn(installPath))
                    upLaunchpad = File.Exists(Path.Combine(shadersDir, "iMMERSE", "MartysMods_LAUNCHPAD.fx"));
                if (NrNexusBridgeInstall.IsPresent(installPath))
                {
                    nxBits = NrNexusBridgeInstall.ReadBits(installPath);
                    nxApi = NrNexusBridgeInstall.ReadApi(installPath);
                    if (nxBits != 0) nxHosts = NrNexusBridgeInstall.HostStatus(installPath);
                }
                nxi    = NrNexusService.IsInstalledIn(installPath);
                nxDll  = File.Exists(NrNexusService.NrDllPath(installPath));
                nxDllV = nxDll ? DlssStreamlineService.FormatVersion(dlssSvc.GetFileVersion(NrNexusService.NrDllPath(installPath))) : null;
                nxSr = File.Exists(NrNexusService.SrDllPath(installPath));
                nxSrV = nxSr ? DlssStreamlineService.FormatVersion(dlssSvc.GetFileVersion(NrNexusService.SrDllPath(installPath))) : null;
                (nxVer, nxPin) = nxi ? NrNexusService.ReadMarker(installPath) : (null, null);
                nsInstalled = NeuralSlidersService.IsInstalled(installPath);
                scanSucceeded = true;
                }
                finally
                {
                    // Always release — even if a File.Exists or Directory.GetFiles throws.
                    // Without this, any exception leaks the semaphore and permanently blocks
                    // all subsequent BuildNvidiaProfileSection / BuildDriverProfileSection calls.
                    _panelScanSemaphore.Release();
                    CrashReporter.Log($"[NeuralRendering.RefreshStatus] Semaphore released (success={scanSucceeded}): '{card.GameName}'");
                }

                if (!scanSucceeded) return;
                _window.DispatcherQueue?.TryEnqueue(() =>
                {
                    if (_window.ViewModel.SelectedGame != card) return;
                    bool rsi = card.IsRsInstalled;
                    _window.ViewModel.SetLastUiAction($"NeuralRendering.RefreshStatusWithData({card.GameName})");
                    CrashReporter.Log($"[NeuralRendering.RefreshStatus] Updating status for '{card.GameName}'");
                    d5BuildSuffix = d5Suffix;
                    RefreshStatusWithData(d5i, sfi, nri, bri, fei, rsi, dlssi, dlssdi, dlssgi, nrv, dlssv, dlssdv, dlssgv, hostExeOk,
                        srOk, rrOk, fgOk, nrOk, srv, rrv, fgv, nrv2,
                        ualName, ualOk, feedFxPresent, lumeniteFxPresent, feederMv, isDx9Feeder, dgVoodooOk,
                        (upi, upHelper, upDll, upDllV, upFx, upVer, upPin != null, upLaunchpad),
                        (nxi, nxDll, nxDllV, nxVer, nxPin != null, nxSr, nxSrV, nxBits, nxApi, nxHosts), nsInstalled);
                });
            });  // end Task.Run
        }  // end RefreshStatus

        void RefreshStatusWithData(
            bool d5i, bool sfi, bool nri, bool bri, bool fei, bool rsi,
            bool dlssi, bool dlssdi, bool dlssgi,
            string? nrv, string? dlssv, string? dlssdv, string? dlssgv,
            bool hostExeOk,
            bool srOk, bool rrOk, bool fgOk, bool nrOk,
            string? srv, string? rrv, string? fgv, string? nrv2,
            string? ualName, bool ualOk,
            bool feedFxPresent, bool lumeniteFxPresent, int? feederMv,
            bool isDx9Feeder, bool dgVoodooOk,
            (bool Addon, bool Helper, bool Dll, string? DllVersion, bool Shaders, string? Version, bool Pinned, bool? Launchpad) uplift,
            (bool Addon, bool Dll, string? DllVersion, string? Version, bool Pinned, bool Sr, string? SrVersion, int Bits, GraphicsApiType Api,
                (string Game, string Carrier)? Hosts) nrNexus,
            bool nsInstalled)
        {
            statusPanel.Children.Clear();
            _window.ViewModel.SetLastUiAction($"NeuralRendering.RefreshStatusWithData:Building({card.GameName})");

            void Tag(string text, bool ok)
            {
                var look = ok ? TabsTheme.GreenPill : TabsTheme.GreyPill;
                var pill = new Border
                {
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(8, 2, 8, 2),
                    BorderThickness = new Thickness(1),
                    Background = TabsTheme.B(look.Bg),
                    BorderBrush = TabsTheme.B(look.Border),
                    Child = new TextBlock
                    {
                        Text = text,
                        FontSize = 11,
                        FontWeight = ok ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
                        Foreground = TabsTheme.B(ok ? look.Fg : TabsTheme.TextMuted),
                    },
                };
                if (text.StartsWith("✓", StringComparison.Ordinal) || text.StartsWith("✗", StringComparison.Ordinal))
                    ToolTipService.SetToolTip(pill, ok
                        ? L("Found in the game folder.")
                        : L("Not found in the game folder."));
                statusPanel.Children.Add(pill);
            }

            var selectedKey = (methodCombo.SelectedItem as ComboBoxItem)?.Tag as string
                           ?? methodItems.ElementAtOrDefault(methodCombo.SelectedIndex)?.Key
                           ?? effectiveMethod;

            if (selectedKey != NrMethodNrNexus || nrNexus.Hosts == null)
                Tag(rsi ? "✓ ReShade" : "✗ ReShade", rsi);

            switch (selectedKey)
            {
                case NrMethodDlss5Tool:
                    Tag(d5i ? $"✓ DLSS5 Tool{d5BuildSuffix}" : "✗ DLSS5 Tool", d5i);
                    if (card.HasDlss)
                    {
                        Tag(srOk ? $"✓ DLSS SR {srv}" : "✗ DLSS SR", srOk);
                        Tag(rrOk ? $"✓ DLSS RR {rrv}" : "✗ DLSS RR", rrOk);
                        Tag(fgOk ? $"✓ DLSS FG {fgv}" : "✗ DLSS FG", fgOk);
                    }
                    Tag(nrOk ? $"✓ NR DLL {nrv2}" : "✗ NR DLL", nrOk);
                    break;
                case NrMethodDlss5ToolBridge:
                    Tag(d5i ? $"✓ DLSS5 Tool{d5BuildSuffix}" : "✗ DLSS5 Tool", d5i);
                    Tag(bri ? "✓ DX11 Bridge" : "✗ DX11 Bridge", bri);
                    if (card.HasDlss)
                    {
                        Tag(srOk ? $"✓ DLSS SR {srv}" : "✗ DLSS SR", srOk);
                        Tag(rrOk ? $"✓ DLSS RR {rrv}" : "✗ DLSS RR", rrOk);
                        Tag(fgOk ? $"✓ DLSS FG {fgv}" : "✗ DLSS FG", fgOk);
                    }
                    Tag(nrOk ? $"✓ NR DLL {nrv2}" : "✗ NR DLL", nrOk);
                    break;
                case NrMethodShortFuse:
                    Tag(sfi    ? "✓ ShortFuse DLSS Tool"  : "✗ ShortFuse DLSS Tool", sfi);
                    Tag(srOk   ? $"✓ DLSS SR {srv}"   : "✗ DLSS SR",  srOk);
                    Tag(rrOk   ? $"✓ DLSS RR {rrv}"   : "✗ DLSS RR", rrOk);
                    Tag(fgOk   ? $"✓ DLSS FG {fgv}"   : "✗ DLSS FG", fgOk);
                    Tag(nrOk   ? $"✓ NR DLL {nrv2}"   : "✗ NR DLL",  nrOk);
                    Tag(ualOk  ? $"✓ ASI Loader ({ualName})" : "✗ ASI Loader", ualOk);
                    break;
                case NrMethodFeeder:
                    Tag(fei   ? "✓ " + L("Feeder Addon") : "✗ " + L("Feeder Addon"),  fei);
                    // For 32-bit games DLSS5 Tool lives in host64\ — label accordingly
                    if (card.Is32Bit)
                    {
                        Tag(d5i   ? "✓ DLSS5 Tool (host64)"   : "✗ DLSS5 Tool (host64)", d5i);
                        Tag(hostExeOk ? "✓ host64.exe"         : "✗ host64.exe",           hostExeOk);
                    }
                    else
                    {
                        Tag(d5i   ? "✓ DLSS5 Tool"             : "✗ DLSS5 Tool",    d5i);
                    }
                    Tag(dlssi ? $"✓ DLSS SR {dlssv}"        : "✗ DLSS SR",       dlssi);
                    Tag(nri   ? $"✓ NR DLL {nrv}"           : "✗ NR DLL",        nri);
                    Tag(feedFxPresent    ? "✓ Feed.fx"    : "✗ Feed.fx",    feedFxPresent);
                    // Feeder 2.0.0+ has its own motion vectors (DLSS5_MV_PROVIDER=5): LumeniteFX only matters for 3 / 4
                    if (feederMv is int mv && !FeederPreset.NeedsLumenite(mv))
                        Tag(mv == FeederPreset.BuiltInProvider ? "✓ " + L("Built-in motion vectors") : L("Motion vectors: provider {0}", mv), true);
                    else
                        Tag(lumeniteFxPresent ? "✓ LumeniteFX" : "✗ LumeniteFX", lumeniteFxPresent);
                    if (isDx9Feeder)
                        Tag(dgVoodooOk ? "✓ dgVoodoo2" : "✗ dgVoodoo2", dgVoodooOk);
                    break;
                case NrMethodUplift:
                    Tag(uplift.Addon
                        ? $"✓ GITC Uplift{(uplift.Version != null ? $" {uplift.Version}" : "")}{(uplift.Pinned ? " " + L("(pinned)") : "")}"
                        : "✗ GITC Uplift", uplift.Addon);
                    Tag(uplift.Helper  ? "✓ " + L("Helper") : "✗ " + L("Helper"), uplift.Helper);
                    Tag(uplift.Dll     ? $"✓ NR DLL {uplift.DllVersion}" : "✗ NR DLL", uplift.Dll);
                    Tag(uplift.Shaders ? "✓ Uplift.fx"   : "✗ Uplift.fx",   uplift.Shaders);
                    if (uplift.Launchpad is bool lp)
                        Tag(lp ? "✓ Launchpad" : "✗ Launchpad", lp);
                    break;
                case NrMethodNrNexus:
                    Tag(nrNexus.Addon
                        ? $"✓ NR Nexus{(nrNexus.Version != null ? $" v{nrNexus.Version}" : "")}{(nrNexus.Pinned ? " " + L("(pinned)") : "")}"
                        : "✗ NR Nexus", nrNexus.Addon);
                    installedNexusBridge = nrNexus.Addon ? nrNexus.Bits is 32 or 64 : null;
                    refreshNexusDescription?.Invoke();
                    if (nrNexus.Bits is 32 or 64)
                        Tag($"Bridge · {(nrNexus.Bits == 32 ? "x86" : "x64")} · {nrNexus.Api} → x64", nrNexus.Addon);
                    if (nrNexus.Hosts is { } hosts)
                    {
                        string Source(string host) => host switch
                        {
                            "existing-official" => L("Existing official"),
                            "official" => L("Official"),
                            "unavailable" => L("Unavailable"),
                            _ => L("Bundled"),
                        };
                        Tag(L("ReShade · Game {0} · Carrier {1}", Source(hosts.Game), Source(hosts.Carrier)),
                            nrNexus.Addon && hosts.Game != "unavailable" && hosts.Carrier != "unavailable");
                    }
                    Tag(nrNexus.Dll ? $"✓ NR DLL {nrNexus.DllVersion}" : "✗ NR DLL", nrNexus.Dll);
                    Tag(nrNexus.Sr ? $"✓ SR DLL {nrNexus.SrVersion}" : "✗ SR DLL", nrNexus.Sr);
                    break;
                default:
                    Tag(L("Not installed"), false);
                    break;
            }
            if (nsInstalled)
                Tag("✓ " + L("Neural Sliders"), true);
        }

        RefreshStatus();

        // ── Description panel (switches per method) ──────────────────────────
        var descBorder = new Border
        {
            Background = UIFactory.Brush(ResourceKeys.SurfaceOverlayBrush),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8, 6, 8, 6),
            Margin = new Thickness(0, 4, 0, 0),
            Tag = "nr:desc",
        };
        var descStack = new StackPanel { Spacing = 4 };
        var descText = new TextBlock
        {
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush),
        };
        var descLink = new HyperlinkButton
        {
            FontSize = 11,
            Foreground = UIFactory.Brush(ResourceKeys.AccentBlueBrush),
            Padding = new Thickness(0),
        };
        descStack.Children.Add(descText);
        descStack.Children.Add(descLink);
        descBorder.Child = descStack;
        nrBody.Children.Add(descBorder);

        var nexusExe = new ComboBox
        {
            Header = L("Game executable"),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Visibility = Visibility.Collapsed,
        };
        nrBody.Children.Add(nexusExe);
        LegacyTarget? PickedNexusExe() => (nexusExe.SelectedItem as ComboBoxItem)?.Tag as LegacyTarget;
        bool NexusUsesBridge() => installedNexusBridge ?? NrNexusService.ShouldUseBridge(
            NexusRenderer(card),
            PickedNexusExe() is { } exe ? exe.Machine == MachineType.I386 : is32Bit);
        _window.ViewModel.SetLastUiAction($"NeuralRenderingSectionWithData:DescBorder({card.GameName})");

        void UpdateDescription(string methodKey)
        {
            switch (methodKey)
            {
                case NrMethodDlss5Tool:
                    descText.Text = hasDlss
                        ? L("For DX12 games with native DLSS. Deploys the DLSS5 Tool ReShade addon and nvngx_dlssnr.dll. Lighter alternative to ShortFuse DLSS Tool when you don't need the full Streamline stack.")
                        : L("For DX12 games with native DLSS. This game has no detected DLSS — consider ShortFuse DLSS Tool instead.");
                    descLink.Content = L("DLSS5 Tool info →");
                    descLink.NavigateUri = DiscordLinkHelper.LinkTarget("https://discord.com/channels/1408098019194310818/1543802634991968366");
                    break;
                case NrMethodDlss5ToolBridge:
                    descText.Text = L("For DX11 and Vulkan games with native DLSS. The bridge mirrors the game's DLSS onto a private DX12 session so the NR addon can hook it.");
                    descLink.Content = L("DX11 Bridge info →");
                    descLink.NavigateUri = new Uri("https://github.com/NIGos/dlss5-bridge");
                    break;
                case NrMethodShortFuse:
                    descText.Text = L("Recommended for most games with native DLSS. Deploys the full DLSS SR/RR/FG/NR stack and Streamline alongside the ReShade addon. Supports DX12, DX11, DX9, and Vulkan.");
                    descLink.Content = L("ShortFuse DLSS Tool info →");
                    descLink.NavigateUri = DiscordLinkHelper.LinkTarget("https://discord.com/channels/1408098019194310818/1543975158937821315");
                    break;
                case NrMethodFeeder:
                    descText.Text = (is32Bit
                        ? L("For 32-bit games. Feeds a synthetic DLSS contract from ReShade depth and motion vectors. Deploys the Feeder addon and its 64-bit host, DLSS5 Tool (neural consumer), NR DLL, DLSS SR DLL and DLSS5_Feed.fx.")
                        : L("For games with no native DLSS (DX11, DX12, Vulkan, OpenGL). Feeds a synthetic DLSS contract from ReShade depth and motion vectors. Deploys the Feeder addon, DLSS5 Tool (neural consumer), NR DLL, DLSS SR DLL and DLSS5_Feed.fx."))
                        + " " + L("New installs use the motion vectors built into DLSS5_Feed.fx; one that already uses LumeniteFX keeps it. Press Alt+C in the game for the Feeder menu.");
                    descLink.Content = L("Feeder setup guide →");
                    descLink.NavigateUri = new Uri("https://github.com/jlrouzies-fr/DLSS5-Feeder");
                    break;
                case NrMethodUplift:
                    descText.Text = (is32Bit || isDx9 || card.GraphicsApi == GraphicsApiType.DirectX10 || card.GraphicsApi == GraphicsApiType.OpenGL
                            ? L("Note: its DLSS-based options need a 64-bit DX11, DX12 or Vulkan game; in this game only the rest of it works.") + "\n"
                            : "")
                        + L("Neural Rendering through a ReShade addon, built for ease of use, stability and performance, and works with any game, no DLSS needed. It also works well for virtual photography. "
                        + "Deploys the Uplift addon, its 64-bit helper, the NR DLL (in its GITC-Uplift folder) and its shaders. "
                        + "In the game, open ReShade (Home), go to the GITC Uplift tab and tick Enable. "
                        + "From Uplift 2.0, NR starts off every time the game starts (games with their own DLSS lose it when NR starts with them); "
                        + "the NR on/off key in Settings › Components › GITC Uplift turns it on and off in game.")
                        + (card.HasDlssUpscaler
                            ? " " + L("This game has DLSS: Uplift uses DLSS's motion vectors only while the game renders with DLSS, so set its upscaler to DLSS, or turn on iMMERSE Launchpad below.")
                            : "")
                        + (isVulkan || card.GraphicsApi == GraphicsApiType.OpenGL ? " " + L("Vulkan and OpenGL need ReShade 6.8 or newer.") : "");
                    descLink.Content = L("GITC Uplift guide →");
                    descLink.NavigateUri = new Uri(UpliftService.ReleasesPage);
                    break;
                case NrMethodNrNexus:
                    descText.Text = L("All-in-one ReShade add-on (by williamstosh) for 32/64-bit DirectX 1–12, OpenGL, Vulkan, DirectDraw and Glide games; early APIs use compatibility layers, and no native DLSS is required. "
                        + "Supports multi-pass DLSS 5 Neural Rendering (RTX 20–50), DLSS SR/DLAA/RTX VSR, Auto HDR, multi-algorithm frame generation (VFG, XeSS-FG, DLSS-G, Frayxel-FG, FSR FG; fixed and dynamic multipliers, up to 8× where supported), and Reflex. "
                        + "Some features also work on AMD and Intel GPUs. The first full download is around 500 MB or more, with incremental updates. "
                        + "Open ReShade (Home) → Add-ons → NR Nexus; press F6 to toggle NR and F10 to open the monitor.")
                        + (NexusUsesBridge()
                            ? "\n" + L("NR Nexus Bridge runs processing in a separate 64-bit program. Choose the game executable, then install a package with the matching frontend. For older games, select a compatible converter in Extras first.")
                                + (NexusRenderer(card) == GraphicsApiType.Vulkan
                                    ? " " + L("For Vulkan, set the launch executable and any required launch arguments in Game Settings.") : "")
                            : "");
                    descLink.Content = L("NR Nexus guide →");
                    descLink.NavigateUri = new Uri(NrNexusService.GuidePage);
                    break;
            }
        }

        refreshNexusDescription = () => UpdateDescription(NrMethodNrNexus);
        UpdateDescription(effectiveMethod);

        // ── Row 2: Install / Remove buttons ──────────────────────────────────
        // Layout: [Install button (stretch)] [⚙ cog] [✕ red X remove]
        // Cog and X are each 36px + 8px gap. X only visible when installed.
        var btnRow = new Grid { ColumnSpacing = 8, Margin = new Thickness(0, 8, 0, 0), Tag = "nr:actions" };
        double btnInstallW = containerWidth > NrSectionPadding
            ? Math.Max(120, containerWidth - NrSectionPadding - 2 - 36 - 36 - 8 - 8) // border(2) + cog(36) + X(36) + 2 gaps(8)
            : 400.0;
        // Tabs / Spotlight: stretch instead. The width above is the page's, and Spotlight shows this
        // section in its narrower slide-in panel, where a fixed width runs off the right edge.
        btnRow.ColumnDefinitions.Add(new ColumnDefinition
        {
            Width = Layout.IsTabs ? new GridLength(1, GridUnitType.Star) : new GridLength(btnInstallW),
        });
        btnRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // cog
        btnRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // ✕ remove

        installBtn = new Button
        {
            FontSize = 12,
            Height = 34,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
        };

        removeBtn = new Button
        {
            Width = 36,
            Height = 34,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            Background = UIFactory.Brush(ResourceKeys.AccentRedBgBrush),
            Foreground = UIFactory.Brush(ResourceKeys.AccentRedBrush),
            BorderBrush = UIFactory.Brush(ResourceKeys.AccentRedBrush),
            Content = new TextBlock { Text = "✕", FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, Foreground = UIFactory.Brush(ResourceKeys.AccentRedBrush) },
        };
        ToolTipService.SetToolTip(removeBtn, L("Remove the installed Neural Rendering method from this game."));

        // Cog button — opens method-specific settings (ShortFuse DLSS Tool or NR Nexus)
        var sfCogBtn = CogDialog.MakeCogButton(effectiveMethod == NrMethodNrNexus
            ? L("NR Nexus display and frame generation settings")
            : L("ShortFuse DLSS Tool settings"));
        sfCogBtn.Height = 34; // matches the 34 px install and remove buttons in this row
        sfCogBtn.Visibility = (effectiveMethod == NrMethodShortFuse || effectiveMethod == NrMethodNrNexus)
            ? Visibility.Visible : Visibility.Collapsed;
        sfCogBtn.Click += async (s, e) =>
        {
            try
            {
                var activeKey = (methodCombo.SelectedItem as ComboBoxItem)?.Tag as string
                             ?? methodItems.ElementAtOrDefault(methodCombo.SelectedIndex)?.Key
                             ?? effectiveMethod;
                if (activeKey == NrMethodNrNexus)
                {
                    await ShowNrNexusCogAsync(card);
                    return;
                }

                bool currentEnabled = _window.ViewModel.GetSfAutoConfigEnabled(gameName, store);

                var cog = new CogDialog("ShortFuse DLSS Tool", _window.Content.XamlRoot);
                cog.AddCombo(L("Auto-configure ReShade for FrameGen"),
                    L("When On, installing ShortFuse DLSS Tool also sets ReShade up so FrameGen works correctly after ReShade. " +
                    "Not needed on ShortFuse DLSS Tool v0.54 and above."),
                    new[] { L("Off"), L("On") }, currentEnabled ? 1 : 0, i =>
                    {
                        bool enabled = i == 1;
                        _window.ViewModel.SetSfAutoConfigEnabled(gameName, enabled, store);
                        CrashReporter.Log($"[DetailPanelBuilder.SfCog] Auto-configure ReShade for FrameGen = {enabled} for '{gameName}'");
                        cog.SetSuccess(enabled
                            ? L("Saved. Applies the next time ShortFuse DLSS Tool is installed or updated.")
                            : L("Saved."));
                    });
                cog.AddNote(L("When On, installing ShortFuse DLSS Tool will:"));
                cog.AddNote(L("• Rename ReShade to Reshade64.asi"));
                cog.AddNote(L("• Install ASI Loader (winmm, then version, then dinput8)"));
                cog.AddNote(L("• Write HookStreamline=1 and HookDirectX=1 to reshade.ini"));
                await cog.ShowAsync();
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[DetailPanelBuilder.NrCog] Settings dialog failed — {ex.Message}");
                _window.ShowStatusBarMessage(L("Couldn't open settings: {0}", ex.Message), TimeSpan.FromSeconds(10));
            }
        };

        void UpdateInstallBtnAppearance()
        {
            var selKey = (methodCombo.SelectedItem as ComboBoxItem)?.Tag as string
                      ?? methodItems.ElementAtOrDefault(methodCombo.SelectedIndex)?.Key
                      ?? effectiveMethod;
            // Use pre-computed install state from the background scan — no File.Exists on UI thread
            bool anyInstalled = selKey switch
            {
                NrMethodDlss5Tool       => _dlss5Installed || _nrDllOwnedByRhi,
                NrMethodDlss5ToolBridge => _dlss5Installed || _bridgePresent,
                NrMethodShortFuse       => _sfInstalled,
                NrMethodFeeder          => _feederPresent,
                NrMethodUplift          => _upliftPresent,
                NrMethodNrNexus         => _nrNexusPresent,
                _                       => false,
            };

            bool isFeeder = selKey == NrMethodFeeder;

            // Install button appearance
            if (isFeeder)
            {
                installBtn.Content = L("Install Feeder Addon");
                installBtn.Background  = UIFactory.Brush(ResourceKeys.AccentBlueBgBrush);
                installBtn.Foreground  = UIFactory.Brush(ResourceKeys.AccentBlueBrush);
                installBtn.BorderBrush = UIFactory.Brush(ResourceKeys.AccentBlueBorderBrush);
            }
            else if (anyInstalled)
            {
                installBtn.Content = L("Reinstall");
                installBtn.Background  = UIFactory.Brush(ResourceKeys.SurfaceOverlayBrush);
                installBtn.Foreground  = UIFactory.Brush(ResourceKeys.TextSecondaryBrush);
                installBtn.BorderBrush = UIFactory.Brush(ResourceKeys.BorderDefaultBrush);
            }
            else
            {
                installBtn.Content = L("Install Neural Rendering");
                installBtn.Background  = UIFactory.Brush(ResourceKeys.AccentBlueBgBrush);
                installBtn.Foreground  = UIFactory.Brush(ResourceKeys.AccentBlueBrush);
                installBtn.BorderBrush = UIFactory.Brush(ResourceKeys.AccentBlueBorderBrush);
            }

            // NR version combo only relevant for DLSS5 Tool / Bridge / Feeder (not ShortFuse)
            // Greyed when already installed — can't change without uninstalling
            bool nrVersionRelevant = selKey == NrMethodDlss5Tool || selKey == NrMethodDlss5ToolBridge || selKey == NrMethodFeeder || selKey == NrMethodShortFuse || selKey == NrMethodUplift || selKey == NrMethodNrNexus;
            nrVersionStack.Opacity   = nrVersionRelevant ? 1.0 : 0.4;
            nrVersionCombo.IsEnabled = nrVersionRelevant;

            // Pack version column (Feeder/Bridge only)
            bool showPackVersion = selKey == NrMethodFeeder || selKey == NrMethodDlss5ToolBridge;
            packVersionStack.Visibility = showPackVersion ? Visibility.Visible : Visibility.Collapsed;
            bool showSr = selKey == NrMethodNrNexus;
            srVersionStack.Visibility = showSr ? Visibility.Visible : Visibility.Collapsed;
            if (showSr && !addonSwapInProgress) PopulateSrVersionCombo();
            Grid.SetColumn(addonVersionStack, showSr ? 1 : 2);
            Grid.SetColumn(nrVersionStack, showSr ? 2 : 3);
            packVersionLabel.Text = selKey == NrMethodFeeder ? L("Feeder Version") : L("Bridge Version");
            if (showPackVersion)
            {
                PopulatePackVersionCombo(selKey);
                ToolTipService.SetToolTip(packVersionStack,
                    selKey == NrMethodFeeder
                        ? L("Version of dlss5-feed.addon64 to install.")
                        : L("Version of dlss5-bridge.addon64 to install."));
            }

            // DLSS5 Tool / SF / Uplift version label
            addonVersionLabel.Text = selKey == NrMethodShortFuse ? L("SF Version")
                                   : selKey == NrMethodUplift    ? L("Uplift Version")
                                   : selKey == NrMethodNrNexus   ? L("NR Nexus Version")
                                   : Dlss5VersionLabel(selKey);
            if (foveatedGroup != null)
                foveatedGroup.Visibility = IsDlss5ToolMethod(selKey) ? Visibility.Visible : Visibility.Collapsed;
            if (launchpadRow != null)
                launchpadRow.Visibility = selKey == NrMethodUplift ? Visibility.Visible : Visibility.Collapsed;

            // Addon version combo — enabled always (swap-in-place supported while installed)
            addonVersionStack.Opacity   = 1.0;
            addonVersionCombo.IsEnabled = true;
            ToolTipService.SetToolTip(addonVersionStack, selKey == NrMethodUplift
                ? L("GITC Uplift version. 'Latest' installs the newest and keeps it up to date; a picked version stays as it is. Changing while installed swaps it in place.")
                : selKey == NrMethodNrNexus
                ? L("NR Nexus version. 'Latest' installs the newest and keeps it up to date; a picked version stays as it is. Changing while installed swaps it in place.")
                : selKey == NrMethodFeeder
                ? L("Version of renodx-dlss5.addon64 deployed as the neural consumer. Changing while installed swaps the file in-place.")
                : selKey == NrMethodShortFuse
                    ? L("ShortFuse DLSS Tool (SF) addon version. Changing while installed swaps the file in-place without a full reinstall.")
                    : L("Addon version to install. Changing while installed swaps the file in-place without a full reinstall."));

            // Pack version combo — enabled always when visible (swap-in-place supported while installed)
            packVersionStack.Opacity   = showPackVersion ? 1.0 : 0.4;
            packVersionCombo.IsEnabled = showPackVersion;

            // Remove button visibility
            removeBtn.Visibility = anyInstalled ? Visibility.Visible : Visibility.Collapsed;

            // Method cog — visible when ShortFuse or NR Nexus is selected
            sfCogBtn.Visibility = (selKey == NrMethodShortFuse || selKey == NrMethodNrNexus)
                ? Visibility.Visible : Visibility.Collapsed;
            sfCogBtn.IsEnabled = selKey != NrMethodNrNexus || anyInstalled || !NexusUsesBridge();
            ToolTipService.SetToolTip(sfCogBtn, !sfCogBtn.IsEnabled ? L("Install NR Nexus Bridge to configure it.")
                : selKey == NrMethodNrNexus ? L("NR Nexus display and frame generation settings")
                : L("ShortFuse DLSS Tool settings"));

            // DLSS 5 Neural Sliders toggle — enabled whenever an NR method is installed on a 64-bit game
            if (neuralSlidersToggle != null)
            {
                bool nsCanToggle = !is32Bit && anyInstalled;
                neuralSlidersToggle.IsEnabled = nsCanToggle;
                neuralSlidersToggle.Opacity = nsCanToggle ? 1.0 : 0.45;
                if (neuralSlidersStatus != null)
                    neuralSlidersStatus.Text = _neuralSlidersPresent ? L("Installed") : "";
            }
        }

        UpdateInstallBtnAppearance();
        if (effectiveMethod == NrMethodNrNexus && !_nrNexusPresent)
        {
            nexusExe.SelectionChanged += (_, _) =>
            {
                if (!nexusExe.IsEnabled) return;
                UpdateDescription(NrMethodNrNexus);
                sfCogBtn.IsEnabled = !NexusUsesBridge();
                ToolTipService.SetToolTip(sfCogBtn, sfCogBtn.IsEnabled ? L("NR Nexus display and frame generation settings")
                    : L("Install NR Nexus Bridge to configure it."));
            };
            _ = FillNexusExecutablesAsync(card, nexusExe);
        }

        // Tag each combo item with its key for easy lookup
        for (int i = 0; i < methodCombo.Items.Count; i++)
        {
            if (methodCombo.Items[i] is ComboBoxItem cbi)
                cbi.Tag = methodItems[i].Key;
        }

        // Method combo change handler
        bool methodComboInit = true;
        methodCombo.SelectionChanged += (s, ev) => UIFactory.Safe(async () => {
            if (methodComboInit) return;
            var selKey = (methodCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? effectiveMethod;
            if (selKey == effectiveMethod)
            {
                // Same method — just persist and refresh UI
                _window.ViewModel.SetNrMethodOverride(gameName, selKey, store);
                // Repopulate addon version combo in case it wasn't populated yet
                PopulateAddonVersionCombo(AddonTypeForSel(selKey));
                PopulateNrVersionCombo();
                UpdateInstallBtnAppearance();
                UpdateDescription(selKey);
                RefreshStatus();
                return;
            }

            // Repopulate addon version combo for the new method's addon type
            PopulateAddonVersionCombo(AddonTypeForSel(selKey));
            if (IsDlss5ToolMethod(selKey)) _ = RefreshFoveatedVersionsIfEmptyAsync();
            PopulateNrVersionCombo();

            if (selKey == NrMethodNrNexus)
            {
                UpdateInstallBtnAppearance();
                UpdateDescription(selKey);
                RefreshStatus();
                nexusExe.Items.Clear();
                _ = FillNexusExecutablesAsync(card, nexusExe);
                return;
            }

            // Different method selected — check installed state off the UI thread (File.Exists on
            // WindowsApps paths can block), then uninstall if needed
            var previousKey = effectiveMethod;
            methodCombo.IsEnabled  = false;
            installBtn.IsEnabled   = false;
            removeBtn.IsEnabled    = false;
            installBtn.Content     = L("Removing...");

            try
            {
                await Task.Run(async () =>
                {
                    bool anyInstalled = previousKey switch
                    {
                        NrMethodDlss5Tool       => rdx5Svc.IsInstalledIn(installPath),
                        NrMethodDlss5ToolBridge => rdx5Svc.IsInstalledIn(installPath) || File.Exists(Path.Combine(installPath, BridgeDeployFile)),
                        NrMethodShortFuse       => rdx5Svc.IsSfInstalledIn(installPath),
                        NrMethodFeeder          => File.Exists(Path.Combine(installPath, card.Is32Bit ? FeederDeployFile32 : FeederDeployFile64)),
                        NrMethodUplift          => UpliftService.IsRhiInstalled(installPath),
                        NrMethodNrNexus         => NrNexusService.IsInstalledIn(installPath),
                        _                       => false,
                    };

                    if (!anyInstalled) return;
                    if (previousKey == NrMethodNrNexus)
                    {
                        await RemoveNrMethodCoreAsync(card, previousKey).ConfigureAwait(false);
                        return;
                    }

                    // Uninstall Cost Scaler first (restores _real → nvngx_dlssnr.dll before NR cleanup)
                    var csSvcSwitch = App.Services.GetRequiredService<DlssNrCostScalerService>();
                    csSvcSwitch.Uninstall(installPath);
                    _window.ViewModel.SetNrCostScalerEnabled(gameName, false, store);
                    neuralSlidersSvc.Uninstall(installPath);

                    switch (previousKey)
                    {
                        case NrMethodDlss5Tool:
                            rdx5Svc.Uninstall(installPath);
                            RestoreDlssDllsWithSentinel(card, _dlssStreamlineService);
                            break;

                        case NrMethodDlss5ToolBridge:
                            rdx5Svc.Uninstall(installPath);
                            RemoveAddonFile(installPath, BridgeDeployFile, "NeuralRendering.MethodSwitch.Bridge");
                            RestoreDlssDllsWithSentinel(card, _dlssStreamlineService);
                            break;

                        case NrMethodShortFuse:
                        {
                            var det = _dlssStreamlineService.Detect(installPath);
                            rdx5Svc.UninstallSf(installPath, det.HasAny ? det : null);
                            _window.ViewModel.RevertSfAutoConfig(card);
                            break;
                        }

                        case NrMethodFeeder:
                        {
                            var file = card.Is32Bit ? FeederDeployFile32 : FeederDeployFile64;
                            RemoveAddonFile(installPath, file, "NeuralRendering.MethodSwitch.Feeder");
                            rdx5Svc.Uninstall(installPath);
                            ReleaseFeederDlssDll(installPath);
                            rdx5Svc.RemoveNrDll(installPath, "Feeder");
                            RemoveFeederShaders(installPath, gameName, store, card);
                            // Remove host64\ and dgVoodoo2 on method switch too
                            var h64 = Path.Combine(installPath, "host64");
                            if (Directory.Exists(h64)) try { Directory.Delete(h64, recursive: true); } catch (Exception ex) { CrashReporter.Log($"[DetailPanelBuilder.BuildNeuralRenderingSectionWithData] Failed to delete '{h64}' — {ex.Message}"); }
                            // Only remove dgVoodoo2 if neither Luma nor standalone is also present
                            bool dgvPreserve = card.LumaStatus == GameStatus.Installed
                                           || _window.ViewModel.GetDgVoodooStandalone(gameName, store);
                            if (!dgvPreserve)
                                App.Services.GetRequiredService<DgVoodooService>().RemoveFromGame(installPath);
                            else
                                CrashReporter.Log($"[NeuralRendering] {(card.LumaStatus == GameStatus.Installed ? "Luma" : "Standalone")} still installed — preserving dgVoodoo2 for '{gameName}'");
                            Models.RhiInstallManifest.RemoveComponent(installPath, "Feeder");
                            break;
                        }

                        case NrMethodUplift:
                            upliftSvc.Uninstall(installPath);
                            _window.DispatcherQueue?.TryEnqueue(() => _window.ViewModel.DeployShadersForCard(gameName)); // drops its shaders
                            break;

                    }
                    CrashReporter.Log($"[NeuralRendering.MethodSwitch] Removed '{previousKey}', switching to '{selKey}' for '{gameName}'");
                });
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[NeuralRendering.MethodSwitch] Remove failed — {ex.Message}");
                if (previousKey == NrMethodNrNexus || selKey == NrMethodNrNexus)
                {
                    _window.ShowStatusBarMessage(L("Couldn't remove {0}: {1}", NrMethodLabel(previousKey), ex.Message), TimeSpan.FromSeconds(10));
                    if (_nrPanelCard == card) BuildOverridesPanel(card);
                    return;
                }
            }

            _window.ViewModel.SetNrMethodOverride(gameName, selKey, store);

            // Rebuild panel so install button and status reflect the new clean state
            var tc = _window.ViewModel.AllCards.FirstOrDefault(c =>
                c.GameName.Equals(gameName, StringComparison.OrdinalIgnoreCase) && c.Source == store);
            if (tc != null)
            {
                var detection = _dlssStreamlineService.Detect(installPath);
                tc.DlssDetection = detection;
                tc.ApplyDlssDetection(detection);
                tc.RefreshDlssVersions(_dlssStreamlineService);
                _window.DispatcherQueue?.TryEnqueue(() => BuildOverridesPanel(tc));
            }
        });
        methodComboInit = false;

        // ── Install button click ──────────────────────────────────────────────
        installBtn.Click += (s, ev) => UIFactory.Safe(async () => {
            installBtn.IsEnabled = false;
            removeBtn.IsEnabled  = false;
            srVersionCombo.IsEnabled = false;
            installBtn.Content   = L("Installing...");

            var selKey = (methodCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? effectiveMethod;

            bool installed = false;
            if (selKey == NrMethodNrNexus)
            {
                methodCombo.IsEnabled = addonVersionCombo.IsEnabled = nrVersionCombo.IsEnabled = false;
                nexusExe.IsEnabled = sfCogBtn.IsEnabled = false;
            }

            try
            {
                await InstallNrMethodCoreAsync(card, selKey, installBtn, addonVersionCombo, nrVersionCombo, packVersionCombo,
                    selKey == NrMethodNrNexus ? BeginNexusProgress() : null,
                    PickedNexusExe()?.Exe);
                installed = true;
            }
            catch (OperationCanceledException)
            {
                // Cancelled plans are unchanged, not failed installs.
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[NeuralRendering.Install] Failed for '{gameName}' — {ex.Message}");
                if (selKey == NrMethodNrNexus)
                    _window.ShowStatusBarMessage(L("NR Nexus installation failed: {0}", ex.Message), TimeSpan.FromSeconds(10));
                _window.DispatcherQueue?.TryEnqueue(() => installBtn.Content = L("Install failed"));
            }
            finally
            {
                _window.DispatcherQueue?.TryEnqueue(() =>
                {
                    installBtn.IsEnabled = true;
                    removeBtn.IsEnabled  = true;
                    srVersionCombo.IsEnabled = true;
                    nexusProgressPanel.Visibility = Visibility.Collapsed;
                    if (selKey == NrMethodNrNexus)
                        methodCombo.IsEnabled = addonVersionCombo.IsEnabled = nexusExe.IsEnabled = true;
                    // Update cached install state so UpdateInstallBtnAppearance reads correct values
                    _nrNexusPresent = NrNexusService.IsInstalledIn(installPath);
                    _dlss5Installed = !_nrNexusPresent && rdx5Svc.IsInstalledIn(installPath);
                    _sfInstalled    = rdx5Svc.IsSfInstalledIn(installPath);
                    _bridgePresent  = File.Exists(Path.Combine(installPath, BridgeDeployFile));
                    _feederPresent  = File.Exists(Path.Combine(installPath, card.Is32Bit ? FeederDeployFile32 : FeederDeployFile64));
                    _upliftPresent  = UpliftService.IsInstalledIn(installPath, card.Is32Bit);
                    _nrDllOwnedByRhi = File.Exists(Path.Combine(installPath, "nvngx_dlssnr.dll.original"));
                    _neuralSlidersPresent = NeuralSlidersService.IsInstalled(installPath);
                    UpdateInstallBtnAppearance();
                    RefreshStatus();
                    // Persist NR DLL version selection
                    var nrSel = nrVersionCombo.SelectedItem as string;
                    if (installed || selKey != NrMethodNrNexus)
                        _window.ViewModel.SetNrDllVersion(gameName, (string.IsNullOrEmpty(nrSel) || nrSel.StartsWith("Latest")) ? null : nrSel, store);
                    // Rebuild the full overrides panel so shader mode combo + NR section both refresh
                    var targetCard = _window.ViewModel.AllCards.FirstOrDefault(c =>
                        c.GameName.Equals(gameName, StringComparison.OrdinalIgnoreCase) &&
                        (string.IsNullOrEmpty(store) || c.Source == store));
                    if (targetCard != null)
                        BuildOverridesPanel(targetCard);
                });
            }
        });

        // ── Remove button click ───────────────────────────────────────────────
        removeBtn.Click += (s, ev) => UIFactory.Safe(async () => {
            removeBtn.IsEnabled  = false;
            installBtn.IsEnabled = false;

            var selKey = (methodCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? effectiveMethod;

            try
            {
                await Task.Run(() => RemoveNrMethodCoreAsync(card, selKey));
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[NeuralRendering.Remove] Failed for '{gameName}' — {ex.Message}");
                if (selKey == NrMethodNrNexus)
                    _window.ShowStatusBarMessage(L("Couldn't remove NR Nexus: {0}", ex.Message), TimeSpan.FromSeconds(10));
            }
            finally
            {
                _window.DispatcherQueue?.TryEnqueue(() =>
                {
                    removeBtn.IsEnabled  = true;
                    installBtn.IsEnabled = true;
                    // Update cached install state after removal
                    _nrNexusPresent = NrNexusService.IsInstalledIn(installPath);
                    _dlss5Installed = !_nrNexusPresent && rdx5Svc.IsInstalledIn(installPath);
                    _sfInstalled    = rdx5Svc.IsSfInstalledIn(installPath);
                    _bridgePresent  = File.Exists(Path.Combine(installPath, BridgeDeployFile));
                    _feederPresent  = File.Exists(Path.Combine(installPath, card.Is32Bit ? FeederDeployFile32 : FeederDeployFile64));
                    _upliftPresent  = UpliftService.IsInstalledIn(installPath, card.Is32Bit);
                    _nrDllOwnedByRhi = File.Exists(Path.Combine(installPath, "nvngx_dlssnr.dll.original"));
                    _neuralSlidersPresent = NeuralSlidersService.IsInstalled(installPath);
                    UpdateInstallBtnAppearance();
                    RefreshStatus();
                    // Rebuild full overrides panel so DLSS versions + shader mode reflect new state
                    var targetCard = _window.ViewModel.AllCards.FirstOrDefault(c =>
                        c.GameName.Equals(gameName, StringComparison.OrdinalIgnoreCase) &&
                        (string.IsNullOrEmpty(store) || c.Source == store));
                    if (targetCard != null)
                    {
                        // Re-detect DLSS so Nvidia Profile section shows up-to-date versions
                        var freshDetection = _dlssStreamlineService.Detect(targetCard.InstallPath ?? "");
                        targetCard.ApplyDlssDetection(freshDetection);
                        targetCard.RefreshDlssVersions(_dlssStreamlineService);
                        BuildOverridesPanel(targetCard);
                    }
                });
            }
        });

        Grid.SetColumn(installBtn, 0);
        Grid.SetColumn(sfCogBtn,   1);
        Grid.SetColumn(removeBtn,  2);
        btnRow.Children.Add(installBtn);
        btnRow.Children.Add(sfCogBtn);
        btnRow.Children.Add(removeBtn);
        nrBody.Children.Add(btnRow);
        nrBody.Children.Add(nexusProgressPanel);
        _window.ViewModel.SetLastUiAction($"NeuralRenderingSectionWithData:BtnRow({card.GameName})");

        // ── DLSS 5 Neural Sliders toggle (every 64-bit NR method, after NR install) ──
        bool nrMethodInstalled = dlss5Installed || sfInstalled || feederPresent || bridgePresent || upliftPresent || nrNexusPresent;
        {
            bool nsCanToggle = !is32Bit && nrMethodInstalled;
            string nsVersionSuffix = !string.IsNullOrEmpty(neuralSlidersSvc.StagedVersion)
                ? $" ({neuralSlidersSvc.StagedVersion})" : "";
            string nsTip = L(
                "Adds 6 live in-game sliders (Lighting Boost, Local Shadows, Tone Compression, Detail, Coolness, Warmness), " +
                "a Compare toggle, and quick presets for NVIDIA DLSS 5 (nvngx_dlssnr.dll 310.9.16, Preset A & B) at 0.00 ms steady-state GPU overhead.\n\n" +
                "Works alongside every 64-bit Neural Rendering method and RenoDX HDR mods. Open the DLSS 5 Neural Sliders tab in the ReShade overlay.");
            if (is32Bit)
                nsTip += "\n\n" + L("Needs a 64-bit game.");
            else if (!nrMethodInstalled)
                nsTip += "\n\n" + L("Install a Neural Rendering method first to enable DLSS 5 Neural Sliders.");

            var nsRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 10,
                Margin = new Thickness(0, 4, 0, 0),
                Tag = "nr:opt:sliders",
            };
            var nsLabel = new TextBlock
            {
                Text = L("DLSS 5 Neural Sliders") + nsVersionSuffix,
                FontSize = 12,
                Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush),
                VerticalAlignment = VerticalAlignment.Center,
            };
            ToolTipService.SetToolTip(nsLabel, nsTip);
            neuralSlidersToggle = new ToggleSwitch
            {
                IsOn = _neuralSlidersPresent,
                OnContent = L("On"),
                OffContent = L("Off"),
                VerticalAlignment = VerticalAlignment.Center,
                MinWidth = 0,
                IsEnabled = nsCanToggle,
                Opacity = nsCanToggle ? 1.0 : 0.45,
            };
            ToolTipService.SetToolTip(neuralSlidersToggle, nsTip);
            neuralSlidersStatus = new TextBlock
            {
                Text = _neuralSlidersPresent ? L("Installed") : "",
                FontSize = 11,
                Foreground = UIFactory.GetBrush("#5ECB7D"),
                VerticalAlignment = VerticalAlignment.Center,
            };
            bool nsToggling = false;
            neuralSlidersToggle.Toggled += (s, ev) => UIFactory.Safe(async () => {
                if (nsToggling) return;
                bool wantOn = neuralSlidersToggle.IsOn;
                if (wantOn == _neuralSlidersPresent) return;
                nsToggling = true;
                neuralSlidersToggle.IsEnabled = false;
                neuralSlidersStatus.Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush);
                neuralSlidersStatus.Text = wantOn ? L("Installing...") : L("Removing...");
                try
                {
                    bool ok = wantOn
                        ? await Task.Run(() => neuralSlidersSvc.InstallAsync(installPath))
                        : await Task.Run(() => neuralSlidersSvc.Uninstall(installPath));
                    if (ok)
                    {
                        _neuralSlidersPresent = wantOn;
                        neuralSlidersStatus.Foreground = UIFactory.GetBrush("#5ECB7D");
                        neuralSlidersStatus.Text = wantOn ? L("Installed") : "";
                        if (!string.IsNullOrEmpty(neuralSlidersSvc.StagedVersion))
                            nsLabel.Text = L("DLSS 5 Neural Sliders") + $" ({neuralSlidersSvc.StagedVersion})";
                    }
                    else
                    {
                        neuralSlidersToggle.IsOn = _neuralSlidersPresent;
                        neuralSlidersStatus.Foreground = UIFactory.Brush(ResourceKeys.AccentRedBrush);
                        neuralSlidersStatus.Text = L("Failed");
                    }
                    RefreshStatus();
                }
                catch (Exception ex)
                {
                    CrashReporter.Log($"[NeuralRendering.NeuralSlidersToggle] Unhandled error — {ex.Message}");
                    neuralSlidersToggle.IsOn = _neuralSlidersPresent;
                    neuralSlidersStatus.Foreground = UIFactory.Brush(ResourceKeys.AccentRedBrush);
                    neuralSlidersStatus.Text = L("Failed");
                }
                finally
                {
                    nsToggling = false;
                    neuralSlidersToggle.IsEnabled = !is32Bit && (_dlss5Installed || _sfInstalled || _feederPresent || _bridgePresent || _upliftPresent || _nrNexusPresent);
                }
            });
            nsRow.Children.Add(nsLabel);
            nsRow.Children.Add(neuralSlidersToggle);
            nsRow.Children.Add(neuralSlidersStatus);
            nrBody.Children.Add(nsRow);
        }

        // ── NR Cost Scaler preference toggle ─────────────────────────────────
        var costScalerSvc = App.Services.GetRequiredService<DlssNrCostScalerService>();
        bool costScalerPref = _window.ViewModel.GetNrCostScalerEnabled(gameName, store);
        // Toggle is disabled when NR is already installed (must be set before install) or staging not ready
        bool costScalerToggleEnabled = costScalerSvc.IsStagingReady && !nrMethodInstalled;

        var costScalerRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10,
            Margin = new Thickness(0, 4, 0, 0), Tag = "nr:opt:costscaler" };
        var costScalerLabel = new TextBlock
        {
            Text = L("NR Cost Scaler"),
            FontSize = 12,
            Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush),
            VerticalAlignment = VerticalAlignment.Center,
        };
        // The toggle is disabled in some states and WinUI shows no tooltip on disabled
        // controls, so the reason is appended to this visible label's tooltip.
        var costScalerLabelTip =
            L("When On, installing a Neural Rendering method will also deploy the DLSS NR Cost Scaler proxy. " +
            "Runs the neural model at reduced resolution (default 75%) for significant GPU savings while keeping native detail.");
        if (!costScalerSvc.IsStagingReady)
            costScalerLabelTip += "\n\n" + L("Not available yet: the Cost Scaler hasn't been downloaded. It will be available after the next launch.");
        else if (nrMethodInstalled)
            costScalerLabelTip += "\n\n" + L("Locked while a Neural Rendering method is installed. Remove it first, set Cost Scaler On, then install again.");
        ToolTipService.SetToolTip(costScalerLabel, costScalerLabelTip);
        var costScalerToggle = new ToggleSwitch
        {
            IsOn = costScalerPref,
            OnContent = L("On"), OffContent = L("Off"),
            VerticalAlignment = VerticalAlignment.Center,
            MinWidth = 0,
            IsEnabled = costScalerToggleEnabled,
            Opacity = costScalerToggleEnabled ? 1.0 : 0.45,
        };
        if (!costScalerSvc.IsStagingReady)
            ToolTipService.SetToolTip(costScalerToggle, L("Cost Scaler not yet staged — will be available after first launch"));
        else if (nrMethodInstalled)
            ToolTipService.SetToolTip(costScalerToggle, L("Remove the installed NR method first, then toggle Cost Scaler On before reinstalling"));

        // Installed indicator
        bool costScalerInstalled = DlssNrCostScalerService.IsInstalled(installPath);
        var costScalerStatus = new TextBlock
        {
            Text = costScalerInstalled ? L("Installed") : "",
            FontSize = 11,
            Foreground = UIFactory.GetBrush("#5ECB7D"),
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (costScalerInstalled)
            ToolTipService.SetToolTip(costScalerStatus, L("The NR Cost Scaler is in the game folder."));

        // Toggle saves preference only — never installs or uninstalls
        costScalerToggle.Toggled += (s, ev) =>
            _window.ViewModel.SetNrCostScalerEnabled(gameName, costScalerToggle.IsOn, store);

        costScalerRow.Children.Add(costScalerLabel);
        costScalerRow.Children.Add(costScalerToggle);
        costScalerRow.Children.Add(costScalerStatus);
        // GITC Uplift has its own Resolution / Pass count settings, and the Cost Scaler can't reach
        // its NR DLL (in GITC-Uplift\), so the row isn't shown for it
        if (upliftSelectedAtBuild) costScalerRow.Visibility = Visibility.Collapsed;

        // ── Foveated toggle (DLSS5 Tool / Bridge) — same row as Cost Scaler ──
        {
            string foveatedTip = L(
                "When On, the DLSS5 Tool uses FoveatedDLSS5 (by maximedgoulet) instead of the stock add-on. " +
                "Neural Rendering runs at full resolution in the centre of the screen, at lower resolution around it, " +
                "and is off at the edges, for a large performance gain (biggest on ultrawide screens).\n\n" +
                "Pre-release. Based on an older DLSS5 Tool (7.5.0-rc5), so newer stock fixes may be missing. " +
                "Works only when NR runs after upscaling. Turn on foveation and set the zones in the add-on's settings " +
                "in the ReShade overlay (Add-ons > DLSS 5 Neural Rendering).\n\n" +
                "Switching while installed swaps the add-on in place. The version list switches to Foveated releases.");
            foveatedGroup = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            foveatedGroup.Children.Add(new Border { Width = 1, Background = UIFactory.Brush(ResourceKeys.BorderDefaultBrush), VerticalAlignment = VerticalAlignment.Stretch, Margin = new Thickness(4, 0, 4, 0) });
            var foveatedLabel = new TextBlock
            {
                Text = L("Foveated"),
                FontSize = 12,
                Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush),
                VerticalAlignment = VerticalAlignment.Center,
            };
            ToolTipService.SetToolTip(foveatedLabel, foveatedTip);
            foveatedGroup.Children.Add(foveatedLabel);
            var foveatedToggle = new ToggleSwitch
            {
                IsOn = foveatedOn,
                OnContent = L("On"), OffContent = L("Off"),
                VerticalAlignment = VerticalAlignment.Center,
                MinWidth = 0,
            };
            ToolTipService.SetToolTip(foveatedToggle, foveatedTip);
            foveatedToggle.Toggled += async (s, ev) =>
            {
                try
                {
                    bool on = foveatedToggle.IsOn;
                    if (on == foveatedOn) return;
                    foveatedOn = on;
                    _window.ViewModel.SetNrFoveated(gameName, on, store);
                    // Stock and Foveated have different version lists: start from Latest
                    _window.ViewModel.SetNrAddonVersion(gameName, null, store);

                    var selKey = (methodCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? effectiveMethod;
                    PopulateAddonVersionCombo(AddonTypeForSel(selKey));
                    addonVersionLabel.Text = Dlss5VersionLabel(selKey);
                    if (!IsDlss5ToolMethod(selKey)) return;
                    if (on) await RefreshFoveatedVersionsIfEmptyAsync();
                    if (addonSwapInProgress) return;

                    bool installed = await Task.Run(() => rdx5Svc.IsInstalledIn(installPath));
                    if (!installed) return;

                    addonSwapInProgress = true;
                    var prevContent = installBtn.Content;
                    installBtn.IsEnabled = false;
                    installBtn.Content   = on ? L("Switching to Foveated...") : L("Switching to stock...");
                    bool ok = false;
                    try
                    {
                        ok = await Task.Run(() => SwapDlss5AddonAsync(installPath, on, null, rdx5Svc));
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        CrashReporter.Log($"[NeuralRendering.FoveatedToggle] Swap failed for '{gameName}' — {ex.Message}");
                    }
                    finally
                    {
                        addonSwapInProgress = false;
                        installBtn.IsEnabled = true;
                        installBtn.Content   = ok ? prevContent : L("Switch failed");
                        RefreshStatus();
                    }
                }
                catch (Exception ex)
                {
                    CrashReporter.Log($"[NeuralRendering.FoveatedToggle] Unhandled error — {ex.Message}");
                }
            };
            foveatedGroup.Children.Add(foveatedToggle);
            foveatedGroup.Visibility = IsDlss5ToolMethod(effectiveMethod) ? Visibility.Visible : Visibility.Collapsed;
            costScalerRow.Children.Add(foveatedGroup);
        }

        nrBody.Children.Add(costScalerRow);
        _window.ViewModel.SetLastUiAction($"NeuralRenderingSectionWithData:CostScalerRow({card.GameName})");

        // ── GITC Uplift: iMMERSE Launchpad toggle (motion vectors from ReShade) ──
        {
            bool launchpadPref = _window.ViewModel.GetUpliftLaunchpad(gameName, card.HasDlssUpscaler, store);
            string launchpadTip = L(
                "Gives GITC Uplift motion vectors from iMMERSE Launchpad (by Marty McFly), a ReShade effect. " +
                "RHI installs Launchpad and turns it on above the Uplift effect.\n\n" +
                "On by default in games without DLSS, which have no motion vectors of their own. " +
                "Games with DLSS use the game's motion vectors; turn this on if those look wrong in a game. " +
                "Launchpad costs some performance.");
            launchpadRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(0, 4, 0, 0), Tag = "nr:opt:launchpad" };
            var launchpadLabel = new TextBlock
            {
                Text = "iMMERSE Launchpad",
                FontSize = 12,
                Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush),
                VerticalAlignment = VerticalAlignment.Center,
            };
            ToolTipService.SetToolTip(launchpadLabel, launchpadTip);
            var launchpadToggle = new ToggleSwitch
            {
                IsOn = launchpadPref,
                OnContent = L("On"), OffContent = L("Off"),
                VerticalAlignment = VerticalAlignment.Center,
                MinWidth = 0,
            };
            ToolTipService.SetToolTip(launchpadToggle, launchpadTip);
            var launchpadStatus = new TextBlock
            {
                Text = "",
                FontSize = 11,
                Foreground = UIFactory.GetBrush("#5ECB7D"),
                VerticalAlignment = VerticalAlignment.Center,
            };
            // Saves the choice; while Uplift is installed it's applied straight away
            launchpadToggle.Toggled += (s, ev) => UIFactory.Safe(async () => {
                bool on = launchpadToggle.IsOn;
                if (on == launchpadPref) return;
                launchpadPref = on;
                _window.ViewModel.SetUpliftLaunchpad(gameName, on, store);
                try
                {
                    if (!await Task.Run(() => UpliftService.IsRhiInstalled(installPath))) return; // applied at install
                    launchpadToggle.IsEnabled = false;
                    launchpadStatus.Text = on ? L("Installing...") : L("Removing...");
                    if (on && !UpliftService.LaunchpadStaged)
                        await _shaderPackService.EnsurePacksAsync(new[] { UpliftService.LaunchpadPackId });
                    bool ok = (!on || UpliftService.LaunchpadStaged)
                              && await Task.Run(() => upliftSvc.SetLaunchpad(installPath, on));
                    if (ok) await _window.ViewModel.DeployShadersForCardAsync(gameName);
                    else CrashReporter.Log($"[NeuralRendering.LaunchpadToggle] Launchpad {(on ? "on" : "off")} failed for '{gameName}'");
                    launchpadStatus.Text = ok ? "" : L("Failed");
                    RefreshStatus();
                }
                catch (Exception ex)
                {
                    CrashReporter.Log($"[NeuralRendering.LaunchpadToggle] Unhandled error — {ex.Message}");
                    launchpadStatus.Text = L("Failed");
                }
                finally { launchpadToggle.IsEnabled = true; }
            });
            launchpadRow.Children.Add(launchpadLabel);
            launchpadRow.Children.Add(launchpadToggle);
            launchpadRow.Children.Add(launchpadStatus);

            launchpadRow.Visibility = upliftSelectedAtBuild ? Visibility.Visible : Visibility.Collapsed;
            nrBody.Children.Add(launchpadRow);
        }

        // Note shown when ShortFuse method is selected — cost scaler is now built into 310.8.2
        if (effectiveMethod == NrMethodShortFuse)
        {
            // ── ZZZ Mode toggle — appended to the same row as Cost Scaler ────
            bool sfZzzPref = _window.ViewModel.GetSfZzzMode(gameName, store);
            costScalerRow.Children.Add(new Border { Width = 1, Background = UIFactory.Brush(ResourceKeys.BorderDefaultBrush), VerticalAlignment = VerticalAlignment.Stretch, Margin = new Thickness(4, 0, 4, 0) });
            string zzzTip = L(
                "When On, the ShortFuse addon is deployed as zzz_renodx-dlss.addon64 so it loads last in the ReShade addon order. " +
                "Required for some games where other addons must initialise before the DLSS Tool.");
            var zzzLabel = new TextBlock
            {
                Text = L("ZZZ Load Order"),
                FontSize = 12,
                Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush),
                VerticalAlignment = VerticalAlignment.Center,
            };
            ToolTipService.SetToolTip(zzzLabel, zzzTip);
            costScalerRow.Children.Add(zzzLabel);
            var zzzToggle = new ToggleSwitch
            {
                IsOn = sfZzzPref,
                OnContent = L("On"), OffContent = L("Off"),
                VerticalAlignment = VerticalAlignment.Center,
                MinWidth = 0,
            };
            ToolTipService.SetToolTip(zzzToggle, zzzTip);
            zzzToggle.Toggled += (s, ev) =>
            {
                bool newVal = zzzToggle.IsOn;
                _window.ViewModel.SetSfZzzMode(gameName, newVal, store);

                // If SF is already installed, rename the file on disk immediately
                var deployDir = ModInstallService.GetAddonDeployPath(installPath);
                var normalPath = System.IO.Path.Combine(deployDir, "renodx-dlss.addon64");
                var zzzPath    = System.IO.Path.Combine(deployDir, Renodx5AddonService.SfZzzDeployFileName);
                try
                {
                    if (newVal && File.Exists(normalPath) && !File.Exists(zzzPath))
                    {
                        File.Move(normalPath, zzzPath);
                        CrashReporter.Log($"[NeuralRendering.ZzzToggle] Renamed → {Renodx5AddonService.SfZzzDeployFileName} for '{gameName}'");
                    }
                    else if (!newVal && File.Exists(zzzPath) && !File.Exists(normalPath))
                    {
                        File.Move(zzzPath, normalPath);
                        CrashReporter.Log($"[NeuralRendering.ZzzToggle] Renamed → renodx-dlss.addon64 for '{gameName}'");
                    }
                }
                catch (Exception ex) { CrashReporter.Log($"[NeuralRendering.ZzzToggle] Rename failed — {ex.Message}"); }
            };
            costScalerRow.Children.Add(zzzToggle);

            nrBody.Children.Add(new TextBlock
            {
                Text = L("Cost Scaler is built into the ShortFuse addon — this toggle is no longer required but remains available if you prefer the standalone version."),
                FontSize = 10,
                Foreground = UIFactory.Brush(ResourceKeys.TextTertiaryBrush),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 0),
                Opacity = 0.8,
                Tag = "nr:opt:note",
            });
        }

        // ── How to use links ──────────────────────────────────────────────────
        var linksRow = new Controls.WrapPanel { HorizontalSpacing = 14, VerticalSpacing = 4, Margin = new Thickness(0, 4, 0, 0), Tag = "nr:links" };
        HyperlinkButton MakeLink(string text, string url) => new HyperlinkButton
        {
            Content = text,
            NavigateUri = DiscordLinkHelper.LinkTarget(url),
            FontSize = 10,
            Foreground = UIFactory.Brush(ResourceKeys.TextTertiaryBrush),
            Padding = new Thickness(0),
        };
        linksRow.Children.Add(MakeLink("DLSS5 Tool →",     "https://discord.com/channels/1408098019194310818/1543802634991968366"));
        if (showBridge)
            linksRow.Children.Add(MakeLink("DX11 Bridge →", "https://github.com/NIGos/dlss5-bridge"));
        linksRow.Children.Add(MakeLink("ShortFuse →",      "https://discord.com/channels/1408098019194310818/1543975158937821315"));
        linksRow.Children.Add(MakeLink("Feeder →",         "https://github.com/jlrouzies-fr/DLSS5-Feeder"));
        linksRow.Children.Add(MakeLink("GITC Uplift →",    Services.UpliftService.ReleasesPage));
        linksRow.Children.Add(MakeLink("NR Nexus →",       Services.NrNexusService.ReleasesPage));
        linksRow.Children.Add(MakeLink("Neural Sliders →", Services.NeuralSlidersService.ReleasesPage));
        nrBody.Children.Add(linksRow);
        // Tabs (mockup A): method cards + a Setup card, from the same controls
        if (Layout.IsTabs) Layout.ArrangeNeuralRendering(nrBody);
        _window.ViewModel.SetLastUiAction($"NeuralRenderingSectionWithData:Done({card.GameName})");
    }
}
