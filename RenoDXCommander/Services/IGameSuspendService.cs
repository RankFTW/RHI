// IGameSuspendService.cs -- Same-session Suspend & Resume for single-player games.
namespace RenoDXCommander.Services;

public sealed record SuspendedProcessInfo(int Pid, long StartTimeTicks);

public sealed record SuspendedGameEntry(
    string GameKey,
    string GameName,
    string Store,
    DateTime SuspendedUtc,
    List<SuspendedProcessInfo> Processes,
    List<long> HiddenHwnds,
    long VramBytes = 0);

public sealed record SuspendOpResult(
    bool Success,
    string? Error = null,
    long RamBeforeBytes = 0,
    long RamAfterBytes = 0,
    int ProcessCount = 0,
    long VramBeforeBytes = 0,
    long VramAfterBytes = 0);

public interface IGameSuspendService
{
    event Action<string, bool>? SuspendedStateChanged;

    /// <summary>Maximum number of games allowed to be suspended simultaneously (1 normally, 3 with VRAM Evict add-on).</summary>
    int MaxSuspendedGames { get; set; }

    bool IsSuspended(string gameKey);

    SuspendedGameEntry? GetEntry(string gameKey);

    IReadOnlyList<SuspendedGameEntry> GetAll();

    /// <summary>Total dedicated VRAM (bytes) currently held by all suspended games.</summary>
    long GetTotalParkedVramBytes();

    /// <summary>Total dedicated VRAM (bytes) of the primary GPU, or 0 if unknown.</summary>
    long GetGpuTotalVramBytes();

    /// <summary>
    /// Freezes the given process IDs (NtSuspendProcess), flushes their working set to the SSD pagefile
    /// (EmptyWorkingSet), and hides their visible top-level windows (ShowWindowAsync).
    /// At most 1 game may be suspended at a time (2 games total: 1 running, 1 suspended).
    /// Refused when anti-cheat is found; <paramref name="storeFolder"/> is the whole game's folder, for that check.
    /// </summary>
    SuspendOpResult Suspend(string gameKey, string gameName, string store, IReadOnlyList<int> pids, string? storeFolder);

    /// <summary>
    /// Resumes all frozen processes for <paramref name="gameKey"/>, restores their windows, and focuses the game.
    /// </summary>
    SuspendOpResult Resume(string gameKey);

    /// <summary>Called when a game exits (e.g. killed in Task Manager) so stale suspended state is dropped.</summary>
    void ClearIfExited(string gameKey);

    /// <summary>
    /// Startup restore: re-attaches to any still-running suspended games from suspended_games.json
    /// without thawing them, and drops entries whose processes have already exited.
    /// </summary>
    int RestoreOnStartup();

    /// <summary>Explicitly resumes all currently suspended games (staggered) when the user chooses "Resume &amp; close".</summary>
    void ResumeAllOnExit();
}
