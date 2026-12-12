// DetailLayoutHost.TimeToBeatCard.cs -- Spotlight's Time to beat card (DetailLayoutHost.Cards.cs): how long the main
// story, the story with extras and 100% take on average, next to how long you've played. The times are IGDB's
// (Services/TimeToBeatService.cs); your own come from Steam's files on this PC, else RHI's count.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

internal sealed partial class DetailLayoutHost
{
    internal const string TimeToBeatKey = "TimeToBeat";

    private StackPanel? _ttbBody;      // everything under the card's title
    private string? _ttbGame;          // the game shown or being looked up
    private int _ttbSeq;
    private long _ttbReadAt;           // your playtime is read again at most every 30 s

    private UIElement BuildTimeToBeatCard()
    {
        var head = new Grid { Margin = new Thickness(20, 16, 14, 12) };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.Children.Add(CardHeading(CardTitle(TimeToBeatKey)));
        var hide = TabsTheme.MakeIconButton(TabsTheme.GlyphClose, TabsTheme.IconButton, 10);
        hide.Width = hide.Height = hide.MinHeight = 28;
        var tip = L("Hide this card. The cog by the game counts brings it back.");
        ToolTipService.SetToolTip(hide, tip);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(hide, tip);
        hide.Click += (s, e) =>
        {
            bool keyboard = hide.FocusState == FocusState.Keyboard;
            SetCard(TimeToBeatKey, false);
            if (keyboard) _hLaunchBtn?.Focus(FocusState.Keyboard);
        };
        Grid.SetColumn(hide, 1);
        head.Children.Add(hide);

        _ttbBody = new StackPanel { Spacing = 14, Margin = new Thickness(20, 0, 20, 18) };
        var root = new StackPanel();
        root.Children.Add(head);
        root.Children.Add(_ttbBody);
        return root;
    }

    private void DropTimeToBeatCard()
    {
        _ttbSeq++;
        _ttbBody = null;
        _ttbGame = null;
    }

    /// <summary>Looks up the selected game. Between two games the card keeps the last one's times until the new ones are there.</summary>
    private void RefreshTimeToBeatCard()
    {
        if (_ttbBody == null || _window.ViewModel.SelectedGame is not { } card) return;
        var key = GameKey.FromCard(card.GameName, card.Source).ToKey();
        long now = Environment.TickCount64;
        if (key == _ttbGame && now - _ttbReadAt < 30_000) return;
        _ttbGame = key;
        _ttbReadAt = now;
        ShowTimeToBeatAsync(card, key, ++_ttbSeq).SafeFireAndForget("DetailLayoutHost.TimeToBeat");
    }

    private async Task ShowTimeToBeatAsync(GameCardViewModel card, string key, int seq)
    {
        var token = _window.LifetimeToken;
        int? appId = DetailPanelBuilder.ResolveCommunityAppId(card, _window.ViewModel.Manifest);
        var name = card.GameName;
        try
        {
            var http = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<HttpClient>(App.Services);
            var (loaded, times, played) = await Task.Run(async () =>
            {
                var data = await TimeToBeatService.GetAsync(http, token).ConfigureAwait(false);
                return (data != null, data?.Find(name, appId), PlayedMinutes(appId, key));
            }, token);
            if (seq == _ttbSeq && _ttbBody != null) RenderTimeToBeat(name, loaded, times, played);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { CrashReporter.Log("[DetailLayoutHost.TimeToBeat] Stopped: RHI is closing"); }
    }

    /// <summary>Steam's count when it has one, else what RHI counted. Reads files: off the UI thread.</summary>
    internal static int PlayedMinutes(int? appId, string gameKey) =>
        appId is int id && SteamPlaytimeService.GetMinutes(id) is > 0 and var steam ? steam : (int)GameJournalStore.GetPlaytime(gameKey).TotalMinutes;

    private void RenderTimeToBeat(string game, bool loaded, TimeToBeat? times, int played)
    {
        _ttbBody!.Children.Clear();
        (string Label, int Minutes)[] figures = times == null ? []
            : [(L("Main story"), times.Main), (L("Main + extras"), times.Extras), (L("100%"), times.Complete)];
        if (times == null)
            _ttbBody.Children.Add(CardNote(loaded
                ? L("IGDB has no times for this game yet.")
                : L("The times couldn't be downloaded. RHI tries again later."), 13));
        else
        {
            var row = new Grid { ColumnSpacing = 8 };
            for (int i = 0; i < figures.Length; i++)
            {
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var tile = MakeTimeTile(figures[i].Label, figures[i].Minutes);
                Grid.SetColumn(tile, i);
                row.Children.Add(tile);
            }
            _ttbBody.Children.Add(row);
        }

        if (played > 0)
        {
            var mine = new StackPanel { Spacing = 8 };
            var line = new Grid { ColumnSpacing = 12 };
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            line.Children.Add(new TextBlock
            {
                Text = L("You've played {0}", TimeToBeatService.Format(played)),
                FontSize = 13,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = TabsTheme.B(TabsTheme.TextControl),
            });
            mine.Children.Add(line);
            if (figures.Any(f => f.Minutes > 0))
            {
                // Towards the first figure not reached yet; full when all are passed
                var next = figures.FirstOrDefault(f => f.Minutes > played);
                if (next.Minutes > 0)
                {
                    var goal = CardNote(L("Next: {0}", next.Label), 12);
                    Grid.SetColumn(goal, 1);
                    line.Children.Add(goal);
                }
                mine.Children.Add(MakeProgressBar(next.Minutes > 0 ? (double)played / next.Minutes : 1, 8));
            }
            _ttbBody.Children.Add(mine);
        }

        var links = new Controls.WrapPanel { HorizontalSpacing = 14, VerticalSpacing = 4 };
        if (times != null)
        {
            var from = Plural(times.Players, "Average of 1 player on IGDB", "Average of {0} players on IGDB");
            links.Children.Add(times.Url is { } url ? MakeLink(from, _ => OpenWebPage(url), 12) : CardNote(from, 12));
        }
        var hltb = MakeLink(L("Look up on HowLongToBeat"), _ => OpenWebPage("https://howlongtobeat.com/?q=" + Uri.EscapeDataString(game)), 12);
        ToolTipService.SetToolTip(hltb, L("Opens a search for this game in your browser."));
        links.Children.Add(hltb);
        _ttbBody.Children.Add(links);
    }

    private static Border MakeTimeTile(string label, int minutes)
    {
        var body = new StackPanel { Spacing = 4 };
        body.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 12,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = TabsTheme.B(TabsTheme.TextSecondary),
        });
        body.Children.Add(new TextBlock
        {
            Text = minutes > 0 ? TimeToBeatService.Format(minutes) : "—",
            FontSize = 22,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = TabsTheme.B(minutes > 0 ? TabsTheme.TextPrimary : TabsTheme.TextMuted),
        });
        return TabsTheme.MakeCard(body, 12);
    }

    private static TextBlock CardHeading(string text) => new()
    {
        Text = text,
        FontSize = 18,
        FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
        Foreground = TabsTheme.B(TabsTheme.TextPrimary),
        VerticalAlignment = VerticalAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis,
    };

    private static TextBlock CardNote(string text, double size) => new()
    {
        Text = text,
        FontSize = size,
        TextWrapping = TextWrapping.Wrap,
        Foreground = TabsTheme.B(TabsTheme.TextMuted),
    };

    private static void OpenWebPage(string url)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception ex) { CrashReporter.Log($"[DetailLayoutHost.OpenWebPage] {url}: {ex.Message}"); }
    }
}
