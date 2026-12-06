using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using RenoDXCommander.Models;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.Services;

/// <summary>
/// Installs and manages Gyro4All (gfgerard/Gyro4All, MIT) per game: <c>winmm.dll</c> (or <c>version.dll</c>)
/// plus a <c>Gyro4All\</c> folder in the game's exe folder. Follows the upstream README: install and update
/// extract the zip over the folder, uninstall deletes the proxy DLL and the whole Gyro4All folder.
/// The zip is staged in %LOCALAPPDATA%\RHI\Gyro4All\{x64|x86}\ (verified against SHA256SUMS.txt) and only
/// downloaded on demand, never at startup.
/// </summary>
public partial class Gyro4AllService : IGyro4AllService
{
    public const string DefaultDllName = "winmm.dll";
    public const string AlternateDllName = "version.dll";
    /// <summary>Loaded by an ASI loader in the exe folder (upstream README: rename to gyro4all.asi).</summary>
    public const string AsiName = "gyro4all.asi";
    /// <summary>Every name Gyro4All can be installed under, in the order the ⚙ lists them.</summary>
    public static readonly string[] InstallNames = { DefaultDllName, AlternateDllName, AsiName };
    public const string FolderName = "Gyro4All";
    public const string GamesUrl = "https://gfgerard.github.io/Gyro4All/GAMES.html";
    public const string ComponentName = "Gyro4All";

    private const string LatestReleaseApiUrl = "https://api.github.com/repos/gfgerard/Gyro4All/releases/latest";
    private const string ZipDllEntry = "winmm.dll";
    private const string SumsAssetName = "SHA256SUMS.txt";

    private static readonly string DbPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "RHI", "gyro4all_installed.json");

    private static readonly string StagingRoot = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RHI", "Gyro4All");

    private readonly HttpClient _http;
    private readonly GitHubETagCache _etagCache;
    private readonly SemaphoreSlim _stageGate = new(1, 1);

    private ReleaseInfo? _cachedRelease;
    private DateTime _cachedReleaseAtUtc;

    private sealed record ReleaseInfo(string Version, Dictionary<string, string> Assets);

    public Gyro4AllService(HttpClient http, GitHubETagCache etagCache)
    {
        _http = http;
        _etagCache = etagCache;
    }

    // ── Latest release ─────────────────────────────────────────────────────────────

    public async Task<string?> GetLatestVersionAsync() => (await GetLatestReleaseAsync().ConfigureAwait(false))?.Version;

    private async Task<ReleaseInfo?> GetLatestReleaseAsync()
    {
        if (_cachedRelease != null && DateTime.UtcNow - _cachedReleaseAtUtc < TimeSpan.FromMinutes(5))
            return _cachedRelease;
        try
        {
            CrashReporter.Log("[Gyro4AllService.GetLatestReleaseAsync] Fetching latest release");
            var json = await _etagCache.GetWithETagAsync(_http, LatestReleaseApiUrl).ConfigureAwait(false);
            if (json == null)
            {
                CrashReporter.Log("[Gyro4AllService.GetLatestReleaseAsync] GitHub API returned no data");
                return null;
            }
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var tag = root.TryGetProperty("tag_name", out var t) ? t.GetString() : null;
            var version = tag?.Trim().TrimStart('v', 'V');
            if (string.IsNullOrEmpty(version)) return null;

            var assets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (root.TryGetProperty("assets", out var arr) && arr.ValueKind == JsonValueKind.Array)
                foreach (var a in arr.EnumerateArray())
                {
                    var name = a.TryGetProperty("name", out var n) ? n.GetString() : null;
                    var url = a.TryGetProperty("browser_download_url", out var u) ? u.GetString() : null;
                    if (!string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(url)) assets[name] = url;
                }
            _cachedRelease = new ReleaseInfo(version, assets);
            _cachedReleaseAtUtc = DateTime.UtcNow;
            CrashReporter.Log($"[Gyro4AllService.GetLatestReleaseAsync] Latest: {version} ({assets.Count} assets)");
            return _cachedRelease;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException)
        {
            CrashReporter.Log($"[Gyro4AllService.GetLatestReleaseAsync] Failed — {ex.Message}");
            return null;
        }
    }

    public bool IsUpdateAvailable(string installedVersion, string latestVersion)
        => !string.Equals(installedVersion, latestVersion, StringComparison.OrdinalIgnoreCase)
           && !ReleaseVersions.IsOlder(latestVersion, installedVersion)
           && !PulledReleases.Holds(ComponentName, installedVersion, latestVersion);

    // ── Staging ────────────────────────────────────────────────────────────────────

    /// <summary>Returns the staged, verified zip for the bitness and its version; downloads it when missing or out of date.</summary>
    private async Task<(string zipPath, string version)> EnsureStagedAsync(bool is32Bit, IProgress<(string message, double percent)>? progress)
    {
        await _stageGate.WaitAsync().ConfigureAwait(false);
        try
        {
            var dir = Path.Combine(StagingRoot, is32Bit ? "x86" : "x64");
            var zipPath = Path.Combine(dir, "Gyro4All.zip");
            var versionPath = Path.Combine(dir, "version.txt");
            string? staged = File.Exists(zipPath) && File.Exists(versionPath) ? File.ReadAllText(versionPath).Trim() : null;

            var release = await GetLatestReleaseAsync().ConfigureAwait(false);
            if (release == null || string.Equals(staged, release.Version, StringComparison.OrdinalIgnoreCase))
            {
                if (staged != null)
                {
                    if (release == null) CrashReporter.Log($"[Gyro4AllService.EnsureStagedAsync] Latest release unknown — using staged {staged}");
                    return (zipPath, staged);
                }
                throw new InvalidOperationException(L("Couldn't reach GitHub to download Gyro4All. Check your connection and try again."));
            }

            var zipAsset = $"Gyro4All-v{release.Version}{(is32Bit ? "-x86" : "")}.zip";
            if (!release.Assets.TryGetValue(zipAsset, out var zipUrl))
                throw new InvalidOperationException(L("The Gyro4All release has no {0} file.", zipAsset));
            if (!release.Assets.TryGetValue(SumsAssetName, out var sumsUrl))
                throw new InvalidOperationException(L("The Gyro4All release has no {0} file, so the download can't be verified.", SumsAssetName));

            progress?.Report((L("Downloading Gyro4All..."), 10));
            CrashReporter.Log($"[Gyro4AllService.EnsureStagedAsync] Downloading {zipUrl}");
            Directory.CreateDirectory(dir);

            var sums = await _http.GetStringAsync(sumsUrl).ConfigureAwait(false);
            var expected = FindHash(sums, zipAsset);
            if (expected == null)
            {
                CrashReporter.Log($"[Gyro4AllService.EnsureStagedAsync] {SumsAssetName} has no entry for {zipAsset} — refusing");
                throw new InvalidOperationException(L("{0} has no checksum for {1}, so the download was refused.", SumsAssetName, zipAsset));
            }

            var tmp = zipPath + ".download";
            try
            {
                using (var response = await _http.GetAsync(zipUrl, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false))
                {
                    response.EnsureSuccessStatusCode();
                    await using var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None);
                    await response.Content.CopyToAsync(fs).ConfigureAwait(false);
                }

                string actual;
                await using (var rs = File.OpenRead(tmp))
                    actual = Convert.ToHexString(await SHA256.HashDataAsync(rs).ConfigureAwait(false));
                if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
                {
                    CrashReporter.Log($"[Gyro4AllService.EnsureStagedAsync] SHA-256 mismatch for {zipAsset}: expected {expected}, got {actual} — refusing");
                    throw new InvalidOperationException(L("The downloaded Gyro4All file didn't match its checksum, so it was not installed."));
                }
                CrashReporter.Log($"[Gyro4AllService.EnsureStagedAsync] SHA-256 verified for {zipAsset}");
                File.Move(tmp, zipPath, overwrite: true);
                File.WriteAllText(versionPath, release.Version);
            }
            finally
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                { CrashReporter.Log($"[Gyro4AllService.EnsureStagedAsync] Couldn't delete temp download — {ex.Message}"); }
            }
            return (zipPath, release.Version);
        }
        finally { _stageGate.Release(); }
    }

    /// <summary>The hash for <paramref name="fileName"/> in a SHA256SUMS file (<c>&lt;hex&gt;  &lt;name&gt;</c> lines), or null.</summary>
    internal static string? FindHash(string sums, string fileName)
    {
        foreach (var raw in sums.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length < 66) continue;
            var space = line.IndexOf(' ');
            if (space != 64) continue;
            var name = line[(space + 1)..].Trim().TrimStart('*');
            if (name.Equals(fileName, StringComparison.OrdinalIgnoreCase)
                && line[..64].All(Uri.IsHexDigit))
                return line[..64];
        }
        return null;
    }

    // ── Install / update ───────────────────────────────────────────────────────────

    public async Task<Gyro4AllInstalledRecord> InstallAsync(string gameName, string installPath, string dllName, bool is32Bit,
        IProgress<(string message, double percent)>? progress = null, string? store = null)
    {
        try
        {
            if (!InstallNames.Contains(dllName, StringComparer.OrdinalIgnoreCase))
                throw new InvalidOperationException(L("Gyro4All can only be installed as {0}.", string.Join(", ", InstallNames)));
            if (string.IsNullOrEmpty(installPath) || !Directory.Exists(installPath))
                throw new InvalidOperationException(L("The game folder doesn't exist."));
            if (XboxPaths.IsWindowsApps(installPath))
                throw new InvalidOperationException(L("RHI can't write into Game Pass / Microsoft Store (WindowsApps) folders."));

            var previous = LoadRecords().FirstOrDefault(r => Matches(r, gameName, store, installPath));
            CrashReporter.Log($"[Gyro4AllService.InstallAsync] '{gameName}' as {dllName} ({(is32Bit ? "32" : "64")}-bit) in '{installPath}'{(previous != null ? $" (over {previous.InstalledVersion})" : "")}");

            var (zipPath, version) = await EnsureStagedAsync(is32Bit, progress).ConfigureAwait(false);

            progress?.Report((L("Installing Gyro4All..."), 60));
            // A different name than the previous install: that file is RHI's, take it out first
            if (previous != null && !previous.DllName.Equals(dllName, StringComparison.OrdinalIgnoreCase))
                RemoveDll(installPath, previous.DllName);
            // A Gyro4All copy installed by hand at that name is replaced like RHI's own (no .original: it isn't the game's)
            bool existingIsGyro = (previous != null && previous.DllName.Equals(dllName, StringComparison.OrdinalIgnoreCase))
                                  || (FileHelper.SafeCombine(installPath, dllName) is { } target && IsGyro4AllFile(target));
            ExtractInto(zipPath, installPath, dllName, existingIsGyro);

            var record = new Gyro4AllInstalledRecord
            {
                GameName = gameName,
                InstallPath = installPath,
                Store = store ?? "",
                DllName = dllName,
                InstalledVersion = version,
                Is32Bit = is32Bit,
                InstalledAt = DateTime.UtcNow,
            };
            SaveRecord(record);
            UpdateHistory.Record(ComponentName, ComponentName, previous?.InstalledVersion, version);
            progress?.Report((L("Gyro4All installed!"), 100));
            CrashReporter.Log($"[Gyro4AllService.InstallAsync] Installed Gyro4All {version} for '{gameName}'");
            return record;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
                                      or InvalidOperationException or HttpRequestException or TaskCanceledException)
        {
            CrashReporter.Log($"[Gyro4AllService.InstallAsync] Failed for '{gameName}' — {ex.Message}");
            if (ex is InvalidOperationException) throw;
            throw new InvalidOperationException(ex.Message, ex);
        }
    }

    private static void ExtractInto(string zipPath, string installPath, string dllName, bool existingDllIsRhiCopy)
    {
        using var archive = ZipFile.OpenRead(zipPath);
        if (!archive.Entries.Any(e => e.FullName.Equals(ZipDllEntry, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException($"{ZipDllEntry} not found inside {Path.GetFileName(zipPath)}");

        int written = 0;
        foreach (var entry in archive.Entries)
        {
            if (entry.FullName.EndsWith('/') || string.IsNullOrEmpty(entry.Name)) continue; // folder entry

            bool isDll = entry.FullName.Equals(ZipDllEntry, StringComparison.OrdinalIgnoreCase);
            var rel = isDll ? dllName : entry.FullName.Replace('/', '\\');
            var target = FileHelper.SafeCombine(installPath, rel);
            if (target == null)
            {
                CrashReporter.Log($"[Gyro4AllService.ExtractInto] Skipped unsafe zip entry '{entry.FullName}'");
                continue;
            }

            // The mod's own settings are created at runtime; if a zip ever had them, never overwrite the user's
            if ((rel.Equals(Path.Combine(FolderName, "gyrolib.ini"), StringComparison.OrdinalIgnoreCase)
                 || rel.Equals(Path.Combine(FolderName, "Gyro4All.ini"), StringComparison.OrdinalIgnoreCase))
                && File.Exists(target))
                continue;

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            if (isDll) AuxInstallService.SentinelBackupReplacingOwn(target, existingDllIsRhiCopy);

            var tmp = target + ".rhi-tmp";
            try
            {
                entry.ExtractToFile(tmp, overwrite: true);
                File.Move(tmp, target, overwrite: true);
                written++;
            }
            finally
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                { CrashReporter.Log($"[Gyro4AllService.ExtractInto] Couldn't delete '{tmp}' — {ex.Message}"); }
            }
        }
        CrashReporter.Log($"[Gyro4AllService.ExtractInto] Wrote {written} file(s) into '{installPath}'");
    }

    // ── Uninstall ──────────────────────────────────────────────────────────────────

    public void Uninstall(string gameName, string installPath)
    {
        var record = LoadRecords().FirstOrDefault(r =>
            r.GameName.Equals(gameName, StringComparison.OrdinalIgnoreCase)
            && r.InstallPath.Equals(installPath, StringComparison.OrdinalIgnoreCase));
        var dllName = record?.DllName ?? DefaultDllName;
        CrashReporter.Log($"[Gyro4AllService.Uninstall] '{gameName}' ({dllName}) in '{installPath}'");

        try
        {
            RemoveDll(installPath, dllName);
            var folder = FileHelper.SafeCombine(installPath, FolderName);
            if (folder != null && Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
            RestoreRuntimes(installPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[Gyro4AllService.Uninstall] Failed for '{gameName}' — {ex.Message}");
            throw new InvalidOperationException(L("Couldn't remove Gyro4All (is the game running?): {0}", ex.Message), ex);
        }
        RemoveRecord(gameName, installPath);
    }

    /// <summary>Deletes RHI's proxy DLL and restores / drops its .original (upstream: delete the DLL).</summary>
    private static void RemoveDll(string installPath, string dllName)
    {
        var dll = FileHelper.SafeCombine(installPath, dllName);
        if (dll == null) return;
        if (File.Exists(dll + ".original"))
        {
            AuxInstallService.SentinelRestore(dll);
            // A locked file keeps its sentinel and the file: surface that instead of reporting success
            if (File.Exists(dll + ".original") && File.Exists(dll))
                throw new IOException($"{dllName} is in use");
        }
        else if (File.Exists(dll))
        {
            File.Delete(dll);
        }
    }

    // ── Game's own old Visual C++ runtime ──────────────────────────────────────────
    // GyroLib is built with VS 14.51; an app-local MSVCP140.dll / MSVCP140_2.dll older than 14.40 in the exe
    // folder crashes it, so Gyro4All turns gyro off and tells the user to rename both so the system's newer
    // copies load (Alan Wake 2 ships 14.34). RHI offers that rename (the user clicks), keeping the files as
    // <name>.gyro4all-original, and puts them back when Gyro4All is uninstalled.

    /// <summary>The DLLs Gyro4All says to rename (its log: VCRUNTIME140 is "not known to break it").</summary>
    public static readonly string[] RuntimeDllNames = { "msvcp140.dll", "msvcp140_2.dll" };
    public const string RuntimeBackupSuffix = ".gyro4all-original";
    private static readonly Version MinRuntime = new(14, 40);

    public Gyro4AllRuntimeStatus CheckGameRuntimes(string installPath, bool is32Bit)
    {
        var old = new List<(string Name, string Version)>();
        if (!string.IsNullOrEmpty(installPath) && Directory.Exists(installPath))
            foreach (var name in RuntimeDllNames)
            {
                var path = FileHelper.SafeCombine(installPath, name);
                if (path != null && ReadRuntimeVersion(path) is { } v && v < MinRuntime)
                    old.Add((name, v.ToString()));
            }

        // RHI is a 64-bit process: System32 = 64-bit DLLs, SysWOW64 = 32-bit
        var sysDir = Environment.GetFolderPath(is32Bit ? Environment.SpecialFolder.SystemX86 : Environment.SpecialFolder.System);
        Version? sysVersion = null;
        foreach (var name in RuntimeDllNames)
        {
            var v = ReadRuntimeVersion(Path.Combine(sysDir, name));
            if (v == null) { sysVersion = null; break; }
            if (sysVersion == null || v < sysVersion) sysVersion = v;
        }
        return new Gyro4AllRuntimeStatus(old, sysVersion != null && sysVersion >= MinRuntime, sysVersion?.ToString());
    }

    /// <summary>Major.minor of a DLL's file version, or null when it's missing or has none.</summary>
    private static Version? ReadRuntimeVersion(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var info = System.Diagnostics.FileVersionInfo.GetVersionInfo(path);
            return info.FileMajorPart == 0 && info.FileMinorPart == 0 ? null : new Version(info.FileMajorPart, info.FileMinorPart);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FileNotFoundException)
        {
            CrashReporter.Log($"[Gyro4AllService.ReadRuntimeVersion] '{path}' — {ex.Message}");
            return null;
        }
    }

    public int RenameOldRuntimes(string installPath, bool is32Bit)
    {
        var status = CheckGameRuntimes(installPath, is32Bit);
        if (!status.SystemOk)
            throw new InvalidOperationException(L("Windows' own Visual C++ runtime is missing or too old. Install the latest Microsoft Visual C++ Redistributable first."));
        int renamed = 0;
        try
        {
            foreach (var (name, version) in status.Old)
            {
                var path = FileHelper.SafeCombine(installPath, name);
                if (path == null) continue;
                // A backup from an earlier rename is the same game file (a game update / verify put it back)
                File.Move(path, path + RuntimeBackupSuffix, overwrite: true);
                renamed++;
                CrashReporter.Log($"[Gyro4AllService.RenameOldRuntimes] Renamed {name} {version} → {name}{RuntimeBackupSuffix} in '{installPath}'");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[Gyro4AllService.RenameOldRuntimes] Failed in '{installPath}' — {ex.Message}");
            throw new InvalidOperationException(L("Couldn't rename the game's Visual C++ files (is the game running?): {0}", ex.Message), ex);
        }
        return renamed;
    }

    /// <summary>Puts back the runtime DLLs RHI renamed. A game file that came back meanwhile wins; the backup is dropped.</summary>
    private static void RestoreRuntimes(string installPath)
    {
        foreach (var name in RuntimeDllNames)
        {
            var path = FileHelper.SafeCombine(installPath, name);
            if (path == null || !File.Exists(path + RuntimeBackupSuffix)) continue;
            if (File.Exists(path))
            {
                File.Delete(path + RuntimeBackupSuffix);
                CrashReporter.Log($"[Gyro4AllService.RestoreRuntimes] {name} is back in '{installPath}' — dropped the backup");
            }
            else
            {
                File.Move(path + RuntimeBackupSuffix, path);
                CrashReporter.Log($"[Gyro4AllService.RestoreRuntimes] Restored {name} in '{installPath}'");
            }
        }
    }

    // ── Persistence ────────────────────────────────────────────────────────────────

    public List<Gyro4AllInstalledRecord> GetRecords() => LoadRecords();

    private static bool Matches(Gyro4AllInstalledRecord r, string gameName, string? store, string installPath)
        => r.GameName.Equals(gameName, StringComparison.OrdinalIgnoreCase)
           && r.Store.Equals(store ?? "", StringComparison.OrdinalIgnoreCase)
           && r.InstallPath.Equals(installPath, StringComparison.OrdinalIgnoreCase);

    public int RenameRecords(string oldName, string newName, string? installPath = null)
    {
        lock (SafeJsonFile.LockFor(DbPath))
        {
            var db = LoadRecords();
            int n = RecordRename.Apply(db, oldName, newName, installPath, r => r.GameName, (r, v) => r.GameName = v, r => r.InstallPath,
                (a, b) => RecordRename.SamePath(a.InstallPath, b.InstallPath));
            if (n > 0) { SaveRecords(db); CrashReporter.Log($"[Gyro4AllService.RenameRecords] '{oldName}' → '{newName}': {n} record(s)"); }
            return n;
        }
    }

    public int RepointRecords(string gameName, string oldPath, string newPath)
    {
        lock (SafeJsonFile.LockFor(DbPath))
        {
            var db = LoadRecords();
            int changed = 0;
            foreach (var r in db.Where(r => r.GameName.Equals(gameName, StringComparison.OrdinalIgnoreCase)
                                         && r.InstallPath.Equals(oldPath, StringComparison.OrdinalIgnoreCase)).ToList())
            {
                bool newExists = db.Any(o => o != r && o.GameName.Equals(gameName, StringComparison.OrdinalIgnoreCase)
                                             && o.InstallPath.Equals(newPath, StringComparison.OrdinalIgnoreCase));
                if (newExists) db.Remove(r); else r.InstallPath = newPath;
                changed++;
                CrashReporter.Log($"[Gyro4AllService.RepointRecords] '{gameName}': {(newExists ? "dropped old record (new folder has one)" : "moved")} '{oldPath}' → '{newPath}'");
            }
            if (changed > 0) SaveRecords(db);
            return changed;
        }
    }

    private List<Gyro4AllInstalledRecord> LoadRecords() => SafeJsonFile.ReadList<Gyro4AllInstalledRecord>(DbPath);

    private void SaveRecords(List<Gyro4AllInstalledRecord> records) =>
        SafeJsonFile.Write(DbPath, records, "Gyro4AllService.SaveRecords", SafeJsonFile.Indented);

    private void SaveRecord(Gyro4AllInstalledRecord record)
    {
        lock (SafeJsonFile.LockFor(DbPath))
        {
            var records = LoadRecords();
            var i = records.FindIndex(r =>
                r.GameName.Equals(record.GameName, StringComparison.OrdinalIgnoreCase) &&
                r.InstallPath.Equals(record.InstallPath, StringComparison.OrdinalIgnoreCase));
            if (i >= 0) records[i] = record; else records.Add(record);
            SaveRecords(records);
        }
    }

    private void RemoveRecord(string gameName, string installPath)
    {
        lock (SafeJsonFile.LockFor(DbPath))
        {
            var records = LoadRecords();
            records.RemoveAll(r =>
                r.GameName.Equals(gameName, StringComparison.OrdinalIgnoreCase) &&
                r.InstallPath.Equals(installPath, StringComparison.OrdinalIgnoreCase));
            SaveRecords(records);
        }
    }
}
