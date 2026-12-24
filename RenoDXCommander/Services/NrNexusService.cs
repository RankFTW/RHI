// NrNexusService.cs — NR Nexus (williamstosh/DLSS5-NR-Nexus): an all-in-one ReShade add-on
// bringing DLSS 5 Neural Rendering (RTX 20–50), DLSS SR / Optical-flow DLAA, and Multi-Frame
// Generation (NVIDIA VFG, XeSS-FG, DLSS-G, FSR FG) to 64-bit DX11/DX12/Vulkan games.
//
// Release zip layout (NR-Nexus-vX.Y.Z-<hash>-windows-x64.zip):
//   renodx-dlss5.addon64  → ReShade addon folder (ModInstallService.GetAddonDeployPath)
//   NR-Nexus/...          → companion runtime folder (nvngx_dlssnr.dll, nvngx_dlss.dll,
//                           nexus-temporal.dll, Streamline, XeSS-FG, FidelityFX, VFG models)
//   reshade-shaders/Shaders/NR Nexus.fx → 1.9 and newer: an empty technique that only marks where NR runs among the
//                           game's effects. Goes into the game through the shader sync (ShaderFilesFor)
//   dxgi.dll, Vulkan/     → SKIPPED (bundled ReShade and its Vulkan scripts; RHI manages ReShade itself)
//   licenses/, images/, *.html → SKIPPED (docs / guides)
//
// Versions: "Latest" is staged on demand in %LocalAppData%\RHI\nr-nexus\ and auto-updates;
// a pinned version is staged in nr-nexus-versions\{ver}\ and never changes.
// Nothing is downloaded at startup unless at least one game actually uses NR Nexus.

using System.IO.Compression;
using System.Net.Http;
using System.Text.Json;
using RenoDXCommander.Models;

namespace RenoDXCommander.Services;

public class NrNexusService
{
    private const string LatestApiUrl   = "https://api.github.com/repos/williamstosh/DLSS5-NR-Nexus/releases/latest";
    private const string ReleasesApiUrl = "https://api.github.com/repos/williamstosh/DLSS5-NR-Nexus/releases?per_page=15";
    private const string EffectRawUrl   = "https://raw.githubusercontent.com/williamstosh/DLSS5-NR-Nexus/v";
    public const string ReleasesPage    = "https://github.com/williamstosh/DLSS5-NR-Nexus";

    public const string Component       = "NrNexus";
    public const string Addon64         = "renodx-dlss5.addon64";
    public const string CompanionFolder = "NR-Nexus";
    public const string CompanionDll    = "nexus-temporal.dll";
    public const string NrDllName       = "nvngx_dlssnr.dll";
    private const string MarkerName     = "rhi-nr-nexus.txt";
    public const string EffectName      = "NR Nexus.fx";
    private static readonly string EffectRel = Path.Combine("reshade-shaders", "Shaders", EffectName);

    private readonly HttpClient _http;
    private readonly ICrashReporter _crashReporter;
    private readonly IGitHubReleaseClient _releaseClient;
    private readonly SemaphoreSlim _stagingLock = new(1, 1);

    private static readonly string RhiDir = RhiPaths.DataDir;
    public static readonly string StagingDir = Path.Combine(RhiDir, "nr-nexus");
    private static readonly string VersionsDir = Path.Combine(RhiDir, "nr-nexus-versions");
    private static readonly string ReleasesCacheFile = Path.Combine(RhiDir, "nr_nexus_releases.json");

    internal sealed record Release(string Version, string? ZipUrl);
    private List<Release> _releases = new();

    public NrNexusService(HttpClient http, ICrashReporter crashReporter, IGitHubReleaseClient releaseClient)
    {
        _http = http;
        _crashReporter = crashReporter;
        _releaseClient = releaseClient;
        LoadReleasesCache();
    }

    private static string? ReadVersion(string dir)
    {
        var f = Path.Combine(dir, "version.txt");
        try { return File.Exists(f) ? File.ReadAllText(f).Trim() : null; } catch (IOException) { return null; }
    }

    private static bool IsReady(string dir) =>
        File.Exists(Path.Combine(dir, Addon64))
        && Directory.Exists(Path.Combine(dir, CompanionFolder))
        && ReadVersion(dir) != null;

    private static string VersionDir(string version) => Path.Combine(VersionsDir, version);

    public string? StagedVersion => ReadVersion(StagingDir);
    public bool IsStagingReady => IsReady(StagingDir);
    public string? LatestVersion { get; private set; }
    public bool HasUpdate { get; private set; }

    /// <summary>Released versions, newest first (for the version picker).</summary>
    public IReadOnlyList<string> AvailableVersions => _releases.Select(r => r.Version).ToList();

    // ── Paths & detection ─────────────────────────────────────────────────────

    public static string AddonDir(string installPath) => ModInstallService.GetAddonDeployPath(installPath);

    /// <summary>
    /// True when NR Nexus is installed in this game's addon folder (both <c>renodx-dlss5.addon64</c>
    /// and the <c>NR-Nexus\</c> companion folder exist — distinguishes it from DLSS5 Tool).
    /// </summary>
    public static bool IsInstalledIn(string installPath) =>
        !string.IsNullOrEmpty(installPath)
        && File.Exists(Path.Combine(AddonDir(installPath), Addon64))
        && Directory.Exists(Path.Combine(AddonDir(installPath), CompanionFolder));

    /// <summary>True when RHI recorded an NR Nexus install in <c>rhi_install.txt</c>.</summary>
    public static bool IsRhiInstalled(string installPath) =>
        !string.IsNullOrEmpty(installPath) && RhiInstallManifest.GetComponentFiles(installPath, Component).Count > 0;

    /// <summary>The NR DLL NR Nexus loads: inside <c>NR-Nexus\nvngx_dlssnr.dll</c>.</summary>
    public static string NrDllPath(string installPath) => Path.Combine(AddonDir(installPath), CompanionFolder, NrDllName);

    private static string MarkerPath(string installPath) => Path.Combine(AddonDir(installPath), CompanionFolder, MarkerName);

    public static (string? Installed, string? Pinned) ReadMarker(string installPath)
    {
        string? installed = null, pinned = null;
        try
        {
            var path = MarkerPath(installPath);
            if (!File.Exists(path)) return (null, null);
            foreach (var line in File.ReadAllLines(path))
            {
                var i = line.IndexOf('=');
                if (i <= 0) continue;
                var key = line[..i].Trim();
                var val = line[(i + 1)..].Trim();
                if (key == "version") installed = val.Length > 0 ? val : null;
                else if (key == "pinned") pinned = val.Length > 0 ? val : null;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return (installed, pinned);
    }

    private static void WriteMarker(string installPath, string? version, string? pinned) =>
        File.WriteAllLines(MarkerPath(installPath), new[] { $"version={version}", $"pinned={pinned}" });

    // ── Releases cache & GitHub API ───────────────────────────────────────────

    private void LoadReleasesCache()
    {
        try
        {
            if (!File.Exists(ReleasesCacheFile)) return;
            var list = JsonSerializer.Deserialize<List<Release>>(File.ReadAllText(ReleasesCacheFile));
            if (list is { Count: > 0 })
            {
                _releases = list;
                LatestVersion = list[0].Version;
            }
        }
        catch (Exception ex) { _crashReporter.Log($"[NrNexusService.LoadReleasesCache] {ex.Message}"); }
    }

    private void SaveReleasesCache()
    {
        try
        {
            Directory.CreateDirectory(RhiDir);
            FileHelper.WriteAllTextAtomic(ReleasesCacheFile, JsonSerializer.Serialize(_releases), "NrNexusService.SaveReleasesCache");
        }
        catch (Exception ex) { _crashReporter.Log($"[NrNexusService.SaveReleasesCache] {ex.Message}"); }
    }

    private static string CleanTag(string tag) => tag.Trim().TrimStart('v', 'V');

    private static string? PickZipUrl(GitHubRelease r) =>
        r.FindAsset(a =>
            a.Name.StartsWith("NR-Nexus-", StringComparison.OrdinalIgnoreCase)
            && a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))?.Url;

    public async Task FetchAvailableVersionsAsync(bool forceRefresh = false)
    {
        try
        {
            if (!forceRefresh && _releases.Count > 0 && File.Exists(ReleasesCacheFile))
            {
                var age = DateTime.UtcNow - File.GetLastWriteTimeUtc(ReleasesCacheFile);
                if (age < TimeSpan.FromHours(1)) return;
            }

            var ghReleases = await _releaseClient.GetReleasesAsync(ReleasesApiUrl).ConfigureAwait(false);
            if (ghReleases == null || ghReleases.Count == 0) return;

            var parsed = new List<Release>();
            foreach (var r in ghReleases)
            {
                if (r.Draft || r.Prerelease || string.IsNullOrWhiteSpace(r.Tag)) continue;
                var zipUrl = PickZipUrl(r);
                if (string.IsNullOrEmpty(zipUrl)) continue;
                var ver = CleanTag(r.Tag);
                if (!string.IsNullOrEmpty(ver) && parsed.All(x => !x.Version.Equals(ver, StringComparison.OrdinalIgnoreCase)))
                    parsed.Add(new Release(ver, zipUrl));
            }
            if (parsed.Count > 0)
            {
                _releases = parsed;
                LatestVersion = parsed[0].Version;
                SaveReleasesCache();
            }
        }
        catch (Exception ex) { _crashReporter.Log($"[NrNexusService.FetchAvailableVersionsAsync] {ex.Message}"); }
    }

    public async Task CheckForUpdateAsync()
    {
        try
        {
            var latest = await _releaseClient.GetReleaseAsync(LatestApiUrl).ConfigureAwait(false);
            if (latest == null || string.IsNullOrWhiteSpace(latest.Tag)) return;
            LatestVersion = CleanTag(latest.Tag);
            var staged = StagedVersion;
            HasUpdate = staged == null || !staged.Equals(LatestVersion, StringComparison.OrdinalIgnoreCase);
            if (_releases.Count == 0 || !_releases[0].Version.Equals(LatestVersion, StringComparison.OrdinalIgnoreCase))
                await FetchAvailableVersionsAsync(forceRefresh: true).ConfigureAwait(false);
        }
        catch (Exception ex) { _crashReporter.Log($"[NrNexusService.CheckForUpdateAsync] {ex.Message}"); }
    }

    // ── Staging (on demand) ───────────────────────────────────────────────────

    public async Task<(string? SourceDir, string? Pinned)> EnsureSourceAsync(string? wantedVersion)
    {
        if (string.IsNullOrEmpty(wantedVersion))
        {
            await EnsureStagingAsync().ConfigureAwait(false);
            return IsStagingReady ? (StagingDir, null) : (null, null);
        }

        var vDir = VersionDir(wantedVersion);
        if (IsReady(vDir)) return (vDir, wantedVersion);

        await FetchAvailableVersionsAsync(forceRefresh: _releases.Count == 0).ConfigureAwait(false);
        var rel = _releases.FirstOrDefault(r => r.Version.Equals(wantedVersion, StringComparison.OrdinalIgnoreCase));
        if (rel == null || string.IsNullOrEmpty(rel.ZipUrl))
        {
            _crashReporter.Log($"[NrNexusService.EnsureSourceAsync] Version '{wantedVersion}' not found in releases");
            return (null, null);
        }

        await _stagingLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (IsReady(vDir)) return (vDir, wantedVersion);
            bool ok = await DownloadAndExtractAsync(rel.Version, rel.ZipUrl, vDir).ConfigureAwait(false);
            return ok ? (vDir, wantedVersion) : (null, null);
        }
        finally { _stagingLock.Release(); }
    }

    public async Task EnsureStagingAsync()
    {
        await _stagingLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (IsStagingReady && !HasUpdate) return;

            string? ver = LatestVersion;
            string? url = _releases.FirstOrDefault(r => r.Version.Equals(ver, StringComparison.OrdinalIgnoreCase))?.ZipUrl;

            if (string.IsNullOrEmpty(url))
            {
                var latest = await _releaseClient.GetReleaseAsync(LatestApiUrl).ConfigureAwait(false);
                if (latest == null || string.IsNullOrWhiteSpace(latest.Tag)) return;
                ver = CleanTag(latest.Tag);
                url = PickZipUrl(latest);
                LatestVersion = ver;
            }
            if (string.IsNullOrEmpty(ver) || string.IsNullOrEmpty(url)) return;

            if (IsReady(StagingDir) && string.Equals(ReadVersion(StagingDir), ver, StringComparison.OrdinalIgnoreCase))
            {
                HasUpdate = false;
                return;
            }

            if (await DownloadAndExtractAsync(ver, url, StagingDir).ConfigureAwait(false))
                HasUpdate = false;
        }
        finally { _stagingLock.Release(); }
    }

    private async Task<bool> DownloadAndExtractAsync(string version, string url, string targetDir)
    {
        var tmpZip = Path.Combine(RhiDir, $"nr-nexus-{version}.tmp.zip");
        var tmpExtract = targetDir + ".staging";
        try
        {
            Directory.CreateDirectory(RhiDir);
            _crashReporter.Log($"[NrNexusService] Downloading NR Nexus v{version} from {url}");
            using (var resp = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false))
            {
                resp.EnsureSuccessStatusCode();
                await using var net = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false);
                await using var fs = new FileStream(tmpZip, FileMode.Create, FileAccess.Write, FileShare.None, 256 * 1024, useAsync: true);
                await net.CopyToAsync(fs).ConfigureAwait(false);
            }

            if (Directory.Exists(tmpExtract)) Directory.Delete(tmpExtract, recursive: true);
            Directory.CreateDirectory(tmpExtract);

            int extractedCount = 0;
            using (var zip = ZipFile.OpenRead(tmpZip))
            {
                foreach (var entry in zip.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name)) continue; // directory entry
                    var norm = entry.FullName.Replace('/', '\\').TrimStart('\\');

                    // Keep renodx-dlss5.addon64 at root AND every runtime file inside NR-Nexus\
                    // and the ordering effect. Skip bundled ReShade dxgi.dll, Vulkan scripts, licenses/ and guides.
                    bool isAddon = norm.Equals(Addon64, StringComparison.OrdinalIgnoreCase);
                    bool isCompanion = norm.StartsWith(CompanionFolder + @"\", StringComparison.OrdinalIgnoreCase);
                    bool isEffect = norm.Equals(EffectRel, StringComparison.OrdinalIgnoreCase);
                    if (!isAddon && !isCompanion && !isEffect) continue;

                    var dst = FileHelper.SafeCombine(tmpExtract, norm);
                    if (dst == null) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                    entry.ExtractToFile(dst, overwrite: true);
                    extractedCount++;
                }
            }

            if (!File.Exists(Path.Combine(tmpExtract, Addon64))
                || !Directory.Exists(Path.Combine(tmpExtract, CompanionFolder)))
            {
                _crashReporter.Log($"[NrNexusService] Archive v{version} missing expected {Addon64} or {CompanionFolder}\\");
                return false;
            }

            File.WriteAllText(Path.Combine(tmpExtract, "version.txt"), version);

            if (Directory.Exists(targetDir)) Directory.Delete(targetDir, recursive: true);
            Directory.Move(tmpExtract, targetDir);
            _crashReporter.Log($"[NrNexusService] Staged NR Nexus v{version} ({extractedCount} runtime file(s))");
            return true;
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[NrNexusService] Download/extract v{version} failed — {ex.Message}");
            return false;
        }
        finally
        {
            try { if (File.Exists(tmpZip)) File.Delete(tmpZip); } catch (IOException) { }
            try { if (Directory.Exists(tmpExtract)) Directory.Delete(tmpExtract, recursive: true); } catch (IOException) { }
        }
    }

    // ── NR Nexus.fx (where NR runs among the game's effects) ──────────────────

    /// <summary>True for the releases that come with NR Nexus.fx (1.9 and newer).</summary>
    internal static bool HasEffect(string? version)
        => Version.TryParse(version?.Split('-', '+')[0], out var v) && v >= new Version(1, 9);

    /// <summary>The staged version a game's install came from.</summary>
    private static string SourceDirOf(string installPath)
        => ReadMarker(installPath).Pinned is { Length: > 0 } pinned ? VersionDir(pinned) : StagingDir;

    /// <summary>
    /// NR Nexus.fx for the shader sync of a game with RHI's NR Nexus (path inside reshade-shaders, staged source).
    /// Left out when the game has a reshade-shaders folder of its own: an optional effect isn't worth moving that aside.
    /// </summary>
    internal static IReadOnlyList<(string Rel, string Source)> ShaderFilesFor(string gameDir)
    {
        if (!IsRhiInstalled(gameDir) || !HasEffect(ReadMarker(gameDir).Installed)) return Array.Empty<(string, string)>();
        var shaders = Path.Combine(gameDir, ShaderPackService.GameReShadeShaders);
        if (Directory.Exists(shaders) && !File.Exists(Path.Combine(shaders, ShaderPackService.ManagedMarkerFileName)))
            return Array.Empty<(string, string)>();
        return [(Path.Combine("Shaders", EffectName), Path.Combine(SourceDirOf(gameDir), EffectRel))];
    }

    /// <summary>True when the staged effect is there but the game doesn't have it yet.</summary>
    internal static bool EffectMissing(string installPath)
        => ShaderFilesFor(installPath) is [var file] && File.Exists(file.Source)
           && !File.Exists(Path.Combine(installPath, ShaderPackService.GameReShadeShaders, file.Rel));

    /// <summary>
    /// Versions staged before RHI kept NR Nexus.fx don't have it: fetches just that file from the release's tag, so the
    /// ~470 MB zip isn't downloaded again. True when the effect was added now.
    /// </summary>
    public async Task<bool> EnsureEffectAsync(string installPath)
    {
        var dir = SourceDirOf(installPath);
        var version = ReadVersion(dir);
        var dest = Path.Combine(dir, EffectRel);
        if (!HasEffect(version) || File.Exists(dest)) return false;
        try
        {
            var bytes = await _http.GetByteArrayAsync($"{EffectRawUrl}{version}/distribution/{Uri.EscapeDataString(EffectName)}").ConfigureAwait(false);
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            await File.WriteAllBytesAsync(dest, bytes).ConfigureAwait(false);
            _crashReporter.Log($"[NrNexusService.EnsureEffectAsync] Added {EffectName} to the staged v{version}");
            return true;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or TaskCanceledException)
        {
            _crashReporter.Log($"[NrNexusService.EnsureEffectAsync] {EffectName} v{version} — {ex.Message}");
            return false;
        }
    }

    // ── Install / Update / Uninstall ──────────────────────────────────────────

    /// <summary>
    /// Deploys <c>renodx-dlss5.addon64</c> and the entire <c>NR-Nexus\</c> runtime folder from
    /// <paramref name="sourceDir"/> into the game's ReShade addon directory, optionally overriding
    /// <c>NR-Nexus\nvngx_dlssnr.dll</c> with <paramref name="nrDllSource"/>, and records every
    /// placed file in <c>rhi_install.txt</c>.
    /// </summary>
    public void Install(string installPath, string? nrDllSource, string sourceDir, string? pinned)
    {
        if (string.IsNullOrEmpty(installPath) || !Directory.Exists(installPath))
            throw new DirectoryNotFoundException($"Game folder not found: {installPath}");
        if (installPath.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException("Cannot write into a protected WindowsApps folder.");

        var addonDir = AddonDir(installPath);
        Directory.CreateDirectory(addonDir);

        var version = ReadVersion(sourceDir) ?? pinned ?? LatestVersion ?? "unknown";
        var tracked = new List<string>();
        var before = RhiInstallManifest.GetComponentFiles(installPath, Component);

        // 1. Copy renodx-dlss5.addon64
        var srcAddon = Path.Combine(sourceDir, Addon64);
        var dstAddon = Path.Combine(addonDir, Addon64);
        File.Copy(srcAddon, dstAddon, overwrite: true);
        tracked.Add(Addon64);

        // 2. Copy every runtime file inside NR-Nexus\
        var srcCompanionDir = Path.Combine(sourceDir, CompanionFolder);
        foreach (var srcFile in Directory.EnumerateFiles(srcCompanionDir, "*", SearchOption.AllDirectories))
        {
            var relFromSource = Path.GetRelativePath(sourceDir, srcFile);
            var dstFile = FileHelper.SafeCombine(addonDir, relFromSource);
            if (dstFile == null) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(dstFile)!);
            File.Copy(srcFile, dstFile, overwrite: true);
            tracked.Add(relFromSource);
        }

        // 3. Optional NR DLL override (user picked a specific version in the NR DLL dropdown;
        //    if null, keep the RTX 20–50 nvngx_dlssnr.dll bundled inside NR-Nexus\)
        if (!string.IsNullOrEmpty(nrDllSource) && File.Exists(nrDllSource))
        {
            var dstNr = NrDllPath(installPath);
            Directory.CreateDirectory(Path.GetDirectoryName(dstNr)!);
            File.Copy(nrDllSource, dstNr, overwrite: true);
            var relNr = Path.Combine(CompanionFolder, NrDllName);
            if (!tracked.Contains(relNr, StringComparer.OrdinalIgnoreCase))
                tracked.Add(relNr);
        }

        // 4. Write marker and record in rhi_install.txt
        WriteMarker(installPath, version, pinned);
        var relMarker = Path.Combine(CompanionFolder, MarkerName);
        if (!tracked.Contains(relMarker, StringComparer.OrdinalIgnoreCase))
            tracked.Add(relMarker);

        // 5. Files only the replaced version had (a switch to an older one): nothing would track them any more
        foreach (var rel in before.Where(r => !tracked.Contains(r, StringComparer.OrdinalIgnoreCase)))
        {
            if (FileHelper.SafeCombine(addonDir, rel) is not { } old) continue;
            try { if (File.Exists(old)) File.Delete(old); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                tracked.Add(rel); // still ours: the uninstall tries again
                _crashReporter.Log($"[NrNexusService.Install] Couldn't delete the old '{rel}' — {ex.Message}");
            }
        }

        RhiInstallManifest.SetComponent(installPath, Component, tracked);
        _crashReporter.Log($"[NrNexusService.Install] Installed v{version} ({tracked.Count} files) in '{addonDir}'");
    }

    /// <summary>True when an unpinned RHI-installed NR Nexus is older or newer than <see cref="StagingDir"/>.</summary>
    public bool NeedsUpdate(string installPath)
    {
        if (!IsStagingReady || !IsRhiInstalled(installPath)) return false;
        var (installed, pinned) = ReadMarker(installPath);
        if (!string.IsNullOrEmpty(pinned)) return false; // pinned — leave alone
        var stagedVer = StagedVersion;
        return !string.IsNullOrEmpty(stagedVer) && !string.Equals(installed, stagedVer, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The nvngx_dlssnr.dll for the NR DLL version saved for a game ("Custom" = the one in RHI's Custom folder),
    /// downloading it if needed. Null when it can't be had.
    /// </summary>
    internal static async Task<string?> ResolveSavedNrDllAsync(string savedVersion, IDlssStreamlineService dlssSvc)
    {
        if (!savedVersion.Equals("Custom", StringComparison.OrdinalIgnoreCase))
            return await dlssSvc.EnsureSpecificDlssnrCachedAsync(savedVersion).ConfigureAwait(false);
        var custom = Path.Combine(RhiDir, "Custom", "DLSS", NrDllName);
        return File.Exists(custom) ? custom : null;
    }

    /// <summary>
    /// The NR DLL an automatic update puts in for the version saved for a game. Postpone = it's still offered but can't
    /// be had now, so the update waits. A version no longer in the DLSS manifest and not cached (or a removed Custom file)
    /// gives a null source: the release's own DLL, as the picker then shows "Latest".
    /// </summary>
    internal static async Task<(bool Postpone, string? Source)> ResolveNrDllForUpdateAsync(string savedVersion,
        IDlssStreamlineService dlssSvc, Func<string, string?> findCached)
    {
        var source = await ResolveSavedNrDllAsync(savedVersion, dlssSvc).ConfigureAwait(false);
        if (source != null) return (false, source);
        if (savedVersion.Equals("Custom", StringComparison.OrdinalIgnoreCase)) return (false, null);
        source = findCached(savedVersion);
        return (source == null && IsNrVersionStillOffered(savedVersion, dlssSvc.DlssnrVersions), source);
    }

    /// <summary>True when the manifest still lists the version (a dropped "-suffix" counts), or no list has been loaded.</summary>
    internal static bool IsNrVersionStillOffered(string savedVersion, IReadOnlyList<string> versions)
    {
        if (versions.Count == 0) return true;
        var dash = savedVersion.IndexOf('-');
        var baseVersion = dash > 0 ? DlssStreamlineService.FormatVersion(savedVersion[..dash]) : savedVersion;
        return versions.Contains(savedVersion, StringComparer.OrdinalIgnoreCase)
            || versions.Contains(baseVersion, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Updates an unpinned RHI-installed NR Nexus in place from <see cref="StagingDir"/>. <paramref name="nrDllSource"/>
    /// is the NR DLL the user picked for the game; null = the one bundled in the release.
    /// </summary>
    public bool UpdateInstalled(string installPath, string? nrDllSource = null)
    {
        if (!NeedsUpdate(installPath)) return false;

        try
        {
            Install(installPath, nrDllSource, StagingDir, pinned: null);
            return true;
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[NrNexusService.UpdateInstalled] Failed for '{installPath}' — {ex.Message}");
            return false;
        }
    }

    /// <summary>Removes all RHI-tracked NR Nexus files and cleans up empty <c>NR-Nexus\</c> folders.</summary>
    public void Uninstall(string installPath)
    {
        if (string.IsNullOrEmpty(installPath)) return;
        var addonDir = AddonDir(installPath);
        var tracked = RhiInstallManifest.GetComponentFiles(installPath, Component);

        if (tracked.Count > 0)
        {
            foreach (var rel in tracked)
            {
                var full = FileHelper.SafeCombine(addonDir, rel);
                if (full == null) continue;
                try { if (File.Exists(full)) File.Delete(full); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    _crashReporter.Log($"[NrNexusService.Uninstall] Failed to delete '{full}' — {ex.Message}");
                }
            }
        }
        else if (IsInstalledIn(installPath))
        {
            // Fallback for manual installs
            try { File.Delete(Path.Combine(addonDir, Addon64)); } catch (Exception) { }
            try { Directory.Delete(Path.Combine(addonDir, CompanionFolder), recursive: true); } catch (Exception) { }
        }

        // Remove empty NR-Nexus\ subdirectories and root folder
        var companionDir = Path.Combine(addonDir, CompanionFolder);
        if (Directory.Exists(companionDir))
        {
            try
            {
                foreach (var sub in Directory.EnumerateDirectories(companionDir, "*", SearchOption.AllDirectories)
                             .OrderByDescending(d => d.Length))
                {
                    if (!Directory.EnumerateFileSystemEntries(sub).Any())
                        Directory.Delete(sub);
                }
                if (!Directory.EnumerateFileSystemEntries(companionDir).Any())
                    Directory.Delete(companionDir);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _crashReporter.Log($"[NrNexusService.Uninstall] Cleanup '{companionDir}' — {ex.Message}");
            }
        }

        RhiInstallManifest.RemoveComponent(installPath, Component);
        _crashReporter.Log($"[NrNexusService.Uninstall] Removed NR Nexus from '{addonDir}'");
    }

    // ── reshade.ini [RenoDX.DLSS5] pre-configuration ──────────────────────────

    public const string IniSection = "RenoDX.DLSS5";

    /// <summary>Reads key=value pairs from the <c>[RenoDX.DLSS5]</c> section of <c>reshade.ini</c>.</summary>
    public static Dictionary<string, string> ReadIniSection(string installPath)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var iniPath = Path.Combine(installPath, "reshade.ini");
        if (!File.Exists(iniPath)) return result;
        try
        {
            bool inSec = false;
            foreach (var raw in File.ReadAllLines(iniPath))
            {
                var line = raw.Trim();
                if (line.StartsWith('[') && line.EndsWith(']'))
                {
                    inSec = line[1..^1].Trim().Equals(IniSection, StringComparison.OrdinalIgnoreCase);
                    continue;
                }
                if (!inSec || line.Length == 0 || line.StartsWith(';') || line.StartsWith('#')) continue;
                int eq = line.IndexOf('=');
                if (eq > 0)
                    result[line[..eq].Trim()] = line[(eq + 1)..].Trim();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[NrNexusService.ReadIniSection] Failed reading '{iniPath}' — {ex.Message}");
        }
        return result;
    }

    /// <summary>
    /// Writes keys in <c>[RenoDX.DLSS5]</c> inside <c>reshade.ini</c> in one go (null removes a key), creating the file or
    /// section if absent, so Frame Generation settings can be set before launch.
    /// </summary>
    public static bool WriteIniValues(string installPath, IReadOnlyDictionary<string, string?> values)
    {
        var iniPath = Path.Combine(installPath, "reshade.ini");
        try
        {
            var lines = File.Exists(iniPath) ? File.ReadAllLines(iniPath).ToList() : new List<string>();
            foreach (var (key, value) in values) EditSection(lines, key, value);
            FileHelper.WriteAllTextAtomic(iniPath, string.Join("\r\n", lines) + "\r\n", "NrNexusService.WriteIniValues");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[NrNexusService.WriteIniValues] Failed writing {string.Join(", ", values.Keys)} to '{iniPath}' — {ex.Message}");
            return false;
        }
    }

    /// <summary>Sets one key of the <c>[RenoDX.DLSS5]</c> section in the file's lines, or removes it (null).</summary>
    internal static void EditSection(List<string> lines, string key, string? value)
    {
        int secStart = -1, secEnd = lines.Count;
        for (int i = 0; i < lines.Count; i++)
        {
            var t = lines[i].Trim();
            if (!t.StartsWith('[') || !t.EndsWith(']')) continue;
            if (secStart >= 0) { secEnd = i; break; }
            if (t[1..^1].Trim().Equals(IniSection, StringComparison.OrdinalIgnoreCase)) secStart = i;
        }

        if (secStart < 0)
        {
            if (value == null) return;
            if (lines.Count > 0 && !string.IsNullOrWhiteSpace(lines[^1])) lines.Add("");
            lines.Add($"[{IniSection}]");
            lines.Add($"{key}={value}");
            return;
        }

        int found = lines.FindIndex(secStart + 1, secEnd - secStart - 1, l =>
            l.IndexOf('=') is > 0 and var eq && l[..eq].Trim().Equals(key, StringComparison.OrdinalIgnoreCase));
        if (value == null)
        {
            if (found >= 0) lines.RemoveAt(found);
            return;
        }
        if (found >= 0) { lines[found] = $"{key}={value}"; return; }
        while (secEnd > secStart + 1 && string.IsNullOrWhiteSpace(lines[secEnd - 1])) secEnd--;
        lines.Insert(secEnd, $"{key}={value}");
    }
}
