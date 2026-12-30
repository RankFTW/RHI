// MainViewModel.GameRefresh.cs -- Shift + Refresh: a full refresh of one game (RHI.Cli: refresh "<game>" --full).
// Forgets every cache kept for the game, scans its folder again, drops the install records whose files are gone, and
// swaps in a newly built card. Every other card, cache entry and record stays. Nothing in the game's folder is removed,
// and the game's settings are kept.

using RenoDXCommander.Models;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.ViewModels;

public partial class MainViewModel
{
    /// <summary>
    /// Full refresh of <paramref name="card"/>'s game only. Waits for a scan already running. Returns the new card, or
    /// null and why (nothing changed in the list then). UI thread.
    /// </summary>
    public async Task<(GameCardViewModel? Card, string? Problem)> FullRefreshGameAsync(GameCardViewModel card)
    {
        GameCardViewModel? fresh = null;
        string? problem = null;
        await RunLibraryOperationAsync(async () =>
        {
            // A scan that ran while this one waited has replaced every card
            var key = GameKey.FromCard(card.GameName, card.Source).ToKey();
            var old = _allCards.FirstOrDefault(c => GameKey.FromCard(c.GameName, c.Source).ToKey().Equals(key, StringComparison.OrdinalIgnoreCase));
            if (old == null) { problem = L("{0} isn't in RHI's list any more.", card.GameName); return; }

            using var activity = BeginActivity(L("Refreshing {0}...", old.GameName));
            IsLoading = true; // locks Refresh and rebuilds the page, as any refresh does
            try { (fresh, problem) = await FullRefreshGameCoreAsync(old, key); }
            catch (Exception ex)
            {
                _crashReporter.WriteCrashReport("FullRefreshGameAsync", ex, note: $"Game: {old.GameName}");
                problem = L("Couldn't refresh {0}: {1}", old.GameName, ex.Message);
            }
            finally { IsLoading = false; }
        });
        return (fresh, problem);
    }

    private async Task<(GameCardViewModel? Card, string? Problem)> FullRefreshGameCoreAsync(GameCardViewModel old, string key)
    {
        _crashReporter.Log($"[MainViewModel.FullRefreshGameAsync] '{key}' at '{old.InstallPath}'");
        ForgetGameScans(old);
        await Task.Run(() => ForgetGameDetection(old));

        // BuildCards reads these from the saved library, which is older than the card
        SetMember(_dxvkEnabledGames, key, old.DxvkEnabled);
        SetMember(_excludeFromUpdateAllDxvk, key, old.ExcludeFromUpdateAllDxvk);

        var game = await FindGameAgainAsync(old);
        if (string.IsNullOrEmpty(game.InstallPath) || !await Task.Run(() => Directory.Exists(game.InstallPath)))
            return (null, L("{0}'s folder isn't there: {1}", old.GameName, game.InstallPath));

        if (!game.IsManuallyAdded)
        {
            var one = new List<DetectedGame> { game };
            await Task.Run(() => ApplySourceEngineFolders(one));
            // The pass starts with an empty list of postponed moves: put the other games' back
            List<string> postponed;
            lock (_deferredFolderMigrationsLock) postponed = _deferredFolderMigrations.ToList();
            await RunManifestFolderMigrationsAsync(one);
            lock (_deferredFolderMigrationsLock)
                _deferredFolderMigrations.UnionWith(postponed.Where(k => !k.StartsWith($"{old.GameName}|{old.Source ?? ""}|", StringComparison.OrdinalIgnoreCase)));
        }

        // Startup releases the PCGamingWiki data when it's done; card building reads it only while it's loaded
        await Task.Run(() => _pcgwService.IsInCentralData(game.Name, game.SteamAppId));

        GameCardViewModel? Build() =>
            BuildCards(new List<DetectedGame> { game }, _installer.LoadAll(), _auxInstaller.LoadAll(),
                    new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase), _genericNotes, keepOtherGames: true)
                .FirstOrDefault(c => GameKey.FromCard(c.GameName, c.Source).ToKey().Equals(key, StringComparison.OrdinalIgnoreCase));

        var fresh = await Task.Run(() =>
        {
            var built = Build();
            // The folder the records are checked against is only known now; build again without the dropped ones
            if (built != null && RepairInstallRecords(built)) built = Build() ?? built;
            if (built == null) return null;
            var mine = new List<GameCardViewModel> { built };
            ApplyManifestDllRenames(mine);
            ReconcileDefaultNaming(mine);
            GraphicsApiDetector.SaveCache();
            SaveGameApiCache();
            return built;
        });
        if (fresh == null) return (null, L("RHI couldn't read {0} again. Try a normal Refresh.", old.GameName));

        KeepUpdateStatuses(old, fresh);
        // A copy, not a change to the list: background passes may be going through it
        var cards = _allCards.ToList();
        int at = cards.FindIndex(c => ReferenceEquals(c, old));
        if (at >= 0) cards[at] = fresh; else cards.Add(fresh);
        _allCards = cards;
        PropagateDispatcherToCards();
        PublishFolderMigrationNotices();
        if (ReferenceEquals(SelectedGame, old)) SelectedGame = null;
        await Task.Run(SaveLibrary);

        MarkRunningGames();
        _filterViewModel.SetAllCards(_allCards);
        _filterViewModel.UpdateCounts();
        _filterViewModel.ApplyFilter();
        NotifyUpdateButtonChanged();

        await DeployShadersForCardAsync(fresh);
        await DeployAddonsForCardAsync(fresh);
        _crashReporter.Log($"[MainViewModel.FullRefreshGameAsync] '{key}' rebuilt at '{fresh.InstallPath}'");
        return (fresh, null);
    }

    private static void SetMember(HashSet<string> set, string key, bool member)
    {
        if (member) set.Add(key); else set.Remove(key);
    }

    /// <summary>What <see cref="ForgetGameScans"/> leaves: the graphics API, engine files and NVIDIA profile found for the game.</summary>
    private void ForgetGameDetection(GameCardViewModel card)
    {
        foreach (var p in new[] { card.DetectedGame?.InstallPath, card.InstallPath })
        {
            if (string.IsNullOrEmpty(p)) continue;
            ForgetGameApi(p);
            GraphicsApiDetector.ForgetFolder(p);
            AntiCheatDetector.Forget(p);
        }
        _gameDetectionService.ClearEngineCache(); // memory only, quick to fill again
        _dlssPresetService.ForgetProfileName(card.GameName);
    }

    /// <summary>
    /// The game as its store reports it now (name and folder changes applied), or the entry the card was built from:
    /// manually added games, games split by the manifest with no store match, a store that isn't answering.
    /// </summary>
    private async Task<DetectedGame> FindGameAgainAsync(GameCardViewModel card)
    {
        var manual = _manualGames.FirstOrDefault(g => g.Name.Equals(card.GameName, StringComparison.OrdinalIgnoreCase));
        if (manual != null) return manual;

        var current = card.DetectedGame ?? new DetectedGame { Name = card.GameName, InstallPath = card.InstallPath, Source = card.Source };
        List<DetectedGame> found;
        try { found = await DetectAllGamesDedupedAsync(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.Security.SecurityException)
        {
            _crashReporter.Log($"[MainViewModel.FindGameAgainAsync] Store scan failed — {ex.Message}");
            return current;
        }
        ApplyGameRenames(found, fromStoreScan: true);

        // A game the manifest splits (one install, several games) is listed by its store under the first name
        var splitFrom = _manifest?.SplitGames?.FirstOrDefault(s => s.Value.Any(x => x.Name.Equals(card.GameName, StringComparison.OrdinalIgnoreCase))).Key;
        var store = card.Source ?? "";
        DetectedGame? Find(string? name) => name == null ? null : found.FirstOrDefault(g =>
            (g.Source ?? "").Equals(store, StringComparison.OrdinalIgnoreCase)
            && _gameDetectionService.NormalizeName(g.Name).Equals(_gameDetectionService.NormalizeName(name), StringComparison.OrdinalIgnoreCase));
        var game = Find(card.GameName) ?? Find(splitFrom);
        if (game == null)
        {
            _crashReporter.Log($"[MainViewModel.FindGameAgainAsync] '{card.GameName}' ({store}) wasn't in the store scan — using its saved folder");
            return current;
        }
        if (_gameDetectionService.NormalizeName(game.Name).Equals(_gameDetectionService.NormalizeName(card.GameName), StringComparison.OrdinalIgnoreCase))
            game.Name = card.GameName;
        ApplyFolderOverrides(new List<DetectedGame> { game }, fromStoreScan: true);
        return game;
    }

    /// <summary>
    /// Points the game's install records at its current folder when the files moved there, and drops those whose files are
    /// gone. Files aren't touched. True when anything changed. Background thread.
    /// </summary>
    private bool RepairInstallRecords(GameCardViewModel card)
    {
        var dir = card.InstallPath ?? "";
        if (dir.Length == 0) return false;
        var name = card.GameName;
        var store = card.Source ?? "";
        bool Mine(string game, string recStore, string folder) => game.Equals(name, StringComparison.OrdinalIgnoreCase)
            && (GameUninstallService.SameFolder(folder, dir)
                || (!RequireRecordFolder(card.IsManuallyAdded, store) && recStore.Equals(store, StringComparison.OrdinalIgnoreCase)));
        bool changed = false;
        void Apply(string what, string folder, InstallRecordState state, Action move, Action drop)
        {
            if (state == InstallRecordState.Present) return;
            changed = true;
            _crashReporter.Log($"[MainViewModel.RepairInstallRecords] '{name}': {what} "
                + (state == InstallRecordState.Moved ? $"is in '{dir}' now, not '{folder}' — record moved" : $"isn't in '{folder}' any more — record dropped"));
            if (state == InstallRecordState.Moved) move(); else drop();
        }

        foreach (var r in _dxvkService.LoadAllRecords().Where(r => Mine(r.GameName, r.Store, r.InstallPath)))
            Apply("DXVK", r.InstallPath, InstallRecordCheck.Check(r.InstallPath, dir, d => InstallRecordCheck.HasDxvk(r, d)),
                () => _dxvkService.RepointRecords(r.GameName, r.InstallPath, dir),
                () =>
                {
                    _dxvkService.RemoveRecord(r.GameName, r.InstallPath);
                    // What its install switched on: the game runs on its own graphics API again
                    _dxvkEnabledGames.Remove(GameKey.FromCard(name, store).ToKey());
                    if (_vulkanRenderingPaths.Remove(GameKey.From(name, store).ToKey())) SaveNameMappings();
                    if (!AuxInstallService.HasBridgeReShade(r.InstallPath))
                        VulkanFootprintService.Delete(r.InstallPath);
                    ForgetGameApi(dir);
                });

        foreach (var r in LumaService.GetAllRecords().Where(r => Mine(r.GameName, r.Store, r.InstallPath)))
            Apply("Luma", r.InstallPath, InstallRecordCheck.Check(r.InstallPath, dir, d => InstallRecordCheck.HasLuma(r, d)),
                () => _lumaService.RepointRecords(r.GameName, r.InstallPath, dir),
                () => LumaService.RemoveRecordByPath(r.InstallPath));

        foreach (var r in _refService.GetRecords().Where(r => Mine(r.GameName, r.Store, r.InstallPath)))
            Apply("RE Framework", r.InstallPath, InstallRecordCheck.Check(r.InstallPath, dir, InstallRecordCheck.HasREFramework),
                () => _refService.RepointRecords(r.GameName, r.InstallPath, dir),
                () => _refService.RemoveRecord(r.GameName, r.InstallPath));

        foreach (var r in Gyro4AllSvc.GetRecords().Where(r => Mine(r.GameName, r.Store, r.InstallPath)))
            Apply("Gyro4All", r.InstallPath, InstallRecordCheck.Check(r.InstallPath, dir, d => InstallRecordCheck.HasGyro4All(r, d)),
                () => Gyro4AllSvc.RepointRecords(r.GameName, r.InstallPath, dir),
                () => Gyro4AllSvc.RemoveRecord(r.GameName, r.InstallPath));

        foreach (var r in _auxInstaller.LoadAll().Where(r => IsReShadeRecord(r) && Mine(r.GameName, r.Store, r.InstallPath)))
            Apply($"ReShade ({r.InstalledAs})", r.InstallPath,
                InstallRecordCheck.ReShadeFileIsReShade(r) ? InstallRecordState.Present : InstallRecordState.Gone,
                () => { }, () => _auxInstaller.RemoveRecord(r));

        // Custom DLLs: the normal pass drops the record of a deleted copy
        CustomDlls.CheckAndRedeploy(new[] { CustomDllGameFor(card) }, "RepairInstallRecords");
        return changed;
    }

    /// <summary>An update the last check found stays marked until the next check, as after any refresh.</summary>
    private static void KeepUpdateStatuses(GameCardViewModel old, GameCardViewModel fresh)
    {
        static bool Keep(GameStatus was, GameStatus now, bool excluded)
            => was == GameStatus.UpdateAvailable && now == GameStatus.Installed && !excluded;
        if (Keep(old.Status, fresh.Status, fresh.ExcludeFromUpdateAllRenoDx)) fresh.Status = GameStatus.UpdateAvailable;
        if (Keep(old.RsStatus, fresh.RsStatus, fresh.ExcludeFromUpdateAllReShade)) fresh.RsStatus = GameStatus.UpdateAvailable;
        if (Keep(old.DcStatus, fresh.DcStatus, fresh.ExcludeFromUpdateAllDc)) fresh.DcStatus = GameStatus.UpdateAvailable;
        if (Keep(old.UlStatus, fresh.UlStatus, fresh.ExcludeFromUpdateAllUl)) fresh.UlStatus = GameStatus.UpdateAvailable;
        if (Keep(old.RefStatus, fresh.RefStatus, fresh.ExcludeFromUpdateAllRef)) fresh.RefStatus = GameStatus.UpdateAvailable;
        if (Keep(old.OsStatus, fresh.OsStatus, fresh.ExcludeFromUpdateAllOs)) fresh.OsStatus = GameStatus.UpdateAvailable;
        if (Keep(old.DxvkStatus, fresh.DxvkStatus, fresh.ExcludeFromUpdateAllDxvk)) fresh.DxvkStatus = GameStatus.UpdateAvailable;
        if (Keep(old.LumaStatus, fresh.LumaStatus, fresh.ExcludeFromUpdateAllLuma)) fresh.LumaStatus = GameStatus.UpdateAvailable;
    }
}
