using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace RenoDXCommander.Services;

/// <summary>
/// Listens on <see cref="ControlPipe.PipeName"/> for RHI.Cli. Each connection sends one JSON request line
/// and gets one JSON reply line. The handler (MainWindow) runs the request on the UI thread.
/// </summary>
public static class ControlPipeServer
{
    private const int MaxInstances = 4;
    // Settable so tests don't wait seconds for them
    internal static TimeSpan RequestReadTimeout { get; set; } = TimeSpan.FromSeconds(5);
    internal static TimeSpan ReplyWriteTimeout { get; set; } = TimeSpan.FromSeconds(5);

    private static CancellationTokenSource? _cts;
    private static Func<ControlRequest, CancellationToken, Task<ControlReply>>? _handler;
    private static string _pipeName = "";
    private static int _openInstances;
    private static string? _lastAcceptError;

    /// <param name="pipeName">Tests pass their own name so they never reach a running RHI.</param>
    public static void Start(Func<ControlRequest, CancellationToken, Task<ControlReply>> handler, string? pipeName = null)
    {
        if (_cts != null) return;
        _handler = handler;
        _pipeName = pipeName ?? ControlPipe.PipeName;
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        _ = Task.Run(() => AcceptLoopAsync(token));
        CrashReporter.Log($"[ControlPipeServer.Start] Listening on {_pipeName} (elevated={IsElevated()})");
    }

    public static void Stop()
    {
        var cts = _cts;
        _cts = null;
        _handler = null;
        if (cts == null) return;
        cts.Cancel();
        cts.Dispose();
    }

    /// <summary>
    /// The owner .NET's PipeOptions.CurrentUserOnly expects on both ends: the token's default owner, which is the user,
    /// or BUILTIN\Administrators for an elevated admin. RHI.Cli connects with CurrentUserOnly, so this must match.
    /// </summary>
    public static SecurityIdentifier ExpectedOwner()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return identity.Owner ?? identity.User ?? throw new InvalidOperationException("No owner SID for the current process");
    }

    /// <summary>
    /// Only this Windows account may open the pipe, never over the network. When RHI runs elevated (Admin Mode)
    /// only elevated clients may: a non-elevated program must not be able to make elevated RHI write into
    /// protected game folders. The owner is then the Administrators group, so a non-elevated process can't
    /// rewrite the access list either.
    /// </summary>
    public static PipeSecurity BuildSecurity()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User ?? throw new InvalidOperationException("No user SID for the current process");
        var security = new PipeSecurity();
        security.SetOwner(ExpectedOwner());
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
            PipeAccessRights.FullControl, AccessControlType.Deny));
        var allowed = IsElevated() ? new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null) : user;
        // CreateNewInstance: RHI needs it itself to open the second and later instances of the pipe
        security.AddAccessRule(new PipeAccessRule(allowed, PipeAccessRights.ReadWrite | PipeAccessRights.CreateNewInstance,
            AccessControlType.Allow));
        return security;
    }

    private static bool IsElevated()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    private static async Task AcceptLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            NamedPipeServerStream? server = null;
            try
            {
                server = CreateInstance();
                await server.WaitForConnectionAsync(cancellationToken);
                _lastAcceptError = null;
                var connected = server;
                server = null;
                _ = Task.Run(() => ServeAsync(connected, cancellationToken), CancellationToken.None);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                // Usually "all pipe instances are busy" or a name another process holds: log a change once, then retry
                var error = $"{ex.GetType().Name}: {ex.Message}";
                if (error != _lastAcceptError) CrashReporter.Log($"[ControlPipeServer.AcceptLoopAsync] {error}");
                _lastAcceptError = error;
                try { await Task.Delay(ex is UnauthorizedAccessException ? 5000 : 500, cancellationToken); }
                catch (OperationCanceledException) { break; }
            }
            finally
            {
                if (server != null)
                {
                    server.Dispose();
                    Interlocked.Decrement(ref _openInstances);
                }
            }
        }
    }

    /// <summary>
    /// A new pipe instance with RHI's access list. With no instance open, RHI must create the pipe itself
    /// (FirstPipeInstance): joining a pipe another process created would give that process's access list.
    /// A later instance whose owner isn't RHI's means the name changed hands in between, so it's refused.
    /// </summary>
    private static NamedPipeServerStream CreateInstance()
    {
        var options = PipeOptions.Asynchronous;
        if (Volatile.Read(ref _openInstances) == 0) options |= PipeOptions.FirstPipeInstance;
        var server = NamedPipeServerStreamAcl.Create(_pipeName, PipeDirection.InOut, MaxInstances,
            PipeTransmissionMode.Byte, options, 0, 0, BuildSecurity());
        Interlocked.Increment(ref _openInstances);

        var owner = server.GetAccessControl().GetOwner(typeof(SecurityIdentifier));
        if (owner != null && owner.Equals(ExpectedOwner())) return server;
        server.Dispose();
        Interlocked.Decrement(ref _openInstances);
        throw new UnauthorizedAccessException($"The pipe {_pipeName} belongs to another owner ({owner}); not serving on it.");
    }

    private static async Task ServeAsync(NamedPipeServerStream pipe, CancellationToken cancellationToken)
    {
        try
        {
            await using var _ = pipe;
            ControlReply reply;
            string command = "?";
            try
            {
                var line = await ReadRequestLineAsync(pipe, cancellationToken);
                (command, reply) = line == null
                    ? ("?", ControlReply.Fail(ControlErrorCodes.Usage, "Empty or oversized request."))
                    : await HandleLineAsync(line, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                reply = ControlReply.Fail(ControlErrorCodes.Internal, "RHI is closing, or the request took too long to arrive.");
            }
            catch (IOException ex)
            {
                CrashReporter.Log($"[ControlPipeServer.ServeAsync] Client went away — {ex.Message}");
                return;
            }

            CrashReporter.Log($"[ControlPipeServer] Reply: {command} → {(reply.Ok ? "ok" : reply.Error?.Code)}");
            await WriteReplyAsync(pipe, reply);
        }
        finally
        {
            Interlocked.Decrement(ref _openInstances);
        }
    }

    /// <summary>
    /// Writes under its own timeout, not RHI's lifetime token, so a reply still goes out while RHI closes,
    /// and a client that never reads can't hold a pipe instance (the pipe has no write buffer).
    /// </summary>
    private static async Task WriteReplyAsync(Stream pipe, ControlReply reply)
    {
        using var timeout = new CancellationTokenSource(ReplyWriteTimeout);
        try
        {
            var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(reply, ControlPipe.Json) + "\n");
            await pipe.WriteAsync(bytes, timeout.Token);
            await pipe.FlushAsync(timeout.Token);
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
        {
            CrashReporter.Log($"[ControlPipeServer.WriteReplyAsync] Couldn't send the reply — {ex.Message}");
        }
    }

    private static async Task<(string Command, ControlReply Reply)> HandleLineAsync(string line, CancellationToken cancellationToken)
    {
        if (ControlRequestParser.Parse(line) is not { } request)
            return ("?", ControlReply.Fail(ControlErrorCodes.Usage, "The request isn't valid JSON with a command."));
        if (request.V != ControlPipe.ProtocolVersion)
            return (request.Command, ControlReply.Fail(ControlErrorCodes.VersionMismatch,
                $"This RHI speaks protocol {ControlPipe.ProtocolVersion}, the request used {request.V}.",
                "Use the RHI.Cli.exe that came with this RHI."));
        var handler = _handler;
        if (handler == null)
            return (request.Command, ControlReply.Fail(ControlErrorCodes.Internal, "RHI is closing."));
        CrashReporter.Log($"[ControlPipeServer] Request: {request.Command} game='{request.Game}' store='{request.Store}' component='{request.Component}'");
        return (request.Command, await handler(request, cancellationToken));
    }

    /// <summary>Reads up to the first newline; null when the line is empty or longer than the limit.</summary>
    private static async Task<string?> ReadRequestLineAsync(Stream pipe, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(RequestReadTimeout);
        var buffer = new byte[4096];
        using var line = new MemoryStream();
        while (line.Length <= ControlPipe.MaxRequestBytes)
        {
            var read = await pipe.ReadAsync(buffer, timeout.Token);
            if (read == 0) break;
            var newline = Array.IndexOf(buffer, (byte)'\n', 0, read);
            line.Write(buffer, 0, newline >= 0 ? newline : read);
            if (newline >= 0) break;
        }
        if (line.Length == 0 || line.Length > ControlPipe.MaxRequestBytes) return null;
        return Encoding.UTF8.GetString(line.GetBuffer(), 0, (int)line.Length).Trim();
    }
}

/// <summary>Turns a request line into a <see cref="ControlRequest"/>; null when it isn't one.</summary>
public static class ControlRequestParser
{
    public static ControlRequest? Parse(string line)
    {
        try
        {
            var request = JsonSerializer.Deserialize<ControlRequest>(line, ControlPipe.Json);
            return string.IsNullOrWhiteSpace(request?.Command) ? null : request;
        }
        catch (JsonException) { return null; }
    }
}
