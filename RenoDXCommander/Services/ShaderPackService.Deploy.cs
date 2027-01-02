// ShaderPackService.Deploy.cs — Shader deployment, sync, pruning, marker/ownership
using System.Text.Json;

namespace RenoDXCommander.Services;

public partial class ShaderPackService
{
    // ── Pack filtering ────────────────────────────────────────────────────────────

    /// <summary>
    /// Expands a set of pack IDs to include all transitive dependencies (Requires).
    /// Prevents infinite loops via visited-set tracking.
    /// </summary>
    public IEnumerable<string> ExpandPackDependencies(IEnumerable<string> packIds)
        => ExpandDependencies(packIds);

    /// <summary>
    /// Expands a set of pack IDs to include all transitive dependencies (Requires).
    /// Prevents infinite loops via visited-set tracking.
    /// </summary>
    private IEnumerable<string> ExpandDependencies(IEnumerable<string> packIds)
    {
        var result = new HashSet<string>(packIds, StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<string>(result);
        while (queue.Count > 0)
        {
            var id = queue.Dequeue();
            var pack = _packs.FirstOrDefault(p => p.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (pack?.Requires == null) continue;
            foreach (var dep in pack.Requires)
            {
                if (result.Add(dep))
                    queue.Enqueue(dep);
            }
        }
        return result;
    }

    /// <summary>
    /// Returns packs whose Id is in the given set. Unknown IDs are silently ignored.
    /// </summary>
    private IEnumerable<ShaderPack> PacksForIds(IEnumerable<string> packIds)
    {
        var idSet = new HashSet<string>(packIds, StringComparer.OrdinalIgnoreCase);
        return _packs.Where(p => idSet.Contains(p.Id));
    }

    /// <summary>
    /// Deploys only the packs matching the given <paramref name="packIds"/>,
    /// plus any transitive dependencies declared via <see cref="ShaderPack.Requires"/>.
    /// Used to deploy the user's chosen subset of shader packs.
    /// </summary>
    private void DeployPacksIfAbsent(IEnumerable<string> packIds, string destShadersDir, string destTexturesDir,
        Dictionary<string, HashSet<string>>? fileExclusions = null)
    {
        var expandedIds = ExpandDependencies(packIds);
        var shadersFiles = new List<string>();
        var texturesFiles = new List<string>();

        foreach (var pack in PacksForIds(expandedIds))
        {
            try
            {
                var d = ReadSettings();
                if (d == null || !d.TryGetValue(FileListKey(pack.Id), out var json) || string.IsNullOrEmpty(json))
                    continue;
                var files = JsonSerializer.Deserialize<List<string>>(json) ?? new();
                // Build exclusion set for this pack (leaf filenames)
                HashSet<string>? excluded = null;
                fileExclusions?.TryGetValue(pack.Id, out excluded);
                foreach (var rel in files)
                {
                    if (rel.StartsWith("Shaders" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    {
                        var relSub = rel.Substring("Shaders".Length + 1);
                        if (excluded != null && excluded.Contains(Path.GetFileName(relSub))) continue;
                        shadersFiles.Add(relSub);
                    }
                    else if (rel.StartsWith("Textures" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                        texturesFiles.Add(rel.Substring("Textures".Length + 1));
                }
            }
            catch (Exception ex) { CrashReporter.Log($"[ShaderPackService] Failed to read pack record — {ex.Message}"); }
        }

        bool hasRecords = shadersFiles.Count > 0 || texturesFiles.Count > 0;

        if (hasRecords)
        {
            EnsureReShadeHeaders(shadersFiles);
            DeployFileListIfAbsent(ShadersDir, destShadersDir, shadersFiles);
            DeployFileListIfAbsent(TexturesDir, destTexturesDir, texturesFiles);
        }
    }

    /// <summary>
    /// Deploys all known packs to the destination directories.
    /// Fallback used by <see cref="DeployToGameFolder"/> when no specific pack IDs are provided.
    /// </summary>
    private void DeployAllPacksIfAbsent(string destShadersDir, string destTexturesDir,
        Dictionary<string, HashSet<string>>? fileExclusions = null)
    {
        DeployPacksIfAbsent(_packs.Select(p => p.Id), destShadersDir, destTexturesDir, fileExclusions);
    }

    /// <summary>
    /// ReShade framework headers that all shader packs depend on.
    /// These must always be deployed alongside any pack so that shaders can compile.
    /// </summary>
    private static readonly string[] ReShadeHeaders = { "ReShade.fxh", "ReShadeUI.fxh" };

    /// <summary>The pack whose ReShade.fxh / ReShadeUI.fxh are copied to the staging root for every pack.</summary>
    private const string FrameworkHeaderPackId = "CrosireMaster";

    /// <summary>
    /// Ensures the ReShade framework headers (reshade.fxh, reshadeui.fxh) are included
    /// in the deploy list whenever any shader pack files are being deployed.
    /// These headers live in the staging Shaders folder but aren't tracked per-pack.
    /// </summary>
    private static void EnsureReShadeHeaders(List<string> shadersFiles)
    {
        foreach (var header in ReShadeHeaders)
        {
            if (!shadersFiles.Contains(header, StringComparer.OrdinalIgnoreCase))
                shadersFiles.Add(header);
        }
    }

    // ── Marker / ownership helpers ────────────────────────────────────────────────

    /// <summary>
    /// Returns true if the reshade-shaders folder in <paramref name="gameDir"/>
    /// was placed there by RDXC (contains our marker file).
    /// </summary>
    public bool IsManagedByRdxc(string gameDir)
    {
        var marker = Path.Combine(gameDir, GameReShadeShaders, ManagedMarkerFileName);
        return File.Exists(marker);
    }

    /// <summary>
    /// False (and logged) when the game folder is gone. Deploying would re-create it (CreateDirectory makes the whole
    /// chain): a deleted game, often a manually added one whose card stays, got its folder back with shaders on every sync.
    /// </summary>
    private static bool GameFolderExists(string gameDir, string caller)
    {
        if (!string.IsNullOrWhiteSpace(gameDir) && Directory.Exists(gameDir)) return true;
        CrashReporter.Log($"[ShaderPackService.{caller}] Skipping — game folder no longer exists: {gameDir}");
        return false;
    }

    /// <summary>
    /// Writes the RHI ownership marker into the reshade-shaders folder.
    /// Call after creating the folder so future runs recognise it as ours.
    /// </summary>
    private void WriteMarker(string gameDir)
    {
        try
        {
            var rsDir = Path.Combine(gameDir, GameReShadeShaders);
            var marker = Path.Combine(rsDir, ManagedMarkerFileName);
            Directory.CreateDirectory(rsDir);
            // Skip the write when the marker is already correct (this runs on every sync).
            if (File.Exists(marker) && File.ReadAllText(marker) == ManagedMarkerContent) return;
            File.WriteAllText(marker, ManagedMarkerContent);
        }
        catch (Exception ex)
        { CrashReporter.Log($"[ShaderPackService.WriteMarkerFile] Failed to write marker — {ex.Message}"); }
    }

    /// <summary>
    /// If a user-owned reshade-shaders folder was previously renamed to
    /// reshade-shaders-original, rename it back. Called on RS/DC uninstall.
    /// </summary>
    public void RestoreOriginalIfPresent(string gameDir)
    {
        var orig = Path.Combine(gameDir, GameReShadeOriginal);
        var current = Path.Combine(gameDir, GameReShadeShaders);
        if (!Directory.Exists(orig)) return;
        // Only restore if our managed copy is gone
        if (!Directory.Exists(current))
        {
            try { Directory.Move(orig, current); }
            catch (Exception ex)
            { CrashReporter.Log($"[ShaderPackService.RestoreOriginalShaders] Failed to restore original — {ex.Message}"); }
        }
    }

    // ── Game folder deployment ────────────────────────────────────────────────────

    /// <summary>
    /// Deploys staging shaders to <c>gameDir\reshade-shaders\</c>.
    /// If a pre-existing non-RDXC reshade-shaders folder is found, it is renamed
    /// to reshade-shaders-original before creating our managed folder.
    /// When <paramref name="packIds"/> is null, all packs are deployed (fallback for LumaService).
    /// </summary>
    public void DeployToGameFolder(string gameDir, IEnumerable<string>? packIds = null,
        Dictionary<string, HashSet<string>>? fileExclusions = null)
    {
        if (!GameFolderExists(gameDir, "DeployToGameFolder")) return;
        var rsDir = Path.Combine(gameDir, GameReShadeShaders);

        // If an existing reshade-shaders folder is NOT ours, preserve it; if it can't be moved
        // aside, leave it alone (deploying into it would make it look RHI-managed).
        if (!PreserveUnmanagedFolder(gameDir, "DeployToGameFolder")) return;

        if (packIds != null)
            DeployPacksIfAbsent(packIds, Path.Combine(rsDir, "Shaders"), Path.Combine(rsDir, "Textures"), fileExclusions);
        else
            DeployAllPacksIfAbsent(Path.Combine(rsDir, "Shaders"), Path.Combine(rsDir, "Textures"), fileExclusions);
        WriteMarker(gameDir);
    }

    /// <summary>
    /// Removes the RDXC-managed reshade-shaders folder (only if our marker is present).
    /// If a pre-existing folder was renamed to reshade-shaders-original, it is left alone;
    /// RestoreOriginalIfPresent() handles restoring it on RS/DC uninstall.
    /// If the folder has no marker (user-owned), rename it to reshade-shaders-original.
    /// Called when DC is installed to the same folder (ReShade uses DC global path).
    /// </summary>
    public void RemoveFromGameFolder(string gameDir)
    {
        var rsDir = Path.Combine(gameDir, GameReShadeShaders);
        if (!Directory.Exists(rsDir)) return;

        if (IsManagedByRdxc(gameDir))
        {
            try { DeleteManagedContents(rsDir); }
            catch (Exception ex) { CrashReporter.Log($"[ShaderPackService.RemoveFromGameFolder] Failed to remove managed reshade-shaders — {ex.Message}"); }
        }
        else
        {
            // User-owned folder — rename to preserve it
            var origDir = Path.Combine(gameDir, GameReShadeOriginal);
            if (!Directory.Exists(origDir))
                try { Directory.Move(rsDir, origDir); }
                catch (Exception ex) { CrashReporter.Log($"[ShaderPackService.RemoveFromGameFolder] Failed to rename user reshade-shaders — {ex.Message}"); }
            else
                CrashReporter.Log($"[ShaderPackService.RemoveFromGameFolder] reshade-shaders-original already exists in {gameDir}; skipping rename of user folder");
        }
    }

    /// <summary>
    /// Before RHI deploys into gameDir\reshade-shaders: when the folder exists and has no RHI
    /// marker (the user's or the game's own), move it to reshade-shaders-original. Returns false
    /// when it's still there afterwards (an -original already exists, or the move failed): the
    /// caller must then not deploy, mirror or write the marker, or the user's files are lost.
    /// An empty unmanaged folder holds nothing to lose and is taken over.
    /// </summary>
    internal bool PreserveUnmanagedFolder(string gameDir, string caller)
    {
        var rsDir = Path.Combine(gameDir, GameReShadeShaders);
        if (!Directory.Exists(rsDir) || IsManagedByRdxc(gameDir)) return true;

        var origDir = Path.Combine(gameDir, GameReShadeOriginal);
        try
        {
            if (!Directory.EnumerateFileSystemEntries(rsDir, "*", SearchOption.AllDirectories)
                    .Any(e => File.Exists(e)))
                return true;
            if (!Directory.Exists(origDir))
            {
                Directory.Move(rsDir, origDir);
                CrashReporter.Log($"[ShaderPackService.{caller}] Moved the existing reshade-shaders to reshade-shaders-original in {gameDir}");
                return true;
            }
            CrashReporter.Log($"[ShaderPackService.{caller}] {gameDir} has its own reshade-shaders and a reshade-shaders-original already; leaving both alone and not deploying shaders");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[ShaderPackService.{caller}] Couldn't move the existing reshade-shaders in {gameDir} aside; not deploying shaders — {ex.Message}");
        }
        return false;
    }

    // ── Global sync (called on Refresh) ──────────────────────────────────────────

    /// <summary>
    /// Files a component needs in a game's reshade-shaders folder whatever its shader selection:
    /// gameDir → (path inside reshade-shaders, e.g. "Shaders\Uplift.fx", staged source). They're
    /// added to every sync's plan, so the mirror never prunes them. Set at startup (App.xaml.cs).
    /// </summary>
    public static Func<string, IReadOnlyList<(string Rel, string Source)>>? ExtraGameFiles { get; set; }

    internal const int DefaultMaxBusySyncAttempts = 12;

    /// <summary>
    /// Synchronises the game-local reshade-shaders folder to match the current selection.
    /// Null/empty selection → remove managed shaders and restore originals.
    /// Custom shader sentinel → the user-managed custom directories (packs beside it are deployed as well).
    /// Non-empty selection → prune unselected pack files and deploy selected packs.
    /// </summary>
    public void SyncGameFolder(string gameDir, IEnumerable<string>? selectedPackIds = null,
        Dictionary<string, HashSet<string>>? fileExclusions = null)
        => _ = SyncGameFolderWithResult(gameDir, selectedPackIds, fileExclusions);

    /// <inheritdoc/>
    public Task<ShaderSyncResult> SyncGameFolderAndAwaitAsync(
        string gameDir,
        IEnumerable<string>? selectedPackIds = null,
        Dictionary<string, HashSet<string>>? fileExclusions = null,
        bool ensurePacks = true,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
        => SyncGameFolderAndAwaitCoreAsync(
            gameDir, selectedPackIds, fileExclusions, ensurePacks, progress,
            maxAttempts: DefaultMaxBusySyncAttempts,
            afterEnsureBeforeSync: null,
            cancellationToken: cancellationToken);

    internal async Task<ShaderSyncResult> SyncGameFolderAndAwaitCoreAsync(
        string gameDir,
        IEnumerable<string>? selectedPackIds,
        Dictionary<string, HashSet<string>>? fileExclusions,
        bool ensurePacks,
        IProgress<string>? progress,
        int maxAttempts,
        Func<Task>? afterEnsureBeforeSync,
        CancellationToken cancellationToken, Action? finishInstall = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var packList = selectedPackIds?.Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        if (ensurePacks && packList is { Count: > 0 })
            await EnsurePacksAsync(packList, progress, cancellationToken).ConfigureAwait(false);

        if (afterEnsureBeforeSync != null)
            await afterEnsureBeforeSync().ConfigureAwait(false);

        var effectiveExclusions = fileExclusions;
        if (effectiveExclusions == null && packList is { Count: > 0 })
        {
            effectiveExclusions = await Task.Run(() => packList
                .ToDictionary(id => id, id => GetExcludedFiles(id), StringComparer.OrdinalIgnoreCase),
                cancellationToken).ConfigureAwait(false);
        }

        maxAttempts = Math.Max(1, maxAttempts);
        ShaderSyncResult lastResult = new() { Attempts = 0 };

        for (int attempt = 1; attempt <= maxAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var result = await Task.Run(
                () => SyncGameFolderWithResult(gameDir, packList, effectiveExclusions, finishInstall),
                cancellationToken).ConfigureAwait(false);

            lastResult = new ShaderSyncResult
            {
                SkippedBusyPacks = result.SkippedBusyPacks,
                SkippedBusyHeaderSuppliers = result.SkippedBusyHeaderSuppliers,
                FailedCopies = result.FailedCopies,
                Problems = result.Problems,
                Attempts = attempt,
            };

            if (lastResult.Completed)
                return lastResult;

            // Only retry when specific pack/header locks were skipped. Pure I/O copy failures
            // have no pack lock to wait on and must surface distinctly without spinning retries.
            if (!lastResult.HasBusySkips || attempt >= maxAttempts)
                break;

            var waitIds = new HashSet<string>(lastResult.SkippedBusyPacks, StringComparer.OrdinalIgnoreCase);
            foreach (var supplierId in lastResult.SkippedBusyHeaderSuppliers)
                waitIds.Add(supplierId);

            CrashReporter.Log(
                $"[ShaderPackService.SyncGameFolderAndAwaitAsync] Attempt {attempt}/{maxAttempts} for '{gameDir}' skipped busy pack(s): " +
                $"[{string.Join(", ", waitIds)}] — waiting for lock release before retry");

            await WaitForPackLocksAsync(waitIds, cancellationToken).ConfigureAwait(false);

            if (lastResult.SkippedBusyHeaderSuppliers.Count > 0)
                EnsureRootFrameworkHeadersFromStaging();
        }

        CrashReporter.Log(
            $"[ShaderPackService.SyncGameFolderAndAwaitAsync] Stopped after {lastResult.Attempts} attempt(s) for '{gameDir}' — {lastResult.FormatIncompleteReason()}");
        return lastResult;
    }

    internal ShaderSyncResult SyncGameFolderWithResult(string gameDir, IEnumerable<string>? selectedPackIds = null,
        Dictionary<string, HashSet<string>>? fileExclusions = null, Action? finishInstall = null)
    {
        if (!GameFolderExists(gameDir, "SyncGameFolder"))
            return ShaderSyncResult.Failed("Game folder is missing.");
        lock (FolderGate(gameDir))
        {
            if (SafeModeService.ShouldSkip(gameDir, "Shader sync"))
                return ShaderSyncResult.Failed("Shader deployment deferred by Safe Mode.");
            return SyncLocked(gameDir, selectedPackIds, fileExclusions, finishInstall);
        }
    }

    private ShaderSyncResult SyncLocked(string gameDir, IEnumerable<string>? selectedPackIds,
        Dictionary<string, HashSet<string>>? fileExclusions, Action? finishInstall)
    {
        // Shaders a component needs in this game whatever the shader selection (GITC Uplift)
        IReadOnlyList<(string Rel, string Source)> extras = Array.Empty<(string, string)>();
        try { extras = ExtraGameFiles?.Invoke(gameDir) ?? extras; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { return ShaderSyncResult.Failed($"Extra files lookup failed: {ex.Message}"); }

        // Null/empty selection → Shaders are Off.
        if (selectedPackIds == null || !selectedPackIds.Any())
        {
            if (extras.Count == 0)
            {
                CrashReporter.Log($"[ShaderPackService.SyncGameFolder] No packs selected → removing managed shaders for {gameDir}");
                return TurnShadersOff(gameDir, finishInstall);
            }
            // A component (e.g. GITC Uplift / HSF / URTI) still needs its own shader files, but the user has
            // Shaders set to Off — never move or wipe their unmanaged reshade-shaders folder. If the folder was
            // previously RHI-managed, restore their original folder first, then overlay only the component files.
            return SyncExtrasIntoUnmanagedFolder(gameDir, extras, finishInstall);
        }

        var rsDir = Path.Combine(gameDir, GameReShadeShaders);
        var original = Path.Combine(gameDir, GameReShadeOriginal);
        bool hadOriginal = Directory.Exists(original);
        if (!PreserveUnmanagedFolder(gameDir, "SyncGameFolder"))
            return ShaderSyncResult.Failed("Cannot move the existing reshade-shaders folder aside. Check reshade-shaders-original and folder permissions.");

        bool moved = !hadOriginal && Directory.Exists(original);
        var tx = finishInstall != null || moved ? new InstallFileTransaction(CrashReporter.Log, "shader") : null;
        bool committed = false;
        try
        {
            var result = SyncPlan(gameDir, rsDir, selectedPackIds, fileExclusions, extras, tx);
            if (!result.Completed) return result;
            finishInstall?.Invoke();
            committed = true;
            tx?.Commit();
            return result;
        }
        finally
        {
            if (!committed && tx != null)
            {
                tx.Rollback();
                // Only empty directories may remain. Never remove an untracked file on rollback.
                if (moved || !IsManagedByRdxc(gameDir))
                {
                    RemoveEmptyShaderDirs(rsDir);
                    if (moved) Directory.Move(original, rsDir);
                }
            }
        }
    }

    /// <summary>
    /// Deploys component-required extra shaders (e.g. GITC Uplift / HSF / URTI) when the user has
    /// Shaders set to Off, without moving aside or wiping an unmanaged reshade-shaders folder.
    /// </summary>
    private ShaderSyncResult SyncExtrasIntoUnmanagedFolder(
        string gameDir,
        IReadOnlyList<(string Rel, string Source)> extras,
        Action? finishInstall)
    {
        if (IsManagedByRdxc(gameDir))
        {
            var offResult = TurnShadersOff(gameDir, finishInstall: null);
            if (!offResult.Completed) return offResult;
        }

        var rsDir = Path.Combine(gameDir, GameReShadeShaders);
        var failed = new List<string>();
        int copied = 0;

        if (extras.Any(e => CrcgiService.IsStableShaderSource(e.Source)))
        {
            // A bare CRCGI install still includes ReShade.fxh. Never replace
            // an existing framework header in the user's shader folder.
            extras = extras.Concat(ReShadeHeaders.Select(h =>
                (Path.Combine("Shaders", h), Path.Combine(ShadersDir, h)))).ToList();
        }

        foreach (var (rel, source) in extras)
        {
            if (string.IsNullOrWhiteSpace(rel) || string.IsNullOrWhiteSpace(source) || !File.Exists(source))
                continue;
            var dest = FileHelper.SafeCombine(rsDir, rel);
            if (dest == null)
            {
                CrashReporter.Log($"[ShaderPackService.SyncExtrasIntoUnmanagedFolder] Skipped '{rel}' — path leaves reshade-shaders");
                continue;
            }
            // Don't overwrite an existing shared header (e.g. ReShade.fxh) in the user's own unmanaged shader folder
            bool crcgi = CrcgiService.IsStableShaderSource(source);
            if (!crcgi && rel.EndsWith(".fxh", StringComparison.OrdinalIgnoreCase) && File.Exists(dest))
                continue;
            try
            {
                if (File.Exists(dest) && (crcgi ? VulkanLayerService.FilesIdentical(source, dest) : !IsFileStale(source, dest)))
                    continue;
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                if (crcgi)
                {
                    AuxInstallService.SentinelBackup(dest);
                    if (!File.Exists(dest + ".original"))
                        throw new IOException($"Could not back up {dest}");
                }
                File.Copy(source, dest, overwrite: true);
                copied++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                CrashReporter.Log($"[ShaderPackService.SyncExtrasIntoUnmanagedFolder] Copy failed '{rel}' — {ex.Message}");
                failed.Add(rel);
            }
        }

        if (copied > 0)
            CrashReporter.Log($"[ShaderPackService.SyncExtrasIntoUnmanagedFolder] '{gameDir}': {copied} component shader(s) updated in unmanaged reshade-shaders (user shaders preserved)");

        if (failed.Count == 0)
            finishInstall?.Invoke();

        return new ShaderSyncResult
        {
            FailedCopies = failed,
            Attempts = 1,
        };
    }

    private ShaderSyncResult SyncPlan(string gameDir, string rsDir, IEnumerable<string>? selectedPackIds,
        Dictionary<string, HashSet<string>>? fileExclusions,
        IReadOnlyList<(string Rel, string Source)> extras, InstallFileTransaction? tx)
    {
        // Work out exactly which files the folder should hold, then mirror it (copy missing or
        // changed files, delete the rest). Same result as the old wipe-and-redeploy, but no
        // writes when nothing changed.
        selectedPackIds ??= Array.Empty<string>();
        var plan = new ShaderFolderPlan();
        bool deferPruning = false;
        var skippedBusyPacks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var skippedBusyHeaderSuppliers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var selectedList = selectedPackIds.ToList();
        if (selectedList.Count > 0)
        {
            bool allCustom = selectedList.Contains(CustomShaderSentinel, StringComparer.OrdinalIgnoreCase);
            var customFilePacks = new HashSet<string>(
                selectedList.Where(IsCustomFilePackId),
                StringComparer.OrdinalIgnoreCase);
            var normalPacks = selectedList
                .Where(id => !id.Equals(CustomShaderSentinel, StringComparison.OrdinalIgnoreCase) && !IsCustomFilePackId(id))
                .ToList();
            if (normalPacks.Count > 0)
                AddPackFiles(plan, normalPacks, fileExclusions, gameDir, out deferPruning, skippedBusyPacks, skippedBusyHeaderSuppliers);
            if (allCustom)
            {
                // Custom shader source: the user's Custom\Shaders and Custom\Textures folders, whole. Packs can be in the
                // selection too ("Global + Select" on top of global custom shaders); the user's own files win.
                Directory.CreateDirectory(CustomShadersDir);
                Directory.CreateDirectory(CustomTexturesDir);
                AddCustomFiles(plan, selectedCustomPackIds: null, fileExclusions: null);
            }
            else if (customFilePacks.Count > 0)
                AddCustomFiles(plan, customFilePacks, fileExclusions);
        }

        foreach (var (rel, source) in extras)
        {
            var src = source;
            // Not downloaded yet (fresh, restored or purged RHI folder: the first sync runs before Uplift / HSF
            // finish staging): keep the game's own copy instead of letting the mirror delete it. A later sync
            // copies the staged file. Nov 2026: Uplift shaders and HSF.fx were removed until the next launch.
            if (!File.Exists(src)
                && FileHelper.SafeCombine(Path.Combine(gameDir, GameReShadeShaders), rel) is { } existing
                && File.Exists(existing))
                src = existing;
            var sub = rel.Split('\\', '/')[0];
            // A component's own copy of a shared header (URTI ships ReShade.fxh) never replaces a selected pack's
            if (rel.EndsWith(".fxh", StringComparison.OrdinalIgnoreCase) && !CrcgiService.IsStableShaderSource(source)
                && plan.ContainsKey(rel.Replace('/', '\\'))) continue;
            plan.Add(sub, rel.Substring(sub.Length).TrimStart('\\', '/'), src);
        }

        // A component's effect includes ReShade.fxh (FrameWarp's XPAR.addonfx, HSF.fx): with no pack selected the game
        // would have none, so the staged framework headers come along (a pack's or the component's own copy wins;
        // if staged header is missing or any pack is mid-extraction, preserve an existing copy already in the game folder).
        if (extras.Count > 0)
            AddFrameworkHeadersSafe(plan, rsDir, skippedBusyHeaderSuppliers);

        if (CrashReporter.VerboseLogging)
            CrashReporter.Log($"[ShaderPackService.SyncGameFolder] gameDir={gameDir}, {plan.Count} files planned, deferPruning={deferPruning}, skippedBusy=[{string.Join(",", skippedBusyPacks)}], skippedHeaderSuppliers=[{string.Join(",", skippedBusyHeaderSuppliers)}]");

        var failedCopies = tx != null && (plan.Problems.Count > 0 || skippedBusyPacks.Count > 0 || skippedBusyHeaderSuppliers.Count > 0)
            ? new List<string>()
            : MirrorManagedFolder(gameDir, plan, deferPruning || plan.Problems.Count > 0, tx);

        return new ShaderSyncResult
        {
            SkippedBusyPacks = skippedBusyPacks.ToList(),
            SkippedBusyHeaderSuppliers = skippedBusyHeaderSuppliers.ToList(),
            FailedCopies = failedCopies,
            Problems = plan.Problems,
            Attempts = 1,
        };
    }

    // ── Private copy helpers ──────────────────────────────────────────────────────

    /// <summary>
    /// Returns true if the staged source file differs from the deployed destination file.
    /// Compares file size first (fast), then falls back to byte-level comparison if sizes match
    /// but the staging file is newer — covers edge cases where content changes without size change.
    /// </summary>
    private bool IsFileStale(string srcPath, string destPath)
    {
        try
        {
            var srcInfo  = new FileInfo(srcPath);
            var destInfo = new FileInfo(destPath);
            return IsFileStaleWithMetadata(srcPath, srcInfo.Length, srcInfo.LastWriteTimeUtc,
                destPath, destInfo.Length, destInfo.LastWriteTimeUtc);
        }
        catch
        {
            return false; // On error, don't overwrite
        }
    }

    private static bool IsFileStaleWithMetadata(
        string srcPath, long srcLength, DateTime srcWriteUtc,
        string destPath, long destLength, DateTime destWriteUtc,
        bool throwOnIoError = false)
    {
        try
        {
            // Different size → definitely stale
            if (srcLength != destLength) return true;

            // CRCGI v5 reuses filenames even on rollback. ZIP timestamps and
            // size alone cannot tell two releases' private shaders apart.
            if (srcWriteUtc > destWriteUtc || (srcPath.StartsWith(CrcgiService.StagingDir, StringComparison.OrdinalIgnoreCase)
                && CrcgiService.IsStableShaderSource(srcPath)))
            {
                // Quick byte comparison (read in 8 KB chunks)
                using var fs1 = File.OpenRead(srcPath);
                using var fs2 = File.OpenRead(destPath);
                var buf1 = new byte[8192];
                var buf2 = new byte[8192];
                int read1;
                while ((read1 = fs1.Read(buf1, 0, buf1.Length)) > 0)
                {
                    var read2 = fs2.Read(buf2, 0, buf2.Length);
                    if (read1 != read2) return true;
                    if (!buf1.AsSpan(0, read1).SequenceEqual(buf2.AsSpan(0, read2))) return true;
                }
                return false; // Identical bytes
            }

            return false; // Same size and destination is same age or newer
        }
        catch (Exception ex) when (throwOnIoError && (ex is IOException or UnauthorizedAccessException))
        {
            throw;
        }
        catch
        {
            return false; // On error, don't overwrite
        }
    }

    private void DeployFileListIfAbsent(string sourceDir, string destDir, List<string> relPaths)
    {
        if (!Directory.Exists(sourceDir)) return;
        Directory.CreateDirectory(destDir);
        foreach (var rel in relPaths)
        {
            // rel comes from a saved file list, so it must stay inside both folders
            var src = FileHelper.SafeCombine(sourceDir, rel);
            var dest = FileHelper.SafeCombine(destDir, rel);
            if (src == null || dest == null)
            {
                CrashReporter.Log($"[ShaderPackService.DeployFileListIfAbsent] Skipped '{rel}' — path leaves the shader folder");
                continue;
            }
            if (!File.Exists(src)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);

            if (File.Exists(dest))
            {
                // Overwrite if the staged file differs from the deployed file
                if (!IsFileStale(src, dest)) continue;
                try { File.Copy(src, dest, overwrite: true); }
                catch (Exception ex) { CrashReporter.Log($"[ShaderPackService.DeployFileListIfAbsent] Update '{rel}' failed — {ex.Message}"); }
            }
            else
            {
                // Another sync of the same game can create it between the check and the copy (crash reports
                // "already exists", Oct 2026): it's there now, which is all this wanted
                try { File.Copy(src, dest, overwrite: false); }
                catch (IOException) when (File.Exists(dest))
                {
                    CrashReporter.Log($"[ShaderPackService.DeployFileListIfAbsent] '{rel}' was created meanwhile by another sync — kept");
                }
            }
        }
    }
}
