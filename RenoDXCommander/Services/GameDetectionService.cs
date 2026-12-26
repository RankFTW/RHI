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
    private static readonly ConcurrentDictionary<string, string?> _ueVersionCache = new(StringComparer.OrdinalIgnoreCase);

    // ── Engine + path detection ───────────────────────────────────────────────────

    /// <summary>
    /// Attempts to detect the Unreal Engine version from the game's install path.
    /// Checks CrashReportClient.exe and EpicWebHelper.exe in Engine\Binaries\Win64\.
    /// Returns a version string like "5.4" or "4.27" or null if not detectable.
    /// Memoized per scan (cleared by <see cref="ClearEngineCache"/>).
    /// </summary>
    public static string? DetectUeVersion(string installPath)
    {
        if (string.IsNullOrEmpty(installPath)) return null;
        if (_ueVersionCache.TryGetValue(installPath, out var cached))
            return cached;

        var version = DetectUeVersionCore(installPath);
        _ueVersionCache.TryAdd(installPath, version);
        return version;
    }

    private static string? DetectUeVersionCore(string installPath)
    {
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
            using var doc = System.Text.Json.JsonDocument.Parse(json);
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
            var largestExe = CustomGameExeScorer.FindLargestGameExe(installPath);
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
    public void ClearEngineCache()
    {
        _engineCache.Clear();
        _ueVersionCache.Clear();
    }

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

        // Prefer folders that contain a Shipping exe, picking the one with the largest Shipping exe
        // (avoids picking a small bonus-app or secondary UE utility Shipping exe over the real game).
        static long MaxExeSize(string folder, bool shippingOnly)
        {
            long max = -1;
            try
            {
                foreach (var f in Directory.GetFiles(folder, "*.exe"))
                {
                    var name = Path.GetFileName(f);
                    if (CustomGameExeScorer.IsNeverGameExe(name)) continue;
                    if (shippingOnly && !name.Contains("Shipping", StringComparison.OrdinalIgnoreCase)) continue;
                    var len = new FileInfo(f).Length;
                    if (len > max) max = len;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                CrashReporter.Log($"[GameDetectionService.FindUEBinariesFolder] Couldn't list '{folder}' — {ex.Message}");
            }
            return max;
        }

        var bestShipping = candidates
            .Select(c => (Path: c, Size: MaxExeSize(c, shippingOnly: true)))
            .Where(x => x.Size >= 0)
            .OrderByDescending(x => x.Size)
            .FirstOrDefault();
        if (bestShipping.Path != null) return bestShipping.Path;

        return candidates
            .OrderByDescending(c => MaxExeSize(c, shippingOnly: false))
            .First();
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
        "artbook", "art book", "artbooks", "digitalartbook", "digital artbook", "miniartbook", "artbookviewer",
        "soundtrack", "soundtrackplayer", "ost", "music",
        "manual", "manuals", "docs", "documentation",
        "bonus", "bonusapp", "bonus app", "bonuscontent", "bonus content", "extras",
        "wallpapers", "wallpaper",
    };

    /// <summary>True for bonus-content folder names (artbook, soundtrack, manual...) that never hold the game.</summary>
    internal static bool IsSkippedFolderName(string name) =>
        _skipFolders.Contains(name)
        || name.Contains("BonusApp", StringComparison.OrdinalIgnoreCase)
        || name.Contains("Artbook", StringComparison.OrdinalIgnoreCase)
        || name.Contains("Soundtrack", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// True when any folder segment between <paramref name="rootPath"/> and <paramref name="candidatePath"/>
    /// is a skipped bonus-content folder (e.g. cached before BonusApp was skipped).
    /// </summary>
    internal static bool ContainsSkippedFolderSegment(string rootPath, string candidatePath)
    {
        if (string.IsNullOrEmpty(rootPath) || string.IsNullOrEmpty(candidatePath)) return false;
        var normRoot = rootPath.Replace('/', '\\').TrimEnd('\\');
        var normCand = candidatePath.Replace('/', '\\').TrimEnd('\\');
        if (!normCand.StartsWith(normRoot + "\\", StringComparison.OrdinalIgnoreCase)) return false;
        var rel = normCand[(normRoot.Length + 1)..];
        foreach (var seg in rel.Split('\\', StringSplitOptions.RemoveEmptyEntries))
            if (IsSkippedFolderName(seg)) return true;
        return false;
    }

    private bool IsSkippedFolder(string path)
    {
        var name = Path.GetFileName(path);
        return IsSkippedFolderName(name);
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

    private static readonly Regex s_graphicsApiSuffixRegex = new(
        @"^(dx\d+|d3d\d+|vulkan|vk|opengl|ogl)$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex s_numericSequelRegex = new(
        @"^\d+$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly HashSet<string> s_romanSequels = new(StringComparer.Ordinal)
    {
        "ii", "iii", "iv", "v", "vi", "vii", "viii", "ix", "x", "xi", "xii", "xiii", "xiv", "xv", "xvi",
    };

    /// <summary>
    /// True when <paramref name="suffix"/> (already normalised to lowercase a-z0-9) looks like a sequel
    /// number ("2", "3", "ii", "iii", "iv"...) rather than a graphics API tag ("dx10", "dx11", "dx12").
    /// </summary>
    internal static bool IsSequelSuffix(string suffix)
    {
        if (string.IsNullOrEmpty(suffix)) return false;
        if (s_graphicsApiSuffixRegex.IsMatch(suffix)) return false;
        if (s_numericSequelRegex.IsMatch(suffix)) return true;
        if (s_romanSequels.Contains(suffix)) return true;
        // Also catch sequel number followed by subtitle (e.g. "2stayhuman", "iiiremastered")
        if (char.IsDigit(suffix[0])) return true;
        return false;
    }

    /// <summary>
    /// True when <paramref name="rawText"/> begins with a prefix whose normalised form equals
    /// <paramref name="prefixNorm"/> AND ends on a word boundary (not mid-word like "kin" in "kingdom").
    /// </summary>
    private static bool StartsWithOnWordBoundary(string rawText, string prefixNorm)
    {
        if (string.IsNullOrEmpty(prefixNorm)) return false;
        int matched = 0;
        for (int i = 0; i < rawText.Length; i++)
        {
            char c = rawText[i];
            if (c >= 128)
            {
                // Decompose single non-ASCII character
                foreach (var dc in c.ToString().Normalize(NormalizationForm.FormD))
                {
                    if ((uint)(dc - 'A') <= 'Z' - 'A') c = (char)(dc | 0x20);
                    else if ((uint)(dc - 'a') <= 'z' - 'a' || (uint)(dc - '0') <= '9' - '0') c = dc;
                    else continue;
                    if (matched < prefixNorm.Length)
                    {
                        if (c != prefixNorm[matched]) return false;
                        matched++;
                    }
                    else
                    {
                        return false; // extra alphanumeric char immediately attached = mid-word
                    }
                }
                if (matched == prefixNorm.Length)
                {
                    // Check next character in rawText is NOT alphanumeric
                    return i + 1 >= rawText.Length || !char.IsLetterOrDigit(rawText[i + 1]);
                }
                continue;
            }
            if ((uint)(c - 'A') <= 'Z' - 'A') c = (char)(c | 0x20);
            else if (!((uint)(c - 'a') <= 'z' - 'a' || (uint)(c - '0') <= '9' - '0')) continue;

            if (c != prefixNorm[matched]) return false;
            matched++;
            if (matched == prefixNorm.Length)
                return i + 1 >= rawText.Length || !char.IsLetterOrDigit(rawText[i + 1]);
        }
        return false;
    }

    /// <summary>
    /// Folds standalone Roman numerals (II–XVI) to Arabic digits so titles like
    /// "Hades II" ↔ "Hades 2", "Devil May Cry V" ↔ "Devil May Cry 5", and
    /// "FINAL FANTASY VII REBIRTH" ↔ "Final Fantasy 7 : Rebirth" match automatically.
    /// Deliberately skips single "I" so titles like "I Am Alive" are unaffected.
    /// </summary>
    internal static string FoldRomanNumerals(string name)
    {
        if (string.IsNullOrEmpty(name)) return name;
        return RomanNumeralTokenRegex.Replace(name, static m => m.Value.ToUpperInvariant() switch
        {
            "XVI"  => "16",
            "XV"   => "15",
            "XIV"  => "14",
            "XIII" => "13",
            "XII"  => "12",
            "XI"   => "11",
            "X"    => "10",
            "IX"   => "9",
            "VIII" => "8",
            "VII"  => "7",
            "VI"   => "6",
            "V"    => "5",
            "IV"   => "4",
            "III"  => "3",
            "II"   => "2",
            _      => m.Value,
        });
    }

    private static readonly Regex RomanNumeralTokenRegex = new(
        @"(?<![A-Za-z0-9])(XVI|XV|XIV|XIII|XII|XI|IX|VIII|VII|VI|IV|III|II|X|V)(?![A-Za-z0-9])",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private sealed class ModMatchIndex
    {
        public readonly int SourceCount;
        public readonly (GameMod Mod, string Norm)[] Entries;
        public readonly Dictionary<string, GameMod> ByExactNorm;
        public readonly Dictionary<string, GameMod> ByRomanNorm;

        public ModMatchIndex(IEnumerable<GameMod> mods, int count, Func<string, string> normalize)
        {
            SourceCount = count;
            var list = count >= 0 ? new List<(GameMod, string)>(count) : new List<(GameMod, string)>();
            var exact = count >= 0
                ? new Dictionary<string, GameMod>(count, StringComparer.Ordinal)
                : new Dictionary<string, GameMod>(StringComparer.Ordinal);
            var roman = count >= 0
                ? new Dictionary<string, GameMod>(count, StringComparer.Ordinal)
                : new Dictionary<string, GameMod>(StringComparer.Ordinal);
            foreach (var m in mods)
            {
                var norm = normalize(m.Name);
                list.Add((m, norm));
                exact.TryAdd(norm, m);
                var romanNorm = normalize(FoldRomanNumerals(m.Name));
                if (romanNorm.Length > 0)
                    roman.TryAdd(romanNorm, m);
            }
            Entries = list.ToArray();
            ByExactNorm = exact;
            ByRomanNorm = roman;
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

        // 0. User-defined / manifest name mappings take absolute priority.
        if (nameMappings != null && nameMappings.Count > 0)
        {
            if (nameMappings.TryGetValue(game.Name, out var mapped) && !string.IsNullOrEmpty(mapped))
            {
                if (byExact.TryGetValue(NormalizeName(mapped), out var byMapped)) return byMapped;
            }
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

        // 1b. Strip store platform / edition suffixes from detected name only (e.g. "Code Vein GOTY" → "Code Vein").
        var strippedDetected = StoreNameSuffix.StripPlatform(game.Name) ?? game.Name;
        strippedDetected = StoreNameSuffix.StripEdition(strippedDetected) ?? strippedDetected;
        var strippedNorm = NormalizeName(strippedDetected);
        if (strippedNorm.Length > 0 && strippedNorm != name && byExact.TryGetValue(strippedNorm, out var byStripped))
        {
            CrashReporter.Log($"[GameDetectionService.MatchGame] Non-exact match (edition-strip): '{game.Name}' → '{byStripped.Name}'");
            return byStripped;
        }

        // 1c. Exact match after folding standalone Roman numerals (II–XVI ↔ 2–16),
        //     e.g. "Hades II" ↔ "Hades 2", "Devil May Cry 5" ↔ "Devil May Cry V".
        var romanNorm = NormalizeName(FoldRomanNumerals(game.Name));
        if (romanNorm.Length > 0 && index.ByRomanNorm.TryGetValue(romanNorm, out var byRoman))
        {
            CrashReporter.Log($"[GameDetectionService.MatchGame] Non-exact match (roman-fold): '{game.Name}' → '{byRoman.Name}'");
            return byRoman;
        }
        if (strippedNorm.Length > 0 && strippedNorm != name)
        {
            var strippedRomanNorm = NormalizeName(FoldRomanNumerals(strippedDetected));
            if (strippedRomanNorm.Length > 0 && index.ByRomanNorm.TryGetValue(strippedRomanNorm, out var byStrippedRoman))
            {
                CrashReporter.Log($"[GameDetectionService.MatchGame] Non-exact match (edition+roman): '{game.Name}' → '{byStrippedRoman.Name}'");
                return byStrippedRoman;
            }
        }

        // 2. Game name starts with the mod name on a word boundary — e.g. "Code Vein Deluxe" → "Code Vein".
        //    Requires length >= 5, word-boundary match, and rejects sequel suffixes ("2", "II", "III"...).
        GameMod? bestContained = null;
        int bestContainedLen = -1;
        for (int i = 0; i < entries.Length; i++)
        {
            var (mod, norm) = entries[i];
            if (norm.Length < 5 || norm.Length <= bestContainedLen) continue;
            if (!name.StartsWith(norm, StringComparison.Ordinal)) continue;
            var suffix = name[norm.Length..];
            if (IsSequelSuffix(suffix)) continue;
            if (!StartsWithOnWordBoundary(game.Name, norm)) continue;
            bestContained = mod;
            bestContainedLen = norm.Length;
        }
        if (bestContained != null)
        {
            CrashReporter.Log($"[GameDetectionService.MatchGame] Non-exact match (prefix-game): '{game.Name}' → '{bestContained.Name}'");
            return bestContained;
        }

        // 3. Mod name starts with the game name on a word boundary — abbreviated detected name
        //    or wiki name with API/qualifier suffix (e.g. "Control" → "Control (DX12)").
        //    Rejects sequel suffixes ("II", "2"...) while allowing graphics API tags ("dx10", "dx11", "dx12").
        if (name.Length >= 5)
        {
            GameMod? bestPrefix = null;
            int bestPrefixLen = int.MaxValue;
            for (int i = 0; i < entries.Length; i++)
            {
                var (mod, norm) = entries[i];
                if (norm.Length >= bestPrefixLen || !norm.StartsWith(name, StringComparison.Ordinal)) continue;
                var suffix = norm[name.Length..];
                if (suffix.Length == 0) return mod;
                if (IsSequelSuffix(suffix)) continue;
                if (!StartsWithOnWordBoundary(mod.Name, name)) continue;
                bestPrefix = mod;
                bestPrefixLen = norm.Length;
            }
            if (bestPrefix != null)
            {
                CrashReporter.Log($"[GameDetectionService.MatchGame] Non-exact match (prefix-mod): '{game.Name}' → '{bestPrefix.Name}'");
                return bestPrefix;
            }
        }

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

    private string? ExtractVdfValue(string content, string key)
    {
        var needle = "\"" + key + "\"";
        int idx = 0;
        while ((idx = content.IndexOf(needle, idx, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            int pos = idx + needle.Length;
            if (pos >= content.Length || !char.IsWhiteSpace(content[pos])) { idx = pos; continue; }
            while (pos < content.Length && char.IsWhiteSpace(content[pos])) pos++;
            if (pos >= content.Length || content[pos] != '"') { idx = pos; continue; }
            int end = content.IndexOf('"', pos + 1);
            if (end < 0) return null;
            if (end <= pos + 1) { idx = end + 1; continue; }
            return content.Substring(pos + 1, end - pos - 1);
        }
        return null;
    }

    private string? ExtractJsonString(string json, string key)
    {
        var needle = "\"" + key + "\"";
        int idx = 0;
        while ((idx = json.IndexOf(needle, idx, StringComparison.Ordinal)) >= 0)
        {
            int pos = idx + needle.Length;
            while (pos < json.Length && char.IsWhiteSpace(json[pos])) pos++;
            if (pos >= json.Length || json[pos] != ':') { idx = pos; continue; }
            pos++;
            while (pos < json.Length && char.IsWhiteSpace(json[pos])) pos++;
            if (pos >= json.Length || json[pos] != '"') { idx = pos; continue; }
            int start = pos + 1;
            int end = start;
            while (end < json.Length)
            {
                char ch = json[end];
                if (ch == '\\' && end + 1 < json.Length) { end += 2; continue; }
                if (ch == '"')
                    return json.Substring(start, end - start).Replace("\\\\", "\\").Replace("\\/", "/");
                end++;
            }
            return null;
        }
        return null;
    }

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
