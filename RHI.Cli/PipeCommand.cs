using RenoDXCommander.Services;

namespace RHI.Cli;

/// <summary>Turns the command line into one pipe request: <c>status "Game"</c>, <c>install reshade "Game" --store GOG</c>.</summary>
public record PipeCommand(ControlRequest? Request, TimeSpan Timeout, string? Error)
{
    private static readonly string[] Commands = { "ping", "list", "status", "install", "uninstall" };

    /// <summary>A day: long enough for any install, and inside what a CancellationTokenSource accepts.</summary>
    public const int MaxTimeoutSeconds = 86400;

    public static PipeCommand Parse(string[] args)
    {
        string? store = null;
        int? seconds = null;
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
        ControlRequest? request = (command, rest.Count) switch
        {
            ("ping" or "list", 0) => new(ControlPipe.ProtocolVersion, command),
            ("status", 1) => new(ControlPipe.ProtocolVersion, command, rest[0], store),
            ("install" or "uninstall", 2) => new(ControlPipe.ProtocolVersion, command, rest[1], store, rest[0]),
            _ => null,
        };
        if (request == null) return Invalid($"Wrong arguments for '{command}'. Quote a game name that has spaces.");

        // Installs download and may wait on a dialog in RHI's window
        var timeout = TimeSpan.FromSeconds(seconds ?? (command is "install" or "uninstall" ? 600 : 30));
        return new PipeCommand(request, timeout, null);
    }

    private static PipeCommand Invalid(string error) => new(null, TimeSpan.Zero, error);
}
