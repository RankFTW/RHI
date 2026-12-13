// PlaySessionStore.cs -- when each game was played, for Spotlight's Play activity card and RHI.Cli.
// RHI adds a minute to the game in front while it runs (MainWindow.Overlay.cs, PlaytimeTick). For Steam games
// played while RHI wasn't running, the growth of Steam's own total since RHI last looked becomes one entry, on the
// day Steam says the game was last played. Saved in %LocalAppData%\RHI\play_sessions.json. Thread-safe.

using System.Text.Json.Serialization;

namespace RenoDXCommander.Services;

/// <summary>One time a game was played. Times are UTC.</summary>
public sealed class PlaySession
{
    public DateTime Start { get; set; }
    public DateTime End { get; set; }
    /// <summary>Time the game was in front; less than End - Start after a break.</summary>
    public long Seconds { get; set; }
    /// <summary>Only for entries made from Steam's total: when RHI had last looked at it, or earlier (no RHI session since then = not counted by RHI). The clock times aren't known then.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? SteamSince { get; set; }

    [JsonIgnore] public bool FromSteam => SteamSince != null;
}

internal static class PlaySessionStore
{
    /// <summary>A shorter break doesn't start a new session.</summary>
    internal static readonly TimeSpan Break = TimeSpan.FromMinutes(15);
    private const int MaxPerGame = 1500;
    /// <summary>Steam's total counts the launcher and loading too: a smaller difference isn't a session.</summary>
    internal const int SteamLeastMinutes = 5;

    internal sealed class Data
    {
        /// <summary>By "GameName|Store".</summary>
        public Dictionary<string, List<PlaySession>> Games { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>From Steam's totals, by AppID.</summary>
        public Dictionary<int, List<PlaySession>> Steam { get; set; } = new();
        public Dictionary<int, int> SteamMinutes { get; set; } = new();
        public DateTime? SteamCheckedUtc { get; set; }
    }

    private static readonly object Gate = new();
    private static Data? _data;
    private static bool _dirty;

    private static string FilePath => RhiPaths.Combine("play_sessions.json");

    private static Data Load()
    {
        if (_data != null) return _data;
        var loaded = SafeJsonFile.Read<Data>(FilePath, out var status);
        if (status == SafeJsonFile.LoadStatus.Unreadable) return new Data(); // asked again next time; SafeJsonFile blocks saves
        var data = loaded ?? new Data();
        data.Games = new(data.Games ?? new(), StringComparer.OrdinalIgnoreCase);
        data.Steam ??= new();
        data.SteamMinutes ??= new();
        return _data = data;
    }

    internal static void Save()
    {
        lock (Gate)
        {
            if (_dirty && _data != null && SafeJsonFile.Write(FilePath, _data, "PlaySessionStore.Save")) _dirty = false;
        }
    }

    /// <summary>The game was in front for <paramref name="time"/> until now (saved later by <see cref="Save"/>).</summary>
    internal static void Add(string key, TimeSpan time)
    {
        lock (Gate)
        {
            var games = Load().Games;
            if (!games.TryGetValue(key, out var list)) games[key] = list = new();
            Extend(list, DateTime.UtcNow, time);
            _dirty = true;
        }
    }

    /// <summary>Adds to the last session, or starts one after a break.</summary>
    internal static void Extend(List<PlaySession> list, DateTime now, TimeSpan time)
    {
        if (list.Count > 0 && list[^1] is var last && now - last.End <= Break && now >= last.End)
        {
            last.End = now;
            last.Seconds += (long)time.TotalSeconds;
            return;
        }
        list.Add(new() { Start = now - time, End = now, Seconds = (long)time.TotalSeconds });
        if (list.Count > MaxPerGame) list.RemoveRange(0, list.Count - MaxPerGame);
    }

    /// <summary>Compares Steam's totals with the last ones seen. Reads files: off the UI thread.</summary>
    internal static void SyncSteam()
    {
        var apps = SteamPlaytimeService.ReadAllApps();
        if (apps.Count == 0) return;
        int added;
        lock (Gate)
        {
            var data = Load();
            if (_data == null) return;
            added = SyncSteam(data, apps, DateTime.UtcNow);
            _dirty = true;
        }
        Save();
        if (added > 0) CrashReporter.Log($"[PlaySessionStore.SyncSteam] {added} session(s) from Steam's totals");
    }

    /// <summary>An app seen for the first time only gets its total remembered. Returns how many sessions were added.</summary>
    internal static int SyncSteam(Data data, IReadOnlyDictionary<int, SteamPlaytimeService.AppTimes> apps, DateTime now)
    {
        int added = 0;
        foreach (var (id, times) in apps)
        {
            bool known = data.SteamMinutes.TryGetValue(id, out var before);
            data.SteamMinutes[id] = times.Minutes;
            // A game that wasn't in Steam's list last time was started since then
            if (!known && data.SteamCheckedUtc == null) continue;
            int grown = times.Minutes - (known ? before : 0);
            if (grown < SteamLeastMinutes || times.LastPlayed is not { } last || data.SteamCheckedUtc is not { } since) continue;
            if (last > now) last = now;
            // Last played before that: an old game that only turned up now (another account, a family library)
            var start = last.AddMinutes(-grown - 5);
            if (!known && last < since.AddMinutes(-grown - 5)) continue;
            if (!data.Steam.TryGetValue(id, out var list)) data.Steam[id] = list = new();
            list.Add(new() { Start = last, End = last, Seconds = grown * 60L, SteamSince = start < since ? start : since }); // Steam can write its totals long after the game was closed
            added++;
        }
        data.SteamCheckedUtc = now;
        return added;
    }

    /// <summary>A game's sessions, oldest first. Steam's entries are left out where RHI was counting itself.</summary>
    internal static List<PlaySession> Get(string key, int? steamAppId)
    {
        lock (Gate)
        {
            var data = Load();
            return Merge(data.Games.GetValueOrDefault(key), steamAppId is int id ? data.Steam.GetValueOrDefault(id) : null);
        }
    }

    internal static List<PlaySession> Merge(IReadOnlyList<PlaySession>? own, IReadOnlyList<PlaySession>? steam)
    {
        static PlaySession Copy(PlaySession s) => new() { Start = s.Start, End = s.End, Seconds = s.Seconds, SteamSince = s.SteamSince };
        own ??= Array.Empty<PlaySession>();
        var list = own.Select(Copy).ToList();
        foreach (var s in steam ?? Array.Empty<PlaySession>())
        {
            // What RHI counted since the last look is part of Steam's growth; the rest was played without RHI
            long counted = own.Where(o => o.End > s.SteamSince && o.Start < s.End + Break).Sum(o => o.Seconds);
            if (counted == 0) list.Add(Copy(s));
        }
        return list.OrderBy(s => s.Start).ToList();
    }

    /// <summary>Seconds per local day, from <paramref name="first"/> on. A session over midnight counts for both days.</summary>
    public static long[] PerDay(IEnumerable<PlaySession> sessions, DateOnly first, int days, TimeZoneInfo zone)
    {
        var result = new long[days];
        void Put(DateTime local, double seconds)
        {
            int i = DateOnly.FromDateTime(local).DayNumber - first.DayNumber;
            if (i >= 0 && i < days) result[i] += (long)Math.Round(seconds);
        }
        foreach (var s in sessions)
        {
            var start = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(s.Start, DateTimeKind.Utc), zone);
            var end = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(s.End, DateTimeKind.Utc), zone);
            double length = (end - start).TotalSeconds;
            if (length <= 0 || start.Date == end.Date) { Put(start, s.Seconds); continue; }
            for (var at = start; at < end;)
            {
                var next = at.Date.AddDays(1) < end ? at.Date.AddDays(1) : end;
                Put(at, s.Seconds * (next - at).TotalSeconds / length);
                at = next;
            }
        }
        return result;
    }

    /// <summary>Moves sessions from "oldName|Store" keys to "newName|Store".</summary>
    internal static void MigrateGameRename(string oldName, string newName)
    {
        lock (Gate)
        {
            var games = Load().Games;
            var keys = games.Keys.Where(k => k.StartsWith(oldName + "|", StringComparison.OrdinalIgnoreCase)).ToList();
            if (keys.Count == 0) return;
            foreach (var k in keys)
            {
                games.Remove(k, out var value);
                games[newName + k[oldName.Length..]] = value!;
            }
            _dirty = true;
        }
        Save();
    }
}
