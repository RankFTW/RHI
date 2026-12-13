// UpdateService.Installer.cs — downloads RHI-Setup.exe for an in-app update and checks it before it may run (as admin).
// The file goes to a new, randomly named folder under RHI's data folder (not the shared %TEMP%) and must match the
// SHA-256 GitHub publishes for the release file. No checksum = no install. The checked file is kept open so nothing can
// replace it between the check and the installer starting.

using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.Services;

/// <summary>Why an update wasn't downloaded.</summary>
public enum InstallerProblem { None, DownloadFailed, NoChecksum, ChecksumMismatch }

/// <summary>The checked installer's path, or the reason there is none.</summary>
public sealed record InstallerDownload(string? Path, InstallerProblem Problem)
{
    public bool Ok => Path != null && Problem == InstallerProblem.None;
}

public partial class UpdateService
{
    private const string DownloadFolderName = "app-update";

    /// <summary>The checked installer, open for reading only: others can read and run it, not change or delete it.</summary>
    private FileStream? _verifiedInstaller;
    private string? _activeDownloadDir;

    internal string DownloadRoot { get; init; } = RhiPaths.Combine(DownloadFolderName);

    /// <summary>
    /// Downloads an update's installer and checks it against GitHub's SHA-256. A file that doesn't match is deleted.
    /// Reports progress via the optional callback.
    /// </summary>
    public async Task<InstallerDownload> DownloadInstallerAsync(
        string downloadUrl,
        IProgress<(string msg, double pct)>? progress = null,
        CancellationToken cancellationToken = default)
    {
        _verifiedInstaller?.Dispose();
        _verifiedInstaller = null;
        _activeDownloadDir = null;
        CleanUpOldDownloads();

        string? dir = null;
        try
        {
            // HttpClient.Timeout ends at the headers with ResponseHeadersRead.
            // Apply a deadline to the body reads/writes as well as shutdown cancellation.
            using var transfer = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            transfer.CancelAfter(TimeSpan.FromMinutes(10));
            var token = transfer.Token;
            progress?.Report((L("Downloading update..."), 0));

            // The checksum first: without it the download would be for nothing
            var expected = await FetchInstallerSha256Async(downloadUrl, token).ConfigureAwait(false);
            if (expected == null)
            {
                CrashReporter.Log($"[UpdateService.DownloadInstallerAsync] No SHA-256 for {downloadUrl} — not downloaded");
                return new InstallerDownload(null, InstallerProblem.NoChecksum);
            }

            dir = Path.Combine(DownloadRoot, Guid.NewGuid().ToString("N"));
            _activeDownloadDir = dir;
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, InstallerFileNames[0]);

            using var request = new HttpRequestMessage(HttpMethod.Get, downloadUrl);
            request.Headers.UserAgent.Add(new ProductInfoHeaderValue("RHI", CurrentVersion.ToString()));
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token)
                .ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            var totalBytes = response.Content.Headers.ContentLength ?? -1;
            long totalRead = 0;
            await using (var contentStream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false))
            await using (var fileStream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                bufferSize: 1024 * 1024, useAsync: true))
            {
                var buffer = new byte[1024 * 1024]; // 1 MB
                int bytesRead;
                while ((bytesRead = await contentStream.ReadAsync(buffer, token).ConfigureAwait(false)) > 0)
                {
                    await fileStream.WriteAsync(buffer.AsMemory(0, bytesRead), token).ConfigureAwait(false);
                    totalRead += bytesRead;

                    if (totalBytes > 0)
                    {
                        var pct = (double)totalRead / totalBytes * 100;
                        progress?.Report((L("Downloading update... {0:F0}%", pct), pct));
                    }
                }
            }

            if (totalBytes >= 0 && totalRead != totalBytes)
                throw new IOException($"Incomplete installer download: expected {totalBytes} bytes, received {totalRead}.");

            // Checked through the handle that stays open until the installer has started
            var verified = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 1024 * 1024, useAsync: true);
            string actual;
            try { actual = Convert.ToHexString(await SHA256.HashDataAsync(verified, token).ConfigureAwait(false)).ToLowerInvariant(); }
            catch { await verified.DisposeAsync().ConfigureAwait(false); throw; }
            if (actual != expected)
            {
                await verified.DisposeAsync().ConfigureAwait(false);
                CrashReporter.Log($"[UpdateService.DownloadInstallerAsync] SHA-256 mismatch for {downloadUrl}: expected {expected}, got {actual} ({totalRead:N0} bytes) — deleted");
                DeleteDownloadFolder(dir);
                return new InstallerDownload(null, InstallerProblem.ChecksumMismatch);
            }

            _verifiedInstaller = verified;
            progress?.Report((L("Download complete."), 100));
            CrashReporter.Log($"[UpdateService.DownloadInstallerAsync] Downloaded installer to {path} ({totalRead:N0} bytes, SHA-256 matches GitHub's)");
            return new InstallerDownload(path, InstallerProblem.None);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[UpdateService.DownloadInstallerAsync] Download failed — {ex.Message}");
            if (dir != null) DeleteDownloadFolder(dir);
            return new InstallerDownload(null, InstallerProblem.DownloadFailed);
        }
    }

    // ── Checksum ──────────────────────────────────────────────────────────────

    /// <summary>
    /// The SHA-256 GitHub publishes for a release file (lower-case hex): from the API, else from the release page's
    /// file list, which isn't rate limited. Null when neither has it.
    /// </summary>
    internal async Task<string?> FetchInstallerSha256Async(string downloadUrl, CancellationToken token)
    {
        if (ParseReleaseFileUrl(downloadUrl) is not { } file)
        {
            CrashReporter.Log($"[UpdateService.FetchInstallerSha256Async] Not a GitHub release file: {downloadUrl}");
            return null;
        }
        var tag = Uri.EscapeDataString(file.Tag);
        try
        {
            var json = await _etagCache.GetWithETagAsync(_http, $"https://api.github.com/repos/{file.Repo}/releases/tags/{tag}", $"RHI/{CurrentVersion}").ConfigureAwait(false);
            if (Sha256FromApi(json, file.Name) is { } fromApi) return fromApi;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException && !token.IsCancellationRequested)
        {
            CrashReporter.Log($"[UpdateService.FetchInstallerSha256Async] API — {ex.Message}");
        }

        CrashReporter.Log("[UpdateService.FetchInstallerSha256Async] No checksum from the API, trying the release page");
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
            limit.CancelAfter(TimeSpan.FromSeconds(15));
            using var req = new HttpRequestMessage(HttpMethod.Get, $"https://github.com/{file.Repo}/releases/expanded_assets/{tag}");
            req.Headers.TryAddWithoutValidation("User-Agent", $"RHI/{CurrentVersion}");
            using var resp = await _http.SendAsync(req, limit.Token).ConfigureAwait(false);
            if (resp.IsSuccessStatusCode)
                return Sha256FromReleasePage(await resp.Content.ReadAsStringAsync(limit.Token).ConfigureAwait(false), file.Name);
            CrashReporter.Log($"[UpdateService.FetchInstallerSha256Async] Release page: HTTP {(int)resp.StatusCode}");
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException && !token.IsCancellationRequested)
        {
            CrashReporter.Log($"[UpdateService.FetchInstallerSha256Async] Release page — {ex.Message}");
        }
        return null;
    }

    /// <summary>".../owner/repo/releases/download/tag/file" on github.com over https → its parts, else null.</summary>
    internal static (string Repo, string Tag, string Name)? ParseReleaseFileUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps
            || !uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)) return null;
        var p = uri.AbsolutePath.Trim('/').Split('/');
        if (p.Length != 6 || p[2] != "releases" || p[3] != "download") return null;
        return ($"{p[0]}/{p[1]}", Uri.UnescapeDataString(p[4]), Uri.UnescapeDataString(p[5]));
    }

    /// <summary>The release page of a release file ("" when it isn't one).</summary>
    internal static string ReleasePageUrl(string downloadUrl) => ParseReleaseFileUrl(downloadUrl) is { } f
        ? $"https://github.com/{f.Repo}/releases/tag/{Uri.EscapeDataString(f.Tag)}" : "";

    internal static string? Sha256FromApi(string? json, string fileName)
    {
        if (string.IsNullOrEmpty(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object
                || !doc.RootElement.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) return null;
            foreach (var asset in assets.EnumerateArray())
                if (asset.TryGetProperty("name", out var n) && string.Equals(n.GetString(), fileName, StringComparison.OrdinalIgnoreCase))
                    return asset.TryGetProperty("digest", out var d) ? ZeroHookService.ParseSha256Digest(d.GetString()) : null;
        }
        catch (JsonException ex) { CrashReporter.Log($"[UpdateService.Sha256FromApi] {ex.Message}"); }
        return null;
    }

    /// <summary>The checksum listed with a file on GitHub's release page: between its download link and the next file's.</summary>
    internal static string? Sha256FromReleasePage(string html, string fileName)
    {
        var link = Regex.Match(html, $@"href=""[^""]*/releases/download/[^""/]+/{Regex.Escape(fileName)}""", RegexOptions.IgnoreCase);
        if (!link.Success) return null;
        var rest = html[(link.Index + link.Length)..];
        // The next file, or the source code archives, which have no checksum
        var next = Regex.Match(rest, @"href=""[^""]*/(releases/download|archive)/", RegexOptions.IgnoreCase);
        if (next.Success) rest = rest[..next.Index];
        var found = Regex.Matches(rest, "sha256:[0-9a-f]{64}(?![0-9a-f])", RegexOptions.IgnoreCase)
            .Select(m => ZeroHookService.ParseSha256Digest(m.Value)).Distinct().ToList();
        return found.Count == 1 ? found[0] : null; // unclear = no checksum
    }

    // ── Clean-up ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Deletes installers left by earlier updates. One that is still running (it reopened RHI just now) is in use:
    /// it goes at the next check.
    /// </summary>
    private void CleanUpOldDownloads()
    {
        try
        {
            if (!Directory.Exists(DownloadRoot)) return;
            foreach (var old in Directory.GetDirectories(DownloadRoot))
                if (!old.Equals(_activeDownloadDir, StringComparison.OrdinalIgnoreCase)) DeleteDownloadFolder(old);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[UpdateService.CleanUpOldDownloads] {ex.Message}");
        }
    }

    private static void DeleteDownloadFolder(string dir)
    {
        try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[UpdateService.DeleteDownloadFolder] '{dir}' not deleted yet — {ex.Message}");
        }
    }
}
