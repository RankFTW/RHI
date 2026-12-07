using System.Collections.Concurrent;
using System.IO.Compression;
using System.Text;
using System.Net;
using System.Net.Http.Headers;

namespace RenoDXCommander.Services;

/// <summary>
/// Caches GitHub API ETag values and response bodies to enable conditional requests.
/// When a cached ETag is sent via If-None-Match and the resource hasn't changed,
/// GitHub returns 304 Not Modified which doesn't count against the rate limit.
/// The cache is saved to %LocalAppData%\RHI\github_etag_cache.json so the first requests of
/// each launch are conditional too (previously every launch started empty and spent rate limit
/// re-fetching unchanged release lists). Entries unused for 30 days are dropped on load.
/// </summary>
public class GitHubETagCache
{
    private readonly ConcurrentDictionary<string, (string etag, byte[] gzBody)> _cache = new();

    private static string DefaultCachePath => RhiPaths.Combine("github_etag_cache.json.gz");

    /// <summary>The file this instance loads from and saves to (the app always uses the default).</summary>
    private readonly string _cachePath;

    private static readonly TimeSpan MaxAge = TimeSpan.FromDays(30);
    private static readonly TimeSpan ApiTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Persisted form of one cache entry.</summary>
    public sealed class SavedEntry
    {
        public string ETag { get; set; } = "";
        public string Body { get; set; } = "";
        public DateTime SavedUtc { get; set; }
    }

    // Last-saved time per URL, so old entries can be dropped.
    private readonly ConcurrentDictionary<string, DateTime> _savedUtc = new();

    public GitHubETagCache() : this(DefaultCachePath) { }

    /// <summary>For tests: a cache file of their own, so test runs never read or write the real one.</summary>
    internal GitHubETagCache(string cachePath)
    {
        _cachePath = cachePath;
        // A token saved or removed changes the limit (60 vs 5,000 an hour): check GitHub again
        GitHubTokenHandler.TokenChanged += () => ClearRateLimit("token changed");
        // The file is several MB: read it on a background thread instead of before the window opens.
        // Everything that reads or changes the cache waits for this first (EnsureLoaded).
        _loadTask = Task.Run(Load);
    }

    private readonly Task _loadTask;

    private bool IsGzipPath => _cachePath.EndsWith(".gz", StringComparison.OrdinalIgnoreCase);

    private static byte[] CompressBody(string text)
    {
        using var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.Fastest, leaveOpen: true))
        using (var sw = new StreamWriter(gz, Encoding.UTF8))
            sw.Write(text);
        return ms.ToArray();
    }

    private static string DecompressBody(byte[] gzBytes)
    {
        using var ms = new MemoryStream(gzBytes);
        using var gz = new GZipStream(ms, CompressionMode.Decompress);
        using var sr = new StreamReader(gz, Encoding.UTF8);
        return sr.ReadToEnd();
    }

    private void Load()
    {
        bool migratedLegacy = false;
        try
        {
            Dictionary<string, SavedEntry>? saved = null;
            if (IsGzipPath)
            {
                if (File.Exists(_cachePath))
                {
                    using var fs = File.OpenRead(_cachePath);
                    using var gz = new GZipStream(fs, CompressionMode.Decompress);
                    saved = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, SavedEntry>>(gz);
                }
                else
                {
                    var legacyPath = _cachePath[..^3]; // strip ".gz"
                    if (File.Exists(legacyPath))
                    {
                        saved = SafeJsonFile.Read<Dictionary<string, SavedEntry>>(legacyPath, out _);
                        migratedLegacy = saved != null;
                    }
                }
            }
            else
            {
                saved = SafeJsonFile.Read<Dictionary<string, SavedEntry>>(_cachePath, out _);
            }

            if (saved != null)
            {
                var cutoff = DateTime.UtcNow - MaxAge;
                foreach (var (url, e) in saved)
                {
                    if (e.SavedUtc < cutoff || string.IsNullOrEmpty(e.ETag) || e.Body == null) continue;
                    _cache[url] = (e.ETag, CompressBody(e.Body));
                    _savedUtc[url] = e.SavedUtc;
                }
                CrashReporter.Log($"[GitHubETagCache] Loaded {_cache.Count} saved ETag(s)");
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[GitHubETagCache] Load failed — {ex.GetType().Name}: {ex.Message}");
        }
        // What is on disk now, so a save with nothing new is skipped (unless migrating legacy .json → .json.gz)
        _writtenSignature = migratedLegacy ? 0 : Signature();
        if (migratedLegacy) Persist();
    }

    /// <summary>
    /// Waits for the saved cache to be in memory. Must come before any read or change of the cache, and
    /// before any save: a save made earlier would replace the file with an empty or partial cache.
    /// </summary>
    private void EnsureLoaded() => _loadTask.Wait();

    /// <summary>Order-independent fingerprint of the saved content (URL, ETag, body length).</summary>
    private long Signature()
    {
        long sig = 0;
        unchecked
        {
            foreach (var kv in _cache)
                sig += (long)HashCode.Combine(kv.Key, kv.Value.etag, kv.Value.gzBody?.Length ?? -1) * 1099511628211L + 1;
        }
        return sig;
    }

    private long _writtenSignature;

    // Startup fires many API calls at once; batch their saves into one write 2 s after the last change.
    private System.Threading.Timer? _persistTimer;
    private readonly object _persistLock = new();

    private void Persist()
    {
        lock (_persistLock)
        {
            _persistTimer ??= new System.Threading.Timer(_ => WriteNow(), null, Timeout.Infinite, Timeout.Infinite);
            _persistTimer.Change(TimeSpan.FromSeconds(2), Timeout.InfiniteTimeSpan);
        }
    }

    internal void WriteNow()
    {
        EnsureLoaded();
        // Refresh removes entries and fetches them again; when they come back unchanged the file
        // (several MB) already holds exactly this, so it isn't rewritten.
        var signature = Signature();
        if (signature == Interlocked.Read(ref _writtenSignature)) return;
        var snapshot = _cache.ToArray().ToDictionary(
            kv => kv.Key,
            kv => new SavedEntry
            {
                ETag = kv.Value.etag,
                Body = DecompressBody(kv.Value.gzBody),
                SavedUtc = _savedUtc.TryGetValue(kv.Key, out var t) ? t : DateTime.UtcNow,
            });
        bool wrote;
        if (IsGzipPath)
        {
            wrote = WriteGzipAtomic(_cachePath, snapshot);
            if (wrote)
            {
                // Clean up legacy uncompressed 7+ MB files once migrated
                var legacyPath = _cachePath[..^3];
                try { if (File.Exists(legacyPath)) File.Delete(legacyPath); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { CrashReporter.Log($"[GitHubETagCache.Persist] Legacy cache delete failed — {ex.Message}"); }
                try { if (File.Exists(legacyPath + ".bak")) File.Delete(legacyPath + ".bak"); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { CrashReporter.Log($"[GitHubETagCache.Persist] Legacy .bak delete failed — {ex.Message}"); }
            }
        }
        else
        {
            wrote = SafeJsonFile.Write(_cachePath, snapshot, "GitHubETagCache.Persist");
        }
        if (wrote)
            Interlocked.Exchange(ref _writtenSignature, signature);
    }

    private static bool WriteGzipAtomic(string path, Dictionary<string, SavedEntry> snapshot)
    {
        var tmp = path + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using (var fs = File.Create(tmp))
            using (var gz = new GZipStream(fs, CompressionLevel.Optimal))
                System.Text.Json.JsonSerializer.Serialize(gz, snapshot);
            File.Move(tmp, path, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[GitHubETagCache.WriteGzipAtomic] {ex.Message}");
            try { if (File.Exists(tmp)) File.Delete(tmp); }
            catch (Exception cleanEx) when (cleanEx is IOException or UnauthorizedAccessException) { CrashReporter.Log($"[GitHubETagCache.WriteGzipAtomic] Temp cleanup failed — {cleanEx.Message}"); }
            return false;
        }
    }

    /// <summary>Set when GitHub returns 403 with X-RateLimit-Remaining=0; cleared at the reset time.</summary>
    private volatile bool _rateLimited;
    // UTC ticks when GitHub's limit resets (X-RateLimit-Reset). RHI runs in the tray for days: the flag
    // used to stay on until restart, so every API call returned stale data and update checks skipped GitHub.
    private long _rateLimitResetTicks;
    private static readonly TimeSpan DefaultRateLimitWait = TimeSpan.FromHours(1);

    /// <summary>True while GitHub's API rate limit is used up (until its reset time).</summary>
    public bool IsRateLimited
    {
        get
        {
            if (!_rateLimited) return false;
            if (DateTime.UtcNow.Ticks < Interlocked.Read(ref _rateLimitResetTicks)) return true;
            ClearRateLimit("reset time reached");
            return false;
        }
    }

    private void ClearRateLimit(string why)
    {
        if (!_rateLimited) return;
        _rateLimited = false;
        CrashReporter.Log($"[GitHubETagCache] Rate limit cleared ({why}) — GitHub API calls resume");
    }

    /// <summary>Reset time from X-RateLimit-Reset (Unix seconds), else an hour from now; at most 2 hours ahead.</summary>
    internal static DateTime RateLimitResetUtc(string? resetHeader, DateTime nowUtc)
    {
        if (long.TryParse(resetHeader, out var secs) && secs > 0)
        {
            var reset = DateTimeOffset.FromUnixTimeSeconds(secs).UtcDateTime.AddSeconds(5);
            if (reset > nowUtc && reset - nowUtc <= TimeSpan.FromHours(2)) return reset;
        }
        return nowUtc + DefaultRateLimitWait;
    }

    /// <summary>
    /// Removes the cached ETag and body for <paramref name="url"/> so the next
    /// <see cref="GetWithETagAsync"/> call sends an unconditional GET.
    /// Use when you know the remote content has changed (e.g. on Refresh).
    /// </summary>
    public void Invalidate(string url)
    {
        EnsureLoaded();
        _checkedUtc.TryRemove(url, out _);
        if (_cache.TryRemove(url, out _)) { _savedUtc.TryRemove(url, out _); Persist(); }
    }

    // Several services read the same URL around the same time (e.g. the rhi-repo release list).
    // Calls that overlap share one request, and an answer is reused for FreshFor.
    private readonly ConcurrentDictionary<string, Lazy<Task<string?>>> _inFlight = new();
    private readonly ConcurrentDictionary<string, DateTime> _checkedUtc = new();
    private static readonly TimeSpan FreshFor = TimeSpan.FromSeconds(60);

    private static bool IsApiUrl(string url) =>
        url.StartsWith("https://api.github.com/", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Sends a GET request with ETag caching. If the resource hasn't changed,
    /// returns the cached body without consuming a rate limit point.
    /// </summary>
    public async Task<string?> GetWithETagAsync(HttpClient http, string url, string? userAgent = null)
    {
        if (!_loadTask.IsCompleted) await _loadTask.ConfigureAwait(false);
        if (_checkedUtc.TryGetValue(url, out var checkedAt) && DateTime.UtcNow - checkedAt < FreshFor
            && _cache.TryGetValue(url, out var fresh) && fresh.gzBody != null)
            return DecompressBody(fresh.gzBody);

        var lazy = _inFlight.GetOrAdd(url, u => new Lazy<Task<string?>>(() => FetchAsync(http, u, userAgent)));
        try { return await lazy.Value.ConfigureAwait(false); }
        finally { _inFlight.TryRemove(new KeyValuePair<string, Lazy<Task<string?>>>(url, lazy)); }
    }

    private async Task<string?> FetchAsync(HttpClient http, string url, string? userAgent)
    {
        // ── Rate-limit guard (api.github.com only): return cached body or null ──
        if (IsApiUrl(url) && IsRateLimited)
        {
            if (_cache.TryGetValue(url, out var stale) && stale.gzBody != null)
                return DecompressBody(stale.gzBody);
            CrashReporter.Log($"[GitHubETagCache] Rate limited — skipping {TruncateUrl(url)}");
            return null;
        }

        // Build request
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("RHI", "1.0"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        // Ask for gzip (release lists are ~10x smaller). Only here: the shared client must not decompress
        // automatically, because several size checks rely on Content-Length.
        request.Headers.AcceptEncoding.Add(new StringWithQualityHeaderValue("gzip"));

        // The GitHub token (if any) is attached by GitHubTokenHandler for GitHub hosts only.

        if (userAgent != null)
        {
            request.Headers.UserAgent.Clear();
            request.Headers.UserAgent.ParseAdd(userAgent);
        }

        // Add cached ETag if we have one
        if (_cache.TryGetValue(url, out var cached))
            request.Headers.IfNoneMatch.Add(ParseETag(cached.etag));

        // API responses are small: give up after 30 s instead of the shared client's 10-minute
        // download timeout, so one stuck call can't hold up startup checks.
        using var timeout = new CancellationTokenSource(ApiTimeout);
        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            CrashReporter.Log($"[GitHubETagCache] Timed out after {ApiTimeout.TotalSeconds:F0}s for {TruncateUrl(url)}");
            return cached.gzBody != null ? DecompressBody(cached.gzBody) : null; // stale body if we have one, else null
        }
        using var _ = response;

        if (response.StatusCode == HttpStatusCode.NotModified && cached.gzBody != null)
        {
            CrashReporter.Log($"[GitHubETagCache] 304 Not Modified for {TruncateUrl(url)}");
            _checkedUtc[url] = DateTime.UtcNow;
            return DecompressBody(cached.gzBody);
        }

        if (!response.IsSuccessStatusCode)
        {
            // 404 / 410: the thing is gone (e.g. a deleted release). Never answer with the saved copy:
            // after the only rhi-beta release was deleted, RHI kept offering it every hour and the
            // download 404'd. Drop the entry so the caller sees "nothing there".
            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
            {
                if (_cache.TryRemove(url, out var _removedEntry))
                {
                    _savedUtc.TryRemove(url, out var _removedSaved);
                    _checkedUtc.TryRemove(url, out var _removedChecked);
                    Persist();
                    CrashReporter.Log($"[GitHubETagCache] {(int)response.StatusCode} for {TruncateUrl(url)} — removed its saved copy (no longer exists)");
                }
                return null;
            }

            // Detect rate limiting: only set session-wide flag when GitHub explicitly reports
            // remaining=0, not on every 403. A transient 403 (auth scope, IP block, etc.)
            // should not kill all API calls for the rest of the session.
            if (response.StatusCode == HttpStatusCode.Forbidden)
            {
                var remaining = response.Headers.TryGetValues("X-RateLimit-Remaining", out var vals)
                    ? vals.FirstOrDefault() : null;
                bool actuallyRateLimited = remaining == "0";
                var hasAuthHeader = GitHubTokenHandler.WillAuthorize(request.RequestUri);

                if (actuallyRateLimited && !_rateLimited && IsApiUrl(url))
                {
                    var resetHeader = response.Headers.TryGetValues("X-RateLimit-Reset", out var rv) ? rv.FirstOrDefault() : null;
                    var resetUtc = RateLimitResetUtc(resetHeader, DateTime.UtcNow);
                    Interlocked.Exchange(ref _rateLimitResetTicks, resetUtc.Ticks);
                    _rateLimited = true;
                    CrashReporter.Log($"[GitHubETagCache] GitHub API rate limited (X-RateLimit-Remaining=0) for {TruncateUrl(url)} — authenticated={hasAuthHeader}, until {resetUtc.ToLocalTime():HH:mm:ss}");
                }
                else if (!actuallyRateLimited)
                {
                    CrashReporter.Log($"[GitHubETagCache] 403 Forbidden for {TruncateUrl(url)} (not rate limited, remaining={remaining ?? "unknown"}, authenticated={hasAuthHeader}) — skipping this URL only");
                }
            }

            // If we have a cached body (e.g. from a previous successful request) and the
            // server returned an error (403 rate-limited, 5xx, etc.), return the stale
            // cached body rather than null. This avoids unnecessary fallback requests and
            // keeps the app working with slightly stale data.
            if (cached.gzBody != null)
            {
                CrashReporter.Log($"[GitHubETagCache] {response.StatusCode} for {TruncateUrl(url)} — returning cached body");
                return DecompressBody(cached.gzBody);
            }
            return null; // Let caller handle the error
        }

        var body = await ReadBodyAsync(response, timeout.Token).ConfigureAwait(false);

        // Cache the ETag and body for next time
        // Kept whole, W/ included: GitHub marks compressed answers' ETags weak, and the next request must send it back as is
        var etag = response.Headers.ETag?.ToString();
        if (etag != null)
        {
            _cache[url] = (etag, CompressBody(body));
            _savedUtc[url] = DateTime.UtcNow;
            _checkedUtc[url] = DateTime.UtcNow;
            Persist();
        }

        return body;
    }

    /// <summary>A saved ETag back into a header value: whole tags (<c>W/"…"</c> or <c>"…"</c>) as saved, older entries (bare quoted tag) as strong.</summary>
    internal static EntityTagHeaderValue ParseETag(string saved)
        => EntityTagHeaderValue.TryParse(saved, out var tag) ? tag : new EntityTagHeaderValue(saved);

    /// <summary>The answer as text, decompressing it when GitHub sent it gzipped.</summary>
    internal static async Task<string> ReadBodyAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (!response.Content.Headers.ContentEncoding.Contains("gzip", StringComparer.OrdinalIgnoreCase))
            return await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        await using var raw = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var gz = new GZipStream(raw, CompressionMode.Decompress);
        using var reader = new StreamReader(gz, Encoding.UTF8);
        return await reader.ReadToEndAsync(ct).ConfigureAwait(false);
    }

    private static string TruncateUrl(string url) => url.Length > 80 ? url[..80] + "..." : url;
}
