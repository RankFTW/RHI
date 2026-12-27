// NexusUpdateService.cs — Checks Nexus Mods GraphQL v2 API for mod updates.
// No API key required. Uses legacyModsByDomain query with gameDomain + modId.

using RenoDXCommander.Models;
using RenoDXCommander.ViewModels;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace RenoDXCommander.Services;

public interface INexusUpdateService
{
    /// <summary>
    /// Checks all tracked Nexus mods for updates. Returns a dictionary of
    /// game names that have Nexus updates available.
    /// </summary>
    Task<HashSet<string>> CheckForUpdatesAsync(
        IReadOnlyList<(string GameName, string NexusUrl, string? InstalledVersion)> modsToCheck);

    /// <summary>Resets the baseline for a game (called when the mod is installed/updated).</summary>
    void ResetBaseline(string gameName);
    void ResetBaselines(IEnumerable<string> keys);
    bool HasCachedUpdate(string key);

    /// <summary>Clears a stored update flag (the mod was found up to date some other way). No-op when not flagged.</summary>
    void ClearUpdate(string gameName);

    /// <summary>Returns game names that have a persisted update flag (for restoring on restart).</summary>
    HashSet<string> GetCachedUpdates();

    /// <summary>Loads baselines from disk.</summary>
    void LoadBaselines();

    /// <summary>Saves baselines to disk.</summary>
    void SaveBaselines();
}

public class NexusUpdateService : INexusUpdateService
{
    private readonly HttpClient _http;
    private readonly ICrashReporter _crashReporter;
    internal static string Key(GameCardViewModel card) => GameKey.FromCard(card.GameName, card.Source).ToKey();

    private readonly object _baselineLock = new();
    private Dictionary<string, NexusBaseline> _baselines = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Cached mod summaries from the last Nexus check. Key = game name, Value = summary text.</summary>
    public Dictionary<string, string> ModSummaries { get; } = new(StringComparer.OrdinalIgnoreCase);

    private static readonly string BaselinesPath = RhiPaths.Combine("nexus_baselines.json");

    private static readonly Regex NexusUrlPattern = new(
        @"nexusmods\.com/([^/]+)/mods/(\d+)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public NexusUpdateService(HttpClient http, ICrashReporter crashReporter)
    {
        _http = http;
        _crashReporter = crashReporter;
    }

    public void LoadBaselines()
    {
        try
        {
            if (File.Exists(BaselinesPath))
            {
                var json = File.ReadAllText(BaselinesPath);
                _baselines = new(JsonSerializer.Deserialize<Dictionary<string, NexusBaseline>>(json)
                    ?? new(), StringComparer.OrdinalIgnoreCase);
                _crashReporter.Log($"[NexusUpdateService.LoadBaselines] Loaded {_baselines.Count} baselines");
            }
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[NexusUpdateService.LoadBaselines] Failed — {ex.Message}");
            _baselines = new(StringComparer.OrdinalIgnoreCase);
        }
    }

    public void SaveBaselines()
    {
        lock (_baselineLock) SaveLocked();
    }

    private void SaveLocked()
    {
        try
        {
            var dir = Path.GetDirectoryName(BaselinesPath);
            if (dir != null) Directory.CreateDirectory(dir);
            var json = JsonSerializer.Serialize(_baselines, new JsonSerializerOptions { WriteIndented = true });
            FileHelper.WriteAllTextAtomic(BaselinesPath, json, "NexusUpdateService.SaveBaselines");
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[NexusUpdateService.SaveBaselines] Failed — {ex.Message}");
        }
    }

    // Old files keyed RenoDX and Premium Luma by name, and Nexus-only Luma by Luma|name.
    // Copy a legacy record on first use so acknowledging one store cannot clear a sibling.
    private static string LegacyKey(string key)
    {
        if (key.StartsWith("PremiumLuma|", StringComparison.OrdinalIgnoreCase))
            return GameKey.Parse(key["PremiumLuma|".Length..]).Name;
        return GameKey.Parse(key).Name;
    }

    private NexusBaseline? FindOrMigrate(string key)
    {
        if (_baselines.TryGetValue(key, out var exact)) return exact;
        if (!_baselines.TryGetValue(LegacyKey(key), out var old)) return null;
        return _baselines[key] = new NexusBaseline
        {
            Domain = old.Domain, ModId = old.ModId, LastKnownUpdate = old.LastKnownUpdate,
            InstalledVersion = old.InstalledVersion, HasUpdate = old.HasUpdate, FileId = old.FileId
        };
    }

    public bool HasCachedUpdate(string key)
    {
        lock (_baselineLock)
            return (_baselines.GetValueOrDefault(key) ?? _baselines.GetValueOrDefault(LegacyKey(key)))?.HasUpdate == true;
    }

    public void ResetBaseline(string gameName) => ResetBaselines([gameName]);

    public void ResetBaselines(IEnumerable<string> keys)
    {
        lock (_baselineLock)
        {
            bool changed = false;
            var now = DateTime.UtcNow.ToString("o");
            foreach (var key in keys.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (FindOrMigrate(key) is not { } baseline) continue;
                baseline.LastKnownUpdate = now;
                baseline.HasUpdate = false;
                changed = true;
            }
            if (changed) SaveLocked();
        }
    }

    public void ClearUpdate(string gameName)
    {
        lock (_baselineLock)
            if (HasCachedUpdate(gameName)) ResetBaseline(gameName);
    }

    /// <summary>
    /// Fetches the Nexus mod summary for a single game on-demand (for the Info button).
    /// </summary>
    public async Task FetchSummaryAsync(string gameName, string nexusUrl)
    {
        if (ModSummaries.ContainsKey(gameName)) return;

        var match = NexusUrlPattern.Match(nexusUrl);
        if (!match.Success) return;

        var domain = match.Groups[1].Value;
        var modId = int.Parse(match.Groups[2].Value);

        try
        {
            var ids = new[] { new { gameDomain = domain, modId } };
            var payload = new
            {
                query = @"
                    query legacyModsByDomain($ids: [CompositeDomainWithIdInput!]!) {
                      legacyModsByDomain(ids: $ids) {
                        nodes { modId summary }
                      }
                    }",
                variables = new { ids }
            };

            var jsonPayload = JsonSerializer.Serialize(payload);
            var content = new StringContent(jsonPayload, Encoding.UTF8, "application/json");
            var response = await _http.PostAsync("https://api.nexusmods.com/v2/graphql", content).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return;

            var responseJson = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            var result = JsonSerializer.Deserialize<GraphQLResponse>(responseJson);
            var node = result?.Data?.LegacyModsByDomain?.Nodes?.FirstOrDefault();
            if (node != null && !string.IsNullOrWhiteSpace(node.Summary))
                ModSummaries[gameName] = node.Summary;
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[NexusUpdateService.FetchSummaryAsync] Failed for '{gameName}' — {ex.Message}");
        }
    }

    /// <summary>Returns game names that have a persisted update flag (for restoring on restart).</summary>
    public HashSet<string> GetCachedUpdates()
    {
        lock (_baselineLock)
            return _baselines.Where(kv => kv.Value.HasUpdate).Select(kv => kv.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    public async Task<HashSet<string>> CheckForUpdatesAsync(
        IReadOnlyList<(string GameName, string NexusUrl, string? InstalledVersion)> modsToCheck)
    {
        var updatedGames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (modsToCheck.Count == 0) return updatedGames;

        // Parse Nexus URLs into domain + modId pairs
        var queryItems = new List<(string GameName, string Domain, int ModId, string? InstalledVersion)>();
        foreach (var (gameName, nexusUrl, installedVersion) in modsToCheck)
        {
            var parsed = ParseNexusUrl(nexusUrl);
            if (parsed != null)
                queryItems.Add((gameName, parsed.Value.Domain, parsed.Value.ModId, installedVersion));
        }

        if (queryItems.Count == 0) return updatedGames;

        _crashReporter.Log($"[NexusUpdateService.CheckForUpdatesAsync] Checking {queryItems.Count} Nexus mod(s)...");
        _crashReporter.Log($"[NexusUpdateService.CheckForUpdatesAsync] Games: {string.Join(", ", queryItems.Select(q => $"{q.GameName} ({q.Domain}/mods/{q.ModId})"))}");

        try
        {
            // Build GraphQL request
            var ids = queryItems.DistinctBy(q => (q.Domain, q.ModId)).Select(q => new Dictionary<string, object>
            {
                { "gameDomain", q.Domain },
                { "modId", q.ModId }
            }).ToList();

            var payload = new
            {
                query = @"
                    query legacyModsByDomain($ids: [CompositeDomainWithIdInput!]!) {
                      legacyModsByDomain(ids: $ids) {
                        nodes {
                          modId
                          version
                          updatedAt
                          summary
                        }
                      }
                    }",
                variables = new { ids }
            };

            var jsonPayload = JsonSerializer.Serialize(payload);
            var content = new StringContent(jsonPayload, Encoding.UTF8, "application/json");
            var response = await _http.PostAsync("https://api.nexusmods.com/v2/graphql", content).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                _crashReporter.Log($"[NexusUpdateService.CheckForUpdatesAsync] GraphQL request failed: {response.StatusCode}");
                return updatedGames;
            }

            var responseJson = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            var result = JsonSerializer.Deserialize<GraphQLResponse>(responseJson);

            if (result?.Data?.LegacyModsByDomain?.Nodes == null)
            {
                _crashReporter.Log("[NexusUpdateService.CheckForUpdatesAsync] No nodes in response");
                return updatedGames;
            }

            // Build lookup: modId → node
            var nodeLookup = new Dictionary<int, GraphQLModNode>();
            foreach (var node in result.Data.LegacyModsByDomain.Nodes)
                nodeLookup[node.ModId] = node;

            // Compare against baselines
            lock (_baselineLock)
            {
                bool baselinesChanged = false;
                foreach (var (gameName, domain, modId, installedVersion) in queryItems)
                {
                    if (!nodeLookup.TryGetValue(modId, out var node)) continue;

                    // Cache the summary for the Info button
                    if (!string.IsNullOrWhiteSpace(node.Summary))
                        ModSummaries[LegacyKey(gameName)] = node.Summary;

                    bool migrated = !_baselines.ContainsKey(gameName);
                    var baseline = FindOrMigrate(gameName);
                    if (baseline == null)
                    {
                        // First time seeing this mod — set baseline, no update shown
                        _baselines[gameName] = new NexusBaseline
                        {
                            Domain = domain,
                            ModId = modId,
                            LastKnownUpdate = node.UpdatedAt ?? DateTime.UtcNow.ToString("o"),
                            InstalledVersion = installedVersion
                        };
                        baselinesChanged = true;
                        _crashReporter.Log($"[NexusUpdateService.CheckForUpdatesAsync] '{gameName}': first check, baseline set to {node.UpdatedAt ?? "(no date)"}");
                        continue;
                    }

                    if (migrated)
                    {
                        // A legacy version may describe a different storefront. Establish this copy's
                        // version without treating the difference as evidence of a successful install.
                        baseline.InstalledVersion = installedVersion;
                        baselinesChanged = true;
                    }

                    // Check if installed version changed (user updated the mod manually)
                    if (installedVersion != null && baseline.InstalledVersion != null
                        && !string.Equals(installedVersion, baseline.InstalledVersion, StringComparison.OrdinalIgnoreCase))
                    {
                        // Version changed (reinstalled) — reset baseline and drop the old update flag
                        baseline.LastKnownUpdate = node.UpdatedAt ?? DateTime.UtcNow.ToString("o");
                        baseline.InstalledVersion = installedVersion;
                        baseline.HasUpdate = false;
                        baselinesChanged = true;
                        _crashReporter.Log($"[NexusUpdateService.CheckForUpdatesAsync] '{gameName}': reinstalled, baseline set to {node.UpdatedAt ?? "(no date)"}");
                        continue;
                    }

                    // Update installed version tracking
                    if (installedVersion != null && baseline.InstalledVersion != installedVersion)
                    {
                        baseline.InstalledVersion = installedVersion;
                        baselinesChanged = true;
                    }

                    // Compare updatedAt against baseline
                    if (node.UpdatedAt != null && baseline.LastKnownUpdate != null)
                    {
                        if (DateTime.TryParse(node.UpdatedAt, null, System.Globalization.DateTimeStyles.RoundtripKind, out var remoteDate)
                            && DateTime.TryParse(baseline.LastKnownUpdate, null, System.Globalization.DateTimeStyles.RoundtripKind, out var baselineDate))
                        {
                            var newer = remoteDate > baselineDate;
                            _crashReporter.Log($"[NexusUpdateService.CheckForUpdatesAsync] '{gameName}': page updated {node.UpdatedAt}, baseline {baseline.LastKnownUpdate}, version {node.Version ?? "?"} → {(newer ? "update" : "up to date")}");
                            if (newer)
                            {
                                updatedGames.Add(gameName);
                                baseline.HasUpdate = true;
                                baselinesChanged = true;
                            }
                        }
                    }
                }

                if (baselinesChanged) SaveLocked();
            }

            _crashReporter.Log($"[NexusUpdateService.CheckForUpdatesAsync] Complete — {updatedGames.Count} update(s) detected");
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[NexusUpdateService.CheckForUpdatesAsync] Failed — {ex.Message}");
        }

        return updatedGames;
    }

    /// <summary>Parses a Nexus Mods URL into game domain and mod ID.</summary>
    public static (string Domain, int ModId)? ParseNexusUrl(string? url)
    {
        if (string.IsNullOrEmpty(url)) return null;
        var match = NexusUrlPattern.Match(url);
        if (!match.Success) return null;
        if (!int.TryParse(match.Groups[2].Value, out var modId)) return null;
        return (match.Groups[1].Value, modId);
    }

    // ── Response models ──────────────────────────────────────────────────────────

    private class GraphQLResponse
    {
        [JsonPropertyName("data")]
        public GraphQLData? Data { get; set; }
    }

    private class GraphQLData
    {
        [JsonPropertyName("legacyModsByDomain")]
        public GraphQLLegacyModsByDomain? LegacyModsByDomain { get; set; }
    }

    private class GraphQLLegacyModsByDomain
    {
        [JsonPropertyName("nodes")]
        public List<GraphQLModNode>? Nodes { get; set; }
    }

    private class GraphQLModNode
    {
        [JsonPropertyName("modId")]
        public int ModId { get; set; }

        [JsonPropertyName("version")]
        public string? Version { get; set; }

        [JsonPropertyName("updatedAt")]
        public string? UpdatedAt { get; set; }

        [JsonPropertyName("summary")]
        public string? Summary { get; set; }
    }
}

/// <summary>Persisted baseline for a single Nexus mod.</summary>
public class NexusBaseline
{
    [JsonPropertyName("domain")]
    public string Domain { get; set; } = "";

    [JsonPropertyName("modId")]
    public int ModId { get; set; }

    [JsonPropertyName("lastKnownUpdate")]
    public string? LastKnownUpdate { get; set; }

    [JsonPropertyName("installedVersion")]
    public string? InstalledVersion { get; set; }

    [JsonPropertyName("hasUpdate")]
    public bool HasUpdate { get; set; }

    /// <summary>
    /// The Nexus file_id that was most recently installed.
    /// Populated after a direct Nexus download; null for mods installed via drag-drop or browser.
    /// </summary>
    [JsonPropertyName("fileId")]
    public int? FileId { get; set; }
}
