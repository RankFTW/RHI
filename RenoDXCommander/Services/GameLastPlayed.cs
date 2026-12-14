// GameLastPlayed.cs — when each game was last played, for the game list's "Last played" sort (FilterViewModel,
// MainWindow.GameSort.cs). The newest of: RHI's own record (GameJournalStore: launches from RHI, overlay playtime
// minutes) and, for Steam games, Steam's "LastPlayed" in localconfig.vdf (so games started from Steam count too).
// Refresh() reads the files (call off the UI thread); Get() only reads the cached snapshot, so sorting stays cheap.

using RenoDXCommander.Models;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander.Services;

internal static class GameLastPlayed
{
    private static volatile Snapshot _snapshot = new(new(StringComparer.OrdinalIgnoreCase), new());
    private static DateTime _steamFileTime;
    private static Dictionary<int, DateTime> _steamCache = new();
    private static readonly object Gate = new();

    private sealed record Snapshot(Dictionary<string, DateTime> Rhi, Dictionary<int, DateTime> Steam);

    /// <summary>The times have been read at least once.</summary>
    internal static bool IsLoaded { get; private set; }

    /// <summary>Re-reads RHI's records and Steam's localconfig.vdf (only when it changed). Off the UI thread.</summary>
    internal static void Refresh()
    {
        try
        {
            var rhi = GameJournalStore.GetAllLastPlayed();
            Dictionary<int, DateTime> steam;
            lock (Gate)
            {
                var path = SteamPlaytimeService.LocalConfigPath();
                var time = path != null && File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
                if (time != _steamFileTime)
                {
                    _steamCache = time == DateTime.MinValue ? new() : SteamPlaytimeService.ReadAllLastPlayed();
                    _steamFileTime = time;
                }
                steam = _steamCache;
            }
            _snapshot = new Snapshot(rhi, steam);
            IsLoaded = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[GameLastPlayed.Refresh] {ex.Message}");
        }
    }

    /// <summary>The game's last played time (UTC), or null when neither RHI nor Steam has one. Cached data only.</summary>
    internal static DateTime? Get(GameCardViewModel card)
    {
        var snap = _snapshot;
        DateTime? best = snap.Rhi.TryGetValue(GameKey.FromCard(card.GameName, card.Source).ToKey(), out var r) ? r : null;
        if (string.Equals(card.Source, "Steam", StringComparison.OrdinalIgnoreCase)
            && card.DetectedGame?.SteamAppId is int appId && snap.Steam.TryGetValue(appId, out var s)
            && (best == null || s > best))
            best = s;
        return best;
    }
}
