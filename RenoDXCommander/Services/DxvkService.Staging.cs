using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using RenoDXCommander.Models;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.Services;

public partial class DxvkService
{
    // ── Pure helpers (staging) ────────────────────────────────────────────────

    /// <summary>
    /// Pure logic for update detection: returns true if and only if the remote
    /// version tag differs from the cached version tag (case-sensitive, ordinal).
    /// Extracted as a static helper for testability.
    /// </summary>
    internal static bool CheckHasUpdate(string? cachedTag, string? remoteTag) =>
        !string.Equals(cachedTag, remoteTag, StringComparison.Ordinal);

    /// <summary>
    /// Regex to find the .zip download URL on the nightly.link page.
    /// Matches: href="https://nightly.link/doitsujin/dxvk/.../.zip"
    /// </summary>
    private static readonly Regex NightlyZipUrlRegex = new(
        @"href=""(https://nightly\.link/doitsujin/dxvk/[^""]*\.zip)""",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>
    /// Regex to extract the commit hash from the nightly artifact filename.
    /// Matches: dxvk-master-{hash}.zip
    /// </summary>
    private static readonly Regex NightlyCommitHashRegex = new(
        @"dxvk-master-([0-9a-f]+)\.zip",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    // ── Nightly.link helpers ──────────────────────────────────────────────────

    /// <summary>
    /// Fetches the nightly.link page and extracts the .zip download URL and commit hash.
    /// Returns (downloadUrl, commitHash) or (null, null) on failure.
    /// </summary>
    private async Task<(string? downloadUrl, string? commitHash)> FetchNightlyInfoAsync()
    {
        try
        {
            var html = await _http.GetStringAsync(NightlyLinkUrl).ConfigureAwait(false);

            var urlMatch = NightlyZipUrlRegex.Match(html);
            if (!urlMatch.Success)
            {
                CrashReporter.Log("[DxvkService] No .zip URL found on nightly.link page");
                return (null, null);
            }

            var downloadUrl = urlMatch.Groups[1].Value;

            // Extract commit hash from the filename in the URL
            var hashMatch = NightlyCommitHashRegex.Match(downloadUrl);
            var commitHash = hashMatch.Success ? hashMatch.Groups[1].Value : null;

            CrashReporter.Log($"[DxvkService] Nightly info: url={downloadUrl}, hash={commitHash ?? "(unknown)"}");
            return (downloadUrl, commitHash);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DxvkService] Failed to fetch nightly.link page — {ex.Message}");
            return (null, null);
        }
    }

    // ── Staging and update ────────────────────────────────────────────────────

    /// <inheritdoc />
    public async Task EnsureStagingAsync(DxvkVariant variant, IProgress<(string message, double percent)>? progress = null)
    {
        await _stagingGate.WaitAsync().ConfigureAwait(false);
        try
        {
            // ── 1. Skip if staging is already valid and no update pending ─────
            // (checked after the wait: another game may have just downloaded it)
            if (IsStagingReadyForVariant(variant) && !HasUpdate(variant))
            {
                CrashReporter.Log($"[DxvkService.EnsureStagingAsync] {variant}: staging already valid — skipping download");
                progress?.Report((L("DXVK staging ready"), 100));
                return;
            }

            progress?.Report((L("Checking DXVK release..."), 5));

            // Remember the version file's time: a new one means a download completed,
            // which is then checked for files an antivirus removed straight away.
            var versionFile = GetVersionFileForVariant(variant);
            DateTime? versionBefore = File.Exists(versionFile) ? File.GetLastWriteTimeUtc(versionFile) : null;

            // ── 2. Route based on variant ────────────────────────────────────
            if (variant == DxvkVariant.LiliumHdr)
            {
                await EnsureStagingLiliumAsync(progress).ConfigureAwait(false);
            }
            else if (variant == DxvkVariant.Development)
            {
                await EnsureStagingNightlyAsync(progress).ConfigureAwait(false);
            }
            else
            {
                await EnsureStagingGitHubAsync(progress).ConfigureAwait(false);
            }

            if (File.Exists(versionFile) && File.GetLastWriteTimeUtc(versionFile) != versionBefore)
                await AntivirusGuard.VerifyStagedAsync(AntivirusComponentName, GetStagedVersionForVariant(variant),
                    GetExpectedStagedFiles(variant)).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DxvkService.EnsureStagingAsync] {variant}: unexpected error — {ex.Message}");
        }
        finally
        {
            _stagingGate.Release();
        }
    }

    /// <summary>
    /// Handles staging for the Development variant via nightly.link.
    /// Downloads the latest master build .zip artifact.
    /// </summary>
    private async Task EnsureStagingNightlyAsync(IProgress<(string message, double percent)>? progress)
    {
        // ── Fetch nightly.link page to get download URL and commit hash ──
        var (downloadUrl, commitHash) = await FetchNightlyInfoAsync().ConfigureAwait(false);
        if (downloadUrl == null)
        {
            CrashReporter.Log("[DxvkService.EnsureStagingNightlyAsync] Could not resolve nightly download URL");
            return;
        }

        var versionTag = commitHash ?? "nightly-unknown";

        // ── Check if already up to date ──────────────────────────────────
        var cachedVersion = GetStagedVersionForVariant(DxvkVariant.Development);
        if (cachedVersion != null
            && string.Equals(cachedVersion, versionTag, StringComparison.Ordinal)
            && IsStagingReadyForVariant(DxvkVariant.Development))
        {
            CrashReporter.Log($"[DxvkService.EnsureStagingNightlyAsync] Already up to date ({versionTag})");
            _hasUpdate[DxvkVariant.Development] = false;
            progress?.Report((L("DXVK up to date"), 100));
            return;
        }

        var assetName = $"dxvk-master-{versionTag}.zip";
        progress?.Report((L("Downloading DXVK nightly ({0})...", assetName), 10));
        CrashReporter.Log($"[DxvkService.EnsureStagingNightlyAsync] Downloading {assetName} from {downloadUrl}");

        // ── Download the .zip archive to a temp file ─────────────────────
        var stagingDir = GetStagingDirForVariant(DxvkVariant.Development);
        Directory.CreateDirectory(stagingDir);
        var tempArchive = Path.Combine(stagingDir, assetName + ".tmp");

        try
        {
            if (!await DownloadFileAsync(downloadUrl, tempArchive, progress, 10, 70).ConfigureAwait(false))
                return;
        }
        catch (Exception ex)
        {
            if (File.Exists(tempArchive)) try { File.Delete(tempArchive); } catch (Exception ex2) { CrashReporter.Log($"[DxvkService.EnsureStagingNightlyAsync] Temp archive cleanup failed — {ex2.Message}"); }
            CrashReporter.Log($"[DxvkService.EnsureStagingNightlyAsync] Download exception — {ex.Message}");
            return;
        }

        // ── Extract the .zip archive (single pass) ──────────────────────
        progress?.Report((L("Extracting DXVK..."), 75));
        try
        {
            if (!await ExtractZipToStagingAsync(tempArchive, stagingDir).ConfigureAwait(false))
                return;
        }
        finally
        {
            if (File.Exists(tempArchive)) try { File.Delete(tempArchive); } catch (Exception ex) { CrashReporter.Log($"[DxvkService.EnsureStagingNightlyAsync] Temp archive cleanup failed — {ex.Message}"); }
        }

        // ── Write version tag ────────────────────────────────────────────
        WriteVersionTag(versionTag, DxvkVariant.Development);
        _hasUpdate[DxvkVariant.Development] = false;
        UpdateHistory.Record("DXVK", "DXVK (Development)", cachedVersion, versionTag);

        progress?.Report((L("DXVK staging ready"), 100));
        CrashReporter.Log("[DxvkService.EnsureStagingNightlyAsync] Staging complete");
    }

    /// <summary>
    /// Handles staging for the Stable variant via GitHub Releases API.
    /// Downloads the .tar.gz release asset.
    /// </summary>
    private async Task EnsureStagingGitHubAsync(IProgress<(string message, double percent)>? progress)
    {
        var apiUrl = StandardGitHubApi;

        // ── Fetch latest release metadata from GitHub API ────────────────
        string? json;
        try
        {
            json = await _etagCache.GetWithETagAsync(_http, apiUrl).ConfigureAwait(false);
            if (json == null)
            {
                CrashReporter.Log("[DxvkService.EnsureStagingGitHubAsync] GitHub API returned error");
                return;
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DxvkService.EnsureStagingGitHubAsync] GitHub API request failed — {ex.Message}");
            return;
        }

        // ── Parse release — find the .tar.gz asset and tag ───────────────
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
                    if (name.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase))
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
            CrashReporter.Log($"[DxvkService.EnsureStagingGitHubAsync] Failed to parse GitHub response — {ex.Message}");
            return;
        }

        if (assetName == null || downloadUrl == null)
        {
            CrashReporter.Log("[DxvkService.EnsureStagingGitHubAsync] No .tar.gz asset found in latest release");
            return;
        }

        // ── Check if already up to date ──────────────────────────────────
        var cachedVersion = GetStagedVersionForVariant(DxvkVariant.Stable);
        if (cachedVersion != null
            && string.Equals(cachedVersion, tagName, StringComparison.Ordinal)
            && IsStagingReadyForVariant(DxvkVariant.Stable))
        {
            CrashReporter.Log($"[DxvkService.EnsureStagingGitHubAsync] Already up to date ({tagName})");
            _hasUpdate[DxvkVariant.Stable] = false;
            progress?.Report((L("DXVK up to date"), 100));
            return;
        }
        // The author's latest is older than staged (a pulled release): stay until the user picks Roll back
        if (IsStagingReadyForVariant(DxvkVariant.Stable) && PulledReleases.Holds("DXVK", cachedVersion, tagName))
        {
            _hasUpdate[DxvkVariant.Stable] = false;
            return;
        }

        progress?.Report((L("Downloading DXVK ({0})...", assetName), 10));
        CrashReporter.Log($"[DxvkService.EnsureStagingGitHubAsync] Downloading {assetName} from {downloadUrl}");

        // ── Download the .tar.gz archive to a temp file ──────────────────
        var stagingDir = GetStagingDirForVariant(DxvkVariant.Stable);
        Directory.CreateDirectory(stagingDir);
        var tempArchive = Path.Combine(stagingDir, assetName + ".tmp");

        try
        {
            if (!await DownloadFileAsync(downloadUrl, tempArchive, progress, 10, 70).ConfigureAwait(false))
                return;
        }
        catch (Exception ex)
        {
            if (File.Exists(tempArchive)) try { File.Delete(tempArchive); } catch (Exception ex2) { CrashReporter.Log($"[DxvkService.EnsureStagingGitHubAsync] Temp archive cleanup failed — {ex2.Message}"); }
            CrashReporter.Log($"[DxvkService.EnsureStagingGitHubAsync] Download exception — {ex.Message}");
            return;
        }

        // ── Extract the .tar.gz archive using bundled 7z.exe ─────────────
        // 7-Zip requires two passes for .tar.gz:
        //   Pass 1: 7z x archive.tar.gz → produces archive.tar
        //   Pass 2: 7z x archive.tar    → produces the directory tree
        progress?.Report((L("Extracting DXVK..."), 75));
        try
        {
            if (!await ExtractTarGzToStagingAsync(tempArchive, stagingDir).ConfigureAwait(false))
                return;
        }
        finally
        {
            if (File.Exists(tempArchive)) try { File.Delete(tempArchive); } catch (Exception ex) { CrashReporter.Log($"[DxvkService.EnsureStagingGitHubAsync] Temp archive cleanup failed — {ex.Message}"); }
        }

        // ── Write version tag to version.txt ─────────────────────────────
        WriteVersionTag(tagName ?? "unknown", DxvkVariant.Stable);
        _hasUpdate[DxvkVariant.Stable] = false;
        UpdateHistory.Record("DXVK", "DXVK", cachedVersion, tagName);

        progress?.Report((L("DXVK staging ready"), 100));
        CrashReporter.Log("[DxvkService.EnsureStagingGitHubAsync] Staging complete");
    }

    /// <summary>
    /// Handles staging for the Lilium HDR variant via GitHub Releases API.
    /// Downloads the .7z release asset (non-gplasync).
    /// </summary>
    private async Task EnsureStagingLiliumAsync(IProgress<(string message, double percent)>? progress)
    {
        var apiUrl = LiliumGitHubApi;

        // ── Fetch latest release metadata from GitHub API ────────────────
        string? json;
        try
        {
            json = await _etagCache.GetWithETagAsync(_http, apiUrl).ConfigureAwait(false);
            if (json == null)
            {
                CrashReporter.Log("[DxvkService.EnsureStagingLiliumAsync] GitHub API returned error");
                return;
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DxvkService.EnsureStagingLiliumAsync] GitHub API request failed — {ex.Message}");
            return;
        }

        // ── Parse release — find the .7z asset (non-gplasync) and tag ────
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
                    // Match the non-gplasync .7z file (e.g. "dxvk_v2.7.1-HDR-mod-v0.3.3.7z")
                    if (name.EndsWith(".7z", StringComparison.OrdinalIgnoreCase)
                        && !name.Contains("gplasync", StringComparison.OrdinalIgnoreCase))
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
            CrashReporter.Log($"[DxvkService.EnsureStagingLiliumAsync] Failed to parse GitHub response — {ex.Message}");
            return;
        }

        if (assetName == null || downloadUrl == null)
        {
            CrashReporter.Log("[DxvkService.EnsureStagingLiliumAsync] No .7z (non-gplasync) asset found in latest release");
            return;
        }

        // ── Check if already up to date ──────────────────────────────────
        var cachedVersion = GetStagedVersionForVariant(DxvkVariant.LiliumHdr);
        if (cachedVersion != null
            && string.Equals(cachedVersion, tagName, StringComparison.Ordinal)
            && IsStagingReadyForVariant(DxvkVariant.LiliumHdr))
        {
            CrashReporter.Log($"[DxvkService.EnsureStagingLiliumAsync] Already up to date ({tagName})");
            _hasUpdate[DxvkVariant.LiliumHdr] = false;
            progress?.Report((L("DXVK Lilium HDR up to date"), 100));
            return;
        }
        // The author's latest is older than staged (a pulled release): stay until the user picks Roll back
        if (IsStagingReadyForVariant(DxvkVariant.LiliumHdr) && PulledReleases.Holds("DXVK (Lilium HDR)", cachedVersion, tagName))
        {
            _hasUpdate[DxvkVariant.LiliumHdr] = false;
            return;
        }

        progress?.Report((L("Downloading DXVK Lilium HDR ({0})...", assetName), 10));
        CrashReporter.Log($"[DxvkService.EnsureStagingLiliumAsync] Downloading {assetName} from {downloadUrl}");

        // ── Download the .7z archive to a temp file ──────────────────────
        var liliumDir = GetStagingDirForVariant(DxvkVariant.LiliumHdr);
        Directory.CreateDirectory(liliumDir);
        var tempArchive = Path.Combine(liliumDir, assetName + ".tmp");

        try
        {
            if (!await DownloadFileAsync(downloadUrl, tempArchive, progress, 10, 70).ConfigureAwait(false))
                return;
        }
        catch (Exception ex)
        {
            if (File.Exists(tempArchive)) try { File.Delete(tempArchive); } catch (Exception ex2) { CrashReporter.Log($"[DxvkService.EnsureStagingLiliumAsync] Temp archive cleanup failed — {ex2.Message}"); }
            CrashReporter.Log($"[DxvkService.EnsureStagingLiliumAsync] Download exception — {ex.Message}");
            return;
        }

        // ── Extract the .7z archive ──────────────────────────────────────
        // Lilium's archive has structure: normal/x64/*.dll and normal/x32/*.dll
        // We need to extract and remap to x64/ and x32/ in the staging dir.
        progress?.Report((L("Extracting DXVK Lilium HDR..."), 75));
        try
        {
            if (!await ExtractLilium7zToStagingAsync(tempArchive, liliumDir).ConfigureAwait(false))
                return;
        }
        finally
        {
            if (File.Exists(tempArchive)) try { File.Delete(tempArchive); } catch (Exception ex) { CrashReporter.Log($"[DxvkService.EnsureStagingLiliumAsync] Temp archive cleanup failed — {ex.Message}"); }
        }

        // ── Write version tag ────────────────────────────────────────────
        WriteVersionTag(tagName ?? "unknown", DxvkVariant.LiliumHdr);
        _hasUpdate[DxvkVariant.LiliumHdr] = false;
        UpdateHistory.Record("DXVK", "DXVK (Lilium HDR)", cachedVersion, tagName);

        progress?.Report((L("DXVK Lilium HDR staging ready"), 100));
        CrashReporter.Log("[DxvkService.EnsureStagingLiliumAsync] Staging complete");
    }

    /// <summary>
    /// Extracts the Lilium HDR .7z archive to the staging directory.
    /// Lilium's archive has structure: normal/x64/*.dll and normal/x32/*.dll
    /// which maps to x64/ and x32/ in the staging dir.
    /// </summary>
    private async Task<bool> ExtractLilium7zToStagingAsync(string archivePath, string destDir)
    {
        try
        {
            var tempExtractDir = archivePath + ".extract";
            if (Directory.Exists(tempExtractDir))
                Directory.Delete(tempExtractDir, recursive: true);
            Directory.CreateDirectory(tempExtractDir);

            // Extract using bundled 7z.exe
            var sevenZipPath = AppPaths.Bundled7Zip;
            var psi = new ProcessStartInfo
            {
                FileName = sevenZipPath,
                Arguments = $"x \"{archivePath}\" -o\"{tempExtractDir}\" -y",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };

            using var proc = Process.Start(psi);
            if (proc == null)
            {
                CrashReporter.Log("[DxvkService.ExtractLilium7zToStagingAsync] Failed to start 7z.exe");
                return false;
            }
            await proc.WaitForExitAsync().ConfigureAwait(false);
            if (proc.ExitCode != 0)
            {
                var stderr = await proc.StandardError.ReadToEndAsync().ConfigureAwait(false);
                CrashReporter.Log($"[DxvkService.ExtractLilium7zToStagingAsync] 7z.exe exited with code {proc.ExitCode}: {stderr}");
                return false;
            }

            // Find the "normal" subfolder which contains x64/ and x32/
            var normalDir = Directory.GetDirectories(tempExtractDir, "normal", SearchOption.AllDirectories)
                .FirstOrDefault();

            if (normalDir == null)
            {
                // Fallback: look for x64 directly
                normalDir = Directory.GetDirectories(tempExtractDir, "x64", SearchOption.AllDirectories)
                    .FirstOrDefault();
                if (normalDir != null)
                    normalDir = Path.GetDirectoryName(normalDir);
            }

            if (normalDir == null)
            {
                CrashReporter.Log($"[DxvkService.ExtractLilium7zToStagingAsync] Could not find 'normal' or 'x64' folder in archive. Contents: [{string.Join(", ", Directory.GetFileSystemEntries(tempExtractDir, "*", SearchOption.AllDirectories).Select(p => Path.GetRelativePath(tempExtractDir, p)))}]");
                Directory.Delete(tempExtractDir, recursive: true);
                return false;
            }

            // Clear existing staging contents
            var x64Dest = Path.Combine(destDir, "x64");
            var x32Dest = Path.Combine(destDir, "x32");
            if (Directory.Exists(x64Dest)) Directory.Delete(x64Dest, recursive: true);
            if (Directory.Exists(x32Dest)) Directory.Delete(x32Dest, recursive: true);

            // Copy x64 and x32 folders to staging
            var x64Src = Path.Combine(normalDir, "x64");
            var x32Src = Path.Combine(normalDir, "x32");

            if (Directory.Exists(x64Src))
            {
                Directory.CreateDirectory(x64Dest);
                foreach (var file in Directory.GetFiles(x64Src))
                    File.Copy(file, Path.Combine(x64Dest, Path.GetFileName(file)), overwrite: true);
            }

            if (Directory.Exists(x32Src))
            {
                Directory.CreateDirectory(x32Dest);
                foreach (var file in Directory.GetFiles(x32Src))
                    File.Copy(file, Path.Combine(x32Dest, Path.GetFileName(file)), overwrite: true);
            }

            // Clean up temp extraction directory
            Directory.Delete(tempExtractDir, recursive: true);

            CrashReporter.Log($"[DxvkService.ExtractLilium7zToStagingAsync] Extracted to {destDir}");
            return true;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DxvkService.ExtractLilium7zToStagingAsync] Failed — {ex.Message}");
            if (AntivirusGuard.IsVirusError(ex)) AntivirusGuard.Report(AntivirusComponentName, null, destDir);
            return false;
        }
    }

    // ── Shared download / extract helpers ─────────────────────────────────────

    /// <summary>
    /// Downloads a file from the given URL to the specified local path,
    /// reporting progress between <paramref name="pctStart"/> and <paramref name="pctEnd"/>.
    /// Returns true on success.
    /// </summary>
    private async Task<bool> DownloadFileAsync(
        string url, string destPath,
        IProgress<(string message, double percent)>? progress,
        double pctStart, double pctEnd)
    {
        using var dlResp = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
        if (!dlResp.IsSuccessStatusCode)
        {
            CrashReporter.Log($"[DxvkService.DownloadFileAsync] Download failed ({dlResp.StatusCode})");
            return false;
        }

        var total = dlResp.Content.Headers.ContentLength ?? -1L;
        long downloaded = 0;
        var buf = new byte[1024 * 1024]; // 1 MB

        using (var net = await dlResp.Content.ReadAsStreamAsync().ConfigureAwait(false))
        using (var file = new FileStream(destPath, FileMode.Create, FileAccess.Write,
            FileShare.None, bufferSize: 1024 * 1024, useAsync: true))
        {
            int read;
            while ((read = await net.ReadAsync(buf).ConfigureAwait(false)) > 0)
            {
                await file.WriteAsync(buf.AsMemory(0, read)).ConfigureAwait(false);
                downloaded += read;
                if (total > 0)
                {
                    var pct = pctStart + (double)downloaded / total * (pctEnd - pctStart);
                    progress?.Report((L("Downloading DXVK... {0} KB / {1} KB", downloaded / 1024, total / 1024), pct));
                }
            }
        }

        CrashReporter.Log($"[DxvkService.DownloadFileAsync] Downloaded {downloaded} bytes");
        return true;
    }

    /// <summary>
    /// Extracts a .zip archive to the staging directory using a single 7-Zip pass.
    /// Locates the x64/ folder inside the archive and copies the content root to staging.
    /// </summary>
    private async Task<bool> ExtractZipToStagingAsync(string zipPath, string stagingDir)
    {
        var tempExtractDir = Path.Combine(Path.GetTempPath(), "RHI_dxvk_extract");
        try { if (Directory.Exists(tempExtractDir)) Directory.Delete(tempExtractDir, true); } catch (Exception ex) { CrashReporter.Log($"[DxvkService.ExtractZipToStagingAsync] Failed to clear old temp extract dir — {ex.Message}"); }

        try
        {
            var sevenZipExe = AppPaths.Find7Zip();
            if (sevenZipExe == null)
            {
                CrashReporter.Log("[DxvkService.ExtractZipToStagingAsync] 7-Zip not found — cannot extract archive");
                return false;
            }

            Directory.CreateDirectory(tempExtractDir);

            // Single pass: extract .zip → directory tree
            var result = await Run7ZipExtractAsync(sevenZipExe, zipPath, tempExtractDir).ConfigureAwait(false);
            if (result == null)
            {
                CrashReporter.Log("[DxvkService.ExtractZipToStagingAsync] 7z extraction failed");
                return false;
            }

            return CopyExtractedToStaging(tempExtractDir, stagingDir);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DxvkService.ExtractZipToStagingAsync] Extraction failed — {ex.Message}");
            if (AntivirusGuard.IsVirusError(ex)) AntivirusGuard.Report(AntivirusComponentName, null, stagingDir);
            return false;
        }
        finally
        {
            try { Directory.Delete(tempExtractDir, recursive: true); }
            catch (Exception ex)
            {
                CrashReporter.Log($"[DxvkService.ExtractZipToStagingAsync] Failed to clean up temp dir — {ex.Message}");
            }
        }
    }

    /// <summary>
    /// Extracts a .tar.gz archive to the staging directory using two 7-Zip passes.
    /// Pass 1: .tar.gz → .tar, Pass 2: .tar → directory tree.
    /// </summary>
    private async Task<bool> ExtractTarGzToStagingAsync(string tarGzPath, string stagingDir)
    {
        var tempExtractDir = Path.Combine(Path.GetTempPath(), "RHI_dxvk_extract");
        try { if (Directory.Exists(tempExtractDir)) Directory.Delete(tempExtractDir, true); } catch (Exception ex) { CrashReporter.Log($"[DxvkService.ExtractTarGzToStagingAsync] Failed to clear old temp extract dir — {ex.Message}"); }

        try
        {
            var sevenZipExe = AppPaths.Find7Zip();
            if (sevenZipExe == null)
            {
                CrashReporter.Log("[DxvkService.ExtractTarGzToStagingAsync] 7-Zip not found — cannot extract archive");
                return false;
            }

            Directory.CreateDirectory(tempExtractDir);

            // Pass 1: decompress .tar.gz → .tar
            var tarPath = await Run7ZipExtractAsync(sevenZipExe, tarGzPath, tempExtractDir).ConfigureAwait(false);
            if (tarPath == null)
            {
                CrashReporter.Log("[DxvkService.ExtractTarGzToStagingAsync] Pass 1 (.tar.gz → .tar) failed");
                return false;
            }

            // Pass 2: extract .tar → directory tree
            var tarExtractDir = Path.Combine(Path.GetTempPath(), "RHI_dxvk_tar_extract");
            Directory.CreateDirectory(tarExtractDir);

            try
            {
                var innerResult = await Run7ZipExtractAsync(sevenZipExe, tarPath, tarExtractDir).ConfigureAwait(false);
                if (innerResult == null)
                {
                    CrashReporter.Log("[DxvkService.ExtractTarGzToStagingAsync] Pass 2 (.tar → files) failed");
                    return false;
                }

                return CopyExtractedToStaging(tarExtractDir, stagingDir);
            }
            finally
            {
                try { Directory.Delete(tarExtractDir, recursive: true); }
                catch (Exception ex)
                {
                    CrashReporter.Log($"[DxvkService.ExtractTarGzToStagingAsync] Failed to clean up tar extract dir — {ex.Message}");
                }
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DxvkService.ExtractTarGzToStagingAsync] Extraction failed — {ex.Message}");
            if (AntivirusGuard.IsVirusError(ex)) AntivirusGuard.Report(AntivirusComponentName, null, stagingDir);
            return false;
        }
        finally
        {
            try { Directory.Delete(tempExtractDir, recursive: true); }
            catch (Exception ex)
            {
                CrashReporter.Log($"[DxvkService.ExtractTarGzToStagingAsync] Failed to clean up temp dir — {ex.Message}");
            }
        }
    }

    /// <summary>
    /// Finds the x64/ folder in the extracted directory tree, then copies
    /// the content root (parent of x64/) into the staging directory.
    /// </summary>
    private static bool CopyExtractedToStaging(string extractedDir, string stagingDir)
    {
        var x64Candidates = Directory.GetDirectories(extractedDir, "x64", SearchOption.AllDirectories);
        if (x64Candidates.Length == 0)
        {
            CrashReporter.Log("[DxvkService.CopyExtractedToStaging] x64/ folder not found in extracted archive");
            return false;
        }

        // The content root is the parent of x64/
        var contentRoot = Path.GetDirectoryName(x64Candidates[0])!;

        // Clear existing staging contents before copying new files
        foreach (var existingFile in Directory.GetFiles(stagingDir))
        {
            try { File.Delete(existingFile); } catch (Exception ex) { CrashReporter.Log($"[DxvkService.CopyExtractedToStaging] Failed to delete old staging file — {ex.Message}"); }
        }
        foreach (var existingDir in Directory.GetDirectories(stagingDir))
        {
            try { Directory.Delete(existingDir, recursive: true); } catch (Exception ex) { CrashReporter.Log($"[DxvkService.CopyExtractedToStaging] Failed to delete old staging dir — {ex.Message}"); }
        }

        // Copy all files from the content root to staging,
        // preserving x64/ and x32/ structure
        foreach (var file in Directory.GetFiles(contentRoot, "*", SearchOption.AllDirectories))
        {
            var relativePath = Path.GetRelativePath(contentRoot, file);
            var destPath = Path.Combine(stagingDir, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
            File.Copy(file, destPath, overwrite: true);
        }

        CrashReporter.Log($"[DxvkService.CopyExtractedToStaging] Extracted to staging from {contentRoot}");
        return true;
    }

    /// <summary>
    /// Writes the version tag to version.txt in <paramref name="variant"/>'s staging directory.
    /// </summary>
    private static void WriteVersionTag(string tag, DxvkVariant variant)
    {
        try
        {
            var vf = GetVersionFileForVariant(variant);
            Directory.CreateDirectory(Path.GetDirectoryName(vf)!);
            File.WriteAllText(vf, tag);
            CrashReporter.Log($"[DxvkService] Version tag written: {tag} (variant={variant})");
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DxvkService] Failed to write version file — {ex.Message}");
        }
    }

    // ── Private helpers ───────────────────────────────────────────────────────

    /// <summary>
    /// Runs 7z.exe to extract an archive to the specified output directory.
    /// Returns the path to the first extracted file (useful for .tar.gz two-pass),
    /// or null if extraction failed.
    /// </summary>
    private static async Task<string?> Run7ZipExtractAsync(
        string sevenZipExe, string archivePath, string outputDir)
    {
        var psi = new ProcessStartInfo
        {
            FileName = sevenZipExe,
            Arguments = $"x \"{archivePath}\" -o\"{outputDir}\" -y",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };

        CrashReporter.Log($"[DxvkService.Run7ZipExtractAsync] Running {psi.FileName} {psi.Arguments}");

        using var proc = Process.Start(psi);
        if (proc == null)
        {
            CrashReporter.Log("[DxvkService.Run7ZipExtractAsync] Failed to start 7z process");
            return null;
        }

        var stderrTask = proc.StandardError.ReadToEndAsync();
        var stdoutTask = proc.StandardOutput.ReadToEndAsync();
        proc.WaitForExit(120_000); // 120 second timeout

        var stderr = await stderrTask;
        if (!string.IsNullOrWhiteSpace(stderr))
            CrashReporter.Log($"[DxvkService.Run7ZipExtractAsync] 7z stderr: {stderr}");

        if (proc.ExitCode != 0)
        {
            CrashReporter.Log($"[DxvkService.Run7ZipExtractAsync] 7z exit code {proc.ExitCode}");
            return null;
        }

        // Return the first file found in the output directory
        var files = Directory.GetFiles(outputDir, "*", SearchOption.AllDirectories);
        return files.Length > 0 ? files[0] : outputDir;
    }

    /// <inheritdoc />
    public async Task CheckForUpdateAsync(DxvkVariant variant)
    {
        try
        {
            if (variant == DxvkVariant.Development)
            {
                await CheckForUpdateNightlyAsync().ConfigureAwait(false);
            }
            else
            {
                await CheckForUpdateGitHubAsync(variant).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DxvkService.CheckForUpdateAsync] Unexpected error — {ex.Message}");
        }
    }

    /// <summary>
    /// Checks for updates for the Development variant by fetching the nightly.link page
    /// and comparing the commit hash with the cached version.
    /// </summary>
    private async Task CheckForUpdateNightlyAsync()
    {
        var (_, commitHash) = await FetchNightlyInfoAsync().ConfigureAwait(false);
        if (string.IsNullOrEmpty(commitHash))
        {
            CrashReporter.Log("[DxvkService.CheckForUpdateNightlyAsync] Could not resolve nightly commit hash");
            return;
        }

        var cachedTag = GetStagedVersionForVariant(DxvkVariant.Development);
        bool hasUpdate = CheckHasUpdate(cachedTag, commitHash);
        _hasUpdate[DxvkVariant.Development] = hasUpdate;

        CrashReporter.Log($"[DxvkService.CheckForUpdateNightlyAsync] Cached={cachedTag ?? "(none)"}, Remote={commitHash}, HasUpdate={hasUpdate}");
    }

    /// <summary>
    /// Checks for updates for the Stable and Lilium HDR variants via GitHub Releases API.
    /// </summary>
    private async Task CheckForUpdateGitHubAsync(DxvkVariant variant)
    {
        // ── 1. GitHub API URL based on the selected variant ──────────────
        var apiUrl = variant == DxvkVariant.LiliumHdr ? LiliumGitHubApi : StandardGitHubApi;

        // ── 2. Fetch latest release tag from GitHub API ──────────────────
        string? json;
        try
        {
            json = await _etagCache.GetWithETagAsync(_http, apiUrl).ConfigureAwait(false);
            if (json == null)
            {
                CrashReporter.Log("[DxvkService.CheckForUpdateGitHubAsync] GitHub API returned error");
                return;
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DxvkService.CheckForUpdateGitHubAsync] GitHub API request failed — {ex.Message}");
            return;
        }

        // ── 3. Extract tag_name from the response ────────────────────────
        string? remoteTag = null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("tag_name", out var tagEl))
                remoteTag = tagEl.GetString();
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DxvkService.CheckForUpdateGitHubAsync] Failed to parse GitHub response — {ex.Message}");
            return;
        }

        if (string.IsNullOrEmpty(remoteTag))
        {
            CrashReporter.Log("[DxvkService.CheckForUpdateGitHubAsync] No tag_name found in latest release");
            return;
        }

        // ── 4. Compare with cached version tag (case-sensitive) ──────────
        var cachedTag = GetStagedVersionForVariant(variant);
        bool hasUpdate = CheckHasUpdate(cachedTag, remoteTag)
            && !PulledReleases.Holds(variant == DxvkVariant.LiliumHdr ? "DXVK (Lilium HDR)" : "DXVK", cachedTag, remoteTag);
        _hasUpdate[variant] = hasUpdate;

        CrashReporter.Log($"[DxvkService.CheckForUpdateGitHubAsync] {variant}: Cached={cachedTag ?? "(none)"}, Remote={remoteTag}, HasUpdate={hasUpdate}");
    }
}
