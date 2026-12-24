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
                .DistinctBy(c => c.InstallPath!, StringComparer.OrdinalIgnoreCase)
                .Select(c => (Path: c.InstallPath!, c.GameName, NrDll: GetNrDllVersion(c.GameName, c.Source ?? "")))
                .ToList();
            if (games.Count == 0) return;

            var svc = App.Services.GetRequiredService<NrNexusService>();
            await svc.CheckForUpdateAsync().ConfigureAwait(false);
            if (!svc.IsStagingReady || svc.HasUpdate)
                await svc.EnsureStagingAsync().ConfigureAwait(false);
            if (!svc.IsStagingReady || svc.HasUpdate || !_settingsViewModel.AutoUpdateComponents) return;

            int updated = 0;
            foreach (var (path, gameName, nrDll) in games)
            {
                if (!svc.NeedsUpdate(path))
                {
                    // Installed before RHI placed NR Nexus.fx
                    if (await svc.EnsureEffectAsync(path).ConfigureAwait(false) || NrNexusService.EffectMissing(path))
                        await DeployShadersForCardAsync(gameName).ConfigureAwait(false);
                    continue;
                }
                // The release brings its own NR DLL: keep the version the user picked for this game
                string? nrSource = null;
                if (!string.IsNullOrEmpty(nrDll))
                {
                    (bool postpone, nrSource) = await NrNexusService.ResolveNrDllForUpdateAsync(
                        nrDll, _dlssStreamlineService, DetailPanelBuilder.ResolveCachedNrDllPath).ConfigureAwait(false);
                    if (postpone)
                    {
                        _crashReporter.Log($"[{caller}] NR Nexus update for '{gameName}' put off: its NR DLL version '{nrDll}' couldn't be downloaded");
                        continue;
                    }
                    if (nrSource == null)
                    {
                        _crashReporter.Log($"[{caller}] NR Nexus for '{gameName}': selected NR DLL '{nrDll}' no longer available; keeping installed version");
                        continue;
                    }
                }
                if (!svc.UpdateInstalled(path, nrSource)) continue;
                updated++;
                await svc.EnsureEffectAsync(path).ConfigureAwait(false);
                await DeployShadersForCardAsync(gameName).ConfigureAwait(false);
            }
            _crashReporter.Log($"[{caller}] NR Nexus v{svc.StagedVersion}: {games.Count} game(s), {updated} updated");
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[{caller}] NR Nexus refresh failed — {ex.Message}");
        }
    }
}
