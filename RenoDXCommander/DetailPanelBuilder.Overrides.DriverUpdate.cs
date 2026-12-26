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

    private StackPanel? _driverUpdateSlot;
    private (bool Available, string? Version, string? DetailsUrl)? _lastDriverUpdateState;
    private string? _driverFallbackVer;
    private StackPanel? _driverFallbackBody;

    private static INvidiaDriverUpdateService? DriverUpdateService()
        => App.Services.GetService<INvidiaDriverUpdateService>();

    /// <summary>Pure snapshot of driver update state for change detection and unit testing.</summary>
    internal static (bool Available, string? Version, string? DetailsUrl) SnapshotDriverUpdateState(INvidiaDriverUpdateService? svc)
        => svc is { UpdateAvailable: true, Latest: { } latest }
            ? (true, latest.Version, latest.DetailsUrl)
            : (false, null, null);

    /// <summary>True when driver update state changed since the last render.</summary>
    internal static bool ShouldRefreshDriverUpdate(
        (bool Available, string? Version, string? DetailsUrl)? previous,
        (bool Available, string? Version, string? DetailsUrl) current)
        => !previous.HasValue || previous.Value != current;

    /// <summary>Creates a fresh per-build slot for the driver update row (never reused across visual trees).</summary>
    private StackPanel CreateDriverUpdateSlot()
    {
        var slot = new StackPanel { Tag = DriverUpdateRowTag };
        _lastDriverUpdateState = SnapshotDriverUpdateState(DriverUpdateService());
        var row = MakeDriverUpdateRow();
        if (row != null)
        {
            if (Layout.IsTabs) TabsTheme.Restyle(row);
            slot.Children.Add(row);
            slot.Visibility = Visibility.Visible;
        }
        else
        {
            slot.Visibility = Visibility.Collapsed;
        }
        _driverUpdateSlot = slot;
        UpdateDriverSummary();
        return slot;
    }

    /// <summary>
    /// Updates the open game's driver update banner and collapsed summary in place when
    /// <see cref="INvidiaDriverUpdateService"/> state changes — zero flicker, zero NVAPI calls,
    /// and safe regardless of whether Settings or a dialog is open.
    /// </summary>
    public void RefreshDriverUpdateIfShown()
    {
        if (_driverUpdateSlot == null) return;

        var current = SnapshotDriverUpdateState(DriverUpdateService());
        if (!ShouldRefreshDriverUpdate(_lastDriverUpdateState, current)) return;
        _lastDriverUpdateState = current;

        _driverUpdateSlot.Children.Clear();
        var row = MakeDriverUpdateRow();
        if (row != null)
        {
            // Restyle before attaching so Tabs/Spotlight hover colours are present when button templates load.
            if (Layout.IsTabs) TabsTheme.Restyle(row);
            _driverUpdateSlot.Children.Add(row);
            _driverUpdateSlot.Visibility = Visibility.Visible;
        }
        else
        {
            _driverUpdateSlot.Visibility = Visibility.Collapsed;
        }

        UpdateDriverSummary();
    }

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
