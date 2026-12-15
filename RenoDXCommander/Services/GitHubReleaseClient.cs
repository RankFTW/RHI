using System.Text.Json;

namespace RenoDXCommander.Services;

/// <summary>One file of a GitHub release (an entry of the release's <c>assets</c>).</summary>
/// <param name="Name">The asset's file name, e.g. <c>FrameWarp-2.5.0.zip</c>.</param>
/// <param name="Url">Its <c>browser_download_url</c>.</param>
/// <param name="Size">Its <c>size</c> in bytes, or -1 when GitHub didn't give one.</param>
/// <param name="Digest">Its <c>digest</c> as GitHub gives it (<c>sha256:…</c>), or null (older releases have none).</param>
public sealed record GitHubAsset(string Name, string Url, long Size = -1, string? Digest = null)
{
    /// <summary>The lowercase hex SHA-256 from <see cref="Digest"/>, or null when there is none or it isn't a SHA-256.</summary>
    public string? Sha256 => GitHubReleaseClient.Sha256FromDigest(Digest);
}

/// <summary>One GitHub release, as <c>/releases/latest</c>, <c>/releases/tags/{tag}</c> or an entry of <c>/releases</c> gives it.</summary>
/// <param name="Tag">Its <c>tag_name</c>, or "" when GitHub didn't give one.</param>
/// <param name="Assets">Its assets that have both a name and a download URL, in GitHub's order.</param>
public sealed record GitHubRelease(
    string Tag,
    string? Name,
    string? Body,
    bool Draft,
    bool Prerelease,
    DateTimeOffset? PublishedAt,
    string? ZipballUrl,
    IReadOnlyList<GitHubAsset> Assets)
{
    /// <summary>The first asset that matches, in GitHub's order, or null.</summary>
    public GitHubAsset? FindAsset(Func<GitHubAsset, bool> match) => Assets.FirstOrDefault(match);

    /// <summary>The asset named exactly <paramref name="name"/> (case ignored), or null.</summary>
    public GitHubAsset? AssetNamed(string name) => FindAsset(GitHubReleaseClient.Named(name));

    /// <summary>Name → download URL for every asset (case-insensitive names; a later duplicate wins, as a dictionary fill did before).</summary>
    public Dictionary<string, string> AssetUrlsByName()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in Assets) map[a.Name] = a.Url;
        return map;
    }
}

/// <summary>
/// The one place that reads GitHub releases: fetch through <see cref="GitHubETagCache"/> (conditional requests,
/// rate-limit guard, overlapping calls shared, stale copy on errors, saved copy dropped on 404), then parse into
/// <see cref="GitHubRelease"/>. Callers pass the same API URL they always used, so the ETag cache keys don't change.
/// </summary>
public interface IGitHubReleaseClient
{
    /// <summary>True while GitHub's API rate limit is used up (until its reset time).</summary>
    bool IsRateLimited { get; }

    /// <summary>One release from a URL that answers with a single release object (<c>…/releases/latest</c>,
    /// <c>…/releases/tags/{tag}</c>). Null when there was no answer (network error, 404, rate limited with no
    /// saved copy) or it wasn't a release object. Never throws for those.</summary>
    Task<GitHubRelease?> GetReleaseAsync(string apiUrl, bool forceRefresh = false);

    /// <summary>The releases from a URL that answers with a list (<c>…/releases</c>, <c>…/releases?per_page=…</c>), in
    /// GitHub's order. Null when there was no answer or it wasn't a list; entries that aren't objects are skipped.</summary>
    Task<IReadOnlyList<GitHubRelease>?> GetReleasesAsync(string apiUrl, bool forceRefresh = false);

    /// <summary>The raw answer for a GitHub API URL (ETag-cached), for the few callers that read fields this client
    /// doesn't model. Null as for <see cref="GetReleaseAsync"/>.</summary>
    Task<string?> GetJsonAsync(string apiUrl, bool forceRefresh = false);

    /// <summary>Forgets the saved answer for <paramref name="apiUrl"/>, so the next read asks GitHub without an ETag.</summary>
    void Invalidate(string apiUrl);
}

/// <inheritdoc cref="IGitHubReleaseClient"/>
public sealed class GitHubReleaseClient : IGitHubReleaseClient
{
    private readonly HttpClient _http;
    private readonly GitHubETagCache _etagCache;

    public GitHubReleaseClient(HttpClient http, GitHubETagCache etagCache)
    {
        _http = http;
        _etagCache = etagCache;
    }

    public bool IsRateLimited => _etagCache.IsRateLimited;

    public void Invalidate(string apiUrl) => _etagCache.Invalidate(apiUrl);

    public async Task<string?> GetJsonAsync(string apiUrl, bool forceRefresh = false)
    {
        if (forceRefresh) _etagCache.Invalidate(apiUrl);
        try
        {
            return await _etagCache.GetWithETagAsync(_http, apiUrl).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or InvalidOperationException)
        {
            CrashReporter.Log($"[GitHubReleaseClient.GetJson] {ShortUrl(apiUrl)} — {ex.GetType().Name}: {ex.Message}");
            return null;
        }
    }

    public async Task<GitHubRelease?> GetReleaseAsync(string apiUrl, bool forceRefresh = false)
    {
        var json = await GetJsonAsync(apiUrl, forceRefresh).ConfigureAwait(false);
        if (json == null) return null;
        var release = ParseRelease(json);
        if (release == null) CrashReporter.Log($"[GitHubReleaseClient.GetRelease] {ShortUrl(apiUrl)} — not a release");
        return release;
    }

    public async Task<IReadOnlyList<GitHubRelease>?> GetReleasesAsync(string apiUrl, bool forceRefresh = false)
    {
        var json = await GetJsonAsync(apiUrl, forceRefresh).ConfigureAwait(false);
        if (json == null) return null;
        var releases = ParseReleases(json);
        if (releases == null) CrashReporter.Log($"[GitHubReleaseClient.GetReleases] {ShortUrl(apiUrl)} — not a release list");
        return releases;
    }

    // ── Parsing (pure) ────────────────────────────────────────────────────────────

    /// <summary>A release object's JSON as a <see cref="GitHubRelease"/>; null when it isn't valid JSON or not an object.</summary>
    public static GitHubRelease? ParseRelease(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == JsonValueKind.Object ? FromElement(doc.RootElement) : null;
        }
        catch (JsonException) { return null; }
    }

    /// <summary>A release list's JSON; null when it isn't valid JSON or not an array. Entries that aren't objects are skipped.</summary>
    public static IReadOnlyList<GitHubRelease>? ParseReleases(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;
            var list = new List<GitHubRelease>();
            foreach (var e in doc.RootElement.EnumerateArray())
                if (e.ValueKind == JsonValueKind.Object) list.Add(FromElement(e));
            return list;
        }
        catch (JsonException) { return null; }
    }

    /// <summary>One release object. Missing or wrongly typed fields read as empty / null / false, never throw.</summary>
    public static GitHubRelease FromElement(JsonElement e)
    {
        var assets = new List<GitHubAsset>();
        if (e.TryGetProperty("assets", out var arr) && arr.ValueKind == JsonValueKind.Array)
            foreach (var a in arr.EnumerateArray())
            {
                if (a.ValueKind != JsonValueKind.Object) continue;
                var name = Str(a, "name");
                var url = Str(a, "browser_download_url");
                if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(url)) continue;
                long size = a.TryGetProperty("size", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt64(out var sz) ? sz : -1;
                assets.Add(new GitHubAsset(name, url, size, Str(a, "digest")));
            }
        DateTimeOffset? published = e.TryGetProperty("published_at", out var p) && p.ValueKind == JsonValueKind.String
            && p.TryGetDateTimeOffset(out var dto) ? dto : null;
        return new GitHubRelease(
            Tag: Str(e, "tag_name") ?? "",
            Name: Str(e, "name"),
            Body: Str(e, "body"),
            Draft: Bool(e, "draft"),
            Prerelease: Bool(e, "prerelease"),
            PublishedAt: published,
            ZipballUrl: Str(e, "zipball_url"),
            Assets: assets);
    }

    private static string? Str(JsonElement e, string name)
        => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static bool Bool(JsonElement e, string name)
        => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    // ── Asset matchers ────────────────────────────────────────────────────────────

    /// <summary>Exactly this name (case ignored).</summary>
    public static Func<GitHubAsset, bool> Named(string name)
        => a => a.Name.Equals(name, StringComparison.OrdinalIgnoreCase);

    /// <summary>Starts with <paramref name="prefix"/> and ends with <paramref name="suffix"/> (case ignored), e.g. ("FrameWarp-", ".zip").</summary>
    public static Func<GitHubAsset, bool> StartsAndEndsWith(string prefix, string suffix)
        => a => a.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && a.Name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase);

    /// <summary>Ends with <paramref name="suffix"/> and contains every one of <paramref name="parts"/> (case ignored).</summary>
    public static Func<GitHubAsset, bool> EndsWithContaining(string suffix, params string[] parts)
        => a => a.Name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)
             && parts.All(p => a.Name.Contains(p, StringComparison.OrdinalIgnoreCase));

    /// <summary>"sha256:ABC…" → "abc…" (64 hex digits); null for anything else.</summary>
    public static string? Sha256FromDigest(string? digest)
    {
        if (string.IsNullOrWhiteSpace(digest)) return null;
        var d = digest.Trim();
        const string prefix = "sha256:";
        if (!d.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;
        var hex = d[prefix.Length..].Trim();
        return hex.Length == 64 && hex.All(Uri.IsHexDigit) ? hex.ToLowerInvariant() : null;
    }

    private static string ShortUrl(string url) => url.Length > 80 ? url[..80] + "..." : url;
}
