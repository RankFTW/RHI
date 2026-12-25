using System.Diagnostics;

namespace RenoDXCommander.Services;

public partial class DlssStreamlineService
{
    // ── Detection ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Reads DLSS/Streamline DLL versions directly from a known exact folder path.
    /// Used when the manifest specifies a <c>dlssPathOverrides</c> entry —
    /// skips recursive scanning entirely and just checks known DLL filenames.
    /// </summary>
    public DlssDetectionResult DetectFromExactPath(string exactFolderPath, string? streamlineFolderPath = null)
    {
        var result = new DlssDetectionResult();
        if (string.IsNullOrEmpty(exactFolderPath) || !Directory.Exists(exactFolderPath)) return result;

        // RTX Encore's NVIDIA files for games without DLSS are never the game's (see SearchDirectory)
        var encoreMarkers = new Dictionary<string, List<RtxEncoreNvidiaMarker.Entry>>(StringComparer.OrdinalIgnoreCase);
        void TryDll(string folder, string dllName, Action<string, string?> setter)
        {
            var path = Path.Combine(folder, dllName);
            if (File.Exists(path) && !RtxEncoreNvidiaMarker.IsOwnedFile(path, encoreMarkers)) setter(path, GetFileVersion(path));
        }

        TryDll(exactFolderPath, DlssDllName,  (p, v) => { result.DlssPath  = p; result.DlssVersion  = v; });
        TryDll(exactFolderPath, DlssdDllName, (p, v) => { result.DlssdPath = p; result.DlssdVersion = v; });
        TryDll(exactFolderPath, DlssgDllName, (p, v) => { result.DlssgPath = p; result.DlssgVersion = v; });
        // With the NR Cost Scaler installed nvngx_dlssnr.dll is its proxy: read the real DLL's version
        TryDll(exactFolderPath, DlssnrDllName,(p, _) => { result.DlssnrPath = p; result.DlssnrVersion = GetFileVersion(DlssNrCostScalerService.ResolveRealNrDllPath(p)); });

        // Check Streamline — use dedicated path if provided, else check DLSS folder
        var slFolder = (!string.IsNullOrEmpty(streamlineFolderPath) && Directory.Exists(streamlineFolderPath))
            ? streamlineFolderPath : exactFolderPath;
        var slInterposer = Path.Combine(slFolder, StreamlineIndicator);
        if (File.Exists(slInterposer) && !RtxEncoreNvidiaMarker.IsOwnedFile(slInterposer, encoreMarkers))
        {
            result.StreamlineFolder = slFolder;
            result.StreamlineInterposerPath = slInterposer;
            result.StreamlineVersion = GetFileVersion(slInterposer);
        }
        // nvngx_dlssg.dll often lives alongside Streamline rather than DLSS — check Streamline folder too
        if (result.DlssgPath == null)
            TryDll(slFolder, DlssgDllName, (p, v) => { result.DlssgPath = p; result.DlssgVersion = v; });
        return result;
    }

    /// <inheritdoc />
    public DlssDetectionResult Detect(string installPath)
    {
        var result = new DlssDetectionResult();

        if (string.IsNullOrEmpty(installPath) || !Directory.Exists(installPath))
            return result;

        // For WindowsApps packages, the installPath points to a deep subfolder (e.g. ...\Binaries\WinGDK)
        // but DLSS DLLs are often in sibling paths (e.g. ...\Engine\Plugins\...).
        // Search from the package root instead.
        var searchRoot = ResolveSearchRoot(installPath);

        try
        {
            // Walk the directory tree manually to handle access-denied subdirectories gracefully.
            // This is critical for WindowsApps and other restricted folders.
            int visitedDirs = 0;
            SearchDirectory(searchRoot, result, ref visitedDirs);

            // The folder limit ran out before the whole game was searched (DCS World: the huge Bazar folder
            // comes before bin, issue #257). Search the install folder itself with its own limit; it only
            // fills in what the first pass didn't find.
            if (visitedDirs > MaxVisitedDirs)
            {
                bool sameFolder = SearchRootKey(searchRoot).Equals(SearchRootKey(installPath), StringComparison.OrdinalIgnoreCase);
                CrashReporter.Log($"[DlssStreamlineService.Detect] '{searchRoot}' has over {MaxVisitedDirs} folders, search stopped early"
                    + (sameFolder ? "" : $"; searching '{installPath}' too"));
                if (!sameFolder)
                {
                    int installDirs = 0;
                    SearchDirectory(installPath, result, ref installDirs);
                }
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DlssStreamlineService.Detect] Error scanning '{searchRoot}' — {ex.Message}");
        }

        // Fall back to OptiScaler directory copies if no deeper game copy was found
        if (result.DlssPath == null && result._optiScalerDlssPath != null)
            result.DlssPath = result._optiScalerDlssPath;
        if (result.DlssdPath == null && result._optiScalerDlssdPath != null)
            result.DlssdPath = result._optiScalerDlssdPath;
        if (result.DlssgPath == null && result._optiScalerDlssgPath != null)
            result.DlssgPath = result._optiScalerDlssgPath;
        if (result.DlssnrPath == null && result._optiScalerDlssnrPath != null)
            result.DlssnrPath = result._optiScalerDlssnrPath;

        // Read versions for found DLLs
        if (result.DlssPath != null)
            result.DlssVersion = GetFileVersion(result.DlssPath);
        if (result.DlssdPath != null)
            result.DlssdVersion = GetFileVersion(result.DlssdPath);
        if (result.DlssgPath != null)
            result.DlssgVersion = GetFileVersion(result.DlssgPath);
        if (result.DlssnrPath != null) // the real DLL behind an NR Cost Scaler proxy
            result.DlssnrVersion = GetFileVersion(DlssNrCostScalerService.ResolveRealNrDllPath(result.DlssnrPath));
        if (result.StreamlineInterposerPath != null)
        {
            result.StreamlineVersion = GetFileVersion(result.StreamlineInterposerPath);

            // If sl.common.dll is an older version than another DLL in the same folder,
            // use the highest-versioned DLL as the display version instead.
            if (result.StreamlineFolder != null)
            {
                var bestPath = GetHighestVersionedSlDll(result.StreamlineFolder);
                if (bestPath != null)
                {
                    var bestVersion = GetFileVersion(bestPath);
                    if (IsHigherVersion(bestVersion, result.StreamlineVersion))
                    {
                        result.StreamlineVersion = bestVersion;
                        result.StreamlineInterposerPath = bestPath;
                        CrashReporter.Log($"[DlssStreamlineService.Detect] sl.common.dll older than {Path.GetFileName(bestPath)} ({bestVersion}) — using higher version for display");
                    }
                }
            }
        }
        else if (result.StreamlineFolder != null)
        {
            // No sl.common.dll — find the highest-versioned sl.*.dll as version source
            var bestPath = GetHighestVersionedSlDll(result.StreamlineFolder);
            if (bestPath != null)
            {
                result.StreamlineVersion = GetFileVersion(bestPath);
                result.StreamlineInterposerPath = bestPath;
            }
        }

        // If we have a real version from the files (not null/unknown), the custom marker is stale —
        // clear it so the UI shows the actual version instead of "Custom"
        if (result.StreamlineFolder != null
            && !string.IsNullOrEmpty(result.StreamlineVersion)
            && result.StreamlineVersion != "Unknown"
            && IsCustomStreamlineActive(result.StreamlineFolder))
        {
            // Only clear if the custom folder DLLs are absent or don't match game folder
            // (i.e. a real versioned install replaced the custom one)
            var customCommon = Path.Combine(StreamlineCustomDir, "sl.common.dll");
            var gameCommon = result.StreamlineInterposerPath != null
                ? Path.Combine(result.StreamlineFolder, "sl.common.dll")
                : null;
            bool customStillActive = File.Exists(customCommon) && gameCommon != null
                && File.Exists(gameCommon)
                && new FileInfo(customCommon).Length == new FileInfo(gameCommon).Length;
            if (!customStillActive)
                RemoveCustomStreamlineMarker(result.StreamlineFolder);
        }

        // Determine original/default versions (from .original backup if a swap was done, else current)
        if (result.DlssPath != null)
        {
            var backup = result.DlssPath + ".original";
            result.OriginalDlssVersion = File.Exists(backup) ? GetFileVersion(backup) : result.DlssVersion;
        }
        if (result.DlssdPath != null)
        {
            var backup = result.DlssdPath + ".original";
            result.OriginalDlssdVersion = File.Exists(backup) ? GetFileVersion(backup) : result.DlssdVersion;
        }
        if (result.DlssgPath != null)
        {
            var backup = result.DlssgPath + ".original";
            result.OriginalDlssgVersion = File.Exists(backup) ? GetFileVersion(backup) : result.DlssgVersion;
        }
        if (result.DlssnrPath != null)
        {
            var backup = result.DlssnrPath + ".original";
            result.OriginalDlssnrVersion = File.Exists(backup) ? GetFileVersion(backup) : result.DlssnrVersion;
        }
        if (result.StreamlineInterposerPath != null)
        {
            var backup = result.StreamlineInterposerPath + ".original";
            result.OriginalStreamlineVersion = File.Exists(backup) ? GetFileVersion(backup) : result.StreamlineVersion;
        }

        // Enumerate which Streamline files are actually present
        if (result.StreamlineFolder != null)
        {
            foreach (var slDll in KnownStreamlineDlls)
            {
                if (File.Exists(Path.Combine(result.StreamlineFolder, slDll)))
                    result.StreamlineFiles.Add(slDll);
            }
        }

        return result;
    }

    /// <summary>
    /// Resolves the search root for DLSS detection. Handles cases where the installPath
    /// points to a specific subfolder but DLLs are in sibling directories:
    /// - WindowsApps: goes up to the package root
    /// - Unreal Engine / CryEngine / other: if path is inside a Bin\ subfolder, goes up to the game root
    /// </summary>
    internal static string ResolveSearchRoot(string installPath)
    {
        // A folder RHI moved a game's installs to (manifest installPathMigrations) can sit outside the
        // folder the old one resolved to (PBZ: ProjectPBZ\Binaries\Win64 → PBZ, platform\steam → itself),
        // so it searches from the game's root: swapped DLLs and RTX Encore's native: entries stay in reach.
        if (_searchRootOverrides.TryGetValue(SearchRootKey(installPath), out var movedRoot) && Directory.Exists(movedRoot))
            return movedRoot;
        return ResolveSearchRootDefault(installPath);
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> _searchRootOverrides =
        new(StringComparer.OrdinalIgnoreCase);

    private static string SearchRootKey(string path) => path.Replace('/', '\\').TrimEnd('\\');

    /// <summary>
    /// For a game whose install folder comes from manifest installPathMigrations: searches from
    /// <paramref name="gameRoot"/> (its store folder, e.g. steamapps\common\PBZ) instead of the narrower
    /// folder the default rules pick. Only widens: no-op when the default root already covers the game
    /// root or the install folder isn't inside it, so other games are unaffected.
    /// </summary>
    internal static void RegisterMovedInstallRoot(string installPath, string gameRoot)
    {
        if (string.IsNullOrEmpty(installPath) || string.IsNullOrEmpty(gameRoot)) return;
        var root = SearchRootKey(gameRoot);
        var key = SearchRootKey(installPath);
        if (IsStoreLibraryFolder(root)) return;
        bool inside = key.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase);
        bool narrower = SearchRootKey(ResolveSearchRootDefault(installPath)).StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase);
        if (!inside || !narrower) { _searchRootOverrides.TryRemove(key, out _); return; }
        if (_searchRootOverrides.TryGetValue(key, out var existing) && existing.Equals(root, StringComparison.OrdinalIgnoreCase)) return;
        _searchRootOverrides[key] = root;
        CrashReporter.Log($"[DlssStreamlineService.RegisterMovedInstallRoot] '{installPath}' searches from '{root}'");
    }

    private static string ResolveSearchRootDefault(string installPath)
    {
        // Check if this is a WindowsApps path — go up to the package root
        if (XboxPaths.IsWindowsApps(installPath))
        {
            var parts = installPath.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            for (int i = 0; i < parts.Length - 1; i++)
            {
                if (string.Equals(parts[i], "WindowsApps", StringComparison.OrdinalIgnoreCase))
                {
                    if (i + 1 < parts.Length)
                    {
                        var packageRoot = string.Join(Path.DirectorySeparatorChar.ToString(), parts[..(i + 2)]);
                        if (Directory.Exists(packageRoot))
                            return packageRoot;
                    }
                    break;
                }
            }
        }

        // Check if the path is inside a "Bin" or "Binaries" folder.
        // - "Binaries" (Unreal Engine): {GameRoot}\{ContentFolder}\Binaries\{Platform}
        //   Need grandparent of Binaries to reach {GameRoot} where Engine\ lives.
        //   But only if grandparent isn't a store library folder (common, steamapps, etc.)
        // - "Bin" (CryEngine, etc.): {GameRoot}\Bin\{Platform}
        //   Need parent of Bin to reach {GameRoot} where sibling Bin folders live.
        var normalized = installPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var current = normalized;

        while (!string.IsNullOrEmpty(current))
        {
            var dirName = Path.GetFileName(current);
            if (string.Equals(dirName, "Binaries", StringComparison.OrdinalIgnoreCase))
            {
                var parent = Path.GetDirectoryName(current);
                var grandparent = parent != null ? Path.GetDirectoryName(parent) : null;

                // Only use grandparent if it's safe (not a store library root or drive root)
                if (grandparent != null && Directory.Exists(grandparent) && !IsStoreLibraryFolder(grandparent))
                    return grandparent;
                // Fallback to parent (the content folder or game root)
                if (parent != null && Directory.Exists(parent))
                    return parent;
                break;
            }
            else if (string.Equals(dirName, "Bin", StringComparison.OrdinalIgnoreCase))
            {
                var parent = Path.GetDirectoryName(current);
                if (parent != null && Directory.Exists(parent))
                    return parent;
                break;
            }

            var up = Path.GetDirectoryName(current);
            if (up == current) break;
            current = up;
        }

        return FindUnrealGameRootAbove(normalized) ?? installPath;
    }

    /// <summary>
    /// Unreal games whose exe runs from a folder outside {ContentFolder}\Binaries (Phantom Blade Zero:
    /// {GameRoot}\platform\steam) keep their DLSS/Streamline DLLs under {GameRoot}\Engine\Plugins.
    /// Returns the nearest folder up to two levels above <paramref name="installPath"/> that has
    /// Engine\Plugins or Engine\Binaries, or null. Never climbs into a store library folder.
    /// </summary>
    internal static string? FindUnrealGameRootAbove(string installPath)
    {
        try
        {
            if (Directory.Exists(Path.Combine(installPath, "Engine"))) return null; // already the game root
            var current = Path.GetDirectoryName(installPath);
            for (int i = 0; i < 2 && !string.IsNullOrEmpty(current); i++)
            {
                if (Path.GetPathRoot(current)?.TrimEnd('\\').Equals(current.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) == true
                    || IsStoreLibraryFolder(current))
                    return null;
                var engine = Path.Combine(current, "Engine");
                if (Directory.Exists(Path.Combine(engine, "Plugins")) || Directory.Exists(Path.Combine(engine, "Binaries")))
                    return current;
                current = Path.GetDirectoryName(current);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            CrashReporter.Log($"[DlssStreamlineService.FindUnrealGameRootAbove] '{installPath}' — {ex.Message}");
        }
        return null;
    }

    /// <summary>
    /// Returns true if the given path is a known store library folder that should NOT
    /// be used as a search root (would scan all games in the library).
    /// </summary>
    internal static bool IsStoreLibraryFolder(string path)
    {
        var name = Path.GetFileName(path);
        if (string.IsNullOrEmpty(name)) return true; // drive root

        // Check for known store library folder names
        if (string.Equals(name, "common", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "steamapps", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "SteamLibrary", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "EpicGames", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "GOG Games", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "Games", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "WindowsApps", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "Program Files", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "Program Files (x86)", StringComparison.OrdinalIgnoreCase))
            return true;

        // Drive root check (e.g. "D:\")
        if (Path.GetDirectoryName(path) == null)
            return true;

        return false;
    }

    /// <summary>
    /// Folders that hold a mod's own DLSS / Streamline copies, which the game never loads:
    /// HSF_streamline (HSF's Streamline 2.14 and DLSS-G). Counting them made a game without DLSS-G
    /// look like it had it, and DLSS swaps would then have replaced the files HSF was built against.
    /// RTXMFG-Streamline is Universal MFG Unlocker's sl.interposer.dll for games without DLSS.
    /// NR-Nexus contains NR Nexus's own NR, SR and Streamline frame-generation runtimes.
    /// MFGUnlock-Helper64 and MFGUnlock-Streamline contain MFG Unlock's private 32-bit helper and hosted Streamline/DLSS files.
    /// </summary>
    internal static readonly string[] ModOwnedFolderNames = { HsfService.StreamlineFolder, Rtx40MfgService.StreamlineFolderName, NrNexusService.CompanionFolder, MfgUnlockService.Helper32Folder, MfgUnlockService.StreamlineFolderName };

    internal static bool IsModOwnedFolder(string directory) =>
        ModOwnedFolderNames.Contains(Path.GetFileName(directory.TrimEnd('\\', '/')), StringComparer.OrdinalIgnoreCase);

    /// <summary>True if the path has a mod-owned folder (<see cref="ModOwnedFolderNames"/>) in it.</summary>
    internal static bool IsInModOwnedFolder(string? path) =>
        path != null && path.Replace('/', '\\').Split('\\').Any(seg => ModOwnedFolderNames.Contains(seg, StringComparer.OrdinalIgnoreCase));

    private static readonly HashSet<string> KnownStreamlineDllsSet =
        new(KnownStreamlineDlls, StringComparer.OrdinalIgnoreCase);

    /// <summary>Most folders one search visits. Detect searches the install folder separately when it runs out.</summary>
    internal const int MaxVisitedDirs = 1500;

    /// <summary>
    /// Non-DLL asset/redist/cache directories that never contain a game's DLSS or Streamline DLLs.
    /// Deliberately excludes "Content" (Xbox/Game Pass root) and "Data" (some games put binaries inside).
    /// </summary>
    private static readonly HashSet<string> SkipAssetFolderNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Paks", "Textures", "Audio", "Sounds", "Sound", "Movies", "Videos", "Video",
        "Cinematics", "Cutscenes", "Localization", "Localizations", "Screenshots",
        "Logs", "Log", "ShaderCache", "Shaders", "reshade-shaders", "SaveGames",
        "Saves", "Saved", ".git", "_CommonRedist", "DirectX", "VCRedist", "DotNet", "Redist",
        "Mods", "Workshop", "Cache", "Caches", "Temp", "Backup", "Backups",
        "StreamingAssets", "__Installer", "Installers", "Support",
    };

    private static bool AllTargetsFound(DlssDetectionResult r) =>
        r.DlssPath != null && r.DlssdPath != null && r.DlssgPath != null
        && r.DlssnrPath != null && r.StreamlineInterposerPath != null;

    /// <summary>
    /// Recursively searches directories for DLSS/Streamline DLLs,
    /// gracefully skipping directories that throw access-denied exceptions.
    /// Skips DLSS DLLs in directories containing OptiScaler.ini (those are
    /// OptiScaler's copies, not the game's originals).
    /// </summary>
    private void SearchDirectory(string directory, DlssDetectionResult result, ref int visitedDirs, int depth = 0)
    {
        // Guard against circular symlinks, excessively deep/wide directory trees, or already finding every DLL.
        // Depth 10 covers deep UE Engine\Plugins\Runtime\Nvidia\StreamlineCore\Binaries\ThirdParty\Win64 layouts;
        // MaxVisitedDirs prevents massive asset/mod trees from ever stalling a scan.
        if (depth > 10 || directory.Length > 300 || AllTargetsFound(result) || ++visitedDirs > MaxVisitedDirs) return;

        bool hasOptiScalerIni = File.Exists(Path.Combine(directory, "OptiScaler.ini"));

        // RTX Encore's NVIDIA files for games without DLSS (listed in rtx-encore-runtimes\nvidia\rhi_installed.txt):
        // not the game's DLSS, so never counted. Counting them would let swaps / auto-update / Batch Deploy
        // replace builds RTX Encore pins by hash. Marker read lazily, once per folder.
        List<RtxEncoreNvidiaMarker.Entry>? encoreOwned = null;
        bool IsEncoreOwned(string file)
        {
            encoreOwned ??= File.Exists(RtxEncoreNvidiaMarker.MarkerPath(directory))
                ? RtxEncoreNvidiaMarker.Read(directory) : new List<RtxEncoreNvidiaMarker.Entry>();
            if (encoreOwned.Count == 0) return false;
            try { return RtxEncoreNvidiaMarker.IsOwned(encoreOwned, Path.GetFileName(file), new FileInfo(file).Length); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                CrashReporter.Log($"[DlssStreamlineService.SearchDirectory] Could not check '{file}' — {ex.Message}");
                return false;
            }
        }

        // Check files in the current directory
        try
        {
            foreach (var file in Directory.EnumerateFiles(directory, "*.dll"))
            {
                var fileName = Path.GetFileName(file);

                if ((string.Equals(fileName, DlssDllName, StringComparison.OrdinalIgnoreCase)
                     || string.Equals(fileName, DlssgDllName, StringComparison.OrdinalIgnoreCase)
                     || KnownStreamlineDllsSet.Contains(fileName))
                    && IsEncoreOwned(file))
                    continue;

                if (string.Equals(fileName, DlssDllName, StringComparison.OrdinalIgnoreCase))
                {
                    // Skip OptiScaler's copies — prefer the game's deeper copy
                    if (!hasOptiScalerIni && result.DlssPath == null)
                        result.DlssPath = file;
                    else if (hasOptiScalerIni && result.DlssPath == null)
                        result._optiScalerDlssPath = file; // stash as fallback
                }
                else if (string.Equals(fileName, DlssdDllName, StringComparison.OrdinalIgnoreCase))
                {
                    if (!hasOptiScalerIni && result.DlssdPath == null)
                        result.DlssdPath = file;
                    else if (hasOptiScalerIni && result.DlssdPath == null)
                        result._optiScalerDlssdPath = file;
                }
                else if (string.Equals(fileName, DlssgDllName, StringComparison.OrdinalIgnoreCase))
                {
                    if (!hasOptiScalerIni && result.DlssgPath == null)
                        result.DlssgPath = file;
                    else if (hasOptiScalerIni && result.DlssgPath == null)
                        result._optiScalerDlssgPath = file;
                }
                else if (string.Equals(fileName, DlssnrDllName, StringComparison.OrdinalIgnoreCase))
                {
                    if (!hasOptiScalerIni && result.DlssnrPath == null)
                        result.DlssnrPath = file;
                    else if (hasOptiScalerIni && result.DlssnrPath == null)
                        result._optiScalerDlssnrPath = file;
                }
                else if (string.Equals(fileName, StreamlineIndicator, StringComparison.OrdinalIgnoreCase))
                {
                    if (result.StreamlineInterposerPath == null)
                    {
                        result.StreamlineInterposerPath = file;
                        result.StreamlineFolder = Path.GetDirectoryName(file);
                    }
                }
                else if (result.StreamlineFolder == null
                    && KnownStreamlineDllsSet.Contains(fileName))
                {
                    // No interposer yet — track the folder from any known Streamline DLL
                    // so sl.common.dll can be used as a version fallback for EA builds
                    result.StreamlineFolder = Path.GetDirectoryName(file);
                }
            }
        }
        catch (UnauthorizedAccessException) { /* inaccessible folder; skip (runs for every game on every scan, too noisy to log) */ }
        catch (DirectoryNotFoundException) { /* folder removed mid-scan; skip */ }
        catch (IOException) { /* path too long etc.; skip */ } // catches path-too-long errors

        if (AllTargetsFound(result)) return;

        // Recurse into subdirectories, skipping mod-owned and non-DLL asset directories
        try
        {
            foreach (var subDir in Directory.EnumerateDirectories(directory))
            {
                var dirName = Path.GetFileName(subDir);
                if (SkipAssetFolderNames.Contains(dirName)) continue;
                if (IsModOwnedFolder(subDir)) continue; // a mod's own bundled copies, not the game's
                SearchDirectory(subDir, result, ref visitedDirs, depth + 1);
                if (AllTargetsFound(result) || visitedDirs > MaxVisitedDirs) return;
            }
        }
        catch (UnauthorizedAccessException) { /* inaccessible subfolder; skip (runs for every game on every scan, too noisy to log) */ }
        catch (DirectoryNotFoundException) { /* folder removed mid-scan; skip */ }
        catch (IOException) { /* path too long / symlink loop; skip */ } // catches path-too-long and circular symlink errors
    }
}
