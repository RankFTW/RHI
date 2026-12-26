// MainViewModel.NrNexus.cs — keeps NR Nexus (a Neural Rendering method) up to date in the games
// RHI installed it in. Runs at launch and with the 4-hour refresh; nothing is downloaded unless a
// game actually uses it (installing downloads it on demand).

using Microsoft.Extensions.DependencyInjection;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.ViewModels;

public partial class MainViewModel
{
    // Install and upgrade use the same brightness policy as the global Settings button.
    // With an active mode, its explicit peak is used instead of the global value.
    internal bool SyncNrNexusPeakNits(GameCardViewModel card, bool preserveMode = false)
    {
        if (card.IsHidden || card.IsRunning || string.IsNullOrEmpty(card.InstallPath)
            || !GetKeepRsIniUpdated(card.GameName, card.Source ?? "")
            || !NrNexusService.IsInstalledIn(card.InstallPath)) return false;
        var modeKey = DisplayModeKey(card);
        var mode = DisplayModesOn ? DisplayModeStore.ActiveModeId(modeKey) : null;
        var modeValue = mode == null ? null : DisplayModeStore.Effective(modeKey, mode, DisplayModeItemKeys.NexusPeakNits);
        if (preserveMode && modeValue != null) return false;
        int nits = NrNexusService.ResolvePeakNits(_settingsViewModel.PeakNitsEnabled,
            _settingsViewModel.PeakNitsAutoDetected, _settingsViewModel.PeakNits, modeValue);
        return NrNexusService.WriteRhiPeakNits(card.InstallPath, nits);
    }

    /// <summary>Shared SR selection transaction for the UI, control pipe and reset.</summary>
    internal async Task ApplyNrNexusSrSelectionAsync(GameCardViewModel card, string selection)
    {
        var svc = App.Services.GetRequiredService<NrNexusService>();
        await svc.SelectionLock.WaitAsync();
        try
        {
            if (await Task.Run(() => NrNexusService.IsInstalledIn(card.InstallPath!)))
                await Task.Run(() => svc.ReplaceSrDllAsync(card.InstallPath!, selection, _dlssStreamlineService));
            SetNrNexusSrVersion(card.GameName, selection, card.Source ?? "");
        }
        finally { svc.SelectionLock.Release(); }
    }

    private async Task RefreshNrNexusInstallsAsync(string caller)
    {
        try
        {
            var games = _allCards
                .Where(c => !c.IsHidden && !string.IsNullOrEmpty(c.InstallPath) && NrNexusService.IsRhiInstalled(c.InstallPath!))
                .DistinctBy(c => c.InstallPath!, StringComparer.OrdinalIgnoreCase)
                .Select(c => (Path: c.InstallPath!, c.GameName, Store: c.Source ?? "", Card: c))
                .ToList();
            if (games.Count == 0) return;

            var svc = App.Services.GetRequiredService<NrNexusService>();
            using var activity = BeginActivity(L("Checking {0}...", "NR Nexus"));
            var progress = new Progress<(string message, double percent)>(p => activity.SetText(p.message));
            bool updateReady;
            await svc.SelectionLock.WaitAsync().ConfigureAwait(false);
            try
            {
                updateReady = await svc.PrepareAutomaticUpdateAsync(
                    games.Select(g => g.Path), _settingsViewModel.AutoUpdateComponents, progress).ConfigureAwait(false);
            }
            finally { svc.SelectionLock.Release(); }

            int updated = 0;
            foreach (var (path, gameName, store, card) in games)
            {
                await svc.SelectionLock.WaitAsync().ConfigureAwait(false);
                bool nexusUpdated = false;
                string srDll = "";
                try
                {
                    srDll = GetNrNexusSrVersion(gameName, store);
                    var nrDll = GetNrDllVersion(gameName, store);
                    if (!NrNexusService.IsRhiInstalled(path)) continue;
                    if (!updateReady || !svc.NeedsUpdate(path))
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
                    string? srSource;
                    try { srSource = await NrNexusService.ResolveSrDllAsync(srDll, _dlssStreamlineService).ConfigureAwait(false); }
                    catch (Exception ex)
                    {
                        _crashReporter.Log($"[{caller}] NR Nexus update for '{gameName}' postponed — {ex.Message}");
                        continue;
                    }
                    activity.SetText(L("Installing NR Nexus..."));
                    if (!svc.UpdateInstalled(path, nrSource, srSource)) continue;
                    nexusUpdated = true;
                    updated++;
                    SyncNrNexusPeakNits(card);
                    await svc.EnsureEffectAsync(path).ConfigureAwait(false);
                    await DeployShadersForCardAsync(gameName).ConfigureAwait(false);
                }
                finally
                {
                    try
                    {
                        // Latest SR is independent even when a Nexus update is postponed or fails.
                        if (!nexusUpdated && _settingsViewModel.AutoUpdateComponents &&
                            srDll.Equals(NrNexusService.LatestSr, StringComparison.OrdinalIgnoreCase) &&
                            NrNexusService.IsRhiInstalled(path))
                            await svc.RefreshLatestSrAsync(path, _dlssStreamlineService).ConfigureAwait(false);
                    }
                    catch (Exception ex) { _crashReporter.Log($"[{caller}] NR Nexus SR update for '{gameName}' postponed — {ex.Message}"); }
                    finally { svc.SelectionLock.Release(); }
                }
            }
            _crashReporter.Log($"[{caller}] NR Nexus v{svc.StagedVersion}: {games.Count} game(s), {updated} updated");
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[{caller}] NR Nexus refresh failed — {ex.Message}");
        }
    }
}
