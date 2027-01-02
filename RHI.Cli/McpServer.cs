// McpServer.cs -- native stdio JSON-RPC 2.0 Model Context Protocol (MCP) server inside RHI.Cli.
// Lets MCP-native clients (Claude Desktop, Cursor, Antigravity, VS Code) drive RHI directly with zero
// extra dependencies: configure `"command": "RHI.Cli.exe", "args": ["mcp", "--start"]`.

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using RenoDXCommander.Services;

namespace RHI.Cli;

public static partial class McpServer
{
    public const string ProtocolVersion = "2024-11-05";

    public static async Task<int> RunAsync(bool autoStart)
    {
        using var reader = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
        using var writer = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };

        string? line;
        while ((line = await reader.ReadLineAsync()) != null)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            JsonObject? request;
            try
            {
                request = JsonNode.Parse(line) as JsonObject;
            }
            catch (JsonException ex)
            {
                await writer.WriteLineAsync(ErrorResponse(null, -32700, $"Parse error: {ex.Message}").ToJsonString(ControlPipe.Json));
                continue;
            }
            if (request == null) continue;

            var response = await HandleMessageAsync(request, async (pipeReq, timeout) =>
            {
                using var cts = new CancellationTokenSource(timeout);
                return await Program.SendPipeRequestAsync(pipeReq, timeout, autoStart, cts.Token);
            });
            if (response != null)
                await writer.WriteLineAsync(response.ToJsonString(ControlPipe.Json));
        }
        return 0;
    }

    /// <summary>Handles one JSON-RPC 2.0 MCP message. Pure & unit-testable via injected pipe sender.</summary>
    public static async Task<JsonObject?> HandleMessageAsync(
        JsonObject msg,
        Func<ControlRequest, TimeSpan, Task<ControlReply?>> send)
    {
        var id = msg["id"]?.DeepClone();
        var method = msg["method"]?.GetValue<string>() ?? "";

        // Notifications have no id and expect no reply
        if (method.StartsWith("notifications/", StringComparison.Ordinal))
            return null;

        switch (method)
        {
            case "initialize":
                return ResultResponse(id, new JsonObject
                {
                    ["protocolVersion"] = ProtocolVersion,
                    ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() },
                    ["serverInfo"] = new JsonObject
                    {
                        ["name"] = "rhi",
                        ["version"] = Skill.Version,
                    },
                });

            case "ping":
                return ResultResponse(id, new JsonObject());

            case "tools/list":
                return ResultResponse(id, new JsonObject { ["tools"] = BuildToolList() });

            case "tools/call":
                return await HandleToolCallAsync(id, msg["params"] as JsonObject, send);

            default:
                return ErrorResponse(id, -32601, $"Method not found: {method}");
        }
    }

    private static async Task<JsonObject> HandleToolCallAsync(
        JsonNode? id,
        JsonObject? @params,
        Func<ControlRequest, TimeSpan, Task<ControlReply?>> send)
    {
        var toolName = @params?["name"]?.GetValue<string>() ?? "";
        var args = @params?["arguments"] as JsonObject ?? new JsonObject();

        var built = BuildPipeRequest(toolName, args);
        if (built.Error != null)
            return ToolResult(id, isError: true, new JsonObject { ["error"] = built.Error });

        try
        {
            var reply = await send(built.Request!, built.Timeout);
            if (reply == null)
                return ToolResult(id, isError: true, new JsonObject { ["error"] = "RHI closed the connection without a reply." });
            if (!reply.Ok)
                return ToolResult(id, isError: true, JsonSerializer.SerializeToNode(reply.Error, ControlPipe.Json) ?? new JsonObject());

            var result = built.Request!.Command == "ping" ? Program.WithVersionCheck(reply.Result) : reply.Result;
            return ToolResult(id, isError: false, result ?? new JsonObject());
        }
        catch (TimeoutException)
        {
            return ToolResult(id, isError: true, new JsonObject
            {
                ["code"] = "not_running",
                ["message"] = "RHI isn't running or its RHI.Cli setting is off.",
            });
        }
        catch (Exception ex)
        {
            return ToolResult(id, isError: true, new JsonObject
            {
                ["code"] = "internal",
                ["message"] = ex.Message,
            });
        }
    }

    private static (ControlRequest? Request, TimeSpan Timeout, string? Error) BuildPipeRequest(string tool, JsonObject args)
    {
        int v = ControlPipe.ProtocolVersion;
        string? Str(string key) => args[key]?.GetValue<string>();
        bool Bool(string key) => args[key]?.GetValue<bool>() == true;
        var shortT = TimeSpan.FromSeconds(30);
        var longT = TimeSpan.FromSeconds(600);
        var bulkT = TimeSpan.FromSeconds(1800);

        if (BuildGameSetupRequest(tool, args) is { } setup) return setup;
        if (BuildToolsRequest(tool, args) is { } extra) return extra;
        switch (tool)
        {
            case "rhi_ping": return (new(v, "ping"), shortT, null);
            case "rhi_describe": return (new(v, "describe"), shortT, null);
            case "rhi_list_games": return (new(v, "list"), shortT, null);
            case "rhi_game_status":
                return Str("game") is { Length: > 0 } g1
                    ? (new(v, "status", g1, Str("store")), shortT, null)
                    : (null, shortT, "Missing required argument 'game'.");
            case "rhi_install":
                if ((Str("component"), Str("game")) is not ({ Length: > 0 } c1, { Length: > 0 } g2))
                    return (null, longT, "Missing required arguments 'component' and 'game'.");
                var instOpts = new Dictionary<string, string>();
                if (Bool("force")) instOpts["force"] = "true";
                if (Str("method") is { Length: > 0 } nrMethod) instOpts["method"] = nrMethod;
                if (Str("addon_version") is { Length: > 0 } nrAddon) instOpts["addon-version"] = nrAddon;
                if (Str("nr_dll_version") is { Length: > 0 } nrDll) instOpts["nr-dll-version"] = nrDll;
                if (Str("graphics_route") is { Length: > 0 } graphicsRoute) instOpts["graphics-route"] = graphicsRoute;
                if (instOpts.Count == 0) instOpts = null;
                return (new(v, "install", g2, Str("store"), c1, Options: instOpts), longT, null);
            case "rhi_uninstall":
                return (Str("component"), Str("game")) is ({ Length: > 0 } c2, { Length: > 0 } g3)
                    ? (new(v, "uninstall", g3, Str("store"), c2), longT, null)
                    : (null, longT, "Missing required arguments 'component' and 'game'.");
            case "rhi_bulk_install":
            case "rhi_bulk_uninstall":
            {
                bool isInstall = tool == "rhi_bulk_install";
                var comp = Str("component");
                if (string.IsNullOrWhiteSpace(comp))
                    return (null, bulkT, "Missing required argument 'component'.");
                var bulkOpts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                bool isAll = Bool("all");
                if (isAll) bulkOpts["all"] = "true";
                if (args["games"] is JsonArray gamesArr && gamesArr.Count > 0)
                    bulkOpts["games"] = gamesArr.ToJsonString(ControlPipe.Json);
                else if (Str("games") is { Length: > 0 } gamesStr)
                    bulkOpts["games"] = gamesStr;
                if (!isAll && !bulkOpts.ContainsKey("games"))
                    return (null, bulkT, "Provide either 'games' (array of game names) or 'all: true'.");
                if (isInstall && Bool("force")) bulkOpts["force"] = "true";
                if (isInstall && Bool("reinstall")) bulkOpts["reinstall"] = "true";
                return (new(v, isInstall ? "bulk-install" : "bulk-uninstall", Store: Str("store"), Component: comp, Options: bulkOpts), bulkT, null);
            }
            case "rhi_launch_game":
                return Str("game") is { Length: > 0 } g4
                    ? (new(v, "launch", g4, Str("store"),
                        Options: Bool("safe_mode") ? new Dictionary<string, string> { ["safe-mode"] = "true" } : null), shortT, null)
                    : (null, shortT, "Missing required argument 'game'.");
            case "rhi_suspend_game":
                return Str("game") is { Length: > 0 } gs
                    ? (new(v, "game-suspend", gs, Str("store")), shortT, null)
                    : (null, shortT, "Missing required argument 'game'.");
            case "rhi_resume_game":
                return Str("game") is { Length: > 0 } gr
                    ? (new(v, "game-resume", gr, Str("store")), shortT, null)
                    : (null, shortT, "Missing required argument 'game'.");
            case "rhi_check_updates":
                return (new(v, "check-updates"), longT, null);
            case "rhi_update":
                if (Bool("all"))
                    return (new(v, "update", Options: new Dictionary<string, string> { ["all"] = "true" }), longT, null);
                return Str("game") is { Length: > 0 } g5
                    ? (new(v, "update", g5, Str("store")), longT, null)
                    : (null, longT, "Provide either 'game' or 'all: true'.");
            case "rhi_dlss_status":
                return Str("game") is { Length: > 0 } g6
                    ? (new(v, "dlss-status", g6, Str("store")), shortT, null)
                    : (null, shortT, "Missing required argument 'game'.");
            case "rhi_dlss_quick_apply":
                return Str("game") is { Length: > 0 } g7
                    ? (new(v, "dlss-quick-apply", g7, Str("store"), Options: Bool("force") ? new Dictionary<string, string> { ["force"] = "true" } : null), longT, null)
                    : (null, longT, "Missing required argument 'game'.");
            case "rhi_dlss_restore":
                return Str("game") is { Length: > 0 } g8
                    ? (new(v, "dlss-restore", g8, Str("store")), shortT, null)
                    : (null, shortT, "Missing required argument 'game'.");
            case "rhi_dlss_preset":
                if (Str("game") is not { Length: > 0 } g9)
                    return (null, shortT, "Missing required argument 'game'.");
                var opts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var key in new[] { "sr", "rr", "fg", "nr", "sr-scale", "rr-scale" })
                    if (args[key] != null) opts[key] = args[key]!.ToString();
                if (opts.Count == 0)
                    return (null, shortT, "Provide at least one preset field (sr, rr, fg, nr, sr-scale, rr-scale).");
                return (new(v, "dlss-preset", g9, Str("store"), Options: opts), shortT, null);
            case "rhi_dlss_versions":
                return (new(v, "dlss-versions"), shortT, null);
            case "rhi_dlss_swap":
                if (Str("game") is not { Length: > 0 } gSwap)
                    return (null, longT, "Missing required argument 'game'.");
                var swapOpts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var key in new[] { "sr", "rr", "fg", "nr", "streamline" })
                    if (args[key] != null) swapOpts[key] = args[key]!.ToString();
                if (swapOpts.Count == 0)
                    return (null, longT, "Provide at least one DLL version to swap (sr, rr, fg, nr, streamline; e.g. 'latest' or '310.9.16').");
                return (new(v, "dlss-swap", gSwap, Str("store"), Options: swapOpts), longT, null);
            case "rhi_dlss_batch_deploy":
            {
                var bdOpts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                bool isAll = Bool("all");
                if (isAll) bdOpts["all"] = "true";
                if (args["games"] is JsonArray gArr && gArr.Count > 0)
                    bdOpts["games"] = gArr.ToJsonString(ControlPipe.Json);
                else if (Str("games") is { Length: > 0 } gStr)
                    bdOpts["games"] = gStr;
                if (!isAll && !bdOpts.ContainsKey("games"))
                    return (null, bulkT, "Provide either 'games' (array of game names) or 'all: true'.");
                foreach (var key in new[] { "sr", "rr", "fg", "nr", "streamline", "sr-preset", "rr-preset", "fg-preset" })
                    if (args[key] != null) bdOpts[key] = args[key]!.ToString();
                if (Bool("use-defaults")) bdOpts["use-defaults"] = "true";
                if (args["auto-create-profiles"] != null && !Bool("auto-create-profiles"))
                    bdOpts["auto-create-profiles"] = "false";
                return (new(v, "dlss-batch-deploy", Store: Str("store"), Options: bdOpts), bulkT, null);
            }
            case "rhi_shaders_list":
                return (new(v, "shaders-list"), shortT, null);
            case "rhi_shaders_select":
                var selOpts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                if (Str("add") is { Length: > 0 } addVal) selOpts["add"] = addVal;
                if (Str("remove") is { Length: > 0 } remVal) selOpts["remove"] = remVal;
                if (selOpts.Count == 0)
                    return (null, shortT, "Provide 'add' and/or 'remove' (comma-separated pack IDs).");
                return (new(v, "shaders-select", Options: selOpts), shortT, null);
            case "rhi_driver_settings":
                if (Str("game") is not { Length: > 0 } gDrv)
                    return (null, shortT, "Missing required argument 'game'.");
                var drvOpts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var key in new[] { "fps", "vsync", "low-latency", "power", "present-method", "smooth-motion", "fg-mode", "fg-count", "fg-max", "fg-target", "bg-fps" })
                    if (args[key] != null) drvOpts[key] = args[key]!.ToString();
                foreach (var key in new[] { "reset", "force" })
                    if (Bool(key)) drvOpts[key] = "true";
                return (new(v, "driver-settings", gDrv, Str("store"), Options: drvOpts.Count > 0 ? drvOpts : null), shortT, null);
            case "rhi_settings_get":
                return (new(v, "settings-get"), shortT, null);
            case "rhi_settings_set":
                var setOpts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var key in new[]
                {
                    "language", "beta", "driver-branch",
                    "default-dlss-sr", "default-dlss-rr", "default-dlss-fg",
                    "default-sr-preset", "default-rr-preset", "default-fg-preset",
                    "default-sr-scale", "default-rr-scale", "global-bg-fps", "global-present-method", "global-dxvk-as-native", "reshade-banner", "check-dxvk", "check-luma", "luma-repo",
                    "ad-shape", "ad-left", "ad-left-buffer", "ad-right", "ad-right-buffer",
                    "screenshot-provider", "pictures-folder", "capture-preset", "capture-method", "capture-audio-channels",
                })
                    if (args[key] != null) setOpts[key] = args[key]!.ToString();
                if (Bool("restart")) setOpts["restart"] = "true";
                if (setOpts.Count == 0)
                    return (null, shortT, "Provide at least one setting to change (language, beta, driver-branch, default-*, global-bg-fps, global-present-method, global-dxvk-as-native, reshade-banner, check-dxvk, check-luma, restart).");
                return (new(v, "settings-set", Options: setOpts), shortT, null);
            case "rhi_shaders_deploy":
                return Str("game") is { Length: > 0 } g10
                    ? (new(v, "shaders-deploy", g10, Str("store")), longT, null)
                    : (null, longT, "Missing required argument 'game'.");
            case "rhi_display_mode_list":
                return (new(v, "display-mode-list"), shortT, null);
            case "rhi_display_mode_set":
                return Str("mode") is { Length: > 0 } mode
                    ? (new(v, "display-mode-set", Game: Str("game"), Store: Str("store"), Value: mode), shortT, null)
                    : (null, shortT, "Missing required argument 'mode'.");
            case "rhi_game_report":
                return Str("game") is { Length: > 0 } g11
                    ? (new(v, "report", g11, Str("store")), shortT, null)
                    : (null, shortT, "Missing required argument 'game'.");
            case "rhi_driver_status":
                return (new(v, Bool("refresh") ? "driver-check" : "driver-status"), Bool("refresh") ? longT : shortT, null);
            case "rhi_game_config":
                if (Str("game") is not { Length: > 0 } g12)
                    return (null, shortT, "Missing required argument 'game'.");
                return (Str("action")?.ToLowerInvariant()) switch
                {
                    "hide" => (new(v, "game-hide", g12, Str("store")), shortT, null),
                    "unhide" => (new(v, "game-unhide", g12, Str("store")), shortT, null),
                    "pin" => (new(v, "game-pin", g12, Str("store")), shortT, null),
                    "unpin" => (new(v, "game-unpin", g12, Str("store")), shortT, null),
                    "mods-back" => (new(v, "game-mods-back", g12, Str("store")), shortT, null),
                    "launch-args" => (new(v, "game-launch-args", g12, Str("store"), Value: Str("value"),
                        Options: Bool("clear") ? new Dictionary<string, string> { ["clear"] = "true" } : null), shortT, null),
                    _ => (null, shortT, "Invalid 'action'. Use: hide, unhide, pin, unpin, launch-args, mods-back."),
                };
            case "rhi_add_game":
            {
                var name = Str("name");
                var path = Str("path");
                if (string.IsNullOrEmpty(name)) return (null, shortT, "Missing required argument 'name'.");
                if (string.IsNullOrEmpty(path)) return (null, shortT, "Missing required argument 'path'.");
                return (new(v, "game-add", name, Str("store"), Value: path), shortT, null);
            }
            default:
                return (null, shortT, $"Unknown tool '{tool}'.");
        }
    }

    private static JsonArray BuildToolList()
    {
        var tools = BuildCoreToolList();
        foreach (var tool in GameSetupTools()) tools.Add(tool);
        foreach (var tool in ExtraTools()) tools.Add(tool);
        return tools;
    }

    private static JsonArray BuildCoreToolList() => new(
        Tool("rhi_ping", "Check whether RHI is running, its version, and library count.", Schema()),
        Tool("rhi_describe", "List every component and Extra name/alias the running RHI can install.", Schema()),
        Tool("rhi_list_games", "List every detected game in RHI with its store, folder, and installed components.", Schema()),
        Tool("rhi_game_status", "Inspect one game's folder, API, engine, components, Extras, Neural Rendering, Neural Sliders, and Experimental items.", Schema(
            ("game", "string", "Game name as shown in RHI", true),
            ("store", "string", "Optional store (Steam, GOG, Epic, Xbox)", false))),
        Tool("rhi_install", "Install or update a component, Extra or Neural Rendering on a game (ReShade, RenoDX, Luma, ReLimiter, Display Commander, OptiScaler, RE Framework, DOF Fix, Extras, neural-rendering, neural-sliders, reflex2warp). Returns error code 'needs_confirmation' instead of blocking on a GUI dialog unless force=true.", Schema(
            ("component", "string", "Component or Extra name, neural-rendering, neural-sliders or reflex2warp (call rhi_describe for exact list)", true),
            ("game", "string", "Game name", true),
            ("store", "string", "Optional store", false),
            ("force", "boolean", "If true, bypass confirmation prompts (e.g. DMFG on, FrameWarp conflict, VAC, OptiScaler first-time notice)", false),
            ("method", "string", "neural-rendering only: method name from rhi_describe neuralRenderingMethods (default: the game's selected method; another installed method is replaced)", false),
            ("addon_version", "string", "neural-rendering only: add-on version (default: latest)", false),
            ("nr_dll_version", "string", "neural-rendering only: nvngx_dlssnr.dll version (default: latest)", false),
            ("graphics_route", "string", "NR Nexus only: automatic unless specified; e.g. dgvoodoo-dx11, d3d8to9, dxvk-dx8, dgvoodoo-dx12", false))),
        Tool("rhi_uninstall", "Uninstall a component, Extra, Neural Rendering, Neural Sliders or Reflex2Warp from a game.", Schema(
            ("component", "string", "Component or Extra name, neural-rendering, neural-sliders or reflex2warp", true),
            ("game", "string", "Game name", true),
            ("store", "string", "Optional store", false))),
        Tool("rhi_bulk_install", "Install, update, or reinstall a component or Extra across multiple games (or all games) in one batch without blocking on GUI dialogs. Games needing confirmation are skipped with status='needs_confirmation' and reason unless force=true.", BulkSchema(includeForceAndReinstall: true)),
        Tool("rhi_bulk_uninstall", "Uninstall a component or Extra across multiple games (or all games where it is currently installed) in one batch.", BulkSchema(includeForceAndReinstall: false)),
        Tool("rhi_launch_game", "Launch a game through RHI (applies display mode, launch args, and session tracking). safe_mode starts it without the mods RHI installed; they come back when the game closes.", Schema(
            ("game", "string", "Game name", true),
            ("store", "string", "Optional store", false),
            ("safe_mode", "boolean", "Launch without mods, to see whether one of them causes a problem", false))),
        Tool("rhi_suspend_game", "Suspend a running single-player game (freezes processes, flushes RAM to pagefile, hides window).", Schema(
            ("game", "string", "Game name", true),
            ("store", "string", "Optional store", false))),
        Tool("rhi_resume_game", "Resume a suspended game and bring its window back.", Schema(
            ("game", "string", "Game name", true),
            ("store", "string", "Optional store", false))),
        Tool("rhi_check_updates", "Check for component and mod updates across the library.", Schema()),
        Tool("rhi_update", "Update all outdated components on one game or across the entire library.", Schema(
            ("game", "string", "Game name (omit when all=true)", false),
            ("store", "string", "Optional store", false),
            ("all", "boolean", "Update every eligible game in the library", false))),
        Tool("rhi_dlss_status", "Show detected DLSS/DLSS-D/DLSS-G/DLSS-NR DLL versions and NVAPI presets for a game.", Schema(
            ("game", "string", "Game name", true),
            ("store", "string", "Optional store", false))),
        Tool("rhi_dlss_quick_apply", "Apply RHI's configured default DLSS / Streamline versions, NVIDIA Override, presets, and render scales to a game, by the same rules as the Quick Apply button (DLSS 1.x is left alone). Games with VAC answer 'needs_confirmation' unless force=true.", Schema(
            ("game", "string", "Game name", true),
            ("store", "string", "Optional store", false),
            ("force", "boolean", "Skip the VAC confirmation (only with the user's OK)", false))),
        Tool("rhi_dlss_restore", "Restore backed-up DLSS DLLs and put the game's DLSS presets, render scale, frame generation and driver overrides back to global.", Schema(
            ("game", "string", "Game name", true),
            ("store", "string", "Optional store", false))),
        Tool("rhi_dlss_preset", "Set per-game NVIDIA DLSS presets (sr, rr, fg, nr) or render scales (sr-scale, rr-scale).", Schema(
            ("game", "string", "Game name", true),
            ("store", "string", "Optional store", false),
            ("sr", "string", "Super Resolution preset (e.g. 'K', 'Preset K', 'Default', 'Latest')", false),
            ("rr", "string", "Ray Reconstruction preset (e.g. 'E', 'Preset E', 'Default')", false),
            ("fg", "string", "Frame Generation preset", false),
            ("nr", "string", "Neural Rendering preset", false),
            ("sr-scale", "integer", "SR custom render scale percentage (0 for default, or 33-100)", false),
            ("rr-scale", "integer", "RR custom render scale percentage (0 for default, or 33-100)", false))),
        Tool("rhi_dlss_versions", "List all available DLSS SR/RR/FG/NR and Streamline DLL versions in RHI's manifest.", Schema()),
        Tool("rhi_dlss_swap", "Swap individual DLSS and Streamline DLLs (sr, rr, fg, nr, streamline) in a game to a specific version or 'latest'.", Schema(
            ("game", "string", "Game name", true),
            ("store", "string", "Optional store", false),
            ("sr", "string", "DLSS SR version (e.g. 'latest' or '310.9.16')", false),
            ("rr", "string", "DLSS RR version", false),
            ("fg", "string", "DLSS FG version", false),
            ("nr", "string", "DLSS NR version", false),
            ("streamline", "string", "Streamline version (e.g. 'latest' or '2.14.16.0')", false))),
        Tool("rhi_dlss_batch_deploy", "Batch deploy DLSS (sr, rr, fg, nr) and Streamline DLL versions and/or NVIDIA DLSS presets across multiple or all games in one call.", DlssBatchSchema()),
        Tool("rhi_shaders_list", "List all available ReShade shader packs, cached/selected status, and repository URLs.", Schema()),
        Tool("rhi_shaders_select", "Enable or disable global ReShade shader packs by pack ID (comma-separated).", Schema(
            ("add", "string", "Comma-separated shader pack IDs to select", false),
            ("remove", "string", "Comma-separated shader pack IDs to deselect", false))),
        Tool("rhi_driver_settings", "Read or set per-game NVIDIA Driver Settings (FPS limit, Background FPS limit, VSync, Low Latency Mode, Power Management, Vulkan/OpenGL Present Method, Smooth Motion, Multi Frame Gen FG Mode, frame count and dynamic target), or reset the game's NVIDIA profile to defaults. The global Background FPS limit and global Vulkan/OpenGL Present Method are in rhi_settings_set.", Schema(
            ("game", "string", "Game name", true),
            ("store", "string", "Optional store", false),
            ("fps", "string", "Per-game FPS limit ('off'/'0', or 20-1000)", false),
            ("vsync", "string", "VSync mode ('App Controlled', 'Force Off', 'Force On', 'Fast Sync', or 'global' to follow the global setting)", false),
            ("low-latency", "string", "Low Latency Mode ('Off', 'On', 'Ultra')", false),
            ("power", "string", "Power Management ('Optimal Performance', 'Adaptive', 'Maximum Performance')", false),
            ("present-method", "string", "Per-game Vulkan/OpenGL Present Method ('global' to follow the global setting, 'Auto', 'Prefer native'/'native', or 'Prefer layered on DXGI Swapchain'/'dxgi')", false),
            ("smooth-motion", "string", "Smooth Motion ('Off', 'On')", false),
            ("fg-mode", "string", "Multi Frame Generation FG Mode ('Default'/'Off', 'Fixed', 'Dynamic')", false),
            ("fg-count", "string", "FG Mode Fixed: frame count ('2x' to '6x', or 'app' for app-controlled)", false),
            ("fg-max", "string", "FG Mode Dynamic: highest frame count ('3x' to '6x', or 'global')", false),
            ("fg-target", "string", "FG Mode Dynamic: target frame rate ('max' for the display's refresh rate, 20-1000, or 'global')", false),
            ("bg-fps", "string", "Per-game Background FPS limit when the game isn't the active window ('global' to follow the global limit, 'off'/'0', or 5-1000)", false),
            ("reset", "boolean", "Reset the game's NVIDIA profile to NVIDIA's defaults (needs RHI in Admin Mode; not with other settings)", false),
            ("force", "boolean", "Confirm the reset", false))),
        Tool("rhi_settings_get", "Return RHI's current global settings snapshot (data dir, default DLSS versions/presets, beta channel, language, etc.).", Schema()),
        Tool("rhi_settings_set", "Change global RHI settings (language, beta updates, NVIDIA driver branch, default DLSS versions/presets/scales, global NVIDIA Background FPS limit, global NVIDIA Vulkan/OpenGL Present Method, ReShade startup banner) and optionally restart RHI.", Schema(
            ("language", "string", "UI language ('en', 'ar', 'de', 'es', 'fr', 'mt', 'pl', 'pt-BR', 'ru', 'sco', 'zh-CN'; requires restart)", false),
            ("beta", "string", "Beta updates ('on' or 'off')", false),
            ("driver-branch", "string", "NVIDIA driver branch ('GameReady' or 'Studio')", false),
            ("default-dlss-sr", "string", "Default DLSS SR version or 'off'", false),
            ("default-dlss-rr", "string", "Default DLSS RR version or 'off'", false),
            ("default-dlss-fg", "string", "Default DLSS FG version or 'off'", false),
            ("default-sr-preset", "string", "Default SR preset (e.g. 'K', 'Default')", false),
            ("default-rr-preset", "string", "Default RR preset (e.g. 'E', 'Default')", false),
            ("default-fg-preset", "string", "Default FG preset", false),
            ("default-sr-scale", "integer", "Default SR render scale (0 or 33-100)", false),
            ("default-rr-scale", "integer", "Default RR render scale (0 or 33-100)", false),
            ("global-bg-fps", "string", "Global NVIDIA Background FPS limit for games not in the foreground ('off'/'0', or 5-1000)", false),
            ("global-present-method", "string", "Global NVIDIA Vulkan/OpenGL Present Method ('Auto', 'Prefer native'/'native', or 'Prefer layered on DXGI Swapchain'/'dxgi')", false),
            ("global-dxvk-as-native", "string", "Global NVIDIA DXVK as Native flags ('Off', 'Standard', or 'Alternative')", false),
            ("reshade-banner", "string", "ReShade's startup banner in every game: 'shown' or 'hidden' (needs ReShade 6.9+). Use rhi_reshade_write_all afterwards to apply it to installed games now", false),
            ("check-dxvk", "string", "Include DXVK in update checks, Update All and automatic updates, for every game: 'on' or 'off'", false),
            ("check-luma", "string", "Include Luma in update checks, Update All and automatic updates, for every game: 'on' or 'off'", false),
            ("luma-repo", "string", "Luma Framework GitHub repository: 'official' (Filoppi/Luma-Framework) or 'izueh' (Izueh/Luma-Framework, experimental)", false),
            ("ad-shape", "string", "Default Anti-Deadzone shape for new installs: 'circle', 'square', or 'cross'", false),
            ("ad-left", "number", "Default left stick anti-deadzone percentage (0-100)", false),
            ("ad-left-buffer", "number", "Default left stick buffer percentage (0-100)", false),
            ("ad-right", "number", "Default right stick anti-deadzone percentage (0-100)", false),
            ("ad-right-buffer", "number", "Default right stick buffer percentage (0-100)", false),
            ("screenshot-provider", "string", "Main screenshot tool: 'rhi' (unbinds ReShade's screenshot key) or 'reshade'", false),
            ("pictures-folder", "string", "Custom folder for RHI screenshots and image snips, or 'default' for Pictures\\RHI Pictures", false),
            ("capture-preset", "string", "Recording and replay preset. Use Performance, Balanced, HighQuality, Ultra, Sharing or Custom. Custom keeps the current video and audio settings.", false),
            ("capture-method", "string", "Recording and replay capture method. Use auto (default), wgc (Windows Graphics Capture) or dxgi (Desktop Duplication for a full display or region, with WGC fallback).", false),
            ("capture-audio-channels", "string", "Capture audio channel mode: 'stereo' (downmix 5.1/7.1 to stereo) or 'surround' (preserve native 5.1 on AAC/FLAC and 7.1 on FLAC)", false),
            ("restart", "boolean", "Restart RHI immediately after saving (useful after changing language)", false))),
        Tool("rhi_shaders_deploy", "Download (if needed) and deploy selected ReShade shader packs to a game.", Schema(
            ("game", "string", "Game name", true),
            ("store", "string", "Optional store", false))),
        Tool("rhi_display_mode_list", "List all configured RHI Display Modes.", Schema()),
        Tool("rhi_display_mode_set", "Switch all games or one game to a Display Mode (or 'Off').", Schema(
            ("mode", "string", "Display Mode name or 'Off'", true),
            ("game", "string", "Optional single game name; omit to switch all games", false),
            ("store", "string", "Optional store", false))),
        Tool("rhi_game_report", "Generate RHI's full diagnostic support report JSON for a game.", Schema(
            ("game", "string", "Game name", true),
            ("store", "string", "Optional store", false))),
        Tool("rhi_driver_status", "Show installed vs. latest NVIDIA driver version and release notes URL.", Schema(
            ("refresh", "boolean", "If true, force a fresh lookup from NVIDIA", false))),
        Tool("rhi_game_config", "Hide/unhide, pin/unpin, or read/set/clear launch arguments for a game; mods-back ends a safe mode launch by hand.", Schema(
            ("action", "string", "One of: hide, unhide, pin, unpin, launch-args, mods-back", true),
            ("game", "string", "Game name", true),
            ("store", "string", "Optional store", false),
            ("value", "string", "Launch arguments to set (for action='launch-args')", false),
            ("clear", "boolean", "Clear launch arguments (for action='launch-args')", false))),
        Tool("rhi_add_game", "Manually add a game to RHI's library by name and folder (or executable) path.", Schema(
            ("name", "string", "Display name for the game in RHI", true),
            ("path", "string", "Full path to the game folder or its .exe file", true),
            ("store", "string", "Optional store label (defaults to 'Manual')", false)))
    );

    private static JsonObject Tool(string name, string description, JsonObject inputSchema) => new()
    {
        ["name"] = name,
        ["description"] = description,
        ["inputSchema"] = inputSchema,
    };

    private static JsonObject Schema(params (string Name, string Type, string Desc, bool Required)[] props)
    {
        var properties = new JsonObject();
        var required = new JsonArray();
        foreach (var (name, type, desc, req) in props)
        {
            properties[name] = new JsonObject { ["type"] = type, ["description"] = desc };
            if (req) required.Add(name);
        }
        var schema = new JsonObject { ["type"] = "object", ["properties"] = properties };
        if (required.Count > 0) schema["required"] = required;
        return schema;
    }

    private static JsonObject BulkSchema(bool includeForceAndReinstall)
    {
        var properties = new JsonObject
        {
            ["component"] = new JsonObject { ["type"] = "string", ["description"] = "Component or Extra name (call rhi_describe for exact list)" },
            ["games"] = new JsonObject
            {
                ["type"] = "array",
                ["items"] = new JsonObject { ["type"] = "string" },
                ["description"] = "Game names to act on (use 'Game|Store' to disambiguate). Omit when all=true.",
            },
            ["all"] = new JsonObject { ["type"] = "boolean", ["description"] = "Apply to all eligible non-hidden games in the library (for uninstall: all games where it is installed)." },
            ["store"] = new JsonObject { ["type"] = "string", ["description"] = "Optional store filter (Steam, GOG, Epic, Xbox)" },
        };
        if (includeForceAndReinstall)
        {
            properties["force"] = new JsonObject { ["type"] = "boolean", ["description"] = "If true, bypass confirmation prompts (DMFG on, FrameWarp conflict, VAC, etc.). Default false skips those games with status='needs_confirmation'." };
            properties["reinstall"] = new JsonObject { ["type"] = "boolean", ["description"] = "If true, uninstall and reinstall cleanly even on games that already have the latest version." };
        }
        return new JsonObject
        {
            ["type"] = "object",
            ["properties"] = properties,
            ["required"] = new JsonArray("component"),
        };
    }

    private static JsonObject DlssBatchSchema()
    {
        var properties = new JsonObject
        {
            ["all"] = new JsonObject { ["type"] = "boolean", ["description"] = "Apply to all non-hidden games with DLSS/Streamline detected." },
            ["games"] = new JsonObject
            {
                ["type"] = "array",
                ["items"] = new JsonObject { ["type"] = "string" },
                ["description"] = "Game names to deploy to (use 'Game|Store' to disambiguate). Omit when all=true.",
            },
            ["store"] = new JsonObject { ["type"] = "string", ["description"] = "Optional store filter (Steam, GOG, Epic, Xbox)" },
            ["sr"] = new JsonObject { ["type"] = "string", ["description"] = "DLSS SR version ('latest', specific version, 'restore', or 'custom')" },
            ["rr"] = new JsonObject { ["type"] = "string", ["description"] = "DLSS RR version ('latest', specific version, 'restore', or 'custom')" },
            ["fg"] = new JsonObject { ["type"] = "string", ["description"] = "DLSS FG version ('latest', specific version, 'restore', or 'custom')" },
            ["nr"] = new JsonObject { ["type"] = "string", ["description"] = "DLSS NR version ('latest', specific version, or 'restore')" },
            ["streamline"] = new JsonObject { ["type"] = "string", ["description"] = "Streamline version ('latest', specific version, 'restore', or 'custom')" },
            ["sr-preset"] = new JsonObject { ["type"] = "string", ["description"] = "SR preset (e.g. 'K', 'Default', 'Latest')" },
            ["rr-preset"] = new JsonObject { ["type"] = "string", ["description"] = "RR preset (e.g. 'E', 'Default', 'Latest')" },
            ["fg-preset"] = new JsonObject { ["type"] = "string", ["description"] = "FG preset" },
            ["use-defaults"] = new JsonObject { ["type"] = "boolean", ["description"] = "Use RHI's saved default DLSS/Streamline versions and presets for any omitted fields" },
            ["auto-create-profiles"] = new JsonObject { ["type"] = "boolean", ["description"] = "Auto-create missing NVIDIA driver profiles when applying presets (default true)" },
        };
        return new JsonObject { ["type"] = "object", ["properties"] = properties, ["required"] = new JsonArray() };
    }

    private static JsonObject ToolResult(JsonNode? id, bool isError, JsonNode payload) => ResultResponse(id, new JsonObject
    {
        ["isError"] = isError,
        ["content"] = new JsonArray(new JsonObject
        {
            ["type"] = "text",
            ["text"] = payload.ToJsonString(ControlPipe.Json),
        }),
    });

    private static JsonObject ResultResponse(JsonNode? id, JsonNode result) => new()
    {
        ["jsonrpc"] = "2.0",
        ["id"] = id,
        ["result"] = result,
    };

    private static JsonObject ErrorResponse(JsonNode? id, int code, string message) => new()
    {
        ["jsonrpc"] = "2.0",
        ["id"] = id,
        ["error"] = new JsonObject { ["code"] = code, ["message"] = message },
    };
}
