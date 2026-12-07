using System.Buffers;
using System.IO;

namespace RenoDXCommander.Services;

/// <summary>
/// Shared file-write utilities with built-in retry logic for transient IO failures.
/// </summary>
public static class FileHelper
{
    /// <summary>
    /// Joins <paramref name="baseDir"/> with a relative path taken from an archive entry or a
    /// saved record, and returns the full path only if it stays inside <paramref name="baseDir"/>.
    /// Returns null for rooted paths or paths that escape with "..", so a crafted archive
    /// can't write (or a tampered record delete) files outside the target folder.
    /// </summary>
    public static string? SafeCombine(string baseDir, string? relativePath)
    {
        if (string.IsNullOrWhiteSpace(baseDir) || string.IsNullOrWhiteSpace(relativePath))
            return null;

        var rel = relativePath.Replace('/', Path.DirectorySeparatorChar);
        if (Path.IsPathRooted(rel))
            return null;

        var root = Path.GetFullPath(baseDir);
        if (!root.EndsWith(Path.DirectorySeparatorChar))
            root += Path.DirectorySeparatorChar;

        var full = Path.GetFullPath(Path.Combine(root, rel));
        return full.StartsWith(root, StringComparison.OrdinalIgnoreCase) && full.Length > root.Length
            ? full
            : null;
    }

    /// <summary>
    /// Writes <paramref name="content"/> to <paramref name="path"/> with up to 3 attempts.
    /// On transient <see cref="IOException"/>, retries immediately without blocking.
    /// On non-IOException or final failure, logs via <see cref="CrashReporter"/> using
    /// <paramref name="callerTag"/> and returns without throwing.
    /// </summary>
    /// <param name="path">Destination file path.</param>
    /// <param name="content">Text content to write.</param>
    /// <param name="callerTag">
    /// Context string for log messages, e.g. "ModInstallService.SaveDb".
    /// </param>
    public static void WriteAllTextWithRetry(string path, string content, string callerTag)
        => WriteAllTextWithRetry(path, content, callerTag, File.WriteAllText);

    /// <summary>
    /// Internal overload that accepts a write delegate for testability.
    /// </summary>
    internal static void WriteAllTextWithRetry(string path, string content, string callerTag, Action<string, string> writeAction)
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                writeAction(path, content);
                return;
            }
            catch (IOException ex) when (attempt < 2)
            {
                // Log and retry immediately — no Thread.Sleep to avoid blocking UI thread
                CrashReporter.Log($"[{callerTag}] IO retry {attempt + 1}: {ex.Message}");
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[{callerTag}] Failed to write file — {ex.Message}");
                return;
            }
        }
    }

    /// <summary>
    /// Atomically writes <paramref name="content"/> to <paramref name="path"/> by first
    /// writing a <c>.tmp</c> file in the same directory and then renaming it over the target.
    /// This ensures a forced kill mid-write cannot leave a corrupt (zero-length or partial)
    /// JSON file — the final file either keeps its previous contents or gets the new ones.
    /// On any failure the caller is notified via <see cref="CrashReporter"/> but no exception
    /// is thrown.
    /// </summary>
    /// <param name="path">Destination file path.</param>
    /// <param name="content">Text content to write.</param>
    /// <param name="callerTag">Context string for log messages.</param>
    public static void WriteAllTextAtomic(string path, string content, string callerTag)
    {
        var tmp = path + ".tmp";
        try
        {
            var dir = Path.GetDirectoryName(path);
            if (dir != null) Directory.CreateDirectory(dir);
            File.WriteAllText(tmp, content);
            File.Move(tmp, path, overwrite: true);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[{callerTag}] Atomic write failed — {ex.GetType().Name}: {ex.Message}");
            // Clean up the orphaned .tmp so it doesn't confuse future reads
            try { if (File.Exists(tmp)) File.Delete(tmp); }
            catch (Exception cleanEx) when (cleanEx is IOException or UnauthorizedAccessException)
            {
                CrashReporter.Log($"[{callerTag}] Temp cleanup failed — {cleanEx.Message}");
            }
        }
    }

    /// <summary>
    /// Writes a staged file (download or archive entry) to <paramref name="path"/> through <c>path.tmp</c> and
    /// moves it into place only when complete, so a failed or cut-off write never leaves a partial file that a
    /// later <c>File.Exists</c> check would accept. <paramref name="expectedLength"/> &gt; 0 is checked.
    /// Throws on failure (the temp file is removed; an existing file at <paramref name="path"/> is kept).
    /// </summary>
    public static async Task WriteStreamAtomicAsync(Func<Stream> open, string path, long expectedLength = -1)
    {
        var tmp = path + ".tmp";
        try
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            using (var src = open())
            using (var dst = File.Create(tmp))
                await src.CopyToAsync(dst).ConfigureAwait(false);
            var len = new FileInfo(tmp).Length;
            if (expectedLength > 0 && len != expectedLength)
                throw new IOException($"'{Path.GetFileName(path)}' was written as {len} of {expectedLength} bytes");
            File.Move(tmp, path, overwrite: true);
        }
        catch
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { CrashReporter.Log($"[FileHelper.WriteStreamAtomicAsync] Couldn't delete '{tmp}' — {ex.Message}"); }
            throw;
        }
    }

    /// <summary><see cref="WriteStreamAtomicAsync"/> for bytes already in memory.</summary>
    public static Task WriteBytesAtomicAsync(string path, byte[] bytes)
        => WriteStreamAtomicAsync(() => new MemoryStream(bytes, writable: false), path, bytes.LongLength);

    /// <summary>
    /// Compares two files byte-for-byte using pooled 64 KB chunks (no LOH allocation) and returns
    /// false immediately on length mismatch or first differing chunk.
    /// </summary>
    public static bool FilesAreEqual(string pathA, string pathB)
    {
        var fa = new FileInfo(pathA);
        var fb = new FileInfo(pathB);
        if (!fa.Exists || !fb.Exists || fa.Length != fb.Length) return false;
        if (fa.Length == 0) return true;

        const int ChunkSize = 64 * 1024;
        var bufA = ArrayPool<byte>.Shared.Rent(ChunkSize);
        var bufB = ArrayPool<byte>.Shared.Rent(ChunkSize);
        try
        {
            using var fsA = File.OpenRead(pathA);
            using var fsB = File.OpenRead(pathB);
            while (true)
            {
                int readA = ReadFullChunk(fsA, bufA, ChunkSize);
                int readB = ReadFullChunk(fsB, bufB, ChunkSize);
                if (readA != readB) return false;
                if (readA == 0) return true;
                if (!bufA.AsSpan(0, readA).SequenceEqual(bufB.AsSpan(0, readB)))
                    return false;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(bufA);
            ArrayPool<byte>.Shared.Return(bufB);
        }
    }

    private static int ReadFullChunk(Stream stream, byte[] buffer, int count)
    {
        int total = 0;
        while (total < count)
        {
            int n = stream.Read(buffer, total, count - total);
            if (n == 0) break;
            total += n;
        }
        return total;
    }

    /// <summary>
    /// Streams up to <paramref name="maxBytes"/> from <paramref name="path"/> in 64 KB pooled chunks
    /// and returns true if any byte sequence in <paramref name="sequences"/> appears (using SIMD Span.IndexOf
    /// with overlap across chunk boundaries). Zero LOH allocation.
    /// </summary>
    public static bool FileContainsAnySequence(string path, ReadOnlySpan<byte[]> sequences, long maxBytes = long.MaxValue)
    {
        if (sequences.IsEmpty) return false;
        int maxSeqLen = 0;
        for (int i = 0; i < sequences.Length; i++)
            if (sequences[i].Length > maxSeqLen) maxSeqLen = sequences[i].Length;
        if (maxSeqLen == 0) return false;

        int overlap = maxSeqLen - 1;
        const int ReadSize = 64 * 1024;
        var buf = ArrayPool<byte>.Shared.Rent(ReadSize + overlap);
        try
        {
            using var fs = File.OpenRead(path);
            long remaining = Math.Min(fs.Length, maxBytes);
            int carry = 0;
            while (remaining > 0)
            {
                int toRead = (int)Math.Min(ReadSize, remaining);
                int read = fs.Read(buf, carry, toRead);
                if (read == 0) break;
                remaining -= read;

                var window = buf.AsSpan(0, carry + read);
                for (int i = 0; i < sequences.Length; i++)
                {
                    var seq = sequences[i];
                    if (seq.Length > 0 && window.IndexOf(seq) >= 0)
                        return true;
                }

                carry = Math.Min(overlap, window.Length);
                if (carry > 0)
                    window[^carry..].CopyTo(buf);
            }
            return false;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buf);
        }
    }

    /// <summary>
    /// Streams up to <paramref name="maxBytes"/> from <paramref name="path"/> in 64 KB pooled chunks and
    /// returns true iff <paramref name="requiredCaseSensitive"/> appears (exact bytes) AND at least one
    /// lowercase ASCII marker in <paramref name="anyLowerAsciiCaseInsensitive"/> appears (ASCII case-insensitive).
    /// Replaces multi-MB <c>File.ReadAllBytes</c> + <c>Encoding.ASCII.GetString</c> LOH scans.
    /// </summary>
    public static bool FileContainsAsciiMarkers(
        string path,
        byte[] requiredCaseSensitive,
        byte[][] anyLowerAsciiCaseInsensitive,
        long maxBytes = long.MaxValue)
    {
        int maxLen = requiredCaseSensitive.Length;
        foreach (var m in anyLowerAsciiCaseInsensitive)
            if (m.Length > maxLen) maxLen = m.Length;
        if (maxLen == 0) return false;

        int overlap = maxLen - 1;
        const int ReadSize = 64 * 1024;
        var buf = ArrayPool<byte>.Shared.Rent(ReadSize + overlap);
        try
        {
            using var fs = File.OpenRead(path);
            long remaining = Math.Min(fs.Length, maxBytes);
            int carry = 0;
            bool foundRequired = false;
            bool foundAny = anyLowerAsciiCaseInsensitive.Length == 0;

            while (remaining > 0)
            {
                int toRead = (int)Math.Min(ReadSize, remaining);
                int read = fs.Read(buf, carry, toRead);
                if (read == 0) break;
                remaining -= read;

                var window = buf.AsSpan(0, carry + read);
                if (!foundRequired && window.IndexOf(requiredCaseSensitive) >= 0)
                    foundRequired = true;
                if (!foundAny)
                {
                    for (int i = 0; i < anyLowerAsciiCaseInsensitive.Length; i++)
                    {
                        if (ContainsAsciiIgnoreCase(window, anyLowerAsciiCaseInsensitive[i]))
                        {
                            foundAny = true;
                            break;
                        }
                    }
                }
                if (foundRequired && foundAny) return true;

                carry = Math.Min(overlap, window.Length);
                if (carry > 0)
                    window[^carry..].CopyTo(buf);
            }
            return false;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buf);
        }
    }

    private static bool ContainsAsciiIgnoreCase(ReadOnlySpan<byte> haystack, ReadOnlySpan<byte> lowerAsciiNeedle)
    {
        int nLen = lowerAsciiNeedle.Length;
        if (nLen == 0 || haystack.Length < nLen) return false;
        byte firstLower = lowerAsciiNeedle[0];
        byte firstUpper = firstLower is >= (byte)'a' and <= (byte)'z' ? (byte)(firstLower - 32) : firstLower;

        int pos = 0;
        int limit = haystack.Length - nLen;
        while (pos <= limit)
        {
            int rel = firstUpper != firstLower
                ? haystack.Slice(pos, limit - pos + 1).IndexOfAny(firstLower, firstUpper)
                : haystack.Slice(pos, limit - pos + 1).IndexOf(firstLower);
            if (rel < 0) return false;
            int idx = pos + rel;

            bool match = true;
            for (int j = 1; j < nLen; j++)
            {
                byte b = haystack[idx + j];
                byte expected = lowerAsciiNeedle[j];
                if (b == expected) continue;
                if (expected is >= (byte)'a' and <= (byte)'z' && b == (byte)(expected - 32)) continue;
                match = false;
                break;
            }
            if (match) return true;
            pos = idx + 1;
        }
        return false;
    }
}
