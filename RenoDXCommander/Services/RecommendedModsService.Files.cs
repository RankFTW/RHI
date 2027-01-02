using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using SharpCompress.Archives;
using RenoDXCommander.Models;

namespace RenoDXCommander.Services;

internal sealed partial class RecommendedModsService
{
    private static string Hash(string file)
    {
        using var stream = File.OpenRead(file);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static long CopyLimited(Stream input, Stream output, long limit, CancellationToken token)
    {
        var buffer = new byte[65536];
        long total = 0;
        int count;
        while ((count = input.Read(buffer)) > 0)
        {
            token.ThrowIfCancellationRequested();
            if ((total += count) > limit) throw new InvalidDataException("Package too large.");
            output.Write(buffer, 0, count);
        }
        return total;
    }

    internal static Dictionary<string, string> Extract(string archive, RecommendedMod mod, string stage, CancellationToken token)
    {
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var prefix = mod.ArchiveRoot is "" or "." ? "" : mod.ArchiveRoot.Replace('/', '\\') + "\\";
        var dest = mod.InstallPath is "" or "." ? "" : mod.InstallPath.Replace('/', '\\') + "\\";
        long remaining = 2L * 1024 * 1024 * 1024;
        void ExtractFile(string key, Func<Stream> open)
        {
            token.ThrowIfCancellationRequested();
            var name = key.Replace('/', '\\');
            if (name.EndsWith('\\') || !name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return;
            var relative = dest + name[prefix.Length..];
            if (!RecommendedMod.SafeRelative(relative) || relative.EndsWith(".original", StringComparison.OrdinalIgnoreCase)
                || files.Count >= 20000 || files.ContainsKey(relative))
                throw new InvalidDataException(name);
            var path = FileHelper.SafeCombine(Path.Combine(stage, "files"), relative) ?? throw new InvalidDataException(name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using (var input = open())
            using (var output = new FileStream(path, FileMode.CreateNew))
                remaining -= CopyLimited(input, output, remaining, token);
            files.Add(relative, Hash(path));
        }
        if (mod.Source == "Nexus")
        {
            using var input = File.OpenRead(archive);
            using var package = ArchiveFactory.Open(input);
            if (package.Type is not (SharpCompress.Common.ArchiveType.Zip or SharpCompress.Common.ArchiveType.SevenZip or SharpCompress.Common.ArchiveType.Rar))
                throw new InvalidDataException(mod.Name);
            foreach (var entry in package.Entries)
            {
                if (entry.IsDirectory) continue;
                if (entry.IsEncrypted || entry.LinkTarget != null || entry.Key == null)
                    throw new InvalidDataException(entry.Key);
                ExtractFile(entry.Key, entry.OpenEntryStream);
            }
        }
        else
        {
            using var zip = ZipFile.OpenRead(archive);
            foreach (var entry in zip.Entries) ExtractFile(entry.FullName, entry.Open);
        }
        if (files.Count == 0) throw new InvalidDataException(mod.ArchiveRoot);
        return files;
    }

    // Reject links in the destination tree, including junctions and dangling file links.
    private static string Target(string folder, string relative)
    {
        if (!RecommendedMod.SafeRelative(relative)) throw new InvalidDataException(relative);
        var path = FileHelper.SafeCombine(folder, relative) ?? throw new InvalidDataException(relative);
        for (string? p = path; p != null; p = Path.GetDirectoryName(p))
        {
            var attributes = new FileInfo(p).Attributes;
            if (attributes != (FileAttributes)(-1) && attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException(p);
        }
        return path;
    }

    internal sealed class ExistingFilesConflictException(IReadOnlyList<string> files)
        : IOException(string.Join(", ", files))
    {
        internal IReadOnlyList<string> Files { get; } = files;
    }

    // Move the previous build (and any confirmed overwritten unmanaged files) aside until the new receipt commits.
    internal static void Commit(string folder, string record, string stage, Receipt? old, Receipt? next, bool overwriteExisting = false)
    {
        var owned = new Dictionary<string, string>(old?.Files ?? [], StringComparer.OrdinalIgnoreCase);
        var backups = new Dictionary<string, string>();
        var written = new List<string>();
        var conflicts = new List<string>();
        Directory.CreateDirectory(Path.GetDirectoryName(record)!);
        foreach (var (relative, hash) in owned)
        {
            var path = Target(folder, relative);
            if (File.Exists(path) && Hash(path) != hash) throw new IOException(path);
        }
        foreach (var relative in next?.Files.Keys.AsEnumerable() ?? [])
        {
            var path = Target(folder, relative);
            if (Directory.Exists(path))
                throw new IOException(path);
            if (!owned.ContainsKey(relative) && (File.Exists(path) || File.Exists(path + ".original")))
            {
                if (!overwriteExisting) conflicts.Add(relative);
            }
        }
        if (conflicts.Count > 0)
            throw new ExistingFilesConflictException(conflicts);
        var temp = record + "." + Guid.NewGuid().ToString("N");
        try
        {
            if (next != null) File.WriteAllText(temp, JsonSerializer.Serialize(next, Json));
            foreach (var (relative, hash) in owned)
            {
                var path = Target(folder, relative);
                if (!File.Exists(path)) continue;
                var backup = path + "." + Guid.NewGuid().ToString("N") + ".bak";
                File.Move(path, backup);
                backups.Add(path, backup);
                if (Hash(backup) != hash) throw new IOException(path);
            }
            foreach (var relative in next?.Files.Keys.AsEnumerable() ?? [])
            {
                var path = Target(folder, relative);
                if (overwriteExisting && !owned.ContainsKey(relative) && File.Exists(path))
                {
                    var backup = path + "." + Guid.NewGuid().ToString("N") + ".bak";
                    File.Move(path, backup);
                    backups.Add(path, backup);
                }
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                using var source = File.OpenRead(FileHelper.SafeCombine(Path.Combine(stage, "files"), relative)!);
                using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
                written.Add(path);
                source.CopyTo(output);
            }
            if (next == null) File.Delete(record);
            else File.Move(temp, record, true);
        }
        catch
        {
            foreach (var path in written) TryCleanup(() => File.Delete(path));
            foreach (var (path, backup) in backups) TryCleanup(() => File.Move(backup, path));
            TryCleanup(() => File.Delete(temp));
            throw;
        }
        foreach (var backup in backups.Values) TryCleanup(() => File.Delete(backup));
    }

    private static void TryCleanup(Action cleanup)
    {
        try { cleanup(); }
        catch (Exception ex) { CrashReporter.Log($"[RecommendedMods.Cleanup] {ex.Message}"); }
    }
}
