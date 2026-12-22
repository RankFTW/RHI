// MainViewModel.OptiScalerAsi.cs — per-game "Load OptiScaler as ASI" (OptiScaler.asi).
// Stored as OptiScaler's DLL name override, so installs, updates, uninstall and folder moves follow it.
// RHI only renames OptiScaler; something else (ASI Loader in Extras) has to load it.

using RenoDXCommander.Models;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;
using File = System.IO.File;
using IOException = System.IO.IOException;
using Path = System.IO.Path;

namespace RenoDXCommander.ViewModels;

public partial class MainViewModel
{
    /// <summary>True when OptiScaler is (or will be) installed as OptiScaler.asi for this game.</summary>
    public bool GetOsAsiMode(string gameName)
        => string.Equals(GetDllOverride(gameName)?.OsFileName, OptiScalerService.AsiName, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Turns "Load OptiScaler as ASI" on or off and renames an installed OptiScaler to match.
    /// Off goes back to the default name for the game's API (or the first free supported name when
    /// another component holds it). Returns null on success, or why the file couldn't be renamed
    /// (the setting is then left unchanged).
    /// </summary>
    public Task<string?> SetOsAsiModeAsync(GameCardViewModel card, bool on)
        => SetOsAsiModeCoreAsync(card, on, rename => Task.Run(rename));

    /// <summary>
    /// Same as <see cref="SetOsAsiModeAsync"/>, renaming on the calling thread (Reset game settings,
    /// which runs synchronously on the UI thread).
    /// </summary>
    public string? SetOsAsiMode(GameCardViewModel card, bool on)
        => SetOsAsiModeCoreAsync(card, on, rename => Task.FromResult(rename())).GetAwaiter().GetResult();

    private async Task<string?> SetOsAsiModeCoreAsync(GameCardViewModel card, bool on,
        Func<Func<string?>, Task<string?>> runRename)
    {
        var gameName = card.GameName;
        var target = on ? OptiScalerService.AsiName : ResolveOsDllNameForAsiOff(card);
        if (target == null)
            return L("Every DLL name OptiScaler can use is taken by another component in this game. Remove one of them first.");

        var osRecord = string.IsNullOrEmpty(card.InstallPath)
            ? null
            : _auxInstaller.FindRecord(gameName, card.InstallPath, OptiScalerService.AddonType);
        var current = !string.IsNullOrEmpty(card.OsInstalledFile) ? card.OsInstalledFile : osRecord?.InstalledAs;
        if (card.IsOsInstalled && !string.IsNullOrEmpty(current) && !string.IsNullOrEmpty(card.InstallPath))
        {
            var installPath = card.InstallPath;
            var error = await runRename(() => RenameInstalledOptiScaler(card, installPath, current, target, osRecord));
            if (error != null) return error;
            card.OsInstalledFile = target;
        }

        // Off with the default name clears the override (a fresh install picks the same name)
        _dllOverrideService.SetOsDllOverride(gameName,
            !on && target.Equals(OptiScalerService.GetDefaultDllName(card.GraphicsApi), StringComparison.OrdinalIgnoreCase) ? "" : target);
        card.DllOverrideEnabled = HasDllOverride(gameName);
        CrashReporter.Log($"[MainViewModel.SetOsAsiMode] {gameName} = {(on ? "On" : "Off")} ({target})");
        return null;
    }

    /// <summary>
    /// OptiScaler's DLL name once ASI mode is turned off: the default for the game's API, else the
    /// first supported name no other component holds (and that has no stuck backup). Null = none free.
    /// </summary>
    private string? ResolveOsDllNameForAsiOff(GameCardViewModel card)
    {
        var owners = GetRhiDllOwners(card);
        var candidates = new[] { OptiScalerService.GetDefaultDllName(card.GraphicsApi) }
            .Concat(OptiScalerService.SupportedDllNames);
        foreach (var name in candidates)
        {
            if (owners.TryGetValue(name, out var owner) && owner != "OptiScaler") continue;
            if (!string.IsNullOrEmpty(card.InstallPath))
            {
                var path = Path.Combine(card.InstallPath, name);
                // A foreign file whose backup slot is already taken can't be moved aside
                if (File.Exists(path) && File.Exists(path + ".original")) continue;
            }
            return name;
        }
        return null;
    }

    /// <summary>
    /// Renames this game's installed OptiScaler to <paramref name="target"/> (the DLL name setting), on the calling
    /// thread. A no-op when it isn't installed. Returns why it couldn't be renamed (nothing changed), or null.
    /// </summary>
    internal string? RenameInstalledOptiScaler(GameCardViewModel card, string target)
    {
        if (!card.IsOsInstalled || string.IsNullOrEmpty(card.InstallPath)) return null;
        var osRecord = _auxInstaller.FindRecord(card.GameName, card.InstallPath, OptiScalerService.AddonType);
        var current = !string.IsNullOrEmpty(card.OsInstalledFile) ? card.OsInstalledFile : osRecord?.InstalledAs;
        // Not on disk (removed by hand, or set aside by safe mode): the record keeps its name
        if (string.IsNullOrEmpty(current) || !File.Exists(Path.Combine(card.InstallPath, current))) return null;
        var error = RenameInstalledOptiScaler(card, card.InstallPath, current, target, osRecord);
        if (error == null) card.OsInstalledFile = target;
        return error;
    }

    /// <summary>
    /// Renames the installed OptiScaler from <paramref name="current"/> to <paramref name="target"/>.
    /// A game file at the target is backed up as .original (absent = 0-byte sentinel); the game's file
    /// at the old name comes back from its .original. Updates the record and rhi_install.txt.
    /// Returns an error message or null.
    /// </summary>
    private string? RenameInstalledOptiScaler(GameCardViewModel card, string installPath, string current,
        string target, AuxInstalledRecord? osRecord)
    {
        if (current.Equals(target, StringComparison.OrdinalIgnoreCase)) return null;

        if (GetRhiDllOwners(card).TryGetValue(target, out var owner) && owner != "OptiScaler")
        {
            CrashReporter.Log($"[MainViewModel.RenameInstalledOptiScaler] '{target}' is used by {owner} in '{installPath}' — not renaming");
            return L("{0} is used by {1} in this game. Remove {1} first.", target, owner);
        }

        var src  = Path.Combine(installPath, current);
        var dest = Path.Combine(installPath, target);
        try
        {
            if (File.Exists(src))
            {
                if (!OptiScalerService.RenameDeployedDll(src, dest))
                    return L("{0} already exists in the game folder and couldn't be backed up. Remove it, then try again.", target);
                CrashReporter.Log($"[MainViewModel.RenameInstalledOptiScaler] '{current}' → '{target}' in '{installPath}'");
            }
            else
            {
                // Nothing on disk to rename; the next install or update uses the new name
                CrashReporter.Log($"[MainViewModel.RenameInstalledOptiScaler] '{current}' not found in '{installPath}' — record only");
            }

            if (osRecord != null)
            {
                osRecord.InstalledAs = target;
                _auxInstaller.SaveAuxRecord(osRecord);
            }
            RhiInstallManifest.UpdateInstalledAs(installPath, current, target);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[MainViewModel.RenameInstalledOptiScaler] Failed '{current}' → '{target}' — {ex.Message}");
            return L("Couldn't rename OptiScaler: {0}", ex.Message);
        }
    }
}
