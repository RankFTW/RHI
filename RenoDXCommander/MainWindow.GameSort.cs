// MainWindow.GameSort.cs — the game list's sort button, right of the search box (every layout: the sidebar / Spotlight
// strip share the search row). Click cycles A-Z → Last played → Platform (FilterViewModel.SortOrders), saved as
// Settings.GameSortOrder; the order itself is FilterViewModel.SortGames. A search still shows best match first.
// Last played times come from Services/GameLastPlayed.cs (RHI launches / playtime + Steam's localconfig.vdf), read
// off the UI thread when the order is picked, after a launch from RHI, and when RHI comes back to the front.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    private Button? _gameSortBtn;
    private DateTime _lastPlayedRefreshUtc = DateTime.MinValue;
    private bool _gameSortRefreshQueued;

    /// <summary>Adds the sort button beside the search box (once) and applies the saved order.</summary>
    private void EnsureGameSortButton()
    {
        if (_gameSortBtn != null) return;
        try
        {
            ViewModel.Filter.SortOrder = ViewModel.Settings.GameSortOrder;
            if (SearchBox.Parent is not Grid grid)
            {
                CrashReporter.Log("[MainWindow.EnsureGameSortButton] Search row not found — sort button not added");
                return;
            }
            // New column right after the search box; the + buttons move one column right
            grid.ColumnDefinitions.Insert(1, new ColumnDefinition { Width = GridLength.Auto });
            foreach (var child in grid.Children.OfType<FrameworkElement>())
            {
                int col = Grid.GetColumn(child);
                if (col >= 1) Grid.SetColumn(child, col + 1);
            }
            var btn = new Button { Padding = new Thickness(10, 0, 10, 0), VerticalAlignment = VerticalAlignment.Stretch };
            TabsTheme.Apply(btn, TabsTheme.IconButton, height: 32, fontSize: 12);
            btn.CornerRadius = new CornerRadius(8);
            btn.Click += (s, e) => CycleGameSort();
            Grid.SetColumn(btn, 1);
            grid.Children.Add(btn);
            _gameSortBtn = btn;
            UpdateGameSortButton();

            Activated += (s, e) =>
            {
                if (e.WindowActivationState != WindowActivationState.Deactivated
                    && ViewModel.Settings.GameSortOrder == "LastPlayed"
                    && DateTime.UtcNow - _lastPlayedRefreshUtc > TimeSpan.FromSeconds(30))
                    RefreshGameSortSoon();
            };
            if (ViewModel.Settings.GameSortOrder == "LastPlayed") RefreshGameSortSoon();
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            CrashReporter.Log($"[MainWindow.EnsureGameSortButton] {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static string GameSortLabel(string order) => order switch
    {
        "LastPlayed" => L("Last played"),
        "Platform"   => L("Platform"),
        _            => L("A-Z"),
    };

    private void UpdateGameSortButton()
    {
        if (_gameSortBtn == null) return;
        var order = ViewModel.Settings.GameSortOrder;
        var orders = FilterViewModel.SortOrders;
        var next = orders[(Array.IndexOf(orders, order) + 1 + orders.Length) % orders.Length];
        _gameSortBtn.Content = GameSortLabel(order);
        var tip = L("Game order: {0}. Click for {1}.", GameSortLabel(order), GameSortLabel(next));
        ToolTipService.SetToolTip(_gameSortBtn, tip);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_gameSortBtn, tip);
    }

    /// <summary>Next order: A-Z → Last played → Platform → A-Z.</summary>
    private void CycleGameSort()
    {
        var orders = FilterViewModel.SortOrders;
        var next = orders[(Array.IndexOf(orders, ViewModel.Settings.GameSortOrder) + 1) % orders.Length];
        ViewModel.Settings.GameSortOrder = next;
        ViewModel.Filter.SortOrder = next;
        ViewModel.SaveSettingsPublic();
        CrashReporter.Log($"[MainWindow.CycleGameSort] Game order: {next}");
        UpdateGameSortButton();
        if (next == "LastPlayed") RefreshGameSortSoon();
        else ViewModel.Filter.ApplyFilter();
    }

    /// <summary>Re-reads last played times off the UI thread, then re-sorts the list (one at a time).</summary>
    private void RefreshGameSortSoon()
    {
        if (_gameSortRefreshQueued || IsShuttingDown) return;
        _gameSortRefreshQueued = true;
        _lastPlayedRefreshUtc = DateTime.UtcNow;
        _ = Task.Run(() =>
        {
            GameLastPlayed.Refresh();
            DispatcherQueue.TryEnqueue(() =>
            {
                _gameSortRefreshQueued = false;
                if (IsShuttingDown) return;
                if (ViewModel.Settings.GameSortOrder == "LastPlayed") ViewModel.Filter.ApplyFilter();
            });
        });
    }
}
