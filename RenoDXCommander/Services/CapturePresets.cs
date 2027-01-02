using static RenoDXCommander.Services.CaptureProtocol;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.Services;

internal static class CapturePresets
{
    internal const string Balanced = "Balanced", Custom = "Custom";
    internal sealed record Profile(string Name, int Height, int Fps, int Mbps, string Codec, string Hdr, string Audio);

    private static readonly Profile[] Profiles =
    [
        new("Performance", 1080, 60, 20, CodecHevc, HdrAuto, AudioAac192),
        new(Balanced, 1440, 60, 40, CodecAv1, HdrAuto, AudioAac192),
        new("HighQuality", 0, 60, 80, CodecAv1, HdrAuto, AudioFlac),
        new("Ultra", 0, 120, 120, CodecAv1, HdrAuto, AudioFlac),
        new("Sharing", 1080, 60, 12, CodecH264, HdrTonemap, AudioAac192),
    ];

    internal static readonly string[] Names = [.. Profiles.Select(p => p.Name), Custom];
    internal static readonly int[] Bitrates = [12, 20, 40, 60, 80, 100, 120];
    internal static string[] BitrateLabels => Bitrates.Select(b => $"{b} Mbps").ToArray();
    internal static Profile? Find(string name) => Profiles.FirstOrDefault(p => p.Name == name);

    internal static bool TryNormalize(string? raw, out string name)
    {
        var match = Names.FirstOrDefault(n => n.Equals(raw?.Trim(), StringComparison.OrdinalIgnoreCase));
        name = match ?? Custom;
        return match != null;
    }

    internal static string Tip => L("Applies to recording and Instant Replay. RHI uses a compatible encoder when needed. Changing a quality setting selects Custom.");

    internal static string[] Labels => Names.Select(name => name switch
    {
        "Performance" => L("Performance"),
        Balanced => L("Balanced (recommended)"),
        "HighQuality" => L("High Quality"),
        "Ultra" => L("Ultra"),
        "Sharing" => L("Sharing"),
        _ => L("Custom"),
    }).ToArray();

    internal static string Description(string name, int mbps)
    {
        string purpose = name switch
        {
            "Performance" => L("Lower recording load at 1080p and 60 fps."),
            Balanced => L("Up to 1440p at 60 fps for everyday recording."),
            "HighQuality" => L("Native resolution at 60 fps with lossless audio."),
            "Ultra" => L("Native resolution at 120 fps with lossless audio."),
            "Sharing" => L("Smaller 1080p clips with HDR converted to SDR for sharing."),
            _ => L("Adjust the video and audio settings individually."),
        };
        return purpose + " " + L("About {0} MB/min plus audio.", (int)Math.Round(mbps * 7.5));
    }

    // Keep the preferred codec in settings. A different GPU may be available on the next launch.
    internal static CaptureStartOptions ResolveEncoder(CaptureStartOptions options, CaptureCapabilities? caps)
    {
        if (options.Preset == Custom || caps == null || caps.Codecs.Count == 0) return options;
        bool Available(string codec) => caps.Codecs.Contains(codec, StringComparer.OrdinalIgnoreCase);
        bool SupportsHdr(string codec) => codec == CodecAv1 ? caps.Av1Hdr10Supported
            : codec == CodecHevc && caps.Hdr10Supported;
        string[] order = [options.Codec, CodecHevc, CodecAv1, CodecH264];
        var codec = options.HdrMode == HdrAuto
            ? order.FirstOrDefault(c => Available(c) && SupportsHdr(c)) : null;
        codec ??= order.FirstOrDefault(Available);
        if (codec == null) return options;
        return options with
        {
            Codec = codec,
            HdrMode = options.HdrMode == HdrAuto && !SupportsHdr(codec) ? HdrTonemap : options.HdrMode,
        };
    }
}
