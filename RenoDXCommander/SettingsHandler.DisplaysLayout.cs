// SettingsHandler.DisplaysLayout.cs -- Settings › Displays: rearranges two XAML cards into the usual two columns the
// first time Settings opens (Dec 2026 tidy-up; done in C# because of the MainWindow.xaml constraint):
//  - Colour: Digital vibrance (right column) gets a line of help under it.
//  - DLDSR: current state and smoothness on the left, saved states and their buttons on the right, the blackout
//    warning under both.
// Each part checks it found what it expects (by the named controls inside) and leaves the card alone otherwise.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public partial class SettingsHandler
{
    private bool _displaysLayoutDone;

    private void EnsureDisplaysLayout()
    {
        if (_displaysLayoutDone) return;
        _displaysLayoutDone = true;
        try { TidyColourCard(); }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException or ArgumentException)
        {
            CrashReporter.Log($"[SettingsHandler.EnsureDisplaysLayout] Colour card — {ex.Message}");
        }
        try { TidyDldsrCard(); }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException or ArgumentException)
        {
            CrashReporter.Log($"[SettingsHandler.EnsureDisplaysLayout] DLDSR card — {ex.Message}");
        }
    }

    /// <summary>Colour card: the Digital vibrance row (right column) gets a help line under it.</summary>
    private void TidyColourCard()
    {
        if (_window.ResolutionControlCard.Child is not StackPanel cardBody) return;
        var grid = cardBody.Children.OfType<Grid>().FirstOrDefault();
        var vibrance = grid?.Children.OfType<Grid>().FirstOrDefault(g => Grid.GetColumn(g) == 2);
        if (grid == null || vibrance == null) return;
        grid.Children.Remove(vibrance);
        vibrance.Margin = new Thickness(0);
        var col = new StackPanel { Spacing = 9, Margin = new Thickness(20, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top };
        Grid.SetColumn(col, 2);
        col.Children.Add(vibrance);
        col.Children.Add(new TextBlock
        {
            Text = L("Colour saturation for each monitor. RHI puts your values back each time it starts."),
            Style = FindStyle("SettingsHelpStyle"),
            TextWrapping = TextWrapping.Wrap,
        });
        grid.Children.Add(col);
    }

    /// <summary>DLDSR card: two columns (state and smoothness | saved states), the warning under both.</summary>
    private void TidyDldsrCard()
    {
        if (_window.DldsrControlCard.Child is not StackPanel cardBody || cardBody.Children.Count < 2
            || cardBody.Children[1] is not StackPanel body) return;
        var items = body.Children.ToList();
        // Expected: Current state heading, state text, smoothness, saved state row, warning, buttons
        if (items.Count != 6 || !ReferenceEquals(items[1], _window.DldsrCurrentStateText)
            || !Holds(items[2], _window.DldsrSmoothnessSlider) || !Holds(items[3], _window.DldsrStateCombo)
            || items[4] is not TextBlock warning || !Holds(items[5], _window.DldsrCaptureBtn))
        {
            CrashReporter.Log("[SettingsHandler.TidyDldsrCard] Unexpected DLDSR card layout — left as it is");
            return;
        }
        body.Children.Clear();
        var columns = MakeTwoColumns(out var left, out var right);
        left.Children.Add(items[0]);
        left.Children.Add(items[1]);
        left.Children.Add(items[2]);
        right.Children.Add(new TextBlock { Text = L("Saved states"), Style = FindStyle("SettingsHeadStyle") });
        if (items[3] is Grid savedRow && savedRow.ColumnDefinitions.Count == 2)
            savedRow.ColumnDefinitions[1].MaxWidth = 260; // half-width column
        right.Children.Add(items[3]);
        right.Children.Add(items[5]);
        body.Children.Add(columns);
        body.Children.Add(warning);
    }
}
