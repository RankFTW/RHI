// MainWindow.SpotlightGroups.cs -- Spotlight: headings in the games list when it's sorted by Last played
// (Played today, Played this week…). The groups are in Services/LastPlayedGroups.cs. The covers' ListView shows
// them through a grouped CollectionViewSource; its SelectedIndex still counts games only, so the rest of
// Spotlight works as without headings. The other orders, and a search, show the plain list.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Markup;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

/// <summary>One heading in Spotlight's games list and its games. Public: the heading's text is a XAML binding.</summary>
public sealed class SpotlightGameGroup : List<GameCardViewModel>
{
    public SpotlightGameGroup(string label, IEnumerable<GameCardViewModel> games) : base(games) => Label = label;
    public string Label { get; }
}

public sealed partial class MainWindow
{
    private const double GroupHeadingHeight = 40;

    private List<SpotlightGameGroup>? _shelfGroups;   // null: the plain list

    /// <summary>The number of games under each heading; without headings, one group with all of them.</summary>
    private IReadOnlyList<int> ShelfGroupSizes =>
        _shelfGroups?.Select(g => g.Count).ToList() ?? (IReadOnlyList<int>)new[] { ViewModel.DisplayedGames.Count };

    private double ShelfHeadingHeight => _shelfGroups == null ? 0 : GroupHeadingHeight;

    /// <summary>The strip's height (the side list fills its column).</summary>
    private double StripHeight => CoverHeight + 58 + ShelfHeadingHeight;

    private static string LastPlayedGroupLabel(LastPlayedGroup group) => group switch
    {
        LastPlayedGroup.Today   => L("Played today"),
        LastPlayedGroup.Week    => L("Played this week"),
        LastPlayedGroup.Month   => L("Played this month"),
        LastPlayedGroup.Earlier => L("Played earlier"),
        _                       => L("Never played"),
    };

    private static GroupStyle ShelfGroupStyle() => new()
    {
        HeaderTemplate = (DataTemplate)XamlReader.Load(
            $"<DataTemplate {XamlNs}><TextBlock Text='{{Binding Label}}' FontSize='13' FontWeight='SemiBold' Foreground='{TabsTheme.TextSecondary}' " +
            "VerticalAlignment='Center' TextWrapping='NoWrap'/></DataTemplate>"),
        // Own template: the standard heading is taller and has a line under it. The height is fixed: CenterShelf counts on it
        HeaderContainerStyle = (Style)XamlReader.Load(
            $"<Style {XamlNs} TargetType='ListViewHeaderItem'><Setter Property='IsTabStop' Value='False'/><Setter Property='Margin' Value='0'/><Setter Property='MinHeight' Value='0'/>" +
            "<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ListViewHeaderItem'>" +
            FormattableString.Invariant($"<Grid Background='Transparent' Height='{GroupHeadingHeight}' Padding='6,6,0,0'>") +
            "<ContentPresenter Content='{TemplateBinding Content}' ContentTemplate='{TemplateBinding ContentTemplate}'/>" +
            "</Grid></ControlTemplate></Setter.Value></Setter></Style>"),
    };

    /// <summary>
    /// Shows the games with or without headings, whichever the order calls for. Runs each time the shown games change,
    /// and for a new list (<paramref name="isNew"/>). Nothing is rebuilt when the groups are still the same.
    /// </summary>
    private void UpdateShelfGroups(bool isNew = false)
    {
        if (_shelf == null) return;
        try
        {
            List<SpotlightGameGroup>? groups = null;
            // Until the times have been read once, every game would count as never played
            if (ViewModel.Filter.SortedByLastPlayed && GameLastPlayed.IsLoaded && ViewModel.DisplayedGames.Count > 0)
                groups = LastPlayedGroups.Split(ViewModel.DisplayedGames, GameLastPlayed.Get, DateTime.Now)
                    .Select(g => new SpotlightGameGroup(LastPlayedGroupLabel(g.Group), g.Items)).ToList();

            if (!isNew)
            {
                if (groups == null && _shelfGroups == null) return; // the plain list follows DisplayedGames by itself
                if (groups != null && _shelfGroups != null && groups.Count == _shelfGroups.Count
                    && groups.Zip(_shelfGroups).All(p => p.First.Label == p.Second.Label && p.First.SequenceEqual(p.Second))) return;
            }

            _shelfSyncing = true; // changing the source isn't the user picking a game
            try
            {
                _shelfGroups = groups;
                _shelf.ItemsSource = groups == null
                    ? ViewModel.DisplayedGames
                    : new CollectionViewSource { IsSourceGrouped = true, Source = groups }.View;
                if (!isNew) _shelf.SelectedItem = GameList.SelectedItem; // a new list: SyncShelfFromList, once it's in the window
            }
            finally { _shelfSyncing = false; }
            if (!_shelfIsGrid) _shelf.Height = StripHeight;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.UpdateShelfGroups] {ex.GetType().Name}: {ex.Message}");
        }
    }
}
