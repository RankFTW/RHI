// DetailLayoutHost.ConsoleCard.cs -- Spotlight's Console card (DetailLayoutHost.Cards.cs): dockable live log stream
// and RHI.Cli command prompt that can be placed anywhere in a Spotlight layout, sharing the same live log buffer and
// command runner as the bottom Console drawer (MainWindow.Console.cs).

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using RenoDXCommander.Services;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

internal sealed partial class DetailLayoutHost
{
    internal const string ConsoleKey = SpotlightPageLayout.Console;

    private ScrollViewer? _consoleCardScroll;
    private StackPanel? _consoleCardLinesPanel;
    private TextBlock? _consoleCardCount;
    private TextBox? _consoleCardFilterBox;
    private Button? _consoleCardWarnOnlyBtn;
    private TextBox? _consoleCardInputBox;
    private Button? _consoleCardRunBtn;
    private Action? _consoleCardRefreshTargets;
    private bool _consoleCardWarnOnly;
    private int _consoleCardHistoryIdx = -1;
    private bool _consoleCardWired;

    private UIElement BuildConsoleCard()
    {
        var monoFont = new FontFamily("Cascadia Mono, Consolas, Courier New");

        _consoleCardCount = CardNote("", 12);
        _consoleCardCount.VerticalAlignment = VerticalAlignment.Center;

        Button MakeMiniBtn(string text, string tip, RoutedEventHandler onClick)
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
            ToolTipService.SetToolTip(b, tip);
            b.Click += onClick;
            return b;
        }

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };

        _consoleCardWarnOnlyBtn = MakeMiniBtn(L("Errors & warnings"), L("Show only warnings, errors, and CLI output"), (_, _) =>
        {
            _consoleCardWarnOnly = !_consoleCardWarnOnly;
            if (_consoleCardWarnOnlyBtn != null)
            {
                _consoleCardWarnOnlyBtn.Background = _consoleCardWarnOnly
                    ? UIFactory.Brush(ResourceKeys.AccentBlueBgBrush)
                    : UIFactory.Brush(ResourceKeys.SurfaceOverlayBrush);
                _consoleCardWarnOnlyBtn.Foreground = _consoleCardWarnOnly
                    ? UIFactory.Brush(ResourceKeys.AccentBlueBrush)
                    : UIFactory.Brush(ResourceKeys.TextSecondaryBrush);
            }
            RebuildConsoleCardLines();
        });
        actions.Children.Add(_consoleCardWarnOnlyBtn);

        actions.Children.Add(MakeMiniBtn(L("Clear"), L("Clear console output"), (_, _) => _window.ClearConsoleEntries()));

        actions.Children.Add(MakeMiniBtn(L("Copy"), L("Copy visible console output"), (_, _) =>
        {
            var visible = _window.GetConsoleEntriesSnapshot()
                .Where(e => MainWindow.MatchesConsoleFilterCore(e, _consoleCardWarnOnly, _consoleCardFilterBox?.Text))
                .Select(e => e.Text);
            var dp = new DataPackage();
            dp.SetText(string.Join(Environment.NewLine, visible));
            Clipboard.SetContent(dp);
        }));

        actions.Children.Add(MakeMiniBtn(L("Open log"), L("Open the full session log file"), (_, _) => MainWindow.OpenCurrentSessionLog()));

        var head = MakeCardHead(ConsoleKey, _consoleCardCount, actions);

        // Filter row
        _consoleCardFilterBox = new TextBox
        {
            PlaceholderText = L("Filter logs..."),
            FontSize = 11.5,
            Height = 28,
            MinHeight = 28,
            Padding = new Thickness(8, 3, 8, 3),
            Margin = new Thickness(16, 0, 16, 8),
        };
        _consoleCardFilterBox.TextChanged += (_, _) => RebuildConsoleCardLines();

        // Log output area
        _consoleCardLinesPanel = new StackPanel
        {
            Spacing = 1,
            Padding = new Thickness(12, 6, 12, 6),
        };
        _consoleCardScroll = new ScrollViewer
        {
            Content = _consoleCardLinesPanel,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            Background = UIFactory.ThemedBrush(Windows.UI.Color.FromArgb(0xFF, 0x0A, 0x0E, 0x15)),
            CornerRadius = new CornerRadius(8),
            Margin = new Thickness(16, 0, 16, 8),
        };

        // CLI command input bar
        var inputGrid = new Grid
        {
            Margin = new Thickness(16, 0, 16, 14),
            ColumnSpacing = 8,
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

        _consoleCardInputBox = new TextBox
        {
            FontFamily = monoFont,
            FontSize = 12,
            Height = 30,
            MinHeight = 30,
            Padding = new Thickness(8, 4, 8, 4),
            PlaceholderText = L("Type an RHI.Cli command (e.g. help, list, status \"Game\", driver-status)..."),
        };
        _consoleCardInputBox.KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Enter)
            {
                e.Handled = true;
                RunConsoleCardInput();
            }
            else if (e.Key == VirtualKey.Up && _window._consoleHistory.Count > 0)
            {
                e.Handled = true;
                _consoleCardHistoryIdx = _consoleCardHistoryIdx <= 0 ? _window._consoleHistory.Count - 1 : _consoleCardHistoryIdx - 1;
                _consoleCardInputBox.Text = _window._consoleHistory[_consoleCardHistoryIdx];
                _consoleCardInputBox.SelectionStart = _consoleCardInputBox.Text.Length;
            }
            else if (e.Key == VirtualKey.Down && _window._consoleHistory.Count > 0)
            {
                e.Handled = true;
                if (_consoleCardHistoryIdx < 0 || _consoleCardHistoryIdx >= _window._consoleHistory.Count - 1)
                {
                    _consoleCardHistoryIdx = -1;
                    _consoleCardInputBox.Text = "";
                }
                else
                {
                    _consoleCardHistoryIdx++;
                    _consoleCardInputBox.Text = _window._consoleHistory[_consoleCardHistoryIdx];
                    _consoleCardInputBox.SelectionStart = _consoleCardInputBox.Text.Length;
                }
            }
        };
        Grid.SetColumn(_consoleCardInputBox, 1);
        inputGrid.Children.Add(_consoleCardInputBox);

        _consoleCardRunBtn = new Button
        {
            Content = L("Run"),
            FontSize = 11.5,
            Height = 30,
            Padding = new Thickness(12, 0, 12, 0),
            CornerRadius = new CornerRadius(6),
            Background = UIFactory.Brush(ResourceKeys.AccentBlueBgBrush),
            Foreground = UIFactory.Brush(ResourceKeys.AccentBlueBrush),
            BorderBrush = UIFactory.Brush(ResourceKeys.AccentBlueBorderBrush),
            BorderThickness = new Thickness(1),
        };
        _consoleCardRunBtn.Click += (_, _) => RunConsoleCardInput();
        Grid.SetColumn(_consoleCardRunBtn, 2);
        inputGrid.Children.Add(_consoleCardRunBtn);

        // Click-to-build command bar
        var (builderBar, refreshBuilderTargets) = _window.CreateConsoleCommandBuilderBar(() => _consoleCardInputBox, cardStyle: true);
        _consoleCardRefreshTargets = refreshBuilderTargets;

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(head, 0);
        Grid.SetRow(_consoleCardFilterBox, 1);
        Grid.SetRow(_consoleCardScroll, 2);
        Grid.SetRow(builderBar, 3);
        Grid.SetRow(inputGrid, 4);
        root.Children.Add(head);
        root.Children.Add(_consoleCardFilterBox);
        root.Children.Add(_consoleCardScroll);
        root.Children.Add(builderBar);
        root.Children.Add(inputGrid);

        if (!_consoleCardWired)
        {
            _consoleCardWired = true;
            _window.ConsoleEntriesAppended += OnConsoleCardEntriesAppended;
            _window.ConsoleEntriesCleared += OnConsoleCardEntriesCleared;
            _window.ConsoleCommandRunningChanged += OnConsoleCardCommandRunningChanged;
            _window.RegisterConsoleCardSubscriber(true);
        }

        RebuildConsoleCardLines();
        return root;
    }

    private void DropConsoleCard()
    {
        if (_consoleCardWired)
        {
            _consoleCardWired = false;
            _window.ConsoleEntriesAppended -= OnConsoleCardEntriesAppended;
            _window.ConsoleEntriesCleared -= OnConsoleCardEntriesCleared;
            _window.ConsoleCommandRunningChanged -= OnConsoleCardCommandRunningChanged;
            _window.RegisterConsoleCardSubscriber(false);
        }
        _consoleCardScroll = null;
        _consoleCardLinesPanel = null;
        _consoleCardCount = null;
        _consoleCardFilterBox = null;
        _consoleCardWarnOnlyBtn = null;
        _consoleCardInputBox = null;
        _consoleCardRunBtn = null;
        _consoleCardRefreshTargets = null;
        _consoleCardHistoryIdx = -1;
    }

    private void RefreshConsoleCard() => _consoleCardRefreshTargets?.Invoke();

    private void RunConsoleCardInput()
    {
        if (_consoleCardInputBox == null) return;
        var raw = _consoleCardInputBox.Text.Trim();
        if (string.IsNullOrEmpty(raw)) return;
        _consoleCardInputBox.Text = "";
        _consoleCardHistoryIdx = -1;
        _window.ExecuteConsoleCommandAsync(raw).SafeFireAndForget("DetailLayoutHost.ConsoleCard.Run");
    }

    private void OnConsoleCardEntriesAppended(
        IReadOnlyList<MainWindow.ConsoleEntry> added,
        IReadOnlyList<MainWindow.ConsoleEntry> evicted)
    {
        if (_consoleCardLinesPanel == null) return;
        bool nearBottom = MainWindow.IsNearConsoleBottom(_consoleCardScroll);
        MainWindow.ApplyConsoleDeltaToPanel(
            _consoleCardLinesPanel,
            added,
            evicted,
            e => MainWindow.MatchesConsoleFilterCore(e, _consoleCardWarnOnly, _consoleCardFilterBox?.Text));
        UpdateConsoleCardCount();
        if (nearBottom) _window.ScrollConsoleToBottom(_consoleCardScroll);
    }

    private void OnConsoleCardEntriesCleared()
    {
        _consoleCardLinesPanel?.Children.Clear();
        UpdateConsoleCardCount();
    }

    private void OnConsoleCardCommandRunningChanged(bool running)
    {
        if (_consoleCardRunBtn != null) _consoleCardRunBtn.IsEnabled = !running;
    }

    private void RebuildConsoleCardLines()
    {
        if (_consoleCardLinesPanel == null) return;
        _consoleCardLinesPanel.Children.Clear();
        var filter = _consoleCardFilterBox?.Text;
        foreach (var entry in _window.GetConsoleEntriesSnapshot())
            if (MainWindow.MatchesConsoleFilterCore(entry, _consoleCardWarnOnly, filter))
                _consoleCardLinesPanel.Children.Add(MainWindow.MakeConsoleLineBlock(entry));
        UpdateConsoleCardCount();
        _window.ScrollConsoleToBottom(_consoleCardScroll);
    }

    private void UpdateConsoleCardCount()
    {
        if (_consoleCardCount != null)
            _consoleCardCount.Text = L("{0} lines", _consoleCardLinesPanel?.Children.Count ?? 0);
    }
}
