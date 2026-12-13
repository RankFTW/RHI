// DetailLayoutHost.ActivityCard.cs -- Spotlight's Play activity card (DetailLayoutHost.Cards.cs): a chart of how long
// the game was played per day or month, and its last sessions with their times (Services/PlaySessionStore.cs).

using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

internal sealed partial class DetailLayoutHost
{
    internal const string ActivityKey = "PlayActivity";
    private const int ActivityDays = 30, ActivityMonths = 12, ActivitySessions = 10;
    private const double ActivityChartHeight = 110;

    private StackPanel? _actBody;
    private string? _actGame;
    private int _actSeq;
    private long _actReadAt;
    private bool _actByMonth; // until RHI closes

    private UIElement BuildActivityCard() => MakeScrollCard(ActivityKey, out _actBody);

    private void DropActivityCard()
    {
        _actSeq++;
        _actBody = null;
        _actGame = null;
    }

    private void RefreshActivityCard() => RefreshActivityCard(force: false);

    internal void RefreshActivityCard(bool force)
    {
        if (_actBody == null || _window.ViewModel.SelectedGame is not { } card) return;
        var key = GameKey.FromCard(card.GameName, card.Source).ToKey();
        long now = Environment.TickCount64;
        if (!force && key == _actGame && now - _actReadAt < 30_000) return;
        _actGame = key;
        _actReadAt = now;
        ShowActivityAsync(card, key, ++_actSeq).SafeFireAndForget("DetailLayoutHost.Activity");
    }

    private async Task ShowActivityAsync(GameCardViewModel card, string key, int seq)
    {
        int? appId = DetailPanelBuilder.ResolveCommunityAppId(card, _window.ViewModel.Manifest);
        int? steamId = card.DetectedGame?.SteamAppId;
        var (sessions, total) = await Task.Run(() =>
        {
            GameLastPlayed.Refresh();
            return (PlaySessionStore.Get(key, steamId), PlayedMinutes(appId, key));
        });
        var lastKnown = GameLastPlayed.Get(card);
        if (seq == _actSeq && _actBody != null) RenderActivity(sessions, total, lastKnown);
    }

    private void RenderActivity(List<PlaySession> sessions, int total, DateTime? lastKnown)
    {
        _actBody!.Children.Clear();
        var last = sessions.Count > 0 && (lastKnown == null || sessions[^1].End > lastKnown) ? sessions[^1].End : lastKnown;
        var today = DateOnly.FromDateTime(DateTime.Now);
        var month = PlaySessionStore.PerDay(sessions, today.AddDays(1 - ActivityDays), ActivityDays, TimeZoneInfo.Local);

        var tiles = new Grid { ColumnSpacing = 8 };
        (string Label, string Value)[] figures =
        {
            (L("Last played"), last is { } l ? DayName(l) : "—"),
            (L("In total"), total > 0 ? TimeToBeatService.Format(total) : "—"),
            (L("Last 30 days"), month.Sum() >= 60 ? TimeToBeatService.Format((int)(month.Sum() / 60)) : "—"),
        };
        for (int i = 0; i < figures.Length; i++)
        {
            tiles.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var tile = MakeFigureTile(figures[i].Label, figures[i].Value, 17);
            Grid.SetColumn(tile, i);
            tiles.Children.Add(tile);
        }
        _actBody.Children.Add(tiles);

        if (sessions.Count == 0)
        {
            _actBody.Children.Add(CardNote(L("Nothing to show yet. From now on RHI notes when you play, while it's open or in the tray."), 13));
            return;
        }

        var bars = new List<(string Name, string ShortName, long Seconds)>();
        if (_actByMonth)
        {
            var first = new DateOnly(today.Year, today.Month, 1).AddMonths(1 - ActivityMonths);
            var days = PlaySessionStore.PerDay(sessions, first, today.DayNumber - first.DayNumber + 1, TimeZoneInfo.Local);
            for (int m = 0; m < ActivityMonths; m++)
            {
                var at = first.AddMonths(m);
                long sum = 0;
                for (var d = at; d.Month == at.Month && d <= today; d = d.AddDays(1)) sum += days[d.DayNumber - first.DayNumber];
                bars.Add((at.ToString("MMMM yyyy", CultureInfo.CurrentCulture), at.ToString("MMM", CultureInfo.CurrentCulture), sum));
            }
        }
        else
            for (int i = 0; i < ActivityDays; i++)
            {
                var d = today.AddDays(i + 1 - ActivityDays);
                bars.Add((d.ToString("ddd d MMM", CultureInfo.CurrentCulture), d.ToString("d MMM", CultureInfo.CurrentCulture), month[i]));
            }

        var head = new Grid { ColumnSpacing = 10 };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        long most = bars.Max(b => b.Seconds);
        var top = CardNote(most == 0 ? (_actByMonth ? L("Not played in the last 12 months") : L("Not played in the last 30 days"))
            : _actByMonth ? L("Most in a month: {0}", PlayLength(most)) : L("Most in a day: {0}", PlayLength(most)), 12);
        top.VerticalAlignment = VerticalAlignment.Center;
        head.Children.Add(top);
        var pick = TabsTheme.MakeSegmented(new[] { L("30 days"), L("12 months") }, _actByMonth ? 1 : 0, i =>
        {
            _actByMonth = i == 1;
            RenderActivity(sessions, total, lastKnown);
        });
        pick.MinWidth = 190;
        Grid.SetColumn(pick, 1);
        head.Children.Add(pick);
        _actBody.Children.Add(head);
        _actBody.Children.Add(MakeActivityChart(bars, most));

        _actBody.Children.Add(new TextBlock
        {
            Text = L("Last sessions"),
            FontSize = 13,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = TabsTheme.B(TabsTheme.TextSecondary),
        });
        var list = new StackPanel { Spacing = 8 };
        foreach (var s in Enumerable.Reverse(sessions).Take(ActivitySessions)) list.Children.Add(MakeSessionRow(s));
        _actBody.Children.Add(list);
    }

    private static UIElement MakeActivityChart(List<(string Name, string ShortName, long Seconds)> bars, long most)
    {
        var chart = new Grid { Height = ActivityChartHeight, ColumnSpacing = bars.Count > 20 ? 3 : 8, BorderBrush = TabsTheme.B(TabsTheme.CardBorder), BorderThickness = new Thickness(0, 0, 0, 1) };
        for (int i = 0; i < bars.Count; i++)
        {
            var (name, _, seconds) = bars[i];
            chart.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            // The whole column answers to the mouse, not only a short bar
            var column = new Grid { Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent) };
            if (seconds > 0)
                column.Children.Add(new Border
                {
                    Height = Math.Max(4, (ActivityChartHeight - 1) * seconds / most),
                    VerticalAlignment = VerticalAlignment.Bottom,
                    CornerRadius = new CornerRadius(3, 3, 0, 0),
                    Background = TabsTheme.B(TabsTheme.Accent),
                });
            ToolTipService.SetToolTip(column, seconds > 0 ? $"{name}: {PlayLength(seconds)}" : L("{0}: not played", name));
            Grid.SetColumn(column, i);
            chart.Children.Add(column);
        }
        var dates = new Grid();
        (int Bar, HorizontalAlignment Side)[] marks = { (0, HorizontalAlignment.Left), (bars.Count / 2, HorizontalAlignment.Center), (bars.Count - 1, HorizontalAlignment.Right) };
        foreach (var (bar, side) in marks)
        {
            var text = CardNote(bars[bar].ShortName, 11);
            text.HorizontalAlignment = side;
            dates.Children.Add(text);
        }
        var all = new StackPanel { Spacing = 5 };
        all.Children.Add(chart);
        all.Children.Add(dates);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(chart, string.Join(", ", bars.Where(b => b.Seconds > 0).Select(b => $"{b.Name}: {PlayLength(b.Seconds)}")));
        return all;
    }

    private static Grid MakeSessionRow(PlaySession s)
    {
        var c = CultureInfo.CurrentCulture;
        DateTime start = s.Start.ToLocalTime(), end = s.End.ToLocalTime();
        var row = new Grid { ColumnSpacing = 12 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.2, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });
        var day = new TextBlock { Text = start.ToString(start.Year == DateTime.Now.Year ? "ddd d MMM" : "d MMM yyyy", c), FontSize = 13, Foreground = TabsTheme.B(TabsTheme.TextPrimary) };
        var times = CardNote(s.FromSteam ? L("From Steam") : $"{start.ToString("t", c)} – {end.ToString("t", c)}", 13);
        if (s.FromSteam) ToolTipService.SetToolTip(times, L("RHI wasn't running. The length is what Steam's total grew by, so it can be more than one session."));
        times.TextWrapping = TextWrapping.NoWrap;
        var length = new TextBlock { Text = PlayLength(s.Seconds), FontSize = 13, HorizontalAlignment = HorizontalAlignment.Right, Foreground = TabsTheme.B(TabsTheme.TextSecondary) };
        Grid.SetColumn(times, 1);
        Grid.SetColumn(length, 2);
        row.Children.Add(day);
        row.Children.Add(times);
        row.Children.Add(length);
        return row;
    }

    /// <summary>"2 h 10 min", "45 min".</summary>
    private static string PlayLength(long seconds)
    {
        long minutes = Math.Max(1, (seconds + 30) / 60);
        return minutes < 60 ? L("{0} min", minutes) : minutes % 60 == 0 ? L("{0} h", minutes / 60) : L("{0} h {1} min", minutes / 60, minutes % 60);
    }

    /// <summary>"Today", "Yesterday", "5 days ago", else the date.</summary>
    private static string DayName(DateTime utc)
    {
        var local = utc.ToLocalTime();
        int days = (DateTime.Today - local.Date).Days;
        return days <= 0 ? L("Today") : days == 1 ? L("Yesterday") : days < 14 ? L("{0} days ago", days)
            : local.ToString("d MMM yyyy", CultureInfo.CurrentCulture);
    }
}
