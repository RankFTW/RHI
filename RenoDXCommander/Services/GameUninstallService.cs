// GameUninstallService.cs -- game menu › Uninstall game: finds a store's own uninstaller, starts it, and tells when the
// game is really gone. RHI's own clean-up (components, records, what's left in the folder) is MainWindow.UninstallGame.cs.
//
// An .exe is only ever taken from HKLM (admins write it): RHI may run elevated and HKCU is open to every program.
// HKCU gives nothing but the new Epic launcher's link.

using System.Diagnostics;
using System.Security;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.Services;

public enum GameUninstallKind
{
    /// <summary>A store link (Steam, Epic, Ubisoft Connect): the store asks and uninstalls.</summary>
    StoreLink,
    /// <summary>The game's registered uninstaller (GOG, EA, Battle.net, Rockstar, games with their own installer).</summary>
    Uninstaller,
    /// <summary>Xbox / Game Pass: Windows removes the package at once, with no window of its own.</summary>
    Package,
}

/// <summary>How to uninstall one game, and what disappears once it's uninstalled.</summary>
public sealed record GameUninstallPlan(GameUninstallKind Kind)
{
    public string? Uri { get; init; }
    public string? Exe { get; init; }
    public string Args { get; init; } = "";
    /// <summary>The uninstaller runs without asking anything: RHI's own question is the only one.</summary>
    public bool Quiet { get; init; }
    /// <summary>File that exists while the game is installed (Steam's appmanifest, the classic Epic launcher's .item).</summary>
    public string? MarkerFile { get; init; }
    /// <summary>Registry key that exists while the game is installed.</summary>
    public UninstallKey? MarkerKey { get; init; }
    public int? SteamAppId { get; init; }
    public string? PackageFamily { get; init; }
}

public sealed record UninstallKey(RegistryHive Hive, RegistryView View, string Path);

/// <summary>One entry of Windows' list of installed programs.</summary>
public sealed record UninstallEntry(UninstallKey Key, string Name, string Location, string Command);

public class GameUninstallService
{
    private const string UninstallRoot = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
    private readonly IGameDetectionService _detection;

    public GameUninstallService(IGameDetectionService detection) => _detection = detection;

    // ── Finding the uninstaller (file and registry reads: call off the UI thread) ─────────────

    /// <summary>The game's own way to be uninstalled, or null when there is none RHI can find.</summary>
    public GameUninstallPlan? FindPlan(Models.DetectedGame? game, string source, string name, string root)
    {
        if (string.IsNullOrWhiteSpace(root)) return null;
        try
        {
            var plan = source switch
            {
                "Steam" => SteamPlan(root, game?.SteamAppId),
                "Epic" => EpicPlan(game, root),
                "Xbox" => XboxPlan(game?.XboxAumid),
                "GOG" => GogPlan(root) ?? RegisteredPlan(name, root),
                _ => RegisteredPlan(name, root),
            };
            CrashReporter.Log($"[GameUninstallService.FindPlan] '{name}' ({source}): "
                + (plan == null ? $"no uninstaller found for '{root}'" : $"{plan.Kind} {plan.Uri ?? plan.Exe ?? plan.PackageFamily} {plan.Args}".TrimEnd()));
            return plan;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException or ArgumentException or System.Runtime.InteropServices.COMException)
        {
            CrashReporter.Log($"[GameUninstallService.FindPlan] '{name}' ({source}) failed — {ex.Message}");
            return null;
        }
    }

    private static GameUninstallPlan? SteamPlan(string root, int? appId)
    {
        var acf = SteamUpdateBlocker.FindAppManifest(root, appId);
        if (acf == null || SteamAppIdOf(acf) is not { } id) return null;
        return new(GameUninstallKind.StoreLink) { Uri = $"steam://uninstall/{id}", MarkerFile = acf, SteamAppId = id };
    }

    internal static int? SteamAppIdOf(string acfPath)
        => Regex.Match(Path.GetFileName(acfPath), @"^appmanifest_(\d+)\.acf$", RegexOptions.IgnoreCase) is { Success: true } m
           && int.TryParse(m.Groups[1].Value, out var id) ? id : null;

    private static GameUninstallPlan? EpicPlan(Models.DetectedGame? game, string root)
    {
        // New launcher: its own link, from the entry it writes for each game
        foreach (var e in ReadEntries(RegistryHive.CurrentUser, RegistryView.Default, "EpicGames-"))
        {
            if (!SameFolder(e.Location, root)) continue;
            if (StoreLinkIn(e.Command) is { } link && link.StartsWith("com.epicgames.launcher://apps/", StringComparison.OrdinalIgnoreCase)
                && link.Contains("action=uninstall", StringComparison.OrdinalIgnoreCase))
                return new(GameUninstallKind.StoreLink) { Uri = link, MarkerKey = e.Key };
        }
        // Classic launcher: one .item file per installed game
        if (string.IsNullOrEmpty(game?.EpicAppName) || string.IsNullOrEmpty(game.EpicCatalogNamespace) || string.IsNullOrEmpty(game.EpicCatalogItemId)) return null;
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Epic", "EpicGamesLauncher", "Data", "Manifests");
        if (!Directory.Exists(dir)) return null;
        var item = Directory.EnumerateFiles(dir, "*.item").FirstOrDefault(f =>
            Regex.IsMatch(File.ReadAllText(f), "\"AppName\"\\s*:\\s*\"" + Regex.Escape(game.EpicAppName) + "\""));
        if (item == null) return null;
        var app = System.Uri.EscapeDataString($"{game.EpicCatalogNamespace}:{game.EpicCatalogItemId}:{game.EpicAppName}");
        return new(GameUninstallKind.StoreLink) { Uri = $"com.epicgames.launcher://apps/{app}?action=uninstall", MarkerFile = item };
    }

    private static GameUninstallPlan? XboxPlan(string? aumid)
    {
        var family = aumid?.Split('!')[0];
        if (string.IsNullOrEmpty(family) || !PackageInstalled(family)) return null;
        return new(GameUninstallKind.Package) { PackageFamily = family };
    }

    private static GameUninstallPlan? GogPlan(string root)
    {
        const string gamesPath = @"SOFTWARE\GOG.com\Games";
        using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32);
        using var games = hklm.OpenSubKey(gamesPath);
        foreach (var id in games?.GetSubKeyNames() ?? [])
        {
            using var key = games!.OpenSubKey(id);
            if (key == null || !SameFolder(key.GetValue("path") as string, root)) continue;
            if (!string.IsNullOrEmpty(key.GetValue("dependsOn") as string)) continue; // DLC: same folder, its own uninstaller
            return PlanFor(key.GetValue("uninstallCommand") as string, new(RegistryHive.LocalMachine, RegistryView.Registry32, $@"{gamesPath}\{id}"));
        }
        return null;
    }

    private static GameUninstallPlan? RegisteredPlan(string name, string root)
    {
        var entries = ReadEntries(RegistryHive.LocalMachine, RegistryView.Registry64)
            .Concat(ReadEntries(RegistryHive.LocalMachine, RegistryView.Registry32)).ToList();
        return PickEntry(entries, name, root) is { } e ? PlanFor(e.Command, e.Key) : null;
    }

    private static GameUninstallPlan? PlanFor(string? command, UninstallKey key)
    {
        if (StoreLinkIn(command) is { } link) return new(GameUninstallKind.StoreLink) { Uri = link, MarkerKey = key };
        if (ParseCommand(command) is not { } cmd) return null;
        if (!Path.IsPathFullyQualified(cmd.Exe))
        {
            if (!Path.GetFileNameWithoutExtension(cmd.Exe).Equals("msiexec", StringComparison.OrdinalIgnoreCase)) return null;
            // "/I{product}" opens repair / change; "/X{product}" is uninstall
            cmd = (Path.Combine(Environment.SystemDirectory, "msiexec.exe"), Regex.Replace(cmd.Args, @"^/I(?=\s*\{)", "/X", RegexOptions.IgnoreCase));
        }
        if (!File.Exists(cmd.Exe)) return null;
        var quiet = QuietArgs(cmd.Exe, cmd.Args, File.Exists(Path.ChangeExtension(cmd.Exe, ".dat")));
        return new(GameUninstallKind.Uninstaller) { Exe = cmd.Exe, Args = quiet ?? cmd.Args, Quiet = quiet != null, MarkerKey = key };
    }

    private static List<UninstallEntry> ReadEntries(RegistryHive hive, RegistryView view, string prefix = "")
    {
        var result = new List<UninstallEntry>();
        using var root = RegistryKey.OpenBaseKey(hive, view);
        using var list = root.OpenSubKey(UninstallRoot);
        foreach (var sub in list?.GetSubKeyNames() ?? [])
        {
            if (!sub.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
            using var key = list!.OpenSubKey(sub);
            if (key?.GetValue("UninstallString") is not string { Length: > 0 } command) continue;
            result.Add(new(new(hive, view, $@"{UninstallRoot}\{sub}"), key.GetValue("DisplayName") as string ?? "",
                           key.GetValue("InstallLocation") as string ?? "", command));
        }
        return result;
    }

    // ── Pure parts (tests: GameUninstallTests) ───────────────────────────────────────────────

    /// <summary>
    /// The entry that belongs to the game in <paramref name="root"/>: its location is that folder, or (location left
    /// out) its uninstaller sits in it. Several = the game's name, else none: a wrong guess would uninstall something else.
    /// </summary>
    internal static UninstallEntry? PickEntry(IEnumerable<UninstallEntry> entries, string name, string root)
    {
        var all = entries.ToList();
        var matches = all.Where(e => SameFolder(e.Location, root)).ToList();
        if (matches.Count == 0)
            matches = all.Where(e => string.IsNullOrWhiteSpace(e.Location) && ParseCommand(e.Command) is { } c
                                     && Path.IsPathFullyQualified(c.Exe) && SameFolder(Path.GetDirectoryName(c.Exe), root)).ToList();
        // The 32-bit and 64-bit views can list the same entry
        matches = matches.DistinctBy(e => e.Command, StringComparer.OrdinalIgnoreCase).ToList();
        if (matches.Count <= 1) return matches.FirstOrDefault();
        static string Loose(string s) => Regex.Replace(s, @"[^\p{L}\p{Nd}]", "").ToUpperInvariant();
        var named = matches.Where(e => Loose(e.Name) == Loose(name)).ToList();
        return named.Count == 1 ? named[0] : null;
    }

    /// <summary>Splits a registry uninstall command, quoted or not, into program and arguments.</summary>
    internal static (string Exe, string Args)? ParseCommand(string? command)
    {
        var text = command?.Trim() ?? "";
        var m = Regex.Match(text, "^\"([^\"]+)\"\\s*(.*)$", RegexOptions.Singleline);
        if (!m.Success) m = Regex.Match(text, @"^(.+?\.exe)(?:\s+(.*))?$", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        return m.Success && m.Groups[1].Value.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? (m.Groups[1].Value, m.Groups[2].Value.Trim()) : null;
    }

    /// <summary>
    /// Arguments that make a known kind of uninstaller run without questions: Inno Setup (GOG; unins000.exe with its
    /// .dat) and Windows Installer. Null = unknown uninstaller, which asks in its own window.
    /// </summary>
    internal static string? QuietArgs(string exe, string args, bool hasDat)
    {
        var file = Path.GetFileName(exe);
        if (hasDat && Regex.IsMatch(file, @"^unins\d{3}\.exe$", RegexOptions.IgnoreCase)) return $"{args} /VERYSILENT /SUPPRESSMSGBOXES /NORESTART".Trim();
        if (file.Equals("msiexec.exe", StringComparison.OrdinalIgnoreCase) && args.StartsWith("/X", StringComparison.OrdinalIgnoreCase)) return $"{args} /passive /norestart";
        return null;
    }

    /// <summary>The store link inside an uninstall command ("upc.exe" uplay://uninstall/123), or null.</summary>
    internal static string? StoreLinkIn(string? command)
        => Regex.Match(command ?? "", @"(?:steam|com\.epicgames\.launcher|uplay|origin2?|battlenet)://[^\s""]+", RegexOptions.IgnoreCase)
            is { Success: true } m ? m.Value : null;

    internal static string Normalise(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder)) return "";
        try { return Path.GetFullPath(folder.Trim().Trim('"').Replace('/', '\\')).TrimEnd('\\'); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return ""; }
    }

    internal static bool SameFolder(string? a, string? b)
        => Normalise(a) is { Length: > 0 } x && x.Equals(Normalise(b), StringComparison.OrdinalIgnoreCase);

    /// <summary>True when <paramref name="path"/> is <paramref name="folder"/> or inside it.</summary>
    internal static bool IsIn(string? path, string? folder)
        => Normalise(path) is { Length: > 0 } p && Normalise(folder) is { Length: > 0 } f
           && (p + "\\").StartsWith(f + "\\", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The folder that is all the game's: a Steam game's under steamapps\common whatever sub-folder RHI uses, an Xbox
    /// game's &lt;Game&gt; rather than &lt;Game&gt;\Content. Other paths unchanged.
    /// </summary>
    internal static string StoreRoot(string path, string source = "")
    {
        var full = Normalise(path);
        if (source == "Xbox" && Path.GetFileName(full).Equals("Content", StringComparison.OrdinalIgnoreCase) && !XboxPaths.IsWindowsApps(full))
            return Path.GetDirectoryName(full) ?? full;
        const string marker = @"\steamapps\common\";
        int i = full.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (i < 0) return full;
        int end = full.IndexOf('\\', i + marker.Length);
        return end < 0 ? full : full[..end];
    }

    private static readonly HashSet<string> LibraryFolderNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "steamapps", "common", "Steam", "SteamLibrary", "Epic Games", "GOG Games", "GOG Galaxy", "Games", "XboxGames", "EA Games",
        "Origin Games", "Ubisoft", "Ubisoft Game Launcher", "Battle.net", "Rockstar Games", "Program Files", "Program Files (x86)",
        "Windows", "Users", "ProgramData", "ModifiableWindowsApps",
    };

    /// <summary>Why a folder must not be deleted (for the log), or null when it's only this game's folder.</summary>
    internal static string? FolderDeleteProblem(string? root, IEnumerable<string> protectedFolders, IEnumerable<string> otherGames)
    {
        var full = Normalise(root);
        if (full.Length == 0 || !Path.IsPathFullyQualified(full)) return "no full path";
        if (Path.GetDirectoryName(full) == null || SameFolder(full, Path.GetPathRoot(full))) return "a drive";
        if (XboxPaths.IsWindowsApps(full)) return "in WindowsApps";
        if (LibraryFolderNames.Contains(Path.GetFileName(full))) return "a folder that holds several games or programs";
        if (IsIn(full, Environment.GetFolderPath(Environment.SpecialFolder.Windows))) return "in the Windows folder";
        if (protectedFolders.FirstOrDefault(p => IsIn(p, full)) is { } prot) return $"it holds '{prot}'";
        if (otherGames.FirstOrDefault(o => IsIn(o, full) || IsIn(full, o)) is { } other) return $"shared with another game ('{other}')";
        return null;
    }

    /// <summary>Folders that must never go with a game.</summary>
    internal static List<string> ProtectedFolders()
    {
        var folders = new[]
        {
            Environment.SpecialFolder.UserProfile, Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.DesktopDirectory,
            Environment.SpecialFolder.MyPictures, Environment.SpecialFolder.MyVideos, Environment.SpecialFolder.MyMusic,
            Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolder.CommonApplicationData, Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86,
        }.Select(Environment.GetFolderPath).ToList();
        folders.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"));
        folders.Add(RhiPaths.DataDir);
        if (Path.GetDirectoryName(Environment.ProcessPath) is { } own) folders.Add(own);
        return folders.Where(f => !string.IsNullOrEmpty(f)).ToList();
    }

    // ── Running it ───────────────────────────────────────────────────────────────────────────

    /// <summary>Starts the uninstall. False = the user said no to Windows' admin prompt. Throws when it can't start.</summary>
    public async Task<bool> StartAsync(GameUninstallPlan plan)
    {
        switch (plan.Kind)
        {
            case GameUninstallKind.StoreLink:
                if (!StoreLinkLauncher.Open(plan.Uri!, "GameUninstallService.StartAsync"))
                    throw new InvalidOperationException(L("the store is running as administrator, so RHI can't reach it. Close it completely and try again."));
                return true;
            case GameUninstallKind.Uninstaller:
                try
                {
                    Process.Start(new ProcessStartInfo(plan.Exe!, plan.Args)
                    {
                        UseShellExecute = true,
                        WorkingDirectory = Path.GetDirectoryName(plan.Exe) ?? "",
                    })?.Dispose();
                    return true;
                }
                catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223) { return false; }
            default:
                var manager = new Windows.Management.Deployment.PackageManager();
                foreach (var package in manager.FindPackagesForUser("", plan.PackageFamily).ToList())
                {
                    if (package.IsFramework || package.IsResourcePackage) continue;
                    var result = await manager.RemovePackageAsync(package.Id.FullName).AsTask().ConfigureAwait(false);
                    if (result.ExtendedErrorCode is { } error) throw new InvalidOperationException(result.ErrorText is { Length: > 0 } t ? t : error.Message, error);
                }
                return true;
        }
    }

    private static bool PackageInstalled(string family)
        => new Windows.Management.Deployment.PackageManager().FindPackagesForUser("", family).Any();

    /// <summary>True when the store no longer has the game. Anything it can't read counts as still installed.</summary>
    public bool IsGone(GameUninstallPlan plan)
    {
        try
        {
            if (plan.PackageFamily != null) return !PackageInstalled(plan.PackageFamily);
            if (plan.MarkerKey is { } k)
            {
                using var hive = RegistryKey.OpenBaseKey(k.Hive, k.View);
                using var key = hive.OpenSubKey(k.Path);
                return key == null;
            }
            // The folder the file was in must still be there: an unplugged drive is not an uninstall
            if (plan.MarkerFile == null || File.Exists(plan.MarkerFile) || !Directory.Exists(Path.GetDirectoryName(plan.MarkerFile))) return false;
            // Steam also drops the file when the game is moved to another library
            return plan.SteamAppId is not { } id || !_detection.FindSteamGames().Any(g => g.SteamAppId == id);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException or System.Runtime.InteropServices.COMException)
        {
            CrashReporter.Log($"[GameUninstallService.IsGone] Check failed — {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Waits until the store has removed the game (three checks in a row, so a launcher rewriting its files isn't
    /// taken for an uninstall). False after <paramref name="limit"/>: cancelled in the store, or still going.
    /// </summary>
    public async Task<bool> WaitUntilGoneAsync(GameUninstallPlan plan, TimeSpan limit, CancellationToken token)
    {
        var until = DateTime.UtcNow + limit;
        for (int gone = 0; DateTime.UtcNow < until;)
        {
            await Task.Delay(2000, token).ConfigureAwait(false);
            gone = IsGone(plan) ? gone + 1 : 0;
            if (gone >= 3) return true;
        }
        return false;
    }

    /// <summary>
    /// Moves what's left of the game's folder to the Recycle Bin. Null when it's gone, else why not (for the log).
    /// </summary>
    public static string? DeleteLeftovers(string root, IEnumerable<string> otherGames, IntPtr owner = default)
    {
        var full = Normalise(root);
        if (FolderDeleteProblem(full, ProtectedFolders(), otherGames) is { } problem) return problem;
        if (!Directory.Exists(full)) return null;
        if (File.GetAttributes(full).HasFlag(FileAttributes.ReparsePoint)) return "it's a link to another folder";
        return Overlay.OverlayNative.RecycleFolder(full, owner) ? null : "Windows couldn't move all of it to the Recycle Bin (files in use?)";
    }
}
