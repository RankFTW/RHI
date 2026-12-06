// MainViewModel.ReShadeIniOverrides.cs — finds the manifest's "reshadeIniOverrides" entry for the game
// installed in a folder, for AuxInstallService.ApplyReShadeIniOverridesToGame (runs after every reshade.ini
// template write, often off the UI thread).
using RenoDXCommander.Models;
using RenoDXCommander.Services;

namespace RenoDXCommander.ViewModels;

public partial class MainViewModel
{
    /// <summary>Section → key → value for the game whose install folder is <paramref name="gameDir"/>, or null.</summary>
    internal Dictionary<string, Dictionary<string, string>>? ReShadeIniOverridesFor(string gameDir)
    {
        var all = (_manifest ?? AuxInstallService.GlobalManifest)?.ReshadeIniOverrides;
        if (all == null || all.Count == 0 || string.IsNullOrEmpty(gameDir)) return null;

        var dir = NormDir(gameDir);
        // List<T>.ToArray copies without an enumerator, so a change on the UI thread can't throw here
        foreach (var card in _allCards.ToArray())
        {
            if (string.IsNullOrEmpty(card?.InstallPath)) continue;
            if (!NormDir(card.InstallPath).Equals(dir, StringComparison.OrdinalIgnoreCase)) continue;
            if (all.TryGetValue(card.GameName, out var entry) && entry is { Count: > 0 })
                return entry;
        }
        return null;
    }
}
