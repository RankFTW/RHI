using System.Globalization;

namespace RenoDXCommander.Services;

public static partial class ControlCommands
{
    internal static (string? Dll, Func<StickSettings, StickSettings> Apply, string? Error)
        ParseAntiDeadzone(string action, Dictionary<string,string>? options)
    {
        static (string?, Func<StickSettings, StickSettings>, string) Bad(string message) => (null, s => s, message);
        if (action is not ("status" or "install" or "set" or "reset" or "uninstall"))
            return Bad("Use status, install, set, reset or uninstall.");
        if (action == "set" && options is not { Count: > 0 }) return Bad("Supply at least one stick setting.");
        string? dll = null;
        bool? enabled = null;
        string? shape = null;
        var values = new Dictionary<string, double>();
        foreach (var (key, raw) in options ?? [])
        {
            string value = raw.Trim().ToLowerInvariant();
            if (action is not ("install" or "set")) return Bad($"No options allowed for {action}.");
            switch (key)
            {
                case "dll-name" when action == "install":
                    if (!AntiDeadzoneService.Names.Contains(value)) return Bad("Unknown proxy DLL.");
                    dll = value;
                    break;
                case "enabled":
                    enabled = value switch { "on" or "true" => true, "off" or "false" => false, _ => null };
                    if (enabled == null) return Bad("Use on or off.");
                    break;
                case "shape":
                    if (value is not ("circle" or "square" or "cross")) return Bad("Use circle, square or cross.");
                    shape = value;
                    break;
                case "left" or "left-buffer" or "right" or "right-buffer":
                    if (!double.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double n)
                        || !(n is >= 0 and <= 100) || n != Math.Round(n, 3))
                        return Bad($"{key} must be 0 to 100 with up to three decimal places.");
                    values[key] = n;
                    break;
                default: return Bad($"Unknown option for {action}: {key}");
            }
        }
        StickSettings Apply(StickSettings s) => action == "reset" ? new() :
            new(enabled ?? s.Enabled, shape ?? s.Shape, values.GetValueOrDefault("left", s.Left),
                values.GetValueOrDefault("left-buffer", s.LeftBuffer), values.GetValueOrDefault("right", s.Right),
                values.GetValueOrDefault("right-buffer", s.RightBuffer));
        return (dll, Apply, null);
    }
}
