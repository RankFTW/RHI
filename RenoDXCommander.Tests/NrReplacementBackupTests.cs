using System.Security.Cryptography;
using System.Text;
using RenoDXCommander.Services;
using RenoDXCommander.Models;
using Xunit;

namespace RenoDXCommander.Tests;

public class NrReplacementBackupTests : IDisposable
{
    private readonly string game = Directory.CreateTempSubdirectory("rhi-nr-replacement-").FullName;
    private string Root => Path.Combine(TestEnvironment.DataDir, "nr-replacement",
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(game)
            .TrimEnd(Path.DirectorySeparatorChar).ToUpperInvariant()))));
    private string First => Path.Combine(game, "first.dll");
    private string Second => Path.Combine(game, "second.dll");
    private NrReplacementBackup Capture() => NrReplacementBackup.Capture(game, new("Uplift", null, null, false), game, [First, Second]);
    private void CreateOriginals()
    {
        File.WriteAllText(First, "first original");
        File.WriteAllText(Second, "second original");
    }
    private string[] Backups() => Directory.GetFiles(Root, "*.bak", SearchOption.AllDirectories).Order().ToArray();
    public void Dispose()
    {
        Directory.Delete(game, recursive: true);
        if (Directory.Exists(Root)) Directory.Delete(Root, recursive: true);
    }

    [Fact]
    public void InterruptedCaptureCanRetryWithoutManualCleanup()
    {
        CreateOriginals();
        using (File.Open(Second, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.ThrowsAny<IOException>(() => Capture());
        Assert.Single(Backups()); // first copy succeeded before failure
        Assert.False(File.Exists(Path.Combine(Root, "files.json")));
        Assert.Null(NrReplacementBackup.Open(game)); // fresh object, as after process exit
        var next = Capture();
        Assert.NotNull(NrReplacementBackup.Open(game));
        File.Delete(First);
        File.Delete(Second);
        next.MarkRemoved();
        NrReplacementBackup.Open(game)!.Restore();
        Assert.Equal("first original", File.ReadAllText(First));
        Assert.Equal("second original", File.ReadAllText(Second));
        next.Complete();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MissingOrCorruptSecondBackupDoesNotRestoreFirstDestination(bool corrupt)
    {
        CreateOriginals();
        var backup = Capture();
        File.Delete(First);
        File.Delete(Second);
        backup.MarkRemoved();
        var paths = Backups();
        Assert.Equal(2, paths.Length);
        if (corrupt) File.WriteAllText(paths[1], "corrupt");
        else File.Delete(paths[1]);
        var failure = Assert.Throws<IOException>(() => NrReplacementBackup.Open(game)!.Restore());
        Assert.Contains(Second, failure.Message);
        Assert.False(File.Exists(First));
        Assert.False(File.Exists(Second));
        Assert.True(File.Exists(paths[0]));
        Assert.NotNull(NrReplacementBackup.Open(game));
    }

    [Fact]
    public void PartialCleanupAfterCommitPreservesSuccessfulInstallAndConverterOnReopen()
    {
        CreateOriginals();
        var backup = Capture();
        File.Delete(First);
        File.Delete(Second);
        backup.MarkRemoved();
        string installed = Path.Combine(game, "renodx-dlss5.addon64");
        string converter = Path.Combine(game, "DDraw.dll");
        File.WriteAllText(installed, "new Nexus");
        File.WriteAllText(converter, "converter");
        GraphicsDependencyLinks.Put(game, new("NrNexus", "Game.exe", GraphicsApiType.DirectDraw, "dgvoodoo-dx11", 32, true, false));
        var paths = Backups();
        using (File.Open(paths[1], FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            backup.Complete();
            Assert.False(File.Exists(paths[0])); // first deletion actually succeeded
            Assert.True(File.Exists(paths[1])); // second deletion actually failed
            Assert.False(File.Exists(Path.Combine(Root, "files.json")));
            Assert.Single(Directory.GetFiles(Root, "completed-*.json"));
            Assert.Null(NrReplacementBackup.Open(game)); // cleanup retry while still locked, never rollback
            Assert.Equal("new Nexus", File.ReadAllText(installed));
            Assert.Equal("converter", File.ReadAllText(converter));
            Assert.False(Assert.Single(GraphicsDependencyLinks.Read(game)).Pending);
        }
        Assert.Null(NrReplacementBackup.Open(game)); // restart after unlock cleans the rest
        Assert.False(File.Exists(paths[1]));
        Assert.Equal("new Nexus", File.ReadAllText(installed));
        Assert.Equal("converter", File.ReadAllText(converter));
        Assert.True(Assert.Single(GraphicsDependencyLinks.Read(game)).Created);
        Assert.False(File.Exists(First));
        Assert.False(File.Exists(Second));
    }
}
