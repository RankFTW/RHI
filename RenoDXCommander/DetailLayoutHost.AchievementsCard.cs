// DetailLayoutHost.AchievementsCard.cs -- the achievements list as an always-visible Spotlight card
// (DetailLayoutHost.Cards.cs). Same summary, search and list as the slide-out panel; while the card is on, the
// banner's strip and the panel aren't used, so they share the fields in DetailLayoutHost.Achievements.cs.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

internal sealed partial class DetailLayoutHost
{
    private const string GlyphPin = "\uE718", GlyphUnpin = "\uE77A";

    private ScrollViewer? _achCardScroll;
    private Grid? _achCardBody;        // summary, search and list: hidden when the game has no achievements
    private TextBlock? _achCardEmpty;
    private string? _achCardShows;     // the game whose list is in the card

    private bool AchCardOn => _achCardScroll != null;

    private static string AchSetKey(AchievementSet set) => $"{set.Store}:{set.GameId}";

    private UIElement BuildAchievementsCard()
    {
        var head = new Grid { Margin = new Thickness(20, 16, 14, 0) };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.Children.Add(new TextBlock
        {
            Text = L("Achievements"),
            FontSize = 18,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = TabsTheme.B(TabsTheme.TextPrimary),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        var back = MakePinButton(GlyphUnpin, L("Put the achievements back on the banner"), on: false);
        Grid.SetColumn(back, 1);
        head.Children.Add(back);

        MakeAchievementParts(out var searchRow);
        _achSummary!.Margin = new Thickness(20, 0, 20, 0);
        searchRow.Margin = new Thickness(20, 12, 20, 12);
        _achCardScroll = new ScrollViewer
        {
            Content = new Border { Padding = new Thickness(20, 0, 20, 20), Child = _achList },
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        _achCardBody = new Grid { Visibility = Visibility.Collapsed };
        _achCardBody.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _achCardBody.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _achCardBody.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(searchRow, 1);
        Grid.SetRow(_achCardScroll, 2);
        _achCardBody.Children.Add(_achSummary);
        _achCardBody.Children.Add(searchRow);
        _achCardBody.Children.Add(_achCardScroll);

        _achCardEmpty = new TextBlock
        {
            Text = L("No achievements found for this game on this PC."),
            FontSize = 13,
            TextWrapping = TextWrapping.Wrap,
            Foreground = TabsTheme.B(TabsTheme.TextMuted),
            Margin = new Thickness(20, 0, 20, 20),
            Visibility = Visibility.Collapsed,
        };

        var root = new Grid { RowSpacing = 12 };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(_achCardBody, 1);
        Grid.SetRow(_achCardEmpty, 1);
        root.Children.Add(head);
        root.Children.Add(_achCardBody);
        root.Children.Add(_achCardEmpty);
        return root;
    }

    private void DropAchievementsCard()
    {
        ReturnAchievementsPanel();
        _achCardScroll = null;
        _achCardBody = null;
        _achCardEmpty = null;
        _achCardShows = null;
    }

    /// <summary>The small button that takes the achievements off the banner (<paramref name="on"/>) or puts them back.</summary>
    private Button MakePinButton(string glyph, string tip, bool on)
    {
        var b = TabsTheme.MakeIconButton(glyph, TabsTheme.IconButton, 12);
        b.Width = 28;
        b.Height = b.MinHeight = 28;
        ToolTipService.SetToolTip(b, tip);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b, tip);
        b.Click += (s, e) =>
        {
            bool keyboard = b.FocusState == FocusState.Keyboard; // keyboard or controller: focus follows
            SetCard(AchievementsKey, on);
            if (!keyboard) return;
            _window.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
                (on ? (Control?)_achSearch : _achStrip ?? _hLaunchBtn)?.Focus(FocusState.Keyboard));
        };
        return b;
    }

    /// <summary>
    /// Shows the loaded achievements (or that there are none) in the card. Between two games the card keeps the
    /// last one's list until the new one is read, so it doesn't blink.
    /// </summary>
    private void RenderAchievementsCard()
    {
        if (!AchCardOn) return;
        bool has = _achSet != null;
        _achCardBody!.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        _achCardEmpty!.Visibility = has ? Visibility.Collapsed : Visibility.Visible;
        var shows = _achSet is { } set ? AchSetKey(set) : null;
        bool sameGame = shows != null && shows == _achCardShows;
        _achCardShows = shows;
        if (!has) return;
        if (!sameGame)
        {
            if (_achSearch is { Text.Length: > 0 }) _achSearch.Text = "";
            _achCardScroll!.ChangeView(null, 0, null, disableAnimation: true);
        }
        RenderPanel(keepScroll: sameGame);
    }

    /// <summary>Puts the loaded achievements where they belong now: the card, or the banner's strip.</summary>
    private void ShowLoadedAchievements()
    {
        if (_achSlot == null) return;
        if (AchCardOn)
        {
            _achSlot.Visibility = Visibility.Collapsed;
            RenderAchievementsCard();
        }
        else if (_achSet != null && AchievementsOn)
        {
            RenderStrip();
            _achSlot.Visibility = Visibility.Visible;
        }
    }
}
