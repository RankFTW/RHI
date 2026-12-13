// GameChangeLog.cs -- what changed in each game: components installed, updated or removed, and updates of the game
// itself. For Spotlight's Recent changes card and RHI.Cli. RHI looks at every game once a minute (MainWindow.GameChanges.cs)
// and notes what's different from last time, so it doesn't matter how something changed.
// Saved in %LocalAppData%\RHI\game_changes.json. Thread-safe.

using System.Text.Json;

namespace RenoDXCommander.Services;

/// <summary>One change. <c>What</c> = the component's name, or <see cref="GameChangeLog.Game"/>. No From = installed, no To = removed.</summary>
public sealed record GameChange(DateTime At, string What, string? From, string? To);

internal static class GameChangeLog
{
    /// <summary>The game itself (its build).</summary>
    internal const string Game = "Game";
    /// <summary>An installed component whose version isn't known.</summary>
    internal const string Unknown = "";
    private const int MaxPerGame = 100;

    internal sealed class Entry
    {
        public Dictionary<string, string> Now { get; set; } = new(StringComparer.Ordinal);
        public List<GameChange> Log { get; set; } = new();
    }

    private sealed class Data
    {
        public Dictionary<string, Entry> Games { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private static readonly object Gate = new();
    private static Data? _data;
    /// <summary>Seen missing at the last look, not noted yet: a component can be gone for a moment while it's replaced.</summary>
    private static readonly HashSet<(string Game, string What)> Missing = new();

    private static string FilePath => RhiPaths.Combine("game_changes.json");

    private static Data? Load()
    {
        if (_data != null) return _data;
        var loaded = SafeJsonFile.Read<Data>(FilePath, out var status);
        if (status == SafeJsonFile.LoadStatus.Unreadable) return null;
        var data = loaded ?? new Data();
        data.Games = new(data.Games ?? new(), StringComparer.OrdinalIgnoreCase);
        return _data = data;
    }

    /// <summary>
    /// What one look at a game found. <c>Managed</c> = what RHI installs, by name, with its version; one that's
    /// not in it is gone. <c>Files</c> = only their version counts (DLSS files, the game's build): they can be found late.
    /// </summary>
    internal sealed record Look(string Key, Dictionary<string, string> Managed, Dictionary<string, string> Files);

    /// <summary>Notes what's different from the last look, and saves. Returns the games that changed.</summary>
    internal static List<string> Update(IReadOnlyList<Look> looks)
    {
        var changed = new List<string>();
        lock (Gate)
        {
            if (Load() is not { } data) return changed;
            bool save = false;
            foreach (var look in looks)
            {
                bool first = !data.Games.TryGetValue(look.Key, out var entry);
                if (first) data.Games[look.Key] = entry = new Entry();
                var found = Compare(entry!, look, first, DateTime.UtcNow, what => Missing.Add((look.Key, what)), what => Missing.Remove((look.Key, what)), out bool different);
                save |= different || first;
                if (found.Count == 0) continue;
                entry!.Log.AddRange(found);
                if (entry.Log.Count > MaxPerGame) entry.Log.RemoveRange(0, entry.Log.Count - MaxPerGame);
                changed.Add(look.Key);
                CrashReporter.Log($"[GameChangeLog.Update] {look.Key}: {string.Join(", ", found.Select(c => $"{c.What} {c.From ?? "-"} → {c.To ?? "-"}"))}");
            }
            if (save) SafeJsonFile.Write(FilePath, data, "GameChangeLog.Update");
        }
        return changed;
    }

    /// <summary>
    /// The changes between a game's entry and a look at it; the entry is brought up to date. The first look only
    /// remembers. <paramref name="markMissing"/> returns true the first time something is missing (then it waits for
    /// the next look); <paramref name="clearMissing"/> forgets that.
    /// </summary>
    internal static List<GameChange> Compare(Entry entry, Look look, bool first, DateTime now, Func<string, bool> markMissing, Func<string, bool> clearMissing, out bool different)
    {
        var changes = new List<GameChange>();
        different = false;
        foreach (var (what, version) in look.Managed.Concat(look.Files))
        {
            bool file = look.Files.ContainsKey(what);
            clearMissing(what);
            bool had = entry.Now.TryGetValue(what, out var before);
            if (had && (before == version || version == Unknown)) continue;
            different = true;
            entry.Now[what] = version;
            if (first) continue;
            if (!had) { if (!file) changes.Add(new(now, what, null, version)); }
            else if (before != Unknown) changes.Add(new(now, what, before, version));
        }
        foreach (var what in entry.Now.Keys.Where(k => !look.Managed.ContainsKey(k) && !look.Files.ContainsKey(k)).ToList())
        {
            if (IsFile(what) || markMissing(what)) continue;
            clearMissing(what);
            different = true;
            changes.Add(new(now, what, entry.Now[what], null));
            entry.Now.Remove(what);
        }
        return changes;
    }

    /// <summary>What's found by reading files: not seeing it doesn't mean it was removed.</summary>
    internal static readonly string[] FileNames = { Game, "DLSS Super Resolution", "DLSS Ray Reconstruction", "DLSS Frame Generation", "DLSS Neural Rendering", "Streamline" };
    private static bool IsFile(string what) => FileNames.Contains(what);

    /// <summary>A game's changes, newest first.</summary>
    internal static List<GameChange> Get(string key)
    {
        lock (Gate) return Load()?.Games.GetValueOrDefault(key)?.Log.AsEnumerable().Reverse().ToList() ?? new();
    }

    /// <summary>Moves entries from "oldName|Store" keys to "newName|Store".</summary>
    internal static void MigrateGameRename(string oldName, string newName)
    {
        lock (Gate)
        {
            if (Load() is not { } data) return;
            var keys = data.Games.Keys.Where(k => k.StartsWith(oldName + "|", StringComparison.OrdinalIgnoreCase)).ToList();
            if (keys.Count == 0) return;
            foreach (var k in keys)
            {
                data.Games.Remove(k, out var value);
                data.Games[newName + k[oldName.Length..]] = value!;
            }
            SafeJsonFile.Write(FilePath, data, "GameChangeLog.MigrateGameRename");
        }
    }

    /// <summary>The version is lower: the first number that differs is smaller. False when they can't be compared.</summary>
    internal static bool IsOlder(string version, string than)
    {
        static List<long> Numbers(string text) =>
            System.Text.RegularExpressions.Regex.Matches(text, @"\d{1,18}").Select(m => long.Parse(m.Value, System.Globalization.CultureInfo.InvariantCulture)).ToList();
        var (a, b) = (Numbers(version), Numbers(than));
        for (int i = 0; i < Math.Min(a.Count, b.Count); i++)
            if (a[i] != b[i]) return a[i] < b[i];
        return false;
    }

    // ── The game's own build ──────────────────────────────────────────────────

    /// <summary>Which build of the game is installed, from its store's files, or null. Reads files: off the UI thread.</summary>
    internal static string? ReadBuild(string installPath, int? steamAppId, string? epicAppName)
    {
        try
        {
            if (string.IsNullOrEmpty(installPath) || !Directory.Exists(installPath)) return null;
            // Steam: steamapps\common\<game> → steamapps\appmanifest_<id>.acf
            int at = installPath.Replace('/', '\\').IndexOf(@"\steamapps\common\", StringComparison.OrdinalIgnoreCase);
            if (at >= 0 && steamAppId is int id)
            {
                var acf = Path.Combine(installPath[..at], "steamapps", $"appmanifest_{id}.acf");
                return File.Exists(acf) ? ParseSteamBuild(File.ReadAllText(acf)) : null;
            }
            if (epicAppName is { Length: > 0 })
            {
                var items = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Epic\EpicGamesLauncher\Data\Manifests");
                foreach (var file in Directory.Exists(items) ? Directory.EnumerateFiles(items, "*.item") : Array.Empty<string>())
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(file));
                    if (doc.RootElement.TryGetProperty("AppName", out var name) && name.GetString() == epicAppName)
                        return doc.RootElement.TryGetProperty("AppVersionString", out var v) ? Tidy(v.GetString()) : null;
                }
                return Tidy(GameDetectionService.ReadEpicV2Version(epicAppName)); // the new launcher
            }
            // GOG: goggame-<id>.id; Xbox: the package's manifest. Both can be in a folder above the exe's.
            for (var dir = new DirectoryInfo(installPath); dir is { Parent: not null }; dir = dir.Parent)
            {
                foreach (var gog in dir.EnumerateFiles("goggame-*.i*").Where(f => f.Extension.ToLowerInvariant() is ".id" or ".info"))
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(gog.FullName));
                    if (doc.RootElement.TryGetProperty("buildId", out var build)) return Tidy(build.ToString());
                }
                foreach (var name in new[] { "appxmanifest.xml", "MicrosoftGame.config" })
                    if (Path.Combine(dir.FullName, name) is var xml && File.Exists(xml) && ParseXboxVersion(File.ReadAllText(xml)) is { } version)
                        return version;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or ArgumentException or System.Security.SecurityException)
        {
            CrashReporter.Log($"[GameChangeLog.ReadBuild] {installPath}: {ex.Message}");
        }
        return null;
    }

    internal static string? ParseSteamBuild(string acf) =>
        System.Text.RegularExpressions.Regex.Match(acf, "\"buildid\"\\s+\"(\\d+)\"", System.Text.RegularExpressions.RegexOptions.IgnoreCase) is { Success: true } m && m.Groups[1].Value != "0"
            ? m.Groups[1].Value : null;

    internal static string? ParseXboxVersion(string xml) =>
        System.Text.RegularExpressions.Regex.Match(xml, "<Identity\\b[^>]*\\bVersion\\s*=\\s*\"([0-9.]+)\"") is { Success: true } m ? m.Groups[1].Value : null;

    private static string? Tidy(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim() is { Length: > 60 } t ? t[..60] : text.Trim();
}
