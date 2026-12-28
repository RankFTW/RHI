namespace RenoDXCommander.Services;

/// <summary>
/// Outcome of a shader folder synchronisation pass.
/// Reports the exact busy packs and shared header suppliers skipped during the pass so an
/// awaited on-demand deployment can wait on those specific locks and retry without using
/// <c>deferPruning</c> (which is also set by persistent metadata uncertainty).
/// </summary>
public sealed class ShaderSyncResult
{
    public IReadOnlyList<string> SkippedBusyPacks { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> SkippedBusyHeaderSuppliers { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> FailedCopies { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Problems { get; init; } = Array.Empty<string>();
    public int Attempts { get; init; } = 1;
    public bool HasBusySkips => SkippedBusyPacks.Count > 0 || SkippedBusyHeaderSuppliers.Count > 0;
    public bool HasCopyFailures => FailedCopies.Count > 0;
    public bool Completed => !HasBusySkips && !HasCopyFailures && Problems.Count == 0;

    public static ShaderSyncResult Failed(string reason) => new() { Problems = [reason] };

    public string FormatIncompleteReason()
    {
        var parts = Problems.Take(5).ToList();
        var busy = SkippedBusyPacks
            .Concat(SkippedBusyHeaderSuppliers)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (busy.Count > 0)
            parts.Add($"packs remained busy: {string.Join(", ", busy)}");
        if (FailedCopies.Count > 0)
            parts.Add($"failed to copy {FailedCopies.Count} file(s): {string.Join(", ", FailedCopies.Take(5))}");
        return parts.Count == 0
            ? "Shader sync did not complete."
            : $"Shader sync incomplete — {string.Join("; ", parts)}";
    }
}

/// <summary>
/// Downloads, extracts, and deploys HDR ReShade shader packs.
/// </summary>
public interface IShaderPackService
{
    /// <summary>
    /// Exposes pack metadata for the picker UI — returns every known pack's Id and DisplayName.
    /// </summary>
    IReadOnlyList<(string Id, string DisplayName, ShaderPackService.PackCategory Category)> AvailablePacks { get; }

    /// <summary>
    /// Returns the short description for a pack, or null if none is set.
    /// </summary>
    string? GetPackDescription(string packId);

    /// <summary>
    /// Returns the repository webpage URL (e.g. GitHub / GitLab) for a pack, or null if none can be derived.
    /// </summary>
    string? GetPackRepoUrl(string packId);

    /// <summary>
    /// Returns the IDs of packs that the given pack requires (dependencies).
    /// Returns empty if the pack has no dependencies.
    /// </summary>
    string[] GetRequiredPacks(string packId);

    /// <summary>
    /// Expands a set of pack IDs to include all transitive dependencies.
    /// </summary>
    IEnumerable<string> ExpandPackDependencies(IEnumerable<string> packIds);

    Task EnsureLatestAsync(IProgress<string>? progress = null);

    /// <summary>
    /// Downloads and extracts only the specified packs (on-demand).
    /// Packs that are already cached are skipped.
    /// </summary>
    Task EnsurePacksAsync(IEnumerable<string> packIds, IProgress<string>? progress = null);

    /// <summary>Checks only already-downloaded packs for updates (used when "Download all shaders" is off).</summary>
    Task EnsureDownloadedPacksAsync(IProgress<string>? progress = null);

    /// <summary>Checks packs added or changed by the manifest (call after ApplyManifestOverrides).</summary>
    Task EnsureManifestPacksAsync(bool includeNotDownloaded, IProgress<string>? progress = null);

    /// <summary>
    /// Returns true if the given pack's files are already cached locally
    /// (downloaded and extracted to the staging directory).
    /// </summary>
    bool IsPackCached(string packId);

    /// <summary>One archive listing and settings snapshot for the full pack catalogue.</summary>
    Task<Dictionary<string, (bool IsCached, HashSet<string> Exclusions)>> GetAllPackCacheStatesAsync();

    /// <summary>
    /// Returns true if the given pack's files are already cached locally (async-safe version).
    /// </summary>
    Task<bool> IsPackCachedAsync(string packId);

    void DeployToGameFolder(string gameDir, IEnumerable<string>? packIds = null,
        Dictionary<string, HashSet<string>>? fileExclusions = null);

    void RemoveFromGameFolder(string gameDir);

    bool IsManagedByRdxc(string gameDir);

    void RestoreOriginalIfPresent(string gameDir);

    void SyncGameFolder(string gameDir, IEnumerable<string>? selectedPackIds = null,
        Dictionary<string, HashSet<string>>? fileExclusions = null);

    /// <summary>
    /// Ensures the requested packs are staged (when <paramref name="ensurePacks"/> is true) and
    /// synchronises <paramref name="gameDir"/>, waiting and retrying if a concurrent pack or
    /// header-supplier lock is acquired between the wait and the sync.
    /// </summary>
    Task<ShaderSyncResult> SyncGameFolderAndAwaitAsync(
        string gameDir,
        IEnumerable<string>? selectedPackIds = null,
        Dictionary<string, HashSet<string>>? fileExclusions = null,
        bool ensurePacks = true,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default);

    // ── Per-file include dependency map ──────────────────────────────────────────

    /// <summary>
    /// Scans all .fx and .fxh files in the staging Shaders directory and builds a map of
    /// filename → set of filenames it directly #includes (relative filename only, no path).
    /// Result is cached in-memory after first call; cleared on pack update.
    /// </summary>
    Dictionary<string, HashSet<string>> BuildIncludeMap();

    /// <summary>Clears the cached include map so it is rebuilt on the next call.</summary>
    void ClearIncludeCache();

    /// <summary>Returns all .fx filenames (leaf names) belonging to the given pack IDs, from the staging dir.</summary>
    IReadOnlyList<string> GetPackShaderFiles(IEnumerable<string> packIds);

    // ── Per-file exclusion storage ────────────────────────────────────────────────

    /// <summary>Gets the set of shader filenames explicitly excluded by the user for this pack.</summary>
    HashSet<string> GetExcludedFiles(string packId);

    /// <summary>Gets the set of shader filenames explicitly excluded by the user for this pack (async-safe version).</summary>
    Task<HashSet<string>> GetExcludedFilesAsync(string packId);

    /// <summary>Clears the settings.json registration entries for a pack (async-safe version).</summary>
    Task ClearPackRegistrationAsync(string packId);

    void SetExcludedFiles(string packId, IEnumerable<string> excluded);

    /// <summary>
    /// Scans the pack's staging subfolder and records all found files in settings.json.
    /// Used after importing shader files from an archive.
    /// </summary>
    void RecordExtractedFilesFromDir(string packId);
}
