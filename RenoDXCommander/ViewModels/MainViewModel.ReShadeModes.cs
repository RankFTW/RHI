using RenoDXCommander.Models;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.ViewModels;

/// <summary>What a game's Shaders / Addons mode resolves to (rules in <see cref="ReShadeModes"/>).</summary>
public partial class MainViewModel
{
    /// <summary>The game's own shader packs ("Select": all of them, "Global + Select": the extras), or null.</summary>
    internal List<string>? PerGameShaderPacks(string gameName, string store)
        => _gameNameService.PerGameShaderSelection.TryGetValue(GameKey.From(gameName, store).ToKey(), out var sel)
           || _gameNameService.PerGameShaderSelection.TryGetValue(gameName, out sel) ? sel : null;

    /// <summary>The game's own add-ons ("Select": all of them, "Global + Select": the extras), or null.</summary>
    internal List<string>? PerGameAddons(string gameName, string store)
        => _gameNameService.PerGameAddonSelection.TryGetValue(GameKey.From(gameName, store).ToKey(), out var sel)
           || _gameNameService.PerGameAddonSelection.TryGetValue(gameName, out sel) ? sel : null;

    /// <summary>
    /// Resolves the effective shader pack selection for a game.
    /// Priority chain: per-game Off / Custom / Select / Global + Select, then global Off, custom or packs.
    /// </summary>
    internal IEnumerable<string>? ResolveShaderSelection(string gameName, string? shaderModeOverride, string store = "")
        => ReShadeModes.ResolveShaders(shaderModeOverride, PerGameShaderPacks(gameName, store),
            _settingsViewModel.GlobalShadersOff, _settingsViewModel.UseCustomShaders, _settingsViewModel.SelectedShaderPacks);

    /// <summary>
    /// The add-ons RHI keeps in a game's folder; every add-on sync uses this one. Empty for "Off" and for a ReShade
    /// without add-on support (the startup and Refresh syncs once ignored "Off" and put the global add-ons back).
    /// </summary>
    internal List<string> ResolveAddonSelection(GameCardViewModel card)
        => card.UseNormalReShade ? new()
            : ReShadeModes.ResolveAddons(GetPerGameAddonMode(card.GameName, card.Source ?? ""),
                PerGameAddons(card.GameName, card.Source ?? ""), _settingsViewModel.EnabledGlobalAddons);

    internal static bool IsAtomicHeart(string name) =>
        string.Equals(name, "Atomic Heart", StringComparison.OrdinalIgnoreCase)
        || string.Equals(name, "AtomicHeart", StringComparison.OrdinalIgnoreCase);

    internal Func<Task<bool>>? ConfirmAtomicHeartDlssFix { get; set; }

    // Use the same package, saved extras and deployment as the per-game picker.
    // Never change the global list or re-enable an opt-out during Update All.
    internal Task<string?> EnsureAtomicHeartDlssFixAsync(GameCardViewModel card)
    {
        if (!IsAtomicHeart(card.GameName)) return Task.FromResult<string?>(null);
        return OnUiThreadAsync<string?>(async () =>
        {
            try
            {
                var store = card.Source ?? "";
                if (card.Is32Bit || !card.IsRsInstalled || card.UseNormalReShade ||
                    !GetKeepRsIniUpdated(card.GameName, store) || string.IsNullOrEmpty(card.InstallPath) ||
                    SafeModeService.ShouldSkip(card.InstallPath, "Atomic Heart DLSS Fix"))
                    return null;

                string folder = card.InstallPath;
                string name = card.GameName;
                string? package = await StageDlssFixAsync(_addonPackService, ConfirmAtomicHeartDlssFix);
                if (package == null) return null;
                if (!string.Equals(card.InstallPath, folder, StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(card.GameName, name, StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(card.Source ?? "", store, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Game changed during download");

                var key = GameKey.From(name, store).ToKey();
                _gameNameService.PerGameAddonSelection[key] = DlssFixExtras(PerGameAddons(name, store),
                    _settingsViewModel.EnabledGlobalAddons, package);
                SetPerGameAddonMode(name, ReShadeModes.GlobalSelect, store);
                await DeployAddonsForCardAsync(card);
                if (!await Task.Run(() => DlssFixConfigured(folder)))
                    throw new IOException("DLSS Fix or its ReShade.ini settings are missing");
                _crashReporter.Log($"[AtomicHeart] DLSS Fix configured in '{folder}'");
                return null;
            }
            catch (Exception ex)
            {
                _crashReporter.Log($"[AtomicHeart] DLSS Fix setup failed: {ex.Message}");
                return L("RenoDX installed, but DLSS Fix setup was incomplete. Check ReShade add-ons and the RHI log.");
            }
        });
    }

    internal static async Task<string?> StageDlssFixAsync(IAddonPackService service, Func<Task<bool>>? confirm)
    {
        if (confirm == null || !await confirm()) return null;
        var fix = service.AvailablePacks.FirstOrDefault(a =>
            !a.HideFromPicker && a.SectionId.Equals("renodx-dlssfix", StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException("DLSS Fix is unavailable");
        if (!service.IsDownloaded(fix.PackageName))
            await Task.Run(() => service.DownloadAddonAsync(fix));
        if (!service.IsDownloaded(fix.PackageName)) throw new IOException("DLSS Fix download failed");
        return fix.PackageName;
    }

    internal static List<string> DlssFixExtras(List<string>? own, IEnumerable<string> global, string package)
        => ReShadeModes.Extras(ReShadeModes.Union(own, [package]), global);

    internal static bool DlssFixConfigured(string folder)
    {
        const string file = "renodx-dlssfix.addon64";
        var deployed = new FileInfo(Path.Combine(ModInstallService.GetAddonDeployPath(folder), file));
        if (!deployed.Exists || deployed.Length == 0) return false;
        var ini = AuxInstallService.ParseIni(File.ReadAllLines(Path.Combine(folder, "reshade.ini")));
        return ini.TryGetValue("ADDON", out var addons)
            && addons.TryGetValue("LoadFromDllMain", out var load) && ReShadeEarlyLoad.Contains(load, file)
            && ini.TryGetValue("RENODX-DLSSFIX", out var paths)
            && paths.TryGetValue("DLSSPath", out var dlss) && File.Exists(dlss)
            && paths.TryGetValue("StreamlinePath", out var sl) && File.Exists(sl);
    }
}
