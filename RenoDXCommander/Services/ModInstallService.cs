using System.Security.Cryptography;
using System.Text.Json;
using RenoDXCommander.Models;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.Services;

/// <summary>
/// Downloads, installs, updates, and uninstalls RenoDX addon files.
/// Tracks installations via a local JSON database.
///
/// Download cache: files go to %LocalAppData%\RenoDXCommander\downloads\ so
/// reinstalling or installing the same addon on another game skips the download.
///
/// Update detection: stores RemoteFileSize at install time and compares against
/// the current remote Content-Length — stable across relaunches regardless of
/// local filesystem behaviour or CDN edge-server variation.
/// </summary>
public class ModInstallService : IModInstallService
{
    public event Action<InstalledModRecord>? InstallCompleted;

    private static readonly string DbPath = RhiPaths.Combine("installed.json");

    private readonly HttpClient _http;

    public ModInstallService(HttpClient http) => _http = http;

    // ── Install ───────────────────────────────────────────────────────────────────

    /// <summary>
    /// Maps addon filenames to their authoritative download URLs when the file is hosted
    /// somewhere other than the default RenoDX snapshot CDN.
    /// Checked by both InstallAsync and CheckForUpdateAsync so installs and update
    /// detection always use the correct source.
    /// </summary>
    private static readonly Dictionary<string, string> _addonUrlOverrides =
        new(StringComparer.OrdinalIgnoreCase)
    {
        // Extended UE addon maintained by marat569 at a separate repo
        ["renodx-ue-extended.addon64"] = "https://marat569.github.io/renodx/renodx-ue-extended.addon64",
        // Unity addon: not here, ResolveSnapshotUrl uses WikiService.GenericUnityUrl64/32 (manifest-overridable).
        // GitHub Pages gives the exact Content-Length as long as the request doesn't ask for gzip, and RHI's
        // HttpClient doesn't (checked 15 Nov 2026: 152008704 plain, 28547907 only with Accept-Encoding: gzip).
    };

    /// <summary>
    /// Returns the authoritative URL for a snapshot URL, substituting an override
    /// when the addon filename has a known alternative source.
    /// </summary>
    private static string ResolveSnapshotUrl(string url)
    {
        try
        {
            var fileName = Path.GetFileName(new Uri(url).LocalPath);
            if (_addonUrlOverrides.TryGetValue(fileName, out var overrideUrl))
                return overrideUrl;
            // Generic Unity addon: always the current link (built-in, or manifest componentUrls unity64 / unity32),
            // so installs and records made from an older link follow a move
            if (fileName.Equals(WikiService.GenericUnityFile64, StringComparison.OrdinalIgnoreCase))
                return WikiService.GenericUnityUrl64;
            if (fileName.Equals(WikiService.GenericUnityFile32, StringComparison.OrdinalIgnoreCase))
                return WikiService.GenericUnityUrl32;
        }
        catch (Exception ex) { CrashReporter.Log($"[ModInstallService.ResolveSnapshotUrl] Failed to resolve URL '{url}' — {ex.Message}"); }
        return url;
    }

    /// <summary>Public accessor for URL resolution — used by UpdateOrchestrationService for deduplication.</summary>
    public static string ResolveSnapshotUrlPublic(string url) => ResolveSnapshotUrl(url);

    public async Task<InstalledModRecord> InstallAsync(
        GameMod mod,
        string gameInstallPath,
        IProgress<(string message, double percent)>? progress = null,
        string? gameName = null,
        string? store = null)
    {
        if (mod.SnapshotUrl == null)
            throw new InvalidOperationException($"{mod.Name} has no Snapshot download URL.");

        // Apply URL override before anything else — this ensures the correct CDN is
        // used for both the HEAD size check and the actual download.
        var resolvedUrl = ResolveSnapshotUrl(mod.SnapshotUrl);

        Directory.CreateDirectory(DownloadPaths.RenoDX);

        // A .zip snapshot (addon + helper files, e.g. Batman: Arkham City) is unpacked instead of copied
        if (RenoDxZipPackage.IsZip(resolvedUrl))
            return await InstallZipPackageAsync(mod, resolvedUrl, gameInstallPath, progress, gameName, store).ConfigureAwait(false);

        var fileName  = Path.GetFileName(resolvedUrl);

        // Only allow .addon64 / .addon32 files from the RenoDX wiki.
        // Reject any other extension to avoid installing unexpected file types.
        var ext = Path.GetExtension(fileName);
        if (!ext.Equals(".addon64", StringComparison.OrdinalIgnoreCase)
         && !ext.Equals(".addon32", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Unsupported file type '{ext}' for {mod.Name}. Only .addon64 and .addon32 files are supported.");
        }

        var destPath  = Path.Combine(GetAddonDeployPath(gameInstallPath), fileName);
        var cachePath = Path.Combine(DownloadPaths.RenoDX, fileName);

        // Capture the previously-installed version before overwriting — used for update log
        string? previousVersion = null;
        try { previousVersion = AuxInstallService.ReadInstalledVersion(GetAddonDeployPath(gameInstallPath), fileName); } catch (Exception ex) { CrashReporter.Log($"[ModInstallService.InstallAsync] Could not read previous addon version — {ex.Message}"); }

        // ── Step 1: get remote Content-Length (single HEAD) ───────────────────────
        long? remoteSize = null;
        try
        {
            using var headCts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(10));
            using var headResp = await _http.SendAsync(
                new HttpRequestMessage(HttpMethod.Head, resolvedUrl), headCts.Token);
            if (headResp.IsSuccessStatusCode)
                remoteSize = headResp.Content.Headers.ContentLength;
        }
        catch (Exception ex) { CrashReporter.Log($"[ModInstallService.InstallAsync] HEAD request failed for size check — {ex.Message}"); }

        // ── Step 2: use cache if it matches remote size (or size unknown) ─────────
        // IMPORTANT: only trust the cache when the remote size is known AND matches.
        // GitHub Pages CDN often omits Content-Length on HEAD responses; in that case
        // we must re-download to ensure we have the latest version. Without this guard,
        // a stale cached file would be silently reused even when a newer version exists
        // on the server, preventing updates from being applied.
        bool usedCache = false;
        if (File.Exists(cachePath))
        {
            var cacheSize = new FileInfo(cachePath).Length;
            bool sizeOk   = remoteSize.HasValue && remoteSize.Value == cacheSize;
            // Trust the cache when size matches, OR when remote returns no Content-Length
            // (GitHub Releases redirects to S3 which drops Content-Length on HEAD).
            // An explicit size mismatch (remote returned a size AND it differs) still triggers re-download.
            bool sizeExplicitMismatch = remoteSize.HasValue && remoteSize.Value != cacheSize;
            CrashReporter.Log($"[ModInstallService.InstallAsync] Cache check for '{fileName}': cacheSize={cacheSize}, remoteSize={remoteSize?.ToString() ?? "null"}, sizeOk={sizeOk}, sizeExplicitMismatch={sizeExplicitMismatch}, isPE={HasPeSignature(cachePath)}");
            if (!sizeExplicitMismatch && HasPeSignature(cachePath))
            {
                progress?.Report((L("Installing from cache..."), 50));
                File.Copy(cachePath, destPath, overwrite: true);
                usedCache = true;
                progress?.Report((L("✅ Installed from cache!"), 100));
            }
            else if (!HasPeSignature(cachePath))
            {
                // Corrupted cache file (e.g. HTML error page) — delete it
                CrashReporter.Log($"[ModInstallService.InstallAsync] Cached file '{cachePath}' is not a valid PE binary ({cacheSize} bytes) — deleting");
                File.Delete(cachePath);
            }
        }

        // ── Step 3: fresh download if no usable cache ─────────────────────────────
        if (!usedCache)
        {
            progress?.Report((L("Downloading..."), 0));
            HttpResponseMessage? response = null;
            var tried      = new List<string>();
            var candidates = new List<string> { resolvedUrl };
            try
            {
                var uri = new Uri(resolvedUrl);
                var fn  = Path.GetFileName(uri.LocalPath);

                // Unity fallbacks: Voosh's new GitHub Pages location, his old release, his old Pages repo, clshortfuse's Pages
                if (fn.Equals(WikiService.GenericUnityFile64, StringComparison.OrdinalIgnoreCase)
                 || fn.Equals(WikiService.GenericUnityFile32, StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var alt in new[]
                    {
                        $"https://notvoosh.github.io/renodx/{fn}",
                        $"https://github.com/NotVoosh/renodx-unity/releases/download/snapshot/{fn}",
                        $"https://notvoosh.github.io/renodx-unity/{fn}",
                        $"https://clshortfuse.github.io/renodx/{fn}",
                    })
                        if (!candidates.Contains(alt, StringComparer.OrdinalIgnoreCase)) candidates.Add(alt);
                }

                // Unreal fallbacks: try GitHub Releases, then GitHub Pages
                if (fn.Equals("renodx-unrealengine.addon64", StringComparison.OrdinalIgnoreCase))
                {
                    candidates.Add($"https://github.com/clshortfuse/renodx/releases/download/snapshot/{fn}");
                    candidates.Add($"https://clshortfuse.github.io/renodx/{fn}");
                }

                // Generic fallback for any github.io URL: try GitHub Releases.
                // <owner>.github.io/<repo>/<file> → the owner's own snapshot release first
                // (e.g. marat569's UE-Extended), for users whose network blocks github.io.
                if (uri.Host.EndsWith(".github.io", StringComparison.OrdinalIgnoreCase))
                {
                    var fn2 = Path.GetFileName(uri.LocalPath);
                    if (!string.IsNullOrEmpty(fn2))
                    {
                        var owner    = uri.Host[..^".github.io".Length];
                        var segments = uri.AbsolutePath.Trim('/').Split('/');
                        if (owner.Length > 0 && segments.Length == 2)
                            candidates.Add($"https://github.com/{owner}/{segments[0]}/releases/download/snapshot/{fn2}");
                        candidates.Add($"https://github.com/clshortfuse/renodx/releases/download/snapshot/{fn2}");
                    }
                }
            }
            catch (Exception ex) { CrashReporter.Log($"[ModInstallService.InstallAsync] Failed to build fallback URL candidates — {ex.Message}"); }

            foreach (var url in candidates.Where(u => !string.IsNullOrEmpty(u)).Distinct())
            {
                tried.Add(url);
                try
                {
                    response?.Dispose();
                    response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
                    if (response.IsSuccessStatusCode) break;
                }
                catch (Exception ex) { CrashReporter.Log($"[ModInstallService.InstallAsync] Download attempt failed for '{url}' — {ex.Message}"); }
            }

            if (response == null || !response.IsSuccessStatusCode)
            {
                response?.Dispose();
                throw new HttpRequestException(
                    $"Failed to download snapshot. Tried: {string.Join(", ", tried)}");
            }
            using var downloadResponse = response;

            // Capture size from actual download response if HEAD didn't return one
            if (!remoteSize.HasValue)
                remoteSize = response.Content.Headers.ContentLength;

            var total      = remoteSize ?? -1L;
            var buffer     = new byte[1024 * 1024]; // 1 MB
            long downloaded = 0;

            // Download into cache, then copy to game folder
            var tempPath = cachePath + ".tmp";
            using (var netStream = await response.Content.ReadAsStreamAsync())
            using (var cacheFile = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, bufferSize: 1024 * 1024, useAsync: true))
            {
                int read;
                while ((read = await netStream.ReadAsync(buffer)) > 0)
                {
                    await cacheFile.WriteAsync(buffer.AsMemory(0, read));
                    downloaded += read;
                    if (total > 0)
                        progress?.Report((L("Downloading... {0} KB", downloaded / 1024),
                                          (double)downloaded / total * 100));
                }
                cacheFile.Flush();
            }

            if (File.Exists(cachePath)) File.Delete(cachePath);
            File.Move(tempPath, cachePath);

            // Validate the downloaded file is a PE binary — reject HTML error pages
            if (!HasPeSignature(cachePath))
            {
                var badSize = new FileInfo(cachePath).Length;
                File.Delete(cachePath);
                throw new InvalidOperationException(
                    $"Downloaded file from '{resolvedUrl}' is not a valid addon ({badSize} bytes). The server may have returned an error page. Please try again.");
            }

            File.Copy(cachePath, destPath, overwrite: true);

            // Record actual downloaded size if we didn't have it from HEAD
            if (!remoteSize.HasValue)
                remoteSize = new FileInfo(cachePath).Length;
        }

        // A second download of the same addon ("renodx-x (1).addon64") would be loaded as well: remove it
        AddonFileNames.RemoveDuplicates(Path.GetDirectoryName(destPath)!, fileName);
        if (!string.Equals(Path.GetDirectoryName(destPath), gameInstallPath.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
            AddonFileNames.RemoveDuplicates(gameInstallPath, fileName);

        var hash = await ComputeHashAsync(destPath);

        var record = new InstalledModRecord
        {
            GameName       = gameName ?? mod.Name,
            InstallPath    = gameInstallPath,
            Store          = store ?? "",
            AddonFileName  = fileName,
            FileHash       = hash,
            InstalledAt    = DateTime.UtcNow,
            SnapshotUrl    = resolvedUrl,
            RemoteFileSize = remoteSize,
            PreviousVersion = previousVersion,
            LeftoverAddon  = RemoveReplacedAddon(gameInstallPath, FindRecord(gameName ?? mod.Name, gameInstallPath), fileName, out var keptAddon),
            KeptAddon      = keptAddon,
        };
        SaveRecord(record);
        try { InstallCompleted?.Invoke(record); } catch (Exception ex) { CrashReporter.Log($"[ModInstallService.InstallAsync] InstallCompleted event handler failed — {ex.Message}"); }
        progress?.Report((L("Installed!"), 100));
        return record;
    }

    /// <summary>
    /// Installs a RenoDX mod whose snapshot is a .zip (RenoDxZipPackage): downloads it (always: it's small and the
    /// release host gives no reliable size), unpacks the addon and its runtime files next to the addon, and records the
    /// zip's SHA-256 and size, which the update check compares.
    /// </summary>
    private async Task<InstalledModRecord> InstallZipPackageAsync(GameMod mod, string url, string gameInstallPath,
        IProgress<(string message, double percent)>? progress, string? gameName, string? store)
    {
        var zipName   = Path.GetFileName(new Uri(url).LocalPath);
        var cachePath = Path.Combine(DownloadPaths.RenoDX, zipName);
        var addonDir  = GetAddonDeployPath(gameInstallPath);
        var addonName = RenoDxZipPackage.AddonNameFor(zipName);

        string? previousVersion = null;
        try { previousVersion = AuxInstallService.ReadInstalledVersion(addonDir, addonName); }
        catch (Exception ex) { CrashReporter.Log($"[ModInstallService.InstallZipPackageAsync] Could not read previous addon version — {ex.Message}"); }

        progress?.Report((L("Downloading..."), 0));
        var tmp = cachePath + ".tmp";
        using (var resp = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false))
        {
            if (!resp.IsSuccessStatusCode)
                throw new HttpRequestException($"Failed to download '{url}' (HTTP {(int)resp.StatusCode}).");
            var total = resp.Content.Headers.ContentLength ?? -1L;
            long done = 0;
            var buf = new byte[1024 * 1024];
            await using (var net = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false))
            await using (var file = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 1024 * 1024, useAsync: true))
            {
                int read;
                while ((read = await net.ReadAsync(buf).ConfigureAwait(false)) > 0)
                {
                    await file.WriteAsync(buf.AsMemory(0, read)).ConfigureAwait(false);
                    done += read;
                    if (total > 0) progress?.Report((L("Downloading... {0} KB", done / 1024), (double)done / total * 100));
                }
            }
        }
        File.Move(tmp, cachePath, overwrite: true);

        progress?.Report((L("Installing..."), 90));
        string installedAddon;
        try { installedAddon = RenoDxZipPackage.Extract(cachePath, addonDir); }
        catch (InvalidDataException ex)
        {
            File.Delete(cachePath);
            throw new InvalidOperationException($"The download from '{url}' is not a valid zip. Please try again. ({ex.Message})");
        }

        AddonFileNames.RemoveDuplicates(addonDir, installedAddon);
        var record = new InstalledModRecord
        {
            GameName        = gameName ?? mod.Name,
            InstallPath     = gameInstallPath,
            Store           = store ?? "",
            AddonFileName   = installedAddon,
            FileHash        = await ComputeHashAsync(cachePath).ConfigureAwait(false), // the zip's hash (update check)
            InstalledAt     = DateTime.UtcNow,
            SnapshotUrl     = url,
            RemoteFileSize  = new FileInfo(cachePath).Length,
            PreviousVersion = previousVersion,
            LeftoverAddon   = RemoveReplacedAddon(gameInstallPath, FindRecord(gameName ?? mod.Name, gameInstallPath), installedAddon, out var keptAddon),
            KeptAddon       = keptAddon,
        };
        SaveRecord(record);
        try { InstallCompleted?.Invoke(record); } catch (Exception ex) { CrashReporter.Log($"[ModInstallService.InstallZipPackageAsync] InstallCompleted event handler failed — {ex.Message}"); }
        progress?.Report((L("Installed!"), 100));
        return record;
    }

    /// <summary>
    /// After a RenoDX mod with another file name is in place: deletes the game's previous one (from its install
    /// record), so ReShade doesn't load both. One RHI didn't download is renamed instead
    /// (<paramref name="keptAs"/> = its new name): it may be the user's only copy. Helper add-ons and non-RenoDX files
    /// are left alone. Returns the old file name when it couldn't be removed (in use), else null.
    /// </summary>
    internal static string? RemoveReplacedAddon(string gameInstallPath, InstalledModRecord? previous, string newAddon, out string? keptAs)
    {
        keptAs = null;
        var oldAddon = previous?.AddonFileName;
        if (string.IsNullOrEmpty(oldAddon) || oldAddon != Path.GetFileName(oldAddon)) return null;
        if (!AddonFileNames.IsGameMod(oldAddon) || AddonFileNames.SameAddon(oldAddon, newAddon)) return null;

        var realName = AddonFileNames.Canonical(oldAddon);
        var dirs = new[] { GetAddonDeployPath(gameInstallPath), gameInstallPath };
        if (!previous!.DownloadedByRhi)
            return AddonFileNames.MoveAside(dirs, oldAddon, out keptAs) == null ? null : oldAddon;
        if (AddonFileNames.DeleteAll(dirs, oldAddon, realName) is { } error)
        {
            CrashReporter.Log($"[ModInstallService.RemoveReplacedAddon] '{oldAddon}' was replaced by '{newAddon}' but couldn't be deleted — {error.Message}");
            return oldAddon;
        }
        foreach (var dir in dirs.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            AddonFileNames.RemoveDuplicates(dir, realName);
            RenoDxZipPackage.RemoveFiles(dir, realName, keepFor: newAddon);
        }
        return null;
    }

    /// <summary>Zip packages: downloads the zip and compares its SHA-256 with the installed one's.</summary>
    private async Task<bool> CheckZipPackageUpdateAsync(InstalledModRecord record, string url)
    {
        var tmp = Path.Combine(DownloadPaths.RenoDX, Path.GetFileName(new Uri(url).LocalPath) + $".update_check_{Guid.NewGuid():N}.tmp");
        try
        {
            Directory.CreateDirectory(DownloadPaths.RenoDX);
            using (var resp = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false))
            {
                if (!resp.IsSuccessStatusCode) return false;
                await using var net = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false);
                await using var file = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 1024 * 1024, useAsync: true);
                await net.CopyToAsync(file).ConfigureAwait(false);
            }
            var hash = await ComputeHashAsync(tmp).ConfigureAwait(false);
            bool changed = !string.Equals(hash, record.FileHash, StringComparison.OrdinalIgnoreCase);
            CrashReporter.Log($"[ModInstallService.CheckZipPackageUpdateAsync] '{record.GameName}': {(changed ? "new package" : "up to date")}");
            return changed;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[ModInstallService.CheckZipPackageUpdateAsync] '{record.GameName}' — {ex.Message}");
            return false;
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { CrashReporter.Log($"[ModInstallService.CheckZipPackageUpdateAsync] Temp cleanup — {ex.Message}"); }
        }
    }

    // ── Update detection ──────────────────────────────────────────────────────────

    /// <summary>
    /// Returns true if the remote snapshot is newer than what was installed.
    ///
    /// Strategy (ordered by reliability):
    ///   1. Missing local file → always reinstall.
    ///   2. RemoteFileSize stored → compare current remote Content-Length against it.
    ///      This is stable because the stored value came from the actual download,
    ///      not from the local file copy (which can differ due to FS/copy behaviour).
    ///   3. No stored size → compare remote Content-Length against local file size.
    ///      Less reliable but better than nothing.
    ///   4. No Content-Length from server → assume no update (avoid false positives).
    /// </summary>
    public async Task<bool> CheckForUpdateAsync(InstalledModRecord record)
    {
        if (record.SnapshotUrl == null) return false;

        var localFile = Path.Combine(GetAddonDeployPath(record.InstallPath), record.AddonFileName);
        if (!File.Exists(localFile))
        {
            // Fallback: file may be in the base install path (pre-AddonPath)
            localFile = Path.Combine(record.InstallPath, record.AddonFileName);
        }
        if (!File.Exists(localFile)) return true;

        // Always resolve to the authoritative URL — handles records written before
        // the override table existed (their stored URL may be the generic CDN).
        var checkUrl = ResolveSnapshotUrl(record.SnapshotUrl);

        if (RenoDxZipPackage.IsZip(checkUrl))
            return await CheckZipPackageUpdateAsync(record, checkUrl).ConfigureAwait(false);

        // For CDNs that don't serve reliable Content-Length on HEAD (e.g. github.io, /snapshot/ paths),
        // fall back to a full download comparison — do this check FIRST before any HEAD request.
        if (ShouldUseDownloadCheck(checkUrl))
            return await CheckForUpdateByDownloadAsync(record, checkUrl, localFile);

        try
        {
            var req  = new HttpRequestMessage(HttpMethod.Head, checkUrl);
            using var resp = await _http.SendAsync(req);

            if (resp.IsSuccessStatusCode)
            {
                var currentRemoteSize = resp.Content.Headers.ContentLength;
                if (!currentRemoteSize.HasValue) return false; // can't tell → no update

                if (record.RemoteFileSize.HasValue)
                {
                    // Primary check: stored install-time size vs current remote HEAD size.
                    if (currentRemoteSize.Value == record.RemoteFileSize.Value)
                        return false; // sizes match — no update

                    // Sizes differ — real update detected.
                    // The local file should still match the stored install-time size
                    // (nobody modifies addon files manually), confirming the remote
                    // file genuinely changed.
                    return true;
                }
                else
                {
                    // Fallback for legacy records without RemoteFileSize.
                    // Compare remote size against local file size.
                    if (File.Exists(localFile))
                    {
                        var localSize = new FileInfo(localFile).Length;
                        return currentRemoteSize.Value != localSize;
                    }
                    return false;
                }
            }
        }
        catch (Exception ex) { CrashReporter.Log($"[ModInstallService.CheckForUpdateAsync] Network error checking update for '{record.GameName}' — {ex.Message}"); }

        return false;
    }

    // ── Download-based update detection ──────────────────────────────────────────

    /// <summary>
    /// Determines whether the given URL should use download-based update detection
    /// instead of HEAD Content-Length comparison. Returns <c>true</c> for any
    /// <c>*.github.io</c> host, because GitHub Pages CDN may return compressed
    /// transfer sizes or omit Content-Length entirely, making HEAD unreliable.
    /// </summary>
    /// <param name="url">The resolved snapshot URL to evaluate.</param>
    /// <returns>
    /// <c>true</c> if the URL uses a rolling release tag (snapshot/latest) where
    /// same-size updates are common, or is hosted on a <c>*.github.io</c> domain
    /// where HEAD Content-Length is unreliable.
    /// </returns>
    private static bool ShouldUseDownloadCheck(string url)
    {
        try
        {
            var uri = new Uri(url);
            if (uri.Host.EndsWith(".github.io", StringComparison.OrdinalIgnoreCase))
                return true;

            // Rolling release tags (snapshot, latest) can have same-size updates —
            // Content-Length comparison won't detect content changes. Use hash-based check.
            var path = uri.AbsolutePath;
            if (path.Contains("/snapshot/", StringComparison.OrdinalIgnoreCase)
             || path.Contains("/latest/", StringComparison.OrdinalIgnoreCase))
                return true;

            return false;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// For CDNs where HEAD Content-Length is unreliable, downloads the remote file
    /// to a temp path and compares it against the installed version.
    /// If a genuine update is detected, the downloaded file is moved into the
    /// download cache so the next install can reuse it without re-downloading.
    ///
    /// Hash comparison uses the stored <see cref="InstalledModRecord.FileHash"/> from
    /// install time rather than re-hashing the local file. This avoids false positives
    /// when the local file was touched by another process (e.g. game, ReShade) or when
    /// the addon deploy path changed after installation.
    /// </summary>
    /// <summary>
    /// Progress of the full downloads the RenoDX update check makes (file name, bytes so far, total or null, finished),
    /// so the status bar can say what a slow check is waiting for. Raised at most twice a second per file.
    /// </summary>
    public static event Action<string, long, long?, bool>? UpdateCheckDownloadProgress;

    private async Task<bool> CheckForUpdateByDownloadAsync(
        InstalledModRecord record,
        string url,
        string localFile)
    {
        var cacheFile = Path.Combine(DownloadPaths.RenoDX, Path.GetFileName(localFile));
        var tempFile  = cacheFile + $".update_check_{Guid.NewGuid():N}.tmp";

        try
        {
            Directory.CreateDirectory(DownloadPaths.RenoDX);

            // Clean up any orphaned temp files from previous update checks for this addon
            // (e.g. from crashes or process kills mid-check)
            try
            {
                var addonName = Path.GetFileName(cacheFile);
                foreach (var stale in Directory.EnumerateFiles(DownloadPaths.RenoDX, addonName + ".update*"))
                    try { File.Delete(stale); } catch { /* best-effort */ }
            }
            catch { /* best-effort — don't block the update check */ }

            // Download the remote file to a temp path.
            // Use Cache-Control: no-cache to bypass CDN caches (GitHub Pages can serve
            // stale content for up to 10 minutes after a push, preventing update detection).
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue { NoCache = true };

            // Conditional request: if an earlier check of this URL downloaded the exact build that's
            // installed, send every ETag seen with it (GitHub Pages gives one file several). An unchanged
            // file then answers 304 with no body instead of a full download (the generic Unity addons
            // alone are ~150 MB each).
            var knownTags = SnapshotETags.Get(url)?.TagsFor(record.FileHash) ?? [];
            foreach (var tag in knownTags) req.Headers.IfNoneMatch.Add(tag);
            bool conditional = knownTags.Count > 0;

            using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
            if (resp.StatusCode == System.Net.HttpStatusCode.NotModified)
            {
                CrashReporter.Log($"[ModInstallService.CheckForUpdateByDownloadAsync] '{Path.GetFileName(localFile)}' unchanged (304)");
                return false;
            }
            if (!resp.IsSuccessStatusCode) return false;
            var responseETag = resp.Headers.ETag?.ToString();
            if (conditional)
                CrashReporter.Log($"[ModInstallService.CheckForUpdateByDownloadAsync] '{Path.GetFileName(localFile)}' changed or new ETag ({responseETag ?? "none"}, {knownTags.Count} known) — downloading");

            // Reject HTML responses — GitHub Pages may return a 200 with an HTML error
            // page instead of the actual binary file.
            var contentType = resp.Content.Headers.ContentType?.MediaType;
            if (contentType != null && contentType.StartsWith("text/", StringComparison.OrdinalIgnoreCase))
            {
                CrashReporter.Log($"[ModInstallService.CheckForUpdateByDownloadAsync] Rejected response with Content-Type '{contentType}' from '{url}' — expected binary");
                return false;
            }

            var progressName = Path.GetFileName(localFile);
            long? total = resp.Content.Headers.ContentLength;
            long received = 0;
            try
            {
                using (var net  = await resp.Content.ReadAsStreamAsync())
                using (var file = File.Create(tempFile))
                {
                    var buf = new byte[1024 * 1024]; // 1 MB
                    int read;
                    long lastReport = 0;
                    while ((read = await net.ReadAsync(buf)) > 0)
                    {
                        await file.WriteAsync(buf.AsMemory(0, read));
                        received += read;
                        long now = Environment.TickCount64;
                        if (now - lastReport >= 500)
                        {
                            lastReport = now;
                            UpdateCheckDownloadProgress?.Invoke(progressName, received, total, false);
                        }
                    }
                }
            }
            finally
            {
                UpdateCheckDownloadProgress?.Invoke(progressName, received, total, true);
            }

            var remoteSize = new FileInfo(tempFile).Length;

            // Validate the downloaded file is a PE binary (MZ header) and not an HTML
            // error page. GitHub Pages CDN can return 200 OK with HTML content.
            if (!HasPeSignature(tempFile))
            {
                CrashReporter.Log($"[ModInstallService.CheckForUpdateByDownloadAsync] Downloaded file from '{url}' is not a valid PE binary ({remoteSize} bytes) — discarding");
                File.Delete(tempFile);
                return false;
            }

            var remoteHash = await ComputeHashAsync(tempFile);

            // Remember which build this ETag describes, for the next conditional check.
            if (!string.IsNullOrEmpty(responseETag))
                SnapshotETags.Set(url, responseETag, remoteHash);

            // Compare against the stored install-time hash first — this is the most
            // reliable reference because it was computed from the exact bytes we
            // downloaded and deployed. Re-hashing the local file is unreliable:
            // the file may have been touched by the game/ReShade, or the addon
            // deploy path may have changed since installation.
            var referenceHash = record.FileHash;
            if (string.IsNullOrEmpty(referenceHash))
            {
                // Legacy record without stored hash — fall back to local file hash
                referenceHash = File.Exists(localFile) ? await ComputeHashAsync(localFile) : null;
            }

            if (referenceHash != null
                && remoteHash.Equals(referenceHash, StringComparison.OrdinalIgnoreCase))
            {
                // Remote content matches what we installed — no update
                File.Delete(tempFile);
                return false;
            }

            // Also check local file directly as a secondary guard — if the remote
            // matches the file on disk, there's definitely no update regardless of
            // what the record says (handles edge cases like manual reinstalls).
            if (File.Exists(localFile))
            {
                var localHash = await ComputeHashAsync(localFile);
                if (remoteHash.Equals(localHash, StringComparison.OrdinalIgnoreCase))
                {
                    // Remote matches local file — no update; update stored hash
                    record.FileHash = remoteHash;
                    record.RemoteFileSize = remoteSize;
                    SaveRecordPublic(record);
                    File.Delete(tempFile);
                    return false;
                }
            }

            // Real update detected — move temp into cache so install can reuse it
            if (File.Exists(cacheFile)) File.Delete(cacheFile);
            File.Move(tempFile, cacheFile);

            // Update the stored RemoteFileSize so the record reflects the new version
            record.RemoteFileSize = remoteSize;
            SaveRecordPublic(record);

            var localSize = File.Exists(localFile) ? new FileInfo(localFile).Length : -1;
            CrashReporter.Log($"[ModInstallService.CheckForUpdateByDownloadAsync] Update detected via download ({localSize} → {remoteSize} bytes)");
            return true;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[ModInstallService.CheckForUpdateByDownloadAsync] Download check failed — {ex.Message}");
            if (File.Exists(tempFile)) try { File.Delete(tempFile); } catch (Exception cleanupEx) { CrashReporter.Log($"[ModInstallService.CheckForUpdateByDownloadAsync] Failed to clean up temp file '{tempFile}' — {cleanupEx.Message}"); }
            return false;
        }
    }

    /// <summary>
    /// Snapshot URL → (ETags, SHA-256 of the build they described). Lets the update check
    /// send If-None-Match so unchanged rolling-tag addons aren't re-downloaded every launch.
    /// </summary>
    private static class SnapshotETags
    {
        private static readonly string FilePath = RhiPaths.Combine("renodx_snapshot_etags.json");

        private static readonly object _cacheLock = new();
        private static Dictionary<string, SnapshotETagEntry>? _cache;

        private static Dictionary<string, SnapshotETagEntry> EnsureLoaded_Unlocked()
        {
            if (_cache != null) return _cache;
            var loaded = SafeJsonFile.Read<Dictionary<string, SnapshotETagEntry>>(FilePath, out _);
            _cache = loaded != null
                ? new Dictionary<string, SnapshotETagEntry>(loaded, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, SnapshotETagEntry>(StringComparer.OrdinalIgnoreCase);
            return _cache;
        }

        public static SnapshotETagEntry? Get(string url)
        {
            lock (_cacheLock)
            {
                var all = EnsureLoaded_Unlocked();
                return all.TryGetValue(url, out var e) && !string.IsNullOrEmpty(e.ETag) ? e : null;
            }
        }

        public static void Set(string url, string etag, string hash)
        {
            SnapshotETagEntry? entry = null;
            SafeJsonFile.Update<Dictionary<string, SnapshotETagEntry>>(FilePath,
                all => all[url] = entry = SnapshotETagEntry.After(all.TryGetValue(url, out var e) ? e : null, etag, hash),
                "ModInstallService.SnapshotETags", SafeJsonFile.Indented);
            lock (_cacheLock)
            {
                if (_cache != null && entry != null) _cache[url] = entry;
            }
        }
    }

    // ── Uninstall ─────────────────────────────────────────────────────────────────

    public void Uninstall(InstalledModRecord record)
    {
        // Check addon search path first, then fall back to base install path
        var addonDir = GetAddonDeployPath(record.InstallPath);
        var realName = AddonFileNames.Canonical(record.AddonFileName);
        var filePath = FileHelper.SafeCombine(addonDir, record.AddonFileName);
        if (filePath == null || !File.Exists(filePath))
            filePath = FileHelper.SafeCombine(record.InstallPath, record.AddonFileName);
        if (filePath != null && File.Exists(filePath))
        {
            var folder = Path.GetDirectoryName(filePath)!;
            if (realName.Equals(record.AddonFileName, StringComparison.OrdinalIgnoreCase)
                && File.Exists(RenoDxZipPackage.ListPath(folder, realName)))
                RenoDxZipPackage.RemoveFiles(folder, realName, removeAddon: true);
            else
                File.Delete(filePath);
        }
        // Copies under a duplicate-download name ("renodx-x (1).addon64") are the same mod: remove them too
        foreach (var dir in new[] { addonDir, record.InstallPath }.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            AddonFileNames.RemoveDuplicates(dir, realName);
            var real = Path.Combine(dir, realName);
            if (!realName.Equals(record.AddonFileName, StringComparison.OrdinalIgnoreCase) && File.Exists(real))
            {
                try { File.Delete(real); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                { CrashReporter.Log($"[ModInstallService.Uninstall] Couldn't delete '{realName}' — {ex.Message}"); }
            }
        }
        // Files a .zip package brought with the addon (helper exe, DLLs RHI added for it)
        foreach (var dir in new[] { addonDir, record.InstallPath }.Distinct(StringComparer.OrdinalIgnoreCase))
            RenoDxZipPackage.RemoveFiles(dir, AddonFileNames.Canonical(record.AddonFileName));
        // Cache copy intentionally kept for future reinstalls.

        lock (SafeJsonFile.LockFor(DbPath))
        {
            var db = LoadDb();
            db.RemoveAll(r => r.GameName.Equals(record.GameName, StringComparison.OrdinalIgnoreCase)
                           && r.InstallPath.Equals(record.InstallPath, StringComparison.OrdinalIgnoreCase));
            SaveDb(db);
        }
    }

    // ── Database ──────────────────────────────────────────────────────────────────

    public List<InstalledModRecord> LoadAll() => LoadDb();

    public InstalledModRecord? FindRecord(string gameName, string? installPath = null)
    {
        var db = LoadDb();
        return db.FirstOrDefault(r =>
            r.GameName.Equals(gameName, StringComparison.OrdinalIgnoreCase) &&
            (installPath == null || r.InstallPath.Equals(installPath, StringComparison.OrdinalIgnoreCase)));
    }

    public void SaveRecordPublic(InstalledModRecord record) => SaveRecord(record);

    public void SaveRecordsBatch(IEnumerable<InstalledModRecord> records)
    {
        var list = records as IList<InstalledModRecord> ?? records.ToList();
        if (list.Count == 0) return;
        lock (SafeJsonFile.LockFor(DbPath))
        {
            var db = LoadDb();
            foreach (var record in list)
            {
                var i = db.FindIndex(r =>
                    r.GameName.Equals(record.GameName, StringComparison.OrdinalIgnoreCase) &&
                    r.InstallPath.Equals(record.InstallPath, StringComparison.OrdinalIgnoreCase));
                if (i >= 0) db[i] = record; else db.Add(record);
            }
            SaveDb(db);
        }
    }

    /// <summary>Removes the install record from the DB without touching any files on disk.</summary>
    public void RemoveRecord(InstalledModRecord record)
    {
        lock (SafeJsonFile.LockFor(DbPath))
        {
            var db = LoadDb();
            db.RemoveAll(r => r.GameName.Equals(record.GameName, StringComparison.OrdinalIgnoreCase)
                           && r.InstallPath.Equals(record.InstallPath, StringComparison.OrdinalIgnoreCase));
            SaveDb(db);
        }
    }

    private void SaveRecord(InstalledModRecord record)
    {
        lock (SafeJsonFile.LockFor(DbPath))
        {
            var db = LoadDb();
            var i  = db.FindIndex(r =>
                r.GameName.Equals(record.GameName, StringComparison.OrdinalIgnoreCase) &&
                r.InstallPath.Equals(record.InstallPath, StringComparison.OrdinalIgnoreCase));
            if (i >= 0) db[i] = record; else db.Add(record);
            SaveDb(db);
        }
    }

    /// <inheritdoc/>
    public int RepointRecords(string gameName, string oldPath, string newPath)
    {
        lock (SafeJsonFile.LockFor(DbPath))
        {
            var db = LoadDb();
            int changed = 0;
            foreach (var r in db.Where(r => r.GameName.Equals(gameName, StringComparison.OrdinalIgnoreCase)
                                         && r.InstallPath.Equals(oldPath, StringComparison.OrdinalIgnoreCase)
                                         ).ToList())
            {
                bool newExists = db.Any(o => o != r && o.GameName.Equals(gameName, StringComparison.OrdinalIgnoreCase) && o.InstallPath.Equals(newPath, StringComparison.OrdinalIgnoreCase));
                if (newExists) db.Remove(r); else r.InstallPath = newPath;
                changed++;
                CrashReporter.Log($"[ModInstallService.RepointRecords] '{gameName}': {(newExists ? "dropped old record (new folder has one)" : "moved")} '{oldPath}' → '{newPath}'");
            }
            if (changed > 0) SaveDb(db);
            return changed;
        }
    }

    /// <summary>
    /// Drops stale duplicate records AND helper add-on records from installed.json in a single locked read/parse pass.
    /// </summary>
    public static void CleanStaleAndHelperRecords()
    {
        lock (SafeJsonFile.LockFor(DbPath))
        {
            if (!File.Exists(DbPath)) return;
            var db = SafeJsonFile.ReadList<InstalledModRecord>(DbPath);
            var afterStale = StaleRecords.WithoutStaleDuplicates(db, r => $"{r.GameName}|{r.Store}", r => r.InstallPath,
                Directory.Exists, out var removedStale);
            foreach (var r in removedStale)
                CrashReporter.Log($"[ModInstallService.RemoveStaleDuplicateRecords] '{r.GameName}': dropped old record for '{r.InstallPath}' (folder gone; current folder has one)");

            var kept = afterStale.Where(r => !AddonFileNames.IsHelper(r.AddonFileName ?? "")).ToList();
            if (kept.Count != afterStale.Count)
            {
                foreach (var r in afterStale.Except(kept))
                    CrashReporter.Log($"[ModInstallService.RemoveHelperRecords] '{r.GameName}': '{r.AddonFileName}' isn't an HDR mod, dropped its record");
            }

            if (removedStale.Count == 0 && kept.Count == db.Count) return;
            SafeJsonFile.Write(DbPath, kept, "ModInstallService.CleanStaleAndHelperRecords", SafeJsonFile.Indented);
        }
    }

    /// <summary>Drops records left in an old folder of a game that has a record in its current one (see StaleRecords).</summary>
    public static void RemoveStaleDuplicateRecords()
    {
        lock (SafeJsonFile.LockFor(DbPath))
        {
            if (!File.Exists(DbPath)) return;
            var db = SafeJsonFile.ReadList<InstalledModRecord>(DbPath);
            var kept = StaleRecords.WithoutStaleDuplicates(db, r => $"{r.GameName}|{r.Store}", r => r.InstallPath,
                Directory.Exists, out var removed);
            if (removed.Count == 0) return;
            foreach (var r in removed)
                CrashReporter.Log($"[ModInstallService.RemoveStaleDuplicateRecords] '{r.GameName}': dropped old record for '{r.InstallPath}' (folder gone; current folder has one)");
            SafeJsonFile.Write(DbPath, kept, "ModInstallService.RemoveStaleDuplicateRecords", SafeJsonFile.Indented);
        }
    }

    /// <summary>
    /// Drops records that name a helper add-on (MFG Unlock, DLSS 5…) as a game's HDR mod: RHI 2.9.7.2 beta 3 and
    /// older saved those. The files stay.
    /// </summary>
    public static void RemoveHelperRecords()
    {
        lock (SafeJsonFile.LockFor(DbPath))
        {
            if (!File.Exists(DbPath)) return;
            var db = SafeJsonFile.ReadList<InstalledModRecord>(DbPath);
            var kept = db.Where(r => !AddonFileNames.IsHelper(r.AddonFileName ?? "")).ToList();
            if (kept.Count == db.Count) return;
            foreach (var r in db.Except(kept))
                CrashReporter.Log($"[ModInstallService.RemoveHelperRecords] '{r.GameName}': '{r.AddonFileName}' isn't an HDR mod, dropped its record");
            SafeJsonFile.Write(DbPath, kept, "ModInstallService.RemoveHelperRecords", SafeJsonFile.Indented);
        }
    }

    // SafeJsonFile: atomic write + .bak, corrupt-file recovery, no save over an unreadable file.
    private List<InstalledModRecord> LoadDb() => SafeJsonFile.ReadList<InstalledModRecord>(DbPath);

    private void SaveDb(List<InstalledModRecord> db) =>
        SafeJsonFile.Write(DbPath, db, "ModInstallService.SaveDb", SafeJsonFile.Indented);

    private static async Task<string> ComputeHashAsync(string path)
    {
        using var sha    = SHA256.Create();
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(await sha.ComputeHashAsync(stream));
    }

    /// <summary>
    /// Returns true if the file starts with the PE "MZ" magic bytes,
    /// indicating it's a valid Windows executable/DLL rather than an HTML error page.
    /// </summary>
    private static bool HasPeSignature(string filePath)
    {
        try
        {
            using var fs = File.OpenRead(filePath);
            // Real addon DLLs are at least 100 KB — reject tiny files that happen to
            // start with MZ (e.g. truncated downloads, partial HTML with MZ prefix).
            if (fs.Length < 100 * 1024) return false;
            return fs.ReadByte() == 'M' && fs.ReadByte() == 'Z';
        }
        catch { return false; }
    }

    // ── Addon search path resolution ──────────────────────────────────────────────

    /// <summary>
    /// Reads the <c>[ADDON]</c> section of <c>reshade.ini</c> in the given game folder
    /// and returns the resolved <c>AddonPath</c> directory if the key is present
    /// and non-empty. Returns <c>null</c> if the key is absent, empty, or the INI
    /// doesn't exist — callers should fall back to <paramref name="gameInstallPath"/>.
    /// </summary>
    /// <remarks>
    /// Relative paths (e.g. <c>.\reshade-addons</c>) are resolved relative to
    /// <paramref name="gameInstallPath"/>. Absolute paths are used as-is.
    /// The directory is created if it doesn't already exist.
    /// </remarks>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (DateTime IniWriteUtc, long IniLength, string? ResolvedPath)>
        s_addonSearchPathCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Read-only variant of <see cref="ResolveAddonSearchPath"/> for background prefetch and scanning:
    /// reads <c>reshade.ini</c> <c>[ADDON] AddonPath</c> without calling <c>Directory.CreateDirectory</c>
    /// and without populating <c>s_addonSearchPathCache</c> (so write callers still create missing directories).
    /// Also reports whether <c>reshade.ini</c> existed to avoid a redundant stat.
    /// </summary>
    public static (bool IniExists, string? ResolvedPath) ResolveAddonSearchPathReadOnly(string gameInstallPath)
    {
        if (string.IsNullOrEmpty(gameInstallPath)) return (false, null);
        try
        {
            var iniPath = Path.Combine(gameInstallPath, "reshade.ini");
            var fi = new FileInfo(iniPath);
            if (!fi.Exists)
            {
                s_addonSearchPathCache.TryRemove(gameInstallPath, out _);
                return (false, null);
            }

            if (s_addonSearchPathCache.TryGetValue(gameInstallPath, out var cached)
                && cached.IniWriteUtc == fi.LastWriteTimeUtc && cached.IniLength == fi.Length)
                return (true, cached.ResolvedPath);

            string? resolved = null;
            bool inAddon = false;
            foreach (var rawLine in File.ReadLines(iniPath))
            {
                var line = rawLine.Trim();
                if (line.StartsWith('['))
                {
                    inAddon = line.Equals("[ADDON]", StringComparison.OrdinalIgnoreCase);
                    continue;
                }
                if (!inAddon) continue;

                if (line.StartsWith("AddonPath", StringComparison.OrdinalIgnoreCase)
                    && line.Contains('='))
                {
                    var value = line[(line.IndexOf('=') + 1)..].Trim();
                    if (string.IsNullOrEmpty(value)) break;

                    resolved = Path.IsPathRooted(value)
                        ? value
                        : Path.GetFullPath(Path.Combine(gameInstallPath, value));
                    break;
                }
            }

            return (true, resolved);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[ModInstallService.ResolveAddonSearchPathReadOnly] Failed to read reshade.ini in '{gameInstallPath}' — {ex.Message}");
            return (false, null);
        }
    }

    public static string? ResolveAddonSearchPath(string gameInstallPath)
    {
        if (string.IsNullOrEmpty(gameInstallPath)) return null;
        try
        {
            var iniPath = Path.Combine(gameInstallPath, "reshade.ini");
            var fi = new FileInfo(iniPath);
            if (!fi.Exists)
            {
                s_addonSearchPathCache.TryRemove(gameInstallPath, out _);
                return null;
            }

            var writeUtc = fi.LastWriteTimeUtc;
            var length   = fi.Length;
            if (s_addonSearchPathCache.TryGetValue(gameInstallPath, out var cached)
                && cached.IniWriteUtc == writeUtc && cached.IniLength == length)
                return cached.ResolvedPath;

            string? resolved = null;
            bool inAddon = false;
            foreach (var rawLine in File.ReadLines(iniPath))
            {
                var line = rawLine.Trim();
                if (line.StartsWith('['))
                {
                    inAddon = line.Equals("[ADDON]", StringComparison.OrdinalIgnoreCase);
                    continue;
                }
                if (!inAddon) continue;

                if (line.StartsWith("AddonPath", StringComparison.OrdinalIgnoreCase)
                    && line.Contains('='))
                {
                    var value = line[(line.IndexOf('=') + 1)..].Trim();
                    if (string.IsNullOrEmpty(value)) break;

                    // Resolve relative paths against the game folder
                    resolved = Path.IsPathRooted(value)
                        ? value
                        : Path.GetFullPath(Path.Combine(gameInstallPath, value));

                    Directory.CreateDirectory(resolved);
                    break;
                }
            }

            s_addonSearchPathCache[gameInstallPath] = (writeUtc, length, resolved);
            return resolved;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[ModInstallService.ResolveAddonSearchPath] Failed to read reshade.ini in '{gameInstallPath}' — {ex.Message}");
        }
        return null;
    }

    /// <summary>
    /// Returns the directory where addon files should be deployed for the given game.
    /// Checks <c>reshade.ini</c> for <c>AddonPath</c> first; falls back to
    /// <paramref name="gameInstallPath"/> if not set.
    /// </summary>
    public static string GetAddonDeployPath(string gameInstallPath)
    {
        return ResolveAddonSearchPath(gameInstallPath) ?? gameInstallPath;
    }
}
