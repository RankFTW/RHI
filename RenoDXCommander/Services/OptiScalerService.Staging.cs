using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.Services;

public partial class OptiScalerService
{
    // ── Staging and update ────────────────────────────────────────────────────

    /// <inheritdoc />
    public async Task EnsureStagingAsync(IProgress<(string message, double percent)>? progress = null)
    {
        var previousStagedVersion = StagedVersion; // for Update History
        try
        {
            // ── 1. Skip if staging is already valid and no update pending ────────
            if (IsStagingReady && !HasUpdate)
            {
                CrashReporter.Log("[OptiScalerService.EnsureStagingAsync] Staging already valid — skipping download");
                progress?.Report((L("OptiScaler staging ready"), 100));
                return;
            }

            progress?.Report((L("Checking OptiScaler release..."), 5));

            // ── 2. Fetch latest release metadata from GitHub API ─────────────────
            string? json;
            try
            {
                json = await _etagCache.GetWithETagAsync(_http, GitHubReleasesApi).ConfigureAwait(false);
                if (json == null)
                {
                    CrashReporter.Log($"[OptiScalerService.EnsureStagingAsync] GitHub API returned error");
                    return;
                }
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[OptiScalerService.EnsureStagingAsync] GitHub API request failed — {ex.Message}");
                return;
            }

            // ── 3. Parse release — find the .7z asset and tag ────────────────────
            string? tagName = null;
            string? assetName = null;
            string? downloadUrl = null;
            try
            {
                using var doc = JsonDocument.Parse(json);

                if (doc.RootElement.TryGetProperty("tag_name", out var tagEl))
                    tagName = tagEl.GetString();

                if (doc.RootElement.TryGetProperty("assets", out var assets))
                {
                    foreach (var asset in assets.EnumerateArray())
                    {
                        var name = asset.GetProperty("name").GetString() ?? "";
                        if (name.EndsWith(".7z", StringComparison.OrdinalIgnoreCase))
                        {
                            assetName = name;
                            downloadUrl = asset.GetProperty("browser_download_url").GetString();
                            break;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[OptiScalerService.EnsureStagingAsync] Failed to parse GitHub response — {ex.Message}");
                return;
            }

            if (assetName == null || downloadUrl == null)
            {
                CrashReporter.Log("[OptiScalerService.EnsureStagingAsync] No .7z asset found in latest release");
                return;
            }

            // ── 4. Check if already up to date ──────────────────────────────────
            var cachedVersion = StagedVersion;
            if (cachedVersion != null
                && string.Equals(cachedVersion, tagName, StringComparison.Ordinal)
                && IsStagingReady)
            {
                CrashReporter.Log($"[OptiScalerService.EnsureStagingAsync] Already up to date ({tagName})");
                HasUpdate = false; // the staged build is the latest
                progress?.Report((L("OptiScaler up to date"), 100));
                return;
            }
            if (IsStagingReady && PulledReleases.Holds("OptiScaler", cachedVersion, tagName))
            {
                HasUpdate = false; // the author's latest is older than staged: stay until the user picks Roll back
                return;
            }

            progress?.Report((L("Downloading OptiScaler ({0})...", assetName), 10));
            CrashReporter.Log($"[OptiScalerService.EnsureStagingAsync] Downloading {assetName} from {downloadUrl}");

            // ── 5. Download the .7z archive to a temp file ──────────────────────
            Directory.CreateDirectory(StagingDir);
            var tempArchive = Path.Combine(StagingDir, assetName + ".tmp");

            try
            {
                using var dlResp = await _http.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead);
                if (!dlResp.IsSuccessStatusCode)
                {
                    CrashReporter.Log($"[OptiScalerService.EnsureStagingAsync] Download failed ({dlResp.StatusCode})");
                    return;
                }

                var total = dlResp.Content.Headers.ContentLength ?? -1L;
                long downloaded = 0;
                var buf = new byte[1024 * 1024]; // 1 MB

                using (var net = await dlResp.Content.ReadAsStreamAsync())
                using (var file = new FileStream(tempArchive, FileMode.Create, FileAccess.Write, FileShare.None, bufferSize: 1024 * 1024, useAsync: true))
                {
                    int read;
                    while ((read = await net.ReadAsync(buf)) > 0)
                    {
                        await file.WriteAsync(buf.AsMemory(0, read));
                        downloaded += read;
                        if (total > 0)
                        {
                            var pct = 10 + (double)downloaded / total * 60; // 10–70%
                            progress?.Report((L("Downloading OptiScaler... {0} KB / {1} KB", downloaded / 1024, total / 1024), pct));
                        }
                    }
                }

                CrashReporter.Log($"[OptiScalerService.EnsureStagingAsync] Downloaded {downloaded} bytes");
            }
            catch (Exception ex)
            {
                if (File.Exists(tempArchive)) try { File.Delete(tempArchive); } catch (Exception ex2) { CrashReporter.Log($"[OptiScalerService.EnsureStagingAsync] Temp archive cleanup failed — {ex2.Message}"); }
                CrashReporter.Log($"[OptiScalerService.EnsureStagingAsync] Download exception — {ex.Message}");
                return;
            }

            // ── 6. Extract the .7z archive to staging using bundled 7z.exe ──────
            progress?.Report((L("Extracting OptiScaler..."), 75));
            try
            {
                var sevenZipExe = AppPaths.Find7Zip();
                if (sevenZipExe == null)
                {
                    CrashReporter.Log("[OptiScalerService.EnsureStagingAsync] 7-Zip not found — cannot extract archive");
                    if (File.Exists(tempArchive)) try { File.Delete(tempArchive); } catch (Exception ex) { CrashReporter.Log($"[OptiScalerService.EnsureStagingAsync] Temp archive cleanup failed — {ex.Message}"); }
                    return;
                }

                // Extract to a temp directory first, then move contents to staging
                var tempExtractDir = Path.Combine(Path.GetTempPath(), $"RHI_optiscaler_{Guid.NewGuid():N}");
                Directory.CreateDirectory(tempExtractDir);

                try
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = sevenZipExe,
                        Arguments = $"x \"{tempArchive}\" -o\"{tempExtractDir}\" -y",
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                    };

                    CrashReporter.Log($"[OptiScalerService.EnsureStagingAsync] Running {psi.FileName} {psi.Arguments}");

                    using var proc = Process.Start(psi);
                    if (proc == null)
                    {
                        CrashReporter.Log("[OptiScalerService.EnsureStagingAsync] Failed to start 7z process");
                        return;
                    }

                    var stdoutTask = proc.StandardOutput.ReadToEndAsync();
                    var stderrTask = proc.StandardError.ReadToEndAsync();

                    // Use async wait with 120 second timeout for ~53 MB archive
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(120));
                    try
                    {
                        await proc.WaitForExitAsync(cts.Token);
                    }
                    catch (OperationCanceledException)
                    {
                        proc.Kill();
                        CrashReporter.Log("[OptiScalerService.EnsureStagingAsync] 7z process timed out — killed");
                        return;
                    }

                    var stderr = await stderrTask;
                    if (!string.IsNullOrWhiteSpace(stderr))
                        CrashReporter.Log($"[OptiScalerService.EnsureStagingAsync] 7z stderr: {stderr}");

                    if (proc.ExitCode != 0)
                    {
                        CrashReporter.Log($"[OptiScalerService.EnsureStagingAsync] 7z exit code {proc.ExitCode}");
                        return;
                    }

                    // The archive may contain a top-level folder — find where OptiScaler.dll lives
                    var dllCandidates = Directory.GetFiles(tempExtractDir, "OptiScaler.dll", SearchOption.AllDirectories);
                    if (dllCandidates.Length == 0)
                    {
                        CrashReporter.Log("[OptiScalerService.EnsureStagingAsync] OptiScaler.dll not found in extracted archive");
                        return;
                    }

                    var sourceDir = Path.GetDirectoryName(dllCandidates[0])!;

                    // The old build's subfolders go (their files would keep being copied into games);
                    // RHI's own saved-inis and ini-reference in this folder are kept (RhiStagingDataDirs)
                    ReplaceStagedBuild(StagingDir, sourceDir, VersionFilePath, deleteSubdirs: true, "EnsureStagingAsync");

                    CrashReporter.Log($"[OptiScalerService.EnsureStagingAsync] Extracted to staging from {sourceDir}");
                }
                finally
                {
                    try { Directory.Delete(tempExtractDir, recursive: true); } catch (Exception ex) { CrashReporter.Log($"[OptiScalerService.EnsureStagingAsync] Failed to clean up temp dir — {ex.Message}"); }
                }
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[OptiScalerService.EnsureStagingAsync] Extraction failed — {ex.Message}");
                return;
            }
            finally
            {
                // Clean up the downloaded archive
                if (File.Exists(tempArchive)) try { File.Delete(tempArchive); } catch (Exception ex) { CrashReporter.Log($"[OptiScalerService.EnsureStagingAsync] Temp archive cleanup failed — {ex.Message}"); }
            }

            // ── 7. Write version tag to version.txt ─────────────────────────────
            try
            {
                File.WriteAllText(VersionFilePath, tagName ?? "unknown");
                CrashReporter.Log($"[OptiScalerService.EnsureStagingAsync] Version tag written: {tagName}");
                RecordStagedUpdate("Stable", "OptiScaler", "OptiScaler", previousStagedVersion, tagName);
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[OptiScalerService.EnsureStagingAsync] Failed to write version file — {ex.Message}");
            }

            progress?.Report((L("OptiScaler staging ready"), 100));
            CrashReporter.Log("[OptiScalerService.EnsureStagingAsync] Staging complete");
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[OptiScalerService.EnsureStagingAsync] Unexpected error — {ex.Message}");
        }
    }

    // ── Private helpers ───────────────────────────────────────────────────────

    /// <summary>
    /// Folders in the stable staging folder (%LocalAppData%\RHI\optiscaler) that hold RHI's own data, not
    /// OptiScaler files: the saved OptiScaler.ini library (OsIniLibrary) and per-game reference inis (OsIniEditor).
    /// Never deleted with the build, never copied into games, recorded or removed as OptiScaler folders.
    /// </summary>
    internal static readonly string[] RhiStagingDataDirs = ["saved-inis", "ini-reference"];

    internal static bool IsRhiStagingDataDir(string? dirName) =>
        !string.IsNullOrEmpty(dirName) && RhiStagingDataDirs.Any(d => d.Equals(dirName, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Replaces the build in <paramref name="stagingDir"/> with the extracted, checked build in <paramref name="sourceDir"/>.
    /// The new files are copied to <c>&lt;staging&gt;.new</c> first, so a failed copy (disk full, antivirus) leaves the
    /// current build untouched. Then version.txt is removed (an interrupted swap reads as "not staged" rather than a
    /// mix of two builds), the old build files go, and the new ones are moved in; the caller writes version.txt last.
    /// <paramref name="deleteSubdirs"/> false keeps every subfolder; true removes the old build's subfolders except
    /// RHI's own data folders (<see cref="RhiStagingDataDirs"/>, which live in the stable staging folder).
    /// Throws on failure (callers log it).
    /// </summary>
    internal static void ReplaceStagedBuild(string stagingDir, string sourceDir, string versionFile, bool deleteSubdirs, string caller)
    {
        var newDir = stagingDir.TrimEnd('\\', '/') + ".new";
        if (Directory.Exists(newDir)) Directory.Delete(newDir, recursive: true);
        foreach (var file in Directory.GetFiles(sourceDir, "*", SearchOption.AllDirectories))
        {
            var dest = Path.Combine(newDir, Path.GetRelativePath(sourceDir, file));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(file, dest, overwrite: true);
        }

        Directory.CreateDirectory(stagingDir);
        if (File.Exists(versionFile)) File.Delete(versionFile);
        foreach (var existingFile in Directory.GetFiles(stagingDir))
        {
            try { File.Delete(existingFile); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { CrashReporter.Log($"[OptiScalerService.{caller}] Failed to delete old staging file — {ex.Message}"); }
        }
        if (deleteSubdirs)
        {
            foreach (var existingDir in Directory.GetDirectories(stagingDir))
            {
                if (IsRhiStagingDataDir(Path.GetFileName(existingDir))) continue; // RHI's data, not the build
                try { Directory.Delete(existingDir, recursive: true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                { CrashReporter.Log($"[OptiScalerService.{caller}] Failed to delete old staging dir — {ex.Message}"); }
            }
        }
        foreach (var file in Directory.GetFiles(newDir, "*", SearchOption.AllDirectories))
        {
            var dest = Path.Combine(stagingDir, Path.GetRelativePath(newDir, file));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Move(file, dest, overwrite: true);
        }
        try { Directory.Delete(newDir, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { CrashReporter.Log($"[OptiScalerService.{caller}] Couldn't remove '{newDir}' — {ex.Message}"); }
    }

    /// <inheritdoc />
    public async Task CheckForUpdateAsync()
    {
        try
        {
            // ── 1. Fetch latest release tag from GitHub API ──────────────────
            string? json;
            try
            {
                json = await _etagCache.GetWithETagAsync(_http, GitHubReleasesApi).ConfigureAwait(false);
                if (json == null)
                {
                    CrashReporter.Log($"[OptiScalerService.CheckForUpdateAsync] GitHub API returned error");
                    return;
                }
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[OptiScalerService.CheckForUpdateAsync] GitHub API request failed — {ex.Message}");
                return;
            }

            // ── 2. Extract tag_name from the response ────────────────────────
            string? remoteTag = null;
            try
            {
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.TryGetProperty("tag_name", out var tagEl))
                    remoteTag = tagEl.GetString();
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[OptiScalerService.CheckForUpdateAsync] Failed to parse GitHub response — {ex.Message}");
                return;
            }

            if (string.IsNullOrEmpty(remoteTag))
            {
                CrashReporter.Log("[OptiScalerService.CheckForUpdateAsync] No tag_name found in latest release");
                return;
            }

            // ── 3. Compare with cached version tag (case-sensitive) ──────────
            var cachedTag = StagedVersion;
            HasUpdate = !string.Equals(cachedTag, remoteTag, StringComparison.Ordinal)
                && !PulledReleases.Holds("OptiScaler", cachedTag, remoteTag);

            CrashReporter.Log($"[OptiScalerService.CheckForUpdateAsync] Cached={cachedTag ?? "(none)"}, Remote={remoteTag}, HasUpdate={HasUpdate}");
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[OptiScalerService.CheckForUpdateAsync] Unexpected error — {ex.Message}");
        }
    }

    /// <inheritdoc />
    public void ClearStaging()
    {
        RememberClearedVersion("Stable", StagedVersion);
        try
        {
            if (!Directory.Exists(StagingDir))
                return;

            // Delete the build's files (top level; subfolders below), keeping RHI's own data folders
            foreach (var file in Directory.GetFiles(StagingDir, "*", SearchOption.TopDirectoryOnly))
            {
                try { File.Delete(file); }
                catch (Exception ex)
                {
                    CrashReporter.Log($"[OptiScalerService.ClearStaging] Failed to delete file '{file}' — {ex.Message}");
                }
            }

            // Delete all subdirectories in the staging directory
            foreach (var dir in Directory.GetDirectories(StagingDir))
            {
                if (IsRhiStagingDataDir(Path.GetFileName(dir))) continue; // saved-inis / ini-reference
                try { Directory.Delete(dir, recursive: true); }
                catch (Exception ex)
                {
                    CrashReporter.Log($"[OptiScalerService.ClearStaging] Failed to delete directory '{dir}' — {ex.Message}");
                }
            }

            CrashReporter.Log("[OptiScalerService.ClearStaging] Staging folder cleared");
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[OptiScalerService.ClearStaging] Unexpected error — {ex.Message}");
        }
    }

    // ── OptiPatcher staging and update ────────────────────────────────────────

    /// <summary>
    /// Downloads the latest OptiPatcher.asi from the rolling release to the staging folder.
    /// No-op if staging is already valid and up to date.
    /// </summary>
    public async Task EnsureOptiPatcherStagingAsync(IProgress<(string message, double percent)>? progress = null)
    {
        try
        {
            progress?.Report((L("Checking OptiPatcher release..."), 0));

            // ── 1. Fetch rolling release metadata from GitHub API ────────────
            string? json;
            try
            {
                json = await _etagCache.GetWithETagAsync(_http, OptiPatcherReleasesApi).ConfigureAwait(false);
                if (json == null)
                {
                    CrashReporter.Log($"[OptiScalerService.EnsureOptiPatcherStagingAsync] GitHub API returned error");
                    return;
                }
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[OptiScalerService.EnsureOptiPatcherStagingAsync] GitHub API request failed — {ex.Message}");
                return;
            }

            // ── 2. Parse release — extract version from body and find .asi asset ─
            string? version = null;
            string? downloadUrl = null;
            try
            {
                using var doc = JsonDocument.Parse(json);

                // Extract version from body text: "Build commit: abc1234" (short commit hash)
                if (doc.RootElement.TryGetProperty("body", out var bodyEl))
                {
                    var body = bodyEl.GetString() ?? "";
                    version = ParseOptiPatcherCommit(body) ?? version;
                }

                if (doc.RootElement.TryGetProperty("assets", out var assets))
                {
                    foreach (var asset in assets.EnumerateArray())
                    {
                        var name = asset.GetProperty("name").GetString() ?? "";
                        if (name.Equals(OptiPatcherFileName, StringComparison.OrdinalIgnoreCase))
                        {
                            downloadUrl = asset.GetProperty("browser_download_url").GetString();
                            break;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[OptiScalerService.EnsureOptiPatcherStagingAsync] Failed to parse GitHub response — {ex.Message}");
                return;
            }

            if (downloadUrl == null)
            {
                CrashReporter.Log("[OptiScalerService.EnsureOptiPatcherStagingAsync] No OptiPatcher.asi asset found in rolling release");
                return;
            }

            version ??= "unknown";

            // ── 3. Check if already up to date ──────────────────────────────
            var cachedVersion = File.Exists(OptiPatcherVersionPath)
                ? File.ReadAllText(OptiPatcherVersionPath).Trim()
                : null;
            var stagedAsiPath = Path.Combine(OptiPatcherStagingDir, OptiPatcherFileName);

            if (cachedVersion != null
                && string.Equals(cachedVersion, version, StringComparison.Ordinal)
                && File.Exists(stagedAsiPath))
            {
                CrashReporter.Log($"[OptiScalerService.EnsureOptiPatcherStagingAsync] Already up to date ({version})");
                progress?.Report((L("OptiPatcher up to date"), 100));
                return;
            }

            progress?.Report((L("Downloading OptiPatcher ({0})...", version), 30));
            CrashReporter.Log($"[OptiScalerService.EnsureOptiPatcherStagingAsync] Downloading {OptiPatcherFileName} from {downloadUrl}");

            // ── 4. Download the .asi file directly ──────────────────────────
            Directory.CreateDirectory(OptiPatcherStagingDir);
            try
            {
                using var dlResp = await _http.GetAsync(downloadUrl);
                if (!dlResp.IsSuccessStatusCode)
                {
                    CrashReporter.Log($"[OptiScalerService.EnsureOptiPatcherStagingAsync] Download failed ({dlResp.StatusCode})");
                    return;
                }

                var bytes = await dlResp.Content.ReadAsByteArrayAsync();
                await FileHelper.WriteBytesAtomicAsync(stagedAsiPath, bytes); // temp file + move: never a cut-off staged file
                CrashReporter.Log($"[OptiScalerService.EnsureOptiPatcherStagingAsync] Downloaded {bytes.Length} bytes");
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[OptiScalerService.EnsureOptiPatcherStagingAsync] Download exception — {ex.Message}");
                return;
            }

            // ── 5. Write version to version.txt ─────────────────────────────
            try
            {
                File.WriteAllText(OptiPatcherVersionPath, version);
                CrashReporter.Log($"[OptiScalerService.EnsureOptiPatcherStagingAsync] Version tag written: {version}");
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[OptiScalerService.EnsureOptiPatcherStagingAsync] Failed to write version file — {ex.Message}");
            }

            // ── 6. Auto-deploy to all games that have OptiPatcher installed ──
            SyncOptiPatcherToGames();

            progress?.Report((L("OptiPatcher staging ready"), 100));
            CrashReporter.Log("[OptiScalerService.EnsureOptiPatcherStagingAsync] Staging complete");
            App.Services.GetRequiredService<IUpdateLogService>().Record(new Models.UpdateLogEntry
            {
                Timestamp     = DateTime.UtcNow,
                Category      = "OptiPatcher",
                ComponentName = "OptiPatcher",
                OldVersion    = cachedVersion,
                NewVersion    = version,
            });
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[OptiScalerService.EnsureOptiPatcherStagingAsync] Unexpected error — {ex.Message}");
        }
    }

    /// <inheritdoc/>
    public Func<IReadOnlyCollection<string>?>? HiddenGamePathsProvider { get; set; }

    /// <summary>
    /// Copies the staged OptiPatcher.asi into every OptiScaler game that already has it, where the game's copy
    /// differs from staging (size or modified time; File.Copy keeps the time, so RHI's own copies match).
    /// Runs after a download and on every update check, so a game that was running during an update gets
    /// it later. Hidden games are left alone; a game where the user removed it keeps it removed.
    /// Returns how many games got the new file.
    /// </summary>
    public int SyncOptiPatcherToGames()
    {
        var stagedAsiPath = Path.Combine(OptiPatcherStagingDir, OptiPatcherFileName);
        if (!File.Exists(stagedAsiPath)) return 0;
        int deployed = 0;
        try
        {
            var staged = new FileInfo(stagedAsiPath);
            // Provider set but couldn't say which games are hidden: skip this pass (the next check retries)
            var hidden = HiddenGamePathsProvider == null ? Array.Empty<string>() : HiddenGamePathsProvider();
            if (hidden == null) return 0;
            var records = LoadAllRecords()
                .Where(r => !string.IsNullOrEmpty(r.InstallPath))
                .ToList();
            foreach (var rec in records)
            {
                if (hidden.Any(h => RecordRename.SamePath(h, rec.InstallPath)))
                    continue; // hidden games are left alone
                MoveOptiPatcherToPluginsDir(rec.InstallPath); // older RHI put it where OptiScaler 10 never looks
                var destAsi = Path.Combine(GetPluginsDir(rec.InstallPath), OptiPatcherFileName);
                if (!File.Exists(destAsi)) continue; // not installed there (or removed by the user)
                try
                {
                    var dest = new FileInfo(destAsi);
                    if (dest.Length == staged.Length && dest.LastWriteTimeUtc == staged.LastWriteTimeUtc) continue;
                    File.Copy(stagedAsiPath, destAsi, overwrite: true);
                    deployed++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    CrashReporter.Log($"[OptiScalerService.SyncOptiPatcherToGames] Copy failed for '{rec.GameName}' (retried next check) — {ex.Message}");
                }
            }
            if (deployed > 0)
                CrashReporter.Log($"[OptiScalerService.SyncOptiPatcherToGames] Deployed OptiPatcher to {deployed} game(s)");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            CrashReporter.Log($"[OptiScalerService.SyncOptiPatcherToGames] Pass failed — {ex.Message}");
        }
        return deployed;
    }

    /// <summary>
    /// Checks the GitHub releases API for a newer OptiPatcher version than the staged one.
    /// </summary>
    public async Task<bool> CheckOptiPatcherUpdateAsync()
    {
        try
        {
            string? json;
            try
            {
                json = await _etagCache.GetWithETagAsync(_http, OptiPatcherReleasesApi).ConfigureAwait(false);
                if (json == null)
                {
                    CrashReporter.Log($"[OptiScalerService.CheckOptiPatcherUpdateAsync] GitHub API returned error");
                    return false;
                }
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[OptiScalerService.CheckOptiPatcherUpdateAsync] GitHub API request failed — {ex.Message}");
                return false;
            }

            string? remoteVersion = null;
            try
            {
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.TryGetProperty("body", out var bodyEl))
                {
                    var body = bodyEl.GetString() ?? "";
                    remoteVersion = ParseOptiPatcherCommit(body);
                }
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[OptiScalerService.CheckOptiPatcherUpdateAsync] Failed to parse GitHub response — {ex.Message}");
                return false;
            }

            if (string.IsNullOrEmpty(remoteVersion))
            {
                CrashReporter.Log("[OptiScalerService.CheckOptiPatcherUpdateAsync] No version found in rolling release body");
                return false;
            }

            var cachedVersion = File.Exists(OptiPatcherVersionPath)
                ? File.ReadAllText(OptiPatcherVersionPath).Trim()
                : null;
            var hasUpdate = !string.Equals(cachedVersion, remoteVersion, StringComparison.Ordinal);

            CrashReporter.Log($"[OptiScalerService.CheckOptiPatcherUpdateAsync] Cached={cachedVersion ?? "(none)"}, Remote={remoteVersion}, HasUpdate={hasUpdate}");
            return hasUpdate;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[OptiScalerService.CheckOptiPatcherUpdateAsync] Unexpected error — {ex.Message}");
            return false;
        }
    }

    // ── DLSS DLL staging and update ───────────────────────────────────────────

    /// <summary>
    /// <summary>
    /// Ensures the latest DLSS SR, RR, and FG DLLs are cached via DlssStreamlineService.
    /// Downloads from dlss_manifest.json (hosted on RankFTW/RHI) if not already cached.
    /// </summary>
    public async Task EnsureDlssStagingAsync(IProgress<(string message, double percent)>? progress = null)
    {
        try
        {
            progress?.Report((L("Checking DLSS cache..."), 0));

            var dlssSvc = _dlssStreamlineServiceLazy.Value;

            // Ensure manifest is loaded
            if (dlssSvc.DlssVersions.Count == 0)
                await dlssSvc.FetchManifestAsync().ConfigureAwait(false);

            progress?.Report((L("Caching latest DLSS SR..."), 20));
            await dlssSvc.EnsureNewestDlssCachedAsync().ConfigureAwait(false);

            progress?.Report((L("Caching latest DLSS RR..."), 50));
            await dlssSvc.EnsureNewestDlssdCachedAsync().ConfigureAwait(false);

            progress?.Report((L("Caching latest DLSS FG..."), 80));
            await dlssSvc.EnsureNewestDlssgCachedAsync().ConfigureAwait(false);

            progress?.Report((L("DLSS cache ready"), 100));
            CrashReporter.Log("[OptiScalerService.EnsureDlssStagingAsync] All DLSS DLLs cached from dlss_manifest.json");
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[OptiScalerService.EnsureDlssStagingAsync] Error — {ex.Message}");
        }
    }

    /// <summary>
    /// Checks the DLSS Swapper manifest for a newer DLSS version than the staged one.
    /// Returns true if an update is available.
    /// </summary>
    public async Task<bool> CheckDlssUpdateAsync()
    {
        try
        {
            string manifestJson;
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, DlssManifestUrl);
                req.Headers.Add("User-Agent", "RHI");
                using var resp = await _http.SendAsync(req);
                if (!resp.IsSuccessStatusCode)
                {
                    CrashReporter.Log($"[OptiScalerService.CheckDlssUpdateAsync] Manifest fetch returned {resp.StatusCode}");
                    return false;
                }
                manifestJson = await resp.Content.ReadAsStringAsync();
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[OptiScalerService.CheckDlssUpdateAsync] Manifest fetch failed — {ex.Message}");
                return false;
            }

            string? remoteVersion = null;
            try
            {
                using var doc = JsonDocument.Parse(manifestJson);
                if (doc.RootElement.TryGetProperty("dlss", out var dlssArray))
                {
                    foreach (var record in dlssArray.EnumerateArray())
                    {
                        if (record.TryGetProperty("is_dev_file", out var isDevEl) && isDevEl.GetBoolean())
                            continue;
                        var version = record.TryGetProperty("version", out var vEl) ? vEl.GetString() : null;
                        if (!string.IsNullOrEmpty(version))
                            remoteVersion = version;
                    }
                }
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[OptiScalerService.CheckDlssUpdateAsync] Failed to parse manifest — {ex.Message}");
                return false;
            }

            if (string.IsNullOrEmpty(remoteVersion))
            {
                CrashReporter.Log("[OptiScalerService.CheckDlssUpdateAsync] No version found in manifest");
                return false;
            }

            var cachedVersion = File.Exists(DlssVersionPath)
                ? File.ReadAllText(DlssVersionPath).Trim()
                : null;
            var hasUpdate = !string.Equals(cachedVersion, remoteVersion, StringComparison.Ordinal);

            CrashReporter.Log($"[OptiScalerService.CheckDlssUpdateAsync] Cached={cachedVersion ?? "(none)"}, Remote={remoteVersion}, HasUpdate={hasUpdate}");
            return hasUpdate;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[OptiScalerService.CheckDlssUpdateAsync] Unexpected error — {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Returns the path to the staged nvngx_dlss.dll, or null if not staged.
    /// Sources from the DlssStreamlineService versioned cache.
    /// </summary>
    public static string? GetStagedDlssPath()
    {
        var newCacheDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "RHI", "DLSS");
        return FindNewestDllInCache(newCacheDir, DlssDllFileName);
    }

    /// <summary>
    /// Returns the path to the staged nvngx_dlssd.dll (Ray Reconstruction), or null if not staged.
    /// Sources from the DlssStreamlineService versioned cache.
    /// </summary>
    public static string? GetStagedDlssdPath()
    {
        var newCacheDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "RHI", "DLSS-D");
        return FindNewestDllInCache(newCacheDir, DlssdDllFileName);
    }

    /// <summary>
    /// Returns the path to the staged nvngx_dlssg.dll (Frame Generation), or null if not staged.
    /// Sources from the DlssStreamlineService versioned cache.
    /// </summary>
    public static string? GetStagedDlssgPath()
    {
        var newCacheDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "RHI", "DLSS-G");
        return FindNewestDllInCache(newCacheDir, DlssgDllFileName);
    }

    /// <summary>
    /// Finds the newest version of a DLL in the versioned cache directory structure.
    /// Directories are named by version (e.g. "310.6.0"). Returns the full path to the DLL
    /// in the newest version folder, or null if no cached versions exist.
    /// </summary>
    private static string? FindNewestDllInCache(string cacheDir, string dllFileName)
    {
        if (!Directory.Exists(cacheDir)) return null;

        try
        {
            // Get all version subdirectories, find the one with the DLL, pick the newest by version number
            var newestDir = PickNewestVersionDir(Directory.GetDirectories(cacheDir)
                .Where(d => File.Exists(Path.Combine(d, dllFileName))));

            if (newestDir != null)
                return Path.Combine(newestDir, dllFileName);
        }
        catch (Exception ex) { CrashReporter.Log($"[OptiScalerService.FindNewestDllInCache] Cache scan failed — {ex.Message}"); }

        return null;
    }

    /// <summary>
    /// The folder whose name is the highest version ("310.10.0" beats "310.9.16"; a string sort would
    /// pick "310.9.16"). Folders whose names aren't versions come last, newest-looking name first.
    /// </summary>
    internal static string? PickNewestVersionDir(IEnumerable<string> dirs) =>
        dirs.Select(d => (Dir: d, Name: Path.GetFileName(d.TrimEnd('\\', '/'))))
            .OrderByDescending(x => Version.TryParse(x.Name, out var v) ? v : null)
            .ThenByDescending(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .Select(x => x.Dir)
            .FirstOrDefault();

    // ── OptiScaler Nightly staging and update ─────────────────────────────────

    /// <inheritdoc />
    public async Task EnsureNightlyStagingAsync(IProgress<(string message, double percent)>? progress = null)
    {
        try
        {
            var previousStagedVersion = StagedVersionNightly;

            // Run flat-to-versioned migration on every call — no-op once already clean
            await MigrateFlatNightlyStagingIfNeededAsync().ConfigureAwait(false);

            if (IsStagingReadyNightly && !HasUpdateNightly)
            {
                CrashReporter.Log("[OptiScalerService.EnsureNightlyStagingAsync] Staging already valid — skipping");
                progress?.Report((L("OptiScaler Nightly staging ready"), 100));
                return;
            }

            progress?.Report((L("Checking OptiScaler Nightly release..."), 5));
            // When an update is known, invalidate the ETag so we get a fresh response
            // instead of a 304 that would return the old tagName.
            if (HasUpdateNightly) _etagCache.Invalidate(NightlyReleasesApi);
            string? json;
            try { json = await _etagCache.GetWithETagAsync(_http, NightlyReleasesApi).ConfigureAwait(false); }
            catch (Exception ex)
            {
                CrashReporter.Log($"[OptiScalerService.EnsureNightlyStagingAsync] API request failed — {ex.Message}");
                return;
            }
            if (json == null)
            {
                CrashReporter.Log("[OptiScalerService.EnsureNightlyStagingAsync] ETag hit — staging is current");
                progress?.Report((L("OptiScaler Nightly up to date"), 100));
                return;
            }

            string? tagName = null, assetName = null, downloadUrl = null;
            try
            {
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                JsonElement firstRelease;
                if (root.ValueKind == JsonValueKind.Array && root.GetArrayLength() > 0)
                    firstRelease = root[0];
                else
                {
                    CrashReporter.Log("[OptiScalerService.EnsureNightlyStagingAsync] No releases found");
                    return;
                }

                if (firstRelease.TryGetProperty("tag_name", out var tagEl))
                    tagName = tagEl.GetString()?.Replace("nightly-", "") ?? tagEl.GetString();

                if (firstRelease.TryGetProperty("assets", out var assets))
                    foreach (var asset in assets.EnumerateArray())
                    {
                        var name = asset.GetProperty("name").GetString() ?? "";
                        if (name.EndsWith(".7z", StringComparison.OrdinalIgnoreCase))
                        {
                            assetName = name;
                            downloadUrl = asset.GetProperty("browser_download_url").GetString();
                            break;
                        }
                    }
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[OptiScalerService.EnsureNightlyStagingAsync] Parse failed — {ex.Message}");
                return;
            }

            if (tagName == null || assetName == null || downloadUrl == null)
            {
                CrashReporter.Log("[OptiScalerService.EnsureNightlyStagingAsync] No .7z asset found");
                return;
            }

            if (IsNightlyBuildStaged(tagName))
            {
                CrashReporter.Log($"[OptiScalerService.EnsureNightlyStagingAsync] Already staged ({tagName})");
                // Only clear the update flag if this IS the newest available build.
                // If the available builds list has a newer entry, keep HasUpdateNightly=true
                // so the next EnsureNightlyStagingAsync call (after the ETag cache refreshes)
                // actually downloads it.
                var newestAvailable = _availableNightlyBuilds.FirstOrDefault();
                if (newestAvailable == null || string.Equals(newestAvailable, tagName, StringComparison.Ordinal))
                    HasUpdateNightly = false;
                progress?.Report((L("OptiScaler Nightly up to date"), 100));
                return;
            }

            CrashReporter.Log($"[OptiScalerService.EnsureNightlyStagingAsync] Downloading {assetName}");
            await DownloadAndExtractNightlyBuildAsync(tagName, assetName, downloadUrl, progress).ConfigureAwait(false);

            if (IsNightlyBuildStaged(tagName))
            {
                HasUpdateNightly = false;
                CrashReporter.Log("[OptiScalerService.EnsureNightlyStagingAsync] Staging complete");
                App.Services.GetRequiredService<IUpdateLogService>().Record(new Models.UpdateLogEntry
                {
                    Timestamp     = DateTime.UtcNow,
                    Category      = "OptiScaler Nightly",
                    ComponentName = "OptiScaler (Nightly)",
                    OldVersion    = previousStagedVersion,
                    NewVersion    = tagName,
                });
                // A new build arrived: drop the old ones if the user turned that on
                if (NightlyCleanupKeepProvider?.Invoke() is { } keep)
                    RemoveOldNightlyBuilds(keep);
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[OptiScalerService.EnsureNightlyStagingAsync] Unexpected error — {ex.Message}");
        }
    }

    /// <inheritdoc />
    public Func<IReadOnlyCollection<string>?>? NightlyCleanupKeepProvider { get; set; }

    private static readonly object NightlyCleanupLock = new();

    /// <inheritdoc />
    public (int Removed, long Bytes) RemoveOldNightlyBuilds(IReadOnlyCollection<string> keep)
    {
        lock (NightlyCleanupLock)
        {
            int removed = 0;
            long bytes = 0;
            try
            {
                if (!Directory.Exists(NightlyStagingRoot)) return (0, 0);
                var builds = Directory.GetDirectories(NightlyStagingRoot)
                    .Select(d => (Dir: d, Name: Path.GetFileName(d)))
                    .Where(b => b.Name is { Length: 8 } n && n.All(char.IsDigit))
                    .ToList();
                // The newest complete build is always kept (it's what new installs and updates use).
                // Folders without OptiScaler.dll may be a download still unpacking: left alone.
                var newest = builds.Where(b => IsNightlyBuildStaged(b.Name))
                    .Select(b => b.Name).OrderByDescending(n => n, StringComparer.Ordinal).FirstOrDefault();
                if (newest == null) return (0, 0);
                foreach (var (dir, name) in builds)
                {
                    if (name == newest || keep.Contains(name, StringComparer.Ordinal) || !IsNightlyBuildStaged(name)) continue;
                    if (string.CompareOrdinal(name, newest) > 0) continue; // newer than the newest complete one
                    long size = 0;
                    try { size = Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length); }
                    catch (IOException ex) { CrashReporter.Log($"[OptiScalerService.RemoveOldNightlyBuilds] Can't size {name} — {ex.Message}"); }
                    catch (UnauthorizedAccessException ex) { CrashReporter.Log($"[OptiScalerService.RemoveOldNightlyBuilds] Can't size {name} — {ex.Message}"); }
                    try
                    {
                        Directory.Delete(dir, recursive: true);
                        removed++;
                        bytes += size;
                    }
                    catch (IOException ex) { CrashReporter.Log($"[OptiScalerService.RemoveOldNightlyBuilds] Can't delete {name} — {ex.Message}"); }
                    catch (UnauthorizedAccessException ex) { CrashReporter.Log($"[OptiScalerService.RemoveOldNightlyBuilds] Can't delete {name} — {ex.Message}"); }
                }
                CrashReporter.Log($"[OptiScalerService.RemoveOldNightlyBuilds] Removed {removed} old build(s), {bytes / (1024 * 1024)} MB; kept newest {newest ?? "(none)"} and pinned [{string.Join(", ", keep)}]");
            }
            catch (IOException ex) { CrashReporter.Log($"[OptiScalerService.RemoveOldNightlyBuilds] {ex.Message}"); }
            catch (UnauthorizedAccessException ex) { CrashReporter.Log($"[OptiScalerService.RemoveOldNightlyBuilds] {ex.Message}"); }
            return (removed, bytes);
        }
    }

    /// <inheritdoc />
    public async Task CheckForNightlyUpdateAsync()
    {
        try
        {
            string? json;
            try { json = await _etagCache.GetWithETagAsync(_http, NightlyReleasesApi).ConfigureAwait(false); }
            catch { return; }
            if (json == null) return;
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() == 0) return;
            var tagEl = root[0].GetProperty("tag_name").GetString();
            var remoteTag = tagEl?.Replace("nightly-", "") ?? tagEl;
            HasUpdateNightly = !string.Equals(StagedVersionNightly, remoteTag, StringComparison.Ordinal);
            CrashReporter.Log($"[OptiScalerService.CheckForNightlyUpdateAsync] Local={StagedVersionNightly}, Remote={remoteTag}, HasUpdate={HasUpdateNightly}");
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[OptiScalerService.CheckForNightlyUpdateAsync] Failed — {ex.Message}");
        }
    }

    /// <inheritdoc />
    public void ClearNightlyStaging()
    {
        try
        {
            // Only remove the flat-layout version.txt (legacy) and available_builds.json.
            // Versioned subdirs are preserved so pinned builds remain available offline.
            if (File.Exists(NightlyVersionFilePath)) File.Delete(NightlyVersionFilePath);
            if (File.Exists(NightlyAvailableBuildsPath)) File.Delete(NightlyAvailableBuildsPath);
            _availableNightlyBuilds.Clear();
            // Do NOT reset HasUpdateNightly here — the caller set it true for a reason.
            // EnsureNightlyStagingAsync checks HasUpdateNightly to decide whether to download.
            CrashReporter.Log("[OptiScalerService.ClearNightlyStaging] Nightly staging cache cleared (versioned builds preserved)");
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[OptiScalerService.ClearNightlyStaging] Failed — {ex.Message}");
        }
    }

    // ── Available nightly builds list ─────────────────────────────────────────

    private readonly List<string> _availableNightlyBuilds = new();

    /// <inheritdoc />
    public IReadOnlyList<string> AvailableNightlyBuilds => _availableNightlyBuilds;

    /// <inheritdoc />
    public async Task FetchAvailableNightlyBuildsAsync()
    {
        try
        {
            string? json;
            try { json = await _etagCache.GetWithETagAsync(_http, NightlyReleasesApi).ConfigureAwait(false); }
            catch (Exception ex)
            {
                CrashReporter.Log($"[OptiScalerService.FetchAvailableNightlyBuildsAsync] API request failed — {ex.Message}");
                // Fall back to cached list on disk
                TryLoadAvailableBuildsCache();
                return;
            }

            if (json == null)
            {
                CrashReporter.Log("[OptiScalerService.FetchAvailableNightlyBuildsAsync] ETag hit — using cached list");
                if (_availableNightlyBuilds.Count == 0) TryLoadAvailableBuildsCache();
                return;
            }

            var builds = new List<string>();
            try
            {
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                if (root.ValueKind == JsonValueKind.Array)
                {
                    foreach (var release in root.EnumerateArray())
                    {
                        if (release.TryGetProperty("tag_name", out var tagEl))
                        {
                            var tag = tagEl.GetString() ?? "";
                            // Strip "nightly-" prefix → date string e.g. "20261008"
                            var date = tag.StartsWith("nightly-", StringComparison.OrdinalIgnoreCase)
                                ? tag.Substring("nightly-".Length)
                                : tag;
                            if (date.Length == 8 && date.All(char.IsDigit))
                                builds.Add(date);
                        }
                        if (builds.Count >= 30) break;
                    }
                }
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[OptiScalerService.FetchAvailableNightlyBuildsAsync] Parse failed — {ex.Message}");
                TryLoadAvailableBuildsCache();
                return;
            }

            _availableNightlyBuilds.Clear();
            _availableNightlyBuilds.AddRange(builds);

            // If the newest available build is newer than what's staged, flag as update available.
            // This catches the case where the update check cooldown prevented CheckForNightlyUpdateAsync
            // from running — the available builds list is always fresh (fetched at startup).
            var newestAvailable = builds.FirstOrDefault();
            var newestStaged    = GetLatestStagedNightlyBuild();
            if (newestAvailable != null && newestAvailable != newestStaged)
            {
                HasUpdateNightly = true;
                CrashReporter.Log($"[OptiScalerService.FetchAvailableNightlyBuildsAsync] Update detected: staged={newestStaged ?? "(none)"}, available={newestAvailable} → HasUpdateNightly=True");
            }

            // Persist to disk
            try
            {
                Directory.CreateDirectory(NightlyStagingRoot);
                System.IO.File.WriteAllText(NightlyAvailableBuildsPath,
                    System.Text.Json.JsonSerializer.Serialize(builds));
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[OptiScalerService.FetchAvailableNightlyBuildsAsync] Cache write failed — {ex.Message}");
            }

            CrashReporter.Log($"[OptiScalerService.FetchAvailableNightlyBuildsAsync] {builds.Count} builds cached (newest: {builds.FirstOrDefault() ?? "none"})");

            // Migrate flat layout if needed (first run after update)
            await MigrateFlatNightlyStagingIfNeededAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[OptiScalerService.FetchAvailableNightlyBuildsAsync] Unexpected error — {ex.Message}");
        }
    }

    private void TryLoadAvailableBuildsCache()
    {
        try
        {
            if (!System.IO.File.Exists(NightlyAvailableBuildsPath)) return;
            var json = System.IO.File.ReadAllText(NightlyAvailableBuildsPath);
            var builds = System.Text.Json.JsonSerializer.Deserialize<List<string>>(json);
            if (builds == null) return;
            _availableNightlyBuilds.Clear();
            _availableNightlyBuilds.AddRange(builds);
            CrashReporter.Log($"[OptiScalerService.TryLoadAvailableBuildsCache] Loaded {builds.Count} builds from cache");
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[OptiScalerService.TryLoadAvailableBuildsCache] Failed — {ex.Message}");
        }
    }

    // ── Flat → versioned staging migration ────────────────────────────────────

    /// <summary>
    /// On first launch after the versioned-subfolders update, moves files from the old flat
    /// optiscaler-nightly\ root into a dated subfolder (using the version.txt date as the name).
    /// No-op if already migrated or no flat staging exists.
    /// </summary>
    private async Task MigrateFlatNightlyStagingIfNeededAsync()
    {
        try
        {
            // Flat staging is identified by OptiScaler.dll existing directly in the root
            var flatDll = Path.Combine(NightlyStagingRoot, "OptiScaler.dll");
            if (!System.IO.File.Exists(flatDll)) return;

            // Read the version from the flat version.txt
            var flatVersionPath = Path.Combine(NightlyStagingRoot, "version.txt");
            var buildDate = System.IO.File.Exists(flatVersionPath)
                ? System.IO.File.ReadAllText(flatVersionPath).Trim()
                : null;

            if (string.IsNullOrEmpty(buildDate) || buildDate.Length != 8 || !buildDate.All(char.IsDigit))
            {
                // No version.txt — try the already-staged dated subfolders (most recent wins)
                buildDate = GetLatestStagedNightlyBuild();
                if (buildDate == null)
                {
                    // Fall back to available builds list if populated
                    buildDate = _availableNightlyBuilds.FirstOrDefault();
                }
                if (buildDate == null)
                {
                    CrashReporter.Log("[OptiScalerService.MigrateFlatNightlyStaging] No build date available for migration — skipping");
                    return;
                }
                CrashReporter.Log($"[OptiScalerService.MigrateFlatNightlyStaging] No version.txt — using build date {buildDate} from existing staged folder");
            }

            var destDir = GetNightlyBuildDir(buildDate);
            if (Directory.Exists(destDir))
            {
                // Already migrated for this date — delete flat files
                CrashReporter.Log($"[OptiScalerService.MigrateFlatNightlyStaging] Versioned dir already exists for {buildDate} — cleaning up flat files");
            }
            else
            {
                Directory.CreateDirectory(destDir);
                // Move all files from the flat root (except available_builds.json) into the dated subdir
                foreach (var file in Directory.GetFiles(NightlyStagingRoot, "*", SearchOption.TopDirectoryOnly))
                {
                    var fn = Path.GetFileName(file);
                    if (fn.Equals("available_builds.json", StringComparison.OrdinalIgnoreCase)) continue;
                    var dest = Path.Combine(destDir, fn);
                    System.IO.File.Copy(file, dest, overwrite: true);
                }
                CrashReporter.Log($"[OptiScalerService.MigrateFlatNightlyStaging] Migrated flat staging to {buildDate}\\");
            }

            // Delete flat root files (keep only available_builds.json and subdirs)
            foreach (var file in Directory.GetFiles(NightlyStagingRoot, "*", SearchOption.TopDirectoryOnly))
            {
                var fn = Path.GetFileName(file);
                if (fn.Equals("available_builds.json", StringComparison.OrdinalIgnoreCase)) continue;
                try { System.IO.File.Delete(file); } catch (Exception ex) { CrashReporter.Log($"[OptiScalerService.MigrateFlatNightlyStagingIfNeededAsync] Failed to delete flat staging file — {ex.Message}"); }
            }

            // Delete flat root subdirs that are NOT 8-digit date folders (i.e. old Licenses\, OptiScaler\ etc.)
            foreach (var subDir in Directory.GetDirectories(NightlyStagingRoot))
            {
                var dirName = Path.GetFileName(subDir);
                // Skip already-migrated dated subdirs (8-digit names)
                if (dirName != null && dirName.Length == 8 && dirName.All(char.IsDigit)) continue;
                // Copy into dated subdir first if not already there
                var destSubDir = Path.Combine(destDir, dirName!);
                if (!Directory.Exists(destSubDir))
                {
                    try
                    {
                        await Task.Run(() => {
                            Directory.CreateDirectory(destSubDir);
                            foreach (var f in Directory.GetFiles(subDir, "*", SearchOption.AllDirectories))
                            {
                                var rel = Path.GetRelativePath(subDir, f);
                                var df = Path.Combine(destSubDir, rel);
                                Directory.CreateDirectory(Path.GetDirectoryName(df)!);
                                System.IO.File.Copy(f, df, overwrite: true);
                            }
                        }).ConfigureAwait(false);
                    }
                    catch (Exception ex) { CrashReporter.Log($"[OptiScalerService.MigrateFlatNightlyStaging] Failed to migrate subdir {dirName} — {ex.Message}"); }
                }
                // Always delete the flat subdir — whether we just copied it or it was already in destDir
                try { Directory.Delete(subDir, recursive: true); }
                catch (Exception ex) { CrashReporter.Log($"[OptiScalerService.MigrateFlatNightlyStaging] Failed to delete flat subdir {dirName} — {ex.Message}"); }
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[OptiScalerService.MigrateFlatNightlyStaging] Unexpected error — {ex.Message}");
        }
    }

    // ── Task 6: On-demand specific build staging ──────────────────────────────

    /// <inheritdoc />
    public async Task EnsureNightlyBuildStagingAsync(string buildDate, IProgress<(string message, double percent)>? progress = null)
    {
        try
        {
            if (IsNightlyBuildStaged(buildDate))
            {
                CrashReporter.Log($"[OptiScalerService.EnsureNightlyBuildStagingAsync] Build {buildDate} already staged — skipping");
                progress?.Report((L("OptiScaler Nightly {0} ready", buildDate), 100));
                return;
            }

            progress?.Report((L("Checking OptiScaler Nightly {0}...", buildDate), 5));

            // Fetch the releases list to find the download URL for this specific build
            string? json;
            try { json = await _etagCache.GetWithETagAsync(_http, NightlyReleasesApi).ConfigureAwait(false); }
            catch (Exception ex)
            {
                CrashReporter.Log($"[OptiScalerService.EnsureNightlyBuildStagingAsync] API request failed — {ex.Message}");
                return;
            }
            if (json == null)
            {
                // ETag hit — re-fetch without cache for specific build lookup
                try
                {
                    using var resp = await _http.GetAsync(NightlyReleasesApi).ConfigureAwait(false);
                    json = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    CrashReporter.Log($"[OptiScalerService.EnsureNightlyBuildStagingAsync] Forced fetch failed — {ex.Message}");
                    return;
                }
            }

            string? assetName = null, downloadUrl = null;
            try
            {
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Array)
                {
                    CrashReporter.Log("[OptiScalerService.EnsureNightlyBuildStagingAsync] Unexpected API response format");
                    return;
                }
                foreach (var release in root.EnumerateArray())
                {
                    if (!release.TryGetProperty("tag_name", out var tagEl)) continue;
                    var tag = tagEl.GetString() ?? "";
                    var date = tag.StartsWith("nightly-", StringComparison.OrdinalIgnoreCase)
                        ? tag.Substring("nightly-".Length) : tag;
                    if (!date.Equals(buildDate, StringComparison.Ordinal)) continue;

                    if (release.TryGetProperty("assets", out var assets))
                        foreach (var asset in assets.EnumerateArray())
                        {
                            var name = asset.GetProperty("name").GetString() ?? "";
                            if (name.EndsWith(".7z", StringComparison.OrdinalIgnoreCase))
                            {
                                assetName = name;
                                downloadUrl = asset.GetProperty("browser_download_url").GetString();
                                break;
                            }
                        }
                    break;
                }
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[OptiScalerService.EnsureNightlyBuildStagingAsync] Parse failed — {ex.Message}");
                return;
            }

            // The list only has the newest 30 nightlies: an older pinned build (Control's 20261004)
            // is looked up by its tag instead.
            if (assetName == null || downloadUrl == null)
            {
                try
                {
                    var tagUrl = NightlyReleasesApi[..NightlyReleasesApi.IndexOf("/releases", StringComparison.Ordinal)]
                        + $"/releases/tags/nightly-{buildDate}";
                    var tagJson = await _etagCache.GetWithETagAsync(_http, tagUrl).ConfigureAwait(false);
                    if (tagJson == null)
                    {
                        using var resp = await _http.GetAsync(tagUrl).ConfigureAwait(false);
                        tagJson = resp.IsSuccessStatusCode ? await resp.Content.ReadAsStringAsync().ConfigureAwait(false) : null;
                    }
                    if (tagJson != null)
                    {
                        using var tagDoc = JsonDocument.Parse(tagJson);
                        if (tagDoc.RootElement.ValueKind == JsonValueKind.Object
                            && tagDoc.RootElement.TryGetProperty("assets", out var tagAssets))
                            foreach (var asset in tagAssets.EnumerateArray())
                            {
                                var name = asset.GetProperty("name").GetString() ?? "";
                                if (!name.EndsWith(".7z", StringComparison.OrdinalIgnoreCase)) continue;
                                assetName = name;
                                downloadUrl = asset.GetProperty("browser_download_url").GetString();
                                break;
                            }
                    }
                    CrashReporter.Log($"[OptiScalerService.EnsureNightlyBuildStagingAsync] Build {buildDate} not in the newest 30; by tag: {(downloadUrl != null ? "found" : "not found")}");
                }
                catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException or InvalidOperationException or KeyNotFoundException)
                {
                    CrashReporter.Log($"[OptiScalerService.EnsureNightlyBuildStagingAsync] Lookup by tag failed for {buildDate} — {ex.Message}");
                }
            }

            if (assetName == null || downloadUrl == null)
            {
                CrashReporter.Log($"[OptiScalerService.EnsureNightlyBuildStagingAsync] No .7z asset found for build {buildDate}");
                return;
            }

            // Reuse the same download+extract logic as EnsureNightlyStagingAsync but target a versioned subdir
            await DownloadAndExtractNightlyBuildAsync(buildDate, assetName, downloadUrl, progress).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[OptiScalerService.EnsureNightlyBuildStagingAsync] Unexpected error — {ex.Message}");
        }
    }

    /// <summary>Shared download + extract logic for any nightly build date.</summary>
    private async Task DownloadAndExtractNightlyBuildAsync(
        string buildDate, string assetName, string downloadUrl,
        IProgress<(string message, double percent)>? progress)
    {
        var destDir = GetNightlyBuildDir(buildDate);
        Directory.CreateDirectory(destDir);
        var tempArchive = Path.Combine(destDir, assetName + ".tmp");

        try
        {
            using var dlResp = await _http.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead);
            if (!dlResp.IsSuccessStatusCode)
            {
                CrashReporter.Log($"[OptiScalerService.DownloadNightlyBuild] Download failed ({dlResp.StatusCode})");
                return;
            }

            var total = dlResp.Content.Headers.ContentLength ?? -1L;
            long downloaded = 0;
            var buf = new byte[1024 * 1024];

            using (var net = await dlResp.Content.ReadAsStreamAsync())
            using (var file = new FileStream(tempArchive, FileMode.Create, FileAccess.Write, FileShare.None, bufferSize: 1024 * 1024, useAsync: true))
            {
                int read;
                while ((read = await net.ReadAsync(buf)) > 0)
                {
                    await file.WriteAsync(buf.AsMemory(0, read));
                    downloaded += read;
                    if (total > 0)
                        progress?.Report((L("Downloading {0}... {1} KB / {2} KB", buildDate, downloaded / 1024, total / 1024), 10 + (double)downloaded / total * 60));
                }
            }
        }
        catch (Exception ex)
        {
            if (System.IO.File.Exists(tempArchive)) try { System.IO.File.Delete(tempArchive); } catch (Exception ex2) { CrashReporter.Log($"[OptiScalerService.DownloadNightlyBuild] Temp archive cleanup failed — {ex2.Message}"); }
            CrashReporter.Log($"[OptiScalerService.DownloadNightlyBuild] Download exception — {ex.Message}");
            return;
        }

        progress?.Report((L("Extracting OptiScaler Nightly {0}...", buildDate), 75));
        try
        {
            var sevenZipExe = AppPaths.Find7Zip();
            if (sevenZipExe == null)
            {
                CrashReporter.Log("[OptiScalerService.DownloadNightlyBuild] 7-Zip not found");
                return;
            }

            var tempExtractDir = Path.Combine(Path.GetTempPath(), $"RHI_opti_nightly_{buildDate}_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempExtractDir);

            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = sevenZipExe,
                    Arguments = $"x \"{tempArchive}\" -o\"{tempExtractDir}\" -y",
                    UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardOutput = true, RedirectStandardError = true,
                };
                using var proc = Process.Start(psi);
                if (proc == null) { CrashReporter.Log("[OptiScalerService.DownloadNightlyBuild] Failed to start 7z"); return; }

                var stderrTask = proc.StandardError.ReadToEndAsync();
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(120));
                try { await proc.WaitForExitAsync(cts.Token); }
                catch (OperationCanceledException) { proc.Kill(); CrashReporter.Log("[OptiScalerService.DownloadNightlyBuild] 7z timed out"); return; }

                if (proc.ExitCode != 0)
                {
                    CrashReporter.Log($"[OptiScalerService.DownloadNightlyBuild] 7z exit {proc.ExitCode}");
                    return;
                }

                var dllCandidates = Directory.GetFiles(tempExtractDir, "OptiScaler.dll", SearchOption.AllDirectories);
                if (dllCandidates.Length == 0)
                {
                    CrashReporter.Log("[OptiScalerService.DownloadNightlyBuild] OptiScaler.dll not found in archive");
                    return;
                }

                var sourceDir = Path.GetDirectoryName(dllCandidates[0])!;

                // Clear any existing files in the dest dir first
                foreach (var f in Directory.GetFiles(destDir))
                    try { System.IO.File.Delete(f); } catch (Exception ex) { CrashReporter.Log($"[OptiScalerService.DownloadNightlyBuild] Failed to clear old build file — {ex.Message}"); }

                foreach (var file in Directory.GetFiles(sourceDir, "*", SearchOption.AllDirectories))
                {
                    var rel = Path.GetRelativePath(sourceDir, file);
                    var dp = Path.Combine(destDir, rel);
                    Directory.CreateDirectory(Path.GetDirectoryName(dp)!);
                    System.IO.File.Copy(file, dp, overwrite: true);
                }

                CrashReporter.Log($"[OptiScalerService.DownloadNightlyBuild] Extracted {buildDate} to {destDir}");
            }
            finally
            {
                try { Directory.Delete(tempExtractDir, recursive: true); } catch (Exception ex) { CrashReporter.Log($"[OptiScalerService.DownloadNightlyBuild] Temp extract dir cleanup failed — {ex.Message}"); }
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[OptiScalerService.DownloadNightlyBuild] Extraction failed — {ex.Message}");
            return;
        }
        finally
        {
            if (System.IO.File.Exists(tempArchive)) try { System.IO.File.Delete(tempArchive); } catch (Exception ex) { CrashReporter.Log($"[OptiScalerService.DownloadNightlyBuild] Temp archive cleanup failed — {ex.Message}"); }
        }

        progress?.Report((L("OptiScaler Nightly {0} ready", buildDate), 100));
    }

    // ── DLSS NR variant staging ───────────────────────────────────────────────

    // One download at a time: the startup staging task, Refresh, Update All and an install can all call this.
    // A second caller waits, then finds the build already staged and returns.
    private readonly SemaphoreSlim _dlssNrStagingLock = new(1, 1);

    /// <inheritdoc />
    public async Task EnsureDlssNrStagingAsync(IProgress<(string message, double percent)>? progress = null)
    {
        if (!_dlssNrStagingLock.Wait(0))
        {
            CrashReporter.Log("[OptiScalerService.EnsureDlssNrStagingAsync] Another download is running — waiting for it");
            progress?.Report((L("Waiting for the OptiScaler DLSS NR download already running..."), 5));
            await _dlssNrStagingLock.WaitAsync().ConfigureAwait(false);
        }
        try { await EnsureDlssNrStagingAsyncCoreAsync(progress).ConfigureAwait(false); }
        finally { _dlssNrStagingLock.Release(); }
    }

    private async Task EnsureDlssNrStagingAsyncCoreAsync(IProgress<(string message, double percent)>? progress)
    {
        var previousStagedVersion = StagedVersionDlssNr; // for Update History
        try
        {
            if (IsStagingReadyDlssNr && !HasUpdateDlssNr)
            {
                CrashReporter.Log("[OptiScalerService.EnsureDlssNrStagingAsync] Staging already valid — skipping");
                progress?.Report((L("OptiScaler DLSS NR staging ready"), 100));
                return;
            }

            progress?.Report((L("Checking OptiScaler DLSS NR release..."), 5));
            string? json;
            try { json = await _etagCache.GetWithETagAsync(_http, DlssNrReleasesApi).ConfigureAwait(false); }
            catch (Exception ex)
            {
                CrashReporter.Log($"[OptiScalerService.EnsureDlssNrStagingAsync] API request failed — {ex.Message}");
                return;
            }
            if (json == null)
            {
                CrashReporter.Log("[OptiScalerService.EnsureDlssNrStagingAsync] API returned null");
                return;
            }

            string? tagName = null, assetName = null, downloadUrl = null;
            try
            {
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                // Releases list — take first (newest)
                JsonElement firstRelease;
                if (root.ValueKind == JsonValueKind.Array && root.GetArrayLength() > 0)
                    firstRelease = root[0];
                else if (root.ValueKind == JsonValueKind.Object)
                    firstRelease = root; // single release object
                else
                {
                    CrashReporter.Log("[OptiScalerService.EnsureDlssNrStagingAsync] No releases found");
                    return;
                }

                if (firstRelease.TryGetProperty("tag_name", out var tagEl))
                {
                    var raw = tagEl.GetString() ?? "";
                    // Strip leading "v" — "v0.7.7" → "0.7.7"
                    tagName = raw.TrimStart('v');
                }

                // Pick the OptiScaler build: prefer the "-rtx40-mfg" zip (the pinned-release path does too),
                // else any zip with "OptiScaler" in the name. Upstream also ships unrelated zips in the same
                // release (e.g. "display-filter-v0.9.0-preview.zip", listed first since v0.10.0), so never
                // fall back to an arbitrary zip: it would be downloaded (~1 GB) and rejected on every launch.
                if (firstRelease.TryGetProperty("assets", out var assets))
                {
                    int bestScore = 0;
                    foreach (var asset in assets.EnumerateArray())
                    {
                        var name = asset.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                        var url  = asset.TryGetProperty("browser_download_url", out var u) ? u.GetString() : null;
                        if (url == null || !name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) continue;
                        int score = name.EndsWith("-rtx40-mfg.zip", StringComparison.OrdinalIgnoreCase) ? 2
                                  : name.Contains("OptiScaler", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
                        if (score > bestScore) { bestScore = score; assetName = name; downloadUrl = url; }
                    }
                }
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[OptiScalerService.EnsureDlssNrStagingAsync] Parse failed — {ex.Message}");
                return;
            }

            if (assetName == null || downloadUrl == null)
            {
                CrashReporter.Log("[OptiScalerService.EnsureDlssNrStagingAsync] No .zip asset found");
                return;
            }

            var cachedVersion = StagedVersionDlssNr;
            if (cachedVersion != null && string.Equals(cachedVersion, tagName, StringComparison.Ordinal) && IsStagingReadyDlssNr)
            {
                CrashReporter.Log($"[OptiScalerService.EnsureDlssNrStagingAsync] Already up to date ({tagName})");
                HasUpdateDlssNr = false; // the staged build is the latest
                progress?.Report((L("OptiScaler DLSS NR up to date"), 100));
                return;
            }
            if (IsStagingReadyDlssNr && PulledReleases.Holds("OptiScaler (DLSS NR)", cachedVersion, tagName))
            {
                HasUpdateDlssNr = false; // the author's latest is older than staged: stay until the user picks Roll back
                return;
            }

            progress?.Report((L("Downloading OptiScaler DLSS NR ({0})...", assetName), 10));
            CrashReporter.Log($"[OptiScalerService.EnsureDlssNrStagingAsync] Downloading {assetName} from {downloadUrl}");

            Directory.CreateDirectory(DlssNrStagingDir);
            var tempArchive = Path.Combine(DlssNrStagingDir, assetName + ".tmp");

            try
            {
                using var dlResp = await _http.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead);
                if (!dlResp.IsSuccessStatusCode)
                {
                    CrashReporter.Log($"[OptiScalerService.EnsureDlssNrStagingAsync] Download failed ({dlResp.StatusCode})");
                    return;
                }

                var total = dlResp.Content.Headers.ContentLength ?? -1L;
                long downloaded = 0;
                var buf = new byte[1024 * 1024];

                using (var net = await dlResp.Content.ReadAsStreamAsync())
                using (var file = new FileStream(tempArchive, FileMode.Create, FileAccess.Write, FileShare.None, bufferSize: 1024 * 1024, useAsync: true))
                {
                    int read;
                    while ((read = await net.ReadAsync(buf)) > 0)
                    {
                        await file.WriteAsync(buf.AsMemory(0, read));
                        downloaded += read;
                        if (total > 0)
                        {
                            var pct = 10 + (double)downloaded / total * 60;
                            progress?.Report((L("Downloading OptiScaler DLSS NR... {0} KB / {1} KB", downloaded / 1024, total / 1024), pct));
                        }
                    }
                }

                CrashReporter.Log($"[OptiScalerService.EnsureDlssNrStagingAsync] Downloaded {downloaded} bytes");
            }
            catch (Exception ex)
            {
                if (File.Exists(tempArchive)) try { File.Delete(tempArchive); } catch (Exception ex2) { CrashReporter.Log($"[OptiScalerService.EnsureDlssNrStagingAsync] Temp archive cleanup failed — {ex2.Message}"); }
                CrashReporter.Log($"[OptiScalerService.EnsureDlssNrStagingAsync] Download exception — {ex.Message}");
                return;
            }

            progress?.Report((L("Extracting OptiScaler DLSS NR..."), 75));
            try
            {
                var tempExtractDir = Path.Combine(Path.GetTempPath(), $"RHI_optiscaler_dlssnr_{Guid.NewGuid():N}");
                Directory.CreateDirectory(tempExtractDir);

                try
                {
                    // DLSS NR releases are .zip — use ZipFile, no 7-Zip needed
                    System.IO.Compression.ZipFile.ExtractToDirectory(tempArchive, tempExtractDir, overwriteFiles: true);

                    var dllCandidates = Directory.GetFiles(tempExtractDir, "OptiScaler.dll", SearchOption.AllDirectories);
                    if (dllCandidates.Length == 0)
                    {
                        CrashReporter.Log("[OptiScalerService.EnsureDlssNrStagingAsync] OptiScaler.dll not found in extracted archive");
                        return;
                    }

                    var sourceDir = Path.GetDirectoryName(dllCandidates[0])!;

                    ReplaceStagedBuild(DlssNrStagingDir, sourceDir, DlssNrVersionFilePath, deleteSubdirs: true, "EnsureDlssNrStagingAsync");

                    CrashReporter.Log($"[OptiScalerService.EnsureDlssNrStagingAsync] Extracted to DLSS NR staging from {sourceDir}");
                }
                finally
                {
                    try { Directory.Delete(tempExtractDir, recursive: true); } catch (Exception ex) { CrashReporter.Log($"[OptiScalerService.EnsureDlssNrStagingAsync] Failed to clean up temp dir — {ex.Message}"); }
                }
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[OptiScalerService.EnsureDlssNrStagingAsync] Extraction failed — {ex.Message}");
                return;
            }
            finally
            {
                if (File.Exists(tempArchive)) try { File.Delete(tempArchive); } catch (Exception ex) { CrashReporter.Log($"[OptiScalerService.EnsureDlssNrStagingAsync] Temp archive cleanup failed — {ex.Message}"); }
            }

            try
            {
                File.WriteAllText(DlssNrVersionFilePath, tagName ?? "unknown");
                CrashReporter.Log($"[OptiScalerService.EnsureDlssNrStagingAsync] Version tag written: {tagName}");
                RecordStagedUpdate("DlssNr", "OptiScaler DLSS NR", "OptiScaler (DLSS NR)", previousStagedVersion, tagName);
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[OptiScalerService.EnsureDlssNrStagingAsync] Failed to write version file — {ex.Message}");
            }

            HasUpdateDlssNr = false;
            progress?.Report((L("OptiScaler DLSS NR staging ready"), 100));
            CrashReporter.Log("[OptiScalerService.EnsureDlssNrStagingAsync] Staging complete");
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[OptiScalerService.EnsureDlssNrStagingAsync] Unexpected error — {ex.Message}");
        }
    }

    /// <inheritdoc />
    public async Task CheckForDlssNrUpdateAsync()
    {
        try
        {
            string? json;
            try { json = await _etagCache.GetWithETagAsync(_http, DlssNrReleasesApi).ConfigureAwait(false); }
            catch { return; }
            if (json == null) return;

            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            string? remoteTag = null;
            if (root.ValueKind == JsonValueKind.Array && root.GetArrayLength() > 0)
                remoteTag = root[0].TryGetProperty("tag_name", out var t) ? t.GetString()?.TrimStart('v') : null;
            else if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("tag_name", out var t2))
                remoteTag = t2.GetString()?.TrimStart('v');

            HasUpdateDlssNr = !string.Equals(StagedVersionDlssNr, remoteTag, StringComparison.Ordinal)
                && !PulledReleases.Holds("OptiScaler (DLSS NR)", StagedVersionDlssNr, remoteTag);
            CrashReporter.Log($"[OptiScalerService.CheckForDlssNrUpdateAsync] Local={StagedVersionDlssNr}, Remote={remoteTag}, HasUpdate={HasUpdateDlssNr}");
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[OptiScalerService.CheckForDlssNrUpdateAsync] Failed — {ex.Message}");
        }
    }

    // ── F5 DLSSNR variant staging ─────────────────────────────────────────────

    // One download at a time: the startup staging task, Refresh, Update All and an install can all call this.
    // A second caller waits, then finds the build already staged and returns.
    private readonly SemaphoreSlim _f5StagingLock = new(1, 1);

    /// <inheritdoc />
    public async Task EnsureF5StagingAsync(IProgress<(string message, double percent)>? progress = null)
    {
        if (!_f5StagingLock.Wait(0))
        {
            CrashReporter.Log("[OptiScalerService.EnsureF5StagingAsync] Another download is running — waiting for it");
            progress?.Report((L("Waiting for the OptiScaler F5 DLSSNR download already running..."), 5));
            await _f5StagingLock.WaitAsync().ConfigureAwait(false);
        }
        try { await EnsureF5StagingAsyncCoreAsync(progress).ConfigureAwait(false); }
        finally { _f5StagingLock.Release(); }
    }

    private async Task EnsureF5StagingAsyncCoreAsync(IProgress<(string message, double percent)>? progress)
    {
        var previousStagedVersion = StagedVersionF5; // for Update History
        try
        {
            if (IsStagingReadyF5 && !HasUpdateF5)
            {
                CrashReporter.Log("[OptiScalerService.EnsureF5StagingAsync] Staging already valid — skipping");
                progress?.Report((L("OptiScaler F5 DLSSNR staging ready"), 100));
                return;
            }

            progress?.Report((L("Checking OptiScaler F5 DLSSNR release..."), 5));
            string? json;
            try { json = await _etagCache.GetWithETagAsync(_http, F5ReleasesApi).ConfigureAwait(false); }
            catch (Exception ex)
            {
                CrashReporter.Log($"[OptiScalerService.EnsureF5StagingAsync] API request failed — {ex.Message}");
                return;
            }
            if (json == null)
            {
                CrashReporter.Log("[OptiScalerService.EnsureF5StagingAsync] API returned null");
                return;
            }

            string? tagName = null, assetName = null, downloadUrl = null;
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(json);
                var root = doc.RootElement;
                // /releases/latest returns a single object
                if (root.TryGetProperty("tag_name", out var t)) tagName = t.GetString()?.TrimStart('v');
                if (root.TryGetProperty("assets", out var assets))
                {
                    foreach (var asset in assets.EnumerateArray())
                    {
                        var name = asset.TryGetProperty("name", out var n) ? n.GetString() : null;
                        var url  = asset.TryGetProperty("browser_download_url", out var u) ? u.GetString() : null;
                        // Pick the main OptiScaler zip. Upstream has used both
                        // "OptiScaler-DLSSNR-F5-*.zip" and "v0.1.37-Optiscaler-F5.zip", so match on
                        // "OptiScaler" in the name and skip optional companion zips
                        // like Optional-Vendor-Neutral-DLSS5-Forwarder.zip.
                        if (name != null
                            && name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                            && name.Contains("OptiScaler", StringComparison.OrdinalIgnoreCase)
                            && !name.StartsWith("Optional", StringComparison.OrdinalIgnoreCase)
                            && url != null)
                        {
                            assetName = name; downloadUrl = url; break;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[OptiScalerService.EnsureF5StagingAsync] Parse failed — {ex.Message}");
                return;
            }

            if (assetName == null || downloadUrl == null)
            {
                CrashReporter.Log("[OptiScalerService.EnsureF5StagingAsync] No .zip asset found");
                return;
            }

            var cachedVersion = StagedVersionF5;
            if (cachedVersion != null && string.Equals(cachedVersion, tagName, StringComparison.Ordinal) && IsStagingReadyF5)
            {
                CrashReporter.Log($"[OptiScalerService.EnsureF5StagingAsync] Already up to date ({tagName})");
                HasUpdateF5 = false; // the staged build is the latest
                progress?.Report((L("OptiScaler F5 DLSSNR up to date"), 100));
                return;
            }
            if (IsStagingReadyF5 && PulledReleases.Holds("OptiScaler (F5 DLSSNR)", cachedVersion, tagName))
            {
                HasUpdateF5 = false; // the author's latest is older than staged: stay until the user picks Roll back
                return;
            }

            progress?.Report((L("Downloading OptiScaler F5 DLSSNR ({0})...", assetName), 10));
            CrashReporter.Log($"[OptiScalerService.EnsureF5StagingAsync] Downloading {assetName} from {downloadUrl}");

            Directory.CreateDirectory(F5StagingDir);
            var tempArchive = Path.Combine(F5StagingDir, assetName + ".tmp");

            try
            {
                using var dlResp = await _http.GetAsync(downloadUrl, System.Net.Http.HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
                if (!dlResp.IsSuccessStatusCode)
                {
                    CrashReporter.Log($"[OptiScalerService.EnsureF5StagingAsync] Download failed ({dlResp.StatusCode})");
                    return;
                }
                var total = dlResp.Content.Headers.ContentLength ?? -1L;
                long downloaded = 0;
                var buf = new byte[1024 * 1024];
                using var net  = await dlResp.Content.ReadAsStreamAsync().ConfigureAwait(false);
                using var file = new FileStream(tempArchive, FileMode.Create, FileAccess.Write, FileShare.None, 1024 * 1024, useAsync: true);
                int read;
                while ((read = await net.ReadAsync(buf).ConfigureAwait(false)) > 0)
                {
                    await file.WriteAsync(buf.AsMemory(0, read)).ConfigureAwait(false);
                    downloaded += read;
                    if (total > 0) progress?.Report((L("Downloading F5 DLSSNR... {0} MB / {1} MB", downloaded / 1024 / 1024, total / 1024 / 1024), 10 + (double)downloaded / total * 80));
                }
                CrashReporter.Log($"[OptiScalerService.EnsureF5StagingAsync] Downloaded {downloaded} bytes");
            }
            catch (Exception ex)
            {
                if (File.Exists(tempArchive)) try { File.Delete(tempArchive); } catch (Exception ex2) { CrashReporter.Log($"[OptiScalerService.EnsureF5StagingAsync] Temp archive cleanup failed — {ex2.Message}"); }
                CrashReporter.Log($"[OptiScalerService.EnsureF5StagingAsync] Download exception — {ex.Message}");
                return;
            }

            try
            {
                var tempExtractDir = Path.Combine(Path.GetTempPath(), $"RHI_optiscaler_f5_{Guid.NewGuid():N}");
                Directory.CreateDirectory(tempExtractDir);
                try
                {
                    System.IO.Compression.ZipFile.ExtractToDirectory(tempArchive, tempExtractDir, overwriteFiles: true);
                    File.Delete(tempArchive);

                    // Find the directory containing OptiScaler.dll (may be in a subfolder)
                    var dllCandidates = Directory.GetFiles(tempExtractDir, "OptiScaler.dll", SearchOption.AllDirectories);
                    if (dllCandidates.Length == 0)
                    {
                        CrashReporter.Log("[OptiScalerService.EnsureF5StagingAsync] OptiScaler.dll not found in extracted archive");
                        return;
                    }
                    var sourceDir = Path.GetDirectoryName(dllCandidates[0])!;

                    ReplaceStagedBuild(F5StagingDir, sourceDir, F5VersionFilePath, deleteSubdirs: true, "EnsureF5StagingAsync");
                    CrashReporter.Log($"[OptiScalerService.EnsureF5StagingAsync] Extracted to F5 staging from {sourceDir}");
                }
                finally
                {
                    try { Directory.Delete(tempExtractDir, recursive: true); } catch (Exception ex) { CrashReporter.Log($"[OptiScalerService.EnsureF5StagingAsync] Failed to clean up temp dir — {ex.Message}"); }
                }
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[OptiScalerService.EnsureF5StagingAsync] Extraction failed — {ex.Message}");
                return;
            }

            try
            {
                File.WriteAllText(F5VersionFilePath, tagName ?? "unknown");
                CrashReporter.Log($"[OptiScalerService.EnsureF5StagingAsync] Version tag written: {tagName}");
                RecordStagedUpdate("F5", "OptiScaler F5", "OptiScaler (F5 DLSSNR)", previousStagedVersion, tagName);
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[OptiScalerService.EnsureF5StagingAsync] Failed to write version file — {ex.Message}");
            }

            HasUpdateF5 = false;
            progress?.Report((L("OptiScaler F5 DLSSNR staging ready"), 100));
            CrashReporter.Log("[OptiScalerService.EnsureF5StagingAsync] Staging complete");
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[OptiScalerService.EnsureF5StagingAsync] Unexpected error — {ex.Message}");
        }
    }

    /// <inheritdoc />
    public async Task CheckForF5UpdateAsync()
    {
        try
        {
            string? json;
            try { json = await _etagCache.GetWithETagAsync(_http, F5ReleasesApi).ConfigureAwait(false); }
            catch { return; }
            if (json == null) return;

            string? remoteTag = null;
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("tag_name", out var t))
                remoteTag = t.GetString()?.TrimStart('v');

            HasUpdateF5 = !string.Equals(StagedVersionF5, remoteTag, StringComparison.Ordinal)
                && !PulledReleases.Holds("OptiScaler (F5 DLSSNR)", StagedVersionF5, remoteTag);
            CrashReporter.Log($"[OptiScalerService.CheckForF5UpdateAsync] Local={StagedVersionF5}, Remote={remoteTag}, HasUpdate={HasUpdateF5}");
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[OptiScalerService.CheckForF5UpdateAsync] Failed — {ex.Message}");
        }
    }

    // ── Update History for Stable / DLSS NR / F5 ─────────────────────────────

    // UpdateAsync clears staging (and its version.txt) before re-downloading, so the
    // version being replaced is remembered here for the "old → new" history entry.
    private readonly Dictionary<string, string> _clearedStagedVersions = new(StringComparer.OrdinalIgnoreCase);

    private void RememberClearedVersion(string variant, string? version)
    {
        if (string.IsNullOrEmpty(version)) return;
        lock (_clearedStagedVersions) _clearedStagedVersions[variant] = version;
    }

    /// <summary>
    /// Adds an Update History entry when a newly staged build replaces a different one.
    /// First-ever downloads and re-downloads of the same version are not recorded.
    /// </summary>
    private void RecordStagedUpdate(string variant, string category, string componentName,
        string? previousVersion, string? newVersion)
    {
        lock (_clearedStagedVersions)
        {
            if (_clearedStagedVersions.Remove(variant, out var cleared) && string.IsNullOrEmpty(previousVersion))
                previousVersion = cleared;
        }
        UpdateHistory.Record(category, componentName, previousVersion, newVersion);
    }

    /// <summary>
    /// The build commit in OptiPatcher's rolling release notes ("**Build commit:** c49dee3…"), lower case, or null.
    /// Skips stray characters before the hash: since Nov 2026 the notes carry a literal "^G" there.
    /// </summary>
    internal static string? ParseOptiPatcherCommit(string? body)
    {
        if (string.IsNullOrEmpty(body)) return null;
        var m = OptiPatcherCommitRegex.Match(body);
        return m.Success ? m.Groups[1].Value.ToLowerInvariant() : null;
    }

    private static readonly System.Text.RegularExpressions.Regex OptiPatcherCommitRegex = new(
        @"Build commit:\**[ \t]*(?:\^.)?[^0-9a-f\r\n]*([0-9a-f]{7,40})\b",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
}
