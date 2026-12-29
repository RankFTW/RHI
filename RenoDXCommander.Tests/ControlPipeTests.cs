using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>The control pipe RHI.Cli talks to: request parsing, reply format, game matching, and a real pipe round trip.</summary>
public class ControlPipeTests : IDisposable
{
    private record Game(string Name, string Store);

    private static readonly Game[] Library =
    {
        new("Cyberpunk 2077", "Steam"),
        new("Cyberpunk 2077", "GOG"),
        new("Baldur's Gate 3", "Steam"),
        new("AI Limit", "Steam"),
    };

    private static ControlGameMatch.Result<Game> Find(string game, string? store = null)
        => ControlGameMatch.Find(Library, g => g.Name, g => g.Store, game, store);

    public void Dispose()
    {
        ControlPipeServer.Stop();
        ControlPipeServer.RequestReadTimeout = TimeSpan.FromSeconds(5);
        ControlPipeServer.ReplyWriteTimeout = TimeSpan.FromSeconds(5);
    }

    // ── Game matching ────────────────────────────────────────────────────────

    [Fact]
    public void Find_MatchesTheNameIgnoringCaseAndSurroundingSpaces()
    {
        var r = Find("  ai limit ");
        Assert.Single(r.Matches);
        Assert.Equal("AI Limit", r.Matches[0].Name);
    }

    [Fact]
    public void Find_SameNameInTwoStores_IsAmbiguousUntilTheStoreIsGiven()
    {
        Assert.Equal(2, Find("Cyberpunk 2077").Matches.Count);
        var gog = Find("Cyberpunk 2077", "gog");
        Assert.Single(gog.Matches);
        Assert.Equal("GOG", gog.Matches[0].Store);
    }

    [Fact]
    public void Find_PartOfAName_NeverMatchesButIsSuggested()
    {
        var r = Find("Cyberpunk");
        Assert.Empty(r.Matches);
        Assert.Contains("Cyberpunk 2077 (Steam)", r.Suggestions);
        Assert.Contains("Cyberpunk 2077 (GOG)", r.Suggestions);
    }

    [Fact]
    public void Find_WrongStore_FindsNothing()
    {
        var r = Find("AI Limit", "Epic");
        Assert.Empty(r.Matches);
        Assert.Contains("AI Limit (Steam)", r.Suggestions);
    }

    // ── Request and reply format ─────────────────────────────────────────────

    [Fact]
    public void Parse_ReadsCamelCaseFields()
    {
        var r = ControlRequestParser.Parse("""{"v":1,"command":"install","game":"AI Limit","store":"Steam","component":"reshade"}""");
        Assert.NotNull(r);
        Assert.Equal(new ControlRequest(1, "install", "AI Limit", "Steam", "reshade"), r);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("""{"v":1}""")]
    [InlineData("""{"v":1,"command":"  "}""")]
    [InlineData("[1,2]")]
    public void Parse_RejectsLinesWithoutACommand(string line) => Assert.Null(ControlRequestParser.Parse(line));

    [Fact]
    public void Reply_LeavesOutEmptyFieldsAndKeepsApostrophes()
    {
        var ok = JsonSerializer.Serialize(ControlReply.Success(new JsonObject { ["name"] = "Baldur's Gate 3™" }), ControlPipe.Json);
        Assert.Equal("""{"v":1,"ok":true,"result":{"name":"Baldur's Gate 3™"}}""", ok);

        var fail = JsonSerializer.Serialize(ControlReply.Fail(ControlErrorCodes.NotFound, "No game"), ControlPipe.Json);
        Assert.Equal("""{"v":1,"ok":false,"error":{"code":"not_found","message":"No game"}}""", fail);
    }

    [Fact]
    public void PipeName_IsPerWindowsAccount()
        => Assert.Matches(@"^RHI_Control_S-1-5-[0-9-]+$", ControlPipe.PipeName);

    // ── Real pipe round trip ─────────────────────────────────────────────────

    private static string StartServer(Func<ControlRequest, CancellationToken, Task<ControlReply>> handler)
    {
        var name = "RHI_Control_Test_" + Guid.NewGuid().ToString("N");
        ControlPipeServer.Start(handler, name);
        return name;
    }

    private static async Task<string?> SendAsync(string pipeName, string line)
    {
        await using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await pipe.ConnectAsync(cts.Token);
        await pipe.WriteAsync(Encoding.UTF8.GetBytes(line + "\n"), cts.Token);
        await pipe.FlushAsync(cts.Token);
        using var reader = new StreamReader(pipe, Encoding.UTF8);
        return await reader.ReadLineAsync(cts.Token);
    }

    [Fact]
    public async Task Server_PassesTheRequestToTheHandlerAndSendsItsReply()
    {
        ControlRequest? seen = null;
        var name = StartServer((r, _) =>
        {
            seen = r;
            return Task.FromResult(ControlReply.Success(new JsonObject { ["games"] = 3 }));
        });

        var reply = await SendAsync(name, """{"v":1,"command":"status","game":"AI Limit"}""");

        Assert.Equal(new ControlRequest(1, "status", "AI Limit"), seen);
        Assert.Equal("""{"v":1,"ok":true,"result":{"games":3}}""", reply);
    }

    [Fact]
    public async Task Server_RefusesOtherProtocolVersionsBeforeTheHandler()
    {
        bool called = false;
        var name = StartServer((_, _) =>
        {
            called = true;
            return Task.FromResult(ControlReply.Success(null));
        });

        var reply = JsonSerializer.Deserialize<ControlReply>((await SendAsync(name, """{"v":2,"command":"ping"}"""))!, ControlPipe.Json);

        Assert.False(called);
        Assert.False(reply!.Ok);
        Assert.Equal(ControlErrorCodes.VersionMismatch, reply.Error!.Code);
    }

    [Fact]
    public async Task Server_AnswersGarbageWithAUsageError()
    {
        var name = StartServer((_, _) => Task.FromResult(ControlReply.Success(null)));

        var reply = JsonSerializer.Deserialize<ControlReply>((await SendAsync(name, "hello"))!, ControlPipe.Json);

        Assert.Equal(ControlErrorCodes.Usage, reply!.Error!.Code);
    }

    [Fact]
    public async Task Server_RefusesAnOversizedRequestWithoutCallingTheHandler()
    {
        bool called = false;
        var name = StartServer((_, _) =>
        {
            called = true;
            return Task.FromResult(ControlReply.Success(null));
        });

        var game = new string('x', ControlPipe.MaxRequestBytes);
        var huge = Encoding.UTF8.GetBytes($$"""{"v":1,"command":"status","game":"{{game}}"}""" + "\n");
        await using var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await pipe.ConnectAsync(cts.Token);
        // The server stops reading at the limit and answers, so the rest of the write fails once it hangs up
        var write = Task.Run(async () =>
        {
            try { await pipe.WriteAsync(huge, cts.Token); } catch (IOException) { }
        });
        using var reader = new StreamReader(pipe, Encoding.UTF8);
        var reply = JsonSerializer.Deserialize<ControlReply>((await reader.ReadLineAsync(cts.Token))!, ControlPipe.Json);
        await write;

        Assert.False(called);
        Assert.Equal(ControlErrorCodes.Usage, reply!.Error!.Code);
    }

    [Fact]
    public void BuildSecurity_OwnerIsWhatCurrentUserOnlyClientsExpect()
    {
        // .NET's PipeOptions.CurrentUserOnly compares the pipe owner with the token's default owner (WindowsIdentity.Owner)
        using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
        Assert.Equal(identity.Owner, ControlPipeServer.BuildSecurity().GetOwner(typeof(System.Security.Principal.SecurityIdentifier)));
    }

    [Fact]
    public async Task Server_RestartWhileReplyPending_StillRequiresFirstInstance()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var oldName = StartServer(async (_, _) =>
        {
            started.SetResult();
            await finish.Task;
            return ControlReply.Success("done");
        });
        var reply = SendAsync(oldName, """{"v":1,"command":"ping"}""");
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            ControlPipeServer.Stop();
            // The previous server still owns its connection until it sends this reply.
            await AssertRefusesExistingPipeAsync();
        }
        finally
        {
            finish.TrySetResult();
            await reply;
        }
    }

    [Fact]
    public Task Server_RefusesToJoinAPipeAnotherProcessCreated() => AssertRefusesExistingPipeAsync();

    private static async Task AssertRefusesExistingPipeAsync()
    {
        var name = "RHI_Control_Test_" + Guid.NewGuid().ToString("N");
        // A squatter's single listening instance, created before RHI with room for more instances
        await using var squatter = new NamedPipeServerStream(name, PipeDirection.InOut, 4, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        bool called = false;
        ControlPipeServer.Start((_, _) =>
        {
            called = true;
            return Task.FromResult(ControlReply.Success(null));
        }, name);
        await Task.Delay(300);

        await using var first = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
        await first.ConnectAsync(2000); // takes the squatter's only instance
        await using var second = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);

        // RHI must not have added its own instance to the squatter's pipe, so there's nothing left to connect to
        await Assert.ThrowsAsync<TimeoutException>(() => second.ConnectAsync(1000));
        Assert.False(called);
    }

    [Fact]
    public async Task Server_SilentClientsCantHoldEveryInstance()
    {
        ControlPipeServer.RequestReadTimeout = TimeSpan.FromMilliseconds(300);
        ControlPipeServer.ReplyWriteTimeout = TimeSpan.FromMilliseconds(300);
        var name = StartServer((_, _) => Task.FromResult(ControlReply.Success("pong")));

        var silent = new List<NamedPipeClientStream>();
        for (int i = 0; i < 4; i++) // connect, never write, never read
        {
            var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
            await client.ConnectAsync(2000);
            silent.Add(client);
        }
        try
        {
            var reply = await SendAsync(name, """{"v":1,"command":"ping"}""").WaitAsync(TimeSpan.FromSeconds(8));
            Assert.Equal("""{"v":1,"ok":true,"result":"pong"}""", reply);
        }
        finally
        {
            foreach (var client in silent) await client.DisposeAsync();
        }
    }

    [Fact]
    public async Task Server_ServesSeveralClientsInTurn()
    {
        int count = 0;
        var name = StartServer((_, _) => Task.FromResult(ControlReply.Success(Interlocked.Increment(ref count))));

        for (int i = 0; i < 5; i++)
            Assert.NotNull(await SendAsync(name, """{"v":1,"command":"ping"}"""));

        Assert.Equal(5, count);
    }

    [Fact]
    public async Task Server_AnswersASecondClientWhileTheFirstIsStillWaiting()
    {
        var release = new TaskCompletionSource();
        var name = StartServer(async (r, _) =>
        {
            if (r.Command == "install") await release.Task; // a long install holds its connection open
            return ControlReply.Success(r.Command);
        });

        var slow = SendAsync(name, """{"v":1,"command":"install"}""");
        var fast = await SendAsync(name, """{"v":1,"command":"status"}""").WaitAsync(TimeSpan.FromSeconds(5));
        release.SetResult();

        Assert.Equal("""{"v":1,"ok":true,"result":"status"}""", fast);
        Assert.Equal("""{"v":1,"ok":true,"result":"install"}""", await slow);
    }
}
