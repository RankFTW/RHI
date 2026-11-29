// RHI.Cli -- drives a running RHI over its control pipe and prints JSON. One request per run: connect, send one
// line, read one line, exit. RHI does the work through its own install code.

using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using RenoDXCommander.Services;

namespace RHI.Cli;

public static class Program
{
    private const int ExitOk = 0, ExitError = 1, ExitUsage = 2, ExitNotRunning = 3, ExitTimeout = 4, ExitBusy = 5;

    private static readonly JsonSerializerOptions Pretty = new(ControlPipe.Json) { WriteIndented = true };

    private const string Usage = """
        Usage: RHI.Cli <command> [arguments] [--store <store>] [--timeout <seconds>]

          ping                            Is RHI running? Its version and game count
          list                            Every game: name, store, folder, installed components
          status <game>                   One game: folder, API, engine, every component
          install <component> <game>      Install the way the component's button does
          uninstall <component> <game>    Remove it the way the button does
          skill [--install|--uninstall] [--dir <dir>]
                                          Print the agent skill, or install / remove it for coding
                                          agents (--dir: this skills folder instead; may repeat)
          describe                        Commands, exit codes, and what the running RHI can install
          --version                       RHI.Cli's version (always the same as its RHI's)

        Components and extras come from RHI: run describe for their names. Any spelling works
        (case, spaces, dashes and underscores are ignored). Installing an extra that's already
        in the game reinstalls RHI's newest build of it.
        Game names are as RHI shows them; add --store when a game is in two stores.
        RHI must be running; dialogs it shows appear in its window.
        """;

    public static async Task<int> Main(string[] args)
    {
        UseUtf8WhenRedirected();
        switch (args.FirstOrDefault())
        {
            case null:
                Console.Out.WriteLine(Usage);
                return ExitUsage;
            case "-h" or "--help" or "help":
                Console.Out.WriteLine(Usage);
                return ExitOk;
            case "--version":
                Console.Out.WriteLine($"RHI.Cli {Skill.Version}");
                return ExitOk;
            case "describe":
                return await DescribeAsync();
            case "skill":
                return RunSkill(args[1..]);
        }

        var parsed = PipeCommand.Parse(args);
        if (parsed.Error is { } usageError)
            return Fail(ExitUsage, "usage", usageError, "Run RHI.Cli --help.");
        return await SendAsync(parsed.Request!, parsed.Timeout);
    }

    /// <summary>
    /// Agents read RHI.Cli through a pipe: write UTF-8 there so game names keep their ™ and accents. A console keeps
    /// its own code page (setting Console.OutputEncoding would change the parent shell's, and throws with no console).
    /// </summary>
    private static void UseUtf8WhenRedirected()
    {
        var utf8 = new UTF8Encoding(false);
        if (Console.IsOutputRedirected) Console.SetOut(new StreamWriter(Console.OpenStandardOutput(), utf8) { AutoFlush = true });
        if (Console.IsErrorRedirected) Console.SetError(new StreamWriter(Console.OpenStandardError(), utf8) { AutoFlush = true });
    }

    // ── skill ────────────────────────────────────────────────────────────────

    private static int RunSkill(string[] args)
    {
        bool install = false, uninstall = false;
        var dirs = new List<string>();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--install") install = true;
            else if (args[i] == "--uninstall") uninstall = true;
            else if (args[i] == "--dir" && i + 1 < args.Length && !string.IsNullOrWhiteSpace(args[i + 1])) dirs.Add(args[++i]);
            else return Fail(ExitUsage, "usage", $"Unknown or incomplete option '{args[i]}' for 'skill'.", "Run RHI.Cli --help.");
        }
        if (install && uninstall)
            return Fail(ExitUsage, "usage", "Pick one of --install and --uninstall.", "Run RHI.Cli --help.");

        if (!install && !uninstall && dirs.Count == 0)
        {
            Console.Out.Write(Skill.Text());
            return ExitOk;
        }

        var targets = dirs.Count > 0 ? dirs : Skill.DefaultTargets();
        var outcome = uninstall ? Skill.Uninstall(targets) : Skill.Install(targets);
        var result = new JsonObject
        {
            ["skill"] = Skill.Name,
            ["version"] = Skill.Version,
            [uninstall ? "removed" : "installed"] = new JsonArray(outcome.Done.Select(f => (JsonNode)f).ToArray()),
        };
        if (outcome.Failed.Count > 0)
            result["failed"] = new JsonArray(outcome.Failed.Select(f => (JsonNode)f).ToArray());
        Console.Out.WriteLine(result.ToJsonString(Pretty));
        return outcome.Failed.Count == 0 ? ExitOk : ExitError;
    }

    // ── Pipe commands ────────────────────────────────────────────────────────

    private static async Task<int> SendAsync(ControlRequest request, TimeSpan timeout)
    {
        using var cts = new CancellationTokenSource(timeout);
        try
        {
            ControlReply? reply;
            try
            {
                reply = await RequestAsync(request, timeout, cts.Token);
            }
            catch (TimeoutException)
            {
                if (PipeExists(ControlPipe.PipeName))
                    return Fail(ExitBusy, ControlErrorCodes.Busy, "RHI is running, but all its connections are busy.",
                                "Nothing was sent; retry in a few seconds.");
                return Fail(ExitNotRunning, "not_running", "RHI isn't running, or its RHI.Cli setting is off.",
                            "Start RHI (it can stay minimized), or turn on Settings › General › RHI.Cli (scripts and agents), then retry.");
            }

            if (reply == null)
                return Fail(ExitError, "internal", "RHI closed the connection without a reply.", "Check RHI's log.");
            if (!reply.Ok)
            {
                var error = reply.Error ?? new ControlError(ControlErrorCodes.Internal, "RHI sent an error without details.");
                return Fail(ExitCodeFor(error.Code), error.Code, error.Message, error.Hint);
            }

            var result = request.Command == "ping" ? WithVersionCheck(reply.Result) : reply.Result;
            Console.Out.WriteLine(result?.ToJsonString(Pretty) ?? "null");
            return ExitOk;
        }
        catch (OperationCanceledException)
        {
            return Fail(ExitTimeout, "timeout", $"No reply within {timeout.TotalSeconds:0} s.",
                        "An install may still be running in RHI: run status before retrying, or raise --timeout.");
        }
        catch (UnauthorizedAccessException)
        {
            return Fail(ExitError, "access_denied", "RHI refused the connection.",
                        "RHI is running as administrator (Admin Mode): run RHI.Cli from an elevated terminal.");
        }
        catch (IOException ex)
        {
            return Fail(ExitError, "internal", $"The connection to RHI broke: {ex.Message}");
        }
        catch (JsonException ex)
        {
            return Fail(ExitError, "internal", $"RHI's reply wasn't valid JSON: {ex.Message}", "Use the RHI.Cli.exe that came with this RHI.");
        }
    }

    /// <summary>
    /// Whether RHI's pipe name exists (RHI is listening, its instances all taken). Lists \\.\pipe\ rather than opening
    /// the name, which would take one of those instances.
    /// </summary>
    private static bool PipeExists(string name)
    {
        try
        {
            return Directory.EnumerateFiles(@"\\.\pipe\").Any(p => Path.GetFileName(p).Equals(name, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Connects (TimeoutException when nothing answers in 2 s), sends the request and reads the reply.</summary>
    private static async Task<ControlReply?> RequestAsync(ControlRequest request, TimeSpan timeout, CancellationToken cancellationToken)
    {
        // CurrentUserOnly: refuse a pipe of that name created by another account
        await using var pipe = new NamedPipeClientStream(".", ControlPipe.PipeName, PipeDirection.InOut,
                                                         PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await pipe.ConnectAsync((int)Math.Min(2000, timeout.TotalMilliseconds), CancellationToken.None);
        return await ExchangeAsync(pipe, request, cancellationToken);
    }

    /// <summary>The commands and codes, plus what the running RHI can install (its names come from RHI, not from here).</summary>
    private static async Task<int> DescribeAsync()
    {
        var info = Describe();
        var timeout = TimeSpan.FromSeconds(10);
        using var cts = new CancellationTokenSource(timeout);
        try
        {
            var reply = await RequestAsync(new ControlRequest(ControlPipe.ProtocolVersion, "describe"), timeout, cts.Token);
            info["rhi"] = reply is { Ok: true } ? reply.Result?.DeepClone() : reply?.Error?.Message ?? "RHI sent no reply.";
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException
                                      or OperationCanceledException or JsonException)
        {
            info["rhi"] = "Start RHI to list the components and extras it can install (" + ex.GetType().Name + ").";
        }
        Console.Out.WriteLine(info.ToJsonString(Pretty));
        return ExitOk;
    }

    private static async Task<ControlReply?> ExchangeAsync(Stream pipe, ControlRequest request, CancellationToken cancellationToken)
    {
        var line = JsonSerializer.Serialize(request, ControlPipe.Json) + "\n";
        await pipe.WriteAsync(Encoding.UTF8.GetBytes(line), cancellationToken);
        await pipe.FlushAsync(cancellationToken);

        using var reader = new StreamReader(pipe, Encoding.UTF8);
        var replyLine = await reader.ReadLineAsync(cancellationToken);
        return replyLine == null ? null : JsonSerializer.Deserialize<ControlReply>(replyLine, ControlPipe.Json);
    }

    /// <summary>RHI.Cli and RHI ship together; a different version means an old copy of one of them.</summary>
    private static JsonNode? WithVersionCheck(JsonNode? ping)
    {
        if (ping is not JsonObject result) return ping;
        var rhiVersion = result["version"]?.GetValue<string>();
        result["cliVersion"] = Skill.Version;
        if (rhiVersion != null && rhiVersion != Skill.Version)
            result["warning"] = $"RHI.Cli {Skill.Version} is talking to RHI {rhiVersion}. "
                              + "Use the RHI.Cli.exe next to that RHI.exe, then run 'RHI.Cli skill --install'.";
        return result;
    }

    private static int ExitCodeFor(string code) => code switch
    {
        ControlErrorCodes.Usage => ExitUsage,
        ControlErrorCodes.Busy or ControlErrorCodes.Loading => ExitBusy,
        _ => ExitError,
    };

    private static int Fail(int exit, string code, string message, string? hint = null)
    {
        var error = new JsonObject { ["code"] = code, ["message"] = message };
        if (hint != null) error["hint"] = hint;
        Console.Error.WriteLine(new JsonObject { ["error"] = error }.ToJsonString(ControlPipe.Json));
        return exit;
    }

    private static JsonObject Describe() => new()
    {
        ["version"] = Skill.Version,
        ["protocol"] = ControlPipe.ProtocolVersion,
        ["commands"] = new JsonArray("ping", "list", "status <game>", "install <component> <game>", "uninstall <component> <game>",
                                     "skill [--install|--uninstall] [--dir <skills dir>]", "describe", "--version"),
        ["options"] = new JsonArray("--store <store>", "--timeout <seconds>"),
        ["exitCodes"] = new JsonObject
        {
            ["0"] = "ok: the result is on stdout",
            ["1"] = "error: not_found, ambiguous, refused, failed, access_denied, version_mismatch, internal",
            ["2"] = "usage",
            ["3"] = "not_running",
            ["4"] = "timeout: an install may still be running in RHI",
            ["5"] = "busy (another change running, or all connections taken) or loading: nothing was done, retry",
        },
        ["errors"] = "stderr: {\"error\":{\"code\",\"message\",\"hint\"}}",
    };
}
