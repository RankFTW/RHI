using Microsoft.Extensions.DependencyInjection;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.ViewModels;

// Gyro4All: per-game install from the Game settings cog (DetailLayoutHost.GameSettings.Controller.cs)
public partial class MainViewModel
{
    private IGyro4AllService? _gyro4AllService;

    /// <summary>Gyro4All service (resolved on first use; MainViewModel's constructor stays as it is).</summary>
    internal IGyro4AllService Gyro4AllSvc => _gyro4AllService ??= App.Services.GetRequiredService<IGyro4AllService>();

    /// <summary>Points <paramref name="card"/> at its Gyro4All record (Name + Store + folder, else Name + folder with no store saved).</summary>
    internal void ApplyGyro4AllRecord(GameCardViewModel card, List<Gyro4AllInstalledRecord> records)
    {
        var store = card.Source ?? "";
        var rec = records.FirstOrDefault(r =>
                r.GameName.Equals(card.GameName, StringComparison.OrdinalIgnoreCase)
                && r.Store.Equals(store, StringComparison.OrdinalIgnoreCase)
                && r.InstallPath.Equals(card.InstallPath, StringComparison.OrdinalIgnoreCase))
            ?? records.FirstOrDefault(r =>
                r.GameName.Equals(card.GameName, StringComparison.OrdinalIgnoreCase)
                && string.IsNullOrEmpty(r.Store)
                && r.InstallPath.Equals(card.InstallPath, StringComparison.OrdinalIgnoreCase));
        card.Gyro4AllRecord = rec;
    }

    /// <summary>Why Gyro4All can't be installed in this game (shown in the cog), or null.</summary>
    internal string? Gyro4AllBlockReason(GameCardViewModel card)
    {
        if (card.IsDxvkBlacklisted)
            return L("Blocked: this game uses anti-cheat, and Gyro4All is for offline single-player games only.");
        if (string.IsNullOrEmpty(card.InstallPath) || !Directory.Exists(card.InstallPath))
            return L("No install path. Pick the game folder first.");
        if (XboxPaths.IsWindowsApps(card.InstallPath))
            return L("RHI can't write into Game Pass / Microsoft Store (WindowsApps) folders.");
        return null;
    }

    /// <summary>Why <paramref name="dllName"/> can't be used for Gyro4All in this game (another component holds it), or null.</summary>
    internal string? Gyro4AllDllConflict(GameCardViewModel card, string dllName)
    {
        bool isAsi = dllName.Equals(Gyro4AllService.AsiName, StringComparison.OrdinalIgnoreCase);
        if (isAsi && !Gyro4AllHasAsiLoader(card))
            return L("gyro4all.asi needs an ASI loader in the game folder. Install ASI Loader from Extras first, or pick a DLL name.");
        if (!isAsi && GetRhiDllOwners(card).TryGetValue(dllName, out var owner)
            && !owner.Equals(Gyro4AllService.ComponentName, StringComparison.OrdinalIgnoreCase))
            return L("{0} is used by {1}. Move {1} to another DLL name or uninstall it, or pick the other name for Gyro4All.", dllName, owner);
        // A file that isn't RHI's Gyro4All: another mod installed by hand. Don't replace it (upstream: use the other
        // name). A Gyro4All copy installed by hand is fine: RHI replaces it like its own.
        bool rhiHasIt = card.Gyro4AllRecord?.DllName.Equals(dllName, StringComparison.OrdinalIgnoreCase) == true;
        if (!rhiHasIt && !string.IsNullOrEmpty(card.InstallPath)
            && FileHelper.SafeCombine(card.InstallPath, dllName) is { } path && File.Exists(path)
            && !Gyro4AllService.IsGyro4AllFile(path))
        {
            _crashReporter.Log($"[MainViewModel.Gyro4AllDllConflict] '{card.GameName}': {dllName} already exists and isn't Gyro4All — refusing");
            return L("The game folder already has a {0} from another mod. Pick the other name for Gyro4All.", dllName);
        }
        return null;
    }

    /// <summary>RHI's ASI Loader is in the game, or an ASI loader DLL is found in the folder (e.g. one a mod ships).</summary>
    internal bool Gyro4AllHasAsiLoader(GameCardViewModel card)
        => !string.IsNullOrEmpty(GetUalInstalledAs(card.GameName, card.Source ?? ""))
           || Gyro4AllService.HasAsiLoaderOnDisk(card.InstallPath, card.Is32Bit);

    /// <summary>What the Gyro4All row shows from the game folder (read off the UI thread).</summary>
    internal sealed record Gyro4AllDiskState(Gyro4AllRuntimeStatus? Runtimes, Gyro4AllManualInstall? Manual,
        Gyro4AllLogStatus? Log, bool HasAsiLoader);

    internal async Task<Gyro4AllDiskState> ReadGyro4AllDiskStateAsync(GameCardViewModel card)
    {
        var rec = card.Gyro4AllRecord;
        string path = card.InstallPath ?? "";
        bool is32 = card.Is32Bit;
        bool ual = !string.IsNullOrEmpty(GetUalInstalledAs(card.GameName, card.Source ?? ""));
        if (string.IsNullOrEmpty(path)) return new Gyro4AllDiskState(null, null, null, ual);
        return await Task.Run(() => new Gyro4AllDiskState(
            rec != null ? Gyro4AllSvc.CheckGameRuntimes(path, is32) : null,
            rec == null ? Gyro4AllSvc.FindManualInstall(path) : null,
            rec != null ? Gyro4AllSvc.ReadLogStatus(path) : null,
            ual || Gyro4AllService.HasAsiLoaderOnDisk(path, is32)));
    }

    /// <summary>Takes over a hand-installed Gyro4All (no files change). Returns an error message, or null on success.</summary>
    internal async Task<string?> AdoptGyro4AllAsync(GameCardViewModel card)
    {
        try
        {
            string name = card.GameName, path = card.InstallPath, store = card.Source ?? "";
            bool is32 = card.Is32Bit;
            var record = await Task.Run(() => Gyro4AllSvc.AdoptManualInstall(name, path, is32, store));
            card.Gyro4AllRecord = record;
            var latest = card.Gyro4AllLatestVersion;
            card.Gyro4AllUpdateAvailable = !string.IsNullOrEmpty(latest) && Gyro4AllSvc.IsUpdateAvailable(record.InstalledVersion, latest);
            return null;
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            _crashReporter.Log($"[MainViewModel.AdoptGyro4AllAsync] '{card.GameName}' failed — {ex.Message}");
            return ex.Message;
        }
    }

    /// <summary>Moves RHI's Gyro4All to another name. Returns an error message, or null on success.</summary>
    internal async Task<string?> SwitchGyro4AllNameAsync(GameCardViewModel card, string newName)
    {
        if (card.Gyro4AllRecord is not { } rec) return L("Gyro4All isn't installed by RHI in this game.");
        if (rec.DllName.Equals(newName, StringComparison.OrdinalIgnoreCase)) return null;
        var conflict = Gyro4AllDllConflict(card, newName);
        if (conflict != null) return conflict;
        try
        {
            string name = card.GameName, path = card.InstallPath;
            card.Gyro4AllRecord = await Task.Run(() => Gyro4AllSvc.SwitchDllName(name, path, newName));
            return null;
        }
        catch (InvalidOperationException ex)
        {
            return ex.Message;
        }
    }

    /// <summary>Installs or updates Gyro4All. Returns an error message, or null on success. Call from the UI thread.</summary>
    internal async Task<string?> InstallGyro4AllAsync(GameCardViewModel card, string dllName)
    {
        var block = Gyro4AllBlockReason(card);
        if (block != null) return block;
        var conflict = Gyro4AllDllConflict(card, dllName);
        if (conflict != null) return conflict;

        card.Gyro4AllIsInstalling = true;
        try
        {
            var progress = new Progress<(string msg, double pct)>(p => card.Gyro4AllActionMessage = p.msg);
            string name = card.GameName, path = card.InstallPath, store = card.Source ?? "";
            bool is32 = card.Is32Bit;
            var record = await Task.Run(() => Gyro4AllSvc.InstallAsync(name, path, dllName, is32, progress, store));
            card.Gyro4AllRecord = record;
            card.Gyro4AllUpdateAvailable = false;
            card.Gyro4AllActionMessage = "";
            _crashReporter.Log($"[MainViewModel.InstallGyro4AllAsync] '{card.GameName}': Gyro4All {record.InstalledVersion} as {record.DllName}");
            return null;
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            _crashReporter.Log($"[MainViewModel.InstallGyro4AllAsync] '{card.GameName}' failed — {ex.Message}");
            return ex.Message;
        }
        finally
        {
            card.Gyro4AllIsInstalling = false;
        }
    }

    /// <summary>Renames the game's old MSVCP140 DLLs (user clicked Rename). Returns an error message, or null on success.</summary>
    internal async Task<string?> RenameGyro4AllRuntimesAsync(GameCardViewModel card)
    {
        try
        {
            string path = card.InstallPath;
            bool is32 = card.Is32Bit;
            int n = await Task.Run(() => Gyro4AllSvc.RenameOldRuntimes(path, is32));
            _crashReporter.Log($"[MainViewModel.RenameGyro4AllRuntimesAsync] '{card.GameName}': renamed {n} runtime DLL(s)");
            return null;
        }
        catch (InvalidOperationException ex)
        {
            return ex.Message;
        }
    }

    /// <summary>Removes Gyro4All (DLL + folder). Returns an error message, or null on success. Call from the UI thread.</summary>
    internal async Task<string?> UninstallGyro4AllAsync(GameCardViewModel card)
    {
        card.Gyro4AllIsInstalling = true;
        try
        {
            string name = card.GameName, path = card.InstallPath;
            await Task.Run(() => Gyro4AllSvc.Uninstall(name, path));
            card.Gyro4AllRecord = null;
            card.Gyro4AllUpdateAvailable = false;
            card.Gyro4AllActionMessage = "";
            return null;
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            _crashReporter.Log($"[MainViewModel.UninstallGyro4AllAsync] '{card.GameName}' failed — {ex.Message}");
            return ex.Message;
        }
        finally
        {
            card.Gyro4AllIsInstalling = false;
        }
    }
}
