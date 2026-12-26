// MainViewModel.CacheLoad.Prefetch.cs -- File reads for the cache-phase card loop, done on a background thread first (audit D5).

using System.Collections.Concurrent;
using RenoDXCommander.Models;
using RenoDXCommander.Services;

namespace RenoDXCommander.ViewModels;

public partial class MainViewModel
{
    /// <summary>
    /// What the cache-phase card loop reads from disk, read beforehand off the UI thread: DLSS / Streamline file
    /// versions and backup markers, Unreal versions, addon deploy paths, ReLimiter/MFG/DOF/reshade.ini presence,
    /// OptiScaler install manifests, AppData config roots, and global INI state.
    /// Lookups that weren't prefetched fall back to reading directly so results are always identical.
    /// </summary>
    private sealed class CacheFilePrefetch
    {
        private readonly IDlssStreamlineService _dlss;
        private readonly IDofFixService _dofFix;
        private readonly ConcurrentDictionary<string, string?> _versions = new(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, string?> _nrVersions = new(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, string?> _backupVersions = new(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, bool> _backupIsSentinel = new(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, (string? Path, string? Version)> _streamlineBestDll = new(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, string?> _streamlineOriginalVersions = new(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, bool> _exists = new(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, string> _engineHints = new(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, bool> _streamlineHasBackup = new(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, bool> _streamlineIsCustom = new(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, string> _addonDeployPaths = new(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, RhiInstallManifest?> _installManifests = new(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, bool> _dofInstalled = new(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, string?> _configRoots = new(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, string?> _resolvedOverrides = new(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, string?> _ulVersions = new(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<bool, string?> _ulMetaVersions = new();
        private readonly Dictionary<string, string?>? _savedConfigRoots;
        private int _misses;

        public GameCardViewModel.GlobalBackupState GlobalBackup { get; set; }

        public CacheFilePrefetch(IDlssStreamlineService dlss, IDofFixService dofFix, Dictionary<string, string?>? savedConfigRoots = null)
        {
            _dlss = dlss;
            _dofFix = dofFix;
            _savedConfigRoots = savedConfigRoots;
        }

        private static string ConfigRootKey(string installPath, string? engineIniOverride, string gameName)
            => $"{installPath}\0{engineIniOverride ?? ""}\0{gameName}";

        private static string OverrideKey(string rootPath, string gameName)
            => $"{rootPath}\0{gameName}";

        // ── Filled on the background thread ──────────────────────────────────
        public void ReadGlobalBackup()
        {
            GlobalBackup = new GameCardViewModel.GlobalBackupState(
                RsIniExists: File.Exists(AuxInstallService.RsIniPath),
                DcIniExists: File.Exists(AuxInstallService.DcIniPath),
                UlIniExists: File.Exists(AuxInstallService.UlIniPath),
                OsIniExists: File.Exists(Path.Combine(AuxInstallService.InisDir, "OptiScaler.ini")),
                VulkanLayerVersion: VulkanLayerService.InstalledLayerVersionCached());
        }

        public void ReadVersion(string path)
        {
            _versions[path] = _dlss.GetFileVersion(path);
            var backup = path + ".original";
            try
            {
                if (File.Exists(backup))
                {
                    _exists[backup] = true;
                    bool isSentinel = new FileInfo(backup).Length == 0;
                    _backupIsSentinel[backup] = isSentinel;
                    _backupVersions[backup] = !isSentinel
                        ? (_dlss.GetFileVersion(backup) is { } bv && DlssStreamlineService.IsUsableFileVersion(bv) ? bv : null)
                        : null;
                }
                else
                {
                    _exists[backup] = false;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                CrashReporter.Log($"[CacheFilePrefetch.ReadVersion] Backup read failed for '{backup}' — {ex.Message}");
            }
        }

        public void ReadNrVersion(string path)
        {
            _nrVersions[path] = ReadNr(path);
            var backup = path + ".original";
            try
            {
                if (File.Exists(backup))
                {
                    _exists[backup] = true;
                    bool isSentinel = new FileInfo(backup).Length == 0;
                    _backupIsSentinel[backup] = isSentinel;
                    _backupVersions[backup] = !isSentinel
                        ? (_dlss.GetFileVersion(backup) is { } bv && DlssStreamlineService.IsUsableFileVersion(bv) ? bv : null)
                        : null;
                }
                else
                {
                    _exists[backup] = false;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                CrashReporter.Log($"[CacheFilePrefetch.ReadNrVersion] Backup read failed for '{backup}' — {ex.Message}");
            }
        }

        public void ReadExists(string path) => _exists[path] = File.Exists(path);

        /// <summary>The loop's Streamline pick using the canonical DLL version rule, plus backup/original/custom markers.</summary>
        public void ReadStreamline(string folder, string? installPath = null)
        {
            var (bestPath, bestVersion) = DlssStreamlineService.PickBestStreamlineDll(folder, _dlss.GetFileVersion);
            _streamlineBestDll[folder] = (bestPath, bestVersion);
            var common     = Path.Combine(folder, "sl.common.dll");
            var interposer = Path.Combine(folder, "sl.interposer.dll");
            _exists[common] = File.Exists(common);
            if (!_exists[common]) _exists[interposer] = File.Exists(interposer);
            if (bestPath != null) _versions[bestPath] = bestVersion;

            bool dirExists = Directory.Exists(folder);
            bool hasBackup = dirExists && DlssStreamlineService.HasStreamlineBackup(folder);
            _streamlineHasBackup[folder] = hasBackup;
            _streamlineIsCustom[folder] = dirExists && DlssStreamlineService.IsCustomStreamlineActive(folder);

            if (hasBackup)
            {
                try
                {
                    _streamlineOriginalVersions[folder] = _dlss.ResolveOriginalStreamlineVersion(folder, bestPath, bestVersion, installPath);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
                {
                    CrashReporter.Log($"[CacheFilePrefetch.ReadStreamline] Original version read failed for '{folder}' — {ex.Message}");
                }
            }
        }

        public void ReadEngineHint(string installPath) => _engineHints[installPath] = FormatEngineHint(EngineType.Unreal, installPath);

        public string ReadAddonDeployPath(string installPath)
        {
            var (iniExists, resolved) = ModInstallService.ResolveAddonSearchPathReadOnly(installPath);
            _exists[Path.Combine(installPath, "reshade.ini")] = iniExists;
            var dp = !string.IsNullOrEmpty(resolved) ? resolved : installPath;
            _addonDeployPaths[installPath] = dp;
            return dp;
        }

        public void ReadOverrideResolution(string rootPath, string gameName, string subPath)
        {
            var candidates = subPath.Split('|');
            string? resolvedOverride = null;
            foreach (var candidate in candidates)
            {
                var trimmed = candidate.Trim();
                var overridePath = Path.GetFullPath(Path.Combine(rootPath, trimmed));
                if (trimmed.StartsWith("..") || Directory.Exists(overridePath))
                {
                    resolvedOverride = overridePath;
                    break;
                }
            }
            if (resolvedOverride == null && !Directory.Exists(rootPath))
                resolvedOverride = Path.Combine(rootPath, candidates[0].Trim());
            _resolvedOverrides[OverrideKey(rootPath, gameName)] = resolvedOverride;
        }

        public void ReadUlAddonVersion(string path, bool is32Bit)
        {
            var fileVer = MainViewModel.ReadUlAddonVersion(path);
            _ulVersions[path] = fileVer != null ? UlV4Rules.DisplayVersion(fileVer) : null;
            if (fileVer == null && !_ulMetaVersions.ContainsKey(is32Bit))
                _ulMetaVersions[is32Bit] = ReadUlInstalledVersion(is32Bit);
        }

        public void ReadInstallManifest(string installPath) => _installManifests[installPath] = RhiInstallManifest.Read(installPath);

        public void ReadDofInstalled(string installPath) =>
            _dofInstalled[installPath] = Directory.Exists(installPath) && _dofFix.IsInstalledIn(installPath);

        public void ReadConfigRoot(string installPath, string? engineIniOverride, string gameName, bool forceRefresh = false)
        {
            var key = ConfigRootKey(installPath, engineIniOverride, gameName);
            if (!forceRefresh && _savedConfigRoots != null && _savedConfigRoots.TryGetValue(key, out var cachedRoot)
                && (cachedRoot == null || Directory.Exists(cachedRoot)))
            {
                _configRoots[key] = cachedRoot;
                return;
            }
            _configRoots[key] = AuxInstallService.ResolveGameConfigRoot(installPath, engineIniOverride, gameName);
        }

        public Dictionary<string, string?> ExportConfigRoots() => new(_configRoots, StringComparer.OrdinalIgnoreCase);

        // ── Looked up by the loop (UI thread) ────────────────────────────────
        /// <summary>File version, or null when the file is missing (same as File.Exists + GetFileVersion).</summary>
        public string? Version(string path)
        {
            if (_versions.TryGetValue(path, out var v)) return v;
            Interlocked.Increment(ref _misses);
            return _dlss.GetFileVersion(path);
        }

        /// <summary>The NR DLL's version, read from the real DLL behind an NR Cost Scaler proxy.</summary>
        public string? NrVersion(string path)
        {
            if (_nrVersions.TryGetValue(path, out var v)) return v;
            Interlocked.Increment(ref _misses);
            return ReadNr(path);
        }

        public bool Exists(string path)
        {
            if (_exists.TryGetValue(path, out var e)) return e;
            Interlocked.Increment(ref _misses);
            return File.Exists(path);
        }

        public string? BackupVersion(string backupPath)
        {
            if (_backupVersions.TryGetValue(backupPath, out var v)) return v;
            try
            {
                if (!File.Exists(backupPath) || new FileInfo(backupPath).Length <= 0) return null;
                var bv = _dlss.GetFileVersion(backupPath);
                return DlssStreamlineService.IsUsableFileVersion(bv) ? bv : null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        public (string? Path, string? Version) PickBestStreamlineDll(string folder)
        {
            if (_streamlineBestDll.TryGetValue(folder, out var v)) return v;
            Interlocked.Increment(ref _misses);
            return DlssStreamlineService.PickBestStreamlineDll(folder, Version);
        }

        public string? ResolveOriginalDllVersion(string dllPath, string? currentVersion)
        {
            var backup = dllPath + ".original";
            if (!Exists(backup)) return DlssStreamlineService.IsUsableFileVersion(currentVersion) ? currentVersion : null;
            if (_backupIsSentinel.TryGetValue(backup, out var isSentinel))
                return isSentinel
                    ? (DlssStreamlineService.IsUsableFileVersion(currentVersion) ? currentVersion : null)
                    : BackupVersion(backup);
            try
            {
                if (new FileInfo(backup).Length == 0)
                    return DlssStreamlineService.IsUsableFileVersion(currentVersion) ? currentVersion : null;
                return BackupVersion(backup);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        public string? StreamlineOriginalVersion(string folder, string? interposerPath, string? currentVersion, string? installPath = null)
        {
            if (_streamlineOriginalVersions.TryGetValue(folder, out var v)) return v;
            if (!StreamlineHasBackup(folder))
                return DlssStreamlineService.IsUsableFileVersion(currentVersion) ? currentVersion : null;
            return _dlss.ResolveOriginalStreamlineVersion(folder, interposerPath, currentVersion, installPath);
        }

        public bool StreamlineHasBackup(string folder)
        {
            if (_streamlineHasBackup.TryGetValue(folder, out var v)) return v;
            Interlocked.Increment(ref _misses);
            return Directory.Exists(folder) && DlssStreamlineService.HasStreamlineBackup(folder);
        }

        public bool StreamlineIsCustom(string folder)
        {
            if (_streamlineIsCustom.TryGetValue(folder, out var v)) return v;
            Interlocked.Increment(ref _misses);
            return DlssStreamlineService.IsCustomStreamlineActive(folder);
        }

        public string EngineHint(string installPath)
        {
            if (_engineHints.TryGetValue(installPath, out var h)) return h;
            Interlocked.Increment(ref _misses);
            return FormatEngineHint(EngineType.Unreal, installPath);
        }

        public string AddonDeployPath(string installPath)
        {
            if (_addonDeployPaths.TryGetValue(installPath, out var dp)) return dp;
            Interlocked.Increment(ref _misses);
            return ModInstallService.GetAddonDeployPath(installPath);
        }

        public RhiInstallManifest? InstallManifest(string installPath)
        {
            if (_installManifests.TryGetValue(installPath, out var m)) return m;
            Interlocked.Increment(ref _misses);
            return RhiInstallManifest.Read(installPath);
        }

        public bool DofInstalled(string installPath)
        {
            if (_dofInstalled.TryGetValue(installPath, out var v)) return v;
            Interlocked.Increment(ref _misses);
            return Directory.Exists(installPath) && _dofFix.IsInstalledIn(installPath);
        }

        public string? ConfigRoot(string installPath, string? engineIniOverride, string gameName)
        {
            if (_configRoots.TryGetValue(ConfigRootKey(installPath, engineIniOverride, gameName), out var root))
                return root;
            Interlocked.Increment(ref _misses);
            return AuxInstallService.ResolveGameConfigRoot(installPath, engineIniOverride, gameName);
        }

        public bool TryGetResolvedOverride(string rootPath, string gameName, out string? resolvedOverride)
            => _resolvedOverrides.TryGetValue(OverrideKey(rootPath, gameName), out resolvedOverride);

        public string? UlAddonVersion(string path)
        {
            if (_ulVersions.TryGetValue(path, out var v)) return v;
            Interlocked.Increment(ref _misses);
            var fileVer = MainViewModel.ReadUlAddonVersion(path);
            return fileVer != null ? UlV4Rules.DisplayVersion(fileVer) : null;
        }

        public string? UlMetaVersion(bool is32Bit)
        {
            if (_ulMetaVersions.TryGetValue(is32Bit, out var v)) return v;
            Interlocked.Increment(ref _misses);
            return ReadUlInstalledVersion(is32Bit);
        }

        public string Summary =>
            $"{_versions.Count + _nrVersions.Count} DLL versions, {_engineHints.Count} Unreal versions, {_configRoots.Count} config roots, {Volatile.Read(ref _misses)} read in the loop";

        private string? ReadNr(string path) =>
            File.Exists(path) ? _dlss.GetFileVersion(DlssNrCostScalerService.ResolveRealNrDllPath(path)) : null;
    }

    /// <summary>
    /// Reads, on a background thread, all disk data the cache-phase card loop needs
    /// (DLSS/Streamline versions & backup markers, Unreal versions, ReLimiter/MFG/DOF/reshade.ini presence,
    /// OptiScaler install manifests, AppData config roots, and global INI presence).
    /// A failure leaves the rest to the loop, which reads anything missing itself.
    /// </summary>
    private async Task<CacheFilePrefetch> PrefetchCacheFileInfoAsync(
        SavedGameLibrary savedLib,
        IReadOnlyList<DetectedGame> allGames,
        RemoteManifest? cachedManifest,
        HashSet<string> osInstallPaths)
    {
        DlssStreamlineService.SeedFileVersionCache(savedLib.FileVersionCache);
        var prefetch = new CacheFilePrefetch(_dlssStreamlineService, _dofFixService, savedLib.GameConfigRoots);

        // Collected here (UI thread, in-memory only): the same keys and folders the loop uses
        var versionPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var nrPaths      = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var existsPaths  = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var slFolders    = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var gameProbes   = new List<(string InstallPath, string? OverrideSubPath, string RootPath, string GameName, EngineType Engine, bool Is32Bit, string? Rtx40MfgDll, string? EngineIniOverride, bool NeedManifest, bool NeedDof, bool IsLastSelected)>(allGames.Count);
        var lastSelKey   = !string.IsNullOrEmpty(savedLib.LastSelectedGame) ? GameKey.Parse(savedLib.LastSelectedGame) : default;

        foreach (var game in allGames)
        {
            if (savedLib.DlssPathsCache != null
                && savedLib.DlssPathsCache.TryGetValue(GameKey.FromCard(game.Name, game.Source ?? "").ToKey(), out var c))
            {
                if (c.DlssPath  != null) { versionPaths.Add(c.DlssPath);  existsPaths.Add(c.DlssPath + ".original"); }
                if (c.DlssdPath != null) { versionPaths.Add(c.DlssdPath); existsPaths.Add(c.DlssdPath + ".original"); }
                if (c.DlssgPath != null) { versionPaths.Add(c.DlssgPath); existsPaths.Add(c.DlssgPath + ".original"); }
                if (c.DlssnrPath != null)
                {
                    nrPaths.Add(c.DlssnrPath);
                    existsPaths.Add(c.DlssnrPath + ".original");
                    existsPaths.Add(c.DlssnrPath + ".rhi_custom");
                }
                if (c.StreamlineFolder != null) slFolders.TryAdd(c.StreamlineFolder, game.InstallPath);
            }

            if (string.IsNullOrEmpty(game.InstallPath)) continue;
            var rootKey = game.InstallPath.TrimEnd('\\', '/').ToLowerInvariant();
            var installPath = _resolvedPathCache.TryGetValue(rootKey, out var resolved) ? resolved : game.InstallPath;
            _installPathOverrides.TryGetValue(game.Name, out var subPath);

            var engine = EngineType.Unknown;
            if (_engineTypeCache.TryGetValue(rootKey, out var cachedEngine))
                engine = Enum.TryParse<EngineType>(cachedEngine, out var e) ? e : EngineType.Unknown;
            var engineOverrideLabel = ResolveEngineOverride(game.Name, out var engineOverride);
            if (engineOverrideLabel != null) engine = engineOverride;
            else if ((engine == EngineType.Unknown || engine == EngineType.UnrealLegacy) && KnownUnrealFromData(game.Name, cachedManifest))
                engine = EngineType.Unreal;

            var resolvedKey = installPath.ToLowerInvariant();
            var machineType = _bitnessCache.TryGetValue(resolvedKey, out var cachedMachine) ? cachedMachine : MachineType.x64;
            bool is32Bit = ResolveIs32Bit(game.Name, machineType, game.Source ?? "");
            var rtx40MfgDll = GetRtx40MfgInstalledAs(game.Name, game.Source ?? "");

            // Pre-compute EngineIniProjectOverride (pure in-memory) so ResolveGameConfigRoot hits the cache
            string? engineIniOverride = null;
            string? pcgwEngine = null;
            if (cachedManifest?.EngineIniPathOverrides != null
                && cachedManifest.EngineIniPathOverrides.TryGetValue(game.Name, out var eiOverride)
                && !string.IsNullOrEmpty(eiOverride))
            {
                engineIniOverride = eiOverride;
            }
            else if (engine == EngineType.Unreal)
            {
                var pcgwInfo = _pcgwService.GetCachedApiInfo(game.Name, game.SteamAppId);
                pcgwEngine = pcgwInfo?.Engine;
                if (pcgwInfo?.ConfigPath != null || pcgwInfo?.ConfigPathXbox != null)
                {
                    bool isXbox = string.Equals(game.Source, "Xbox", StringComparison.OrdinalIgnoreCase)
                               || string.Equals(game.Source, "Game Pass", StringComparison.OrdinalIgnoreCase);
                    if (!isXbox || pcgwInfo?.ConfigPathXbox != null)
                        engineIniOverride = AuxInstallService.PcgwConfigPathToCandidates(isXbox ? pcgwInfo?.ConfigPathXbox : pcgwInfo?.ConfigPath);
                }
            }

            string previewHint = cachedManifest?.EngineHintOverrides != null
                && cachedManifest.EngineHintOverrides.TryGetValue(game.Name, out var mh)
                ? mh
                : (pcgwEngine ?? "");
            bool needDof = engine == EngineType.Unreal
                || _dofFixService.IsGameEligible(previewHint, is32Bit, game.Name);
            bool isLastSelected = !string.IsNullOrEmpty(savedLib.LastSelectedGame)
                && lastSelKey.MatchesName(game.Name);

            gameProbes.Add((installPath, subPath, game.InstallPath, game.Name, engine, is32Bit, rtx40MfgDll, engineIniOverride, osInstallPaths.Contains(installPath), needDof, isLastSelected));
        }

        var work = new List<Action>(versionPaths.Count + nrPaths.Count + existsPaths.Count + slFolders.Count + gameProbes.Count + 1);
        work.Add(prefetch.ReadGlobalBackup);
        foreach (var p in versionPaths) work.Add(() => prefetch.ReadVersion(p));
        foreach (var p in nrPaths)      work.Add(() => prefetch.ReadNrVersion(p));
        foreach (var p in existsPaths)  work.Add(() => prefetch.ReadExists(p));
        foreach (var sl in slFolders)
        {
            var folder = sl.Key;
            var ip = sl.Value;
            work.Add(() => prefetch.ReadStreamline(folder, ip));
        }
        foreach (var probe in gameProbes)
        {
            var gp = probe;
            work.Add(() =>
            {
                var effectivePath = gp.InstallPath;
                if (!string.IsNullOrEmpty(gp.OverrideSubPath))
                {
                    prefetch.ReadOverrideResolution(gp.RootPath, gp.GameName, gp.OverrideSubPath);
                    if (prefetch.TryGetResolvedOverride(gp.RootPath, gp.GameName, out var ro) && ro != null)
                        effectivePath = ro;
                }
                if (string.IsNullOrEmpty(effectivePath)) return;

                if (gp.Engine == EngineType.Unreal)
                    prefetch.ReadEngineHint(effectivePath);

                // Single read-only stat populates both addon deploy path and reshade.ini existence
                var ulDeployPath = prefetch.ReadAddonDeployPath(effectivePath);
                var ulFileName = GetUlFileName(gp.Is32Bit);
                var ulInAddon = Path.Combine(ulDeployPath, ulFileName);
                prefetch.ReadExists(ulInAddon);
                if (prefetch.Exists(ulInAddon))
                {
                    prefetch.ReadUlAddonVersion(ulInAddon, gp.Is32Bit);
                }
                else if (!string.Equals(ulDeployPath, effectivePath, StringComparison.OrdinalIgnoreCase))
                {
                    var ulDirect = Path.Combine(effectivePath, ulFileName);
                    prefetch.ReadExists(ulDirect);
                    if (prefetch.Exists(ulDirect))
                        prefetch.ReadUlAddonVersion(ulDirect, gp.Is32Bit);
                }

                prefetch.ReadExists(Path.Combine(ulDeployPath, "renodx-mfgunlock.addon64"));
                prefetch.ReadExists(Path.Combine(effectivePath, MfgUnlockService.StandaloneMarkerFile));
                prefetch.ReadExists(Path.Combine(effectivePath, MfgUnlockService.Helper32Folder, MfgUnlockService.Helper32MarkerName));
                if (!string.IsNullOrEmpty(gp.Rtx40MfgDll))
                    prefetch.ReadExists(Path.Combine(effectivePath, gp.Rtx40MfgDll));
                if (gp.NeedManifest)
                    prefetch.ReadInstallManifest(effectivePath);
                if (gp.NeedDof)
                    prefetch.ReadDofInstalled(effectivePath);
                prefetch.ReadConfigRoot(effectivePath, gp.EngineIniOverride, gp.GameName, forceRefresh: gp.IsLastSelected);
            });
        }

        try
        {
            // Its own thread, not a thread-pool job: at startup the pool is busy with other startup work, and a
            // queued Task.Run waited for it (896 ms on a first launch, longer than reading on the UI thread).
            // Parallel.ForEach runs on that thread at once; pool threads join as they free up.
            int dop = Math.Clamp(Environment.ProcessorCount, 4, 8);
            await Task.Factory.StartNew(
                () => Parallel.ForEach(work, new ParallelOptions { MaxDegreeOfParallelism = dop }, a => a()),
                CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }
        catch (AggregateException ex)
        {
            // Whatever was read stays usable; the loop reads the rest itself
            _crashReporter.Log($"[MainViewModel.PrefetchCacheFileInfoAsync] Prefetch failed — {ex.InnerException?.Message ?? ex.Message}");
        }
        return prefetch;
    }
}
