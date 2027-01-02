using RenoDXCommander.Services;

namespace RHI.Cli;

/// <summary>
/// Turns the command line into one pipe request:
/// <c>status "Game"</c>, <c>install reshade "Game" --store GOG</c>, <c>dlss preset "Game" --sr K</c>, etc.
/// </summary>
public partial record PipeCommand(ControlRequest? Request, TimeSpan Timeout, string? Error, bool AutoStart = false)
{
    private static readonly string[] Commands =
    {
        "ping", "list", "status", "install", "uninstall", "bulk-install", "bulk-uninstall",
        "launch", "check-updates", "update",
        "dlss", "shaders", "display-mode",
        "report", "driver", "driver-settings", "game", "settings",
        "refresh", "recommended", "custom-dll", "reshade-settings", "reshade-write-all", "optiscaler-settings", "addons", "component-config",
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
        var setValues = new List<string>(); // component-config takes several --set
        var extraOpts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        bool duplicateOption = false;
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
                    setValues.Add(args[++i]);
                    break;
                case "--sr" or "--rr" or "--fg" or "--nr" or "--streamline" or "--sr-scale" or "--rr-scale"
                    or "--sr-preset" or "--rr-preset" or "--fg-preset"
                    or "--add" or "--remove" or "--fps" or "--vsync" or "--low-latency" or "--power" or "--smooth-motion" or "--fg-mode" or "--bg-fps"
                    or "--games"
                    or "--method" or "--addon-version" or "--nr-dll-version" or "--graphics-route"
                    or "--language" or "--beta" or "--driver-branch"
                    or "--default-dlss-sr" or "--default-dlss-rr" or "--default-dlss-fg"
                    or "--default-sr-preset" or "--default-rr-preset" or "--default-fg-preset"
                    or "--default-sr-scale" or "--default-rr-scale" or "--global-bg-fps" or "--reshade-banner" or "--check-dxvk" or "--check-luma" or "--luma-repo"
                    or "--ad-shape" or "--ad-left" or "--ad-left-buffer" or "--ad-right" or "--ad-right-buffer"
                    or "--screenshot-provider" or "--pictures-folder" or "--capture-preset" or "--capture-method" or "--capture-audio-channels"
                    or "--sdr-gamma" or "--gamma" or "--black-floor" or "--pause-for-hdr" or "--restore-on-exit" or "--gamma-override"
                    or "--eotf-boost" or "--boost-strength" or "--boost-peak" or "--boost-roll-off"
                    or "--paper-white" or "--follow-windows"
                    or "--as" or "--exe" or "--api" or "--bitness" or "--exclude-updates" or "--include-updates"
                    or "--enabled" or "--shape" or "--left" or "--right" or "--left-buffer" or "--right-buffer"
                    or "--action" or "--route" or "--borderless" or "--variant" or "--pipeline"
                    or "--crcgi-cascades" or "--crcgi-probe-density"
                    or "--channel" or "--legacy-version" or "--custom-file" or "--dll-name" or "--shaders" or "--presets" or "--ini"
                    or "--release" or "--mode" or "--select" or "--filter"
                    or "--fg-count" or "--fg-max" or "--fg-target" or "--preset" or "--copy-from" or "--unset" or "--sr-version" or "--anr"
                    when i + 1 < args.Length:
                    duplicateOption |= extraOpts.ContainsKey(args[i][2..]);
                    extraOpts[args[i][2..]] = args[++i];
                    break;
                case "--force":
                    extraOpts["force"] = "true";
                    break;
                case "--reinstall" or "--restart" or "--full" or "--move-mods" or "--uninstall-components" or "--keep-folder" or "--ask-in-steam" or "--preset-shaders" or "--safe-mode"
                    or "--dry-run" or "--update" or "--reset" or "--delete":
                    extraOpts[args[i][2..]] = "true";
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
        if (!Commands.Contains(command) && !ToolCommands.Contains(command)) return Invalid($"Unknown command '{words[0]}'.");

        var rest = words.Skip(1).ToList();
        if (extraOpts.Keys.Any(k => k is "sdr-gamma" or "gamma" or "black-floor" or "pause-for-hdr" or "restore-on-exit"
            or "eotf-boost" or "boost-strength" or "boost-peak" or "boost-roll-off" or "paper-white" or "follow-windows")
            && (command != "monitor" || !string.Equals(rest.FirstOrDefault(), "gamma", StringComparison.OrdinalIgnoreCase)))
            return Invalid("Use monitor gamma <monitor> to configure SDR paper white, gamma correction or desktop EOTF boost.");
        if (extraOpts.ContainsKey("gamma-override")
            && (command != "game" || !string.Equals(rest.FirstOrDefault(), "overrides", StringComparison.OrdinalIgnoreCase)))
            return Invalid("Use game overrides <game> to set --gamma-override.");
        ControlRequest? request = ParseRequest(command, rest, store, flagAll, flagClear, setValues, extraOpts);
        if (request == null) return Invalid($"Wrong arguments for '{command}'. Quote a game name that has spaces.");
        if (extraOpts.ContainsKey("crcgi-cascades") || extraOpts.ContainsKey("crcgi-probe-density"))
        {
            if (request.Command != "reshade-settings" || duplicateOption
                || extraOpts.Keys.Any(k => k is not ("crcgi-cascades" or "crcgi-probe-density")))
                return Invalid("Use reshade-settings <game> with each CRCGI option once and separately from other changes.");
        }
        if (extraOpts.ContainsKey("capture-preset") && request.Command != "settings-set")
            return Invalid("Use settings set --capture-preset to change the recording preset.");
        if (request.Command == "game-graphics")
        {
            if (duplicateOption) return Invalid("Specify each graphics option only once.");
            if (GraphicsControlOptions.Parse(request, out _) is { } usage) return Invalid(usage);
        }
        else if (extraOpts.Keys.Any(k => k is "action" or "route" or "borderless" or "variant" or "pipeline"))
            return Invalid("Graphics options require game graphics.");

        bool bulk = request.Command is "bulk-install" or "bulk-uninstall" or "dlss-batch-deploy" or "refresh" or "reshade-write-all" or "tune" or "untune";
        bool longRunning = request.Command is "install" or "uninstall" or "update" or "check-updates"
                           or "dlss-quick-apply" or "dlss-swap" or "shaders-deploy" or "driver-check"
                           or "recommended-install" or "recommended-update" or "recommended-uninstall" or "custom-dll-install" or "custom-dll-uninstall" or "reshade-settings" or "optiscaler-settings" or "addons"
                           or "game-remove" or "game-uninstall" or "game-set-folder" or "game-reset-folder" or "game-overrides" or "game-graphics" or "game-size" or "game-info"
                           || (request.Command == "component-config" && (request.Options?.ContainsKey("sr-version") == true || request.Options?.ContainsKey("anr") == true))
                           || IsLongToolRequest(request.Command);
        var timeout = TimeSpan.FromSeconds(seconds ?? (bulk ? 1800 : longRunning ? 600 : (autoStart ? 90 : 30)));
        return new PipeCommand(request, timeout, null, autoStart);
    }

    private static ControlRequest? ParseRequest(
        string command,
        List<string> rest,
        string? store,
        bool flagAll,
        bool flagClear,
        List<string> setValues,
        Dictionary<string, string> extraOpts)
    {
        int v = ControlPipe.ProtocolVersion;
        var options = extraOpts.Count > 0 ? extraOpts : null;
        switch (command)
        {
            case "ping" or "list" or "check-updates":
                return rest.Count == 0 ? new(v, command) : null;

            case "launch":
                return rest.Count == 1 ? new(v, command, rest[0], store, Options: options) : null;

            case "status" or "report":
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
                    ("quick-apply", 2) => new(v, "dlss-quick-apply", rest[1], store, Options: extraOpts.Count > 0 ? extraOpts : null),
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
                    ("remove", 2) => new(v, "shaders-remove", rest[1], store),
                    _ => null,
                };

            case "display-mode":
                if (rest.Count < 1) return null;
                return (rest[0].ToLowerInvariant(), rest.Count) switch
                {
                    ("list", 1) => new(v, "display-mode-list"),
                    ("set", 2) => new(v, "display-mode-set", Value: rest[1]),
                    ("set", 3) => new(v, "display-mode-set", Game: rest[2], Store: store, Value: rest[1]),
                    _ => ParseToolRequest(command, rest, store, setValues, extraOpts),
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

            case "refresh":
                return rest.Count <= 1 ? new(v, "refresh", rest.FirstOrDefault(), store, Options: options) : null;

            case "reshade-write-all":
                return rest.Count == 0 ? new(v, command) : null;

            case "reshade-settings" or "optiscaler-settings" or "addons":
                return rest.Count == 1 ? new(v, command, rest[0], store, Options: options) : null;

            case "component-config":
                if (rest.Count != 2) return null;
                if (setValues.Count > 0) extraOpts["set"] = string.Join("\n", setValues);
                return new(v, command, rest[1], store, rest[0], Options: extraOpts.Count > 0 ? extraOpts : null);

            case "recommended":
                if (rest.Count < 2) return null;
                var modAction = rest[0].ToLowerInvariant();
                if (modAction == "list" && rest.Count == 2) return new(v, "recommended-list", rest[1], store);
                if (rest.Count != 3 || modAction is not ("install" or "update" or "uninstall")) return null;
                return new(v, "recommended-" + modAction, rest[2], store, rest[1], Options: options);

            case "custom-dll":
                if (rest.Count < 1) return null;
                return (rest[0].ToLowerInvariant(), rest.Count) switch
                {
                    ("list", 1) => new(v, "custom-dll-list"),
                    ("list", 2) => new(v, "custom-dll-list", rest[1], store),
                    ("install", 3) => new(v, "custom-dll-install", rest[2], store, rest[1], Options: options),
                    ("uninstall", 3) => new(v, "custom-dll-uninstall", rest[2], store, rest[1]),
                    _ => null,
                };

            case "settings":
                if (rest.Count == 0) return new(v, "settings-get");
                if (rest.Count == 1 && rest[0].Equals("set", StringComparison.OrdinalIgnoreCase) && extraOpts.Count > 0)
                    return new(v, "settings-set", Options: extraOpts);
                return null;

            case "game":
                if (rest.Count == 3 && rest[0].Equals("add", StringComparison.OrdinalIgnoreCase))
                    return new(v, "game-add", rest[1], store, Value: rest[2]);
                if (rest.Count == 3 && rest[0].Equals("set-folder", StringComparison.OrdinalIgnoreCase))
                    return new(v, "game-set-folder", rest[1], store, Value: rest[2], Options: options);
                if (rest.Count != 2) return null;
                var gameSub = rest[0].ToLowerInvariant();
                return gameSub switch
                {
                    "hide" => new(v, "game-hide", rest[1], store),
                    "unhide" => new(v, "game-unhide", rest[1], store),
                    "pin" => new(v, "game-pin", rest[1], store),
                    "unpin" => new(v, "game-unpin", rest[1], store),
                    "mods-back" => new(v, "game-mods-back", rest[1], store),
                    "suspend" => new(v, "game-suspend", rest[1], store),
                    "resume" => new(v, "game-resume", rest[1], store),
                    "launch-args" => new(v, "game-launch-args", rest[1], store, Value: setValues.LastOrDefault(),
                        Options: flagClear ? new Dictionary<string, string> { ["clear"] = "true" } : null),
                    "remove" => new(v, "game-remove", rest[1], store, Options: options),
                    "uninstall" => new(v, "game-uninstall", rest[1], store, Options: options),
                    "reset-folder" => new(v, "game-reset-folder", rest[1], store, Options: options),
                    "overrides" => new(v, "game-overrides", rest[1], store, Options: options),
                    "graphics" when !flagAll && !flagClear && setValues.Count == 0 => new(v, "game-graphics", rest[1], store, Options: options),
                    "size" => new(v, "game-size", rest[1], store),
                    "times" => new(v, "game-times", rest[1], store),
                    "notes" => new(v, "game-notes", rest[1], store, Value: setValues.LastOrDefault(),
                        Options: flagClear ? new Dictionary<string, string> { ["clear"] = "true" } : null),
                    "activity" or "changes" or "news" or "about" => new(v, "game-info", rest[1], store,
                        Options: new Dictionary<string, string> { ["what"] = gameSub }),
                    _ => null,
                };

            default:
                return ParseToolRequest(command, rest, store, setValues, extraOpts);
        }
    }

    private static PipeCommand Invalid(string error) => new(null, TimeSpan.Zero, error);
}
