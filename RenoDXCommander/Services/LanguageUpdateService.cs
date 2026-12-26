// LanguageUpdateService.cs -- keeps language files up to date without a new RHI build.
// manifest.json "languages": ["de", "zh-CN"] lists the files to download from GitHub main
// (RenoDXCommander/Languages/<code>.json, raw.githubusercontent.com: no API request). Each is saved in
// %LocalAppData%\RHI\Languages\downloaded\ with its ETag, so an unchanged file costs a 304. Localization reads a
// downloaded file laid over the copy built into RHI.exe (a translator's drop-in file still wins over both).
// The UI language is chosen at startup, so a download is used from the next start. Of the languages built into RHI.exe
// only the one in use (or just picked in Settings) keeps a downloaded copy: one that's no longer updated would lie over
// the newer text a later RHI brings.

using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Text;

namespace RenoDXCommander.Services;

public static class LanguageUpdateService
{
    private const string BaseUrl = "https://raw.githubusercontent.com/RankFTW/RHI/main/RenoDXCommander/Languages/";
    private const string ResourcePrefix = "RHI.Languages.";
    private const int MaxLanguages = 40;
    private const int MaxFileBytes = 8 * 1024 * 1024;
    private const int MaxConcurrency = 4;
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(15);
    private static readonly SemaphoreSlim _gate = new(1, 1);
    private static volatile string? _picked; // chosen in Settings, in use from the next start

    private static readonly Lazy<HashSet<string>> EmbeddedCodes = new(() =>
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var res in typeof(Localization).Assembly.GetManifestResourceNames())
        {
            if (!res.StartsWith(ResourcePrefix, StringComparison.OrdinalIgnoreCase)
                || !res.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                continue;
            var code = res[ResourcePrefix.Length..^5];
            if (!string.IsNullOrEmpty(code) && !code.Equals("template", StringComparison.OrdinalIgnoreCase))
                set.Add(code);
        }
        return set;
    });

    /// <summary>
    /// Selects which listed languages to download: always the active UI language (when non-English)
    /// plus any manifest language not embedded in the executable (so new remote languages appear in Settings).
    /// </summary>
    internal static List<string> SelectCodesToSync(
        IReadOnlyList<string> wanted,
        string currentLanguage,
        IReadOnlySet<string> embeddedCodes)
    {
        var selected = new List<string>(wanted.Count);
        foreach (var code in wanted)
        {
            if (code.Equals(currentLanguage, StringComparison.OrdinalIgnoreCase)
                || !embeddedCodes.Contains(code))
                selected.Add(code);
        }
        return selected;
    }

    /// <summary>
    /// The language just picked in Settings: gets its newest text before the restart that shows it. Does nothing for
    /// English and languages that aren't downloaded. Never throws; without a connection the built-in text is used.
    /// </summary>
    public static async Task FetchPickedAsync(HttpClient http, string code, IReadOnlyList<string>? codes, CancellationToken ct = default)
    {
        _picked = code;
        if (!Localization.IsLanguageCode(code) || codes?.Contains(code, StringComparer.OrdinalIgnoreCase) != true) return;
        bool entered = false;
        try
        {
            await _gate.WaitAsync(ct).ConfigureAwait(false);
            entered = true;
            var folder = Localization.DownloadedFolder;
            Directory.CreateDirectory(folder);
            await DownloadAsync(http, folder, code, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[LanguageUpdateService.FetchPickedAsync] {code}: {ex.Message}");
        }
        finally { if (entered) _gate.Release(); }
    }

    /// <summary>Downloads the listed languages that changed and deletes downloaded ones no longer listed or updated.
    /// Null list (field absent, older manifest) changes nothing.</summary>
    public static async Task SyncAsync(HttpClient http, IReadOnlyList<string>? codes, CancellationToken ct = default)
    {
        if (codes == null) return;
        if (!await _gate.WaitAsync(0, ct).ConfigureAwait(false)) return; // a sync is already running
        try
        {
            var wanted = codes.Where(c => !string.IsNullOrWhiteSpace(c)).Select(c => c.Trim())
                .Where(c => Localization.IsLanguageCode(c) && !c.Equals(Localization.English, StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase).Take(MaxLanguages).ToList();
            var folder = Localization.DownloadedFolder;
            Directory.CreateDirectory(folder);
            var toSync = SelectCodesToSync(wanted, Localization.Current, EmbeddedCodes.Value);
            if (_picked is { } picked && !toSync.Contains(picked, StringComparer.OrdinalIgnoreCase)
                && wanted.Contains(picked, StringComparer.OrdinalIgnoreCase)) toSync.Add(picked);
            RemoveOthers(folder, toSync);
            int updated = 0;
            using var sem = new SemaphoreSlim(MaxConcurrency, MaxConcurrency);
            var tasks = toSync.Select(async code =>
            {
                await sem.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    ct.ThrowIfCancellationRequested();
                    if (await DownloadAsync(http, folder, code, ct).ConfigureAwait(false))
                        Interlocked.Increment(ref updated);
                }
                finally { sem.Release(); }
            });
            await Task.WhenAll(tasks).ConfigureAwait(false);
            CrashReporter.Log($"[LanguageUpdateService.SyncAsync] {wanted.Count} listed, {toSync.Count} checked, {updated} updated");
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[LanguageUpdateService.SyncAsync] Folder error — {ex.Message}");
        }
        finally { _gate.Release(); }
    }

    internal static async Task<byte[]?> ReadBoundedBytesAsync(Stream stream, int maxBytes, CancellationToken ct)
    {
        using var ms = new MemoryStream();
        var buf = new byte[16 * 1024];
        int total = 0;
        while (true)
        {
            int read = await stream.ReadAsync(buf, ct).ConfigureAwait(false);
            if (read == 0) break;
            total += read;
            if (total > maxBytes) return null;
            ms.Write(buf, 0, read);
        }
        return ms.ToArray();
    }

    /// <summary>True when a new copy was saved.</summary>
    private static async Task<bool> DownloadAsync(HttpClient http, string folder, string code, CancellationToken ct)
    {
        var path = Path.Combine(folder, code + ".json");
        var etagPath = path + ".etag";
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(RequestTimeout);
            using var req = new HttpRequestMessage(HttpMethod.Get, BaseUrl + Uri.EscapeDataString(code) + ".json");
            req.Headers.AcceptEncoding.Add(new StringWithQualityHeaderValue("gzip"));
            if (File.Exists(path) && File.Exists(etagPath)
                && EntityTagHeaderValueTryParse(File.ReadAllText(etagPath).Trim()) is { } etag)
                req.Headers.IfNoneMatch.Add(etag);
            using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token).ConfigureAwait(false);
            if (resp.StatusCode == HttpStatusCode.NotModified) return false;
            if (!resp.IsSuccessStatusCode)
            {
                CrashReporter.Log($"[LanguageUpdateService.DownloadAsync] {code}.json: HTTP {(int)resp.StatusCode}");
                return false;
            }
            bool isGzip = resp.Content.Headers.ContentEncoding.Contains("gzip", StringComparer.OrdinalIgnoreCase);
            if (!isGzip && resp.Content.Headers.ContentLength is > MaxFileBytes)
            {
                CrashReporter.Log($"[LanguageUpdateService.DownloadAsync] {code}.json is too large; skipped");
                return false;
            }
            byte[]? bytes;
            await using (var raw = await resp.Content.ReadAsStreamAsync(timeoutCts.Token).ConfigureAwait(false))
            {
                if (isGzip)
                {
                    await using var gz = new GZipStream(raw, CompressionMode.Decompress);
                    bytes = await ReadBoundedBytesAsync(gz, MaxFileBytes, timeoutCts.Token).ConfigureAwait(false);
                }
                else
                {
                    bytes = await ReadBoundedBytesAsync(raw, MaxFileBytes, timeoutCts.Token).ConfigureAwait(false);
                }
            }
            if (bytes == null)
            {
                CrashReporter.Log($"[LanguageUpdateService.DownloadAsync] {code}.json exceeds max size; skipped");
                return false;
            }
            // Only a usable language file replaces the saved copy
            var file = Localization.Parse(Encoding.UTF8.GetString(bytes), "downloaded " + code + ".json");
            if (file == null || file.Name == null)
            {
                CrashReporter.Log($"[LanguageUpdateService.DownloadAsync] {code}.json isn't a usable language file; keeping the current copy");
                return false;
            }
            bool unchanged = File.Exists(path)
                && (await File.ReadAllBytesAsync(path, timeoutCts.Token).ConfigureAwait(false)).AsSpan().SequenceEqual(bytes);
            if (!unchanged)
                await FileHelper.WriteBytesAtomicAsync(path, bytes).ConfigureAwait(false);
            var newTag = resp.Headers.ETag?.ToString();
            if (newTag != null) File.WriteAllText(etagPath, newTag);
            else if (File.Exists(etagPath)) File.Delete(etagPath);
            if (!unchanged)
                CrashReporter.Log($"[LanguageUpdateService.DownloadAsync] {code}.json updated ({file.Strings.Count} strings, {bytes.Length / 1024} KB)");
            return !unchanged;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[LanguageUpdateService.DownloadAsync] {code}.json failed — {ex.Message}");
            return false;
        }
    }

    private static System.Net.Http.Headers.EntityTagHeaderValue? EntityTagHeaderValueTryParse(string text) =>
        System.Net.Http.Headers.EntityTagHeaderValue.TryParse(text, out var v) ? v : null;

    /// <summary>Deletes the downloaded copies that aren't kept up to date.</summary>
    internal static void RemoveOthers(string folder, IReadOnlyCollection<string> kept)
    {
        foreach (var f in Directory.EnumerateFiles(folder, "*.json"))
        {
            var code = Path.GetFileNameWithoutExtension(f);
            if (kept.Contains(code, StringComparer.OrdinalIgnoreCase)) continue;
            try
            {
                File.Delete(f);
                if (File.Exists(f + ".etag")) File.Delete(f + ".etag");
                CrashReporter.Log($"[LanguageUpdateService.RemoveOthers] Removed downloaded {code}.json (not in use, or no longer in the manifest)");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                CrashReporter.Log($"[LanguageUpdateService.RemoveOthers] Couldn't remove {code}.json — {ex.Message}");
            }
        }
    }
}
