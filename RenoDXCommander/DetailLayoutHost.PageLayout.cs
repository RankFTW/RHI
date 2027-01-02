// DetailLayoutHost.PageLayout.cs -- where Spotlight's sections go: the banner, What's installed, Tune this game and
// the cards (DetailLayoutHost.Cards.cs), each at the place and width the user gave it (Services/SpotlightPageLayout.cs).
// One BlockPanel draws them all. Moving things is DetailLayoutHost.LayoutEditor.cs.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Controls;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

internal sealed partial class DetailLayoutHost
{
    private const double PageMaxWidth = 1600; // the page's padding included

    internal const double PagePadding = 24; // above and below Spotlight's sections

    private BlockPanel? _pagePanel;
    private readonly Dictionary<string, ScaleBox> _tileBlocks = new(StringComparer.Ordinal); // What's installed, Tune this game
    private SpotlightPageLayout? _pageLayout;
    private string? _pageLayoutText;
    private string? _blocksShown;

    /// <summary>The user's layout. Change it, then call <see cref="PageLayoutChanged"/>.</summary>
    private SpotlightPageLayout PageLayout
    {
        get
        {
            var settings = _window.ViewModel.Settings;
            // Saved by 2.9.6.10 Beta 4, where the cards beside the page had a width of their own
            if (settings.SpotlightCardsWidth > 0 || SpotlightPageLayout.IsOld(settings.SpotlightPageLayout))
            {
                var old = SpotlightPageLayout.FromOld(settings.SpotlightPageLayout, settings.SpotlightPageWidth, settings.SpotlightCardsWidth,
                    settings.SpotlightPageAlign == SpotlightPageAlign.Right);
                CrashReporter.Log($"[DetailLayoutHost.PageLayout] Converted \"{settings.SpotlightPageLayout}\": {old}");
                settings.SpotlightPageLayout = old.ToString();
                settings.SpotlightCardsWidth = settings.SpotlightPageWidth = 0;
            }
            var saved = settings.SpotlightPageLayout;
            if (_pageLayout == null || saved != _pageLayoutText)
            {
                _pageLayout = SpotlightPageLayout.Parse(saved);
                _pageLayoutText = saved;
            }
            return _pageLayout;
        }
    }

    /// <summary>Keeps a changed <see cref="PageLayout"/> in the settings (not written to disk yet) and shows it.</summary>
    private void PageLayoutChanged()
    {
        KeepPageLayout();
        _window.UpdateDetailPanelWidth();
    }

    private void KeepPageLayout()
    {
        var text = PageLayout.ToString();
        if (text == SpotlightPageLayout.Default().ToString()) text = ""; // so a later RHI's default applies
        _pageLayoutText = text;
        _window.ViewModel.Settings.SpotlightPageLayout = text;
    }

    private static string BlockTitle(string key) => key switch
    {
        SpotlightPageLayout.Hero => L("Banner"),
        SpotlightPageLayout.Games => L("Games list"),
        SpotlightPageLayout.Installed => L("What's installed"),
        SpotlightPageLayout.Tune => L("Tune this game"),
        _ => CardTitle(key),
    };

    private FrameworkElement? BlockRoot(string key) =>
        key == SpotlightPageLayout.Hero ? _hero
        : key == SpotlightPageLayout.Games ? _window.PageGamesBox
        : _tileBlocks.TryGetValue(key, out var tile) ? tile
        : _spotCards.TryGetValue(key, out var card) ? card.Root : null;

    private bool BlockShown(string key) =>
        key == SpotlightPageLayout.Games
            ? (_window.ViewModel.Settings.SpotlightListInPage && _window.PageGamesBox != null)
            : (_window.ViewModel.SelectedGame != null && !PageLayout.Hidden.Contains(key) && BlockRoot(key) != null);

    /// <summary>
    /// Whether a section keeps its space on the page. With no game selected (e.g. the Hidden tab is empty) the game's sections
    /// aren't drawn, but they keep their space, so the movable Games list stays the size the user gave it instead of filling the page.
    /// </summary>
    private bool BlockTakesRoom(string key) =>
        key == SpotlightPageLayout.Games ? BlockShown(key) : (!PageLayout.Hidden.Contains(key) && BlockRoot(key) != null);

    /// <summary>
    /// How wide the page may get, in its own units: what the user dragged it to, else all the room when there are
    /// cards (or the movable games list) on it, else 1600.
    /// </summary>
    internal double PageMax
    {
        get
        {
            if (!IsSpotlight) return PageMaxWidth;
            if (_window.ViewModel.Settings.SpotlightPageWidth is > 0 and var width)
                return Math.Clamp(width, SpotlightPageLayout.MinPageWidth, SpotlightPageLayout.MaxPageWidth);
            return (_window.ViewModel.Settings.SpotlightListInPage
                    || SpotlightPageLayout.Keys.Any(k => SpotlightPageLayout.IsCard(k) && BlockShown(k)))
                ? SpotlightPageLayout.MaxPageWidth : PageMaxWidth;
        }
    }

    /// <summary>The fewest steps a section is usable at, on a page this wide.</summary>
    private static Func<string, int> LeastUnits(double pageWidth) => key =>
        pageWidth <= 0 ? 1 : (int)Math.Ceiling((SpotlightBlockMath.MinColumnWidth(key) + BlockPanel.Gap) * SpotlightPageLayout.Units / (pageWidth + BlockPanel.Gap));

    private void BuildTileBlock(string key, string title, Button action, params UIElement[] content)
    {
        var heading = new Grid();
        heading.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        heading.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        heading.Children.Add(TabsTheme.SectionHeading(title));
        Grid.SetColumn(action, 1);
        heading.Children.Add(action);
        var stack = new StackPanel { Spacing = 10 };
        stack.Children.Add(heading);
        foreach (var c in content) stack.Children.Add(c);
        _tileBlocks[key] = new ScaleBox { Child = stack };
    }

    /// <summary>Puts every shown section in its place (MainWindow.UpdateDetailPanelWidth).</summary>
    internal void ArrangeBlocks()
    {
        if (_pagePanel == null || !IsSpotlight) return;
        var layout = PageLayout;
        foreach (var key in SpotlightPageLayout.Keys.Where(k => BlockShown(k) && layout.Find(k).W <= 0))
        {
            layout.Show(key, BlockShown); // a new section, or one whose space went to the others while it was hidden
            KeepPageLayout();
        }
        // What's visible of the page at once, without its padding. The same while editing, or sections made to fit would leave a gap
        // after Done: the edit bar only gets room of its own on a page that scrolls anyway
        _pagePanel.Viewport = Math.Max(0, _window.DetailScrollViewer.ActualHeight / _window.PageScale - 2 * PagePadding - 1);
        _pagePanel.EndRoom = EditBarRoom;

        // The screenshots fill a column like the other lists when they're the last in a narrow one; else they're a row or two
        var now = layout.Shown(BlockShown).Blocks;
        int shots = now.FindIndex(b => b.Key == ScreenshotsKey);
        bool shotsFill = shots >= 0 && now[shots].W <= SpotlightPageLayout.Units / 2 && !layout.Heights.ContainsKey(ScreenshotsKey)
            && !now.Skip(shots + 1).Any(now[shots].Crosses) && !now.Any(b => b.X == now[shots].X && SpotlightPageLayout.Long.Contains(b.Key));
        var items = SpotlightPageLayout.Keys.Where(BlockShown).Select(key => new BlockPanel.Item(key, BlockRoot(key)!,
            layout.Heights.TryGetValue(key, out var height) ? height : 0,
            Grows: key == ScreenshotsKey ? (shotsFill ? SpotlightPageLayout.Keys.Length : 0) : Array.IndexOf(SpotlightPageLayout.Long, key) + 1,
            Stretch: key is SpotlightPageLayout.Hero or SpotlightPageLayout.Games || SpotlightPageLayout.IsCard(key))).ToList();

        // Called at every step of a window resize or a drag: only when something moved
        var shown = layout + "|" + string.Join(";", items.Select(i => $"{i.Key}.{i.Root.GetHashCode()}.{i.Grows}"));
        if (shown != _blocksShown)
        {
            _blocksShown = shown;
            // Places from BlockTakesRoom: the panel only draws the items, so a section that isn't drawn just leaves its space
            _pagePanel.Show(items, width => layout.Shown(BlockTakesRoom, LeastUnits(width)).Blocks);
            SetShotCardScrolls(shotsFill || layout.Heights.ContainsKey(ScreenshotsKey));
        }
        ApplyCardScales();
        RefreshEditParts();
    }
}
