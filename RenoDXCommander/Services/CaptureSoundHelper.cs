using System.Runtime.InteropServices;

namespace RenoDXCommander.Services;

internal static class CaptureSoundHelper
{
    private const uint SND_ASYNC = 0x0001;
    private const uint SND_NODEFAULT = 0x0002;
    private const uint SND_MEMORY = 0x0004;

    private static readonly byte[] DingWav = BuildChimeWav(880.0, 1318.51, 210);
    private static readonly byte[] OffWav  = BuildChimeWav(523.25, 392.0, 180);

    private static readonly byte[] StartWav = BuildChimeWav(659.25, 987.77, 300, sequential: true);
    private static readonly byte[] StopWav = BuildChimeWav(659.25, 440.0, 340, sequential: true);

    public static void PlayDing() => Play(DingWav);
    public static void PlayOff() => Play(OffWav);
    public static void PlayRecordingStarted() => Play(StartWav);
    public static void PlayRecordingStopped() => Play(StopWav);

    private static void Play(byte[] wav)
    {
        try
        {
            if (!PlaySound(wav, IntPtr.Zero, SND_MEMORY | SND_ASYNC | SND_NODEFAULT))
                CrashReporter.Log("[CaptureSoundHelper] Could not play capture sound.");
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[CaptureSoundHelper] Playback failed — {ex.Message}");
        }
    }

    private static byte[] BuildChimeWav(double f1, double f2, int durationMs, bool sequential = false)
    {
        const int sampleRate = 44100;
        int samples = sampleRate * durationMs / 1000;
        int dataBytes = samples * 2; // 16-bit mono PCM
        // WinMM reads asynchronously. Keep the static buffers at fixed addresses.
        var wav = GC.AllocateArray<byte>(44 + dataBytes, pinned: true);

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

        // Two successive notes for recording, a single bell for snips and replay.
        int secondNote = sampleRate * 120 / 1000;
        for (int i = 0; i < samples; i++)
        {
            bool second = sequential && i >= secondNote;
            double t = (double)(second ? i - secondNote : i) / sampleRate;
            double env = Math.Min(1.0, t / 0.005) * Math.Exp(-t * 16.0);
            double sig;
            if (sequential)
            {
                int end = second ? samples : secondNote;
                env *= Math.Min(1.0, (end - i) / (sampleRate * 0.02));
                sig = Math.Sin(2.0 * Math.PI * (second ? f2 : f1) * t);
            }
            else
            {
                sig = 0.65 * Math.Sin(2.0 * Math.PI * f1 * t)
                    + 0.35 * Math.Sin(2.0 * Math.PI * f2 * t);
            }
            short pcm = (short)Math.Clamp(Math.Round(sig * env * 12000.0), short.MinValue, short.MaxValue);
            bw.Write(pcm);
        }
        return wav;
    }

    [DllImport("winmm.dll", SetLastError = true)]
    private static extern bool PlaySound(byte[] pszSound, IntPtr hmod, uint fdwSound);
}
