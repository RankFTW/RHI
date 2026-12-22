// DetailPanelBuilder.Extras.AsiLoaders.cs — Extras section: Ultimate ASI Loader and RTX Encore rows with their DLL pickers.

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
    private void BuildUalRow(GameCardViewModel card, StackPanel body)
    {
        _window.ViewModel.SetLastUiAction($"BuildUalRow({card.GameName})");
        var ualSvc    = _window.ViewModel.UalServiceInstance;
        var gameName  = card.GameName;
        var store     = card.Source ?? "";
        var installPath = card.InstallPath ?? "";

        // Detect current install state
        var ualRecord   = string.IsNullOrEmpty(installPath) ? null
            : _auxInstallService.FindRecord(gameName, installPath, UltimateAsiLoaderService.AddonType);
        bool isInstalled = ualRecord != null;
        string? installedAs = ualRecord?.InstalledAs;

        // Consistency guard: if the dict says installed but FindRecord finds no record,
        // the aux record was lost (e.g. Game Pass path version change). Clear the stale dict entry
        // so the collapsed header doesn't show "ASI Loader winmm.dll" when nothing is actually installed.
        // Not while an install folder move is waiting: the record still points at the old folder.
        if (!isInstalled && !string.IsNullOrEmpty(_window.ViewModel.GetUalInstalledAs(gameName, store))
            && !_window.ViewModel.IsFolderMigrationPending(card))
        {
            CrashReporter.Log($"[BuildUalRow] Clearing stale UalInstalledAs entry for '{gameName}' — dict said installed but no aux record found");
            _window.ViewModel.SetUalInstalledAs(gameName, null, store);
        }
        else if (isInstalled && string.IsNullOrEmpty(_window.ViewModel.GetUalInstalledAs(gameName, store)) && !string.IsNullOrEmpty(installedAs))
        {
            // The other way round: a record without the saved name (a loader adopted by an older version). Fill it in, so
            // everything that reads the name (summaries, Tune, Copy Report) sees it installed.
            CrashReporter.Log($"[BuildUalRow] Restoring missing UalInstalledAs entry for '{gameName}' = {installedAs}");
            _window.ViewModel.SetUalInstalledAs(gameName, installedAs, store);
        }

        // Status text
        string statusText;
        string statusColor;
        if (isInstalled)
        {
            var staged = card.Is32Bit ? ualSvc.StagedVersion32 : ualSvc.StagedVersion64;
            statusText  = staged ?? L("Installed");
            statusColor = "#5ECB7D";
        }
        else
        {
            statusText  = L("Ready");
            statusColor = "#A0AABB";
        }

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
            Text = "ASI Loader",
            FontSize = 12,
            Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush),
            VerticalAlignment = VerticalAlignment.Center,
        };
        ToolTipService.SetToolTip(label, L("Ultimate ASI Loader — proxy DLL that loads .asi plugins into game processes."));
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
            ToolTipService.SetToolTip(statusBlock, L("Installed as: {0}\nClick to open GitHub releases", installedAs));
            statusBlock.PointerPressed += (s, e) =>
                _ = Windows.System.Launcher.LaunchUriAsync(new Uri("https://github.com/ThirteenAG/Ultimate-ASI-Loader/releases"));
            AttachLinkCursor(statusBlock);
        }
        Grid.SetColumn(statusBlock, 1);
        row.Children.Add(statusBlock);

        // Col 2 — Info button (matches Components style)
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
        ToolTipService.SetToolTip(infoBtn, L("Open Ultimate ASI Loader GitHub releases page"));
        infoBtn.Click += (s, e) =>
            _ = Windows.System.Launcher.LaunchUriAsync(new Uri("https://github.com/ThirteenAG/Ultimate-ASI-Loader/releases"));
        Grid.SetColumn(infoBtn, 2);
        row.Children.Add(infoBtn);

        // Col 3 — Install button
        var installBtn = new Button
        {
            Content = isInstalled ? "↺  " + L("Reinstall") + " ASI Loader" : "⬇  " + L("Install") + " ASI Loader",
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
        };
        ToolTipService.SetToolTip(installBtn, isInstalled
            ? L("Reinstall Ultimate ASI Loader (currently '{0}')", installedAs)
            : L("Install Ultimate ASI Loader — choose which DLL name to use"));
        installBtn.Click += (s, e) => UIFactory.Safe(async () => {
            if (string.IsNullOrEmpty(installPath)) return;
            var chosen = await ShowUalDllPickerAsync(card, ualRecord?.InstalledAs);
            if (chosen == null) return;

            await InstallUalCoreAsync(card, chosen, ualRecord?.InstalledAs, installBtn);
        });
        Grid.SetColumn(installBtn, 3);
        row.Children.Add(installBtn);

        // Col 4 — Cog (empty for now, matches Components cog size/position)
        var cogBtn = CogDialog.MakeCogButton(L("ASI Loader settings"));
        cogBtn.Tag = card;
        cogBtn.Click += async (s, e) =>
        {
            try
            {
                var cog = new CogDialog("ASI Loader", _window.Content.XamlRoot);
                cog.AddEmpty();
                AddHideExtraSection(cog, ExtraIds.AsiLoader);
                await cog.ShowAsync();
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[DetailPanelBuilder.BuildUalRow] Settings dialog failed — {ex.Message}");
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
        ToolTipService.SetToolTip(removeBtn, L("Remove Ultimate ASI Loader from this game"));
        removeBtn.Click += (s, e) =>
        {
            if (string.IsNullOrEmpty(installPath)) return;
            UninstallUalCore(card, ualRecord?.InstalledAs);
        };
        Grid.SetColumn(removeBtn, 5);
        row.Children.Add(removeBtn);

        body.Children.Add(row);
    }

    /// <summary>
    /// The ASI Loader install button's work after the name is chosen (shared with Tune presets).
    /// <paramref name="installBtn"/> is the row's button (null from Tune). Returns null on success, else an error.
    /// </summary>
    private async Task<string?> InstallUalCoreAsync(GameCardViewModel card, string chosen, string? previousName, Button? installBtn)
    {
        var ualSvc   = _window.ViewModel.UalServiceInstance;
        var gameName = card.GameName;
        var store    = card.Source ?? "";
        if (installBtn != null)
        {
            installBtn.IsEnabled = false;
            installBtn.Content = L("Installing...");
        }
        try
        {
            var (success, hookedOriginal) = await ualSvc.InstallAsync(card, chosen);
            if (success)
            {
                _window.ViewModel.SetUalInstalledAs(gameName, chosen, store);
                // Moving to a new name put the old name's XHooked.dll back; an extra there follows it
                if (!string.IsNullOrEmpty(previousName) && !previousName.Equals(chosen, StringComparison.OrdinalIgnoreCase))
                    _window.ViewModel.OnUalReleasedName(card, previousName);
                if (hookedOriginal != null)
                {
                    var chainedExtra = _window.ViewModel.OnUalChainedFile(card, chosen, hookedOriginal);
                    _ = DialogService.ShowSafeAsync(new ContentDialog
                    {
                        Title = chainedExtra != null ? L("Extra renamed") : L("Original DLL chained"),
                        Content = chainedExtra != null
                            ? L("{0} was renamed to '{1}' so ASI Loader loads it. It keeps working alongside ASI Loader.", chainedExtra, hookedOriginal)
                            : L("The existing '{0}' was renamed to '{1}' so ASI Loader can chain-load it automatically.", chosen, hookedOriginal),
                        CloseButtonText = L("OK"),
                        XamlRoot = _window.Content.XamlRoot,
                    });
                }
                RequestExtrasRebuild(card);
                return null;
            }
            if (installBtn != null) installBtn.Content = "❌ " + L("Install failed");
            return L("ASI Loader couldn't be installed. See the log for details.");
        }
        finally { if (installBtn != null) installBtn.IsEnabled = true; }
    }

    /// <summary>The ASI Loader remove button's work (shared with Tune presets).</summary>
    private void UninstallUalCore(GameCardViewModel card, string? recordName)
    {
        var gameName = card.GameName;
        var store    = card.Source ?? "";
        var removedName = recordName ?? _window.ViewModel.GetUalInstalledAs(gameName, store);
        _window.ViewModel.UalServiceInstance.Uninstall(card);
        _window.ViewModel.SetUalInstalledAs(gameName, null, store);
        _window.ViewModel.OnUalReleasedName(card, removedName);
        RequestExtrasRebuild(card);
    }

    private async Task<string?> ShowUalDllPickerAsync(GameCardViewModel card, string? currentDllName)
    {
        if (string.IsNullOrEmpty(card.InstallPath)) return null;

        var names = card.Is32Bit
            ? UltimateAsiLoaderService.Win32Names
            : UltimateAsiLoaderService.Win64Names;

        // Collect files already in the game folder
        var existingFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (Directory.Exists(card.InstallPath))
                foreach (var f in Directory.GetFiles(card.InstallPath, "*.dll"))
                    existingFiles.Add(Path.GetFileName(f));
        }
        catch (Exception ex) { CrashReporter.Log($"[DetailPanelBuilder.ShowUalDllPickerAsync] Failed to list DLLs in '{card.InstallPath}' — {ex.Message}"); }

        // RHI-managed filenames to flag as conflict (ReShade, OptiScaler, DC, RE Framework, DXVK, dgVoodoo2)
        var rhiOwned = new HashSet<string>(UltimateAsiLoaderService.FixedRhiDllOwners(card).Keys, StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrEmpty(currentDllName)) rhiOwned.Remove(currentDllName);
        // Names another mod needs that RHI can't see (Cyberpunk 2077: CET / RED4ext through MO2)
        var reserved = ReservedDllNames.For(card.GameName);

        string? chosen = null;

        var listPanel = new StackPanel { Spacing = 4 };
        var scrollViewer = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            MaxHeight = 420,
            Content = listPanel,
        };

        foreach (var name in names)
        {
            string? reservedFor = reserved.TryGetValue(name, out var rf) ? rf : null;
            bool isRecommended = reservedFor == null && UltimateAsiLoaderService.RecommendedNames.Contains(name, StringComparer.OrdinalIgnoreCase);
            bool isRhiConflict = UltimateAsiLoaderService.RhiConflictNames.Contains(name, StringComparer.OrdinalIgnoreCase);
            bool isTaken       = existingFiles.Contains(name) && !rhiOwned.Contains(name) && name != currentDllName;
            bool isRhiOwned    = rhiOwned.Contains(name) || reservedFor != null;
            bool isCurrent     = string.Equals(name, currentDllName, StringComparison.OrdinalIgnoreCase);

            var btn = new Button
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(10, 6, 10, 6),
                CornerRadius = new CornerRadius(6),
                BorderThickness = new Thickness(1),
                IsEnabled = !isRhiOwned,
                Opacity = isRhiOwned ? 0.4 : 1.0,
            };

            // Styling
            if (isCurrent)
            {
                btn.Background   = UIFactory.Brush(ResourceKeys.AccentBlueBgBrush);
                btn.BorderBrush  = UIFactory.Brush(ResourceKeys.AccentBlueBorderBrush);
            }
            else
            {
                btn.Background  = UIFactory.Brush(ResourceKeys.SurfaceOverlayBrush);
                btn.BorderBrush = UIFactory.Brush(ResourceKeys.BorderDefaultBrush);
            }

            // Content: name + badges
            var contentRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            contentRow.Children.Add(new TextBlock
            {
                Text = name,
                FontSize = 12,
                Foreground = isTaken || isRhiOwned
                    ? UIFactory.Brush(ResourceKeys.TextTertiaryBrush)
                    : UIFactory.Brush(ResourceKeys.TextPrimaryBrush),
                VerticalAlignment = VerticalAlignment.Center,
            });

            if (isRecommended)
                contentRow.Children.Add(MakeBadge(L("Recommended"), "#1A3A20", "#6AE87A", "#2A5A30"));
            if (isTaken)
                contentRow.Children.Add(MakeBadge(L("In use"), "#2A1818", "#CC6666", "#5A2828"));
            if (reservedFor != null)
                contentRow.Children.Add(MakeBadge(L("Kept for {0}", reservedFor), "#2A1818", "#CC6666", "#5A2828"));
            else if (isRhiOwned)
                contentRow.Children.Add(MakeBadge(L("Used by RHI"), "#2A1818", "#CC6666", "#5A2828"));
            if (isRhiConflict && !isRhiOwned)
                contentRow.Children.Add(MakeBadge(L("May conflict with ReShade/OS"), "#2A1A10", "#CC9955", "#5A3A18"));
            if (isCurrent)
                contentRow.Children.Add(MakeBadge(L("Current"), "#182840", "#7AACDD", "#2A4468"));

            btn.Content = contentRow;

            // Tooltip for taken files
            if (isTaken)
                ToolTipService.SetToolTip(btn, L("'{0}' already exists in the game folder. Selecting it will rename the existing file to '{1}Hooked.dll' so ASI Loader can chain-load it.", name, Path.GetFileNameWithoutExtension(name)));
            else if (reservedFor != null)
                ToolTipService.SetToolTip(btn, ReservedDllNames.Explain(card.GameName, name) + " " + L("Choose a different name."));
            else if (isRhiOwned)
                ToolTipService.SetToolTip(btn, L("This filename is already used by an RHI-managed component (ReShade, OptiScaler, or DC). Choose a different name."));

            btn.Tag = name;
            btn.Click += (s, ev) =>
            {
                chosen = (s as Button)?.Tag as string;
                // Close the dialog by finding and closing it
                if (s is FrameworkElement fe)
                {
                    var dialog = FindParentContentDialog(fe);
                    dialog?.Hide();
                }
            };

            listPanel.Children.Add(btn);
        }

        var dialog = new ContentDialog
        {
            Title = L("Choose ASI Loader DLL name"),
            Content = new StackPanel
            {
                Spacing = 8,
                Children =
                {
                    new TextBlock
                    {
                        Text = L("Select the filename for ASI Loader. Most games work with version.dll or winmm.dll."),
                        FontSize = 11,
                        Foreground = UIFactory.Brush(ResourceKeys.TextTertiaryBrush),
                        TextWrapping = TextWrapping.Wrap,
                    },
                    scrollViewer,
                }
            },
            CloseButtonText = L("Cancel"),
            XamlRoot = _window.Content.XamlRoot,
        };

        await DialogService.ShowSafeAsync(dialog);
        return chosen;
    }

    // ── RTX Encore ────────────────────────────────────────────────────────────

    private void BuildRtxEncoreRow(GameCardViewModel card, StackPanel body)
    {
        _window.ViewModel.SetLastUiAction($"BuildRtxEncoreRow({card.GameName})");
        var svc         = App.Services.GetRequiredService<RtxEncoreService>();
        var gameName    = card.GameName;
        var store       = card.Source ?? "";
        var installPath = card.InstallPath ?? "";

        var currentDllName = _window.ViewModel.GetRtxEncoreInstalledAs(gameName, store);
        bool isInstalled   = svc.IsInstalledIn(installPath, currentDllName);
        bool nrDeployed    = _window.ViewModel.GetRtxEncoreNrDllDeployed(gameName, store);

        string statusText  = isInstalled ? (svc.StagedVersion ?? L("Installed")) : L("Ready");
        string statusColor = isInstalled ? "#5ECB7D" : "#A0AABB";

        _window.ViewModel.SetLastUiAction($"BuildRtxEncoreRow:BuildGrid({card.GameName})");

        var row = new Grid { ColumnSpacing = 8 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(PanelColW(1, 0, 350, _window.ExtrasContainer.ActualWidth)) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });

        var label = new TextBlock { Text = "RTX Encore", FontSize = 12, Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush), VerticalAlignment = VerticalAlignment.Center };
        ToolTipService.SetToolTip(label, L("RTX Encore — frame generation (2x to 6x), Smooth Motion and Neural Rendering for RTX 20, 30 and 40, in games with or without DLSS.") + "\n"
            + L("GPU") + ": " + L("RTX 30 and 40 (RTX 20 experimental). In games without DLSS: RTX 20 to 50 (tested on RTX 4090 only).") + "\n"
            + L("Game") + ": " + L("works with or without DLSS. In games without DLSS, RHI installs the NVIDIA files it needs; turn the features on in its settings or in-game menu (Insert).") + "\n"
            + L("API") + ": " + L("DirectX 11, 12 and Vulkan. No ReShade needed."));
        Grid.SetColumn(label, 0); row.Children.Add(label);

        var statusBlock = new TextBlock { Text = statusText, FontSize = 12, Foreground = UIFactory.GetBrush(statusColor), VerticalAlignment = VerticalAlignment.Center, HorizontalTextAlignment = Microsoft.UI.Xaml.TextAlignment.Center, TextDecorations = isInstalled ? Windows.UI.Text.TextDecorations.Underline : Windows.UI.Text.TextDecorations.None };
        if (isInstalled) { ToolTipService.SetToolTip(statusBlock, L("Installed as: {0}\nClick to open GitHub releases", currentDllName)); statusBlock.PointerPressed += (s, e) => _ = Windows.System.Launcher.LaunchUriAsync(new Uri(RtxEncoreService.RepoUrl + "/releases")); AttachLinkCursor(statusBlock); }
        Grid.SetColumn(statusBlock, 1); row.Children.Add(statusBlock);

        var infoBtn = new Button { Content = L("Info"), FontSize = 11, Padding = new Thickness(6, 2, 6, 2), Width = 36, Height = 32, Background = UIFactory.Brush(ResourceKeys.AccentBlueBgBrush), Foreground = UIFactory.Brush(ResourceKeys.AccentBlueBrush), BorderBrush = UIFactory.Brush(ResourceKeys.AccentBlueBorderBrush), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8) };
        ToolTipService.SetToolTip(infoBtn, L("Open RTX Encore GitHub page"));
        infoBtn.Click += (s, e) => _ = Windows.System.Launcher.LaunchUriAsync(new Uri(RtxEncoreService.RepoUrl));
        Grid.SetColumn(infoBtn, 2); row.Children.Add(infoBtn);

        string installBtnLabel = isInstalled ? "↺  " + L("Reinstall") + " RTX Encore" : "⬇  " + L("Install") + " RTX Encore";
        var installBtn = new Button { Content = installBtnLabel, FontSize = 12, Height = 32, HorizontalAlignment = HorizontalAlignment.Stretch, CornerRadius = new CornerRadius(8), Background = isInstalled ? UIFactory.GetBrush("#182840") : UIFactory.Brush(ResourceKeys.AccentBlueBgBrush), Foreground = isInstalled ? UIFactory.GetBrush("#7AACDD") : UIFactory.Brush(ResourceKeys.AccentBlueBrush), BorderBrush = isInstalled ? UIFactory.GetBrush("#2A4468") : UIFactory.Brush(ResourceKeys.AccentBlueBorderBrush), BorderThickness = new Thickness(1) };
        ToolTipService.SetToolTip(installBtn, isInstalled ? L("Reinstall RTX Encore (currently '{0}')", currentDllName) : L("Install RTX Encore — choose which DLL name to use"));
        if (ExtraBlocker(card, ExtraKind.RtxEncore) is { } encoreBlocker)
            ApplyExtraBlock(installBtn, label, ExtraKind.RtxEncore, encoreBlocker);
        installBtn.Click += (s, e) => UIFactory.Safe(async () => {
            if (string.IsNullOrEmpty(installPath)) return;
            var st = _window.ViewModel.Settings;
            if (!isInstalled && !await ShowClosedSourceNoticeAsync("RTX Encore", "SilyNoMeta",
                    () => st.RtxEncoreClosedSourceDismissed, () => st.RtxEncoreClosedSourceDismissed = true, installBtn.XamlRoot ?? _window.Content.XamlRoot))
                return;
            var chosen = await ShowRtxEncoreDllPickerAsync(card, currentDllName);
            if (chosen == null) return;
            await InstallRtxEncoreCoreAsync(card, chosen, currentDllName, installBtn, installBtn.XamlRoot);
        });
        Grid.SetColumn(installBtn, 3); row.Children.Add(installBtn);

        var cogBtn = CogDialog.MakeCogButton(L("RTX Encore settings"));
        cogBtn.Click += async (s, e) =>
        {
            try { await ShowRtxEncoreSettingsAsync(card, svc, installPath, isInstalled, nrDeployed); }
            catch (Exception ex) { CrashReporter.Log($"[DetailPanelBuilder.BuildRtxEncoreRow] Settings dialog failed — {ex.Message}"); }
        };
        Grid.SetColumn(cogBtn, 4); row.Children.Add(cogBtn);

        var removeBtn2 = new Button { Width = 36, Height = 32, Padding = new Thickness(0), Background = UIFactory.Brush(ResourceKeys.AccentRedBgBrush), Foreground = UIFactory.Brush(ResourceKeys.AccentRedBrush), BorderBrush = UIFactory.Brush(ResourceKeys.AccentPurpleBorderBrush), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Content = new TextBlock { Text = "✕", FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, Foreground = UIFactory.Brush(ResourceKeys.AccentRedBrush) }, Opacity = isInstalled ? 1.0 : 0, IsHitTestVisible = isInstalled };
        ToolTipService.SetToolTip(removeBtn2, L("Remove RTX Encore from this game"));
        removeBtn2.Click += (s, e) =>
        {
            if (string.IsNullOrEmpty(installPath) || string.IsNullOrEmpty(currentDllName)) return;
            if (UninstallRtxEncoreCore(card, currentDllName, nrDeployed) is { } error)
                _window.ShowStatusBarMessage(error, TimeSpan.FromSeconds(8));
        };
        Grid.SetColumn(removeBtn2, 5); row.Children.Add(removeBtn2);

        body.Children.Add(row);
        _window.ViewModel.SetLastUiAction($"BuildRtxEncoreRow:Done({card.GameName})");
    }

    /// <summary>
    /// The RTX Encore install button's work after the closed-source notice and the name pick (shared with Tune presets).
    /// <paramref name="installBtn"/> is the row's button (null from Tune). Returns null on success, else an error.
    /// </summary>
    private async Task<string?> InstallRtxEncoreCoreAsync(GameCardViewModel card, string chosen, string? currentDllName,
        Button? installBtn, XamlRoot? xamlRoot)
    {
        var svc         = App.Services.GetRequiredService<RtxEncoreService>();
        var gameName    = card.GameName;
        var store       = card.Source ?? "";
        var installPath = card.InstallPath ?? "";
        void Show(string text) { if (installBtn != null) installBtn.Content = text; }
        void Failed() { if (installBtn != null) { installBtn.Content = L("Install failed"); installBtn.IsEnabled = true; } }

        // Moving to another name: with the game running the old DLL can't be removed and both would load
        if (!string.IsNullOrEmpty(currentDllName) && !currentDllName.Equals(chosen, StringComparison.OrdinalIgnoreCase)
            && InstallFolderMover.IsLocked(svc.ResolveInstalledPath(installPath, currentDllName)))
        {
            if (installBtn != null) _window.ShowStatusBarMessage(BfiGameRunningText, TimeSpan.FromSeconds(8));
            return BfiGameRunningText;
        }

        if (installBtn != null) installBtn.IsEnabled = false;
        Show(L("Installing..."));
        try
        {
            var oldModDir = string.IsNullOrEmpty(currentDllName) ? null : svc.ModDir(installPath, currentDllName);
            bool ok = await svc.InstallAsync(installPath, chosen, currentDllName);
            if (!ok) { Failed(); return L("RTX Encore couldn't be installed. See the log for details."); }

            _window.ViewModel.SetRtxEncoreInstalledAs(gameName, chosen, store);

            // If the user had NR DLL deployment enabled in the cog, deploy it now
            if (_window.ViewModel.GetRtxEncoreNrDllDeployed(gameName, store))
            {
                var dlssS = App.Services.GetRequiredService<IDlssStreamlineService>();
                if (await svc.EnsureNrDllCachedAsync(dlssS) != null)
                {
                    // A game with no DLSS of its own may be in the scan skip cache: un-skip it so the NR DLL shows
                    if (await Task.Run(() => svc.DeployNrDll(installPath, chosen)))
                        dlssS.RecordDlssFound(gameName);
                }
                else
                    CrashReporter.Log($"[RtxEncoreInstall] NR DLL {RtxEncoreService.NrRequiredVer} not available — skipping NR deploy");
            }

            // Intel XeSS SDK files for the XeSS upscaler and XeFG engine: the game's own copies are
            // replaced in place (or kept, per the game's ⚙ choice), the rest go in RTX Encore's runtime folder.
            // Not fatal: everything else works without them.
            var mfgSvc = App.Services.GetRequiredService<Rtx40MfgService>();
            var newModDir = svc.ModDir(installPath, chosen);
            bool keepGameIntel = _window.ViewModel.GetRtxEncoreKeepGameIntel(gameName, store);
            Show(mfgSvc.IsEncoreIntelStagingReady ? L("Installing XeSS files...") : L("Downloading XeSS files..."));
            bool staged = await mfgSvc.EnsureEncoreIntelStagingAsync();
            Show(L("Installing XeSS files..."));
            bool xessOk = staged && await Task.Run(() =>
            {
                if (oldModDir != null && !string.Equals(oldModDir, newModDir, StringComparison.OrdinalIgnoreCase))
                    mfgSvc.RemoveEncoreIntelFiles(installPath, oldModDir); // moved between the game folder and plugins\
                return mfgSvc.DeployEncoreIntelFiles(installPath, newModDir, keepGameIntel);
            });
            if (!xessOk)
                CrashReporter.Log($"[RtxEncoreInstall] XeSS files not deployed for '{installPath}' (download failed or folder not writable)");

            // NVIDIA files for games without DLSS (DLSS upscaling + frame generation), only where the game has
            // none of its own; never over an existing file. Not fatal. Deliberately no RecordDlssFound: these
            // are RTX Encore's pinned builds, hidden from DLSS detection so swaps / auto-update never touch them.
            Show(L("Installing NVIDIA files..."));
            var noDlss = await Task.Run(() => svc.DeployNoDlssRuntimesAsync(installPath, card.Is32Bit, card.IsOsInstalled,
                App.Services.GetRequiredService<IDlssStreamlineService>()));
            CrashReporter.Log($"[RtxEncoreInstall] NVIDIA files for games without DLSS in '{installPath}': upscaling {(noDlss.Upscaling.Installed ? "installed" : noDlss.Upscaling.Reason)}, frame generation {(noDlss.FrameGeneration.Installed ? "installed" : noDlss.FrameGeneration.Reason)}");

            RequestExtrasRebuild(card);

            // DLSS-FG with ReShade as dxgi.dll crashes the game at startup (RTX Encore #133): warn, don't block
            if (noDlss.FrameGeneration.Installed && IsReShadeDxgi(card))
                await ShowEncoreDlssFgReShadeWarningAsync(xamlRoot);
            return null;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[BuildRtxEncoreRow] Install failed — {ex.Message}");
            Failed();
            return L("RTX Encore couldn't be installed: {0}", ex.Message);
        }
    }

    /// <summary>The RTX Encore remove button's work (shared with Tune presets). Returns null, or why it wasn't removed.</summary>
    private string? UninstallRtxEncoreCore(GameCardViewModel card, string currentDllName, bool nrDeployed)
    {
        var svc         = App.Services.GetRequiredService<RtxEncoreService>();
        var gameName    = card.GameName;
        var store       = card.Source ?? "";
        var installPath = card.InstallPath ?? "";
        var modDir = svc.ModDir(installPath, currentDllName); // before the DLL is gone
        if (!svc.Uninstall(installPath, currentDllName, removeNrDll: nrDeployed)) return BfiGameRunningText;
        var mfgSvc = App.Services.GetRequiredService<Rtx40MfgService>();
        _ = Task.Run(() => mfgSvc.RemoveEncoreIntelFiles(installPath, modDir));
        _ = Task.Run(() => svc.RemoveNoDlssRuntimes(installPath));
        _window.ViewModel.SetRtxEncoreInstalledAs(gameName, null, store);
        if (nrDeployed) _window.ViewModel.SetRtxEncoreNrDllDeployed(gameName, false, store);
        RequestExtrasRebuild(card);
        return null;
    }

    private async Task<string?> ShowRtxEncoreDllPickerAsync(GameCardViewModel card, string? currentDllName)
    {
        if (string.IsNullOrEmpty(card.InstallPath)) return null;
        // Bink names already keep the game's own Bink DLL as <name>Hooked.dll, so they get no hooked option
        // The manifest can recommend another name per game (Euro Truck Simulator 2 needs winmm.dll); it's listed first
        var preferred = _window.ViewModel.GetRtxEncoreRecommendedDll(card.GameName);
        var options = GetExtraDllOptions(card, RtxEncoreService.KnownProxyNames, currentDllName,
            noHooked: n => n.StartsWith("bink", StringComparison.OrdinalIgnoreCase), preferred: preferred)
            .OrderBy(o => o.IsRecommended ? 0 : 1).ToList();
        var rhiConflicts = options.Where(o => o.BlockedBy != null)
            .ToDictionary(o => o.Name, o => o.BlockedBy!, StringComparer.OrdinalIgnoreCase);

        var onDiskConflicts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (Directory.Exists(card.InstallPath))
        {
            foreach (var name in RtxEncoreService.KnownProxyNames)
            {
                if (rhiConflicts.ContainsKey(name)) continue;
                if (string.Equals(name, currentDllName, StringComparison.OrdinalIgnoreCase)) continue;
                var diskPath = name.EndsWith(".asi", StringComparison.OrdinalIgnoreCase)
                    ? System.IO.Path.Combine(card.InstallPath, "plugins", name)
                    : System.IO.Path.Combine(card.InstallPath, name);
                if (File.Exists(diskPath))
                {
                    try { var fvi = System.Diagnostics.FileVersionInfo.GetVersionInfo(diskPath); onDiskConflicts[name] = !string.IsNullOrEmpty(fvi.FileDescription) ? fvi.FileDescription : !string.IsNullOrEmpty(fvi.ProductName) ? fvi.ProductName : L("existing file"); }
                    catch { onDiskConflicts[name] = L("existing file"); }
                }
            }
        }

        string? chosen = null;
        var listPanel = new StackPanel { Spacing = 4 };
        var scrollViewer = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 480, Content = listPanel };

        foreach (var option in options)
        {
            var name           = option.Name;
            bool isRecommended = option.IsRecommended;
            bool isAsi         = name.EndsWith(".asi", StringComparison.OrdinalIgnoreCase);
            bool isCurrent     = option.IsCurrent;
            bool isRhiOwned    = rhiConflicts.ContainsKey(name);
            bool isOnDisk      = onDiskConflicts.ContainsKey(name);
            var btn = new Button { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(10, 6, 10, 6), CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), IsEnabled = !isRhiOwned, Opacity = isRhiOwned ? 0.4 : 1.0, Background = isCurrent ? UIFactory.Brush(ResourceKeys.AccentBlueBgBrush) : UIFactory.Brush(ResourceKeys.SurfaceOverlayBrush), BorderBrush = isCurrent ? UIFactory.Brush(ResourceKeys.AccentBlueBorderBrush) : UIFactory.Brush(ResourceKeys.BorderDefaultBrush) };
            var contentRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            contentRow.Children.Add(new TextBlock { Text = name, FontSize = 12, Foreground = isRhiOwned ? UIFactory.Brush(ResourceKeys.TextTertiaryBrush) : UIFactory.Brush(ResourceKeys.TextPrimaryBrush), VerticalAlignment = VerticalAlignment.Center });
            if (isRecommended) contentRow.Children.Add(MakeBadge(L("Recommended"), "#1A3A20", "#6AE87A", "#2A5A30"));
            if (isAsi)         contentRow.Children.Add(MakeBadge(L("ASI plugin"),  "#1A2A3A", "#7AACDD", "#2A4A6A"));
            AddExtraDllBadges(contentRow, btn, option, "RTX Encore");
            if (!isRhiOwned && isOnDisk) contentRow.Children.Add(MakeBadge(L("On disk: {0}", onDiskConflicts[name]), "#2A1A10", "#CC9955", "#5A3A18"));
            if (isCurrent)     contentRow.Children.Add(MakeBadge(L("Current"), "#182840", "#7AACDD", "#2A4468"));
            btn.Content = contentRow;
            // Blocked names got their tooltip from AddExtraDllBadges
            if (!isRhiOwned && isOnDisk && name.StartsWith("bink", StringComparison.OrdinalIgnoreCase))
                ToolTipService.SetToolTip(btn, L("A '{0}' already exists ({1}). RTX Encore needs it beside it as '{2}Hooked.dll': RHI renames it, and puts it back on uninstall.", name, onDiskConflicts[name], System.IO.Path.GetFileNameWithoutExtension(name)));
            else if (!isRhiOwned && isOnDisk) ToolTipService.SetToolTip(btn, L("A '{0}' already exists ({1}). RHI will back it up and restore it on uninstall.", name, onDiskConflicts[name]));
            btn.Tag = name;
            btn.Click += (s, ev) => { chosen = (s as Button)?.Tag as string; if (s is FrameworkElement fe) FindParentContentDialog(fe)?.Hide(); };
            listPanel.Children.Add(btn);
        }

        var pickerDialog = new ContentDialog
        {
            Title = L("Choose RTX Encore DLL name"),
            Content = new StackPanel { Spacing = 8, Children = { new TextBlock { Text = L("Select the filename for RTX Encore. Names in use by RHI components are disabled. Amber names already have a file on disk — RHI will back it up and restore on uninstall."), FontSize = 11, Foreground = UIFactory.Brush(ResourceKeys.TextTertiaryBrush), TextWrapping = TextWrapping.Wrap }, scrollViewer } },
            CloseButtonText = L("Cancel"), XamlRoot = _window.Content.XamlRoot, RequestedTheme = ElementTheme.Dark,
        };
        await DialogService.ShowSafeAsync(pickerDialog);
        return chosen;
    }
}
