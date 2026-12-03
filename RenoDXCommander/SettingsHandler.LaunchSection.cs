// SettingsHandler.LaunchSection.cs -- Settings › "Launch & presets" section (Dec 2026 tidy-up; built in C#, XAML
// constraint), inserted after Displays so it gets a jump button. Holds what RHI does around a game launch and the
// one-click setups shown on game pages:
//  - "When a game starts" card: left = the HDR / resolution rows (XAML LaunchHdrResColumn, moved out of the Displays
//    section here, plus the Show / Hide rows from SettingsHandler.LaunchButtons.cs); right = Minimise while a game
//    runs (SettingsHandler.MinimiseForGame.cs) and Display layout (SettingsHandler.DisplayLayouts.cs).
//  - Display modes card (SettingsHandler.DisplayModes.cs) and Tune presets card (SettingsHandler.TunePresets.cs).
// Saved last-section keys "Tune" (its own section before) map here.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public partial class SettingsHandler
{
    private const string LaunchSectionKey = "Launch";
    private StackPanel? _launchSection;
    /// <summary>The When a game starts card's right column (Minimise while a game runs, Display layout).</summary>
    private StackPanel? _launchRightCol;
    private bool _launchSectionFailed;

    /// <summary>Creates the section on first use and returns it; null if it couldn't be made.</summary>
    private StackPanel? EnsureLaunchSection()
    {
        if (_launchSection != null) return _launchSection;
        if (_launchSectionFailed) return null;
        try
        {
            var panel = _window.SettingsCardsPanel;
            StackPanel? display = null;
            int index = -1;
            for (int i = 0; i < panel.Children.Count; i++)
                if (panel.Children[i] is StackPanel sp && sp.Tag is string t && t == "Section:Display") { display = sp; index = i; break; }
            if (display == null)
            {
                _launchSectionFailed = true;
                CrashReporter.Log("[SettingsHandler.EnsureLaunchSection] Display section not found — section not added");
                return null;
            }

            var section = new StackPanel { Tag = "Section:" + LaunchSectionKey, Spacing = 12 };
            var head = new StackPanel { Spacing = 3 };
            head.Children.Add(new TextBlock
            {
                Text = L("Launch & presets"),
                FontSize = 18,
                FontWeight = Microsoft.UI.Text.FontWeights.Bold,
                Foreground = UIFactory.Brush(ResourceKeys.TextPrimaryBrush),
            });
            head.Children.Add(new TextBlock
            {
                Text = L("What RHI does when it launches a game, and the display modes and Tune presets you pick on game pages."),
                FontSize = 12,
                LineHeight = 17,
                TextWrapping = TextWrapping.Wrap,
                Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush),
            });
            section.Children.Add(head);

            // ── When a game starts ──
            var card = new Border { Style = FindStyle("SettingsCardStyle") };
            var outer = new StackPanel { Spacing = 12 };
            card.Child = outer;
            outer.Children.Add(MakeCardHead(L("When a game starts"),
                L("Applied when you launch a game from RHI, and undone when it closes. A game's ⚙ (Launching) can choose its own.")));

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            // Left: the HDR / resolution rows from the Displays section
            var hdrCol = _window.LaunchHdrResColumn;
            display.Children.Remove(hdrCol);
            hdrCol.Margin = new Thickness(0, 0, 20, 0);
            grid.Children.Add(hdrCol);
            var divider = new Border { Width = 1, Background = UIFactory.Brush(ResourceKeys.BorderDefaultBrush) };
            Grid.SetColumn(divider, 1);
            grid.Children.Add(divider);
            _launchRightCol = new StackPanel { Spacing = 9, Margin = new Thickness(20, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top };
            Grid.SetColumn(_launchRightCol, 2);
            grid.Children.Add(_launchRightCol);
            outer.Children.Add(grid);
            section.Children.Add(card);

            panel.Children.Insert(index + 1, section);
            _launchSection = section;
            return section;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException or ArgumentException)
        {
            _launchSectionFailed = true;
            _launchSection = null;
            _launchRightCol = null;
            CrashReporter.Log($"[SettingsHandler.EnsureLaunchSection] Failed — {ex.Message}");
            return null;
        }
    }

    /// <summary>Opens a section and scrolls <paramref name="card"/> to the top of the page, with the card flash.</summary>
    private void JumpToCard(string sectionKey, Border? card)
    {
        JumpToSection(sectionKey, animate: false, saveAsLast: false);
        var sv = _settingsScroll;
        if (sv == null || card == null) return;
        _window.SettingsCardsPanel.UpdateLayout();
        if (GetTopInSettingsContent(card) is not double y) return;
        double target = Math.Clamp(y - 16, 0, Math.Max(0, sv.ScrollableHeight));
        _pinnedOffset = target;
        sv.ChangeView(null, target, null, true);
        FlashCard(card);
    }
}
