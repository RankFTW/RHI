using System.Text.Json;
using System.Text.Json.Serialization;
using RenoDXCommander.Models;

namespace RenoDXCommander.Services;

/// <summary>
/// Fetches, caches, and provides the remote game manifest.
/// The manifest is a single JSON file hosted on GitHub that provides
/// centralized game configuration (wiki name overrides, UE-Extended flags,
/// native HDR games, notes, blacklist, etc.).
/// </summary>
public class ManifestService : IManifestService
{
    private readonly HttpClient _http;
    private readonly GitHubETagCache _etagCache;

    public ManifestService(HttpClient http, GitHubETagCache etagCache)
    {
        _http = http;
        _etagCache = etagCache;
    }
    /// <summary>GitHub API endpoint — no CDN cache delay, reflects commits instantly.</summary>
    private const string GitHubApiUrl =
        "https://api.github.com/repos/RankFTW/RHI/contents/manifest-v2.json";

    /// <summary>Fallback raw URL — uses GitHub CDN (may be up to ~5 min behind HEAD).</summary>
    private const string RawFallbackUrl =
        "https://raw.githubusercontent.com/RankFTW/RHI/main/manifest-v2.json";

    private static readonly string CachePath = RhiPaths.Combine("manifest-v2.json");
    private static readonly string LegacyCachePath = RhiPaths.Combine("manifest.json");

    internal static readonly JsonSerializerOptions JsonOptions = new() // also used by RealManifestTests
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
    };

    /// <summary>
    /// Fetches the manifest from the GitHub API (instant updates). Falls back
    /// to the raw CDN URL, then to the local cache.
    /// Returns null if all sources are unavailable.
    /// </summary>
    public async Task<RemoteManifest?> FetchAsync()
    {
        // Try GitHub API first (no CDN delay)
        string? json = null;
        try
        {
            json = await FetchViaGitHubApiAsync().ConfigureAwait(false);
            CrashReporter.Log("[ManifestService.FetchAsync] Fetched via GitHub API");
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[ManifestService.FetchAsync] GitHub API failed — {ex.Message}, trying raw URL...");
        }

        // Fallback to raw.githubusercontent.com
        if (json == null)
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                json = await _http.GetStringAsync(RawFallbackUrl, cts.Token).ConfigureAwait(false);
                CrashReporter.Log("[ManifestService.FetchAsync] Fetched via raw fallback URL");
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[ManifestService.FetchAsync] Raw fetch also failed — {ex.Message}, trying cache...");
            }
        }

        if (json == null)
            return LoadCached();

        try
        {
            var manifest = JsonSerializer.Deserialize<RemoteManifest>(json, JsonOptions);
            if (manifest != null)
            {
                Normalize(manifest);

                // Cache for offline use (skip rewrite when identical)
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(CachePath)!);
                    bool unchanged = File.Exists(CachePath)
                        && string.Equals(await File.ReadAllTextAsync(CachePath).ConfigureAwait(false), json, StringComparison.Ordinal);
                    if (!unchanged)
                        await File.WriteAllTextAsync(CachePath, json).ConfigureAwait(false);
                }
                catch (Exception ex) { CrashReporter.Log($"[ManifestService.FetchAsync] Cache write failed for '{CachePath}' — {ex.Message}"); }
            }
            CrashReporter.Log($"[ManifestService.FetchAsync] Fetched: v{manifest?.Version}, " +
                $"{manifest?.WikiNameOverrides?.Count ?? 0} name overrides, " +
                $"{manifest?.GameNotes?.Count ?? 0} game notes");
            return manifest;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[ManifestService.FetchAsync] Deserialization failed — {ex.Message}, trying cache...");
            return LoadCached();
        }
    }

    /// <summary>
    /// Fetches manifest JSON via the GitHub Contents API which returns
    /// base64-encoded file content with no CDN caching delay.
    /// </summary>
    private async Task<string> FetchViaGitHubApiAsync()
    {
        var apiJson = await _etagCache.GetWithETagAsync(_http, GitHubApiUrl).ConfigureAwait(false);
        if (apiJson == null)
            throw new HttpRequestException("GitHub API returned error for manifest");

        using var doc = JsonDocument.Parse(apiJson);
        var root = doc.RootElement;

        var contentBase64 = root.GetProperty("content").GetString()
            ?? throw new InvalidOperationException("GitHub API response missing 'content' field");

        // GitHub returns base64 with embedded newlines — strip them before decoding
        contentBase64 = contentBase64.Replace("\n", "").Replace("\r", "");
        var bytes = Convert.FromBase64String(contentBase64);
        return System.Text.Encoding.UTF8.GetString(bytes);
    }

    /// <summary>
    /// Loads the manifest from the local cache file.
    /// Returns null if no cache exists or the file is corrupt.
    /// </summary>
    public RemoteManifest? LoadCached()
    {
        try
        {
            var path = File.Exists(CachePath) ? CachePath
                     : File.Exists(LegacyCachePath) ? LegacyCachePath
                     : null;
            if (path == null) return null;
            var json = File.ReadAllText(path);
            var manifest = JsonSerializer.Deserialize<RemoteManifest>(json, JsonOptions);
            if (manifest != null)
                Normalize(manifest);
            CrashReporter.Log($"[ManifestService.LoadCached] Loaded from cache ({Path.GetFileName(path)}): v{manifest?.Version}");
            return manifest;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[ManifestService.LoadCached] Cache load failed — {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// Case-insensitive game-name comparer for manifest lookups that also ignores trademark symbols
    /// (™, ®, ©), folds curly apostrophes/dashes to ASCII, and collapses whitespace.
    /// Ends the "add both trademarked and plain spellings" rule across all per-game manifest fields.
    /// </summary>
    public sealed class ManifestKeyComparer : IEqualityComparer<string>
    {
        public static readonly ManifestKeyComparer Instance = new();

        public static string NormalizeKey(string? key)
        {
            if (string.IsNullOrEmpty(key)) return string.Empty;

            // Zero-alloc fast path when already normalized.
            bool needsTransform = false;
            bool prevSpace = false;
            for (int i = 0; i < key.Length; i++)
            {
                char ch = key[i];
                if (ch is '™' or '®' or '©' or '\u2018' or '\u2019' or '\u02BC' or '\u2013' or '\u2014'
                    || char.IsUpper(ch))
                {
                    needsTransform = true;
                    break;
                }
                if (char.IsWhiteSpace(ch))
                {
                    if (ch != ' ' || i == 0 || i == key.Length - 1 || prevSpace)
                    {
                        needsTransform = true;
                        break;
                    }
                    prevSpace = true;
                }
                else
                {
                    prevSpace = false;
                }
            }
            if (!needsTransform) return key;

            char[]? rented = null;
            Span<char> buffer = key.Length <= 256
                ? stackalloc char[256]
                : (rented = System.Buffers.ArrayPool<char>.Shared.Rent(key.Length));
            try
            {
                int len = 0;
                prevSpace = false;
                for (int i = 0; i < key.Length; i++)
                {
                    char ch = key[i];
                    if (ch is '™' or '®' or '©') continue;
                    char c = ch switch
                    {
                        '\u2018' or '\u2019' or '\u02BC' => '\'',
                        '\u2013' or '\u2014' => '-',
                        _ => ch,
                    };
                    if (char.IsWhiteSpace(c))
                    {
                        if (len > 0 && !prevSpace)
                        {
                            buffer[len++] = ' ';
                            prevSpace = true;
                        }
                    }
                    else
                    {
                        buffer[len++] = char.ToLowerInvariant(c);
                        prevSpace = false;
                    }
                }
                if (len > 0 && buffer[len - 1] == ' ') len--;
                return new string(buffer[..len]);
            }
            finally
            {
                if (rented != null)
                    System.Buffers.ArrayPool<char>.Shared.Return(rented);
            }
        }

        public bool Equals(string? x, string? y) =>
            string.Equals(NormalizeKey(x), NormalizeKey(y), StringComparison.Ordinal);

        public int GetHashCode(string obj) =>
            StringComparer.Ordinal.GetHashCode(NormalizeKey(obj));
    }

    private static Dictionary<string, T> ToNormalizedDict<T>(Dictionary<string, T> source)
    {
        var result = new Dictionary<string, T>(source.Count, ManifestKeyComparer.Instance);
        foreach (var (k, v) in source)
            result[k] = v;
        return result;
    }

    /// <summary>
    /// Rebuilds per-game dictionary properties with <see cref="ManifestKeyComparer.Instance"/>
    /// so game-name lookups are forgiving of casing, trademark symbols, and punctuation differences.
    /// </summary>
    internal static void Normalize(RemoteManifest m)
    {
        if (m.WikiNameOverrides != null)        m.WikiNameOverrides        = ToNormalizedDict(m.WikiNameOverrides);
        if (m.LumaNameOverrides != null)        m.LumaNameOverrides        = ToNormalizedDict(m.LumaNameOverrides);
        if (m.EngineIniPathOverrides != null)   m.EngineIniPathOverrides   = ToNormalizedDict(m.EngineIniPathOverrides);
        if (m.EngineHintOverrides != null)      m.EngineHintOverrides      = ToNormalizedDict(m.EngineHintOverrides);
        if (m.EmulatorGames != null)            m.EmulatorGames            = ToNormalizedDict(m.EmulatorGames);
        if (m.GameNotes != null)                m.GameNotes                = ToNormalizedDict(m.GameNotes);
        if (m.ForceExternalOnly != null)        m.ForceExternalOnly        = ToNormalizedDict(m.ForceExternalOnly);
        if (m.InstallPathOverrides != null)     m.InstallPathOverrides     = ToNormalizedDict(m.InstallPathOverrides);
        if (m.InstallPathMigrations != null)    m.InstallPathMigrations    = ToNormalizedDict(m.InstallPathMigrations);
        if (m.WikiStatusOverrides != null)      m.WikiStatusOverrides      = ToNormalizedDict(m.WikiStatusOverrides);
        if (m.SnapshotOverrides != null)        m.SnapshotOverrides        = ToNormalizedDict(m.SnapshotOverrides);
        if (m.LumaGameNotes != null)            m.LumaGameNotes            = ToNormalizedDict(m.LumaGameNotes);
        if (m.LumaExtraMods != null)            m.LumaExtraMods            = ToNormalizedDict(m.LumaExtraMods);
        if (m.EngineOverrides != null)          m.EngineOverrides          = ToNormalizedDict(m.EngineOverrides);
        if (m.DllNameOverrides != null)         m.DllNameOverrides         = ToNormalizedDict(m.DllNameOverrides);
        if (m.RtxEncoreDllNames != null)        m.RtxEncoreDllNames        = ToNormalizedDict(m.RtxEncoreDllNames);
        if (m.GraphicsApiOverrides != null)     m.GraphicsApiOverrides     = ToNormalizedDict(m.GraphicsApiOverrides);
        if (m.DlssPathOverrides != null)        m.DlssPathOverrides        = ToNormalizedDict(m.DlssPathOverrides);
        if (m.StreamlinePathOverrides != null)  m.StreamlinePathOverrides  = ToNormalizedDict(m.StreamlinePathOverrides);
        if (m.DonationUrls != null)             m.DonationUrls             = new Dictionary<string, string>(m.DonationUrls, StringComparer.OrdinalIgnoreCase);
        if (m.PatreonUrls != null)              m.PatreonUrls              = new Dictionary<string, string>(m.PatreonUrls, StringComparer.OrdinalIgnoreCase);
        if (m.AuthorDisplayNames != null)       m.AuthorDisplayNames       = new Dictionary<string, string>(m.AuthorDisplayNames, StringComparer.OrdinalIgnoreCase);
        if (m.GacSymlinkGames != null)          m.GacSymlinkGames          = ToNormalizedDict(m.GacSymlinkGames);
        if (m.NexusUrlOverrides != null)        m.NexusUrlOverrides        = ToNormalizedDict(m.NexusUrlOverrides);
        if (m.SteamAppIdOverrides != null)      m.SteamAppIdOverrides      = ToNormalizedDict(m.SteamAppIdOverrides);
        if (m.PcgwUrlOverrides != null)         m.PcgwUrlOverrides         = ToNormalizedDict(m.PcgwUrlOverrides);
        if (m.UwFixUrlOverrides != null)        m.UwFixUrlOverrides        = ToNormalizedDict(m.UwFixUrlOverrides);
        if (m.UltraPlusUrlOverrides != null)    m.UltraPlusUrlOverrides    = ToNormalizedDict(m.UltraPlusUrlOverrides);
        if (m.AuthorOverrides != null)          m.AuthorOverrides          = ToNormalizedDict(m.AuthorOverrides);
        if (m.PdUpscalerGames != null)          m.PdUpscalerGames          = ToNormalizedDict(m.PdUpscalerGames);
        if (m.OptiScalerWikiNames != null)      m.OptiScalerWikiNames      = ToNormalizedDict(m.OptiScalerWikiNames);
        if (m.ReshadeGameInfo != null)          m.ReshadeGameInfo          = ToNormalizedDict(m.ReshadeGameInfo);
        if (m.RelimiterGameInfo != null)        m.RelimiterGameInfo        = ToNormalizedDict(m.RelimiterGameInfo);
        if (m.DisplayCommanderGameInfo != null) m.DisplayCommanderGameInfo = ToNormalizedDict(m.DisplayCommanderGameInfo);
        if (m.ReframeworkGameInfo != null)      m.ReframeworkGameInfo      = ToNormalizedDict(m.ReframeworkGameInfo);
        if (m.OptiScalerGameInfo != null)       m.OptiScalerGameInfo       = ToNormalizedDict(m.OptiScalerGameInfo);
        if (m.LumaGameInfo != null)             m.LumaGameInfo             = ToNormalizedDict(m.LumaGameInfo);
        if (m.DxvkGameNotes != null)            m.DxvkGameNotes            = ToNormalizedDict(m.DxvkGameNotes);
        if (m.DxvkApiOverrides != null)         m.DxvkApiOverrides         = ToNormalizedDict(m.DxvkApiOverrides);
        if (m.InstallWarnings != null)          m.InstallWarnings          = ToNormalizedDict(m.InstallWarnings);
        if (m.RenodxIniOverrides != null)       m.RenodxIniOverrides       = ToNormalizedDict(m.RenodxIniOverrides);
        if (m.ReshadeIniOverrides != null)      m.ReshadeIniOverrides      = ToNormalizedDict(m.ReshadeIniOverrides);
        if (m.EngineIniFiles != null)           m.EngineIniFiles           = ToNormalizedDict(m.EngineIniFiles);
        if (m.LegacyReShadeVersions != null)    m.LegacyReShadeVersions    = ToNormalizedDict(m.LegacyReShadeVersions);
        if (m.LaunchExeOverrides != null)       m.LaunchExeOverrides       = ToNormalizedDict(m.LaunchExeOverrides);
        if (m.SplitGames != null)               m.SplitGames               = ToNormalizedDict(m.SplitGames);
        if (m.ProfileNameOverrides != null)     m.ProfileNameOverrides     = ToNormalizedDict(m.ProfileNameOverrides);
        if (m.UeExtendedCompatibility != null)  m.UeExtendedCompatibility  = ToNormalizedDict(m.UeExtendedCompatibility);
    }
}
