// ShaderPackService.Mirror.cs — keeps an RHI-managed reshade-shaders folder in sync without
// rewriting it. SyncGameFolder runs for every ReShade game on each launch and Refresh; it used to
// delete the whole folder and copy everything back (~67 files per game, hundreds of syncs per
// session), which also pulled shaders out from under running games. The mirror produces the same
// end result but only copies missing/changed files and deletes files that no longer belong.

using System.Collections.Concurrent;
using System.Text.Json;

namespace RenoDXCommander.Services;

public partial class ShaderPackService
{
    private static readonly ConcurrentDictionary<string, (string Json, List<string> Shaders, List<string> Textures, bool HasUnrecognised)>
        s_packFileListCache = new(StringComparer.OrdinalIgnoreCase);

    private static (List<string> Shaders, List<string> Textures, bool HasUnrecognised) GetParsedPackFiles(string packId, string json)
    {
        if (s_packFileListCache.TryGetValue(packId, out var cached)
            && string.Equals(cached.Json, json, StringComparison.Ordinal))
            return (cached.Shaders, cached.Textures, cached.HasUnrecognised);

        var files = JsonSerializer.Deserialize<List<string>>(json) ?? new();
        var shaders = new List<string>();
        var textures = new List<string>();
        bool hasUnrecognised = false;
        var shadersPrefix = "Shaders" + Path.DirectorySeparatorChar;
        var texturesPrefix = "Textures" + Path.DirectorySeparatorChar;
        foreach (var raw in files)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                hasUnrecognised = true;
                continue;
            }
            var rel = raw.Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
            if (rel.StartsWith(shadersPrefix, StringComparison.OrdinalIgnoreCase))
            {
                var sub = rel.Substring(shadersPrefix.Length);
                if (string.IsNullOrWhiteSpace(sub) || FileHelper.SafeCombine(ShadersDir, sub) == null)
                    hasUnrecognised = true;
                else
                    shaders.Add(sub);
            }
            else if (rel.StartsWith(texturesPrefix, StringComparison.OrdinalIgnoreCase))
            {
                var sub = rel.Substring(texturesPrefix.Length);
                if (string.IsNullOrWhiteSpace(sub) || FileHelper.SafeCombine(TexturesDir, sub) == null)
                    hasUnrecognised = true;
                else
                    textures.Add(sub);
            }
            else
            {
                hasUnrecognised = true;
            }
        }

        s_packFileListCache[packId] = (json, shaders, textures, hasUnrecognised);
        return (shaders, textures, hasUnrecognised);
    }

    /// <summary>
    /// Desired contents of a managed reshade-shaders folder:
    /// relative path inside reshade-shaders ("Shaders\x.fx", "Textures\y.png") → staged source file + metadata.
    /// </summary>
    private sealed class ShaderFolderPlan : Dictionary<string, (string Source, long Length, DateTime WriteUtc)>
    {
        public List<string> Problems { get; } = new();
        public ShaderFolderPlan() : base(StringComparer.OrdinalIgnoreCase) { }

        public void Add(string subFolder, string rel, string source)
        {
            var fi = new FileInfo(source);
            if (!fi.Exists) { Problems.Add($"Missing source: {rel}"); return; }
            this[Path.Combine(subFolder, rel.Replace('/', '\\'))] = (source, fi.Length, fi.LastWriteTimeUtc);
        }
    }

    /// <summary>
    /// Same file set DeployPacksIfAbsent copies: recorded pack files minus exclusions, plus ReShade headers.
    /// If a selected pack is currently busy, has missing/malformed metadata, or has missing staged files:
    /// attempts local repair from the cached archive, preserves any existing deployed game copy so working
    /// shaders/textures/headers are never deleted, and sets <paramref name="deferPruning"/> when pack ownership
    /// is ambiguous (missing/malformed metadata or busy pack).
    /// </summary>
    private void AddPackFiles(ShaderFolderPlan plan, IEnumerable<string> packIds,
        Dictionary<string, HashSet<string>>? fileExclusions, string gameDir, out bool deferPruning,
        HashSet<string> skippedBusyPacks, HashSet<string> skippedBusyHeaderSuppliers)
    {
        deferPruning = false;
        var d = ReadSettings();
        var gameRsDir = Path.Combine(gameDir, GameReShadeShaders);
        var repairedPacks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var allShaders = new List<string>();
        bool anyPlanned = false;

        var expandedIds = ExpandDependencies(packIds).ToList();
        var resolvedPacks = PacksForIds(expandedIds).ToList();
        var resolvedIds = new HashSet<string>(resolvedPacks.Select(p => p.Id), StringComparer.OrdinalIgnoreCase);
        foreach (var requestedId in expandedIds)
        {
            if (!resolvedIds.Contains(requestedId))
            {
                plan.Problems.Add($"Unknown shader pack: {requestedId}");
                deferPruning = true;
                CrashReporter.Log($"[ShaderPackService.AddPackFiles] Selected pack or dependency '{requestedId}' is absent from the catalogue — deferring pruning for '{gameDir}'");
            }
        }

        foreach (var pack in resolvedPacks)
        {
            bool busy = IsPackBusy(pack.Id);
            if (busy)
            {
                deferPruning = true;
                skippedBusyPacks.Add(pack.Id);
                CrashReporter.Log($"[ShaderPackService.AddPackFiles] Pack '{pack.Id}' is currently busy — deferring pruning and skipping staging reads for '{gameDir}'");
            }

            List<string> packShaders = new();
            List<string> packTextures = new();
            bool hasUnrecognised = false;
            bool metadataOk = TryReadPackLists(d, pack.Id, out packShaders, out packTextures, out hasUnrecognised);

            if ((!metadataOk || hasUnrecognised) && !busy && repairedPacks.Add(pack.Id) && TryRepairPackFromCache(pack.Id))
            {
                d = ReadSettings();
                metadataOk = TryReadPackLists(d, pack.Id, out packShaders, out packTextures, out hasUnrecognised);
            }

            if (hasUnrecognised)
            {
                deferPruning = true;
                CrashReporter.Log($"[ShaderPackService.AddPackFiles] Pack '{pack.Id}' has unrecognised file record entries — deferring pruning for '{gameDir}'");
            }

            if (d.TryGetValue(UnverifiedRepairKey(pack.Id), out var unverifiedFlag) && unverifiedFlag == "1")
            {
                deferPruning = true;
                CrashReporter.Log($"[ShaderPackService.AddPackFiles] Pack '{pack.Id}' was repaired without a prior inventory — deferring pruning for '{gameDir}' until verified download");
            }

            if (!metadataOk)
            {
                if (!busy) plan.Problems.Add($"Unavailable shader pack: {pack.Id}");
                deferPruning = true;
                CrashReporter.Log($"[ShaderPackService.AddPackFiles] Pack '{pack.Id}' has missing or malformed metadata — deferring pruning for '{gameDir}'");
                continue;
            }

            HashSet<string>? excluded = null;
            fileExclusions?.TryGetValue(pack.Id, out excluded);

            foreach (var relSub in packShaders)
            {
                if (excluded != null && excluded.Count > 0 && excluded.Contains(Path.GetFileName(relSub)))
                    continue;
                allShaders.Add(relSub);
                if (AddStagedOrPreserveExisting(plan, pack.Id, "Shaders", relSub, ShadersDir, gameRsDir, busy, repairedPacks))
                    anyPlanned = true;
            }

            foreach (var relSub in packTextures)
            {
                if (AddStagedOrPreserveExisting(plan, pack.Id, "Textures", relSub, TexturesDir, gameRsDir, busy, repairedPacks))
                    anyPlanned = true;
            }
        }

        if (!anyPlanned && allShaders.Count == 0) return;

        var headersToEnsure = new List<string>(allShaders);
        EnsureReShadeHeaders(headersToEnsure);
        AddFrameworkHeadersSafe(plan, gameRsDir, skippedBusyHeaderSuppliers);
    }

    /// <summary>
    /// Adds shared ReShade framework headers (ReShade.fxh / ReShadeUI.fxh) to <paramref name="plan"/>.
    /// While a header-supplying pack holds an extraction lock, avoids reading the shared root headers,
    /// preserves the game's existing copies, and records the busy header suppliers in
    /// <paramref name="skippedBusyHeaderSuppliers"/> so awaited on-demand callers can wait and retry.
    /// Unrelated pack locks do not block fresh or existing deployments from receiving complete staged headers.
    /// </summary>
    private void AddFrameworkHeadersSafe(ShaderFolderPlan plan, string gameRsDir, HashSet<string> skippedBusyHeaderSuppliers)
    {
        var busySuppliers = GetBusyHeaderSuppliers();
        bool headersBusy = busySuppliers.Count > 0;
        if (!headersBusy)
            EnsureRootFrameworkHeadersFromStaging();
        bool skippedAnyHeader = false;
        foreach (var header in ReShadeHeaders)
        {
            if (plan.ContainsKey(Path.Combine("Shaders", header))) continue;
            var existingHeader = FileHelper.SafeCombine(gameRsDir, Path.Combine("Shaders", header));
            if (headersBusy)
            {
                skippedAnyHeader = true;
                if (existingHeader != null && File.Exists(existingHeader))
                    plan.Add("Shaders", header, existingHeader);
                continue;
            }
            var stagedHeader = Path.Combine(ShadersDir, header);
            if (File.Exists(stagedHeader))
                plan.Add("Shaders", header, stagedHeader);
            else if (existingHeader != null && File.Exists(existingHeader))
                plan.Add("Shaders", header, existingHeader);
        }
        if (skippedAnyHeader)
        {
            foreach (var supplierId in busySuppliers)
                skippedBusyHeaderSuppliers.Add(supplierId);
        }
    }

    private bool TryReadPackLists(IReadOnlyDictionary<string, string> settings, string packId,
        out List<string> shaders, out List<string> textures, out bool hasUnrecognised)
    {
        shaders = new List<string>();
        textures = new List<string>();
        hasUnrecognised = false;
        try
        {
            if (!settings.TryGetValue(FileListKey(packId), out var json) || string.IsNullOrEmpty(json))
                return false;
            var (s, t, unrec) = GetParsedPackFiles(packId, json);
            hasUnrecognised = unrec;
            if (s.Count == 0 && t.Count == 0) return false;
            shaders = s;
            textures = t;
            return true;
        }
        catch (JsonException ex)
        {
            CrashReporter.Log($"[ShaderPackService.AddPackFiles] Bad file record for '{packId}' — {ex.Message}");
            return false;
        }
    }

    private bool AddStagedOrPreserveExisting(ShaderFolderPlan plan, string packId, string subFolder, string relSub,
        string stagedRootDir, string gameRsDir, bool busy, HashSet<string> repairedPacks)
    {
        var existingDest = FileHelper.SafeCombine(gameRsDir, Path.Combine(subFolder, relSub));

        // Never read or copy from staging while another task holds the pack lock (mid-download/extraction):
        // preserve the game's existing working copy untouched until the next complete sync.
        if (busy)
        {
            if (existingDest != null && File.Exists(existingDest))
            {
                plan.Add(subFolder, relSub, existingDest);
                return true;
            }
            return false;
        }

        var stagedPath = FileHelper.SafeCombine(stagedRootDir, relSub);
        if (stagedPath == null) { plan.Problems.Add($"Invalid shader path: {relSub}"); return false; }

        if (!File.Exists(stagedPath) && repairedPacks.Add(packId))
            TryRepairPackFromCache(packId);

        if (File.Exists(stagedPath))
        {
            plan.Add(subFolder, relSub, stagedPath);
            return true;
        }

        // Staged source is still missing (failed download, rejected incomplete archive, or missing archive):
        // preserve the game's already-deployed copy so the mirror does not delete working files.
        if (existingDest != null && File.Exists(existingDest))
        {
            plan.Add(subFolder, relSub, existingDest);
            CrashReporter.Log($"[ShaderPackService.AddPackFiles] Preserving existing game copy of '{subFolder}\\{relSub}' (staged source missing for pack '{packId}')");
            return true;
        }

        plan.Problems.Add($"Missing {packId} file: {relSub}");
        return false;
    }

    /// <summary>
    /// Files from the user's Custom\Shaders and Custom\Textures folders.
    /// When <paramref name="selectedCustomPackIds"/> is null (<see cref="CustomShaderSentinel"/> mode),
    /// every file is included with no exclusions. Otherwise only files belonging to selected custom
    /// folder IDs (or all folders when legacy <see cref="CustomFilePackId"/> is selected) are included,
    /// honouring per-folder leaf-name exclusions.
    /// </summary>
    private void AddCustomFiles(
        ShaderFolderPlan plan,
        HashSet<string>? selectedCustomPackIds,
        Dictionary<string, HashSet<string>>? fileExclusions)
    {
        bool includeAllFolders = selectedCustomPackIds == null
            || selectedCustomPackIds.Contains(CustomFilePackId);
        HashSet<string>? legacyExcluded = null;
        if (selectedCustomPackIds != null && includeAllFolders)
            fileExclusions?.TryGetValue(CustomFilePackId, out legacyExcluded);

        void AddDir(string srcDir, string subFolder)
        {
            if (!Directory.Exists(srcDir)) return;
            foreach (var file in Directory.EnumerateFiles(srcDir, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(srcDir, file);
                if (selectedCustomPackIds != null)
                {
                    var folderId = GetCustomFolderPackId(GetCustomSubPathFolderName(rel));
                    if (!includeAllFolders && !selectedCustomPackIds.Contains(folderId))
                        continue;

                    var leafName = Path.GetFileName(file);
                    if (legacyExcluded != null && legacyExcluded.Contains(leafName))
                        continue;
                    if (fileExclusions != null
                        && fileExclusions.TryGetValue(folderId, out var folderExcluded)
                        && folderExcluded.Contains(leafName))
                        continue;
                }
                plan.Add(subFolder, rel, file);
            }
        }
        AddDir(CustomShadersDir, "Shaders");
        AddDir(CustomTexturesDir, "Textures");
    }

    /// <summary>
    /// Makes gameDir\reshade-shaders match <paramref name="plan"/>: copies missing or changed files,
    /// deletes anything else (the folder is RHI-managed, so everything in it is ours), keeps the marker.
    /// Uses a single WIN32_FIND_DATA enumeration pass — no per-file File.Exists / FileInfo stats when unchanged.
    /// </summary>
    private List<string> MirrorManagedFolder(string gameDir, ShaderFolderPlan plan, bool deferPruning, InstallFileTransaction? tx)
    {
        var root = Path.Combine(gameDir, GameReShadeShaders);
        int copied = 0, removed = 0, failed = 0;
        var failedCopies = new List<string>();

        var existingFiles = new Dictionary<string, (string FullPath, long Length, DateTime WriteUtc)>(StringComparer.OrdinalIgnoreCase);
        var existingDirs = new List<string>();
        bool hasShadersDir = false, hasTexturesDir = false, sawMarker = false;

        if (Directory.Exists(root))
        {
            var rootInfo = new DirectoryInfo(root);
            foreach (var entry in rootInfo.EnumerateFileSystemInfos("*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(root, entry.FullName);
                if (entry is DirectoryInfo)
                {
                    if (rel.Equals("Shaders", StringComparison.OrdinalIgnoreCase)) hasShadersDir = true;
                    else if (rel.Equals("Textures", StringComparison.OrdinalIgnoreCase)) hasTexturesDir = true;
                    else existingDirs.Add(entry.FullName);
                }
                else if (entry is FileInfo fi)
                {
                    if (rel.Equals(ManagedMarkerFileName, StringComparison.OrdinalIgnoreCase))
                    {
                        sawMarker = fi.Length > 0;
                        continue;
                    }
                    existingFiles[rel] = (fi.FullName, fi.Length, fi.LastWriteTimeUtc);
                }
            }
        }

        foreach (var (rel, src) in plan)
        {
            var dest = FileHelper.SafeCombine(root, rel);
            if (dest == null) { CrashReporter.Log($"[ShaderPackService.Mirror] Skipping unsafe path '{rel}'"); continue; }
            string? tmpDest = null;
            try
            {
                if (existingFiles.TryGetValue(rel, out var ex)
                    && !IsFileStaleWithMetadata(src.Source, src.Length, src.WriteUtc, dest, ex.Length, ex.WriteUtc, throwOnIoError: true))
                    continue;
                if (tx != null)
                {
                    tx.Copy(src.Source, dest);
                    copied++;
                    continue;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                // Stage via a sibling temp file so a failed read/write never truncates an existing destination file.
                tmpDest = dest + ".rhi_tmp." + Environment.CurrentManagedThreadId;
                File.Copy(src.Source, tmpDest, overwrite: true);
                File.Move(tmpDest, dest, overwrite: true);
                tmpDest = null;
                copied++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (tmpDest != null && File.Exists(tmpDest))
                {
                    try { File.Delete(tmpDest); }
                    catch (Exception cleanupEx) when (cleanupEx is IOException or UnauthorizedAccessException)
                    { CrashReporter.Log($"[ShaderPackService.Mirror] Temp file cleanup failed for '{tmpDest}' — {cleanupEx.Message}"); }
                }
                failed++;
                failedCopies.Add(rel);
                CrashReporter.Log($"[ShaderPackService.Mirror] Copy '{rel}' to '{gameDir}' failed — {ex.Message}");
            }
        }

        if (!deferPruning)
        {
            foreach (var (rel, ex) in existingFiles)
            {
                if (plan.ContainsKey(rel)) continue;
                try { if (tx == null) File.Delete(ex.FullPath); else tx.Remove(ex.FullPath); removed++; }
                catch (Exception err) when (err is IOException or UnauthorizedAccessException)
                {
                    failed++;
                    plan.Problems.Add($"Could not remove {rel}: {err.Message}");
                    CrashReporter.Log($"[ShaderPackService.Mirror] Remove '{rel}' from '{gameDir}' failed — {err.Message}");
                }
            }

            if (existingDirs.Count > 0)
                RemoveEmptySubfolders(root, existingDirs);
        }
        else
        {
            CrashReporter.Log($"[ShaderPackService.Mirror] '{gameDir}': deferred pruning due to incomplete/busy staging ({plan.Count} files planned)");
        }

        if (!hasShadersDir) Directory.CreateDirectory(Path.Combine(root, "Shaders"));
        if (!hasTexturesDir) Directory.CreateDirectory(Path.Combine(root, "Textures"));
        if (!sawMarker)
        {
            if (tx != null) tx.ProtectInPlace(Path.Combine(root, ManagedMarkerFileName));
            WriteMarker(gameDir);
            if (!IsManagedByRdxc(gameDir)) plan.Problems.Add("Could not mark the managed shader folder.");
        }

        if (copied > 0 || removed > 0 || failed > 0)
            CrashReporter.Log($"[ShaderPackService.Mirror] '{gameDir}': {copied} copied, {removed} removed, {failed} failed ({plan.Count} files wanted)");

        return failedCopies;
    }

    // Bottom-up; keeps Shaders and Textures themselves.
    private static void RemoveEmptySubfolders(string root, List<string> subDirs)
    {
        subDirs.Sort((a, b) => b.Length.CompareTo(a.Length));
        foreach (var dir in subDirs)
        {
            try
            {
                if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                CrashReporter.Log($"[ShaderPackService.Mirror] Couldn't remove empty folder '{dir}' — {ex.Message}");
            }
        }
    }
}
