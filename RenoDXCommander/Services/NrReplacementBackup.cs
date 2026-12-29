using System.Text.Json;
using System.Security.Cryptography;
using System.Text;
using RenoDXCommander.Models;

namespace RenoDXCommander.Services;

// A replacement only backs up the previous NR method's recorded/touched files.
// The backup stays available if restoration fails, rather than silently losing the old install.
internal sealed class NrReplacementBackup
{
    private sealed record Entry(string Path, string Backup, string OriginalHash, string? RemovedHash = null);
    internal sealed record Selection(string Method, string? Addon, string? Nr, bool Cost);
    private sealed record State(Selection Previous, List<Entry> Files);
    internal Selection Previous { get; private set; } = null!;
    private static string Hash(string path)
    {
        if (!File.Exists(path)) return "";
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }
    private static string Folder(string game) => RhiPaths.Combine("nr-replacement", Convert.ToHexString(SHA256.HashData(
        Encoding.UTF8.GetBytes(Path.GetFullPath(game).TrimEnd(Path.DirectorySeparatorChar).ToUpperInvariant()))));
    internal static NrReplacementBackup? Open(string game)
    {
        var root = Folder(game);
        CleanupCompleted(root);
        var journal = Path.Combine(root, "files.json");
        if (!File.Exists(journal)) return null;
        var state = JsonSerializer.Deserialize<State>(File.ReadAllText(journal)) ?? throw new InvalidDataException("Invalid previous NR record.");
        var result = new NrReplacementBackup(root) { Previous = state.Previous };
        result._entries.AddRange(state.Files);
        return result;
    }
    private void Save()
    {
        string journal = Path.Combine(_folder, "files.json");
        string temp = journal + ".tmp";
        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, new State(Previous, _entries));
            stream.Flush(flushToDisk: true);
        }
        File.Move(temp, journal, overwrite: true);
    }
    internal void MarkRemoved()
    {
        for (int i = 0; i < _entries.Count; i++) _entries[i] = _entries[i] with { RemovedHash = Hash(_entries[i].Path) };
        Save();
    }
    private readonly string _folder;
    private readonly List<Entry> _entries = [];
    private NrReplacementBackup(string folder)
    {
        _folder = Directory.CreateDirectory(folder).FullName;
    }

    internal static NrReplacementBackup Capture(string game, Selection previous, string addonFolder,
        IEnumerable<string> knownPaths)
    {
        string root = Folder(game);
        if (Open(game) != null) throw new IOException("A previous NR replacement still needs to be recovered.");
        var backup = new NrReplacementBackup(root) { Previous = previous };
        var manifest = RhiInstallManifest.Read(game, out var state);
        if (state is RhiInstallManifest.ReadStatus.Corrupt or RhiInstallManifest.ReadStatus.Unreadable)
            throw new IOException("The previous NR installation record could not be read.");
        var recorded = manifest?.Components.GetValueOrDefault(previous.Method)?.Files ?? [];
        var paths = recorded.SelectMany(rel => new[] { FileHelper.SafeCombine(addonFolder, rel), FileHelper.SafeCombine(game, rel) })
            .OfType<string>().Concat(knownPaths).Append(Path.Combine(game, RhiInstallManifest.FileName));
        // An aborted capture never publishes files.json. A subsequent attempt uses its own directory.
        string attempt = Directory.CreateDirectory(Path.Combine(root, "capture-" + Guid.NewGuid().ToString("N"))).FullName;
        foreach (var path in paths.Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
                throw new IOException($"The previous NR file is linked: {path}");
            string target = Path.Combine(attempt, backup._entries.Count.ToString("D4") + ".bak");
            File.Copy(path, target);
            backup._entries.Add(new(path, target, Hash(target)));
        }
        backup.Save();
        return backup;
    }

    internal void ValidateBackups()
    {
        foreach (var entry in _entries)
        {
            if (!File.Exists(entry.Backup) || Hash(entry.Backup) != entry.OriginalHash)
                throw new IOException($"NR replacement backup is missing or corrupt: {entry.Path}. Backup: {entry.Backup}");
        }
    }

    internal void Restore()
    {
        ValidateBackups();
        foreach (var entry in _entries)
        {
            string current = Hash(entry.Path);
            if (current != "" && current != entry.OriginalHash && current != entry.RemovedHash)
                throw new IOException($"File changed after NR replacement: {entry.Path}. Backup: {_folder}");
            if (File.Exists(entry.Path) && File.GetAttributes(entry.Path).HasFlag(FileAttributes.ReparsePoint))
                throw new IOException($"Cannot restore linked file {entry.Path}. Backup: {_folder}");
        }
        var tx = new NrNexusInstallTransaction(CrashReporter.Log);
        try
        {
            foreach (var entry in _entries) tx.Copy(entry.Backup, entry.Path);
        }
        catch
        {
            tx.Rollback();
            throw;
        }
        tx.Commit();
    }

    internal void Complete()
    {
        // Atomically retire the active recovery journal before deleting any backup.
        // A crash or cleanup error leaves only a completed journal, never a rollback candidate.
        string completed = Path.Combine(_folder, "completed-" + Guid.NewGuid().ToString("N") + ".json");
        File.Move(Path.Combine(_folder, "files.json"), completed);
        CleanupCompleted(_folder);
    }

    private static void CleanupCompleted(string root)
    {
        if (!Directory.Exists(root)) return;
        foreach (string journal in Directory.EnumerateFiles(root, "completed-*.json"))
        {
            try
            {
                var state = JsonSerializer.Deserialize<State>(File.ReadAllText(journal))
                    ?? throw new InvalidDataException("Invalid completed NR record.");
                foreach (var entry in state.Files) File.Delete(entry.Backup);
                foreach (var directory in state.Files.Select(e => Path.GetDirectoryName(e.Backup)!).Distinct(StringComparer.OrdinalIgnoreCase))
                    if (directory != root && Directory.Exists(directory) && !Directory.EnumerateFileSystemEntries(directory).Any())
                        Directory.Delete(directory);
                File.Delete(journal);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                CrashReporter.Log($"[NrReplacementBackup] Completed backup cleanup will retry: {journal} - {ex.Message}");
            }
        }
        if (Directory.Exists(root) && !Directory.EnumerateFileSystemEntries(root).Any())
            try { Directory.Delete(root); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { CrashReporter.Log($"[NrReplacementBackup] Could not remove empty backup folder {root}: {ex.Message}"); }
    }
}
