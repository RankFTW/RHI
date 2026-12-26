// ConsoleLinesView.cs -- the log lines of a console (bottom drawer and Spotlight's Console card). Only the lines on screen
// have a control: the log keeps up to 2,000, and a TextBlock for each made typing in the filter and long replies stutter.
// WinUI 3's ItemsRepeater does that; its lines are made in C# (ConsoleLineFactory), like the rest of RHI's UI.

using System.Collections.ObjectModel;
using System.Collections.Specialized;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using RenoDXCommander.Services;

namespace RenoDXCommander;

internal enum ConsoleEntryKind { Log, Warning, Error, Command, Output }

internal sealed record ConsoleEntry(string Text, ConsoleEntryKind Kind);

/// <summary>The lines shown: a list that can be replaced or changed in bulk with one notification.</summary>
internal sealed class ConsoleLineList : ObservableCollection<ConsoleEntry>
{
    // Above this many changes at once, one "all changed" is cheaper than telling the view about each
    private const int BulkChanges = 60;

    public void ReplaceAll(IEnumerable<ConsoleEntry> entries)
    {
        var fresh = entries.ToList();
        Items.Clear();
        foreach (var e in fresh) Items.Add(e);
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }

    /// <summary>Takes the oldest <paramref name="removed"/> lines out and adds the new ones, never more than <paramref name="max"/> in all.</summary>
    public void Shift(int removed, IReadOnlyList<ConsoleEntry> added, int max)
    {
        removed = Math.Min(Math.Max(removed, Count + added.Count - max), Count);
        if (removed + added.Count > BulkChanges)
        {
            ReplaceAll(this.Skip(removed).Concat(added).TakeLast(max));
            return;
        }
        for (int i = 0; i < removed; i++) RemoveAt(0);
        foreach (var e in added) Add(e);
    }
}

internal sealed class ConsoleLinesView
{
    private static readonly TimeSpan FilterDelay = TimeSpan.FromMilliseconds(150);

    private readonly ConsoleLineList _lines = new();
    private readonly DispatcherQueueTimer _filterTimer;
    private readonly Action _rebuild;

    /// <summary>The scrolling area to put on the page.</summary>
    public ScrollViewer Scroll { get; }

    public int Count => _lines.Count;

    /// <param name="rebuild">Fills the view again (<see cref="Show"/>) with the lines the filter lets through.</param>
    public ConsoleLinesView(Action rebuild)
    {
        _rebuild = rebuild;
        Scroll = new ScrollViewer
        {
            Content = new ItemsRepeater
            {
                ItemsSource = _lines,
                ItemTemplate = new ConsoleLineFactory(),
                Layout = new StackLayout { Spacing = 1 },
                Margin = new Thickness(12, 6, 12, 6),
            },
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            Background = UIFactory.ThemedBrush(Windows.UI.Color.FromArgb(0xFF, 0x0A, 0x0E, 0x15)),
        };
        _filterTimer = Scroll.DispatcherQueue.CreateTimer();
        _filterTimer.Interval = FilterDelay;
        _filterTimer.IsRepeating = false;
        _filterTimer.Tick += (_, _) => _rebuild();
    }

    /// <summary>The filter text changed: rebuilds once the typing pauses.</summary>
    public void FilterTyped()
    {
        _filterTimer.Stop();
        _filterTimer.Start();
    }

    public void Show(IEnumerable<ConsoleEntry> entries)
    {
        _filterTimer.Stop();
        _lines.ReplaceAll(entries);
        ScrollToEnd();
    }

    /// <summary>New lines, and old ones that dropped out of the log. Follows the end when it was in view, or when asked to.</summary>
    public void Append(IReadOnlyList<ConsoleEntry> added, IReadOnlyList<ConsoleEntry> evicted, Func<ConsoleEntry, bool> matches, bool forceScroll)
    {
        bool follow = forceScroll || IsNearEnd;
        _lines.Shift(evicted.Count(matches), added.Where(matches).ToList(), MainWindow.ConsoleMaxLines);
        if (follow) ScrollToEnd();
    }

    public void Clear() => _lines.ReplaceAll([]);

    private bool IsNearEnd => Scroll.ScrollableHeight <= 1 || Scroll.ScrollableHeight - Scroll.VerticalOffset <= 48;

    public void ScrollToEnd() => Scroll.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
    {
        if (!Scroll.IsLoaded) return;
        // The height is an estimate until the last lines are made, so the first jump can stop short of the end
        for (int i = 0; i < 3; i++)
        {
            Scroll.UpdateLayout();
            if (Scroll.ScrollableHeight - Scroll.VerticalOffset <= 1) break;
            Scroll.ChangeView(null, Scroll.ScrollableHeight, null, disableAnimation: true);
        }
    });
}

/// <summary>Makes a line's TextBlock when it scrolls into view, and uses it again for another line later.</summary>
internal sealed partial class ConsoleLineFactory : IElementFactory
{
    private static readonly FontFamily MonoFont = new("Cascadia Mono, Consolas, Courier New");
    private readonly Stack<TextBlock> _free = new();

    public UIElement GetElement(ElementFactoryGetArgs args)
    {
        if (!_free.TryPop(out var line))
            line = new TextBlock { FontFamily = MonoFont, FontSize = 11.5, IsTextSelectionEnabled = true, TextWrapping = TextWrapping.NoWrap };
        if (args.Data is not ConsoleEntry entry) return line;
        line.Text = entry.Text;
        line.Foreground = UIFactory.GetBrush(entry.Kind switch
        {
            ConsoleEntryKind.Error => "#F07878",
            ConsoleEntryKind.Warning => "#E8B84A",
            ConsoleEntryKind.Command => "#7AB8FF",
            ConsoleEntryKind.Output => "#D8E6F8",
            _ => "#B8C2D0",
        });
        line.FontWeight = entry.Kind == ConsoleEntryKind.Command ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
        return line;
    }

    public void RecycleElement(ElementFactoryRecycleArgs args)
    {
        if (args.Element is TextBlock line) _free.Push(line);
    }
}
