// IGameSuspendService.cs -- Same-session Suspend & Resume for single-player games.
namespace RenoDXCommander.Services;

public sealed record SuspendedProcessInfo(int Pid, long StartTimeTicks);

public sealed record SuspendedGameEntry(
    string GameKey,
    string GameName,
    string Store,
    DateTime SuspendedUtc,
    List<SuspendedProcessInfo> Processes,
    List<long> HiddenHwnds);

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

    bool IsSuspended(string gameKey);

    SuspendedGameEntry? GetEntry(string gameKey);

    IReadOnlyList<SuspendedGameEntry> GetAll();

    /// <summary>
    /// Freezes the given process IDs (NtSuspendProcess), flushes their working set to the SSD pagefile
    /// (EmptyWorkingSet), and hides their visible top-level windows (ShowWindowAsync).
    /// </summary>
    SuspendOpResult Suspend(string gameKey, string gameName, string store, IReadOnlyList<int> pids);

    /// <summary>
    /// Resumes all frozen processes for <paramref name="gameKey"/>, restores their windows, and focuses the game.
    /// </summary>
    SuspendOpResult Resume(string gameKey);

    /// <summary>Called when a game exits (e.g. killed in Task Manager) so stale suspended state is dropped.</summary>
    void ClearIfExited(string gameKey);

    /// <summary>Startup crash recovery: thaws any PIDs left frozen by a prior killed/crashed RHI session.</summary>
    int RecoverOnStartup();

    /// <summary>Clean shutdown: resumes all currently suspended games so nothing stays frozen after RHI exits.</summary>
    void ResumeAllOnExit();
}
