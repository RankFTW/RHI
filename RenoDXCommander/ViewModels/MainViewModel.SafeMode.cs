// MainViewModel.SafeMode.cs -- the library side of safe mode: scans wait until the mods are back.
using RenoDXCommander.Models;
using RenoDXCommander.Services;

namespace RenoDXCommander.ViewModels;

public partial class MainViewModel
{
    // A scan was left out, or cards were built while mods were set aside: look again once they're back
    private bool _refreshAfterSafeMode;

    /// <summary>
    /// True when a scan has to wait because a game's mods are set aside: it would take them for uninstalled. The first
    /// scan after a start always runs (cards must show); the card builder then counts files set aside as installed.
    /// </summary>
    private bool ScanWaitsForSafeMode()
    {
        if (!SafeModeService.Default.AnyActive) return false;
        _refreshAfterSafeMode = true;
        if (!_hasInitialized) return false;
        _crashReporter.Log("[MainViewModel.ScanWaitsForSafeMode] Library scan left until the game in safe mode has closed");
        return true;
    }

    /// <summary>Everything RHI installed in the game's folder, by each component's own tracking (file reads: background thread).</summary>
    internal FolderMovePlan BuildInstallInventory(GameCardViewModel card) =>
        // Nothing is moved: the "new folder" only has to be another one
        FolderMigration.BuildPlan(BuildFolderMigrationRequest(card.GameName, card.Source ?? "", card.InstallPath,
            RhiPaths.Combine("safe-mode-no-folder"), card.DetectedGame?.InstallPath));

    /// <summary>A game entered or left safe mode (UI thread).</summary>
    internal void OnSafeModeChanged()
    {
        var safe = SafeModeService.Default;
        foreach (var card in _allCards.ToList())
            if (!string.IsNullOrEmpty(card.InstallPath) && !safe.IsActive(card.InstallPath) && safe.TakeSkipped(card.InstallPath))
            {
                _ = DeployShadersForCardAsync(card);
                _ = DeployAddonsForCardAsync(card);
            }
        if (safe.AnyActive) return;
        TriggerDeferredPeriodicCheckIfPending("mods back after safe mode");
        if (_refreshAfterSafeMode)
        {
            _refreshAfterSafeMode = false;
            _ = RefreshAsync();
        }
        else if (SelectedGame is { } game) RequestCardRebuild?.Invoke(game);
    }
}
