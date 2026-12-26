// MainWindow.Console.cs -- IDE-style toggleable bottom Console drawer (built in C#, zero XAML changes):
// streams CrashReporter.Log entries live with filtering/copy/open-log and runs RHI.Cli commands directly in-process.
// Opened via the "Console" button in the bottom status bar or Ctrl+` from anywhere in the window.

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using RenoDXCommander.Services;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;
using Windows.UI.Core;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    internal const int ConsoleMaxLines = 2000;
    private const double ConsoleCompactHeight = 260;
    private const double ConsoleExpandedHeight = 460;

    internal enum ConsoleEntryKind { Log, Warning, Error, Command, Output }
    internal readonly record struct ConsoleEntry(string Text, ConsoleEntryKind Kind);

    private Button? _statusBarConsoleBtn;
    private Border? _consoleDrawer;
    private ScrollViewer? _consoleScroll;
    private StackPanel? _consoleLinesPanel;
    private TextBlock? _consoleCountText;
    private TextBox? _consoleFilterBox;
    private Button? _consoleWarnOnlyBtn;
    private Button? _consoleSizeBtn;
    private TextBox? _consoleInputBox;
    private Button? _consoleRunBtn;

    private readonly List<ConsoleEntry> _consoleEntries = new();
    private readonly ConcurrentQueue<string> _consolePendingLogs = new();
    internal readonly List<string> _consoleHistory = new();
    private int _consoleHistoryIdx = -1;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _consoleFlushTimer;
    private bool _consoleOpen;
    private bool _consoleExpanded;
    private bool _consoleWarnOnly;
    private bool _consoleSeeded;
    private bool _consoleSubscribed;
    private bool _consoleRunningCommand;
    private int _consoleCardSubscribers;

    internal event Action<IReadOnlyList<ConsoleEntry>, IReadOnlyList<ConsoleEntry>>? ConsoleEntriesAppended;
    internal event Action? ConsoleEntriesCleared;
    internal event Action<bool>? ConsoleCommandRunningChanged;

    private static readonly JsonSerializerOptions ConsoleJsonOpts = new() { WriteIndented = true };

    /// <summary>Adds the Console button to the bottom status bar and binds Ctrl+` to toggle the drawer.</summary>
    private void InitConsoleDrawer()
    {
        try
        {
            if (_statusBarConsoleBtn != null) return;
            if (StatusBarVersionText.Parent is StackPanel footerLinks)
            {
                var btn = new Button
                {
                    Content = L("Console"),
                    Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                    BorderThickness = new Thickness(0),
                    Foreground = UIFactory.Brush(ResourceKeys.FooterTextBrush),
                    FontSize = 11,
                    Padding = new Thickness(8, 2, 8, 2),
                    VerticalAlignment = VerticalAlignment.Center,
                };
                ToolTipService.SetToolTip(btn, L("Toggle RHI Console (Ctrl+`)"));
                btn.Click += (_, _) => ToggleConsoleDrawer();
                footerLinks.Children.Add(btn);
                _statusBarConsoleBtn = btn;
            }

            if (Content is UIElement rootEl)
            {
                rootEl.PreviewKeyDown += (_, e) =>
                {
                    if ((int)e.Key == 192 /* VK_OEM_3 (` / ~) */)
                    {
                        var ctrl = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control);
                        var alt  = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Menu);
                        if (ctrl.HasFlag(CoreVirtualKeyStates.Down) && !alt.HasFlag(CoreVirtualKeyStates.Down))
                        {
                            e.Handled = true;
                            ToggleConsoleDrawer();
                        }
                    }
                };
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.InitConsoleDrawer] Failed — {ex.Message}");
        }
    }

    internal void ToggleConsoleDrawer()
    {
        if (IsShuttingDown) return;
        EnsureConsoleDrawerBuilt();
        if (_consoleDrawer == null) return;

        _consoleOpen = !_consoleOpen;
        _consoleDrawer.Visibility = _consoleOpen ? Visibility.Visible : Visibility.Collapsed;

        if (_statusBarConsoleBtn != null)
        {
            _statusBarConsoleBtn.Foreground = _consoleOpen
                ? UIFactory.Brush(ResourceKeys.AccentBlueBrush)
                : UIFactory.Brush(ResourceKeys.FooterTextBrush);
        }

        if (_consoleOpen)
        {
            _drawerBuilderRefreshTargets?.Invoke();
            FlushPendingConsoleLogs();
            UpdateConsoleFlushTimer();
            ScrollConsoleToBottom(_consoleScroll);
            _consoleInputBox?.Focus(FocusState.Programmatic);
        }
        else
        {
            UpdateConsoleFlushTimer();
        }
    }

    private void EnsureConsoleDrawerBuilt()
    {
        if (_consoleDrawer != null) return;
        // When Interface size != 100%, ApplyUiScale wraps the root Grid in a Canvas and stores it in _uiScaledRoot.
        if ((_uiScaledRoot ?? Content) is not Grid rootGrid) return;

        // Insert a new Auto row right above the bottom Status Bar (row 2 -> row 3)
        if (rootGrid.RowDefinitions.Count == 3)
        {
            rootGrid.RowDefinitions.Insert(2, new RowDefinition { Height = GridLength.Auto });
            foreach (var child in rootGrid.Children)
            {
                if (child is FrameworkElement fe && Grid.GetRow(fe) == 2)
                    Grid.SetRow(fe, 3);
            }
        }

        var monoFont = new FontFamily("Cascadia Mono, Consolas, Courier New");

        var drawerGrid = new Grid();
        drawerGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });               // Header
        drawerGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Log output
        drawerGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });               // Click-to-build bar
        drawerGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });               // CLI input

        // ── Header bar ────────────────────────────────────────────────────────
        var headerGrid = new Grid
        {
            Padding = new Thickness(14, 6, 12, 6),
            ColumnSpacing = 8,
            Background = UIFactory.Brush(ResourceKeys.SurfaceHeaderBrush),
            BorderBrush = UIFactory.Brush(ResourceKeys.BorderSubtleBrush),
            BorderThickness = new Thickness(0, 0, 0, 1),
        };
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var title = new TextBlock
        {
            Text = L("Console"),
            FontSize = 12,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = UIFactory.Brush(ResourceKeys.TextPrimaryBrush),
            VerticalAlignment = VerticalAlignment.Center,
        };
        headerGrid.Children.Add(title);

        _consoleCountText = new TextBlock
        {
            Text = "",
            FontSize = 11,
            Foreground = UIFactory.Brush(ResourceKeys.TextTertiaryBrush),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4, 0, 8, 0),
        };
        Grid.SetColumn(_consoleCountText, 1);
        headerGrid.Children.Add(_consoleCountText);

        _consoleFilterBox = new TextBox
        {
            PlaceholderText = L("Filter logs..."),
            FontSize = 11.5,
            Height = 28,
            MinHeight = 28,
            MaxWidth = 280,
            HorizontalAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(8, 3, 8, 3),
        };
        _consoleFilterBox.TextChanged += (_, _) => RebuildConsoleLines();
        Grid.SetColumn(_consoleFilterBox, 2);
        headerGrid.Children.Add(_consoleFilterBox);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };

        Button MakeHeaderBtn(string text, string? tip, RoutedEventHandler onClick)
        {
            var b = new Button
            {
                Content = text,
                FontSize = 11,
                Height = 26,
                Padding = new Thickness(8, 0, 8, 0),
                CornerRadius = new CornerRadius(5),
                Background = UIFactory.Brush(ResourceKeys.SurfaceOverlayBrush),
                Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush),
                BorderBrush = UIFactory.Brush(ResourceKeys.BorderSubtleBrush),
                BorderThickness = new Thickness(1),
            };
            if (tip != null) ToolTipService.SetToolTip(b, tip);
            b.Click += onClick;
            return b;
        }

        _consoleWarnOnlyBtn = MakeHeaderBtn(L("Errors & warnings"), L("Show only warnings, errors, and CLI output"), (_, _) =>
        {
            _consoleWarnOnly = !_consoleWarnOnly;
            if (_consoleWarnOnlyBtn != null)
            {
                _consoleWarnOnlyBtn.Background = _consoleWarnOnly
                    ? UIFactory.Brush(ResourceKeys.AccentBlueBgBrush)
                    : UIFactory.Brush(ResourceKeys.SurfaceOverlayBrush);
                _consoleWarnOnlyBtn.Foreground = _consoleWarnOnly
                    ? UIFactory.Brush(ResourceKeys.AccentBlueBrush)
                    : UIFactory.Brush(ResourceKeys.TextSecondaryBrush);
            }
            RebuildConsoleLines();
        });
        actions.Children.Add(_consoleWarnOnlyBtn);

        actions.Children.Add(MakeHeaderBtn(L("Clear"), L("Clear console output"), (_, _) => ClearConsoleEntries()));

        actions.Children.Add(MakeHeaderBtn(L("Copy"), L("Copy visible console output"), (_, _) =>
        {
            var dp = new DataPackage();
            dp.SetText(string.Join(Environment.NewLine, GetVisibleConsoleEntries().Select(e => e.Text)));
            Clipboard.SetContent(dp);
        }));

        actions.Children.Add(MakeHeaderBtn(L("Open log"), L("Open the full session log file"), (_, _) => OpenCurrentSessionLog()));

        _consoleSizeBtn = MakeHeaderBtn(L("Expand"), L("Switch console height"), (_, _) =>
        {
            _consoleExpanded = !_consoleExpanded;
            if (_consoleDrawer != null)
                _consoleDrawer.Height = _consoleExpanded ? ConsoleExpandedHeight : ConsoleCompactHeight;
            if (_consoleSizeBtn != null)
                _consoleSizeBtn.Content = _consoleExpanded ? L("Compact") : L("Expand");
        });
        actions.Children.Add(_consoleSizeBtn);

        actions.Children.Add(MakeHeaderBtn("✕", L("Close console (Ctrl+`)"), (_, _) => ToggleConsoleDrawer()));

        Grid.SetColumn(actions, 3);
        headerGrid.Children.Add(actions);
        Grid.SetRow(headerGrid, 0);
        drawerGrid.Children.Add(headerGrid);

        // ── Log output area ───────────────────────────────────────────────────
        _consoleLinesPanel = new StackPanel
        {
            Spacing = 1,
            Padding = new Thickness(12, 6, 12, 6),
        };
        _consoleScroll = new ScrollViewer
        {
            Content = _consoleLinesPanel,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            Background = UIFactory.ThemedBrush(Windows.UI.Color.FromArgb(0xFF, 0x0A, 0x0E, 0x15)),
        };
        Grid.SetRow(_consoleScroll, 1);
        drawerGrid.Children.Add(_consoleScroll);

        // ── Click-to-build command bar ────────────────────────────────────────
        var builderBar = BuildConsoleCommandBuilderBar();
        Grid.SetRow(builderBar, 2);
        drawerGrid.Children.Add(builderBar);

        // ── CLI command bar ───────────────────────────────────────────────────
        var inputGrid = new Grid
        {
            Padding = new Thickness(12, 6, 12, 6),
            ColumnSpacing = 8,
            Background = UIFactory.Brush(ResourceKeys.SurfaceToolbarBrush),
            BorderBrush = UIFactory.Brush(ResourceKeys.BorderSubtleBrush),
            BorderThickness = new Thickness(0, 1, 0, 0),
        };
        inputGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        inputGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        inputGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var prompt = new TextBlock
        {
            Text = "rhi>",
            FontFamily = monoFont,
            FontSize = 12,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = UIFactory.Brush(ResourceKeys.AccentBlueBrush),
            VerticalAlignment = VerticalAlignment.Center,
        };
        inputGrid.Children.Add(prompt);

        _consoleInputBox = new TextBox
        {
            FontFamily = monoFont,
            FontSize = 12,
            Height = 30,
            MinHeight = 30,
            Padding = new Thickness(8, 4, 8, 4),
            PlaceholderText = L("Type an RHI.Cli command (e.g. help, list, status \"Game\", driver-status)..."),
        };
        _consoleInputBox.KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Enter)
            {
                e.Handled = true;
                ExecuteConsoleInputAsync().SafeFireAndForget("MainWindow.Console.Run");
            }
            else if (e.Key == VirtualKey.Up && _consoleHistory.Count > 0)
            {
                e.Handled = true;
                _consoleHistoryIdx = _consoleHistoryIdx <= 0 ? _consoleHistory.Count - 1 : _consoleHistoryIdx - 1;
                _consoleInputBox.Text = _consoleHistory[_consoleHistoryIdx];
                _consoleInputBox.SelectionStart = _consoleInputBox.Text.Length;
            }
            else if (e.Key == VirtualKey.Down && _consoleHistory.Count > 0)
            {
                e.Handled = true;
                if (_consoleHistoryIdx < 0 || _consoleHistoryIdx >= _consoleHistory.Count - 1)
                {
                    _consoleHistoryIdx = -1;
                    _consoleInputBox.Text = "";
                }
                else
                {
                    _consoleHistoryIdx++;
                    _consoleInputBox.Text = _consoleHistory[_consoleHistoryIdx];
                    _consoleInputBox.SelectionStart = _consoleInputBox.Text.Length;
                }
            }
            else if (e.Key == VirtualKey.Escape && _consoleOpen)
            {
                e.Handled = true;
                ToggleConsoleDrawer();
            }
        };
        Grid.SetColumn(_consoleInputBox, 1);
        inputGrid.Children.Add(_consoleInputBox);

        _consoleRunBtn = new Button
        {
            Content = L("Run"),
            FontSize = 11.5,
            Height = 30,
            Padding = new Thickness(14, 0, 14, 0),
            CornerRadius = new CornerRadius(6),
            Background = UIFactory.Brush(ResourceKeys.AccentBlueBgBrush),
            Foreground = UIFactory.Brush(ResourceKeys.AccentBlueBrush),
            BorderBrush = UIFactory.Brush(ResourceKeys.AccentBlueBorderBrush),
            BorderThickness = new Thickness(1),
        };
        _consoleRunBtn.Click += (_, _) => ExecuteConsoleInputAsync().SafeFireAndForget("MainWindow.Console.Run");
        Grid.SetColumn(_consoleRunBtn, 2);
        inputGrid.Children.Add(_consoleRunBtn);

        Grid.SetRow(inputGrid, 3);
        drawerGrid.Children.Add(inputGrid);

        _consoleDrawer = new Border
        {
            Height = ConsoleCompactHeight,
            BorderBrush = UIFactory.Brush(ResourceKeys.BorderDefaultBrush),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Visibility = Visibility.Collapsed,
            Child = drawerGrid,
        };
        Grid.SetRow(_consoleDrawer, 2);
        rootGrid.Children.Add(_consoleDrawer);

        EnsureConsoleFeedStarted();
        RebuildConsoleLines();
    }

    internal void EnsureConsoleFeedStarted()
    {
        if (!_consoleSeeded)
        {
            _consoleSeeded = true;
            foreach (var line in CrashReporter.GetRecentLogs())
            {
                _consoleEntries.Add(new ConsoleEntry(line, ClassifyLogLine(line)));
                if (_consoleEntries.Count > ConsoleMaxLines)
                    _consoleEntries.RemoveAt(0);
            }
        }

        if (!_consoleSubscribed)
        {
            _consoleSubscribed = true;
            CrashReporter.LogAdded += OnCrashReporterLogAdded;
            Closed += (_, _) =>
            {
                _consoleFlushTimer?.Stop();
                if (_consoleSubscribed)
                {
                    CrashReporter.LogAdded -= OnCrashReporterLogAdded;
                    _consoleSubscribed = false;
                }
            };
        }

        if (_consoleFlushTimer == null)
        {
            _consoleFlushTimer = DispatcherQueue.CreateTimer();
            _consoleFlushTimer.Interval = TimeSpan.FromMilliseconds(120);
            _consoleFlushTimer.Tick += (_, _) => FlushPendingConsoleLogs();
        }
        UpdateConsoleFlushTimer();
    }

    internal void RegisterConsoleCardSubscriber(bool active)
    {
        _consoleCardSubscribers = Math.Max(0, _consoleCardSubscribers + (active ? 1 : -1));
        if (active)
        {
            EnsureConsoleFeedStarted();
            FlushPendingConsoleLogs();
        }
        else
        {
            UpdateConsoleFlushTimer();
        }
    }

    private void UpdateConsoleFlushTimer()
    {
        if (_consoleFlushTimer == null) return;
        if (_consoleOpen || _consoleCardSubscribers > 0) _consoleFlushTimer.Start();
        else _consoleFlushTimer.Stop();
    }

    internal IReadOnlyList<ConsoleEntry> GetConsoleEntriesSnapshot()
    {
        EnsureConsoleFeedStarted();
        FlushPendingConsoleLogs();
        return _consoleEntries.ToList();
    }

    internal static void OpenCurrentSessionLog()
    {
        var path = CrashReporter.CurrentSessionLogPath;
        if (!string.IsNullOrEmpty(path) && File.Exists(path))
        {
            try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
            catch (Exception ex) { CrashReporter.Log($"[Console.OpenLog] {ex.Message}"); }
        }
    }

    private void OnCrashReporterLogAdded(string entry)
    {
        if (IsShuttingDown) return;
        _consolePendingLogs.Enqueue(entry);
        // Keep queue bounded while no console view is open
        while (_consolePendingLogs.Count > ConsoleMaxLines)
            _consolePendingLogs.TryDequeue(out _);
    }

    private void FlushPendingConsoleLogs()
    {
        if (!_consoleOpen && _consoleCardSubscribers == 0) return;
        List<ConsoleEntry>? batch = null;
        while (_consolePendingLogs.TryDequeue(out var line))
        {
            batch ??= new List<ConsoleEntry>();
            batch.Add(new ConsoleEntry(line, ClassifyLogLine(line)));
        }
        if (batch != null && batch.Count > 0)
            AppendConsoleEntriesBatch(batch, forceScroll: false);
    }

    private void AppendConsoleEntriesBatch(IReadOnlyList<ConsoleEntry> batch, bool forceScroll)
    {
        var evicted = new List<ConsoleEntry>();
        foreach (var entry in batch)
        {
            _consoleEntries.Add(entry);
            while (_consoleEntries.Count > ConsoleMaxLines)
            {
                evicted.Add(_consoleEntries[0]);
                _consoleEntries.RemoveAt(0);
            }
        }

        if (_consoleOpen && _consoleLinesPanel != null)
        {
            bool nearBottom = forceScroll || IsNearConsoleBottom(_consoleScroll);
            ApplyConsoleDeltaToPanel(_consoleLinesPanel, batch, evicted, MatchesConsoleFilter);
            UpdateConsoleCount();
            if (nearBottom) ScrollConsoleToBottom(_consoleScroll);
        }

        ConsoleEntriesAppended?.Invoke(batch, evicted);
    }

    internal static void ApplyConsoleDeltaToPanel(
        StackPanel panel,
        IReadOnlyList<ConsoleEntry> added,
        IReadOnlyList<ConsoleEntry> evicted,
        Func<ConsoleEntry, bool> matchesFilter)
    {
        int removeCount = 0;
        foreach (var old in evicted)
            if (matchesFilter(old)) removeCount++;
        while (removeCount > 0 && panel.Children.Count > 0)
        {
            panel.Children.RemoveAt(0);
            removeCount--;
        }
        foreach (var entry in added)
            if (matchesFilter(entry)) panel.Children.Add(MakeConsoleLineBlock(entry));
        while (panel.Children.Count > ConsoleMaxLines)
            panel.Children.RemoveAt(0);
    }

    private static ConsoleEntryKind ClassifyLogLine(string line)
    {
        if (line.Contains("Exception", StringComparison.OrdinalIgnoreCase)
            || line.Contains("Failed", StringComparison.OrdinalIgnoreCase)
            || line.Contains("Error", StringComparison.OrdinalIgnoreCase))
            return ConsoleEntryKind.Error;
        if (line.Contains("Warn", StringComparison.OrdinalIgnoreCase)
            || line.Contains("Skipping", StringComparison.OrdinalIgnoreCase)
            || line.Contains("Refused", StringComparison.OrdinalIgnoreCase))
            return ConsoleEntryKind.Warning;
        return ConsoleEntryKind.Log;
    }

    private void AddConsoleEntryInternal(string text, ConsoleEntryKind kind, bool appendToUi)
    {
        var entry = new ConsoleEntry(text, kind);
        if (appendToUi)
        {
            AppendConsoleEntriesBatch(new[] { entry }, forceScroll: true);
            return;
        }
        _consoleEntries.Add(entry);
        while (_consoleEntries.Count > ConsoleMaxLines)
            _consoleEntries.RemoveAt(0);
    }

    internal static bool MatchesConsoleFilterCore(ConsoleEntry entry, bool warnOnly, string? filterText)
    {
        if (warnOnly && entry.Kind == ConsoleEntryKind.Log)
            return false;
        var q = filterText?.Trim();
        if (!string.IsNullOrEmpty(q) && !entry.Text.Contains(q, StringComparison.OrdinalIgnoreCase))
            return false;
        return true;
    }

    private bool MatchesConsoleFilter(ConsoleEntry entry)
        => MatchesConsoleFilterCore(entry, _consoleWarnOnly, _consoleFilterBox?.Text);

    private IEnumerable<ConsoleEntry> GetVisibleConsoleEntries() => _consoleEntries.Where(MatchesConsoleFilter);

    private void RebuildConsoleLines()
    {
        if (_consoleLinesPanel == null) return;
        _consoleLinesPanel.Children.Clear();
        foreach (var entry in GetVisibleConsoleEntries())
            _consoleLinesPanel.Children.Add(MakeConsoleLineBlock(entry));
        UpdateConsoleCount();
        ScrollConsoleToBottom(_consoleScroll);
    }

    internal void ClearConsoleEntries()
    {
        _consoleEntries.Clear();
        while (_consolePendingLogs.TryDequeue(out _)) { }
        _consoleLinesPanel?.Children.Clear();
        UpdateConsoleCount();
        ConsoleEntriesCleared?.Invoke();
    }

    private void UpdateConsoleCount()
    {
        if (_consoleCountText != null)
            _consoleCountText.Text = L("{0} lines", _consoleLinesPanel?.Children.Count ?? 0);
    }

    internal static bool IsNearConsoleBottom(ScrollViewer? scroll)
        => scroll == null || scroll.ScrollableHeight <= 1 || (scroll.ScrollableHeight - scroll.VerticalOffset) <= 48;

    internal void ScrollConsoleToBottom(ScrollViewer? scroll = null)
    {
        var target = scroll ?? _consoleScroll;
        if (target == null) return;
        DispatcherQueue?.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            target.UpdateLayout();
            target.ChangeView(null, target.ScrollableHeight, null, disableAnimation: true);
        });
    }

    internal static TextBlock MakeConsoleLineBlock(ConsoleEntry entry)
    {
        Brush fg = entry.Kind switch
        {
            ConsoleEntryKind.Error   => UIFactory.GetBrush("#F07878"),
            ConsoleEntryKind.Warning => UIFactory.GetBrush("#E8B84A"),
            ConsoleEntryKind.Command => UIFactory.GetBrush("#7AB8FF"),
            ConsoleEntryKind.Output  => UIFactory.GetBrush("#D8E6F8"),
            _                        => UIFactory.GetBrush("#B8C2D0"),
        };
        return new TextBlock
        {
            Text = entry.Text,
            FontFamily = new FontFamily("Cascadia Mono, Consolas, Courier New"),
            FontSize = 11.5,
            Foreground = fg,
            FontWeight = entry.Kind == ConsoleEntryKind.Command
                ? Microsoft.UI.Text.FontWeights.SemiBold
                : Microsoft.UI.Text.FontWeights.Normal,
            IsTextSelectionEnabled = true,
            TextWrapping = TextWrapping.NoWrap,
        };
    }

    private async Task ExecuteConsoleInputAsync()
    {
        if (_consoleInputBox == null) return;
        var raw = _consoleInputBox.Text.Trim();
        if (string.IsNullOrEmpty(raw)) return;
        _consoleInputBox.Text = "";
        _consoleHistoryIdx = -1;
        await ExecuteConsoleCommandAsync(raw);
    }

    internal async Task ExecuteConsoleCommandAsync(string raw)
    {
        if (_consoleRunningCommand || string.IsNullOrWhiteSpace(raw)) return;
        raw = raw.Trim();

        if (_consoleHistory.Count == 0 || !_consoleHistory[^1].Equals(raw, StringComparison.Ordinal))
            _consoleHistory.Add(raw);
        if (_consoleHistory.Count > 50) _consoleHistory.RemoveAt(0);

        var parsed = ConsoleCommandParser.Parse(raw);
        if (parsed.BuiltIn == ConsoleBuiltIn.Clear)
        {
            ClearConsoleEntries();
            return;
        }

        AddConsoleEntryInternal($"rhi> {raw}", ConsoleEntryKind.Command, appendToUi: true);

        if (parsed.BuiltIn == ConsoleBuiltIn.Help)
        {
            AppendConsoleEntriesBatch(
                ConsoleCommandParser.HelpText.Split('\n').Select(line => new ConsoleEntry(line, ConsoleEntryKind.Output)).ToList(),
                forceScroll: true);
            return;
        }

        if (parsed.Error != null)
        {
            AddConsoleEntryInternal(parsed.Error, ConsoleEntryKind.Error, appendToUi: true);
            return;
        }

        void SetRunning(bool running)
        {
            _consoleRunningCommand = running;
            if (_consoleRunBtn != null) _consoleRunBtn.IsEnabled = !running;
            ConsoleCommandRunningChanged?.Invoke(running);
        }

        if (parsed.BuiltIn == ConsoleBuiltIn.Replace && parsed.ReplaceFrom != null && parsed.ReplaceTo != null)
        {
            SetRunning(true);
            try { await ExecuteConsoleReplaceAsync(parsed.ReplaceFrom, parsed.ReplaceTo); }
            catch (Exception ex) { AddConsoleEntryInternal($"Error: {ex.Message}", ConsoleEntryKind.Error, appendToUi: true); }
            finally { SetRunning(false); }
            return;
        }

        if (parsed.Request is not { } req) return;

        SetRunning(true);
        try
        {
            var reply = await RunControlRequestAsync(req);
            if (!reply.Ok)
            {
                var err = reply.Error;
                var errText = string.IsNullOrEmpty(err?.Message) ? "Command failed." : err.Message;
                var errLines = new List<ConsoleEntry> { new($"[{err?.Code ?? "error"}] {errText}", ConsoleEntryKind.Error) };
                if (!string.IsNullOrEmpty(err?.Hint))
                    errLines.Add(new($"  hint: {err.Hint}", ConsoleEntryKind.Warning));
                AppendConsoleEntriesBatch(errLines, forceScroll: true);
            }
            else if (reply.Result != null)
            {
                var json = reply.Result.ToJsonString(ConsoleJsonOpts);
                AppendConsoleEntriesBatch(
                    json.Split('\n').Select(line => new ConsoleEntry(line.TrimEnd('\r'), ConsoleEntryKind.Output)).ToList(),
                    forceScroll: true);
            }
            else
            {
                AddConsoleEntryInternal("OK", ConsoleEntryKind.Output, appendToUi: true);
            }
        }
        catch (Exception ex)
        {
            AddConsoleEntryInternal($"Error: {ex.Message}", ConsoleEntryKind.Error, appendToUi: true);
        }
        finally
        {
            SetRunning(false);
        }
    }
}
