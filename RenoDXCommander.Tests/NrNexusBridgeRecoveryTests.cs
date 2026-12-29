using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

public class NrNexusBridgeRecoveryTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("rhi-bridge-recovery-").FullName;
    public void Dispose() => Directory.Delete(folder, recursive: true);

    [Fact]
    public void InterruptedCopiesCanBeRecoveredWithoutTransactionObject()
    {
        string old = Path.Combine(folder, "ReShade.ini"), added = Path.Combine(folder, "Carrier", "new.dll");
        File.WriteAllText(old, "player settings");
        var tx = new NrNexusInstallTransaction(_ => { }, folder);
        tx.WriteText(old, "new settings");
        tx.WriteText(added, "bridge file");
        Assert.True(NrNexusBridgeRecovery.HasPending(folder));
        NrNexusBridgeRecovery.Recover(folder);
        Assert.Equal("player settings", File.ReadAllText(old));
        Assert.False(File.Exists(added));
        Assert.False(Directory.Exists(Path.GetDirectoryName(added)));
        Assert.False(NrNexusBridgeRecovery.HasPending(folder));
        NrNexusBridgeRecovery.Recover(folder); // idempotent
    }

    [Fact]
    public void ChangedUserFileIsNotOverwrittenDuringRecovery()
    {
        string old = Path.Combine(folder, "ReShade.ini");
        File.WriteAllText(old, "player settings");
        var tx = new NrNexusInstallTransaction(_ => { }, folder);
        tx.WriteText(old, "new settings");
        File.WriteAllText(old, "player edited after interruption");
        Assert.Throws<IOException>(() => NrNexusBridgeRecovery.Recover(folder));
        Assert.Equal("player edited after interruption", File.ReadAllText(old));
        Assert.True(NrNexusBridgeRecovery.HasPending(folder));
        Assert.Single(Directory.GetFiles(folder, "*.old"));
    }

    [Fact]
    public void CommitRemovesJournalButKeepsNewFiles()
    {
        string old = Path.Combine(folder, "ReShade.ini");
        File.WriteAllText(old, "player settings");
        var tx = new NrNexusInstallTransaction(_ => { }, folder);
        tx.WriteText(old, "new settings");
        tx.Commit();
        Assert.Equal("new settings", File.ReadAllText(old));
        Assert.False(NrNexusBridgeRecovery.HasPending(folder));
        Assert.Single(Directory.GetFiles(folder));
    }
}
