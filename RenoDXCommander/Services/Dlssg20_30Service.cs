using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.Services;

/// <summary>
/// Manages the DLSSG for SM86 component (dlssg_for_sm86, GitHub: sdli1995/dlssg_for_sm86).
///
/// Since 0.4.0 the mod is a package, not a single DLL. A game needs, next to its rendering EXE:
///   • exactly one proxy DLL — version.dll (first choice) or one of alternatives\*.dll.
///     Each name is its own build that forwards to the system DLL of the same name,
///     so a proxy must never be renamed to another name;
///   • dlssg_sm86.ini;
///   • the dlssg_sm86\ folder (backend, kernel packs, bundled DLSS-G runtime, XeSS-FG, SR).
///
/// The release zip is staged under %LocalAppData%\RHI\dlssg2030\pkg (docs and readmes skipped).
/// Every file deployed into dlssg_sm86\ is listed in dlssg_sm86\rhi_install.txt so updates can
/// remove files a new release dropped; uninstall removes the whole dlssg_sm86\ folder (the mod's
/// own logs live there too) plus the ini, and restores the proxy slot via the sentinel pattern.
/// </summary>
public partial class Dlssg20_30Service
{
    // ── Constants ─────────────────────────────────────────────────────────────

    private const string RepoOwner     = "sdli1995";
    private const string RepoName      = "dlssg_for_sm86";
    private const string LatestApiUrl  = $"https://api.github.com/repos/{RepoOwner}/{RepoName}/releases/latest";

    public const string IniFileName    = "dlssg_sm86.ini";
    public const string ModFolderName  = "dlssg_sm86";
    public const string LogRelPath     = @"dlssg_sm86\logs\dlssg_sm86.log";
    private const string TrackingFile  = "rhi_install.txt";
    /// <summary>In dlssg_sm86: SHA-256 of the proxy RHI deployed. The proxies have no version info, so this tells them from another mod's DLL.</summary>
    private const string ProxyHashFile = "rhi_proxy.sha256";

    /// <summary>
    /// Proxy names in the order the mod's README says to try them. version.dll ships at the
    /// package root; the rest come from alternatives\. dxgi/d3d12 are render-path proxies
    /// (last resort, never both, not loaded by Vulkan games).
    /// </summary>
    public static readonly string[] ProxyNames =
    {
        "version.dll", "winmm.dll", "dbghelp.dll", "dinput8.dll", "dxgi.dll", "d3d12.dll",
    };

    /// <summary>Files that must be staged for an install to work.</summary>
    private static readonly string[] RequiredModFiles =
    {
        @"backend\sm86_backend.dll", @"kernels\fg_kernels.dll", @"runtime\nvngx_dlssg.dll",
    };

    // ── Instance state ─────────────────────────────────────────────────────────

    private readonly HttpClient      _http;
    private readonly IGitHubReleaseClient _releases;
    private readonly ICrashReporter  _crashReporter;
    private readonly string          _stagingDir;
    private readonly string          _pkgDir;
    private readonly string          _versionFile;
    private string?                  _latestAssetUrl;

    public Dlssg20_30Service(HttpClient http, ICrashReporter crashReporter, IGitHubReleaseClient releases)
        : this(http, crashReporter, releases, RhiPaths.Combine("dlssg2030")) { }

    internal Dlssg20_30Service(HttpClient http, ICrashReporter crashReporter, IGitHubReleaseClient releases, string stagingDir)
    {
        _http          = http;
        _releases     = releases;
        _crashReporter = crashReporter;
        _stagingDir    = stagingDir;
        _pkgDir        = Path.Combine(_stagingDir, "pkg");
        _versionFile   = Path.Combine(_stagingDir, "version.txt");
    }

    private static bool PackageReady(string root)
    {
        static bool Present(string file) => new FileInfo(file) is { Exists: true, Length: > 0 };
        return Present(Path.Combine(root, "version.dll")) && Present(Path.Combine(root, IniFileName))
            && RequiredModFiles.All(f => Present(Path.Combine(root, ModFolderName, f)));
    }

    public bool IsStagingReady => PackageReady(_pkgDir);

    /// <summary>Release tag of the staged package (e.g. "0.4.1"), or null if not staged.</summary>
    public string? StagedVersion => IsStagingReady && File.Exists(_versionFile)
        ? File.ReadAllText(_versionFile).Trim() : null;

    public bool     HasUpdate     { get; private set; }
    public string?  LatestVersion { get; private set; }

    // ── Detection ─────────────────────────────────────────────────────────────

    public bool IsInstalledIn(string installPath, string? installedAs)
        => !string.IsNullOrEmpty(installPath) && !string.IsNullOrEmpty(installedAs)
        && SlotPath(installPath, installedAs) is { } slot
        && (File.Exists(slot) || File.Exists(slot + ".original"));

    /// <summary>A proxy name, or its &lt;name&gt;Hooked.dll form (loaded by ASI Loader installed as that name).</summary>
    public static bool IsSupportedProxyName(string? name)
        => !string.IsNullOrEmpty(name) && ProxyNames.Contains(HookedDllNames.BaseOf(name), StringComparer.OrdinalIgnoreCase);

    // ── Staging ───────────────────────────────────────────────────────────────

    public async Task CheckForUpdateAsync()
    {
        var tag = await FetchLatestReleaseAsync().ConfigureAwait(false);
        if (string.IsNullOrEmpty(tag)) return;

        LatestVersion = tag;
        var current = StagedVersion;
        HasUpdate = !string.Equals(current, tag, StringComparison.OrdinalIgnoreCase)
            // Retain the key for existing Keep / Roll back decisions.
            && !PulledReleases.Holds("20/30 FG Unlock", current, tag);
        _crashReporter.Log($"[Dlssg20_30Service.CheckForUpdate] Staged={current ?? "(none)"}, Latest={tag}, HasUpdate={HasUpdate}");
    }

    public async Task EnsureStagingAsync(IProgress<(string message, double percent)>? progress = null)
    {
        await _stageLock.WaitAsync().ConfigureAwait(false);
        try { await StageCoreAsync(progress).ConfigureAwait(false); }
        finally { _stageLock.Release(); }
    }

    private async Task StageCoreAsync(IProgress<(string message, double percent)>? progress)
    {
        if (IsStagingReady && !HasUpdate)
        {
            _crashReporter.Log("[Dlssg20_30Service.EnsureStaging] Already up to date");
            return;
        }

        Directory.CreateDirectory(_stagingDir);

        if (_latestAssetUrl == null || LatestVersion == null)
            await FetchLatestReleaseAsync().ConfigureAwait(false);
        var tag = LatestVersion;
        var url = _latestAssetUrl;
        if (string.IsNullOrEmpty(tag) || string.IsNullOrEmpty(url))
        {
            _crashReporter.Log("[Dlssg20_30Service.EnsureStaging] Could not resolve the latest release package");
            return;
        }

        var previous = File.Exists(_versionFile) ? File.ReadAllText(_versionFile).Trim() : null;
        var zipPath  = Path.Combine(_stagingDir, "package.zip.tmp");
        var newPkg   = Path.Combine(_stagingDir, "pkg.new");
        try
        {
            progress?.Report((L("Downloading DLSSG for SM86..."), 10));
            using (var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false))
            {
                if (!response.IsSuccessStatusCode)
                {
                    _crashReporter.Log($"[Dlssg20_30Service.EnsureStaging] HTTP {(int)response.StatusCode} for {url}");
                    return;
                }
                await using var net  = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
                await using var file = new FileStream(zipPath, FileMode.Create, FileAccess.Write, FileShare.None,
                    bufferSize: 1024 * 1024, useAsync: true);
                await net.CopyToAsync(file).ConfigureAwait(false);
            }

            progress?.Report((L("Extracting DLSSG for SM86..."), 70));
            if (Directory.Exists(newPkg)) Directory.Delete(newPkg, recursive: true);
            Directory.CreateDirectory(newPkg);
            int extracted = 0;
            using (var zip = ZipFile.OpenRead(zipPath))
            {
                foreach (var entry in zip.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name)) continue; // directory entry
                    if (!IsRuntimeFile(entry.FullName)) continue;
                    var dest = FileHelper.SafeCombine(newPkg, entry.FullName);
                    if (dest == null)
                    {
                        _crashReporter.Log($"[Dlssg20_30Service.EnsureStaging] Skipped unsafe entry '{entry.FullName}'");
                        continue;
                    }
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    entry.ExtractToFile(dest, overwrite: true);
                    extracted++;
                }
            }

            // Validate before swapping in, so a bad download never replaces a working package
            bool valid = PackageReady(newPkg);
            if (!valid)
            {
                _crashReporter.Log($"[Dlssg20_30Service.EnsureStaging] Package {tag} is missing required files — keeping the current one");
                Directory.Delete(newPkg, recursive: true);
                return;
            }

            lock (_deployLock)
            {
                if (Directory.Exists(_pkgDir)) Directory.Delete(_pkgDir, recursive: true);
                Directory.Move(newPkg, _pkgDir);
                File.WriteAllText(_versionFile, tag);
                // Keep pre-0.4 loose version.dll as evidence for older installations.
                LatestVersion = tag;
                HasUpdate = false;
            }
            _crashReporter.Log($"[Dlssg20_30Service.EnsureStaging] Staged {tag} ({extracted} files)");
            progress?.Report((L("DLSSG for SM86 ready"), 100));

            try
            {
                App.Services.GetRequiredService<IUpdateLogService>().Record(new Models.UpdateLogEntry
                {
                    Timestamp     = DateTime.UtcNow,
                    Category      = "DLSSG for SM86",
                    ComponentName = "DLSSG for SM86",
                    OldVersion    = previous,
                    NewVersion    = tag,
                    SizeBytes     = new FileInfo(zipPath).Length,
                });
            }
            catch (Exception ex) { _crashReporter.Log($"[Dlssg20_30Service.EnsureStaging] Update log failed — {ex.Message}"); }
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[Dlssg20_30Service.EnsureStaging] Failed — {ex.Message}");
        }
        finally
        {
            try { if (File.Exists(zipPath)) File.Delete(zipPath); }
            catch (IOException ex) { _crashReporter.Log($"[Dlssg20_30Service.EnsureStaging] Could not delete temp zip — {ex.Message}"); }
            try { if (Directory.Exists(newPkg)) Directory.Delete(newPkg, recursive: true); }
            catch (IOException ex) { _crashReporter.Log($"[Dlssg20_30Service.EnsureStaging] Could not delete temp folder — {ex.Message}"); }
        }
    }

    /// <summary>
    /// True for the files a game needs: the root proxy, the ini, the alternative proxies and
    /// everything under dlssg_sm86\ (except its logs). Docs, readmes and build metadata are skipped.
    /// </summary>
    private static bool IsRuntimeFile(string entryPath)
    {
        var p = entryPath.Replace('\\', '/');
        if (p.Equals("version.dll", StringComparison.OrdinalIgnoreCase)) return true;
        if (p.Equals(IniFileName, StringComparison.OrdinalIgnoreCase)) return true;
        if (p.StartsWith("alternatives/", StringComparison.OrdinalIgnoreCase))
            return p.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);
        if (p.StartsWith(ModFolderName + "/", StringComparison.OrdinalIgnoreCase))
            return !p.StartsWith(ModFolderName + "/logs/", StringComparison.OrdinalIgnoreCase)
                && !p.EndsWith(".md", StringComparison.OrdinalIgnoreCase);
        return false;
    }

    private string? StagedProxyPath(string dllName) => StagedProxyRelPath(dllName) is { } rel ? Path.Combine(_pkgDir, rel) : null;

    /// <summary>Package-relative build for a proxy name. A hooked name uses its base name's build (versionHooked.dll → version.dll).</summary>
    public static string? StagedProxyRelPath(string dllName)
    {
        if (!IsSupportedProxyName(dllName)) return null;
        var baseName = HookedDllNames.BaseOf(dllName);
        return baseName.Equals("version.dll", StringComparison.OrdinalIgnoreCase)
            ? "version.dll"
            : Path.Combine("alternatives", baseName);
    }

    // ── Install / Update ──────────────────────────────────────────────────────

    /// <summary>
    /// True when the game's copy differs from the staged package: proxy, mod folder files or
    /// tracking list. Catches installs from before 0.4.0 (no dlssg_sm86\ folder) and games that
    /// missed an update (e.g. running at the time).
    /// </summary>
    public bool NeedsUpdate(string installPath, string installedAs)
    {
        if (!IsStagingReady || string.IsNullOrEmpty(installPath)) return false;
        if (!IsSupportedProxyName(installedAs)) return true;
        try
        {
            if (SlotPath(installPath, installedAs) is not { } slot) return false;
            if (!SameFile(StagedProxyPath(installedAs)!, slot)) return true;
            var stagedMod = Path.Combine(_pkgDir, ModFolderName);
            var gameMod   = Path.Combine(installPath, ModFolderName);
            foreach (var src in Directory.EnumerateFiles(stagedMod, "*", SearchOption.AllDirectories))
                if (!SameFile(src, Path.Combine(gameMod, Path.GetRelativePath(stagedMod, src)))) return true;
            // No hash yet (installed before RHI kept one): one more pass writes it
            return !File.Exists(Path.Combine(gameMod, TrackingFile)) || !File.Exists(Path.Combine(gameMod, ProxyHashFile));
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[Dlssg20_30Service.NeedsUpdate] {installPath} — {ex.Message}");
            return false;
        }
    }

    /// <summary>Proxy names an automatic switch may use: the non-render proxies, in the README's order (dxgi / d3d12 need the user's choice).</summary>
    internal static readonly string[] AutoProxyNames = { "version.dll", "winmm.dll", "dbghelp.dll", "dinput8.dll" };

    /// <summary>The first of <see cref="AutoProxyNames"/> with no file (or backup) in the folder, or null.</summary>
    internal static string? PickFreeProxyName(string installPath, string? gameName = null)
        => ReservedDllNames.Allowed(gameName, AutoProxyNames).FirstOrDefault(n =>
            !Path.Exists(Path.Combine(installPath, n)) && !Path.Exists(Path.Combine(installPath, n + ".original")));

    private static string HashOf(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream));
    }

    private static bool SameFile(string a, string b)
    {
        if (!File.Exists(a) || !File.Exists(b)) return false;
        var fa = new FileInfo(a); var fb = new FileInfo(b);
        return fa.Length == fb.Length && fa.LastWriteTimeUtc == fb.LastWriteTimeUtc;
    }

    /// <summary>
    /// Copies dlssg_sm86\ into the game (only changed files), removes files an earlier RHI
    /// deploy placed that the new package no longer has, and rewrites the tracking list.
    /// </summary>
    private void DeployModFolder(string installPath, InstallFileTransaction tx)
    {
        var stagedMod = Path.Combine(_pkgDir, ModFolderName);
        var gameMod   = Path.Combine(installPath, ModFolderName);

        var trackingPath = Path.Combine(gameMod, TrackingFile);
        var previous = File.Exists(trackingPath)
            ? File.ReadAllLines(trackingPath).Where(l => !string.IsNullOrWhiteSpace(l)).ToList()
            : new List<string>();

        var deployed = new List<string>();
        foreach (var src in Directory.EnumerateFiles(stagedMod, "*", SearchOption.AllDirectories))
        {
            var rel  = Path.GetRelativePath(stagedMod, src);
            var dest = FileHelper.SafeCombine(gameMod, rel) ?? throw new IOException(rel);
            if (dest.Equals(trackingPath, StringComparison.OrdinalIgnoreCase)
                || rel.Equals(ProxyHashFile, StringComparison.OrdinalIgnoreCase)) continue;
            if (!SameFile(src, dest) || !FileHelper.FilesAreEqual(src, dest))
            {
                tx.Copy(src, dest);
            }
            deployed.Add(rel);
        }

        foreach (var rel in previous.Except(deployed, StringComparer.OrdinalIgnoreCase))
        {
            var stale = FileHelper.SafeCombine(gameMod, rel);
            if (stale == null || stale.Equals(trackingPath, StringComparison.OrdinalIgnoreCase)
                || stale.Equals(Path.Combine(gameMod, ProxyHashFile), StringComparison.OrdinalIgnoreCase)) continue;
            tx.Remove(stale);
        }

        tx.Replace(trackingPath, tmp => File.WriteAllLines(tmp, deployed));
    }

    /// <summary>Copies <paramref name="packagedIni"/> over <paramref name="dest"/>, keeping dest's valid <see cref="ManagedKeys"/> values.</summary>
    internal static void DeployIniFrom(string packagedIni, string dest, string? existing = null)
    {
        var kept = new List<(string Section, string Key, string Value)>();
        existing ??= dest;
        if (File.Exists(existing))
        {
            foreach (var k in ManagedKeys)
            {
                var v = ReadIniValue(existing, k.Section, k.Key);
                if (v != null && k.Allowed.Contains(v, StringComparer.OrdinalIgnoreCase))
                    kept.Add((k.Section, k.Key, v));
            }
        }
        File.Copy(packagedIni, dest, overwrite: true);
        foreach (var (section, key, value) in kept)
            WriteIniValue(dest, section, key, value);
    }

    // ── Settings (dlssg_sm86.ini) ─────────────────────────────────────────────

    public sealed record IniKey(string Section, string Key, string[] Allowed);

    /// <summary>Keys exposed in the ⚙ dialog and preserved across updates, with their valid values.</summary>
    public static readonly IniKey[] ManagedKeys =
    {
        new("General",          "Enabled",            new[] { "0", "1" }),
        new("FrameGeneration",  "Engine",             new[] { "DLSS", "XeSS" }),
        new("FrameGeneration",  "MaxGeneratedFrames", new[] { "0", "1", "2", "3", "4", "5" }),
        new("DLSSG",            "Preset",             new[] { "A", "B", "C" }),
        new("DLSSG",            "Optimized",          new[] { "0", "1", "2", "3" }),
        new("SuperResolution",  "Mode",               new[] { "Off", "Auto-PERF", "Auto-INT8", "M-PERF", "L-PERF", "M-INT8", "L-INT8", "M-FP16", "L-FP16" }),
        new("RayReconstruction", "Mode",              new[] { "Off", "Performance", "Mixed" }),
        new("XeSSFG",           "FlowResolution",     new[] { "Coarse", "Middle", "Fine", "CoarseAt4K" }),
        new("XeSSFG",           "UseHudless",         new[] { "Auto", "0", "1" }),
        new("Logging",          "Level",              new[] { "0", "1", "2", "3" }),
        new("Logging",          "FrameTiming",        new[] { "0", "1" }),
    };

    /// <summary>Reads a value from <c>[section] key=value</c>, or null if absent.</summary>
    public static string? ReadIniValue(string iniPath, string section, string key)
    {
        if (!File.Exists(iniPath)) return null;
        bool inSection = false;
        foreach (var raw in File.ReadAllLines(iniPath))
        {
            var line = raw.Trim();
            if (line.StartsWith("[", StringComparison.Ordinal))
            {
                inSection = line.Equals($"[{section}]", StringComparison.OrdinalIgnoreCase);
                continue;
            }
            if (!inSection || line.StartsWith(";", StringComparison.Ordinal)) continue;
            var eq = line.IndexOf('=');
            if (eq > 0 && line[..eq].Trim().Equals(key, StringComparison.OrdinalIgnoreCase))
            {
                var value = line[(eq + 1)..];
                var comment = value.IndexOf(';');
                if (comment >= 0) value = value[..comment];
                return value.Trim();
            }
        }
        return null;
    }

    /// <summary>
    /// Sets <c>[section] key=value</c>, replacing the existing line, adding it to the section,
    /// or appending the section. Comments and other lines are left untouched.
    /// </summary>
    public static void WriteIniValue(string iniPath, string section, string key, string value)
    {
        var lines = File.Exists(iniPath) ? File.ReadAllLines(iniPath).ToList() : new List<string>();
        int sectionStart = -1, sectionEnd = lines.Count;
        for (int i = 0; i < lines.Count; i++)
        {
            var t = lines[i].Trim();
            if (!t.StartsWith("[", StringComparison.Ordinal)) continue;
            if (sectionStart >= 0) { sectionEnd = i; break; }
            if (t.Equals($"[{section}]", StringComparison.OrdinalIgnoreCase)) sectionStart = i;
        }

        if (sectionStart < 0)
        {
            if (lines.Count > 0 && lines[^1].Trim().Length > 0) lines.Add("");
            lines.Add($"[{section}]");
            lines.Add($"{key}={value}");
        }
        else
        {
            int found = -1, lastKeyLine = sectionStart;
            for (int i = sectionStart + 1; i < sectionEnd; i++)
            {
                var t = lines[i].Trim();
                if (t.Length == 0 || t.StartsWith(";", StringComparison.Ordinal)) continue;
                lastKeyLine = i;
                var eq = t.IndexOf('=');
                if (eq > 0 && t[..eq].Trim().Equals(key, StringComparison.OrdinalIgnoreCase)) { found = i; break; }
            }
            if (found >= 0) lines[found] = $"{key}={value}";
            else lines.Insert(lastKeyLine + 1, $"{key}={value}");
        }
        var dir = Path.GetDirectoryName(iniPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllLines(iniPath, lines);
    }

    // ── Private helpers ───────────────────────────────────────────────────────

    /// <summary>
    /// Reads the latest release: tag and the main package asset ("dlssg-release-X-x64.zip";
    /// the "-310.9" alternative-runtime build is skipped). Returns the tag or null.
    /// </summary>
    private async Task<string?> FetchLatestReleaseAsync()
    {
        try
        {
            var release = await _releases.GetReleaseAsync(LatestApiUrl).ConfigureAwait(false);
            if (release == null)
            {
                _crashReporter.Log("[Dlssg20_30Service.FetchLatestRelease] request failed");
                return null;
            }
            string? tag = release.Tag.Length > 0 ? release.Tag : null;
            string? assetUrl = release.FindAsset(GitHubReleaseClient.StartsAndEndsWith("dlssg-release-", "-x64.zip"))?.Url;
            if (string.IsNullOrEmpty(tag) || string.IsNullOrEmpty(assetUrl))
            {
                _crashReporter.Log($"[Dlssg20_30Service.FetchLatestRelease] No usable package (tag={tag ?? "null"}, asset={assetUrl ?? "null"})");
                return null;
            }
            LatestVersion   = tag;
            _latestAssetUrl = assetUrl;
            return tag;
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[Dlssg20_30Service.FetchLatestRelease] {ex.Message}");
            return null;
        }
    }
}
