// McpServer.Tools.cs -- MCP tools for Tune presets, display modes / layouts, monitors, Gyro4All, RHI's own updates,
// caches, ZeroHook and Ultra+ Manager. Each is one pipe request, like the CLI commands.

using System.Text.Json.Nodes;
using RenoDXCommander.Services;

namespace RHI.Cli;

public static partial class McpServer
{
    /// <summary>The request for one of <see cref="ExtraTools"/>; null when <paramref name="tool"/> isn't one of them.</summary>
    private static (ControlRequest? Request, TimeSpan Timeout, string? Error)? BuildToolsRequest(string tool, JsonObject args)
    {
        string? Text(string key) => args[key]?.ToString() is { Length: > 0 } s ? s : null;

        Dictionary<string, string>? Options(params string[] keys)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var key in keys)
            {
                var value = args[key] switch
                {
                    JsonObject values => string.Join("\n", values.Select(p => $"{p.Key}={Scalar(p.Value)}")),
                    JsonArray list => string.Join(key == "set" ? "\n" : ";", list.Select(n => n?.ToString())),
                    _ => Text(key),
                };
                if (!string.IsNullOrEmpty(value)) result[key] = value;
            }
            return result.Count > 0 ? result : null;
        }

        (ControlRequest?, TimeSpan, string?) Send(string command, TimeSpan timeout, string? value = null, params string[] options)
            => (new(ControlPipe.ProtocolVersion, command, Text("game"), Text("store"), Value: value, Options: Options(options)), timeout, null);
        (ControlRequest?, TimeSpan, string?) Wrong(string error) => (null, QuickTimeout, error);

        var action = Text("action")?.ToLowerInvariant();
        switch (tool)
        {
            case "rhi_tune_presets":
                return (action ?? "list") switch
                {
                    "list" => Send("tune-list", QuickTimeout),
                    "options" => Send("tune-options", QuickTimeout),
                    "add" or "edit" or "rename" or "move" or "hide" or "show" or "reset" or "delete" => Text("preset") == null
                        ? Wrong("Missing required argument 'preset'.")
                        : Send("tune-preset", QuickTimeout, action, "preset", "new-name", "copy-from", "direction", "set", "unset", "force"),
                    _ => Wrong("Invalid 'action'. Use: list, options, add, edit, rename, move, hide, show, reset, delete."),
                };

            case "rhi_tune_game":
                if (Text("game") == null) return Wrong("Missing required argument 'game'.");
                return (action ?? "tune") switch
                {
                    "tune" => Send("tune", LibraryTimeout, null, "preset", "update", "dry-run", "force"),
                    "untune" => Send("untune", LibraryTimeout, null, "dry-run"),
                    _ => Wrong("Invalid 'action'. Use: tune, untune."),
                };

            case "rhi_display_mode_edit":
                return action switch
                {
                    "options" => Send("display-mode-options", QuickTimeout),
                    "enable" or "disable" => Send("display-mode-edit", InstallTimeout, action),
                    "add" or "edit" or "rename" or "move" or "delete" => Text("mode") == null
                        ? Wrong("Missing required argument 'mode'.")
                        : Send("display-mode-edit", InstallTimeout, action, "mode", "new-name", "direction", "set", "unset", "force"),
                    "custom" => Text("game") == null
                        ? Wrong("Missing required argument 'game'.")
                        : Send("display-mode-custom", InstallTimeout, null, "set", "unset", "delete", "force"),
                    _ => Wrong("Invalid 'action'. Use: options, enable, disable, add, edit, rename, move, delete, custom."),
                };

            case "rhi_display_layout":
            {
                action ??= "list";
                var needs = action switch { "list" => "", "save" or "rename" or "delete" => "name", "default" => "layout", "game" => "game", _ => null };
                if (needs == null) return Wrong("Invalid 'action'. Use: list, save, rename, delete, default, game.");
                if (needs.Length > 0 && Text(needs) == null) return Wrong($"Missing required argument '{needs}'.");
                return Send("display-layout", QuickTimeout, action, "name", "new-name", "layout", "force");
            }

            case "rhi_monitors":
                return Send("monitors", QuickTimeout, null, "monitor", "color-profile", "sdr-gamma", "gamma", "black-floor", "pause-for-hdr", "restore-on-exit",
                    "eotf-boost", "boost-strength", "boost-peak", "boost-roll-off", "paper-white", "follow-windows");

            case "rhi_anti_deadzone":
                return Text("game") == null ? Wrong("Missing required argument 'game'.") : Send("anti-deadzone", InstallTimeout, action ?? "status",
                    "dll-name", "enabled", "shape", "left", "left-buffer", "right", "right-buffer");
            case "rhi_gyro4all":
                return Text("game") == null ? Wrong("Missing required argument 'game'.") : Send("gyro4all", InstallTimeout, action ?? "status", "dll-name", "force");

            case "rhi_shaders_remove":
                return Text("game") == null ? Wrong("Missing required argument 'game'.") : Send("shaders-remove", InstallTimeout);

            case "rhi_app_update":
                return Send("app-update", InstallTimeout, action ?? "check", "force");

            case "rhi_cache_clear":
                return Text("cache") is { } cache ? Send("cache-clear", InstallTimeout, cache, "force") : Wrong("Missing required argument 'cache'.");

            case "rhi_zerohook":
                return Send("zerohook", InstallTimeout, action ?? "status", "force");

            case "rhi_ultraplus_manager":
                return Send("ultraplus-manager", InstallTimeout, action ?? "status", "force");

            case "rhi_starlit_observatory":
                return Send("starlit-observatory", InstallTimeout, action ?? "status", "force");

            case "rhi_capture":
                return Send("capture", QuickTimeout, action ?? "status");

            default: return null;
        }
    }

    private static IEnumerable<JsonObject> ExtraTools()
    {
        var presets = Schema(
            ("action", "string", "list (default), options (every setting and its values), add, edit, rename, move, hide, show, reset (RHI Tuned only) or delete", false),
            ("preset", "string", "Preset name; needed by every action that changes one", false),
            ("new-name", "string", "rename: the new name", false),
            ("copy-from", "string", "add: preset to start from (default RHI Tuned), or 'empty'", false),
            ("direction", "string", "move: 'up' or 'down'", false),
            ("force", "boolean", "Confirm delete or reset", false));
        AddSetProperties(presets, "Settings to change, e.g. {\"ReShade\": \"on\", \"HdrMod\": \"RenoDX\", \"DlssSr\": \"Newest\"}", "Settings the preset should leave alone");
        yield return Tool("rhi_tune_presets", "List, create and edit Tune presets: one-click game setups (components, DLSS files, NVIDIA settings, Extras).", presets);

        yield return Tool("rhi_tune_game", "Tune a game with a preset in one step, or untune it (undo exactly what Tune changed). Use dry-run first to see the plan.", Schema(
            ("game", "string", "Game name", true),
            ("store", "string", "Optional store", false),
            ("action", "string", "tune (default) or untune", false),
            ("preset", "string", "Preset name; optional when only one is shown", false),
            ("update", "boolean", "tune: bring an already tuned game up to date with its preset (after editing the preset)", false),
            ("dry-run", "boolean", "Only list what would change", false),
            ("force", "boolean", "Go ahead past the installs' confirmations", false)));

        var mode = Schema(
            ("action", "string", "options (every setting and its values), enable, disable, add, edit, rename, move, delete, or custom (a game's own Custom mode)", true),
            ("mode", "string", "Display mode name", false),
            ("new-name", "string", "rename: the new name", false),
            ("direction", "string", "move: 'up' or 'down'", false),
            ("game", "string", "custom: game name. Without set, unset or delete it only reads the Custom mode", false),
            ("store", "string", "Optional store", false),
            ("delete", "boolean", "custom: delete the game's Custom mode", false),
            ("force", "boolean", "Confirm deleting", false));
        AddSetProperties(mode, "Settings the mode changes, e.g. {\"Hdr\": \"On\", \"DriverFpsCap\": \"117\"}; names from action options (NexusPeakNits: 0 for Auto, or 400-4000 nits)", "Settings the mode should leave alone");
        yield return Tool("rhi_display_mode_edit", "Create, edit, rename, move or delete Display Modes, turn the feature on or off, or edit one game's Custom mode. Switch games with rhi_display_mode_set.", mode);

        yield return Tool("rhi_display_layout", "Which displays are on while a game runs: list, set RHI's default, set it for one game, or save the current Windows layout under a name.", Schema(
            ("action", "string", "list (default), save, rename, delete, default or game", false),
            ("name", "string", "save / rename / delete: the saved layout's name", false),
            ("new-name", "string", "rename: the new name", false),
            ("layout", "string", "default / game: 'off', 'extend', 'duplicate', 'only <monitor>', 'main <monitor>' (every display on, that one the main display) or a saved layout's name; for a game also 'settings' (follow RHI's default)", false),
            ("game", "string", "game: game name. Without layout it only reads", false),
            ("store", "string", "Optional store", false),
            ("force", "boolean", "Confirm deleting a saved layout", false)));

        yield return Tool("rhi_monitors", "List HDR state, colour profiles, SDR paper white, SDR gamma and static desktop EOTF boost. Change profiles separately from calibration. Both effects affect the entire HDR display. Disable both to restore calibration.", Schema(
            ("monitor", "string", "Monitor name or its display ('DISPLAY1'); leave out to list every monitor", false),
            ("color-profile", "string", "Profile file name from the monitor's colorProfiles", false),
            ("paper-white", "integer", "Set SDR paper white in whole nits (80 to 480). This selects manual brightness without requiring an ICC profile.", false),
            ("follow-windows", "boolean", "Follow Windows SDR brightness. False uses the saved manual target. Omit paper-white when true.", false),
            ("sdr-gamma", "boolean", "Enable experimental SDR gamma correction", false),
            ("gamma", "number", "Target gamma of 2.2 or 2.4", false),
            ("black-floor", "number", "Black floor in nits from 0 to 1", false),
            ("pause-for-hdr", "boolean", "Pause SDR gamma for detected foreground HDR games", false),
            ("restore-on-exit", "boolean", "Restore calibration on exit. This is automatic when desktop EOTF boost is enabled.", false),
            ("eotf-boost", "boolean", "Enable experimental static desktop boost. It pauses for detected foreground games and stops on exit.", false),
            ("boost-strength", "integer", "Boost strength from 0 to 100 percent", false),
            ("boost-peak", "integer", "Peak brightness in nits from 80 to 10000, or 0 for the profile peak", false),
            ("boost-roll-off", "boolean", "Gradually reduce boost near peak brightness", false)));

        yield return Tool("rhi_anti_deadzone", "Offline games only. Manage RHI's stick adjustment proxy. Set and reset work live.", Schema(
            ("game", "string", "Game name", true),
            ("store", "string", "Optional store", false),
            ("action", "string", "status (default), install, set, reset, uninstall", false),
            ("dll-name", "string", "Install only: xinput1_4.dll, xinput1_3.dll, xinput9_1_0.dll, dinput8.dll (DirectInput) or version.dll (WGI / native DualSense & DS4)", false),
            ("enabled", "boolean", "Enable processing", false),
            ("shape", "string", "circle, square or cross", false),
            ("left", "number", "Left anti-deadzone percent (0-100)", false),
            ("left-buffer", "number", "Left buffer percent (0-100)", false),
            ("right", "number", "Right anti-deadzone percent (0-100)", false),
            ("right-buffer", "number", "Right buffer percent (0-100)", false)));

        yield return Tool("rhi_gyro4all", "Gyro4All (native gyro aiming for offline single-player games): status with its compatibility list entry, install or update, adopt a copy installed by hand, uninstall, or fix old Visual C++ files that turn gyro off.", Schema(
            ("game", "string", "Game name", true),
            ("store", "string", "Optional store", false),
            ("action", "string", "status (default), install, adopt, uninstall or fix-runtimes", false),
            ("dll-name", "string", "install: 'winmm.dll' (default), 'version.dll' or 'gyro4all.asi' (needs an ASI loader); moves an installed copy", false),
            ("force", "boolean", "Skip the VAC confirmation, or reinstall a current copy", false)));

        yield return Tool("rhi_shaders_remove", "Remove RHI's ReShade shader packs from a game and set its Shaders to Off. The user's own reshade-shaders folder is kept.", Schema(
            ("game", "string", "Game name", true),
            ("store", "string", "Optional store", false)));

        yield return Tool("rhi_app_update", "Check for a new RHI version, install it, or go from a beta back to the stable version. Installing closes and reopens RHI.", Schema(
            ("action", "string", "check (default), install or stable", false),
            ("force", "boolean", "Confirm that RHI may close and reopen", false)));

        yield return Tool("rhi_cache_clear", "Delete RHI's downloaded staging files, or NVIDIA's shader caches.", Schema(
            ("cache", "string", "staging or nvidia-shaders", true),
            ("force", "boolean", "Confirm deleting", false)));

        yield return Tool("rhi_zerohook", "ZeroHook (stops overlays and background apps from hooking into games): status, download and open it, update it, or remove the copy RHI downloaded.", Schema(
            ("action", "string", "status (default), open, update or remove", false),
            ("force", "boolean", "Confirm opening it for the first time, or removing it", false)));

        yield return Tool("rhi_ultraplus_manager", "Ultra+ Manager (the Ultra+ team's app for Ultra+ mods): status, open it, or download it and start its installer.", Schema(
            ("action", "string", "status (default), open or install", false),
            ("force", "boolean", "Confirm the install", false)));

        yield return Tool("rhi_starlit_observatory", "Starlit Observatory (PC monitor for drive writes, per-app VRAM, drive health and desktop widget): status, download and open it, update it, or remove the copy RHI downloaded.", Schema(
            ("action", "string", "status (default), open, update or remove", false),
            ("force", "boolean", "Confirm opening it for the first time, or removing it", false)));

        yield return Tool("rhi_capture", "Built-in zero-copy gameplay recorder and Instant Replay (RHI.Capture): check status/GPU capabilities, start or stop recording, arm or disarm Instant Replay, or save a replay clip. Start reports requested and actual capture targets when available. Stop and replay-save also report session timing and sampled GPU load.", Schema(
            ("action", "string", "status (default), capabilities, record-start, record-stop, replay-start, replay-stop or replay-save", false)));
    }

    private static void AddSetProperties(JsonObject schema, string setHelp, string unsetHelp)
    {
        ((JsonObject)schema["properties"]!)["set"] = new JsonObject
        {
            ["type"] = "object",
            ["additionalProperties"] = new JsonObject { ["type"] = "string" },
            ["description"] = setHelp,
        };
        AddListProperty(schema, "unset", unsetHelp);
    }
}
