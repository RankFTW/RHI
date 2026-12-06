// Gyro4AllService.Disk.cs -- what the Gyro4All row reads from the game folder: a copy installed by hand (taken over
// on request), the mod's log (did it load last session?), an ASI loader for gyro4all.asi, and switching the name
// RHI's copy loads under (upstream: winmm.dll, version.dll when that doesn't load, gyro4all.asi with an ASI loader).
using System.Diagnostics;
using RenoDXCommander.Models;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.Services;

/// <summary>A Gyro4All copy found in a game folder that RHI has no record of.</summary>
public sealed record Gyro4AllManualInstall(string DllName, string Version);

/// <summary>Gyro4All's log for a game: where it is and when it was last written (null = none yet).</summary>
public sealed record Gyro4AllLogStatus(string? LogPath, DateTime? LastWriteLocal);

public partial class Gyro4AllService
{
    private const string ProductName = "Gyro4All";

    /// <summary>The file's version info says it's Gyro4All.</summary>
    internal static bool IsGyro4AllFile(string path)
    {
        try
        {
            return File.Exists(path)
                   && string.Equals(FileVersionInfo.GetVersionInfo(path).ProductName?.Trim(), ProductName, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FileNotFoundException)
        {
            CrashReporter.Log($"[Gyro4AllService.IsGyro4AllFile] '{path}' — {ex.Message}");
            return false;
        }
    }

    public Gyro4AllManualInstall? FindManualInstall(string installPath)
    {
        if (string.IsNullOrEmpty(installPath) || !Directory.Exists(installPath)) return null;
        foreach (var name in InstallNames)
        {
            var path = FileHelper.SafeCombine(installPath, name);
            if (path == null || !IsGyro4AllFile(path)) continue;
            string version;
            try { version = FileVersionInfo.GetVersionInfo(path).FileVersion?.Trim() ?? ""; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FileNotFoundException) { version = ""; }
            return new Gyro4AllManualInstall(name, version);
        }
        return null;
    }

    public Gyro4AllInstalledRecord AdoptManualInstall(string gameName, string installPath, bool is32Bit, string? store)
    {
        var found = FindManualInstall(installPath)
                    ?? throw new InvalidOperationException(L("No Gyro4All copy was found in the game folder."));
        var record = new Gyro4AllInstalledRecord
        {
            GameName = gameName,
            InstallPath = installPath,
            Store = store ?? "",
            DllName = found.DllName,
            InstalledVersion = found.Version,
            Is32Bit = is32Bit,
            InstalledAt = DateTime.UtcNow,
        };
        SaveRecord(record);
        CrashReporter.Log($"[Gyro4AllService.AdoptManualInstall] '{gameName}': took over Gyro4All {found.Version} as {found.DllName} in '{installPath}'");
        return record;
    }

    public Gyro4AllLogStatus ReadLogStatus(string installPath)
    {
        try
        {
            var candidates = new List<string>();
            if (FileHelper.SafeCombine(installPath, Path.Combine(FolderName, "Gyro4All.log")) is { } local) candidates.Add(local);
            // Folders the game can't write to: %LOCALAPPDATA%\Gyro4All\<exe name>\ (upstream dllmain.cpp user_data_dir)
            var userRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Gyro4All");
            if (Directory.Exists(userRoot) && Directory.Exists(installPath))
                foreach (var exe in Directory.EnumerateFiles(installPath, "*.exe"))
                    candidates.Add(Path.Combine(userRoot, Path.GetFileNameWithoutExtension(exe), "Gyro4All.log"));
            // The log is rewritten every session, so its time is the last time the mod ran
            var newest = candidates.Where(File.Exists).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
            return newest == null ? new Gyro4AllLogStatus(null, null) : new Gyro4AllLogStatus(newest, File.GetLastWriteTime(newest));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[Gyro4AllService.ReadLogStatus] '{installPath}' — {ex.Message}");
            return new Gyro4AllLogStatus(null, null);
        }
    }

    /// <summary>An ASI loader DLL in the exe folder (Ultimate ASI Loader or a build of it), found by its version info.</summary>
    public static bool HasAsiLoaderOnDisk(string installPath, bool is32Bit)
    {
        if (string.IsNullOrEmpty(installPath) || !Directory.Exists(installPath)) return false;
        var names = is32Bit ? UltimateAsiLoaderService.Win32Names : UltimateAsiLoaderService.Win64Names;
        foreach (var name in names)
        {
            var path = FileHelper.SafeCombine(installPath, name);
            if (path == null || !File.Exists(path)) continue;
            try
            {
                var info = FileVersionInfo.GetVersionInfo(path);
                if ((info.ProductName ?? "").Contains("ASI Loader", StringComparison.OrdinalIgnoreCase)
                    || (info.FileDescription ?? "").Contains("ASI Loader", StringComparison.OrdinalIgnoreCase)
                    || (info.ProductName ?? "").Contains("ASI-Loader", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FileNotFoundException)
            {
                CrashReporter.Log($"[Gyro4AllService.HasAsiLoaderOnDisk] '{path}' — {ex.Message}");
            }
        }
        return false;
    }

    public Gyro4AllInstalledRecord SwitchDllName(string gameName, string installPath, string newName)
    {
        if (!InstallNames.Contains(newName, StringComparer.OrdinalIgnoreCase))
            throw new InvalidOperationException(L("Gyro4All can only be installed as {0}.", string.Join(", ", InstallNames)));
        var record = LoadRecords().FirstOrDefault(r =>
                         r.GameName.Equals(gameName, StringComparison.OrdinalIgnoreCase)
                         && r.InstallPath.Equals(installPath, StringComparison.OrdinalIgnoreCase))
                     ?? throw new InvalidOperationException(L("Gyro4All isn't installed by RHI in this game."));
        if (record.DllName.Equals(newName, StringComparison.OrdinalIgnoreCase)) return record;

        var from = FileHelper.SafeCombine(installPath, record.DllName);
        var to = FileHelper.SafeCombine(installPath, newName);
        if (from == null || to == null || !File.Exists(from))
            throw new InvalidOperationException(L("Gyro4All's {0} is missing from the game folder. Reinstall it.", record.DllName));

        var tmp = to + ".rhi-tmp";
        try
        {
            File.Copy(from, tmp, overwrite: true);
            // The old name first: a running game locks it, and then nothing has changed yet
            RemoveDll(installPath, record.DllName);
            AuxInstallService.SentinelBackupReplacingOwn(to, IsGyro4AllFile(to));
            File.Move(tmp, to, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[Gyro4AllService.SwitchDllName] '{gameName}' {record.DllName} → {newName} failed — {ex.Message}");
            throw new InvalidOperationException(L("Couldn't rename Gyro4All (is the game running?): {0}", ex.Message), ex);
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { CrashReporter.Log($"[Gyro4AllService.SwitchDllName] Couldn't delete '{tmp}' — {ex.Message}"); }
        }

        CrashReporter.Log($"[Gyro4AllService.SwitchDllName] '{gameName}': {record.DllName} → {newName}");
        record.DllName = newName;
        SaveRecord(record);
        return record;
    }
}
