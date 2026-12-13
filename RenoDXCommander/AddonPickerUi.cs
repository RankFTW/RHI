// AddonPickerUi.cs -- shared modern card-grid UI for both the global ReShade Addon Manager
// (AddonManagerDialog) and the per-game addon picker (AddonPopupHelper): search box, category
// filter pills, enabled count, two-column AutoFitGrid cards highlighted when active, and a
// pinned top toolbar.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using RenoDXCommander.Controls;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

internal static class AddonPickerUi
{
    internal sealed record AddonCategory(string Key, string Label, int Order);

    private static readonly AddonCategory CatHdrDisplay = new("hdr", N("HDR & Display"), 0);
    private static readonly AddonCategory CatShaderToggle = new("rest", N("Shader Toggling (REST)"), 1);
    private static readonly AddonCategory CatCapture = new("capture", N("Capture & Screenshots"), 2);
    private static readonly AddonCategory Cat3dVr = new("3dvr", N("3D, VR & Depth"), 3);
    private static readonly AddonCategory CatUtilities = new("utilities", N("Utilities & Input"), 4);
    private static readonly AddonCategory CatCustom = new("custom", N("Custom Addons"), 5);

    internal static AddonCategory Categorize(AddonEntry entry)
    {
        if (entry.SectionId.StartsWith("custom-", StringComparison.OrdinalIgnoreCase))
            return CatCustom;

        var id = entry.SectionId;
        var name = entry.PackageName;

        // Shader Toggling / REST variants
        if (id.Contains("rest", StringComparison.OrdinalIgnoreCase)
            || name.Contains("ShaderToggler", StringComparison.OrdinalIgnoreCase)
            || name.Contains("(REST", StringComparison.OrdinalIgnoreCase))
            return CatShaderToggle;

        // HDR & Display (RenoDX, HDR metadata, BFI, Swap chain override)
        if (id.StartsWith("renodx-", StringComparison.OrdinalIgnoreCase)
            || id.Contains("hdr", StringComparison.OrdinalIgnoreCase)
            || id.Contains("bfi", StringComparison.OrdinalIgnoreCase)
            || name.Contains("RenoDX", StringComparison.OrdinalIgnoreCase)
            || name.Contains("HDR", StringComparison.OrdinalIgnoreCase)
            || name.Contains("DLSS Fix", StringComparison.OrdinalIgnoreCase)
            || name.Contains("BFI ", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Swap chain", StringComparison.OrdinalIgnoreCase))
            return CatHdrDisplay;

        // Capture & Screenshots
        if (id.Contains("screenshot", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Screenshot", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Capture", StringComparison.OrdinalIgnoreCase)
            || name.Contains("OBS ", StringComparison.OrdinalIgnoreCase))
            return CatCapture;

        // 3D, VR & Depth
        if (id.Contains("depth", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Depth", StringComparison.OrdinalIgnoreCase)
            || name.Contains("3DGameBridge", StringComparison.OrdinalIgnoreCase)
            || name.Contains("VR Enhancer", StringComparison.OrdinalIgnoreCase))
            return Cat3dVr;

        return CatUtilities;
    }

    internal sealed class CardHandle
    {
        public required AddonEntry Entry { get; init; }
        public required AddonCategory Category { get; init; }
        public required Border Card { get; init; }
        public required ToggleSwitch Toggle { get; init; }
        public required TextBlock TickMark { get; init; }
        public required TextBlock StatusText { get; init; }
        public required TextBlock ErrorText { get; init; }
        public bool SuppressToggle { get; set; }
    }

    internal sealed class PickerLayout
    {
        public required Grid Root { get; init; }
        public required List<CardHandle> Cards { get; init; }
        public required Action RefreshSummaryAndFilter { get; init; }
    }

    /// <summary>
    /// Builds the complete pinned-toolbar + scrollable two-column card grid layout.
    /// Caller attaches its own Toggle.Toggled handlers to each CardHandle in the returned list. <paramref name="note"/> = a
    /// line under the filters.
    /// </summary>
    internal static PickerLayout Build(
        IReadOnlyList<AddonEntry> entries,
        IAddonPackService addonPackService,
        Func<AddonEntry, bool> isInitiallyEnabled,
        string toggleTooltip,
        string? note = null)
    {
        var cards = new List<CardHandle>(entries.Count);
        var sections = new List<(AddonCategory Category, StackPanel SectionPanel, TextBlock HeaderText, List<CardHandle> Items)>();

        // ── Root grid: row 0 = pinned toolbar, row 1 = scrollable card grid ────
        var root = new Grid { RowSpacing = 10 };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var headerStack = new StackPanel { Spacing = 8 };

        // Row 1: Search box + Open Custom Folder button
        var topBar = new Grid { ColumnSpacing = 8 };
        topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var searchBox = new TextBox
        {
            PlaceholderText = L("Search addons..."),
            FontSize = 12,
            Background = Brush(ResourceKeys.SurfaceInputBrush),
            Foreground = Brush(ResourceKeys.TextPrimaryBrush),
            BorderBrush = Brush(ResourceKeys.BorderSubtleBrush),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 6, 10, 6),
            VerticalAlignment = VerticalAlignment.Center,
        };
        searchBox.Loaded += (_, _) => VisualStateManager.GoToState(searchBox, "ButtonVisible", false);
        Grid.SetColumn(searchBox, 0);
        topBar.Children.Add(searchBox);

        var customFolderPath = RhiPaths.Combine("Custom", "Addons");
        var openCustomBtn = new Button
        {
            Content = L("Open Custom Folder"),
            FontSize = 12,
            Padding = new Thickness(10, 6, 10, 6),
            CornerRadius = new CornerRadius(8),
            VerticalAlignment = VerticalAlignment.Center,
        };
        ToolTipService.SetToolTip(openCustomBtn, L("Place custom .addon64/.addon32 files here"));
        openCustomBtn.Click += (_, _) =>
        {
            try
            {
                Directory.CreateDirectory(customFolderPath);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = customFolderPath,
                    UseShellExecute = true,
                });
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[AddonPickerUi] Failed to open custom addon folder '{customFolderPath}' — {ex.Message}");
            }
        };
        Grid.SetColumn(openCustomBtn, 1);
        topBar.Children.Add(openCustomBtn);
        headerStack.Children.Add(topBar);

        // Row 2: Filter pills + live summary
        var filterRow = new Grid { ColumnSpacing = 10 };
        filterRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        filterRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var pillWrap = new WrapPanel { HorizontalSpacing = 6, VerticalSpacing = 6 };
        Grid.SetColumn(pillWrap, 0);
        filterRow.Children.Add(pillWrap);

        var summaryText = new TextBlock
        {
            FontSize = 11.5,
            Foreground = Brush(ResourceKeys.TextSecondaryBrush),
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 5, 0, 0),
        };
        Grid.SetColumn(summaryText, 1);
        filterRow.Children.Add(summaryText);
        headerStack.Children.Add(filterRow);

        if (!string.IsNullOrEmpty(note))
            headerStack.Children.Add(new TextBlock
            {
                Text = note,
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brush(ResourceKeys.TextSecondaryBrush),
            });

        // Subtle divider under toolbar
        headerStack.Children.Add(new Border
        {
            Height = 1,
            Background = Brush(ResourceKeys.BorderSubtleBrush),
            Opacity = 0.6,
        });

        Grid.SetRow(headerStack, 0);
        root.Children.Add(headerStack);

        // ── Scrollable body ───────────────────────────────────────────────────
        var bodyStack = new StackPanel { Spacing = 14, Margin = new Thickness(0, 0, 6, 0) };

        var grouped = entries
            .GroupBy(Categorize)
            .OrderBy(g => g.Key.Order)
            .ToList();

        foreach (var group in grouped)
        {
            var cat = group.Key;
            var sectionPanel = new StackPanel { Spacing = 8 };

            var headerText = new TextBlock
            {
                FontSize = 12.5,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = Brush(ResourceKeys.TextSecondaryBrush),
                Margin = new Thickness(2, 0, 0, 0),
            };
            sectionPanel.Children.Add(headerText);

            var grid = new AutoFitGrid
            {
                MinColumnWidth = 350,
                MaxColumns = 2,
                ColumnSpacing = 10,
                RowSpacing = 10,
            };

            var catCards = new List<CardHandle>();
            foreach (var entry in group.OrderByDescending(isInitiallyEnabled).ThenBy(e => e.PackageName, StringComparer.OrdinalIgnoreCase))
            {
                var handle = BuildCard(entry, cat, addonPackService, isInitiallyEnabled(entry), toggleTooltip);
                cards.Add(handle);
                catCards.Add(handle);
                grid.Children.Add(handle.Card);
            }

            sectionPanel.Children.Add(grid);
            bodyStack.Children.Add(sectionPanel);
            sections.Add((cat, sectionPanel, headerText, catCards));
        }

        var emptyFilterText = new TextBlock
        {
            Text = L("No addons match your filter."),
            FontSize = 13,
            Foreground = Brush(ResourceKeys.TextSecondaryBrush),
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 32, 0, 32),
            Visibility = Visibility.Collapsed,
        };
        bodyStack.Children.Add(emptyFilterText);

        var scrollViewer = new ScrollViewer
        {
            Content = bodyStack,
            MaxHeight = 520,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        Grid.SetRow(scrollViewer, 1);
        root.Children.Add(scrollViewer);

        // ── Filter pills wiring ───────────────────────────────────────────────
        string activeFilter = "all"; // "all", "enabled", or category Key
        var pillButtons = new List<(string Key, Button Btn)>();

        void AddPill(string key, string label)
        {
            var btn = new Button
            {
                Content = label,
                FontSize = 11.5,
                Padding = new Thickness(10, 4, 10, 4),
                CornerRadius = new CornerRadius(12),
                BorderThickness = new Thickness(1),
            };
            btn.Click += (_, _) =>
            {
                activeFilter = key;
                ApplyFilter();
            };
            pillWrap.Children.Add(btn);
            pillButtons.Add((key, btn));
        }

        AddPill("all", L("All"));
        AddPill("enabled", L("Enabled"));
        foreach (var (cat, _, _, _) in sections)
            AddPill(cat.Key, L(cat.Label));

        void StylePills()
        {
            foreach (var (key, btn) in pillButtons)
            {
                bool active = key == activeFilter;
                btn.Background = Brush(active ? ResourceKeys.AccentBlueBgBrush : ResourceKeys.SurfaceRaisedBrush);
                btn.BorderBrush = Brush(active ? ResourceKeys.AccentBlueBorderBrush : ResourceKeys.BorderSubtleBrush);
                btn.Foreground = Brush(active ? ResourceKeys.TextPrimaryBrush : ResourceKeys.TextSecondaryBrush);
            }
        }

        void ApplyFilter()
        {
            StylePills();
            var query = (searchBox.Text ?? "").Trim();
            bool hasQuery = query.Length > 0;

            int totalEnabled = 0;
            foreach (var c in cards)
                if (c.Toggle.IsOn) totalEnabled++;

            // Update Enabled pill label with count
            var enabledPill = pillButtons.FirstOrDefault(p => p.Key == "enabled").Btn;
            if (enabledPill != null)
                enabledPill.Content = totalEnabled > 0 ? L("Enabled ({0})", totalEnabled) : L("Enabled");

            summaryText.Text = L("{0} of {1} enabled", totalEnabled, cards.Count);

            int totalVisible = 0;
            foreach (var (cat, sectionPanel, headerText, items) in sections)
            {
                int secEnabled = 0;
                int secVisible = 0;
                foreach (var handle in items)
                {
                    if (handle.Toggle.IsOn) secEnabled++;

                    bool matchesFilter = activeFilter switch
                    {
                        "all" => true,
                        "enabled" => handle.Toggle.IsOn,
                        _ => cat.Key == activeFilter,
                    };

                    bool matchesQuery = !hasQuery
                        || handle.Entry.PackageName.Contains(query, StringComparison.OrdinalIgnoreCase)
                        || (handle.Entry.PackageDescription != null && L(handle.Entry.PackageDescription).Contains(query, StringComparison.OrdinalIgnoreCase))
                        || L(cat.Label).Contains(query, StringComparison.OrdinalIgnoreCase);

                    bool show = matchesFilter && matchesQuery;
                    handle.Card.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
                    if (show) secVisible++;
                }

                headerText.Text = secEnabled > 0
                    ? $"{L(cat.Label)}  ({secEnabled} / {items.Count})"
                    : $"{L(cat.Label)}  ({items.Count})";
                sectionPanel.Visibility = secVisible > 0 ? Visibility.Visible : Visibility.Collapsed;
                totalVisible += secVisible;
            }

            emptyFilterText.Visibility = totalVisible == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        searchBox.TextChanged += (_, _) => ApplyFilter();

        // Keep card highlight + counts in sync whenever any toggle flips
        foreach (var h in cards)
        {
            var captured = h;
            captured.Toggle.Toggled += (_, _) =>
            {
                StyleCard(captured.Card, captured.Toggle.IsOn);
                ApplyFilter();
            };
        }

        ApplyFilter();

        return new PickerLayout
        {
            Root = root,
            Cards = cards,
            RefreshSummaryAndFilter = ApplyFilter,
        };
    }

    internal static void StyleCard(Border card, bool isOn)
    {
        card.Background = Brush(isOn ? ResourceKeys.AccentBlueBgBrush : ResourceKeys.SurfaceRaisedBrush);
        card.BorderBrush = Brush(isOn ? ResourceKeys.AccentBlueBorderBrush : ResourceKeys.BorderSubtleBrush);
    }

    private static CardHandle BuildCard(
        AddonEntry entry,
        AddonCategory category,
        IAddonPackService addonPackService,
        bool isEnabled,
        string toggleTooltip)
    {
        var isCustom = entry.SectionId.StartsWith("custom-", StringComparison.OrdinalIgnoreCase);
        var isDownloaded = isCustom || addonPackService.IsDownloaded(entry.PackageName);

        var cardBody = new StackPanel { Spacing = 6 };

        // ── Top row: Title + badges on left, compact ToggleSwitch on right ───
        var topRow = new Grid { ColumnSpacing = 8 };
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var titleStack = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };

        var titleLine = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        titleLine.Children.Add(new TextBlock
        {
            Text = entry.PackageName,
            FontSize = 13.5,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = Brush(ResourceKeys.TextPrimaryBrush),
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 270,
            VerticalAlignment = VerticalAlignment.Center,
        });

        var tickMark = new TextBlock
        {
            Text = "✓",
            FontSize = 13,
            Foreground = Brush(ResourceKeys.AccentGreenBrush),
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = isDownloaded ? Visibility.Visible : Visibility.Collapsed,
        };
        ToolTipService.SetToolTip(tickMark, isCustom ? L("Local file.") : L("Downloaded."));
        titleLine.Children.Add(tickMark);
        titleStack.Children.Add(titleLine);

        // Version pill + architecture badge
        var metaRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var versionLabel = addonPackService.GetVersionLabel(entry.SectionId);
        if (!string.IsNullOrEmpty(versionLabel))
            metaRow.Children.Add(MakePill(versionLabel));

        if (isCustom)
            metaRow.Children.Add(MakePill(L("Local")));
        else if (!string.IsNullOrEmpty(entry.DownloadUrl64) && string.IsNullOrEmpty(entry.DownloadUrl32) && string.IsNullOrEmpty(entry.DownloadUrl) && string.IsNullOrEmpty(entry.ReleaseApiUrl))
            metaRow.Children.Add(MakePill("64-bit"));

        if (metaRow.Children.Count > 0)
            titleStack.Children.Add(metaRow);

        Grid.SetColumn(titleStack, 0);
        topRow.Children.Add(titleStack);

        var toggle = new ToggleSwitch
        {
            IsOn = isEnabled,
            OnContent = "",
            OffContent = "",
            MinWidth = 0,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, -2, -8, 0),
        };
        if (!string.IsNullOrEmpty(toggleTooltip))
            ToolTipService.SetToolTip(toggle, toggleTooltip);
        Grid.SetColumn(toggle, 1);
        topRow.Children.Add(toggle);

        cardBody.Children.Add(topRow);

        // ── Description ───────────────────────────────────────────────────────
        if (!string.IsNullOrEmpty(entry.PackageDescription))
        {
            cardBody.Children.Add(new TextBlock
            {
                Text = L(entry.PackageDescription),
                FontSize = 11.5,
                Foreground = Brush(ResourceKeys.TextSecondaryBrush),
                TextWrapping = TextWrapping.Wrap,
            });
        }

        // ── Inline download status + error text ───────────────────────────────
        var statusText = new TextBlock
        {
            Text = L("Downloading..."),
            FontSize = 11,
            Foreground = Brush(ResourceKeys.AccentBlueBrush),
            Visibility = Visibility.Collapsed,
        };
        cardBody.Children.Add(statusText);

        var errorText = new TextBlock
        {
            FontSize = 11,
            Foreground = Brush(ResourceKeys.AccentRedBrush),
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed,
        };
        cardBody.Children.Add(errorText);

        // ── Footer: Details / How to use link ─────────────────────────────────
        if (!isCustom && !string.IsNullOrEmpty(entry.RepositoryUrl))
        {
            var detailsBtn = new HyperlinkButton
            {
                Content = L("Details"),
                NavigateUri = new Uri(entry.RepositoryUrl),
                FontSize = 11.5,
                Foreground = Brush(ResourceKeys.AccentBlueBrush),
                Padding = new Thickness(0),
                Margin = new Thickness(0, 2, 0, 0),
            };
            ToolTipService.SetToolTip(detailsBtn, entry.RepositoryUrl);
            cardBody.Children.Add(detailsBtn);
        }

        var card = new Border
        {
            Child = cardBody,
            Padding = new Thickness(12, 10, 12, 10),
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
        };
        StyleCard(card, isEnabled);

        return new CardHandle
        {
            Entry = entry,
            Category = category,
            Card = card,
            Toggle = toggle,
            TickMark = tickMark,
            StatusText = statusText,
            ErrorText = errorText,
        };
    }

    private static Border MakePill(string text) => new()
    {
        CornerRadius = new CornerRadius(4),
        Padding = new Thickness(5, 1, 5, 1),
        Background = Brush(ResourceKeys.SurfaceOverlayBrush),
        BorderBrush = Brush(ResourceKeys.BorderSubtleBrush),
        BorderThickness = new Thickness(1),
        Child = new TextBlock
        {
            Text = text,
            FontSize = 10,
            Foreground = Brush(ResourceKeys.TextSecondaryBrush),
        },
    };

    private static SolidColorBrush Brush(string key) =>
        (SolidColorBrush)Application.Current.Resources[key];
}
