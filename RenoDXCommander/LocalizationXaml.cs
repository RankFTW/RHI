// LocalizationXaml.cs -- translates MainWindow.xaml's own text once at startup (no XAML edits: the XAML constraint)
// and adds the translators' card to About. Text set later from C# goes through L() where it's set.
// Only literal text that has a translation is replaced: values set by {Binding} are left alone, and ComboBox items
// are skipped (some are compared as values). With English active nothing is touched.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Documents;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

internal static class LocalizationXaml
{
    /// <summary>Walks the window's content (the XAML object tree, before it's shown) and translates its text.</summary>
    public static void TranslateTree(object? root)
    {
        if (!IsTranslated || root == null) return;
        int changed = 0;
        try { Walk(root, ref changed, 0); }
        catch (Exception ex) { CrashReporter.Log($"[LocalizationXaml.TranslateTree] Stopped — {ex.GetType().Name}: {ex.Message}"); }
        CrashReporter.Log($"[LocalizationXaml.TranslateTree] {changed} XAML text(s) translated");
    }

    private static void Walk(object node, ref int changed, int depth)
    {
        if (depth > 200) return;
        if (node is DependencyObject d) TranslateToolTip(d, ref changed);
        switch (node)
        {
            case TextBlock tb:
                if (tb.Inlines.Count > 0 && !IsBound(tb, TextBlock.TextProperty))
                    foreach (var inline in tb.Inlines) WalkInline(inline, ref changed);
                else
                    Set(tb, TextBlock.TextProperty, tb.Text, v => tb.Text = v, ref changed);
                return;
            case ComboBox cb:
                SetHeaderAndPlaceholder(cb, ref changed);
                if (IndexOnlyCombos.Contains(cb.Name)) TranslateItems(cb, ref changed);
                return; // other combos' items are values
            case TextBox tbx:
                Set(tbx, TextBox.PlaceholderTextProperty, tbx.PlaceholderText, v => tbx.PlaceholderText = v, ref changed);
                if (tbx.Header is string th) Set(tbx, TextBox.HeaderProperty, th, v => tbx.Header = v, ref changed);
                return;
            case PasswordBox pb:
                Set(pb, PasswordBox.PlaceholderTextProperty, pb.PlaceholderText, v => pb.PlaceholderText = v, ref changed);
                return;
            case AutoSuggestBox asb:
                Set(asb, AutoSuggestBox.PlaceholderTextProperty, asb.PlaceholderText, v => asb.PlaceholderText = v, ref changed);
                return;
            case ToggleSwitch ts:
                if (ts.Header is string h) Set(ts, ToggleSwitch.HeaderProperty, h, v => ts.Header = v, ref changed);
                if (ts.OnContent is string on) Set(ts, ToggleSwitch.OnContentProperty, on, v => ts.OnContent = v, ref changed);
                if (ts.OffContent is string off) Set(ts, ToggleSwitch.OffContentProperty, off, v => ts.OffContent = v, ref changed);
                return;
        }
        if (node is Button { Flyout: MenuFlyout mf }) foreach (var item in mf.Items) WalkMenuItem(item, ref changed);
        if (node is UIElement ue && FlyoutBase.GetAttachedFlyout(ue as FrameworkElement) is MenuFlyout af)
            foreach (var item in af.Items) WalkMenuItem(item, ref changed);

        switch (node)
        {
            case ContentControl cc:
                if (cc.Content is string s) Set(cc, ContentControl.ContentProperty, s, v => cc.Content = v, ref changed);
                else if (cc.Content != null) Walk(cc.Content, ref changed, depth + 1);
                break;
            case Panel p:
                foreach (var child in p.Children) Walk(child, ref changed, depth + 1);
                break;
            case Border b:
                if (b.Child != null) Walk(b.Child, ref changed, depth + 1);
                break;
            case Viewbox vb:
                if (vb.Child != null) Walk(vb.Child, ref changed, depth + 1);
                break;
            case UserControl uc:
                if (uc.Content != null) Walk(uc.Content, ref changed, depth + 1);
                break;
            case Popup pop:
                if (pop.Child != null) Walk(pop.Child, ref changed, depth + 1);
                break;
            case SplitView sv:
                if (sv.Pane != null) Walk(sv.Pane, ref changed, depth + 1);
                if (sv.Content != null) Walk(sv.Content, ref changed, depth + 1);
                break;
            case ItemsControl ic:
                foreach (var item in ic.Items) if (item is UIElement) Walk(item, ref changed, depth + 1);
                break;
        }
    }

    private static void WalkInline(Inline inline, ref int changed)
    {
        switch (inline)
        {
            case Run r:
                // Run.Text isn't a dependency property, so it can't be bound: plain text
                if (!string.IsNullOrEmpty(r.Text) && L(r.Text) is var rt && rt != r.Text) { r.Text = rt; changed++; }
                break;
            case Span sp:
                foreach (var i in sp.Inlines) WalkInline(i, ref changed);
                break;
        }
    }

    private static void WalkMenuItem(MenuFlyoutItemBase item, ref int changed)
    {
        switch (item)
        {
            case MenuFlyoutSubItem sub:
                Set(sub, MenuFlyoutSubItem.TextProperty, sub.Text, v => sub.Text = v, ref changed);
                foreach (var i in sub.Items) WalkMenuItem(i, ref changed);
                break;
            case MenuFlyoutItem mi:
                Set(mi, MenuFlyoutItem.TextProperty, mi.Text, v => mi.Text = v, ref changed);
                break;
        }
    }

    /// <summary>
    /// MainWindow.xaml dropdowns whose handlers read the pick by index only (checked Dec 2026), so their string items
    /// can be shown translated. Leave out any whose text is saved or compared (OsHotkeyCombo saves the key name,
    /// OsGpuCombo the GPU name, ColorRangeCombo / ResolutionTargetCombo are values, RenoDxDbSourceCombo reads ComboBoxItems).
    /// </summary>
    private static readonly HashSet<string> IndexOnlyCombos = new(StringComparer.Ordinal)
    {
        "BackgroundUpdateChecksCombo", "AutoUpdateComponentsCombo", "AutoUpdateDlssCombo", "AutoUpdateStreamlineCombo",
        "CloseToTrayCombo", "RecentGamesCombo", "StartWithWindowsCombo", "AdminModeCombo", "DropHelperCombo",
        "PerGameScreenshotCombo", "RsVariableListUseTabsCombo", "CustomShadersCombo", "CacheAllShadersCombo",
        "HdrAutoToggleCombo", "ResAutoToggleCombo", "UlSharedPresetsCombo", "UlDlssHooksCombo", "OsDlssInputsCombo",
    };

    // Item words of those dropdowns that aren't used in L() elsewhere, so tools/i18n.py lists them
    private static readonly string[] IndexOnlyComboWords = { N("Minimal"), N("Tree"), N("RHI Managed") };

    /// <summary>ComboBoxItem content is changed in place (no selection change, so no handler runs); a plain string
    /// item is only replaced while nothing is selected (replacing the selected item would fire SelectionChanged).</summary>
    private static void TranslateItems(ComboBox cb, ref int changed)
    {
        for (int i = 0; i < cb.Items.Count; i++)
        {
            if (cb.Items[i] is ComboBoxItem { Content: string content } item)
            {
                var t = L(content);
                if (t != content) { item.Content = t; changed++; }
            }
            else if (cb.Items[i] is string s && cb.SelectedIndex < 0)
            {
                var t = L(s);
                if (t != s) { cb.Items[i] = t; changed++; }
            }
        }
    }

    private static void SetHeaderAndPlaceholder(ComboBox cb, ref int changed)
    {
        Set(cb, ComboBox.PlaceholderTextProperty, cb.PlaceholderText, v => cb.PlaceholderText = v, ref changed);
        if (cb.Header is string h) Set(cb, ComboBox.HeaderProperty, h, v => cb.Header = v, ref changed);
    }

    private static void TranslateToolTip(DependencyObject d, ref int changed)
    {
        if (ToolTipService.GetToolTip(d) is string tip && !string.IsNullOrEmpty(tip))
        {
            var t = L(tip);
            if (!ReferenceEquals(t, tip) && t != tip) { ToolTipService.SetToolTip(d, t); changed++; }
        }
    }

    private static bool IsBound(DependencyObject d, DependencyProperty p) => d.ReadLocalValue(p) is BindingExpression;

    private static void Set(DependencyObject d, DependencyProperty p, string? text, Action<string> set, ref int changed)
    {
        if (string.IsNullOrEmpty(text) || IsBound(d, p)) return;
        var t = L(text);
        if (t == text) return;
        set(t);
        changed++;
    }

    // ── About: translators ───────────────────────────────────────────────────────

    /// <summary>Adds a "Translations" card after About's first card when any language file names translators.</summary>
    public static void AddTranslatorCredits(FrameworkElement aboutPanel)
    {
        try
        {
            var credits = Credits();
            if (credits.Count == 0) return;
            var column = FindColumn(aboutPanel, 0);
            if (column == null) { CrashReporter.Log("[LocalizationXaml.AddTranslatorCredits] About column not found"); return; }

            var body = new StackPanel { Spacing = 6 };
            body.Children.Add(new TextBlock
            {
                Text = L("Translations"),
                FontSize = 14,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = UIFactory.Brush(ResourceKeys.TextPrimaryBrush),
            });
            foreach (var (language, names) in credits)
                body.Children.Add(new TextBlock
                {
                    Text = $"{language}: {string.Join(", ", names)}",
                    FontSize = 12,
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = UIFactory.Brush(ResourceKeys.TextTertiaryBrush),
                });
            var card = new Border
            {
                Background = UIFactory.Brush(ResourceKeys.SurfaceRaisedBrush),
                BorderBrush = UIFactory.Brush(ResourceKeys.BorderSubtleBrush),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(20, 16, 20, 16),
                Child = body,
            };
            column.Children.Insert(Math.Min(1, column.Children.Count), card);
        }
        catch (Exception ex) { CrashReporter.Log($"[LocalizationXaml.AddTranslatorCredits] {ex.GetType().Name}: {ex.Message}"); }
    }

    /// <summary>About's card column: the StackPanel with MaxWidth 800 inside the About page.</summary>
    private static StackPanel? FindColumn(object node, int depth)
    {
        if (depth > 12) return null;
        if (node is StackPanel { MaxWidth: 800 } sp) return sp;
        IEnumerable<object> children = node switch
        {
            Panel p => p.Children,
            Border { Child: { } c } => new object[] { c },
            ContentControl { Content: UIElement c } => new object[] { c },
            _ => Array.Empty<object>(),
        };
        foreach (var c in children)
            if (FindColumn(c, depth + 1) is { } hit) return hit;
        return null;
    }
}
