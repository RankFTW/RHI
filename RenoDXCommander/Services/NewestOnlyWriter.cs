// NewestOnlyWriter.cs -- saves snapshots in the background one at a time, always the newest one: a snapshot queued while
// another is being written replaces the one waiting. Used for game_library.json (MainViewModel.SaveLibrary).
namespace RenoDXCommander.Services;

/// <param name="write">Writes one snapshot; runs on a thread-pool thread, never twice at once.</param>
/// <param name="onError">Told about a write that failed. The next snapshot is still written.</param>
internal sealed class NewestOnlyWriter<T>(Action<T> write, Action<Exception> onError) where T : class
{
    private readonly object _lock = new();
    private T? _waiting;
    // Cleared under the lock, in the same step that finds nothing waiting. Asking the writer's Task instead (IsCompleted)
    // left a gap after its last look at the queue: a snapshot queued there was never written and Flush waited forever.
    private bool _running;

    public void Queue(T snapshot)
    {
        lock (_lock)
        {
            _waiting = snapshot;
            if (_running) return;
            _running = true;
        }
        _ = Task.Run(WriteWaiting);
    }

    private void WriteWaiting()
    {
        bool exitedNormally = false;
        try
        {
            while (true)
            {
                T next;
                lock (_lock)
                {
                    if (_waiting == null)
                    {
                        _running = false;
                        exitedNormally = true;
                        Monitor.PulseAll(_lock);
                        return;
                    }
                    next = _waiting;
                    _waiting = null;
                }
                try { write(next); }
                catch (Exception ex) { onError(ex); }
            }
        }
        finally
        {
            if (!exitedNormally)
            {
                lock (_lock)
                {
                    _running = false;
                    Monitor.PulseAll(_lock);
                }
            }
        }
    }

    /// <summary>Waits until everything queued is written. False when it took longer than <paramref name="timeout"/>.</summary>
    public bool Flush(TimeSpan timeout)
    {
        long deadline = Environment.TickCount64 + (long)timeout.TotalMilliseconds;
        lock (_lock)
        {
            while (_running)
            {
                long left = deadline - Environment.TickCount64;
                if (left <= 0) return false;
                Monitor.Wait(_lock, (int)Math.Min(left, int.MaxValue));
            }
            return true;
        }
    }
}
