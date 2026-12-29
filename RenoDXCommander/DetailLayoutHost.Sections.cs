// DetailLayoutHost.Sections.cs -- Tabs layout (mockup A): how each section tab is laid out.
// The section builders still create every control, with its handlers and state, exactly as in
// Classic. In Tabs they hand their finished (not yet shown) content to an Arrange* method here,
// which moves those same controls into the mockup's arrangement and restyles them. Nothing is
// copied, so a setting added to a builder shows up in both layouts.
// Arranging happens before the content is added to the window, so it adds no layout passes
// (see "UI Freeze Investigation" in rhi-knowledge.md).

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using RenoDXCommander.Controls;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

internal sealed partial class DetailLayoutHost
{
    /// <summary>Tabs or Spotlight: both use the mockup look and the Arrange* section layouts.</summary>
    internal bool IsTabs => Layout is MainLayout.Tabs or MainLayout.Spotlight;

    internal bool IsSpotlight => Layout == MainLayout.Spotlight;

    // ── UI text read back from rows built elsewhere ───────────────────────────
    // Rows from the section builders are matched by their text in a few places. That text may be English
    // or translated (L()), so these accept both forms.

    internal static bool TextIs(string? s, string english, StringComparison c = StringComparison.Ordinal) =>
        s != null && (s.Equals(english, c) || s.Equals(L(english), c));

    internal static bool StartsWithText(string? s, string english, StringComparison c = StringComparison.Ordinal) =>
        s != null && (s.StartsWith(english, c) || s.StartsWith(L(english), c));

    internal static bool EndsWithText(string? s, string english, StringComparison c = StringComparison.Ordinal) =>
        s != null && (s.EndsWith(english, c) || s.EndsWith(L(english), c));

    // ── Section frames ────────────────────────────────────────────────────────

    private readonly Dictionary<Border, (Brush? Bg, Brush? Border, Thickness Thick, Thickness Pad)> _classicChrome = new();

    /// <summary>
    /// Tabs: section containers lose their Classic card frame, because the mockup's tab content
    /// draws its own cards. Classic: the original frame is put back.
    /// </summary>
    private void ApplyContainerChrome(bool tabs)
    {
        foreach (var key in SectionKeys)
        {
            if (GetContainer(key) is not { } c) continue;
            if (!_classicChrome.ContainsKey(c))
                _classicChrome[c] = (c.Background, c.BorderBrush, c.BorderThickness, c.Padding);
            if (tabs)
            {
                c.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
                c.BorderThickness = new Thickness(0);
                c.Padding = new Thickness(0);
            }
            else
            {
                var o = _classicChrome[c];
                c.Background = o.Bg;
                c.BorderBrush = o.Border;
                c.BorderThickness = o.Thick;
                c.Padding = o.Pad;
            }
        }
    }

    // ── Extras: one card per group, one list row per component ───────────────

    // Fixed slot widths so pills, buttons and icons line up down the whole tab
    private const double ExtrasPillCol = 120, ExtrasButtonCol = 112, ExtrasIconCol = 38;

    /// <summary>
    /// Tabs Extras (mockup A): a titled card per group (Classic's separators become the titles;
    /// the rows before the first separator are "Loaders and upscalers"), with a row per component:
    /// name and description, status pill, main button, Info / ⚙ / ✕ in fixed columns. Uses the
    /// controls the Extras row builders made (their 6-column rows: label, status, Info, button, ⚙, ✕).
    /// </summary>
    internal void ArrangeExtras(StackPanel body, Button? showHidden)
    {
        var items = body.Children.ToList();
        body.Children.Clear();
        body.Spacing = 20;
        // Detailed / Compact switch: Compact hides each row's description, requirements and reason lines
        _extrasDetails.Clear();
        _extrasRows.Clear();
        // "Show hidden (N)" beside it, only while the user has hidden components
        var top = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Right };
        if (showHidden != null) top.Children.Add(showHidden);
        top.Children.Add(BuildExtrasDensitySwitch());
        body.Children.Add(top);
        AddListGroups(body, items, L("Loaders and upscalers"), _extrasDetails, _extrasRows);
        ApplyExtrasDensity();
    }

    /// <summary>
    /// Tabs / Spotlight Experimental: the one-line notice on top, then a titled card per group (the builder's
    /// separators), with Extras' list rows. Always detailed (no Compact switch: each item's warnings stay visible).
    /// </summary>
    internal void ArrangeExperimental(StackPanel body, FrameworkElement notice)
    {
        var items = body.Children.Where(c => !ReferenceEquals(c, notice)).ToList();
        body.Children.Clear();
        body.Spacing = 20;
        TabsTheme.Restyle(notice);
        body.Children.Add(notice);
        AddListGroups(body, items, L("Experimental"), new List<UIElement>(), new List<Border>());
    }

    /// <summary>
    /// Moves Classic 6-column component rows into titled list cards: each separator row starts a new card (its label
    /// is the title; rows before the first one go under <paramref name="firstTitle"/>). Lines Compact hides go in
    /// <paramref name="details"/>, the list rows in <paramref name="rowsOut"/>.
    /// </summary>
    private static void AddListGroups(StackPanel body, IEnumerable<UIElement> items, string firstTitle,
        List<UIElement> details, List<Border> rowsOut)
    {
        string title = firstTitle;
        var list = new StackPanel();
        var rows = new List<Border>();

        void Flush()
        {
            if (list.Children.Count == 0) return;
            if (list.Children[^1] is Border last && rows.Contains(last)) last.BorderThickness = new Thickness(0);
            var group = new StackPanel { Spacing = 10 };
            group.Children.Add(TabsTheme.SectionHeading(title));
            var card = TabsTheme.MakeCard(list);
            card.Padding = new Thickness(16, 4, 16, 4);
            group.Children.Add(card);
            body.Children.Add(group);
            list = new StackPanel();
        }

        foreach (var item in items)
        {
            if (item is not Grid g) { list.Children.Add(item); continue; }
            var byCol = g.Children.OfType<FrameworkElement>()
                .GroupBy(Grid.GetColumn).ToDictionary(x => x.Key, x => x.ToList());
            bool isSeparator = !byCol.ContainsKey(0) && byCol.TryGetValue(3, out var c3) && c3.Count == 1 && c3[0] is TextBlock;
            if (isSeparator)
            {
                Flush();
                title = ((TextBlock)byCol[3][0]).Text.Trim('—', ' ');
                continue;
            }
            if (byCol.TryGetValue(0, out var c0) && c0.FirstOrDefault() is TextBlock)
                g.Children.Clear(); // free the controls for their new row (WinUI allows one parent)
            var row = MakeListRow(byCol, details);
            if (row == null) { list.Children.Add(g); continue; }
            if (g.ContextFlyout is { } menu) // right-click: Hide this component / Show again
            {
                g.ContextFlyout = null;
                row.ContextFlyout = menu;
                row.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
                row.Opacity = g.Opacity; // a hidden component is shown faded
            }
            rows.Add(row);
            rowsOut.Add(row);
            list.Children.Add(row);
        }
        Flush();
    }

    private readonly List<UIElement> _extrasDetails = new();
    private readonly List<Border> _extrasRows = new();

    /// <summary>"Detailed | Compact" at the top right of Extras; switching only changes visibility (no rebuild).</summary>
    private FrameworkElement BuildExtrasDensitySwitch()
    {
        var host = new Border { Width = 200, HorizontalAlignment = HorizontalAlignment.Right };
        ToolTipService.SetToolTip(host, L("Compact shows just the names and buttons, to save space. Hover a name for its details."));
        void Fill() => host.Child = TabsTheme.MakeSegmented(new[] { L("Detailed"), L("Compact") },
            _window.ViewModel.Settings.ExtrasCompact ? 1 : 0, i =>
            {
                _window.ViewModel.Settings.ExtrasCompact = i == 1;
                _window.ViewModel.SaveSettingsPublic();
                Services.CrashReporter.Log($"[DetailLayoutHost.Extras] {(i == 1 ? "Compact" : "Detailed")}");
                ApplyExtrasDensity();
                Fill();
            }, track: TabsTheme.Card);
        Fill();
        return host;
    }

    private void ApplyExtrasDensity()
    {
        bool compact = _window.ViewModel.Settings.ExtrasCompact;
        foreach (var d in _extrasDetails) d.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        foreach (var r in _extrasRows) r.Padding = compact ? new Thickness(0, 6, 0, 6) : new Thickness(0, 12, 0, 12);
    }

    /// <summary>One mockup list row from a Classic 6-column component row. Lines Compact hides go in <paramref name="details"/>.</summary>
    private static Border? MakeListRow(Dictionary<int, List<FrameworkElement>> byCol, List<UIElement> details)
    {
        FrameworkElement? Col(int i) => byCol.TryGetValue(i, out var l) ? l.FirstOrDefault() : null;
        if (Col(0) is not TextBlock label) return null;

        // Name (600) with its tooltip text as the description underneath
        var nameCol = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        label.FontSize = 14;
        label.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        label.Foreground = TabsTheme.B(TabsTheme.TextPrimary);
        label.TextWrapping = TextWrapping.Wrap;
        nameCol.Children.Add(label);
        if (TooltipText(label) is { Length: > 0 } tip)
        {
            var desc = new TextBlock
            {
                Text = FirstSentence(tip),
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                Foreground = TabsTheme.B(TabsTheme.TextSecondary),
            };
            nameCol.Children.Add(desc);
            details.Add(desc);
            // Requirement lines from the tooltip ("GPU: …", "Game: …", "API: …"), so what each
            // frame generation tool needs is visible without hovering
            if (RequirementLines(tip) is { } req)
            {
                nameCol.Children.Add(req);
                details.Add(req);
                req.Margin = new Thickness(0, 2, 0, 0);
            }
        }

        var grid = new Grid { ColumnSpacing = 8 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ExtrasPillCol) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ExtrasButtonCol) });
        for (int i = 0; i < 3; i++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ExtrasIconCol) });
        grid.Children.Add(nameCol);

        void Put(FrameworkElement el, int col, HorizontalAlignment align = HorizontalAlignment.Stretch)
        {
            Grid.SetColumn(el, col);
            el.VerticalAlignment = VerticalAlignment.Center;
            el.HorizontalAlignment = align;
            grid.Children.Add(el);
        }

        // A disabled main button whose text is a reason ("Installed via OptiScaler", "⚠ ReShade
        // required") becomes a plain disabled "Install" plus the reason in words under the description
        var mains = byCol.TryGetValue(3, out var m) ? m : new();
        string? blockedReason = null;
        foreach (var main in mains)
            if (main is Button bb && (!bb.IsEnabled || !bb.IsHitTestVisible)
                && ContentText(bb.Content) is { Length: > 0 } bt && !IsActionText(bt))
                blockedReason = ShortAction(bt);

        if (Col(1) is TextBlock statusText && !string.IsNullOrWhiteSpace(statusText.Text))
        {
            bool unavailable = false;
            if (TextIs(statusText.Text.Trim(), "Ready", StringComparison.OrdinalIgnoreCase))
            {
                unavailable = blockedReason != null;
                statusText.Text = unavailable ? L("Unavailable") : L("Not installed");
            }
            Put(MakeStatusPill(statusText, unavailable), 1, HorizontalAlignment.Right);
        }

        if (blockedReason != null)
        {
            var reason = new TextBlock
            {
                Text = BlockedSentence(blockedReason),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Foreground = TabsTheme.B("#F0C35A"),
                Margin = new Thickness(0, 2, 0, 0),
            };
            nameCol.Children.Add(reason);
            details.Add(reason);
        }

        foreach (var main in mains)
        {
            TabsTheme.Restyle(main);
            if (main is Button mb)
            {
                StyleMainButton(mb);
                mb.HorizontalAlignment = HorizontalAlignment.Stretch;
                if (blockedReason != null) mb.Content = L("Install");
            }
            Put(main, 2);
        }
        if (Col(2) is Button info) { IconOf(info, TabsTheme.GlyphInfo); Put(info, 3); }
        if (Col(4) is Button cog) { IconOf(cog, TabsTheme.GlyphSettings); Put(cog, 4); }
        if (Col(5) is Button del) { IconOf(del, TabsTheme.GlyphClose, danger: true); Put(del, 5); }

        return new Border
        {
            Padding = new Thickness(0, 12, 0, 12),
            BorderBrush = TabsTheme.B("#1A2130"),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = grid,
        };
    }

    /// <summary>True for a normal button label ("Install", "↺ Reinstall X", "Installing…").</summary>
    private static bool IsActionText(string text)
    {
        var first = ShortAction(text).Split(' ', 2)[0].TrimEnd('…', '.');
        if (first.Length == 0) return true;
        return ActionVerbs.Any(v => first.Equals(v, StringComparison.OrdinalIgnoreCase)
                                 || first.Equals(v.TrimEnd('e') + "ing", StringComparison.OrdinalIgnoreCase)
                                 || IsTranslatedVerb(first, v))
            || first.Equals("Redeploy", StringComparison.OrdinalIgnoreCase)
            || IsTranslatedVerb(first, "Redeploy");
    }

    /// <summary>"Installed via OptiScaler" → a short sentence saying why the button is off.</summary>
    private static string BlockedSentence(string reason)
    {
        var r = reason.Trim().TrimEnd('.');
        if (EndsWithText(r, "via OptiScaler", StringComparison.OrdinalIgnoreCase)
            || TextIs(r, "Installed via OptiScaler", StringComparison.OrdinalIgnoreCase))
            return L("Not needed: OptiScaler already provides this for the game.");
        if (TrimSuffix(r, " required") is { } needed)
            return L("Needs {0} installed first.", needed);
        if (TrimSuffix(r, " installed") is { } blocker)
            return L("Can't be used while {0} is installed.", blocker);
        return r + ".";
    }

    /// <summary>The text before a suffix such as " required" (English or translated), or null when it doesn't end with it.</summary>
    private static string? TrimSuffix(string r, string englishSuffix)
    {
        if (r.EndsWith(englishSuffix, StringComparison.OrdinalIgnoreCase)) return r[..^englishSuffix.Length];
        var t = L(englishSuffix);
        if (t != englishSuffix && t.Length > 0 && r.EndsWith(t, StringComparison.OrdinalIgnoreCase)) return r[..^t.Length];
        return null;
    }

    /// <summary>True when a word is the first word of a translated action verb (translations only).</summary>
    private static bool IsTranslatedVerb(string first, string englishVerb)
    {
        if (!IsTranslated) return false;
        var t = L(englishVerb).Trim().Split(' ', 2)[0].TrimEnd('…', '.');
        return t.Length > 0 && first.Equals(t, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The tooltip's "GPU: …", "Game: …", "API: …" and "Note: …" lines as one block (label in the control
    /// colour, text muted), or null when the tooltip has none.
    /// </summary>
    private static TextBlock? RequirementLines(string tip)
    {
        // English prefixes, plus their translations ("GPU" etc. through L()) once the tooltips are translated
        string[] keys = { "GPU", "Game", "API", "Note" };
        var prefixes = keys.Select(k => k + ": ")
            .Concat(IsTranslated ? keys.Select(k => L(k) + ": ") : Enumerable.Empty<string>())
            .Distinct().ToArray();
        var lines = tip.Replace("\r", "").Split('\n')
            .Select(l => l.Trim())
            .Select(l => (Line: l, Prefix: prefixes.FirstOrDefault(p => l.StartsWith(p, StringComparison.Ordinal))))
            .Where(x => x.Prefix != null)
            .Select(x => (x.Line, Key: x.Prefix![..^2]))
            .ToList();
        if (lines.Count == 0) return null;

        var tb = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, LineHeight = 18 };
        for (int i = 0; i < lines.Count; i++)
        {
            if (i > 0) tb.Inlines.Add(new LineBreak());
            var (line, key) = lines[i];
            tb.Inlines.Add(new Run { Text = key + ": ", Foreground = TabsTheme.B(TabsTheme.TextControl), FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
            tb.Inlines.Add(new Run { Text = line[(key!.Length + 2)..], Foreground = TabsTheme.B(TabsTheme.TextMuted) });
        }
        return tb;
    }

    private static string FirstSentence(string text)
    {
        var t = text.Replace("\r", "").Split('\n')[0].Trim();
        var dash = t.IndexOf(" — ", StringComparison.Ordinal);
        if (dash > 0 && dash < t.Length - 3) t = t[(dash + 3)..];
        int dot = t.IndexOf(". ", StringComparison.Ordinal);
        if (dot > 20) t = t[..(dot + 1)];
        return t.Length > 0 ? char.ToUpperInvariant(t[0]) + t[1..] : t;
    }

    /// <summary>Wraps a row's status TextBlock in a mockup pill, keeping its click and tooltip.</summary>
    private static Border MakeStatusPill(TextBlock status, bool amber = false)
    {
        var tone = amber ? TabsTheme.Tone.Amber : TabsTheme.ToneOf(status.Foreground);
        var look = TabsTheme.PillFor(tone);
        status.Text = (status.Text ?? "").Replace("\r", "").Replace('\n', ' ');
        status.FontSize = 12;
        status.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        status.Foreground = TabsTheme.B(look.Fg);
        status.TextDecorations = Windows.UI.Text.TextDecorations.None;
        status.HorizontalTextAlignment = TextAlignment.Center;
        status.TextTrimming = TextTrimming.CharacterEllipsis;
        status.MaxWidth = ExtrasPillCol - 22;
        status.Margin = new Thickness(0);
        return new Border
        {
            Padding = new Thickness(10, 3, 10, 3),
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
            Background = TabsTheme.B(look.Bg),
            BorderBrush = TabsTheme.B(look.Border),
            Child = status,
        };
    }

    /// <summary>Main list button: 34 high, 16 px side padding, glyph prefixes dropped (mockup "Install").</summary>
    private static void StyleMainButton(Button b)
    {
        b.Height = 34;
        b.Padding = new Thickness(16, 0, 16, 0);
        b.HorizontalAlignment = HorizontalAlignment.Right;
        b.Width = double.NaN;
        if (b.Content is string s) b.Content = ShortAction(s);
        else if (b.Content is TextBlock tb) tb.Text = ShortAction(tb.Text);
    }


    /// <summary>Turns a row's small text button (Info / ⚙ / ✕) into the mockup's 38×38 icon button.</summary>
    private static void IconOf(Button b, string glyph, bool danger = false)
    {
        bool hidden = b.Opacity < 0.05 || b.Visibility != Visibility.Visible;
        var tone = TabsTheme.ToneOf(b.Foreground);
        var look = danger ? TabsTheme.DangerButton
                 : tone == TabsTheme.Tone.Blue ? TabsTheme.IconButton with { Border = "#2A3D63" }
                 : TabsTheme.IconButton;
        TabsTheme.Apply(b, look);
        b.Width = 38;
        b.Padding = new Thickness(0);
        b.Content = TabsTheme.Icon(glyph, danger ? 12 : 15);
        // Classic hides ✕ with Opacity 0 to keep its column; here it can just go
        if (hidden && b.IsHitTestVisible == false) b.Visibility = Visibility.Collapsed;
    }

    // ── Column sections (Driver Settings, DLSS / Streamline) ──────────────────

    /// <summary>A label-above-control field taken from a Classic column.</summary>
    private sealed record ColumnField(string Group, string? Label, object? Tip, Brush? LabelColour, UIElement Control);

    /// <summary>
    /// Reads Classic's column layout (a Grid of StackPanel columns: an 11 px title, then 10 px labels
    /// each followed by its control) into fields, in order. Dividers are dropped.
    /// </summary>
    private static List<ColumnField> ReadColumns(Grid columns)
    {
        var fields = new List<ColumnField>();
        var cols = columns.Children.OfType<FrameworkElement>()
            .OrderBy(Grid.GetRow).ThenBy(Grid.GetColumn).ToList(); // row by row (Driver Settings has a second row)
        foreach (var col in cols)
        {
            if (col is not Panel panel) continue; // dividers
            string group = "";
            string? pending = null;
            object? pendingTip = null;
            Brush? pendingColour = null;
            bool first = true;
            var children = panel.Children.ToList();
            panel.Children.Clear(); // free the controls for their new fields (WinUI allows one parent)
            foreach (var child in children)
            {
                if (child is TextBlock tb)
                {
                    if (first) { group = tb.Text.Trim(); first = false; continue; }
                    pending = tb.Text;
                    pendingTip = ToolTipService.GetToolTip(tb);
                    pendingColour = tb.Foreground;
                    continue;
                }
                first = false;
                if (child.Visibility != Visibility.Visible) { pending = null; continue; }
                fields.Add(new ColumnField(group, string.IsNullOrWhiteSpace(pending) ? null : pending.Trim(),
                    pendingTip, pendingColour, child));
                pending = null; pendingTip = null; pendingColour = null;
            }
        }
        return fields;
    }

    private static readonly HashSet<string> GenericLabelsEnglish = new(StringComparer.OrdinalIgnoreCase)
        { "Mode", "Enable", "Version", "DLL", "Type" };

    /// <summary>The generic field labels, in English and (once translated) the UI language.</summary>
    private static HashSet<string> GenericLabels
    {
        get
        {
            if (!IsTranslated) return GenericLabelsEnglish;
            var set = new HashSet<string>(GenericLabelsEnglish, StringComparer.OrdinalIgnoreCase);
            foreach (var l in GenericLabelsEnglish) set.Add(L(l));
            return set;
        }
    }

    /// <summary>The mockup's field labels: a group's first generic field is named after the group.</summary>
    private static List<(string Label, ColumnField Field)> NameFields(List<ColumnField> fields, Func<string, string> shortGroup)
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var groupsNamed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<(string, ColumnField)>();
        foreach (var f in fields)
        {
            string label;
            if (f.Label == null && groupsNamed.Contains(f.Group))
            {
                // A button under the group's other controls (Multi Frame Gen, Deploy DLL): no label of its own
                result.Add(("", f));
                continue;
            }
            if (f.Label == null || GenericLabels.Contains(f.Label))
                label = groupsNamed.Add(f.Group) ? f.Group : $"{f.Group} {(f.Label ?? "").ToLowerInvariant()}".Trim();
            else
                label = f.Label;
            groupsNamed.Add(f.Group);
            if (!used.Add(label)) { label = $"{shortGroup(f.Group)} {label.ToLowerInvariant()}"; used.Add(label); }
            result.Add((label, f));
        }
        return result;
    }

    private static StackPanel MakeField(string label, ColumnField f)
    {
        var field = TabsTheme.Field(label, f.Control);
        if (string.IsNullOrEmpty(label))
            field.Children.Insert(0, new TextBlock { Text = " ", FontSize = 12 }); // keeps it in line with labelled fields
        if (field.Children.Count > 1 && field.Children[0] is TextBlock lt)
        {
            if (f.Tip != null) ToolTipService.SetToolTip(lt, f.Tip is string s ? s : TooltipTextOf(f.Tip));
            // Keep a label's warning colour (e.g. a greyed-out reason)
            if (f.LabelColour is SolidColorBrush c && TabsTheme.ToneOf(c) is TabsTheme.Tone.Amber or TabsTheme.Tone.Red)
                lt.Foreground = TabsTheme.B(TabsTheme.PillFor(TabsTheme.ToneOf(c)).Fg);
        }
        TabsTheme.Restyle(f.Control);
        StretchControl(f.Control);
        return field;
    }

    private static string? TooltipTextOf(object tip) => tip switch
    {
        string s => s,
        TextBlock tb => tb.Text,
        ToolTip { Content: string s2 } => s2,
        _ => null,
    };

    /// <summary>Lets a moved control fill its field (Classic gave many of them fixed column widths).</summary>
    private static void StretchControl(UIElement el)
    {
        if (el is FrameworkElement fe)
        {
            fe.HorizontalAlignment = HorizontalAlignment.Stretch;
            if (fe is not Button { Content: FontIcon }) fe.Width = double.NaN;
            fe.MinWidth = 0;
        }
        if (el is Grid g)
            foreach (var cd in g.ColumnDefinitions)
                if (cd.Width.IsAbsolute && cd.Width.Value > 60)
                    cd.Width = new GridLength(1, GridUnitType.Star);
    }

    /// <summary>
    /// Tabs Driver Settings (mockup A): one card, "Driver Settings" with the driver version on the
    /// right, every setting as a label-above-dropdown field in an auto-fit grid (180 px columns),
    /// then the admin note and Restore Defaults.
    /// </summary>
    internal UIElement ArrangeDriver(Grid columns, Grid footer, string? driverVersion)
    {
        // Grouped like Classic's columns (VSync, ReBAR, Smooth Motion, Texture Filtering, Other): one column per
        // group with a small heading, its fields stacked underneath
        // Classic titles its columns "VSync and latency" and "Power, G-Sync and FPS"; the short group
        // names keep field labels short ("VSync", not "VSync and latency" for the Mode dropdown)
        var read = ReadColumns(columns).Select(f => f with { Group = DriverGroupKey(f.Group) }).ToList();
        var fields = NameFields(read, g => g);
        var grid = new AutoFitGrid { MinColumnWidth = 160, MaxColumns = 5, ColumnSpacing = 24, RowSpacing = 20 };
        foreach (var group in fields.GroupBy(x => x.Field.Group))
        {
            var col = new StackPanel { Spacing = 10 };
            var head = TabsTheme.SectionHeading(DriverGroupTitle(group.Key));
            head.FontSize = 12;
            col.Children.Add(head);
            foreach (var (label, f) in group) col.Children.Add(MakeField(label, f));
            grid.Children.Add(col);
        }

        TextBlock? version = null;
        if (!string.IsNullOrEmpty(driverVersion))
        {
            version = new TextBlock { FontSize = 12, Foreground = TabsTheme.B(TabsTheme.TextSecondary), VerticalAlignment = VerticalAlignment.Center };
            // "Driver {0}" split around the version, so the version keeps its own colour
            var driverFmt = L("Driver {0}");
            int at = driverFmt.IndexOf("{0}", StringComparison.Ordinal);
            if (at < 0) { driverFmt = "Driver {0}"; at = 7; }
            if (at > 0) version.Inlines.Add(new Run { Text = driverFmt[..at] });
            version.Inlines.Add(new Run { Text = driverVersion, Foreground = TabsTheme.B(TabsTheme.Value) });
            if (at + 3 < driverFmt.Length) version.Inlines.Add(new Run { Text = driverFmt[(at + 3)..] });
        }

        var content = new StackPanel { Spacing = 14 };
        content.Children.Add(grid);

        // Footer: admin note (left) and Restore Defaults (right)
        var footerItems = footer.Children.OfType<FrameworkElement>().ToList();
        footer.Children.Clear();
        var foot = new Grid { ColumnSpacing = 10 };
        foot.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        foot.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        foreach (var item in footerItems)
        {
            TabsTheme.Detach(item);
            TabsTheme.Restyle(item);
            // "621.47 available" row (DetailPanelBuilder.MakeDriverUpdateRow) goes between the columns and the footer
            if (item is FrameworkElement { Tag: DetailPanelBuilder.DriverUpdateRowTag })
            {
                content.Children.Insert(content.Children.Count, item);
                continue;
            }
            // The version is already in the card's header
            if (item is TextBlock note && !string.IsNullOrEmpty(driverVersion))
            {
                // English or translated ("Driver {0}") lead-in
                var lead = new[] { "Driver " + driverVersion, L("Driver {0}", driverVersion) }
                    .FirstOrDefault(p => note.Text.StartsWith(p, StringComparison.Ordinal));
                if (lead != null)
                    note.Text = note.Text[lead.Length..].TrimStart(' ', '·').TrimStart();
            }
            if (item is Button b)
            {
                b.Width = double.NaN;
                b.HorizontalAlignment = HorizontalAlignment.Right;
                Grid.SetColumn(b, 1);
            }
            else Grid.SetColumn(item, 0);
            item.VerticalAlignment = VerticalAlignment.Center;
            foot.Children.Add(item);
        }
        if (foot.Children.Count > 0) content.Children.Add(foot);

        return TabsTheme.TitledCard(L("Driver Settings"), content, version);
    }

    /// <summary>Classic's column title to the short group name used for field labels (translated: it's shown as
    /// the label of a group's first field).</summary>
    private static string DriverGroupKey(string title) => title switch
    {
        _ when TextIs(title, "VSync and latency", StringComparison.OrdinalIgnoreCase) => L("VSync"),
        _ when TextIs(title, "Power, G-Sync and FPS", StringComparison.OrdinalIgnoreCase) => L("Other"),
        _ => title,
    };

    /// <summary>Section headings for the driver groups (the same titles Classic uses).</summary>
    private static string DriverGroupTitle(string group) => group switch
    {
        _ when TextIs(group, "VSync", StringComparison.OrdinalIgnoreCase) => L("VSync and latency"),
        _ when TextIs(group, "Other", StringComparison.OrdinalIgnoreCase) => L("Power, G-Sync and FPS"),
        _ => group,
    };

    /// <summary>
    /// Tabs DLSS / Streamline (mockup A): one card, "DLSS / Streamline" with the Streamline column's
    /// action buttons (apply defaults, restore) on the right, then Classic's columns (one per
    /// component, settings stacked) four across, Streamline below. Anything else the builder added
    /// (notes) follows the grid.
    /// </summary>
    internal void ArrangeDlss(StackPanel body)
    {
        var items = body.Children.ToList();
        body.Children.Clear();
        var columns = items.OfType<Grid>().FirstOrDefault(g => g.Children.OfType<StackPanel>().Count() >= 2);
        if (columns == null)
        {
            // Nothing to arrange (no DLSS files): just restyle what's there in a card
            var plain = new StackPanel { Spacing = 10 };
            foreach (var i in items) { TabsTheme.Restyle(i); plain.Children.Add(i); }
            if (!items.Any(i => i.Visibility == Visibility.Visible && i is not StackPanel { Children.Count: 0 }))
                plain.Children.Add(new TextBlock
                {
                    Text = L("No DLSS or Streamline files found in this game."),
                    FontSize = 13,
                    Foreground = TabsTheme.B(TabsTheme.TextSecondary),
                });
            body.Children.Add(TabsTheme.TitledCard("DLSS / Streamline", plain));
            return;
        }

        var read = ReadColumns(columns)
            .Select(f => f with { Group = TextIs(f.Group, "DLSS Super Resolution") ? L("Super Resolution") : f.Group })
            .ToList();

        // The Streamline column's button-only items are the section's actions (mockup header)
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var fieldItems = new List<ColumnField>();
        foreach (var f in read)
        {
            bool buttonOnly = f.Group == "Streamline" && IsButtonOnly(f.Control);
            if (buttonOnly)
            {
                TabsTheme.Detach(f.Control);
                TabsTheme.Restyle(f.Control);
                foreach (var b in Descendants<Button>(f.Control)) { b.Width = double.NaN; b.Height = 34; b.FontSize = 12; }
                if (f.Control is FrameworkElement fe) { fe.Width = double.NaN; fe.HorizontalAlignment = HorizontalAlignment.Right; }
                actions.Children.Add(f.Control);
            }
            else fieldItems.Add(f);
        }

        // Like Classic+: one column per component (SR, RR, FG, NR) with a heading and its settings
        // stacked underneath, four across; Streamline wraps to the row below, one column wide.
        string[] order = { "Super Resolution", "Ray Reconstruction", "Frame Generation", "Neural Rendering", "Streamline" };
        int OrderOf(string key) => Array.FindIndex(order, o => TextIs(key, o));
        var grid = new AutoFitGrid { MinColumnWidth = 200, MaxColumns = 4, ColumnSpacing = 24, RowSpacing = 20 };
        foreach (var group in fieldItems.GroupBy(f => f.Group)
                     .OrderBy(g => OrderOf(g.Key) is var i && i >= 0 ? i : order.Length))
        {
            var col = new StackPanel { Spacing = 10 };
            var head = TabsTheme.SectionHeading(group.Key);
            head.FontSize = 12;
            col.Children.Add(head);
            bool first = true;
            foreach (var f in group)
            {
                // The heading names the component, so the first (version) dropdown is just "Version";
                // an unlabelled button under the others (Multi Frame Gen, Deploy DLL) stays unlabelled
                string label = f.Label == null || (first && GenericLabels.Contains(f.Label))
                    ? (first ? L("Version") : "")
                    : f.Label;
                // An unlabelled button keeps a blank label row, so it lines up with the dropdowns
                // beside it (Multi Frame Gen next to Render Scale)
                var field = MakeField(label, f);
                if (label.Length == 0)
                {
                    if (f.Control is Button self) self.Height = 36;
                    foreach (var b in Descendants<Button>(f.Control)) b.Height = 36;
                }
                col.Children.Add(field);
                first = false;
            }
            grid.Children.Add(col);
        }

        var content = new StackPanel { Spacing = 14 };
        content.Children.Add(grid);
        foreach (var other in items)
        {
            if (ReferenceEquals(other, columns)) continue;
            TabsTheme.Restyle(other);
            content.Children.Add(other);
        }
        body.Children.Add(TabsTheme.TitledCard("DLSS / Streamline", content, actions.Children.Count > 0 ? actions : null));
    }

    // ── Neural Rendering: method cards + setup ────────────────────────────────

    private static string NrMethodDescription(string name) => name switch
    {
        _ when TextIs(name, "ShortFuse DLSS Tool")      => L("For most games with native DLSS (DX9, DX11, DX12, Vulkan)."),
        _ when TextIs(name, "DLSS5 Tool")               => L("For DX12 games with native DLSS."),
        _ when TextIs(name, "DLSS5 Tool + DX11 Bridge") => L("For DX11 and Vulkan games with native DLSS."),
        _ when TextIs(name, "DLSS5 Feeder")             => L("For games without DLSS, including OpenGL, DX9 and 32-bit games."),
        _ when TextIs(name, "GITC Uplift")              => L("For any game, no DLSS needed. Easy to set up in the ReShade menu and light on performance."),
        _ when TextIs(name, "NR Nexus")                 => L("NR Nexus: all-in-one DLSS 5 NR (RTX 20–50), DLSS SR/DLAA, Auto HDR, up to 8× multi-frame generation (VFG, XeSS-FG, DLSS-G, Frayxel-FG) and Reflex, covering almost all Windows game graphics APIs (32/64-bit), no native DLSS required."),
        _                                               => "",
    };

    /// <summary>
    /// <summary>
    /// Tabs / Spotlight Neural Rendering: a 2x2 card grid per method (with an Installed pill on the active
    /// method), a clean "Setup" card (version pickers without the redundant Method dropdown, status pills,
    /// primary action row, and an accented guide callout), an "Add-ons &amp; Options" card with structured
    /// rows for DLSS 5 Neural Sliders and method-specific toggles, and a subtle footer links bar.
    /// </summary>
    internal void ArrangeNeuralRendering(StackPanel body)
    {
        var installedMethodKey = body.Tag as string;
        var items = body.Children.ToList();
        body.Children.Clear();

        FrameworkElement? FindTagged(string tag) =>
            items.OfType<FrameworkElement>().FirstOrDefault(e => string.Equals(e.Tag as string, tag, StringComparison.Ordinal));

        var row1         = FindTagged("nr:row1") as Grid
                        ?? items.OfType<Grid>().FirstOrDefault(g => g.Children.OfType<StackPanel>().Any(sp => sp.Children.OfType<ComboBox>().Any()));
        var statusEl     = FindTagged("nr:status");
        var descEl       = FindTagged("nr:desc") as Border;
        var actionsEl    = FindTagged("nr:actions");
        var slidersEl    = FindTagged("nr:opt:sliders") as StackPanel;
        var launchpadEl  = FindTagged("nr:opt:launchpad") as StackPanel;
        var costScalerEl = FindTagged("nr:opt:costscaler") as StackPanel;
        var optNoteEl    = FindTagged("nr:opt:note");
        var linksEl      = FindTagged("nr:links");

        var consumed = new HashSet<UIElement>();
        void Mark(UIElement? el) { if (el != null) consumed.Add(el); }
        Mark(row1); Mark(statusEl); Mark(descEl); Mark(actionsEl);
        Mark(slidersEl); Mark(launchpadEl); Mark(costScalerEl); Mark(optNoteEl); Mark(linksEl);

        ComboBox? method = null;
        var setup = new StackPanel { Spacing = 14 };

        // 1. Version pickers (keep Method combo hidden in tree so method cards drive its SelectionChanged)
        if (row1 != null)
        {
            method = Descendants<ComboBox>(row1).FirstOrDefault(c => c.Items.OfType<ComboBoxItem>()
                .Any(i => TextIs(i.Content as string, "DLSS5 Feeder")));
            var grid = new AutoFitGrid { MinColumnWidth = 200, ColumnSpacing = 12, RowSpacing = 10 };
            var cols = row1.Children.OfType<FrameworkElement>().OrderBy(Grid.GetColumn).ToList();
            row1.Children.Clear();
            foreach (var col in cols)
            {
                if (col is not StackPanel sp) continue;
                bool isMethodCol = method != null && Descendants<ComboBox>(sp).Any(c => ReferenceEquals(c, method));
                if (isMethodCol)
                {
                    // Method cards above replace the dropdown — keep it collapsed so SelectionChanged still fires
                    sp.Visibility = Visibility.Collapsed;
                    setup.Children.Add(sp);
                    continue;
                }
                sp.Spacing = 6;
                sp.Margin = new Thickness(0);
                foreach (var child in sp.Children)
                {
                    if (child is TextBlock lt)
                    {
                        lt.FontSize = 12;
                        if (TabsTheme.ToneOf(lt.Foreground) is not (TabsTheme.Tone.Amber or TabsTheme.Tone.Red))
                            lt.Foreground = TabsTheme.B(TabsTheme.TextSecondary);
                        lt.TextTrimming = TextTrimming.CharacterEllipsis;
                    }
                    else
                    {
                        TabsTheme.Restyle(child);
                        StretchControl(child);
                    }
                }
                StretchControl(sp);
                grid.Children.Add(sp);
            }
            if (grid.Children.Count > 0)
                setup.Children.Add(grid);
        }

        // 2. Status pill strip (already styled as rounded pills — keep its colours intact)
        if (statusEl != null)
        {
            statusEl.Margin = new Thickness(0);
            setup.Children.Add(statusEl);
        }

        // 3. Primary action row (Install / Reinstall + cog + remove)
        if (actionsEl != null)
        {
            actionsEl.Margin = new Thickness(0);
            TabsTheme.Restyle(actionsEl);
            setup.Children.Add(actionsEl);
        }

        // 4. Styled guide / info callout with subtle left accent bar
        if (descEl != null)
        {
            var inner = descEl.Child;
            descEl.Child = null;
            if (inner != null)
            {
                TabsTheme.Restyle(inner);
                foreach (var tb in Descendants<TextBlock>(inner))
                {
                    tb.FontSize = 12;
                    tb.LineHeight = 18;
                    tb.Foreground = TabsTheme.B(TabsTheme.TextSecondary);
                }
                foreach (var hl in Descendants<HyperlinkButton>(inner))
                {
                    hl.FontSize = 12;
                    hl.Margin = new Thickness(0, 2, 0, 0);
                }
                var calloutGrid = new Grid { ColumnSpacing = 12 };
                calloutGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3) });
                calloutGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var accentBar = new Border
                {
                    Background = TabsTheme.B(TabsTheme.Accent),
                    CornerRadius = new CornerRadius(2),
                    Opacity = 0.75,
                };
                calloutGrid.Children.Add(accentBar);
                if (inner is FrameworkElement fe) { Grid.SetColumn(fe, 1); calloutGrid.Children.Add(fe); }
                descEl.Child = calloutGrid;
            }
            descEl.Background = TabsTheme.B(TabsTheme.PanelBg);
            descEl.BorderBrush = TabsTheme.B(TabsTheme.CardBorder);
            descEl.BorderThickness = new Thickness(1);
            descEl.CornerRadius = new CornerRadius(8);
            descEl.Padding = new Thickness(12, 10, 14, 10);
            descEl.Margin = new Thickness(0);
            setup.Children.Add(descEl);
        }

        // Fallback: any unexpected untagged items stay in Setup so nothing is ever dropped
        foreach (var item in items)
        {
            if (consumed.Contains(item)) continue;
            TabsTheme.Restyle(item);
            setup.Children.Add(item);
        }

        // 5. Add-ons & Options card (structured 2-column rows with subtitles + hairline dividers)
        var optionsStack = new StackPanel { Spacing = 0 };
        var hiddenOptions = new StackPanel { Visibility = Visibility.Collapsed };

        void AddOptionDivider()
        {
            if (optionsStack.Children.Count > 0)
                optionsStack.Children.Add(new Border
                {
                    Height = 1,
                    Background = TabsTheme.B(TabsTheme.CardBorder),
                    Opacity = 0.75,
                    Margin = new Thickness(0, 10, 0, 10),
                });
        }

        void AddStructuredOption(
            TextBlock label,
            string subtitle,
            ToggleSwitch toggle,
            TextBlock? statusText = null,
            string? linkText = null,
            string? linkUrl = null)
        {
            AddOptionDivider();
            label.FontSize = 13;
            label.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
            label.Foreground = TabsTheme.B(TabsTheme.TextPrimary);

            var titleRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            titleRow.Children.Add(label);
            if (!string.IsNullOrEmpty(linkText) && !string.IsNullOrEmpty(linkUrl))
            {
                titleRow.Children.Add(new HyperlinkButton
                {
                    Content = linkText,
                    NavigateUri = new Uri(linkUrl),
                    FontSize = 11.5,
                    Foreground = TabsTheme.B(TabsTheme.Link),
                    Padding = new Thickness(0),
                    VerticalAlignment = VerticalAlignment.Center,
                });
            }

            var left = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
            left.Children.Add(titleRow);
            left.Children.Add(new TextBlock
            {
                Text = subtitle,
                FontSize = 11.5,
                LineHeight = 16.5,
                Foreground = TabsTheme.B(TabsTheme.TextSecondary),
                TextWrapping = TextWrapping.Wrap,
            });

            var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
            if (statusText != null)
            {
                statusText.FontSize = 11.5;
                statusText.VerticalAlignment = VerticalAlignment.Center;
                right.Children.Add(statusText);
            }
            TabsTheme.Restyle(toggle);
            toggle.VerticalAlignment = VerticalAlignment.Center;
            right.Children.Add(toggle);

            var rowGrid = new Grid { ColumnSpacing = 14 };
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            rowGrid.Children.Add(left);
            Grid.SetColumn(right, 1);
            rowGrid.Children.Add(right);
            optionsStack.Children.Add(rowGrid);
        }

        void ExtractSimpleOption(StackPanel? row, string subtitle, string? linkText = null, string? linkUrl = null)
        {
            if (row == null) return;
            if (row.Visibility == Visibility.Collapsed)
            {
                hiddenOptions.Children.Add(row);
                return;
            }
            var kids = row.Children.ToList();
            row.Children.Clear();
            var label = kids.OfType<TextBlock>().FirstOrDefault();
            var toggle = kids.OfType<ToggleSwitch>().FirstOrDefault();
            var statusText = kids.OfType<TextBlock>().Skip(1).FirstOrDefault();
            if (label != null && toggle != null)
                AddStructuredOption(label, subtitle, toggle, statusText, linkText, linkUrl);
        }

        // DLSS 5 Neural Sliders (always first — available for every 64-bit NR method)
        ExtractSimpleOption(
            slidersEl,
            L("6 live in-game sliders & quick presets for DLSS 5 (Lighting, Shadows, Tone, Detail, Coolness, Warmness). 0 ms GPU overhead."),
            "GitHub →",
            Services.NeuralSlidersService.ReleasesPage);

        // GITC Uplift: iMMERSE Launchpad
        ExtractSimpleOption(
            launchpadEl,
            L("ReShade optical-flow motion vectors for GITC Uplift (by Marty McFly). On by default in games without DLSS."));

        // Cost Scaler + Foveated + ZZZ Load Order (packed into costScalerEl in Classic+)
        if (costScalerEl != null)
        {
            if (costScalerEl.Visibility == Visibility.Collapsed)
            {
                hiddenOptions.Children.Add(costScalerEl);
            }
            else
            {
                var kids = costScalerEl.Children.ToList();
                costScalerEl.Children.Clear();

                // Split out nested foveatedGroup if present
                var fovGroup = kids.OfType<StackPanel>().FirstOrDefault();
                if (fovGroup != null) kids.Remove(fovGroup);

                // First label + toggle + optional status = NR Cost Scaler
                var directToggles = kids.OfType<ToggleSwitch>().ToList();
                var directTexts = kids.OfType<TextBlock>().ToList();

                if (directTexts.Count >= 1 && directToggles.Count >= 1)
                {
                    var csLabel = directTexts[0];
                    var csToggle = directToggles[0];
                    var csStatus = directTexts.Count >= 2 && directToggles.Count == 1 ? directTexts[1]
                                 : directTexts.Count >= 3 ? directTexts[1] : null;
                    AddStructuredOption(
                        csLabel,
                        L("Runs the neural model at reduced resolution (default 75%) for lower GPU cost while keeping native detail."),
                        csToggle,
                        csStatus);
                }

                // Foveated toggle (DLSS5 Tool / Bridge)
                if (fovGroup != null)
                {
                    if (fovGroup.Visibility == Visibility.Visible)
                    {
                        var fk = fovGroup.Children.ToList();
                        fovGroup.Children.Clear();
                        var fl = fk.OfType<TextBlock>().FirstOrDefault();
                        var ft = fk.OfType<ToggleSwitch>().FirstOrDefault();
                        if (fl != null && ft != null)
                            AddStructuredOption(
                                fl,
                                L("FoveatedDLSS5 (by maximedgoulet): full-res centre, lower-res edges for large GPU savings, especially on ultrawide."),
                                ft);
                    }
                    else
                    {
                        hiddenOptions.Children.Add(fovGroup);
                    }
                }

                // ZZZ Load Order (ShortFuse)
                if (directToggles.Count >= 2 && directTexts.Count >= 2)
                {
                    var zzzLabel = directTexts[^1];
                    var zzzToggle = directToggles[1];
                    AddStructuredOption(
                        zzzLabel,
                        L("Deploys as zzz_renodx-dlss.addon64 so ShortFuse loads last after other ReShade add-ons."),
                        zzzToggle);
                }
            }
        }

        if (optNoteEl is TextBlock noteTb)
        {
            noteTb.FontSize = 11;
            noteTb.Foreground = TabsTheme.B(TabsTheme.TextMuted);
            noteTb.Margin = new Thickness(0, 8, 0, 0);
            optionsStack.Children.Add(noteTb);
        }
        if (hiddenOptions.Children.Count > 0)
            optionsStack.Children.Add(hiddenOptions);

        // Assemble outer layout: Method Cards → Setup → Add-ons & Options → Footer Links
        var outer = new StackPanel { Spacing = 14 };
        if (method != null)
        {
            var methods = new AutoFitGrid { MinColumnWidth = 260, ColumnSpacing = 10, RowSpacing = 10 };
            var options = method.Items.OfType<ComboBoxItem>().ToList();
            var greyedTip = TooltipText(method);
            for (int i = 0; i < options.Count; i++)
            {
                int idx = i;
                var opt = options[i];
                var name = opt.Content as string ?? "";
                var optKey = opt.Tag as string;
                bool selected = method.SelectedIndex == i;
                bool isInstalledMethod = !string.IsNullOrEmpty(installedMethodKey)
                    && string.Equals(optKey, installedMethodKey, StringComparison.Ordinal);

                var headerGrid = new Grid { ColumnSpacing = 8 };
                headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var title = new TextBlock
                {
                    Text = name,
                    FontSize = 15,
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    Foreground = TabsTheme.B(TabsTheme.TextPrimary),
                    TextWrapping = TextWrapping.Wrap,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                headerGrid.Children.Add(title);
                if (isInstalledMethod)
                {
                    var badge = new Border
                    {
                        CornerRadius = new CornerRadius(10),
                        Padding = new Thickness(8, 2, 8, 2),
                        BorderThickness = new Thickness(1),
                        Background = TabsTheme.B(TabsTheme.GreenPill.Bg),
                        BorderBrush = TabsTheme.B(TabsTheme.GreenPill.Border),
                        VerticalAlignment = VerticalAlignment.Center,
                        Child = new TextBlock
                        {
                            Text = L("Installed"),
                            FontSize = 10.5,
                            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                            Foreground = TabsTheme.B(TabsTheme.GreenPill.Fg),
                        },
                    };
                    Grid.SetColumn(badge, 1);
                    headerGrid.Children.Add(badge);
                }

                var desc = new TextBlock
                {
                    Text = NrMethodDescription(name),
                    FontSize = 12.5,
                    LineHeight = 18.5,
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = TabsTheme.B(TabsTheme.TextSecondary),
                };
                var pick = new Button
                {
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    Content = selected ? L("Selected") : L("Select"),
                };
                TabsTheme.Apply(pick, selected ? TabsTheme.GreenButton : TabsTheme.BlueButton, height: 34);
                pick.IsEnabled = opt.IsEnabled && !selected;
                pick.Click += (s, e) => method.SelectedIndex = idx;

                var cardBody = new Grid { RowSpacing = 8 };
                cardBody.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                cardBody.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                cardBody.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                cardBody.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                cardBody.Children.Add(headerGrid);
                Grid.SetRow(desc, 1); cardBody.Children.Add(desc);
                Grid.SetRow(pick, 3); cardBody.Children.Add(pick);
                var card = TabsTheme.MakeCard(cardBody);
                if (selected)
                {
                    card.BorderBrush = TabsTheme.B(TabsTheme.Accent);
                    card.BorderThickness = new Thickness(1.5);
                }
                method.SelectionChanged += (_, _) =>
                {
                    bool active = method.SelectedIndex == idx;
                    pick.Content = active ? L("Selected") : L("Select");
                    TabsTheme.Apply(pick, active ? TabsTheme.GreenButton : TabsTheme.BlueButton, height: 34);
                    pick.IsEnabled = opt.IsEnabled && !active;
                    card.BorderBrush = TabsTheme.B(active ? TabsTheme.Accent : TabsTheme.CardBorder);
                    card.BorderThickness = new Thickness(active ? 1.5 : 1);
                };
                if (!opt.IsEnabled)
                {
                    card.Opacity = 0.5;
                    if (greyedTip != null) ToolTipService.SetToolTip(card, greyedTip);
                }
                methods.Children.Add(card);
            }
            outer.Children.Add(methods);
        }

        outer.Children.Add(TabsTheme.TitledCard(L("Setup"), setup));
        if (optionsStack.Children.Count > 0)
            outer.Children.Add(TabsTheme.TitledCard(L("Add-ons & Options"), optionsStack));

        if (linksEl != null)
        {
            linksEl.Margin = new Thickness(4, 0, 4, 0);
            foreach (var hl in Descendants<HyperlinkButton>(linksEl))
            {
                hl.FontSize = 11;
                hl.Foreground = TabsTheme.B(TabsTheme.TextMuted);
            }
            outer.Children.Add(linksEl);
        }

        body.Children.Add(outer);
    }

    private static bool IsButtonOnly(UIElement el) =>
        el is Button || (Descendants<Button>(el).Any() && !Descendants<ComboBox>(el).Any() && !Descendants<TextBox>(el).Any());

    private static IEnumerable<T> Descendants<T>(UIElement root) where T : class
    {
        if (root is T t) yield return t;
        IEnumerable<UIElement> kids = root switch
        {
            Panel p => p.Children,
            Border { Child: { } c } => new[] { c },
            ContentControl { Content: UIElement cc } => new[] { cc },
            _ => Array.Empty<UIElement>(),
        };
        foreach (var k in kids)
            foreach (var d in Descendants<T>(k)) yield return d;
    }
}
