// GameDetectionService.cs — Class declaration, shared helpers, engine detection, and game matching
using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using RenoDXCommander.Models;

namespace RenoDXCommander.Services;

public partial class GameDetectionService : IGameDetectionService
{
    /// <summary>
    /// Maximum directory depth for file system scans when searching for game executables.
    /// Prevents scanning deeply nested folders that are unlikely to contain game binaries.
    /// </summary>
    private const int MaxScanDepth = 4;

    /// <summary>
    /// Caches engine detection results keyed by root install path to avoid redundant file system scans
    /// on subsequent refreshes. Thread-safe for parallel detection across platforms.
    /// </summary>
    private static readonly ConcurrentDictionary<string, (string installPath, EngineType engine)> _engineCache = new(StringComparer.OrdinalIgnoreCase);

    // ── Engine + path detection ───────────────────────────────────────────────────

    /// <summary>
    /// Attempts to detect the Unreal Engine version from the game's install path.
    /// Checks CrashReportClient.exe and EpicWebHelper.exe in Engine\Binaries\Win64\.
    /// Returns a version string like "5.4" or "4.27" or null if not detectable.
    /// </summary>
    public static string? DetectUeVersion(string installPath)
    {
        if (string.IsNullOrEmpty(installPath)) return null;

        try
        {
            // Navigate up from Binaries\Win64 to find the Engine folder
            // installPath is typically {Root}\{Project}\Binaries\Win64
            var normalized = installPath.Replace('/', '\\').TrimEnd('\\');
            var parts = normalized.Split('\\');

            // Find the Binaries segment to go up from
            string? gameRoot = null;
            for (int i = parts.Length - 1; i > 0; i--)
            {
                if (parts[i].Equals("Binaries", StringComparison.OrdinalIgnoreCase))
                {
                    // Game root is typically the parent of the project folder (grandparent of Binaries)
                    // But Engine folder can be at the same level as the project folder
                    // Try multiple levels
                    for (int up = 1; up <= 3; up++)
                    {
                        if (i - up < 0) break;
                        var candidate = string.Join('\\', parts.Take(i - up + 1));
                        var engineBin = Path.Combine(candidate, "Engine", "Binaries", "Win64");
                        if (Directory.Exists(engineBin))
                        {
                            gameRoot = candidate;
                            break;
                        }
                    }
                    break;
                }
            }

            // Also try directly from installPath going up
            if (gameRoot == null)
            {
                var dir = installPath;
                for (int i = 0; i < 4; i++)
                {
                    var parent = Path.GetDirectoryName(dir);
                    if (parent == null) break;
                    var engineBin = Path.Combine(parent, "Engine", "Binaries", "Win64");
                    if (Directory.Exists(engineBin))
                    {
                        gameRoot = parent;
                        break;
                    }
                    dir = parent;
                }
            }

            if (gameRoot == null)
            {
                // No Engine folder — try shipping exe directly
                return ReadUeVersionFromShippingExe(installPath);
            }

            var engineWin64 = Path.Combine(gameRoot, "Engine", "Binaries", "Win64");

            // Try CrashReportClient.exe first
            var crashClient = Path.Combine(engineWin64, "CrashReportClient.exe");
            var version = ReadUeVersionFromExe(crashClient);
            if (version != null) return version;

            // Try CrashReportClient-Win64-Shipping.exe (some games use this name)
            var crashClientShipping = Path.Combine(engineWin64, "CrashReportClient-Win64-Shipping.exe");
            version = ReadUeVersionFromExe(crashClientShipping);
            if (version != null) return version;

            // Try Build.version JSON file (common in UE4 games)
            var buildVersionPath = Path.Combine(gameRoot, "Engine", "Build", "Build.version");
            version = ReadBuildVersionJson(buildVersionPath);
            if (version != null) return version;

            // Fallback: check the game's shipping exe version
            version = ReadUeVersionFromShippingExe(installPath);
            if (version != null) return version;

            return null;
        }
        catch
        {
            return null;
        }
    }

    private static string? ReadUeVersionFromExe(string exePath)
    {
        if (!File.Exists(exePath)) return null;
        try
        {
            var info = System.Diagnostics.FileVersionInfo.GetVersionInfo(exePath);
            if (info.FileMajorPart >= 4 && info.FileMajorPart <= 6)
            {
                // Return "Major.Minor.Patch" format (e.g. "5.4.3", "4.27.2")
                if (info.FileBuildPart > 0)
                    return $"{info.FileMajorPart}.{info.FileMinorPart}.{info.FileBuildPart}";
                return $"{info.FileMajorPart}.{info.FileMinorPart}";
            }
        }
        catch (Exception) { /* probe on game exe, runs per game each scan; unreadable = unknown UE version */ }
        return null;
    }

    private static string? ReadBuildVersionJson(string buildVersionPath)
    {
        if (!File.Exists(buildVersionPath)) return null;
        try
        {
            var json = File.ReadAllText(buildVersionPath);
            var doc = System.Text.Json.JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.TryGetProperty("MajorVersion", out var major) &&
                root.TryGetProperty("MinorVersion", out var minor))
            {
                int maj = major.GetInt32();
                int min = minor.GetInt32();
                if (maj >= 4 && maj <= 6)
                {
                    if (root.TryGetProperty("PatchVersion", out var patch) && patch.GetInt32() > 0)
                        return $"{maj}.{min}.{patch.GetInt32()}";
                    return $"{maj}.{min}";
                }
            }
        }
        catch (Exception) { /* probe, runs per game each scan; missing/malformed Build.version = unknown UE version */ }
        return null;
    }

    /// <summary>
    /// Reads the UE version from the game's shipping executable (*-Shipping.exe or largest exe).
    /// Many UE games have the engine version baked into the exe's FileVersion.
    /// </summary>
    private static string? ReadUeVersionFromShippingExe(string installPath)
    {
        if (string.IsNullOrEmpty(installPath) || !Directory.Exists(installPath)) return null;
        try
        {
            // Look for *-Shipping.exe first (standard UE naming)
            var shippingExe = Directory.EnumerateFiles(installPath, "*-Shipping.exe", SearchOption.TopDirectoryOnly)
                .FirstOrDefault();
            if (shippingExe != null)
            {
                var ver = ReadUeVersionFromExe(shippingExe);
                if (ver != null) return ver;
            }

            // Fallback: largest exe in the folder (likely the game exe)
            var largestExe = Directory.EnumerateFiles(installPath, "*.exe", SearchOption.TopDirectoryOnly)
                .Where(f => !Path.GetFileName(f).StartsWith("Crash", StringComparison.OrdinalIgnoreCase)
                         && !Path.GetFileName(f).StartsWith("Unins", StringComparison.OrdinalIgnoreCase)
                         && !Path.GetFileName(f).Contains("UnityCrash", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(f => new FileInfo(f).Length)
                .FirstOrDefault();
            if (largestExe != null)
                return ReadUeVersionFromExe(largestExe);
        }
        catch (Exception) { /* probe, runs per game each scan; inaccessible folder = unknown UE version */ }
        return null;
    }

    public (string installPath, EngineType engine) DetectEngineAndPath(string rootPath)
    {
        // Check cache first to avoid redundant file system scans
        if (_engineCache.TryGetValue(rootPath, out var cached))
            return cached;

        var result = DetectEngineAndPathCore(rootPath);
        _engineCache.TryAdd(rootPath, result);
        return result;
    }

    /// <summary>
    /// Clears the in-memory engine detection cache.
    /// Called on full rescan so games that were scanned during a partial download
    /// get re-detected with the now-complete file structure.
    /// </summary>
    public void ClearEngineCache() => _engineCache.Clear();

    /// <inheritdoc />
    public string DetectExeFolder(string rootPath) => FindShallowExeFolder(rootPath) ?? rootPath;

    private (string installPath, EngineType engine) DetectEngineAndPathCore(string rootPath)
    {
        // --- Unreal Engine (UE4/5) ---
        // Find Binaries\Win64 or Binaries\WinGDK that is NOT inside an Engine folder.
        // This is where ReShade and the .addon64 must be placed.
        var uePath = FindUEBinariesFolder(rootPath);
        if (uePath != null)
        {
            // Distinguish UE4/5 (has *Shipping*.exe) from UE3 (plain exe only).
            // RenoDX addon support requires UE4+; UE3 games cannot use it.
            if (IsUnrealLegacy(rootPath))
                return (uePath, EngineType.UnrealLegacy);
            return (uePath, EngineType.Unreal);
        }

        // Also catch UE3 games whose Binaries may not match UE4 layout (Binaries\Win32 only)
        if (IsUnrealLegacy(rootPath))
        {
            var exeFolderLegacy = FindShallowExeFolder(rootPath);
            return (exeFolderLegacy ?? rootPath, EngineType.UnrealLegacy);
        }

        // --- Unity ---
        // UnityPlayer.dll is always next to the exe (root or 1 level deep)
        var unityPlayer = FindFileShallow(rootPath, "UnityPlayer.dll", maxDepth: MaxScanDepth / 2);
        if (unityPlayer != null)
            return (Path.GetDirectoryName(unityPlayer)!, EngineType.Unity);

        // Additional Unity detection: Mono folder, MonoBleedingEdge folder, il2cpp file, or GameAssembly.dll
        // Some Unity games (especially IL2CPP builds) may not have UnityPlayer.dll in the base folder
        if (IsUnityGame(rootPath))
        {
            var unityExeFolder = FindShallowExeFolder(rootPath);
            return (unityExeFolder ?? rootPath, EngineType.Unity);
        }

        // --- RE Engine ---
        // re_chunk_000.pak is the signature file for all RE Engine games
        var reChunk = FindFileShallow(rootPath, "re_chunk_000.pak", maxDepth: MaxScanDepth / 2);
        if (reChunk != null)
        {
            var reExeFolder = FindShallowExeFolder(rootPath);
            return (reExeFolder ?? rootPath, EngineType.REEngine);
        }

        // --- Generic fallback ---
        var exeFolder = FindShallowExeFolder(rootPath);
        return (exeFolder ?? rootPath, EngineType.Unknown);
    }

    /// <summary>
    /// Returns true if the game folder contains Unity-specific markers other than UnityPlayer.dll.
    /// Covers IL2CPP builds and other Unity configurations that don't ship UnityPlayer.dll in the root.
    /// Checks for: Mono folder, MonoBleedingEdge folder, il2cpp folder/file, GameAssembly.dll
    /// </summary>
    private bool IsUnityGame(string root)
    {
        try
        {
            // Check for Mono folder (classic Unity Mono scripting backend)
            if (Directory.Exists(Path.Combine(root, "Mono"))) return true;
            // Check for MonoBleedingEdge folder (Unity 2017+)
            if (Directory.Exists(Path.Combine(root, "MonoBleedingEdge"))) return true;
            // Check for il2cpp folder (Unity IL2CPP build)
            if (Directory.Exists(Path.Combine(root, "il2cpp"))) return true;
            // Check for GameAssembly.dll (Unity IL2CPP build marker)
            if (FindFileShallow(root, "GameAssembly.dll", maxDepth: MaxScanDepth / 2) != null) return true;
            // Check one level deep for these markers (game data subfolder pattern)
            foreach (var sub in Directory.GetDirectories(root))
            {
                if (IsSkippedFolder(sub)) continue;
                var name = Path.GetFileName(sub);
                // Unity data folders are typically named "<GameName>_Data"
                if (!name.EndsWith("_Data", StringComparison.OrdinalIgnoreCase)) continue;
                if (Directory.Exists(Path.Combine(sub, "Mono"))) return true;
                if (Directory.Exists(Path.Combine(sub, "MonoBleedingEdge"))) return true;
                if (Directory.Exists(Path.Combine(sub, "il2cpp"))) return true;
                if (File.Exists(Path.Combine(sub, "Resources", "unity_builtin_extra"))) return true;
            }
        }
        catch (Exception ex) { CrashReporter.Log($"[GameDetectionService] Scan error — {ex.Message}"); }
        return false;
    }

    /// <summary>
    /// Returns true if this looks like a UE3 or older Unreal game.
    /// Heuristics (any one is sufficient):
    ///   • Has .u or .upk files (UE3 package format) anywhere shallow
    ///   • Has Engine\Config\BaseEngine.ini but NO *Shipping*.exe anywhere
    ///   • Has Binaries\Win32 or Binaries\Win64 with a plain exe but no Shipping exe,
    ///     AND an Engine folder with classic UE3 sub-layout
    /// </summary>
    private bool IsUnrealLegacy(string root)
    {
        try
        {
            // ── Cheap checks first ────────────────────────────────────────────────
            // Rocket League specific: has TAGame folder (UE3 codename)
            if (Directory.Exists(Path.Combine(root, "TAGame"))) return true;

            // Classic UE3 marker: Engine\Config\BaseEngine.ini
            var baseEnginePath = Path.Combine(root, "Engine", "Config", "BaseEngine.ini");
            bool hasBaseEngine = File.Exists(baseEnginePath);

            if (hasBaseEngine)
            {
                // Confirm Binaries exists (cheap check) and no Shipping exe
                bool hasBinaries = Directory.Exists(Path.Combine(root, "Binaries"));
                bool hasShipping = false;
                if (hasBinaries)
                {
                    try { hasShipping = HasFileShallow(root, "*Shipping*.exe", MaxScanDepth); }
                    catch (Exception ex) { CrashReporter.Log($"[GameDetectionService] Scan error — {ex.Message}"); }
                }
                if (hasBinaries && !hasShipping) return true;
            }

            // ── Depth-limited .u / .upk search ───────────────────────────────────
            foreach (var ext in new[] { "*.u", "*.upk" })
            {
                if (HasFileShallow(root, ext, MaxScanDepth - 1)) return true;
            }
        }
        catch (Exception ex) { CrashReporter.Log($"[GameDetectionService] Scan error — {ex.Message}"); }
        return false;
    }

    /// <summary>
    /// Depth-limited file existence check. Returns true if any file matching
    /// <paramref name="pattern"/> exists within <paramref name="maxDepth"/> levels.
    /// </summary>
    private bool HasFileShallow(string dir, string pattern, int maxDepth)
    {
        if (maxDepth < 0 || !Directory.Exists(dir)) return false;
        try
        {
            if (Directory.GetFiles(dir, pattern).Length > 0) return true;
            if (maxDepth > 0)
                foreach (var sub in Directory.GetDirectories(dir))
                {
                    if (IsSkippedFolder(sub)) continue;
                    if (HasFileShallow(sub, pattern, maxDepth - 1)) return true;
                }
        }
        catch (Exception ex) { CrashReporter.Log($"[GameDetectionService] Scan error — {ex.Message}"); }
        return false;
    }

    /// <summary>
    /// Finds the Binaries\Win64 or Binaries\WinGDK folder that is NOT inside
    /// an "Engine" directory. UE games have the structure:
    ///   GameRoot\
    ///     GameName\        ← or a codename folder
    ///       Binaries\
    ///         Win64\       ← THIS is where ReShade + .addon64 goes
    ///     Engine\          ← SKIP this entirely
    /// </summary>
    private string? FindUEBinariesFolder(string root)
    {
        var candidates = new List<string>();
        CollectUEBinaries(root, 0, candidates);
        if (candidates.Count == 0) return null;

        // Prefer folders that contain a Shipping exe
        var withShipping = candidates.FirstOrDefault(c =>
            Directory.GetFiles(c, "*Shipping.exe").Length > 0 ||
            Directory.GetFiles(c, "*.exe").Any(f =>
                Path.GetFileName(f).Contains("Shipping", StringComparison.OrdinalIgnoreCase)));

        return withShipping ?? candidates[0];
    }

    private void CollectUEBinaries(string dir, int depth, List<string> results)
    {
        if (depth > MaxScanDepth + 1) return;
        try
        {
            foreach (var sub in Directory.GetDirectories(dir))
            {
                var name = Path.GetFileName(sub);

                // Skip Engine folder — its Binaries are for the engine, not the game
                if (name.Equals("Engine", StringComparison.OrdinalIgnoreCase)) continue;

                // Skip bonus-content folders (artbook viewers, soundtrack players, etc.)
                if (IsSkippedFolder(sub)) continue;

                // Found a Binaries folder — look inside for Win64/WinGDK
                if (name.Equals("Binaries", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var binSub in Directory.GetDirectories(sub))
                    {
                        var binName = Path.GetFileName(binSub);
                        bool isTarget = binName.Equals("Win64",  StringComparison.OrdinalIgnoreCase)
                                     || binName.Equals("Win32",  StringComparison.OrdinalIgnoreCase)
                                     || binName.Equals("WinGDK", StringComparison.OrdinalIgnoreCase);
                        if (isTarget && Directory.GetFiles(binSub, "*.exe").Length > 0)
                            results.Add(binSub);
                    }
                    // Don't recurse further into Binaries
                    continue;
                }

                // Recurse into non-Engine, non-Binaries subfolders
                CollectUEBinaries(sub, depth + 1, results);
            }
        }
        catch (Exception ex) { CrashReporter.Log($"[GameDetectionService] Scan error — {ex.Message}"); }
    }

    /// <summary>Folder names to skip during engine/exe heuristic searches.
    /// These contain bonus content (artbook viewers, soundtrack players, etc.)
    /// that can carry their own engine DLLs and exes.</summary>
    private static readonly HashSet<string> _skipFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "artbook", "art book", "artbooks", "digitalartbook",
        "soundtrack", "ost", "music",
        "manual", "manuals", "docs", "documentation",
        "bonus", "bonuscontent", "bonus content", "extras",
        "wallpapers", "wallpaper",
    };

    /// <summary>True for bonus-content folder names (artbook, soundtrack, manual...) that never hold the game.</summary>
    internal static bool IsSkippedFolderName(string name) => _skipFolders.Contains(name);

    private bool IsSkippedFolder(string path)
    {
        var name = Path.GetFileName(path);
        return _skipFolders.Contains(name);
    }

    private string? FindFileShallow(string dir, string pattern, int maxDepth)
    {
        if (maxDepth < 0 || !Directory.Exists(dir)) return null;
        try
        {
            var found = Directory.GetFiles(dir, pattern);
            if (found.Length > 0) return found[0];
            if (maxDepth > 0)
                foreach (var sub in Directory.GetDirectories(dir))
                {
                    if (IsSkippedFolder(sub)) continue;
                    var r = FindFileShallow(sub, pattern, maxDepth - 1);
                    if (r != null) return r;
                }
        }
        catch (Exception ex) { CrashReporter.Log($"[GameDetectionService] Scan error — {ex.Message}"); }
        return null;
    }

    private string? FindShallowExeFolder(string root)
    {
        var queue = new Queue<(string path, int depth)>();
        queue.Enqueue((root, 0));
        while (queue.Count > 0)
        {
            var (dir, depth) = queue.Dequeue();
            if (depth > MaxScanDepth) continue;
            try
            {
                if (Directory.GetFiles(dir, "*.exe").Length > 0) return dir;
                foreach (var sub in Directory.GetDirectories(dir))
                {
                    if (IsSkippedFolder(sub)) continue;
                    queue.Enqueue((sub, depth + 1));
                }
            }
            catch (Exception ex) { CrashReporter.Log($"[GameDetectionService] Scan error — {ex.Message}"); }
        }
        return null;
    }

    // ── Matching ──────────────────────────────────────────────────────────────────

    private static readonly Regex s_sequelSuffixRegex = new(@"^[ivxlcdm0-9]+$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private sealed class ModMatchIndex
    {
        public readonly int SourceCount;
        public readonly (GameMod Mod, string Norm)[] Entries;
        public readonly Dictionary<string, GameMod> ByExactNorm;

        public ModMatchIndex(IEnumerable<GameMod> mods, int count, Func<string, string> normalize)
        {
            SourceCount = count;
            var list = count >= 0 ? new List<(GameMod, string)>(count) : new List<(GameMod, string)>();
            var exact = count >= 0
                ? new Dictionary<string, GameMod>(count, StringComparer.Ordinal)
                : new Dictionary<string, GameMod>(StringComparer.Ordinal);
            foreach (var m in mods)
            {
                var norm = normalize(m.Name);
                list.Add((m, norm));
                exact.TryAdd(norm, m);
            }
            Entries = list.ToArray();
            ByExactNorm = exact;
        }
    }

    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<IEnumerable<GameMod>, ModMatchIndex> _modIndexCache = new();

    private ModMatchIndex GetModMatchIndex(IEnumerable<GameMod> mods)
    {
        int count = mods is ICollection<GameMod> col ? col.Count : (mods is IReadOnlyCollection<GameMod> rcol ? rcol.Count : -1);
        if (count >= 0 && _modIndexCache.TryGetValue(mods, out var cached) && cached.SourceCount == count)
            return cached;

        var built = new ModMatchIndex(mods, count, NormalizeName);
        if (count >= 0)
            _modIndexCache.AddOrUpdate(mods, built);
        return built;
    }

    public GameMod? MatchGame(
        DetectedGame game,
        IEnumerable<GameMod> mods,
        Dictionary<string, string>? nameMappings = null)
    {
        var index = GetModMatchIndex(mods);
        var entries = index.Entries;
        var byExact = index.ByExactNorm;
        var name = NormalizeName(game.Name);

        // 0. User-defined name mappings take absolute priority.
        //    The mapping stores detectedName → wikiName (exact strings as typed).
        //    We try both exact and normalised key comparison.
        if (nameMappings != null && nameMappings.Count > 0)
        {
            // Try direct key lookup first (exact stored name)
            if (nameMappings.TryGetValue(game.Name, out var mapped) && !string.IsNullOrEmpty(mapped))
            {
                if (byExact.TryGetValue(NormalizeName(mapped), out var byMapped)) return byMapped;
                // Target wiki name not found in mod list — fall through to auto-match
            }
            // Try normalised key comparison (handles minor capitalisation/spacing differences)
            foreach (var kv in nameMappings)
            {
                if (NormalizeName(kv.Key) == name && !string.IsNullOrEmpty(kv.Value))
                {
                    if (byExact.TryGetValue(NormalizeName(kv.Value), out var byMapped)) return byMapped;
                }
            }
        }

        // 1. Exact normalised match — covers diacritics, punctuation, TM symbols.
        if (byExact.TryGetValue(name, out var exact)) return exact;

        // 2. Game name contains the mod name — e.g. detected "Code Vein GOTY" matches wiki "Code Vein".
        //    Pick the longest (most specific) mod name that fits inside the game name.
        GameMod? bestContained = null;
        int bestContainedLen = -1;
        for (int i = 0; i < entries.Length; i++)
        {
            var (mod, norm) = entries[i];
            if (norm.Length > bestContainedLen && name.Contains(norm, StringComparison.Ordinal))
            {
                bestContained = mod;
                bestContainedLen = norm.Length;
            }
        }
        if (bestContained != null) return bestContained;

        // 3. Mod name contains the game name — abbreviated detected name.
        //    Only match when game name appears at the START of the mod name (shortest non-sequel first).
        //    Reject if the extra suffix is a sequel indicator (II, III, 2, 3…).
        GameMod? bestPrefix = null;
        int bestPrefixLen = int.MaxValue;
        for (int i = 0; i < entries.Length; i++)
        {
            var (mod, norm) = entries[i];
            if (norm.Length >= bestPrefixLen || !norm.StartsWith(name, StringComparison.Ordinal)) continue;
            var suffix = norm.Substring(name.Length);
            if (suffix.Length == 0) return mod;
            if (!s_sequelSuffixRegex.IsMatch(suffix))
            {
                bestPrefix = mod;
                bestPrefixLen = norm.Length;
            }
        }
        if (bestPrefix != null) return bestPrefix;

        if (CrashReporter.VerboseLogging)
            CrashReporter.Log($"[GameDetectionService.MatchGame] No match for '{game.Name}' (norm='{name}') against {entries.Length} wiki mods");
        // Log close matches for diagnostics (single pass, capped at 5)
        List<string>? closeMatches = null;
        for (int i = 0; i < entries.Length; i++)
        {
            var (mod, norm) = entries[i];
            if (norm.Contains(name, StringComparison.Ordinal) || name.Contains(norm, StringComparison.Ordinal))
            {
                closeMatches ??= new List<string>(5);
                closeMatches.Add($"'{mod.Name}'→'{norm}'");
                if (closeMatches.Count == 5) break;
            }
        }
        if (closeMatches != null)
            CrashReporter.Log($"[GameDetectionService.MatchGame] Close matches: [{string.Join(", ", closeMatches)}]");
        return null;
    }

    // ── Helpers ───────────────────────────────────────────────────────────────────

    private string? ExtractVdfValue(string content, string key) =>
        Regex.Match(content, $@"""{Regex.Escape(key)}""\s+""([^""]+)""", RegexOptions.IgnoreCase)
            is { Success: true } m ? m.Groups[1].Value : null;

    private string? ExtractJsonString(string json, string key) =>
        Regex.Match(json, $@"""{Regex.Escape(key)}""\s*:\s*""([^""\\]*(\\.[^""\\]*)*)""")
            is { Success: true } m ? m.Groups[1].Value.Replace("\\\\", "\\").Replace("\\/", "/") : null;

    private string? ReadRegistry(string keyPath, string valueName)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(keyPath)
                         ?? Registry.LocalMachine.OpenSubKey(keyPath);
            return key?.GetValue(valueName) as string;
        }
        catch (Exception ex) { CrashReporter.Log($"[GameDetectionService.ReadRegistry] Failed to read registry '{keyPath}\\{valueName}' — {ex.Message}"); return null; }
    }

    /// <summary>
    /// Normalise a game name for matching: strip diacritics (ö→o, é→e, ñ→n),
    /// trademark symbols, and every character that isn't a-z or 0-9.
    /// "God of War Ragnarök" and "God of War Ragnarok" both become "godofwarragnarok".
    /// "NieR:Automata" and "STAR WARS™ Jedi: Fallen Order" are handled correctly too.
    /// </summary>
    public string NormalizeName(string name)
    {
        if (string.IsNullOrEmpty(name)) return "";
        var original = name;
        if (_normCache.TryGetValue(original, out var hit)) return hit;

        // Fast ASCII-only path (avoids Unicode FormD normalization and regex completely)
        bool allAscii = true;
        for (int i = 0; i < original.Length; i++)
        {
            if (original[i] >= 128) { allAscii = false; break; }
        }

        string result;
        if (allAscii)
        {
            if (original.Length <= 256)
            {
                Span<char> buf = stackalloc char[original.Length];
                int len = 0;
                for (int i = 0; i < original.Length; i++)
                {
                    char c = original[i];
                    if ((uint)(c - 'A') <= 'Z' - 'A') buf[len++] = (char)(c | 0x20);
                    else if ((uint)(c - 'a') <= 'z' - 'a' || (uint)(c - '0') <= '9' - '0') buf[len++] = c;
                }
                result = new string(buf[..len]);
            }
            else
            {
                var sb = new StringBuilder(original.Length);
                for (int i = 0; i < original.Length; i++)
                {
                    char c = original[i];
                    if ((uint)(c - 'A') <= 'Z' - 'A') sb.Append((char)(c | 0x20));
                    else if ((uint)(c - 'a') <= 'z' - 'a' || (uint)(c - '0') <= '9' - '0') sb.Append(c);
                }
                result = sb.ToString();
            }
        }
        else
        {
            // Decompose unicode into base character + combining marks, drop marks, keep ASCII a-z0-9.
            // Trademark/copyright symbols (™, ®, ©) are dropped naturally since they are not ASCII a-z0-9.
            var decomposed = original.Normalize(NormalizationForm.FormD);
            var sb = new StringBuilder(decomposed.Length);
            foreach (var ch in decomposed)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
                char lower = char.ToLowerInvariant(ch);
                if ((uint)(lower - 'a') <= 'z' - 'a' || (uint)(lower - '0') <= '9' - '0')
                    sb.Append(lower);
            }
            result = sb.ToString();
        }

        // Capped with a lock-free counter (ConcurrentDictionary.Count acquires all bucket locks!).
        if (Volatile.Read(ref _normCacheCount) < 20000 && _normCache.TryAdd(original, result))
            Interlocked.Increment(ref _normCacheCount);
        return result;
    }

    // MatchGame normalises every mod name again for each game; remember the results.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> _normCache = new(StringComparer.Ordinal);
    private int _normCacheCount;
}
