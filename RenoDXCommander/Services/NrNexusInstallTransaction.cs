using System.Text;

namespace RenoDXCommander.Services;

/// <summary>
/// File-level undo for one Nexus install. Backups and prepared copies stay beside
/// the destination, so replacement works even when RHI and the game are on different volumes.
/// Only paths actually touched by this transaction are restored or removed.
/// </summary>
internal sealed class NrNexusInstallTransaction : InstallFileTransaction
{
    private readonly NrNexusBridgeRecovery? _journal;

    internal NrNexusInstallTransaction(Action<string> log, string? bridgeRoot = null) : base(log, "nexus")
    {
        if (bridgeRoot != null) _journal = new(bridgeRoot, Suffix);
    }

    protected override void BeforeDirectory(string path) => _journal?.DirectoryAdded(path);
    protected override void BeforeReplace(string path) => _journal?.Begin(path);
    protected override void AfterPrepare(string temporary) => _journal?.Prepared(temporary);
    protected override void BeforeRemove(string path) => _journal?.Begin(path, remove: true);

    public override void Commit()
    {
        if (_journal != null) _journal.Commit();
        else base.Commit();
    }

    public override void Rollback()
    {
        if (_journal != null) _journal.Rollback();
        else base.Rollback();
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

    internal void WriteText(string destination, string content)
        => Replace(destination, temporary => File.WriteAllText(temporary, content, new UTF8Encoding(false)));

    internal void WriteBytes(string destination, byte[] content)
        => Replace(destination, temporary => File.WriteAllBytes(temporary, content));

    public void WriteMarker(string destination, string version, string? pinned)
        => Replace(destination, temporary => File.WriteAllLines(temporary,
            [$"version={version}", $"pinned={pinned}"], new UTF8Encoding(false)));
}
