// DetailPanelBuilder.Overrides.DriverUpdate.cs -- "621.47 available" row in the game page's Driver Settings section
// (plus "(update available)" in its collapsed summary). The dialogs: MainWindow.DriverUpdate.cs.

using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public partial class DetailPanelBuilder
{
    /// <summary>Tag of the row, so the Tabs arrangement can find it among the footer items.</summary>
    internal const string DriverUpdateRowTag = "DriverUpdateRow";

    private static INvidiaDriverUpdateService? DriverUpdateService()
        => App.Services.GetService<INvidiaDriverUpdateService>();

    /// <summary>The summary's driver version, with "(update available)" when a newer driver is known.</summary>
    private static string? DriverSummaryVersion(string? version)
    {
        if (string.IsNullOrEmpty(version)) return version;
        return DriverUpdateService() is { UpdateAvailable: true } ? L("{0} (update available)", version) : version;
    }

    /// <summary>One line: newer version, Release notes, Download and install. Null when no newer driver is known.</summary>
    private StackPanel? MakeDriverUpdateRow()
    {
        var svc = DriverUpdateService();
        if (svc == null || !svc.UpdateAvailable || svc.Latest == null) return null;
        var latest = svc.Latest;

        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(0, 4, 0, 4), Tag = DriverUpdateRowTag };
        row.Children.Add(new TextBlock
        {
            Text = L("{0} available", latest.Version),
            FontSize = 12,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = UIFactory.Brush(ResourceKeys.AccentAmberBrush),
            VerticalAlignment = VerticalAlignment.Center,
        });
        if (!string.IsNullOrEmpty(latest.DetailsUrl))
        {
            var notes = MakeDriverUpdateButton(L("Release notes"), false);
            notes.Click += (s, e) => _window.OpenDriverReleaseNotes();
            row.Children.Add(notes);
        }
        var install = MakeDriverUpdateButton(L("Download and install"), true);
        install.Click += (s, e) => Services.AsyncExtensions.SafeFireAndForget(
            _window.StartDriverUpdateFlowAsync((s as FrameworkElement)?.XamlRoot ?? _window.Content.XamlRoot),
            "MainWindow.StartDriverUpdateFlow");
        row.Children.Add(install);
        return row;
    }

    private static Button MakeDriverUpdateButton(string text, bool primary)
    {
        var fg = UIFactory.Brush(primary ? ResourceKeys.AccentBlueBrush : ResourceKeys.TextSecondaryBrush);
        var btn = new Button
        {
            Content = text,
            FontSize = 11,
            Height = 28,
            Padding = new Thickness(12, 0, 12, 0),
            Background = UIFactory.Brush(ResourceKeys.AccentBlueBgBrush),
            Foreground = fg,
            BorderBrush = UIFactory.Brush(ResourceKeys.AccentBlueBorderBrush),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
        };
        // Keep the text colour on hover / press
        btn.Resources["ButtonForegroundPointerOver"] = fg;
        btn.Resources["ButtonForegroundPressed"] = fg;
        return btn;
    }
}
