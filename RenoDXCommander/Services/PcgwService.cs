using System.IO.Compression;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using RenoDXCommander.Models;

namespace RenoDXCommander.Services;

// ── Centralized PCGW data model (database/pcgw_data.json from rhi-repo) ───────

/// <summary>Single game entry in the centralized PCGW data file.</summary>
internal sealed class PcgwCentralEntry
{
    [JsonPropertyName("steam_appid")]    public int     SteamAppId    { get; set; }
    [JsonPropertyName("dx9")]            public bool    Dx9           { get; set; }
    [JsonPropertyName("dx10")]           public bool    Dx10          { get; set; }
    [JsonPropertyName("dx11")]           public bool    Dx11          { get; set; }
    [JsonPropertyName("dx12")]           public bool    Dx12          { get; set; }
    [JsonPropertyName("vulkan")]         public bool    Vulkan        { get; set; }
    [JsonPropertyName("opengl")]         public bool    OpenGL        { get; set; }
    [JsonPropertyName("config_path")]     public string? ConfigPath    { get; set; }
    [JsonPropertyName("config_path_xbox")]public string? ConfigPathXbox { get; set; }
    [JsonPropertyName("engine")]          public string? Engine         { get; set; }
}

/// <summary>Top-level wrapper for pcgw_data.json.</summary>
internal sealed class PcgwCentralFile
{
    [JsonPropertyName("name_overrides")]
    public Dictionary<string, string>? NameOverrides { get; set; }

    [JsonPropertyName("games")]
    public Dictionary<string, PcgwCentralEntry>? Games { get; set; }
}

/// <summary>
/// In-memory representation of the centralized PCGW data.
/// Keyed by PCGW page title (OrdinalIgnoreCase).
/// </summary>
internal sealed class PcgwCentralData
{
    public PcgwCentralData(int gamesCapacity = 0, int overridesCapacity = 0)
    {
        Games = new Dictionary<string, PcgwCentralEntry>(gamesCapacity, StringComparer.OrdinalIgnoreCase);
        NameOverrides = new Dictionary<string, string>(overridesCapacity, StringComparer.OrdinalIgnoreCase);
        AppIdIndex = new Dictionary<int, string>(gamesCapacity);
        _yearTitles = new Lazy<Dictionary<string, List<string>>>(BuildYearTitles, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    /// <summary>PCGW page title → entry (all API + config data).</summary>
    public Dictionary<string, PcgwCentralEntry> Games { get; }

    /// <summary>Detected game name → PCGW page title. Replaces manifest pcgwUrlOverrides.</summary>
    public Dictionary<string, string> NameOverrides { get; }

    /// <summary>Steam AppID → PCGW page title. Built at load time for fast reverse lookup.</summary>
    public Dictionary<int, string> AppIdIndex { get; }

    /// <summary>
    /// Tries to find a PCGW page title for the given detected game name, using:
    ///   1. name_overrides (exact match)
    ///   2. Direct page name match in Games dict (unless the Steam AppID belongs to another page)
    ///   3. Steam AppID reverse lookup
    /// Returns (pageTitle, entry) or (null, null) if not found.
    /// </summary>
    public (string? PageTitle, PcgwCentralEntry? Entry) TryLookup(string gameName, int? steamAppId)
    {
        // 1. name_overrides: detected name → PCGW page title
        if (NameOverrides.TryGetValue(gameName, out var mappedTitle)
            && Games.TryGetValue(mappedTitle, out var mappedEntry))
            return (mappedTitle, mappedEntry);

        // 2. Direct match: detected name IS the PCGW page title. Remakes share their name with the original
        // ("Dead Space" on Steam is PCGW's "Dead Space (2023)"), so a page with another AppID loses to the
        // page that has this game's AppID.
        string? appIdTitle = null;
        PcgwCentralEntry? appIdEntry = null;
        bool byAppId = steamAppId is > 0
            && AppIdIndex.TryGetValue(steamAppId.Value, out appIdTitle)
            && Games.TryGetValue(appIdTitle, out appIdEntry);
        if (Games.TryGetValue(gameName, out var directEntry)
            && (!byAppId || directEntry.SteamAppId == steamAppId))
            return (gameName, directEntry);

        // 3. Steam AppID reverse lookup
        if (byAppId)
            return (appIdTitle, appIdEntry);

        // 4. Retry with straight apostrophe ↔ curly apostrophe normalisation.
        // PCGW stores names with Unicode right single quotation mark (U+2019 ''')
        // while Steam detects names with a straight apostrophe (U+0027 '\'').
        // OrdinalIgnoreCase doesn't bridge this gap, so we normalise the detected
        // name to use curly apostrophes (matching the PCGW database keys) and retry.
        var normalised = gameName.Replace('\'', '\u2019');
        if (!string.Equals(normalised, gameName, StringComparison.Ordinal))
        {
            if (NameOverrides.TryGetValue(normalised, out mappedTitle)
                && Games.TryGetValue(mappedTitle, out mappedEntry))
                return (mappedTitle, mappedEntry);
            if (Games.TryGetValue(normalised, out directEntry))
                return (normalised, directEntry);
        }

        // 5. Trademark strip — detected names may include ™, ®, © that the PCGW database omits.
        var stripped = gameName.Replace("™", "").Replace("®", "").Replace("©", "").Trim();
        if (!string.Equals(stripped, gameName, StringComparison.Ordinal))
        {
            if (NameOverrides.TryGetValue(stripped, out mappedTitle)
                && Games.TryGetValue(mappedTitle, out mappedEntry))
                return (mappedTitle, mappedEntry);
            if (Games.TryGetValue(stripped, out directEntry))
                return (stripped, directEntry);
            // Also try trademark-stripped + apostrophe normalisation combined
            var strippedNorm = stripped.Replace('\'', '\u2019');
            if (!string.Equals(strippedNorm, stripped, StringComparison.Ordinal))
            {
                if (NameOverrides.TryGetValue(strippedNorm, out mappedTitle)
                    && Games.TryGetValue(mappedTitle, out mappedEntry))
                    return (mappedTitle, mappedEntry);
                if (Games.TryGetValue(strippedNorm, out directEntry))
                    return (strippedNorm, directEntry);
            }
        }

        // 6. Platform suffix a store added ("Banishers: Ghosts of New Eden - Windows", "Game (Windows 10)", "Game (PC)")
        if (StoreNameSuffix.StripPlatform(gameName) is { } withoutPlatform)
            return TryLookup(withoutPlatform, steamAppId: null);

        // 7. Edition name the store keeps ("Dishonored Definitive Edition" → "Dishonored")
        if (StoreNameSuffix.StripEdition(stripped) is { } withoutEdition)
            return TryLookup(withoutEdition, steamAppId: null);

        // 8. PCGamingWiki adds the year to same-named games ("Resident Evil 3 (2020)"): used only when there's one
        if (YearTitles.TryGetValue(stripped, out var yearTitles) && yearTitles.Count == 1
            && Games.TryGetValue(yearTitles[0], out var yearEntry))
            return (yearTitles[0], yearEntry);

        // 9. Punctuation the store dropped or changed ("Assassin's Creed Black Flag Resynced" from Ubisoft
        // vs "Assassin's Creed: Black Flag Resynced"): letters and digits only, used only when one title has that key.
        // Scanned on demand instead of allocating & retaining a 56k-entry dictionary for a handful of cache misses.
        var targetLoose = LooseKey(stripped);
        if (targetLoose.Length > 0)
        {
            string? matchTitle = null;
            PcgwCentralEntry? matchEntry = null;
            foreach (var kv in Games)
            {
                if (LooseKey(kv.Key) != targetLoose) continue;
                if (matchTitle != null) return (null, null); // ambiguous: two titles share this key
                matchTitle = kv.Key;
                matchEntry = kv.Value;
            }
            if (matchTitle != null && matchEntry != null)
                return (matchTitle, matchEntry);
        }

        return (null, null);
    }

    /// <summary>Lower-case letters and digits only, so "Title: Subtitle" and "Title Subtitle" share a key.</summary>
    internal static string LooseKey(string name)
    {
        if (name.Length <= 256)
        {
            Span<char> buf = stackalloc char[name.Length];
            int len = 0;
            foreach (var c in name)
                if (char.IsLetterOrDigit(c)) buf[len++] = char.ToLowerInvariant(c);
            return new string(buf[..len]);
        }
        var sb = new System.Text.StringBuilder(name.Length);
        foreach (var c in name)
            if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
        return sb.ToString();
    }

    private readonly Lazy<Dictionary<string, List<string>>> _yearTitles;

    /// <summary>Base name → PCGamingWiki titles "base (year)". Thread-safe lazy build on first use.</summary>
    private Dictionary<string, List<string>> YearTitles => _yearTitles.Value;

    private Dictionary<string, List<string>> BuildYearTitles()
    {
        var map = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var title in Games.Keys)
            if (StoreNameSuffix.BaseOfYearTitle(title) is { } baseName)
            {
                if (!map.TryGetValue(baseName, out var list)) map[baseName] = list = new List<string>();
                list.Add(title);
            }
        return map;
    }

    /// <summary>Converts a PcgwCentralEntry to the existing PcgwApiInfo model.</summary>
    public static PcgwApiInfo ToApiInfo(PcgwCentralEntry e) => new()
    {
        HasDirectX9   = e.Dx9,
        HasDirectX10  = e.Dx10,
        HasDirectX11  = e.Dx11,
        HasDirectX12  = e.Dx12,
        HasVulkan     = e.Vulkan,
        HasOpenGL     = e.OpenGL,
        ConfigPath    = e.ConfigPath,
        ConfigPathXbox = e.ConfigPathXbox,
        Engine        = NormaliseEngineName(e.Engine),
    };

    /// <summary>
    /// Normalises a raw PCGW engine string to a human-readable name.
    /// Cargo returns page titles like "Engine:Unreal_Engine_4" — strips the namespace
    /// prefix and replaces underscores with spaces.
    /// </summary>
    internal static string? NormaliseEngineName(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var s = raw.Trim();
        var colonIdx = s.IndexOf(':');
        if (colonIdx >= 0) s = s[(colonIdx + 1)..];
        s = s.Replace('_', ' ').Trim();
        return string.IsNullOrEmpty(s) ? null : s;
    }
}

/// <summary>
/// Resolves PCGamingWiki URLs via Steam AppID (using appid.php redirect)
/// or OpenSearch fallback. Maintains a persistent AppID cache on disk.
/// </summary>
public class PcgwService : IPcgwService
{
    private readonly HttpClient _http;
    private readonly ISteamAppIdResolver _steamAppIdResolver;
    private readonly IGameDetectionService _gameDetection;

    private static readonly string CachePath = RhiPaths.Combine("steam_appid_cache.json");

    private static readonly string UrlCachePath = RhiPaths.Combine("pcgw_url_cache.json");

    /// <summary>Marker file — if absent on first 2.4.2 launch, wipes the stale URL cache built with broken appid.php URLs.</summary>
    private static readonly string UrlCacheMarkerPath = RhiPaths.Combine("pcgw_cache_v2.txt");

    private static readonly string CentralETagPath = RhiPaths.Combine("pcgw_central_etag.txt");

    private static readonly string CentralCachePath = RhiPaths.Combine("pcgw_central_cache.json");

    private const string CentralDataUrl =
        "https://raw.githubusercontent.com/RankFTW/RHI/main/database/pcgw_data.json";

    private static readonly JsonSerializerOptions s_writeOptions = new() { WriteIndented = true };

    /// <summary>Normalized game name → Steam AppID.</summary>
    private Dictionary<string, int> _appIdCache = new(StringComparer.Ordinal);

    /// <summary>Normalized game name → resolved PCGW wiki URL.</summary>
    private System.Collections.Concurrent.ConcurrentDictionary<string, string> _urlCache = new(StringComparer.Ordinal);

    /// <summary>
    /// Centralized PCGW data loaded from database/pcgw_data.json on rhi-repo.
    /// Null until <see cref="LoadCentralDataAsync"/> completes.
    /// </summary>
    private PcgwCentralData? _centralData;

    /// <summary>
    /// UTC timestamps for when each negative sentinel (-1) was recorded.
    /// Used by ClearNegativeCache to only evict stale entries (>30 days old).
    /// Not persisted — sentinels recorded before app upgrade are treated as old (cleared on next Full Refresh).
    /// </summary>
    private readonly Dictionary<string, DateTime> _negativeCacheTimestamps = new(StringComparer.Ordinal);

    /// <summary>Debounce timer — resets on every <see cref="SaveCacheAsync"/> call.</summary>
    private Timer? _saveDebounceTimer;

    /// <summary>Guards <see cref="_saveDebounceTimer"/> creation/reset.</summary>
    private readonly object _saveLock = new();

    /// <summary>
    /// Circuit breaker deadline (UTC ticks) — while in the future, all PCGW lookups
    /// are skipped to avoid blocking card builds. The break expires automatically,
    /// so a transient outage or a 429 Retry-After window recovers without an app
    /// restart (was: permanent kill for the rest of the session).
    /// </summary>
    private long _pcgwBreakUntilTicksUtc;

    /// <summary>True while the circuit breaker is active.</summary>
    private bool IsPcgwDown => DateTime.UtcNow.Ticks < Volatile.Read(ref _pcgwBreakUntilTicksUtc);

    /// <summary>Backoff used when PCGW fails without a usable Retry-After header.</summary>
    private static readonly TimeSpan DefaultBreakDuration = TimeSpan.FromMinutes(5);

    /// <summary>Lower/upper bounds for any break (server-supplied or default).</summary>
    private static readonly TimeSpan MinBreakDuration = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan MaxBreakDuration = TimeSpan.FromMinutes(15);

    public PcgwService(HttpClient http, ISteamAppIdResolver steamAppIdResolver, IGameDetectionService gameDetection)
    {
        _http = http;
        _steamAppIdResolver = steamAppIdResolver;
        _gameDetection = gameDetection;
    }

    private readonly object _centralLoadLock = new();
    private Task? _centralLoadTask;

    /// <inheritdoc />
    public Task LoadCentralDataAsync()
    {
        lock (_centralLoadLock)
        {
            if (_centralLoadTask is { IsCompleted: false } existing)
                return existing;
            var task = LoadCentralDataCoreAsync();
            _centralLoadTask = task;
            return task;
        }
    }

    private async Task LoadCentralDataCoreAsync()
    {
        // Overlap local disk cache parse with the conditional GET so a 304 finishes immediately
        // and concurrent callers have data ready without waiting on GitHub RTT.
        Task<PcgwCentralData?>? diskLoadTask = null;
        if (_centralData == null && File.Exists(CentralCachePath))
        {
            diskLoadTask = Task.Run(async () =>
            {
                try
                {
                    var parsed = await ParseFromFileAsync(CentralCachePath).ConfigureAwait(false);
                    if (parsed != null)
                        Interlocked.CompareExchange(ref _centralData, parsed, null);
                    return parsed;
                }
                catch (Exception ex)
                {
                    CrashReporter.Log($"[PcgwService.LoadCentralDataAsync] Disk cache pre-load failed — {ex.Message}");
                    return null;
                }
            });
        }

        try
        {
            using var req = new System.Net.Http.HttpRequestMessage(
                System.Net.Http.HttpMethod.Get, CentralDataUrl);
            req.Headers.UserAgent.ParseAdd("RHI/1.0");
            req.Headers.AcceptEncoding.Add(new StringWithQualityHeaderValue("gzip"));

            // ETag-based conditional GET — skip download when content hasn't changed
            var storedETag = File.Exists(CentralETagPath)
                ? File.ReadAllText(CentralETagPath).Trim() : null;
            if (!string.IsNullOrEmpty(storedETag))
                req.Headers.TryAddWithoutValidation("If-None-Match", storedETag);

            using var resp = await _http.SendAsync(req, System.Net.Http.HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);

            if (resp.StatusCode == System.Net.HttpStatusCode.NotModified)
            {
                if (diskLoadTask != null)
                {
                    var parsed = await diskLoadTask.ConfigureAwait(false);
                    if (parsed != null)
                        Interlocked.CompareExchange(ref _centralData, parsed, null);
                    CrashReporter.Log($"[PcgwService.LoadCentralDataAsync] 304 — loaded {_centralData?.Games.Count ?? 0:N0} games from disk cache");
                }
                else if (_centralData == null && File.Exists(CentralCachePath))
                {
                    await LoadFromFileAsync(CentralCachePath).ConfigureAwait(false);
                    CrashReporter.Log($"[PcgwService.LoadCentralDataAsync] 304 — loaded {_centralData?.Games.Count ?? 0:N0} games from disk cache");
                }
                else
                {
                    CrashReporter.Log("[PcgwService.LoadCentralDataAsync] 304 Not Modified — using in-memory data");
                }
                return;
            }

            if (!resp.IsSuccessStatusCode)
            {
                CrashReporter.Log($"[PcgwService.LoadCentralDataAsync] HTTP {(int)resp.StatusCode} — skipping");
                if (diskLoadTask != null) await diskLoadTask.ConfigureAwait(false);
                return;
            }

            // Stream HTTP 200 straight to a temp file (decompressing gzip if sent) and parse from the stream
            // so we never allocate a ~10.6 MB LOH UTF-16 string.
            var tmpPath = CentralCachePath + ".tmp";
            Directory.CreateDirectory(Path.GetDirectoryName(CentralCachePath)!);
            bool isGzip = resp.Content.Headers.ContentEncoding.Any(
                e => e.Equals("gzip", StringComparison.OrdinalIgnoreCase));
            await using (var netStream = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false))
            await using (var srcStream = isGzip ? (Stream)new GZipStream(netStream, CompressionMode.Decompress) : netStream)
            await using (var fileStream = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                await srcStream.CopyToAsync(fileStream).ConfigureAwait(false);
            }

            // Ensure any concurrent disk read of CentralCachePath has closed before replacing it
            if (diskLoadTask != null) await diskLoadTask.ConfigureAwait(false);

            var fresh = await ParseFromFileAsync(tmpPath).ConfigureAwait(false);
            if (fresh != null)
                Volatile.Write(ref _centralData, fresh);

            try { File.Move(tmpPath, CentralCachePath, overwrite: true); }
            catch (Exception ex) { CrashReporter.Log($"[PcgwService.LoadCentralDataAsync] Failed to replace disk cache — {ex.Message}"); }

            var newETag = resp.Headers.ETag?.Tag;
            if (!string.IsNullOrEmpty(newETag))
            {
                try { File.WriteAllText(CentralETagPath, newETag); } catch (Exception ex) { CrashReporter.Log($"[PcgwService.LoadCentralDataAsync] Failed to write ETag — {ex.Message}"); }
            }

            CrashReporter.Log($"[PcgwService.LoadCentralDataAsync] Downloaded and loaded {_centralData?.Games.Count ?? 0:N0} games, {_centralData?.NameOverrides.Count ?? 0} name overrides");
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[PcgwService.LoadCentralDataAsync] Failed — {ex.Message}");
            if (diskLoadTask != null)
                await diskLoadTask.ConfigureAwait(false);
            else if (_centralData == null && File.Exists(CentralCachePath))
            {
                try
                {
                    await LoadFromFileAsync(CentralCachePath).ConfigureAwait(false);
                    CrashReporter.Log($"[PcgwService.LoadCentralDataAsync] Loaded {_centralData?.Games.Count ?? 0:N0} games from disk cache (after error)");
                }
                catch (Exception ex2) { CrashReporter.Log($"[PcgwService.LoadCentralDataAsync] Disk cache fallback failed — {ex2.Message}"); }
            }
        }
    }

    private void LoadFromJson(string json)
    {
        var parsed = ParseCentralDataUtf8(System.Text.Encoding.UTF8.GetBytes(json));
        if (parsed != null) Volatile.Write(ref _centralData, parsed);
    }

    /// <summary>Parses the disk cache straight from the file stream (no 10 MB string for a 5 MB file).</summary>
    private async Task LoadFromFileAsync(string path)
    {
        var parsed = await ParseFromFileAsync(path).ConfigureAwait(false);
        if (parsed != null) Volatile.Write(ref _centralData, parsed);
    }

    private static async Task<PcgwCentralData?> ParseFromFileAsync(string path)
    {
        var bytes = await File.ReadAllBytesAsync(path).ConfigureAwait(false);
        return ParseCentralDataUtf8(bytes);
    }

    /// <summary>
    /// Single-pass UTF-8 JSON parser into <see cref="PcgwCentralData"/> — avoids allocating a second
    /// 56,000+ entry wrapper dictionary before building <c>Games</c> and <c>AppIdIndex</c>.
    /// </summary>
    internal static PcgwCentralData? ParseCentralDataUtf8(ReadOnlySpan<byte> utf8Json)
    {
        if (utf8Json.Length >= 3 && utf8Json[0] == 0xEF && utf8Json[1] == 0xBB && utf8Json[2] == 0xBF)
            utf8Json = utf8Json[3..];
        var reader = new Utf8JsonReader(utf8Json);
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) return null;

        var data = new PcgwCentralData(gamesCapacity: 0, overridesCapacity: 0);
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            if (reader.TokenType != JsonTokenType.PropertyName) continue;
            bool isOverrides = reader.ValueTextEquals("name_overrides"u8);
            bool isGames = !isOverrides && reader.ValueTextEquals("games"u8);
            if (!reader.Read()) break;

            if (isOverrides && reader.TokenType == JsonTokenType.StartObject)
            {
                while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                {
                    if (reader.TokenType != JsonTokenType.PropertyName) continue;
                    var k = reader.GetString();
                    if (!reader.Read()) break;
                    var v = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
                    if (k != null && v != null) data.NameOverrides[k] = v;
                }
            }
            else if (isGames && reader.TokenType == JsonTokenType.StartObject)
            {
                data.Games.EnsureCapacity(60000);
                data.AppIdIndex.EnsureCapacity(60000);
                while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                {
                    if (reader.TokenType != JsonTokenType.PropertyName) continue;
                    var title = reader.GetString();
                    if (!reader.Read()) break;
                    if (reader.TokenType == JsonTokenType.StartObject && title != null)
                    {
                        var entry = ReadCentralEntry(ref reader);
                        data.Games[title] = entry;
                        if (entry.SteamAppId > 0)
                            data.AppIdIndex[entry.SteamAppId] = title;
                    }
                    else
                    {
                        reader.Skip();
                    }
                }
            }
            else
            {
                reader.Skip();
            }
        }
        return data;
    }

    private static PcgwCentralEntry ReadCentralEntry(ref Utf8JsonReader reader)
    {
        var entry = new PcgwCentralEntry();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            if (reader.TokenType != JsonTokenType.PropertyName) continue;
            if (reader.ValueTextEquals("steam_appid"u8))
            {
                if (!reader.Read()) break;
                if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var id)) entry.SteamAppId = id;
                else if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray) reader.Skip();
            }
            else if (reader.ValueTextEquals("dx9"u8)) { if (reader.Read()) entry.Dx9 = reader.TokenType == JsonTokenType.True; }
            else if (reader.ValueTextEquals("dx10"u8)) { if (reader.Read()) entry.Dx10 = reader.TokenType == JsonTokenType.True; }
            else if (reader.ValueTextEquals("dx11"u8)) { if (reader.Read()) entry.Dx11 = reader.TokenType == JsonTokenType.True; }
            else if (reader.ValueTextEquals("dx12"u8)) { if (reader.Read()) entry.Dx12 = reader.TokenType == JsonTokenType.True; }
            else if (reader.ValueTextEquals("vulkan"u8)) { if (reader.Read()) entry.Vulkan = reader.TokenType == JsonTokenType.True; }
            else if (reader.ValueTextEquals("opengl"u8)) { if (reader.Read()) entry.OpenGL = reader.TokenType == JsonTokenType.True; }
            else if (reader.ValueTextEquals("config_path"u8)) { if (reader.Read()) entry.ConfigPath = reader.TokenType == JsonTokenType.String ? reader.GetString() : null; }
            else if (reader.ValueTextEquals("config_path_xbox"u8)) { if (reader.Read()) entry.ConfigPathXbox = reader.TokenType == JsonTokenType.String ? reader.GetString() : null; }
            else if (reader.ValueTextEquals("engine"u8)) { if (reader.Read()) entry.Engine = reader.TokenType == JsonTokenType.String ? reader.GetString() : null; }
            else { if (reader.Read()) reader.Skip(); }
        }
        return entry;
    }

    /// <inheritdoc />
    public void ReleaseCentralDatabase()
    {
        if (Interlocked.Exchange(ref _centralData, null) == null) return;
        lock (_titleIndexLock)
        {
            _normalizedTitleIndex = null;
            _titleIndexFor = null;
        }
        CrashReporter.Log("[PcgwService.ReleaseCentralDatabase] Released in-memory central PCGW database");
    }

    private PcgwCentralData? GetOrReloadCentralData()
    {
        var data = Volatile.Read(ref _centralData);
        if (data != null) return data;
        if (!File.Exists(CentralCachePath)) return null;
        try
        {
            var bytes = File.ReadAllBytes(CentralCachePath);
            var parsed = ParseCentralDataUtf8(bytes);
            if (parsed != null)
            {
                Interlocked.CompareExchange(ref _centralData, parsed, null);
                return Volatile.Read(ref _centralData);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            CrashReporter.Log($"[PcgwService.GetOrReloadCentralData] {ex.Message}");
        }
        return null;
    }

    /// <summary>
    /// Returns true when the game is present in the centralized pcgw_data.json,
    /// regardless of whether it has any populated API fields.
    /// Use this to skip the per-page scrape for games the centralized file already covers.
    /// </summary>
    public bool IsInCentralData(string gameName, int? steamAppId = null)
    {
        var data = GetOrReloadCentralData();
        if (data == null) return false;
        var (title, _) = data.TryLookup(gameName, steamAppId);
        return title != null;
    }

    private PcgwCentralData? _titleIndexFor;
    private Dictionary<string, string>? _normalizedTitleIndex;
    private readonly object _titleIndexLock = new();

    /// <inheritdoc />
    public string? FindCentralTitle(string gameName)
    {
        var data = GetOrReloadCentralData();
        if (data == null || string.IsNullOrWhiteSpace(gameName)) return null;
        var (title, _) = data.TryLookup(gameName, steamAppId: null);
        if (title != null) return title;

        var norm = _gameDetection.NormalizeName(gameName);
        if (norm.Length == 0) return null;
        Dictionary<string, string> index;
        lock (_titleIndexLock)
        {
            if (_normalizedTitleIndex == null || !ReferenceEquals(_titleIndexFor, data))
            {
                // Built once per data load. Titles that normalize the same are ambiguous: dropped.
                var built = new Dictionary<string, string>(StringComparer.Ordinal);
                var clash = new HashSet<string>(StringComparer.Ordinal);
                foreach (var t in data.Games.Keys)
                {
                    var n = _gameDetection.NormalizeName(t);
                    if (n.Length == 0 || clash.Contains(n)) continue;
                    if (!built.TryAdd(n, t)) { built.Remove(n); clash.Add(n); }
                }
                _normalizedTitleIndex = built;
                _titleIndexFor = data;
            }
            index = _normalizedTitleIndex;
        }
        return index.TryGetValue(norm, out var found) ? found : null;
    }

    public int? GetSteamAppIdFromCentralData(string gameName)
    {
        var data = GetOrReloadCentralData();
        if (data == null) return null;
        var (_, entry) = data.TryLookup(gameName, steamAppId: null);
        if (entry == null || entry.SteamAppId <= 0) return null;
        return entry.SteamAppId;
    }

    /// <inheritdoc />
    public async Task LoadCacheAsync()
    {
        try
        {
            if (!File.Exists(CachePath))
            {
                CrashReporter.Log("[PcgwService.LoadCacheAsync] No cache file found — starting with empty cache");
                return;
            }

            var json = await File.ReadAllTextAsync(CachePath).ConfigureAwait(false);
            var loaded = JsonSerializer.Deserialize<Dictionary<string, int>>(json);
            if (loaded != null)
            {
                _appIdCache = new Dictionary<string, int>(loaded, StringComparer.Ordinal);
                CrashReporter.Log($"[PcgwService.LoadCacheAsync] Loaded {_appIdCache.Count} cached AppIDs");
            }
        }
        catch (JsonException ex)
        {
            CrashReporter.Log($"[PcgwService.LoadCacheAsync] Malformed cache JSON — {ex.Message}");
            _appIdCache = new Dictionary<string, int>(StringComparer.Ordinal);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[PcgwService.LoadCacheAsync] Cache load failed — {ex.Message}");
            _appIdCache = new Dictionary<string, int>(StringComparer.Ordinal);
        }

        // Versioned migration: wipe URL cache if it was built with an older resolution method.
        // Version 1 = OpenSearch (appid.php was broken). Version 2 = back to appid.php (when restored).
        // The required version can also be driven remotely via manifest.PcgwUrlCacheVersion.
        const int UrlCacheVersion = 1;
        int existingVersion = 0;
        if (File.Exists(UrlCacheMarkerPath))
            int.TryParse(File.ReadAllText(UrlCacheMarkerPath).Trim(), out existingVersion);

        if (existingVersion < UrlCacheVersion)
        {
            try
            {
                if (File.Exists(UrlCachePath)) File.Delete(UrlCachePath);
                File.WriteAllText(UrlCacheMarkerPath, UrlCacheVersion.ToString());
                CrashReporter.Log($"[PcgwService.LoadCacheAsync] URL cache wiped (version {existingVersion} → {UrlCacheVersion})");
            }
            catch { /* non-critical */ }
        }

        // Load URL cache (wiki URLs resolved via OpenSearch)
        try
        {
            if (File.Exists(UrlCachePath))
            {
                var urlJson = await File.ReadAllTextAsync(UrlCachePath).ConfigureAwait(false);
                var loadedUrls = JsonSerializer.Deserialize<Dictionary<string, string>>(urlJson);
                if (loadedUrls != null)
                    _urlCache = new System.Collections.Concurrent.ConcurrentDictionary<string, string>(loadedUrls, StringComparer.Ordinal);
            }
        }
        catch { /* non-critical — start with empty URL cache */ }
    }

    public async Task<string?> ResolveUrlAsync(string gameName, int? steamAppId, string installPath, RemoteManifest? manifest)
    {
        // 1. Manifest pcgwUrlOverrides (highest priority — explicit manual overrides).
        if (manifest?.PcgwUrlOverrides != null
            && manifest.PcgwUrlOverrides.TryGetValue(gameName, out var overrideUrl)
            && !string.IsNullOrEmpty(overrideUrl))
        {
            return overrideUrl;
        }

        // 2. Centralized pcgw_data.json — covers ~55k games, zero HTTP calls.
        if (_centralData != null)
        {
            var (pageTitle, _) = _centralData.TryLookup(gameName, steamAppId);
            if (pageTitle != null)
            {
                var centralUrl = BuildWikiUrl(pageTitle);
                // Cache in urlCache so TryResolveUrlFromCache hits on subsequent calls
                // (centralized data may be slow to load during first session after update)
                var normalized = _gameDetection.NormalizeName(gameName);
                if (!string.IsNullOrEmpty(normalized))
                    _urlCache[normalized] = centralUrl;
                return centralUrl;
            }
        }

        var norm = _gameDetection.NormalizeName(gameName);

        // 3. Cached wiki URL — avoids HTTP calls every session.
        if (!string.IsNullOrEmpty(norm) && _urlCache.TryGetValue(norm, out var cachedUrl))
            return cachedUrl;

        // 4. Check for cached negative result — avoids HTTP calls for non-PCGW games.
        if (!string.IsNullOrEmpty(norm) && _appIdCache.TryGetValue(norm, out var cachedId) && cachedId == -1)
            return null;

        // 5. Resolve Steam AppID via the priority chain (passing our cache).
        var appId = await _steamAppIdResolver.ResolveAsync(
            gameName, steamAppId, installPath, manifest, _appIdCache).ConfigureAwait(false);

        if (appId.HasValue)
        {
            if (!string.IsNullOrEmpty(norm))
            {
                _appIdCache[norm] = appId.Value;
                await SaveCacheAsync().ConfigureAwait(false);
            }

            // Use appid.php when the manifest flag is on (endpoint restored), otherwise OpenSearch.
            if (manifest?.PcgwUseAppId == true)
                return BuildAppIdUrl(appId.Value);

            // appid.php currently unreliable — use OpenSearch for the actual wiki URL.
            var (wikiUrl, _) = await OpenSearchFallbackAsync(gameName).ConfigureAwait(false);

            if (!string.IsNullOrEmpty(norm) && wikiUrl != null)
            {
                _urlCache[norm] = wikiUrl;
                SaveUrlCacheToDisk();
            }

            return wikiUrl;
        }

        // 6. OpenSearch fallback (no AppID resolved).
        var (result, definitiveMiss) = await OpenSearchFallbackAsync(gameName).ConfigureAwait(false);

        if (!string.IsNullOrEmpty(norm))
        {
            if (result != null)
            {
                _urlCache[norm] = result;
                SaveUrlCacheToDisk();
            }
            else if (definitiveMiss)
            {
                // Only negative-cache when PCGW definitively answered "no such page".
                // Circuit-open / HTTP errors / timeouts must NOT be persisted — they
                // would suppress the game long after the breaker has recovered.
                _appIdCache[norm] = -1;
                _negativeCacheTimestamps[norm] = DateTime.UtcNow;
                await SaveCacheAsync().ConfigureAwait(false);
            }
        }

        return result;
    }

    /// <summary>
    /// Synchronous cache-only URL resolution. Returns the cached URL if available,
    /// or null if a network lookup would be required. Use this inside Parallel.ForEach
    /// to avoid thread pool starvation from blocking async calls.
    /// </summary>
    public string? TryResolveUrlFromCache(string gameName, int? steamAppId, RemoteManifest? manifest)
    {
        // 1. Manifest pcgwUrlOverrides (highest priority — explicit manual overrides).
        if (manifest?.PcgwUrlOverrides != null
            && manifest.PcgwUrlOverrides.TryGetValue(gameName, out var overrideUrl)
            && !string.IsNullOrEmpty(overrideUrl))
        {
            return overrideUrl;
        }

        // 2. Centralized pcgw_data.json — covers ~55k games, zero HTTP calls.
        if (_centralData != null)
        {
            var (pageTitle, _) = _centralData.TryLookup(gameName, steamAppId);
            if (pageTitle != null)
                return BuildWikiUrl(pageTitle);
        }

        var normalized = _gameDetection.NormalizeName(gameName);

        // 3. Cached wiki URL — avoids HTTP calls every session.
        if (!string.IsNullOrEmpty(normalized) && _urlCache.TryGetValue(normalized, out var cachedUrl))
            return cachedUrl;

        // 4. Check for cached negative result — game is known to have no PCGW page.
        if (!string.IsNullOrEmpty(normalized) && _appIdCache.TryGetValue(normalized, out var cachedId) && cachedId == -1)
            return null;

        // Return null to indicate a network lookup is needed.
        // Caller should schedule ResolveUrlAsync for post-loop resolution.
        return null;
    }

    /// <summary>
    /// Constructs the PCGW appid.php redirect URL for a given Steam AppID.
    /// Exposed as static for testability (Property 6).
    /// </summary>
    internal static string BuildAppIdUrl(int appId)
        => $"https://www.pcgamingwiki.com/api/appid.php?appid={appId}";

    /// <summary>
    /// Constructs a PCGW wiki page URL from a page title, replacing spaces with underscores.
    /// Exposed as static for testability (Property 6).
    /// </summary>
    internal static string BuildWikiUrl(string pageTitle)
        => $"https://www.pcgamingwiki.com/wiki/{pageTitle.Replace(' ', '_')}";

    /// <summary>
    /// Shared rate limiter for ALL PCGW HTTP requests (OpenSearch and page/API
    /// fetches) — serializes them and enforces a minimum gap between requests
    /// across every caller, so no call path can bypass throttling.
    /// </summary>
    private static readonly SemaphoreSlim _pcgwRequestLimiter = new(1, 1);

    /// <summary>
    /// Minimum gap between two PCGW requests, enforced by <see cref="_pcgwRequestLimiter"/>.
    /// 1000 ms keeps worst-case sustained traffic below PCGW's documented limit of
    /// 60 requests/minute — exceeding it returns HTTP 429 and blocks the IP.
    /// See https://www.pcgamingwiki.com/wiki/PCGamingWiki:API
    /// </summary>
    private const int PcgwMinGapMs = 1000;

    /// <summary>
    /// Queries the PCGW OpenSearch API and returns the wiki URL for the first result.
    /// The DefinitiveMiss flag is true only when PCGW answered successfully with zero
    /// results — circuit-open, HTTP errors, rate limits, timeouts and parse failures
    /// return (null, false) so callers never negative-cache a transient failure.
    /// Rate-limited to the shared PCGW minimum gap.
    /// </summary>
    private async Task<(string? Url, bool DefinitiveMiss)> OpenSearchFallbackAsync(string gameName)
    {
        if (IsPcgwDown) return (null, false);

        await _pcgwRequestLimiter.WaitAsync().ConfigureAwait(false);
        try
        {
            // Recheck — another caller may have tripped the breaker while we queued.
            if (IsPcgwDown) return (null, false);

            var encodedName = Uri.EscapeDataString(gameName);
            var url = $"https://www.pcgamingwiki.com/w/api.php?action=opensearch&search={encodedName}&limit=5&format=json";

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            using var response = await _http.GetAsync(url, cts.Token).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                if ((int)response.StatusCode == 429)
                {
                    var breakFor = TripCircuitBreaker(response);
                    CrashReporter.Log($"[PcgwService.OpenSearchFallback] Rate limited — PCGW paused for {breakFor.TotalSeconds:0}s");
                }
                CrashReporter.Log($"[PcgwService.OpenSearchFallback] OpenSearch returned {(int)response.StatusCode} for '{gameName}'");
                return (null, false);
            }

            var json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);

            // OpenSearch returns: ["search term", ["Title1", "Title2"], ["Desc1", "Desc2"], ["URL1", "URL2"]]
            JsonElement[]? parsed;
            try
            {
                parsed = JsonSerializer.Deserialize<JsonElement[]>(json);
            }
            catch (JsonException ex)
            {
                CrashReporter.Log($"[PcgwService.OpenSearchFallback] Malformed JSON — {ex.Message}");
                return (null, false);
            }

            if (parsed == null || parsed.Length < 2)
                return (null, false);

            var titles = parsed[1];
            if (titles.ValueKind != JsonValueKind.Array)
                return (null, false);

            // PCGW answered successfully and has no matching page — a definitive miss
            // that is safe to negative-cache.
            if (titles.GetArrayLength() == 0)
                return (null, true);

            var firstTitle = titles[0].GetString();
            if (string.IsNullOrEmpty(firstTitle))
                return (null, false);

            return (BuildWikiUrl(firstTitle), false);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[PcgwService.OpenSearchFallback] Failed — {ex.Message} — pausing PCGW for {DefaultBreakDuration.TotalMinutes:0} min");
            TripCircuitBreaker(DefaultBreakDuration);
            return (null, false);
        }
        finally
        {
            // Hold the rate limiter the minimum gap after each request before releasing.
            // This enforces a minimum gap between PCGW calls across all callers.
            await Task.Delay(PcgwMinGapMs).ConfigureAwait(false);
            _pcgwRequestLimiter.Release();
        }
    }

    /// <summary>
    /// Trips the circuit breaker using the response's Retry-After header when
    /// present, otherwise <see cref="DefaultBreakDuration"/>. Returns the break
    /// duration actually applied (clamped).
    /// </summary>
    private TimeSpan TripCircuitBreaker(HttpResponseMessage response)
        => TripCircuitBreaker(ParseRetryAfter(response) ?? DefaultBreakDuration);

    /// <summary>
    /// Trips the circuit breaker for the requested duration, clamped to
    /// [<see cref="MinBreakDuration"/>, <see cref="MaxBreakDuration"/>].
    /// Returns the clamped duration.
    /// </summary>
    private TimeSpan TripCircuitBreaker(TimeSpan requested)
    {
        var breakFor = ClampBreakDuration(requested);
        Volatile.Write(ref _pcgwBreakUntilTicksUtc, DateTime.UtcNow.Add(breakFor).Ticks);
        return breakFor;
    }

    /// <summary>
    /// Clamps a break duration to sane bounds so a bogus Retry-After value can
    /// neither disable PCGW for hours nor resume instantly in a hot loop.
    /// Exposed as internal static for testability.
    /// </summary>
    internal static TimeSpan ClampBreakDuration(TimeSpan requested)
    {
        if (requested < MinBreakDuration) return MinBreakDuration;
        if (requested > MaxBreakDuration) return MaxBreakDuration;
        return requested;
    }

    /// <summary>
    /// Reads the Retry-After header from a 429 response (delta-seconds or
    /// HTTP-date form). Returns null when absent or unparseable so callers
    /// fall back to <see cref="DefaultBreakDuration"/>.
    /// Exposed as internal static for testability.
    /// </summary>
    internal static TimeSpan? ParseRetryAfter(HttpResponseMessage response)
    {
        var header = response.Headers.RetryAfter;
        if (header == null) return null;

        if (header.Delta.HasValue)
            return header.Delta.Value;

        if (header.Date.HasValue)
        {
            var delta = header.Date.Value - DateTimeOffset.UtcNow;
            return delta > TimeSpan.Zero ? delta : TimeSpan.Zero;
        }

        return null;
    }

    /// <inheritdoc />
    public void ClearNegativeCache()
    {
        // Only clear negative sentinels that are older than 30 days.
        // Recent misses (games confirmed not on PCGW) are kept so they don't
        // hammer PCGW again immediately after a Full Refresh.
        var cutoff = DateTime.UtcNow.AddDays(-30);
        var toRemove = _appIdCache
            .Where(kv => kv.Value == -1)
            .Where(kv => !_negativeCacheTimestamps.TryGetValue(kv.Key, out var ts) || ts < cutoff)
            .Select(kv => kv.Key)
            .ToList();
        foreach (var key in toRemove)
        {
            _appIdCache.Remove(key);
            _negativeCacheTimestamps.Remove(key);
        }
        if (toRemove.Count > 0)
        {
            WriteCacheToDisk();
            CrashReporter.Log($"[PcgwService.ClearNegativeCache] Cleared {toRemove.Count} stale negative sentinel(s) (>30 days old)");
        }
        else
        {
            CrashReporter.Log("[PcgwService.ClearNegativeCache] No stale negative sentinels to clear (all recent)");
        }
    }

    /// <summary>
    /// Schedules a debounced cache write. Resets a 500 ms timer on each call;
    /// the actual disk write happens only once the timer fires (i.e. 500 ms after
    /// the last call). This avoids ~45 concurrent writes during startup.
    /// </summary>
    private Task SaveCacheAsync()
    {
        lock (_saveLock)
        {
            if (_saveDebounceTimer != null)
            {
                _saveDebounceTimer.Change(500, Timeout.Infinite);
            }
            else
            {
                _saveDebounceTimer = new Timer(_ => WriteCacheToDisk(), null, 500, Timeout.Infinite);
            }
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Performs the actual disk write with retry logic via <see cref="FileHelper"/>.
    /// </summary>
    private void WriteCacheToDisk()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(CachePath)!);
            var json = JsonSerializer.Serialize(_appIdCache, s_writeOptions);
            FileHelper.WriteAllTextWithRetry(CachePath, json, "PcgwService.SaveCache");
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[PcgwService.SaveCacheAsync] Cache write failed — {ex.Message}");
        }
    }

    private Timer? _urlSaveDebounceTimer;

    private void SaveUrlCacheToDisk()
    {
        lock (_saveLock)
        {
            if (_urlSaveDebounceTimer != null)
                _urlSaveDebounceTimer.Change(500, Timeout.Infinite);
            else
                _urlSaveDebounceTimer = new Timer(_ => WriteUrlCacheToDisk(), null, 500, Timeout.Infinite);
        }
    }

    /// <summary>
    /// Called after the manifest is fetched. If the manifest requests a higher cache version
    /// than what's stored locally, wipes the URL cache so links re-resolve on next BuildCards.
    /// This allows a remote manifest change to force a clean re-resolve without a new app build.
    /// </summary>
    public void CheckManifestCacheVersion(RemoteManifest? manifest)
    {
        if (manifest == null || manifest.PcgwUrlCacheVersion <= 0) return;

        int existingVersion = 0;
        if (File.Exists(UrlCacheMarkerPath))
            int.TryParse(File.ReadAllText(UrlCacheMarkerPath).Trim(), out existingVersion);

        if (manifest.PcgwUrlCacheVersion > existingVersion)
        {
            try
            {
                _urlCache.Clear();
                if (File.Exists(UrlCachePath)) File.Delete(UrlCachePath);
                File.WriteAllText(UrlCacheMarkerPath, manifest.PcgwUrlCacheVersion.ToString());
                CrashReporter.Log($"[PcgwService] URL cache wiped via manifest (version {existingVersion} → {manifest.PcgwUrlCacheVersion})");
            }
            catch { /* non-critical */ }
        }
    }

    private void WriteUrlCacheToDisk()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(UrlCachePath)!);
            var snapshot = new Dictionary<string, string>(_urlCache, StringComparer.Ordinal);
            var json = JsonSerializer.Serialize(snapshot, s_writeOptions);
            FileHelper.WriteAllTextWithRetry(UrlCachePath, json, "PcgwService.SaveUrlCache");
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[PcgwService.SaveUrlCache] Write failed — {ex.Message}");
        }
    }

    // ── PCGW API info scraping ────────────────────────────────────────────────

    private static readonly string ApiCachePath = RhiPaths.Combine("pcgw_api_cache.json");

    /// <summary>Bump when ParseApiSection or ParseConfigFilesSection logic changes to force a full rescrape.</summary>
    private const int ApiCacheVersion = 16;
    private static readonly string ApiCacheVersionPath = RhiPaths.Combine("pcgw_api_cache_v.txt");

    /// <summary>Normalized game name → scraped API info. Loaded/saved to pcgw_api_cache.json.</summary>
    private Dictionary<string, PcgwApiInfo> _apiInfoCache = new(StringComparer.Ordinal);

    /// <summary>
    /// Returns the cached API info for a game, or null if not yet scraped.
    /// </summary>
    public PcgwApiInfo? GetCachedApiInfo(string gameName)
        => GetCachedApiInfo(gameName, steamAppId: null);

    /// <summary>
    /// Overload that also accepts the Steam AppID for centralized reverse lookup.
    /// Preferred when the caller has the AppID available (e.g. BuildCards).
    /// </summary>
    public PcgwApiInfo? GetCachedApiInfo(string gameName, int? steamAppId)
    {
        // 1. Centralized data — covers ~55k games, always up-to-date.
        if (_centralData != null)
        {
            var (_, entry) = _centralData.TryLookup(gameName, steamAppId);
            if (entry != null)
            {
                var info = PcgwCentralData.ToApiInfo(entry);
                if (info.HasDirectX9 || info.HasDirectX10 || info.HasDirectX11 || info.HasDirectX12
                    || info.HasVulkan || info.HasOpenGL || info.ConfigPath != null || info.ConfigPathXbox != null
                    || info.Engine != null)
                    return info;
            }
        }

        // 2. Legacy per-page scraped cache (pcgw_api_cache.json).
        var normalized = _gameDetection.NormalizeName(gameName);
        return _apiInfoCache.TryGetValue(normalized, out var cached) ? cached : null;
    }

    /// <summary>
    /// Loads the API info cache from disk. Called alongside LoadCacheAsync.
    /// </summary>
    public async Task LoadApiCacheAsync()
    {
        try
        {
            // Wipe if parser version changed
            int storedVer = 0;
            if (File.Exists(ApiCacheVersionPath)) int.TryParse(File.ReadAllText(ApiCacheVersionPath).Trim(), out storedVer);
            if (storedVer < ApiCacheVersion)
            {
                if (File.Exists(ApiCachePath)) File.Delete(ApiCachePath);
                File.WriteAllText(ApiCacheVersionPath, ApiCacheVersion.ToString());
                CrashReporter.Log($"[PcgwService.LoadApiCacheAsync] API cache wiped (v{storedVer}→v{ApiCacheVersion})");
                return;
            }

            if (!File.Exists(ApiCachePath)) return;
            var json = await File.ReadAllTextAsync(ApiCachePath).ConfigureAwait(false);
            var loaded = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, PcgwApiInfo>>(json);
            if (loaded != null)
                _apiInfoCache = new Dictionary<string, PcgwApiInfo>(loaded, StringComparer.Ordinal);
            CrashReporter.Log($"[PcgwService.LoadApiCacheAsync] Loaded {_apiInfoCache.Count} cached API entries");
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[PcgwService.LoadApiCacheAsync] Failed — {ex.Message}");
        }
    }

    /// <summary>
    /// Fetches and scrapes the PCGW wiki page for a game to extract its graphics API support.
    /// Only called when the wiki URL is already resolved (no new URL lookup triggered).
    /// Caches result in memory + disk. Returns null if the page can't be fetched or parsed.
    /// </summary>
    public async Task<PcgwApiInfo?> FetchApiInfoAsync(string gameName, string wikiUrl)
    {
        if (IsPcgwDown) return null;

        var normalized = _gameDetection.NormalizeName(gameName);

        // Return cached result if we already have it — no rate-limit slot consumed.
        if (_apiInfoCache.TryGetValue(normalized, out var cached))
            return cached;

        // Serialize with every other PCGW request (OpenSearch, page fetches) and
        // enforce the minimum gap — throttling lives in the service so no caller
        // can bypass it.
        await _pcgwRequestLimiter.WaitAsync().ConfigureAwait(false);
        try
        {
            // Recheck — another caller may have tripped the breaker while we queued.
            if (IsPcgwDown) return null;

            return await FetchApiInfoCoreAsync(gameName, wikiUrl, normalized).ConfigureAwait(false);
        }
        finally
        {
            await Task.Delay(PcgwMinGapMs).ConfigureAwait(false);
            _pcgwRequestLimiter.Release();
        }
    }

    /// <summary>
    /// Performs the actual PCGW page fetch + parse. Caller must already hold
    /// <see cref="_pcgwRequestLimiter"/>.
    /// </summary>
    private async Task<PcgwApiInfo?> FetchApiInfoCoreAsync(string gameName, string wikiUrl, string normalized)
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));

            using var response = await _http.GetAsync(wikiUrl, cts.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                if ((int)response.StatusCode == 429)
                {
                    var breakFor = TripCircuitBreaker(response);
                    CrashReporter.Log($"[PcgwService.FetchApiInfoAsync] Rate limited — PCGW paused for {breakFor.TotalSeconds:0}s, saving {_apiInfoCache.Count} cached entries");
                    SaveApiCacheToDisk();
                }
                else
                    CrashReporter.Log($"[PcgwService.FetchApiInfoAsync] HTTP {(int)response.StatusCode} for '{gameName}'");
                return null;
            }

            var html = await response.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false);
            var info = ParseApiSection(html);

            // Always attempt config path parsing — even when API section wasn't found
            var (configPath, configPathXbox) = ParseConfigFilesSection(html);
            if (configPath != null || configPathXbox != null)
            {
                info ??= new PcgwApiInfo();
                info.ConfigPath     = configPath;
                info.ConfigPathXbox = configPathXbox;
            }

            // Always attempt engine parsing from the infobox — even when API section wasn't found
            var engine = ParseEngineFromInfobox(html);
            if (engine != null)
            {
                info ??= new PcgwApiInfo();
                info.Engine = engine;
            }

            if (info != null)
            {
                _apiInfoCache[normalized] = info;
                SaveApiCacheToDisk();
                CrashReporter.Log($"[PcgwService.FetchApiInfoAsync] '{gameName}': " +
                    $"DX9={info.HasDirectX9} DX10={info.HasDirectX10} DX11={info.HasDirectX11} " +
                    $"DX12={info.HasDirectX12} Vulkan={info.HasVulkan} OGL={info.HasOpenGL}" +
                    (info.ConfigPath != null ? $" ConfigPath='{info.ConfigPath}'" : "") +
                    (info.ConfigPathXbox != null ? $" ConfigPathXbox='{info.ConfigPathXbox}'" : "") +
                    (info.Engine != null ? $" Engine='{info.Engine}'" : ""));
            }
            else
            {
                // Cache negative so we don't re-scrape this game next session
                _apiInfoCache[normalized] = new PcgwApiInfo();
                SaveApiCacheToDisk();
            }

            return info;
        }
        catch (OperationCanceledException)
        {
            CrashReporter.Log($"[PcgwService.FetchApiInfoAsync] Timeout for '{gameName}' — pausing PCGW for {DefaultBreakDuration.TotalMinutes:0} min");
            TripCircuitBreaker(DefaultBreakDuration);
            return null;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[PcgwService.FetchApiInfoAsync] Failed for '{gameName}' — {ex.Message} — pausing PCGW for {DefaultBreakDuration.TotalMinutes:0} min");
            TripCircuitBreaker(DefaultBreakDuration);
            return null;
        }
    }

    /// <summary>
    /// Parses the "API / Technical specs" section from PCGW page HTML.
    /// Looks for the text block containing "Direct3D", "Vulkan", "OpenGL" etc.
    /// The section renders as a plain-text table in the HTML body.
    /// </summary>
    private static PcgwApiInfo? ParseApiSection(string html)
    {
        try
        {
            var info = new PcgwApiInfo();

            var doc = new HtmlAgilityPack.HtmlDocument();
            doc.LoadHtml(html);

            // Find the API table by its id or by header text
            var apiTable = doc.DocumentNode.SelectSingleNode("//table[@id='table-api']");
            if (apiTable == null)
            {
                var tables = doc.DocumentNode.SelectNodes("//table");
                if (tables != null)
                    foreach (var t in tables)
                        if (t.InnerText.IndexOf("Technical specs", StringComparison.OrdinalIgnoreCase) >= 0)
                        { apiTable = t; break; }
            }

            if (apiTable != null)
            {
                // Each data row: <th scope="row"><abbr title="platform">APIName</abbr></th>
                //                <td>version</td> <td>notes</td>
                // abbr title contains "Windows" if the API is available on Windows
                var rows = apiTable.SelectNodes(".//tr[th[@scope='row']]");
                if (rows != null)
                {
                    foreach (var row in rows)
                    {
                        var th  = row.SelectSingleNode("th[@scope='row']");
                        var tds = row.SelectNodes("td");
                        if (th == null || tds == null || tds.Count < 1) continue;

                        // If abbr title exists and doesn't mention Windows, skip this row
                        var abbr = th.SelectSingleNode("abbr");
                        if (abbr != null)
                        {
                            var title = abbr.GetAttributeValue("title", "");
                            if (!string.IsNullOrEmpty(title) &&
                                title.IndexOf("Windows", StringComparison.OrdinalIgnoreCase) < 0)
                                continue;
                        }

                        var apiName = HtmlAgilityPack.HtmlEntity.DeEntitize(th.InnerText).Trim();
                        var version = HtmlAgilityPack.HtmlEntity.DeEntitize(tds[0].InnerText).Trim();

                        bool isDirect3D = apiName.StartsWith("Direct3D", StringComparison.OrdinalIgnoreCase)
                                       || apiName.StartsWith("DirectX",  StringComparison.OrdinalIgnoreCase);
                        bool isVulkanRow = apiName.IndexOf("Vulkan", StringComparison.OrdinalIgnoreCase) >= 0;
                        bool isOpenGLRow = apiName.IndexOf("OpenGL", StringComparison.OrdinalIgnoreCase) >= 0;
                        if (!isDirect3D && !isVulkanRow && !isOpenGLRow) continue;

                        if (isVulkanRow) { info.HasVulkan = true; continue; }
                        if (isOpenGLRow) { info.HasOpenGL = true; continue; }

                        if (System.Text.RegularExpressions.Regex.IsMatch(version, @"\b9\b"))  info.HasDirectX9  = true;
                        if (System.Text.RegularExpressions.Regex.IsMatch(version, @"\b10\b")) info.HasDirectX10 = true;
                        if (System.Text.RegularExpressions.Regex.IsMatch(version, @"\b11\b")) info.HasDirectX11 = true;
                        if (System.Text.RegularExpressions.Regex.IsMatch(version, @"\b12\b")) info.HasDirectX12 = true;
                    }
                }
            }
            else
            {
                // Plain-text fallback
                var plain = System.Text.RegularExpressions.Regex.Replace(html, "<[^>]+>", "\n");
                plain = System.Text.RegularExpressions.Regex.Replace(plain, @"\s+", " ");
                int apiIdx = plain.IndexOf("Technical specs", StringComparison.OrdinalIgnoreCase);
                if (apiIdx < 0) return null;
                int windowEnd = plain.IndexOf("Executable", apiIdx, StringComparison.OrdinalIgnoreCase);
                if (windowEnd < 0) windowEnd = Math.Min(apiIdx + 1500, plain.Length);
                var window = plain.Substring(apiIdx, windowEnd - apiIdx);
                var d3dMatch = System.Text.RegularExpressions.Regex.Match(window, @"Direct3D\s*([\d\s,/]+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (d3dMatch.Success)
                {
                    var v = d3dMatch.Groups[1].Value;
                    if (System.Text.RegularExpressions.Regex.IsMatch(v, @"\b9\b"))  info.HasDirectX9  = true;
                    if (System.Text.RegularExpressions.Regex.IsMatch(v, @"\b10\b")) info.HasDirectX10 = true;
                    if (System.Text.RegularExpressions.Regex.IsMatch(v, @"\b11\b")) info.HasDirectX11 = true;
                    if (System.Text.RegularExpressions.Regex.IsMatch(v, @"\b12\b")) info.HasDirectX12 = true;
                }
                if (System.Text.RegularExpressions.Regex.IsMatch(window, @"\bVulkan\b",  System.Text.RegularExpressions.RegexOptions.IgnoreCase)) info.HasVulkan  = true;
                if (System.Text.RegularExpressions.Regex.IsMatch(window, @"\bOpenGL\b",  System.Text.RegularExpressions.RegexOptions.IgnoreCase)) info.HasOpenGL  = true;
            }

            return (info.HasDirectX9 || info.HasDirectX10 || info.HasDirectX11 || info.HasDirectX12 || info.HasVulkan || info.HasOpenGL) ? info : null;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[PcgwService.ParseApiSection] Parse failed — {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// Parses the engine name from the PCGW infobox at the top of the page.
    /// Returns the first engine listed, or null if not found.
    /// PCGW renders the infobox as a table where each row is a label/value pair.
    /// The "Engines" row contains the engine name(s) as text inside the value cell.
    /// </summary>
    private static string? ParseEngineFromInfobox(string html)
    {
        try
        {
            var doc = new HtmlAgilityPack.HtmlDocument();
            doc.LoadHtml(html);

            // PCGW infobox: table rows where th contains "Engines"
            var rows = doc.DocumentNode.SelectNodes("//table//tr");
            if (rows == null) return null;

            foreach (var row in rows)
            {
                var th = row.SelectSingleNode("th | td[contains(@class,'table-game-head')]");
                if (th == null) continue;
                var label = HtmlAgilityPack.HtmlEntity.DeEntitize(th.InnerText).Trim();
                if (!label.Equals("Engines", StringComparison.OrdinalIgnoreCase)) continue;

                // Value is in the next td sibling within the same row
                var td = row.SelectSingleNode("td[not(contains(@class,'table-game-head'))]");
                if (td == null) continue;

                var engine = HtmlAgilityPack.HtmlEntity.DeEntitize(td.InnerText).Trim();
                if (string.IsNullOrEmpty(engine)) continue;

                // May have multiple engines separated by newlines — take the first non-empty line
                foreach (var line in engine.Split('\n', '\r'))
                {
                    var trimmed = PcgwCentralData.NormaliseEngineName(line);
                    if (!string.IsNullOrEmpty(trimmed))
                        return trimmed;
                }
            }
            return null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Parses the "Game data → Configuration file(s) location" section from a PCGW page.
    /// Parses the "Game data → Configuration file(s) location" section from a PCGW page.
    /// Returns (windowsPath, xboxPath) — either may be null. Normalised to backslashes.
    /// Only returns paths with %LOCALAPPDATA%/%USERPROFILE% — skips Mac/Linux/Steam paths.
    /// </summary>
    private static (string? Windows, string? Xbox) ParseConfigFilesSection(string html)
    {
        try
        {
            var doc = new HtmlAgilityPack.HtmlDocument();
            doc.LoadHtml(html);

            // PCGW renders config location in a table with class containing "table-gamedata"
            // Each row: <tr class="table-gamedata-body-row"><th scope="row">Windows</th><td class="table-gamedata-body-location">...</td></tr>
            var configTable = doc.DocumentNode.SelectSingleNode("//table[@id='table-gamedata-config']")
                           ?? doc.DocumentNode.SelectSingleNode("//table[.//th[contains(@class,'table-gamedata-head-system')]]")
                           ?? doc.DocumentNode.SelectSingleNode("//table[.//td[contains(@class,'table-gamedata-body-location')]]");

            if (configTable == null)
            {
                // Fallback: find the table immediately following the "Configuration file(s)" heading text.
                // Walk all elements looking for a heading-like element containing that text, then
                // take the next sibling table.
                foreach (var node in doc.DocumentNode.Descendants())
                {
                    if (node.NodeType != HtmlAgilityPack.HtmlNodeType.Element) continue;
                    if (!node.InnerText.Contains("Configuration file", StringComparison.OrdinalIgnoreCase)) continue;

                    // Only consider elements that look like headings or caption-like cells
                    var tag = node.Name.ToLowerInvariant();
                    if (tag != "h2" && tag != "h3" && tag != "h4" && tag != "caption" && tag != "th") continue;

                    // Walk siblings/parent siblings to find next table
                    var container = node.Name == "th" ? node.ParentNode?.ParentNode?.ParentNode : node;
                    if (container == null) continue;

                    var sib = container.NextSibling;
                    while (sib != null)
                    {
                        if (sib.Name.Equals("table", StringComparison.OrdinalIgnoreCase))
                        { configTable = sib; break; }
                        if (sib.Name is "h2" or "h3" or "h4") break;
                        sib = sib.NextSibling;
                    }
                    if (configTable != null) break;
                }
            }

            if (configTable != null)
            {
                var rows = configTable.SelectNodes(".//tr[@class and contains(@class,'table-gamedata-body-row')]");
                rows ??= configTable.SelectNodes(".//tr");
                if (rows != null)
                {
                    string? pathWindows = null;
                    string? pathXbox    = null;

                    foreach (var row in rows)
                    {
                        var systemTh = row.SelectSingleNode(".//th[@scope='row']");
                        if (systemTh == null) continue;

                        var system = HtmlAgilityPack.HtmlEntity.DeEntitize(systemTh.InnerText).Trim();

                        // Skip Linux/macOS/Steam Play rows
                        if (system.Contains("Steam Play",  StringComparison.OrdinalIgnoreCase)) continue;
                        if (system.Contains("Linux",       StringComparison.OrdinalIgnoreCase)) continue;
                        if (system.Contains("macOS",       StringComparison.OrdinalIgnoreCase)) continue;
                        if (system.Contains("OS X",        StringComparison.OrdinalIgnoreCase)) continue;

                        bool isXbox = system.Contains("Microsoft Store", StringComparison.OrdinalIgnoreCase)
                                   || system.Contains("Xbox",             StringComparison.OrdinalIgnoreCase)
                                   || system.Contains("Game Pass",        StringComparison.OrdinalIgnoreCase)
                                   || system.Contains("Windows Store",    StringComparison.OrdinalIgnoreCase);
                        bool isWindows = !isXbox && system.Contains("Windows", StringComparison.OrdinalIgnoreCase);

                        if (!isWindows && !isXbox) continue;

                        // Location td — prefer the monospace span text which holds the actual path
                        var locationTd = row.SelectSingleNode(".//td[contains(@class,'table-gamedata-body-location')]")
                                      ?? row.SelectSingleNode(".//td");
                        if (locationTd == null) continue;

                        // Some cells have multiple monospace spans (e.g. <user-id> placeholder first,
                        // then the real path second). Try all spans and take the first valid one.
                        string? normalised = null;
                        var monoSpans = locationTd.SelectNodes(".//span[contains(@class,'monospace')]");
                        if (monoSpans != null)
                        {
                            foreach (var span in monoSpans)
                            {
                                var candidate = NormaliseConfigPath(HtmlAgilityPack.HtmlEntity.DeEntitize(span.InnerText).Trim());
                                if (candidate != null) { normalised = candidate; break; }
                            }
                        }

                        // Fallback: text nodes of the whole td
                        if (normalised == null)
                        {
                            var textNodes = locationTd.SelectNodes(".//text()");
                            var rawPath = textNodes != null
                                ? string.Concat(textNodes.Select(n => HtmlAgilityPack.HtmlEntity.DeEntitize(n.InnerText))).Trim()
                                : HtmlAgilityPack.HtmlEntity.DeEntitize(locationTd.InnerText).Trim();
                            normalised = NormaliseConfigPath(rawPath);
                        }

                        if (normalised == null) continue;

                        if (isXbox)
                            pathXbox = normalised;
                        else
                            pathWindows = normalised;
                    }

                    if (pathWindows != null || pathXbox != null)
                    {
                        CrashReporter.Log($"[PcgwService.ParseConfigFilesSection] Found via table:" +
                            (pathWindows != null ? $" Windows='{pathWindows}'" : "") +
                            (pathXbox    != null ? $" Xbox='{pathXbox}'"    : ""));
                        return (pathWindows, pathXbox);
                    }
                }
            }

            // Plain-text fallback: search the whole page for a Windows env-var path
            // near "Configuration file". Skip the first hit (table of contents) by
            // looking for the second occurrence of "Configuration file".
            {
                var plain = System.Text.RegularExpressions.Regex.Replace(html, "<[^>]+>", " ");
                plain = System.Text.RegularExpressions.Regex.Replace(plain, @"\s+", " ");

                // Find the second occurrence of "Configuration file" to skip the TOC entry
                int cfIdx = plain.IndexOf("Configuration file", StringComparison.OrdinalIgnoreCase);
                if (cfIdx >= 0)
                {
                    int cfIdx2 = plain.IndexOf("Configuration file", cfIdx + 1, StringComparison.OrdinalIgnoreCase);
                    int searchFrom = cfIdx2 >= 0 ? cfIdx2 : cfIdx;

                    // Look within the next 800 chars for a Windows env-var path
                    var window = plain.Substring(searchFrom, Math.Min(800, plain.Length - searchFrom));
                    var match = System.Text.RegularExpressions.Regex.Match(
                        window,
                        @"(%LOCALAPPDATA%|%APPDATA%|%USERPROFILE%)[/\\][^\s<>\[\]]+",
                        System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                    if (match.Success)
                    {
                        var normalised = NormaliseConfigPath(match.Value);
                        if (normalised != null)
                        {
                            CrashReporter.Log($"[PcgwService.ParseConfigFilesSection] Found via text fallback: '{normalised}'");
                            return (normalised, null);
                        }
                    }
                    else
                    {
                        CrashReporter.Log($"[PcgwService.ParseConfigFilesSection] No env-var path found. Window: '{window.Substring(0, Math.Min(200, window.Length))}'");
                    }
                }
            }

            return (null, null);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[PcgwService.ParseConfigFilesSection] Parse failed — {ex.Message}");
            return (null, null);
        }
    }

    /// <summary>
    /// Normalises a PCGW config path to a Windows-style path suitable for passing to
    /// ResolveEngineIniDir as a projectNameOverride. Converts forward slashes to backslashes,
    /// trims trailing separators. Returns null if the path doesn't look like a Windows config directory.
    /// </summary>
    private static string? NormaliseConfigPath(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;

        // Must start with a known Windows env var
        if (!raw.StartsWith("%LOCALAPPDATA%", StringComparison.OrdinalIgnoreCase) &&
            !raw.StartsWith("%APPDATA%",      StringComparison.OrdinalIgnoreCase) &&
            !raw.StartsWith("%USERPROFILE%",  StringComparison.OrdinalIgnoreCase))
            return null;

        // Normalise to backslashes and strip trailing separator
        var normalised = raw.Replace('/', '\\').TrimEnd('\\');

        // Strip footnote markers like "[Note 2]" that PCGW appends
        normalised = System.Text.RegularExpressions.Regex.Replace(normalised, @"\s*\[Note\s*\d+\].*$", "",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase).TrimEnd('\\');

        // Strip placeholder segments like <user-id> — path can't be resolved
        if (normalised.Contains('<') && normalised.Contains('>'))
            return null;

        // If the last segment is a filename (has a file extension), strip it to get the folder
        var lastSegment = normalised.Split('\\').LastOrDefault() ?? "";
        if (System.Text.RegularExpressions.Regex.IsMatch(lastSegment, @"\.[a-zA-Z0-9]{2,5}$"))
        {
            // Strip the filename — keep the folder
            var folderPath = normalised.Substring(0, normalised.Length - lastSegment.Length).TrimEnd('\\');
            if (string.IsNullOrWhiteSpace(folderPath)) return null;
            normalised = folderPath;
        }

        // Reject paths that are clearly save data, not config
        if (normalised.Contains("SaveGames", StringComparison.OrdinalIgnoreCase) ||
            normalised.Contains("\\Saves\\", StringComparison.OrdinalIgnoreCase))
            return null;

        // Reject UWP package storage paths — these are save/sync data, not config folders
        if (normalised.Contains("\\Packages\\", StringComparison.OrdinalIgnoreCase) ||
            normalised.Contains("\\wgs",         StringComparison.OrdinalIgnoreCase))
            return null;

        // Reject paths with parent-directory traversal (..) — can't be safely expanded
        if (normalised.Contains(".."))
            return null;

        // Reject obviously non-Windows paths (Steam compat, Linux, pfx)
        if (normalised.Contains("steamapps", StringComparison.OrdinalIgnoreCase) ||
            normalised.Contains("pfx",        StringComparison.OrdinalIgnoreCase))
            return null;

        return string.IsNullOrWhiteSpace(normalised) ? null : normalised;
    }

    private void SaveApiCacheToDisk()
    {
        try
        {
            var dir = Path.GetDirectoryName(ApiCachePath)!;
            Directory.CreateDirectory(dir);
            var json = System.Text.Json.JsonSerializer.Serialize(_apiInfoCache, s_writeOptions);
            FileHelper.WriteAllTextWithRetry(ApiCachePath, json, "PcgwService.SaveApiCache");
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[PcgwService.SaveApiCache] Write failed — {ex.Message}");
        }
    }
}
