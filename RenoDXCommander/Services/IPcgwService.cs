using RenoDXCommander.Models;

namespace RenoDXCommander.Services;

/// <summary>
/// Resolves PCGamingWiki URLs for detected games via Steam AppID
/// or OpenSearch fallback, with manifest override support.
/// </summary>
public interface IPcgwService
{
    /// <summary>
    /// Loads the AppID cache from disk. Called once at startup.
    /// </summary>
    Task LoadCacheAsync();

    /// <summary>
    /// Fetches database/pcgw_data.json from rhi-repo (ETag-cached) and builds
    /// the in-memory centralized lookup for URLs and API info.
    /// Covers ~55k games — eliminates per-game OpenSearch and API scrape calls
    /// for the vast majority of users' libraries.
    /// </summary>
    Task LoadCentralDataAsync();

    /// <summary>
    /// Releases the in-memory 56k-game central PCGW database and derived indexes after library matching
    /// completes, saving ~60–100 MB of RAM. Subsequent lookups reload lazily from disk if needed.
    /// </summary>
    void ReleaseCentralDatabase() { }

    /// <summary>
    /// Resolves the PCGW URL for a game, checking:
    /// 1. Manifest pcgwUrlOverrides (highest priority)
    /// 2. Steam AppID → appid.php redirect URL
    /// 3. OpenSearch fallback (for games with no AppID)
    /// Returns null if unresolvable.
    /// </summary>
    Task<string?> ResolveUrlAsync(string gameName, int? steamAppId, string installPath, RemoteManifest? manifest);

    /// <summary>
    /// Synchronous cache-only URL resolution. Returns the cached URL if available,
    /// or null if a network lookup is required. Use this inside Parallel.ForEach
    /// to avoid thread pool starvation from blocking async calls.
    /// </summary>
    string? TryResolveUrlFromCache(string gameName, int? steamAppId, RemoteManifest? manifest);

    /// <summary>
    /// Removes all negative sentinel (-1) entries from the cache so games that
    /// previously had no Steam AppID or PCGW page are retried on the next launch.
    /// Called on Full Refresh.
    /// </summary>
    void ClearNegativeCache();

    /// <summary>
    /// Checks the manifest-supplied cache version and wipes the URL cache if the manifest
    /// requests a higher version. Call after each manifest fetch.
    /// </summary>
    void CheckManifestCacheVersion(RenoDXCommander.Models.RemoteManifest? manifest);

    /// <summary>
    /// Returns true when the game is present in the centralized pcgw_data.json.
    /// Use this to skip the per-page API scrape for games the centralized file covers.
    /// </summary>
    bool IsInCentralData(string gameName, int? steamAppId = null);

    /// <summary>Loads the PCGW API info cache from disk.</summary>
    Task LoadApiCacheAsync();

    /// <summary>
    /// Returns the cached API info for a game, or null if not yet scraped.
    /// </summary>
    PcgwApiInfo? GetCachedApiInfo(string gameName);

    /// <summary>
    /// Returns the cached API info for a game using Steam AppID reverse lookup when available.
    /// </summary>
    PcgwApiInfo? GetCachedApiInfo(string gameName, int? steamAppId) => GetCachedApiInfo(gameName);

    /// <summary>
    /// Fetches and scrapes the PCGW wiki page for a game to extract API support info.
    /// Only fetches if the wiki URL is already resolved — never triggers a new URL lookup.
    /// Caches results in memory and disk.
    /// </summary>
    Task<PcgwApiInfo?> FetchApiInfoAsync(string gameName, string wikiUrl);

    /// <summary>
    /// Returns the Steam AppID for a game from the centralized pcgw_data.json, or null if not found.
    /// Used to source cover art from Steam CDN for non-Steam games (e.g. Xbox/Game Pass).
    /// </summary>
    int? GetSteamAppIdFromCentralData(string gameName);

    /// <summary>
    /// The PCGW page title for a game name from the centralized data: exact lookup, then an exact
    /// normalized-name match (letters and digits only). No fuzzy matching. Null when not found.
    /// </summary>
    string? FindCentralTitle(string gameName);
}
