// PipeCommand.Tools.cs -- the command line of Tune, display modes / layouts, monitors, Gyro4All, RHI updates, caches,
// ZeroHook and Ultra+ Manager.

using RenoDXCommander.Services;

namespace RHI.Cli;

public partial record PipeCommand
{
    private static readonly string[] ToolCommands =
    {
        "tune", "untune", "display-layout", "monitor", "anti-deadzone", "gyro4all", "app-update", "cache", "zerohook", "ultraplus-manager", "starlit-observatory", "capture",
    };

    /// <summary>Requests that can download, install or wait for Windows' permission prompt.</summary>
    private static bool IsLongToolRequest(string command) => command is
        "anti-deadzone" or
        "gyro4all" or "shaders-remove" or "app-update" or "cache-clear" or "zerohook" or "ultraplus-manager" or "starlit-observatory" or "capture"
        or "display-mode-edit" or "display-mode-custom";

    /// <summary>The request for one of <see cref="ToolCommands"/>, or for display-mode's editing commands; null = wrong arguments.</summary>
    private static ControlRequest? ParseToolRequest(string command, List<string> rest, string? store, List<string> setValues, Dictionary<string, string> extraOpts)
    {
        int v = ControlPipe.ProtocolVersion;
        var options = new Dictionary<string, string>(extraOpts, StringComparer.OrdinalIgnoreCase);
        if (setValues.Count > 0) options["set"] = string.Join("\n", setValues);
        var sub = rest.FirstOrDefault()?.ToLowerInvariant() ?? "";

        ControlRequest Make(string pipeCommand, string? value = null, string? game = null, params (string Key, string Value)[] more)
        {
            foreach (var (key, text) in more) options[key] = text;
            return new(v, pipeCommand, game, store, Value: value, Options: options.Count > 0 ? options : null);
        }

        switch (command)
        {
            case "tune":
                return (sub, rest.Count) switch
                {
                    ("list" or "options", 1) => Make($"tune-{sub}"),
                    ("game", 2) => Make("tune", game: rest[1]),
                    ("preset", 3) when IsOneOf(rest[1], "add", "edit", "hide", "show", "reset", "delete")
                        => Make("tune-preset", rest[1].ToLowerInvariant(), null, ("preset", rest[2])),
                    ("preset", 4) when IsOneOf(rest[1], "rename") => Make("tune-preset", "rename", null, ("preset", rest[2]), ("new-name", rest[3])),
                    ("preset", 4) when IsOneOf(rest[1], "move") => Make("tune-preset", "move", null, ("preset", rest[2]), ("direction", rest[3])),
                    _ => null,
                };

            case "untune":
                return rest.Count == 1 ? Make("untune", game: rest[0]) : null;

            case "display-mode":
                return (sub, rest.Count) switch
                {
                    ("options", 1) => Make("display-mode-options"),
                    ("enable" or "disable", 1) => Make("display-mode-edit", sub),
                    ("add" or "edit" or "delete", 2) => Make("display-mode-edit", sub, null, ("mode", rest[1])),
                    ("rename", 3) => Make("display-mode-edit", sub, null, ("mode", rest[1]), ("new-name", rest[2])),
                    ("move", 3) => Make("display-mode-edit", sub, null, ("mode", rest[1]), ("direction", rest[2])),
                    ("custom", 2) => Make("display-mode-custom", game: rest[1]),
                    _ => null,
                };

            case "display-layout":
                return (sub, rest.Count) switch
                {
                    ("" or "list", <= 1) => Make("display-layout", "list"),
                    ("save" or "delete", 2) => Make("display-layout", sub, null, ("name", rest[1])),
                    ("rename", 3) => Make("display-layout", sub, null, ("name", rest[1]), ("new-name", rest[2])),
                    ("default", 2) => Make("display-layout", sub, null, ("layout", rest[1])),
                    ("game", 2) => Make("display-layout", sub, rest[1]),
                    ("game", 3) => Make("display-layout", sub, rest[1], ("layout", rest[2])),
                    _ => null,
                };

            case "monitor":
                return (sub, rest.Count) switch
                {
                    ("" or "list", <= 1) => Make("monitors"),
                    ("color-profile" or "gamma", 2) => Make("monitors", null, null, ("monitor", rest[1])),
                    ("color-profile", 3) => Make("monitors", null, null, ("monitor", rest[1]), ("color-profile", rest[2])),
                    _ => null,
                };

            case "anti-deadzone":
                return rest.Count == 2 && IsOneOf(sub, "status", "install", "set", "reset", "uninstall") ? Make(command, sub, rest[1]) : null;
            case "gyro4all":
                return rest.Count == 2 && IsOneOf(sub, "status", "install", "adopt", "uninstall", "fix-runtimes") ? Make("gyro4all", sub, rest[1]) : null;

            case "app-update":
                return rest.Count <= 1 && IsOneOf(sub, "", "check", "install", "stable") ? Make("app-update", sub.Length == 0 ? "check" : sub) : null;

            case "cache":
                return rest.Count == 2 && sub == "clear" ? Make("cache-clear", rest[1]) : null;

            case "zerohook":
                return rest.Count <= 1 && IsOneOf(sub, "", "status", "open", "update", "remove") ? Make("zerohook", sub.Length == 0 ? "status" : sub) : null;

            case "ultraplus-manager":
                return rest.Count <= 1 && IsOneOf(sub, "", "status", "open", "install") ? Make("ultraplus-manager", sub.Length == 0 ? "status" : sub) : null;

            case "starlit-observatory":
                return rest.Count <= 1 && IsOneOf(sub, "", "status", "open", "update", "remove") ? Make("starlit-observatory", sub.Length == 0 ? "status" : sub) : null;

            case "capture":
                return rest.Count <= 1 && IsOneOf(sub, "", "status", "capabilities", "record-start", "record-stop", "replay-start", "replay-stop", "replay-save")
                    ? Make("capture", sub.Length == 0 ? "status" : sub) : null;

            default: return null;
        }
    }

    private static bool IsOneOf(string word, params string[] words) => words.Contains(word, StringComparer.OrdinalIgnoreCase);
}
