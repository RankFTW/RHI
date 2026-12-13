// ControlCommands.GameInfo.cs -- results of game-notes and game-info (MainWindow.Control.GameInfo.cs).

using System.Globalization;
using System.Text.Json.Nodes;

namespace RenoDXCommander.Services;

public static partial class ControlCommands
{
    private const int SessionsSent = 50;

    private static string Utc(DateTime time) => DateTime.SpecifyKind(time, DateTimeKind.Utc).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
    private static JsonArray JsonList(IEnumerable<JsonNode?> items) => new(items.ToArray());

    internal static JsonObject NotesJson(string game, string store, string notes) => new() { ["game"] = game, ["store"] = store, ["notes"] = notes };

    /// <summary>Minutes per local day for the last 30 days (days without play are left out), and the last sessions, newest first.</summary>
    internal static JsonObject ActivityJson(string game, string store, IReadOnlyList<PlaySession> sessions, int totalMinutes, DateTime? lastPlayed, DateOnly today, TimeZoneInfo zone)
    {
        var first = today.AddDays(-29);
        var days = PlaySessionStore.PerDay(sessions, first, 30, zone);
        if (sessions.Count > 0 && (lastPlayed == null || sessions[^1].End > lastPlayed)) lastPlayed = sessions[^1].End;
        return new()
        {
            ["game"] = game,
            ["store"] = store,
            ["lastPlayed"] = lastPlayed is { } last ? Utc(last) : null,
            ["totalMinutes"] = totalMinutes,
            ["last30DaysMinutes"] = days.Sum() / 60,
            ["days"] = JsonList(days.Select((seconds, i) => (seconds, i)).Where(d => d.seconds > 0).Select(d => (JsonNode)new JsonObject
            {
                ["date"] = first.AddDays(d.i).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["minutes"] = Math.Max(1, (d.seconds + 30) / 60),
            })),
            ["sessions"] = JsonList(sessions.Reverse().Take(SessionsSent).Select(s => (JsonNode)new JsonObject
            {
                // Steam's entries have a day, but no start
                ["start"] = s.FromSteam ? null : Utc(s.Start),
                ["end"] = Utc(s.End),
                ["minutes"] = Math.Max(1, (s.Seconds + 30) / 60),
                ["source"] = s.FromSteam ? "Steam" : "RHI",
            })),
        };
    }

    internal static JsonObject ChangesJson(string game, string store, IReadOnlyList<GameChange> changes) => new()
    {
        ["game"] = game,
        ["store"] = store,
        ["changes"] = JsonList(changes.Select(c => (JsonNode)new JsonObject
        {
            ["at"] = Utc(c.At),
            ["what"] = c.What,
            ["change"] = c.From == null ? "installed" : c.To == null ? "removed" : "updated",
            ["from"] = string.IsNullOrEmpty(c.From) ? null : c.From,
            ["to"] = string.IsNullOrEmpty(c.To) ? null : c.To,
        })),
    };

    internal static JsonObject NewsJson(string game, string store, int appId, IReadOnlyList<SteamNews> news) => new()
    {
        ["game"] = game,
        ["store"] = store,
        ["steamAppId"] = appId,
        ["news"] = JsonList(news.Select(n => (JsonNode)new JsonObject
        {
            ["date"] = Utc(n.Date),
            ["title"] = n.Title,
            ["summary"] = n.Summary,
            ["gameUpdate"] = n.Update,
            ["url"] = n.Url,
        })),
    };

    internal static JsonObject AboutJson(string game, string store, int appId, SteamAbout about) => new()
    {
        ["game"] = game,
        ["store"] = store,
        ["steamAppId"] = appId,
        ["description"] = about.Description,
        ["releaseDate"] = about.ReleaseDate,
        ["developers"] = JsonList(about.Developers.Select(d => (JsonNode)d)),
        ["publishers"] = JsonList(about.Publishers.Select(p => (JsonNode)p)),
        ["genres"] = JsonList(about.Genres.Select(g => (JsonNode)g)),
        ["reviews"] = about.Reviews,
        ["positivePercent"] = about.Reviews > 0 ? 100 * (long)about.Positive / about.Reviews : null,
        ["metacritic"] = about.Metacritic,
        ["website"] = about.Website,
        ["steamPage"] = SteamGameInfoService.StorePage(appId),
    };
}
