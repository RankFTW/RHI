using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;

namespace RenoDXCommander.Services;

/// <summary>
/// Ensures only one instance of RDXC runs at a time.
/// If a second instance launches with a file argument, it forwards the path
/// to the running instance via a named pipe and exits.
/// </summary>
public static class SingleInstanceService
{
    internal const string MutexName = "RenoDXCommander_SingleInstance";
    private const string PipeName = "RenoDXCommander_AddonPipe";
    private static Mutex? _mutex;
    private static CancellationTokenSource? _cts;
    private static Task? _listenerTask;

    /// <summary>Raised when a second instance sends a file path.</summary>
    public static event Action<string>? FileReceived;

    /// <summary>Lines starting with this are requests: the sender waits for one reply line (<see cref="RequestAsync"/>).</summary>
    public const string RequestPrefix = "req:";

    /// <summary>Answers a request (the line without <see cref="RequestPrefix"/>) with one reply line. Set by the owning instance.</summary>
    public static Func<string, Task<string>>? RequestReceived;

    /// <summary>
    /// Tries to acquire the single-instance mutex.
    /// Returns true if this is the first instance, false if another is already running.
    /// </summary>
    public static bool TryAcquire() => TryAcquireCore(() => new Mutex(false, MutexName));

    internal static bool TryAcquireCore(Func<Mutex> createMutex)
    {
        if (_mutex != null) return true;
        Mutex mutex;
        try
        {
            mutex = createMutex();
        }
        catch (UnauthorizedAccessException ex)
        {
            CrashReporter.Log($"[SingleInstance.TryAcquire] Mutex access denied (likely owned by elevated instance) — {ex.Message}");
            return false;
        }
        bool acquired;
        try { acquired = mutex.WaitOne(0); }
        catch (AbandonedMutexException) { acquired = true; }
        if (!acquired)
        {
            mutex.Dispose();
            return false;
        }
        _mutex = mutex;
        return true;
    }

    /// <summary>
    /// Sends a file path to the running instance via named pipe, then returns.
    /// </summary>
    public static void SendToRunningInstance(string filePath)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            client.Connect(3000); // 3s timeout
            // A user-launched secondary instance can transfer its foreground rights
            // to the existing instance before asking that instance to show itself.
            if (NativeInterop.GetNamedPipeServerProcessId(client.SafePipeHandle, out var owner) && owner != 0)
            {
                var granted = NativeInterop.AllowSetForegroundWindow(owner);
                CrashReporter.Log($"[Foreground] Existing-instance grant to PID {owner}: {granted}");
            }
            using var writer = new StreamWriter(client) { AutoFlush = true };
            writer.WriteLine(filePath);
        }
        catch { /* Running instance may not be listening yet — silently fail */ }
    }

    /// <summary>
    /// Sends a request to the running instance and waits for its one-line reply. Waits up to
    /// <paramref name="connectTimeout"/> for RHI to be listening (it starts listening once its window exists).
    /// Null when RHI couldn't be reached or didn't answer within <paramref name="replyTimeout"/>.
    /// </summary>
    public static async Task<string?> RequestAsync(string request, TimeSpan connectTimeout, TimeSpan replyTimeout)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            using (var connectCts = new CancellationTokenSource(connectTimeout))
                await client.ConnectAsync(connectCts.Token).ConfigureAwait(false);
            // Write and read with the pipe open throughout; only `client` closes it. A disposed StreamReader
            // closed the pipe and the writer's own dispose then flushed into it ("Cannot access a closed pipe").
            var bytes = System.Text.Encoding.UTF8.GetBytes(RequestPrefix + request + "\n");
            await client.WriteAsync(bytes).ConfigureAwait(false);
            await client.FlushAsync().ConfigureAwait(false);
            CrashReporter.Log("[SingleInstance.RequestAsync] Request sent, waiting for RHI's answer");
            var reader = new StreamReader(client, System.Text.Encoding.UTF8, false, 1024, leaveOpen: true);
            using var replyCts = new CancellationTokenSource(replyTimeout);
            var reply = await reader.ReadLineAsync(replyCts.Token).ConfigureAwait(false);
            CrashReporter.Log($"[SingleInstance.RequestAsync] Answer: {reply ?? "(none)"}");
            return reply;
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or TimeoutException or UnauthorizedAccessException or ObjectDisposedException)
        {
            CrashReporter.Log($"[SingleInstance.RequestAsync] No answer from RHI — {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// Starts listening for file paths from subsequent instances.
    /// Call this from the first (owning) instance after the window is created.
    /// </summary>
    public static void StartListening()
    {
        if (_cts != null) return;
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        _listenerTask = Task.Run(() => ListenLoop(token));
    }

    /// <summary>
    /// Someone at this PC (not only this account: with Admin Mode on a standard account RHI runs as the administrator)
    /// and never over the network. <see cref="IsSameSession"/> then leaves out other signed-in users.
    /// </summary>
    internal static PipeSecurity BuildSecurity()
    {
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
            PipeAccessRights.FullControl, AccessControlType.Deny));
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.InteractiveSid, null),
            PipeAccessRights.ReadWrite, AccessControlType.Allow));
        // RHI itself may open more instances of the pipe while one is busy (CreateNewInstance):
        // without this the second instance failed with "Access to the path is denied"
        using var me = WindowsIdentity.GetCurrent();
        if (me.User != null)
            security.AddAccessRule(new PipeAccessRule(me.User, PipeAccessRights.FullControl, AccessControlType.Allow));
        return security;
    }

    private static bool IsSameSession(NamedPipeServerStream server)
    {
        using var me = System.Diagnostics.Process.GetCurrentProcess();
        return NativeInterop.GetNamedPipeClientSessionId(server.SafePipeHandle, out var session) && session == (uint)me.SessionId;
    }

    /// <summary>Longest message accepted: a full-length path or link with room to spare.</summary>
    internal const int MaxMessageBytes = 128 * 1024;
    private static readonly TimeSpan MessageTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// One line from the pipe, or null when it's empty or longer than <see cref="MaxMessageBytes"/>. Throws
    /// <see cref="OperationCanceledException"/> when it doesn't arrive in time, so a silent client can't hold an instance.
    /// </summary>
    internal static async Task<string?> ReadMessageAsync(Stream pipe, TimeSpan timeout, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(timeout);
        var buffer = new byte[4096];
        using var line = new MemoryStream();
        while (line.Length <= MaxMessageBytes)
        {
            var read = await pipe.ReadAsync(buffer, limit.Token).ConfigureAwait(false);
            if (read == 0) break;
            var newline = Array.IndexOf(buffer, (byte)'\n', 0, read);
            line.Write(buffer, 0, newline >= 0 ? newline : read);
            if (newline >= 0) break;
        }
        if (line.Length == 0 || line.Length > MaxMessageBytes) return null;
        var text = System.Text.Encoding.UTF8.GetString(line.GetBuffer(), 0, (int)line.Length).Trim().TrimStart('\uFEFF');
        return text.Length == 0 ? null : text;
    }

    private static async Task ListenLoop(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                // InOut so a request (--display-mode) gets its reply on the same connection. Several
                // instances: a request can take a while to answer, and other forwards mustn't wait for it.
                var server = NamedPipeServerStreamAcl.Create(PipeName, PipeDirection.InOut, 4,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, BuildSecurity());
                try { await server.WaitForConnectionAsync(ct); }
                catch { server.Dispose(); throw; }
                _ = Task.Run(() => HandleConnectionAsync(server, ct));
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                CrashReporter.Log($"[SingleInstance] Listener failed — {ex.Message}");
                // Do not hot-spin if pipe creation repeatedly fails.
                try { await Task.Delay(250, ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
            }
        }
    }

    private static async Task HandleConnectionAsync(NamedPipeServerStream server, CancellationToken ct)
    {
        try
        {
            using (server)
            {
                if (!IsSameSession(server))
                {
                    CrashReporter.Log("[SingleInstance] Refused a message from another Windows session");
                    return;
                }
                var line = await ReadMessageAsync(server, MessageTimeout, ct).ConfigureAwait(false);
                if (line == null) return;
                if (!line.StartsWith(RequestPrefix, StringComparison.Ordinal))
                {
                    FileReceived?.Invoke(line);
                    return;
                }
                var handler = RequestReceived;
                var reply = handler != null
                    ? await handler(line.Substring(RequestPrefix.Length)).ConfigureAwait(false)
                    : "1\tRHI isn't ready for requests.";
                using var writer = new StreamWriter(server, leaveOpen: true) { AutoFlush = true };
                await writer.WriteLineAsync(reply.Replace('\r', ' ').Replace('\n', ' ')).ConfigureAwait(false);
                // Closing the pipe straight away can drop a reply the other side hasn't read yet
                try { server.WaitForPipeDrain(); }
                catch (IOException ex) { CrashReporter.Log($"[SingleInstance] Reply not confirmed — {ex.Message}"); }
                CrashReporter.Log($"[SingleInstance] Replied to a request: {reply}");
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or ObjectDisposedException)
        {
            CrashReporter.Log($"[SingleInstance] Connection ended early — {ex.Message}");
        }
    }

    public static void Stop()
    {
        var cancellation = _cts;
        _cts = null;
        cancellation?.Cancel();
        if (cancellation != null)
        {
            var listener = _listenerTask ?? Task.CompletedTask;
            _ = listener.ContinueWith(_ => cancellation.Dispose(), TaskScheduler.Default);
        }
        _listenerTask = null;
        FileReceived = null;
        RequestReceived = null;
        var mutex = _mutex;
        _mutex = null;
        if (mutex != null)
        {
            try { mutex.ReleaseMutex(); }
            catch (Exception ex) when (ex is ApplicationException or ObjectDisposedException)
            {
                CrashReporter.Log($"[SingleInstance.Stop] Couldn't release mutex — {ex.Message}");
            }
            finally { mutex.Dispose(); }
        }
    }
}
