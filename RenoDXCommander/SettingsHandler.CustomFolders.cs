// SettingsHandler.CustomFolders.cs -- "Game library" card at the top of Settings › Tools & Maintenance.
// Custom game folders: folders RHI scans for DRM-free / non-store games (MainViewModel.CustomFolders.cs), listed
// with Remove, plus Add folder, Scan now, Review (when games are waiting) and Forget ignored games.
// Removed games: the button from SettingsHandler.RemovedGames.cs goes in _removedGamesHost.
// Built in C# (XAML constraint), inserted the first time Settings opens.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using RenoDXCommander.Controls;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public partial class SettingsHandler
{
    private StackPanel? _customFoldersList;
    /// <summary>The Game library card's Removed games row, where EnsureRemovedGamesButton puts its button.</summary>
    private Panel? _removedGamesHost;
    private TextBlock? _customFoldersStatus;
    private Button? _customFoldersReviewBtn;
    private Button? _customFoldersForgetBtn;
    private Button? _customFoldersScanBtn;
    private bool _customFoldersCardFailed;

    private void EnsureCustomFoldersCard()
    {
        if (_customFoldersList != null) { RefreshCustomFoldersCard(); return; }
        if (_customFoldersCardFailed) return;
        try
        {
            StackPanel? section = null;
            foreach (var child in _window.SettingsCardsPanel.Children)
                if (child is StackPanel sp && sp.Tag is string t && t == "Section:Tools") { section = sp; break; }
            if (section == null)
            {
                _customFoldersCardFailed = true;
                CrashReporter.Log("[SettingsHandler.EnsureCustomFoldersCard] Tools section not found — card not added");
                return;
            }

            var card = new Border { Style = FindStyle("SettingsCardStyle") };
            var body = new StackPanel { Spacing = 10 };
            card.Child = body;

            var head = new StackPanel { Spacing = 3 };
            head.Children.Add(new TextBlock { Text = L("Game library"), Style = FindStyle("SettingsCardTitleStyle") });
            head.Children.Add(new TextBlock
            {
                Text = L("Games from outside the supported stores, and games you took out of the list."),
                Style = FindStyle("SettingsCardDescStyle"),
                TextWrapping = TextWrapping.Wrap,
            });
            body.Children.Add(head);

            // Two columns: custom game folders on the left, removed games on the right
            body.Children.Add(MakeTwoColumns(out var foldersCol, out var removedCol));
            foldersCol.Children.Add(new TextBlock { Text = L("Custom game folders"), Style = FindStyle("SettingsHeadStyle") });
            foldersCol.Children.Add(new TextBlock
            {
                Text = L("Folders RHI checks for games from outside the supported stores, such as DRM-free downloads. "
                     + "Each folder inside one is treated as a game. Games found are offered to you to add, never added on their own."),
                Style = FindStyle("SettingsHelpStyle"),
                TextWrapping = TextWrapping.Wrap,
            });

            _customFoldersList = new StackPanel { Spacing = 6 };
            foldersCol.Children.Add(_customFoldersList);

            var buttons = new WrapPanel { HorizontalSpacing = 8, VerticalSpacing = 8 };
            var addBtn = MakeCustomFoldersButton(L("Add folder"), primary: true,
                L("Choose a folder that holds your games (one game per subfolder), or a single game's folder."));
            addBtn.Click += async (s, e) =>
            {
                try { await AddCustomFolderAsync(); }
                catch (Exception ex) { CrashReporter.Log($"[SettingsHandler.CustomFolders] Add failed — {ex.Message}"); }
            };
            buttons.Children.Add(addBtn);

            _customFoldersScanBtn = MakeCustomFoldersButton(L("Scan now"), primary: false,
                L("Look for new games in your custom folders now. RHI also checks on launch and on Refresh."));
            _customFoldersScanBtn.Click += async (s, e) =>
            {
                try { await ScanCustomFoldersNowAsync(); }
                catch (Exception ex) { CrashReporter.Log($"[SettingsHandler.CustomFolders] Scan failed — {ex.Message}"); }
            };
            buttons.Children.Add(_customFoldersScanBtn);

            _customFoldersReviewBtn = MakeCustomFoldersButton(L("Review"), primary: false,
                L("Choose which of the games found in your custom folders to add."));
            _customFoldersReviewBtn.Click += async (s, e) =>
            {
                try { await _window.ShowCustomGamesReviewAsync(); RefreshCustomFoldersCard(); }
                catch (Exception ex) { CrashReporter.Log($"[SettingsHandler.CustomFolders] Review failed — {ex.Message}"); }
            };
            buttons.Children.Add(_customFoldersReviewBtn);

            _customFoldersForgetBtn = MakeCustomFoldersButton(L("Forget ignored games"), primary: false,
                L("Games you ignored, or removed after adding them from a custom folder, are offered again on the next scan."));
            _customFoldersForgetBtn.Click += (s, e) =>
            {
                try
                {
                    ViewModel.ClearIgnoredCustomGameFolders();
                    SetCustomFoldersStatus(L("Ignored games will be offered again on the next scan."), error: false);
                    RefreshCustomFoldersCard();
                }
                catch (Exception ex) { CrashReporter.Log($"[SettingsHandler.CustomFolders] Forget ignored failed — {ex.Message}"); }
            };
            buttons.Children.Add(_customFoldersForgetBtn);
            foldersCol.Children.Add(buttons);

            _customFoldersStatus = new TextBlock
            {
                Style = FindStyle("SettingsNoteStyle"),
                TextWrapping = TextWrapping.Wrap,
                Visibility = Visibility.Collapsed,
            };
            foldersCol.Children.Add(_customFoldersStatus);

            // Removed games (button added by EnsureRemovedGamesButton)
            removedCol.Children.Add(new TextBlock { Text = L("Removed games"), Style = FindStyle("SettingsHeadStyle") });
            removedCol.Children.Add(new TextBlock
            {
                Text = L("Games you took out with Remove from RHI in a game's Management section. Open the list to put one back."),
                Style = FindStyle("SettingsHelpStyle"),
                TextWrapping = TextWrapping.Wrap,
            });
            _removedGamesHost = new WrapPanel { HorizontalSpacing = 8, VerticalSpacing = 8 };
            removedCol.Children.Add(_removedGamesHost);

            // After the heading, before the Tools card
            section.Children.Insert(Math.Min(1, section.Children.Count), card);
            ViewModel.PendingCustomGamesChanged += () => { if (_customFoldersList != null) RefreshCustomFoldersCard(); };
            RefreshCustomFoldersCard();
        }
        catch (Exception ex)
        {
            _customFoldersCardFailed = true;
            CrashReporter.Log($"[SettingsHandler.EnsureCustomFoldersCard] Failed — {ex.Message}");
        }
    }

    private static Button MakeCustomFoldersButton(string text, bool primary, string tooltip)
    {
        var btn = new Button { Content = text, Style = FindStyle(primary ? "SettingsPrimaryButtonStyle" : "SettingsButtonStyle") };
        var key = primary ? "SettingsButtonBlueBrush" : ResourceKeys.SettingsLabelBrush;
        if (Application.Current.Resources.TryGetValue(key, out var v) && v is Brush brush)
        {
            btn.Foreground = brush;
            // Keep the text colour on hover / press (WinUI hover colour sticks otherwise)
            btn.Resources["ButtonForegroundPointerOver"] = brush;
            btn.Resources["ButtonForegroundPressed"] = brush;
        }
        ToolTipService.SetToolTip(btn, tooltip);
        return btn;
    }

    private void RefreshCustomFoldersCard()
    {
        if (_customFoldersList == null) return;
        try
        {
            _customFoldersList.Children.Clear();
            var folders = ViewModel.CustomGameFolders;
            if (folders.Count == 0)
            {
                _customFoldersList.Children.Add(new TextBlock
                {
                    Text = L("No folders yet."),
                    Style = FindStyle("SettingsNoteStyle"),
                });
            }
            foreach (var folder in folders)
            {
                var row = new Grid { ColumnSpacing = 10 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var label = new TextBlock
                {
                    Text = folder,
                    Style = FindStyle("SettingsLabelStyle"),
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    VerticalAlignment = VerticalAlignment.Center,
                    IsTextSelectionEnabled = true,
                };
                ToolTipService.SetToolTip(label, folder);
                row.Children.Add(label);
                var remove = MakeCustomFoldersButton(L("Remove"), primary: false,
                    L("Stop checking this folder. Games already added from it stay in your list."));
                var captured = folder;
                remove.Click += (s, e) =>
                {
                    try
                    {
                        ViewModel.RemoveCustomGameFolder(captured);
                        SetCustomFoldersStatus(L("Removed {0}.", captured), error: false);
                        RefreshCustomFoldersCard();
                    }
                    catch (Exception ex) { CrashReporter.Log($"[SettingsHandler.CustomFolders] Remove '{captured}' failed — {ex.Message}"); }
                };
                Grid.SetColumn(remove, 1);
                row.Children.Add(remove);
                _customFoldersList.Children.Add(row);
            }

            int pending = ViewModel.PendingCustomGames.Count;
            if (_customFoldersReviewBtn != null)
            {
                _customFoldersReviewBtn.Content = Plural(pending, "Review 1 new game", "Review {0} new games");
                _customFoldersReviewBtn.Visibility = pending > 0 ? Visibility.Visible : Visibility.Collapsed;
            }
            int ignored = ViewModel.IgnoredCustomGameFolders.Count;
            if (_customFoldersForgetBtn != null)
            {
                _customFoldersForgetBtn.Content = L("Forget ignored games ({0})", ignored);
                _customFoldersForgetBtn.Visibility = ignored > 0 ? Visibility.Visible : Visibility.Collapsed;
            }
            if (_customFoldersScanBtn != null)
                _customFoldersScanBtn.IsEnabled = folders.Count > 0;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[SettingsHandler.RefreshCustomFoldersCard] {ex.Message}");
        }
    }

    private void SetCustomFoldersStatus(string text, bool error)
    {
        if (_customFoldersStatus == null) return;
        _customFoldersStatus.Text = text;
        _customFoldersStatus.Foreground = UIFactory.Brush(error ? ResourceKeys.AccentRedBrush : ResourceKeys.TextSecondaryBrush);
        _customFoldersStatus.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    private async Task AddCustomFolderAsync()
    {
        var folder = await _window.PickFolderAsync(ViewModel.CustomGameFolders.LastOrDefault());
        if (string.IsNullOrEmpty(folder)) return;
        var error = ViewModel.AddCustomGameFolder(folder);
        if (error != null)
        {
            SetCustomFoldersStatus(error, error: true);
            return;
        }
        RefreshCustomFoldersCard();
        SetCustomFoldersStatus(L("Added {0}. Checking it for games...", CustomFolderScanService.NormalizePath(folder)), error: false);
        await ScanCustomFoldersNowAsync();
    }

    private async Task ScanCustomFoldersNowAsync()
    {
        if (ViewModel.CustomGameFolders.Count == 0)
        {
            SetCustomFoldersStatus(L("Add a folder first."), error: false);
            return;
        }
        if (_customFoldersScanBtn != null) { _customFoldersScanBtn.IsEnabled = false; _customFoldersScanBtn.Content = L("Scanning..."); }
        IReadOnlyList<Models.CustomGameCandidate>? found;
        try
        {
            found = await ViewModel.ScanCustomFoldersAsync("ScanNow");
        }
        catch (OperationCanceledException) { return; }
        finally
        {
            if (_customFoldersScanBtn != null) { _customFoldersScanBtn.Content = L("Scan now"); _customFoldersScanBtn.IsEnabled = true; }
        }
        if (_window.IsShuttingDown) return;
        if (found == null)
        {
            SetCustomFoldersStatus(L("A scan is already running. Try again in a moment."), error: false);
            return;
        }
        if (found.Count == 0)
        {
            SetCustomFoldersStatus(L("No new games found in your custom folders."), error: false);
            RefreshCustomFoldersCard();
            return;
        }
        SetCustomFoldersStatus(Plural(found.Count, "Found 1 new game.", "Found {0} new games."), error: false);
        RefreshCustomFoldersCard();
        // The user asked for this scan, so the review opens straight away
        await _window.ShowCustomGamesReviewAsync();
        RefreshCustomFoldersCard();
    }
}
