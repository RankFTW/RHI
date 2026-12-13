// DetailLayoutHost.LayoutEditor.cs -- "Edit layout" (the games list's cog): every Spotlight section gets a cover that
// can be dragged to another place, lines between and under sections that change their size, and a bar with Add
// section, Undo, Reset layout and Done. Off, nothing can be moved by accident. Changes are saved as they're made.
// Dragging, and moving with a controller or the keyboard, is in DetailLayoutHost.LayoutEditor.Drag.cs; the layout
// itself is Services/SpotlightPageLayout.cs.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using RenoDXCommander.Controls;
using RenoDXCommander.Services;
using Windows.Foundation;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

internal sealed partial class DetailLayoutHost
{
    /// <summary>What Undo puts back.</summary>
    private sealed record EditState(string Layout, string Cards, SpotlightPageAlign Align, double CardsWidth, double PageWidth, double HeroHeight);

    private const double EditStep = 40; // one press of a controller button, when changing a size

    private bool _editing;
    private Grid? _editLayer;      // over the page and the column beside it: the bar, the line, the dragged section's name
    private Canvas? _editCanvas;
    private Border? _editBar;
    private Button? _editUndoBtn;
    private readonly Dictionary<string, BlockCover> _covers = new(StringComparer.Ordinal);
    private readonly Stack<EditState> _editUndo = new();
    private string? _editPartsFor;
    private bool _editSizing;      // a grip is being dragged: rebuilding the parts would end it

    internal bool IsEditing => _editing;
    /// <summary>Space under the page for the edit bar.</summary>
    internal double EditBarRoom => _editing ? 84 : 0;

    internal void SetEditing(bool on)
    {
        if (on == _editing) return;
        if (on && (!IsSpotlight || _window.ViewModel.SelectedGame == null || _window.ContentColumn == null)) return;
        try
        {
            if (on) ClosePanel();
            else CancelMove();
            _editing = on;
            CrashReporter.Log($"[DetailLayoutHost.LayoutEditor] {(on ? "Editing" : "Done")}: {PageLayout}");
            if (on)
            {
                EnsureEditLayer();
                _window.ContentColumn!.Children.Add(_editLayer!);
            }
            else
            {
                _editUndo.Clear();
                ClearEditParts();
                if (_editLayer != null) _window.ContentColumn?.Children.Remove(_editLayer);
                _window.ViewModel.SaveSettingsPublic();
            }
            UpdateEditBar();
            _window.UpdateDetailPanelWidth(); // the room for the bar; calls RefreshEditParts
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DetailLayoutHost.SetEditing] {ex.GetType().Name}: {ex.Message}");
        }
    }

    // ── The bar ───────────────────────────────────────────────────────────────

    private void EnsureEditLayer()
    {
        if (_editLayer != null) return;
        _editCanvas = new Canvas { IsHitTestVisible = false };
        _editUndoBtn = EditButton(L("Undo"), UndoEdit);
        var add = EditButton(L("Add section"), null);
        add.Click += (_, _) => ShowAddMenu(add);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        buttons.Children.Add(add);
        buttons.Children.Add(_editUndoBtn);
        buttons.Children.Add(EditButton(L("Reset layout"), ResetEdit));
        buttons.Children.Add(EditButton(L("Done"), () => SetEditing(false), TabsTheme.GreenButton));
        var row = new WrapPanel { HorizontalSpacing = 18, VerticalSpacing = 8 };
        var hint = CardNote(L("Drag a section to move it. Drag a line to change a size."), 13);
        hint.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(hint);
        row.Children.Add(buttons);
        _editBar = new Border
        {
            Background = TabsTheme.B(TabsTheme.PanelBg),
            BorderBrush = TabsTheme.B(TabsTheme.Accent),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(18, 12, 12, 12),
            Margin = new Thickness(16, 0, 16, 18),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Child = row,
        };
        _editLayer = new Grid();
        Canvas.SetZIndex(_editLayer, 30);
        _editLayer.Children.Add(_editCanvas);
        _editLayer.Children.Add(_editBar);
    }

    private static Button EditButton(string text, Action? click, TabsTheme.Look? look = null)
    {
        var b = new Button { Content = text };
        TabsTheme.Apply(b, look ?? TabsTheme.IconButton, height: 34);
        if (click != null) b.Click += (_, _) => click();
        return b;
    }

    private void UpdateEditBar()
    {
        if (_editUndoBtn != null) _editUndoBtn.IsEnabled = _editUndo.Count > 0;
    }

    private void ShowAddMenu(Button anchor)
    {
        var menu = new MenuFlyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.Top };
        foreach (var key in SpotlightPageLayout.Keys.Where(k => !BlockShown(k)))
        {
            bool available = !SpotlightPageLayout.IsCard(key) || CardAvailable(key);
            var item = new MenuFlyoutItem
            {
                Text = available ? BlockTitle(key) : L("{0} (turned off in Settings)", BlockTitle(key)),
                IsEnabled = available,
            };
            item.Click += (_, _) => ShowBlock(key, true);
            menu.Items.Add(item);
        }
        if (menu.Items.Count == 0) menu.Items.Add(new MenuFlyoutItem { Text = L("Every section is already on show"), IsEnabled = false });
        menu.ShowAt(anchor);
    }

    // ── Changes ───────────────────────────────────────────────────────────────

    private EditState EditStateNow()
    {
        var s = _window.ViewModel.Settings;
        return new(s.SpotlightPageLayout, s.SpotlightCards, s.SpotlightPageAlign, s.SpotlightCardsWidth, s.SpotlightPageWidth, s.SpotlightHeroHeight);
    }

    /// <summary>After a change: remembers what it was for Undo (when it did change something) and saves.</summary>
    private void EditDone(EditState before, string what)
    {
        if (EditStateNow() == before) return;
        _editUndo.Push(before);
        UpdateEditBar();
        _window.ViewModel.SaveSettingsPublic();
        CrashReporter.Log($"[DetailLayoutHost.LayoutEditor] {what}: {PageLayout}");
    }

    private void UndoEdit()
    {
        CancelMove();
        if (!_editUndo.TryPop(out var state)) return;
        ApplyEditState(state);
        UpdateEditBar();
        _window.ViewModel.SaveSettingsPublic();
        CrashReporter.Log($"[DetailLayoutHost.LayoutEditor] Undo: {PageLayout}");
    }

    private void ApplyEditState(EditState state)
    {
        var s = _window.ViewModel.Settings;
        s.SpotlightPageLayout = state.Layout;
        s.SpotlightPageAlign = state.Align;
        s.SpotlightCardsWidth = state.CardsWidth;
        s.SpotlightPageWidth = state.PageWidth;
        if (s.SpotlightHeroHeight != state.HeroHeight) _setHeroHeight?.Invoke(state.HeroHeight);
        if (s.SpotlightCards != state.Cards)
        {
            s.SpotlightCards = state.Cards;
            RefreshCards();
            ShowLoadedAchievements();
        }
        _window.UpdateDetailPanelWidth();
    }

    /// <summary>Every section back where RHI puts it, at automatic sizes. Which cards are on stays as it is.</summary>
    private void ResetEdit()
    {
        CancelMove();
        var before = EditStateNow();
        ApplyEditState(before with { Layout = "", CardsWidth = 0, PageWidth = 0, HeroHeight = 0 });
        EditDone(before, "Reset");
    }

    private void ShowBlock(string key, bool show)
    {
        CancelMove();
        if (key == SpotlightPageLayout.Hero) return; // it has the Launch button
        var before = EditStateNow();
        if (SpotlightPageLayout.IsCard(key)) SetCard(key, show);
        else
        {
            if (show) PageLayout.Hidden.Remove(key);
            else PageLayout.Hidden.Add(key);
            PageLayoutChanged();
        }
        EditDone(before, $"{key} {(show ? "added" : "hidden")}");
    }

    // ── Covers and grips ──────────────────────────────────────────────────────

    private void ClearEditParts()
    {
        _editPartsFor = null;
        _covers.Clear();
        _pagePanel?.SetExtras(Array.Empty<(FrameworkElement, Func<Rect>)>());
        _sidePanel?.SetExtras(Array.Empty<(FrameworkElement, Func<Rect>)>());
        foreach (var key in SpotlightPageLayout.Keys)
            if (BlockRoot(key) is { } root) root.IsHitTestVisible = true;
    }

    /// <summary>Makes the covers and grips for the sections as they're placed now (ArrangeBlocks, after every change).</summary>
    private void RefreshEditParts()
    {
        if (!_editing || _editSizing || _pagePanel == null) return;
        if (_window.ViewModel.SelectedGame == null) { SetEditing(false); return; }
        var parts = string.Join("|", _pagePanel.Rows.Concat(_sidePanel?.Rows ?? Array.Empty<BlockPanel.Row>())
            .Select(r => (r.Side ? "side" : "") + string.Join(",", r.Columns.Select(c => string.Join("+", c.Items.Select(i => $"{i.Key}.{i.Root.GetHashCode()}"))))))
            + CardsBeside + CardsLeft + _window.ViewModel.Settings.SpotlightPageAlign;
        if (parts == _editPartsFor) return;
        var focused = FocusedBlock;
        ClearEditParts();
        _editPartsFor = parts;
        _pagePanel.SetExtras(MakeEditParts(_pagePanel, page: true));
        if (CardsBeside) _sidePanel?.SetExtras(MakeEditParts(_sidePanel, page: false));
        if (focused != null)
            _window.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => FocusCover(focused));
    }

    /// <summary>Focus on a section's cover; the banner's when that one isn't there.</summary>
    internal void FocusCover(string? key)
    {
        if (!_editing) return;
        var cover = key != null && _covers.TryGetValue(key, out var c) ? c : _covers.GetValueOrDefault(SpotlightPageLayout.Hero);
        cover?.Focus(FocusState.Keyboard);
    }

    private List<(FrameworkElement, Func<Rect>)> MakeEditParts(BlockPanel panel, bool page)
    {
        var parts = new List<(FrameworkElement, Func<Rect>)>();
        var none = new Rect(0, 0, 0, 0);
        var grips = new List<(FrameworkElement, Func<Rect>)>(); // above all covers
        foreach (var row in panel.Rows)
        {
            foreach (var item in row.Columns.SelectMany(c => c.Items))
            {
                item.Root.IsHitTestVisible = false; // its cover takes the clicks (and controller focus)
                var cover = MakeCover(item.Key);
                _covers[item.Key] = cover;
                // The tile sections have no frame of their own: a little room round them, inside the gap to the next one
                double room = item.Key == SpotlightPageLayout.Hero || SpotlightPageLayout.IsCard(item.Key) ? 0 : 7;
                parts.Add((cover, () => panel.PlaceOf(item.Key) is { } r ? new Rect(r.X - room, r.Y - room, r.Width + room * 2, r.Height + room * 2) : none));
                if (item.Key == SpotlightPageLayout.Hero || SpotlightPageLayout.Scrolling.Contains(item.Key))
                    grips.Add((MakeHeightGrip(panel, item.Key, page), () => panel.PlaceOf(item.Key) is { } r
                        ? new Rect(r.X, Math.Max(0, r.Bottom - 7), r.Width, 14) : none));
            }
            for (int i = 0; i + 1 < row.Columns.Count; i++)
            {
                string first = row.Columns[i].Items[0].Key;
                grips.Add((MakeColumnGrip(panel, row, i), () =>
                {
                    var shown = panel.ShownRows.FirstOrDefault(r => r.Row.Columns.SelectMany(c => c.Items).Any(x => x.Key == first));
                    return shown.Row == null || shown.Stacked || panel.PlaceOf(first) is not { } r ? none
                        : new Rect(r.Right, shown.Bounds.Y, panel.ColumnGap, shown.Bounds.Height);
                }));
            }
        }
        if (page)
        {
            // The page's free edges; the one facing the column beside it has that column's own grip
            var align = _window.ViewModel.Settings.SpotlightPageAlign;
            foreach (bool left in new[] { true, false })
            {
                if (CardsBeside ? left == CardsLeft : align == (left ? SpotlightPageAlign.Left : SpotlightPageAlign.Right)) continue;
                grips.Add((MakePageGrip(left), () => new Rect(left ? -20 : panel.ContentSize.Width + 4, 0, 16, panel.ContentSize.Height)));
            }
        }
        parts.AddRange(grips);
        return parts;
    }

    private BlockCover MakeCover(string key)
    {
        var name = BlockTitle(key);
        var root = new Grid
        {
            Background = TabsTheme.B("#400B0F17"),
            BorderBrush = TabsTheme.B(TabsTheme.Accent),
            BorderThickness = new Thickness(2),
            CornerRadius = new CornerRadius(16),
        };
        root.Children.Add(new Border
        {
            Background = TabsTheme.B(TabsTheme.PanelBg),
            BorderBrush = TabsTheme.B(TabsTheme.Accent),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 5, 12, 6),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = name,
                FontSize = 14,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = TabsTheme.B(TabsTheme.TextPrimary),
            },
        });
        if (key != SpotlightPageLayout.Hero)
        {
            var hide = TabsTheme.MakeIconButton(TabsTheme.GlyphClose, TabsTheme.IconButton, 10);
            hide.Width = hide.Height = hide.MinHeight = 28;
            hide.Margin = new Thickness(10);
            hide.HorizontalAlignment = HorizontalAlignment.Right;
            hide.VerticalAlignment = VerticalAlignment.Top;
            hide.IsTabStop = false; // keyboard: Delete, controller: X
            var tip = L("Hide this section. Add section brings it back.");
            ToolTipService.SetToolTip(hide, tip);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(hide, tip);
            hide.Click += (_, _) => ShowBlock(key, false);
            root.Children.Add(hide);
        }
        var cover = new BlockCover(key) { Content = root };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(cover, name);
        HookCover(cover);
        return cover;
    }

    // ── Sizes ─────────────────────────────────────────────────────────────────

    private ResizeGrip MakeEditGrip(bool horizontal, string tip, string what, Action start, Action<double> change, Action reset)
    {
        var grip = new ResizeGrip(16, horizontal) { Reference = () => _window.LayoutRoot, RestOpacity = 0.9 };
        if (horizontal) grip.Width = double.NaN; else grip.Height = double.NaN; // as large as the place it's given
        ToolTipService.SetToolTip(grip, tip);
        EditState before = EditStateNow();
        grip.DragStarted += () =>
        {
            CancelMove();
            before = EditStateNow();
            _editSizing = true;
            start();
        };
        grip.DragDelta += change;
        grip.DragCompleted += () =>
        {
            _editSizing = false;
            EditDone(before, what);
            _window.UpdateDetailPanelWidth();
        };
        grip.Reset += () =>
        {
            before = EditStateNow();
            reset();
            EditDone(before, what + " reset");
        };
        return grip;
    }

    private ResizeGrip MakeColumnGrip(BlockPanel panel, BlockPanel.Row row, int left)
    {
        string a = row.Columns[left].Items[0].Key, b = row.Columns[left + 1].Items[0].Key;
        double startA = 0, startB = 0;
        return MakeEditGrip(horizontal: true, L("Drag to change the widths. Double-click to make them the same."), "Column width",
            () => (startA, startB) = (panel.PlaceOf(a)?.Width ?? 0, panel.PlaceOf(b)?.Width ?? 0),
            dx => SetColumnWidths(panel, a, b, startA, startB, dx / (panel == _sidePanel ? 1 : _window.PageScale)),
            () =>
            {
                if (PageLayout.ColumnsOf(a) is not { } at) return;
                foreach (var c in at.Columns) c.Share = 100;
                PageLayoutChanged();
            });
    }

    /// <summary>Moves the line between two columns: <paramref name="by"/> goes from the right one to the left one. The other columns keep their width.</summary>
    private void SetColumnWidths(BlockPanel panel, string left, string right, double leftWidth, double rightWidth, double by)
    {
        if (PageLayout.ColumnsOf(left) is not { } l || PageLayout.ColumnsOf(right) is not { } r || l.Columns != r.Columns || leftWidth <= 0 || rightWidth <= 0) return;
        var row = l.Columns;
        double Least(int column) => row[column].Keys.Where(BlockShown).Select(SpotlightBlockMath.MinColumnWidth).DefaultIfEmpty(0).Max();
        double both = leftWidth + rightWidth, most = both - Least(r.Index);
        if (most < Least(l.Index)) return;
        double width = Math.Clamp(leftWidth + by, Least(l.Index), most);
        // Shares from the row as it's drawn, so the columns that aren't touched stay put (a hidden one keeps its part)
        var drawn = row.Select(c => c.Keys.FirstOrDefault(BlockShown) is { } key ? panel.PlaceOf(key)?.Width ?? 0 : 0).ToList();
        drawn[l.Index] = width;
        drawn[r.Index] = both - width;
        double shares = row.Where((_, i) => drawn[i] > 0).Sum(c => c.Share), sum = drawn.Sum();
        for (int i = 0; i < row.Count; i++)
            if (drawn[i] > 0) row[i].Share = drawn[i] / sum * shares;
        double total = row.Sum(c => c.Share);
        foreach (var column in row) column.Share = Math.Max(5, Math.Round(column.Share / total * 1000, 1));
        PageLayoutChanged();
    }

    private ResizeGrip MakeHeightGrip(BlockPanel panel, string key, bool page)
    {
        double start = 0;
        return MakeEditGrip(horizontal: false, L("Drag to change the height. Double-click for automatic."), key + " height",
            () => start = panel.PlaceOf(key)?.Height ?? 0,
            dy => SetBlockHeight(key, start + dy / (page ? _window.PageScale : 1)),
            () => SetBlockHeight(key, 0));
    }

    /// <summary>0 = automatic.</summary>
    private void SetBlockHeight(string key, double height)
    {
        if (key == SpotlightPageLayout.Hero) { _setHeroHeight?.Invoke(height); return; }
        if (height <= 0) PageLayout.Heights.Remove(key);
        else PageLayout.Heights[key] = Math.Round(Math.Clamp(height, SpotlightPageLayout.MinHeight, SpotlightPageLayout.MaxHeight));
        PageLayoutChanged();
    }

    private ResizeGrip MakePageGrip(bool left)
    {
        double start = 0, speed = 1;
        return MakeEditGrip(horizontal: true, L("Drag to change the width of the page. Double-click for automatic."), "Page width",
            () =>
            {
                start = _window.DetailPanel.ActualWidth;
                // Centred, half of what the page gains goes to each side: twice as much keeps the edge under the pointer
                speed = _window.ViewModel.Settings.SpotlightPageAlign == SpotlightPageAlign.Center ? 2 : 1;
            },
            dx => SetPageWidth(start + (left ? -dx : dx) * speed / _window.PageScale),
            () => SetPageWidth(0));
    }

    /// <summary>0 = automatic.</summary>
    private void SetPageWidth(double width)
    {
        double room = (_window.ContentColumn?.ActualWidth ?? SpotlightPageLayout.MaxPageWidth) / _window.PageScale;
        _window.ViewModel.Settings.SpotlightPageWidth = width <= 0 ? 0
            : Math.Round(Math.Clamp(width, SpotlightPageLayout.MinPageWidth, Math.Max(SpotlightPageLayout.MinPageWidth, room)));
        _window.UpdateDetailPanelWidth();
    }

    /// <summary>Controller: the focused section one step wider / narrower or taller / shorter.</summary>
    internal void StepSize(string key, int dx, int dy)
    {
        if (_moveKey != null) return;
        var before = EditStateNow();
        bool side = CardsBeside && PageLayout.IsInSide(key);
        var panel = side ? _sidePanel : _pagePanel;
        if (panel?.PlaceOf(key) is not { } place) return;
        if (dy != 0)
        {
            if (key == SpotlightPageLayout.Hero || SpotlightPageLayout.Scrolling.Contains(key)) SetBlockHeight(key, place.Height + dy * EditStep);
        }
        else if (side)
        {
            if (PageLayout.ColumnsOf(key) is not { } at || (dx > 0 && _cardsPlace.CardsWidth + EditStep > SideRoom)) return;
            // Its own column; the others beside the page keep their width
            var widths = PageLayout.SideWidths(PageLayout.SavedSideWidth(_cardsPlace.CardsWidth, BlockShown));
            widths[at.Columns[at.Index]] = Math.Clamp(place.Width + dx * EditStep, SpotlightCardsLayout.MinWidth, SpotlightCardsLayout.MaxWidth);
            _window.ViewModel.Settings.SpotlightCardsWidth = Math.Round(PageLayout.SetSideWidths(widths));
            PageLayoutChanged();
        }
        else
        {
            var shown = panel.ShownRows.FirstOrDefault(r => r.Row.Columns.Any(c => c.Items.Any(i => i.Key == key)));
            if (shown.Row is { Columns.Count: > 1 } row && !shown.Stacked)
            {
                var columns = row.Columns.ToList();
                int index = columns.FindIndex(c => c.Items.Any(i => i.Key == key));
                bool last = index == columns.Count - 1; // the last one grows to the left
                string l = columns[last ? index - 1 : index].Items[0].Key, r = columns[last ? index : index + 1].Items[0].Key;
                SetColumnWidths(panel, l, r, panel.PlaceOf(l)?.Width ?? 0, panel.PlaceOf(r)?.Width ?? 0, dx * EditStep * (last ? -1 : 1));
            }
            else SetPageWidth(_window.DetailPanel.ActualWidth + dx * EditStep);
        }
        EditDone(before, key + " size");
    }
}
