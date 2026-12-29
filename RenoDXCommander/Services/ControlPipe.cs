// ControlPipe.cs — the request / reply format of RHI's control pipe, shared by RHI and RHI.Cli
// (the CLI project links this file). BCL types only, so the CLI stays a small console exe.

using System.Security.Principal;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace RenoDXCommander.Services;

/// <summary>Constants and JSON settings for RHI's control pipe.</summary>
public static class ControlPipe
{
    /// <summary>Requests carry this number; RHI refuses any other with <see cref="ControlErrorCodes.VersionMismatch"/>.</summary>
    public const int ProtocolVersion = 1;

    public const int MaxRequestBytes = 64 * 1024;

    /// <summary>One pipe per Windows account, so two signed-in users never reach each other's RHI.</summary>
    public static string PipeName => "RHI_Control_" + WindowsIdentity.GetCurrent().User?.Value;

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        // Game names keep their apostrophes and ™ instead of ' / ™ (the output is never put in HTML)
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };
}

/// <summary>
/// One request: a command, and for per-game commands the game (as RHI shows its name), an optional
/// store to tell two copies apart, the component (<c>reshade</c>, <c>renodx</c>), an optional
/// primary value (e.g. display mode name, launch args), and optional key-value flags.
/// </summary>
public record ControlRequest(
    int V,
    string Command,
    string? Game = null,
    string? Store = null,
    string? Component = null,
    string? Value = null,
    Dictionary<string, string>? Options = null);

public record ControlError(string Code, string Message, string? Hint = null, string? Reason = null);

// Validate on both sides of the pipe. A filename selects an executable in the existing
// game folder. No caller-supplied paths, packages, versions or replacement DLLs.
internal sealed record GraphicsControlOptions(string Action, string? Route, string? Api, string? Exe,
    bool Borderless, string? Variant, bool Force, string? Pipeline = null)
{
    internal static string? Parse(ControlRequest request, out GraphicsControlOptions options)
    {
        options = null!;
        if (string.IsNullOrWhiteSpace(request.Game) || request.Component != null || request.Value != null)
            return "Specify one game for graphics management.";
        var args = request.Options ?? [];
        foreach (var (name, value) in args)
            if (name is not ("action" or "route" or "api" or "exe" or "borderless" or "variant" or "force" or "pipeline")
                || string.IsNullOrWhiteSpace(value))
                return $"Invalid graphics option '{name}'.";
        string? Get(string key) => args.GetValueOrDefault(key)?.ToLowerInvariant();
        var action = Get("action") ?? "status";
        var route = Get("route");
        var api = Get("api");
        var exe = args.GetValueOrDefault("exe");
        var variant = Get("variant");
        var borderless = Get("borderless");
        var force = Get("force");
        var pipeline = Get("pipeline");
        if (action is not ("status" or "preview" or "install" or "uninstall" or "recover-uninstall" or "pipeline"))
            return "Use status, preview, install, uninstall, recover-uninstall or pipeline.";
        if (action == "pipeline")
        {
            if (route != "dxvk" || api != "dx8" || pipeline is not ("auto" or "reduce-stutter")
                || variant != null || borderless != null || force != null)
                return "Pipeline requires route dxvk, api dx8, exe and pipeline auto or reduce-stutter only.";
        }
        else if (pipeline != null) return "Only the pipeline action accepts a pipeline setting.";
        if (action is "status" or "recover-uninstall")
        {
            if (route != null) return "Status and interrupted transaction recovery take no route.";
        }
        else if (route is not ("dgvoodoo11" or "dgvoodoo12" or "d3d8to9" or "dxvk"))
            return "Choose a route: dgvoodoo11, dgvoodoo12, d3d8to9 or dxvk.";
        if (force is not (null or "true" or "false") || (action is "status" or "preview" && force == "true"))
            return "Force is only a confirmation for changes.";
        if (action is "preview" or "install" or "pipeline")
        {
            if (api is not ("ddraw" or "glide" or "dx8" or "dx9")) return "Choose the original API: ddraw, glide, dx8 or dx9.";
            if (exe == null || exe.Length > 255 || exe != exe.Trim() || exe.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
                || Path.GetFileName(exe) != exe || !Path.GetExtension(exe).Equals(".exe", StringComparison.OrdinalIgnoreCase))
                return "Select a game .exe by filename only.";
            if (route is "d3d8to9" or "dxvk" && api != "dx8") return "This route requires dx8. For other DXVK games use the dxvk component.";
            if (borderless != null && (route is "d3d8to9" or "dxvk" || borderless is not ("on" or "off")))
                return "Borderless is on or off for dgVoodoo2 only.";
            if (variant != null && (route != "dxvk" || variant is not ("stable" or "development" or "liliumhdr")))
                return "Variant is stable, development or liliumhdr for DXVK only.";
        }
        else if (api != null || exe != null || variant != null || borderless != null)
            return "Only preview, install and pipeline accept game graphics settings.";
        options = new(action, route, api, exe, borderless == "on", variant, force == "true", pipeline);
        return null;
    }
}

/// <summary>One reply: <see cref="Result"/> when <see cref="Ok"/>, else <see cref="Error"/>.</summary>
public record ControlReply(int V, bool Ok, JsonNode? Result = null, ControlError? Error = null)
{
    public static ControlReply Success(JsonNode? result) => new(ControlPipe.ProtocolVersion, true, result);

    public static ControlReply Fail(string code, string message, string? hint = null, string? reason = null)
        => new(ControlPipe.ProtocolVersion, false, Error: new ControlError(code, message, hint, reason));
}

/// <summary>Error codes in <see cref="ControlError.Code"/>.</summary>
public static class ControlErrorCodes
{
    /// <summary>Bad command, missing game, unknown component.</summary>
    public const string Usage = "usage";
    /// <summary>No game by that name (the hint lists close names).</summary>
    public const string NotFound = "not_found";
    /// <summary>The name matches copies in several stores; pass the store.</summary>
    public const string Ambiguous = "ambiguous";
    /// <summary>RHI is still building its game list; retry shortly.</summary>
    public const string Loading = "loading";
    /// <summary>Another change is running for this game or from another request; nothing was done.</summary>
    public const string Busy = "busy";
    /// <summary>RHI won't do it for this game (no mod, external download, RTX HDR on...).</summary>
    public const string Refused = "refused";
    /// <summary>RHI would show a confirmation dialog (DMFG on, FrameWarp conflict, VAC, etc.); pass --force / force: true to proceed.</summary>
    public const string NeedsConfirmation = "needs_confirmation";
    /// <summary>The action ran and didn't end installed / removed; the message is RHI's.</summary>
    public const string Failed = "failed";
    public const string VersionMismatch = "version_mismatch";
    public const string Internal = "internal";
}
