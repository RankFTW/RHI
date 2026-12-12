// MainWindow.GameRefresh.cs -- Shift + click on Refresh: a full refresh of the selected game only, after a dialog that says
// what it does. The work is MainViewModel.GameRefresh.cs; RHI.Cli's refresh "<game>" --full runs the same.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    private static bool ShiftHeld() => Microsoft.UI.Input.InputKeyboardSource
        .GetKeyStateForCurrentThread(Windows.System.VirtualKey.Shift).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

    /// <summary>Why the game can't be refreshed on its own right now, or null.</summary>
    private string? GameRefreshBlock(GameCardViewModel card)
    {
        if (card.IsRunning) return L("{0} is running. Close it and try again.", card.GameName);
        if (_tuneBusyGames.Contains(MainViewModel.DisplayModeKey(card)) || card.IsInstalling || card.RsIsInstalling || card.DxvkIsInstalling)
            return L("RHI is still working on {0}. Try again when it's done.", card.GameName);
        return null;
    }

    private async Task AskFullRefreshGameAsync(GameCardViewModel? card)
    {
        try
        {
            if (card == null)
            {
                ShowStatusBarMessage(L("Select a game first, then Shift + click Refresh."), TimeSpan.FromSeconds(8));
                return;
            }
            if (GameRefreshBlock(card) is { } blocked) { ShowStatusBarMessage(blocked, TimeSpan.FromSeconds(8)); return; }

            var dialog = new ContentDialog
            {
                Title = L("Fully refresh {0}?", card.GameName),
                Content = new TextBlock
                {
                    TextWrapping = TextWrapping.Wrap, FontSize = 13,
                    Text = L("RHI clears everything it remembers about this game's folder and looks at it again from scratch:\n\n" +
                             "• Finds the game's folder again\n" +
                             "• Detects its engine, graphics API and DLSS / Streamline files again\n" +
                             "• Checks each component shown as installed, and clears the ones whose files are gone\n" +
                             "• Puts back any of its shaders and addons that are missing\n\n" +
                             "Nothing is uninstalled. The game's settings and mods are kept, and your other games aren't touched."),
                },
                PrimaryButtonText = L("Refresh game"),
                CloseButtonText = L("Cancel"),
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = Content.XamlRoot,
                RequestedTheme = ElementTheme.Dark,
            };
            if (await DialogService.ShowSafeAsync(dialog) != ContentDialogResult.Primary) return;
            if (GameRefreshBlock(card) is { } nowBlocked) { ShowStatusBarMessage(nowBlocked, TimeSpan.FromSeconds(8)); return; }

            var (fresh, problem, gone, found) = await FullRefreshGameWithSelectionAsync(card);
            ShowStatusBarMessage(
                fresh == null ? problem ?? L("{0} couldn't be refreshed.", card.GameName)
                : gone.Count > 0 && found.Count > 0 ? L("{0} refreshed. No longer installed: {1}. Found: {2}.", fresh.GameName, string.Join(", ", gone), string.Join(", ", found))
                : gone.Count > 0 ? L("{0} refreshed. No longer installed: {1}.", fresh.GameName, string.Join(", ", gone))
                : found.Count > 0 ? L("{0} refreshed. Found: {1}.", fresh.GameName, string.Join(", ", found))
                : L("{0} refreshed. Its installed components were already right.", fresh.GameName),
                TimeSpan.FromSeconds(12));
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.AskFullRefreshGameAsync] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    private async Task<List<string>> ShownAsInstalledAsync(GameCardViewModel card)
    {
        var names = await InstalledLabelsAsync(card);
        if (card.Gyro4AllRecord != null && !names.Contains(Gyro4AllService.ComponentName)) names.Add(Gyro4AllService.ComponentName);
        return names;
    }

    /// <summary>
    /// Refreshes the one game, shows it again if it was the one selected, and tells which components are gone or were
    /// found. The game is marked busy meanwhile, so nothing is installed into it.
    /// </summary>
    private async Task<(GameCardViewModel? Card, string? Problem, List<string> Gone, List<string> Found)> FullRefreshGameWithSelectionAsync(GameCardViewModel card)
    {
        var key = MainViewModel.DisplayModeKey(card);
        bool ours = _tuneBusyGames.Add(key);
        try
        {
            var before = await ShownAsInstalledAsync(card);
            var selected = GameList.SelectedItem as GameCardViewModel;
            SaveSpotlightShelfScroll();
            var (fresh, problem) = await ViewModel.FullRefreshGameAsync(card);
            if (selected != null)
            {
                _pendingReselect = selected.GameName;
                _pendingReselectCard = fresh != null && MainViewModel.DisplayModeKey(selected).Equals(key, StringComparison.OrdinalIgnoreCase) ? fresh : selected;
                DispatcherQueue.TryEnqueue(TryRestoreSelection);
            }
            await FlushDispatcherAsync();
            if (fresh == null) return (null, problem, new(), new());
            var after = await ShownAsInstalledAsync(fresh);
            return (fresh, null, before.Except(after).ToList(), after.Except(before).ToList());
        }
        finally
        {
            if (ours) _tuneBusyGames.Remove(key);
            RefreshTuneButtons();
        }
    }
}
