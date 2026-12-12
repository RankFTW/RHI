// TimeToBeatService.cs -- how long a game takes, from IGDB (its users' own submissions), for Spotlight's Time to beat
// card and RHI.Cli. One file for everyone, database/time_to_beat.json: collected weekly by a GitHub job
// (tools/time-to-beat, .github/workflows/time-to-beat.yml), downloaded at most once a day and only when it changed.
// Not HowLongToBeat: that site has no API and forbids tools reading it.

using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;

namespace RenoDXCommander.Services;

/// <summary>Average times in minutes (0 = not known), and how many players they come from.</summary>
public sealed record TimeToBeat(string Name, int Main, int Extras, int Complete, int Players, string Slug)
{
    public string? Url => Slug.Length > 0 && Slug.All(c => char.IsAsciiLetterOrDigit(c) || c == '-') ? "https://www.igdb.com/games/" + Slug : null;
}

public static class TimeToBeatService
{
    private const string DataUrl = "https://raw.githubusercontent.com/RankFTW/RHI/main/database/time_to_beat.json";
    private static readonly TimeSpan CheckEvery = TimeSpan.FromHours(24), RetryAfter = TimeSpan.FromMinutes(30);

    /// <summary>The file, looked up by Steam AppID or name.</summary>
    public sealed class Data
    {
        private readonly Dictionary<int, TimeToBeat> _byApp = new();
        private readonly Dictionary<string, (TimeToBeat Times, bool HasApp)> _byName = new(StringComparer.Ordinal);
        public int Count { get; private set; }

        /// <summary>
        /// The times for a game, or null. With an AppID the file doesn't know, a same-named game that is on Steam
        /// under another AppID isn't used: it's a different one (Prey 2006 / 2017).
        /// </summary>
        public TimeToBeat? Find(string name, int? appId)
        {
            if (appId is int id && _byApp.TryGetValue(id, out var byApp)) return byApp;
            foreach (var n in new[] { name, StoreNameSuffix.StripPlatform(name), StoreNameSuffix.StripEdition(StoreNameSuffix.StripPlatform(name) ?? name), StoreNameSuffix.StripTrial(name) })
                if (n != null && Key(n) is { Length: > 0 } key && _byName.TryGetValue(key, out var hit) && (appId is not > 0 || !hit.HasApp))
                    return hit.Times;
            return null;
        }

        public static Data Parse(Stream json)
        {
            var data = new Data();
            using var doc = JsonDocument.Parse(json);
            foreach (var g in doc.RootElement.GetProperty("games").EnumerateArray())
            {
                // [name, main, extras, complete, players, [Steam AppIDs], IGDB page]
                if (g.ValueKind != JsonValueKind.Array || g.GetArrayLength() < 6) continue;
                var times = new TimeToBeat(g[0].GetString() ?? "", g[1].GetInt32(), g[2].GetInt32(), g[3].GetInt32(), g[4].GetInt32(),
                    g.GetArrayLength() > 6 ? g[6].GetString() ?? "" : "");
                if (times is { Main: <= 0, Extras: <= 0, Complete: <= 0 }) continue;
                data.Count++;
                foreach (var app in g[5].EnumerateArray()) data._byApp.TryAdd(app.GetInt32(), times);
                var key = Key(times.Name);
                if (key.Length > 0 && (!data._byName.TryGetValue(key, out var other) || times.Players > other.Times.Players))
                    data._byName[key] = (times, g[5].GetArrayLength() > 0);
            }
            return data;
        }
    }

    /// <summary>Letters and digits only, without accents, so "ABZÛ" and "Abzu™" match.</summary>
    internal static string Key(string name)
    {
        var sb = new StringBuilder(name.Length);
        foreach (var c in name.Normalize(NormalizationForm.FormD))
            if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
        return sb.ToString();
    }

    /// <summary>"38 h", "4.5 h", "45 min": an average, so no more exact than that.</summary>
    public static string Format(int minutes) => minutes < 60
        ? Localization.L("{0} min", minutes)
        : Localization.L("{0} h", minutes < 600
            ? (Math.Round(minutes / 30.0, MidpointRounding.AwayFromZero) / 2).ToString("0.#", CultureInfo.CurrentCulture)
            : Math.Round(minutes / 60.0, MidpointRounding.AwayFromZero).ToString("N0", CultureInfo.CurrentCulture));

    // ── Loading ───────────────────────────────────────────────────────────────

    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static Data? _data;
    private static DateTime _nextCheckUtc = DateTime.MinValue;

    private static string CachePath => RhiPaths.Combine("time_to_beat.json");
    private static string ETagPath => RhiPaths.Combine("time_to_beat.etag");

    /// <summary>The loaded file: the copy on disk straight away, after a look for a newer one when that's due. Null = none yet.</summary>
    public static async Task<Data?> GetAsync(HttpClient http, CancellationToken ct)
    {
        if (_data != null && DateTime.UtcNow < _nextCheckUtc) return _data;
        await Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_data == null) ReadCache();
            if (DateTime.UtcNow < _nextCheckUtc) return _data;
            _nextCheckUtc = DateTime.UtcNow + (await DownloadAsync(http, ct).ConfigureAwait(false) ? CheckEvery : RetryAfter);
            return _data;
        }
        finally { Gate.Release(); }
    }

    private static void ReadCache()
    {
        try
        {
            if (!File.Exists(CachePath)) return;
            using (var file = File.OpenRead(CachePath)) _data = Data.Parse(file);
            // Checked within the last day (the download touches the file): no need to ask again after a restart
            var due = File.GetLastWriteTimeUtc(CachePath) + CheckEvery;
            if (due > _nextCheckUtc && due <= DateTime.UtcNow + CheckEvery) _nextCheckUtc = due;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            CrashReporter.Log($"[TimeToBeatService.ReadCache] {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static async Task<bool> DownloadAsync(HttpClient http, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, DataUrl);
            if (_data != null && File.Exists(ETagPath))
                request.Headers.TryAddWithoutValidation("If-None-Match", (await File.ReadAllTextAsync(ETagPath, ct).ConfigureAwait(false)).Trim());
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(30));
            using var response = await http.SendAsync(request, limit.Token).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotModified)
            {
                File.SetLastWriteTimeUtc(CachePath, DateTime.UtcNow);
                return true;
            }
            if (!response.IsSuccessStatusCode)
            {
                CrashReporter.Log($"[TimeToBeatService.Download] HTTP {(int)response.StatusCode}");
                return false;
            }
            var bytes = await response.Content.ReadAsByteArrayAsync(limit.Token).ConfigureAwait(false);
            var data = Data.Parse(new MemoryStream(bytes));
            _data = data;
            var temp = CachePath + ".tmp";
            await File.WriteAllBytesAsync(temp, bytes, ct).ConfigureAwait(false);
            File.Move(temp, CachePath, overwrite: true);
            if (response.Headers.ETag?.ToString() is { } etag) await File.WriteAllTextAsync(ETagPath, etag, ct).ConfigureAwait(false);
            else File.Delete(ETagPath);
            CrashReporter.Log($"[TimeToBeatService.Download] {data.Count} games");
            return true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException or UnauthorizedAccessException
                                      or JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            CrashReporter.Log($"[TimeToBeatService.Download] {ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }
}
