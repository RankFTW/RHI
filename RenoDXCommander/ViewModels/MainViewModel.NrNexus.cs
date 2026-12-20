// MainViewModel.NrNexus.cs — keeps NR Nexus (a Neural Rendering method) up to date in the games
// RHI installed it in. Runs at launch and with the 4-hour refresh; nothing is downloaded unless a
// game actually uses it (installing downloads it on demand).

using Microsoft.Extensions.DependencyInjection;
using RenoDXCommander.Services;

namespace RenoDXCommander.ViewModels;

public partial class MainViewModel
{
    private async Task RefreshNrNexusInstallsAsync(string caller)
    {
        try
        {
            var games = _allCards
                .Where(c => !c.IsHidden && !string.IsNullOrEmpty(c.InstallPath) && NrNexusService.IsRhiInstalled(c.InstallPath!))
                .Select(c => c.InstallPath!)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (games.Count == 0) return;

            var svc = App.Services.GetRequiredService<NrNexusService>();
            await svc.CheckForUpdateAsync().ConfigureAwait(false);
            if (!svc.IsStagingReady || svc.HasUpdate)
                await svc.EnsureStagingAsync().ConfigureAwait(false);
            if (!svc.IsStagingReady || !_settingsViewModel.AutoUpdateComponents) return;

            int updated = 0;
            foreach (var path in games)
            {
                if (svc.UpdateInstalled(path)) updated++;
            }
            _crashReporter.Log($"[{caller}] NR Nexus v{svc.StagedVersion}: {games.Count} game(s), {updated} updated");
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[{caller}] NR Nexus refresh failed — {ex.Message}");
        }
    }
}
