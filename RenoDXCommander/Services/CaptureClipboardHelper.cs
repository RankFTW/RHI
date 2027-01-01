// CaptureClipboardHelper.cs — copies snipped videos (.mp4) and snipped HDR/SDR screenshots (.png)
// to the Windows clipboard so users can Ctrl+V directly into Discord, Explorer, or browsers.

using System.Runtime.InteropServices;
using System.Text;
using Windows.Graphics.Imaging;

namespace RenoDXCommander.Services;

internal static class CaptureClipboardHelper
{
    private const uint CF_HDROP = 15;
    private const uint GMEM_MOVEABLE = 0x0002;
    private const uint CF_DIB = 8;

    public static async Task<bool> CopyFileToClipboardAsync(IntPtr owner, string filePath,
        bool alsoCopyPngBytes = false, bool includeFileDrop = true)
    {
        if (owner == IntPtr.Zero || string.IsNullOrWhiteSpace(filePath)) return false;
        try
        {
            byte[]? png = null, dib = null;
            if (alsoCopyPngBytes)
            {
                png = await File.ReadAllBytesAsync(filePath);
                // File-backed snips already offer a pasteable file. Clipboard-only snips
                // must also work in apps that only request a standard Windows bitmap.
                if (!includeFileDrop)
                    dib = await Task.Run(() => BuildDibAsync(png));
            }
            if (!includeFileDrop && dib == null) return false;

            byte[]? drop = null;
            if (includeFileDrop)
            {
                if (!File.Exists(filePath)) return false;
                // DROPFILES header followed by a double-null-terminated Unicode path.
                drop = new byte[checked(20 + (filePath.Length + 2) * 2)];
                drop[0] = 20;
                drop[16] = 1;
                Encoding.Unicode.GetBytes(filePath, drop.AsSpan(20));
            }

            for (int attempt = 0; !OpenClipboard(owner); attempt++)
            {
                if (attempt == 9)
                {
                    CrashReporter.Log($"[CaptureClipboardHelper] Clipboard busy ({Marshal.GetLastWin32Error()})");
                    return false;
                }
                await Task.Delay(25);
            }
            try
            {
                if (!EmptyClipboard())
                {
                    CrashReporter.Log($"[CaptureClipboardHelper] EmptyClipboard failed ({Marshal.GetLastWin32Error()})");
                    return false;
                }
                bool copied = drop != null && Publish(CF_HDROP, drop);
                if (png != null)
                    copied |= Publish(RegisterClipboardFormatW("PNG"), png);
                if (dib != null)
                    return Publish(CF_DIB, dib);
                return copied;
            }
            finally { CloseClipboard(); }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[CaptureClipboardHelper] Failed to copy '{filePath}' — {ex.Message}");
            return false;
        }
    }

    internal static async Task<byte[]> BuildDibAsync(byte[] png)
    {
        using var stream = new MemoryStream(png, writable: false).AsRandomAccessStream();
        var decoder = await BitmapDecoder.CreateAsync(BitmapDecoder.PngDecoderId, stream);
        var data = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight,
            new BitmapTransform(), ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
        var pixels = data.DetachPixelData();
        int width = checked((int)decoder.PixelWidth), height = checked((int)decoder.PixelHeight);
        int stride = checked(width * 4);
        if (pixels.Length != checked(stride * height))
            throw new InvalidDataException("Unexpected snip bitmap size.");

        // CF_DIB starts with BITMAPINFOHEADER (no BMP file header). Positive height
        // denotes bottom-up scanlines, with each 32-bit pixel already DWORD aligned.
        var dib = new byte[checked(40 + pixels.Length)];
        BitConverter.TryWriteBytes(dib.AsSpan(), 40);
        BitConverter.TryWriteBytes(dib.AsSpan(4), width);
        BitConverter.TryWriteBytes(dib.AsSpan(8), height);
        BitConverter.TryWriteBytes(dib.AsSpan(12), (ushort)1);
        BitConverter.TryWriteBytes(dib.AsSpan(14), (ushort)32);
        BitConverter.TryWriteBytes(dib.AsSpan(20), pixels.Length);
        for (int row = 0; row < height; row++)
            Buffer.BlockCopy(pixels, row * stride, dib, 40 + (height - row - 1) * stride, stride);
        return dib;
    }

    private static bool Publish(uint format, byte[] data)
    {
        if (format == 0 || data.Length == 0) return false;
        IntPtr handle = GlobalAlloc(GMEM_MOVEABLE, (UIntPtr)data.Length);
        try
        {
            if (handle == IntPtr.Zero) return false;
            IntPtr ptr = GlobalLock(handle);
            if (ptr == IntPtr.Zero) return false;
            try { Marshal.Copy(data, 0, ptr, data.Length); }
            finally { GlobalUnlock(handle); }
            if (SetClipboardData(format, handle) == IntPtr.Zero) return false;
            handle = IntPtr.Zero; // Ownership transferred to Windows.
            return true;
        }
        finally
        {
            if (handle != IntPtr.Zero)
            {
                CrashReporter.Log($"[CaptureClipboardHelper] Clipboard format {format} failed ({Marshal.GetLastWin32Error()})");
                GlobalFree(handle);
            }
        }
    }

    [DllImport("user32.dll", SetLastError = true)] private static extern bool OpenClipboard(IntPtr hWndNewOwner);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool CloseClipboard();
    [DllImport("user32.dll", SetLastError = true)] private static extern bool EmptyClipboard();
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetClipboardData(uint uFormat, IntPtr hMem);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterClipboardFormatW(string lpszFormat);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr GlobalAlloc(uint uFlags, UIntPtr dwBytes);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr GlobalLock(IntPtr hMem);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GlobalUnlock(IntPtr hMem);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr GlobalFree(IntPtr hMem);
}
