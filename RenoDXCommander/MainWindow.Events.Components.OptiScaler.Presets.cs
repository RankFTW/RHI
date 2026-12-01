// MainWindow.Events.Components.OptiScaler.Presets.cs — Presets panel at the top of the OptiScaler cog:
// ready-made presets (optiscaler_presets.json) as buttons, and the 4 user slots in one dropdown.

using System;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using RenoDXCommander.Controls;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    /// <summary>The user slot last picked in the dropdown, kept while the app runs (the cog reopens after Apply).</summary>
    private static int _osSelectedSlot = -1;

    private static string OsPresetHint => L("Start from a preset, then fine-tune the settings below. Hover a preset for what it does.");

    private FrameworkElement BuildOsPresetsPanel(OsCogContext ctx)
    {
        var card = ctx.Card;
        var panel = new StackPanel { Spacing = 10 };
        // Translucent white rather than the theme's navy card colours: the cog is neutral grey,
        // so this reads as a slightly lighter grey panel on it.
        var border = new Border
        {
            Background = UIFactory.GetBrush(OsPresetPanelBg),
            BorderBrush = UIFactory.GetBrush(OsPresetPanelBorder),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14, 12, 14, 12),
            Margin = new Thickness(0, 2, 0, 6),
            Child = panel,
        };

        var status = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        void ShowStatus(string text, bool ok)
        {
            status.Text = text;
            status.Foreground = UIFactory.Brush(ok ? ResourceKeys.AccentGreenBrush : ResourceKeys.AccentRedBrush);
            status.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        }

        panel.Children.Add(new TextBlock
        {
            Text = L("Presets"),
            FontSize = 14,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = UIFactory.Brush(ResourceKeys.TextPrimaryBrush),
        });

        // ── Ready-made presets ──────────────────────────────────────────────
        // ANR FG is behind the manifest flag "anrFg" (kept where it's already installed)
        bool showAnr = FeatureFlags.AnrFg || AnrFgService.IsInstalledIn(card.InstallPath);
        var manifestPresets = OsPresetService.ManifestPresets
            .Where(p => p.InstallAnrFg != true || showAnr)
            .ToList();
        var active = manifestPresets.FirstOrDefault(p => IsOsPresetActive(card, p));

        var description = MakeOsPresetCaption(active != null
            ? L("In use: {0}. {1}", active.Name, active.Description).TrimEnd()
            : OsPresetHint);
        string restingDescription = description.Text;

        var pills = new WrapPanel { HorizontalSpacing = 6, VerticalSpacing = 6 };
        foreach (var preset in manifestPresets)
        {
            var p = preset;
            bool isActive = ReferenceEquals(p, active);
            var pill = MakeOsPresetPill(p.Name ?? L("Preset"), isActive);
            ToolTipService.SetToolTip(pill, string.IsNullOrEmpty(p.Description) ? L("Apply {0} to this game", p.Name) : p.Description);
            pill.PointerEntered += (_, _) => { if (!string.IsNullOrEmpty(p.Description)) description.Text = $"{p.Name}: {p.Description}"; };
            pill.PointerExited  += (_, _) => description.Text = restingDescription;
            pill.Click += async (_, _) =>
            {
                try
                {
                    // ANR FG is closed source: same notice as RTX Encore before its first install. In the Spotlight panel
                    // and Tabs the cog isn't a dialog, so the notice opens over it and it stays where it is. As a dialog
                    // (Classic+) it has to close first (only one dialog can be open; DialogService waits for that) and
                    // opens again afterwards.
                    var st = ViewModel.Settings;
                    var xamlRoot = pill.XamlRoot ?? Content.XamlRoot;
                    bool cogHidden = false;
                    if (p.InstallUniversalMfg == true)
                    {
                        // The mod's XeFG through OptiScaler: DirectX 12 games with an OptiScaler 10 build only
                        // (Vulkan needs the mod author's own OptiScaler build; stable 0.9 isn't supported by the mod)
                        if (card.RequiresVulkanInstall || card.IsVulkanOnly)
                        {
                            ShowStatus(L("{0} is for DirectX 12 games. In Vulkan games, XeFG through OptiScaler needs the Universal MFG Unlocker author's own OptiScaler build, which RHI doesn't install.", p.Name), false);
                            return;
                        }
                        bool os10 = card.IsOsInstalled
                            ? await System.Threading.Tasks.Task.Run(() => System.IO.Directory.Exists(System.IO.Path.Combine(card.InstallPath ?? "", "OptiScaler")))
                            : OsVariants.IsOs10(ViewModel.GetOsVariant(card.GameName, ctx.Store));
                        if (!os10)
                        {
                            ShowStatus(L("{0} needs OptiScaler nightly, F5 or DLSS NR. Stable OptiScaler (0.9) isn't supported by Universal MFG Unlocker.", p.Name), false);
                            return;
                        }
                        // Anti-cheat warning before a new install of the mod (not when it's already there)
                        var mfgAs = ViewModel.GetRtx40MfgInstalledAs(card.GameName, ctx.Store);
                        bool mfgThere = !string.IsNullOrEmpty(card.InstallPath) && !string.IsNullOrEmpty(mfgAs)
                            && System.IO.File.Exists(System.IO.Path.Combine(card.InstallPath, mfgAs));
                        if (!mfgThere && card.IsDxvkBlacklisted)
                        {
                            if (!ctx.Cog.IsEmbedded)
                            {
                                ctx.Cog.Hide(); // only one dialog can be open
                                cogHidden = true;
                            }
                            bool goOn = await _detailPanelBuilder.ConfirmAntiCheatAsync(card, "Universal MFG Unlocker",
                                DetailPanelBuilder.AntiCheatNoticeKey.UniversalMfg, xamlRoot);
                            if (!goOn)
                            {
                                if (cogHidden) ReopenOsCog(ctx);
                                return;
                            }
                        }
                    }
                    if (p.InstallAnrFg == true && !AnrFgService.IsInstalledIn(card.InstallPath) && !st.AnrFgClosedSourceDismissed)
                    {
                        if (!ctx.Cog.IsEmbedded)
                        {
                            ctx.Cog.Hide();
                            cogHidden = true;
                        }
                        bool go = await DetailPanelBuilder.ShowClosedSourceNoticeAsync("ANR FG", "Apex Compute",
                            () => st.AnrFgClosedSourceDismissed, () => st.AnrFgClosedSourceDismissed = true, xamlRoot,
                            "https://github.com/apex-compute/ANR");
                        if (!go)
                        {
                            if (cogHidden) ReopenOsCog(ctx);
                            return;
                        }
                    }
                    foreach (var b in pills.Children.OfType<Button>()) b.IsEnabled = false;
                    ShowStatus(L("Applying {0}...", p.Name), true);
                    ApplyOsPreset(card, p);
                    if (p.InstallUniversalMfg == true)
                    {
                        ShowStatus(L("Applying {0}: installing Universal MFG Unlocker...", p.Name), true);
                        var error = await ViewModel.EnsureUniversalMfgForPresetAsync(card);
                        RefreshExtrasIfSelected(card);
                        if (error != null)
                        {
                            if (cogHidden)
                            {
                                // The cog closed for the anti-cheat warning: report in a dialog, then open the cog again
                                await DialogService.ShowSafeAsync(new ContentDialog
                                {
                                    Title = L("Universal MFG Unlocker wasn't installed"),
                                    Content = new TextBlock { Text = L("{0} settings applied, but: {1}", p.Name, error), TextWrapping = TextWrapping.Wrap },
                                    CloseButtonText = L("OK"),
                                    XamlRoot = xamlRoot,
                                    RequestedTheme = ElementTheme.Dark,
                                });
                                ReopenOsCog(ctx);
                                return;
                            }
                            ShowStatus(L("{0} settings applied, but: {1}", p.Name, error), false);
                            foreach (var b in pills.Children.OfType<Button>()) b.IsEnabled = true;
                            return;
                        }
                    }
                    if (p.InstallAnrFg == true)
                    {
                        ShowStatus(L("Applying {0}: downloading and installing ANR FG...", p.Name), true);
                        string? error;
                        if (cogHidden)
                        {
                            // The cog closed for the notice: show the download in a progress dialog, errors in a dialog,
                            // then open the cog again
                            var progress = new ContentDialog
                            {
                                Title = L("Installing ANR FG"),
                                Content = new StackPanel
                                {
                                    Spacing = 12,
                                    Children =
                                    {
                                        new TextBlock { Text = L("Applying {0}: downloading and installing ANR FG...", p.Name), TextWrapping = TextWrapping.Wrap },
                                        new ProgressBar { IsIndeterminate = true, Height = 6 },
                                    },
                                },
                                XamlRoot = xamlRoot,
                                RequestedTheme = ElementTheme.Dark,
                            };
                            await using (await DialogService.ShowProgressAsync(progress))
                                error = await ViewModel.EnsureAnrFgForPresetAsync(card);
                            if (error != null)
                                await DialogService.ShowSafeAsync(new ContentDialog
                                {
                                    Title = L("ANR FG wasn't installed"),
                                    Content = new TextBlock { Text = L("{0} settings applied, but: {1}", p.Name, error), TextWrapping = TextWrapping.Wrap },
                                    CloseButtonText = L("OK"),
                                    XamlRoot = xamlRoot,
                                    RequestedTheme = ElementTheme.Dark,
                                });
                            ReopenOsCog(ctx);
                            if (error == null) CrashReporter.Log($"[OsPreset.ApplyManifest] '{p.Name}' applied to '{card.GameName}'");
                            return;
                        }
                        error = await ViewModel.EnsureAnrFgForPresetAsync(card);
                        if (error != null)
                        {
                            ShowStatus(L("{0} settings applied, but: {1}", p.Name, error), false);
                            foreach (var b in pills.Children.OfType<Button>()) b.IsEnabled = true;
                            return;
                        }
                    }
                    CrashReporter.Log($"[OsPreset.ApplyManifest] '{p.Name}' applied to '{card.GameName}'");
                    ReopenOsCog(ctx);
                }
                catch (Exception ex)
                {
                    CrashReporter.Log($"[OsPreset.ApplyManifest] '{p.Name}' — {ex.Message}");
                    ShowStatus(L("Couldn't apply {0}: {1}", p.Name, ex.Message), false);
                    foreach (var b in pills.Children.OfType<Button>()) b.IsEnabled = true;
                }
            };
            pills.Children.Add(pill);
        }
        panel.Children.Add(MakeOsPresetLabel(L("Recommended")));
        panel.Children.Add(pills);
        panel.Children.Add(description);

        panel.Children.Add(new Border { Height = 1, Background = UIFactory.GetBrush(OsPresetPanelBorder) });

        // ── User slots ──────────────────────────────────────────────────────
        panel.Children.Add(MakeOsPresetLabel(L("Your presets (shared by all games)")));
        panel.Children.Add(BuildOsUserSlotsRow(ctx, ShowStatus));
        panel.Children.Add(status);
        return border;
    }

    private Grid BuildOsUserSlotsRow(OsCogContext ctx, Action<string, bool> showStatus)
    {
        var slots = OsPresetService.Load();
        static string SlotLabel(OsPreset? p, int i) =>
            p == null ? L("Slot {0} (empty)", i + 1) : string.IsNullOrWhiteSpace(p.Name) ? L("Slot {0}", i + 1) : p.Name!;

        if (_osSelectedSlot < 0 || _osSelectedSlot > 3)
            _osSelectedSlot = Math.Max(0, Array.FindIndex(slots, s => s != null));

        var combo = CogDialog.MakeCombo(Enumerable.Range(0, 4).Select(i => SlotLabel(slots[i], i)).ToList(), _osSelectedSlot);
        combo.HorizontalAlignment = HorizontalAlignment.Stretch;
        ToolTipService.SetToolTip(combo, L("Your own presets. Pick a slot, then Apply it to this game or save the current settings into it."));

        var applyBtn = CogDialog.StyledButton(L("Apply"), CogButtonKind.Primary, compact: true);
        var saveBtn  = CogDialog.StyledButton(L("Save current"), CogButtonKind.Secondary, compact: true);
        var moreBtn  = CogDialog.StyledButton("...", CogButtonKind.Secondary, compact: true);
        ToolTipService.SetToolTip(moreBtn, L("Rename or clear this slot"));
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(moreBtn, L("Rename or clear this slot"));

        void Refresh()
        {
            int i = Math.Clamp(combo.SelectedIndex, 0, 3);
            bool has = slots[i] != null;
            applyBtn.IsEnabled = has;
            applyBtn.Opacity = has ? 1.0 : CogDialog.DisabledOpacity;
            saveBtn.Content = has ? L("Overwrite") : L("Save current");
            ToolTipService.SetToolTip(applyBtn, has ? L("Apply this preset to this game") : L("This slot is empty. Save the current settings into it first."));
            ToolTipService.SetToolTip(saveBtn, has
                ? L("Replace this slot with the current settings (keeps its name)")
                : L("Save the current settings into this slot"));
        }
        void RelabelSelected()
        {
            int i = combo.SelectedIndex;
            var items = Enumerable.Range(0, 4).Select(n => SlotLabel(slots[n], n)).ToList();
            combo.ItemsSource = items;
            combo.SelectedIndex = i;
        }

        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedIndex >= 0) _osSelectedSlot = combo.SelectedIndex;
            Refresh();
        };

        applyBtn.Click += (_, _) =>
        {
            int i = Math.Clamp(combo.SelectedIndex, 0, 3);
            var p = slots[i];
            if (p == null) return;
            try { ApplyOsPreset(ctx.Card, p); }
            catch (Exception ex)
            {
                CrashReporter.Log($"[OsPreset.Apply] Slot {i + 1} — {ex.Message}");
                showStatus(L("Couldn't apply the preset: {0}", ex.Message), false);
                return;
            }
            ReopenOsCog(ctx);
        };

        saveBtn.Click += (_, _) =>
        {
            int i = Math.Clamp(combo.SelectedIndex, 0, 3);
            try
            {
                slots[i] ??= new OsPreset();
                CaptureOsPreset(ctx, slots[i]!); // keeps the name
                OsPresetService.Save(slots);
                RelabelSelected();
                Refresh();
                showStatus(L("Saved the current settings to {0}.", SlotLabel(slots[i], i)), true);
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[OsPreset.Save] Slot {i + 1} — {ex.Message}");
                showStatus(L("Couldn't save the preset: {0}", ex.Message), false);
            }
        };

        // "..." flyout: rename + clear
        var nameBox = CogDialog.MakeTextBox("", L("Preset name"));
        nameBox.MinWidth = 200;
        var renameBtn = CogDialog.StyledButton(L("Rename"), CogButtonKind.Primary, compact: true);
        var clearBtn  = CogDialog.StyledButton(L("Clear slot"), CogButtonKind.Danger, compact: true);
        var flyoutPanel = new StackPanel { Spacing = 8 };
        flyoutPanel.Children.Add(CogDialog.Inline(nameBox, renameBtn));
        flyoutPanel.Children.Add(clearBtn);
        var flyout = new Flyout { Content = flyoutPanel, Placement = FlyoutPlacementMode.BottomEdgeAlignedRight };
        flyout.Opening += (_, _) =>
        {
            int i = Math.Clamp(combo.SelectedIndex, 0, 3);
            nameBox.Text = slots[i]?.Name ?? "";
            clearBtn.IsEnabled = slots[i] != null;
        };
        moreBtn.Flyout = flyout;

        void Rename()
        {
            int i = Math.Clamp(combo.SelectedIndex, 0, 3);
            slots[i] ??= new OsPreset();
            slots[i]!.Name = string.IsNullOrWhiteSpace(nameBox.Text) ? null : nameBox.Text.Trim();
            OsPresetService.Save(slots);
            RelabelSelected();
            Refresh();
            flyout.Hide();
        }
        renameBtn.Click += (_, _) => Rename();
        nameBox.KeyDown += (_, e) =>
        {
            if (e.Key != Windows.System.VirtualKey.Enter) return;
            e.Handled = true; // Enter must not close the cog
            Rename();
        };
        clearBtn.Click += (_, _) =>
        {
            int i = Math.Clamp(combo.SelectedIndex, 0, 3);
            slots[i] = null;
            OsPresetService.Save(slots);
            RelabelSelected();
            Refresh();
            flyout.Hide();
            showStatus(L("Cleared slot {0}.", i + 1), true);
        };

        Refresh();
        var row = CogDialog.Inline(combo, applyBtn, saveBtn, moreBtn);
        row.ColumnSpacing = 6;
        return row;
    }

    /// <summary>True when the game's current settings match every frame generation setting the preset sets.</summary>
    private bool IsOsPresetActive(GameCardViewModel card, OsPreset p)
    {
        if (!card.IsOsInstalled || string.IsNullOrEmpty(card.InstallPath)) return false;
        var store = card.Source ?? "";
        static bool Same(string? want, string? have, string fallback) =>
            want == null || string.Equals(want, string.IsNullOrEmpty(have) || have.Equals("auto", StringComparison.OrdinalIgnoreCase) ? fallback : have,
                StringComparison.OrdinalIgnoreCase);

        if (!Same(p.FgEnabled, ReadOsIniSectionValue(card.InstallPath, "FrameGen", "Enabled", ""), "false")) return false;
        if (!Same(p.FgInput, ViewModel.GetOsFgInput(card.GameName, store), "auto")) return false;
        if (!Same(p.FgOutput, ViewModel.GetOsFgOutput(card.GameName, store), "auto")) return false;
        if (OptiScalerService.UsesNvngxReplacement(p.FgInput, p.FgOutput)
            && !Same(p.FgNvngxReplacement, ViewModel.GetOsFgNvngxReplacement(card.GameName, store), "None")) return false;
        if (!Same(p.HudFix, ReadOsIniSectionValue(card.InstallPath, "OptiFG", "HUDFix", ""), "auto")) return false;
        if (!Same(p.ForceReflex, ReadOsIniSectionValue(card.InstallPath, "fakenvapi", "ForceReflex", ""), "0")) return false;
        if (!Same(p.UseGamesReflexMarkers, ReadOsIniSectionValue(card.InstallPath, "DLSSG", "UseGamesReflexMarkers", ""), "true")) return false;
        if (!Same(p.DxgiSpoofing, ReadOsIniSectionValue(card.InstallPath, "Spoofing", "Dxgi", ""), "auto")) return false;
        if (p.DeployStreamline.HasValue && p.DeployStreamline.Value != ViewModel.GetOsDeployStreamline(card.GameName, store)) return false;
        if (p.InstallUniversalMfg == true && !card.Rtx40MfgInstalled) return false;
        if (p.InstallAnrFg == true && !AnrFgService.IsInstalledIn(card.InstallPath)) return false;
        return true;
    }

    /// <summary>Rebuilds the Extras section if this game is on screen (Universal MFG Unlocker row changed).</summary>
    private void RefreshExtrasIfSelected(GameCardViewModel card) => _detailPanelBuilder.RequestExtrasRebuild(card);

    private static Button MakeOsPresetPill(string name, bool isActive)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        if (isActive)
            content.Children.Add(new FontIcon { Glyph = "", FontSize = 11 });
        content.Children.Add(new TextBlock { Text = name, FontSize = 12 });
        return new Button
        {
            Content = content,
            Height = 30,
            Padding = new Thickness(14, 0, 14, 0),
            CornerRadius = new CornerRadius(15),
            BorderThickness = new Thickness(1),
            Background  = isActive ? UIFactory.Brush(ResourceKeys.AccentBlueBgBrush) : UIFactory.GetBrush(OsPresetPillBg),
            Foreground  = UIFactory.Brush(isActive ? ResourceKeys.AccentBlueBrush : ResourceKeys.TextPrimaryBrush),
            BorderBrush = isActive ? UIFactory.Brush(ResourceKeys.AccentBlueBorderBrush) : UIFactory.GetBrush(OsPresetPillBorder),
        };
    }

    // Grey layers for the presets panel (white at low opacity over the cog's grey)
    internal const string OsPresetPanelBg     = "#0AFFFFFF";
    internal const string OsPresetPanelBorder = "#1AFFFFFF";
    private const string OsPresetPillBg      = "#12FFFFFF";
    private const string OsPresetPillBorder  = "#26FFFFFF";

    internal static TextBlock MakeOsPresetLabel(string text) => new()
    {
        Text = text,
        FontSize = 12,
        Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush),
    };

    internal static TextBlock MakeOsPresetCaption(string text) => new()
    {
        Text = text,
        FontSize = 11,
        TextWrapping = TextWrapping.Wrap,
        Foreground = UIFactory.Brush(ResourceKeys.TextTertiaryBrush),
    };
}
