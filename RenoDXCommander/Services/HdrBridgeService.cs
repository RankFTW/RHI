// HdrBridgeService.cs -- HDR Bridge (danyalziakhan/hdrbridge): a ReShade add-on for SDR monitors. It tells the game an
// HDR10 display is connected so the game turns its HDR output on, then tone maps the HDR frame back to SDR before
// ReShade's effects run. DirectX 11 and 12, 64-bit only (hdrbridge.addon64). RHI builds it from source and hosts it
// on RankFTW/rhi-repo releases (tag "hdrbridge-v<version>", assets hdrbridge.addon64 and LICENSE.txt); the add-on's own
// version resource is unreliable, so the version is the tag and an installed copy is compared with the staged file.
//   - The add-on goes next to ReShade (ReShade's add-on folder) and is listed in reshade.ini [ADDON] LoadFromDllMain.
//   - Its settings live in hdrbridge.cfg beside it (plain Name=value lines, '#' comments, no sections) and in an
//     optional [HDRBRIDGE] section of reshade.ini.
// Staging: %LocalAppData%\RHI\hdr-bridge\ with version.txt.

using Microsoft.Extensions.DependencyInjection;

namespace RenoDXCommander.Services;

public class HdrBridgeService
{
    public  const string RepoUrl      = "https://github.com/danyalziakhan/hdrbridge";
    private const string ReleasesApi  = "https://api.github.com/repos/RankFTW/rhi-repo/releases?per_page=100";
    private const string TagPrefix    = "hdrbridge-v";

    public const string Addon64      = "hdrbridge.addon64";
    public const string CfgFileName  = "hdrbridge.cfg";
    public const string IniSection   = "HDRBRIDGE";
    public const string LicenseAsset = "LICENSE.txt";

    /// <summary>Files the add-on writes next to itself (removed with it).</summary>
    public static readonly string[] GeneratedFiles = { CfgFileName };

    /// <summary>The seven tone mapping presets, as the add-on names them (shaders/tonemap.manifest; the first is the default).
    /// Shown untranslated, as in the add-on's own ReShade tab.</summary>
    public static readonly string[] Presets =
        { "Standard", "Vivid", "Contrast", "Cinematic", "Bright", "Soft", "Reference" };

    private readonly HttpClient           _http;
    private readonly IGitHubReleaseClient _releases;
    private readonly ICrashReporter       _crashReporter;
    private readonly string               _stagingDir;
    private readonly SemaphoreSlim        _stageLock = new(1, 1);

    private string? _latestVersion;
    private string? _assetUrl;

    public HdrBridgeService(HttpClient http, ICrashReporter crashReporter, IGitHubReleaseClient releases)
    {
        _http          = http;
        _releases      = releases;
        _crashReporter = crashReporter;
        _stagingDir    = RhiPaths.Combine("hdr-bridge");
    }

    // ── Staging ───────────────────────────────────────────────────────────────

    private string VersionFile => Path.Combine(_stagingDir, "version.txt");
    public string StagedAddonPath => Path.Combine(_stagingDir, Addon64);
    public bool IsStagingReady => File.Exists(StagedAddonPath);

    /// <summary>Version of the staged add-on (e.g. "0.4"), or null if not staged.</summary>
    public string? StagedVersion
    {
        get
        {
            try { return IsStagingReady && File.Exists(VersionFile) ? File.ReadAllText(VersionFile).Trim() : null; }
            catch (IOException) { return null; }
        }
    }

    public string? LatestVersion => _latestVersion;

    public bool HasUpdate =>
        _latestVersion != null && IsStagingReady
        && !string.Equals(StagedVersion, _latestVersion, StringComparison.OrdinalIgnoreCase)
        && !PulledReleases.Holds("HDR Bridge", StagedVersion, _latestVersion);

    /// <summary>"hdrbridge-v0.4" → "0.4"; null when the tag isn't an HDR Bridge release.</summary>
    internal static string? VersionFromTag(string tag) =>
        tag.StartsWith(TagPrefix, StringComparison.OrdinalIgnoreCase) && tag.Length > TagPrefix.Length
            ? tag[TagPrefix.Length..].Trim() : null;

    /// <summary>The highest "hdrbridge-v*" release that carries hdrbridge.addon64: its version and asset URL, or null.</summary>
    internal static (string Version, string Url)? PickLatest(IEnumerable<GitHubRelease> releases)
    {
        (string Version, string Url, Version Parsed)? best = null;
        foreach (var r in releases)
        {
            if (r.Draft) continue;
            var version = VersionFromTag(r.Tag);
            if (version == null) continue;
            var asset = r.AssetNamed(Addon64);
            if (asset == null || string.IsNullOrEmpty(asset.Url)) continue;
            var parsed = Version.TryParse(version, out var p) ? p : new Version(0, 0);
            if (best == null || parsed > best.Value.Parsed) best = (version, asset.Url, parsed);
        }
        return best == null ? null : (best.Value.Version, best.Value.Url);
    }

    /// <summary>Reads the releases list (ETag-cached). <paramref name="forceRefresh"/> skips the cache.</summary>
    public async Task<bool> CheckForUpdateAsync(bool forceRefresh = false)
    {
        try
        {
            var releases = await _releases.GetReleasesAsync(ReleasesApi, forceRefresh).ConfigureAwait(false);
            if (releases == null)
            {
                _crashReporter.Log("[HdrBridgeService.CheckForUpdate] Releases request failed");
                return false;
            }
            var pick = PickLatest(releases);
            if (pick == null)
            {
                _crashReporter.Log("[HdrBridgeService.CheckForUpdate] No hdrbridge release with the add-on found");
                return false;
            }
            _latestVersion = pick.Value.Version;
            _assetUrl      = pick.Value.Url;
            _crashReporter.Log($"[HdrBridgeService.CheckForUpdate] Latest {_latestVersion}; staged {StagedVersion ?? "(none)"}");
            return true;
        }
        catch (Exception ex) when (ex is IOException)
        {
            _crashReporter.Log($"[HdrBridgeService.CheckForUpdate] {ex.Message}");
            return false;
        }
    }

    /// <summary>True when the file looks like a Windows binary ("MZ") and isn't empty.</summary>
    internal static bool LooksLikeBinary(string path)
    {
        try
        {
            using var fs = File.OpenRead(path);
            return fs.Length > 64 && fs.ReadByte() == 'M' && fs.ReadByte() == 'Z';
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>
    /// Downloads and stages the add-on when it's missing or older than the latest release. A no-op when staged and
    /// current. The staged file is only replaced by a complete, valid download. True when staged afterwards.
    /// </summary>
    public async Task<bool> EnsureStagingAsync()
    {
        await _stageLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (IsStagingReady && !HasUpdate) return true;
            if (_latestVersion == null) await CheckForUpdateAsync().ConfigureAwait(false);
            var url = _assetUrl;
            var version = _latestVersion;
            if (url == null || version == null)
            {
                _crashReporter.Log("[HdrBridgeService.EnsureStaging] No release to download");
                return IsStagingReady;
            }

            Directory.CreateDirectory(_stagingDir);
            var tmp = StagedAddonPath + ".tmp";
            var previous = StagedVersion;
            try
            {
                using (var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false))
                {
                    if (!response.IsSuccessStatusCode)
                    {
                        _crashReporter.Log($"[HdrBridgeService.EnsureStaging] HTTP {(int)response.StatusCode} for {url}");
                        return IsStagingReady;
                    }
                    await using var net  = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
                    await using var file = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 1024 * 1024, useAsync: true);
                    await net.CopyToAsync(file).ConfigureAwait(false);
                }
                if (!LooksLikeBinary(tmp))
                {
                    _crashReporter.Log("[HdrBridgeService.EnsureStaging] Download isn't a valid add-on — keeping the current one");
                    return IsStagingReady;
                }
                long size = new FileInfo(tmp).Length;
                File.Move(tmp, StagedAddonPath, overwrite: true);
                File.WriteAllText(VersionFile, version);
                _crashReporter.Log($"[HdrBridgeService.EnsureStaging] Staged {version}");
                try
                {
                    App.Services.GetRequiredService<IUpdateLogService>().Record(new Models.UpdateLogEntry
                    {
                        Timestamp     = DateTime.UtcNow,
                        Category      = "HDR Bridge",
                        ComponentName = "HDR Bridge (add-on)",
                        OldVersion    = previous,
                        NewVersion    = version,
                        SizeBytes     = size,
                    });
                }
                catch (Exception ex) when (ex is IOException or InvalidOperationException)
                {
                    _crashReporter.Log($"[HdrBridgeService.EnsureStaging] Update log failed — {ex.Message}");
                }
                return true;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException)
            {
                _crashReporter.Log($"[HdrBridgeService.EnsureStaging] Failed — {ex.Message}");
                return IsStagingReady;
            }
            finally
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                { _crashReporter.Log($"[HdrBridgeService.EnsureStaging] Temp cleanup failed — {ex.Message}"); }
            }
        }
        finally { _stageLock.Release(); }
    }

    // ── Per-game record ──────────────────────────────────────────────────────
    // GameNameService.HdrBridgeInstalledAs = the add-on's path relative to the game's install folder
    // ("hdrbridge.addon64", or "<AddonPath>\hdrbridge.addon64").

    public static string? FullPathOf(string installPath, string? installedAs) =>
        string.IsNullOrEmpty(installPath) || string.IsNullOrEmpty(installedAs) ? null : FileHelper.SafeCombine(installPath, installedAs);

    public static bool IsInstalledIn(string installPath, string? installedAs) =>
        FullPathOf(installPath, installedAs) is { } p && File.Exists(p);

    /// <summary>The game's hdrbridge.cfg (created by the add-on on first start; may not exist yet).</summary>
    public static string? CfgPathOf(string installPath, string? installedAs) =>
        FullPathOf(installPath, installedAs) is { } p ? Path.Combine(Path.GetDirectoryName(p)!, CfgFileName) : null;

    /// <summary>The game's reshade.ini (the one ReShade reads next to the game's ReShade DLL).</summary>
    public static string ReShadeIniPath(string installPath) => Path.Combine(installPath, "reshade.ini");

    // ── Install / uninstall ──────────────────────────────────────────────────

    /// <summary>
    /// Copies the add-on into ReShade's add-on folder (a copy RHI's add-on list put there is taken over; any other
    /// file of that name is backed up, sentinel pattern) and lists it in reshade.ini [ADDON] LoadFromDllMain.
    /// Returns the record, or null.
    /// </summary>
    public string? Install(string installPath)
    {
        var src = StagedAddonPath;
        if (!File.Exists(src)) { _crashReporter.Log("[HdrBridgeService.Install] Add-on not staged"); return null; }
        try
        {
            var deployDir = ModInstallService.GetAddonDeployPath(installPath);
            Directory.CreateDirectory(deployDir);
            var dest = Path.Combine(deployDir, Addon64);
            bool fromAddonList = AddonPackService.IsAddonTrackedInDeployments(deployDir, Addon64);
            if (fromAddonList) AddonPackService.UntrackAddonDeployment(deployDir, Addon64);
            AuxInstallService.SentinelBackupReplacingOwn(dest, existingIsRhiCopy: fromAddonList);
            File.Copy(src, dest, overwrite: true);
            AddEarlyLoad(installPath);
            var rel = Path.GetRelativePath(installPath, dest);
            _crashReporter.Log($"[HdrBridgeService.Install] {Addon64} {StagedVersion} → '{dest}'");
            return rel;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _crashReporter.Log($"[HdrBridgeService.Install] Failed — {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// Removes RHI's install: the add-on (restoring a file it replaced), hdrbridge.cfg and its LoadFromDllMain entry.
    /// "HDRBridge Captures" next to the game is the user's and stays.
    /// </summary>
    public bool Uninstall(string installPath, string installedAs)
    {
        var full = FullPathOf(installPath, installedAs);
        if (full == null) return false;
        var dir = Path.GetDirectoryName(full)!;
        try
        {
            if (File.Exists(full)) File.Delete(full);
            AuxInstallService.SentinelRestore(full);
            foreach (var f in GeneratedFiles)
            {
                var p = Path.Combine(dir, f);
                if (File.Exists(p)) File.Delete(p);
            }
            RemoveEarlyLoad(installPath);
            _crashReporter.Log($"[HdrBridgeService.Uninstall] Removed '{installedAs}' from '{installPath}'");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _crashReporter.Log($"[HdrBridgeService.Uninstall] Failed — {ex.Message}");
            return false;
        }
    }

    // ── Updates ──────────────────────────────────────────────────────────────

    /// <summary>True when an install differs from the staged add-on.</summary>
    public bool NeedsUpdate(string installPath, string installedAs)
    {
        var full = FullPathOf(installPath, installedAs);
        if (full == null || !File.Exists(full) || !File.Exists(StagedAddonPath)) return false;
        return !VulkanLayerService.FilesIdentical(StagedAddonPath, full);
    }

    /// <summary>Replaces an install with the staged add-on. False when the file is in use (game running).</summary>
    public bool Update(string installPath, string installedAs)
    {
        var full = FullPathOf(installPath, installedAs);
        if (full == null) return false;
        try
        {
            File.Copy(StagedAddonPath, full, overwrite: true);
            _crashReporter.Log($"[HdrBridgeService.Update] '{full}' → {StagedVersion}");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _crashReporter.Log($"[HdrBridgeService.Update] '{full}' not updated — {ex.Message}");
            return false;
        }
    }

    // ── reshade.ini: [ADDON] LoadFromDllMain ─────────────────────────────────

    private const string LoadKey = "LoadFromDllMain";

    /// <summary>Lists the add-on in LoadFromDllMain, keeping the other entries. Creates reshade.ini / [ADDON] when missing.</summary>
    public static void AddEarlyLoad(string installPath)
    {
        var ini = ReShadeIniPath(installPath);
        var current = Dlssg20_30Service.ReadIniValue(ini, "ADDON", LoadKey);
        var next = ReShadeEarlyLoad.Add(current, Addon64);
        if (string.Equals(current, next, StringComparison.Ordinal)) return;
        Dlssg20_30Service.WriteIniValue(ini, "ADDON", LoadKey, next);
    }

    /// <summary>Takes the add-on out of LoadFromDllMain, keeping the other entries (the key goes when none are left).</summary>
    public static void RemoveEarlyLoad(string installPath)
    {
        var ini = ReShadeIniPath(installPath);
        if (!File.Exists(ini)) return;
        var current = Dlssg20_30Service.ReadIniValue(ini, "ADDON", LoadKey);
        if (current == null) return;
        var rest = ReShadeEarlyLoad.Remove(current, n => n.Equals(Addon64, StringComparison.OrdinalIgnoreCase));
        if (string.Equals(rest, current, StringComparison.Ordinal)) return;
        if (rest != null) Dlssg20_30Service.WriteIniValue(ini, "ADDON", LoadKey, rest);
        else RemoveIniKey(ini, "ADDON", LoadKey);
    }

    /// <summary>
    /// For code that replaces a game's reshade.ini (Select ReShade.ini, the full copy): puts the add-on back in
    /// LoadFromDllMain when it's installed in the game, or the replacement would switch HDR Bridge off.
    /// </summary>
    public static void KeepEarlyLoad(string gameDir)
    {
        try
        {
            if (string.IsNullOrEmpty(gameDir)) return;
            if (!File.Exists(Path.Combine(ModInstallService.GetAddonDeployPath(gameDir), Addon64))) return;
            AddEarlyLoad(gameDir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            CrashReporter.Log($"[HdrBridgeService.KeepEarlyLoad] '{gameDir}' — {ex.Message}");
        }
    }

    /// <summary>Deletes <c>key=…</c> from a section, leaving every other line as it is.</summary>
    internal static void RemoveIniKey(string iniPath, string section, string key)
    {
        var lines = File.ReadAllLines(iniPath).ToList();
        bool inSection = false, changed = false;
        for (int i = 0; i < lines.Count; i++)
        {
            var t = lines[i].Trim();
            if (t.StartsWith("[", StringComparison.Ordinal)) { inSection = t.Equals($"[{section}]", StringComparison.OrdinalIgnoreCase); continue; }
            if (!inSection) continue;
            var eq = t.IndexOf('=');
            if (eq > 0 && t[..eq].Trim().Equals(key, StringComparison.OrdinalIgnoreCase)) { lines.RemoveAt(i); i--; changed = true; }
        }
        if (changed) File.WriteAllLines(iniPath, lines);
    }

    // ── reshade.ini [HDRBRIDGE] ──────────────────────────────────────────────

    public static string? GetIni(string iniPath, string key) => Dlssg20_30Service.ReadIniValue(iniPath, IniSection, key);
    public static void SetIni(string iniPath, string key, string value) => Dlssg20_30Service.WriteIniValue(iniPath, IniSection, key, value);

    // ── hdrbridge.cfg (Name=value lines, '#' comments, no sections) ──────────

    /// <summary>The value of <paramref name="key"/> in a cfg file, or null when the file or the key is missing.</summary>
    public static string? GetCfg(string cfgPath, string key)
    {
        if (!File.Exists(cfgPath)) return null;
        try { return ReadCfgValue(File.ReadAllLines(cfgPath), key); }
        catch (IOException) { return null; }
    }

    internal static string? ReadCfgValue(IEnumerable<string> lines, string key)
    {
        string? found = null;
        foreach (var raw in lines)
        {
            var t = raw.Trim();
            if (t.Length == 0 || t[0] == '#') continue;
            var eq = t.IndexOf('=');
            if (eq > 0 && t[..eq].Trim().Equals(key, StringComparison.OrdinalIgnoreCase)) found = t[(eq + 1)..].Trim();
        }
        return found;
    }

    /// <summary>Sets one <c>key=value</c> line: replaces it, or appends it; comments and other lines stay. Creates the file when missing.</summary>
    public static void SetCfg(string cfgPath, string key, string value)
    {
        var lines = File.Exists(cfgPath) ? File.ReadAllLines(cfgPath).ToList() : new List<string>();
        File.WriteAllLines(cfgPath, WithCfgValue(lines, key, value));
    }

    internal static List<string> WithCfgValue(List<string> lines, string key, string value)
    {
        var result = new List<string>(lines);
        for (int i = 0; i < result.Count; i++)
        {
            var t = result[i].Trim();
            if (t.Length == 0 || t[0] == '#') continue;
            var eq = t.IndexOf('=');
            if (eq > 0 && t[..eq].Trim().Equals(key, StringComparison.OrdinalIgnoreCase)) { result[i] = $"{key}={value}"; return result; }
        }
        result.Add($"{key}={value}");
        return result;
    }
}
