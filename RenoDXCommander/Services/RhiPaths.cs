// RhiPaths.cs — Single source of truth for RHI's data directory.
// Default: %LocalAppData%\RHI (all existing installs).
// Self-contained / local mode: <installDir>\Data, enabled by the presence of <installDir>\portable.mode.
// Call Initialize() at the very start of Program.Main() before any service or CrashReporter runs.

using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.Services;

public static class RhiPaths
{
    public const string MarkerFileName = "portable.mode";
    public const string LocalFolderName = "Data";

    private static string? _overrideDataDir;
    private static bool _initialized;
    private static bool _isLocalMode;

    /// <summary>Folder containing RHI.exe.</summary>
    public static string ExeDir =>
        Path.GetDirectoryName(Environment.ProcessPath) is { Length: > 0 } dir
            ? dir
            : AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    /// <summary>Default per-user AppData folder (%LocalAppData%\RHI).</summary>
    public static string AppDataDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RHI");

    /// <summary>Self-contained data folder next to RHI.exe (&lt;installDir&gt;\Data).</summary>
    public static string LocalDataDir => Path.Combine(ExeDir, LocalFolderName);

    /// <summary>Marker file next to RHI.exe that selects LocalDataDir on startup.</summary>
    public static string MarkerPath => Path.Combine(ExeDir, MarkerFileName);

    /// <summary>True when RHI is configured to store all of its data in &lt;installDir&gt;\Data.</summary>
    public static bool IsLocalMode
    {
        get
        {
            EnsureInitialized();
            return _isLocalMode;
        }
    }

    /// <summary>Active RHI data root (%LocalAppData%\RHI or &lt;installDir&gt;\Data, or RHI_DATA_DIR in tests).</summary>
    public static string DataDir
    {
        get
        {
            EnsureInitialized();
            if (!string.IsNullOrEmpty(_overrideDataDir)) return _overrideDataDir;
            return _isLocalMode ? LocalDataDir : AppDataDir;
        }
    }

    /// <summary>
    /// True on a brand-new install where neither AppData nor the local Data folder has settings yet
    /// and no portable marker exists. Used to defer writing startup logs until SetupWindow finishes.
    /// </summary>
    public static bool IsFreshInstall
    {
        get
        {
            EnsureInitialized();
            if (!string.IsNullOrEmpty(_overrideDataDir)) return false;
            return !_isLocalMode
                && !File.Exists(Path.Combine(AppDataDir, "settings.json"))
                && !File.Exists(Path.Combine(LocalDataDir, "settings.json"));
        }
    }

    public static string Combine(string part1) => Path.Combine(DataDir, part1);
    public static string Combine(string part1, string part2) => Path.Combine(DataDir, part1, part2);
    public static string Combine(string part1, string part2, string part3) => Path.Combine(DataDir, part1, part2, part3);
    public static string Combine(params string[] parts)
    {
        var all = new string[parts.Length + 1];
        all[0] = DataDir;
        Array.Copy(parts, 0, all, 1, parts.Length);
        return Path.Combine(all);
    }

    /// <summary>Resolves the active data directory from RHI_DATA_DIR or portable.mode. Safe to call multiple times.</summary>
    public static void Initialize()
    {
        var envOverride = Environment.GetEnvironmentVariable("RHI_DATA_DIR");
        _overrideDataDir = string.IsNullOrWhiteSpace(envOverride) ? null : envOverride;
        _isLocalMode = string.IsNullOrEmpty(_overrideDataDir) && File.Exists(MarkerPath);
        _initialized = true;
    }

    private static void EnsureInitialized()
    {
        if (!_initialized) Initialize();
    }

    /// <summary>
    /// Commits the data-location choice made on the first-run SetupWindow before MainWindow is created.
    /// Creates the marker and Data folder when <paramref name="useLocal"/> is true, switches DataDir,
    /// invalidates cached settings, and flushes deferred startup logs into the chosen folder.
    /// </summary>
    public static void CommitFirstRunChoice(bool useLocal)
    {
        EnsureInitialized();
        if (useLocal)
        {
            Directory.CreateDirectory(LocalDataDir);
            SetLocalModeMarker(true);
            _isLocalMode = true;
        }
        else
        {
            Directory.CreateDirectory(AppDataDir);
            _isLocalMode = false;
        }
        SettingsFile.InvalidateSnapshot();
        CrashReporter.ActivateDiskLogging();
    }

    /// <summary>Creates or deletes the portable.mode marker next to RHI.exe.</summary>
    public static void SetLocalModeMarker(bool enable) => SetLocalModeMarker(ExeDir, enable);

    internal static void SetLocalModeMarker(string exeDir, bool enable)
    {
        var marker = Path.Combine(exeDir, MarkerFileName);
        if (enable)
        {
            File.WriteAllText(marker,
                "RHI self-contained mode: all RHI data is stored in the Data subfolder next to RHI.exe.\r\n" +
                "Delete this file (or switch in Settings > Tools & Maintenance) to return to %LocalAppData%\\RHI.\r\n");
        }
        else if (File.Exists(marker))
        {
            File.Delete(marker);
        }
    }

    /// <summary>Tests whether RHI's installation folder can be written to (fails in Program Files without elevation).</summary>
    public static bool CanWriteLocalFolder(out string? reason) => CanWriteFolder(ExeDir, LocalDataDir, isLocal: true, out reason);

    /// <summary>Tests whether <paramref name="targetDir"/> (or its parent if it doesn't exist yet) is writable.</summary>
    public static bool CanWriteDirectory(string targetDir, out string? reason) =>
        CanWriteFolder(Path.GetDirectoryName(targetDir) ?? targetDir, targetDir, isLocal: false, out reason);

    internal static bool CanWriteFolder(string exeOrParentDir, string targetDataDir, bool isLocal, out string? reason)
    {
        var probeDir = Directory.Exists(targetDataDir) ? targetDataDir : exeOrParentDir;
        var probeFile = Path.Combine(probeDir, $".rhi_write_test_{Guid.NewGuid():N}.tmp");
        try
        {
            Directory.CreateDirectory(probeDir);
            File.WriteAllText(probeFile, "ok");
            File.Delete(probeFile);
            if (isLocal && Directory.Exists(targetDataDir))
            {
                // Also verify we can write the marker next to RHI.exe
                var markerProbe = Path.Combine(exeOrParentDir, $".rhi_write_test_{Guid.NewGuid():N}.tmp");
                File.WriteAllText(markerProbe, "ok");
                File.Delete(markerProbe);
            }
            reason = null;
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            if (isLocal && IsUnderProgramFiles(exeOrParentDir))
                reason = L("RHI is installed in Program Files, which Windows protects from writing. Move or reinstall RHI to another folder (e.g. D:\\RHI) or enable Admin Mode to store data here.");
            else
                reason = L("RHI cannot write to '{0}': {1}", probeDir, ex.Message);
            return false;
        }
    }

    internal static bool IsUnderProgramFiles(string path)
    {
        var norm = path.Replace('/', '\\').TrimEnd('\\') + "\\";
        foreach (var pf in new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        })
        {
            if (!string.IsNullOrEmpty(pf))
            {
                var pfNorm = pf.Replace('/', '\\').TrimEnd('\\') + "\\";
                if (norm.StartsWith(pfNorm, StringComparison.OrdinalIgnoreCase)) return true;
            }
        }
        return false;
    }

    /// <summary>Test hook: temporarily overrides DataDir and IsLocalMode.</summary>
    internal static void SetOverrideForTests(string? dataDir, bool isLocalMode = false)
    {
        _overrideDataDir = dataDir;
        _isLocalMode = isLocalMode;
        _initialized = true;
    }
}
