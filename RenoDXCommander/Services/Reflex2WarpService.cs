// Reflex2WarpService.cs — Reflex2Warp (JeanueOW/reflex2warp, MIT): NVIDIA Reflex 2 Frame Warp ("Latewarp", NGX feature 15)
// for DirectX 12 games with DLSS, as a ReShade add-on. 64-bit, GeForce RTX, ReShade 6.8+ (add-on API 20). What goes where:
//
//   reflex2warp.addon64       → ReShade's add-on folder (GetAddonDeployPath)
//   reflex2warp_input.exe     → beside the add-on (it reads the mouse; the add-on looks next to its own file)
//   Reflex2Warp.ini           → beside the add-on: written by the add-on ([Reflex2Warp]), kept on updates
//   Reflex2Warp-LICENSE.txt, Reflex2Warp-THIRD_PARTY_NOTICES.md (MIT: kept with the program), rhi-reflex2warp.txt (RHI's marker)
//   nvngx_latewarp.dll        → the folder of the game's nvngx_dlss.dll: NGX looks for it only there, when the game starts.
//
// nvngx_latewarp.dll is NVIDIA's and isn't in the release. It must be 310.7.0 (the build the author tests with):
// FrameWarp's 310.2.0 has no Latewarp.MatrixBuffer input, which Reflex2Warp drives nearly every warp with, so the two
// components keep separate copies. RHI downloads it from a pinned link and uses it only when its SHA256 matches (the hash
// chasmlol/reflex2-warp-lab documents for the file in THE FINALS' Steam depot). A .original sentinel beside it marks it as
// RHI's; it isn't in rhi_install.txt because it belongs to the DLSS folder, not to the install folder (a folder move
// leaves it, and the next refresh puts it beside the DLSS the game uses then).

using System.Diagnostics;
using System.IO.Compression;
using RenoDXCommander.Models;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.Services;

public class Reflex2WarpService
{
    private const string LatestApiUrl = "https://api.github.com/repos/JeanueOW/reflex2warp/releases/latest";
    public  const string RepoUrl      = "https://github.com/JeanueOW/reflex2warp";
    public  const string ReleasesUrl  = RepoUrl + "/releases";

    public const string Component    = "Reflex2Warp";
    public const string Addon64      = "reflex2warp.addon64";
    public const string HelperExe    = "reflex2warp_input.exe";
    public const string IniName      = "Reflex2Warp.ini";
    public const string IniSection   = "Reflex2Warp";
    public const string MarkerName   = "rhi-reflex2warp.txt";
    public const string LicenseName  = "Reflex2Warp-LICENSE.txt";
    public const string NoticesName  = "Reflex2Warp-THIRD_PARTY_NOTICES.md";
    public const string LatewarpDll  = "nvngx_latewarp.dll";

    /// <summary>The first ReShade with add-on API 20, which the add-on asks for (older ones refuse to load it).</summary>
    public static readonly Version MinReShade = new(6, 8, 0);

    /// <summary>NVIDIA Latewarp 310.7.0.0: where RHI gets it and the DLL's SHA256.</summary>
    public const string DefaultLatewarpUrl = "https://github.com/zeozeozeo/nvngx-latewarp-dll/releases/download/v1/nvngx_latewarp.dll";
    public const string DefaultLatewarpSha256 = "4CD075C1602458F731480DB39C8C84965FB15C36E77C5ECC3304A6C199A893D2";

    // Manifest overrides (componentUrls "reflex2Latewarp" / "reflex2LatewarpSha256"), set at startup; null = the defaults
    private static string? _latewarpUrlOverride;
    private static string? _latewarpSha256Override;
    public static string LatewarpUrl => _latewarpUrlOverride ?? DefaultLatewarpUrl;
    public static string LatewarpSha256 => _latewarpSha256Override ?? DefaultLatewarpSha256;

    /// <summary>
    /// Manifest componentUrls: "reflex2Latewarp" (an https link to the DLL or a zip with it) and "reflex2LatewarpSha256".
    /// Both are needed to move to another source; a missing or non-https value keeps the default. Applied in all three init paths.
    /// </summary>
    public static void ApplyManifestUrls(IReadOnlyDictionary<string, string>? urls)
    {
        string? url = null, sha = null;
        if (urls != null)
        {
            urls.TryGetValue("reflex2Latewarp", out url);
            urls.TryGetValue("reflex2LatewarpSha256", out sha);
        }
        bool valid = url != null && url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                     && sha != null && sha.Trim().Length == 64 && sha.Trim().All(Uri.IsHexDigit);
        _latewarpUrlOverride = valid ? url!.Trim() : null;
        _latewarpSha256Override = valid ? sha!.Trim().ToUpperInvariant() : null;
    }

    // Release zip name → the name in the staging and add-on folders (README*.md is left out)
    private static readonly (string Entry, string Name)[] Files =
    {
        ("reflex2warp.addon64", Addon64), ("reflex2warp_input.exe", HelperExe),
        ("LICENSE", LicenseName), ("THIRD_PARTY_NOTICES.md", NoticesName),
    };

    /// <summary>The staged name for a release zip entry ("reflex2warp.addon64", at the top or in one folder), or null when it isn't deployed.</summary>
    public static string? StagedNameFor(string entryPath)
    {
        var parts = entryPath.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is 0 or > 2 || entryPath.EndsWith('/')) return null;
        return Files.FirstOrDefault(f => f.Entry.Equals(parts[^1], StringComparison.OrdinalIgnoreCase)).Name;
    }

    private readonly HttpClient      _http;
    private readonly IGitHubReleaseClient _releases;
    private readonly ICrashReporter  _crashReporter;
    private readonly SemaphoreSlim   _stageLock = new(1, 1);
    private readonly SemaphoreSlim   _latewarpLock = new(1, 1);
    private string? _latestTag;
    private string? _assetUrl;

    public static string StagingDir { get; } = RhiPaths.Combine("reflex2warp");
    /// <summary>The hash-checked Latewarp download (HSF uses the same file for its Reflex 2).</summary>
    public static string LatewarpStaged => RhiPaths.Combine("reflex2warp-latewarp", LatewarpDll);

    public Reflex2WarpService(HttpClient http, ICrashReporter crashReporter, IGitHubReleaseClient releases)
    {
        _http = http;
        _releases = releases;
        _crashReporter = crashReporter;
    }

    // ── Staging ───────────────────────────────────────────────────────────────

    private static string VersionFile => Path.Combine(StagingDir, "version.txt");

    public bool IsStagingReady => Files.All(f => File.Exists(Path.Combine(StagingDir, f.Name)));

    /// <summary>Staged release ("0.7.4"), or null.</summary>
    public string? StagedVersion
    {
        get
        {
            try { return IsStagingReady && File.Exists(VersionFile) ? File.ReadAllText(VersionFile).Trim() : null; }
            catch (IOException) { return null; }
        }
    }

    public string? LatestVersion => _latestTag == null ? null : FrameWarpService.VersionFromTag(_latestTag);
    public string? LastError { get; private set; }

    /// <summary>A newer release than the staged one (never an older one: see PulledReleases).</summary>
    public bool HasUpdate => LatestVersion != null && IsStagingReady
        && !string.Equals(StagedVersion, LatestVersion, StringComparison.OrdinalIgnoreCase)
        && !PulledReleases.Holds(Component, StagedVersion, LatestVersion);

    /// <summary>Reads the latest release (ETag-cached; GitHub leaves the dev-* pre-releases out): its reflex2warp-*.zip asset.</summary>
    public async Task<bool> CheckForUpdateAsync(bool forceRefresh = false)
    {
        try
        {
            var release = await _releases.GetReleaseAsync(LatestApiUrl, forceRefresh).ConfigureAwait(false);
            if (release == null) { _crashReporter.Log("[Reflex2WarpService.CheckForUpdate] Release request failed"); return false; }
            string? tag = release.Tag.Length > 0 ? release.Tag : null;
            string? url = release.FindAsset(GitHubReleaseClient.StartsAndEndsWith("reflex2warp-", ".zip"))?.Url;
            if (tag == null || string.IsNullOrEmpty(url))
            {
                _crashReporter.Log($"[Reflex2WarpService.CheckForUpdate] No reflex2warp zip in the latest release (tag={tag ?? "null"})");
                return false;
            }
            _latestTag = tag; _assetUrl = url;
            _crashReporter.Log($"[Reflex2WarpService.CheckForUpdate] Latest {LatestVersion}; staged {StagedVersion ?? "(none)"}");
            return true;
        }
        catch (IOException ex)
        {
            _crashReporter.Log($"[Reflex2WarpService.CheckForUpdate] {ex.Message}");
            return false;
        }
    }

    /// <summary>Downloads and stages the latest release when missing or older; the staged copy is only replaced by a complete one.</summary>
    public async Task<bool> EnsureStagingAsync()
    {
        await _stageLock.WaitAsync().ConfigureAwait(false);
        try
        {
            LastError = null;
            if (IsStagingReady && !HasUpdate) return true;
            if (_latestTag == null) await CheckForUpdateAsync().ConfigureAwait(false);
            var url = _assetUrl;
            var version = LatestVersion;
            if (url == null || version == null)
            {
                if (!IsStagingReady) LastError = L("Couldn't find Reflex2Warp's latest release on GitHub. Try again later.");
                return IsStagingReady;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(StagingDir)!);
            var zipPath = StagingDir + ".zip.tmp";
            var newDir = StagingDir + ".new";
            var previous = StagedVersion;
            try
            {
                if (await DownloadAsync(url, zipPath).ConfigureAwait(false) is { } status)
                {
                    if (!IsStagingReady) LastError = L("Couldn't download Reflex2Warp (HTTP {0}).", status);
                    return IsStagingReady;
                }
                if (Directory.Exists(newDir)) Directory.Delete(newDir, recursive: true);
                Directory.CreateDirectory(newDir);
                using (var zip = ZipFile.OpenRead(zipPath))
                    foreach (var entry in zip.Entries)
                        if (StagedNameFor(entry.FullName) is { } name) // one of our four fixed names, never the entry's path
                            entry.ExtractToFile(Path.Combine(newDir, name), overwrite: true);
                if (!Files.All(f => File.Exists(Path.Combine(newDir, f.Name))))
                {
                    _crashReporter.Log($"[Reflex2WarpService.EnsureStaging] {version} is missing files — keeping the current copy");
                    if (!IsStagingReady) LastError = L("Reflex2Warp's download is missing files. Try again later.");
                    return IsStagingReady;
                }
                File.WriteAllText(Path.Combine(newDir, "version.txt"), version);
                if (Directory.Exists(StagingDir)) Directory.Delete(StagingDir, recursive: true);
                Directory.Move(newDir, StagingDir);
                _crashReporter.Log($"[Reflex2WarpService.EnsureStaging] Staged {version} (was {previous ?? "none"})");
                // Both files are unsigned and the helper reads raw mouse input: antivirus may delete them
                if (!await AntivirusGuard.VerifyStagedAsync(Component, version,
                        new[] { Path.Combine(StagingDir, Addon64), Path.Combine(StagingDir, HelperExe) }).ConfigureAwait(false))
                {
                    LastError = L("Your antivirus removed Reflex2Warp's files right after the download.");
                    return false;
                }
                UpdateHistory.Record("Experimental", "Reflex2Warp", previous, version); // Component Updates window (skipped on first download)
                return true;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException
                                          or UnauthorizedAccessException or InvalidDataException)
            {
                _crashReporter.Log($"[Reflex2WarpService.EnsureStaging] Failed — {ex.Message}");
                if (AntivirusGuard.IsVirusError(ex)) AntivirusGuard.Report(Component, version, Path.Combine(StagingDir, HelperExe));
                if (!IsStagingReady) LastError = L("Couldn't download Reflex2Warp: {0}", ex.Message);
                return IsStagingReady;
            }
            finally
            {
                try
                {
                    if (File.Exists(zipPath)) File.Delete(zipPath);
                    if (Directory.Exists(newDir)) Directory.Delete(newDir, recursive: true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                { _crashReporter.Log($"[Reflex2WarpService.EnsureStaging] Temp cleanup failed — {ex.Message}"); }
            }
        }
        finally { _stageLock.Release(); }
    }

    /// <summary>Downloads to a file. Returns the HTTP status when it isn't a success, else null.</summary>
    private async Task<int?> DownloadAsync(string url, string path)
    {
        using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            _crashReporter.Log($"[Reflex2WarpService.Download] HTTP {(int)response.StatusCode} for {url}");
            return (int)response.StatusCode;
        }
        await using var net = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
        await using var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1024 * 1024, useAsync: true);
        await net.CopyToAsync(file).ConfigureAwait(false);
        return null;
    }

    /// <summary>Downloads nvngx_latewarp.dll once and keeps it only when the SHA256 matches. Returns an error, or null.</summary>
    public async Task<string?> EnsureLatewarpStagedAsync()
    {
        await _latewarpLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var dest = LatewarpStaged;
            if (IsExpectedLatewarp(dest)) return null;
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            var tmp = dest + ".download";
            var candidate = dest + ".new";
            try
            {
                if (await DownloadAsync(LatewarpUrl, tmp).ConfigureAwait(false) is { } status)
                    return L("Couldn't download NVIDIA Latewarp (HTTP {0}).", status);
                bool isZip;
                using (var fs = File.OpenRead(tmp)) isZip = fs.ReadByte() == 'P' && fs.ReadByte() == 'K';
                if (isZip)
                {
                    using var zip = ZipFile.OpenRead(tmp);
                    var entry = zip.Entries.FirstOrDefault(e => e.Name.Equals(LatewarpDll, StringComparison.OrdinalIgnoreCase));
                    if (entry == null) return L("The NVIDIA Latewarp download has no nvngx_latewarp.dll.");
                    entry.ExtractToFile(candidate, overwrite: true);
                }
                else File.Copy(tmp, candidate, overwrite: true);
                var sha = FrameWarpService.Sha256Of(candidate);
                if (sha != LatewarpSha256)
                {
                    _crashReporter.Log($"[Reflex2WarpService.EnsureLatewarp] SHA256 {sha} doesn't match {LatewarpSha256} — not used");
                    return L("The downloaded nvngx_latewarp.dll isn't the expected NVIDIA build, so RHI didn't use it.");
                }
                File.Move(candidate, dest, overwrite: true);
                _crashReporter.Log("[Reflex2WarpService.EnsureLatewarp] Staged nvngx_latewarp.dll (hash verified)");
                return null;
            }
            finally { TryDelete(tmp); TryDelete(candidate); }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException
                                      or UnauthorizedAccessException or InvalidDataException)
        {
            _crashReporter.Log($"[Reflex2WarpService.EnsureLatewarp] Failed — {ex.Message}");
            return L("Couldn't download NVIDIA Latewarp: {0}", ex.Message);
        }
        finally { _latewarpLock.Release(); }
    }

    // ── Game folder ───────────────────────────────────────────────────────────

    public static string AddonDir(string installPath) => ModInstallService.GetAddonDeployPath(installPath);
    public static string IniPath(string installPath) => Path.Combine(AddonDir(installPath), IniName);
    private static string MarkerPath(string installPath) => Path.Combine(AddonDir(installPath), MarkerName);

    /// <summary>The add-on is in this game's add-on folder (by RHI or by hand).</summary>
    public static bool IsInstalledIn(string installPath) =>
        !string.IsNullOrEmpty(installPath) && File.Exists(Path.Combine(AddonDir(installPath), Addon64));

    /// <summary>RHI installed it here (it has a record).</summary>
    public static bool IsRhiInstalled(string installPath) =>
        !string.IsNullOrEmpty(installPath) && RhiInstallManifest.GetComponentFiles(installPath, Component).Count > 0;

    public static string? InstalledVersion(string installPath) => MarkerValue(installPath, "version");

    private static string? MarkerValue(string installPath, string key)
    {
        try
        {
            var p = MarkerPath(installPath);
            if (!File.Exists(p)) return null;
            foreach (var line in File.ReadAllLines(p))
                if (line.StartsWith(key + "=", StringComparison.OrdinalIgnoreCase) && line.Length > key.Length + 1)
                    return line[(key.Length + 1)..].Trim();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { CrashReporter.Log($"[Reflex2WarpService.MarkerValue] '{installPath}' — {ex.Message}"); }
        return null;
    }

    /// <summary>
    /// The folders nvngx_latewarp.dll belongs in: the one with the DLSS file RHI found for the game (Super Resolution, else
    /// Ray Reconstruction), and the install folder when it has its own nvngx_dlss.dll too. Empty = no DLSS in the game.
    /// </summary>
    public static IReadOnlyList<string> DlssFolders(string installPath, string? dlssPath, string? dlssdPath)
    {
        var dirs = new List<string>();
        void Add(string? dir)
        {
            if (string.IsNullOrEmpty(dir)) return;
            dir = dir.Replace('/', '\\').TrimEnd('\\');
            if (!dirs.Contains(dir, StringComparer.OrdinalIgnoreCase)) dirs.Add(dir);
        }
        Add(Path.GetDirectoryName(dlssPath ?? dlssdPath));
        if (!string.IsNullOrEmpty(installPath) && File.Exists(Path.Combine(installPath, "nvngx_dlss.dll"))) Add(installPath);
        return dirs;
    }

    /// <summary>The expected Latewarp build is in every one of the folders.</summary>
    public static bool HasLatewarp(IReadOnlyList<string> dlssFolders) =>
        dlssFolders.Count > 0 && dlssFolders.All(d => IsExpectedLatewarp(Path.Combine(d, LatewarpDll)));

    public static bool IsExpectedLatewarp(string path)
    {
        try { return File.Exists(path) && FrameWarpService.Sha256Of(path) == LatewarpSha256; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[Reflex2WarpService.IsExpectedLatewarp] '{path}' — {ex.Message}");
            return false;
        }
    }

    /// <summary>False when the version is known and older than <see cref="MinReShade"/> ("6.3.3", "6.7.3 (No Addons)").</summary>
    public static bool ReShadeNewEnough(string? version)
    {
        var number = (version ?? "").Trim().TrimStart('v', 'V').Split(' ', '-')[0];
        return !Version.TryParse(number, out var v) || new Version(v.Major, v.Minor) >= new Version(MinReShade.Major, MinReShade.Minor);
    }

    /// <summary>Stops mouse helpers left running from this game's add-on folder (they lock their exe; they only serve the game).</summary>
    private void StopHelpers(string installPath)
    {
        var exe = Path.Combine(AddonDir(installPath), HelperExe);
        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(HelperExe)))
        {
            try
            {
                if (!string.Equals(p.MainModule?.FileName, exe, StringComparison.OrdinalIgnoreCase)) continue;
                p.Kill();
                p.WaitForExit(5000);
                _crashReporter.Log($"[Reflex2WarpService.StopHelpers] Stopped a mouse helper left running: '{exe}'");
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
            { _crashReporter.Log($"[Reflex2WarpService.StopHelpers] {ex.Message}"); }
            finally { p.Dispose(); }
        }
    }

    /// <summary>
    /// Installs the staged release and puts Latewarp beside the game's DLSS. Files RHI didn't put there are backed up;
    /// Reflex2Warp.ini is left alone. Throws IOException / UnauthorizedAccessException on write failures.
    /// </summary>
    public void Install(string installPath, IReadOnlyList<string> dlssFolders)
    {
        if (!IsStagingReady) throw new InvalidOperationException("Reflex2Warp isn't downloaded");
        var addonDir = AddonDir(installPath);
        Directory.CreateDirectory(addonDir);
        StopHelpers(installPath);
        bool ours = IsRhiInstalled(installPath);
        // Recorded first, so a copy that fails halfway can still be removed
        RhiInstallManifest.SetComponent(installPath, Component, Files.Select(f => f.Name).Append(MarkerName));
        foreach (var (_, name) in Files)
        {
            var dest = Path.Combine(addonDir, name);
            if (!ours && name is (Addon64 or HelperExe)) AuxInstallService.SentinelBackupReplacingOwn(dest, existingIsRhiCopy: false);
            File.Copy(Path.Combine(StagingDir, name), dest, overwrite: true);
        }
        File.WriteAllLines(MarkerPath(installPath), new[]
        {
            $"version={StagedVersion}",
            $"latewarp={string.Join("|", dlssFolders)}",
        });
        DeployLatewarp(dlssFolders);
        _crashReporter.Log($"[Reflex2WarpService.Install] {StagedVersion} → '{addonDir}' (Latewarp: {string.Join(", ", dlssFolders)})");
    }

    /// <summary>Copies Latewarp into each folder that doesn't have the expected build; a different one there is kept as .original.</summary>
    private void DeployLatewarp(IReadOnlyList<string> dlssFolders)
    {
        foreach (var dir in dlssFolders)
        {
            var dest = Path.Combine(dir, LatewarpDll);
            if (IsExpectedLatewarp(dest)) continue; // RHI's, or put there by hand
            AuxInstallService.SentinelBackup(dest);
            File.Copy(LatewarpStaged, dest, overwrite: true);
            _crashReporter.Log($"[Reflex2WarpService.DeployLatewarp] → '{dest}'");
        }
    }

    /// <summary>
    /// Brings an RHI install up to the staged release, and puts Latewarp back when it's missing (a game update, or DLSS in
    /// another folder now). False when nothing changed or files are in use.
    /// </summary>
    public async Task<bool> UpdateInstalledAsync(string installPath, IReadOnlyList<string> dlssFolders)
    {
        if (!IsStagingReady || !IsRhiInstalled(installPath)) return false;
        try
        {
            bool latewarpOk = dlssFolders.Count == 0 || HasLatewarp(dlssFolders);
            var addon = Path.Combine(AddonDir(installPath), Addon64);
            if (latewarpOk && string.Equals(InstalledVersion(installPath), StagedVersion, StringComparison.OrdinalIgnoreCase)
                && File.Exists(addon) && File.Exists(Path.Combine(AddonDir(installPath), HelperExe))
                && VulkanLayerService.FilesIdentical(Path.Combine(StagingDir, Addon64), addon))
                return false;
            if (!latewarpOk && await EnsureLatewarpStagedAsync().ConfigureAwait(false) is { } error)
            {
                _crashReporter.Log($"[Reflex2WarpService.UpdateInstalled] '{installPath}' — {error}");
                return false;
            }
            Install(installPath, dlssFolders);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _crashReporter.Log($"[Reflex2WarpService.UpdateInstalled] '{installPath}' not updated (game running?) — {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Removes the add-on, its helper, settings and RHI's files (restoring files it replaced), and Latewarp from the DLSS
    /// folders where RHI put it (the sentinel beside it says so; one that was there before stays).
    /// </summary>
    public void Uninstall(string installPath, IReadOnlyList<string> dlssFolders)
    {
        if (string.IsNullOrEmpty(installPath)) return;
        var addonDir = AddonDir(installPath);
        var recorded = (MarkerValue(installPath, "latewarp") ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries);
        StopHelpers(installPath);
        foreach (var dir in dlssFolders.Concat(recorded).Distinct(StringComparer.OrdinalIgnoreCase))
            AuxInstallService.SentinelRestore(Path.Combine(dir, LatewarpDll));
        foreach (var name in Files.Select(f => f.Name).Append(IniName).Append(MarkerName)) TryDelete(Path.Combine(addonDir, name));
        AuxInstallService.SentinelRestore(Path.Combine(addonDir, Addon64));
        AuxInstallService.SentinelRestore(Path.Combine(addonDir, HelperExe));
        RhiInstallManifest.RemoveComponent(installPath, Component);
        _crashReporter.Log($"[Reflex2WarpService.Uninstall] Removed from '{addonDir}'");
    }

    private void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { _crashReporter.Log($"[Reflex2WarpService.TryDelete] '{path}' — {ex.Message}"); }
    }
}
