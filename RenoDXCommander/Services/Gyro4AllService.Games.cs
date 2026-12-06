// Gyro4AllService.Games.cs -- Gyro4All's own games list (docs/GAMES.md): each game's status, engine, bitness and
// "What to know" note, shown in the Gyro4All row. Fetched from GitHub raw (not the API), cached a day.
// Tables: "| Game | Status | Engine | Arch | What to know |" (supported) and the to-be-tested ones further down.
using System.Text.RegularExpressions;

namespace RenoDXCommander.Services;

/// <summary>A game's row in Gyro4All's games list (cells as plain text, emoji marks removed).</summary>
public sealed record Gyro4AllGameEntry(string Name, string Status, string Engine, string Arch, string Notes);

public partial class Gyro4AllService
{
    private const string GamesRawUrl = "https://raw.githubusercontent.com/gfgerard/Gyro4All/main/docs/GAMES.md";
    private static readonly TimeSpan GamesMaxAge = TimeSpan.FromDays(1);
    private List<Gyro4AllGameEntry>? _games;
    private static string GamesCache => Path.Combine(StagingRoot, "games.md");

    /// <summary>Loads the list (cache, refreshed when older than a day). Never throws; empty when unavailable.</summary>
    public async Task<IReadOnlyList<Gyro4AllGameEntry>> GetGamesListAsync()
    {
        if (_games != null) return _games;
        string? text = null;
        try
        {
            bool fresh = File.Exists(GamesCache) && DateTime.UtcNow - File.GetLastWriteTimeUtc(GamesCache) < GamesMaxAge;
            if (!fresh)
            {
                try
                {
                    text = await _http.GetStringAsync(GamesRawUrl).ConfigureAwait(false);
                    Directory.CreateDirectory(StagingRoot);
                    await File.WriteAllTextAsync(GamesCache, text).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
                {
                    CrashReporter.Log($"[Gyro4AllService.GetGamesListAsync] Fetch failed — {ex.Message}");
                }
            }
            if (text == null && File.Exists(GamesCache)) text = await File.ReadAllTextAsync(GamesCache).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[Gyro4AllService.GetGamesListAsync] {ex.Message}");
        }
        var list = text == null ? new List<Gyro4AllGameEntry>() : ParseGamesList(text);
        if (text != null) _games = list; // a failed first load is retried next time
        return list;
    }

    /// <summary>The list's entry for a game: exact (normalised) name, else the longest entry that starts the game's
    /// name when everything after it is edition words ("Control Ultimate Edition" = Control). Anything else after
    /// it is another game: never Control for "Control Resonant", Alan Wake for Alan Wake 2 or Alan Wake Remastered.</summary>
    public static Gyro4AllGameEntry? FindGame(IReadOnlyList<Gyro4AllGameEntry> list, string gameName)
    {
        var key = BfiPresenterService.NormalizeName(gameName);
        if (key.Length == 0) return null;
        var exact = list.FirstOrDefault(e => BfiPresenterService.NormalizeName(e.Name) == key);
        if (exact != null) return exact;
        return list
            .Select(e => (e, n: BfiPresenterService.NormalizeName(e.Name)))
            .Where(x => x.n.Length >= 4 && key.StartsWith(x.n + " ", StringComparison.Ordinal)
                        && OnlyEditionWords(key[(x.n.Length + 1)..]))
            .OrderByDescending(x => x.n.Length)
            .Select(x => x.e)
            .FirstOrDefault();
    }

    // Words store names add for the same game. Not "remastered" / "remake" / numbers: those are other games in the list.
    private static readonly HashSet<string> EditionWords = new(StringComparer.Ordinal)
    {
        "edition", "ultimate", "definitive", "complete", "deluxe", "gold", "premium", "standard", "digital",
        "enhanced", "special", "collectors", "anniversary", "goty", "game", "of", "the", "year", "directors", "cut",
        "pc", "steam", "epic", "gog", "windows", "launcher",
    };

    private static bool OnlyEditionWords(string rest)
    {
        var words = rest.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words.Length > 0 && words.All(EditionWords.Contains);
    }

    internal static List<Gyro4AllGameEntry> ParseGamesList(string markdown)
    {
        var list = new List<Gyro4AllGameEntry>();
        string[]? header = null;
        foreach (var raw in markdown.Split('\n'))
        {
            var line = raw.Trim();
            if (!line.StartsWith('|')) { header = null; continue; }
            var cells = line.Trim('|').Split('|').Select(c => c.Trim()).ToArray();
            if (cells.All(c => c.Trim('-', ':', ' ').Length == 0)) continue; // | --- | --- |
            if (header == null) { header = cells; continue; }
            if (!header[0].Equals("Game", StringComparison.OrdinalIgnoreCase)) continue;
            string Cell(string name)
            {
                int i = Array.FindIndex(header, h => h.Equals(name, StringComparison.OrdinalIgnoreCase));
                return i >= 0 && i < cells.Length ? Clean(cells[i]) : "";
            }
            var game = Clean(cells[0]);
            if (game.Length == 0) continue;
            list.Add(new Gyro4AllGameEntry(game, Cell("Status"), Cell("Engine"), Cell("Arch"), Cell("What to know")));
        }
        return list;
    }

    /// <summary>Markdown cell → plain text: links to their text, no bold / code marks, no emoji marks (✅ ⚠️ ❌).</summary>
    private static string Clean(string cell)
    {
        var s = Regex.Replace(cell, @"\[([^\]]*)\]\([^)]*\)", "$1");
        s = s.Replace("**", "").Replace("`", "").Replace("<br/>", " ").Replace("<br>", " ").Replace("\\", "");
        s = Regex.Replace(s, @"[☀-➿️]|\uD83C[\uDF00-\uDFFF]|\uD83D[\uDC00-\uDEFF]|\uD83E[\uDD00-\uDFFF]", "");
        return Regex.Replace(s, @"\s+", " ").Trim();
    }
}
