// CrcgiService.cs -- CRCGI (Compensated Radiance Cascade GI, FlibbertigibbetLollygagger/CRCGI-Compensated-Radiance-Cascade-
// SSGI): screen-space global illumination and contact shadows for ReShade (radiance cascades). Since v3 it comes in two
// builds that share the file name, technique and preset section (CRCGI_v3.fx, technique CRCGI_v3), so only one goes in:
//   Compute: the CRCGI v3 Compute Offload add-on (CRCGI_v3_Compute.addon64; the release has no addon32) runs the effect
//            as compute shaders. DirectX 11 / 12 / Vulkan (older DirectX through DXVK). Faster.
//   Pixel:   one plain ReShade effect, no add-on, works wherever ReShade does.
// Release zip (CRCGI_v3_Release_Package.zip, tag "v3"):
//   Compute Shader/CRCGI_v3_Compute.addon64                  → ReShade's add-on folder (GetAddonDeployPath)
//   Compute Shader/reshade-shaders/Shaders/CRCGI_v3.fx       ┐
//   Compute Shader/ComputeOffload/CRCGI_v3.hlsl, .compute.ini ┘→ game reshade-shaders\Shaders (the add-on also finds its
//                                                              manifests in ReShade's effect search paths)
//   Pixel Shaders (Use one at a time)/CRCGI_v3_PixelShader.fx → reshade-shaders\Shaders\CRCGI_v3.fx (the README's name)
//   (CTAO.fx / CRCGI_Tonemapper.fx are parts of CRCGI on their own: not installed.)
// v4 (Dec 2026, needs ReShade 6.9) splits the pixel build into a small CRCGI_v4_0_PixelShader.fx that includes six
// CRCGI_v4_0_0N_*.fxh modules (all must sit beside it), and adds an optional add-on for it (Pixel Shaders/Optional
// Add-on/CRCGI_v4_0_Pixel.addon64/32: UI exclusion). That add-on finds the effect by its own file name, so from v4 the
// pixel effect keeps it (v3's is still renamed) and each build has its own preset section. The compute add-on has a
// 32-bit build too.
// Shader files go in through the shader sync hook (ShaderFilesFor); they include ReShade.fxh, which the sync adds when no
// pack gives the game one. The effect reads depth through ReShade's Generic Depth add-on (RHI's reshade.ini turns it off
// by default), and the technique is ticked in the game's preset at install, as for URTI.
// Files RHI placed in the add-on folder are recorded in rhi_install.txt (component "Crcgi") with a marker (rhi-crcgi.txt:
// version=, effect=, technique=, build=Compute|Pixel, choice=Auto|Compute|Pixel). The build is picked per game by
// MainViewModel.ResolveCrcgiBuild (Auto: compute for 64-bit DX11 / DX12 / Vulkan / DXVK games).
// Staging: %LocalAppData%\RHI\crcgi\ with version.txt, effect.txt, pixel\<effect> and compute\ (add-on + shader files).
// Up to v2 the add-on was the CRCGI Injector (crcgi_injector.addon64 / .addon32): an update removes it.
// Licence (added in v3): the author's honour terms (use anything, don't rip it off as a separate GI shader or sell it).

using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;
using RenoDXCommander.Models;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.Services;

public partial class CrcgiService
{
    private const string Repo         = "FlibbertigibbetLollygagger/CRCGI-Compensated-Radiance-Cascade-SSGI";
    private const string LatestApiUrl = "https://api.github.com/repos/" + Repo + "/releases/latest";
    public  const string RepoUrl      = "https://github.com/" + Repo;
    public  const string ReleasesUrl  = RepoUrl + "/releases";
    public  const string ReadmeUrl    = RepoUrl + "#readme";

    public const string Component  = "Crcgi";
    public const string MarkerName = "rhi-crcgi.txt";
    private const string EffectListName = "effect.txt";

    /// <summary>Builds (marker build=) and choices (marker choice=, plus Auto).</summary>
    public const string BuildCompute = "Compute";
    public const string BuildPixel   = "Pixel";
    public const string ChoiceAuto   = "Auto";

    /// <summary>The add-on up to v2 (the CRCGI Injector); recognised for manual installs and removed by updates.</summary>
    public const string LegacyAddon64 = "crcgi_injector.addon64";
    public const string LegacyAddon32 = "crcgi_injector.addon32";

    private readonly HttpClient      _http;
    private readonly IGitHubReleaseClient _releases;
    private readonly ICrashReporter  _crashReporter;
    private readonly SemaphoreSlim   _stageLock = new(1, 1);

    private string? _latestTag;
    private string? _assetUrl;

    public static string StagingDir { get; } = RhiPaths.Combine("crcgi");
    private static string PixelDir   => Path.Combine(StagingDir, "pixel");
    private static string ComputeDir => Path.Combine(StagingDir, "compute");

    public CrcgiService(HttpClient http, ICrashReporter crashReporter, IGitHubReleaseClient releases)
    {
        _http          = http;
        _releases     = releases;
        _crashReporter = crashReporter;
    }

    private static bool IsAddonFile(string name) =>
        name.EndsWith(".addon64", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".addon32", StringComparison.OrdinalIgnoreCase);

    // ── Staging ───────────────────────────────────────────────────────────────

    private static string VersionFile => Path.Combine(StagingDir, "version.txt");

    /// <summary>The staged pixel effect's file name ("CRCGI_v4_0_PixelShader.fx"), or null when nothing usable is staged.</summary>
    public static string? StagedEffect
    {
        get
        {
            try
            {
                var list = Path.Combine(StagingDir, EffectListName);
                var name = File.Exists(list) ? File.ReadAllText(list).Trim() : null;
                return !string.IsNullOrEmpty(name) && IsPixelBuildWhole(PixelDir, name) ? name : null;
            }
            catch (IOException) { return null; }
        }
    }

    /// <summary>
    /// The pixel effect is in <paramref name="dir"/> with every CRCGI module it includes. RHI builds before 2.9.7.2 beta 3
    /// staged v4's effect without its modules: not whole, so it's downloaded again.
    /// </summary>
    internal static bool IsPixelBuildWhole(string dir, string effect)
    {
        var fx = Path.Combine(dir, effect);
        return File.Exists(fx) && IncludedModules(File.ReadAllText(fx)).All(m => File.Exists(Path.Combine(dir, m)));
    }

    /// <summary>CRCGI's own headers an effect includes ("CRCGI_v4_0_01_Setup.fxh"); ReShade.fxh comes from elsewhere. Pure.</summary>
    internal static List<string> IncludedModules(string fxSource) =>
        Regex.Matches(fxSource, @"^\s*#include\s+""(CRCGI[^""\\/:]*)""", RegexOptions.Multiline | RegexOptions.IgnoreCase)
            .Select(m => m.Groups[1].Value).ToList();

    /// <summary>The effect a build puts in the game: the compute build's own, or the pixel one. Null when not staged.</summary>
    public static string? StagedEffectFor(string build)
    {
        if (build != BuildCompute) return StagedEffect;
        try
        {
            return Directory.Exists(ComputeDir)
                ? Directory.EnumerateFiles(ComputeDir, "*.fx").Select(f => Path.GetFileName(f)).FirstOrDefault(n => n!.EndsWith(".fx", StringComparison.OrdinalIgnoreCase))
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The pixel build is staged (the compute build is optional: without it every game gets the pixel build).</summary>
    public static bool IsStagingReady => StagedEffect != null;

    /// <summary>The staged compute add-on for this bitness ("CRCGI_v3_Compute.addon64"), or null (not staged, or no build for it).</summary>
    public static string? StagedComputeAddon(bool is32Bit) =>
        IsStagingReady && StagedEffectFor(BuildCompute) != null ? StagedAddonIn(ComputeDir, is32Bit) : null;

    /// <summary>The staged pixel build's optional add-on for this bitness (UI exclusion, v4+), or null.</summary>
    public static string? StagedPixelAddon(bool is32Bit) => IsStagingReady ? StagedAddonIn(PixelDir, is32Bit) : null;

    private static string? StagedAddonIn(string dir, bool is32Bit)
    {
        try
        {
            if (!Directory.Exists(dir)) return null;
            var ext = is32Bit ? ".addon32" : ".addon64";
            return Directory.EnumerateFiles(dir)
                .Select(Path.GetFileName)
                .FirstOrDefault(n => n != null && n.EndsWith(ext, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>A build's files for reshade-shaders\Shaders (compute: the effect, its .hlsl and .compute.ini; pixel: the effect and its modules).</summary>
    private static List<string> StagedShaderFiles(string dir)
    {
        try
        {
            return Directory.Exists(dir)
                ? Directory.EnumerateFiles(dir).Select(f => Path.GetFileName(f)!).Where(n => !IsAddonFile(n)).ToList()
                : new List<string>();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return new List<string>(); }
    }

    /// <summary>Staged release ("3"), or null.</summary>
    public static string? StagedVersion
    {
        get
        {
            try { return IsStagingReady && File.Exists(VersionFile) ? File.ReadAllText(VersionFile).Trim() : null; }
            catch (IOException) { return null; }
        }
    }

    /// <summary>A staged build's technique as a preset token ("CRCGI_v4_0@CRCGI_v4_0_PixelShader.fx"), or null.</summary>
    public static string? StagedTechniqueToken(string build)
    {
        if (StagedEffectFor(build) is not { } fx) return null;
        var dir = build == BuildCompute ? ComputeDir : PixelDir;
        try
        {
            // v4's pixel effect only includes its modules: the technique is in one of them
            var source = File.ReadAllText(Path.Combine(dir, fx));
            foreach (var module in IncludedModules(source))
                if (File.Exists(Path.Combine(dir, module))) source += "\n" + File.ReadAllText(Path.Combine(dir, module));
            return TechniqueToken(source, fx);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The first technique declared in an effect's source as "Name@file.fx" (falls back to the file name). Pure.</summary>
    internal static string TechniqueToken(string fxSource, string fxFile)
    {
        var m = Regex.Match(fxSource, @"^\s*technique\s+([A-Za-z_][A-Za-z0-9_]*)", RegexOptions.Multiline);
        var name = m.Success ? m.Groups[1].Value : Path.GetFileNameWithoutExtension(fxFile);
        return $"{name}@{fxFile}";
    }

    public string? LatestVersion => _latestTag == null ? null : VersionFromTag(_latestTag);
    public string? LastError { get; private set; }

    /// <summary>"v2" → "2", "v1.2" → "1.2".</summary>
    public static string VersionFromTag(string tag)
    {
        var t = tag.Trim();
        return t.StartsWith("v", StringComparison.OrdinalIgnoreCase) ? t[1..] : t;
    }

    /// <summary>A newer release than the staged one (never an older one: an author pulling a release makes GitHub's latest go back; see PulledReleases).</summary>
    public bool HasUpdate => LatestVersion != null && IsStagingReady
        && !string.Equals(StagedVersion, LatestVersion, StringComparison.OrdinalIgnoreCase)
        && !PulledReleases.Holds("CRCGI", StagedVersion, LatestVersion);

    /// <summary>Reads the latest release (ETag-cached). True when it has a CRCGI .zip asset.</summary>
    public async Task<bool> CheckForUpdateAsync(bool forceRefresh = false)
    {
        try
        {
            var release = await _releases.GetReleaseAsync(LatestApiUrl, forceRefresh).ConfigureAwait(false);
            if (release == null)
            {
                _crashReporter.Log("[CrcgiService.CheckForUpdate] Release request failed");
                return false;
            }
            string? tag = release.Tag.Length > 0 ? release.Tag : null;
            // By name: "CRCGI_v3_Release_Package.zip" (the name changes with the version)
            string? url = release.FindAsset(GitHubReleaseClient.EndsWithContaining(".zip", "CRCGI"))?.Url;
            if (string.IsNullOrEmpty(tag) || url == null)
            {
                _crashReporter.Log($"[CrcgiService.CheckForUpdate] No CRCGI zip in the latest release (tag={tag ?? "null"})");
                return false;
            }
            _latestTag = tag; _assetUrl = url;
            _crashReporter.Log($"[CrcgiService.CheckForUpdate] Latest {VersionFromTag(tag)}; staged {StagedVersion ?? "(none)"}");
            return true;
        }
        catch (Exception ex) when (ex is IOException)
        {
            _crashReporter.Log($"[CrcgiService.CheckForUpdate] {ex.Message}");
            return false;
        }
    }

    /// <summary>Where a zip entry goes in staging: ("pixel" | "compute", file name), or null to skip it. Pure.</summary>
    internal static (string Build, string Name)? StagingTarget(string entryFullName)
    {
        var parts = entryFullName.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) return null; // a file at the top (DONATIONS.txt) or a folder
        var top = parts[0];
        var name = parts[^1];
        if (!name.StartsWith("CRCGI", StringComparison.OrdinalIgnoreCase)) return null; // CTAO.fx and anything else
        if (top.StartsWith("Pixel", StringComparison.OrdinalIgnoreCase))
            return !name.Contains("Tonemapper", StringComparison.OrdinalIgnoreCase)
                && (IsAddonFile(name)
                    || name.EndsWith(".fx", StringComparison.OrdinalIgnoreCase)
                    || name.EndsWith(".fxh", StringComparison.OrdinalIgnoreCase)) ? (BuildPixel, name) : null;
        if (top.StartsWith("Compute", StringComparison.OrdinalIgnoreCase))
            return IsAddonFile(name)
                || name.EndsWith(".fx", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith(".hlsl", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith(".compute.ini", StringComparison.OrdinalIgnoreCase) ? (BuildCompute, name) : null;
        return null;
    }

    /// <summary>v3 only: the name both builds share: the compute effect's ("CRCGI_v3.fx"), else the pixel file without "_PixelShader". Pure.</summary>
    internal static string SharedEffectName(string pixelFx, string? computeFx) =>
        computeFx ?? Regex.Replace(pixelFx, @"_?PixelShaders?(?=\.fx$)", "", RegexOptions.IgnoreCase);

    /// <summary>
    /// Downloads and stages the latest release when it's missing or older; the staged copy is only replaced by a
    /// complete new one. True when staged afterwards.
    /// </summary>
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
                if (!IsStagingReady) LastError = L("Couldn't find CRCGI's latest release on GitHub. Try again later.");
                return IsStagingReady;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(StagingDir)!);
            var zipPath = StagingDir + ".zip.tmp";
            var newDir  = StagingDir + ".new";
            var previous = StagedVersion;
            try
            {
                using (var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false))
                {
                    if (!response.IsSuccessStatusCode)
                    {
                        _crashReporter.Log($"[CrcgiService.EnsureStaging] HTTP {(int)response.StatusCode} for {url}");
                        if (!IsStagingReady) LastError = L("Couldn't download CRCGI (HTTP {0}).", (int)response.StatusCode);
                        return IsStagingReady;
                    }
                    await using var net  = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
                    await using var file = new FileStream(zipPath, FileMode.Create, FileAccess.Write, FileShare.None, 1024 * 1024, useAsync: true);
                    await net.CopyToAsync(file).ConfigureAwait(false);
                }

                if (Directory.Exists(newDir)) Directory.Delete(newDir, recursive: true);
                var newPixel   = Path.Combine(newDir, "pixel");
                var newCompute = Path.Combine(newDir, "compute");
                Directory.CreateDirectory(newPixel);
                Directory.CreateDirectory(newCompute);
                string? pixelFx = null, computeFx = null;
                using (var zip = ZipFile.OpenRead(zipPath))
                {
                    foreach (var entry in zip.Entries)
                    {
                        if (StagingTarget(entry.FullName) is not { } target) continue;
                        bool pixel = target.Build == BuildPixel;
                        bool fx = target.Name.EndsWith(".fx", StringComparison.OrdinalIgnoreCase);
                        if (fx && (pixel ? pixelFx : computeFx) != null) continue; // one effect per build
                        if (FileHelper.SafeCombine(pixel ? newPixel : newCompute, target.Name) is not { } dest) continue;
                        entry.ExtractToFile(dest, overwrite: true);
                        if (fx) { if (pixel) pixelFx = target.Name; else computeFx = target.Name; }
                    }
                }
                if (pixelFx == null)
                {
                    _crashReporter.Log($"[CrcgiService.EnsureStaging] {version} has no pixel shader effect — keeping the current copy");
                    if (!IsStagingReady) LastError = L("CRCGI's download is missing files. Try again later.");
                    return IsStagingReady;
                }
                // From v4 the pixel effect keeps its own name: its modules and add-on go by it
                bool ownName = Directory.EnumerateFiles(newPixel).Any(f => IsAddonFile(f) || f.EndsWith(".fxh", StringComparison.OrdinalIgnoreCase));
                if (!IsPixelBuildWhole(newPixel, pixelFx))
                {
                    _crashReporter.Log($"[CrcgiService.EnsureStaging] {version}: {pixelFx} includes modules the zip doesn't have — keeping the current copy");
                    if (!IsStagingReady) LastError = L("CRCGI's download is missing files. Try again later.");
                    return IsStagingReady;
                }
                var effect = ownName ? pixelFx : SharedEffectName(pixelFx, computeFx);
                if (!pixelFx.Equals(effect, StringComparison.OrdinalIgnoreCase))
                    File.Move(Path.Combine(newPixel, pixelFx), Path.Combine(newPixel, effect));
                // The compute build only when it's whole (add-on, effect, kernels, manifest); otherwise every game gets the pixel build
                var computeFiles = Directory.GetFiles(newCompute).Select(f => Path.GetFileName(f)!).ToList();
                bool computeWhole = computeFx != null
                    && computeFiles.Any(IsAddonFile)
                    && computeFiles.Any(n => n.EndsWith(".hlsl", StringComparison.OrdinalIgnoreCase))
                    && computeFiles.Any(n => n.EndsWith(".compute.ini", StringComparison.OrdinalIgnoreCase));
                if (!computeWhole)
                {
                    _crashReporter.Log($"[CrcgiService.EnsureStaging] {version}: compute build incomplete ({string.Join(", ", computeFiles)}) — pixel build only");
                    Directory.Delete(newCompute, recursive: true);
                }
                File.WriteAllText(Path.Combine(newDir, EffectListName), effect);
                File.WriteAllText(Path.Combine(newDir, "version.txt"), version);
                if (Directory.Exists(StagingDir)) Directory.Delete(StagingDir, recursive: true);
                Directory.Move(newDir, StagingDir);
                _crashReporter.Log($"[CrcgiService.EnsureStaging] Staged {version} ({effect}, {Directory.GetFiles(PixelDir).Length} pixel files; compute: {(computeWhole ? string.Join(", ", computeFiles) : "none")}) (was {previous ?? "none"})");
                UpdateHistory.Record("Experimental", "CRCGI", previous, version); // Component Updates window (skipped on first download)
                return true;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException
                                          or UnauthorizedAccessException or InvalidDataException)
            {
                _crashReporter.Log($"[CrcgiService.EnsureStaging] Failed — {ex.Message}");
                if (!IsStagingReady) LastError = L("Couldn't download CRCGI: {0}", ex.Message);
                return IsStagingReady;
            }
            finally
            {
                try { if (File.Exists(zipPath)) File.Delete(zipPath); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _crashReporter.Log($"[CrcgiService.EnsureStaging] Temp zip cleanup failed — {ex.Message}"); }
                try { if (Directory.Exists(newDir)) Directory.Delete(newDir, recursive: true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _crashReporter.Log($"[CrcgiService.EnsureStaging] Temp dir cleanup failed — {ex.Message}"); }
            }
        }
        finally { _stageLock.Release(); }
    }

    // ── Game folder ───────────────────────────────────────────────────────────

    public static string AddonDir(string installPath) => ModInstallService.GetAddonDeployPath(installPath);
    private static string MarkerPath(string installPath) => Path.Combine(AddonDir(installPath), MarkerName);

    /// <summary>CRCGI is in this game: RHI installed it, or a CRCGI add-on (any version, either bitness) is in its add-on folder.</summary>
    public static bool IsInstalledIn(string installPath)
    {
        if (string.IsNullOrEmpty(installPath)) return false;
        if (IsRhiInstalled(installPath)) return true;
        try
        {
            var dir = AddonDir(installPath);
            return Directory.Exists(dir) && Directory.EnumerateFiles(dir, "crcgi*.addon*").Any(f => IsAddonFile(f));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>RHI installed CRCGI here (it has a record), as opposed to a manual install.</summary>
    public static bool IsRhiInstalled(string installPath) =>
        !string.IsNullOrEmpty(installPath) && RhiInstallManifest.GetComponentFiles(installPath, Component).Count > 0;

    /// <summary>A value from the marker (version / effect / technique / build / choice), or null.</summary>
    public static string? MarkerValue(string installPath, string key)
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

    public static string? InstalledVersion(string installPath) => MarkerValue(installPath, "version");

    /// <summary>The installed build ("Compute" / "Pixel"); an install from before v3 (the Injector add-on) counts as neither (null).</summary>
    public static string? InstalledBuild(string installPath) => MarkerValue(installPath, "build");

    /// <summary>The player's build choice for this game ("Auto" / "Compute" / "Pixel"), Auto when none is saved.</summary>
    public static string InstalledChoice(string installPath) => MarkerValue(installPath, "choice") switch
    {
        BuildCompute => BuildCompute,
        BuildPixel   => BuildPixel,
        _            => ChoiceAuto,
    };

    private static void WriteMarker(string installPath, string build, string choice) =>
        File.WriteAllText(MarkerPath(installPath),
            $"version={StagedVersion}\r\neffect={StagedEffectFor(build)}\r\ntechnique={StagedTechniqueToken(build)}\r\nbuild={build}\r\nchoice={choice}\r\n");

    /// <summary>
    /// Puts the staged release's <paramref name="build"/> into the game: for Compute the add-on of the game's bitness
    /// (backing up a file of that name RHI didn't put there), for Pixel its optional add-on when the release has one and
    /// <paramref name="addonSupport"/> says the game's ReShade loads add-ons. Add-ons RHI placed earlier that the
    /// build doesn't use (the other build's, or v2's CRCGI Injector) are removed, restoring what they replaced. The
    /// shader files go in through the shader sync (the caller runs DeployShadersForCardAsync). True when a file changed.
    /// </summary>
    public bool Apply(string installPath, bool is32Bit, string build, string choice, bool addonSupport)
    {
        if (!IsStagingReady) throw new InvalidOperationException("CRCGI isn't downloaded");
        var addonDir = AddonDir(installPath);
        Directory.CreateDirectory(addonDir);
        string? addon = build == BuildCompute ? StagedComputeAddon(is32Bit) : addonSupport ? StagedPixelAddon(is32Bit) : null;
        if (build == BuildCompute && addon == null)
            throw new InvalidOperationException($"CRCGI's compute build has no {(is32Bit ? 32 : 64)}-bit add-on");
        var recorded = RhiInstallManifest.GetComponentFiles(installPath, Component);
        bool changed = false;

        // Add-ons this build doesn't use
        foreach (var rel in recorded.Where(r => IsAddonFile(r) && !r.Equals(addon, StringComparison.OrdinalIgnoreCase)).ToList())
            if (FileHelper.SafeCombine(addonDir, rel) is { } old)
            {
                TryDelete(old);
                AuxInstallService.SentinelRestore(old);
                changed = true;
            }

        if (addon != null)
        {
            var dest = Path.Combine(addonDir, addon);
            var src  = Path.Combine(build == BuildCompute ? ComputeDir : PixelDir, addon);
            bool ours = recorded.Contains(addon, StringComparer.OrdinalIgnoreCase);
            if (!ours) AuxInstallService.SentinelBackupReplacingOwn(dest, existingIsRhiCopy: false);
            if (!ours || !File.Exists(dest) || !VulkanLayerService.FilesIdentical(src, dest))
            {
                File.Copy(src, dest, overwrite: true);
                changed = true;
            }
        }

        if (!string.Equals(InstalledVersion(installPath), StagedVersion, StringComparison.OrdinalIgnoreCase)
            || InstalledBuild(installPath) != build || InstalledChoice(installPath) != choice
            || MarkerValue(installPath, "effect") != StagedEffectFor(build)
            || MarkerValue(installPath, "technique") != StagedTechniqueToken(build))
            WriteMarker(installPath, build, choice);
        var files = addon != null ? new[] { addon, MarkerName } : new[] { MarkerName };
        if (!files.SequenceEqual(recorded, StringComparer.OrdinalIgnoreCase))
            RhiInstallManifest.SetComponent(installPath, Component, files);
        _crashReporter.Log($"[CrcgiService.Apply] {StagedVersion} {build} (choice {choice}{(addon != null ? ", " + addon : "")}, {StagedEffectFor(build)}) → '{addonDir}'{(changed ? "" : " (no file changes)")}");
        return changed;
    }

    /// <summary>Removes what RHI placed (the add-on, restoring a file it replaced, and the marker). The shaders leave with the next shader sync.</summary>
    public void Uninstall(string installPath)
    {
        if (string.IsNullOrEmpty(installPath)) return;
        var addonDir = AddonDir(installPath);
        foreach (var rel in RhiInstallManifest.GetComponentFiles(installPath, Component))
            if (FileHelper.SafeCombine(addonDir, rel) is { } path)
            {
                TryDelete(path);
                if (IsAddonFile(rel)) AuxInstallService.SentinelRestore(path);
            }
        RhiInstallManifest.RemoveComponent(installPath, Component);
        _crashReporter.Log($"[CrcgiService.Uninstall] Removed from '{addonDir}'");
    }

    private void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { _crashReporter.Log($"[CrcgiService] Couldn't delete '{path}' — {ex.Message}"); }
    }

    // ── Shaders (shader sync hook) ────────────────────────────────────────────

    /// <summary>
    /// The files the game's reshade-shaders folder keeps while RHI's CRCGI is installed there: the installed build's
    /// staged files. An install of another version than the staged one (not updated yet: automatic updates off, the game
    /// running, or its ReShade too old for the new one), or whose build isn't staged, keeps the files it has: a missing
    /// source makes the sync keep the game's own copy instead of deleting it. Mixing versions would break it.
    /// </summary>
    public static IReadOnlyList<(string Rel, string Source)> ShaderFilesFor(string gameDir)
    {
        if (!IsRhiInstalled(gameDir)) return Array.Empty<(string, string)>();
        var build = InstalledBuild(gameDir);
        var marked = MarkerValue(gameDir, "effect");
        if (build != null && StagedEffectFor(build) is { } fx && (marked == null || marked.Equals(fx, StringComparison.OrdinalIgnoreCase)))
        {
            var dir = build == BuildCompute ? ComputeDir : PixelDir;
            return StagedShaderFiles(dir).Select(f => (Path.Combine("Shaders", f), Path.Combine(dir, f))).ToList();
        }
        return string.IsNullOrEmpty(marked)
            ? Array.Empty<(string, string)>()
            : KeptShaderFiles(gameDir, marked).Select(f => (Path.Combine("Shaders", f), Path.Combine(StagingDir, "kept", f))).ToList();
    }

    /// <summary>The marked effect and the files that go with it (.hlsl, .compute.ini, modules) in the game's Shaders folder.</summary>
    private static List<string> KeptShaderFiles(string gameDir, string effect)
    {
        var files = new List<string> { effect };
        var stem = SharedEffectName(effect, null);
        stem = stem[..^Path.GetExtension(stem).Length];
        try
        {
            var shaders = Path.Combine(gameDir, "reshade-shaders", "Shaders");
            if (Directory.Exists(shaders))
                files.AddRange(Directory.EnumerateFiles(shaders, stem + "*").Select(f => Path.GetFileName(f))
                    .Where(n => !n.Equals(effect, StringComparison.OrdinalIgnoreCase)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { CrashReporter.Log($"[CrcgiService.KeptShaderFiles] '{gameDir}' — {ex.Message}"); }
        return files;
    }
}
