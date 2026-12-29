namespace RenoDXCommander.Services;

/// <summary>Same-volume replacements for a package install. Mutate each destination only once.
/// Roll back in reverse order, retaining recovery files if a restore itself fails.</summary>
internal class InstallFileTransaction(Action<string> log, string component)
{
    private readonly List<(string Destination, string? Backup)> _changes = [];
    private readonly List<string> _prepared = [];
    private readonly List<string> _directories = [];
    protected readonly string Suffix = ".rhi-" + component + "-" + Guid.NewGuid().ToString("N");

    // Journal hooks run before the corresponding filesystem mutation.
    protected virtual void BeforeDirectory(string path) { }
    protected virtual void BeforeReplace(string path) { }
    protected virtual void AfterPrepare(string temporary) { }
    protected virtual void BeforeRemove(string path) { }

    private void EnsureDirectory(string path)
    {
        if (Directory.Exists(path)) return;
        var parent = Path.GetDirectoryName(path);
        if (parent != null) EnsureDirectory(parent);
        BeforeDirectory(path);
        Directory.CreateDirectory(path);
        _directories.Add(path);
    }


    public void Copy(string source, string destination)
        => Replace(destination, temporary => File.Copy(source, temporary));

    public void Replace(string destination, Action<string> prepare)
    {
        EnsureDirectory(Path.GetDirectoryName(destination)!);
        var temporary = destination + Suffix + ".new";
        _prepared.Add(temporary);
        BeforeReplace(destination);
        prepare(temporary); // A failed copy does not touch the previous installed file.
        AfterPrepare(temporary);
        if (Directory.Exists(destination)) throw new IOException($"Install destination is a directory: {destination}");
        var hadPrevious = File.Exists(destination);
        if (hadPrevious) TakeExisting(destination);
        File.Move(temporary, destination);
        if (!hadPrevious) Created(destination);
    }

    public void Remove(string destination)
    {
        if (File.Exists(destination))
        {
            BeforeRemove(destination);
            TakeExisting(destination);
        }
    }

    // For legacy editors that must operate on the real file in the game directory.
    public void ProtectInPlace(string path)
    {
        if (!File.Exists(path)) { Created(path); return; }
        var backup = path + Suffix + ".old";
        File.Copy(path, backup);
        _changes.Add((path, backup));
    }

    public void Created(string path) => _changes.Add((path, null));

    // Caller may have verified a dangling link that File.Exists cannot see.
    public void TakeExisting(string path)
    {
        var backup = path + Suffix + ".old";
        File.Move(path, backup);
        _changes.Add((path, backup));
    }

    public virtual void Commit()
    {
        foreach (var (_, backup) in _changes)
            if (backup != null) DeleteScratch(backup);
        foreach (var path in _prepared) DeleteScratch(path);
    }

    public virtual void Rollback()
    {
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
                log($"[InstallFileTransaction] Restore failed for '{destination}'; backup: '{backup}' — {ex.Message}");
                failures.Add(ex);
            }
        }
        foreach (var path in _prepared) DeleteScratch(path);
        foreach (var directory in _directories.AsEnumerable().Reverse())
        {
            try { if (Directory.Exists(directory) && !Directory.EnumerateFileSystemEntries(directory).Any()) Directory.Delete(directory); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { log($"[InstallFileTransaction] Couldn't remove empty directory '{directory}' — {ex.Message}"); }
        }
        if (failures.Count > 0) throw new AggregateException("Install rollback failed; backup files were retained.", failures);
    }

    private void DeleteScratch(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { log($"[InstallFileTransaction] Couldn't remove transaction file '{path}' — {ex.Message}"); }
    }
}
