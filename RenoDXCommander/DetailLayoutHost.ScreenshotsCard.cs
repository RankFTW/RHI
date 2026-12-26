// DetailLayoutHost.ScreenshotsCard.cs -- Spotlight's Screenshots card (DetailLayoutHost.Cards.cs): the game's newest
// screenshots beside its page. Same folders, thumbnails and right-click menu as the slide-out panel
// (DetailLayoutHost.Screenshots.cs), which "Show all" opens. New and deleted pictures show up by themselves.

using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Controls;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

internal sealed partial class DetailLayoutHost
{
    /// <summary>The narrowest a picture is drawn; larger in a card that has the width of the page.</summary>
    private const double ShotCardThumb = 150, ShotCardThumbWide = 220, ShotCardWide = 1000;
    private const int ShotCardMany = 30;

    private ScrollViewer? _shotCardScroll;
    private StackPanel? _shotCardBody;
    private TextBlock? _shotCardCount;
    private FrameworkElement? _shotCardAll;    // "Show all"
    private string? _shotCardGame;             // the game shown or being read
    private string? _shotCardShows;            // what's drawn, so an unchanged folder isn't drawn again
    private (GameCardViewModel Card, string Key, GameShots Found)? _shotCardRead; // the last folder read
    private bool _shotCardScrolls;             // it has a height to fill: every newest picture, and it scrolls
    private int _shotCardSeq;
    private long _shotCardReadAt;
    private FileSystemWatcher? _shotCardWatcher;
    private DispatcherQueueTimer? _shotCardTimer;

    private UIElement BuildScreenshotsCard()
    {
        _shotCardCount = CardNote("", 13);
        _shotCardCount.VerticalAlignment = VerticalAlignment.Center;
        _shotCardAll = MakeLink(L("Show all"), _ => OpenPanel(ScreenshotsKey), 13);
        _shotCardAll.VerticalAlignment = VerticalAlignment.Center;
        ToolTipService.SetToolTip(_shotCardAll, L("Opens every screenshot of this game, and lets you choose another folder."));
        _shotCardAll.Visibility = Visibility.Collapsed;
        var head = MakeCardHead(ScreenshotsKey, _shotCardCount, _shotCardAll);

        _shotCardBody = new StackPanel { Spacing = 10, Margin = new Thickness(20, 0, 20, 18) };
        _shotCardBody.SizeChanged += (_, e) => { if (Math.Abs(e.NewSize.Width - e.PreviousSize.Width) >= 1) ShowShotCard(); };
        _shotCardScroll = new ScrollViewer
        {
            Content = _shotCardBody,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(_shotCardScroll, 1);
        root.Children.Add(head);
        root.Children.Add(_shotCardScroll);
        return root;
    }

    private void DropScreenshotsCard()
    {
        _shotCardSeq++;
        _shotCardTimer?.Stop();
        StopShotCardWatcher();
        _shotCardScroll = null;
        _shotCardBody = null;
        _shotCardCount = null;
        _shotCardAll = null;
        _shotCardGame = _shotCardShows = null;
        _shotCardRead = null;
    }

    /// <summary>
    /// The card has a height to fill (it's the last one beside the page, or the user set a height), or it's as tall
    /// as a few rows of pictures.
    /// </summary>
    private void SetShotCardScrolls(bool scrolls)
    {
        if (scrolls == _shotCardScrolls) return;
        _shotCardScrolls = scrolls;
        ShowShotCard();
    }

    /// <summary>The narrowest picture, and how many, for the card's width: whole rows, at least about six.</summary>
    private (double Thumb, int Most) ShotCardFit()
    {
        double width = _shotCardBody?.ActualWidth ?? 0;
        double thumb = width >= ShotCardWide ? ShotCardThumbWide : ShotCardThumb;
        if (_shotCardScrolls) return (thumb, ShotCardMany);
        int columns = Math.Max(1, (int)Math.Floor((width + 8) / (thumb + 8)));
        return (thumb, width <= 0 ? 6 : columns >= 6 ? columns : columns >= 3 ? columns * 2 : columns * 3);
    }

    /// <summary>Reads the selected game's folder. Between two games the card keeps the last one's pictures until the new ones are read.</summary>
    internal void RefreshScreenshotsCard(bool force = false)
    {
        if (_shotCardBody == null || _window.ViewModel.SelectedGame is not { } card) return;
        var key = GameKey.FromCard(card.GameName, card.Source).ToKey();
        long now = Environment.TickCount64;
        if (!force && key == _shotCardGame && now - _shotCardReadAt < 30_000) return;
        _shotCardGame = key;
        _shotCardReadAt = now;
        FillScreenshotsCardAsync(card, key, ++_shotCardSeq).SafeFireAndForget("DetailLayoutHost.ScreenshotsCard");
    }

    private async Task FillScreenshotsCardAsync(GameCardViewModel card, string key, int seq)
    {
        var found = await ReadShotsAsync(card);
        if (seq != _shotCardSeq || _shotCardBody == null) return;
        WatchShotCardFolder(found.Folder);

        _shotCardRead = (card, key, found);
        ShowShotCard();
    }

    /// <summary>Draws what was read, for the card's size now. Does nothing when that's what it shows already.</summary>
    private void ShowShotCard()
    {
        if (_shotCardBody == null || _shotCardRead is not var (card, key, found)) return;
        var (thumb, most) = ShotCardFit();
        var shots = found.Shots.Take(most).ToList();
        var shows = string.Join("|", new[] { key, found.Folder, found.CustomMissing.ToString(), found.Shots.Count.ToString(), $"{most}x{thumb}" }
            .Concat(shots.Select(f => $"{f.Name}*{f.LastWriteTimeUtc.Ticks}")));
        if (shows == _shotCardShows) return;
        bool sameGame = _shotCardShows?.StartsWith(key + "|", StringComparison.Ordinal) == true;
        _shotCardShows = shows;
        RenderScreenshotsCard(card, found, shots, thumb);
        if (!sameGame) _shotCardScroll!.ChangeView(null, 0, null, disableAnimation: true);
    }

    private void RenderScreenshotsCard(GameCardViewModel card, GameShots found, List<FileInfo> shots, double thumb)
    {
        _shotCardBody!.Children.Clear();
        _shotCardCount!.Text = shots.Count > 0 ? found.Shots.Count.ToString() : "";
        _shotCardAll!.Visibility = shots.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (shots.Count == 0)
        {
            _shotCardBody.Children.Add(CardNote(found.CustomMissing
                ? L("Your folder for this game wasn't found: {0}", found.Custom)
                : L("No screenshots yet. Take one in the game with ReShade's screenshot key, or choose the folder another tool saves to."), 13));
            var choose = new Button { Content = L("Choose folder…"), HorizontalAlignment = HorizontalAlignment.Left };
            TabsTheme.Apply(choose, TabsTheme.IconButton, height: 32, fontSize: 12);
            choose.Click += (_, _) => _ = ChooseScreenshotFolderAsync(card, found.CustomMissing ? card.InstallPath : found.Folder ?? card.InstallPath);
            _shotCardBody.Children.Add(choose);
            return;
        }

        var grid = new AutoFitGrid { MinColumnWidth = thumb, ColumnSpacing = 8, RowSpacing = 8, StretchFewItems = false };
        double aspect = ScreenAspect();
        int decode = (int)Math.Ceiling(320 * Math.Max(1, _window.LayoutRoot?.XamlRoot?.RasterizationScale ?? 1));
        foreach (var shot in shots) grid.Children.Add(MakeShotThumb(card, shot, aspect, decode, thumb));
        _shotCardBody.Children.Add(grid);
    }

    // ── New and deleted pictures ──────────────────────────────────────────────

    private void WatchShotCardFolder(string? folder)
    {
        if (_shotCardWatcher != null && SameFolder(_shotCardWatcher.Path, folder)) return;
        StopShotCardWatcher();
        if (folder == null) return;
        try
        {
            _shotCardWatcher = new FileSystemWatcher(folder) { IncludeSubdirectories = false, NotifyFilter = NotifyFilters.FileName };
            void Changed(string? name)
            {
                if (ScreenshotLibraryService.Extensions.Contains(Path.GetExtension(name ?? ""), StringComparer.OrdinalIgnoreCase))
                    _window.DispatcherQueue.TryEnqueue(RereadShotCardSoon);
            }
            _shotCardWatcher.Created += (_, e) => Changed(e.Name);
            _shotCardWatcher.Deleted += (_, e) => Changed(e.Name);
            _shotCardWatcher.Renamed += (_, e) => Changed(e.Name);
            _shotCardWatcher.EnableRaisingEvents = true;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[DetailLayoutHost.WatchShotCardFolder] {ex.Message}");
            StopShotCardWatcher();
        }
    }

    private void StopShotCardWatcher()
    {
        _shotCardWatcher?.Dispose();
        _shotCardWatcher = null;
    }

    private void RereadShotCardSoon()
    {
        if (_shotCardBody == null) return;
        if (_shotCardTimer == null)
        {
            _shotCardTimer = _window.DispatcherQueue.CreateTimer();
            _shotCardTimer.Interval = TimeSpan.FromMilliseconds(1200); // ReShade is still writing the file
            _shotCardTimer.IsRepeating = false;
            _shotCardTimer.Tick += (_, _) => RefreshScreenshotsCard(force: true);
        }
        _shotCardTimer.Stop();
        _shotCardTimer.Start();
    }
}
