// MainWindow.GameProcess.cs -- finds a launched game's processes in its folders.
using System.Runtime.InteropServices;
using RenoDXCommander.Services;

namespace RenoDXCommander;

/// <summary>Works out which folders above an exe folder belong to the game. Apart from MainWindow so tests can use it.</summary>
internal static class GameProcessFolders
{
    // The overlay asks this for every game in the library, so the disk is only checked once per folder
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> HasEngine = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The folders above Binaries of an Unreal game. UE3 (&lt;Root&gt;\Binaries\Win64): &lt;Root&gt; only, because the folder above it
    /// is the user's library with other programs in it (D:\Epic, EA Games). UE4/5 (&lt;Root&gt;\&lt;Project&gt;\Binaries\Win64 with
    /// &lt;Root&gt;\Engine): the project folder and &lt;Root&gt;.
    /// </summary>
    internal static List<string> UnrealRoots(string installPath)
    {
        var roots = new List<string>();
        var bin = installPath.LastIndexOf(@"\Binaries\", StringComparison.OrdinalIgnoreCase);
        if (bin <= 2) return roots; // no such folder, or it's right under the drive
        var project = installPath.Substring(0, bin);
        roots.Add(project);
        if (Path.GetDirectoryName(project) is { Length: > 0 } parent && EngineFolderIn(parent, project)) roots.Add(parent);
        return roots;
    }

    private static bool EngineFolderIn(string parent, string project)
    {
        if (HasEngine.TryGetValue(parent, out var known)) return known;
        bool found = Directory.Exists(Path.Combine(parent, "Engine"));
        // Not remembered while the game's folder can't be reached (its drive isn't connected yet)
        if (found || Directory.Exists(project)) HasEngine[parent] = found;
        return found;
    }
}

public sealed partial class MainWindow
{
    // Helper processes that run from a game's folder but aren't the game: crash reporters,
    // browser sub-processes, anti-cheat bootstrappers. Unreal's crashpad_handler starts before
    // the game exe, so picking it meant "Running" / HDR-off-on-exit followed the wrong process.
    private static readonly string[] GameHelperProcessPrefixes =
    {
        "crashpad_handler", "crashreportclient", "crashreporter", "crashhandler", "crashsender",
        "unitycrashhandler", "unrealcefsubprocess", "epicwebhelper", "cefsharp", "qtwebengineprocess",
        "bugsplat", "werfault", "start_protected_game", "easyanticheat", "unins",
    };

    internal static bool IsGameHelperProcess(string processName) =>
        GameHelperProcessPrefixes.Any(p => processName.StartsWith(p, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Folders to look in for the game's processes, most specific first: the exe folder, then
    /// the game's root. Some games run their real exe outside the folder RHI installs into
    /// (Phantom Blade Zero: ProjectPBZ\Binaries\Win64 holds only crashpad_handler; the game is
    /// PBZ\steam\PBZ.exe). Each entry is a full lower-case path with a trailing backslash.
    /// </summary>
    internal static List<string> GameProcessSearchRoots(string installPath)
    {
        var roots = new List<string>();
        void AddOne(string p)
        {
            var n = Path.GetFullPath(p).TrimEnd('\\').ToLowerInvariant() + "\\";
            // Never a bare drive root or a store library folder: UE3 games (Remember Me:
            // ...\common\Remember Me\Binaries\Win32, no project folder) once made the Unreal rule
            // add steamapps\common itself, so every Steam app running counted as the game.
            if (n.Length > 3 && !IsLibraryRoot(n) && !roots.Contains(n)) roots.Add(n);
        }
        void Add(string? p)
        {
            if (string.IsNullOrEmpty(p)) return;
            int before = roots.Count;
            AddOne(p);
            // Running processes report their real folder, not a junction to it (Game Pass games on another drive, a
            // Steam game moved with a link), so add that folder too. Not for a library folder AddOne left out.
            if (roots.Count > before && RealFolderOf(p) is { } real) AddOne(real);
        }
        Add(installPath);

        var full = Path.GetFullPath(installPath).TrimEnd('\\');
        foreach (var root in GameProcessFolders.UnrealRoots(full)) Add(root);
        // Store library roots: ...\steamapps\common\<Game>, ...\Epic Games\<Game> etc.
        foreach (var marker in new[] { @"\steamapps\common\", @"\Epic Games\", @"\GOG Games\" })
        {
            var i = full.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (i < 0) continue;
            var start = i + marker.Length;
            var end = full.IndexOf('\\', start);
            Add(end < 0 ? full : full.Substring(0, end));
        }
        return roots;
    }

    // The overlay asks for every game's folders, so each folder is looked at once (null = no link)
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string?> _realFolders = new(StringComparer.OrdinalIgnoreCase);

    private static string? RealFolderOf(string folder)
    {
        if (_realFolders.TryGetValue(folder, out var known)) return known;
        var real = XboxPaths.ResolveRealFolder(folder);
        if (real != null || Directory.Exists(folder)) _realFolders[folder] = real; // not while the drive is away
        return real;
    }

    /// <summary>True for a folder that holds many games (steamapps\common, Epic Games, GOG Games …), given lower case with a trailing backslash.</summary>
    private static bool IsLibraryRoot(string n) =>
        n.EndsWith(@"\steamapps\common\", StringComparison.Ordinal)
        || n.EndsWith(@"\steamapps\", StringComparison.Ordinal)
        || n.EndsWith(@"\epic games\", StringComparison.Ordinal)
        || n.EndsWith(@"\gog games\", StringComparison.Ordinal)
        || n.EndsWith(@"\gog galaxy\games\", StringComparison.Ordinal)
        || n.EndsWith(@"\xboxgames\", StringComparison.Ordinal);

    /// <summary>
    /// Game processes (helpers skipped) running from the first search root that has any.
    /// Empty if none yet. Uses the cheap limited-query image path, not Process.MainModule.
    /// </summary>
    private static List<System.Diagnostics.Process> FindGameProcesses(List<string> roots)
    {
        var byRoot = new List<System.Diagnostics.Process>?[roots.Count];
        foreach (var p in System.Diagnostics.Process.GetProcesses())
        {
            int hit = -1;
            if (!IsGameHelperProcess(p.ProcessName))
            {
                var path = GetProcessImagePath(p.Id);
                if (path != null)
                {
                    path = path.ToLowerInvariant();
                    for (int r = 0; r < roots.Count && hit < 0; r++)
                        if (path.StartsWith(roots[r], StringComparison.Ordinal)) hit = r;
                }
            }
            if (hit >= 0) (byRoot[hit] ??= new()).Add(p);
            else p.Dispose();
        }
        var result = byRoot.FirstOrDefault(l => l != null) ?? new();
        foreach (var l in byRoot) if (l != null && l != result) foreach (var p in l) p.Dispose();
        return result;
    }

    /// <summary>
    /// During the first 90 seconds after launch, third-party launchers (Ubisoft Connect, EA App,
    /// Rockstar Launcher, 2K Launcher, Steam stubs) often close the initial game/stub process,
    /// sign in or sync cloud saves for 10–40 seconds, and then spawn the real game process.
    /// Wait up to 45s for a relaunch during that startup window; once the game has been running
    /// longer than 90s, keep the snappy 5s grace window so normal exits revert HDR quickly.
    /// </summary>
    internal static readonly TimeSpan StartupHandoffWindow = TimeSpan.FromSeconds(90);
    internal static readonly TimeSpan StartupHandoffGrace  = TimeSpan.FromSeconds(45);
    internal static readonly TimeSpan NormalExitGrace      = TimeSpan.FromSeconds(5);

    internal static TimeSpan GetRelaunchGracePeriod(DateTime launchStartedUtc, DateTime nowUtc)
        => (nowUtc - launchStartedUtc) < StartupHandoffWindow ? StartupHandoffGrace : NormalExitGrace;

    /// <summary>
    /// Waits until every game process from <paramref name="roots"/> has exited. Re-checks after
    /// each exit (up to 45s during the initial 90s startup handoff window, 5s afterwards), so a
    /// launcher authenticating and relaunching the game isn't mistaken for the game closing.
    /// </summary>
    private static async Task WaitForGameExitAsync(
        List<string> roots,
        List<System.Diagnostics.Process> procs,
        DateTime? launchStartedUtc = null)
    {
        var startedUtc = launchStartedUtc ?? DateTime.UtcNow;
        while (procs.Count > 0)
        {
            await Task.WhenAny(procs.Select(WaitForExitSafeAsync)).ConfigureAwait(false);

            var grace = GetRelaunchGracePeriod(startedUtc, DateTime.UtcNow);
            int maxAttempts = Math.Max(1, (int)Math.Ceiling(grace.TotalSeconds));
            bool loggedHandoffWait = false;

            List<System.Diagnostics.Process> next = new();
            for (int attempt = 0; attempt < maxAttempts && next.Count == 0; attempt++)
            {
                next = procs.Where(p => { try { return !p.HasExited; } catch (Exception) { return false; } }).ToList();
                if (next.Count > 0) break;
                if (attempt == 5 && maxAttempts > 5 && !loggedHandoffWait)
                {
                    loggedHandoffWait = true;
                    CrashReporter.Log($"[MainWindow.WaitForGameExitAsync] Process exited shortly after launch — waiting up to {maxAttempts}s for launcher handoff");
                }
                await Task.Delay(1000).ConfigureAwait(false);
                try { next = FindGameProcesses(roots); }
                catch (Exception ex) { CrashReporter.Log($"[MainWindow.WaitForGameExitAsync] Process scan failed — {ex.Message}"); }
            }
            foreach (var p in procs.Except(next)) p.Dispose();
            procs = next;
        }
    }

    /// <summary>
    /// Waits for one process to exit and never faults. WaitForExitAsync needs more access than
    /// HasExited, so for a process running as admin (when RHI isn't) it fails at once while
    /// HasExited still says "running": WhenAny then returned immediately and the loop above spun,
    /// leaving faulted tasks that became hundreds of crash reports a second (60% CPU, 32 GB RAM).
    /// Falls back to polling HasExited once a second.
    /// </summary>
    private static async Task WaitForExitSafeAsync(System.Diagnostics.Process p)
    {
        try
        {
            await p.WaitForExitAsync().ConfigureAwait(false);
            return;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException)
        {
            CrashReporter.Log($"[MainWindow.WaitForExitSafeAsync] Can't wait on PID {SafePid(p)} ({ex.Message}) — polling instead");
        }
        while (true)
        {
            try { if (p.HasExited) return; }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException) { return; }
            await Task.Delay(1000).ConfigureAwait(false);
        }
    }

    private static string SafePid(System.Diagnostics.Process p)
    {
        try { return p.Id.ToString(); }
        catch (InvalidOperationException) { return "?"; }
    }

    private static string DescribeProcesses(List<System.Diagnostics.Process> procs) =>
        string.Join(", ", procs.Select(p => { try { return $"'{p.ProcessName}' (PID {p.Id})"; } catch (Exception) { return "(exited)"; } }));

    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, int processId);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageNameW(IntPtr hProcess, uint flags, System.Text.StringBuilder exeName, ref uint size);

    internal static string? GetProcessImagePath(int pid)
    {
        var h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (h == IntPtr.Zero) return null; // system / protected process: not a game we launched
        try
        {
            var sb = new System.Text.StringBuilder(1024);
            uint size = (uint)sb.Capacity;
            return QueryFullProcessImageNameW(h, 0, sb, ref size) ? sb.ToString() : null;
        }
        finally { NativeInterop.CloseHandle(h); }
    }
}
