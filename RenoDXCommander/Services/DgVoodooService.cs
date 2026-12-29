using System.Collections.Concurrent;
using System.IO.Compression;
using System.Text;
using Microsoft.Extensions.DependencyInjection;

namespace RenoDXCommander.Services;

/// <summary>
/// Shared package verification, legacy DX9/Luma compatibility and per-game graphics wrappers.
/// </summary>
public partial class DgVoodooService
{
    private const string D3D9Entry32 = "MS/x86/D3D9.dll";
    private const string D3D9Entry64 = "MS/x64/D3D9.dll";
    internal const string D3D9Dll = "d3d9.dll";
    internal const string ConfFile = "dgVoodoo.conf";
    internal const string ReleasesApiUrl = "https://api.github.com/repos/dege-diosg/dgVoodoo2/releases?per_page=15";

    private static string CacheDir => RhiPaths.Combine("dgvoodoo");
    private static readonly ConcurrentDictionary<string, Package> Discovered = new();
    private static readonly ConcurrentDictionary<string, bool> VerifiedD3D9 = new();
    private readonly HttpClient _http;
    private readonly IGitHubReleaseClient? _releases;
    private readonly ConcurrentDictionary<string, Package> _packages = new(DgPackages.ToDictionary(p => p.Version));

    public DgVoodooService(HttpClient http, IGitHubReleaseClient? releases = null)
    {
        _http = http;
        _releases = releases;
    }

    // Keep discovery for newer upstream stable releases. A manifest can
    // request a version, but cannot supply either the download URL or digest.
    private async Task DiscoverPackagesAsync()
    {
        if (_releases == null) return;
        var releases = await _releases.GetReleasesAsync(ReleasesApiUrl).ConfigureAwait(false);
        if (releases == null) return;
        foreach (var release in releases)
        {
            string version = release.Tag.TrimStart('v');
            if (release.Draft || release.Prerelease || !Version.TryParse(version, out var parsed)
                || parsed.Major != 2 || parsed.ToString() != version
                || (release.Tag != version && release.Tag != $"v{version}")) continue;
            var asset = release.AssetNamed($"dgVoodoo{version.Replace('.', '_')}.zip");
            if (asset?.Sha256 is not string sha) continue;
            var package = DgPackage(release.Tag, sha);
            if (asset.Url == package.Url && _packages.TryAdd(version, package))
                Discovered.TryAdd(version, package);
        }
    }

    public async Task<(string Version, string Url)?> ResolveVersionAsync(
        string? preferredVersion, Dictionary<string, string>? manifestFallback = null)
    {
        var versions = await ListAvailableVersionsAsync(manifestFallback).ConfigureAwait(false);
        string version = string.IsNullOrWhiteSpace(preferredVersion)
            ? versions.Keys.First() : preferredVersion.Trim().TrimStart('v', 'V');
        return versions.TryGetValue(version, out var url) ? (version, url) : null;
    }

    public async Task<Dictionary<string, string>> ListAvailableVersionsAsync(
        Dictionary<string, string>? manifestFallback = null)
    {
        await DiscoverPackagesAsync().ConfigureAwait(false);
        return _packages.Values.OrderByDescending(p => Version.Parse(p.Version))
            .ToDictionary(p => p.Version, p => p.Url, StringComparer.OrdinalIgnoreCase);
    }

    public async Task EnsureStagedAsync(string version, string url)
    {
        if (!_packages.ContainsKey(version)) await DiscoverPackagesAsync().ConfigureAwait(false);
        if (!_packages.TryGetValue(version, out var package) || package.Url != url)
            throw new InvalidOperationException("An official dgVoodoo2 release with SHA-256 is required.");
        Directory.CreateDirectory(CacheDir);
        var zipPath = GetCachedZipPath(version);
        if (File.Exists(zipPath))
        {
            if (Matches(zipPath, package.Digest)) return;
            CrashReporter.Log($"[DgVoodooService.EnsureStagedAsync] Cached zip for v{version} failed SHA-256 — deleting and re-downloading");
            File.Delete(zipPath);
        }

        byte[] bytes = await PackageBytesAsync(package, null, CancellationToken.None).ConfigureAwait(false);
        string tempPath = zipPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            WriteNew(tempPath, bytes);
            File.Move(tempPath, zipPath);
        }
        catch (IOException) when (Matches(zipPath, package.Digest))
        {
            // Another game finished staging this exact release first.
            return;
        }
        finally { File.Delete(tempPath); }

        CrashReporter.Log($"[DgVoodooService.EnsureStagedAsync] Verified dgVoodoo2 v{version} ({bytes.Length} bytes)");
        App.Services.GetRequiredService<IUpdateLogService>().Record(new Models.UpdateLogEntry
        {
            Timestamp = DateTime.UtcNow,
            Category = "dgVoodoo2",
            ComponentName = "dgVoodoo2",
            NewVersion = version,
            SizeBytes = bytes.Length,
        });
    }

    public bool IsCached(string version) =>
        _packages.TryGetValue(version, out var package) && Matches(GetCachedZipPath(version), package.Digest);

    private static byte[] CachedRuntime(Package package, bool x64)
    {
        using var source = File.OpenRead(GetCachedZipPath(package.Version));
        if (source.Length > PackageLimit) throw new InvalidDataException("Invalid dgVoodoo2 package size.");
        var bytes = new byte[checked((int)source.Length)];
        source.ReadExactly(bytes);
        Verify(bytes, package.Digest, package.Version);
        using var zip = new ZipArchive(new MemoryStream(bytes, writable: false), ZipArchiveMode.Read);
        var runtime = ExtractRuntime(zip, x64 ? D3D9Entry64 : D3D9Entry32, x64);
        VerifiedD3D9.TryAdd(Digest(runtime), true);
        return runtime;
    }

    private static bool KnownD3D9(string path)
    {
        if (!IsDgVoodooDll(path)) return false;
        using var file = File.OpenRead(path);
        bool x64 = Is64BitImage(file, dll: true);
        file.Position = 0;
        string hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(file));
        if (hash == DgFiles[x64 ? D3D9Entry64 : D3D9Entry32] || VerifiedD3D9.ContainsKey(hash)) return true;
        foreach (var package in DgPackages.Concat(Discovered.Values))
        {
            if (package.Version == CurrentDg || !Matches(GetCachedZipPath(package.Version), package.Digest)) continue;
            if (hash == Digest(CachedRuntime(package, x64))) return true;
        }
        return false;
    }

    private static bool IsRhiManagedConf(string confPath)
    {
        try
        {
            if (!File.Exists(confPath)) return false;
            var info = new FileInfo(confPath);
            if ((info.Attributes & FileAttributes.ReparsePoint) != 0 || info.Length == 0 || info.Length > 65536)
                return false;
            using var reader = new StreamReader(confPath, Encoding.UTF8);
            var firstLine = reader.ReadLine();
            return firstLine != null
                && firstLine.Contains("dgVoodoo2 configuration", StringComparison.OrdinalIgnoreCase)
                && firstLine.Contains("managed by RHI", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[DgVoodooService.IsRhiManagedConf] Couldn't read '{confPath}' — {ex.Message}");
            return false;
        }
    }

    // Historical Luma, Feeder and standalone installs write RHI's managed dgVoodoo.conf
    // header alongside a real dgVoodoo2 d3d9.dll (or d3d9.dll.original if d3d9.dll was quarantined).
    // Preserves recognition when the user edited dgVoodoo.conf, cleared the zip cache,
    // installed an older version (e.g. 2.87.3), or had d3d9.dll.original removed by ReShade.
    private static bool LegacyD3D9Owned(string directory)
    {
        if (HasLegacyInstall(directory) || CustomDllService.IsCustomDllFile(directory, D3D9Dll)) return false;
        string conf = GameFile(directory, ConfFile);
        if (!IsRhiManagedConf(conf)) return false;
        string dll = GameFile(directory, D3D9Dll);
        if (File.Exists(dll)) return IsDgVoodooDll(dll);
        return File.Exists(GameFile(directory, D3D9Dll + ".original"));
    }

    public bool IsDeployed(string installPath) => OwnsD3D9(installPath);

    internal static bool OwnsD3D9(string installPath)
    {
        if (string.IsNullOrWhiteSpace(installPath) || !Directory.Exists(installPath)) return false;
        try { return LegacyD3D9Owned(GameFolder(installPath)); }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DgVoodooService.IsDeployed] Cannot establish ownership: {ex.Message}");
            return false;
        }
    }

    // Existing callers own the ReShade tracking record. They first arrange a
    // separate copy when the .original slot is occupied, then copy it to DXGI.
    public List<string> DeployToGame(string installPath, string version, bool is64Bit = false)
    {
        var gate = LegacyFolderLock(installPath);
        if (!gate.Wait(0)) return [];
        try
        {
            string directory = GameFolder(installPath);
            RequireNoBridge(directory);
            if (!_packages.TryGetValue(version, out var package) || HasLegacyInstall(directory)
                || DxvkService.HasInstallInFolder(directory) || CustomDllService.IsCustomDllFile(directory, D3D9Dll))
                throw new InvalidOperationException("Unverified version or conflicting graphics wrapper.");
            string dll = GameFile(directory, D3D9Dll);
            string backup = GameFile(directory, D3D9Dll + ".original");
            string conf = GameFile(directory, ConfFile);
            bool installed = LegacyD3D9Owned(directory);
            bool hasDll = File.Exists(dll);
            if (!installed && (File.Exists(conf) || File.Exists(backup)
                || (hasDll && !AuxInstallService.IsReShadeFileStrict(dll)
                    && (IsDgVoodooDll(dll) || AuxInstallService.IsLegacyProxy(directory, D3D9Dll)))))
                throw new InvalidOperationException("An unmanaged file already occupies the D3D9 slot.");

            byte[] runtime = CachedRuntime(package, is64Bit);
            string scratch = Directory.CreateDirectory(Scratch(directory)).FullName;
            string staged = Path.Combine(scratch, D3D9Dll);
            string previous = Path.Combine(scratch, D3D9Dll + ".old");
            string config = Path.Combine(scratch, ConfFile);
            bool moved = false, sentinel = false, published = false, committed = false;
            try
            {
                WriteNew(staged, runtime);
                if (!installed) WriteNew(config, Encoding.UTF8.GetBytes(BuildConf()));
                if (hasDll)
                {
                    if (!installed && !File.Exists(backup)) previous = backup;
                    File.Move(dll, previous);
                    moved = true;
                }
                if (!installed && !File.Exists(backup))
                {
                    WriteNew(backup, []);
                    sentinel = true;
                }
                File.Move(staged, dll);
                published = true;
                if (!installed) File.Move(config, conf);
                committed = true;
            }
            catch
            {
                if (published)
                {
                    RequireBytes(dll, Digest(runtime));
                    File.Move(dll, staged);
                }
                if (moved) File.Move(previous, dll);
                if (sentinel && new FileInfo(backup).Length == 0) File.Delete(backup);
                throw;
            }
            finally
            {
                // Never remove a backup retained by a failed rollback.
                try
                {
                    File.Delete(staged);
                    File.Delete(config);
                    if (committed && previous != backup && File.Exists(previous) && File.Exists(dll)
                        && Matches(dll, Digest(runtime))) File.Delete(previous);
                    Directory.Delete(scratch);
                }
                catch (Exception ex) { CrashReporter.Log($"[DgVoodooService.DeployToGame] Retained '{scratch}': {ex.Message}"); }
            }
            return [D3D9Dll, ConfFile];
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DgVoodooService.DeployToGame] Deployment refused: {ex.Message}");
            return [];
        }
        finally { gate.Release(); }
    }

    public void RemoveFromGame(string installPath)
    {
        if (string.IsNullOrWhiteSpace(installPath) || !Directory.Exists(installPath)) return;
        var gate = LegacyFolderLock(installPath);
        if (!gate.Wait(0)) return;
        try
        {
            string directory = GameFolder(installPath);
            if (!LegacyD3D9Owned(directory)) return;
            RequireNoBridge(directory);
            string dll = GameFile(directory, D3D9Dll);
            string backup = GameFile(directory, D3D9Dll + ".original");
            string conf = GameFile(directory, ConfFile);
            if (File.Exists(dll)) File.Delete(dll);
            if (File.Exists(backup))
            {
                if (new FileInfo(backup).Length == 0) File.Delete(backup);
                else File.Move(backup, dll);
            }
            File.Delete(conf);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DgVoodooService.RemoveFromGame] Removal stopped: {ex.Message}");
        }
        finally { gate.Release(); }
    }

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
