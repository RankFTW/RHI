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
