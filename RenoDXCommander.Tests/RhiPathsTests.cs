using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

public class RhiPathsTests
{
    private static string TempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "rhi-paths-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Fact]
    public void SetLocalModeMarker_CreatesAndDeletesMarkerFile()
    {
        var dir = TempDir();
        try
        {
            var marker = Path.Combine(dir, RhiPaths.MarkerFileName);
            Assert.False(File.Exists(marker));

            RhiPaths.SetLocalModeMarker(dir, true);
            Assert.True(File.Exists(marker));

            RhiPaths.SetLocalModeMarker(dir, false);
            Assert.False(File.Exists(marker));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void CanWriteFolder_WritableTempDir_ReturnsTrue()
    {
        var dir = TempDir();
        try
        {
            var dataDir = Path.Combine(dir, RhiPaths.LocalFolderName);
            Assert.True(RhiPaths.CanWriteFolder(dir, dataDir, isLocal: true, out var reason));
            Assert.Null(reason);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void IsUnderProgramFiles_MatchesProgramFilesOnly()
    {
        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if (!string.IsNullOrEmpty(pf))
            Assert.True(RhiPaths.IsUnderProgramFiles(Path.Combine(pf, "RHI")));
        Assert.False(RhiPaths.IsUnderProgramFiles(@"D:\Apps\RHI"));
    }

    [Fact]
    public void Migration_ScanAndCopyData_CopiesFilesAndSkipsTransients()
    {
        var root = TempDir();
        try
        {
            var src = Path.Combine(root, "src");
            var dst = Path.Combine(root, "dst");
            Directory.CreateDirectory(Path.Combine(src, "downloads", "renodx"));
            File.WriteAllText(Path.Combine(src, "settings.json"), "{\"UiLanguage\":\"en\"}");
            File.WriteAllText(Path.Combine(src, "downloads", "renodx", "mod.addon64"), "payload");
            File.WriteAllText(Path.Combine(src, "rhi_shutdown_requested"), "update");
            File.WriteAllText(Path.Combine(src, "settings.json.tmp"), "temp");

            var scan = DataLocationMigrationService.Scan(src, dst);
            Assert.Equal(2, scan.FileCount);
            Assert.False(scan.TargetHasExistingData);

            var res = DataLocationMigrationService.CopyData(src, dst);
            Assert.True(res.Success);
            Assert.Equal(2, res.FilesCopied);
            Assert.True(File.Exists(Path.Combine(dst, "settings.json")));
            Assert.True(File.Exists(Path.Combine(dst, "downloads", "renodx", "mod.addon64")));
            Assert.False(File.Exists(Path.Combine(dst, "rhi_shutdown_requested")));
            Assert.False(File.Exists(Path.Combine(dst, "settings.json.tmp")));

            // Target now has existing data
            var scan2 = DataLocationMigrationService.Scan(src, dst);
            Assert.True(scan2.TargetHasExistingData);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Migration_DeferredCleanup_DeletesOldDirAndRefusesActiveDir()
    {
        var root = TempDir();
        try
        {
            var oldDir = Path.Combine(root, "old");
            var newDir = Path.Combine(root, "new");
            Directory.CreateDirectory(Path.Combine(oldDir, "logs"));
            Directory.CreateDirectory(newDir);
            File.WriteAllText(Path.Combine(oldDir, "logs", "session.txt"), "log");
            File.WriteAllText(Path.Combine(newDir, "settings.json"), "{}");

            DataLocationMigrationService.StageDeferredCleanup(newDir, oldDir);
            DataLocationMigrationService.RunDeferredCleanup(newDir);
            Assert.False(Directory.Exists(oldDir));
            Assert.True(File.Exists(Path.Combine(newDir, "settings.json")));

            // Safety: pointing deferred cleanup at activeDir itself must never delete activeDir
            DataLocationMigrationService.StageDeferredCleanup(newDir, newDir);
            DataLocationMigrationService.RunDeferredCleanup(newDir);
            Assert.True(File.Exists(Path.Combine(newDir, "settings.json")));
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
