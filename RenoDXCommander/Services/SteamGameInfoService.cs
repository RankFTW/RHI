// SteamGameInfoService.cs -- a game's news and its store details from Steam's public pages (no key needed), for
// Spotlight's News and About cards and RHI.Cli. Works for a game from any store, as long as the same game is on
// Steam: its AppID comes from what RHI already knows, else from a search by name in Steam's store (remembered).
// Kept in %LocalAppData%\RHI\steam_info: news for an hour, details for a week; older copies are used when Steam can't be reached.

using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using RenoDXCommander.Models;

namespace RenoDXCommander.Services;

/// <summary>One post. <c>Update</c> = its developer marked it as patch notes.</summary>
public sealed record SteamNews(string Title, string Url, DateTime Date, string Summary, string? Image, bool Update);

public sealed record SteamAbout(string Description, string ReleaseDate, IReadOnlyList<string> Developers, IReadOnlyList<string> Publishers,
    IReadOnlyList<string> Genres, int? Metacritic, string? MetacriticUrl, string? Website, int Positive, int Reviews);

public static class SteamGameInfoService
{
    private static readonly TimeSpan NewsFresh = TimeSpan.FromHours(1), AboutFresh = TimeSpan.FromDays(7), UnknownFresh = TimeSpan.FromDays(7);
    private const int NewsCount = 20;

    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Gates = new(); // one request at a time per file
    private static string Folder => RhiPaths.Combine("steam_info");

    // ── Which game it is ──────────────────────────────────────────────────────

    private sealed record FoundId(int Id, DateTime Utc); // Id 0 = not on Steam

    private static readonly object IdsLock = new();
    private static Dictionary<string, FoundId>? _ids;
    private static string IdsPath => Path.Combine(Folder, "ids.json");

    /// <summary>The game's AppID: <paramref name="known"/>, else found by name. Null = it isn't on Steam (or Steam couldn't be asked).</summary>
    public static async Task<int?> FindAppIdAsync(HttpClient http, string name, int? known, CancellationToken ct)
    {
        if (known is > 0) return known;
        var key = TimeToBeatService.Key(name);
        if (key.Length == 0) return null;
        var gate = Gates.GetOrAdd("id " + key, _ => new SemaphoreSlim(1, 1)); // the News and the About card ask together
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try { return await SearchAppIdAsync(http, name, key, ct).ConfigureAwait(false); }
        finally { gate.Release(); }
    }

    private static async Task<int?> SearchAppIdAsync(HttpClient http, string name, string key, CancellationToken ct)
    {
        lock (IdsLock)
        {
            _ids ??= SafeJsonFile.Read<Dictionary<string, FoundId>>(IdsPath, out _) ?? new();
            if (_ids.TryGetValue(key, out var hit) && (hit.Id > 0 || DateTime.UtcNow - hit.Utc < UnknownFresh)) return hit.Id > 0 ? hit.Id : null;
        }
        int found = 0;
        foreach (var term in Names(name))
        {
            var json = await GetAsync(http, $"https://store.steampowered.com/api/storesearch/?term={Uri.EscapeDataString(term)}&l=english&cc=US", ct).ConfigureAwait(false);
            if (json == null) return null; // ask again next time
            if ((found = MatchSearch(json, term)) > 0) break;
        }
        lock (IdsLock)
        {
            _ids![key] = new(found, DateTime.UtcNow);
            Directory.CreateDirectory(Folder);
            SafeJsonFile.Write(IdsPath, _ids, "SteamGameInfoService.FindAppId");
        }
        CrashReporter.Log($"[SteamGameInfoService.FindAppId] '{name}': {(found > 0 ? found : "not on Steam")}");
        return found > 0 ? found : null;
    }

    /// <summary>The name, then without what stores add to it ("- Windows", "Deluxe Edition", "Demo").</summary>
    internal static List<string> Names(string name)
    {
        var plain = StoreNameSuffix.StripPlatform(name) ?? name;
        return new[] { plain, StoreNameSuffix.StripEdition(plain), StoreNameSuffix.StripTrial(plain) }
            .OfType<string>().Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>The AppID of the search result with exactly this name, else 0.</summary>
    internal static int MatchSearch(string json, string name)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array) return 0;
            var key = TimeToBeatService.Key(name);
            foreach (var item in items.EnumerateArray())
                if (item.TryGetProperty("name", out var n) && item.TryGetProperty("id", out var id) && TimeToBeatService.Key(n.GetString() ?? "") == key
                    && (!item.TryGetProperty("type", out var type) || type.GetString() == "app"))
                    return id.GetInt32();
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException) { CrashReporter.Log($"[SteamGameInfoService.MatchSearch] {ex.Message}"); }
        return 0;
    }

    // ── News ──────────────────────────────────────────────────────────────────

    /// <summary>The game's own posts, newest first. Null = Steam couldn't be reached and there's no copy.</summary>
    public static async Task<IReadOnlyList<SteamNews>?> GetNewsAsync(HttpClient http, int appId, CancellationToken ct)
    {
        var json = await CachedAsync(http, $"news_{appId}.json", NewsFresh,
            $"https://api.steampowered.com/ISteamNews/GetNewsForApp/v2/?appid={appId}&count={NewsCount}&maxlength=0&feeds=steam_community_announcements", ct).ConfigureAwait(false);
        return json == null ? null : ParseNews(json);
    }

    internal static List<SteamNews> ParseNews(string json)
    {
        var list = new List<SteamNews>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("appnews", out var news) || !news.TryGetProperty("newsitems", out var items)) return list;
            foreach (var n in items.EnumerateArray())
            {
                var url = Text(n, "url");
                var title = Plain(Text(n, "title"), 200);
                if (title.Length == 0 || !IsSteam(url)) continue;
                var body = Text(n, "contents");
                bool update = n.TryGetProperty("tags", out var tags) && tags.ValueKind == JsonValueKind.Array && tags.EnumerateArray().Any(t => t.GetString() == "patchnotes");
                long date = n.TryGetProperty("date", out var d) && d.TryGetInt64(out var seconds) ? seconds : 0;
                list.Add(new(title, url, DateTimeOffset.FromUnixTimeSeconds(date).UtcDateTime, Plain(body, 260), FirstImage(body), update));
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentOutOfRangeException) { CrashReporter.Log($"[SteamGameInfoService.ParseNews] {ex.Message}"); }
        return list.OrderByDescending(n => n.Date).ToList();
    }

    private static bool IsSteam(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps
        && (u.Host.EndsWith(".steampowered.com", StringComparison.OrdinalIgnoreCase) || u.Host.EndsWith("steamcommunity.com", StringComparison.OrdinalIgnoreCase)
            || u.Host.EndsWith(".akamaihd.net", StringComparison.OrdinalIgnoreCase));

    /// <summary>The post's first picture, when it's on Steam's own server.</summary>
    internal static string? FirstImage(string body)
    {
        var m = Regex.Match(body, @"\{STEAM_CLAN_IMAGE\}/(\d+/[0-9a-f]+\.(?:jpg|jpeg|png))", RegexOptions.IgnoreCase);
        return m.Success ? "https://clan.akamai.steamstatic.com/images/" + m.Groups[1].Value : null;
    }

    /// <summary>Text without Steam's tags, HTML and line breaks, cut at a word.</summary>
    internal static string Plain(string text, int most)
    {
        text = Regex.Replace(text, @"\[(img|previewyoutube|video)\b[^\]]*\].*?\[/\1\]", " ", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        text = Regex.Replace(text, @"\{STEAM_CLAN_IMAGE\}\S*", " ");
        text = Regex.Replace(text, @"\[/?[a-z*][^\]\r\n]{0,400}\]|\[\*\]", " ", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"<[^>]{1,600}>", " ");
        text = Regex.Replace(WebUtility.HtmlDecode(text).Replace("\\[", "["), @"\s+", " ").Trim();
        text = Regex.Replace(text, @" ([.,!?:;])(?=\s|$)", "$1");
        if (text.Length <= most) return text;
        int cut = text.LastIndexOf(' ', most);
        return text[..(cut > most / 2 ? cut : most)].TrimEnd(' ', ',', '.', ':', ';', '-') + "…";
    }

    // ── About ─────────────────────────────────────────────────────────────────

    /// <summary>Store details in RHI's language. Null = not to be had (Steam couldn't be reached, or the page isn't public).</summary>
    public static async Task<SteamAbout?> GetAboutAsync(HttpClient http, int appId, CancellationToken ct)
    {
        var language = SteamLanguage(Localization.Current);
        var details = CachedAsync(http, $"about_{appId}_{language}.json", AboutFresh, $"https://store.steampowered.com/api/appdetails?appids={appId}&l={language}", ct);
        var reviews = CachedAsync(http, $"reviews_{appId}.json", AboutFresh,
            $"https://store.steampowered.com/appreviewhistogram/{appId}?l=english", ct); // what the store page's review graph reads
        return await details.ConfigureAwait(false) is { } json ? ParseAbout(json, await reviews.ConfigureAwait(false)) : null;
    }

    /// <summary>Steam's name for RHI's language.</summary>
    internal static string SteamLanguage(string code) => code.ToLowerInvariant() switch
    {
        "de" => "german", "fr" => "french", "es" => "spanish", "it" => "italian", "ru" => "russian", "pl" => "polish", "pt-br" => "brazilian", "pt" => "portuguese",
        "ja" => "japanese", "ko" => "koreana", "zh-cn" => "schinese", "zh-tw" => "tchinese", "tr" => "turkish", "uk" => "ukrainian", "nl" => "dutch", "cs" => "czech",
        _ => "english",
    };

    internal static SteamAbout? ParseAbout(string json, string? reviews)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
            var app = doc.RootElement.EnumerateObject().FirstOrDefault().Value;
            if (app.ValueKind != JsonValueKind.Object || !app.TryGetProperty("data", out var d)) return null;
            static List<string> Strings(JsonElement from, string name, string? inner = null) =>
                from.TryGetProperty(name, out var a) && a.ValueKind == JsonValueKind.Array
                    ? a.EnumerateArray().Select(x => inner == null ? x.GetString() : Text(x, inner)).Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!).ToList() : new();
            int? score = null;
            string? scoreUrl = null;
            if (d.TryGetProperty("metacritic", out var meta) && meta.TryGetProperty("score", out var sc) && sc.TryGetInt32(out var value))
                (score, scoreUrl) = (value, Web(Text(meta, "url")));
            var (positive, total) = ParseReviews(reviews);
            return new(Plain(Text(d, "short_description"), 600), d.TryGetProperty("release_date", out var release) ? Text(release, "date") : "",
                Strings(d, "developers"), Strings(d, "publishers"), Strings(d, "genres", "description"), score, scoreUrl, Web(Text(d, "website")), positive, total);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            CrashReporter.Log($"[SteamGameInfoService.ParseAbout] {ex.Message}");
            return null;
        }
        static string? Web(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp) ? url : null;
    }

    /// <summary>Positive reviews and all of them, summed over the graph's months. 0, 0 = not known.</summary>
    internal static (int Positive, int Total) ParseReviews(string? json)
    {
        if (json == null) return default;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("results", out var r) || r.ValueKind != JsonValueKind.Object || !r.TryGetProperty("rollups", out var months) || months.ValueKind != JsonValueKind.Array) return default;
            int up = 0, down = 0;
            foreach (var m in months.EnumerateArray())
            {
                if (m.TryGetProperty("recommendations_up", out var u)) up += u.GetInt32();
                if (m.TryGetProperty("recommendations_down", out var d)) down += d.GetInt32();
            }
            return (up, up + down);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            CrashReporter.Log($"[SteamGameInfoService.ParseReviews] {ex.Message}");
            return default;
        }
    }

    private static string Text(JsonElement from, string name) =>
        from.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    // ── Loading ───────────────────────────────────────────────────────────────

    private static async Task<string?> CachedAsync(HttpClient http, string file, TimeSpan fresh, string url, CancellationToken ct)
    {
        var path = Path.Combine(Folder, file);
        var gate = Gates.GetOrAdd(file, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            string? old = null;
            if (File.Exists(path))
            {
                old = await File.ReadAllTextAsync(path, ct).ConfigureAwait(false);
                if (DateTime.UtcNow - File.GetLastWriteTimeUtc(path) < fresh) return old;
            }
            var json = await GetAsync(http, url, ct).ConfigureAwait(false);
            if (json?.TrimStart().StartsWith('{') != true) // Steam sends its home page for an address it doesn't know
            {
                if (json != null) CrashReporter.Log($"[SteamGameInfoService.Cached] {file}: not JSON");
                return old;
            }
            Directory.CreateDirectory(Folder);
            await File.WriteAllTextAsync(path, json, ct).ConfigureAwait(false);
            return json;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[SteamGameInfoService.Cached] {file}: {ex.Message}");
            return null;
        }
        finally { gate.Release(); }
    }

    private static DateTime _waitUntilUtc = DateTime.MinValue; // after Steam said "too many requests"

    private static async Task<string?> GetAsync(HttpClient http, string url, CancellationToken ct)
    {
        if (DateTime.UtcNow < _waitUntilUtc) return null;
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(20));
            using var response = await http.GetAsync(url, limit.Token).ConfigureAwait(false);
            if (response.IsSuccessStatusCode) return await response.Content.ReadAsStringAsync(limit.Token).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.TooManyRequests) _waitUntilUtc = DateTime.UtcNow.AddMinutes(5);
            CrashReporter.Log($"[SteamGameInfoService.Get] HTTP {(int)response.StatusCode} for {url}");
        }
        catch (HttpRequestException ex) { CrashReporter.Log($"[SteamGameInfoService.Get] {ex.Message}"); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { CrashReporter.Log($"[SteamGameInfoService.Get] No answer in time: {url}"); }
        return null;
    }

    /// <summary>Removes copies that haven't been used for a month.</summary>
    internal static void CleanUp()
    {
        try
        {
            if (!Directory.Exists(Folder)) return;
            foreach (var file in Directory.EnumerateFiles(Folder, "*_*.json"))
                if (DateTime.UtcNow - File.GetLastWriteTimeUtc(file) > TimeSpan.FromDays(30)) File.Delete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { CrashReporter.Log($"[SteamGameInfoService.CleanUp] {ex.Message}"); }
    }

    /// <summary>How Steam sums up the reviews.</summary>
    internal static string ReviewWord(int positive, int total)
    {
        double share = total == 0 ? 0 : 100.0 * positive / total;
        return total < 10 ? Localization.L("Few reviews")
            : share >= 95 && total >= 500 ? Localization.L("Overwhelmingly positive")
            : share >= 80 ? Localization.L("Very positive")
            : share >= 70 ? Localization.L("Mostly positive")
            : share >= 40 ? Localization.L("Mixed")
            : Localization.L("Mostly negative");
    }

    internal static string StorePage(int appId) => $"https://store.steampowered.com/app/{appId.ToString(CultureInfo.InvariantCulture)}";
    internal static string NewsPage(int appId) => $"https://store.steampowered.com/news/app/{appId.ToString(CultureInfo.InvariantCulture)}";
}
