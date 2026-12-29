// CaptureClipboardHelper.cs — copies snipped videos (.mp4) and snipped HDR/SDR screenshots (.png)
// to the Windows clipboard so users can Ctrl+V directly into Discord, Explorer, or browsers.

using System.Runtime.InteropServices;
using System.Text;

namespace RenoDXCommander.Services;

internal static class CaptureClipboardHelper
{
    private const uint CF_HDROP = 15;
    private const uint GMEM_MOVEABLE = 0x0002;
    private const uint GMEM_ZEROINIT = 0x0040;

    /// <summary>
    /// Copies <paramref name="filePath"/> to the Windows clipboard as CF_HDROP (file drop).
    /// When <paramref name="alsoCopyPngBytes"/> is true, also places the raw PNG bytes under the
    /// registered "PNG" clipboard format so image-paste targets preserve 16-bit HDR PNG cICP metadata.
    /// </summary>
    public static bool CopyFileToClipboard(string filePath, bool alsoCopyPngBytes = false, bool includeFileDrop = true)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) return false;
        try
        {
            byte[]? pngBytes = alsoCopyPngBytes ? File.ReadAllBytes(filePath) : null;
            for (int attempt = 0; attempt < 5; attempt++)
            {
                if (OpenClipboard(IntPtr.Zero)) break;
                Thread.Sleep(25);
                if (attempt == 4) return false;
            }
            try
            {
                EmptyClipboard();

                // 1. CF_HDROP: DROPFILES (20 bytes) + UTF-16LE path + double null terminator
                if (includeFileDrop)
                {
                    byte[] pathBytes = Encoding.Unicode.GetBytes(filePath + "\0\0");
                    int dropSize = 20 + pathBytes.Length;
                    IntPtr hDrop = GlobalAlloc(GMEM_MOVEABLE | GMEM_ZEROINIT, (UIntPtr)dropSize);
                    if (hDrop != IntPtr.Zero)
                    {
                        IntPtr ptr = GlobalLock(hDrop);
                        if (ptr != IntPtr.Zero)
                        {
                            try
                            {
                                Marshal.WriteInt32(ptr, 0, 20);  // pFiles offset
                                Marshal.WriteInt32(ptr, 16, 1);  // fWide = TRUE (UTF-16)
                                Marshal.Copy(pathBytes, 0, ptr + 20, pathBytes.Length);
                            }
                            finally { GlobalUnlock(hDrop); }
                        }
                        if (SetClipboardData(CF_HDROP, hDrop) == IntPtr.Zero)
                            GlobalFree(hDrop);
                    }
                }

                // 2. Registered "PNG" format with exact file bytes (preserves HDR cICP chunk)
                if (pngBytes is { Length: > 0 })
                {
                    uint pngFmt = RegisterClipboardFormatW("PNG");
                    if (pngFmt != 0)
                    {
                        IntPtr hPng = GlobalAlloc(GMEM_MOVEABLE, (UIntPtr)pngBytes.Length);
                        if (hPng != IntPtr.Zero)
                        {
                            IntPtr ptr = GlobalLock(hPng);
                            if (ptr != IntPtr.Zero)
                            {
                                try { Marshal.Copy(pngBytes, 0, ptr, pngBytes.Length); }
                                finally { GlobalUnlock(hPng); }
                            }
                            if (SetClipboardData(pngFmt, hPng) == IntPtr.Zero)
                                GlobalFree(hPng);
                        }
                    }
                }
                return true;
            }
            finally { CloseClipboard(); }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[CaptureClipboardHelper] Failed to copy '{filePath}' — {ex.Message}");
            return false;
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
