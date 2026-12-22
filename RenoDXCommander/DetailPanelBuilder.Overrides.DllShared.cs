// DetailPanelBuilder.Overrides.DllShared.cs — Display Commander and OptiScaler DLL names (they were also in Game Overrides until 2.9.6.3)
// and the Display Commander / OptiScaler ⚙s (the ReShade one is in DetailPanelBuilder.Overrides.RsShared.cs).
// The three names exclude each other: a component can't take a name another one uses.

using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public partial class DetailPanelBuilder
{
    private static (string[] Items, string Selected) NameChoices(IEnumerable<string> names, string? current)
    {
        const string sentinel = DllOverrideService.PlaceholderName;
        var items = names.Prepend(sentinel).ToList();
        if (string.IsNullOrEmpty(current)) return (items.ToArray(), sentinel);
        var match = items.FirstOrDefault(n => n.Equals(current, StringComparison.OrdinalIgnoreCase));
        if (match == null) { items.Add(current); match = current; }
        return (items.ToArray(), match);
    }

    // ── Display Commander ───────────────────────────────────────────────────────

    /// <summary>DC DLL name items ("--------" = default first; ReShade's and OptiScaler's names left out) and the saved name.</summary>
    internal (string[] Items, string Selected) GetDcDllNameChoices(GameCardViewModel card)
    {
        var cfg = _window.ViewModel.GetDllOverride(card.GameName);
        var excluded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrEmpty(cfg?.ReShadeFileName)) excluded.Add(cfg.ReShadeFileName);
        if (!string.IsNullOrEmpty(cfg?.OsFileName)) excluded.Add(cfg.OsFileName);
        return NameChoices(ReservedDllNames.Allowed(card.GameName, DcDllOverrideNames.Where(n => !excluded.Contains(n))), cfg?.DcFileName);
    }

    /// <summary>True when this name is taken by a file that isn't Display Commander's, so picking it asks first.</summary>
    internal static bool DcNamePickNeedsDialog(GameCardViewModel card, string dcName)
    {
        if (dcName == DllOverrideService.PlaceholderName || string.IsNullOrEmpty(card.InstallPath)) return false;
        if (dcName.Equals(card.DcInstalledFile, StringComparison.OrdinalIgnoreCase)) return false;
        return File.Exists(Path.Combine(ModInstallService.GetAddonDeployPath(card.InstallPath), dcName))
            || File.Exists(Path.Combine(card.InstallPath, dcName));
    }

    /// <summary>
    /// Saves a Display Commander DLL name and renames the installed DLL ("--------" = back to the default name).
    /// Asks first when another program's file has that name. False = not changed (ReShade's name, or cancelled).
    /// </summary>
    internal async Task<bool> ApplyDcDllNameAsync(GameCardViewModel card, string capturedName, string dcName)
    {
        var rsName = _window.ViewModel.GetDllOverride(capturedName)?.ReShadeFileName ?? "";

        // -------- = clear DC override, revert DLL to default name
        if (dcName == DllOverrideService.PlaceholderName)
        {
            if (!string.IsNullOrEmpty(card.DcInstalledFile))
            {
                // UpdateDllOverrideNames renames the installed file back to the default name
                _window.ViewModel.UpdateDllOverrideNames(card, rsName, MainViewModel.GetDcFileName(card.Is32Bit));
                card.NotifyAll();
            }
            _window.ViewModel.SetDllOverrideNames(card.GameName, rsName, "");
            if (!_window.ViewModel.HasDllOverride(capturedName))
                card.DllOverrideEnabled = false;
            CrashReporter.Log($"[DetailPanelBuilder] DC DLL name back to default for '{capturedName}'");
            return true;
        }

        if (!string.IsNullOrEmpty(rsName) && dcName.Equals(rsName, StringComparison.OrdinalIgnoreCase)) return false;
        if (ReservedDllNames.IsReserved(card.GameName, dcName))
        {
            CrashReporter.Log($"[DetailPanelBuilder] Blocking DC DLL selection — {ReservedDllNames.Explain(card.GameName, dcName)}");
            return false;
        }
        if (CustomDllService.IsCustomDllFile(card.InstallPath, dcName))
        {
            CrashReporter.Log($"[DetailPanelBuilder] Blocking DC DLL selection '{dcName}' — a custom DLL uses it in '{capturedName}'.");
            return false;
        }

        // Another program's file with that name: ask first
        if (!await _dllOverrideService.CheckDcForeignDllConflictAsync(card, dcName)) return false;

        CrashReporter.Log($"[DetailPanelBuilder] DC DLL name changed → '{dcName}' for '{capturedName}'");
        _window.ViewModel.UpdateDllOverrideNames(card, rsName, dcName);
        card.NotifyAll();
        return true;
    }

    // ── OptiScaler ──────────────────────────────────────────────────────────────

    /// <summary>OptiScaler DLL name items ("--------" = default first; names ReShade or Display Commander use left out) and the saved name.</summary>
    internal (string[] Items, string Selected) GetOsDllNameChoices(GameCardViewModel card)
    {
        var cfg = _window.ViewModel.GetDllOverride(card.GameName);
        var names = _dllOverrideService.GetAvailableOsDllNames(card.GameName, card.Is32Bit,
            rsInstalledAs: !string.IsNullOrEmpty(card.RsInstalledFile) ? card.RsInstalledFile : cfg?.ReShadeFileName,
            dcInstalledAs: !string.IsNullOrEmpty(card.DcInstalledFile) ? card.DcInstalledFile : cfg?.DcFileName);
        return NameChoices(ReservedDllNames.Allowed(card.GameName, names), cfg?.OsFileName);
    }

    /// <summary>
    /// Saves an OptiScaler DLL name and renames the installed DLL ("--------" = back to the default name).
    /// The game's own file at the new name is backed up and comes back when OptiScaler leaves that name.
    /// False = not changed, with the reason in <paramref name="error"/> (another component has the name, or the DLL is in use).
    /// </summary>
    internal bool ApplyOsDllName(GameCardViewModel card, string capturedName, string osName, out string error)
    {
        error = "";
        // -------- = clear OS override, revert DLL to default name
        if (osName == DllOverrideService.PlaceholderName)
        {
            if (_window.ViewModel.RenameInstalledOptiScaler(card, OptiScalerService.GetDefaultDllName(card.GraphicsApi)) is { } revertError)
            {
                error = revertError;
                return false;
            }
            _dllOverrideService.SetOsDllOverride(capturedName, "");
            if (!_window.ViewModel.HasDllOverride(capturedName))
                card.DllOverrideEnabled = false;
            CrashReporter.Log($"[DetailPanelBuilder] OptiScaler DLL name back to default for '{capturedName}'");
            return true;
        }

        // Use the card directly (not a re-lookup by name) to avoid a multi-store card mismatch
        var cfg = _window.ViewModel.GetDllOverride(capturedName);
        var effectiveRsName = !string.IsNullOrEmpty(card.RsInstalledFile) ? card.RsInstalledFile : cfg?.ReShadeFileName;
        var effectiveDcName = !string.IsNullOrEmpty(card.DcInstalledFile) ? card.DcInstalledFile : cfg?.DcFileName;
        if ((!string.IsNullOrEmpty(effectiveRsName) && osName.Equals(effectiveRsName, StringComparison.OrdinalIgnoreCase))
         || (!string.IsNullOrEmpty(effectiveDcName) && osName.Equals(effectiveDcName, StringComparison.OrdinalIgnoreCase)))
        {
            CrashReporter.Log($"[DetailPanelBuilder] Blocking OS DLL selection '{osName}' — collides with RS/DC name for '{capturedName}'.");
            error = L("That name is used by ReShade or Display Commander in this game.");
            return false;
        }
        if (ReservedDllNames.IsReserved(card.GameName, osName))
        {
            error = ReservedDllNames.Explain(card.GameName, osName);
            CrashReporter.Log($"[DetailPanelBuilder] Blocking OS DLL selection — {error}");
            return false;
        }
        if (CustomDllService.IsCustomDllFile(card.InstallPath, osName))
        {
            CrashReporter.Log($"[DetailPanelBuilder] Blocking OS DLL selection '{osName}' — a custom DLL uses it in '{capturedName}'.");
            error = L("{0} is used by {1} in this game. Remove {1} first.", osName, CustomDllService.OwnersInFolder(card.InstallPath)[osName]);
            return false;
        }

        // An installed OptiScaler is renamed first: when that fails, the setting stays as it was
        if (_window.ViewModel.RenameInstalledOptiScaler(card, osName) is { } renameError)
        {
            error = renameError;
            return false;
        }

        _dllOverrideService.SetOsDllOverride(capturedName, osName);
        // Mark the card as having a user DLL override so the background scan's
        // ApplyManifestDllRenames doesn't re-apply a manifest rename over this.
        card.DllOverrideEnabled = true;
        return true;
    }
}
