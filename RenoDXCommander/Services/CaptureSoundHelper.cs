// CaptureSoundHelper.cs — plays a clean, lightweight in-memory "ding" chime when a screenshot snip,
// snipped video, or Instant Replay finishes saving. Zero external audio assets needed.

using System.Runtime.InteropServices;

namespace RenoDXCommander.Services;

internal static class CaptureSoundHelper
{
    private const uint SND_ASYNC = 0x0001;
    private const uint SND_NODEFAULT = 0x0002;
    private const uint SND_MEMORY = 0x0004;

    private static readonly byte[] DingWav = BuildDingWav();

    /// <summary>Plays a gentle completion ding asynchronously (non-blocking).</summary>
    public static void PlayDing()
    {
        try
        {
            PlaySound(DingWav, IntPtr.Zero, SND_MEMORY | SND_ASYNC | SND_NODEFAULT);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[CaptureSoundHelper] PlayDing failed — {ex.Message}");
        }
    }

    private static byte[] BuildDingWav()
    {
        const int sampleRate = 44100;
        const int durationMs = 210;
        int samples = sampleRate * durationMs / 1000;
        int dataBytes = samples * 2; // 16-bit mono PCM
        var wav = new byte[44 + dataBytes];

        using var ms = new MemoryStream(wav);
        using var bw = new BinaryWriter(ms);

        // RIFF / WAVE header
        bw.Write("RIFF"u8);
        bw.Write(36 + dataBytes);
        bw.Write("WAVE"u8);
        bw.Write("fmt "u8);
        bw.Write(16);               // PCM chunk size
        bw.Write((short)1);         // PCM format
        bw.Write((short)1);         // mono
        bw.Write(sampleRate);
        bw.Write(sampleRate * 2);   // byte rate
        bw.Write((short)2);         // block align
        bw.Write((short)16);        // bits per sample
        bw.Write("data"u8);
        bw.Write(dataBytes);

        // Soft two-harmonic bell chime (A5 880 Hz + E6 1318.5 Hz) with fast attack and exponential decay
        const double f1 = 880.0;
        const double f2 = 1318.51;
        for (int i = 0; i < samples; i++)
        {
            double t = (double)i / sampleRate;
            double attack = Math.Min(1.0, t / 0.005);
            double env = attack * Math.Exp(-t * 16.0);
            double sig = 0.65 * Math.Sin(2.0 * Math.PI * f1 * t)
                       + 0.35 * Math.Sin(2.0 * Math.PI * f2 * t);
            short pcm = (short)Math.Clamp(Math.Round(sig * env * 12000.0), short.MinValue, short.MaxValue);
            bw.Write(pcm);
        }
        return wav;
    }

    [DllImport("winmm.dll", SetLastError = true)]
    private static extern bool PlaySound(byte[] pszSound, IntPtr hmod, uint fdwSound);
}
