// NrNexusService.cs — NR Nexus (williamstosh/DLSS5-NR-Nexus): an all-in-one ReShade add-on
// bringing DLSS 5 Neural Rendering (RTX 20–50), DLSS SR / Optical-flow DLAA, and Multi-Frame
// Generation (NVIDIA VFG, XeSS-FG, DLSS-G, FSR FG) to 64-bit DX11/DX12/Vulkan games.
// A separate Bridge kit supplies the x86/legacy front end and a private x64 Carrier.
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

using System.Net.Http;
using System.Text.Json;
using RenoDXCommander.Models;

using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.Services;

public partial class NrNexusService
{
    private const string LatestApiUrl   = "https://api.github.com/repos/williamstosh/DLSS5-NR-Nexus/releases/latest";
    private const string ReleasesApiUrl = "https://api.github.com/repos/williamstosh/DLSS5-NR-Nexus/releases?per_page=15";
    private const string EffectRawUrl   = "https://raw.githubusercontent.com/williamstosh/DLSS5-NR-Nexus/v";
    public const string ReleasesPage    = "https://github.com/williamstosh/DLSS5-NR-Nexus";
    public const string GuidePage       = "https://github.com/williamstosh/DLSS5-NR-Nexus/wiki";

    public const string Component       = "NrNexus";
    public const string Addon64         = "renodx-dlss5.addon64";
    public const string CompanionFolder = "NR-Nexus";
    public const string CompanionDll    = "nexus-temporal.dll";
    public const string NrDllName       = "nvngx_dlssnr.dll";
    public const string SrDllName       = "nvngx_dlss.dll";
    public const string LatestSr        = "Latest";
    private const string MarkerName     = "rhi-nr-nexus.txt";
    public const string EffectName      = "NR Nexus.fx";
    private static readonly string EffectRel = Path.Combine("reshade-shaders", "Shaders", EffectName);

    private readonly HttpClient _http;
    private readonly ICrashReporter _crashReporter;
    private readonly IGitHubReleaseClient _releaseClient;
    private readonly NrNexusPackage _package;
    private readonly SemaphoreSlim _stagingLock = new(1, 1);
    // Serialize version selection and deployment: a background refresh must not overwrite
    // a newer per-game choice made while a download was in progress.
    internal SemaphoreSlim SelectionLock { get; } = new(1, 1);

    private static readonly string RhiDir = RhiPaths.DataDir;
    public static readonly string StagingDir = Path.Combine(RhiDir, "nr-nexus");
    private static readonly string VersionsDir = Path.Combine(RhiDir, "nr-nexus-versions");
    private static readonly string ReleasesCacheFile = Path.Combine(RhiDir, "nr_nexus_releases.json");

    internal sealed record Release(string Version, string? ZipUrl, GitHubAsset? FullAsset = null,
        GitHubAsset? CoreAsset = null, GitHubAsset? ManifestAsset = null, GitHubAsset? BridgeAsset = null);
    private List<Release> _releases = new();

    public NrNexusService(HttpClient http, ICrashReporter crashReporter, IGitHubReleaseClient releaseClient,
        IDlssStreamlineService? dlss = null)
    {
        _http = http;
        _crashReporter = crashReporter;
        _releaseClient = releaseClient;
        _package = new(http, RhiDir, message => crashReporter.Log(message), dlss);
        LoadReleasesCache();
    }

    private static string? ReadVersion(string dir)
    {
        var f = Path.Combine(dir, "version.txt");
        try { return File.Exists(f) ? File.ReadAllText(f).Trim() : null; } catch (IOException) { return null; }
    }

    private bool IsReady(string dir, string? expectedVersion)
    {
        try
        {
            NrNexusPackage.ReadVerifiedReceipt(dir, expectedVersion);
            return true;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            _crashReporter.Log($"[NrNexusService] Staged payload needs repair: {ex.Message}");
            return false;
        }
    }

    private static string VersionDir(string version) => Path.Combine(VersionsDir, version);

    public string? StagedVersion => ReadVersion(StagingDir);
    public string? LatestVersion { get; private set; }
    public bool HasUpdate { get; private set; }

    /// <summary>Released versions, newest first (for the version picker).</summary>
    public IReadOnlyList<string> AvailableVersions => _releases.Select(r => r.Version).ToList();
    internal long? KnownBridgePackageBytes(string? requested)
    {
        string? version = requested ?? LatestVersion;
        var release = _releases.FirstOrDefault(r => r.Version.Equals(version, StringComparison.OrdinalIgnoreCase));
        if (release?.FullAsset is not { Size: > 0 } full || release.BridgeAsset is not { Size: > 0 } bridge) return null;
        return full.Size + bridge.Size;
    }

    // ── Paths & detection ─────────────────────────────────────────────────────

    public static string AddonDir(string installPath) => NrNexusBridgeInstall.IsPresent(installPath)
        ? Path.Combine(NrNexusBridgeInstall.InstalledRoot(installPath), NrNexusBridgeInstall.Carrier)
        : ModInstallService.GetAddonDeployPath(installPath);

    /// <summary>
    /// True when NR Nexus is installed in this game's addon folder (both <c>renodx-dlss5.addon64</c>
    /// and the <c>NR-Nexus\</c> companion folder exist — distinguishes it from DLSS5 Tool).
    /// </summary>
    public static bool IsInstalledIn(string installPath) =>
        !string.IsNullOrEmpty(installPath)
        && (NrNexusBridgeInstall.IsPresent(installPath) ? NrNexusBridgeInstall.IsInstalled(installPath)
            : File.Exists(Path.Combine(AddonDir(installPath), Addon64))
              && Directory.Exists(Path.Combine(AddonDir(installPath), CompanionFolder)));

    /// <summary>True when RHI recorded an NR Nexus install in <c>rhi_install.txt</c>.</summary>
    public static bool IsRhiInstalled(string installPath) =>
        !string.IsNullOrEmpty(installPath) &&
        RhiInstallManifest.GetComponentFiles(NrNexusBridgeInstall.InstalledRoot(installPath), Component).Count > 0;

    /// <summary>The NR DLL NR Nexus loads: inside <c>NR-Nexus\nvngx_dlssnr.dll</c>.</summary>
    public static string NrDllPath(string installPath) => Path.Combine(AddonDir(installPath), CompanionFolder, NrDllName);

    /// <summary>The private SR runtime, not the game's own DLSS DLL.</summary>
    public static string SrDllPath(string installPath) => Path.Combine(AddonDir(installPath), CompanionFolder, SrDllName);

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

    private static bool IsVersionFolder(string version) => version.Length != 0 && char.IsAsciiDigit(version[0])
        && version.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '+');

    private static string CleanTag(string tag) => tag.Trim().TrimStart('v', 'V');

    internal static Release? ToRelease(GitHubRelease r)
    {
        var version = CleanTag(r.Tag);
        if (!IsVersionFolder(version)) return null;
        var full = r.FindAsset(a => a.Name.StartsWith($"NR-Nexus-v{version}-", StringComparison.OrdinalIgnoreCase)
            && a.Name.EndsWith("-windows-x64.zip", StringComparison.OrdinalIgnoreCase))
            ?? r.FindAsset(a => a.Name.StartsWith("NR-Nexus-", StringComparison.OrdinalIgnoreCase)
                && a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
        var prefix = $"Bridge-Nexus-v{version}-";
        var bridge = r.FindAsset(a => a.Name.StartsWith(prefix, StringComparison.Ordinal) &&
            a.Name.EndsWith(".zip", StringComparison.Ordinal) && a.Name.Length == prefix.Length + 12 &&
            a.Name[prefix.Length..^4].All(char.IsAsciiHexDigitLower));
        return full == null ? null : new(version, full.Url, full,
            r.AssetNamed($"RHI-Nexus-v{version}-core.zip"), r.AssetNamed($"RHI-Nexus-v{version}-manifest.json"), bridge);
    }

    public async Task FetchAvailableVersionsAsync(bool forceRefresh = false)
    {
        try
        {
            if (!forceRefresh && _releases.Count > 0 && File.Exists(ReleasesCacheFile))
            {
                var age = DateTime.UtcNow - File.GetLastWriteTimeUtc(ReleasesCacheFile);
                if (age < TimeSpan.FromHours(1) && _releases.All(r => r.FullAsset != null)) return;
            }

            var ghReleases = await _releaseClient.GetReleasesAsync(ReleasesApiUrl).ConfigureAwait(false);
            if (ghReleases == null || ghReleases.Count == 0) return;

            var parsed = new List<Release>();
            foreach (var r in ghReleases)
            {
                if (r.Draft || r.Prerelease || string.IsNullOrWhiteSpace(r.Tag)) continue;
                var release = ToRelease(r);
                if (release != null && parsed.All(x => !x.Version.Equals(release.Version, StringComparison.OrdinalIgnoreCase)))
                    parsed.Add(release);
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

    /// <summary>Stage only when the automatic update pass will actually deploy a release to a game.</summary>
    internal async Task<bool> PrepareAutomaticUpdateAsync(IEnumerable<string> installPaths, bool enabled,
        IProgress<(string message, double percent)>? progress = null)
    {
        await CheckForUpdateAsync().ConfigureAwait(false);
        if (!enabled || !installPaths.Any(path => WantsVersion(path, LatestVersion))) return false;
        return await EnsureStagingAsync(progress).ConfigureAwait(false);
    }

    // ── Staging (on demand) ───────────────────────────────────────────────────

    public async Task<(string? SourceDir, string? Pinned)> EnsureSourceAsync(string? wantedVersion,
        IProgress<(string message, double percent)>? progress = null)
    {
        if (string.IsNullOrEmpty(wantedVersion))
        {
            return await EnsureStagingAsync(progress).ConfigureAwait(false) ? (StagingDir, null) : (null, null);
        }

        if (!IsVersionFolder(wantedVersion)) return (null, null);
        progress?.Report((L("Checking {0}...", "NR Nexus"), -1));
        var vDir = VersionDir(wantedVersion);
        await _stagingLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (IsReady(vDir, wantedVersion)) return (vDir, wantedVersion);
            await FetchAvailableVersionsAsync(forceRefresh: _releases.Count == 0).ConfigureAwait(false);
            var rel = _releases.FirstOrDefault(r => r.Version.Equals(wantedVersion, StringComparison.OrdinalIgnoreCase));
            // A previously pinned version can be older than the paged release picker.
            if (rel == null)
            {
                var historical = await _releaseClient.GetReleaseAsync(
                    $"https://api.github.com/repos/williamstosh/DLSS5-NR-Nexus/releases/tags/v{wantedVersion}").ConfigureAwait(false);
                if (historical != null) rel = ToRelease(historical);
            }
            if (rel == null || !rel.Version.Equals(wantedVersion, StringComparison.OrdinalIgnoreCase) || string.IsNullOrEmpty(rel.ZipUrl))
            {
                _crashReporter.Log($"[NrNexusService.EnsureSourceAsync] Version '{wantedVersion}' not found in releases");
                return (null, null);
            }
            bool ok = await DownloadAndExtractAsync(rel, vDir, progress).ConfigureAwait(false);
            return ok ? (vDir, wantedVersion) : (null, null);
        }
        finally { _stagingLock.Release(); }
    }

    public async Task<bool> EnsureStagingAsync(IProgress<(string message, double percent)>? progress = null)
    {
        progress?.Report((L("Checking {0}...", "NR Nexus"), -1));
        await _stagingLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!HasUpdate && IsReady(StagingDir, LatestVersion)) return true;
            // Do not return the previous or damaged stage as the requested release
            // if fetching or repairing this version fails.
            HasUpdate = true;

            var release = _releases.FirstOrDefault(r => r.Version.Equals(LatestVersion, StringComparison.OrdinalIgnoreCase));
            if (release?.FullAsset == null)
            {
                var latest = await _releaseClient.GetReleaseAsync(LatestApiUrl).ConfigureAwait(false);
                if (latest != null) release = ToRelease(latest);
            }
            if (release?.ZipUrl == null) return false;
            var ver = LatestVersion = release.Version;

            if (IsReady(StagingDir, ver))
            {
                HasUpdate = false;
                return true;
            }

            if (!await DownloadAndExtractAsync(release, StagingDir, progress).ConfigureAwait(false)) return false;
            HasUpdate = false;
            return true;
        }
        finally { _stagingLock.Release(); }
    }

    private async Task<bool> DownloadAndExtractAsync(Release release, string targetDir,
        IProgress<(string message, double percent)>? progress)
    {
        try
        {
            await _package.Stage(release, targetDir, progress).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[NrNexusService] Staging v{release.Version} failed: {ex.Message}");
            return false;
        }
    }

    // ── NR Nexus.fx (where NR runs among the game's effects) ──────────────────

    /// <summary>True for the releases that come with NR Nexus.fx (1.9 and newer).</summary>
    internal static bool HasEffect(string? version)
        => Version.TryParse(version?.Split('-', '+')[0], out var v) && v >= new Version(1, 9);

    /// <summary>Restore the NR DLL bundled with an installed release, never another release or variant.</summary>
    internal Task ReplaceWithInstalledBundledNrDllAsync(string installPath, string installedVersion)
        => ReplaceWithInstalledBundledDllAsync(installPath, installedVersion, NrDllName);

    private async Task ReplaceWithInstalledBundledDllAsync(string installPath, string installedVersion, string fileName)
    {
        var destination = Path.Combine(AddonDir(installPath), CompanionFolder, fileName);
        void ReplaceBundled(string source)
        {
            if (fileName == SrDllName && (!IsInstalledIn(installPath) ||
                !string.Equals(ReadMarker(installPath).Installed, installedVersion, StringComparison.OrdinalIgnoreCase)))
                throw new IOException("NR Nexus changed while its bundled SR DLL was being prepared.");
            var dll = Path.Combine(source, CompanionFolder, fileName);
            if (NrNexusBridgeInstall.HasLayout(installPath))
                NrNexusBridgeInstall.ReplaceRuntime(installPath, dll, fileName, message => _crashReporter.Log(message));
            else NrNexusInstallTransaction.ReplaceFile(dll, destination, message => _crashReporter.Log(message));
        }
        await _stagingLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (IsReady(StagingDir, installedVersion))
            {
                ReplaceBundled(StagingDir);
                return;
            }
        }
        finally { _stagingLock.Release(); }

        var (source, _) = await EnsureSourceAsync(installedVersion).ConfigureAwait(false);
        if (source == null) throw new FileNotFoundException("Bundled Nexus runtime not available for the installed release.");
        await _stagingLock.WaitAsync().ConfigureAwait(false);
        try
        {
            NrNexusPackage.ReadVerifiedReceipt(source, installedVersion);
            ReplaceBundled(source);
        }
        finally { _stagingLock.Release(); }
    }

    /// <summary>The effect source for the game's installed release, even if no full stage is needed.</summary>
    private static string SourceDirOf(string installPath)
    {
        var (version, pinned) = ReadMarker(installPath);
        if (pinned is { Length: > 0 } && IsVersionFolder(pinned)) return VersionDir(pinned);
        if (version is { Length: > 0 } && IsVersionFolder(version) &&
            !string.Equals(ReadVersion(StagingDir), version, StringComparison.OrdinalIgnoreCase))
            return VersionDir(version);
        return StagingDir;
    }

    /// <summary>
    /// NR Nexus.fx for the shader sync of a game with RHI's NR Nexus (path inside reshade-shaders, staged source).
    /// Left out when the game has a reshade-shaders folder of its own: an optional effect isn't worth moving that aside.
    /// </summary>
    internal static IReadOnlyList<(string Rel, string Source)> ShaderFilesFor(string gameDir)
    {
        if (NrNexusBridgeInstall.IsPresent(gameDir)) return [];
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
        if (NrNexusBridgeInstall.IsPresent(installPath)) return false;
        var version = ReadMarker(installPath).Installed;
        if (!HasEffect(version) || !IsVersionFolder(version!)) return false;
        var dir = SourceDirOf(installPath);
        var dest = Path.Combine(dir, EffectRel);
        if (File.Exists(dest)) return false;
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
    /// <c>NR-Nexus\nvngx_dlssnr.dll</c> with <paramref name="nrDllSource"/> and the private
    /// <c>nvngx_dlss.dll</c> with <paramref name="srDllSource"/>. Records every placed file in <c>rhi_install.txt</c>.
    /// </summary>
    public void Install(string installPath, string? nrDllSource, string sourceDir, string? pinned, string? srDllSource = null)
    {
        if (NrNexusBridgeInstall.HasLayout(installPath))
            throw new IOException("Use the NR Nexus Bridge installer for this game.");
        // The stage must not be replaced by a simultaneous background update
        // while a game transaction is copying its verified files.
        _stagingLock.Wait();
        try { InstallVerified(installPath, nrDllSource, sourceDir, pinned, srDllSource); }
        finally { _stagingLock.Release(); }
    }

    private void InstallVerified(string installPath, string? nrDllSource, string sourceDir, string? pinned, string? srDllSource)
    {
        if (string.IsNullOrEmpty(installPath) || !Directory.Exists(installPath))
            throw new DirectoryNotFoundException($"Game folder not found: {installPath}");
        if (installPath.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException("Cannot write into a protected WindowsApps folder.");

        var addonDir = AddonDir(installPath);
        // Verify again at deployment: files may have changed since the async resolver
        // returned (for example while fetching the player's chosen NR DLL).
        var receipt = NrNexusPackage.ReadVerifiedReceipt(sourceDir, pinned);
        var version = receipt.Version;
        var manifest = RhiInstallManifest.Read(installPath, out var status);
        if (status is RhiInstallManifest.ReadStatus.Unreadable or RhiInstallManifest.ReadStatus.Corrupt)
            throw new IOException("The existing RHI install manifest cannot be read.");
        var before = RhiInstallManifest.GetComponentFiles(installPath, Component);
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [Addon64] = Path.Combine(sourceDir, Addon64)
        };
        var relMarker = Path.Combine(CompanionFolder, MarkerName);
        foreach (var file in receipt.Files.Where(f => f.Path.StartsWith(CompanionFolder + "/", StringComparison.Ordinal)))
        {
            var rel = file.Path.Replace('/', Path.DirectorySeparatorChar);
            if (!rel.Equals(relMarker, StringComparison.OrdinalIgnoreCase))
                files.Add(rel, Path.Combine(sourceDir, rel));
        }
        // Choose the explicit override before writing any files; a missing override is
        // an installation failure, never a request to replace it with the bundled NR DLL.
        if (!string.IsNullOrEmpty(nrDllSource))
            files[Path.Combine(CompanionFolder, NrDllName)] = nrDllSource;
        if (!string.IsNullOrEmpty(srDllSource))
        {
            var srRel = Path.Combine(CompanionFolder, SrDllName);
            if (!files.ContainsKey(srRel))
                throw new IOException("This NR Nexus release has no bundled SR runtime.");
            files[srRel] = srDllSource;
        }
        foreach (var src in files.Values)
            if (!File.Exists(src)) throw new FileNotFoundException("NR Nexus install payload missing.", src);

        var tracked = files.Keys.Append(relMarker).ToList();
        var otherOwners = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (manifest != null)
            foreach (var component in manifest.Components.Where(c => !c.Key.Equals(Component, StringComparison.OrdinalIgnoreCase)))
                foreach (var rel in component.Value.Files) otherOwners.Add(rel.Replace('/', '\\'));

        var tx = new NrNexusInstallTransaction(message => _crashReporter.Log(message));
        try
        {
            foreach (var (rel, src) in files)
            {
                var dst = FileHelper.SafeCombine(addonDir, rel)
                    ?? throw new IOException($"Invalid NR Nexus payload path '{rel}'.");
                // Another component's files are not disposable Nexus dependencies.
                if (otherOwners.Contains(rel.Replace('/', '\\')))
                    throw new IOException($"NR Nexus payload conflicts with another RHI component: '{rel}'.");
                tx.Copy(src, dst);
            }
            tx.WriteMarker(MarkerPath(installPath), version, pinned);

            // Retire only paths recorded as Nexus-owned and within its payload.
            foreach (var rel in before.Where(r => !tracked.Contains(r.Replace('/', '\\'), StringComparer.OrdinalIgnoreCase)))
            {
                var normalized = rel.Replace('/', '\\');
                if (!normalized.StartsWith(CompanionFolder + @"\", StringComparison.OrdinalIgnoreCase)
                    || otherOwners.Contains(normalized)) continue;
                if (FileHelper.SafeCombine(addonDir, normalized) is { } old)
                    tx.Remove(old);
            }

            // Publish the shared manifest last, keeping other components' records in place.
            if (!RhiInstallManifest.TrySetComponent(installPath, Component, tracked))
                throw new IOException("Couldn't record NR Nexus in the RHI install manifest.");
        }
        catch (Exception installFailure)
        {
            try { tx.Rollback(); }
            catch (Exception rollbackFailure) { throw new AggregateException("NR Nexus install and rollback failed.", installFailure, rollbackFailure); }
            throw;
        }
        tx.Commit();
        _crashReporter.Log($"[NrNexusService.Install] Installed v{version} ({tracked.Count} files) in '{addonDir}'");
    }

    /// <summary>True when an unpinned RHI-installed NR Nexus is older or newer than <see cref="StagingDir"/>.</summary>
    public bool NeedsUpdate(string installPath) => !HasUpdate && WantsVersion(installPath, StagedVersion);

    private static bool WantsVersion(string installPath, string? version)
    {
        if (string.IsNullOrEmpty(version) || !IsRhiInstalled(installPath)) return false;
        var (installed, pinned) = ReadMarker(installPath);
        return string.IsNullOrEmpty(pinned) && !string.Equals(installed, version, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The nvngx_dlssnr.dll for the NR DLL version saved for a game ("Custom" = the one in RHI's Custom folder),
    /// downloading it if needed. Null when it can't be had.
    /// </summary>
    internal static async Task<string?> ResolveSavedNrDllAsync(string savedVersion, IDlssStreamlineService dlssSvc)
    {
        if (!savedVersion.Equals("Custom", StringComparison.OrdinalIgnoreCase))
        {
            // The shared resolver accepts a dropped suffix for other components.
            // For Nexus, an explicit variant must match the advertised name exactly.
            var advertised = dlssSvc.DlssnrVersions.FirstOrDefault(v =>
                v.Equals(DlssStreamlineService.FormatVersion(savedVersion), StringComparison.OrdinalIgnoreCase));
            return advertised == null ? null : await dlssSvc.EnsureSpecificDlssnrCachedAsync(advertised).ConfigureAwait(false);
        }
        var custom = Path.Combine(RhiDir, "Custom", "DLSS", NrDllName);
        return File.Exists(custom) ? custom : null;
    }

    /// <summary>
    /// The NR DLL an automatic update puts in for the version saved for a game. Postpone = it's still offered but can't
    /// be had now, so the update waits. A version no longer in the DLSS manifest and not cached (or a removed Custom file)
    /// gives a null source: keep the installed files until the player selects a different NR DLL.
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
    /// is the NR DLL the user picked for the game; <paramref name="srDllSource"/> is its SR override.
    /// Null uses the runtime bundled in the release.
    /// </summary>
    public bool UpdateInstalled(string installPath, string? nrDllSource = null, string? srDllSource = null)
    {
        if (!NeedsUpdate(installPath)) return false;

        try
        {
            Install(installPath, nrDllSource, StagingDir, pinned: null, srDllSource: srDllSource);
            return true;
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[NrNexusService.UpdateInstalled] Failed for '{installPath}' — {ex.Message}");
            return false;
        }
    }

    /// <summary>Resolve the private SR selection. Null means bundled only; unavailable explicit choices fail.</summary>
    internal static async Task<string?> ResolveSrDllAsync(string selection, IDlssStreamlineService dlssSvc)
    {
        if (string.IsNullOrEmpty(selection)) return null;
        string? source;
        if (selection.Equals(LatestSr, StringComparison.OrdinalIgnoreCase))
            source = await dlssSvc.EnsureNewestDlssCachedAsync().ConfigureAwait(false);
        else
        {
            // Reuse the exact version, including a removed manifest entry already in the SR cache.
            var cache = RhiPaths.Combine("DLSS");
            source = Directory.Exists(cache)
                ? Directory.EnumerateDirectories(cache)
                    .Where(d => DlssStreamlineService.FormatVersion(Path.GetFileName(d)).Equals(selection, StringComparison.OrdinalIgnoreCase))
                    .Select(d => Path.Combine(d, SrDllName)).FirstOrDefault(File.Exists)
                : null;
            var advertised = dlssSvc.DlssVersions.FirstOrDefault(v => v.Equals(selection, StringComparison.OrdinalIgnoreCase));
            if (source == null && advertised != null)
                source = await dlssSvc.EnsureSpecificDlssCachedAsync(advertised).ConfigureAwait(false);
        }
        return source != null && File.Exists(source) ? source
            : throw new FileNotFoundException($"Selected NR Nexus SR DLL not available: {selection}");
    }

    /// <summary>Change only the installed private SR DLL; restore Bundled from its own release.</summary>
    internal async Task ReplaceSrDllAsync(string installPath, string selection, IDlssStreamlineService dlssSvc)
    {
        installPath = NrNexusBridgeInstall.InstalledRoot(installPath);
        // A manually installed addon has no verified Nexus release marker to restore Bundled from.
        // Let the player manage it through RHI first instead of losing its original private DLL.
        if (!IsRhiInstalled(installPath) || string.IsNullOrEmpty(ReadMarker(installPath).Installed))
            throw new IOException("Install NR Nexus through RHI before changing its private SR DLL version.");
        var srRel = Path.Combine(CompanionFolder, SrDllName);
        if (NrNexusBridgeInstall.IsPresent(installPath))
            srRel = Path.Combine(NrNexusBridgeInstall.Carrier, srRel);
        if (!RhiInstallManifest.GetComponentFiles(installPath, Component)
            .Any(path => path.Replace('/', Path.DirectorySeparatorChar).Equals(srRel, StringComparison.OrdinalIgnoreCase)))
            throw new IOException("The installed NR Nexus release has no managed private SR DLL. Install a Nexus release with SR first.");
        if (string.IsNullOrEmpty(selection))
        {
            var installed = ReadMarker(installPath).Installed
                ?? throw new IOException("The installed NR Nexus release is unknown.");
            await ReplaceWithInstalledBundledDllAsync(installPath, installed, SrDllName).ConfigureAwait(false);
            return;
        }
        var source = await ResolveSrDllAsync(selection, dlssSvc).ConfigureAwait(false);
        if (!IsInstalledIn(installPath)) throw new IOException("NR Nexus is no longer installed.");
        if (NrNexusBridgeInstall.HasLayout(installPath))
            NrNexusBridgeInstall.ReplaceRuntime(installPath, source!, SrDllName, message => _crashReporter.Log(message));
        else NrNexusInstallTransaction.ReplaceFile(source!, SrDllPath(installPath), message => _crashReporter.Log(message));
    }

    /// <summary>Follow stable SR independently of the Nexus release pin, without touching other DLLs.</summary>
    internal async Task RefreshLatestSrAsync(string installPath, IDlssStreamlineService dlssSvc)
    {
        var latest = dlssSvc.LatestStableDlssVersion;
        if (string.IsNullOrEmpty(latest)) return;
        var current = DlssStreamlineService.FormatVersion(dlssSvc.GetFileVersion(SrDllPath(installPath)));
        if (!latest.Equals(current, StringComparison.OrdinalIgnoreCase))
            await ReplaceSrDllAsync(installPath, LatestSr, dlssSvc).ConfigureAwait(false);
    }

    /// <summary>Removes all RHI-tracked NR Nexus files and cleans up empty <c>NR-Nexus\</c> folders.</summary>
    internal async Task UninstallAsync(string installPath)
    {
        await SelectionLock.WaitAsync().ConfigureAwait(false);
        try { Uninstall(installPath); }
        finally { SelectionLock.Release(); }
    }

    public void Uninstall(string installPath)
    {
        if (string.IsNullOrEmpty(installPath)) return;
        if (NrNexusBridgeInstall.HasLayout(installPath))
        {
            NrNexusBridgeInstall.Uninstall(installPath, message => _crashReporter.Log(message));
            return;
        }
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
    // Nexus owns NRHdrPeakNits (0 = automatic, positive = the player's override).
    // RHI supplies only an explicit global or display-mode peak. Its Auto snapshot
    // is not an override: zero lets Nexus resolve the display actually used by the game.
    public const string RhiPeakNitsKey = "NRHdrRhiPeakNits";

    internal static int NormalizePeakNits(int nits) => nits <= 0 ? 0 : Math.Clamp(nits, 400, 4000);

    internal static int ResolvePeakNits(bool enabled, bool autoDetected, int globalNits, string? modeValue = null)
        => int.TryParse(modeValue, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var peak)
            ? NormalizePeakNits(peak) : enabled && !autoDetected ? NormalizePeakNits(globalNits) : 0;

    internal static bool HasPeakNitsConfig(string installPath)
    {
        var root = NrNexusBridgeInstall.InstalledRoot(installPath);
        return File.Exists(Path.Combine(root, "reshade.ini")) && (!NrNexusBridgeInstall.IsPresent(root)
            || File.Exists(Path.Combine(root, NrNexusBridgeInstall.Carrier, "reshade.ini")));
    }

    // An out-of-range or malformed disk value must not be saved as a clamped mode value.
    internal static string? ValidRhiPeakNits(string? text) =>
        int.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var nits)
            && NormalizePeakNits(nits) == nits
            ? nits.ToString(System.Globalization.CultureInfo.InvariantCulture) : null;

    internal static string? ReadRhiPeakNits(string installPath) =>
        IsInstalledIn(installPath) && HasPeakNitsConfig(installPath)
            ? ValidRhiPeakNits(ReadIniSection(installPath).GetValueOrDefault(RhiPeakNitsKey)) : null;

    internal static bool WriteRhiPeakNits(string installPath, int nits)
    {
        if (!IsInstalledIn(installPath)) return false;
        var value = NormalizePeakNits(nits).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var root = NrNexusBridgeInstall.InstalledRoot(installPath);
        bool bridge = NrNexusBridgeInstall.IsPresent(root);
        if (bridge && !HasPeakNitsConfig(root)) return false;
        // The Carrier consumes this value. A matching Carrier alone does not mean
        // that the copy in the game's INI was cleared when switching back to Auto.
        bool Matches(string folder)
        {
            var current = ReadLocalSection(folder, throwOnError: true).GetValueOrDefault(RhiPeakNitsKey);
            return current == value || (current == null && value == "0");
        }
        try
        {
            if (Matches(root) && (!bridge || Matches(Path.Combine(root, NrNexusBridgeInstall.Carrier)))) return true;
            return WriteIniValues(root, new Dictionary<string, string?> { [RhiPeakNitsKey] = value })
                && ReadRhiPeakNits(root) == value && (!bridge || Matches(root));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[NrNexusService.WriteRhiPeakNits] Could not verify peak brightness: {ex.Message}");
            return false;
        }
    }

    /// <summary>Reads key=value pairs from the <c>[RenoDX.DLSS5]</c> section of <c>reshade.ini</c>.</summary>
    public static Dictionary<string, string> ReadIniSection(string installPath)
    {
        if (!NrNexusBridgeInstall.IsPresent(installPath)) return ReadLocalSection(installPath);
        try { return NrNexusBridgeInstall.ReadConfig(installPath); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            CrashReporter.Log($"[NrNexusService.ReadIniSection] Bridge config unavailable: {e.Message}");
            return new(StringComparer.OrdinalIgnoreCase);
        }
    }

    internal static Dictionary<string, string> ReadLocalSection(string installPath, bool throwOnError = false)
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
        catch (Exception ex) when (!throwOnError && (ex is IOException or UnauthorizedAccessException))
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
            if (NrNexusBridgeInstall.HasLayout(installPath))
            {
                NrNexusBridgeInstall.WriteConfig(installPath, values, message => CrashReporter.Log(message));
                return true;
            }
            var lines = File.Exists(iniPath) ? File.ReadAllLines(iniPath).ToList() : new List<string>();
            foreach (var (key, value) in values) EditSection(lines, key, value);
            FileHelper.WriteAllTextAtomic(iniPath, string.Join("\r\n", lines) + "\r\n", "NrNexusService.WriteIniValues");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            CrashReporter.Log($"[NrNexusService.WriteIniValues] Failed writing {string.Join(", ", values.Keys)} to '{iniPath}' — {ex.Message}");
            return false;
        }
    }

    /// <summary>Sets one key of the <c>[RenoDX.DLSS5]</c> section in the file's lines, or removes it (null).</summary>
    internal static void EditSection(List<string> lines, string key, string? value, string section = IniSection)
    {
        int secStart = -1, secEnd = lines.Count;
        for (int i = 0; i < lines.Count; i++)
        {
            var t = lines[i].Trim();
            if (!t.StartsWith('[') || !t.EndsWith(']')) continue;
            if (secStart >= 0) { secEnd = i; break; }
            if (t[1..^1].Trim().Equals(section, StringComparison.OrdinalIgnoreCase)) secStart = i;
        }

        if (secStart < 0)
        {
            if (value == null) return;
            if (lines.Count > 0 && !string.IsNullOrWhiteSpace(lines[^1])) lines.Add("");
            lines.Add($"[{section}]");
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
