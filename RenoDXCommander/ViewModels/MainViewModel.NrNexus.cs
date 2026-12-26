// MainViewModel.NrNexus.cs — keeps NR Nexus (a Neural Rendering method) up to date in the games
// RHI installed it in. Runs at launch and with the 4-hour refresh; nothing is downloaded unless a
// game actually uses it (installing downloads it on demand).

using Microsoft.Extensions.DependencyInjection;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.ViewModels;

public partial class MainViewModel
{
    // A store's launcher can be outside the renderer folder. It is not a deployment target.
    internal static string? LocalNexusExe(string folder, string? candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate) || !candidate.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return null;
        try
        {
            var path = Path.GetFullPath(candidate, Path.GetFullPath(folder));
            if (Path.GetDirectoryName(path) is not { } dir || !InstallFolderMover.SamePath(dir, folder) ||
                CustomGameExeScorer.IsNeverGameExe(Path.GetFileName(path))) return null;
            return path;
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
    }

    // Source's normal ReShade installation can point at bin or bin\win64. Keep the game EXE
    // in its original root and validate the selected module before deployment.
    internal static string NexusFolder(GameCardViewModel card, string? selectedExe = null)
    {
        string folder = card.InstallPath ?? "";
        if (GraphicsApiDetector.SourceParent(folder) is not { Length: > 0 } parent) return folder;
        if (NrNexusBridgeInstall.IsPresent(folder)) return NrNexusBridgeInstall.InstalledRoot(folder);
        if (selectedExe != null && Path.IsPathFullyQualified(selectedExe) && LocalNexusExe(folder, selectedExe) != null)
            return folder;
        return card.DxvkRecord == null && card.DetectedGame?.InstallPath is { Length: > 0 } root
            && InstallFolderMover.SamePath(parent, root) && GraphicsApiDetector.HasSourceModule(folder)
            ? root : folder;
    }

    internal bool AutoNexusHostName(GameCardViewModel card) => !card.IsRsInstalled
        && string.IsNullOrWhiteSpace(UserReShadeName(card)) && string.IsNullOrWhiteSpace(ManifestReShadeName(card));

    internal string? PreferredNexusExe(GameCardViewModel card) =>
        PreferredNexusExe(card, GetLaunchExeOverride(card.GameName), Manifest?.LaunchExeOverrides?.GetValueOrDefault(card.GameName));

    internal static string? PreferredNexusExe(GameCardViewModel card, string? user, string? manifest)
    {
        string folder = NexusFolder(card);
        if (InstallFolderMover.SamePath(folder, card.InstallPath!))
            return LocalNexusExe(folder, user) ?? LocalNexusExe(folder, manifest);
        return LocalNexusExe(folder, user) ?? LocalNexusExe(card.InstallPath!, user)
            ?? LocalNexusExe(folder, manifest) ?? LocalNexusExe(card.InstallPath!, manifest);
    }

    internal static bool MatchesNexusBinding(string exe, string? preferred, IReadOnlyList<string?> otherCards, bool editingLauncher = false)
    {
        // A sibling can edit its launcher without claiming the one installed target.
        // Operations on the Bridge itself always require this card to own it.
        if (editingLauncher && !SameLaunchExe(exe, preferred)
            && otherCards.Count(other => SameLaunchExe(exe, other)) == 1) return true;
        if (preferred == null) return otherCards.Count == 0;
        return string.Equals(exe, preferred, StringComparison.OrdinalIgnoreCase)
            && !otherCards.Any(other => string.Equals(exe, other, StringComparison.OrdinalIgnoreCase));
    }

    internal static bool SameLaunchExe(string? left, string? right) =>
        string.Equals(left?.Trim().Replace('/', '\\'), right?.Trim().Replace('/', '\\'), StringComparison.OrdinalIgnoreCase);

    // Launch overrides use a name-only key. Check every affected store before saving that one key.
    internal async Task<string?> LaunchExeOverrideErrorAsync(GameCardViewModel card, string value)
    {
        if (SameLaunchExe(value, GetLaunchExeOverride(card.GameName))) return null;
        var affected = _allCards.Where(c => string.Equals(c.GameName, card.GameName, StringComparison.OrdinalIgnoreCase))
            .Append(card).Distinct().ToArray();
        return await Task.Run(() =>
        {
            foreach (var other in affected)
                if (AuxInstallService.HasBridgeReShade(other.InstallPath)
                    && NexusCardError(other, launchOverride: value) is { } error) return error;
            return null;
        });
    }

    // A directory alone cannot identify a game when the manifest splits an install into several cards.
    internal string? NexusCardError(GameCardViewModel card, string? proposedExe = null, string? launchOverride = null)
    {
        string folder = NexusFolder(card, proposedExe);
        if (string.IsNullOrWhiteSpace(folder)) return L("The game's folder wasn't found.");
        try
        {
            string? Preferred(GameCardViewModel c) =>
                launchOverride != null && string.Equals(c.GameName, card.GameName, StringComparison.OrdinalIgnoreCase)
                    ? PreferredNexusExe(c, launchOverride, Manifest?.LaunchExeOverrides?.GetValueOrDefault(c.GameName))
                    : PreferredNexusExe(c);

            // A store launcher outside the renderer directory need not be the installed game EXE.
            if (launchOverride != null && SameLaunchExe(Preferred(card), PreferredNexusExe(card))) return null;
            var binding = proposedExe;
            if (NrNexusBridgeInstall.HasLayout(folder))
            {
                binding = NrNexusBridgeInstall.InstalledTarget(folder).Executable;
                if (proposedExe != null && !string.Equals(LocalNexusExe(folder, proposedExe), LocalNexusExe(folder, binding),
                        StringComparison.OrdinalIgnoreCase))
                    return L("The selected executable differs from the installed NR Nexus Bridge target.");
            }
            if (binding == null) return launchOverride == null ? null : L("Check the installed NR Nexus Bridge files.");
            var exe = LocalNexusExe(folder, binding);
            var others = _allCards.Where(c => !string.IsNullOrWhiteSpace(c.InstallPath)
                    && (!string.Equals(c.GameName, card.GameName, StringComparison.OrdinalIgnoreCase)
                        || !string.Equals(c.Source ?? "", card.Source ?? "", StringComparison.OrdinalIgnoreCase))
                    && (InstallFolderMover.SamePath(folder, c.InstallPath)
                        || (GraphicsApiDetector.SourceParent(c.InstallPath) is { } parent && InstallFolderMover.SamePath(parent, folder)
                            && InstallFolderMover.SamePath(folder, NexusFolder(c)))))
                .Select(Preferred).ToArray();
            if (exe != null && MatchesNexusBinding(exe, Preferred(card), others, editingLauncher: launchOverride != null)) return null;
            return L("This folder has a different or ambiguous NR Nexus Bridge target. Set a unique launch executable for this game.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or
                                  ArgumentException or InvalidOperationException or System.Text.Json.JsonException)
        {
            CrashReporter.Log($"[NrNexus] Cannot confirm the executable for '{card.GameName}': {e.Message}");
            return L("Check the installed NR Nexus Bridge files.");
        }
    }

    internal void RequireNexusCard(GameCardViewModel card, string? proposedExe = null)
    {
        if (NexusCardError(card, proposedExe) is { } why) throw new InvalidOperationException(why);
    }

    // Install and upgrade use the same brightness policy as the global Settings button.
    // With an active mode, its explicit peak is used instead of the global value.
    internal bool SyncNrNexusPeakNits(GameCardViewModel card, bool preserveMode = false)
    {
        if (card.IsHidden || card.IsRunning || string.IsNullOrEmpty(card.InstallPath)
            || !GetKeepRsIniUpdated(card.GameName, card.Source ?? "")
            || !NrNexusService.IsInstalledIn(card.InstallPath)
            || (NrNexusBridgeInstall.IsPresent(card.InstallPath) && NexusCardError(card) != null)) return false;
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
            await Task.Run(async () =>
            {
                RequireNexusCard(card);
                if (NrNexusService.IsInstalledIn(card.InstallPath!))
                    await svc.ReplaceSrDllAsync(card.InstallPath!, selection, _dlssStreamlineService).ConfigureAwait(false);
            });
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
                .Where(c => NexusCardError(c) == null)
                .DistinctBy(c => InstallFolderMover.Norm(NrNexusBridgeInstall.InstalledRoot(c.InstallPath!)), StringComparer.OrdinalIgnoreCase)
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
                    bool CurrentTarget() => string.Equals(path, card.InstallPath, StringComparison.OrdinalIgnoreCase)
                        && NexusCardError(card) == null;
                    if (!CurrentTarget()) continue;
                    srDll = GetNrNexusSrVersion(gameName, store);
                    var nrDll = GetNrDllVersion(gameName, store);
                    if (!NrNexusService.IsRhiInstalled(path)) continue;
                    if (!updateReady || !svc.NeedsUpdate(path))
                    {

                        // Installed before RHI placed NR Nexus.fx
                        if (!NrNexusBridgeInstall.HasLayout(path) &&
                            (await svc.EnsureEffectAsync(path).ConfigureAwait(false) || NrNexusService.EffectMissing(path)))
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
                    if (!CurrentTarget()) continue;
                    bool bridge = NrNexusBridgeInstall.HasLayout(path);
                    bool applied = bridge
                        ? await svc.UpdateBridgeAsync(path, nrSource, srSource).ConfigureAwait(false)
                        : svc.UpdateInstalled(path, nrSource, srSource);
                    if (!applied) continue;
                    nexusUpdated = true;
                    updated++;
                    SyncNrNexusPeakNits(card);
                    if (bridge) continue;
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
                            string.Equals(path, card.InstallPath, StringComparison.OrdinalIgnoreCase) &&
                            NexusCardError(card) == null && NrNexusService.IsRhiInstalled(path))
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
