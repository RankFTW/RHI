using RenoDXCommander.Models;
using RenoDXCommander.Services;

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
}
