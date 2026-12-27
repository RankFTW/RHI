using System.Text;

namespace RenoDXCommander.Services;

/// <summary>
/// File-level undo for one Nexus install. Backups and prepared copies stay beside
/// the destination, so replacement works even when RHI and the game are on different volumes.
/// Only paths actually touched by this transaction are restored or removed.
/// </summary>
internal sealed class NrNexusInstallTransaction(Action<string> log) : InstallFileTransaction(log, "nexus")
{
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

    public void WriteMarker(string destination, string version, string? pinned)
        => Replace(destination, temporary => File.WriteAllLines(temporary,
            [$"version={version}", $"pinned={pinned}"], new UTF8Encoding(false)));
}
