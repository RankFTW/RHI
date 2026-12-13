// SafeModeService.cs -- "Launch in safe mode (no mods)": sets the files RHI's components load through aside as
// <name>.safemode, puts the game's own files back in their place, and undoes both once the game has closed.
// What was moved is saved before the first rename (safe_mode.json), so it's also undone after a crash or restart.
using System.Diagnostics;
using System.Text.Json;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.Services;

/// <summary>One file set aside. <see cref="GameFile"/> = where the game's own copy is kept while the mod is in place.</summary>
public sealed class SafeModeFile
{
    public string Path { get; set; } = "";
    public string? GameFile { get; set; }
}

/// <summary>A game whose mods are set aside.</summary>
public sealed class SafeModeGame
{
    public string GameName { get; set; } = "";
    public string Store { get; set; } = "";
    public string InstallPath { get; set; } = "";
    public DateTime StartedUtc { get; set; } = DateTime.UtcNow;
    public List<SafeModeFile> Files { get; set; } = new();
}

public sealed class SafeModeService
{
    public const string Suffix = ".safemode";

    /// <summary>A file that turned up at a mod's name while the mods were set aside: kept under this suffix, never deleted.</summary>
    internal const string NewcomerSuffix = ".during-safemode";

    public static SafeModeService Default { get; } = new(RhiPaths.Combine("safe_mode.json"));

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly string _path;
    private readonly object _lock = new();
    private readonly HashSet<string> _skipped = new(StringComparer.OrdinalIgnoreCase);
    private List<SafeModeGame>? _games;

    public SafeModeService(string path) => _path = path;

    /// <summary>Raised (any thread) when a game enters or leaves safe mode.</summary>
    public event Action? Changed;

    // ── State ─────────────────────────────────────────────────────────────────

    public bool AnyActive { get { lock (_lock) return Load().Count > 0; } }

    public List<SafeModeGame> GetAll() { lock (_lock) return Load().ToList(); }

    public SafeModeGame? Find(string? installPath)
    {
        if (string.IsNullOrEmpty(installPath)) return null;
        lock (_lock) return Load().FirstOrDefault(g => InstallFolderMover.SamePath(g.InstallPath, installPath));
    }

    public bool IsActive(string? installPath) => Find(installPath) != null;

    /// <summary>
    /// For anything that writes mods into game folders on its own: true = leave this game alone now. The game gets its
    /// shaders and add-ons once the mods are back (<see cref="TakeSkipped"/>).
    /// </summary>
    public static bool ShouldSkip(string installPath, string what)
    {
        if (!Default.IsActive(installPath)) return false;
        lock (Default._lock) Default._skipped.Add(InstallFolderMover.Norm(installPath));
        CrashReporter.Log($"[SafeModeService] {what} left out for '{installPath}' — its mods are set aside (safe mode)");
        return true;
    }

    internal bool TakeSkipped(string installPath)
    {
        lock (_lock) return _skipped.Remove(InstallFolderMover.Norm(installPath));
    }

    /// <summary>File.Exists for install records: a file set aside by safe mode still counts as installed.</summary>
    public static bool ExistsOrAside(string path) => File.Exists(path) || (File.Exists(path + Suffix) && Default.AnyActive);

    // ── What to set aside ─────────────────────────────────────────────────────

    private static readonly HashSet<string> LoaderNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "dxgi.dll", "d3d8.dll", "d3d9.dll", "d3d10.dll", "d3d10_1.dll", "d3d10core.dll", "d3d11.dll", "d3d12.dll", "ddraw.dll",
        "opengl32.dll", "dinput.dll", "dinput8.dll", "dsound.dll", "winmm.dll", "version.dll", "winhttp.dll", "wininet.dll",
        "dbghelp.dll", "msacm32.dll", "msvfw32.dll", "xinput1_1.dll", "xinput1_2.dll", "xinput1_3.dll", "xinput1_4.dll",
        "xinput9_1_0.dll",
    };

    /// <summary>A Windows DLL name: games load such a file from their own folder first, which is how mods get in.</summary>
    internal static bool IsLoaderName(string fileName) =>
        LoaderNames.Contains(fileName)
        || (fileName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
            && File.Exists(Path.Combine(Environment.SystemDirectory, fileName)));

    private static bool IsModOnlyType(string fileName) =>
        Path.GetExtension(fileName).ToLowerInvariant() is ".asi" or ".addon" or ".addon32" or ".addon64";

    /// <summary>
    /// The files to set aside, from RHI's own inventory of the game (<paramref name="inventory"/>: what Change install
    /// folder would move) plus the DLSS / Streamline files it swapped anywhere under <paramref name="dlssRoot"/>.
    /// Only files a game loads: shaders, presets and settings do nothing without them and stay.
    /// A DLL without RHI's backup beside it is only taken when it's a mod's entry point (a Windows DLL name, or ReShade);
    /// any other could be the game's own, and nothing loads it once the entry points are gone.
    /// </summary>
    public static List<SafeModeFile> PlanFiles(FolderMovePlan inventory, string? dlssRoot)
    {
        var entries = inventory.Groups.SelectMany(g => g.Entries.Where(e => !e.IsDirectory).Select(e => (Group: g.Name, Entry: e))).ToList();
        var listed = entries.Select(e => e.Entry.Source).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var files = new Dictionary<string, SafeModeFile>(StringComparer.OrdinalIgnoreCase);

        foreach (var (group, e) in entries)
        {
            var name = Path.GetFileName(e.Source);
            if (files.ContainsKey(e.Source) || !File.Exists(e.Source)) continue;
            if (IsModOnlyType(name)) { files[e.Source] = new SafeModeFile { Path = e.Source }; continue; }

            bool reShade = group.StartsWith("ReShade", StringComparison.Ordinal);
            // Vulkan: ReShade is a layer shared by every game. It stays out of games without a reshade.ini
            // beside the exe, so setting that file aside turns it off for this game only.
            if (group == "ReShade (Vulkan)" && name.Equals("reshade.ini", StringComparison.OrdinalIgnoreCase))
            {
                files[e.Source] = new SafeModeFile { Path = e.Source };
                continue;
            }
            if (!name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) continue;

            var backup = e.Source + (e.BackupSuffix ?? ".original");
            var hooked = InstallFolderMover.HookedPath(e.Source);
            // At XHooked.dll there can be another of RHI's files (loaded by ASI Loader), not the game's X.dll
            bool hasHooked = e.HookedBackup && File.Exists(hooked) && !listed.Contains(hooked);
            if (!File.Exists(backup) && !hasHooked && !IsLoaderName(name) && !reShade) continue;
            files[e.Source] = new SafeModeFile { Path = e.Source, GameFile = hasHooked ? hooked : GameCopy(backup) };
        }

        foreach (var backup in DlssBackups(dlssRoot))
        {
            var path = backup[..^".original".Length];
            if (!files.ContainsKey(path) && File.Exists(path))
                files[path] = new SafeModeFile { Path = path, GameFile = GameCopy(backup) };
        }
        return files.Values.ToList();
    }

    /// <summary>The backup when it holds the game's own file; null for RHI's empty marker, or another mod's file.</summary>
    private static string? GameCopy(string backup)
    {
        try
        {
            if (!File.Exists(backup) || new FileInfo(backup).Length == 0) return null;
            if (!IsKnownMod(backup)) return backup;
            CrashReporter.Log($"[SafeModeService.PlanFiles] '{backup}' is another mod's file — not put back for safe mode");
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[SafeModeService.PlanFiles] '{backup}' — {ex.Message}");
            return null;
        }
    }

    private static readonly string[] ModWords =
        { "ReShade", "ASI Loader", "Special K", "OptiScaler", "DXVK", "ENBSeries", "dgVoodoo", "Display Commander", "DLSS Enabler", "RTSS" };

    private static bool IsKnownMod(string path)
    {
        var v = FileVersionInfo.GetVersionInfo(path);
        var text = string.Join("|", v.ProductName, v.FileDescription, v.InternalName, v.OriginalFilename, v.CompanyName);
        return ModWords.Any(w => text.Contains(w, StringComparison.OrdinalIgnoreCase));
    }

    private static IEnumerable<string> DlssBackups(string? root)
    {
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return Array.Empty<string>();
        try
        {
            var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 12 };
            return Directory.EnumerateFiles(root, "*.dll.original", options)
                .Where(f => InstallFolderMigrationService.IsDlssFamily(Path.GetFileNameWithoutExtension(f))).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[SafeModeService.DlssBackups] '{root}' — {ex.Message}");
            return Array.Empty<string>();
        }
    }

    /// <summary>Mod entry points beside the exe that aren't RHI's, so safe mode leaves them: the user is told their names.</summary>
    public static List<string> OtherMods(string installPath, IEnumerable<SafeModeFile> files)
    {
        var ours = files.Select(f => f.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        try
        {
            return Directory.EnumerateFiles(installPath)
                .Where(f => !ours.Contains(f))
                .Where(f => f.EndsWith(".asi", StringComparison.OrdinalIgnoreCase) || LoaderNames.Contains(Path.GetFileName(f)))
                .Select(f => Path.GetFileName(f)).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[SafeModeService.OtherMods] '{installPath}' — {ex.Message}");
            return new();
        }
    }

    // ── Set aside / put back ──────────────────────────────────────────────────

    /// <summary>Sets the files aside: all of them, or none and the reason. Blocking file work.</summary>
    public string? TurnOn(string gameName, string store, string installPath, List<SafeModeFile> files)
    {
        if (IsActive(installPath)) return L("This game's mods are already set aside.");
        foreach (var f in files)
        {
            if (File.Exists(f.Path + Suffix))
                return L("{0} is in the game folder already, from an earlier safe mode launch. Delete or rename it first.", Path.GetFileName(f.Path) + Suffix);
            foreach (var p in new[] { f.Path, f.GameFile })
                if (p != null && InstallFolderMover.TryOpenExclusive(p) is { } locked)
                    return L("{0} can't be changed: {1}", Path.GetFileName(p), locked);
        }

        var game = new SafeModeGame { GameName = gameName, Store = store, InstallPath = installPath, Files = files };
        lock (_lock)
        {
            Load().Add(game);
            if (Save() is { } unsaved) { Load().Remove(game); return unsaved; } // without a record nothing may move
        }
        try
        {
            foreach (var f in files)
            {
                File.Move(f.Path, f.Path + Suffix);
                if (f.GameFile != null) File.Move(f.GameFile, f.Path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[SafeModeService.TurnOn] '{gameName}' — {ex.Message}; putting everything back");
            TurnOff(installPath);
            return ex.Message;
        }
        CrashReporter.Log($"[SafeModeService.TurnOn] '{gameName}' in '{installPath}': set aside "
            + string.Join(", ", files.Select(f => Path.GetRelativePath(installPath, f.Path) + (f.GameFile != null ? " (game's own back)" : ""))));
        Changed?.Invoke();
        return null;
    }

    /// <summary>
    /// Puts the mods back. Safe to run again after any interruption: each file is judged by what's on disk now.
    /// Returns the names that couldn't be put back (still in use); those stay saved for the next try. Blocking file work.
    /// </summary>
    public List<string> TurnOff(string installPath)
    {
        var failed = new List<string>();
        SafeModeGame? game;
        lock (_lock)
        {
            game = Load().FirstOrDefault(g => InstallFolderMover.SamePath(g.InstallPath, installPath));
            if (game == null) return failed;
            var left = new List<SafeModeFile>();
            foreach (var f in game.Files)
            {
                try { PutBack(f); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    CrashReporter.Log($"[SafeModeService.TurnOff] '{f.Path}' — {ex.Message}");
                    failed.Add(Path.GetFileName(f.Path));
                    left.Add(f);
                }
            }
            if (left.Count == 0) Load().Remove(game);
            else game.Files = left;
            Save();
        }
        CrashReporter.Log(failed.Count == 0
            ? $"[SafeModeService.TurnOff] '{game.GameName}': mods are back"
            : $"[SafeModeService.TurnOff] '{game.GameName}': not back yet: {string.Join(", ", failed)}");
        if (failed.Count == 0) Changed?.Invoke();
        return failed;
    }

    private static void PutBack(SafeModeFile f)
    {
        var aside = f.Path + Suffix;
        if (!File.Exists(aside))
        {
            // Never set aside, or back already — unless the folder itself can't be seen (drive unplugged)
            if (!Directory.Exists(Path.GetDirectoryName(f.Path))) throw new DirectoryNotFoundException("folder not found");
            return;
        }
        if (File.Exists(f.Path))
        {
            if (f.GameFile != null && !File.Exists(f.GameFile)) File.Move(f.Path, f.GameFile);
            else
            {
                CrashReporter.Log($"[SafeModeService.PutBack] '{f.Path}' appeared during safe mode — kept as '{Path.GetFileName(f.Path) + NewcomerSuffix}'");
                File.Move(f.Path, f.Path + NewcomerSuffix, overwrite: true);
            }
        }
        File.Move(aside, f.Path);
    }

    /// <summary>Forgets a game whose folder is gone for good (the user was told).</summary>
    public void Forget(string installPath)
    {
        lock (_lock) { if (Load().RemoveAll(g => InstallFolderMover.SamePath(g.InstallPath, installPath)) > 0) Save(); }
        Changed?.Invoke();
    }

    // ── Saved state ───────────────────────────────────────────────────────────

    private List<SafeModeGame> Load()
    {
        if (_games != null) return _games;
        _games = new();
        try
        {
            if (File.Exists(_path))
                _games = JsonSerializer.Deserialize<List<SafeModeGame>>(File.ReadAllText(_path)) ?? new();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            CrashReporter.Log($"[SafeModeService.Load] Couldn't read '{_path}' — {ex.Message}");
        }
        return _games;
    }

    private string? Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            if (_games == null || _games.Count == 0) { File.Delete(_path); return null; }
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_games, JsonOptions));
            File.Move(tmp, _path, overwrite: true);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[SafeModeService.Save] Couldn't write '{_path}' — {ex.Message}");
            return ex.Message;
        }
    }
}
