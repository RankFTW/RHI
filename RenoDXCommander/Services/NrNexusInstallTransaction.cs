using System.Text;

namespace RenoDXCommander.Services;

/// <summary>
/// File-level undo for one Nexus install. Backups and prepared copies stay beside
/// the destination, so replacement works even when RHI and the game are on different volumes.
/// Only paths actually touched by this transaction are restored or removed.
/// </summary>
internal sealed class NrNexusInstallTransaction
{
    private readonly List<(string Destination, string? Backup)> _changes = [];
    private readonly List<string> _prepared = [];
    private readonly List<string> _directories = [];
    private readonly string _suffix = ".rhi-nexus-" + Guid.NewGuid().ToString("N");
    private readonly NrNexusBridgeRecovery? _journal;
    private readonly Action<string> log;
    internal NrNexusInstallTransaction(Action<string> log, string? bridgeRoot = null)
    {
        this.log = log;
        if (bridgeRoot != null) _journal = new(bridgeRoot, _suffix);
    }

    private void EnsureDirectory(string path)
    {
        if (Directory.Exists(path)) return;
        var parent = Path.GetDirectoryName(path);
        if (parent != null) EnsureDirectory(parent);
        _journal?.DirectoryAdded(path);
        Directory.CreateDirectory(path);
        _directories.Add(path);
    }


    internal static void ReplaceFile(string source, string destination, Action<string> log)
    {
        var tx = new NrNexusInstallTransaction(log);
        try { tx.Copy(source, destination); }
        catch (Exception installFailure)
        {
            try { tx.Rollback(); }
            catch (Exception rollbackFailure)
            { throw new AggregateException("NR Nexus DLL replacement and rollback failed.", installFailure, rollbackFailure); }
            throw;
        }
        tx.Commit();
    }

    public void Copy(string source, string destination)
        => Replace(destination, temporary => File.Copy(source, temporary));

    internal void WriteText(string destination, string content)
        => Replace(destination, temporary => File.WriteAllText(temporary, content, new UTF8Encoding(false)));

    internal void WriteBytes(string destination, byte[] content)
        => Replace(destination, temporary => File.WriteAllBytes(temporary, content));

    public void WriteMarker(string destination, string version, string? pinned)
        => Replace(destination, temporary => File.WriteAllLines(temporary,
            [$"version={version}", $"pinned={pinned}"], new UTF8Encoding(false)));

    private void Replace(string destination, Action<string> prepare)
    {
        EnsureDirectory(Path.GetDirectoryName(destination)!);
        var temporary = destination + _suffix + ".new";
        _prepared.Add(temporary);
        _journal?.Begin(destination);
        prepare(temporary); // A failed copy does not touch the previous installed file.
        _journal?.Prepared(temporary);
        if (Directory.Exists(destination)) throw new IOException($"NR Nexus destination is a directory: {destination}");
        var hadPrevious = File.Exists(destination);
        if (hadPrevious) TakeAside(destination);
        File.Move(temporary, destination);
        if (!hadPrevious) _changes.Add((destination, null));
    }

    public void Remove(string destination)
    {
        if (File.Exists(destination)) { _journal?.Begin(destination, remove: true); TakeAside(destination); }
    }

    private void TakeAside(string destination)
    {
        string? backup = null;
        if (File.Exists(destination))
        {
            backup = destination + _suffix + ".old";
            File.Move(destination, backup);
        }
        _changes.Add((destination, backup));
    }

    public void Commit()
    {
        if (_journal != null) { _journal.Commit(); return; }
        foreach (var (_, backup) in _changes)
            if (backup != null) DeleteScratch(backup);
        foreach (var path in _prepared) DeleteScratch(path);
    }

    public void Rollback()
    {
        if (_journal != null) { _journal.Rollback(); return; }
        var failures = new List<Exception>();
        for (int i = _changes.Count - 1; i >= 0; --i)
        {
            var (destination, backup) = _changes[i];
            try
            {
                if (backup != null) File.Move(backup, destination, overwrite: true);
                else File.Delete(destination);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log($"[NrNexusInstallTransaction] Restore failed for '{destination}'; backup: '{backup}' — {ex.Message}");
                failures.Add(ex);
            }
        }
        foreach (var path in _prepared) DeleteScratch(path);
        foreach (var directory in _directories.AsEnumerable().Reverse())
        {
            try { if (Directory.Exists(directory) && !Directory.EnumerateFileSystemEntries(directory).Any()) Directory.Delete(directory); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { log($"[NrNexusInstallTransaction] Couldn't remove empty directory '{directory}' — {ex.Message}"); }
        }
        if (failures.Count > 0) throw new AggregateException("NR Nexus rollback failed; backup files were retained.", failures);
    }

    private void DeleteScratch(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { log($"[NrNexusInstallTransaction] Couldn't remove transaction file '{path}' — {ex.Message}"); }
    }
}
