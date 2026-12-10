using RenoDXCommander.Services;

namespace RHI.Cli;

/// <summary>
/// Turns the command line into one pipe request:
/// <c>status "Game"</c>, <c>install reshade "Game" --store GOG</c>, <c>dlss preset "Game" --sr K</c>, etc.
/// </summary>
public record PipeCommand(ControlRequest? Request, TimeSpan Timeout, string? Error, bool AutoStart = false)
{
    private static readonly string[] Commands =
    {
        "ping", "list", "status", "install", "uninstall", "bulk-install", "bulk-uninstall",
        "launch", "check-updates", "update",
        "dlss", "shaders", "display-mode",
        "report", "driver", "driver-settings", "game", "settings",
    };

    /// <summary>A day: long enough for any install, and inside what a CancellationTokenSource accepts.</summary>
    public const int MaxTimeoutSeconds = 86400;

    public static PipeCommand Parse(string[] args)
    {
        string? store = null;
        int? seconds = null;
        bool autoStart = false;
        bool flagAll = false;
        bool flagClear = false;
        string? setValue = null;
        var extraOpts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var words = new List<string>();

        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--store" when i + 1 < args.Length:
                    store = args[++i];
                    break;
                case "--timeout" when i + 1 < args.Length && int.TryParse(args[i + 1], out var s) && s is > 0 and <= MaxTimeoutSeconds:
                    seconds = s;
                    i++;
                    break;
                case "--start":
                    autoStart = true;
                    break;
                case "--all":
                    flagAll = true;
                    break;
                case "--clear":
                    flagClear = true;
                    break;
                case "--set" when i + 1 < args.Length:
                    setValue = args[++i];
                    break;
                case "--sr" or "--rr" or "--fg" or "--nr" or "--streamline" or "--sr-scale" or "--rr-scale"
                    or "--sr-preset" or "--rr-preset" or "--fg-preset"
                    or "--add" or "--remove" or "--fps" or "--vsync" or "--low-latency" or "--power" or "--smooth-motion" or "--fg-mode" or "--bg-fps"
                    or "--games"
                    or "--method" or "--addon-version" or "--nr-dll-version"
                    or "--language" or "--beta" or "--driver-branch"
                    or "--default-dlss-sr" or "--default-dlss-rr" or "--default-dlss-fg"
                    or "--default-sr-preset" or "--default-rr-preset" or "--default-fg-preset"
                    or "--default-sr-scale" or "--default-rr-scale" or "--global-bg-fps"
                    when i + 1 < args.Length:
                    extraOpts[args[i][2..]] = args[++i];
                    break;
                case "--force":
                    extraOpts["force"] = "true";
                    break;
                case "--reinstall":
                    extraOpts["reinstall"] = "true";
                    break;
                case "--restart":
                    extraOpts["restart"] = "true";
                    break;
                case "--defaults":
                    extraOpts["use-defaults"] = "true";
                    break;
                case var flag when flag.StartsWith("--", StringComparison.Ordinal):
                    return Invalid($"Unknown or incomplete option '{flag}'.");
                default:
                    words.Add(args[i]);
                    break;
            }
        }

        if (words.Count == 0) return Invalid("No command.");
        var command = words[0].ToLowerInvariant();
        if (!Commands.Contains(command)) return Invalid($"Unknown command '{words[0]}'.");

        var rest = words.Skip(1).ToList();
        ControlRequest? request = ParseRequest(command, rest, store, flagAll, flagClear, setValue, extraOpts);
        if (request == null) return Invalid($"Wrong arguments for '{command}'. Quote a game name that has spaces.");

        bool bulk = request.Command is "bulk-install" or "bulk-uninstall" or "dlss-batch-deploy";
        bool longRunning = request.Command is "install" or "uninstall" or "update" or "check-updates"
                           or "dlss-quick-apply" or "dlss-swap" or "shaders-deploy" or "driver-check";
        var timeout = TimeSpan.FromSeconds(seconds ?? (bulk ? 1800 : longRunning ? 600 : (autoStart ? 90 : 30)));
        return new PipeCommand(request, timeout, null, autoStart);
    }

    private static ControlRequest? ParseRequest(
        string command,
        List<string> rest,
        string? store,
        bool flagAll,
        bool flagClear,
        string? setValue,
        Dictionary<string, string> extraOpts)
    {
        int v = ControlPipe.ProtocolVersion;
        switch (command)
        {
            case "ping" or "list" or "check-updates":
                return rest.Count == 0 ? new(v, command) : null;

            case "status" or "launch" or "report":
                return rest.Count == 1 ? new(v, command, rest[0], store) : null;

            case "install":
                return rest.Count == 2 ? new(v, command, rest[1], store, rest[0], Options: extraOpts.Count > 0 ? extraOpts : null) : null;

            case "uninstall":
                return rest.Count == 2 ? new(v, command, rest[1], store, rest[0]) : null;

            case "bulk-install" or "bulk-uninstall":
                if (rest.Count != 1) return null;
                if (!flagAll && !extraOpts.ContainsKey("games")) return null;
                var bulkOpts = new Dictionary<string, string>(extraOpts, StringComparer.OrdinalIgnoreCase);
                if (flagAll) bulkOpts["all"] = "true";
                return new(v, command, Store: store, Component: rest[0], Options: bulkOpts);

            case "update":
                if (flagAll && rest.Count == 0)
                    return new(v, "update", Options: new Dictionary<string, string> { ["all"] = "true" });
                if (!flagAll && rest.Count == 1)
                    return new(v, "update", rest[0], store);
                return null;

            case "dlss":
                if (rest.Count < 1) return null;
                var dlssSub = rest[0].ToLowerInvariant();
                return (dlssSub, rest.Count) switch
                {
                    ("versions", 1) => new(v, "dlss-versions"),
                    ("status", 2) => new(v, "dlss-status", rest[1], store),
                    ("quick-apply", 2) => new(v, "dlss-quick-apply", rest[1], store),
                    ("restore", 2) => new(v, "dlss-restore", rest[1], store),
                    ("preset", 2) when extraOpts.Count > 0 => new(v, "dlss-preset", rest[1], store, Options: extraOpts),
                    ("swap", 2) when extraOpts.Count > 0 => new(v, "dlss-swap", rest[1], store, Options: extraOpts),
                    ("batch-deploy", 1) when flagAll || extraOpts.ContainsKey("games") =>
                        new(v, "dlss-batch-deploy", Store: store, Options: flagAll
                            ? new Dictionary<string, string>(extraOpts, StringComparer.OrdinalIgnoreCase) { ["all"] = "true" }
                            : extraOpts),
                    _ => null,
                };

            case "shaders":
                if (rest.Count < 1) return null;
                return (rest[0].ToLowerInvariant(), rest.Count) switch
                {
                    ("list", 1) => new(v, "shaders-list"),
                    ("select", 1) when extraOpts.Count > 0 => new(v, "shaders-select", Options: extraOpts),
                    ("deploy", 2) => new(v, "shaders-deploy", rest[1], store),
                    _ => null,
                };

            case "display-mode":
                if (rest.Count < 1) return null;
                return (rest[0].ToLowerInvariant(), rest.Count) switch
                {
                    ("list", 1) => new(v, "display-mode-list"),
                    ("set", 2) => new(v, "display-mode-set", Value: rest[1]),
                    ("set", 3) => new(v, "display-mode-set", Game: rest[2], Store: store, Value: rest[1]),
                    _ => null,
                };

            case "driver":
                if (rest.Count != 1) return null;
                return rest[0].ToLowerInvariant() switch
                {
                    "status" => new(v, "driver-status"),
                    "check" => new(v, "driver-check"),
                    _ => null,
                };

            case "driver-settings":
                return rest.Count == 1
                    ? new(v, "driver-settings", rest[0], store, Options: extraOpts.Count > 0 ? extraOpts : null)
                    : null;

            case "settings":
                if (rest.Count == 0) return new(v, "settings-get");
                if (rest.Count == 1 && rest[0].Equals("set", StringComparison.OrdinalIgnoreCase) && extraOpts.Count > 0)
                    return new(v, "settings-set", Options: extraOpts);
                return null;

            case "game":
                if (rest.Count == 3 && rest[0].Equals("add", StringComparison.OrdinalIgnoreCase))
                    return new(v, "game-add", rest[1], store, Value: rest[2]);
                if (rest.Count != 2) return null;
                var gameSub = rest[0].ToLowerInvariant();
                return gameSub switch
                {
                    "hide" => new(v, "game-hide", rest[1], store),
                    "unhide" => new(v, "game-unhide", rest[1], store),
                    "pin" => new(v, "game-pin", rest[1], store),
                    "unpin" => new(v, "game-unpin", rest[1], store),
                    "launch-args" => new(v, "game-launch-args", rest[1], store, Value: setValue,
                        Options: flagClear ? new Dictionary<string, string> { ["clear"] = "true" } : null),
                    _ => null,
                };

            default:
                return null;
        }
    }

    private static PipeCommand Invalid(string error) => new(null, TimeSpan.Zero, error);
}
