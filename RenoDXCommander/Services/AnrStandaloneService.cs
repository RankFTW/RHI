// AnrStandaloneService.cs — Apex Neural Rendering (ANR 0.2.0+) unified standalone package:
// downloads anr-<version>-standalone.zip from github.com/apex-compute/ANR and installs
// _nvngx.dll + anr\ directly beside the game's exe (SR + RR + FG, no OptiScaler required).

using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.Services;

/// <summary>User-editable settings in <c>anr\anr.ini</c>.</summary>
public sealed record AnrStandaloneSettings(
    bool Sr = true,
    bool Rr = true,
    bool Fg = true,
    bool Overlay = true,
    int MaxGenerated = 5,
    string HudInput = "auto",
    string Fallback = "nvidia",
    string OverlayKey = "F11",
    string OverlayCorner = "top right");

public class AnrStandaloneService
{
    public const string DisplayName = "ANR (Standalone)";
    public const string ShortName = "ANR";
    public const string ReleasesPage = "https://github.com/apex-compute/ANR/releases";
    public const string ProxyDllName = "_nvngx.dll";
    public const string DataFolderName = "anr";
    public const string IniFileName = "anr.ini";

    private const string GitHubApiUrl = "https://api.github.com/repos/apex-compute/ANR/releases/latest";
    private const string StandaloneAssetSuffix = "-standalone.zip";
    private const string ChecksumAssetName = "SHA256SUMS.txt";
    private const string MarkerFileName = "rhi-anr.txt";

    private readonly HttpClient _http;
    private readonly IGitHubReleaseClient _releases;
    private readonly string _stagingDir;
    private readonly string _versionFile;
    private readonly SemaphoreSlim _stagingLock = new(1, 1);

    public AnrStandaloneService(HttpClient http, IGitHubReleaseClient releases)
        : this(http, releases, RhiPaths.Combine("anr-standalone"))
    { }

    /// <summary>Tests: use a throwaway staging folder. (DI only uses the public constructor.)</summary>
    internal AnrStandaloneService(HttpClient http, IGitHubReleaseClient releases, string stagingDir)
    {
        _http = http;
        _releases = releases;
        _stagingDir = stagingDir;
        _versionFile = Path.Combine(_stagingDir, "version.txt");
    }

    private string StagedGameDir => Path.Combine(_stagingDir, "game");

    public string? StagedVersion
    {
        get
        {
            try { return File.Exists(_versionFile) ? File.ReadAllText(_versionFile).Trim() : null; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
        }
    }

    public bool IsStagingReady =>
        File.Exists(Path.Combine(StagedGameDir, ProxyDllName))
        && Directory.Exists(Path.Combine(StagedGameDir, DataFolderName));

    public static string GetIniPath(string gameInstallPath) =>
        Path.Combine(gameInstallPath, DataFolderName, IniFileName);

    private static string GetMarkerPath(string gameInstallPath) =>
        Path.Combine(gameInstallPath, DataFolderName, MarkerFileName);

    public static bool IsInstalledIn(string? gameInstallPath)
    {
        if (string.IsNullOrEmpty(gameInstallPath)) return false;
        return File.Exists(Path.Combine(gameInstallPath, ProxyDllName))
            && File.Exists(GetIniPath(gameInstallPath));
    }

    public static bool IsRhiInstalled(string? gameInstallPath) =>
        IsInstalledIn(gameInstallPath) && File.Exists(GetMarkerPath(gameInstallPath!));

    public static string? ReadVersion(string? gameInstallPath)
    {
        if (string.IsNullOrEmpty(gameInstallPath)) return null;
        var path = GetMarkerPath(gameInstallPath);
        try
        {
            if (!File.Exists(path)) return null;
            foreach (var line in File.ReadAllLines(path))
            {
                var i = line.IndexOf('=');
                if (i <= 0) continue;
                if (line[..i].Trim().Equals("version", StringComparison.OrdinalIgnoreCase))
                {
                    var val = line[(i + 1)..].Trim();
                    return val.Length > 0 ? val : null;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return null;
    }

    /// <summary>
    /// Ensures the newest ANR standalone package is staged. Returns true when a staged copy is ready.
    /// </summary>
    public async Task<bool> EnsureStagingAsync()
    {
        await _stagingLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var release = await FetchLatestReleaseAsync().ConfigureAwait(false);
            if (release == null)
            {
                CrashReporter.Log($"[AnrStandaloneService.EnsureStaging] Could not read the latest release — using staged {StagedVersion ?? "(none)"}");
                return IsStagingReady;
            }
            var (tag, zipUrl, zipName, sumsUrl) = release.Value;
            if (IsStagingReady && string.Equals(StagedVersion, tag, StringComparison.OrdinalIgnoreCase))
            {
                CrashReporter.Log($"[AnrStandaloneService.EnsureStaging] {tag} already staged");
                return true;
            }
            if (IsStagingReady && PulledReleases.Holds("ANR Standalone", StagedVersion, tag))
                return true;

            var previousVersion = IsStagingReady ? StagedVersion : null;
            Directory.CreateDirectory(_stagingDir);
            var tempDir = Path.Combine(_stagingDir, "_extract");
            try
            {
                var bytes = await _http.GetByteArrayAsync(zipUrl).ConfigureAwait(false);
                if (!await ChecksumMatchesAsync(bytes, zipName, sumsUrl).ConfigureAwait(false))
                    return IsStagingReady;

                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
                Directory.CreateDirectory(tempDir);
                using (var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read))
                    zip.ExtractToDirectory(tempDir);

                var gameDir = Path.Combine(tempDir, "game");
                if (!File.Exists(Path.Combine(gameDir, ProxyDllName)) || !Directory.Exists(Path.Combine(gameDir, DataFolderName)))
                {
                    CrashReporter.Log($"[AnrStandaloneService.EnsureStaging] {zipName} has no 'game\\{ProxyDllName}' + 'game\\{DataFolderName}\\' — keeping staged {StagedVersion ?? "(none)"}");
                    return IsStagingReady;
                }

                if (Directory.Exists(StagedGameDir)) Directory.Delete(StagedGameDir, recursive: true);
                Directory.Move(gameDir, StagedGameDir);
                File.WriteAllText(_versionFile, tag);
                CrashReporter.Log($"[AnrStandaloneService.EnsureStaging] Staged {tag} from {zipName}");
                UpdateHistory.Record("Upscaling & FG", "ANR Standalone", previousVersion, tag);

                await AntivirusGuard.VerifyStagedAsync("ANR Standalone", tag,
                    new[] { Path.Combine(StagedGameDir, ProxyDllName) }).ConfigureAwait(false);
                return IsStagingReady;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException
                                          or UnauthorizedAccessException or InvalidDataException)
            {
                CrashReporter.Log($"[AnrStandaloneService.EnsureStaging] Download of {tag} failed — {ex.Message}");
                if (AntivirusGuard.IsVirusError(ex))
                    AntivirusGuard.Report("ANR Standalone", tag, Path.Combine(StagedGameDir, ProxyDllName));
                return IsStagingReady;
            }
            finally
            {
                try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                { CrashReporter.Log($"[AnrStandaloneService.EnsureStaging] Temp folder cleanup failed — {ex.Message}"); }
            }
        }
        finally
        {
            _stagingLock.Release();
        }
    }

    /// <summary>
    /// Installs or cleanly updates Standalone ANR (<c>_nvngx.dll</c> + <c>anr\</c>) in <paramref name="gameInstallPath"/>.
    /// Backs up any pre-existing <c>_nvngx.dll</c> using the <c>.original</c> sentinel pattern and preserves <c>anr\anr.ini</c>.
    /// Returns an error message, or null on success.
    /// </summary>
    public string? Install(string gameInstallPath)
    {
        if (string.IsNullOrEmpty(gameInstallPath) || !Directory.Exists(gameInstallPath))
            return L("This game has no install folder.");
        if (XboxPaths.IsWindowsApps(gameInstallPath))
            return L("Cannot install into a protected WindowsApps folder.");
        if (!IsStagingReady)
            return L("ANR (Standalone) isn't downloaded yet.");

        try
        {
            var destDll = Path.Combine(gameInstallPath, ProxyDllName);
            var origDll = destDll + ".original";
            var destAnrDir = Path.Combine(gameInstallPath, DataFolderName);
            var destIni = GetIniPath(gameInstallPath);

            // Preserve any existing user anr.ini before clean replacement of anr\
            string? savedIni = File.Exists(destIni) ? File.ReadAllText(destIni) : null;

            // .original sentinel pattern for _nvngx.dll
            if (!File.Exists(origDll))
            {
                bool alreadyAnr = File.Exists(destDll) && Directory.Exists(destAnrDir);
                if (File.Exists(destDll) && !alreadyAnr)
                    File.Copy(destDll, origDll, overwrite: false);
                else
                    File.WriteAllBytes(origDll, Array.Empty<byte>());
            }

            // Copy _nvngx.dll first (if game is running and locks it, fail before touching anr\)
            File.Copy(Path.Combine(StagedGameDir, ProxyDllName), destDll, overwrite: true);

            // Cleanly replace anr\ so files from two ANR versions never mix
            if (Directory.Exists(destAnrDir))
                Directory.Delete(destAnrDir, recursive: true);

            var stagedAnrDir = Path.Combine(StagedGameDir, DataFolderName);
            int copied = 0;
            foreach (var src in Directory.EnumerateFiles(stagedAnrDir, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(stagedAnrDir, src);
                var target = FileHelper.SafeCombine(destAnrDir, rel);
                if (target == null) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(src, target, overwrite: true);
                copied++;
            }

            if (savedIni != null)
                File.WriteAllText(destIni, savedIni);

            File.WriteAllLines(GetMarkerPath(gameInstallPath), new[] { $"version={StagedVersion ?? ""}" });
            CrashReporter.Log($"[AnrStandaloneService.Install] {StagedVersion} → '{gameInstallPath}' ({copied} files in anr\\, kept anr.ini: {savedIni != null})");
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[AnrStandaloneService.Install] '{gameInstallPath}' — {ex.Message}");
            return ex is UnauthorizedAccessException
                ? L("Couldn't install ANR (access denied). Close the game, or try Admin Mode.")
                : L("Couldn't install ANR: {0}", ex.Message);
        }
    }

    /// <summary>
    /// Removes Standalone ANR (<c>_nvngx.dll</c> + <c>anr\</c>) and restores any backed-up <c>_nvngx.dll.original</c>.
    /// Returns an error message, or null on success.
    /// </summary>
    public string? Uninstall(string gameInstallPath)
    {
        if (string.IsNullOrEmpty(gameInstallPath) || !Directory.Exists(gameInstallPath))
            return null;
        try
        {
            var destDll = Path.Combine(gameInstallPath, ProxyDllName);
            var origDll = destDll + ".original";
            var destAnrDir = Path.Combine(gameInstallPath, DataFolderName);
            var anrOwnBackup = Path.Combine(destAnrDir, "anr_backup", ProxyDllName);

            // Handle _nvngx.dll first so a locked DLL stops before deleting anr\
            if (File.Exists(origDll))
            {
                var info = new FileInfo(origDll);
                if (info.Length > 0)
                {
                    File.Copy(origDll, destDll, overwrite: true);
                    File.Delete(origDll);
                }
                else
                {
                    if (File.Exists(destDll)) File.Delete(destDll);
                    File.Delete(origDll);
                }
            }
            else if (File.Exists(anrOwnBackup))
            {
                File.Copy(anrOwnBackup, destDll, overwrite: true);
            }
            else if (IsInstalledIn(gameInstallPath) && File.Exists(destDll))
            {
                File.Delete(destDll);
            }

            if (Directory.Exists(destAnrDir))
                Directory.Delete(destAnrDir, recursive: true);

            CrashReporter.Log($"[AnrStandaloneService.Uninstall] Removed from '{gameInstallPath}'");
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[AnrStandaloneService.Uninstall] '{gameInstallPath}' — {ex.Message}");
            return L("Couldn't remove ANR. Close the game and try again. ({0})", ex.Message);
        }
    }

    public static AnrStandaloneSettings ReadSettings(string gameInstallPath)
    {
        var iniPath = GetIniPath(gameInstallPath);
        bool sr = true, rr = true, fg = true, overlay = true;
        int maxGen = 5;
        string hudInput = "auto", fallback = "nvidia", overlayKey = "F11", overlayCorner = "top right";
        try
        {
            if (!File.Exists(iniPath)) return new AnrStandaloneSettings();
            foreach (var raw in File.ReadAllLines(iniPath))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith(';') || line.StartsWith('#')) continue;
                var eq = line.IndexOf('=');
                if (eq <= 0) continue;
                var key = line[..eq].Trim().ToLowerInvariant();
                var val = line[(eq + 1)..].Trim();
                switch (key)
                {
                    case "sr": sr = val != "0" && !val.Equals("false", StringComparison.OrdinalIgnoreCase); break;
                    case "rr": rr = val != "0" && !val.Equals("false", StringComparison.OrdinalIgnoreCase); break;
                    case "fg": fg = val != "0" && !val.Equals("false", StringComparison.OrdinalIgnoreCase); break;
                    case "overlay": overlay = val != "0" && !val.Equals("false", StringComparison.OrdinalIgnoreCase); break;
                    case "overlay_key": overlayKey = val; break;
                    case "overlay_corner":
                        var lowerCorner = val.ToLowerInvariant();
                        if (lowerCorner is "top right" or "top left" or "bottom right" or "bottom left")
                            overlayCorner = lowerCorner;
                        break;
                    case "max_generated":
                        if (int.TryParse(val, out var mg)) maxGen = Math.Clamp(mg, 1, 5);
                        break;
                    case "hud_input":
                        if (val.Equals("backbuffer", StringComparison.OrdinalIgnoreCase)) hudInput = "backbuffer";
                        else if (val.Equals("auto", StringComparison.OrdinalIgnoreCase)) hudInput = "auto";
                        break;
                    case "fallback":
                        if (val.Equals("none", StringComparison.OrdinalIgnoreCase)) fallback = "none";
                        else if (val.Equals("nvidia", StringComparison.OrdinalIgnoreCase)) fallback = "nvidia";
                        break;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[AnrStandaloneService.ReadSettings] '{iniPath}' — {ex.Message}");
        }
        return new AnrStandaloneSettings(sr, rr, fg, overlay, maxGen, hudInput, fallback, overlayKey, overlayCorner);
    }

    public static string? WriteSettings(string gameInstallPath, AnrStandaloneSettings s)
    {
        var iniPath = GetIniPath(gameInstallPath);
        try
        {
            var updates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["sr"] = s.Sr ? "1" : "0",
                ["rr"] = s.Rr ? "1" : "0",
                ["fg"] = s.Fg ? "1" : "0",
                ["overlay"] = s.Overlay ? "1" : "0",
                ["overlay_key"] = s.OverlayKey.Trim(),
                ["overlay_corner"] = s.OverlayCorner is "top left" or "bottom right" or "bottom left" ? s.OverlayCorner : "top right",
                ["max_generated"] = Math.Clamp(s.MaxGenerated, 1, 5).ToString(),
                ["hud_input"] = s.HudInput == "backbuffer" ? "backbuffer" : "auto",
                ["fallback"] = s.Fallback == "none" ? "none" : "nvidia",
            };
            var lines = File.Exists(iniPath) ? File.ReadAllLines(iniPath).ToList() : new List<string>();
            var written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < lines.Count; i++)
            {
                var trimmed = lines[i].Trim();
                if (trimmed.Length == 0 || trimmed.StartsWith(';') || trimmed.StartsWith('#')) continue;
                var eq = trimmed.IndexOf('=');
                if (eq <= 0) continue;
                var key = trimmed[..eq].Trim();
                if (updates.TryGetValue(key, out var newVal))
                {
                    lines[i] = $"{key} = {newVal}";
                    written.Add(key);
                }
            }
            foreach (var (key, val) in updates)
                if (!written.Contains(key))
                    lines.Add($"{key} = {val}");

            Directory.CreateDirectory(Path.GetDirectoryName(iniPath)!);
            File.WriteAllLines(iniPath, lines);
            CrashReporter.Log($"[AnrStandaloneService.WriteSettings] '{iniPath}': sr={s.Sr}, rr={s.Rr}, fg={s.Fg}, hud={s.Overlay}, maxGen={s.MaxGenerated}");
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[AnrStandaloneService.WriteSettings] '{iniPath}' — {ex.Message}");
            return ex.Message;
        }
    }

    /// <summary>Updates or appends a single top-level key in <c>anr.ini</c> (used by RHI.Cli component-config).</summary>
    public static void SetIniKey(string iniPath, string key, string value)
    {
        var lines = File.Exists(iniPath) ? File.ReadAllLines(iniPath).ToList() : new List<string>();
        bool replaced = false;
        for (int i = 0; i < lines.Count; i++)
        {
            var trimmed = lines[i].Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith(';') || trimmed.StartsWith('#')) continue;
            var eq = trimmed.IndexOf('=');
            if (eq > 0 && trimmed[..eq].Trim().Equals(key, StringComparison.OrdinalIgnoreCase))
            {
                lines[i] = $"{key} = {value}";
                replaced = true;
                break;
            }
        }
        if (!replaced) lines.Add($"{key} = {value}");
        Directory.CreateDirectory(Path.GetDirectoryName(iniPath)!);
        File.WriteAllLines(iniPath, lines);
    }

    private async Task<(string tag, string zipUrl, string zipName, string? sumsUrl)?> FetchLatestReleaseAsync()
    {
        var release = await _releases.GetReleaseAsync(GitHubApiUrl).ConfigureAwait(false);
        if (release == null) return null;
        var tag = release.Tag;
        if (string.IsNullOrEmpty(tag)) return null;

        var zip = release.Assets.LastOrDefault(a => a.Name.EndsWith(StandaloneAssetSuffix, StringComparison.OrdinalIgnoreCase));
        var sums = release.Assets.LastOrDefault(a => a.Name.Equals(ChecksumAssetName, StringComparison.OrdinalIgnoreCase));
        if (zip == null)
        {
            CrashReporter.Log($"[AnrStandaloneService.FetchLatestRelease] {tag} has no *{StandaloneAssetSuffix} asset");
            return null;
        }
        return (tag, zip.Url, zip.Name, sums?.Url);
    }

    private async Task<bool> ChecksumMatchesAsync(byte[] bytes, string zipName, string? sumsUrl)
    {
        if (sumsUrl == null)
        {
            CrashReporter.Log($"[AnrStandaloneService.Checksum] Release has no {ChecksumAssetName}; {zipName} not verified");
            return true;
        }
        var sums = await _http.GetStringAsync(sumsUrl).ConfigureAwait(false);
        var expected = sums.Split('\n')
            .Select(l => l.Trim().Split(new[] { ' ', '\t' }, 2, StringSplitOptions.RemoveEmptyEntries))
            .Where(p => p.Length == 2 && p[1].TrimStart('*').Trim().Equals(zipName, StringComparison.OrdinalIgnoreCase))
            .Select(p => p[0])
            .FirstOrDefault();
        if (expected == null)
        {
            CrashReporter.Log($"[AnrStandaloneService.Checksum] {ChecksumAssetName} has no line for {zipName}; not verified");
            return true;
        }
        var actual = Convert.ToHexString(SHA256.HashData(bytes));
        if (actual.Equals(expected, StringComparison.OrdinalIgnoreCase)) return true;
        CrashReporter.Log($"[AnrStandaloneService.Checksum] {zipName} SHA256 mismatch (expected {expected}, got {actual}) — not staged");
        return false;
    }
}
