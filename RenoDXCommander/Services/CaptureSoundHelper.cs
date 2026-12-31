// CaptureSoundHelper.cs — plays a clean, lightweight in-memory "ding" chime when a screenshot snip,
// snipped video, or Instant Replay finishes saving. Zero external audio assets needed.

using System.Runtime.InteropServices;

namespace RenoDXCommander.Services;

internal static class CaptureSoundHelper
{
    private const uint SND_ASYNC = 0x0001;
    private const uint SND_NODEFAULT = 0x0002;
    private const uint SND_MEMORY = 0x0004;

    private static readonly byte[] DingWav = BuildChimeWav(880.0, 1318.51, 210);
    private static readonly byte[] OffWav  = BuildChimeWav(523.25, 392.0, 180);

    /// <summary>Plays a gentle completion / armed ding asynchronously (non-blocking).</summary>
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

    /// <summary>Plays a softer lower-pitched chime when toggling Instant Replay off.</summary>
    public static void PlayOff()
    {
        try
        {
            PlaySound(OffWav, IntPtr.Zero, SND_MEMORY | SND_ASYNC | SND_NODEFAULT);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[CaptureSoundHelper] PlayOff failed — {ex.Message}");
        }
    }

    private static byte[] BuildChimeWav(double f1, double f2, int durationMs)
    {
        const int sampleRate = 44100;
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

        // Soft two-harmonic bell chime with fast attack and exponential decay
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
