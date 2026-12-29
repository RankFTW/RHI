namespace RenoDXCommander.Services;

internal interface IWhiteDisplay
{
    uint ReadLevel();
    void WriteLevel(uint expected, uint desired);
}

// Retain exact Windows units for restoration. During a write, both the last confirmed
// level and the requested one may be present if the process is interrupted.
internal sealed record WhiteLease(uint Original, uint Applied, uint Pending = 0);

internal static class PaperWhiteEngine
{
    internal static uint ToLevel(int nits) => checked((uint)((nits * 25 + 1) / 2));

    internal static (string State, double Nits) Update(IWhiteDisplay display, GammaEntry entry,
        bool hdr, bool exiting, Action<GammaEntry> save, bool resuming = false)
    {
        var lease = entry.White;
        var options = entry.Options;
        bool restore = exiting || options.FollowWindows;
        if (!hdr) return (restore && lease != null ? "RestorePending" : "HdrOff", 0);
        if (restore && lease == null) return ("Windows", 0);
        uint current = display.ReadLevel();
        // A reboot can restore the pre-RHI level without letting RHI finish shutdown.
        // Only accept that baseline on startup. Later slider changes still take precedence.
        if (lease != null && current != lease.Applied && current != lease.Pending
            && !(resuming && current == lease.Original))
        {
            // The slider moved independently. Never put an old value back over the new one.
            save(entry with { White = null, Options = options with { FollowWindows = true } });
            return ("ExternalChange", current * 0.08);
        }
        if (current is < 1000 or > 6000) throw new NotSupportedException("SDR level outside Windows slider range");
        uint desired = restore ? lease!.Original : ToLevel(options.PaperWhite);
        if (desired is < 1000 or > 6000) throw new InvalidDataException("Invalid paper white level");
        lease ??= new(current, current);
        if (desired != current && (restore || Math.Abs((long)desired - current) > 1))
        {
            save(entry with { White = lease with { Pending = desired } });
            display.WriteLevel(current, desired);
            current = display.ReadLevel();
            if (Math.Abs((long)current - desired) > (restore ? 0 : 1))
                throw new IOException($"SDR white readback {current}, expected {desired}");
        }
        WhiteLease? confirmed = restore ? null : new(lease.Original, current);
        if (entry.White != confirmed)
            save(entry with { White = confirmed });
        return (restore ? "Windows" : "Manual", current * 0.08);
    }
}
