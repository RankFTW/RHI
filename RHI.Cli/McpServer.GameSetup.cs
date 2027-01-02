// McpServer.GameSetup.cs -- MCP tools for setting a game up: custom DLLs, ReShade / OptiScaler settings, a component's
// settings file, add-ons, refresh, and changing or removing a game. Each is one pipe request, like the CLI commands.

using System.Text.Json.Nodes;
using RenoDXCommander.Services;

namespace RHI.Cli;

public static partial class McpServer
{
    private static readonly TimeSpan QuickTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan InstallTimeout = TimeSpan.FromSeconds(600);
    private static readonly TimeSpan LibraryTimeout = TimeSpan.FromSeconds(1800);

    /// <summary>The request for a game setup tool; null when <paramref name="tool"/> isn't one of them.</summary>
    private static (ControlRequest? Request, TimeSpan Timeout, string? Error)? BuildGameSetupRequest(string tool, JsonObject args)
    {
        // ToString, not GetValue: a client may send a number where the schema says string
        string? Text(string key) => args[key]?.ToString() is { Length: > 0 } s ? s : null;

        // Options under the same names the CLI uses; only the ones given are sent
        Dictionary<string, string>? Options(params string[] keys)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var key in keys)
                if (Text(key) is { } value) result[key] = value;
            return result.Count > 0 ? result : null;
        }

        // A list, sent as "a;b"
        void AddList(ref Dictionary<string, string>? options, string key)
        {
            var value = args[key] is JsonArray list ? string.Join(";", list.Select(n => n?.ToString())) : Text(key);
            if (!string.IsNullOrEmpty(value)) (options ??= new(StringComparer.OrdinalIgnoreCase))[key] = value;
        }

        ControlRequest Request(string command, Dictionary<string, string>? options = null, string? component = null, string? value = null)
            => new(ControlPipe.ProtocolVersion, command, Text("game"), Text("store"), component, value, options);

        string? Missing(params string[] keys)
            => keys.FirstOrDefault(k => Text(k) == null) is { } key ? $"Missing required argument '{key}'." : null;

        switch (tool)
        {
            case "rhi_refresh":
                return (Request("refresh", Options("full")), LibraryTimeout, null);

            case "rhi_edit_game":
            {
                var action = Text("action")?.ToLowerInvariant();
                if (action is not ("remove" or "uninstall" or "set-folder" or "reset-folder")) return (null, InstallTimeout, "Invalid 'action'. Use: remove, uninstall, set-folder, reset-folder.");
                if ((Missing("game") ?? (action == "set-folder" ? Missing("path") : null)) is { } error) return (null, InstallTimeout, error);
                return (Request($"game-{action}", Options("uninstall-components", "keep-folder", "ask-in-steam", "move-mods", "force"), value: action == "set-folder" ? Text("path") : null),
                        InstallTimeout, null);
            }

            case "rhi_game_size":
                return Missing("game") is { } e0 ? (null, InstallTimeout, e0) : (Request("game-size"), InstallTimeout, null);

            case "rhi_game_times":
                return Missing("game") is { } noGame ? (null, InstallTimeout, noGame) : (Request("game-times"), InstallTimeout, null);

            case "rhi_game_info":
            {
                if (Missing("game", "what") is { } error) return (null, InstallTimeout, error);
                if (Text("what")?.ToLowerInvariant() is not ("activity" or "changes" or "news" or "about")) return (null, InstallTimeout, "Invalid 'what'. Use: activity, changes, news, about.");
                return (Request("game-info", Options("what")), InstallTimeout, null);
            }

            case "rhi_game_notes":
                return Missing("game") is { } e5 ? (null, QuickTimeout, e5) : (Request("game-notes", Options("clear"), value: Text("text")), QuickTimeout, null);

            case "rhi_game_graphics":
            {
                foreach (var (key, value) in args)
                    if (key is not ("game" or "store" or "action" or "route" or "api" or "exe" or "borderless" or "variant" or "force" or "pipeline")
                        || value is not JsonValue item || (key == "force" ? !item.TryGetValue<bool>(out _) : !item.TryGetValue<string>(out _))
                        || string.IsNullOrWhiteSpace(Text(key)))
                        return (null, QuickTimeout, $"Invalid graphics argument '{key}'.");
                var request = Request("game-graphics", Options("action", "route", "api", "exe", "borderless", "variant", "force", "pipeline"));
                if (GraphicsControlOptions.Parse(request, out _) is { } error) return (null, QuickTimeout, error);
                return (request, InstallTimeout, null);
            }
            case "rhi_game_overrides":
                return Missing("game") is { } e1 ? (null, QuickTimeout, e1)
                    : (Request("game-overrides", Options("exe", "api", "bitness", "gamma-override", "exclude-updates", "include-updates", "force")), QuickTimeout, null);

            case "rhi_recommended_mods":
            {
                var action = Text("action")?.ToLowerInvariant();
                if (action is not ("list" or "install" or "update" or "uninstall"))
                    return (null, InstallTimeout, "Use list, install, update or uninstall.");
                if ((Missing("game") ?? (action == "list" ? null : Missing("id"))) is { } error)
                    return (null, InstallTimeout, error);
                return (Request("recommended-" + action, Options("force"), Text("id")), InstallTimeout, null);
            }

            case "rhi_custom_dlls":
                switch ((Text("action") ?? "list").ToLowerInvariant())
                {
                    case "list": return (Request("custom-dll-list"), QuickTimeout, null);
                    case "install":
                        return Missing("dll", "game") is { } e2 ? (null, InstallTimeout, e2)
                            : (Request("custom-dll-install", Options("as", "force"), Text("dll")), InstallTimeout, null);
                    case "uninstall":
                        return Missing("dll", "game") is { } e3 ? (null, InstallTimeout, e3)
                            : (Request("custom-dll-uninstall", null, Text("dll")), InstallTimeout, null);
                    default: return (null, QuickTimeout, "Invalid 'action'. Use: list, install, uninstall.");
                }

            case "rhi_reshade_settings":
            {
                if (Missing("game") is { } error) return (null, InstallTimeout, error);
                var options = Options("channel", "legacy-version", "custom-file", "dll-name", "shaders", "preset-shaders", "ini", "force",
                    "crcgi-cascades", "crcgi-probe-density");
                AddList(ref options, "presets");
                return (Request("reshade-settings", options), InstallTimeout, null);
            }

            case "rhi_reshade_write_all":
                return (Request("reshade-write-all"), LibraryTimeout, null);

            case "rhi_optiscaler_settings":
                return Missing("game") is { } e4 ? (null, InstallTimeout, e4)
                    : (Request("optiscaler-settings", Options("channel", "release", "dll-name", "reinstall", "force")), InstallTimeout, null);

            case "rhi_addons":
            {
                if (Missing("game") is { } error) return (null, InstallTimeout, error);
                var options = Options("mode", "force");
                AddList(ref options, "select");
                return (Request("addons", options), InstallTimeout, null);
            }

            case "rhi_component_config":
            {
                if (Missing("component", "game") is { } error) return (null, QuickTimeout, error);
                var options = Options("filter", "dll-name", "force", "sr-version", "anr");
                var set = args["set"] switch
                {
                    JsonObject values => string.Join("\n", values.Select(p => $"{p.Key}={Scalar(p.Value)}")),
                    JsonArray lines => string.Join("\n", lines.Select(l => l?.ToString())),
                    _ => Text("set"),
                };
                if (!string.IsNullOrEmpty(set)) (options ??= new(StringComparer.OrdinalIgnoreCase))["set"] = set;
                return (Request("component-config", options, Text("component")), Text("sr-version") == null && Text("anr") == null ? QuickTimeout : InstallTimeout, null);
            }

            default: return null;
        }
    }

    /// <summary>A settings value as ini files write it: on a single line, true / false in lower case.</summary>
    private static string Scalar(JsonNode? value) => (value?.ToString() ?? "").ReplaceLineEndings(" ");

    private static IEnumerable<JsonObject> GameSetupTools()
    {
        yield return Tool("rhi_refresh", "Rescan for games and components without restarting RHI (the Refresh button). Replies with the games added and removed. With 'game' and 'full', only that game is refreshed from scratch: use it when a game shows the wrong components as installed.", Schema(
            ("game", "string", "Optional: also rescan this one game's folder (engine, API, DLSS files)", false),
            ("store", "string", "Optional store", false),
            ("full", "boolean", "Drop the caches first: every game's (slow), or only this one's with 'game' (also clears components whose files are gone)", false)));
        yield return Tool("rhi_edit_game", "Remove a game from RHI, uninstall it from the PC through its store, or change its install folder. Replies 'needs_confirmation' before an uninstall and when installed mods would be left behind.", Schema(
            ("action", "string", "One of: remove (only from RHI's list), uninstall (the game itself, through its store), set-folder, reset-folder (back to the detected folder)", true),
            ("game", "string", "Game name", true),
            ("store", "string", "Optional store", false),
            ("path", "string", "set-folder only: full path of the game folder or its .exe", false),
            ("move-mods", "boolean", "set-folder / reset-folder: move the mods RHI installed to the new folder", false),
            ("uninstall-components", "boolean", "remove: uninstall the game's components first", false),
            ("keep-folder", "boolean", "uninstall: leave what's left in the game folder instead of moving it to the Recycle Bin", false),
            ("ask-in-steam", "boolean", "uninstall, Steam games: let Steam uninstall the game and ask the user, instead of RHI doing it without another question", false),
            ("force", "boolean", "Go ahead: leave installed mods where they are, or uninstall the game (only with the user's OK)", false)));
        yield return Tool("rhi_game_size", "Size on disk of the whole game folder, with any mods in it. Read only; can take a while on a hard drive.", Schema(
            ("game", "string", "Game name", true),
            ("store", "string", "Optional store", false)));
        yield return Tool("rhi_game_times", "How long a game takes to beat (main story, with extras, 100%: averages from IGDB's players) and how long the user has played it. Read only.", Schema(
            ("game", "string", "Game name", true),
            ("store", "string", "Optional store", false)));
        yield return Tool("rhi_game_info", "More about a game. activity: when the user played it, per day and per session. changes: which components were installed, updated or removed and when the game was updated (useful when a game broke recently). news: its latest posts on Steam. about: description, release date, developer, genres and reviews. News and about also work for games from other stores that are on Steam. Read only; times are UTC.", Schema(
            ("game", "string", "Game name", true),
            ("what", "string", "activity, changes, news or about", true),
            ("store", "string", "Optional store", false)));
        yield return Tool("rhi_game_notes", "Read the user's own notes for a game, or replace them. Read them first and keep what's there unless the user wants it gone.", Schema(
            ("game", "string", "Game name", true),
            ("store", "string", "Optional store", false),
            ("text", "string", "The new notes; they replace the old ones. Leave out to only read", false),
            ("clear", "boolean", "Remove the notes", false)));
        yield return Tool("rhi_game_graphics", "Inspect graphics converters and the NR Nexus Bridge. Status reports gameHost, carrierHost, frontend, proxyLibrary, earlyLoad and vulkanWsi for a verified Bridge. Preview before installing. Recovery also removes the interrupted converter.", Schema(
            ("game", "string", "Game name", true),
            ("store", "string", "Optional store", false),
            ("action", "string", "status (default), preview, install, uninstall, recover-uninstall or pipeline", false),
            ("route", "string", "dgvoodoo11, dgvoodoo12, d3d8to9 or dxvk (DX8 pair). Required except for status and recovery", false),
            ("api", "string", "Original ddraw, glide, dx8 or dx9 for preview and install. Pipeline requires dx8", false),
            ("exe", "string", "Game .exe filename in its install folder, required for preview, install and pipeline", false),
            ("borderless", "string", "dgVoodoo2 only: on or off", false),
            ("variant", "string", "DXVK only: stable, development or liliumhdr", false),
            ("pipeline", "string", "Pipeline action only. DX8 on DXVK Stable 3.2.1: auto (default) or reduce-stutter (may lower sustained FPS). Changes only the game's managed dxvk.conf", false),
            ("force", "boolean", "Only after user confirmation of the reported risks", false)));
        yield return Tool("rhi_game_overrides", "Read or set a game's launch executable, graphics API, bitness and SDR gamma overrides, and which components Update All leaves alone in it. Without any of them it only reads.", Schema(
            ("game", "string", "Game name", true),
            ("store", "string", "Optional store", false),
            ("exe", "string", "Full path of the .exe to launch, or 'auto'", false),
            ("api", "string", "'auto', 'ddraw', 'glide', 'dx8' to 'dx12', 'vulkan' or 'opengl'", false),
            ("bitness", "string", "'32', '64' or 'auto'", false),
            ("gamma-override", "string", "For enabled monitors, 'auto', 'always' apply SDR gamma or 'never' apply it in this game", false),
            ("exclude-updates", "string", "Comma-separated components Update All and automatic updates leave alone in this game: reshade, renodx, relimiter, display-commander, optiscaler, re-framework, dxvk, luma", false),
            ("include-updates", "string", "Comma-separated components to update again", false),
            ("force", "boolean", "Go ahead when the change uninstalls ReShade or other components", false)));
        yield return Tool("rhi_recommended_mods", "List curated mods and check versions, or manage a recommendation by ID. Check canInstall first. Nexus requires Premium for in-app downloads.", Schema(
            ("action", "string", "list, install, update or uninstall", true),
            ("game", "string", "Game name", true), ("store", "string", "Store", false),
            ("id", "string", "Recommended mod ID for changes", false),
            ("force", "boolean", "Confirm warnings after user approval", false)));
        yield return Tool("rhi_custom_dlls", "List the DLLs in RHI's custom DLL folder (and the ones in a game), or install / uninstall one in a game under a proxy name, e.g. SpecialK64.dll as dxgi.dll.", Schema(
            ("action", "string", "list (default), install or uninstall", false),
            ("dll", "string", "install / uninstall: the DLL's file name; 'all' uninstalls every custom DLL in the game", false),
            ("game", "string", "Game name (optional for list)", false),
            ("store", "string", "Optional store", false),
            ("as", "string", "install: file name in the game folder, e.g. 'dxgi.dll' (list shows the choices as targetNames)", false),
            ("force", "boolean", "Skip the anti-cheat confirmation", false)));
        var presets = Schema(
            ("game", "string", "Game name", true),
            ("store", "string", "Optional store", false),
            ("channel", "string", "'stable', 'nightly', 'async', 'no-addons', 'legacy', 'legacy-no-addons', 'custom', or a legacy version such as '6.3.3'", false),
            ("legacy-version", "string", "Version for channel legacy / legacy-no-addons", false),
            ("custom-file", "string", "DLL from RHI's custom ReShade folder, for channel custom", false),
            ("dll-name", "string", "ReShade's file name in the game folder, or 'default'", false),
            ("shaders", "string", "'global', 'custom', 'off', shader pack IDs separated by commas (only these), or 'global+id1,id2' (the global packs plus these)", false),
            ("preset-shaders", "boolean", "With presets: also install the shader packs they need", false),
            ("crcgi-cascades", "string", "CRCGI v5 only. Use 4, 5, 6, 7, 8 or default. Send CRCGI options separately from other changes.", false),
            ("crcgi-probe-density", "string", "CRCGI v5 only. Use 100, 125, 150, 200 or default. Send CRCGI options separately from other changes.", false),
            ("ini", "string", "File from RHI's reshade-inis folder that replaces the game's ReShade.ini (the old one is kept as ReShade.ini.rhi-backup)", false),
            ("force", "boolean", "Go ahead when the change affects all Vulkan games or removes RenoDX / ReLimiter / Display Commander", false));
        AddListProperty(presets, "presets", "Preset .ini names from RHI's preset folder to copy into the game");
        yield return Tool("rhi_reshade_settings", "Read or set a game's ReShade settings: channel, DLL name, shaders, presets and its whole ReShade.ini. Without options it only reads them and lists what's available.", presets);
        yield return Tool("rhi_reshade_write_all", "Write RHI's saved ReShade keys, screenshot and brightness settings to every game's reshade.ini (Settings › 'Write these to all games').", Schema());
        yield return Tool("rhi_optiscaler_settings", "Read or set a game's OptiScaler channel, release and DLL name. Its OptiScaler.ini is in rhi_component_config.", Schema(
            ("game", "string", "Game name", true),
            ("store", "string", "Optional store", false),
            ("channel", "string", "Channel name from the reply's available.channels, e.g. 'Stable', 'Nightly'", false),
            ("release", "string", "'latest', a release tag, or a nightly build date (yyyymmdd)", false),
            ("dll-name", "string", "OptiScaler's file name in the game folder, or 'default'", false),
            ("reinstall", "boolean", "Install OptiScaler again after the change (changing the version uninstalls it)", false),
            ("force", "boolean", "Skip confirmations; without reinstall, a version change leaves OptiScaler uninstalled", false)));
        var addons = Schema(
            ("game", "string", "Game name", true),
            ("store", "string", "Optional store", false),
            ("mode", "string", "'global' (follow RHI's global list), 'select' (only the listed add-ons), 'global+select' (the global list plus the listed ones) or 'off'", false),
            ("force", "boolean", "Skip the VAC confirmation", false));
        AddListProperty(addons, "select", "Names of the add-ons this game gets; without mode it switches to select mode");
        yield return Tool("rhi_addons", "Read or set which ReShade add-ons (.addon64 / .addon32) a game gets. Without options it lists them.", addons);
        var config = Schema(
            ("component", "string", "relimiter, display-commander, optiscaler, bfi-presenter, hdr-bridge, unity-upscaler-bridge, dlssg-for-sm86 (formerly 20-30-fg-unlock), mfg-unlock, hsf, reflex2warp or nr-nexus (its frame generation settings)", true),
            ("game", "string", "Game name", true),
            ("store", "string", "Optional store", false),
            ("filter", "string", "Only settings whose Section.Key contains this; for optiscaler also shows options, default and help", false),
            ("dll-name", "string", "display-commander only: its file name in the game folder, or 'default'", false),
            ("sr-version", "string", "nr-nexus only: Bundled, Latest or exact SR DLL version. Use by itself; swaps the private SR DLL when installed.", false),
            ("anr", "string", "hsf only: 'install' or 'remove' Apex Compute ANR FG files in HSF_anr (experimental, HSF 0.14+). Use by itself.", false),
            ("force", "boolean", "Add settings the file doesn't have yet, or confirm closed-source / manual ANR actions", false));
        ((JsonObject)config["properties"]!)["set"] = new JsonObject
        {
            ["type"] = "object",
            ["additionalProperties"] = new JsonObject { ["type"] = "string" },
            ["description"] = "Settings to change, e.g. {\"FrameLimiter.target_fps\": \"117\"}",
        };
        yield return Tool("rhi_component_config", "Read or change an installed component's settings file in a game (relimiter.ini, DisplayCommander.ini, OptiScaler.ini, BFIPresenter.ini, hdrbridge.cfg, dlssg_sm86.ini, HSF.ini, Reflex2Warp.ini, NR Nexus's section of reshade.ini). Without 'set', 'sr-version' or 'anr' it only reads it.", config);
    }

    private static void AddListProperty(JsonObject schema, string name, string description)
        => ((JsonObject)schema["properties"]!)[name] = new JsonObject
        {
            ["type"] = "array",
            ["items"] = new JsonObject { ["type"] = "string" },
            ["description"] = description,
        };
}
