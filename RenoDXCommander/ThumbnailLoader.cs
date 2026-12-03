// ThumbnailLoader.cs -- small picture thumbnails without keeping the whole file in memory.
// A BitmapImage with UriSource keeps the file's encoded bytes for as long as the image lives (so it can
// decode again), even with DecodePixelWidth: a page of 24 3440x1440 PNG screenshots held ~330 MB in the
// RHI overlay (Dec 2026). This decodes the picture scaled down off the UI thread and hands WinUI only the
// small bitmap. Used by the overlay's and Spotlight's screenshot thumbnails.

using System.Runtime.InteropServices;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using RenoDXCommander.Services;
using Windows.Graphics.Imaging;

namespace RenoDXCommander;

internal static class ThumbnailLoader
{
    // A few at a time: each decode reads its whole file once
    private static readonly SemaphoreSlim Gate = new(3);

    /// <summary>
    /// Shows <paramref name="path"/> in <paramref name="image"/>, decoded at most <paramref name="width"/>
    /// pixels wide. Must be called on the UI thread. Returns false (and logs) when the picture can't be read.
    /// </summary>
    public static async Task<bool> LoadAsync(Image image, string path, int width)
    {
        SoftwareBitmap? bitmap;
        await Gate.WaitAsync().ConfigureAwait(true);
        try
        {
            bitmap = await Task.Run(() => DecodeAsync(path, width)).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException
                                       or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            // e.g. some HDR .jxr files, or a file deleted / still being written
            CrashReporter.Log($"[ThumbnailLoader.LoadAsync] '{Path.GetFileName(path)}' — {ex.GetType().Name}: {ex.Message}");
            return false;
        }
        finally
        {
            Gate.Release();
        }

        try
        {
            var source = new SoftwareBitmapSource();
            await source.SetBitmapAsync(bitmap);
            image.Source = source;
            return true;
        }
        catch (Exception ex) when (ex is COMException or ArgumentException or InvalidOperationException)
        {
            CrashReporter.Log($"[ThumbnailLoader.LoadAsync] '{Path.GetFileName(path)}' could not be shown — {ex.GetType().Name}: {ex.Message}");
            return false;
        }
        finally
        {
            bitmap.Dispose();
        }
    }

    private static async Task<SoftwareBitmap> DecodeAsync(string path, int width)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
                                        1 << 16, FileOptions.Asynchronous);
        using var stream = file.AsRandomAccessStream();
        var decoder = await BitmapDecoder.CreateAsync(stream);
        var transform = new BitmapTransform();
        uint w = decoder.PixelWidth, h = decoder.PixelHeight;
        if (width > 0 && w > width)
        {
            transform.ScaledWidth = (uint)width;
            transform.ScaledHeight = Math.Max(1u, (uint)Math.Round(h * (double)width / w));
            transform.InterpolationMode = BitmapInterpolationMode.Fant;
        }
        // Bgra8 premultiplied is what SoftwareBitmapSource takes; 16-bit / HDR pictures are converted to sRGB
        return await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, transform,
                                                    ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.ColorManageToSRgb);
    }
}
