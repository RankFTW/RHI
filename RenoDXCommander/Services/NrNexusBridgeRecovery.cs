using System.Security.Cryptography;
using System.Text.Json;

namespace RenoDXCommander.Services;

// The file moves remain in NrNexusInstallTransaction. This journal merely makes their
// exact undo state durable across process termination, using the same adjacent scratch files.
internal sealed class NrNexusBridgeRecovery
{
    internal const string FileName = ".rhi-nexus-bridge-pending.json";
    private sealed record Change(string Destination, string? Before, string? After, bool Remove);
    private sealed record State(string Suffix, bool Committed, List<Change> Changes, List<string> Directories);
    private readonly string _root;
    private State _state;
    private string Journal => Path.Combine(_root, FileName);

    internal NrNexusBridgeRecovery(string root, string suffix)
    {
        _root = Path.GetFullPath(root);
        if (File.Exists(Journal)) throw new IOException("An interrupted NR Nexus Bridge transaction needs recovery.");
        _state = new(suffix, false, [], []);
        Save();
    }

    private NrNexusBridgeRecovery(string root, State state) { _root = root; _state = state; }
    private string Relative(string path)
    {
        string rel = Path.GetRelativePath(_root, path);
        _ = Resolve(rel);
        return rel;
    }
    private string Resolve(string relative)
    {
        var full = FileHelper.SafeCombine(_root, relative) ?? throw new InvalidDataException("Invalid NR Nexus recovery path.");
        for (var current = full; current != null && !current.Equals(_root, StringComparison.OrdinalIgnoreCase); current = Path.GetDirectoryName(current))
            if (Path.Exists(current) && File.GetAttributes(current).HasFlag(FileAttributes.ReparsePoint))
                throw new IOException($"Linked NR Nexus recovery path: {relative}");
        return full;
    }
    private static string? Hash(string path)
    {
        if (!File.Exists(path)) return null;
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }
    private void Save()
    {
        string temp = Journal + ".tmp";
        if ((File.Exists(Journal) && File.GetAttributes(Journal).HasFlag(FileAttributes.ReparsePoint)) ||
            (File.Exists(temp) && File.GetAttributes(temp).HasFlag(FileAttributes.ReparsePoint)))
            throw new IOException("NR Nexus recovery record is linked.");
        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, _state);
            stream.Flush(flushToDisk: true);
        }
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                File.Move(temp, Journal, overwrite: true);
                break;
            }
            catch (Exception ex) when ((ex is UnauthorizedAccessException or IOException) && attempt < 5)
            {
                Thread.Sleep(15 * (attempt + 1));
            }
        }
    }
    internal void DirectoryAdded(string path) { _state.Directories.Add(Relative(path)); Save(); }
    internal void Begin(string path, bool remove = false) { _state.Changes.Add(new(Relative(path), Hash(path), null, remove)); Save(); }
    internal void Prepared(string temporary)
    {
        int last = _state.Changes.Count - 1;
        _state.Changes[last] = _state.Changes[last] with { After = Hash(temporary) ?? throw new IOException("Missing prepared NR Nexus file.") };
        Save();
    }
    internal void Commit() { _state = _state with { Committed = true }; Save(); Finish(); }
    internal void Rollback() => Finish();

    internal static bool HasPending(string root) => File.Exists(Path.Combine(root, FileName));
    internal static void Recover(string root)
    {
        root = Path.GetFullPath(root);
        var journal = Path.Combine(root, FileName);
        if (!File.Exists(journal)) return;
        if (File.GetAttributes(journal).HasFlag(FileAttributes.ReparsePoint)) throw new IOException("NR Nexus recovery record is linked.");
        var state = JsonSerializer.Deserialize<State>(File.ReadAllText(journal)) ?? throw new InvalidDataException("Invalid NR Nexus recovery record.");
        if (!state.Suffix.StartsWith(".rhi-nexus-", StringComparison.Ordinal) || !Guid.TryParseExact(state.Suffix[11..], "N", out _))
            throw new InvalidDataException("Invalid NR Nexus recovery operation.");
        new NrNexusBridgeRecovery(root, state).Finish();
    }
    private void Finish()
    {
        foreach (var change in _state.Changes.AsEnumerable().Reverse())
        {
            string dest = Resolve(change.Destination), old = Resolve(change.Destination + _state.Suffix + ".old"),
                next = Resolve(change.Destination + _state.Suffix + ".new");
            if (!_state.Committed)
            {
                string? current = Hash(dest), previous = Hash(old);
                if (previous != null)
                {
                    if (previous != change.Before || (current != null && current != change.After && current != change.Before))
                        throw new IOException($"NR Nexus recovery conflict at {dest}. Original file kept at {old}.");
                    File.Move(old, dest, overwrite: true);
                }
                else if (change.Before == null)
                {
                    if (current != null && current != change.After) throw new IOException($"NR Nexus recovery conflict at {dest}.");
                    if (current != null) File.Delete(dest);
                }
                else if (current != change.Before)
                    throw new IOException($"NR Nexus original file is missing or changed: {dest}.");
            }
            else File.Delete(old);
            File.Delete(next);
        }
        if (!_state.Committed)
            foreach (string relative in _state.Directories.AsEnumerable().Reverse())
            {
                string dir = Resolve(relative);
                if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
            }
        File.Delete(Journal + ".tmp");
        File.Delete(Journal);
    }
}
