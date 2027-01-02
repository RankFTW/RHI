// RHI.Cli -- drives a running RHI over its control pipe and prints JSON, or runs as a native stdio MCP server.
// One request per CLI run: connect, send one line, read one line, exit. RHI does the work through its own code.

using System.Diagnostics;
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
        Usage: RHI.Cli <command> [arguments] [--store <store>] [--timeout <seconds>] [--start]

          ping                                  Is RHI running? Its version and game count
          list                                  Every game: name, store, folder, installed components
          status <game>                         One game: folder, API, engine, every component
          install <component> <game> [--force]  Install the way the component's button does (--force skips prompts)
          uninstall <component> <game>          Remove it the way the button does
          install neural-rendering <game> [--method gitc-uplift] [--addon-version 2.1.0] [--nr-dll-version 310.9.16] [--graphics-route dgvoodoo-dx11] [--force]
                                                Install a Neural Rendering method like the section's Install button
                                                (default: the method the section shows; another method is replaced)
          bulk-install <component> (--all | --games "A;B") [--store <store>] [--force] [--reinstall]
                                                Install, update, or reinstall a component across multiple/all games in one batch
          bulk-uninstall <component> (--all | --games "A;B") [--store <store>]
                                                Uninstall a component across multiple/all games in one batch
          launch <game> [--safe-mode]           Launch a game through RHI (display mode + args + tracking)
                                                --safe-mode: without the mods RHI installed, until the game closes
          check-updates                         Check for component/mod updates across the library
          update <game> | update --all          Update outdated components on one game or all games
          dlss versions                         List available DLSS/Streamline versions from manifest
          dlss status <game>                    Detected DLSS DLL versions and NVAPI presets
          dlss swap <game> [--sr 310.9.16|latest] [--rr ...] [--fg ...] [--nr ...] [--streamline latest]
                                                Swap individual DLSS and Streamline DLL versions in a game
          dlss batch-deploy (--all | --games "A;B") [--sr latest] [--rr ...] [--fg ...] [--nr ...] [--streamline latest] [--sr-preset K] [--defaults]
                                                Batch deploy DLSS/Streamline DLLs and presets across multiple or all games
          dlss quick-apply <game> [--force]     Apply RHI's default DLSS DLLs, presets, and render scales (--force skips the VAC question)
          dlss restore <game>                   Restore backed-up DLSS DLLs and reset DLSS driver settings to global
          dlss preset <game> [--sr K] [--rr E] [--fg ...] [--nr ...] [--sr-scale 67] [--rr-scale 67]
                                                Set per-game NVIDIA DLSS presets / render scales
          shaders list                          List all ReShade shader packs (cached, selected, repo URL)
          shaders select [--add id1,id2] [--remove id3]
                                                Enable or disable global ReShade shader packs
          shaders deploy <game>                 Download (if needed) and deploy selected shader packs
          display-mode list                     List defined RHI Display Modes
          shaders remove <game>                 Remove RHI's shader packs from a game and set its Shaders to Off
          display-mode set <mode> [<game>]      Switch all games or one game to <mode> (or "Off")
          display-mode enable|disable|options   Turn Display Modes on or off, or list what a mode can change
          display-mode add|edit <mode> [--set Name=Value]... [--unset "A;B"]
          display-mode rename <mode> <new name> | move <mode> up|down | delete <mode> [--force]
                                                Create and edit Display Modes
          display-mode custom <game> [--set Name=Value]... [--unset "A;B"] [--delete [--force]]
                                                Read, set or delete one game's Custom mode
                                                NR Nexus peak: NexusPeakNits=0 (Auto) or 400-4000
          display-layout list                   Which displays are on while a game runs, and the saved layouts
          display-layout default <layout> | game <game> [<layout>|settings]
                                                Set it for every game or one game: off, extend, duplicate,
                                                "only <monitor>", "main <monitor>" (all on, that one the
                                                main display) or a saved layout's name
          display-layout save <name> | rename <name> <new name> | delete <name> [--force]
                                                Save the current Windows layout, rename or delete a saved one
          monitor list                          Monitors with HDR state and colour profiles
          monitor color-profile <monitor> [<profile>]
                                                Read or switch a monitor's colour profile
          monitor gamma <monitor> [--sdr-gamma on|off] [--gamma 2.2|2.4] [--black-floor 0..1] [--pause-for-hdr on|off] [--restore-on-exit on|off]
                                                [--eotf-boost on|off] [--boost-strength 0..100] [--boost-peak 0|80..10000] [--boost-roll-off on|off]
                                                [--paper-white 80..480] [--follow-windows on|off]
                                                Read or adjust SDR gamma, static desktop EOTF boost and SDR paper white on one HDR monitor.
                                                Paper white sets manual nits. Use --follow-windows on alone to restore Windows brightness.
                                                Peak 0 uses the profile peak. Boost pauses for detected games and stops on exit.
                                                Turn both effects off to restore the original calibration.
          tune list | tune options              Tune presets and tuned games | every setting a preset can have
          tune game <game> [--preset "RHI Tuned"] [--dry-run] [--force]
                                                Set a game up with a Tune preset (--dry-run: only show the plan)
          tune game <game> --update [--dry-run] [--force]
                                                Bring a tuned game up to date with its edited preset
          untune <game> [--dry-run]             Undo what Tune changed in a game
          tune preset add|edit <name> [--copy-from <preset>|empty] [--set Name=Value]... [--unset "A;B"]
          tune preset rename <name> <new name> | move <name> up|down | hide|show|reset|delete <name> [--force]
                                                Create and edit Tune presets
          anti-deadzone status|install|set|reset|uninstall <game> [--dll-name xinput1_4.dll|xinput1_3.dll|xinput9_1_0.dll|version.dll]
            install/set: [--enabled on|off] [--shape circle|square|cross] [--left PCT] [--left-buffer PCT] [--right PCT] [--right-buffer PCT]
          gyro4all status|install|adopt|uninstall|fix-runtimes <game> [--dll-name winmm.dll|version.dll|gyro4all.asi] [--force]
                                                Gyro aiming: install, or take over a copy installed by hand
          report <game>                         Return RHI's full diagnostic report JSON
          driver status | driver check          Show (or refresh) installed vs. latest NVIDIA driver
          driver-settings <game> [--fps 120|off] [--vsync ...|global] [--low-latency Ultra] [--power ...] [--smooth-motion On|Off] [--fg-mode Default|Fixed|Dynamic] [--fg-count 2x..6x|app] [--fg-max 3x..6x|global] [--fg-target max|120|global] [--bg-fps global|off|30] [--present-method auto|native|dxgi|global]
                                                Read or set per-game NVIDIA Driver Settings & Multi Frame Gen
          driver-settings <game> --reset [--force]
                                                Reset a game's NVIDIA profile to defaults (needs Admin Mode)
          settings                              Show RHI's current global settings snapshot
          settings set [--language en|ar|de|es|fr|mt|pl|pt-BR|ru|sco|zh-CN] [--beta on|off] [--driver-branch GameReady|Studio] [--default-* ...] [--global-bg-fps off|30] [--global-present-method auto|native|dxgi] [--global-dxvk-as-native off|standard|alternative] [--reshade-banner shown|hidden] [--check-dxvk on|off] [--check-luma on|off] [--luma-repo official|izueh] [--ad-shape circle|square|cross] [--ad-left 0..100] [--ad-left-buffer 0..100] [--ad-right 0..100] [--ad-right-buffer 0..100] [--screenshot-provider rhi|reshade] [--pictures-folder <path>|default] [--capture-preset Performance|Balanced|HighQuality|Ultra|Sharing|Custom] [--capture-method auto|wgc|dxgi] [--capture-audio-channels stereo|surround] [--restart]
                                                Change global RHI settings (pass --restart to apply language)
          game hide|unhide|pin|unpin <game>     Hide/unhide or pin/unpin a game
          game mods-back <game>                 End safe mode by hand (they come back on their own when the game closes)
          game add <name> <path>                Manually add a game by folder or .exe path
          game launch-args <game> [--set "<args>" | --clear]
                                                Read, set, or clear per-game launch arguments
          game remove <game> [--uninstall-components] [--force]
                                                Remove a game from RHI
          game uninstall <game> [--keep-folder] [--ask-in-steam] [--force]
                                                Uninstall the game itself and clean up after it (--ask-in-steam: let Steam do it)
          game set-folder <game> <path> [--move-mods] [--force] | game reset-folder <game> [--move-mods]
                                                Change a game's install folder, or go back to the detected one
          game overrides <game> [--exe <path>|auto] [--api ddraw|glide|dx8..dx12|vulkan|opengl|auto] [--bitness 32|64|auto] [--gamma-override auto|always|never] [--exclude-updates dxvk,luma] [--include-updates ...] [--force]
                                                Read or set the launch executable, graphics API, bitness and SDR gamma
          game graphics <game> [--action status|preview|install|uninstall|recover-uninstall] [--route dgvoodoo11|dgvoodoo12|d3d8to9|dxvk]
            [--api ddraw|glide|dx8|dx9 --exe <filename.exe>] [--borderless on|off] [--variant stable|development|liliumhdr] [--force]
                                                Status includes game and Carrier ReShade hosts, local add-on path and Vulkan WSI.
          game graphics <game> --action pipeline --route dxvk --api dx8 --exe <filename.exe> --pipeline auto|reduce-stutter
                                                DXVK Stable 3.2.1 only. Reducing stutter may lower sustained FPS.
          game size <game>                      Size of the whole game folder on disk
          game times <game>                     How long it takes to beat (from IGDB), and how long you've played it
          game activity <game>                  When you played it: per day, and the last sessions
          game changes <game>                   Components installed, updated or removed, and updates of the game
          game news <game>                      The game's news from Steam (games from other stores too, if they're on Steam)
          game about <game>                     Description, release date, developer, genres and reviews from Steam
          game notes <game> [--set "<text>" | --clear]
                                                Read, replace or remove your notes for a game
          refresh [<game>] [--full]             Rescan for games and components (--full drops every cache, or only the named game's)
          recommended list <game>               Recommended mods, links, versions and canInstall (Nexus needs Premium)
          recommended install|update|uninstall <id> <game> [--force]
          custom-dll list [<game>]              DLLs in RHI's custom DLL folder, and the ones in a game
          custom-dll install <dll> <game> [--as dxgi.dll] [--force]
          custom-dll uninstall <dll>|all <game>
          reshade-settings <game> [--channel stable|nightly|async|no-addons|legacy|legacy-no-addons|custom|6.3.3] [--legacy-version 6.3.3]
                   [--custom-file <dll>] [--dll-name d3d11.dll|default] [--shaders global|custom|off|id1,id2|global+id1,id2]
                   [--presets "A.ini;B.ini" [--preset-shaders]] [--ini <file>] [--force]
                                                Read or set a game's ReShade channel, DLL name, shaders and presets;
                                                --ini replaces its ReShade.ini with one from RHI's reshade-inis folder
          reshade-settings <game> [--crcgi-cascades 4|5|6|7|8|default] [--crcgi-probe-density 100|125|150|200|default]
                                                CRCGI v5 only. Close the game and apply separately from other changes.
          reshade-write-all                     Write RHI's saved ReShade settings to every game's reshade.ini
          optiscaler-settings <game> [--channel Nightly] [--release latest|<tag>|yyyymmdd] [--dll-name <dll>|default] [--reinstall] [--force]
                                                Read or set a game's OptiScaler version and DLL name
          addons <game> [--mode global|select|global+select|off] [--select "A;B"] [--force]
                                                Read or set which ReShade add-ons a game gets
                                                (global+select = the global ones plus the selected ones)
          component-config <component> <game> [--filter <text>] [--set Section.Key=Value]... [--dll-name <dll>] [--sr-version <Bundled|Latest|version>] [--anr <install|remove>] [--force]
                                                Read or change the settings file of relimiter, display-commander, optiscaler,
                                                bfi-presenter, hdr-bridge, unity-upscaler-bridge,
                                                dlssg-for-sm86 (alias 20-30-fg-unlock),
                                                mfg-unlock, hsf, reflex2warp or nr-nexus
                                                --sr-version for nr-nexus only; --anr for hsf only; use separately from --set
                                                (--dll-name: display-commander only)
          app-update [check|install|stable] [--force]
                                                Update RHI itself, or go from a beta back to the stable version
          cache clear staging|nvidia-shaders [--force]
                                                Delete RHI's downloaded files or NVIDIA's shader caches
          zerohook [status|open|update|remove] [--force]
          ultraplus-manager [status|open|install] [--force]
          starlit-observatory [status|open|update|remove] [--force]
                                                The top bar's ZeroHook, Ultra+ Mod Manager and Starlit Observatory
          capture [status|capabilities|record-start|record-stop|replay-start|replay-stop|replay-save]
                                                Built-in zero-copy gameplay recorder and Instant Replay (RHI.Capture)
                                                Start reports requested and actual capture targets when available
                                                Stop and replay-save also report session timing and sampled GPU load
          mcp [--start]                         Run as a native stdio MCP server for AI clients
          skill [--install|--uninstall] [--dir <dir>]
                                                Print or install/remove the agent skill
          describe                              Commands, exit codes, and what the running RHI can install
          --version                             RHI.Cli's version (always the same as its RHI's)

        Options:
          --store <store>                       Disambiguate games owned on multiple stores (Steam, GOG, Epic, Xbox)
          --timeout <seconds>                   Override request timeout
          --start                               Start RHI.exe --minimized and wait until ready if not running

        Components and extras come from RHI: run describe for their names. Any spelling works
        (case, spaces, dashes and underscores are ignored). Game names are as RHI shows them.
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
            case "mcp":
                bool mcpAutoStart = args.Skip(1).Contains("--start", StringComparer.OrdinalIgnoreCase);
                return await McpServer.RunAsync(mcpAutoStart);
        }

        var parsed = PipeCommand.Parse(args);
        if (parsed.Error is { } usageError)
            return Fail(ExitUsage, "usage", usageError, "Run RHI.Cli --help.");
        return await SendAsync(parsed.Request!, parsed.Timeout, parsed.AutoStart);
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

    private static async Task<int> SendAsync(ControlRequest request, TimeSpan timeout, bool autoStart)
    {
        using var cts = new CancellationTokenSource(timeout);
        try
        {
            ControlReply? reply;
            try
            {
                reply = await SendPipeRequestAsync(request, timeout, autoStart, cts.Token);
            }
            catch (TimeoutException)
            {
                if (PipeExists(ControlPipe.PipeName))
                    return Fail(ExitBusy, ControlErrorCodes.Busy, "RHI is running, but all its connections are busy.",
                                "Nothing was sent; retry in a few seconds.");
                return Fail(ExitNotRunning, "not_running", "RHI isn't running, or its RHI.Cli setting is off.",
                            "Start RHI (or pass --start), or turn on Settings › General › RHI.Cli (scripts and agents), then retry.");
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

    /// <summary>Sends a request to RHI, optionally launching RHI.exe --minimized and waiting until ready.</summary>
    internal static async Task<ControlReply?> SendPipeRequestAsync(
        ControlRequest request, TimeSpan timeout, bool autoStart, CancellationToken cancellationToken)
    {
        try
        {
            return await RequestAsync(request, timeout, cancellationToken);
        }
        catch (TimeoutException) when (autoStart && !PipeExists(ControlPipe.PipeName))
        {
            if (!TryLaunchRhiMinimized()) throw;
            await WaitForRhiReadyAsync(timeout, cancellationToken);
            return await RequestAsync(request, timeout, cancellationToken);
        }
    }

    private static bool TryLaunchRhiMinimized()
    {
        var rhiExe = Path.Combine(AppContext.BaseDirectory, "RHI.exe");
        if (!File.Exists(rhiExe)) return false;
        try
        {
            Process.Start(new ProcessStartInfo(rhiExe, "--minimized")
            {
                UseShellExecute = true,
                WorkingDirectory = AppContext.BaseDirectory,
            });
            return true;
        }
        catch { return false; }
    }

    private static async Task WaitForRhiReadyAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        var deadline = DateTime.UtcNow + timeout;
        var ping = new ControlRequest(ControlPipe.ProtocolVersion, "ping");
        while (DateTime.UtcNow < deadline && !cancellationToken.IsCancellationRequested)
        {
            await Task.Delay(500, cancellationToken);
            try
            {
                var reply = await RequestAsync(ping, TimeSpan.FromSeconds(2), cancellationToken);
                if (reply is { Ok: true, Result: JsonObject obj } && obj["loading"]?.GetValue<bool>() == false)
                    return;
            }
            catch (TimeoutException) { /* still starting */ }
            catch (IOException) { /* pipe opening */ }
        }
        throw new TimeoutException("RHI did not finish starting within the timeout.");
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
    internal static JsonNode? WithVersionCheck(JsonNode? ping)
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
        ["commands"] = new JsonArray(
            "ping", "list", "status <game>", "install <component> <game>", "uninstall <component> <game>",
            "launch <game> [--safe-mode]", "check-updates", "update <game> | update --all",
            "dlss status|quick-apply|restore|preset <game>",
            "shaders list | shaders deploy <game>",
            "display-mode list | display-mode set <mode> [<game>]",
            "report <game>", "driver status | driver check",
            "game hide|unhide|pin|unpin|launch-args|mods-back <game>",
            "game add <name> <path>",
            "game remove|uninstall|reset-folder|overrides <game>", "game set-folder <game> <path>",
            "refresh [<game>] [--full]",
            "recommended list <game>", "recommended install|update|uninstall <id> <game> [--force]",
            "custom-dll list [<game>]", "custom-dll install|uninstall <dll> <game>",
            "reshade-settings <game>", "reshade-write-all", "optiscaler-settings <game>", "addons <game>",
            "component-config <component> <game> [--set Section.Key=Value] [--sr-version Bundled|Latest|version] [--anr install|remove]",
            "mcp [--start]",
            "skill [--install|--uninstall] [--dir <skills dir>]", "describe", "--version"),
        ["options"] = new JsonArray("--store <store>", "--timeout <seconds>", "--start"),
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
