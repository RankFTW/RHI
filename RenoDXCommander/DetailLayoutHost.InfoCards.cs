// DetailLayoutHost.InfoCards.cs -- four of Spotlight's cards (DetailLayoutHost.Cards.cs): Notes (the same ones as the
// overlay and the game menu, GameJournalStore), Recent changes (GameChangeLog), and News and About the game
// (SteamGameInfoService, for a game from any store that's also on Steam).

using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

internal sealed partial class DetailLayoutHost
{
    internal const string NotesKey = "GameNotes", ChangesKey = "RecentChanges", NewsKey = "GameNews", AboutKey = "AboutGame";

    private static HttpClient Http => Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<HttpClient>(App.Services);

    private readonly Dictionary<string, ScrollViewer> _cardScrolls = new(StringComparer.Ordinal);

    /// <summary>A card with a title and content that scrolls when the card is lower than it.</summary>
    private Grid MakeScrollCard(string key, out StackPanel body, FrameworkElement? action = null)
    {
        body = new StackPanel { Spacing = 14, Margin = new Thickness(20, 0, 20, 18) };
        var scroll = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, IsTabStop = false };
        _cardScrolls[key] = scroll;
        return MakeCardRoot(MakeCardHead(key, action: action), scroll);
    }

    private static Grid MakeCardRoot(FrameworkElement head, FrameworkElement content)
    {
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(content, 1);
        root.Children.Add(head);
        root.Children.Add(content);
        return root;
    }

    // ── Notes ─────────────────────────────────────────────────────────────────

    private TextBox? _notesBox;
    private string? _notesGame;        // whose notes are in the box
    private bool _notesSetting;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _notesTimer;

    private UIElement BuildNotesCard()
    {
        _notesBox = new TextBox
        {
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            PlaceholderText = L("Codes, routes, settings to remember…"),
            Margin = new Thickness(20, 0, 20, 18),
            VerticalAlignment = VerticalAlignment.Stretch,
        };
        TabsTheme.StyleInput(_notesBox);
        _notesBox.MinHeight = 110;
        _notesBox.VerticalContentAlignment = VerticalAlignment.Top;
        ScrollViewer.SetVerticalScrollBarVisibility(_notesBox, ScrollBarVisibility.Auto);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_notesBox, CardTitle(NotesKey));
        _notesTimer = _window.DispatcherQueue.CreateTimer();
        _notesTimer.Interval = TimeSpan.FromMilliseconds(800);
        _notesTimer.IsRepeating = false;
        _notesTimer.Tick += (_, _) => SaveNotesCard();
        _notesBox.TextChanged += (s, e) => { if (!_notesSetting) _notesTimer?.Start(); };
        _notesBox.LostFocus += (s, e) => SaveNotesCard();
        GameJournalStore.NotesChanged += OnNotesChanged;
        return MakeCardRoot(MakeCardHead(NotesKey), _notesBox);
    }

    private void DropNotesCard()
    {
        SaveNotesCard();
        GameJournalStore.NotesChanged -= OnNotesChanged;
        _notesTimer = null;
        _notesBox = null;
        _notesGame = null;
    }

    /// <summary>Saves what's been typed (a moment after the last key, on leaving the box, another game, or closing RHI).</summary>
    internal void SaveNotesCard()
    {
        _notesTimer?.Stop();
        if (_notesBox == null || _notesGame is not { } game || _notesBox.Text == GameJournalStore.GetNotes(game)) return;
        GameJournalStore.SetNotes(game, _notesBox.Text);
    }

    private void RefreshNotesCard()
    {
        if (_notesBox == null || _window.ViewModel.SelectedGame is not { } card) return;
        var key = GameKey.FromCard(card.GameName, card.Source).ToKey();
        if (key == _notesGame) return;
        SaveNotesCard();
        _notesGame = key;
        ShowNotes();
    }

    private void ShowNotes()
    {
        if (_notesBox == null || _notesGame == null) return;
        _notesSetting = true;
        _notesBox.Text = GameJournalStore.GetNotes(_notesGame);
        _notesSetting = false;
        // TextChanged comes later for a text set in code: what it starts finds nothing to save
    }

    /// <summary>The notes were changed somewhere else (overlay, game menu, RHI.Cli). Not while typing here.</summary>
    private void OnNotesChanged(string key) => _window.DispatcherQueue.TryEnqueue(() =>
    {
        if (_notesBox == null || _notesBox.FocusState != FocusState.Unfocused || !string.Equals(key, _notesGame, StringComparison.OrdinalIgnoreCase)) return;
        if (_notesBox.Text.TrimEnd() != GameJournalStore.GetNotes(key)) ShowNotes();
    });

    // ── Recent changes ────────────────────────────────────────────────────────

    private const int ChangesShown = 40;
    private StackPanel? _chgBody;
    private string? _chgGame;

    private UIElement BuildChangesCard() => MakeScrollCard(ChangesKey, out _chgBody);

    private void DropChangesCard()
    {
        _chgBody = null;
        _chgGame = null;
    }

    private void RefreshChangesCard() => RefreshChangesCard(force: false);

    internal void RefreshChangesCard(bool force)
    {
        if (_chgBody == null || _window.ViewModel.SelectedGame is not { } card) return;
        var key = GameKey.FromCard(card.GameName, card.Source).ToKey();
        if (!force && key == _chgGame) return;
        _chgGame = key;
        var changes = GameChangeLog.Get(key);
        _chgBody.Children.Clear();
        _chgBody.Spacing = 10;
        if (changes.Count == 0)
        {
            _chgBody.Children.Add(CardNote(L("Nothing has changed yet. Updates of the game and of its components show up here."), 13));
            return;
        }
        string? day = null;
        foreach (var c in changes.Take(ChangesShown))
        {
            var name = DayName(c.At);
            if (name != day)
            {
                _chgBody.Children.Add(new TextBlock
                {
                    Text = name,
                    FontSize = 12,
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    Foreground = TabsTheme.B(TabsTheme.TextSecondary),
                    Margin = new Thickness(0, day == null ? 0 : 6, 0, 0),
                });
                day = name;
            }
            _chgBody.Children.Add(MakeChangeRow(c));
        }
    }

    private static Grid MakeChangeRow(GameChange c)
    {
        bool game = c.What == GameChangeLog.Game;
        var row = new Grid { ColumnSpacing = 12 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var text = new StackPanel { Spacing = 1 };
        text.Children.Add(new TextBlock
        {
            Text = ChangeText(c),
            FontSize = 14,
            TextWrapping = TextWrapping.Wrap,
            Foreground = TabsTheme.B(game ? TabsTheme.Accent : TabsTheme.TextPrimary),
        });
        var versions = c.From is { Length: > 0 } from && c.To is { Length: > 0 } to ? $"{from} → {to}" : c.To is { Length: > 0 } only ? only : c.From;
        if (game) versions = L("Build {0}", versions);
        if (!string.IsNullOrEmpty(versions)) text.Children.Add(CardNote(versions, 12));
        row.Children.Add(text);
        var at = CardNote(c.At.ToLocalTime().ToString("t", CultureInfo.CurrentCulture), 12);
        at.Margin = new Thickness(0, 2, 0, 0);
        Grid.SetColumn(at, 1);
        row.Children.Add(at);
        return row;
    }

    private static string ChangeText(GameChange c) =>
        c.What == GameChangeLog.Game ? L("The game was updated")
        : c.From == null ? L("{0} installed", c.What)
        : c.To == null ? L("{0} removed", c.What)
        : GameChangeLog.IsOlder(c.To, c.From) ? L("{0} changed to an older version", c.What)
        : L("{0} updated", c.What);

    // ── News ──────────────────────────────────────────────────────────────────

    private StackPanel? _newsBody;
    private string? _newsGame;
    private int _newsSeq;
    private long _newsReadAt;

    private UIElement BuildNewsCard() => MakeScrollCard(NewsKey, out _newsBody);

    private void DropNewsCard()
    {
        _newsSeq++;
        _newsBody = null;
        _newsGame = null;
    }

    private void RefreshNewsCard()
    {
        if (_newsBody == null || _window.ViewModel.SelectedGame is not { } card) return;
        var key = GameKey.FromCard(card.GameName, card.Source).ToKey();
        long now = Environment.TickCount64;
        if (key == _newsGame && now - _newsReadAt < 15 * 60_000) return;
        bool same = key == _newsGame;
        _newsGame = key;
        _newsReadAt = now;
        ShowFromSteamAsync(card, _newsBody, !same, () => _newsSeq, ++_newsSeq, SteamGameInfoService.GetNewsAsync, RenderNews).SafeFireAndForget("DetailLayoutHost.News");
    }

    /// <summary>
    /// Finds the game on Steam, loads something about it and shows it, unless another game was picked meanwhile.
    /// The last game's content stays, dimmed, until then.
    /// </summary>
    private async Task ShowFromSteamAsync<T>(GameCardViewModel card, StackPanel body, bool dim, Func<int> current, int seq,
        Func<HttpClient, int, CancellationToken, Task<T?>> load, Action<string, int?, T?> render) where T : class
    {
        var token = _window.LifetimeToken;
        var name = card.GameName;
        int? known = DetailPanelBuilder.ResolveCommunityAppId(card, _window.ViewModel.Manifest);
        if (dim) body.Opacity = 0.4;
        try
        {
            await Task.Delay(250, token); // going through the list quickly doesn't ask for every game
            if (seq != current()) return;
            var http = Http;
            var (appId, found) = await Task.Run(async () =>
            {
                var id = await SteamGameInfoService.FindAppIdAsync(http, name, known, token).ConfigureAwait(false);
                return (id, id is int app ? await load(http, app, token).ConfigureAwait(false) : null);
            }, token);
            if (seq != current()) return;
            body.Children.Clear();
            render(name, appId, found);
            body.Opacity = 1;
            if (dim && body.Parent is ScrollViewer scroll) scroll.ChangeView(null, 0, null, disableAnimation: true);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { CrashReporter.Log("[DetailLayoutHost.ShowFromSteam] Stopped: RHI is closing"); }
    }

    private void RenderNews(string game, int? appId, IReadOnlyList<SteamNews>? news)
    {
        if (_newsBody == null) return;
        _newsBody.Spacing = 8;
        if (appId is not int id || news is not { Count: > 0 })
        {
            _newsBody.Children.Add(CardNote(appId == null ? L("This game isn't on Steam, so there's no news for it.")
                : news == null ? L("Steam couldn't be reached. RHI tries again later.") : L("There are no posts for this game yet."), 13));
            return;
        }
        var pictures = new List<FrameworkElement>();
        foreach (var n in news) _newsBody.Children.Add(MakeNewsRow(n, pictures));
        _newsBody.Children.Add(MakeLink(L("All news on Steam"), _ => OpenWebPage(SteamGameInfoService.NewsPage(id)), 13));

        // In a narrow card the text needs the pictures' room
        void Fit(double width)
        {
            foreach (var p in pictures) p.Visibility = width is > 0 and < 380 ? Visibility.Collapsed : Visibility.Visible;
        }
        _newsFit = Fit;
        if (!_newsFitHooked.Equals(_newsBody))
        {
            _newsFitHooked = _newsBody;
            _newsBody.SizeChanged += (s, e) => { if (e.NewSize.Width != e.PreviousSize.Width) _newsFit?.Invoke(e.NewSize.Width); };
        }
        Fit(_newsBody.ActualWidth);
    }

    private Action<double>? _newsFit;
    private object _newsFitHooked = new();

    private Button MakeNewsRow(SteamNews n, List<FrameworkElement> pictures)
    {
        var grid = new Grid(); // the picture has its own margin: without one the text starts at the left
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        if (n.Image is { } image)
        {
            var picture = new Border
            {
                Width = 128,
                Height = 72,
                Margin = new Thickness(0, 0, 14, 0),
                CornerRadius = new CornerRadius(8),
                VerticalAlignment = VerticalAlignment.Top,
                Background = new Microsoft.UI.Xaml.Media.ImageBrush
                {
                    ImageSource = new BitmapImage(new Uri(image)) { DecodePixelWidth = 256 },
                    Stretch = Microsoft.UI.Xaml.Media.Stretch.UniformToFill,
                },
            };
            pictures.Add(picture);
            grid.Children.Add(picture);
        }
        var text = new StackPanel { Spacing = 3 };
        text.Children.Add(new TextBlock
        {
            Text = n.Title,
            FontSize = 14,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            MaxLines = 2,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = TabsTheme.B(TabsTheme.TextPrimary),
        });
        var line = CardNote("", 12);
        line.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = DayName(n.Date) });
        if (n.Update) line.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = "  ·  " + L("Game update"), Foreground = TabsTheme.B(TabsTheme.Accent) });
        text.Children.Add(line);
        if (n.Summary.Length > 0)
            text.Children.Add(new TextBlock
            {
                Text = n.Summary,
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                MaxLines = 2,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = TabsTheme.B(TabsTheme.TextSecondary),
            });
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        var card = TabsTheme.MakeCard(grid, 12);
        TabsTheme.UseHandCursor(card);
        var button = TabsTheme.WrapTile(card, () => OpenWebPage(n.Url));
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, n.Title);
        return button;
    }

    // ── About ─────────────────────────────────────────────────────────────────

    private StackPanel? _aboutBody;
    private string? _aboutGame;
    private int _aboutSeq;

    private UIElement BuildAboutCard() => MakeScrollCard(AboutKey, out _aboutBody);

    private void DropAboutCard()
    {
        _aboutSeq++;
        _aboutBody = null;
        _aboutGame = null;
    }

    private void RefreshAboutCard()
    {
        if (_aboutBody == null || _window.ViewModel.SelectedGame is not { } card) return;
        var key = GameKey.FromCard(card.GameName, card.Source).ToKey();
        if (key == _aboutGame) return;
        _aboutGame = key;
        ShowFromSteamAsync(card, _aboutBody, dim: true, () => _aboutSeq, ++_aboutSeq, SteamGameInfoService.GetAboutAsync, RenderAbout).SafeFireAndForget("DetailLayoutHost.About");
    }

    private void RenderAbout(string game, int? appId, SteamAbout? about)
    {
        if (_aboutBody == null) return;
        if (about == null || appId is not int id)
        {
            _aboutBody.Children.Add(CardNote(appId == null ? L("This game isn't on Steam, so RHI has no details for it.") : L("Steam has no details for this game, or couldn't be reached."), 13));
            if (appId is int known) _aboutBody.Children.Add(MakeLink(L("Steam page"), _ => OpenWebPage(SteamGameInfoService.StorePage(known)), 13));
            if (appId != null) _aboutGame = null; // look again next time
            return;
        }
        if (about.Description.Length > 0)
            _aboutBody.Children.Add(new TextBlock
            {
                Text = about.Description,
                FontSize = 14,
                LineHeight = 21,
                TextWrapping = TextWrapping.Wrap,
                Foreground = TabsTheme.B(TabsTheme.TextControl),
            });

        var facts = new Grid { ColumnSpacing = 18, RowSpacing = 8 };
        facts.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        facts.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        void Fact(string label, string value)
        {
            if (value.Length == 0) return;
            int row = facts.RowDefinitions.Count;
            facts.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var name = CardNote(label, 13);
            var text = new TextBlock { Text = value, FontSize = 13, TextWrapping = TextWrapping.Wrap, Foreground = TabsTheme.B(TabsTheme.TextPrimary) };
            Grid.SetRow(name, row);
            Grid.SetRow(text, row);
            Grid.SetColumn(text, 1);
            facts.Children.Add(name);
            facts.Children.Add(text);
        }
        var makers = string.Join(", ", about.Developers);
        var publishers = string.Join(", ", about.Publishers);
        Fact(L("Released"), about.ReleaseDate);
        Fact(L("Developer"), makers);
        if (publishers != makers) Fact(L("Publisher"), publishers);
        Fact(L("Genres"), string.Join(", ", about.Genres));
        if (about.Reviews > 0)
            Fact(L("Steam reviews"), L("{0}, {1}% of {2}", SteamGameInfoService.ReviewWord(about.Positive, about.Reviews),
                (int)Math.Floor(100.0 * about.Positive / about.Reviews), about.Reviews.ToString("N0", CultureInfo.CurrentCulture)));
        if (about.Metacritic is int score) Fact("Metacritic", score.ToString(CultureInfo.CurrentCulture));
        if (facts.RowDefinitions.Count > 0) _aboutBody.Children.Add(facts);

        var links = new Controls.WrapPanel { HorizontalSpacing = 16, VerticalSpacing = 4 };
        links.Children.Add(MakeLink(L("Steam page"), _ => OpenWebPage(SteamGameInfoService.StorePage(id)), 13));
        if (about.Website is { } site) links.Children.Add(MakeLink(L("Website"), _ => OpenWebPage(site), 13));
        if (about.MetacriticUrl is { } meta) links.Children.Add(MakeLink("Metacritic", _ => OpenWebPage(meta), 13));
        _aboutBody.Children.Add(links);
    }
}
