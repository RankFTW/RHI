// MainViewModel.HdrBridge.cs — HDR Bridge per-game records and updates (the add-on in each game that has it).

using Microsoft.Extensions.DependencyInjection;
using RenoDXCommander.Models;
using RenoDXCommander.Services;

namespace RenoDXCommander.ViewModels;

public partial class MainViewModel
{
    public string? GetHdrBridgeInstalledAs(string gameName, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (_gameNameService.HdrBridgeInstalledAs.TryGetValue(key, out var v) && !string.IsNullOrEmpty(v)) return v;
        return null;
    }

    public void SetHdrBridgeInstalledAs(string gameName, string? relPath, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (!string.IsNullOrEmpty(relPath)) _gameNameService.HdrBridgeInstalledAs[key] = relPath;
        else _gameNameService.HdrBridgeInstalledAs.Remove(key);
        SaveNameMappings();
    }

    /// <summary>
    /// Brings HDR Bridge up to the latest release where RHI installed it (compared with the staged file, so games that
    /// were running last time are caught up). Does nothing (no network) when no game has it; the copy is only replaced
    /// with Automatic updates for components on. Background thread.
    /// </summary>
    internal async Task UpdateHdrBridgeInstallsAsync()
    {
        var installs = _allCards.ToList()
            .Where(c => !c.IsHidden && !string.IsNullOrEmpty(c.InstallPath))
            .Select(c => (Card: c, As: GetHdrBridgeInstalledAs(c.GameName, c.Source ?? "")))
            .Where(x => x.As != null && HdrBridgeService.IsInstalledIn(x.Card.InstallPath, x.As))
            .ToList();
        if (installs.Count == 0) return;

        var svc = App.Services.GetRequiredService<HdrBridgeService>();
        try
        {
            if (!await svc.CheckForUpdateAsync().ConfigureAwait(false)) return;
            if (await svc.EnsureStagingAsync().ConfigureAwait(false) && _settingsViewModel.AutoUpdateComponents)
                foreach (var (card, rel) in installs)
                    if (!card.IsRunning && svc.NeedsUpdate(card.InstallPath, rel!))
                        svc.Update(card.InstallPath, rel!);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HttpRequestException or TaskCanceledException)
        {
            _crashReporter.Log($"[MainViewModel.UpdateHdrBridgeInstalls] {ex.Message}");
        }
    }
}
