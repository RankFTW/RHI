using System.Security.Cryptography;

namespace RenoDXCommander.Services;

internal interface IGammaDisplay
{
    double White();
    string Current();
    byte[] Read(string name);
    void Install(GammaLease lease, byte[] bytes);
    void Select(string expected, string next, GammaLease? resume = null);
    void Remove(GammaLease lease);
}

internal sealed record GammaLease(string Original, string Name, string Hash, double White, double Gamma, double Floor,
    bool Paused = false, bool GammaEnabled = true, bool Boost = false, int Strength = 50, int Peak = 0, bool RollOff = true)
{
    internal bool Matches(GammaOptions options, double white) =>
        GammaEnabled == options.Enabled && Boost == options.EotfBoost &&
        (!GammaEnabled || (White == white && Gamma == options.Gamma && Floor == options.BlackFloor)) &&
        (!Boost || (Strength == options.BoostStrength && Peak == options.BoostPeak && RollOff == options.BoostRollOff));
}
internal sealed record GammaEntry(GammaOptions Options, GammaLease? Lease = null, string? Baseline = null, bool Suspended = false,
    WhiteLease? White = null)
{
    internal bool NeedsWork => Options.AnyEnabled || Lease != null || !Options.FollowWindows || White != null;
}

internal static class GammaEngine
{
    internal static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    internal static bool Pause(GammaOptions options, string mode, bool hdrGame) =>
        mode == "Never" || (mode != "Always" && options.PauseForHdr && hdrGame);

    // All operations for a display run serially. A durable lease precedes the first OS write.
    // Save after cleanup so an interrupted install or restore is repeatable at next startup.
    internal static GammaStatus Update(IGammaDisplay display, GammaEntry entry, bool hdr, bool pause,
        bool exiting, Action<GammaEntry> save, bool gameFocused = false)
    {
        var requested = entry.Options;
        // A game override controls SDR gamma only. Never carry desktop boost into a game.
        var options = gameFocused ? requested with { EotfBoost = false } : requested;
        if (gameFocused && !requested.Enabled) pause = true;
        string active = requested.EotfBoost && gameFocused ? "GammaOnly" : "Active";
        bool off = !requested.AnyEnabled || (exiting && (requested.RestoreOnExit || !requested.FollowWindows || requested.EotfBoost || entry.Lease?.Boost == true));
        if (entry.Suspended && !off) return new("ProfileChanged");
        bool apply = !off && hdr && !pause;
        var lease = entry.Lease;
        if (exiting && !off) return new("Unchanged");
        if (lease == null && !apply) return new(off ? "Off" : hdr ? "Paused" : "HdrOff");
        string current = display.Current();
        double white = apply ? display.White() : 0;
        if (lease != null)
        {
            if (!ColorProfileService.Generated(lease.Name) || ColorProfileService.Generated(lease.Original))
                throw new InvalidDataException("Invalid recovery data");
            if (Same(lease.Name, current))
            {
                if (apply && lease.Matches(options, white))
                {
                    if (lease.Paused) save(entry with { Lease = lease with { Paused = false } });
                    return new(active, white);
                }
                display.Select(lease.Name, lease.Original);
                current = display.Current();
                if (Same(current, lease.Name)) throw new IOException("Restore pending");
                // Keep the verified profile associated across focus changes. Switching
                // the default is enough, no need to regenerate and reinstall it on every Alt+Tab.
                if (!off && hdr && pause && Same(current, lease.Original))
                {
                    save(entry with { Lease = lease with { Paused = true } });
                    return new("Paused");
                }
            }
            else if (Same(current, lease.Original) && !off && hdr)
            {
                if (!lease.Paused)
                {
                    // The user selected their original profile in Windows.
                    display.Remove(lease);
                    save(entry with { Lease = null, Suspended = true });
                    return new("ProfileChanged");
                }
                if (pause) return new("Paused");
                if (lease.Matches(options, white))
                {
                    display.Select(lease.Original, lease.Name, lease);
                    if (!Same(display.Current(), lease.Name)) throw new IOException("Resume pending");
                    save(entry with { Lease = lease with { Paused = false } });
                    return new(active, white);
                }
            }
            display.Remove(lease);
            entry = entry with { Lease = null, Baseline = requested.AnyEnabled ? lease.Original : null };
            save(entry);
        }
        if (off) return new("Off");
        if (entry.Baseline != null && !Same(current, entry.Baseline))
        {
            save(entry with { Lease = null, Suspended = true });
            return new("ProfileChanged");
        }
        if (!apply) return new(hdr ? "Paused" : "HdrOff");
        if (string.IsNullOrWhiteSpace(current) || ColorProfileService.Generated(current))
            throw new InvalidDataException("Original calibration unavailable");

        var bytes = GammaProfile.Build(display.Read(current), white, options);
        var next = new GammaLease(current, $"RHI-Gamma-{Guid.NewGuid():N}.icc",
            Convert.ToHexString(SHA256.HashData(bytes)), white, options.Gamma, options.BlackFloor,
            GammaEnabled: options.Enabled, Boost: options.EotfBoost, Strength: options.BoostStrength,
            Peak: options.BoostPeak, RollOff: options.BoostRollOff);
        save(entry with { Lease = next, Baseline = current });
        try
        {
            display.Install(next, bytes);
            if (!Same(display.Current(), next.Name)) throw new IOException("Windows did not select the profile");
        }
        catch
        {
            if (Same(display.Current(), next.Name)) display.Select(next.Name, current);
            display.Remove(next);
            save(entry);
            throw;
        }
        return new(active, white);
    }
}
