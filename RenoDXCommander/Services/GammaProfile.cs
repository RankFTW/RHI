using System.Buffers.Binary;
using System.Text;

namespace RenoDXCommander.Services;

public sealed record GammaOptions(bool Enabled = false, double Gamma = 2.2, double BlackFloor = 0,
    bool PauseForHdr = true, bool RestoreOnExit = true, bool EotfBoost = false,
    int BoostStrength = 50, int BoostPeak = 0, bool BoostRollOff = true,
    bool FollowWindows = true, int PaperWhite = 203)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool AnyEnabled => Enabled || EotfBoost;

    internal void Validate()
    {
        if (PaperWhite is < 80 or > 480 || Gamma is not (2.2 or 2.4) || BlackFloor is not (>= 0 and <= 1)
            || BoostStrength is < 0 or > 100 || BoostPeak is not (0 or >= 80 and <= 10000))
            throw new ArgumentOutOfRangeException(nameof(GammaOptions));
    }
}

public sealed record GammaStatus(string State, double WhiteNits = 0,
    string PaperWhiteState = "Windows", double WindowsWhiteNits = 0);

// https://learn.microsoft.com/windows/win32/wcs/display-calibration-mhc
// Stage 3b operates on the encoded HDR signal. Convert PQ to relative linear,
// recover Windows' sRGB code, apply the display gamma and encode back to PQ.
internal static class GammaProfile
{
    internal const int Samples = 4096;
    private const double M1 = 2610d / 16384, M2 = 2523d / 32, C1 = 3424d / 4096,
        C2 = 2413d / 128, C3 = 2392d / 128;

    internal static double Encode(double nits)
    {
        if (nits <= 0) return 0;
        double p = Math.Pow(nits / 10000, M1);
        return Math.Pow((C1 + C2 * p) / (1 + C3 * p), M2);
    }

    private static double Decode(double signal)
    {
        double p = Math.Pow(signal, 1 / M2);
        return 10000 * Math.Pow(Math.Max(0, p - C1) / (C2 - C3 * p), 1 / M1);
    }

    internal static double Correct(double signal, double white, GammaOptions options)
    {
        double linear = Decode(signal) / white;
        if (linear >= 1) return signal;
        double srgb = linear <= 0.0031308 ? linear * 12.92 : 1.055 * Math.Pow(linear, 1 / 2.4) - 0.055;
        return Encode(options.BlackFloor + (white - options.BlackFloor) * Math.Pow(srgb, options.Gamma));
    }

    // Static desktop lift in absolute light. Full strength adds up to 50%.
    // Squared taper joins the unmodified highlights with a matching slope.
    // With roll-off disabled the selected peak acts as a hard limiter.
    internal static double Boost(double nits, double peak, GammaOptions options)
    {
        if (!options.EotfBoost || nits <= 0 || nits >= peak) return nits;
        double headroom = 1 - nits / peak;
        double gain = options.BoostStrength / 200d;
        if (options.BoostRollOff) gain *= headroom * headroom;
        return Math.Min(peak, nits * (1 + gain));
    }

    private static double Compose(double signal, double white, double peak, GammaOptions options)
    {
        if (options.Enabled) signal = Correct(signal, white, options);
        if (!options.EotfBoost || options.BoostStrength == 0) return signal;
        double nits = Decode(signal);
        return nits >= peak ? signal : Encode(Boost(nits, peak, options));
    }

    private static void Check(bool valid)
    {
        if (!valid) throw new InvalidDataException("Unsupported HDR calibration profile");
    }
    private static int Read(ReadOnlySpan<byte> b, int at) => BinaryPrimitives.ReadInt32BigEndian(b[at..]);
    private static void Put(Span<byte> b, int at, int value) => BinaryPrimitives.WriteInt32BigEndian(b[at..], value);

    // Keep shared tags and the source matrix, luminance metadata and per-channel calibration.
    internal static byte[] Build(byte[] source, double white, GammaOptions options)
    {
        options.Validate();
        Check(white is >= 40 and <= 1000);
        Check(source.Length is >= 132 and <= 4194304 && Read(source, 0) == source.Length &&
              source[8] == 4 && source.AsSpan(12, 8).SequenceEqual("mntrRGB "u8) &&
              source.AsSpan(36, 4).SequenceEqual("acsp"u8));
        int count = Read(source, 128);
        Check(count is >= 2 and <= 512 && 132 + count * 12 <= source.Length);
        int mhc = 0, desc = 0;
        for (int i = 132; i < 132 + count * 12; i += 12)
        {
            int offset = Read(source, i + 4), length = Read(source, i + 8);
            Check(offset >= 132 + count * 12 && offset % 4 == 0 && length >= 8 && offset <= source.Length - length);
            var tag = source.AsSpan(i, 4);
            if (tag.SequenceEqual("MHC2"u8)) { Check(mhc == 0); mhc = i; }
            if (tag.SequenceEqual("desc"u8)) { Check(desc == 0); desc = i; }
            Check(!tag.SequenceEqual("vcgt"u8) && !tag.SequenceEqual("MS00"u8));
        }
        Check(mhc != 0 && desc != 0);
        var original = source.AsSpan(Read(source, mhc + 4), Read(source, mhc + 8));
        Check(original.Length >= 36 && original[..4].SequenceEqual("MHC2"u8)
            && Read(original, 12) >= 0 && Read(original, 16) > Read(original, 12));
        int n = Read(original, 8), matrix = Read(original, 20);
        Check(n == 0 || n is >= 2 and <= Samples);
        Check(matrix == 0 || matrix >= 36 && matrix <= original.Length - 48);
        int start = (source.Length + 3) & ~3;
        int table = matrix == 0 ? 36 : 84;
        int stride = 8 + Samples * 4;
        int size = table + 3 * stride;
        double peak = options.BoostPeak == 0 ? Read(original, 16) / 65536d : options.BoostPeak;
        if (options.EotfBoost) Check(peak is >= 80 and <= 10000);
        string title = options.Enabled ? FormattableString.Invariant($"RHI SDR Gamma {options.Gamma:F1} ({white:F0} nits)") : "RHI";
        if (options.EotfBoost) title += $" EOTF Boost {options.BoostStrength}%";
        byte[] label = Encoding.BigEndianUnicode.GetBytes(title);
        var output = new byte[(start + size + 28 + label.Length + 3) & ~3];
        source.CopyTo(output, 0);
        Put(output, 0, output.Length);
        output.AsSpan(84, 16).Clear(); // ICC ID unspecified, never reuse the source ID
        Put(output, desc + 4, start + size);
        Put(output, desc + 8, 28 + label.Length);
        var text = output.AsSpan(start + size);
        "mluc"u8.CopyTo(text);
        Put(text, 8, 1);
        Put(text, 12, 12);
        "enUS"u8.CopyTo(text[16..]);
        Put(text, 20, label.Length);
        Put(text, 24, 28);
        label.CopyTo(text[28..]);
        Put(output, mhc + 4, start);
        Put(output, mhc + 8, size);
        var tagOut = output.AsSpan(start, size);
        original[..20].CopyTo(tagOut);
        Put(tagOut, 8, Samples);
        if (matrix != 0)
        {
            Put(tagOut, 20, 36);
            original.Slice(matrix, 48).CopyTo(tagOut[36..]);
        }
        var curve = new double[Samples];
        for (int i = 0; i < Samples; i++) curve[i] = Compose((double)i / (Samples - 1), white, peak, options);
        for (int channel = 0; channel < 3; channel++)
        {
            int index = 24 + channel * 4, from = Read(original, index), to = table + channel * stride;
            if (n != 0)
            {
                Check(from >= 36 && from <= original.Length - 8 - n * 4 && original.Slice(from, 4).SequenceEqual("sf32"u8));
                for (int j = 0; j < n; j++) Check(Read(original, from + 8 + j * 4) is >= 0 and <= 65536);
            }
            Put(tagOut, index, to);
            "sf32"u8.CopyTo(tagOut[to..]);
            for (int i = 0; i < Samples; i++)
            {
                double value = curve[i] * 65536;
                if (n != 0)
                {
                    double pos = curve[i] * (n - 1);
                    int left = Math.Min((int)pos, n - 2);
                    int a = Read(original, from + 8 + left * 4), b = Read(original, from + 12 + left * 4);
                    value = a + (pos - left) * (b - a);
                }
                Put(tagOut, to + 8 + i * 4, (int)Math.Round(value));
            }
        }
        return output;
    }
}
