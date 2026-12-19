using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;

namespace RenoDXCommander.Services;

/// <summary>
/// Manages dgVoodoo2 deployment for Luma games that require a DX9→DX11 translation layer.
/// Downloads and caches the dgVoodoo2 zip, extracts only the needed files (MS/x86/D3D9.dll),
/// and writes a pre-configured dgVoodoo.conf. Uses the sentinel pattern for clean uninstall.
/// </summary>
public class DgVoodooService
{
    private const string D3D9Entry32 = "MS/x86/D3D9.dll";
    private const string D3D9Entry64 = "MS/x64/D3D9.dll";
    internal const string D3D9Dll     = "d3d9.dll";
    internal const string ConfFile    = "dgVoodoo.conf";

    internal const string ReleasesApiUrl = "https://api.github.com/repos/dege-diosg/dgVoodoo2/releases?per_page=15";

    private static readonly string CacheDir = RhiPaths.Combine("dgvoodoo");

    private readonly HttpClient _http;
    private readonly IGitHubReleaseClient? _releases;

    public DgVoodooService(HttpClient http, IGitHubReleaseClient? releases = null)
    {
        _http = http;
        _releases = releases;
    }

    /// <summary>
    /// Resolves a dgVoodoo2 (version, zipUrl) pair:
    /// 1. Manifest override for <paramref name="preferredVersion"/> if supplied.
    /// 2. Live GitHub releases from <c>dege-diosg/dgVoodoo2</c> via <see cref="IGitHubReleaseClient"/>
    ///    (matching <paramref name="preferredVersion"/> if specified, else the latest non-draft, non-prerelease).
    /// 3. Fallback to the first entry in <paramref name="manifestFallback"/> if GitHub is unreachable.
    /// </summary>
    public async Task<(string Version, string Url)?> ResolveVersionAsync(
        string? preferredVersion,
        Dictionary<string, string>? manifestFallback = null)
    {
        if (!string.IsNullOrEmpty(preferredVersion)
            && manifestFallback != null
            && manifestFallback.TryGetValue(preferredVersion, out var manifestPreferredUrl)
            && !string.IsNullOrWhiteSpace(manifestPreferredUrl))
        {
            return (preferredVersion, manifestPreferredUrl);
        }

        if (_releases != null)
        {
            var releases = await _releases.GetReleasesAsync(ReleasesApiUrl).ConfigureAwait(false);
            if (releases != null && releases.Count > 0)
            {
                static string CleanTag(string tag) => tag.Trim().TrimStart('v', 'V');
                static GitHubAsset? PickZip(GitHubRelease r) =>
                    r.FindAsset(GitHubReleaseClient.StartsAndEndsWith("dgVoodoo2_", ".zip"))
                    ?? r.FindAsset(a => a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));

                if (!string.IsNullOrEmpty(preferredVersion))
                {
                    var wanted = CleanTag(preferredVersion);
                    foreach (var r in releases)
                    {
                        if (r.Draft) continue;
                        if (CleanTag(r.Tag).Equals(wanted, StringComparison.OrdinalIgnoreCase))
                        {
                            var zip = PickZip(r);
                            if (zip != null) return (CleanTag(r.Tag), zip.Url);
                        }
                    }
                }

                foreach (var r in releases)
                {
                    if (r.Draft || r.Prerelease) continue;
                    var zip = PickZip(r);
                    if (zip != null && !string.IsNullOrWhiteSpace(r.Tag))
                        return (CleanTag(r.Tag), zip.Url);
                }
            }
        }

        if (manifestFallback != null && manifestFallback.Count > 0)
        {
            var first = manifestFallback.First();
            return (first.Key, first.Value);
        }

        return null;
    }

    /// <summary>
    /// Returns all available dgVoodoo2 versions (newest first) as <c>version → zipUrl</c>,
    /// combining live GitHub releases from <c>dege-diosg/dgVoodoo2</c> with any older
    /// <paramref name="manifestFallback"/> entries.
    /// </summary>
    public async Task<Dictionary<string, string>> ListAvailableVersionsAsync(
        Dictionary<string, string>? manifestFallback = null)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        if (_releases != null)
        {
            var releases = await _releases.GetReleasesAsync(ReleasesApiUrl).ConfigureAwait(false);
            if (releases != null && releases.Count > 0)
            {
                static string CleanTag(string tag) => tag.Trim().TrimStart('v', 'V');
                static GitHubAsset? PickZip(GitHubRelease r) =>
                    r.FindAsset(GitHubReleaseClient.StartsAndEndsWith("dgVoodoo2_", ".zip"))
                    ?? r.FindAsset(a => a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));

                foreach (var r in releases)
                {
                    if (r.Draft || r.Prerelease || string.IsNullOrWhiteSpace(r.Tag)) continue;
                    var zip = PickZip(r);
                    if (zip == null) continue;
                    var ver = CleanTag(r.Tag);
                    if (!string.IsNullOrEmpty(ver) && !result.ContainsKey(ver))
                        result[ver] = zip.Url;
                }
            }
        }

        if (manifestFallback != null)
        {
            foreach (var kv in manifestFallback)
            {
                if (!string.IsNullOrWhiteSpace(kv.Key) && !string.IsNullOrWhiteSpace(kv.Value) && !result.ContainsKey(kv.Key))
                    result[kv.Key] = kv.Value;
            }
        }

        return result;
    }

    // ── Staging ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Ensures the dgVoodoo2 zip for the given version is cached locally.
    /// No-op if already cached (HEAD Content-Length comparison).
    /// </summary>
    public async Task EnsureStagedAsync(string version, string url)
    {
        Directory.CreateDirectory(CacheDir);
        var zipPath = GetCachedZipPath(version);

        if (File.Exists(zipPath))
        {
            // Check if already cached via Content-Length comparison
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Head, url);
                using var resp = await _http.SendAsync(req).ConfigureAwait(false);
                if (resp.IsSuccessStatusCode)
                {
                    var remoteSize = resp.Content.Headers.ContentLength;
                    var localSize = new FileInfo(zipPath).Length;
                    if (remoteSize.HasValue && remoteSize.Value == localSize)
                    {
                        CrashReporter.Log($"[DgVoodooService.EnsureStagedAsync] Cache hit for v{version} ({localSize} bytes)");
                        return;
                    }
                }
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[DgVoodooService.EnsureStagedAsync] HEAD check failed — {ex.Message}, re-downloading");
            }
        }

        CrashReporter.Log($"[DgVoodooService.EnsureStagedAsync] Downloading dgVoodoo2 v{version} from {url}");
        var tempPath = zipPath + ".tmp";
        try
        {
            using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            var buf = new byte[1024 * 1024];
            using (var net = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
            using (var file = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None,
                bufferSize: 1024 * 1024, useAsync: true))
            {
                int read;
                while ((read = await net.ReadAsync(buf).ConfigureAwait(false)) > 0)
                    await file.WriteAsync(buf.AsMemory(0, read)).ConfigureAwait(false);
            }
            if (File.Exists(zipPath)) File.Delete(zipPath);
            File.Move(tempPath, zipPath);
            CrashReporter.Log($"[DgVoodooService.EnsureStagedAsync] Downloaded dgVoodoo2 v{version} ({new FileInfo(zipPath).Length} bytes)");
            App.Services.GetRequiredService<IUpdateLogService>().Record(new Models.UpdateLogEntry
            {
                Timestamp     = DateTime.UtcNow,
                Category      = "dgVoodoo2",
                ComponentName = "dgVoodoo2",
                NewVersion    = version,
                SizeBytes     = new FileInfo(zipPath).Length,
            });
        }
        catch (Exception ex)
        {
            if (File.Exists(tempPath)) try { File.Delete(tempPath); } catch (Exception) { /* best-effort temp cleanup; the download failure is logged and rethrown below */ }
            CrashReporter.Log($"[DgVoodooService.EnsureStagedAsync] Download failed — {ex.Message}");
            throw;
        }
    }

    /// <summary>
    /// Returns true if the dgVoodoo2 zip for the given version is cached.
    /// </summary>
    public bool IsCached(string version) => File.Exists(GetCachedZipPath(version));

    // ── Deploy ────────────────────────────────────────────────────────────────

    /// <summary>
    /// Deploys D3D9.dll (from MS/x86/) and dgVoodoo.conf to the game folder.
    /// Uses SentinelBackup on D3D9.dll so uninstall can restore any game-original.
    /// dgVoodoo.conf is always written by RHI and tracked for deletion on uninstall.
    /// Returns the list of relative paths deployed (for tracking in LumaInstalledRecord.InstalledFiles).
    /// </summary>
    public List<string> DeployToGame(string installPath, string version, bool is64Bit = false)
    {
        var deployed = new List<string>();
        var zipPath = GetCachedZipPath(version);
        if (!File.Exists(zipPath))
        {
            CrashReporter.Log($"[DgVoodooService.DeployToGame] Zip not cached for v{version} — skipping deploy");
            return deployed;
        }

        // ── Deploy D3D9.dll ──────────────────────────────────────────────────
        var d3d9Entry = is64Bit ? D3D9Entry64 : D3D9Entry32;
        var d3d9Dest = Path.Combine(installPath, D3D9Dll);
        try
        {
            using var zip = ZipFile.OpenRead(zipPath);
            var entry = zip.GetEntry(d3d9Entry)
                ?? zip.Entries.FirstOrDefault(e =>
                    e.FullName.Equals(d3d9Entry, StringComparison.OrdinalIgnoreCase));
            if (entry == null)
            {
                CrashReporter.Log($"[DgVoodooService.DeployToGame] {d3d9Entry} not found in zip");
                return deployed;
            }

            AuxInstallService.SentinelBackup(d3d9Dest);
            using (var src = entry.Open())
            using (var dst = new FileStream(d3d9Dest, FileMode.Create, FileAccess.Write, FileShare.None))
                src.CopyTo(dst);

            deployed.Add(D3D9Dll);
            CrashReporter.Log($"[DgVoodooService.DeployToGame] Deployed {D3D9Dll} ({(is64Bit ? "x64" : "x86")}) to '{installPath}'");
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DgVoodooService.DeployToGame] Failed to deploy {D3D9Dll} — {ex.Message}");
            return deployed;
        }

        // ── Write dgVoodoo.conf ──────────────────────────────────────────────
        var confDest = Path.Combine(installPath, ConfFile);
        try
        {
            File.WriteAllText(confDest, BuildConf());
            deployed.Add(ConfFile);
            CrashReporter.Log($"[DgVoodooService.DeployToGame] Wrote {ConfFile} to '{installPath}'");
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DgVoodooService.DeployToGame] Failed to write {ConfFile} — {ex.Message}");
        }

        return deployed;
    }

    // ── Remove ────────────────────────────────────────────────────────────────

    /// <summary>
    /// Removes D3D9.dll (via SentinelRestore) and dgVoodoo.conf from the game folder.
    /// Called when dgVoodoo2 files are NOT already tracked in LumaInstalledRecord.InstalledFiles
    /// (e.g. for games installed before this feature was added).
    /// </summary>
    public void RemoveFromGame(string installPath)
    {
        var d3d9Path = Path.Combine(installPath, D3D9Dll);
        bool confPresent = File.Exists(Path.Combine(installPath, ConfFile));
        bool isDgVoodoo = IsDgVoodooDll(d3d9Path);
        // Only dgVoodoo2's own D3D9.dll is removed (callers run this for any Feeder / Luma uninstall).
        // With D3D9.dll gone and dgVoodoo.conf still there, its .original / sentinel is dgVoodoo2's to restore.
        if (isDgVoodoo || (!File.Exists(d3d9Path) && confPresent && File.Exists(d3d9Path + ".original")))
        {
            try
            {
                if (File.Exists(d3d9Path)) File.Delete(d3d9Path);
                AuxInstallService.SentinelRestore(d3d9Path);
                CrashReporter.Log($"[DgVoodooService.RemoveFromGame] Removed/restored {D3D9Dll} in '{installPath}'");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Still in place (game running): leave the backup so a later removal can restore it
                CrashReporter.Log($"[DgVoodooService.RemoveFromGame] Failed to delete {D3D9Dll} — {ex.Message}; backup kept");
            }
        }
        else if (File.Exists(d3d9Path))
        {
            CrashReporter.Log($"[DgVoodooService.RemoveFromGame] {D3D9Dll} in '{installPath}' isn't dgVoodoo2 — left alone");
        }

        var confPath = Path.Combine(installPath, ConfFile);
        if (File.Exists(confPath))
        {
            try
            {
                File.Delete(confPath);
                CrashReporter.Log($"[DgVoodooService.RemoveFromGame] Deleted {ConfFile} in '{installPath}'");
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[DgVoodooService.RemoveFromGame] Failed to delete {ConfFile} — {ex.Message}");
            }
        }
    }

    /// <summary>
    /// Returns true if RHI has deployed dgVoodoo2 to this game folder.
    /// Checks for dgVoodoo.conf (always deployed by RHI alongside D3D9.dll)
    /// as the primary indicator — more reliable than the sentinel which can be
    /// removed by ReShade's foreign DLL restore step.
    /// </summary>
    public bool IsDeployed(string installPath)
        => !string.IsNullOrEmpty(installPath)
        && (File.Exists(Path.Combine(installPath, ConfFile))
            || IsDgVoodooDll(Path.Combine(installPath, D3D9Dll)));

    /// <summary>
    /// True when <paramref name="path"/> is a dgVoodoo2 DLL (ProductName "dgVoodoo" in its version info).
    /// A <c>d3d9.dll.original</c> alone proves nothing: ReShade, DXVK and others make one too.
    /// </summary>
    internal static bool IsDgVoodooDll(string path)
    {
        try
        {
            if (!File.Exists(path)) return false;
            var vi = System.Diagnostics.FileVersionInfo.GetVersionInfo(path);
            return (vi.ProductName?.Contains("dgVoodoo", StringComparison.OrdinalIgnoreCase) ?? false)
                || (vi.FileDescription?.Contains("dgVoodoo", StringComparison.OrdinalIgnoreCase) ?? false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[DgVoodooService.IsDgVoodooDll] Couldn't read '{path}' — {ex.Message}");
            return false;
        }
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static string GetCachedZipPath(string version)
        => Path.Combine(CacheDir, $"dgVoodoo2_{version}.zip");

    /// <summary>
    /// Builds the dgVoodoo.conf content with settings required for Luma/DLSS5-Feeder use:
    /// - DisableAndPassThru=false (ships as true — must override or dgVoodoo does nothing)
    /// - OutputAPI=d3d11_fl11_0 (translate to DX11)
    /// - VideoCard=geforce_9800_gt (fixes dynamic shadows in BL2/MoH/TW2)
    /// - VRAM=1024 (default 256MB causes VRAM crashes)
    /// - dgVoodooWatermark=false
    /// </summary>
    private static string BuildConf() => @"; dgVoodoo2 configuration — managed by RHI
; Do not edit manually. RHI will overwrite this file on Luma reinstall.

[General]
OutputAPI = d3d11_fl11_0

[DirectX]
DisableAndPassThru = false
VideoCard = geforce_9800_gt
VRAM = 1024
dgVoodooWatermark = false
";
}
