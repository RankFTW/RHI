using System.Globalization;
using System.Text.Json.Nodes;

namespace RenoDXCommander.Services;

public static partial class ControlCommands
{
    public static string? ParseGammaOverride(string raw) => raw.Trim().ToLowerInvariant() switch
    {
        "auto" => "Auto",
        "always" => "Always",
        "never" => "Never",
        _ => null,
    };

    public static bool CanAdjustGamma(HdrToggleService.MonitorTarget target, IReadOnlyList<HdrToggleService.MonitorTarget> monitors)
        => target.HdrSupported && !string.IsNullOrWhiteSpace(target.DevicePath)
           && monitors.Count(m => string.Equals(m.DevicePath, target.DevicePath, StringComparison.OrdinalIgnoreCase)) == 1
           && monitors.Count(m => string.Equals(m.GdiName, target.GdiName, StringComparison.OrdinalIgnoreCase)) == 1
           && monitors.Count(m => m.AdapterHigh == target.AdapterHigh && m.AdapterLow == target.AdapterLow && m.SourceId == target.SourceId) == 1;

    public static bool HasGammaOptions(IReadOnlyDictionary<string, string>? options)
        => HasPaperWhiteOptions(options) || HasProfileOptions(options);

    public static bool HasPaperWhiteOptions(IReadOnlyDictionary<string, string>? options)
        => options?.Keys.Any(k => k is "paper-white" or "follow-windows") == true;

    public static bool HasProfileOptions(IReadOnlyDictionary<string, string>? options)
        => options?.Keys.Any(k => k is "sdr-gamma" or "gamma" or "black-floor" or "pause-for-hdr" or "restore-on-exit"
            or "eotf-boost" or "boost-strength" or "boost-peak" or "boost-roll-off") == true;

    // Validate all changes before altering the monitor. Unspecified switches keep their existing values.
    public static bool TryParseGammaOptions(IReadOnlyDictionary<string, string> options, GammaOptions current,
        out GammaOptions result, out string error)
    {
        result = current;
        error = "";
        bool Flag(string key, bool previous, out bool value)
        {
            value = previous;
            return !options.TryGetValue(key, out string? raw) || TryParseOnOff(raw, out value);
        }
        bool Number(string key, double previous, out double value)
        {
            value = previous;
            return !options.TryGetValue(key, out string? raw)
                || double.TryParse(raw, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value);
        }

        bool Integer(string key, int previous, out int value)
        {
            value = previous;
            return !options.TryGetValue(key, out string? raw)
                || int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out value);
        }

        if (!Flag("sdr-gamma", current.Enabled, out bool enabled)
            || !Flag("pause-for-hdr", current.PauseForHdr, out bool pause)
            || !Flag("restore-on-exit", current.RestoreOnExit, out bool restore))
            error = "Use on or off for sdr-gamma, pause-for-hdr and restore-on-exit.";
        else if (!Flag("eotf-boost", current.EotfBoost, out bool boost)
            || !Flag("boost-roll-off", current.BoostRollOff, out bool rollOff))
            error = "Use on or off for eotf-boost and boost-roll-off.";
        else if (!Integer("boost-strength", current.BoostStrength, out int strength) || strength is < 0 or > 100)
            error = "Use a whole percentage from 0 to 100 for boost-strength.";
        else if (!Integer("boost-peak", current.BoostPeak, out int peak) || peak is not (0 or (>= 80 and <= 10000)))
            error = "Use 0 for the profile peak or a whole number from 80 to 10000 nits for boost-peak.";
        else if (!Integer("paper-white", current.PaperWhite, out int white) || white is < 80 or > 480)
            error = "Use a whole number from 80 to 480 nits for paper-white.";
        else if (!Flag("follow-windows", current.FollowWindows && !options.ContainsKey("paper-white"), out bool follow))
            error = "Use on or off for follow-windows.";
        else if (follow && options.ContainsKey("paper-white"))
            error = "Choose a paper-white target or follow Windows brightness, not both.";
        else if (!Number("gamma", current.Gamma, out double gamma) || gamma is not (2.2 or 2.4))
            error = "Use 2.2 or 2.4 for gamma.";
        else if (!Number("black-floor", current.BlackFloor, out double floor) || floor is not (>= 0 and <= 1))
            error = "Use a black floor between 0 and 1 nit.";
        else
            result = current with
            {
                FollowWindows = follow, PaperWhite = white,
                Enabled = enabled, Gamma = gamma, BlackFloor = floor, PauseForHdr = pause, RestoreOnExit = restore,
                EotfBoost = boost, BoostStrength = strength, BoostPeak = peak, BoostRollOff = rollOff,
            };
        return error.Length == 0;
    }

    public static JsonObject GammaResult(GammaOptions options, GammaStatus status) => new()
    {
        ["enabled"] = options.Enabled,
        ["gamma"] = options.Gamma,
        ["blackFloor"] = options.BlackFloor,
        ["pauseForHdr"] = options.PauseForHdr,
        ["restoreOnExit"] = options.RestoreOnExit,
        ["eotfBoost"] = options.EotfBoost,
        ["boostStrength"] = options.BoostStrength,
        ["boostPeak"] = options.BoostPeak,
        ["boostRollOff"] = options.BoostRollOff,
        ["state"] = status.State,
        ["whiteNits"] = status.WhiteNits,
        ["followWindows"] = options.FollowWindows,
        ["paperWhite"] = options.PaperWhite,
        ["paperWhiteState"] = status.PaperWhiteState,
        ["windowsWhiteNits"] = status.WindowsWhiteNits,
    };
}
