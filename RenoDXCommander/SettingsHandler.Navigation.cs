// SettingsHandler.Navigation.cs -- Settings page left column: "Find a setting" search box, section
// jump list that highlights the section in view, last-section memory and the narrow-window layout.
// Everything here is built in C# (XAML constraint: no new x:Name / controls in MainWindow.xaml).

using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public partial class SettingsHandler
{
    // ── Layout constants ──────────────────────────────────────────────────────
    // The nav column and the sections sit side by side as one block of at most
    // NavColumnWidth + SettingsContentMaxWidth, centred in the window (as in the mock-up).
    private const double NavColumnWidth = 244;          // 24 left padding + 220 list
    private const double SettingsContentMaxWidth = 996; // 28 gap + 944 cards + 24 right padding
    /// <summary>Below this content width (window minus nav column) the nav column is hidden.</summary>
    private const double MinSettingsContentWidth = 560;
    private const string SectionTagPrefix = "Section:";
    private const int MaxSearchResults = 60;

    private sealed class SettingsSection
    {
        public SettingsSection(string key, StackPanel panel, string title, Button button)
        { Key = key; Panel = panel; Title = title; Button = button; }
        public string Key { get; }
        public StackPanel Panel { get; }
        public string Title { get; }
        public Button Button { get; }
    }

    private sealed record SearchEntry(string Label, string? Tooltip, FrameworkElement Element,
                                      Border? Card, string SectionKey, string Context);

    private sealed class IndexContext
    {
        public IndexContext(SettingsSection section) => Section = section;
        public SettingsSection Section { get; }
        public Border? Card;
        public string? CardTitle;
        public string? SubHeading;
        public string? LastLabel;
    }

    // ── State ─────────────────────────────────────────────────────────────────
    private bool _navSetupDone;
    private ScrollViewer? _settingsScroll;
    private ColumnDefinition? _navColumn;
    private Border? _navBorder;
    private StackPanel? _navList;
    private StackPanel? _searchPanel;
    private Border? _narrowSearchHost;
    private TextBox? _settingsSearchBox;
    private StackPanel? _searchResultsPanel;
    private readonly List<SettingsSection> _sections = new();
    private string? _highlightedSectionKey;
    private bool _isNarrowLayout;

    private DispatcherQueueTimer? _scrollSpyTimer = null;
    private DispatcherQueueTimer? _searchDebounceTimer;
    private DispatcherQueueTimer? _cardFlashTimer;
    private Border? _flashCard;
    private Brush? _flashOriginalBrush;

    // Highlight pinned to a section after a jump (so a section that can't reach the top stays highlighted)
    private string? _pinnedSectionKey;
    private double _pinnedOffset = double.NaN;
    private bool _navAnimating;

    // Search mode
    private string _appliedSearchQuery = "";
    private readonly Dictionary<UIElement, Visibility> _searchHiddenElements = new();
    private string? _preSearchHighlightKey;
    private double _preSearchOffset;

    // Last-section restore on open (re-applied once the page has finished populating)
    private string? _restoreKey;
    private double _restoreOffset = double.NaN;

    // Created on first use (UI thread), not in a static initializer, so the pure static helpers
    // (Excerpt, countdown formatting) stay callable from unit tests without the WinUI runtime.
    private static SolidColorBrush? s_transparent;
    private static SolidColorBrush s_transparentBrush => s_transparent ??= new SolidColorBrush(Microsoft.UI.Colors.Transparent);

    private bool IsSettingsSearchActive => _appliedSearchQuery.Length > 0;

    // ── Setup (once) ──────────────────────────────────────────────────────────

    /// <summary>
    /// One-time setup on the first Settings open: wraps the settings ScrollViewer in a two-column Grid
    /// with the nav column (search + jump list) on the left, outside the ScrollViewer. Idempotent.
    /// </summary>
    private void EnsureSettingsNavigation()
    {
        if (_navSetupDone) return;
        _navSetupDone = true;
        try
        {
            BuildRedesignedSettingsShell();
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[SettingsHandler.EnsureSettingsNavigation] Failed — {ex.Message}\n{ex.StackTrace}");
        }
    }

    /// <summary>
    /// Mouse wheel outside the settings ScrollViewer (nav column, empty space beside it): scrolls the
    /// settings, unless the nav column itself can scroll (short window) and the pointer is over it.
    /// </summary>
    private void SettingsRoot_PointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        try
        {
            var sv = _settingsScroll;
            if (sv == null || e.OriginalSource is not DependencyObject src) return;
            if (e.KeyModifiers.HasFlag(Windows.System.VirtualKeyModifiers.Control)) return; // sizes the page instead
            for (var o = src; o != null; o = VisualTreeHelper.GetParent(o))
            {
                if (ReferenceEquals(o, sv)) return; // the settings scroll themselves
                if (ReferenceEquals(o, _navBorder) && _navBorder.Child is ScrollViewer nav && nav.ScrollableHeight > 0)
                    return;
            }
            int delta = e.GetCurrentPoint(sv).Properties.MouseWheelDelta;
            if (delta == 0) return;
            // Smooth scroll driven per frame (WheelScroll_Rendering): a notch moves the target and the page
            // eases towards it. ChangeView's own animation restarts its curve on every notch, which stutters.
            if (!_wheelScrolling) _wheelPos = _wheelTarget = sv.VerticalOffset;
            _wheelTarget = Math.Clamp(_wheelTarget - delta, 0, sv.ScrollableHeight);
            if (!_wheelScrolling)
            {
                _wheelScrolling = true;
                _wheelLastFrame = TimeSpan.Zero;
                Microsoft.UI.Xaml.Media.CompositionTarget.Rendering += WheelScroll_Rendering;
            }
            e.Handled = true;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[SettingsHandler.SettingsRoot_PointerWheelChanged] {ex.Message}");
        }
    }

    // Wheel forwarding from the nav column (SettingsRoot_PointerWheelChanged)
    private bool _wheelScrolling;
    private double _wheelPos, _wheelTarget;
    private TimeSpan _wheelLastFrame;

    /// <summary>One frame of the nav-column wheel scroll: moves part of the way to the target (time-based, so
    /// the speed is the same at any refresh rate) and stops once there.</summary>
    private void WheelScroll_Rendering(object? sender, object e)
    {
        var sv = _settingsScroll;
        var now = (e as RenderingEventArgs)?.RenderingTime ?? TimeSpan.Zero;
        if (sv == null || _window.IsShuttingDown)
        {
            StopWheelScroll();
            return;
        }
        if (now == _wheelLastFrame) return; // Rendering can fire twice for one frame
        double dtMs = _wheelLastFrame == TimeSpan.Zero ? 16.7 : Math.Min((now - _wheelLastFrame).TotalMilliseconds, 50);
        _wheelLastFrame = now;
        double diff = _wheelTarget - _wheelPos;
        if (Math.Abs(diff) < 0.5)
        {
            _wheelPos = _wheelTarget;
            StopWheelScroll();
        }
        else
            _wheelPos += diff * (1 - Math.Exp(-dtMs / 70.0)); // about 200 ms to settle
        sv.ChangeView(null, _wheelPos, null, disableAnimation: true);
    }

    private void StopWheelScroll()
    {
        if (!_wheelScrolling) return;
        _wheelScrolling = false;
        Microsoft.UI.Xaml.Media.CompositionTarget.Rendering -= WheelScroll_Rendering;
    }

    private static string? GetSectionTitle(StackPanel section)
    {
        if (section.Children.Count > 0 && section.Children[0] is StackPanel header)
            foreach (var c in header.Children)
                if (c is TextBlock tb && !string.IsNullOrWhiteSpace(tb.Text))
                    return tb.Text.Trim();
        return null;
    }

    private Button CreateNavButton(string title, string key)
    {
        var btn = new Button
        {
            Content = title,
            Tag = key,
            FontSize = 14,
            MinHeight = 40,
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14, 8, 14, 8),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
        };
        ApplyNavButtonStyle(btn, active: false);
        btn.Click += (_, _) =>
        {
            try { JumpToSection(key, animate: true, saveAsLast: true); }
            catch (Exception ex) { CrashReporter.Log($"[SettingsHandler.NavButton_Click] '{key}' failed — {ex.Message}"); }
        };
        return btn;
    }

    private static void ApplyNavButtonStyle(Button btn, bool active)
    {
        btn.Background = active ? UIFactory.Brush(ResourceKeys.AccentBlueBgBrush) : s_transparentBrush;
        btn.BorderBrush = active ? UIFactory.Brush(ResourceKeys.AccentBlueBorderBrush) : s_transparentBrush;
        btn.Foreground = UIFactory.Brush(active ? ResourceKeys.TextPrimaryBrush : ResourceKeys.TextSecondaryBrush);
    }

    // ── Open / leave / shutdown ───────────────────────────────────────────────

    /// <summary>Called from SettingsButton_Click right after the page is made visible.</summary>
    private void OnSettingsPageOpened(bool wasAlreadyOpen)
    {
        EnsureSettingsPageHooks();
        EnsureNvAppLimitsPanel();
        EnsureDriverUpdatesCard();    // Driver Settings › Driver updates
        EnsureCustomFoldersCard();   // Game library card, which holds the Removed games button
        EnsureRemovedGamesButton();
        EnsureCustomDllFolderButton(); // Tools › Folders and logs, after Custom
        EnsureBackupCard();           // after the Game library card, in Tools & Maintenance
        EnsureDataLocationCard();     // after Backup and restore, in Tools & Maintenance
        EnsureZeroHookCard();         // after Backup and restore, in Tools & Maintenance
        EnsureStarlitObservatoryCard(); // after ZeroHook, in Tools & Maintenance
        EnsureOsCustomBuildsCard();
        EnsureControllerSetting();
        EnsureLaunchSection();         // Launch & presets, after Displays (before the cards that go in it)
        EnsureDisplaysLayout();        // Displays: Colour and DLDSR cards in two columns
        EnsureMinimiseForGameSetting();
        EnsureControlPipeSetting();   // under Controller support
        EnsureShippedAddonsSetting();
        EnsureOverlaySideSetting();   // under Built-in add-ons
        EnsureStartupBannerSetting(); // under ReShade menu position
        EnsureReLimiterPclSetting();
        EnsureBetaUpdatesSetting();
        EnsureDeferUpdatesSetting();
        EnsureUpliftKeySetting();
        EnsureLumaSettingsCard();
        EnsureRtxVideoCard();
        EnsureMonitorsCard(); // after RTX Video: both insert below DLDSR, so Monitors ends up above it
        EnsureDisplayModesCard();
        EnsureDisplayLayoutsCard(); // right after the HDR / resolution card
        EnsureColorThemeCard();
        EnsureLanguageCard();     // top of General; only when there is a language besides English
        EnsureLaunchButtonRows();
        EnsureShaderCompileRow();
        EnsureSteamGridDbCard();
        EnsureTunePresetsSection();  // a card in Launch & presets, after Display modes
        EnsureRhiOverlaySection();   // before the nav, so it gets a jump button (just before Tools)
        EnsureAchievementsSection(); // a card in the overlay section, so after it
        EnsureSettingsNavigation();
        _cachedSearchIndex = null;
        StartUpdateCountdown();
        RefreshQuickSettingsHome();
        if (wasAlreadyOpen || _settingsScroll == null) return; // keep the current position

        // Always start with the search cleared on the remembered (or Quick Settings) page
        ExitSettingsSearch(clearBox: true, restoreScroll: false);
        _pinnedSectionKey = null;
        _navAnimating = false;
        _restoreOffset = double.NaN;
        _restoreKey = null;
        SelectSettingsPage(ViewModel.Settings.SettingsLastSection, saveAsLast: false);
    }

    private bool _pageHooksDone;

    /// <summary>
    /// Leave/shutdown hooks, registered once and independently of the navigation setup, so the
    /// countdown timer still stops when leaving Settings even if the jump list couldn't be built.
    /// </summary>
    private void EnsureSettingsPageHooks()
    {
        if (_pageHooksDone) return;
        _pageHooksDone = true;
        try
        {
            _window.SettingsPanel.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) =>
            {
                if (_window.SettingsPanel.Visibility == Visibility.Collapsed) OnSettingsPageLeft();
            });
            _window.LifetimeToken.Register(OnSettingsWindowShuttingDown);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[SettingsHandler.EnsureSettingsPageHooks] Failed — {ex.Message}");
        }
    }

    /// <summary>Called at the end of SettingsButton_Click once every combo (some async) is populated.
    /// Re-applies the last-section scroll if the user hasn't scrolled since, because populating can
    /// change the height of content above the target section.</summary>
    private void OnSettingsPagePopulated()
    {
        _window.DispatcherQueue?.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            try
            {
                if (_settingsScroll == null || _restoreKey == null || double.IsNaN(_restoreOffset)) return;
                if (IsSettingsSearchActive || _window.SettingsPanel.Visibility != Visibility.Visible) return;
                if (Math.Abs(_settingsScroll.VerticalOffset - _restoreOffset) < 2)
                    JumpToSection(_restoreKey, animate: false, saveAsLast: false);
                _restoreKey = null;
                _restoreOffset = double.NaN;
            }
            catch (Exception ex) { CrashReporter.Log($"[SettingsHandler.OnSettingsPagePopulated] {ex.Message}"); }
        });
        // After the restore above: opened with the controller (⚙ or Menu), start on the section's button
        _window.DispatcherQueue?.TryEnqueue(DispatcherQueuePriority.Low, () => _window.PadFocusSettingsStart());
    }

    private void ScheduleRestoreScroll(int attempt)
    {
        _window.DispatcherQueue?.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            try
            {
                var sv = _settingsScroll;
                var key = _restoreKey;
                if (sv == null || key == null || !double.IsNaN(_restoreOffset)) return;
                if (_window.SettingsPanel.Visibility != Visibility.Visible || IsSettingsSearchActive) return;
                if (sv.ViewportHeight <= 0 || sv.ExtentHeight <= 0)
                {
                    if (attempt < 10) ScheduleRestoreScroll(attempt + 1); // layout not ready yet
                    return;
                }
                JumpToSection(key, animate: false, saveAsLast: false);
                _restoreOffset = _pinnedOffset;
            }
            catch (Exception ex) { CrashReporter.Log($"[SettingsHandler.ScheduleRestoreScroll] {ex.Message}"); }
        });
    }

    /// <summary>Settings page hidden (Back, About/FAQ, or any page change).</summary>
    private void OnSettingsPageLeft()
    {
        try
        {
            StopUpdateCountdown();
            ExitSettingsSearch(clearBox: true, restoreScroll: false);
            EndCardFlash();
            _restoreKey = null;
            _restoreOffset = double.NaN;
            if (_highlightedSectionKey != null) PersistLastSection(_highlightedSectionKey);
        }
        catch (Exception ex) { CrashReporter.Log($"[SettingsHandler.OnSettingsPageLeft] {ex.Message}"); }
    }

    /// <summary>Window closing: stop timers; remember the section if Settings is open (saved by the shutdown flush).</summary>
    private void OnSettingsWindowShuttingDown()
    {
        try
        {
            StopUpdateCountdown();
            _scrollSpyTimer?.Stop();
            _searchDebounceTimer?.Stop();
            _cardFlashTimer?.Stop();
            if (_window.SettingsPanel.Visibility == Visibility.Visible && !IsSettingsSearchActive
                && _highlightedSectionKey != null)
                ViewModel.Settings.SettingsLastSection = _highlightedSectionKey;
        }
        catch (Exception ex) { CrashReporter.Log($"[SettingsHandler.OnSettingsWindowShuttingDown] {ex.Message}"); }
    }

    private void PersistLastSection(string key)
    {
        if (string.Equals(ViewModel.Settings.SettingsLastSection, key, StringComparison.Ordinal)) return;
        ViewModel.Settings.SettingsLastSection = key;
        ViewModel.SaveSettingsPublic();
    }

    // ── Narrow layout ─────────────────────────────────────────────────────────

    private void UpdateSettingsNarrowLayout(double width)
    {
        if (_navColumn == null || _navBorder == null || _narrowSearchHost == null || _searchSlot == null
            || _searchPanel == null || _navList == null || width <= 0) return;
        _lastSettingsWidth = width;
        // Search on top, no jump list: a narrow window, or tabs (the tab strip replaces the jump list)
        bool narrow = width < NavColumnWidth + MinSettingsContentWidth || SettingsTabbed;

        // Wide window: widen the nav column by half the spare width so nav + sections are centred
        var cardsPanel = _window.SettingsCardsPanel;
        if (!narrow)
        {
            double spare = Math.Max(0, width - NavColumnWidth - SettingsContentMaxWidth);
            _navColumn.Width = new GridLength(NavColumnWidth + Math.Floor(spare / 2));
        }
        // Search on top: an exact width (the column, up to MaxWidth), centred. Center alone sized it to the widest
        // card on show (one narrow tab came out squished), and Stretch + MaxWidth inside the ScrollViewer was placed
        // by that narrow width, so some tabs sat off to the right of the tabs above them.
        cardsPanel.Width = narrow ? Math.Max(0, Math.Min(SettingsContentMaxWidth, width)) : double.NaN;
        cardsPanel.HorizontalAlignment = narrow ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        cardsPanel.Padding = narrow ? new Thickness(24, 16, 24, 40) : new Thickness(28, 24, 24, 40);

        if (narrow == _isNarrowLayout) return;
        _isNarrowLayout = narrow;

        bool hadFocus = _settingsSearchBox != null && _settingsSearchBox.FocusState != FocusState.Unfocused;
        DetachFromParent(_searchPanel);
        if (narrow)
        {
            _searchPanel.Margin = new Thickness(0);
            _searchSlot.Child = _searchPanel;
            _narrowSearchHost.Visibility = Visibility.Visible;
            _navBorder.Visibility = Visibility.Collapsed;
            _navColumn.Width = new GridLength(0);
        }
        else
        {
            _narrowSearchHost.Visibility = Visibility.Collapsed;
            _searchPanel.Margin = new Thickness(0, 0, 0, 10);
            _navList.Children.Insert(0, _searchPanel);
            _navBorder.Visibility = Visibility.Visible;
        }
        if (hadFocus && _settingsSearchBox != null)
        {
            var box = _settingsSearchBox;
            _window.DispatcherQueue?.TryEnqueue(DispatcherQueuePriority.Low, () =>
            {
                box.Focus(FocusState.Programmatic);
                box.SelectionStart = box.Text.Length;
            });
        }
    }

    private static void DetachFromParent(FrameworkElement el)
    {
        switch (el.Parent)
        {
            case Panel p: p.Children.Remove(el); break;
            case Border b: b.Child = null; break;
        }
    }

    // ── Jump list + scroll spy ────────────────────────────────────────────────

    private SettingsSection? FindSection(string? key)
        => key == null ? null : _sections.FirstOrDefault(s => string.Equals(s.Key, key, StringComparison.OrdinalIgnoreCase));

    /// <summary>Y of <paramref name="el"/> inside the ScrollViewer content, or null if it isn't laid out.</summary>
    private double? GetTopInSettingsContent(UIElement el)
    {
        try
        {
            return el.TransformToVisual(_window.SettingsCardsPanel).TransformPoint(new Windows.Foundation.Point(0, 0)).Y;
        }
        catch (ArgumentException) { return null; }
        catch (System.Runtime.InteropServices.COMException) { return null; }
    }

    /// <summary>
    /// Where the controller starts on Settings: the left-hand button of the section being shown
    /// (General unless Settings was left elsewhere). Null before the navigation is built.
    /// </summary>
    internal Button? PadStartButton()
    {
        if (SettingsTabbed && !IsSettingsSearchActive) return SelectedSettingsTab();
        var visible = _sections.Where(s => s.Panel.Visibility == Visibility.Visible).ToList();
        var section = visible.FirstOrDefault(s => string.Equals(s.Key, _highlightedSectionKey, StringComparison.Ordinal))
                      ?? visible.FirstOrDefault();
        return section?.Button is { Visibility: Visibility.Visible, IsLoaded: true } b ? b : null;
    }

    /// <summary>
    /// Controller LB / RB: jumps to the previous / next settings page. Returns the page's panel, or null.
    /// </summary>
    internal FrameworkElement? PadJumpSection(int delta)
    {
        if (_sections.Count == 0) return null;
        int index = _sections.FindIndex(s => string.Equals(s.Key, _highlightedSectionKey, StringComparison.OrdinalIgnoreCase));
        int next = Math.Clamp(index < 0 ? 0 : index + delta, 0, _sections.Count - 1);
        SelectSettingsPage(_sections[next].Key, saveAsLast: true);
        return _sections[next].Panel;
    }

    /// <summary>The currently active Settings section key (for Back / Forward history).</summary>
    internal string? CurrentSectionKey => _highlightedSectionKey ?? _restoreKey ?? ViewModel.Settings.SettingsLastSection;

    /// <summary>Navigates directly to a Settings section (used by Back / Forward history).</summary>
    internal void NavigateToSection(string key) => SelectSettingsPage(key, saveAsLast: true);

    /// <summary>Dev screenshot hook: shows a Settings section (e.g. "Displays").</summary>
    internal void DevJumpToSection(string key) =>
        _window.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => SelectSettingsPage(key, saveAsLast: false));

    private void JumpToSection(string key, bool animate, bool saveAsLast) => SelectSettingsPage(key, saveAsLast);

    private void SettingsScroll_ViewChanged(object? sender, ScrollViewerViewChangedEventArgs e)
    {
        if (!e.IsIntermediate)
        {
            _navAnimating = false;
            _scrollSpyTimer?.Stop();
            UpdateSectionHighlight();
            return;
        }
        if (_scrollSpyTimer is { IsRunning: false }) _scrollSpyTimer.Start();
    }

    private void UpdateSectionHighlight()
    {
        try
        {
            var sv = _settingsScroll;
            if (sv == null || _sections.Count == 0 || IsSettingsSearchActive) return;
            if (_window.SettingsPanel.Visibility != Visibility.Visible) return;

            if (_pinnedSectionKey != null)
            {
                if (_navAnimating || (!double.IsNaN(_pinnedOffset) && Math.Abs(sv.VerticalOffset - _pinnedOffset) < 2))
                {
                    SetHighlightedSection(_pinnedSectionKey);
                    return;
                }
                _pinnedSectionKey = null; // user scrolled away
            }

            var visible = _sections.Where(s => s.Panel.Visibility == Visibility.Visible).ToList();
            if (visible.Count == 0) return;
            double offset = sv.VerticalOffset;
            string key = visible[0].Key;
            if (sv.ScrollableHeight > 0 && offset >= sv.ScrollableHeight - 2)
            {
                key = visible[^1].Key; // at the very bottom
            }
            else
            {
                double line = offset + sv.ViewportHeight / 3;
                foreach (var s in visible)
                {
                    var top = GetTopInSettingsContent(s.Panel);
                    if (top == null) continue;
                    if (top.Value <= line) key = s.Key;
                    else break;
                }
            }
            SetHighlightedSection(key);
        }
        catch (Exception ex) { CrashReporter.Log($"[SettingsHandler.UpdateSectionHighlight] {ex.Message}"); }
    }

    private void SetHighlightedSection(string? key)
    {
        if (string.Equals(_highlightedSectionKey, key, StringComparison.Ordinal) && key != null) return;
        _highlightedSectionKey = key;
        foreach (var s in _sections)
            ApplyRedesignedNavButtonStyle(s.Button, s.Key, key != null && string.Equals(s.Key, key, StringComparison.Ordinal));
    }

    // ── Search ────────────────────────────────────────────────────────────────

    private void SettingsSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        _searchDebounceTimer?.Stop();
        _searchDebounceTimer?.Start();
    }

    private void SettingsSearchBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (_settingsSearchBox == null) return;
        if (e.Key == Windows.System.VirtualKey.Escape)
        {
            if (_settingsSearchBox.Text.Length > 0 || IsSettingsSearchActive)
            {
                ExitSettingsSearch(clearBox: true, restoreScroll: true);
                e.Handled = true;
            }
        }
        else if (e.Key == Windows.System.VirtualKey.Enter)
        {
            _searchDebounceTimer?.Stop();
            ApplySettingsSearch(_settingsSearchBox.Text);
            e.Handled = true;
        }
    }

    private void ApplySettingsSearch(string rawQuery)
    {
        try
        {
            var sv = _settingsScroll;
            if (sv == null || _searchResultsPanel == null) return;
            var q = s_whitespaceRegex.Replace(rawQuery ?? "", " ").Trim();
            if (string.Equals(q, _appliedSearchQuery, StringComparison.Ordinal)) return;
            if (q.Length == 0) { ExitSettingsSearch(clearBox: false, restoreScroll: true); return; }

            bool entering = !IsSettingsSearchActive;
            if (entering)
            {
                _preSearchHighlightKey = _highlightedSectionKey;
                _preSearchOffset = sv.VerticalOffset;
                _restoreKey = null;
                _restoreOffset = double.NaN;
                _pinnedSectionKey = null;
                EndCardFlash();
            }

            var entries = _cachedSearchIndex ??= BuildSettingsSearchIndex();
            _appliedSearchQuery = q;

            // Hide every section (and the hidden vestigial panel) — remember originals
            foreach (var child in _window.SettingsCardsPanel.Children)
            {
                if (ReferenceEquals(child, _searchResultsPanel) || _searchHiddenElements.ContainsKey(child)) continue;
                _searchHiddenElements[child] = child.Visibility;
                child.Visibility = Visibility.Collapsed;
            }

            RenderSearchResults(q, MatchSearchEntries(entries, q));
            _searchResultsPanel.Visibility = Visibility.Visible;
            SetHighlightedSection(null);
            if (entering) sv.ChangeView(null, 0, null, true);
        }
        catch (Exception ex) { CrashReporter.Log($"[SettingsHandler.ApplySettingsSearch] {ex.Message}\n{ex.StackTrace}"); }
    }

    private void ExitSettingsSearch(bool clearBox, bool restoreScroll)
    {
        _searchDebounceTimer?.Stop();
        if (clearBox && _settingsSearchBox != null && _settingsSearchBox.Text.Length > 0)
            _settingsSearchBox.Text = ""; // TextChanged → debounce → "" equals applied query → no-op
        if (!IsSettingsSearchActive && _searchHiddenElements.Count == 0) return;

        _appliedSearchQuery = "";
        foreach (var kv in _searchHiddenElements) kv.Key.Visibility = kv.Value;
        _searchHiddenElements.Clear();
        if (_searchResultsPanel != null)
        {
            _searchResultsPanel.Visibility = Visibility.Collapsed;
            _searchResultsPanel.Children.Clear();
        }
        SetHighlightedSection(_preSearchHighlightKey);
        if (restoreScroll && _settingsScroll != null)
        {
            _window.SettingsCardsPanel.UpdateLayout();
            _settingsScroll.ChangeView(null, _preSearchOffset, null, true);
        }
    }

    /// <summary>Walks every redesigned page (except Quick Settings home) and collects searchable texts
    /// across all cards, including collapsed cards.</summary>
    private List<SearchEntry> BuildSettingsSearchIndex()
    {
        var list = new List<SearchEntry>();
        foreach (var s in _sections)
        {
            if (string.Equals(s.Key, HomePageKey, StringComparison.OrdinalIgnoreCase)) continue;
            for (int i = 1; i < s.Panel.Children.Count; i++) // [0] = page header
                IndexSettingsNode(s.Panel.Children[i], new IndexContext(s), list, isRoot: true);
        }
        return list;
    }

    private void IndexSettingsNode(DependencyObject? node, IndexContext ctx, List<SearchEntry> list, bool isRoot = false)
    {
        // Always descend into collapsed collapsible-card bodies so search still finds hidden settings
        bool isCollapsedCardChild = ctx.Card != null && _collapsibleCards.TryGetValue(ctx.Card, out var cs)
            && cs.IsCollapsed && node is UIElement u && cs.Body.Children.Contains(u);
        if (node is UIElement ue && !isRoot && !isCollapsedCardChild && (ue.Visibility == Visibility.Collapsed || ue.Opacity <= 0)) return;
        if (node is Border cardCandidate && ctx.Card == null) ctx.Card = cardCandidate;

        var tip = GetTooltipText(node);
        string ContextFor(string? sub) => sub == null ? ctx.Section.Title : $"{ctx.Section.Title} › {sub}";
        void Add(string label, FrameworkElement el, string context)
            => list.Add(new SearchEntry(label, tip, el, ctx.Card, ctx.Section.Key, context));

        switch (node)
        {
            case TextBlock tb:
            {
                var text = NormalizeSearchText(GetTextBlockText(tb));
                if (text.Length == 0) return;
                bool isTitle = tb.FontSize >= 14 && tb.FontWeight.Weight >= 600;
                bool isSub = !isTitle && tb.FontSize >= 13 && tb.FontWeight.Weight >= 600;
                string context;
                if (isTitle && ctx.CardTitle == null)
                {
                    ctx.CardTitle = text;
                    ctx.SubHeading = null;
                    context = ContextFor(null);
                }
                else if (isTitle || isSub)
                {
                    ctx.SubHeading = text;
                    context = ContextFor(ctx.CardTitle);
                }
                else context = ContextFor(ctx.SubHeading ?? ctx.CardTitle);
                Add(text, tb, context);
                if (text.Length <= 60) ctx.LastLabel = text;
                return;
            }
            case RichTextBlock rtb:
            {
                var text = NormalizeSearchText(CollectText(rtb));
                if (text.Length > 0) Add(text, rtb, ContextFor(ctx.SubHeading ?? ctx.CardTitle));
                return;
            }
            case ButtonBase btn:
            {
                string? label = btn.Content switch
                {
                    string s => s,
                    DependencyObject d => CollectText(d),
                    _ => null,
                };
                label = NormalizeSearchText(label);
                if (!label.Any(char.IsLetterOrDigit)) label = ctx.LastLabel ?? ""; // glyph-only button (⚙ ↺ ⓘ)
                if (label.Length > 0) Add(label, btn, ContextFor(ctx.SubHeading ?? ctx.CardTitle));
                return;
            }
            case ComboBox or TextBox or ToggleSwitch or PasswordBox or Slider:
            {
                var header = node switch
                {
                    ComboBox c => c.Header as string,
                    TextBox t => t.Header as string,
                    ToggleSwitch t => t.Header as string,
                    PasswordBox p => p.Header as string,
                    Slider s => s.Header as string,
                    _ => null,
                };
                var label = NormalizeSearchText(header);
                if (label.Length == 0) label = ctx.LastLabel ?? "";
                if (label.Length > 0 && (tip != null || header != null))
                    Add(label, (FrameworkElement)node, ContextFor(ctx.SubHeading ?? ctx.CardTitle));
                return; // never index item lists / templates
            }
            case Panel p:
                if (tip != null) AddContainerTip(p);
                foreach (var c in p.Children) IndexSettingsNode(c, ctx, list);
                return;
            case Border b:
                if (tip != null) AddContainerTip(b);
                IndexSettingsNode(b.Child, ctx, list);
                return;
            case Viewbox vb:
                IndexSettingsNode(vb.Child, ctx, list);
                return;
            case ContentControl cc:
                if (cc.Content is DependencyObject inner) IndexSettingsNode(inner, ctx, list);
                else if (cc.Content is string str && NormalizeSearchText(str).Length > 0)
                    Add(NormalizeSearchText(str), cc, ContextFor(ctx.SubHeading ?? ctx.CardTitle));
                return;
        }

        void AddContainerTip(FrameworkElement container)
        {
            var label = NormalizeSearchText(CollectText(container));
            if (label.Length > 60) label = label[..60].TrimEnd() + "…";
            if (label.Length > 0) Add(label, container, ContextFor(ctx.SubHeading ?? ctx.CardTitle));
        }
    }

    private static List<(SearchEntry Entry, string Display)> MatchSearchEntries(List<SearchEntry> entries, string q)
    {
        var results = new List<(SearchEntry, string)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in entries)
        {
            bool inLabel = e.Label.Contains(q, StringComparison.OrdinalIgnoreCase);
            bool inTip = !inLabel && e.Tooltip != null && e.Tooltip.Contains(q, StringComparison.OrdinalIgnoreCase);
            if (!inLabel && !inTip) continue;
            // One row per label/control: the label TextBlock (earlier in the tree) wins over its control's tooltip
            if (!seen.Add(e.Context + "\u001F" + e.Label)) continue;
            var display = inLabel
                ? Excerpt(e.Label, q, 160)
                : $"{Excerpt(e.Label, e.Label, 60)} — {Excerpt(e.Tooltip!, q, 110)}";
            results.Add((e, display));
        }
        return results;
    }

    /// <summary>Shortens <paramref name="text"/> to about <paramref name="max"/> chars around the first match.</summary>
    internal static string Excerpt(string text, string q, int max)
    {
        if (text.Length <= max) return text;
        int idx = Math.Max(0, text.IndexOf(q, StringComparison.OrdinalIgnoreCase));
        int start = Math.Max(0, Math.Min(idx - max / 3, text.Length - max));
        var part = text.Substring(start, max).Trim();
        return (start > 0 ? "…" : "") + part + (start + max < text.Length ? "…" : "");
    }

    private void RenderSearchResults(string q, List<(SearchEntry Entry, string Display)> matches)
    {
        var panel = _searchResultsPanel!;
        panel.Children.Clear();
        var header = new StackPanel { Spacing = 2 };
        header.Children.Add(new TextBlock
        {
            Text = L("Search results"),
            FontSize = 18,
            FontWeight = Microsoft.UI.Text.FontWeights.Bold,
            Foreground = UIFactory.Brush(ResourceKeys.TextPrimaryBrush),
        });
        string countText = matches.Count switch
        {
            0 => L("No settings match \"{0}\"", q),
            1 => L("1 setting matches \"{0}\"", q),
            _ => L("{0} settings match \"{1}\"", matches.Count, q),
        };
        if (matches.Count > MaxSearchResults) countText += L(". Showing the first {0}; keep typing to narrow it down.", MaxSearchResults);
        header.Children.Add(new TextBlock
        {
            Text = countText,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush),
        });
        panel.Children.Add(header);
        if (matches.Count == 0) return;

        var list = new StackPanel { Spacing = 2 };
        foreach (var (entry, display) in matches.Take(MaxSearchResults))
        {
            var content = new StackPanel { Spacing = 2 };
            content.Children.Add(new TextBlock
            {
                Text = display,
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                Foreground = UIFactory.Brush(ResourceKeys.TextPrimaryBrush),
            });
            content.Children.Add(new TextBlock
            {
                Text = entry.Context,
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Foreground = UIFactory.Brush(ResourceKeys.AccentBlueBrush),
            });
            var row = new Button
            {
                Content = content,
                Background = s_transparentBrush,
                BorderBrush = s_transparentBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12, 8, 12, 8),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
            };
            ToolTipService.SetToolTip(row, L("Go to this setting"));
            var captured = entry;
            row.Click += (_, _) =>
            {
                try { GoToSearchResult(captured); }
                catch (Exception ex) { CrashReporter.Log($"[SettingsHandler.SearchResult_Click] {ex.Message}"); }
            };
            list.Children.Add(row);
        }
        panel.Children.Add(new Border
        {
            Background = UIFactory.Brush(ResourceKeys.SurfaceRaisedBrush),
            BorderBrush = UIFactory.Brush(ResourceKeys.BorderSubtleBrush),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(8),
            Child = list,
        });
    }

    private void GoToSearchResult(SearchEntry entry)
    {
        var sv = _settingsScroll;
        if (sv == null) return;
        // Park focus on the search box first: the clicked row is about to be removed
        _settingsSearchBox?.Focus(FocusState.Programmatic);
        SelectSettingsPage(entry.SectionKey, saveAsLast: true);
        ExpandCardIfCollapsed(entry.Card);
        _window.SettingsCardsPanel.UpdateLayout();

        // Centre the setting (its row when there is one) vertically in the window
        FrameworkElement? anchor = null;
        try { anchor = FindSettingRow(entry.Element, entry.Card); }
        catch (Exception ex) { CrashReporter.Log($"[SettingsHandler.GoToSearchResult] {ex.Message}"); }
        anchor ??= entry.Element;
        var y = GetTopInSettingsContent(anchor);
        if (y == null && entry.Card != null) { anchor = entry.Card; y = GetTopInSettingsContent(entry.Card); }
        if (y == null) return;
        double height = Math.Min(anchor.ActualHeight, sv.ViewportHeight);
        double offset = sv.ViewportHeight > 0 ? (sv.ViewportHeight - height) / 2 : 80;
        double target = Math.Clamp(y.Value - offset, 0, Math.Max(0, sv.ScrollableHeight));
        _pinnedSectionKey = entry.SectionKey;
        _pinnedOffset = target;
        _navAnimating = false;
        sv.ChangeView(null, target, null, true);
        FlashCard(entry.Card, entry.Element);
    }

    private void FlashCard(Border? card, FrameworkElement? element = null)
    {
        EndCardFlash();
        if (_cardFlashTimer == null) return;
        if (card != null)
        {
            _flashCard = card;
            _flashOriginalBrush = card.BorderBrush;
            card.BorderBrush = UIFactory.Brush(ResourceKeys.AccentBlueBrush);
        }
        try { FlashSettingRow(element, card); }
        catch (Exception ex) { CrashReporter.Log($"[SettingsHandler.FlashSettingRow] {ex.Message}"); }
        if (_flashCard != null || _flashRow != null) _cardFlashTimer.Start();
    }

    private void EndCardFlash()
    {
        _cardFlashTimer?.Stop();
        if (_flashCard != null)
        {
            _flashCard.BorderBrush = _flashOriginalBrush;
            _flashCard = null;
            _flashOriginalBrush = null;
        }
        EndRowFlash();
    }

    // ── Setting row flash ─────────────────────────────────────────────────────
    // The matched setting gets its own blue outline alongside the card's. Rows are Grids/StackPanels,
    // so the border is drawn on the panel itself; the extra padding and border are cancelled out with a
    // negative margin so nothing around it moves.

    private const double RowFlashPad = 5;
    private const double RowFlashThickness = 1.5;

    private FrameworkElement? _flashRow;
    private Brush? _flashRowBrush;
    private Thickness _flashRowThickness, _flashRowPadding, _flashRowMargin;
    private CornerRadius _flashRowCorner;

    private void FlashSettingRow(FrameworkElement? element, Border? card)
    {
        var row = FindSettingRow(element, card);
        if (row == null) return;
        var blue = UIFactory.Brush(ResourceKeys.AccentBlueBrush);

        if (row is Control ctl)
        {
            // A named button on its own: outline the button (it already has a border)
            _flashRow = ctl;
            _flashRowBrush = ctl.BorderBrush;
            _flashRowThickness = ctl.BorderThickness;
            ctl.BorderBrush = blue;
            if (ctl.BorderThickness.Left < 1) ctl.BorderThickness = new Thickness(1);
            return;
        }

        double grow = RowFlashPad + RowFlashThickness;
        Thickness Grow(Thickness t, double d) => new(t.Left + d, t.Top + d, t.Right + d, t.Bottom + d);
        switch (row)
        {
            case Grid g:
                _flashRow = g;
                _flashRowBrush = g.BorderBrush; _flashRowThickness = g.BorderThickness;
                _flashRowPadding = g.Padding; _flashRowMargin = g.Margin; _flashRowCorner = g.CornerRadius;
                g.Margin = Grow(g.Margin, -grow);
                g.Padding = Grow(g.Padding, RowFlashPad);
                g.BorderThickness = Grow(g.BorderThickness, RowFlashThickness);
                g.CornerRadius = new CornerRadius(6);
                g.BorderBrush = blue;
                break;
            case StackPanel sp:
                _flashRow = sp;
                _flashRowBrush = sp.BorderBrush; _flashRowThickness = sp.BorderThickness;
                _flashRowPadding = sp.Padding; _flashRowMargin = sp.Margin; _flashRowCorner = sp.CornerRadius;
                sp.Margin = Grow(sp.Margin, -grow);
                sp.Padding = Grow(sp.Padding, RowFlashPad);
                sp.BorderThickness = Grow(sp.BorderThickness, RowFlashThickness);
                sp.CornerRadius = new CornerRadius(6);
                sp.BorderBrush = blue;
                break;
        }
    }

    private void EndRowFlash()
    {
        var row = _flashRow;
        _flashRow = null;
        switch (row)
        {
            case Control ctl:
                ctl.BorderBrush = _flashRowBrush;
                ctl.BorderThickness = _flashRowThickness;
                break;
            case Grid g:
                g.BorderBrush = _flashRowBrush; g.BorderThickness = _flashRowThickness;
                g.Padding = _flashRowPadding; g.Margin = _flashRowMargin; g.CornerRadius = _flashRowCorner;
                break;
            case StackPanel sp:
                sp.BorderBrush = _flashRowBrush; sp.BorderThickness = _flashRowThickness;
                sp.Padding = _flashRowPadding; sp.Margin = _flashRowMargin; sp.CornerRadius = _flashRowCorner;
                break;
        }
        _flashRowBrush = null;
    }

    /// <summary>
    /// The element to outline for a search result: a button with its own text is outlined by itself;
    /// anything else walks up to the row that sits directly in a vertical StackPanel (the setting row).
    /// Returns null for card titles, help lines and anything that can't draw a border.
    /// </summary>
    private static FrameworkElement? FindSettingRow(FrameworkElement? element, Border? card)
    {
        if (element == null) return null;
        if (element is ButtonBase btn && btn.Content is string s && s.Any(char.IsLetterOrDigit))
            return btn;

        FrameworkElement current = element;
        while (true)
        {
            var parent = VisualTreeHelper.GetParent(current) as FrameworkElement;
            if (parent == null || ReferenceEquals(parent, card)) return null;
            if (parent is StackPanel { Orientation: Orientation.Vertical })
                return current is Grid or StackPanel or ButtonBase ? current : null;
            current = parent;
        }
    }

    // ── Text extraction helpers ───────────────────────────────────────────────

    private List<SearchEntry>? _cachedSearchIndex;
    private static readonly System.Text.RegularExpressions.Regex s_whitespaceRegex =
        new(@"\s+", System.Text.RegularExpressions.RegexOptions.Compiled);

    private static string NormalizeSearchText(string? s)
        => string.IsNullOrWhiteSpace(s) ? "" : s_whitespaceRegex.Replace(s, " ").Trim();

    private static string? GetTooltipText(DependencyObject? node)
    {
        if (node == null) return null;
        var tip = ToolTipService.GetToolTip(node);
        string? text = tip switch
        {
            null => null,
            string s => s,
            ToolTip tt => tt.Content switch
            {
                string s => s,
                DependencyObject d => CollectText(d),
                _ => null,
            },
            DependencyObject d => CollectText(d),
            _ => tip.ToString(),
        };
        text = NormalizeSearchText(text);
        return text.Length == 0 ? null : text;
    }

    private static string GetTextBlockText(TextBlock tb)
    {
        if (tb.Inlines.Count == 0) return tb.Text ?? "";
        var sb = new System.Text.StringBuilder();
        AppendInlines(tb.Inlines, sb);
        return sb.Length > 0 ? sb.ToString() : tb.Text ?? "";
    }

    private static void AppendInlines(InlineCollection inlines, System.Text.StringBuilder sb)
    {
        foreach (var inline in inlines)
        {
            switch (inline)
            {
                case Run r: sb.Append(r.Text); break;
                case LineBreak: sb.Append(' '); break;
                case Span span: AppendInlines(span.Inlines, sb); break;
            }
        }
    }

    /// <summary>Concatenates the visible text inside a small element tree (tooltips, button content).</summary>
    private static string CollectText(DependencyObject d)
    {
        var sb = new System.Text.StringBuilder();
        void Walk(DependencyObject? n)
        {
            switch (n)
            {
                case null: return;
                case UIElement u when u.Visibility == Visibility.Collapsed: return;
                case TextBlock tb: sb.Append(GetTextBlockText(tb)).Append(' '); return;
                case RichTextBlock rtb:
                    foreach (var block in rtb.Blocks)
                        if (block is Paragraph para) { AppendInlines(para.Inlines, sb); sb.Append(' '); }
                    return;
                case Panel p: foreach (var c in p.Children) Walk(c); return;
                case Border b: Walk(b.Child); return;
                case ContentControl cc:
                    if (cc.Content is string s) sb.Append(s).Append(' ');
                    else Walk(cc.Content as DependencyObject);
                    return;
            }
        }
        Walk(d);
        return sb.ToString();
    }
}
