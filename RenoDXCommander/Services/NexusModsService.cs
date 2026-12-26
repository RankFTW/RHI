using System.Text.Json;
using RenoDXCommander.Models;

namespace RenoDXCommander.Services;

/// <summary>
/// Fetches the Nexus Mods game catalogue, caches it to disk with a 24-hour TTL,
/// builds a normalized-name lookup dictionary, and resolves per-game URLs.
/// </summary>
public class NexusModsService : INexusModsService
{
    private readonly HttpClient _http;
    private readonly IGameDetectionService _gameDetection;

    private const string GamesJsonUrl = "https://data.nexusmods.com/file/nexus-data/games.json";

    private static readonly string CachePath = RhiPaths.Combine("nexus_games.json");

    private static readonly TimeSpan CacheTtl = TimeSpan.FromHours(24);

    /// <summary>Normalized game name → nexusmods_url.</summary>
    private Dictionary<string, string> _lookup = new(StringComparer.Ordinal);

    public NexusModsService(HttpClient http, IGameDetectionService gameDetection)
    {
        _http = http;
        _gameDetection = gameDetection;
    }

    /// <inheritdoc />
    public async Task InitAsync()
    {
        bool cacheFresh = false;
        try
        {
            if (File.Exists(CachePath))
            {
                var lastWrite = File.GetLastWriteTimeUtc(CachePath);
                cacheFresh = (DateTime.UtcNow - lastWrite) < CacheTtl;
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[NexusModsService.InitAsync] Cache freshness check failed — {ex.Message}");
        }

        if (cacheFresh && TryLoadDictionaryFromDisk())
        {
            CrashReporter.Log("[NexusModsService.InitAsync] Cache is fresh, skipping fetch");
            CrashReporter.Log($"[NexusModsService.InitAsync] Built dictionary with {_lookup.Count} entries");
            return;
        }

        // Fetch from network as raw UTF-8 bytes (no 3.8 MB UTF-16 string or 6,211 NexusModsGame objects).
        byte[]? bytes = null;
        try
        {
            bytes = await _http.GetByteArrayAsync(GamesJsonUrl).ConfigureAwait(false);
            CrashReporter.Log("[NexusModsService.InitAsync] Fetched games.json from Nexus Mods");

            var dict = BuildDictionaryFromUtf8(bytes);
            _lookup = dict;
            CrashReporter.Log($"[NexusModsService.InitAsync] Built dictionary with {_lookup.Count} entries");

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(CachePath)!);
                await File.WriteAllBytesAsync(CachePath, bytes).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[NexusModsService.InitAsync] Cache write failed — {ex.Message}");
            }
            return;
        }
        catch (Exception ex)
        {
            CrashReporter.Log(bytes == null
                ? $"[NexusModsService.InitAsync] Fetch failed — {ex.Message}"
                : $"[NexusModsService.InitAsync] JSON parse failed — {ex.Message}");
        }

        // Fallback to disk cache if fetch or parse failed.
        if (!TryLoadDictionaryFromDisk())
            CrashReporter.Log("[NexusModsService.InitAsync] No cache available — Nexus link resolution disabled");
        else
            CrashReporter.Log($"[NexusModsService.InitAsync] Built dictionary with {_lookup.Count} entries");
    }

    /// <inheritdoc />
    public string? ResolveUrl(string gameName, RemoteManifest? manifest)
    {
        // 1. Manifest override (highest priority).
        if (manifest?.NexusUrlOverrides != null
            && manifest.NexusUrlOverrides.TryGetValue(gameName, out var overrideUrl)
            && !string.IsNullOrEmpty(overrideUrl))
        {
            return overrideUrl;
        }

        // 2. Dictionary lookup by normalized name.
        var normalized = _gameDetection.NormalizeName(gameName);
        if (!string.IsNullOrEmpty(normalized)
            && _lookup.TryGetValue(normalized, out var url))
        {
            return url;
        }

        // 3. No match.
        return null;
    }

    /// <summary>
    /// Builds the normalized-name → URL lookup dictionary from parsed entries.
    /// First entry wins when multiple entries share the same normalized name.
    /// </summary>
    internal void BuildDictionary(List<NexusModsGame> entries)
    {
        var dict = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            var key = _gameDetection.NormalizeName(entry.Name);
            if (!string.IsNullOrEmpty(key))
                dict.TryAdd(key, entry.NexusmodsUrl);
        }
        _lookup = dict;
    }

    /// <summary>Streams a games.json UTF-8 buffer directly into the normalized lookup dictionary.</summary>
    internal Dictionary<string, string> BuildDictionaryFromUtf8(ReadOnlySpan<byte> utf8Json)
    {
        if (utf8Json.Length >= 3 && utf8Json[0] == 0xEF && utf8Json[1] == 0xBB && utf8Json[2] == 0xBF)
            utf8Json = utf8Json[3..];
        var reader = new Utf8JsonReader(utf8Json);
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartArray)
            throw new JsonException("Expected JSON array for Nexus games catalogue.");

        var dict = new Dictionary<string, string>(6500, StringComparer.Ordinal);
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (reader.TokenType != JsonTokenType.StartObject) { reader.Skip(); continue; }
            string? name = null;
            string? url = null;
            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                if (reader.TokenType != JsonTokenType.PropertyName) continue;
                if (reader.ValueTextEquals("name"u8))
                {
                    if (reader.Read()) name = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
                }
                else if (reader.ValueTextEquals("nexusmods_url"u8))
                {
                    if (reader.Read()) url = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
                }
                else
                {
                    if (reader.Read()) reader.Skip();
                }
            }
            if (!string.IsNullOrEmpty(name) && url != null)
            {
                var key = _gameDetection.NormalizeName(name);
                if (!string.IsNullOrEmpty(key))
                    dict.TryAdd(key, url);
            }
        }
        return dict;
    }

    private bool TryLoadDictionaryFromDisk()
    {
        try
        {
            if (!File.Exists(CachePath)) return false;
            var bytes = File.ReadAllBytes(CachePath);
            _lookup = BuildDictionaryFromUtf8(bytes);
            return true;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[NexusModsService.TryLoadDictionaryFromDisk] Read failed — {ex.Message}");
            return false;
        }
    }
}
