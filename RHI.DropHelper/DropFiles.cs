using System;
using System.IO;

namespace RHI.DropHelper;

/// <summary>
/// Saves dropped files into the watch folder (Downloads by default), where RHI picks them up. Never deletes or
/// overwrites a file that's already there: the dropped file can be that very file.
/// </summary>
internal static class DropFiles
{
    /// <summary>Copies <paramref name="source"/> into <paramref name="folder"/>. Returns the path RHI will see.</summary>
    public static string Save(string source, string folder, Action<string> noteSaved)
    {
        var full = Path.GetFullPath(source);
        var dest = Path.Combine(Path.GetFullPath(folder), Path.GetFileName(full));
        if (string.Equals(full, dest, StringComparison.OrdinalIgnoreCase) || SameContent(full, dest))
        {
            Announce(dest, noteSaved);
            return dest;
        }
        dest = FreePath(dest);
        noteSaved(dest);
        File.Copy(full, dest, overwrite: false);
        return dest;
    }

    /// <summary>Saves a finished download as <paramref name="fileName"/>. Returns the path RHI will see.</summary>
    public static string Save(byte[] content, string fileName, string folder, Action<string> noteSaved)
    {
        var dest = Path.Combine(Path.GetFullPath(folder), fileName);
        if (File.Exists(dest) && new FileInfo(dest).Length == content.LongLength
            && File.ReadAllBytes(dest).AsSpan().SequenceEqual(content))
        {
            Announce(dest, noteSaved);
            return dest;
        }
        dest = FreePath(dest);
        noteSaved(dest);
        using var file = new FileStream(dest, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        file.Write(content);
        return dest;
    }

    /// <summary>
    /// Makes RHI's folder watcher see a file that's already there: it's renamed and straight back. If the rename is
    /// refused (file in use) nothing changes.
    /// </summary>
    private static void Announce(string path, Action<string> noteSaved)
    {
        noteSaved(path);
        var aside = path + ".rhidrop";
        File.Move(path, aside, overwrite: false);
        for (int attempt = 0; ; attempt++)
        {
            try { File.Move(aside, path, overwrite: false); return; }
            catch (IOException) when (attempt < 20) { System.Threading.Thread.Sleep(100); } // a virus scanner holds it
        }
    }

    /// <summary><paramref name="path"/>, or "name (1).ext" and so on when it's taken (as browsers do; RHI ignores the suffix).</summary>
    internal static string FreePath(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path)) return path;
        var folder = Path.GetDirectoryName(path)!;
        var name = Path.GetFileNameWithoutExtension(path);
        var ext = Path.GetExtension(path);
        for (int i = 1; ; i++)
        {
            var candidate = Path.Combine(folder, $"{name} ({i}){ext}");
            if (!File.Exists(candidate) && !Directory.Exists(candidate)) return candidate;
        }
    }

    private static bool SameContent(string a, string b)
    {
        if (!File.Exists(b) || new FileInfo(a).Length != new FileInfo(b).Length) return false;
        using var fa = File.OpenRead(a);
        using var fb = File.OpenRead(b);
        return System.Security.Cryptography.SHA256.HashData(fa).AsSpan()
            .SequenceEqual(System.Security.Cryptography.SHA256.HashData(fb));
    }
}
