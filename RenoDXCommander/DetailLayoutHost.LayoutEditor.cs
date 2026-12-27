// DetailLayoutHost.LayoutEditor.cs -- "Edit layout" (the games list's cog): every Spotlight section gets a cover that
// can be dragged to another place, lines beside and under sections that change their size, and a bar with Add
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
    private sealed record EditState(string Layout, string Cards, double PageWidth, double HeroHeight);

    private const double SnapNear = 10; // a dragged bottom edge this close to a line jumps to it
    private const double EditStep = 40; // one press of a controller button, when changing a size

    private bool _editing;
    private bool _bgEditing;       // dragging/zooming the Spotlight background image inside Edit layout mode
    private Grid? _editLayer;      // over the page: the bar, the place to drop, the dragged section's name
    private Canvas? _editCanvas;
    private Border? _bgEditSurface;
    private Border? _editBar;
    private TextBlock? _editHint;
    private Button? _editAddBtn;
    private Button? _editUndoBtn;
    private Button? _editResetBtn;
    private Button? _editBgBtn;
    private Button? _editBgZoomOutBtn;
    private Button? _editBgZoomInBtn;
    private Button? _editBgResetBtn;
    private readonly Dictionary<string, BlockCover> _covers = new(StringComparer.Ordinal);
    private readonly Stack<EditState> _editUndo = new();
    private string? _editPartsFor;
    private bool _editSizing;      // a grip is being dragged: rebuilding the parts would end it

    internal bool IsEditing => _editing;
    /// <summary>Space under a page that scrolls, for the edit bar (BlockPanel.EndRoom).</summary>
    internal double EditBarRoom => _editing ? 84 : 0;

    internal void SetEditing(bool on)
    {
        if (on == _editing) return;
        if (on && (!IsSpotlight || _window.ViewModel.SelectedGame == null || _window.ContentColumn == null)) return;
        try
        {
            if (on) ClosePanel();
            else
            {
                SetBgEditing(false);
                CancelMove();
            }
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
        _bgEditSurface = BuildBgEditSurface();
        _editUndoBtn = EditButton(L("Undo"), UndoEdit);
        _editAddBtn = EditButton(L("Add section"), null);
        _editAddBtn.Click += (_, _) => ShowAddMenu(_editAddBtn);
        _editResetBtn = EditButton(L("Reset layout"), ResetEdit);
        _editBgBtn = EditButton(L("Move background"), () => SetBgEditing(!_bgEditing));
        _editBgZoomOutBtn = EditButton("−", () => AdjustBgZoom(-0.1));
        ToolTipService.SetToolTip(_editBgZoomOutBtn, L("Zoom out background"));
        _editBgZoomInBtn = EditButton("+", () => AdjustBgZoom(0.1));
        ToolTipService.SetToolTip(_editBgZoomInBtn, L("Zoom in background"));
        _editBgResetBtn = EditButton(L("Reset background"), ResetBgTransform);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        buttons.Children.Add(_editAddBtn);
        buttons.Children.Add(_editUndoBtn);
        buttons.Children.Add(_editResetBtn);
        buttons.Children.Add(_editBgBtn);
        buttons.Children.Add(_editBgZoomOutBtn);
        buttons.Children.Add(_editBgZoomInBtn);
        buttons.Children.Add(_editBgResetBtn);
        buttons.Children.Add(EditButton(L("Done"), () => SetEditing(false), TabsTheme.GreenButton));
        var row = new WrapPanel { HorizontalSpacing = 18, VerticalSpacing = 8 };
        _editHint = CardNote(L("Drag a section to move it. Drag a line to change a size."), 13);
        _editHint.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(_editHint);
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
        MakeBarMovable(_editBar);
        _editLayer = new Grid();
        Canvas.SetZIndex(_editLayer, 30);
        _editLayer.SizeChanged += (_, _) => KeepBarInside();
        _editLayer.Children.Add(_bgEditSurface);
        _editLayer.Children.Add(_editCanvas);
        _editLayer.Children.Add(_editBar);
    }

    private (string? ArtKey, bool IsCustomBackdrop) CurrentBgTransformTarget()
    {
        var s = _window.ViewModel.Settings;
        bool isCustom = string.Equals(s.SpotlightBackdropMode, "Custom", StringComparison.OrdinalIgnoreCase);
        var artKey = _window.ViewModel.SelectedGame is { } card ? MainWindow.ArtKey(card) : null;
        return (artKey, isCustom);
    }

    private Border BuildBgEditSurface()
    {
        var surface = new Border
        {
            Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent),
            Visibility = Visibility.Collapsed,
        };
        uint? pointerId = null;
        Point dragStart = default;
        double startPanX = 0, startPanY = 0, curZoom = 1.0;

        surface.PointerPressed += (_, e) =>
        {
            if (!_bgEditing || !e.GetCurrentPoint(surface).Properties.IsLeftButtonPressed) return;
            if (!surface.CapturePointer(e.Pointer)) return;
            pointerId = e.Pointer.PointerId;
            dragStart = e.GetCurrentPoint(surface).Position;
            var (artKey, isCustom) = CurrentBgTransformTarget();
            (startPanX, startPanY, curZoom) = _window.ViewModel.Settings.GetSpotlightArtTransform(artKey, isCustom);
            DimBar(true);
            e.Handled = true;
        };
        surface.PointerMoved += (_, e) =>
        {
            if (pointerId != e.Pointer.PointerId || !_bgEditing) return;
            var pos = e.GetCurrentPoint(surface).Position;
            double refW = Math.Max(200, surface.ActualWidth);
            double refH = Math.Max(200, surface.ActualHeight);
            if (_window.ViewModel.Settings.SpotlightBackdropMode == "Off" && _heroImage is { ActualWidth: > 100, ActualHeight: > 50 })
            {
                refW = _heroImage.ActualWidth;
                refH = _heroImage.ActualHeight;
            }
            double panX = startPanX + (pos.X - dragStart.X) / refW;
            double panY = startPanY + (pos.Y - dragStart.Y) / refH;
            ApplyBgTransform(panX, panY, curZoom, saveNow: false);
            e.Handled = true;
        };
        surface.PointerReleased += (_, e) =>
        {
            if (pointerId != e.Pointer.PointerId) return;
            pointerId = null;
            surface.ReleasePointerCapture(e.Pointer);
            DimBar(false);
            _window.ViewModel.SaveSettingsPublic();
            e.Handled = true;
        };
        surface.PointerCaptureLost += (_, _) =>
        {
            if (pointerId == null) return;
            pointerId = null;
            DimBar(false);
            _window.ViewModel.SaveSettingsPublic();
        };
        surface.PointerWheelChanged += (_, e) =>
        {
            if (!_bgEditing) return;
            int delta = e.GetCurrentPoint(surface).Properties.MouseWheelDelta;
            if (delta == 0) return;
            AdjustBgZoom(delta > 0 ? 0.1 : -0.1);
            e.Handled = true;
        };
        surface.DoubleTapped += (_, e) =>
        {
            if (!_bgEditing) return;
            ResetBgTransform();
            e.Handled = true;
        };
        return surface;
    }

    private void SetBgEditing(bool on)
    {
        if (on == _bgEditing) return;
        _bgEditing = on;
        if (_bgEditSurface != null)
            _bgEditSurface.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (_pagePanel != null)
        {
            // Dim the page cards while positioning a full-window background so the wallpaper is clearly visible;
            // keep the hero banner crisp when editing the framed hero banner itself (BackdropMode == Off).
            bool fullBg = _window.ViewModel.Settings.SpotlightBackdropMode is "Fullscreen" or "Bleed" or "Custom";
            _pagePanel.Opacity = (on && fullBg) ? 0.22 : 1.0;
            _pagePanel.IsHitTestVisible = !on;
        }
        foreach (var cover in _covers.Values)
            cover.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        if (!on)
            _window.ViewModel.SaveSettingsPublic();
        UpdateEditBar();
    }

    private void AdjustBgZoom(double delta)
    {
        var (artKey, isCustom) = CurrentBgTransformTarget();
        var (panX, panY, zoom) = _window.ViewModel.Settings.GetSpotlightArtTransform(artKey, isCustom);
        ApplyBgTransform(panX, panY, Math.Round(Math.Clamp(zoom + delta, 1.0, 3.0), 2), saveNow: true);
    }

    private void ResetBgTransform() => ApplyBgTransform(0, 0, 1.0, saveNow: true);

    private void ApplyBgTransform(double panX, double panY, double zoom, bool saveNow)
    {
        var (artKey, isCustom) = CurrentBgTransformTarget();
        _window.ViewModel.Settings.SetSpotlightArtTransform(artKey, isCustom, panX, panY, zoom);
        if (!isCustom) ApplyHeroArtTransform();
        _window.ApplySpotlightBackdropTransform();
        UpdateEditBar();
        if (saveNow) _window.ViewModel.SaveSettingsPublic();
    }

    /// <summary>The bar lies over the page: it can be dragged off what it covers.</summary>
    private void MakeBarMovable(Border bar)
    {
        var at = new Microsoft.UI.Xaml.Media.TranslateTransform();
        bar.RenderTransform = at;
        ToolTipService.SetToolTip(bar, L("Drag the bar if it's in the way."));
        Point from = default;
        uint? pointer = null;
        bar.PointerPressed += (_, e) =>
        {
            if (!bar.CapturePointer(e.Pointer)) return;
            pointer = e.Pointer.PointerId;
            var p = e.GetCurrentPoint(_editLayer).Position;
            from = new Point(p.X - at.X, p.Y - at.Y);
            e.Handled = true;
        };
        bar.PointerMoved += (_, e) =>
        {
            if (pointer != e.Pointer.PointerId || _editLayer == null) return;
            var p = e.GetCurrentPoint(_editLayer).Position;
            at.X = p.X - from.X;
            at.Y = p.Y - from.Y;
            KeepBarInside();
            e.Handled = true;
        };
        bar.PointerReleased += (_, e) => { pointer = null; bar.ReleasePointerCapture(e.Pointer); };
        bar.PointerCaptureLost += (_, _) => pointer = null;
        bar.SizeChanged += (_, _) => KeepBarInside();
    }

    private void KeepBarInside()
    {
        if (_editBar?.RenderTransform is not Microsoft.UI.Xaml.Media.TranslateTransform at || _editLayer is not { ActualWidth: > 0 } layer) return;
        double x = Math.Max(0, (layer.ActualWidth - _editBar.ActualWidth) / 2 - 8), y = Math.Max(0, layer.ActualHeight - _editBar.ActualHeight - 26);
        at.X = Math.Clamp(at.X, -x, x);
        at.Y = Math.Clamp(at.Y, -y, 0);
    }

    /// <summary>Faint while something is dragged, to see what's behind it.</summary>
    private void DimBar(bool dim)
    {
        if (_editBar != null) _editBar.Opacity = dim ? 0.25 : 1;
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
        if (_editUndoBtn != null)
        {
            _editUndoBtn.IsEnabled = _editUndo.Count > 0;
            _editUndoBtn.Visibility = _bgEditing ? Visibility.Collapsed : Visibility.Visible;
        }
        if (_editAddBtn != null) _editAddBtn.Visibility = _bgEditing ? Visibility.Collapsed : Visibility.Visible;
        if (_editResetBtn != null) _editResetBtn.Visibility = _bgEditing ? Visibility.Collapsed : Visibility.Visible;
        if (_editBgBtn != null)
            _editBgBtn.Content = _bgEditing ? L("Edit sections") : L("Move background");
        if (_editBgZoomOutBtn != null) _editBgZoomOutBtn.Visibility = _bgEditing ? Visibility.Visible : Visibility.Collapsed;
        if (_editBgZoomInBtn != null) _editBgZoomInBtn.Visibility = _bgEditing ? Visibility.Visible : Visibility.Collapsed;
        if (_editBgResetBtn != null) _editBgResetBtn.Visibility = _bgEditing ? Visibility.Visible : Visibility.Collapsed;
        if (_editHint != null)
        {
            if (_bgEditing)
            {
                var (artKey, isCustom) = CurrentBgTransformTarget();
                var (_, _, zoom) = _window.ViewModel.Settings.GetSpotlightArtTransform(artKey, isCustom);
                _editHint.Text = L("Drag to move background · Scroll to zoom ({0}%) · Double-click to reset", (int)Math.Round(zoom * 100));
            }
            else
            {
                _editHint.Text = L("Drag a section to move it. Drag a line to change a size.");
            }
        }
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
        return new(s.SpotlightPageLayout, s.SpotlightCards, s.SpotlightPageWidth, s.SpotlightHeroHeight);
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
        ApplyEditState(before with { Layout = "", PageWidth = 0, HeroHeight = 0 });
        EditDone(before, "Reset");
    }

    private void ShowBlock(string key, bool show)
    {
        CancelMove();
        if (key is SpotlightPageLayout.Hero or SpotlightPageLayout.Games) return; // Hero has Launch; Games list is toggled via its cog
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
        foreach (var key in SpotlightPageLayout.Keys)
            if (BlockRoot(key) is { } root) root.IsHitTestVisible = true;
    }

    /// <summary>Makes the covers and grips for the sections as they're placed now (ArrangeBlocks, after every change).</summary>
    private void RefreshEditParts()
    {
        if (!_editing || _editSizing || _pagePanel == null) return;
        if (_window.ViewModel.SelectedGame == null) { SetEditing(false); return; }
        var parts = _blocksShown + "|" + _window.ViewModel.Settings.SpotlightPageAlign + "|" + _window.ViewModel.Settings.SpotlightPageWidth;
        if (parts == _editPartsFor) return;
        var focused = FocusedBlock;
        ClearEditParts();
        _editPartsFor = parts;
        _pagePanel.SetExtras(MakeEditParts(_pagePanel));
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

    private List<(FrameworkElement, Func<Rect>)> MakeEditParts(BlockPanel panel)
    {
        var parts = new List<(FrameworkElement, Func<Rect>)>();
        var none = new Rect(0, 0, 0, 0);
        var grips = new List<(FrameworkElement, Func<Rect>)>(); // above all covers
        foreach (var key in SpotlightPageLayout.Keys.Where(BlockShown))
        {
            BlockRoot(key)!.IsHitTestVisible = false; // its cover takes the clicks (and controller focus)
            var cover = MakeCover(key);
            _covers[key] = cover;
            // The tile sections have no frame of their own: a little room round them, inside the gap to the next one
            double room = key is SpotlightPageLayout.Hero or SpotlightPageLayout.Games || SpotlightPageLayout.IsCard(key) ? 0 : 7;
            parts.Add((cover, () => panel.PlaceOf(key) is { } r ? new Rect(r.X - room, r.Y - room, r.Width + room * 2, r.Height + room * 2) : none));
            if (key == SpotlightPageLayout.Hero || SpotlightPageLayout.Scrolling.Contains(key))
                grips.Add((MakeHeightGrip(panel, key), () => panel.PlaceOf(key) is { } r ? new Rect(r.X + 16, Math.Max(0, r.Bottom - 7), Math.Max(0, r.Width - 32), 14) : none));
            foreach (bool left in new[] { true, false })
                grips.Add((MakeEdgeGrip(panel, key, left), () => EdgePlace(panel, key, left) ?? none));
        }
        // The page's free edges
        var align = _window.ViewModel.Settings.SpotlightPageAlign;
        foreach (bool left in new[] { true, false })
        {
            if (_window.ViewModel.Settings.SpotlightListAtSide && align == (left ? SpotlightPageAlign.Left : SpotlightPageAlign.Right)) continue;
            grips.Add((MakePageGrip(left), () => new Rect(left ? -24 : panel.ContentSize.Width + 8, 0, 16, panel.ContentSize.Height)));
        }
        parts.AddRange(grips);
        return parts;
    }

    /// <summary>Where the grip for a section's left or right edge goes: in the gap, or just inside at the page's edge. Null = there's none.</summary>
    private Rect? EdgePlace(BlockPanel panel, string key, bool left)
    {
        if (PageIsNarrow || panel.Shown.FirstOrDefault(b => b.Key == key) is not { } at) return null;
        var r = at.Bounds;
        // A line between two sections is one line: the right edge of the left one, unless that one is the shorter
        bool Level(SpotlightBlockMath.Block b) => SpotlightPageLayout.Level((b.Bounds.Top, b.Bounds.Bottom), (r.Top, r.Bottom));
        if (panel.Shown.Any(b => (left ? b.End == at.X : b.X == at.End) && Level(b)
                && (b.Bounds.Height > r.Height + 0.5 || (left && b.Bounds.Height > r.Height - 0.5)))) return null;
        double x = left ? (at.X == 0 ? r.Left - 1 : r.Left - BlockPanel.Gap + 1) : at.End == SpotlightPageLayout.Units ? r.Right - 15 : r.Right + 1;
        return new Rect(x, r.Y, 16, r.Height);
    }

    /// <summary>The window is too narrow for the layout, so sections are shown elsewhere than it says: only their order can be changed.</summary>
    private bool PageIsNarrow => _pagePanel != null && PageLayout.Shown(BlockShown, LeastUnits(_pagePanel.ContentSize.Width)).Narrow;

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
        if (key is not (SpotlightPageLayout.Hero or SpotlightPageLayout.Games))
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
            DimBar(true);
            start();
        };
        grip.DragDelta += change;
        grip.DragCompleted += () =>
        {
            _editSizing = false;
            DimBar(false);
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

    private ResizeGrip MakeEdgeGrip(BlockPanel panel, string key, bool left)
    {
        string from = "", before = "";
        int edge = 0;
        double step = 1;
        var places = new Dictionary<string, (double Top, double Bottom)>();
        return MakeEditGrip(horizontal: true, L("Drag to change the width. Hold Shift to move only this part of the line."), key + " width",
            () =>
            {
                before = _window.ViewModel.Settings.SpotlightPageLayout;
                var settled = SettledCopy();
                from = settled.ToString();
                var at = settled.Find(key);
                edge = left ? at.X : at.End;
                step = (panel.ContentSize.Width + BlockPanel.Gap) / SpotlightPageLayout.Units;
                places = PlacesNow(panel);
            },
            // Always from where it started, so going back puts everything back
            dx =>
            {
                if (DragEdge(from, key, left, edge + (int)Math.Round(dx / _window.PageScale / step), places)) return;
                _window.ViewModel.Settings.SpotlightPageLayout = before;
                _window.UpdateDetailPanelWidth();
            },
            () => { });
    }

    private static Dictionary<string, (double Top, double Bottom)> PlacesNow(BlockPanel panel) =>
        panel.Shown.ToDictionary(b => b.Key, b => (b.Bounds.Top, b.Bounds.Bottom));

    /// <summary>Moves an edge to a step of the page, and what touches it there, starting from a saved layout.</summary>
    private bool DragEdge(string from, string key, bool left, int to, Dictionary<string, (double Top, double Bottom)> places)
    {
        var layout = SpotlightPageLayout.Parse(from);
        if (!layout.MoveEdge(key, left, to, k => places.TryGetValue(k, out var p) ? p : null, BlockShown, LeastUnits(_pagePanel!.ContentSize.Width), part: IsDown(Windows.System.VirtualKey.Shift))) return false;
        UseLayout(layout);
        return true;
    }

    private void UseLayout(SpotlightPageLayout layout)
    {
        if (layout.ToString() == PageLayout.ToString()) return;
        _window.ViewModel.Settings.SpotlightPageLayout = layout.ToString();
        PageLayoutChanged();
    }

    private ResizeGrip MakeHeightGrip(BlockPanel panel, string key)
    {
        double start = 0;
        var shown = new List<SpotlightBlockMath.Block>(); // where everything was when the drag started
        return MakeEditGrip(horizontal: false, L("Drag to change the height. Double-click for automatic."), key + " height",
            () =>
            {
                start = panel.PlaceOf(key)?.Height ?? 0;
                shown = panel.Shown.ToList();
            },
            dy => SetBlockHeight(key, SpotlightBlockMath.SnapHeight(shown, key, start + dy / _window.PageScale, BlockPanel.Gap, panel.Viewport, SnapNear)),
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
        if (_moveKey != null || _pagePanel?.PlaceOf(key) is not { } place) return;
        var before = EditStateNow();
        if (dy != 0)
        {
            if (key == SpotlightPageLayout.Hero || SpotlightPageLayout.Scrolling.Contains(key)) SetBlockHeight(key, place.Height + dy * EditStep);
        }
        else if (!PageIsNarrow)
        {
            var layout = SettledCopy();
            var at = layout.Find(key);
            bool left = at.End == SpotlightPageLayout.Units && at.X > 0; // at the page's right edge it grows to the left
            int step = Math.Max(1, (int)Math.Round(EditStep * SpotlightPageLayout.Units / Math.Max(1, _pagePanel.ContentSize.Width)));
            DragEdge(layout.ToString(), key, left, left ? at.X - dx * step : at.End + dx * step, PlacesNow(_pagePanel));
        }
        EditDone(before, key + " size");
    }
}
