using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.Services;

/// <summary>Reassembles the exact game payload of one NR Nexus release. Runtime objects
/// are immutable by content, independent of the currently staged Nexus version.</summary>
internal sealed partial class NrNexusPackage(HttpClient http, string data, Action<string> log,
    IDlssStreamlineService? dlss = null)
{
    internal sealed record Asset(string Name, long Bytes, string Sha256);
    internal sealed record Source(string Version, string Variant, string Url);
    internal sealed record Row(string Path, string Destination, long Bytes, string Sha256, string? Source, string? Entry);
    internal sealed record Index(int Schema, string Version, Asset Full, Asset Core, Dictionary<string, Source> Sources, Row[] Files);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const string Fx = "reshade-shaders/Shaders/NR Nexus.fx";
    private const string ReceiptName = "rhi-payload.json";
    internal sealed record PayloadFile(string Path, long Bytes, string Sha256);
    // Older receipts remain valid for native installs. A separate Bridge asset must
    // additionally match the complete pair of archives in the dependency index.
    internal sealed record PayloadReceipt(string Version, PayloadFile[] Files, Asset? Full = null, Asset? Core = null);

    // Older releases have no upstream dependency index. Record the exact extracted
    // payload once, from the verified full ZIP, so their later installs are checked too.
    private static PayloadFile Describe(string dir, string path)
    {
        var info = new FileInfo(path);
        using var stream = info.OpenRead();
        return new(Path.GetRelativePath(dir, path).Replace('\\', '/'),
            info.Length, Convert.ToHexString(SHA256.HashData(stream)));
    }

    private static void SaveReceipt(string dir, string version, Index? index)
    {
        var files = index != null
            ? index.Files.Select(f => new PayloadFile(f.Destination, f.Bytes, f.Sha256)).ToArray()
            : Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)
                .Select(path => Describe(dir, path)).ToArray();
        File.WriteAllText(Path.Combine(dir, ReceiptName),
            JsonSerializer.Serialize(new PayloadReceipt(version, files, index?.Full, index?.Core), Json));
    }

    internal static PayloadReceipt ReadVerifiedReceipt(string dir, string? expectedVersion)
    {
        var receipt = JsonSerializer.Deserialize<PayloadReceipt>(
            File.ReadAllText(Path.Combine(dir, ReceiptName)), Json)
            ?? throw new InvalidDataException("Missing NR Nexus staging receipt.");
        var version = File.ReadAllText(Path.Combine(dir, "version.txt")).Trim();
        if (string.IsNullOrWhiteSpace(version) || !Same(receipt.Version, version) ||
            (expectedVersion != null && !Same(receipt.Version, expectedVersion)) ||
            receipt.Files is not { Length: > 0 })
            throw new InvalidDataException("Incorrect NR Nexus staging version.");
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in receipt.Files)
        {
            if (file == null || !SafeRelative(file.Path) || !IsPayload(file.Path) || !paths.Add(file.Path) ||
                file.Bytes < 0 || !IsDigest(file.Sha256) || !Matches(Inside(dir, file.Path), file.Bytes, file.Sha256))
                throw new InvalidDataException("Incomplete or damaged NR Nexus staged payload.");
        }
        if (!paths.Contains(NrNexusService.Addon64) ||
            !paths.Any(path => path.StartsWith("NR-Nexus/", StringComparison.Ordinal)))
            throw new InvalidDataException("Incomplete NR Nexus staged payload.");
        return receipt;
    }
    private string Cache => Path.Combine(data, "nr-nexus-runtime-cache");
    private string ObjectPath(Row f) => Path.Combine(Cache, f.Sha256.ToUpperInvariant());
    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    private static bool IsDigest(string? s) => s is { Length: 64 } && s.All(Uri.IsHexDigit);
    private static bool SafeRelative(string p) => !string.IsNullOrEmpty(p) &&
        !p.Contains('\\') && p.Split('/').All(s => s is not ("" or "." or "..") && s.IndexOfAny(Path.GetInvalidFileNameChars()) < 0);
    private static string Inside(string dir, string rel) => FileHelper.SafeCombine(dir, rel)
        ?? throw new InvalidDataException($"Invalid package path: {rel}");
    private static bool Agrees(Asset expected, GitHubAsset? asset) => asset != null &&
        Same(asset.Name, expected.Name) && (asset.Size < 0 || asset.Size == expected.Bytes) &&
        (asset.Sha256 == null || Same(asset.Sha256, expected.Sha256));
    private static bool IsPayload(string p) => p == NrNexusService.Addon64 || p == Fx || p.StartsWith("NR-Nexus/", StringComparison.Ordinal);
    private static bool IsNotice(string p) => p.StartsWith("licenses/", StringComparison.Ordinal);

    internal static void CheckIndex(Index index, NrNexusService.Release r)
    {
        if (index.Schema != 1 || index.Version != r.Version || index.Full is null || index.Core is null ||
            index.Core.Name != $"RHI-Nexus-v{r.Version}-core.zip" ||
            !Agrees(index.Full, r.FullAsset) || !Agrees(index.Core, r.CoreAsset) || !IsDigest(index.Full.Sha256) || !IsDigest(index.Core.Sha256) ||
            index.Full.Bytes <= 0 || index.Core.Bytes <= 0 || index.Sources is null || index.Files is not { Length: > 0 })
            throw new InvalidDataException("Incompatible Nexus dependency manifest.");
        var destinations = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in index.Files)
        {
            if (f is null || !SafeRelative(f.Path) || (!IsPayload(f.Path) && !IsNotice(f.Path)) ||
                f.Destination != (IsNotice(f.Path) ? $"NR-Nexus/{f.Path}" : f.Path) || !destinations.Add(f.Destination)
                || f.Bytes <= 0 || !IsDigest(f.Sha256) || (f.Source != null && (!index.Sources.TryGetValue(f.Source, out var source) || string.IsNullOrWhiteSpace(source?.Version) || !SafeRelative(f.Entry ?? ""))))
                throw new InvalidDataException("Invalid Nexus package file or destination.");
        }
        if (!destinations.Contains(NrNexusService.Addon64) || !destinations.Contains("NR-Nexus/nexus-temporal.dll") || !destinations.Contains(Fx))
            throw new InvalidDataException("Incomplete Nexus payload.");
    }

    private static bool Matches(string path, long bytes, string hash)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Length != bytes) return false;
        using var s = info.OpenRead();
        return Same(Convert.ToHexString(SHA256.HashData(s)), hash);
    }

    private async Task Download(string url, string path, long? bytes, string? digest, string name,
        IProgress<(string message, double percent)>? progress)
    {
        progress?.Report((L("Downloading {0}...", name), -1));
        using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        long? total = bytes is > 0 ? bytes : response.Content.Headers.ContentLength;
        long received = 0;
        var timer = Stopwatch.StartNew();
        void Report()
        {
            if (progress == null) return;
            progress.Report(total is > 0
                ? (L("Downloading {0}... {1} KB / {2} KB", name, received / 1024, total.Value / 1024),
                    Math.Clamp((double)received / total.Value * 100, 0, 100))
                : (L("Downloading {0}... {1} KB", name, received / 1024), -1));
            timer.Restart();
        }

        Report();
        await using (var output = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 128 * 1024, true))
        await using (var input = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
        {
            var buffer = new byte[128 * 1024];
            int read;
            while ((read = await input.ReadAsync(buffer).ConfigureAwait(false)) > 0)
            {
                await output.WriteAsync(buffer.AsMemory(0, read)).ConfigureAwait(false);
                received += read;
                if (progress != null && timer.ElapsedMilliseconds >= 200) Report();
            }
        }
        Report();
        progress?.Report((L("Checking {0}...", name), -1));
        if ((bytes is >= 0 && new FileInfo(path).Length != bytes) ||
            (digest != null && !Matches(path, new FileInfo(path).Length, digest)))
            throw new InvalidDataException("Downloaded Nexus asset failed verification.");
    }

    private IEnumerable<string> LocalFiles(Row f, string staging)
    {
        var rel = f.Destination.Replace('/', Path.DirectorySeparatorChar);
        yield return Inside(staging, rel);
        yield return Inside(Path.Combine(data, "nr-nexus"), rel);
        var versions = Path.Combine(data, "nr-nexus-versions");
        if (Directory.Exists(versions))
            foreach (var ver in Directory.EnumerateDirectories(versions)) yield return Inside(ver, rel);
        var name = Path.GetFileName(rel);
        if (f.Source == "intel") { yield return Path.Combine(data, "rtx40mfg", "xess", name); yield break; }
        string? folder = f.Source switch { "dlssnr" => "DLSS-NR", "dlss" => "DLSS", "streamline" when Same(name, "nvngx_dlssg.dll") => "DLSS-G", "streamline" => "Streamline", _ => null };
        if (folder != null && Directory.Exists(Path.Combine(data, folder)))
            foreach (var ver in Directory.EnumerateDirectories(Path.Combine(data, folder))) yield return Path.Combine(ver, name);
    }

    private void ImportVerified(string path, Row row)
    {
        Directory.CreateDirectory(Cache);
        var dest = ObjectPath(row);
        var tmp = dest + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.Copy(path, tmp);
            if (!Matches(tmp, row.Bytes, row.Sha256)) throw new InvalidDataException($"Nexus dependency changed: {row.Path}");
            File.Move(tmp, dest, true);
        }
        finally { File.Delete(tmp); }
    }

    private bool FindLocal(Row f, string staging)
    {
        if (Matches(ObjectPath(f), f.Bytes, f.Sha256)) return true;
        foreach (var candidate in LocalFiles(f, staging).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Matches(candidate, f.Bytes, f.Sha256)) continue;
            ImportVerified(candidate, f);
            return true;
        }
        return false;
    }

    private async Task<bool> Obtain(Row row, Source src, string scratch, IProgress<(string message, double percent)>? progress)
    {
        string? file = null;
        progress?.Report((L("Checking {0}...", Path.GetFileName(row.Path)), -1));
        if (row.Source == "intel" || row.Source == "dlss")
        {
            // These two locks point to individual upstream files; no need to fetch
            // an SDK or Intel's unrelated XeSS super-resolution DLL for XeFG.
            var vendor = row.Source == "intel" ? "intel/xess" : "NVIDIA/DLSS";
            if (src.Variant is not { Length: 40 } || !src.Variant.All(Uri.IsHexDigit) ||
                !Same(src.Url, $"https://raw.githubusercontent.com/{vendor}/{src.Variant}/")) return false;
            file = Path.Combine(scratch, "vendor-download");
            await Download(src.Url + row.Entry, file, row.Bytes, row.Sha256, Path.GetFileName(row.Path), progress).ConfigureAwait(false);
        }
        else if (dlss != null && row.Source == "dlssnr")
        {
            string? version = dlss.DlssnrVersions.FirstOrDefault(v => v.StartsWith((src.Version.EndsWith(".0", StringComparison.Ordinal) ? src.Version[..^2] : src.Version) + " ", StringComparison.OrdinalIgnoreCase) &&
                v.Replace('-', '/').Contains("20/30/40/50", StringComparison.Ordinal));
            if (version != null) file = await dlss.EnsureSpecificDlssnrCachedAsync(version).ConfigureAwait(false);
        }
        else if (dlss != null && row.Source == "streamline")
        {
            string? version = dlss.StreamlineVersions.FirstOrDefault(v => Same(v, src.Version) || v.StartsWith(src.Version + ".", StringComparison.OrdinalIgnoreCase));
            if (version != null && await dlss.EnsureSpecificStreamlineCachedAsync(version).ConfigureAwait(false) is { } dir)
                file = Path.Combine(dir, Path.GetFileName(row.Path));
        }
        if (file == null || !Matches(file, row.Bytes, row.Sha256)) return false;
        ImportVerified(file, row);
        return true;
    }

    private void Extract(string archive, string output, Index? index, bool core)
    {
        using var zip = ZipFile.OpenRead(archive);
        if (index == null)
        {
            foreach (var item in zip.Entries)
            {
                var p = item.FullName.Replace('\\', '/');
                if (item.Name.Length == 0 || !IsPayload(p) || !SafeRelative(p)) continue;
                var dest = Inside(output, p);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                item.ExtractToFile(dest);
            }
        }
        else foreach (var f in index.Files)
        {
            var dest = Inside(output, f.Destination);
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            if (core && f.Source != null) File.Copy(ObjectPath(f), dest);
            else (zip.GetEntry(f.Path) ?? throw new InvalidDataException("Missing " + f.Path)).ExtractToFile(dest);
            if (!Matches(dest, f.Bytes, f.Sha256)) throw new InvalidDataException("Invalid " + f.Path);
            if (!core && f.Source != null && !Matches(ObjectPath(f), f.Bytes, f.Sha256)) ImportVerified(dest, f);
        }
        if (!File.Exists(Path.Combine(output, NrNexusService.Addon64)) ||
            !Directory.Exists(Path.Combine(output, NrNexusService.CompanionFolder)) ||
            (index != null && !File.Exists(Path.Combine(output, "NR-Nexus", NrNexusService.CompanionDll))))
            throw new InvalidDataException("Nexus ZIP missing add-on or Temporal.");
    }

    internal async Task Stage(NrNexusService.Release r, string target,
        IProgress<(string message, double percent)>? progress = null)
    {
        string work = Path.Combine(data, "nr-nexus-stage-" + Guid.NewGuid().ToString("N"));
        string output = Path.Combine(work, "payload"), archive = Path.Combine(work, "asset.zip");
        Directory.CreateDirectory(output);
        bool usingCore = false;
        string? backup = null;
        bool promoted = false;
        try
        {
            Index? index = null;
            if (r.ManifestAsset != null && r.CoreAsset != null)
            {
                try
                {
                    var indexPath = Path.Combine(work, "index.json");
                    await Download(r.ManifestAsset.Url, indexPath, r.ManifestAsset.Size, r.ManifestAsset.Sha256, r.ManifestAsset.Name, progress).ConfigureAwait(false);
                    var parsed = JsonSerializer.Deserialize<Index>(await File.ReadAllTextAsync(indexPath).ConfigureAwait(false), Json)
                        ?? throw new InvalidDataException("Empty Nexus manifest.");
                    CheckIndex(parsed, r);
                    index = parsed;
                    progress?.Report((L("Checking {0}...", "NR Nexus"), -1));
                    var missing = index.Files.Where(f => f.Source != null && !FindLocal(f, target)).ToArray();
                    // Neither the Maxine payload nor the private NGX DLL is supplied by
                    // RHI's Streamline bundle. Pick the full ZIP before downloading anything else.
                    if (!missing.Any(f => f.Source == "maxine" ||
                        (f.Source == "streamline" && Same(Path.GetFileName(f.Path), "nvngx_dlssg.dll"))))
                    {
                        bool ready = true;
                        foreach (var f in missing)
                            if (!await Obtain(f, index.Sources[f.Source!], work, progress).ConfigureAwait(false)) { ready = false; break; }
                        if (ready)
                        {
                            await Download(r.CoreAsset.Url, archive, index.Core.Bytes, index.Core.Sha256, r.CoreAsset.Name, progress).ConfigureAwait(false);
                            progress?.Report((L("Extracting {0}...", r.CoreAsset.Name), -1));
                            Extract(archive, output, index, true);
                            usingCore = true;
                        }
                    }
                }
                catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException or JsonException or ArgumentException or TaskCanceledException)
                {
                    log($"[NR Nexus] Core unavailable; using full package: {ex.Message}");
                    Directory.Delete(output, true);
                    Directory.CreateDirectory(output);
                }
            }
            if (!usingCore)
            {
                var name = r.FullAsset?.Name ?? "NR Nexus";
                await Download(r.ZipUrl!, archive, index?.Full.Bytes ?? r.FullAsset?.Size, index?.Full.Sha256 ?? r.FullAsset?.Sha256, name, progress).ConfigureAwait(false);
                progress?.Report((L("Extracting {0}...", name), -1));
                Extract(archive, output, index, false);
            }
            progress?.Report((L("Checking {0}...", "NR Nexus"), -1));
            SaveReceipt(output, r.Version, index);
            File.WriteAllText(Path.Combine(output, "version.txt"), r.Version);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            if (Directory.Exists(target)) { backup = Path.Combine(work, "previous"); Directory.Move(target, backup); }
            try { Directory.Move(output, target); promoted = true; }
            catch { if (backup != null) Directory.Move(backup, target); throw; }
            log($"[NR Nexus] Staged {r.Version} via {(usingCore ? "Core and cache" : "full ZIP")}.");
        }
        finally
        {
            // If rollback itself failed, never discard the last good staging.
            if (backup == null || !Directory.Exists(backup) || promoted)
                try { Directory.Delete(work, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { log(ex.Message); }
        }
    }
}
