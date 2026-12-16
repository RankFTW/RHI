// OpenXblService.cs -- Xbox achievements from OpenXBL (xbl.io), with the user's own free API key.
// The Xbox app stopped filling its local achievement cache (AsyncCache.db) when it became a web client
// (Nov 2026), so newer games show nothing there. With a key, RHI asks OpenXBL instead:
//   GET /v2/account                       checks the key (gamertag shown in Settings)
//   GET /v2/player/titleHistory           title ids of the games the player has played (PFN / name match)
//   GET /v2/achievements/title/{titleId}  the player's achievements for one game
// Header "X-Authorization: <key>", sent to api.xbl.io only. The key lives in
// %LocalAppData%\RHI\openxbl_api.txt (never settings.json); OpenXBL's terms say keys are personal, so
// every user enters their own. Free keys allow 150 requests an hour, so answers are cached on disk
// (title history 1 h, achievements 5 min) and a 429 pauses requests until the limit resets.
// Response shapes aren't documented by OpenXBL: they're Microsoft's titlehub / achievements v2 replies,
// parsed defensively; anything unexpected is logged and means "no achievements".

using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;

namespace RenoDXCommander.Services;

internal static class OpenXblService
{
    internal const string ApiKeyPage = "https://xbl.io/";
    private const string Host = "https://api.xbl.io";

    internal enum Status { Ok, NoKey, BadKey, NotFound, Offline, RateLimited, Error }

    private static readonly string KeyPath = RhiPaths.Combine("openxbl_api.txt");
    private static readonly string AccountPath = RhiPaths.Combine("openxbl_account.txt");
    private static readonly string CacheDir = RhiPaths.Combine("openxbl");

    private static readonly TimeSpan TitlesMaxAge = TimeSpan.FromHours(1);
    private static readonly TimeSpan TitlesRetryAge = TimeSpan.FromMinutes(5);   // refetch sooner when a game is missing
    private static readonly TimeSpan AchievementsMaxAge = TimeSpan.FromMinutes(5);

    private static readonly object Lock = new();
    private static string? _key;
    private static DateTime _keyStamp = DateTime.MinValue;
    private static string _prefix = "/v2";            // what api.xbl.io answers (its docs also show /api/v2, which is 404)
    private static DateTime _pausedUntil = DateTime.MinValue;

    // ── API key ───────────────────────────────────────────────────────────────

    /// <summary>The saved API key, or null. Re-read when the file changes.</summary>
    internal static string? ApiKey
    {
        get
        {
            lock (Lock)
            {
                try
                {
                    if (!File.Exists(KeyPath)) { _key = null; _keyStamp = DateTime.MinValue; return null; }
                    var stamp = File.GetLastWriteTimeUtc(KeyPath);
                    if (stamp != _keyStamp)
                    {
                        var k = File.ReadAllText(KeyPath).Trim();
                        _key = k.Length > 0 ? k : null;
                        _keyStamp = stamp;
                    }
                    return _key;
                }
                catch (IOException ex) { CrashReporter.Log($"[OpenXblService.ApiKey] {ex.Message}"); }
                catch (UnauthorizedAccessException ex) { CrashReporter.Log($"[OpenXblService.ApiKey] {ex.Message}"); }
                return null;
            }
        }
    }

    internal static bool HasKey => ApiKey != null;

    /// <summary>The gamertag saved with the key, or null.</summary>
    internal static string? Gamertag
    {
        get
        {
            try { return File.Exists(AccountPath) ? File.ReadAllText(AccountPath).Trim() is { Length: > 0 } g ? g : null : null; }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }
    }

    /// <summary>Saves the key (already validated) and its gamertag. Returns an error message, or null.</summary>
    internal static string? SaveKey(string key, string? gamertag)
    {
        try
        {
            Directory.CreateDirectory(RhiPaths.DataDir);
            File.WriteAllText(KeyPath, key.Trim());
            if (!string.IsNullOrWhiteSpace(gamertag)) File.WriteAllText(AccountPath, gamertag.Trim());
            else if (File.Exists(AccountPath)) File.Delete(AccountPath);
            ClearCache();
            lock (Lock) _keyStamp = DateTime.MinValue;
            CrashReporter.Log("[OpenXblService.SaveKey] API key saved");
            return null;
        }
        catch (IOException ex) { CrashReporter.Log($"[OpenXblService.SaveKey] {ex.Message}"); return ex.Message; }
        catch (UnauthorizedAccessException ex) { CrashReporter.Log($"[OpenXblService.SaveKey] {ex.Message}"); return ex.Message; }
    }

    internal static void ClearKey()
    {
        try
        {
            if (File.Exists(KeyPath)) File.Delete(KeyPath);
            if (File.Exists(AccountPath)) File.Delete(AccountPath);
            ClearCache();
            lock (Lock) { _key = null; _keyStamp = DateTime.MinValue; }
            CrashReporter.Log("[OpenXblService.ClearKey] API key removed");
        }
        catch (IOException ex) { CrashReporter.Log($"[OpenXblService.ClearKey] {ex.Message}"); }
        catch (UnauthorizedAccessException ex) { CrashReporter.Log($"[OpenXblService.ClearKey] {ex.Message}"); }
    }

    /// <summary>The cached answers belong to the old key's account.</summary>
    private static void ClearCache()
    {
        try { if (Directory.Exists(CacheDir)) Directory.Delete(CacheDir, recursive: true); }
        catch (IOException ex) { CrashReporter.Log($"[OpenXblService.ClearCache] {ex.Message}"); }
        catch (UnauthorizedAccessException ex) { CrashReporter.Log($"[OpenXblService.ClearCache] {ex.Message}"); }
    }

    /// <summary>Checks a key with one request (the account). Returns the status and, when Ok, the gamertag.</summary>
    internal static async Task<(Status Status, string? Gamertag)> ValidateKeyAsync(string key, CancellationToken ct)
    {
        var (status, body) = await GetAsync(key, "/account", ct).ConfigureAwait(false);
        string? tag = status == Status.Ok ? ParseGamertag(body) : null;
        CrashReporter.Log($"[OpenXblService.ValidateKeyAsync] {status}{(status == Status.Ok && tag == null ? " (no gamertag in the reply)" : "")}");
        return (status, tag);
    }

    // ── Loading ───────────────────────────────────────────────────────────────

    /// <summary>
    /// The player's achievements for the game, found by package family name, else by name, in the
    /// player's title history. Null when there's no key, the game isn't in the history or the request
    /// failed. Network calls: call it off the UI thread.
    /// </summary>
    internal static AchievementSet? Load(string? pfn, string gameName)
    {
        var key = ApiKey;
        if (key == null) return null;
        try
        {
            return LoadAsync(key, pfn, gameName, CancellationToken.None).GetAwaiter().GetResult();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or HttpRequestException)
        {
            CrashReporter.Log($"[OpenXblService.Load] '{gameName}': {ex.GetType().Name}: {ex.Message}");
            return null;
        }
    }

    private static async Task<AchievementSet?> LoadAsync(string key, string? pfn, string gameName, CancellationToken ct)
    {
        var titleId = await FindTitleIdAsync(key, pfn, gameName, ct).ConfigureAwait(false);
        if (titleId == null)
        {
            CrashReporter.Log($"[OpenXblService.Load] '{gameName}' ({pfn ?? "no PFN"}): not in the Xbox title history");
            return null;
        }
        var body = await CachedGetAsync(key, $"/achievements/title/{titleId}", $"ach_{titleId}.json", AchievementsMaxAge, ct).ConfigureAwait(false);
        if (body == null) return null;
        var set = ParseAchievements(titleId, body, out var shape);
        CrashReporter.Log(set == null
            ? $"[OpenXblService.Load] '{gameName}' title {titleId}: no achievements ({shape})"
            : $"[OpenXblService.Load] '{gameName}' title {titleId}: {set.Unlocked}/{set.Total} unlocked ({shape})");
        return set;
    }

    private static async Task<string?> FindTitleIdAsync(string key, string? pfn, string gameName, CancellationToken ct)
    {
        var body = await CachedGetAsync(key, "/player/titleHistory", "titles.json", TitlesMaxAge, ct).ConfigureAwait(false);
        var id = body == null ? null : MatchTitle(ParseTitles(body), pfn, gameName);
        if (id != null) return id;
        // A game played since the history was fetched: fetch again, but not more often than every few minutes
        var age = CacheAge("titles.json");
        if (body == null || age < TitlesRetryAge) return null;
        body = await CachedGetAsync(key, "/player/titleHistory", "titles.json", TimeSpan.Zero, ct).ConfigureAwait(false);
        return body == null ? null : MatchTitle(ParseTitles(body), pfn, gameName);
    }

    // ── HTTP and cache ────────────────────────────────────────────────────────

    private static TimeSpan CacheAge(string file)
    {
        var path = Path.Combine(CacheDir, file);
        return File.Exists(path) ? DateTime.UtcNow - File.GetLastWriteTimeUtc(path) : TimeSpan.MaxValue;
    }

    /// <summary>The cached reply while it's younger than maxAge; else fetched and cached. A stale copy is used when the fetch fails.</summary>
    private static async Task<string?> CachedGetAsync(string key, string path, string file, TimeSpan maxAge, CancellationToken ct)
    {
        var cachePath = Path.Combine(CacheDir, file);
        string? cached = null;
        if (File.Exists(cachePath))
        {
            cached = await File.ReadAllTextAsync(cachePath, ct).ConfigureAwait(false);
            if (maxAge > TimeSpan.Zero && CacheAge(file) < maxAge) return cached;
        }
        var (status, body) = await GetAsync(key, path, ct).ConfigureAwait(false);
        if (status != Status.Ok || body == null) return cached;
        Directory.CreateDirectory(CacheDir);
        var tmp = cachePath + ".tmp";
        await File.WriteAllTextAsync(tmp, body, ct).ConfigureAwait(false);
        File.Move(tmp, cachePath, overwrite: true);
        return body;
    }

    private static async Task<(Status, string?)> GetAsync(string key, string path, CancellationToken ct)
    {
        if (DateTime.UtcNow < _pausedUntil) return (Status.RateLimited, null);
        var (status, body, code) = await SendAsync(key, _prefix + path, ct).ConfigureAwait(false);
        if (code == HttpStatusCode.NotFound)
        {
            // The other path style; keep whichever works
            var other = _prefix == "/v2" ? "/api/v2" : "/v2";
            var (s2, b2, c2) = await SendAsync(key, other + path, ct).ConfigureAwait(false);
            if (c2 != HttpStatusCode.NotFound)
            {
                CrashReporter.Log($"[OpenXblService.GetAsync] Using {other} paths");
                _prefix = other;
                return (s2, b2);
            }
        }
        return (status, body);
    }

    private static async Task<(Status, string?, HttpStatusCode?)> SendAsync(string key, string path, CancellationToken ct)
    {
        string logPath = path.Split('?')[0];
        try
        {
            var http = App.Services.GetRequiredService<HttpClient>();
            using var req = new HttpRequestMessage(HttpMethod.Get, Host + path);
            req.Headers.TryAddWithoutValidation("X-Authorization", key);
            req.Headers.TryAddWithoutValidation("Accept", "application/json");
            req.Headers.TryAddWithoutValidation("Accept-Language", "en-US");
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(20));
            using var resp = await http.SendAsync(req, cts.Token).ConfigureAwait(false);
            if (resp.Headers.TryGetValues("X-RateLimit-Remaining", out var left))
            {
                var l = left.FirstOrDefault();
                if (int.TryParse(l, out var n) && n < 20) CrashReporter.Log($"[OpenXblService] {n} requests left this hour");
            }
            if ((int)resp.StatusCode == 429)
            {
                _pausedUntil = DateTime.UtcNow + RetryAfter(resp);
                CrashReporter.Log($"[OpenXblService.SendAsync] Rate limited: paused until {_pausedUntil:HH:mm} UTC");
                return (Status.RateLimited, null, resp.StatusCode);
            }
            if (resp.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                CrashReporter.Log($"[OpenXblService.SendAsync] {(int)resp.StatusCode} for {logPath}: key rejected");
                return (Status.BadKey, null, resp.StatusCode);
            }
            if (resp.StatusCode == HttpStatusCode.NotFound) return (Status.NotFound, null, resp.StatusCode);
            var body = await resp.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                CrashReporter.Log($"[OpenXblService.SendAsync] {(int)resp.StatusCode} for {logPath}");
                return (Status.Error, null, resp.StatusCode);
            }
            var t = body.TrimStart();
            if (!t.StartsWith('{') && !t.StartsWith('['))
            {
                CrashReporter.Log($"[OpenXblService.SendAsync] {logPath}: reply isn't JSON");
                return (Status.Error, null, resp.StatusCode);
            }
            return (Status.Ok, body, resp.StatusCode);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            CrashReporter.Log($"[OpenXblService.SendAsync] Timed out: {logPath}");
            return (Status.Offline, null, null);
        }
        catch (OperationCanceledException) { return (Status.Error, null, null); }
        catch (HttpRequestException ex)
        {
            CrashReporter.Log($"[OpenXblService.SendAsync] {logPath}: {ex.Message}");
            return (Status.Offline, null, null);
        }
    }

    private static TimeSpan RetryAfter(HttpResponseMessage resp)
    {
        if (resp.Headers.RetryAfter?.Delta is { } d && d > TimeSpan.Zero) return d < TimeSpan.FromHours(1) ? d : TimeSpan.FromHours(1);
        if (resp.Headers.TryGetValues("X-RateLimit-Reset", out var reset)
            && long.TryParse(reset.FirstOrDefault(), out var r) && r > 0)
        {
            // Either seconds to wait or a Unix time
            var wait = r > 1_000_000_000 ? DateTimeOffset.FromUnixTimeSeconds(r).UtcDateTime - DateTime.UtcNow : TimeSpan.FromSeconds(r);
            if (wait > TimeSpan.Zero && wait <= TimeSpan.FromHours(1)) return wait;
        }
        return TimeSpan.FromMinutes(15);
    }

    // ── Parsing (pure, unit tested) ───────────────────────────────────────────

    internal sealed record Title(string TitleId, string Name, string? Pfn);

    /// <summary>The gamertag in an /account reply (profileUsers[0].settings, id "Gamertag").</summary>
    internal static string? ParseGamertag(string? json)
    {
        if (json == null) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Object)
                root = content;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("profileUsers", out var users) || users.ValueKind != JsonValueKind.Array)
                return null;
            foreach (var u in users.EnumerateArray())
            {
                if (u.ValueKind != JsonValueKind.Object || !u.TryGetProperty("settings", out var s) || s.ValueKind != JsonValueKind.Array) continue;
                string? tag = null, modern = null;
                foreach (var e in s.EnumerateArray())
                {
                    if (e.ValueKind != JsonValueKind.Object) continue;
                    var id = Str(e, "id");
                    if (string.Equals(id, "Gamertag", StringComparison.OrdinalIgnoreCase)) tag = Str(e, "value");
                    else if (string.Equals(id, "ModernGamertag", StringComparison.OrdinalIgnoreCase)) modern = Str(e, "value");
                }
                var best = modern ?? tag;
                if (!string.IsNullOrWhiteSpace(best)) return best.Trim();
            }
        }
        catch (JsonException) { }
        return null;
    }

    /// <summary>Titles in a titleHistory reply ({titles:[{titleId, name, pfn}]}, possibly under "content").</summary>
    internal static List<Title> ParseTitles(string json)
    {
        var list = new List<Title>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Object)
                root = content;
            JsonElement titles;
            if (root.ValueKind == JsonValueKind.Array) titles = root;
            else if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("titles", out titles) || titles.ValueKind != JsonValueKind.Array)
                return list;
            foreach (var t in titles.EnumerateArray())
            {
                if (t.ValueKind != JsonValueKind.Object) continue;
                var id = IdString(t, "titleId");
                var name = Str(t, "name");
                if (id == null || string.IsNullOrWhiteSpace(name)) continue;
                list.Add(new Title(id, name.Trim(), Str(t, "pfn")));
            }
        }
        catch (JsonException ex) { CrashReporter.Log($"[OpenXblService.ParseTitles] {ex.Message}"); }
        return list;
    }

    /// <summary>The game's title id: package family name first, then the name (letters and digits only).</summary>
    internal static string? MatchTitle(IReadOnlyList<Title> titles, string? pfn, string gameName)
    {
        if (!string.IsNullOrWhiteSpace(pfn))
            foreach (var t in titles)
                if (string.Equals(t.Pfn, pfn, StringComparison.OrdinalIgnoreCase)) return t.TitleId;
        var want = XboxAchievementService.NormaliseName(gameName);
        if (want.Length == 0) return null;
        foreach (var t in titles)
            if (XboxAchievementService.NormaliseName(t.Name) == want) return t.TitleId;
        return null;
    }

    /// <summary>
    /// Builds the list from an achievements reply (Microsoft's achievements v2: {achievements:[…]}).
    /// Null when there are none or it's unreadable; <paramref name="shape"/> describes the reply for the log.
    /// </summary>
    internal static AchievementSet? ParseAchievements(string titleId, string json, out string shape)
    {
        shape = "unreadable";
        if (!IsTitleId(titleId)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Object)
                root = content;
            JsonElement arr;
            if (root.ValueKind == JsonValueKind.Array) arr = root;
            else if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("achievements", out arr) || arr.ValueKind != JsonValueKind.Array)
            {
                shape = root.ValueKind == JsonValueKind.Object
                    ? "keys: " + string.Join(",", root.EnumerateObject().Select(p => p.Name).Take(12))
                    : root.ValueKind.ToString();
                return null;
            }

            var unlocked = new List<(Achievement A, int Order)>();
            var locked = new List<(Achievement A, int Order)>();
            int order = 0;
            foreach (var e in arr.EnumerateArray())
            {
                if (e.ValueKind != JsonValueKind.Object) continue;
                order++;
                var id = IdString(e, "id") ?? order.ToString(CultureInfo.InvariantCulture);
                var name = Str(e, "name");
                if (string.IsNullOrWhiteSpace(name)) continue;
                bool isUnlocked = string.Equals(Str(e, "progressState"), "Achieved", StringComparison.OrdinalIgnoreCase);
                bool secret = e.TryGetProperty("isSecret", out var sv) && sv.ValueKind == JsonValueKind.True;
                var desc = isUnlocked
                    ? Str(e, "description") ?? Str(e, "lockedDescription")
                    : Str(e, "lockedDescription") ?? Str(e, "description");

                DateTime? when = null;
                int? progress = null;
                if (e.TryGetProperty("progression", out var pr) && pr.ValueKind == JsonValueKind.Object)
                {
                    if (isUnlocked && Str(pr, "timeUnlocked") is { } ts
                        && DateTime.TryParse(ts, CultureInfo.InvariantCulture,
                            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var t)
                        && t.Year >= 2000)
                        when = t;
                    if (!isUnlocked && pr.TryGetProperty("requirements", out var reqs) && reqs.ValueKind == JsonValueKind.Array)
                        progress = Progress(reqs);
                }

                double? percent = null;
                if (e.TryGetProperty("rarity", out var r) && r.ValueKind == JsonValueKind.Object
                    && r.TryGetProperty("currentPercentage", out var rp) && Number(rp) is double pv)
                    percent = Math.Clamp(pv, 0, 100);

                int? score = null;
                if (e.TryGetProperty("rewards", out var rw) && rw.ValueKind == JsonValueKind.Array)
                    foreach (var w in rw.EnumerateArray())
                        if (w.ValueKind == JsonValueKind.Object
                            && string.Equals(Str(w, "type"), "Gamerscore", StringComparison.OrdinalIgnoreCase)
                            && w.TryGetProperty("value", out var wv) && Number(wv) is double gs && gs >= 0)
                        { score = (int)gs; break; }

                string? icon = null;
                if (e.TryGetProperty("mediaAssets", out var ma) && ma.ValueKind == JsonValueKind.Array)
                    foreach (var m in ma.EnumerateArray())
                    {
                        if (m.ValueKind != JsonValueKind.Object) continue;
                        var url = Str(m, "url");
                        if (url != null && url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) url = "https://" + url[7..];
                        if (XboxAchievementService.IconUrl(url) is { } ok) { icon = ok; break; }
                    }

                var a = new Achievement(id, name.Trim(), (desc ?? "").Trim(), secret, isUnlocked, when, icon, null)
                {
                    Percent = percent,
                    Gamerscore = score,
                    ProgressPercent = progress,
                };
                (isUnlocked ? unlocked : locked).Add((a, order));
            }
            int total = unlocked.Count + locked.Count;
            shape = $"{total} in reply";
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("pagingInfo", out var pi) && pi.ValueKind == JsonValueKind.Object
                && pi.TryGetProperty("totalRecords", out var tr) && Number(tr) is double trv && (int)trv != total)
                shape += $", {(int)trv} in total";
            if (total == 0) return null;
            var items = unlocked
                .OrderByDescending(x => x.A.UnlockedUtc ?? DateTime.MinValue).ThenBy(x => x.Order)
                .Concat(locked.OrderBy(x => x.Order))
                .Select(x => x.A).ToList();
            return new AchievementSet(AchievementStore.Xbox, titleId, items) { FromAccount = true };
        }
        catch (JsonException ex)
        {
            shape = "unreadable: " + ex.Message;
            return null;
        }
    }

    /// <summary>Progress of a locked achievement from its requirements (current / target), 1-99 or null.</summary>
    private static int? Progress(JsonElement reqs)
    {
        double cur = 0, target = 0;
        foreach (var q in reqs.EnumerateArray())
        {
            if (q.ValueKind != JsonValueKind.Object) continue;
            if (q.TryGetProperty("current", out var c) && q.TryGetProperty("target", out var t)
                && Number(c) is double cv && Number(t) is double tv && tv > 0)
            { cur += Math.Min(cv, tv); target += tv; }
        }
        if (target <= 0) return null;
        var pct = Math.Floor(cur * 100 / target);
        return pct >= 1 && pct < 100 ? (int)pct : null;
    }

    private static bool IsTitleId(string id) => id.Length is > 0 and <= 12 && id.All(char.IsAsciiDigit);

    /// <summary>A digits-only id given as a string or a number.</summary>
    private static string? IdString(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v)) return null;
        var s = v.ValueKind switch
        {
            JsonValueKind.String => v.GetString(),
            JsonValueKind.Number when v.TryGetInt64(out var n) && n >= 0 => n.ToString(CultureInfo.InvariantCulture),
            _ => null,
        };
        return s != null && IsTitleId(s) ? s : null;
    }

    /// <summary>A number given as a number or a numeric string ("10").</summary>
    private static double? Number(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.Number when v.TryGetDouble(out var d) => d,
        JsonValueKind.String when double.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) => d,
        _ => null,
    };

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
