// ConsoleCommandParser.cs -- parses interactive RHI.Cli-style command lines entered in the
// in-app Console drawer into ControlRequest objects (executed directly in-process by MainWindow.Control.cs).
// Pure logic, zero UI dependencies, unit-tested.

using System.Text;

namespace RenoDXCommander.Services;

public enum ConsoleBuiltIn { None, Help, Clear, Replace }

public readonly record struct ConsoleParseResult(
    ConsoleBuiltIn BuiltIn,
    ControlRequest? Request,
    string? Error,
    string? ReplaceFrom = null,
    string? ReplaceTo = null);

public static class ConsoleCommandParser
{
    public const string HelpText =
        "Built-in commands:\n" +
        "  help                                Show this command list\n" +
        "  clear                               Clear the console output\n" +
        "\n" +
        "RHI CLI commands (run directly in-process):\n" +
        "  ping                                Check RHI status & game count\n" +
        "  list                                List all detected games and installed mods\n" +
        "  status \"<game>\"                     Full component status for a game\n" +
        "  install <component> \"<game>\"        Install a component (reshade, renodx, luma, optiscaler, ...)\n" +
        "  uninstall <component> \"<game>\"      Uninstall a component\n" +
        "  bulk-install <component> --all      Install a component across all eligible games\n" +
        "  bulk-uninstall <component> --all    Uninstall a component from every game that has it\n" +
        "  replace <from> <to>                 Uninstall <from> on every game that has it, then install <to> on those games\n" +
        "  update <component> \"<game>\"         Update a component\n" +
        "  check-updates                       Check for mod & component updates\n" +
        "  refresh                             Rescan game libraries\n" +
        "  driver-status [--refresh]           Installed vs. latest NVIDIA driver\n" +
        "  driver-settings \"<game>\" [opts]     Read or set NVIDIA driver settings (--fps, --vsync, --present-method, ...)\n" +
        "  dlss status \"<game>\"                DLSS / Streamline status for a game\n" +
        "  dlss quick-apply \"<game>\"           Quick-apply global DLSS defaults\n" +
        "  dlss versions                       List cached/available DLSS versions\n" +
        "  settings get                        Show current global settings\n" +
        "  settings set --<key> <value>        Change global settings\n" +
        "  tune presets                        List Tune presets\n" +
        "  shaders list                        List ReShade shader packs\n" +
        "  display-mode list                   List Display Modes\n" +
        "  describe                            Show all supported control commands & components";

    /// <summary>Splits a command line into tokens, respecting double and single quotes.</summary>
    public static List<string> Tokenize(string input)
    {
        var tokens = new List<string>();
        if (string.IsNullOrWhiteSpace(input)) return tokens;

        var current = new StringBuilder();
        char quote = '\0';
        bool hasToken = false;

        for (int i = 0; i < input.Length; i++)
        {
            char c = input[i];
            if (quote != '\0')
            {
                if (c == quote)
                    quote = '\0';
                else if (c == '\\' && i + 1 < input.Length && (input[i + 1] == quote || input[i + 1] == '\\'))
                    current.Append(input[++i]);
                else
                    current.Append(c);
                continue;
            }

            if (char.IsWhiteSpace(c))
            {
                if (hasToken)
                {
                    tokens.Add(current.ToString());
                    current.Clear();
                    hasToken = false;
                }
                continue;
            }

            if (c is '"' or '\'')
            {
                quote = c;
                hasToken = true;
                continue;
            }

            current.Append(c);
            hasToken = true;
        }

        if (hasToken)
            tokens.Add(current.ToString());

        return tokens;
    }

    public static ConsoleParseResult Parse(string rawLine)
    {
        var tokens = Tokenize(rawLine);
        if (tokens.Count == 0)
            return new(ConsoleBuiltIn.None, null, null);

        // Allow optional leading "rhi" / "rhi.cli" prefix if a user pastes a full CLI command
        if (tokens[0].Equals("rhi", StringComparison.OrdinalIgnoreCase)
            || tokens[0].Equals("rhi.cli", StringComparison.OrdinalIgnoreCase)
            || tokens[0].Equals("rhi.cli.exe", StringComparison.OrdinalIgnoreCase))
        {
            tokens.RemoveAt(0);
            if (tokens.Count == 0)
                return new(ConsoleBuiltIn.Help, null, null);
        }

        var cmd = tokens[0].ToLowerInvariant();
        if (cmd is "help" or "?" or "-h" or "--help")
            return new(ConsoleBuiltIn.Help, null, null);
        if (cmd is "clear" or "cls")
            return new(ConsoleBuiltIn.Clear, null, null);

        // Separate positional arguments from --key [value] options
        var pos = new List<string>();
        var opts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 1; i < tokens.Count; i++)
        {
            var t = tokens[i];
            if (t.StartsWith("--", StringComparison.Ordinal) && t.Length > 2)
            {
                var key = t[2..];
                int eq = key.IndexOf('=');
                if (eq > 0)
                {
                    opts[key[..eq]] = key[(eq + 1)..];
                }
                else if (i + 1 < tokens.Count && !tokens[i + 1].StartsWith("--", StringComparison.Ordinal))
                {
                    opts[key] = tokens[++i];
                }
                else
                {
                    opts[key] = "true";
                }
            }
            else
            {
                pos.Add(t);
            }
        }

        string? store = opts.TryGetValue("store", out var st) ? st : null;
        if (store != null) opts.Remove("store");
        Dictionary<string, string>? optDict = opts.Count > 0 ? opts : null;
        const int v = ControlPipe.ProtocolVersion;

        // Multi-word subcommands matching RHI.Cli syntax
        if (cmd == "settings" && pos.Count >= 1)
        {
            var sub = pos[0].ToLowerInvariant();
            if (sub == "get") return new(ConsoleBuiltIn.None, new ControlRequest(v, "settings-get"), null);
            if (sub == "set") return new(ConsoleBuiltIn.None, new ControlRequest(v, "settings-set", Options: optDict), null);
        }

        if (cmd == "dlss" && pos.Count >= 1)
        {
            var sub = pos[0].ToLowerInvariant();
            if (sub == "versions") return new(ConsoleBuiltIn.None, new ControlRequest(v, "dlss-versions"), null);
            if (sub is "status" or "quick-apply" or "restore" or "swap" or "preset")
            {
                if (pos.Count < 2) return new(ConsoleBuiltIn.None, null, $"Usage: dlss {sub} \"<game>\"");
                return new(ConsoleBuiltIn.None, new ControlRequest(v, $"dlss-{sub}", pos[1], store, Options: optDict), null);
            }
        }

        if (cmd == "shaders" && pos.Count >= 1)
        {
            var sub = pos[0].ToLowerInvariant();
            if (sub == "list") return new(ConsoleBuiltIn.None, new ControlRequest(v, "shaders-list"), null);
            if (sub == "deploy" && pos.Count >= 2)
                return new(ConsoleBuiltIn.None, new ControlRequest(v, "shaders-deploy", pos[1], store), null);
            if (sub == "select")
                return new(ConsoleBuiltIn.None, new ControlRequest(v, "shaders-select", Options: optDict), null);
        }

        if (cmd == "tune" && pos.Count >= 1)
        {
            var sub = pos[0].ToLowerInvariant();
            if (sub == "presets") return new(ConsoleBuiltIn.None, new ControlRequest(v, "tune-presets"), null);
            if (sub == "game" && pos.Count >= 2)
                return new(ConsoleBuiltIn.None, new ControlRequest(v, "tune-game", pos[1], store, Options: optDict), null);
        }

        if (cmd == "display-mode" && pos.Count >= 1)
        {
            var sub = pos[0].ToLowerInvariant();
            if (sub == "list") return new(ConsoleBuiltIn.None, new ControlRequest(v, "display-mode-list"), null);
            if (sub == "set" && pos.Count >= 2)
            {
                var dmOpts = opts.Count > 0 ? new Dictionary<string, string>(opts, StringComparer.OrdinalIgnoreCase) : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                dmOpts["mode"] = pos[1];
                return new(ConsoleBuiltIn.None, new ControlRequest(v, "display-mode-set", pos.Count >= 3 ? pos[2] : null, store, Options: dmOpts), null);
            }
        }

        if (cmd == "game" && pos.Count >= 2)
        {
            var sub = pos[0].ToLowerInvariant();
            if (sub is "info" or "launch" or "suspend" or "resume" or "size" or "times" or "report" or "notes")
                return new(ConsoleBuiltIn.None, new ControlRequest(v, $"game-{sub}", pos[1], store, Options: optDict), null);
        }

        // Bulk / replace commands
        if (cmd is "bulk-install" or "bulk-uninstall")
        {
            if (pos.Count < 1) return new(ConsoleBuiltIn.None, null, $"Usage: {cmd} <component> --all | --games \"Game A;Game B\"");
            return new(ConsoleBuiltIn.None, new ControlRequest(v, cmd, Component: pos[0], Options: optDict), null);
        }

        if (cmd == "replace")
        {
            if (pos.Count < 2) return new(ConsoleBuiltIn.None, null, "Usage: replace <from-component> <to-component> (e.g. replace relimiter display-commander)");
            return new(ConsoleBuiltIn.Replace, null, null, ReplaceFrom: pos[0], ReplaceTo: pos[1]);
        }

        // Standard single-word commands
        if (cmd is "install" or "uninstall" or "update")
        {
            // Allow "install <comp> --all" / "uninstall <comp> --all" as shorthand for bulk-install / bulk-uninstall
            if (cmd is "install" or "uninstall" && pos.Count == 1
                && (opts.ContainsKey("all") || opts.ContainsKey("games")))
                return new(ConsoleBuiltIn.None, new ControlRequest(v, $"bulk-{cmd}", Component: pos[0], Options: optDict), null);
            if (pos.Count < 2) return new(ConsoleBuiltIn.None, null, $"Usage: {cmd} <component> \"<game>\"");
            return new(ConsoleBuiltIn.None, new ControlRequest(v, cmd, pos[1], store, pos[0], Options: optDict), null);
        }

        if (cmd is "status" or "driver-settings" or "reshade-settings" or "optiscaler-settings" or "addons")
        {
            if (pos.Count < 1) return new(ConsoleBuiltIn.None, null, $"Usage: {cmd} \"<game>\"");
            return new(ConsoleBuiltIn.None, new ControlRequest(v, cmd, pos[0], store, Options: optDict), null);
        }

        if (cmd is "ping" or "describe" or "list" or "refresh" or "check-updates" or "driver-status" or "driver-check" or "settings-get" or "settings-set")
            return new(ConsoleBuiltIn.None, new ControlRequest(v, cmd, pos.Count > 0 ? pos[0] : null, store, Options: optDict), null);

        // Fallback: pass directly as ControlRequest so any control pipe command works
        return new(ConsoleBuiltIn.None, new ControlRequest(v, cmd, pos.Count > 0 ? pos[0] : null, store, pos.Count > 1 ? pos[1] : null, Options: optDict), null);
    }
}
