// LanguageUpdateService.cs -- keeps language files up to date without a new RHI build.
// manifest.json "languages": ["de", "zh-CN"] lists the files to download from GitHub main
// (RenoDXCommander/Languages/<code>.json, raw.githubusercontent.com: no API request). Each is saved in
// %LocalAppData%\RHI\Languages\downloaded\ with its ETag, so an unchanged file costs a 304. Localization reads a
// downloaded file laid over the copy built into RHI.exe (a translator's drop-in file still wins over both).
// The UI language is chosen at startup, so a download is used from the next start.

using System.Net;
using System.Text;

namespace RenoDXCommander.Services;

public static class LanguageUpdateService
{
    private const string BaseUrl = "https://raw.githubusercontent.com/RankFTW/RHI/main/RenoDXCommander/Languages/";
    private const int MaxLanguages = 40;
    private const int MaxFileBytes = 8 * 1024 * 1024;
    private static readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>Downloads the listed languages that changed and deletes downloaded ones no longer listed.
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
            RemoveUnlisted(folder, wanted);
            int updated = 0;
            foreach (var code in wanted)
            {
                ct.ThrowIfCancellationRequested();
                if (await DownloadAsync(http, folder, code, ct).ConfigureAwait(false)) updated++;
            }
            CrashReporter.Log($"[LanguageUpdateService.SyncAsync] {wanted.Count} listed, {updated} updated");
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[LanguageUpdateService.SyncAsync] Folder error — {ex.Message}");
        }
        finally { _gate.Release(); }
    }

    /// <summary>True when a new copy was saved.</summary>
    private static async Task<bool> DownloadAsync(HttpClient http, string folder, string code, CancellationToken ct)
    {
        var path = Path.Combine(folder, code + ".json");
        var etagPath = path + ".etag";
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, BaseUrl + Uri.EscapeDataString(code) + ".json");
            if (File.Exists(path) && File.Exists(etagPath)
                && EntityTagHeaderValueTryParse(File.ReadAllText(etagPath).Trim()) is { } etag)
                req.Headers.IfNoneMatch.Add(etag);
            using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (resp.StatusCode == HttpStatusCode.NotModified) return false;
            if (!resp.IsSuccessStatusCode)
            {
                CrashReporter.Log($"[LanguageUpdateService.DownloadAsync] {code}.json: HTTP {(int)resp.StatusCode}");
                return false;
            }
            if (resp.Content.Headers.ContentLength is > MaxFileBytes)
            {
                CrashReporter.Log($"[LanguageUpdateService.DownloadAsync] {code}.json is too large; skipped");
                return false;
            }
            var bytes = await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            if (bytes.Length > MaxFileBytes) return false;
            // Only a usable language file replaces the saved copy
            var file = Localization.Parse(Encoding.UTF8.GetString(bytes), "downloaded " + code + ".json");
            if (file == null || file.Name == null)
            {
                CrashReporter.Log($"[LanguageUpdateService.DownloadAsync] {code}.json isn't a usable language file; keeping the current copy");
                return false;
            }
            await FileHelper.WriteBytesAtomicAsync(path, bytes).ConfigureAwait(false);
            var newTag = resp.Headers.ETag?.ToString();
            if (newTag != null) File.WriteAllText(etagPath, newTag);
            else if (File.Exists(etagPath)) File.Delete(etagPath);
            CrashReporter.Log($"[LanguageUpdateService.DownloadAsync] {code}.json updated ({file.Strings.Count} strings, {bytes.Length / 1024} KB)");
            return true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[LanguageUpdateService.DownloadAsync] {code}.json failed — {ex.Message}");
            return false;
        }
    }

    private static System.Net.Http.Headers.EntityTagHeaderValue? EntityTagHeaderValueTryParse(string text) =>
        System.Net.Http.Headers.EntityTagHeaderValue.TryParse(text, out var v) ? v : null;

    private static void RemoveUnlisted(string folder, IReadOnlyCollection<string> wanted)
    {
        foreach (var f in Directory.EnumerateFiles(folder, "*.json"))
        {
            var code = Path.GetFileNameWithoutExtension(f);
            if (wanted.Contains(code, StringComparer.OrdinalIgnoreCase)) continue;
            try
            {
                File.Delete(f);
                if (File.Exists(f + ".etag")) File.Delete(f + ".etag");
                CrashReporter.Log($"[LanguageUpdateService.RemoveUnlisted] Removed downloaded {code}.json (no longer in the manifest)");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                CrashReporter.Log($"[LanguageUpdateService.RemoveUnlisted] Couldn't remove {code}.json — {ex.Message}");
            }
        }
    }
}
