using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.Services;

/// <summary>
/// ANR OptiScaler add-on (Apex Neural Rendering SR + RR + FG, github.com/apex-compute/ANR): downloads the
/// release's add-on package (<c>anr-&lt;version&gt;-optiscaler-addon.zip</c>) and installs it into OptiScaler's
/// custom folder (<c>OptiScaler\custom\Apex Neural Rendering\</c>, containing <c>dlss\</c> and <c>dlssg\</c>).
/// OptiScaler loads FG with <c>FGInput=nvngxfg</c> and <c>FGNvngxReplacement=Apex Neural Rendering</c>,
/// and SR/RR via <c>Dx12Upscaler=Apex Neural Rendering</c>. Also reused by HSF 0.14+ (<c>HSF_anr\</c>).
/// </summary>
public class AnrFgService
{
    /// <summary>The provider's folder name, which is also its FGNvngxReplacement / Dx12Upscaler value (ANR 0.2.0+).</summary>
    public const string ProviderName = "Apex Neural Rendering";

    /// <summary>Folder name used by pre-0.2.0 ANR FG beta releases (FG-V.B20 and earlier).</summary>
    public const string LegacyProviderName = "Apex Neural Rendering FG";

    private const string GitHubApiUrl = "https://api.github.com/repos/apex-compute/ANR/releases/latest";
    private const string AddonAssetSuffix = "-addon.zip";
    private const string ChecksumAssetName = "SHA256SUMS.txt";
    private const string ProviderDllRelPath = @"dlssg\nvngx_dlssg.dll";
    private const string UserIniRelPath = @"dlssg\nr_fg.ini";
    private const string SrUserIniRelPath = @"dlss\anr_sr.ini";

    private readonly HttpClient _http;
    private readonly IGitHubReleaseClient _releases;
    private readonly string _stagingDir;
    private readonly string _versionFile;
    private readonly SemaphoreSlim _stagingLock = new(1, 1);

    public AnrFgService(HttpClient http, IGitHubReleaseClient releases)
        : this(http, releases,
            RhiPaths.Combine("anr-fg"))
    { }

    /// <summary>Tests: use a throwaway staging folder. (DI only uses the public constructor.)</summary>
    internal AnrFgService(HttpClient http, IGitHubReleaseClient releases, string stagingDir)
    {
        _http = http;
        _releases = releases;
        _stagingDir = stagingDir;
        _versionFile = Path.Combine(_stagingDir, "version.txt");
    }

    private string StagedProviderDir => Path.Combine(_stagingDir, ProviderName);

    public string? StagedVersion
    {
        get
        {
            try { return File.Exists(_versionFile) ? File.ReadAllText(_versionFile).Trim() : null; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
        }
    }

    public bool IsStagingReady => File.Exists(Path.Combine(StagedProviderDir, ProviderDllRelPath));

    /// <summary>The provider's folder in a game: OptiScaler's custom folder + <see cref="ProviderName"/>.</summary>
    public static string GetInstallDir(string gameInstallPath) =>
        Path.Combine(OptiScalerService.GetCustomProvidersDir(gameInstallPath), ProviderName);

    public static bool IsInstalledIn(string? gameInstallPath)
    {
        if (string.IsNullOrEmpty(gameInstallPath)) return false;
        if (File.Exists(Path.Combine(GetInstallDir(gameInstallPath), ProviderDllRelPath))) return true;
        var legacy = Path.Combine(OptiScalerService.GetCustomProvidersDir(gameInstallPath), LegacyProviderName, ProviderDllRelPath);
        return File.Exists(legacy);
    }

    /// <summary>
    /// Makes sure the newest release is staged. Returns true when a staged copy is available
    /// (the newest, or an older one when the check or download failed).
    /// </summary>
    public async Task<bool> EnsureStagingAsync()
    {
        await _stagingLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var release = await FetchLatestReleaseAsync().ConfigureAwait(false);
            if (release == null)
            {
                CrashReporter.Log($"[AnrFgService.EnsureStaging] Could not read the latest release — using staged {StagedVersion ?? "(none)"}");
                return IsStagingReady;
            }
            var (tag, zipUrl, zipName, sumsUrl) = release.Value;
            if (IsStagingReady && string.Equals(StagedVersion, tag, StringComparison.OrdinalIgnoreCase))
            {
                CrashReporter.Log($"[AnrFgService.EnsureStaging] {tag} already staged");
                return true;
            }
            if (IsStagingReady && PulledReleases.Holds("ANR FG", StagedVersion, tag))
                return true; // the author's latest is older than staged: stay until the user picks Roll back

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

                var extracted = Directory.GetDirectories(tempDir, ProviderName, SearchOption.AllDirectories)
                    .Concat(Directory.GetDirectories(tempDir, LegacyProviderName, SearchOption.AllDirectories))
                    .FirstOrDefault(d => File.Exists(Path.Combine(d, ProviderDllRelPath)));
                if (extracted == null)
                {
                    CrashReporter.Log($"[AnrFgService.EnsureStaging] {zipName} has no '{ProviderName}\\{ProviderDllRelPath}' — keeping staged {StagedVersion ?? "(none)"}");
                    return IsStagingReady;
                }

                if (Directory.Exists(StagedProviderDir)) Directory.Delete(StagedProviderDir, recursive: true);
                var legacyStaged = Path.Combine(_stagingDir, LegacyProviderName);
                if (Directory.Exists(legacyStaged)) Directory.Delete(legacyStaged, recursive: true);
                Directory.Move(extracted, StagedProviderDir);
                File.WriteAllText(_versionFile, tag);
                CrashReporter.Log($"[AnrFgService.EnsureStaging] Staged {tag} from {zipName}");
                UpdateHistory.Record("Frame Generation", "ANR FG", previousVersion, tag);

                await AntivirusGuard.VerifyStagedAsync("ANR FG", tag,
                    new[] { Path.Combine(StagedProviderDir, ProviderDllRelPath) }).ConfigureAwait(false);
                return IsStagingReady;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException
                                          or UnauthorizedAccessException or InvalidDataException)
            {
                CrashReporter.Log($"[AnrFgService.EnsureStaging] Download of {tag} failed — {ex.Message}");
                if (AntivirusGuard.IsVirusError(ex))
                    AntivirusGuard.Report("ANR FG", tag, Path.Combine(StagedProviderDir, ProviderDllRelPath));
                return IsStagingReady;
            }
            finally
            {
                try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                { CrashReporter.Log($"[AnrFgService.EnsureStaging] Temp folder cleanup failed — {ex.Message}"); }
            }
        }
        finally
        {
            _stagingLock.Release();
        }
    }

    /// <summary>
    /// Copies the staged provider into the game's OptiScaler custom folder (<c>Apex Neural Rendering</c>).
    /// Migrates <c>nr_fg.ini</c> from any legacy <c>Apex Neural Rendering FG</c> folder and removes the old folder
    /// so OptiScaler doesn't list duplicate ANR providers. Keeps the user's <c>nr_fg.ini</c> and <c>anr_sr.ini</c>.
    /// </summary>
    public string? Install(string gameInstallPath)
    {
        var destDir = GetInstallDir(gameInstallPath);
        var legacyDir = Path.Combine(OptiScalerService.GetCustomProvidersDir(gameInstallPath), LegacyProviderName);
        if (Directory.Exists(legacyDir) && !string.Equals(legacyDir, destDir, StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var legacyIni = Path.Combine(legacyDir, UserIniRelPath);
                var newIni = Path.Combine(destDir, UserIniRelPath);
                if (File.Exists(legacyIni) && !File.Exists(newIni))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(newIni)!);
                    File.Copy(legacyIni, newIni, overwrite: false);
                }
                Directory.Delete(legacyDir, recursive: true);
                CrashReporter.Log($"[AnrFgService.Install] Migrated legacy '{LegacyProviderName}' → '{ProviderName}'");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                CrashReporter.Log($"[AnrFgService.Install] Could not clean legacy '{legacyDir}' — {ex.Message}");
            }
        }
        return InstallToDirectory(destDir, cleanReplace: false);
    }

    /// <summary>
    /// Copies the staged provider into <paramref name="destDir"/>. When <paramref name="cleanReplace"/> is true,
    /// <paramref name="destDir"/> is removed first so files from two ANR versions never mix; any existing
    /// <c>nr_fg.ini</c> and <c>anr_sr.ini</c> inside it are kept. Returns an error message, or null on success.
    /// </summary>
    public string? InstallToDirectory(string destDir, bool cleanReplace)
    {
        if (!IsStagingReady) return L("ANR FG isn't downloaded yet.");
        try
        {
            var iniPath = Path.Combine(destDir, UserIniRelPath);
            var srIniPath = Path.Combine(destDir, SrUserIniRelPath);
            string? savedIni = null, savedSrIni = null;
            bool keepIni = File.Exists(iniPath);
            bool keepSrIni = File.Exists(srIniPath);
            if (cleanReplace && Directory.Exists(destDir))
            {
                if (keepIni) savedIni = File.ReadAllText(iniPath);
                else
                {
                    // Also check nested nr_fg.ini in case a manual copy had a different depth
                    var existingIni = Directory.EnumerateFiles(destDir, "nr_fg.ini", SearchOption.AllDirectories).FirstOrDefault();
                    if (existingIni != null) { savedIni = File.ReadAllText(existingIni); keepIni = true; }
                }
                if (keepSrIni) savedSrIni = File.ReadAllText(srIniPath);
                else
                {
                    var existingSrIni = Directory.EnumerateFiles(destDir, "anr_sr.ini", SearchOption.AllDirectories).FirstOrDefault();
                    if (existingSrIni != null) { savedSrIni = File.ReadAllText(existingSrIni); keepSrIni = true; }
                }
                Directory.Delete(destDir, recursive: true);
            }

            int copied = 0;
            foreach (var src in Directory.EnumerateFiles(StagedProviderDir, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(StagedProviderDir, src);
                if (!cleanReplace && keepIni && rel.Equals(UserIniRelPath, StringComparison.OrdinalIgnoreCase)) continue;
                if (!cleanReplace && keepSrIni && rel.Equals(SrUserIniRelPath, StringComparison.OrdinalIgnoreCase)) continue;
                var target = FileHelper.SafeCombine(destDir, rel);
                if (target == null) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(src, target, overwrite: true);
                copied++;
            }

            if (cleanReplace && savedIni != null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(iniPath)!);
                File.WriteAllText(iniPath, savedIni);
            }
            if (cleanReplace && savedSrIni != null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(srIniPath)!);
                File.WriteAllText(srIniPath, savedSrIni);
            }

            CrashReporter.Log($"[AnrFgService.Install] {StagedVersion} → '{destDir}' ({copied} files, cleanReplace: {cleanReplace}, kept nr_fg.ini: {keepIni}, anr_sr.ini: {keepSrIni})");
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[AnrFgService.Install] '{destDir}' — {ex.Message}");
            return L("Couldn't copy ANR FG into the game: {0}", ex.Message);
        }
    }

    /// <summary>Tag, add-on zip URL and name, and the checksum file's URL (null when the release has none).</summary>
    private async Task<(string tag, string zipUrl, string zipName, string? sumsUrl)?> FetchLatestReleaseAsync()
    {
        var release = await _releases.GetReleaseAsync(GitHubApiUrl).ConfigureAwait(false);
        if (release == null) return null;
        var tag = release.Tag;
        if (string.IsNullOrEmpty(tag)) return null;

        // The last matching asset wins, as before.
        var zip = release.Assets.LastOrDefault(a => a.Name.EndsWith(AddonAssetSuffix, StringComparison.OrdinalIgnoreCase));
        var sums = release.Assets.LastOrDefault(a => !a.Name.EndsWith(AddonAssetSuffix, StringComparison.OrdinalIgnoreCase)
            && a.Name.Equals(ChecksumAssetName, StringComparison.OrdinalIgnoreCase));
        if (zip == null)
        {
            CrashReporter.Log($"[AnrFgService.FetchLatestRelease] {tag} has no *{AddonAssetSuffix} asset");
            return null;
        }
        return (tag, zip.Url, zip.Name, sums?.Url);
    }

    /// <summary>
    /// Checks the download against the release's SHA256SUMS.txt. A release without the file, or
    /// without a line for this zip, passes (logged); a mismatch fails.
    /// </summary>
    private async Task<bool> ChecksumMatchesAsync(byte[] bytes, string zipName, string? sumsUrl)
    {
        if (sumsUrl == null)
        {
            CrashReporter.Log($"[AnrFgService.Checksum] Release has no {ChecksumAssetName}; {zipName} not verified");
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
            CrashReporter.Log($"[AnrFgService.Checksum] {ChecksumAssetName} has no line for {zipName}; not verified");
            return true;
        }
        var actual = Convert.ToHexString(SHA256.HashData(bytes));
        if (actual.Equals(expected, StringComparison.OrdinalIgnoreCase)) return true;
        CrashReporter.Log($"[AnrFgService.Checksum] {zipName} SHA256 mismatch (expected {expected}, got {actual}) — not staged");
        return false;
    }
}
