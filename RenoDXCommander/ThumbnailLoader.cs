// ThumbnailLoader.cs -- small picture thumbnails without keeping the whole file in memory.
// A BitmapImage with UriSource keeps the file's encoded bytes for as long as the image lives (so it can
// decode again), even with DecodePixelWidth: a page of 24 3440x1440 PNG screenshots held ~330 MB in the
// RHI overlay (Dec 2026). This decodes the picture scaled down off the UI thread and hands WinUI only the
// small bitmap. Used by the overlay's and Spotlight's screenshot thumbnails.

using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using RenoDXCommander.Services;
using Windows.Graphics.Imaging;

namespace RenoDXCommander;

internal static class ThumbnailLoader
{
    // A few at a time: each decode reads its whole file once
    private static readonly SemaphoreSlim Gate = new(3);

    // Thread-safe bounded LRU cache of decoded BGRA8 pixel bytes (NEVER cache SoftwareBitmapSource
    // directly: WinUI 3 DependencyObjects cannot be shared across Image controls / windows).
    private const int MaxCacheEntries = 64;
    private const long MaxCacheBytes = 48L * 1024 * 1024;
    private sealed record CachedPixels(byte[] Bytes, int Width, int Height);
    private static readonly object CacheLock = new();
    private static readonly Dictionary<(string Path, long Ticks, int Width), CachedPixels> Cache = new();
    private static readonly LinkedList<(string Path, long Ticks, int Width)> CacheOrder = new();
    private static long _cacheBytes;

    /// <summary>
    /// Shows <paramref name="path"/> in <paramref name="image"/>, decoded at most <paramref name="width"/>
    /// pixels wide. Must be called on the UI thread. Returns false (and logs) when the picture can't be read.
    /// </summary>
    public static async Task<bool> LoadAsync(Image image, string path, int width, CancellationToken ct = default)
    {
        if (ct.IsCancellationRequested) return false;

        long ticks;
        try
        {
            ticks = await Task.Run(() =>
            {
                try { return File.GetLastWriteTimeUtc(path).Ticks; }
                catch (Exception) { return 0L; }
            }, ct).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        if (ct.IsCancellationRequested) return false;
        var cacheKey = (path.ToLowerInvariant(), ticks, width);

        CachedPixels? cached = null;
        if (ticks != 0)
        {
            lock (CacheLock)
            {
                Cache.TryGetValue(cacheKey, out cached);
            }
        }

        if (cached != null)
        {
            return await ApplyPixelsAsync(image, path, cached, ct).ConfigureAwait(true);
        }

        SoftwareBitmap? bitmap;
        try
        {
            await Gate.WaitAsync(ct).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            return false;
        }

        try
        {
            if (ct.IsCancellationRequested) return false;
            bitmap = await Task.Run(() => DecodeAsync(path, width), ct).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            return false;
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
            if (ct.IsCancellationRequested) return false;

            if (ticks != 0 && bitmap.PixelWidth > 0 && bitmap.PixelHeight > 0)
            {
                try
                {
                    var bytes = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
                    bitmap.CopyToBuffer(bytes.AsBuffer());
                    var entry = new CachedPixels(bytes, bitmap.PixelWidth, bitmap.PixelHeight);
                    lock (CacheLock)
                    {
                        if (!Cache.ContainsKey(cacheKey) && bytes.Length <= MaxCacheBytes)
                        {
                            Cache[cacheKey] = entry;
                            CacheOrder.AddLast(cacheKey);
                            _cacheBytes += bytes.Length;
                            while (CacheOrder.Count > MaxCacheEntries || _cacheBytes > MaxCacheBytes)
                            {
                                var oldest = CacheOrder.First!.Value;
                                CacheOrder.RemoveFirst();
                                if (Cache.Remove(oldest, out var evicted))
                                    _cacheBytes -= evicted.Bytes.Length;
                            }
                        }
                    }
                }
                catch (Exception) { /* best-effort cache */ }
            }

            var source = new SoftwareBitmapSource();
            await source.SetBitmapAsync(bitmap);
            if (!ct.IsCancellationRequested) image.Source = source;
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

    private static async Task<bool> ApplyPixelsAsync(Image image, string path, CachedPixels cached, CancellationToken ct)
    {
        SoftwareBitmap? bmp = null;
        try
        {
            bmp = SoftwareBitmap.CreateCopyFromBuffer(
                cached.Bytes.AsBuffer(), BitmapPixelFormat.Bgra8, cached.Width, cached.Height, BitmapAlphaMode.Premultiplied);
            var source = new SoftwareBitmapSource();
            await source.SetBitmapAsync(bmp);
            if (!ct.IsCancellationRequested) image.Source = source;
            return true;
        }
        catch (Exception ex) when (ex is COMException or ArgumentException or InvalidOperationException)
        {
            CrashReporter.Log($"[ThumbnailLoader.ApplyPixelsAsync] '{Path.GetFileName(path)}' — {ex.GetType().Name}: {ex.Message}");
            return false;
        }
        finally
        {
            bmp?.Dispose();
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
            // Linear downscale is 3-4x faster than Fant on 4K/ultrawide HDR screenshots and sharp at thumb sizes
            transform.InterpolationMode = BitmapInterpolationMode.Linear;
        }
        // Bgra8 premultiplied is what SoftwareBitmapSource takes; 16-bit / HDR pictures are converted to sRGB
        return await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, transform,
                                                    ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.ColorManageToSRgb);
    }
}
