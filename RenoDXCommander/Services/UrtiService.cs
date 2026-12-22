// UrtiService.cs — URTI (Universal Ray Tracing Injector, Skynizz/URTI): a ReShade add-on for DirectX 12 games, 64-bit
// only. The author ships two versions with the same file names, each in its own release (since v109, Dec 2026):
//   Unreal:  URTI-Unreal.zip (v109+), for Unreal Engine games: ambient and coloured occlusion and reflections, drawn in
//            the game's frame just before its upscaler. Flat zip: urti.addon64 + urti.ini, no ReShade effect; its own
//            window in ReShade's menu, Ctrl+F7 turns it on and off. (install_urti.ps1 and README.txt aren't installed.)
//   General: URTI.zip (v108), made for Red Dead Redemption 2 and used for every other game: ray-traced reflections
//            (DXR 1.1 inline ray queries).
// Each has its own staging folder and version.txt (urti-unreal\, urti\); the newest release that has a version's zip is
// that version's latest. Which one a game gets: MainViewModel.UrtiVariantFor (Auto = Unreal for Unreal Engine games).
//
// URTI.zip layout:
//   URTI\urti.addon64                       → ReShade's add-on folder (GetAddonDeployPath)
//   URTI\urti.ini                           → same folder: URTI reads it next to its own add-on (the release's copy
//                                             is the Red Dead Redemption 2 profile, which the README says to start
//                                             from in other games too). An existing urti.ini is the player's: kept.
//   URTI\reshade-shaders\Shaders\urti.fx, urti_depth.fx, ReShade.fxh, ReShadeUI.fxh
//                                           → game reshade-shaders\Shaders through the shader sync hook (urti.fx is the
//                                             "URTI" checkbox that switches it on; urti_depth.fx asks ReShade for depth).
//                                             The .fxh are only added when no shader pack already gives the game one.
// URTI writes urti_log.txt (and F8 measurement bursts) next to the add-on.
// Files RHI placed are recorded in rhi_install.txt (component "Urti", paths relative to the add-on folder), with
// a marker (rhi-urti.txt: version=, variant=, choice=; no variant = General, from before v109). When a game changes
// version, the urti.ini RHI wrote is kept as urti.ini.rhi-<variant> (the two need different settings) and comes back.

using System.IO.Compression;
using System.Text.Json;
using RenoDXCommander.Models;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.Services;

public class UrtiService
{
    private const string ReleasesApiUrl = "https://api.github.com/repos/Skynizz/URTI/releases?per_page=30";
    public  const string RepoUrl      = "https://github.com/Skynizz/URTI";
    public  const string ReleasesUrl  = RepoUrl + "/releases";

    public const string Component  = "Urti";
    public const string Addon64    = "urti.addon64";
    public const string IniName    = "urti.ini";
    public const string MarkerName = "rhi-urti.txt";
    public const string LogName    = "urti_log.txt";
    /// <summary>The "URTI" effect in a ReShade preset (Techniques=): ticking it is what draws the reflections.</summary>
    public const string TechniqueToken = "URTI@urti.fx";

    /// <summary>Effects URTI needs in the game's reshade-shaders\Shaders (always deployed while General is installed; Unreal has none).</summary>
    public static readonly string[] Effects  = { "urti.fx", "urti_depth.fx" };
    /// <summary>Headers the effects include: deployed only when no shader pack already provides them.</summary>
    public static readonly string[] Headers  = { "ReShade.fxh", "ReShadeUI.fxh" };

    /// <summary>One of URTI's two versions: its id (marker variant=), release zip, staging folder and files.</summary>
    public sealed record Variant(string Id, string AssetName, string StagingDir, string HistoryName, string[] Shaders)
    {
        internal string[] StagedFiles => new[] { Addon64, IniName }.Concat(Shaders).ToArray();
    }

    public static readonly Variant Unreal  = new("Unreal",  "URTI-Unreal.zip", RhiPaths.Combine("urti-unreal"), "URTI (Unreal Engine)", Array.Empty<string>());
    public static readonly Variant General = new("General", "URTI.zip",        RhiPaths.Combine("urti"),        "URTI", Effects.Concat(Headers).ToArray());
    private static readonly Variant[] Variants = { Unreal, General };

    /// <summary>The player's choice when they leave it to RHI (marker choice=).</summary>
    public const string ChoiceAuto = "Auto";

    public static Variant? VariantById(string? id) => Variants.FirstOrDefault(v => v.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    private readonly HttpClient      _http;
    private readonly IGitHubReleaseClient _releases;
    private readonly ICrashReporter  _crashReporter;
    private readonly SemaphoreSlim   _stageLock = new(1, 1);

    // Per version: its latest release's tag and zip
    private readonly Dictionary<string, (string Tag, string Url)> _latest = new();

    public UrtiService(HttpClient http, ICrashReporter crashReporter, IGitHubReleaseClient releases)
    {
        _http          = http;
        _releases     = releases;
        _crashReporter = crashReporter;
    }

    // ── Staging ───────────────────────────────────────────────────────────────

    public static bool IsStagingReady(Variant v) => v.StagedFiles.All(f => File.Exists(Path.Combine(v.StagingDir, f)));

    /// <summary>Staged release number ("108"), or null.</summary>
    public static string? StagedVersion(Variant v)
    {
        try
        {
            var file = Path.Combine(v.StagingDir, "version.txt");
            return IsStagingReady(v) && File.Exists(file) ? File.ReadAllText(file).Trim() : null;
        }
        catch (IOException) { return null; }
    }

    public string? LatestVersion(Variant v) => _latest.TryGetValue(v.Id, out var l) ? VersionFromTag(l.Tag) : null;

    /// <summary>Why the last download failed, for the UI (null after a success).</summary>
    public string? LastError { get; private set; }

    /// <summary>"v108" → "108".</summary>
    public static string VersionFromTag(string tag)
    {
        var t = tag.Trim();
        return t.StartsWith("v", StringComparison.OrdinalIgnoreCase) ? t[1..] : t;
    }

    /// <summary>A newer release than the staged one (never an older one: an author pulling a release makes GitHub's latest go back; see PulledReleases).</summary>
    public bool HasUpdate(Variant v) => LatestVersion(v) is { } latest && IsStagingReady(v)
        && !string.Equals(StagedVersion(v), latest, StringComparison.OrdinalIgnoreCase)
        && !PulledReleases.Holds(v.HistoryName, StagedVersion(v), latest);

    /// <summary>The newest full release that has this version's zip (each version has its own releases), or null. Pure.</summary>
    internal static (string Tag, string Url)? LatestFor(Variant v, IEnumerable<GitHubRelease> releases)
    {
        foreach (var r in releases.Where(r => !r.Prerelease && !r.Draft && r.Tag.Length > 0))
            if (r.AssetNamed(v.AssetName) is { Url.Length: > 0 } asset) return (r.Tag, asset.Url);
        return null;
    }

    /// <summary>Reads the releases (ETag-cached) and finds each version's latest. True when at least one was found.</summary>
    public async Task<bool> CheckForUpdateAsync(bool forceRefresh = false)
    {
        try
        {
            var releases = await _releases.GetReleasesAsync(ReleasesApiUrl, forceRefresh).ConfigureAwait(false);
            if (releases == null)
            {
                _crashReporter.Log("[UrtiService.CheckForUpdate] Release request failed");
                return false;
            }
            foreach (var v in Variants)
            {
                if (LatestFor(v, releases) is not { } latest)
                {
                    _crashReporter.Log($"[UrtiService.CheckForUpdate] No release has {v.AssetName}");
                    continue;
                }
                _latest[v.Id] = latest;
                _crashReporter.Log($"[UrtiService.CheckForUpdate] {v.Id}: latest {VersionFromTag(latest.Tag)}; staged {StagedVersion(v) ?? "(none)"}");
            }
            return _latest.Count > 0;
        }
        catch (Exception ex) when (ex is IOException)
        {
            _crashReporter.Log($"[UrtiService.CheckForUpdate] {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Downloads and stages a version's latest release when it's missing or older. A no-op when staged and current; the staged
    /// copy is only replaced by a complete new one. True when staged afterwards.
    /// </summary>
    public async Task<bool> EnsureStagingAsync(Variant v)
    {
        await _stageLock.WaitAsync().ConfigureAwait(false);
        try
        {
            LastError = null;
            if (IsStagingReady(v) && !HasUpdate(v)) return true;
            if (LatestVersion(v) == null) await CheckForUpdateAsync().ConfigureAwait(false);
            var url = _latest.TryGetValue(v.Id, out var latest) ? latest.Url : null;
            var version = LatestVersion(v);
            if (url == null || version == null)
            {
                if (!IsStagingReady(v)) LastError = L("Couldn't find URTI's latest release on GitHub. Try again later.");
                return IsStagingReady(v);
            }

            var root    = Path.GetDirectoryName(v.StagingDir)!;
            Directory.CreateDirectory(root);
            var zipPath = v.StagingDir + ".zip.tmp";
            var newDir  = v.StagingDir + ".new";
            var previous = StagedVersion(v);
            try
            {
                using (var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false))
                {
                    if (!response.IsSuccessStatusCode)
                    {
                        _crashReporter.Log($"[UrtiService.EnsureStaging] HTTP {(int)response.StatusCode} for {url}");
                        if (!IsStagingReady(v)) LastError = L("Couldn't download URTI (HTTP {0}).", (int)response.StatusCode);
                        return IsStagingReady(v);
                    }
                    await using var net  = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
                    await using var file = new FileStream(zipPath, FileMode.Create, FileAccess.Write, FileShare.None, 1024 * 1024, useAsync: true);
                    await net.CopyToAsync(file).ConfigureAwait(false);
                }

                if (Directory.Exists(newDir)) Directory.Delete(newDir, recursive: true);
                Directory.CreateDirectory(newDir);
                var wanted = new HashSet<string>(v.StagedFiles, StringComparer.OrdinalIgnoreCase);
                using (var zip = ZipFile.OpenRead(zipPath))
                {
                    // URTI.zip has everything under URTI\ (the effects under reshade-shaders\Shaders), URTI-Unreal.zip is flat: take the files by name
                    foreach (var entry in zip.Entries)
                    {
                        if (string.IsNullOrEmpty(entry.Name) || !wanted.Contains(entry.Name)) continue;
                        if (FileHelper.SafeCombine(newDir, entry.Name) is { } dest) entry.ExtractToFile(dest, overwrite: true);
                    }
                }
                if (!v.StagedFiles.All(f => File.Exists(Path.Combine(newDir, f))))
                {
                    _crashReporter.Log($"[UrtiService.EnsureStaging] {v.Id} {version} is missing files — keeping the current copy");
                    if (!IsStagingReady(v)) LastError = L("URTI's download is missing files. Try again later.");
                    return IsStagingReady(v);
                }
                File.WriteAllText(Path.Combine(newDir, "version.txt"), version);
                if (Directory.Exists(v.StagingDir)) Directory.Delete(v.StagingDir, recursive: true);
                Directory.Move(newDir, v.StagingDir);
                _crashReporter.Log($"[UrtiService.EnsureStaging] Staged {v.Id} {version} (was {previous ?? "none"})");
                UpdateHistory.Record("Experimental", v.HistoryName, previous, version); // Component Updates window (skipped on first download)
                return true;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException
                                          or UnauthorizedAccessException or InvalidDataException)
            {
                _crashReporter.Log($"[UrtiService.EnsureStaging] Failed — {ex.Message}");
                if (!IsStagingReady(v)) LastError = L("Couldn't download URTI: {0}", ex.Message);
                return IsStagingReady(v);
            }
            finally
            {
                try { if (File.Exists(zipPath)) File.Delete(zipPath); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _crashReporter.Log($"[UrtiService.EnsureStaging] Temp zip cleanup failed — {ex.Message}"); }
                try { if (Directory.Exists(newDir)) Directory.Delete(newDir, recursive: true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _crashReporter.Log($"[UrtiService.EnsureStaging] Temp dir cleanup failed — {ex.Message}"); }
            }
        }
        finally { _stageLock.Release(); }
    }

    // ── Game folder ───────────────────────────────────────────────────────────

    public static string AddonDir(string installPath) => ModInstallService.GetAddonDeployPath(installPath);
    public static string IniPath(string installPath) => Path.Combine(AddonDir(installPath), IniName);
    private static string MarkerPath(string installPath) => Path.Combine(AddonDir(installPath), MarkerName);

    /// <summary>URTI's add-on is in this game's add-on folder (by RHI or by hand).</summary>
    public static bool IsInstalledIn(string installPath) =>
        !string.IsNullOrEmpty(installPath) && File.Exists(Path.Combine(AddonDir(installPath), Addon64));

    /// <summary>RHI installed URTI here (it has a record), as opposed to a manual install.</summary>
    public static bool IsRhiInstalled(string installPath) =>
        !string.IsNullOrEmpty(installPath) && RhiInstallManifest.GetComponentFiles(installPath, Component).Count > 0;

    /// <summary>A value from the marker (version / variant / choice), or null.</summary>
    private static string? MarkerValue(string installPath, string key)
    {
        try
        {
            var path = MarkerPath(installPath);
            if (!File.Exists(path)) return null;
            foreach (var line in File.ReadAllLines(path))
                if (line.StartsWith(key + "=", StringComparison.OrdinalIgnoreCase))
                    return line[(key.Length + 1)..].Trim() is { Length: > 0 } v ? v : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return null;
    }

    /// <summary>Installed release number from the marker, or null.</summary>
    public static string? InstalledVersion(string installPath) => MarkerValue(installPath, "version");

    /// <summary>The version RHI installed here (an install from before v109 has none written: General), or null when it isn't RHI's.</summary>
    public static Variant? InstalledVariant(string installPath) =>
        IsRhiInstalled(installPath) ? VariantById(MarkerValue(installPath, "variant")) ?? General : null;

    /// <summary>The player's choice for this game: a version's id, or Auto.</summary>
    public static string InstalledChoice(string installPath) => VariantById(MarkerValue(installPath, "choice"))?.Id ?? ChoiceAuto;

    /// <summary>The installed URTI reads the game's depth through ReShade's Generic Depth add-on (General only: Unreal finds its own).</summary>
    public static bool NeedsGenericDepth(string installPath) => InstalledVariant(installPath) == General;

    private static string KeptIniName(Variant v) => $"{IniName}.rhi-{v.Id.ToLowerInvariant()}";

    /// <summary>
    /// Copies a version's urti.addon64 into the add-on folder (backing up a file of that name RHI didn't put there) and its
    /// urti.ini when the game has none (an existing one is the player's settings). Changing version sets RHI's urti.ini
    /// aside and brings back the one the other version had. Effects go in through the shader sync (the caller runs
    /// DeployShadersForCardAsync).
    /// </summary>
    public void Install(string installPath, Variant v, string choice)
    {
        if (!IsStagingReady(v)) throw new InvalidOperationException("URTI isn't downloaded");
        var addonDir = AddonDir(installPath);
        Directory.CreateDirectory(addonDir);
        var previous = InstalledVariant(installPath);
        var recorded = new List<string> { Addon64, MarkerName };

        var dest = Path.Combine(addonDir, Addon64);
        if (previous == null) AuxInstallService.SentinelBackupReplacingOwn(dest, existingIsRhiCopy: false);
        File.Copy(Path.Combine(v.StagingDir, Addon64), dest, overwrite: true);

        // urti.ini is recorded only when RHI wrote it, so removing URTI never deletes a player's own file
        var ini = Path.Combine(addonDir, IniName);
        bool iniOurs = RhiInstallManifest.GetComponentFiles(installPath, Component).Contains(IniName, StringComparer.OrdinalIgnoreCase);
        if (previous != null && previous != v && iniOurs && File.Exists(ini))
            File.Move(ini, Path.Combine(addonDir, KeptIniName(previous)), overwrite: true);
        if (!File.Exists(ini))
        {
            var kept = Path.Combine(addonDir, KeptIniName(v));
            if (File.Exists(kept)) File.Move(kept, ini);
            else File.Copy(Path.Combine(v.StagingDir, IniName), ini);
            iniOurs = true;
        }
        if (iniOurs) recorded.Add(IniName);
        recorded.AddRange(Variants.Select(KeptIniName).Where(f => File.Exists(Path.Combine(addonDir, f))));

        WriteMarker(installPath, v, choice);
        RhiInstallManifest.SetComponent(installPath, Component, recorded);
        _crashReporter.Log($"[UrtiService.Install] {v.Id} {StagedVersion(v)} (choice {choice}) → '{addonDir}' (urti.ini {(iniOurs ? "RHI's" : "the player's, kept")})");
    }

    private static void WriteMarker(string installPath, Variant v, string choice) =>
        File.WriteAllText(MarkerPath(installPath), $"version={StagedVersion(v)}\r\nvariant={v.Id}\r\nchoice={choice}\r\n");

    /// <summary>
    /// Brings an RHI install up to the staged release of its version: replaces urti.addon64 when it differs (urti.ini is
    /// left as the player has it). False when nothing changed or the game is running (the file is in use; tried again later).
    /// </summary>
    public bool UpdateInstalled(string installPath)
    {
        if (InstalledVariant(installPath) is not { } v || !IsStagingReady(v)) return false;
        var dest = Path.Combine(AddonDir(installPath), Addon64);
        var src  = Path.Combine(v.StagingDir, Addon64);
        bool changed = false;
        try
        {
            if (!File.Exists(dest) || !VulkanLayerService.FilesIdentical(src, dest))
            {
                File.Copy(src, dest, overwrite: true);
                changed = true;
            }
            if (!string.Equals(InstalledVersion(installPath), StagedVersion(v), StringComparison.OrdinalIgnoreCase))
                WriteMarker(installPath, v, InstalledChoice(installPath));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _crashReporter.Log($"[UrtiService.UpdateInstalled] '{dest}' not updated (game running?) — {ex.Message}");
            return false;
        }
        if (changed) _crashReporter.Log($"[UrtiService.UpdateInstalled] Updated to {v.Id} {StagedVersion(v)} in '{installPath}'");
        return changed;
    }

    /// <summary>
    /// Removes what RHI placed (the add-on, restoring a file it replaced; urti.ini if RHI wrote it; the marker) and
    /// URTI's log. The effects leave with the next shader sync (the caller runs it).
    /// </summary>
    public void Uninstall(string installPath)
    {
        if (string.IsNullOrEmpty(installPath)) return;
        var addonDir = AddonDir(installPath);
        foreach (var rel in RhiInstallManifest.GetComponentFiles(installPath, Component))
            if (FileHelper.SafeCombine(addonDir, rel) is { } path)
            {
                TryDelete(path);
                if (rel.Equals(Addon64, StringComparison.OrdinalIgnoreCase)) AuxInstallService.SentinelRestore(path);
            }
        TryDelete(Path.Combine(addonDir, LogName));
        RhiInstallManifest.RemoveComponent(installPath, Component);
        _crashReporter.Log($"[UrtiService.Uninstall] Removed from '{addonDir}'");
    }

    private void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { _crashReporter.Log($"[UrtiService] Couldn't delete '{path}' — {ex.Message}"); }
    }

    // ── Shaders (shader sync hook) ────────────────────────────────────────────

    /// <summary>
    /// Shader files the game's reshade-shaders folder must keep while RHI's URTI is installed there. Listed even when not
    /// staged yet: the shader sync then keeps the game's own copy instead of deleting it.
    /// </summary>
    public static IReadOnlyList<(string Rel, string Source)> ShaderFilesFor(string gameDir)
    {
        if (InstalledVariant(gameDir) is not { } v) return Array.Empty<(string, string)>();
        return v.Shaders
            .Select(f => (Path.Combine("Shaders", f), Path.Combine(v.StagingDir, f)))
            .ToList();
    }

    // ── urti.ini (key=value lines, no sections) ───────────────────────────────
    // URTI reads urti.ini at game start, and re-reads it every 30 frames while the game runs when the file changes
    // (urti_live.inl LiveHotReload). live, calibration_interval and capture_presents are only read at start.

    /// <summary>The value of <paramref name="key"/> (the first "key=" line, as URTI reads it), or null when absent.</summary>
    public static string? GetValueFromText(string text, string key)
    {
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r', ' ', '\t');
            if (line.StartsWith(key + "=", StringComparison.Ordinal)) return line[(key.Length + 1)..];
        }
        return null;
    }

    /// <summary>
    /// Text with <paramref name="key"/> set to <paramref name="value"/>: the first "key=" line is replaced (later duplicates
    /// removed), or a line is added at the end. A null value removes the key (URTI then uses its own default). Line
    /// endings and every other line are kept.
    /// </summary>
    public static string SetValueInText(string text, string key, string? value)
    {
        var nl = text.Contains("\r\n") ? "\r\n" : "\n";
        var lines = text.Length == 0 ? new List<string>() : text.Split(nl).ToList();
        bool endsWithBreak = lines.Count > 0 && lines[^1].Length == 0;
        if (endsWithBreak) lines.RemoveAt(lines.Count - 1);
        bool done = false;
        for (int i = 0; i < lines.Count; i++)
        {
            if (!lines[i].StartsWith(key + "=", StringComparison.Ordinal)) continue;
            if (done || value == null) { lines.RemoveAt(i--); continue; }
            lines[i] = $"{key}={value}";
            done = true;
        }
        if (!done && value != null) lines.Add($"{key}={value}");
        return string.Join(nl, lines) + (lines.Count > 0 ? nl : "");
    }

    /// <summary>A key's value in the game's urti.ini, or null (missing key or file).</summary>
    public static string? GetSetting(string installPath, string key)
    {
        try
        {
            var ini = IniPath(installPath);
            return File.Exists(ini) ? GetValueFromText(File.ReadAllText(ini), key) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Writes a key into the game's urti.ini (null removes it). False when the file can't be written.</summary>
    public bool SetSetting(string installPath, string key, string? value)
    {
        var ini = IniPath(installPath);
        try
        {
            var text = File.Exists(ini) ? File.ReadAllText(ini) : "";
            var updated = SetValueInText(text, key, value);
            if (updated == text) return true;
            File.WriteAllText(ini, updated);
            _crashReporter.Log($"[UrtiService.SetSetting] {key}={value ?? "(removed)"} in '{ini}'");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _crashReporter.Log($"[UrtiService.SetSetting] {key} not written to '{ini}' — {ex.Message}");
            return false;
        }
    }

    /// <summary>A key's value in the General release's urti.ini (the profile RHI installs), or null.</summary>
    public static string? GetProfileValue(string key)
    {
        try
        {
            var ini = Path.Combine(General.StagingDir, IniName);
            return File.Exists(ini) ? GetValueFromText(File.ReadAllText(ini), key) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }
}
