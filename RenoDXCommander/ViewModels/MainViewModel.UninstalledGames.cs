// MainViewModel.UninstalledGames.cs -- a game uninstalled from RHI's game menu (MainWindow.UninstallGame.cs): what RHI
// remembers about its installs, and its card. Unlike "Remove from RHI" it doesn't go on the Removed games list, so the
// game shows up again when it's installed again. Per-game settings, notes, playtime and collections stay for that too.

using RenoDXCommander.Models;
using RenoDXCommander.Services;

namespace RenoDXCommander.ViewModels;

public partial class MainViewModel
{
    /// <summary>The folder the store installed the game in: not a folder the user picked, nor the exe's sub-folder.</summary>
    internal string StoreFolderOf(GameCardViewModel card)
    {
        var folder = card.DetectedGame?.InstallPath is { Length: > 0 } detected ? detected : card.InstallPath ?? "";
        if (_folderOverrides.TryGetValue(GameKey.FromCard(card.GameName, card.Source).ToKey(), out var stored)
            && stored.IndexOf('|') is var bar and >= 0 && stored[(bar + 1)..] is { Length: > 0 } original)
            folder = original;
        return GameUninstallService.StoreRoot(folder, card.Source ?? "");
    }

    /// <summary>Install records of the game that the component uninstalls left (file already gone, or in use). Files aren't touched.</summary>
    internal void ForgetInstallRecords(GameCardViewModel card)
    {
        var path = card.InstallPath ?? "";
        if (path.Length == 0) return;
        bool Mine(string name, string folder) => name.Equals(card.GameName, StringComparison.OrdinalIgnoreCase) && GameUninstallService.SameFolder(folder, path);

        int dropped = 0;
        foreach (var r in _installer.LoadAll().Where(r => Mine(r.GameName, r.InstallPath))) { _installer.RemoveRecord(r); dropped++; }
        foreach (var r in _auxInstaller.LoadAll().Where(r => Mine(r.GameName, r.InstallPath))) { _auxInstaller.RemoveRecord(r); dropped++; }
        foreach (var r in LumaService.GetAllRecords().Where(r => Mine(r.GameName, r.InstallPath))) { _lumaService.RemoveLumaRecord(r.GameName, r.InstallPath); dropped++; }
        if (dropped > 0) _crashReporter.Log($"[MainViewModel.ForgetInstallRecords] '{card.GameName}': dropped {dropped} record(s)");
    }

    /// <summary>
    /// Takes an uninstalled game out of the list. Returns the game next to it when it was the one shown, for the window to
    /// select: emptying the list's selection clears SelectedGame, so it can't be set from here.
    /// </summary>
    internal GameCardViewModel? RemoveUninstalledGame(GameCardViewModel card)
    {
        var key = GameKey.FromCard(card.GameName, card.Source).ToKey();
        _crashReporter.Log($"[MainViewModel.RemoveUninstalledGame] {key}");

        GameCardViewModel? next = null;
        if (ReferenceEquals(SelectedGame, card))
        {
            var shown = DisplayedGames;
            int i = shown.IndexOf(card);
            if (i >= 0) next = i + 1 < shown.Count ? shown[i + 1] : i > 0 ? shown[i - 1] : null;
        }

        // Installed again, the game may go somewhere else; the undo list of a tuned game is worthless now
        _folderOverrides.Remove(key);
        _gameNameService.TunePresets.ClearGame(key);
        if (card.IsManuallyAdded)
            _manualGames.RemoveAll(g => g.Name.Equals(card.GameName, StringComparison.OrdinalIgnoreCase));
        _allCards = _allCards.Where(c => !ReferenceEquals(c, card)).ToList();

        SaveNameMappings();
        SaveLibrary();
        _filterViewModel.SetAllCards(_allCards);
        _filterViewModel.ApplyFilter();
        _filterViewModel.UpdateCounts();
        return next;
    }
}
