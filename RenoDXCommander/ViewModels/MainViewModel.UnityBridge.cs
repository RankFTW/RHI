// MainViewModel.UnityBridge.cs — Unity Upscaler Bridge updates in the games that have it.

using Microsoft.Extensions.DependencyInjection;
using RenoDXCommander.Services;

namespace RenoDXCommander.ViewModels;

public partial class MainViewModel
{
    /// <summary>
    /// Brings Unity Upscaler Bridge up to the latest release in every game that has it (compared with the staged file, so
    /// games that were running last time are caught up). No network when no game has it; games are only changed with
    /// Automatic updates for components on. Background thread.
    /// </summary>
    internal async Task UpdateUnityBridgeInstallsAsync()
    {
        var installs = _allCards.ToList()
            .Where(c => !c.IsHidden && !string.IsNullOrEmpty(c.InstallPath) && UnityBridgeService.IsInstalledIn(c.InstallPath))
            .ToList();
        if (installs.Count == 0) return;

        var svc = App.Services.GetRequiredService<UnityBridgeService>();
        if (!await svc.CheckForUpdateAsync().ConfigureAwait(false)) return;
        if (!await svc.EnsureStagingAsync().ConfigureAwait(false) || !_settingsViewModel.AutoUpdateComponents) return;
        foreach (var card in installs)
            if (!card.IsRunning && svc.NeedsUpdate(card.InstallPath))
                svc.Install(card.InstallPath);
    }
}
