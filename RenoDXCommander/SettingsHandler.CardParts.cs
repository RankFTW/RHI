// SettingsHandler.CardParts.cs -- shared pieces for Settings cards built in C# (Dec 2026 tidy-up):
//  - MakeCardHead: title (plus an optional element beside it, e.g. an "i" button), one short line, and a "More" link
//    that shows the long explanation in place. The long text is also the link's tooltip, so Settings search finds it
//    while it's folded away (the search skips collapsed elements).
//  - MakeTwoColumns: the usual [left | divider | right] card grid.
//  - MakeRowMenuButton: a "⋯" button whose menu holds a list row's less-used actions (rename, move, hide, delete),
//    so rows show Edit... and the menu instead of five buttons.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public partial class SettingsHandler
{
    /// <summary>
    /// A card's heading: title, an optional element beside it, a short description and, when <paramref name="moreText"/>
    /// is given, a "More" link that unfolds the long text (and an optional amber <paramref name="moreWarning"/>).
    /// With <paramref name="titleStyle"/> "SettingsHeadStyle" it heads a part of a card instead.
    /// </summary>
    private StackPanel MakeCardHead(string title, string? shortText, string? moreText = null,
        UIElement? titleExtra = null, string? moreWarning = null, string titleStyle = "SettingsCardTitleStyle")
    {
        var head = new StackPanel { Spacing = 3 };
        var titleBlock = new TextBlock { Text = title, Style = FindStyle(titleStyle), VerticalAlignment = VerticalAlignment.Center };
        if (titleExtra == null) head.Children.Add(titleBlock);
        else
        {
            var titleRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            titleRow.Children.Add(titleBlock);
            titleRow.Children.Add(titleExtra);
            head.Children.Add(titleRow);
        }
        if (string.IsNullOrEmpty(shortText) && string.IsNullOrEmpty(moreText)) return head;

        var desc = new TextBlock { Text = shortText ?? "", Style = FindStyle("SettingsCardDescStyle"), TextWrapping = TextWrapping.Wrap };
        if (string.IsNullOrEmpty(moreText) && string.IsNullOrEmpty(moreWarning))
        {
            head.Children.Add(desc);
            return head;
        }

        var more = new StackPanel { Spacing = 6, Margin = new Thickness(0, 4, 0, 2), Visibility = Visibility.Collapsed };
        if (!string.IsNullOrEmpty(moreText))
            more.Children.Add(new TextBlock { Text = moreText, Style = FindStyle("SettingsCardDescStyle"), TextWrapping = TextWrapping.Wrap });
        if (!string.IsNullOrEmpty(moreWarning))
            more.Children.Add(new TextBlock
            {
                Text = moreWarning,
                Style = FindStyle("SettingsNoteStyle"),
                Foreground = UIFactory.Brush(ResourceKeys.AccentAmberBrush),
                TextWrapping = TextWrapping.Wrap,
            });

        var link = new Button
        {
            Content = L("More"),
            FontSize = 12,
            Padding = new Thickness(6, 0, 6, 1),
            MinHeight = 0,
            MinWidth = 0,
            BorderThickness = new Thickness(0),
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            VerticalAlignment = VerticalAlignment.Top,
        };
        if (Application.Current.Resources.TryGetValue("SettingsButtonBlueBrush", out var v) && v is Brush blue)
        {
            link.Foreground = blue;
            link.Resources["ButtonForegroundPointerOver"] = blue;
            link.Resources["ButtonForegroundPressed"] = blue;
        }
        var tip = string.Join("\n\n", new[] { moreText, moreWarning }.Where(s => !string.IsNullOrEmpty(s)));
        ToolTipService.SetToolTip(link, tip);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(link, L("More about {0}", title));
        link.Click += (_, _) =>
        {
            bool open = more.Visibility != Visibility.Visible;
            more.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            link.Content = open ? L("Less") : L("More");
            // The tooltip only repeats the text once it's on the page
            ToolTipService.SetToolTip(link, open ? null : tip);
        };

        var descRow = new Grid { ColumnSpacing = 6 };
        descRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        descRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        descRow.Children.Add(desc);
        Grid.SetColumn(link, 1);
        descRow.Children.Add(link);
        head.Children.Add(descRow);
        head.Children.Add(more);
        return head;
    }

    /// <summary>The usual two-column card grid: left and right StackPanels with a 1 px divider between them.</summary>
    private static Grid MakeTwoColumns(out StackPanel left, out StackPanel right)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        left = new StackPanel { Spacing = 9, Margin = new Thickness(0, 0, 20, 0), VerticalAlignment = VerticalAlignment.Top };
        right = new StackPanel { Spacing = 9, Margin = new Thickness(20, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top };
        var divider = new Border { Width = 1, Background = UIFactory.Brush(ResourceKeys.BorderDefaultBrush) };
        Grid.SetColumn(divider, 1);
        Grid.SetColumn(right, 2);
        grid.Children.Add(left);
        grid.Children.Add(divider);
        grid.Children.Add(right);
        return grid;
    }

    /// <summary>One entry of a row's "⋯" menu.</summary>
    private sealed record RowAction(string Text, string Tooltip, Func<Task> Run, bool Enabled = true, bool Danger = false);

    /// <summary>
    /// A "⋯" button that opens a menu of <paramref name="actions"/>. <paramref name="run"/> runs the picked one
    /// (busy guard, error reporting), the same way the row's buttons do.
    /// </summary>
    private Button MakeRowMenuButton(string rowName, IReadOnlyList<RowAction> actions, Func<string, Func<Task>, Task> run)
    {
        var btn = new Button { Content = "⋯", Style = FindStyle("SettingsIconButtonStyle"), VerticalAlignment = VerticalAlignment.Center };
        if (Application.Current.Resources.TryGetValue(ResourceKeys.SettingsLabelBrush, out var v) && v is Brush grey)
        {
            btn.Foreground = grey;
            btn.Resources["ButtonForegroundPointerOver"] = grey;
            btn.Resources["ButtonForegroundPressed"] = grey;
        }
        ToolTipService.SetToolTip(btn, L("More actions for {0}", rowName));
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(btn, L("More actions for {0}", rowName));

        var menu = new MenuFlyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedRight };
        bool dangerSeparated = false;
        foreach (var a in actions)
        {
            if (a.Danger && !dangerSeparated && menu.Items.Count > 0)
            {
                menu.Items.Add(new MenuFlyoutSeparator());
                dangerSeparated = true;
            }
            var item = new MenuFlyoutItem { Text = a.Text, IsEnabled = a.Enabled };
            if (a.Danger) item.Foreground = UIFactory.Brush(ResourceKeys.AccentRedBrush);
            ToolTipService.SetToolTip(item, a.Tooltip);
            var action = a;
            item.Click += async (_, _) =>
            {
                try { await run(action.Text, action.Run); }
                catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
                {
                    CrashReporter.Log($"[SettingsHandler.RowMenu] '{action.Text}' failed — {ex.Message}");
                }
            };
            menu.Items.Add(item);
        }
        btn.Flyout = menu;
        return btn;
    }
}
