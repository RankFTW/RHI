// DetailLayoutHost.PageLayout.cs -- where Spotlight's sections go: the banner, What's installed, Tune this game and
// the cards (DetailLayoutHost.Cards.cs), in the order and columns the user gave them (Services/SpotlightPageLayout.cs).
// Two BlockPanels draw them: the game page, and the columns beside it. In a window too narrow for those, their
// sections are the last ones on the page. Moving things is DetailLayoutHost.LayoutEditor.cs.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Controls;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

internal sealed partial class DetailLayoutHost
{
    private const double PageMaxWidth = 1600; // the page's padding included

    private BlockPanel? _pagePanel;
    private BlockPanel? _sidePanel;
    private readonly Dictionary<string, ScaleBox> _tileBlocks = new(StringComparer.Ordinal); // What's installed, Tune this game
    private SpotlightPageLayout? _pageLayout;
    private string? _pageLayoutText;
    private string? _blocksShown;

    /// <summary>The user's layout. Change it, then call <see cref="PageLayoutChanged"/>.</summary>
    private SpotlightPageLayout PageLayout
    {
        get
        {
            var saved = _window.ViewModel.Settings.SpotlightPageLayout;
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
        var text = PageLayout.ToString();
        if (text == SpotlightPageLayout.Default().ToString()) text = ""; // so a later RHI's default applies
        _pageLayoutText = text;
        _window.ViewModel.Settings.SpotlightPageLayout = text;
        _window.UpdateDetailPanelWidth();
    }

    private static string BlockTitle(string key) => key switch
    {
        SpotlightPageLayout.Hero => L("Banner"),
        SpotlightPageLayout.Installed => L("What's installed"),
        SpotlightPageLayout.Tune => L("Tune this game"),
        _ => CardTitle(key),
    };

    private FrameworkElement? BlockRoot(string key) =>
        key == SpotlightPageLayout.Hero ? _hero
        : _tileBlocks.TryGetValue(key, out var tile) ? tile
        : _spotCards.TryGetValue(key, out var card) ? card.Root : null;

    private bool BlockShown(string key) => !PageLayout.Hidden.Contains(key) && BlockRoot(key) != null;

    private bool SideWanted => IsSpotlight && _hero != null && _window.ViewModel.SelectedGame != null && SideColumnsShown > 0;
    private int SideColumnsShown => PageLayout.Side.Count(c => c.Keys.Any(BlockShown));

    /// <summary>
    /// How wide the page may get, in its own units: what the user dragged it to, else 1600. With cards moved onto
    /// the page and none beside it, it uses all the room.
    /// </summary>
    internal double PageMax
    {
        get
        {
            if (!IsSpotlight) return PageMaxWidth;
            if (_window.ViewModel.Settings.SpotlightPageWidth is > 0 and var width)
                return Math.Clamp(width, SpotlightPageLayout.MinPageWidth, SpotlightPageLayout.MaxPageWidth);
            return !SideWanted && PageLayout.Rows.SelectMany(r => r).SelectMany(c => c.Keys).Any(k => SpotlightPageLayout.IsCard(k) && BlockShown(k))
                ? SpotlightPageLayout.MaxPageWidth : PageMaxWidth;
        }
    }

    private void BuildTileBlock(string key, string title, params UIElement[] content)
    {
        var stack = new StackPanel { Spacing = 10 };
        stack.Children.Add(TabsTheme.SectionHeading(title));
        foreach (var c in content) stack.Children.Add(c);
        _tileBlocks[key] = new ScaleBox { Child = stack };
    }

    /// <summary>The section in each column beside the page that takes the height the others there leave.</summary>
    private HashSet<string> FillKeys(SpotlightPageLayout layout) =>
        layout.Side.Select(c => new[] { AchievementsKey, ScreenshotsKey, NewsKey, ChangesKey, NotesKey }.FirstOrDefault(k => c.Keys.Contains(k) && BlockShown(k) && !layout.Heights.ContainsKey(k)))
            .OfType<string>().ToHashSet(StringComparer.Ordinal);

    /// <summary>Puts every shown section in its place (ArrangeCards, once it knows whether the column fits).</summary>
    private void ArrangeBlocks(bool beside)
    {
        if (_pagePanel == null || !IsSpotlight) return;
        var layout = PageLayout;
        var fill = beside ? FillKeys(layout) : new();
        BlockPanel.Item Item(string key) => new(key, BlockRoot(key)!,
            layout.Heights.TryGetValue(key, out var height) ? height : 0,
            Limit: SpotlightPageLayout.Long.Contains(key), Fill: fill.Contains(key), Stretch: key == SpotlightPageLayout.Hero || SpotlightPageLayout.IsCard(key));

        var page = new List<BlockPanel.Row>();
        List<BlockPanel.Column> Columns(List<SpotlightPageLayout.Column> from) =>
            from.Select(c => new BlockPanel.Column(c.Keys.Where(BlockShown).Select(Item).ToList(), c.Share)).Where(c => c.Items.Count > 0).ToList();
        foreach (var row in layout.Rows)
        {
            var columns = Columns(row);
            if (columns.Count > 0) page.Add(new(columns));
        }
        var side = new List<BlockPanel.Row>();
        var sideColumns = Columns(layout.Side);
        if (sideColumns.Count > 0) (beside ? side : page).Add(new(sideColumns, Side: true));

        // Called at every step of a window resize or a drag: only when something moved
        static string Describe(List<BlockPanel.Row> rows) => string.Join(";", rows.Select(r => (r.Side ? "side:" : "") + string.Join(",", r.Columns.Select(c =>
            string.Join("+", c.Items.Select(i => $"{i.Key}.{i.Root.GetHashCode()}.{i.Height}.{i.Fill}")) + ":" + c.Share))));
        var shown = Describe(page) + "|" + Describe(side);
        if (shown != _blocksShown)
        {
            _blocksShown = shown;
            _pagePanel.Show(page);
            _sidePanel?.Show(side);
            SetShotCardScrolls(fill.Contains(ScreenshotsKey) || layout.Heights.ContainsKey(ScreenshotsKey));
        }
        ApplyCardScales();
        RefreshEditParts();
    }

    private bool IsOnPage(FrameworkElement root) => ReferenceEquals(root.Parent, _pagePanel);
}
