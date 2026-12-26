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
    private static readonly ConcurrentDictionary<string, (string Json, List<string> Shaders, List<string> Textures)>
        s_packFileListCache = new(StringComparer.OrdinalIgnoreCase);

    private static (List<string> Shaders, List<string> Textures) GetParsedPackFiles(string packId, string json)
    {
        if (s_packFileListCache.TryGetValue(packId, out var cached)
            && string.Equals(cached.Json, json, StringComparison.Ordinal))
            return (cached.Shaders, cached.Textures);

        var files = JsonSerializer.Deserialize<List<string>>(json) ?? new();
        var shaders = new List<string>();
        var textures = new List<string>();
        var shadersPrefix = "Shaders" + Path.DirectorySeparatorChar;
        var texturesPrefix = "Textures" + Path.DirectorySeparatorChar;
        foreach (var rel in files)
        {
            if (rel.StartsWith(shadersPrefix, StringComparison.OrdinalIgnoreCase))
                shaders.Add(rel.Substring(shadersPrefix.Length));
            else if (rel.StartsWith(texturesPrefix, StringComparison.OrdinalIgnoreCase))
                textures.Add(rel.Substring(texturesPrefix.Length));
        }

        s_packFileListCache[packId] = (json, shaders, textures);
        return (shaders, textures);
    }

    /// <summary>
    /// Desired contents of a managed reshade-shaders folder:
    /// relative path inside reshade-shaders ("Shaders\x.fx", "Textures\y.png") → staged source file + metadata.
    /// </summary>
    private sealed class ShaderFolderPlan : Dictionary<string, (string Source, long Length, DateTime WriteUtc)>
    {
        public ShaderFolderPlan() : base(StringComparer.OrdinalIgnoreCase) { }

        public void Add(string subFolder, string rel, string source)
        {
            var fi = new FileInfo(source);
            if (!fi.Exists) return;
            this[Path.Combine(subFolder, rel.Replace('/', '\\'))] = (source, fi.Length, fi.LastWriteTimeUtc);
        }
    }

    /// <summary>Same file set DeployPacksIfAbsent copies: recorded pack files minus exclusions, plus ReShade headers.</summary>
    private void AddPackFiles(ShaderFolderPlan plan, IEnumerable<string> packIds,
        Dictionary<string, HashSet<string>>? fileExclusions)
    {
        var shaders = new List<string>();
        var textures = new List<string>();
        var d = ReadSettings();

        foreach (var pack in PacksForIds(ExpandDependencies(packIds)))
        {
            try
            {
                if (!d.TryGetValue(FileListKey(pack.Id), out var json) || string.IsNullOrEmpty(json)) continue;
                var (packShaders, packTextures) = GetParsedPackFiles(pack.Id, json);
                HashSet<string>? excluded = null;
                fileExclusions?.TryGetValue(pack.Id, out excluded);
                if (excluded != null && excluded.Count > 0)
                {
                    foreach (var relSub in packShaders)
                        if (!excluded.Contains(Path.GetFileName(relSub)))
                            shaders.Add(relSub);
                }
                else
                {
                    shaders.AddRange(packShaders);
                }
                textures.AddRange(packTextures);
            }
            catch (JsonException ex) { CrashReporter.Log($"[ShaderPackService.AddPackFiles] Bad file record for '{pack.Id}' — {ex.Message}"); }
        }

        if (shaders.Count == 0 && textures.Count == 0) return;
        EnsureReShadeHeaders(shaders);
        foreach (var rel in shaders)  plan.Add("Shaders",  rel, Path.Combine(ShadersDir, rel));
        foreach (var rel in textures) plan.Add("Textures", rel, Path.Combine(TexturesDir, rel));
    }

    /// <summary>Files from the user's Custom\Shaders and Custom\Textures folders, minus excluded leaf names.</summary>
    private void AddCustomFiles(ShaderFolderPlan plan, HashSet<string>? excludedLeafNames)
    {
        void AddDir(string srcDir, string subFolder)
        {
            if (!Directory.Exists(srcDir)) return;
            foreach (var file in Directory.EnumerateFiles(srcDir, "*", SearchOption.AllDirectories))
            {
                if (excludedLeafNames != null && excludedLeafNames.Contains(Path.GetFileName(file))) continue;
                plan.Add(subFolder, Path.GetRelativePath(srcDir, file), file);
            }
        }
        AddDir(CustomShadersDir, "Shaders");
        AddDir(CustomTexturesDir, "Textures");
    }

    /// <summary>Excluded leaf names for the custom-files pack (base key plus per-folder keys).</summary>
    private static HashSet<string> CustomFileExclusions(Dictionary<string, HashSet<string>>? fileExclusions)
    {
        var excluded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (fileExclusions == null) return excluded;
        foreach (var kv in fileExclusions)
            if (kv.Key.Equals(CustomFilePackId, StringComparison.OrdinalIgnoreCase)
                || kv.Key.StartsWith(CustomFilePackId + "_", StringComparison.OrdinalIgnoreCase))
                excluded.UnionWith(kv.Value);
        return excluded;
    }

    /// <summary>
    /// Makes gameDir\reshade-shaders match <paramref name="plan"/>: copies missing or changed files,
    /// deletes anything else (the folder is RHI-managed, so everything in it is ours), keeps the marker.
    /// Uses a single WIN32_FIND_DATA enumeration pass — no per-file File.Exists / FileInfo stats when unchanged.
    /// </summary>
    private void MirrorManagedFolder(string gameDir, ShaderFolderPlan plan)
    {
        var root = Path.Combine(gameDir, GameReShadeShaders);
        int copied = 0, removed = 0, failed = 0;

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
            try
            {
                if (existingFiles.TryGetValue(rel, out var ex)
                    && !IsFileStaleWithMetadata(src.Source, src.Length, src.WriteUtc, dest, ex.Length, ex.WriteUtc))
                    continue;
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(src.Source, dest, overwrite: true);
                copied++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failed++;
                CrashReporter.Log($"[ShaderPackService.Mirror] Copy '{rel}' to '{gameDir}' failed — {ex.Message}");
            }
        }

        foreach (var (rel, ex) in existingFiles)
        {
            if (plan.ContainsKey(rel)) continue;
            try { File.Delete(ex.FullPath); removed++; }
            catch (Exception err) when (err is IOException or UnauthorizedAccessException)
            {
                failed++;
                CrashReporter.Log($"[ShaderPackService.Mirror] Remove '{rel}' from '{gameDir}' failed — {err.Message}");
            }
        }

        if (existingDirs.Count > 0)
            RemoveEmptySubfolders(root, existingDirs);

        if (!hasShadersDir) Directory.CreateDirectory(Path.Combine(root, "Shaders"));
        if (!hasTexturesDir) Directory.CreateDirectory(Path.Combine(root, "Textures"));
        if (!sawMarker) WriteMarker(gameDir);

        if (copied > 0 || removed > 0 || failed > 0)
            CrashReporter.Log($"[ShaderPackService.Mirror] '{gameDir}': {copied} copied, {removed} removed, {failed} failed ({plan.Count} files wanted)");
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
