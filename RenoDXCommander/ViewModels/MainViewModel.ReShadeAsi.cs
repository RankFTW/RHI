// MainViewModel.ReShadeAsi.cs — per-game "Load ReShade as ASI" (ReShade64.asi / ReShade32.asi).
// RHI only renames ReShade; something else (ASI Loader, a mod's plugin folder) has to load it.

using RenoDXCommander.Models;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;
using File = System.IO.File;
using Path = System.IO.Path;

namespace RenoDXCommander.ViewModels;

public partial class MainViewModel
{
    /// <summary>True when ReShade is installed as an .asi for this game.</summary>
    public bool GetRsAsiMode(string gameName, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        return _gameNameService.RsAsiGames.Contains(key);
    }

    /// <summary>
    /// Turns "Load ReShade as ASI" on or off and renames an installed ReShade to match.
    /// Returns null on success, or a message saying why the file could not be renamed
    /// (the setting is then left unchanged).
    /// </summary>
    public async Task<string?> SetRsAsiModeAsync(GameCardViewModel card, bool on)
    {
        var gameName = card.GameName;
        var store    = card.Source ?? "";
        var key      = GameKey.From(gameName, store).ToKey();

        // Rename the installed ReShade first, so a failure leaves the setting as it was
        var rsRecord = _auxInstaller.FindRecord(gameName, card.InstallPath, AuxInstallService.TypeReShade)
                    ?? _auxInstaller.FindRecord(gameName, card.InstallPath, AuxInstallService.TypeReShadeNormal);
        if (rsRecord != null && !string.IsNullOrEmpty(card.InstallPath) && !card.RequiresVulkanInstall)
        {
            var target = on ? AuxInstallService.RsAsiName(card.Is32Bit) : ResolveRsDllNameForAsiOff(card);
            var error  = await Task.Run(() => RenameInstalledReShade(card.InstallPath, rsRecord, target));
            if (error != null) return error;

            card.RsRecord        = rsRecord;
            card.RsInstalledFile = rsRecord.InstalledAs;
        }

        if (on) _gameNameService.RsAsiGames.Add(key);
        else    _gameNameService.RsAsiGames.Remove(key);
        CrashReporter.Log($"[MainViewModel.SetRsAsiMode] {key} = {(on ? "On" : "Off")}");
        SaveNameMappings();
        return null;
    }

    /// <summary>
    /// ReShade's DLL name once ASI mode is turned off: the same choice a fresh install makes
    /// (user DLL override, manifest name, or the name for the game's graphics API), moved aside
    /// to ReShade64.dll when OptiScaler already uses that name.
    /// </summary>
    internal string ResolveRsDllNameForAsiOff(GameCardViewModel card)
    {
        var userRs = card.DllOverrideEnabled
            ? GetDllOverride(card.GameName)?.ReShadeFileName
            : null;
        var name = (!string.IsNullOrWhiteSpace(userRs)
                ? userRs
                : (!_manifestDllOverrideOptOuts.Contains(card.GameName)
                    && GetManifestDllNames(card.GameName)?.ReShade is { Length: > 0 } mRs
                    ? mRs
                    : ResolveAutoReShadeFilename(card.DetectedApis)))
            ?? AuxInstallService.RsNormalName;
        if (string.IsNullOrWhiteSpace(name)) name = AuxInstallService.RsNormalName;

        var osRecord = _auxInstaller.FindRecord(card.GameName, card.InstallPath, OptiScalerService.AddonType);
        if (osRecord != null && string.Equals(osRecord.InstalledAs, name, StringComparison.OrdinalIgnoreCase))
            name = OptiScalerService.ReShadeCoexistName;
        return name;
    }

    /// <summary>
    /// Renames the installed ReShade to <paramref name="target"/> and updates its record.
    /// A game file already at the target (e.g. the game's own dxgi.dll) is backed up as
    /// .original, and a backup at the old name is restored. Returns an error message or null.
    /// </summary>
    private string? RenameInstalledReShade(string installPath, AuxInstalledRecord rsRecord, string target)
    {
        var (renamed, error) = AuxInstallService.RenameReShadeDll(rsRecord.GameName, installPath, rsRecord.InstalledAs, target);
        if (renamed)
        {
            rsRecord.InstalledAs = target;
            _auxInstaller.SaveAuxRecord(rsRecord);
        }
        return error;
    }

    /// <summary>ReShade's DLL name in this game when none is picked. Reset also drops a manifest name that is in use.</summary>
    private string DefaultRsDllNameFor(GameCardViewModel card, bool resetting)
    {
        bool manifestDropped = _manifestDllOverrideOptOuts.Contains(card.GameName)
            || (resetting && _manifestDllOverrideGames.Contains(card.GameName));
        return DefaultRsDllName(manifestDropped ? null : GetManifestDllNames(card.GameName)?.ReShade, card.DetectedApis,
            card.Mod?.IsGenericSource == true, File.Exists(Path.Combine(card.InstallPath ?? "", "dgVoodoo.conf")));
    }

    /// <summary>The name a fresh ReShade install picks: the manifest's, else the one for the game's API, and dxgi.dll beside dgVoodoo2.</summary>
    internal static string DefaultRsDllName(string? manifestName, HashSet<GraphicsApiType> detectedApis, bool genericSource, bool hasDgVoodoo)
    {
        var name = !string.IsNullOrEmpty(manifestName) ? manifestName
            : genericSource ? SourceEngineSetup.ReShadeDll
            : DefaultReShadeNameFor(detectedApis) ?? AuxInstallService.RsNormalName;
        // dgVoodoo2 holds d3d9.dll / d3d8.dll
        return hasDgVoodoo && (name.Equals("d3d9.dll", StringComparison.OrdinalIgnoreCase) || name.Equals("d3d8.dll", StringComparison.OrdinalIgnoreCase))
            ? AuxInstallService.RsNormalName : name;
    }
}
