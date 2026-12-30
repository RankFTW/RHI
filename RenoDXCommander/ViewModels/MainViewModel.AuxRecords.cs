// MainViewModel.AuxRecords.cs -- Picking a card's aux install record (ReShade, Display Commander, OptiScaler) in BuildCards.

using RenoDXCommander.Models;
using RenoDXCommander.Services;

namespace RenoDXCommander.ViewModels;

public partial class MainViewModel
{
    // Manual titles can be removed while keeping everything on disk, then re-added in another
    // folder. "Manual" plus a display name never authorizes taking over the earlier install.
    internal static bool RequireRecordFolder(bool manuallyAdded, string? source)
        => manuallyAdded || string.Equals(source, "Manual", StringComparison.OrdinalIgnoreCase);

    internal static string RecordFolderKey(string? path) => (path ?? "").Replace('/', '\\').TrimEnd('\\');

    internal static T? IndexedRecord<T>(DetectedGame game, string installPath,
        Dictionary<(string, string), T> byStore, Dictionary<(string, string), T> byFolder) where T : class
    {
        if (!RequireRecordFolder(game.IsManuallyAdded, game.Source)
            && byStore.TryGetValue((game.Name, game.Source ?? ""), out var byName)) return byName;
        var folder = RecordFolderKey(installPath);
        return folder.Length > 0 && byFolder.TryGetValue((game.Name, folder), out var exact) ? exact : null;
    }

    internal static AuxInstalledRecord? ManualAuxRecord(IEnumerable<AuxInstalledRecord> records,
        string name, string installPath, Func<AuxInstalledRecord, bool> isType)
        => records.FirstOrDefault(r => r.GameName.Equals(name, StringComparison.OrdinalIgnoreCase)
            && isType(r) && !string.IsNullOrWhiteSpace(installPath) && RecordRename.SamePath(r.InstallPath, installPath));

    /// <summary>
    /// The aux record of this type for the game: the one at the current install folder first, then any
    /// record of the same game + store (path reconciliation follows it), then one at this folder from
    /// another store. When the current folder has a record, records of the same game + store at other
    /// folders are stale (older path reconciliation appended instead of moving, and re-copied an
    /// uninstalled Display Commander from the old folder every launch): they're removed from the DB.
    /// Called from BuildCards' Parallel.ForEach: <paramref name="auxRecords"/> is only read.
    /// </summary>
    private AuxInstalledRecord? PickAuxRecord(
        List<AuxInstalledRecord> auxRecords, string gameName, string? source, string installPath,
        Func<AuxInstalledRecord, bool> isType, bool removeStale = true, bool manuallyAdded = false)
    {
        if (RequireRecordFolder(manuallyAdded, source))
            return ManualAuxRecord(auxRecords, gameName, installPath, isType);

        var store = source ?? "";
        var sameStore = auxRecords.Where(r =>
            r.GameName.Equals(gameName, StringComparison.OrdinalIgnoreCase) &&
            r.Store.Equals(store, StringComparison.OrdinalIgnoreCase) &&
            isType(r)).ToList();

        var exact = sameStore.FirstOrDefault(r => r.InstallPath.Equals(installPath, StringComparison.OrdinalIgnoreCase));
        if (exact != null)
        {
            if (removeStale && !string.IsNullOrEmpty(installPath))
            {
                foreach (var stale in sameStore)
                {
                    if (ReferenceEquals(stale, exact)
                        || stale.InstallPath.Equals(installPath, StringComparison.OrdinalIgnoreCase)
                        || ShouldDeferPathReconciliation(gameName, source, stale.InstallPath))
                        continue;
                    _crashReporter.Log($"[MainViewModel.PickAuxRecord] '{gameName}': removed stale {stale.AddonType} record for old folder '{stale.InstallPath}' (current '{installPath}')");
                    _auxInstaller.RemoveRecord(stale);
                }
            }
            return exact;
        }

        return sameStore.FirstOrDefault()
            ?? auxRecords.FirstOrDefault(r =>
                r.GameName.Equals(gameName, StringComparison.OrdinalIgnoreCase) &&
                r.InstallPath.Equals(installPath, StringComparison.OrdinalIgnoreCase) &&
                isType(r));
    }

    private static bool IsReShadeRecord(AuxInstalledRecord r)
        => r.AddonType == AuxInstallService.TypeReShade || r.AddonType == AuxInstallService.TypeReShadeNormal;

    private static bool IsDcRecord(AuxInstalledRecord r) => r.AddonType == "DisplayCommander";

    private static bool IsOsRecord(AuxInstalledRecord r) => r.AddonType == OptiScalerService.AddonType;
}
