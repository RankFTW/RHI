// LaunchSessionStore.cs -- remembers games started from RHI and the display changes made for them,
// so HDR / resolution / display layout are still put back when the game exits after RHI was refreshed or restarted.

namespace RenoDXCommander.Services;

/// <summary>A game launched from RHI and what RHI changed for it.</summary>
public sealed class LaunchSession
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string GameName { get; set; } = "";
    public string Store { get; set; } = "";
    public string? InstallPath { get; set; }
    public DateTime StartedUtc { get; set; } = DateTime.UtcNow;

    /// <summary>True once the game's process has been found (it may still be starting before that).</summary>
    public bool GameSeen { get; set; }

    public bool HdrToggled { get; set; }
    public List<uint>? HdrTargets { get; set; }

    public bool ResToggled { get; set; }
    /// <summary>Resolution key ("WxH@Hz") to go back to; null = Windows' saved default.</summary>
    public string? ResolutionToRestore { get; set; }

    public bool LayoutToggled { get; set; }
    /// <summary>The display layout from before the launch (Display layout on launch).</summary>
    public DisplayLayoutSnapshot? LayoutToRestore { get; set; }

    public bool Matches(string gameName, string? store) =>
        string.Equals(GameName, gameName, StringComparison.OrdinalIgnoreCase)
        && (string.IsNullOrEmpty(store) || string.IsNullOrEmpty(Store)
            || string.Equals(Store, store, StringComparison.OrdinalIgnoreCase));
}

/// <summary>What to put back when a game exits (LaunchSessionStore.Finish).</summary>
public readonly record struct LaunchRevert(
    bool RevertHdr, bool RevertResolution, string? ResolutionToRestore, bool RevertLayout, DisplayLayoutSnapshot? LayoutToRestore);

/// <summary>
/// Launch sessions saved in <c>%LocalAppData%\RHI\launch_sessions.json</c>. Written before
/// a launch changes the display, removed once the game has exited and the display changes were reverted. Thread-safe.
/// </summary>
public sealed class LaunchSessionStore
{
    /// <summary>How long a store launch may take until the game's process shows up (update, cloud saves, sign-in).</summary>
    internal static readonly TimeSpan StartTimeout = TimeSpan.FromMinutes(5);

    public static LaunchSessionStore Default { get; } = new(RhiPaths.Combine("launch_sessions.json"));

    private readonly string _path;
    private readonly object _lock = new();
    private List<LaunchSession>? _sessions;

    public LaunchSessionStore(string path) => _path = path;

    public List<LaunchSession> GetAll()
    {
        lock (_lock) return Load().Select(Clone).ToList();
    }

    /// <summary>Saves a launch. One that is already saved is left as it is: it may hold values handed on by another game.</summary>
    public void Add(LaunchSession session)
    {
        lock (_lock)
        {
            var list = Load();
            if (list.Any(x => x.Id == session.Id)) return;
            list.Add(Clone(session));
            Save();
        }
    }

    /// <summary>Notes something on a saved launch, such as a display change that is about to be made.</summary>
    public void Update(string id, Action<LaunchSession> change)
    {
        lock (_lock)
        {
            var s = Load().FirstOrDefault(x => x.Id == id);
            if (s == null) return;
            change(s);
            Save();
        }
    }

    /// <summary>
    /// The launch noted <paramref name="noted"/> as the layout to go back to, but switching changed nothing. The note
    /// stays (true) when this launch still has to put a layout back: another launched game uses this layout too
    /// (<paramref name="inUse"/>), or one that closed meanwhile handed its own on. Otherwise it's dropped (false).
    /// </summary>
    public bool KeepUnchangedLayout(string id, DisplayLayoutSnapshot noted, bool inUse)
    {
        lock (_lock)
        {
            var list = Load();
            var s = list.FirstOrDefault(x => x.Id == id);
            if (s == null) return false;
            if (!ReferenceEquals(s.LayoutToRestore, noted)) return true; // replaced by Finish: handed on
            if (inUse && list.Any(x => x.Id != id && x.LayoutToggled)) return true;
            s.LayoutToggled = false;
            s.LayoutToRestore = null;
            Save();
            return false;
        }
    }

    public void MarkSeen(string id)
    {
        lock (_lock)
        {
            var s = Load().FirstOrDefault(x => x.Id == id);
            if (s == null || s.GameSeen) return;
            s.GameSeen = true;
            Save();
        }
    }

    public void Remove(string id)
    {
        lock (_lock) { if (Load().RemoveAll(x => x.Id == id) > 0) Save(); }
    }

    /// <summary>True if a game launched from RHI with this name / store is running.</summary>
    public bool IsRunning(string gameName, string? store)
    {
        lock (_lock) return Load().Any(s => s.GameSeen && s.Matches(gameName, store));
    }

    /// <summary>
    /// Removes a finished session and says what to put back. HDR / resolution / display layout are left alone while
    /// another game launched from RHI is still running and needs them; the resolution and layout from before the first
    /// of those launches are handed on to the next one, so the last game to exit restores them. The values
    /// to restore come from the store (not the caller's copy of the session), so a handed-on value is used.
    /// </summary>
    /// <param name="ignore">Launches that don't need their display settings now (suspended games, which set them again on resume).</param>
    public LaunchRevert Finish(string id, Func<LaunchSession, bool>? ignore = null)
    {
        lock (_lock)
        {
            var list = Load();
            var s = list.FirstOrDefault(x => x.Id == id);
            if (s == null) return default;
            list.Remove(s);

            // Games seen running count, and one launched after this game that is still starting (its own watch reverts
            // when it never appears). An older launch that wasn't seen must not keep HDR on after this game closes.
            var now = DateTime.UtcNow;
            bool Needs(LaunchSession x) => ignore?.Invoke(x) != true
                && (x.GameSeen || (x.StartedUtc > s.StartedUtc && now - x.StartedUtc < StartTimeout));
            bool revertHdr = s.HdrToggled && !list.Any(x => x.HdrToggled && Needs(x));
            bool revertRes = false;
            if (s.ResToggled)
            {
                revertRes = !list.Any(x => x.ResToggled && Needs(x));
                // The next launch noted this game's resolution as the one to go back to, seen running yet or not
                var next = list.Where(x => x.ResToggled && x.StartedUtc > s.StartedUtc).OrderBy(x => x.StartedUtc).FirstOrDefault();
                if (next != null) next.ResolutionToRestore = s.ResolutionToRestore;
            }
            bool revertLayout = false;
            if (s.LayoutToggled)
            {
                revertLayout = !list.Any(x => x.LayoutToggled && Needs(x));
                var next = list.Where(x => x.LayoutToggled && x.StartedUtc > s.StartedUtc).OrderBy(x => x.StartedUtc).FirstOrDefault();
                if (next != null) next.LayoutToRestore = s.LayoutToRestore;
            }
            Save();
            return new LaunchRevert(revertHdr, revertRes, s.ResolutionToRestore, revertLayout, s.LayoutToRestore);
        }
    }

    /// <summary>The saved list. While the file can't be read it's empty and not remembered, so the next call tries again.</summary>
    private List<LaunchSession> Load()
    {
        if (_sessions != null) return _sessions;
        var list = SafeJsonFile.ReadList<LaunchSession>(_path, out var status);
        if (status != SafeJsonFile.LoadStatus.Unreadable) _sessions = list;
        return list;
    }

    private void Save()
    {
        if (_sessions == null) return; // the file couldn't be read: leave it alone
        if (_sessions.Count == 0) SafeJsonFile.Delete(_path, "LaunchSessionStore.Save");
        else SafeJsonFile.Write(_path, _sessions, "LaunchSessionStore.Save", SafeJsonFile.Indented);
    }

    private static LaunchSession Clone(LaunchSession s) => new()
    {
        Id = s.Id, GameName = s.GameName, Store = s.Store, InstallPath = s.InstallPath,
        StartedUtc = s.StartedUtc, GameSeen = s.GameSeen,
        HdrToggled = s.HdrToggled, HdrTargets = s.HdrTargets?.ToList(),
        ResToggled = s.ResToggled, ResolutionToRestore = s.ResolutionToRestore,
        LayoutToggled = s.LayoutToggled, LayoutToRestore = s.LayoutToRestore,
    };
}
