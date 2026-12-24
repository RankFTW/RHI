using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

public sealed class NrNexusDllSwapTests : IDisposable
{
    private readonly string _root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),
        "rhi-nrnexus-swap-" + Guid.NewGuid().ToString("N"))).FullName;

    [Fact]
    public void ReplaceFile_UsesSelectedDllAndKeepsPreviousOnFailure()
    {
        var original = Path.Combine(_root, "installed.dll");
        var selected = Path.Combine(_root, "selected.dll");
        File.WriteAllText(original, "previous");
        File.WriteAllText(selected, "requested");

        Assert.ThrowsAny<IOException>(() => NrNexusInstallTransaction.ReplaceFile(
            Path.Combine(_root, "missing.dll"), original, _ => { }));
        Assert.Equal("previous", File.ReadAllText(original));

        using (File.Open(original, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.ThrowsAny<IOException>(() => NrNexusInstallTransaction.ReplaceFile(
                selected, original, _ => { }));
        Assert.Equal("previous", File.ReadAllText(original));

        NrNexusInstallTransaction.ReplaceFile(selected, original, _ => { });
        Assert.Equal("requested", File.ReadAllText(original));
        Assert.Equal("requested", File.ReadAllText(selected));
        Assert.Empty(Directory.EnumerateFiles(_root, "*.rhi-nexus-*"));
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);
}
