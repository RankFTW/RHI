using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>Luma Nexus updates come from the file list, not the page's "updated" date (Mass Effect Andromeda, Dec 2026).</summary>
public class LumaNexusUpdateTests
{
    private static readonly DateTime Nov11 = new(2026, 11, 11, 7, 7, 54, DateTimeKind.Utc);

    private static NexusModFile File(int id, DateTime uploaded, string category = "MAIN", string fileName = "") => new()
    {
        FileId = id,
        CategoryName = category,
        UploadedTimestamp = new DateTimeOffset(uploaded).ToUnixTimeSeconds(),
        FileName = fileName,
    };

    [Fact]
    public void InstalledAfterNewestMainFile_IsUpToDate_EvenWhenOptionalFileIsNewer()
    {
        var files = new List<NexusModFile>
        {
            File(1, Nov11),
            File(2, Nov11.AddDays(20), "OPTIONAL"),
        };
        Assert.False(LumaNexusUpdate.HasNewerFile(files, null, Nov11.AddDays(3)));
    }

    [Fact]
    public void MainFileUploadedAfterInstall_IsUpdate()
    {
        var files = new List<NexusModFile> { File(1, Nov11), File(3, Nov11.AddDays(10)) };
        Assert.True(LumaNexusUpdate.HasNewerFile(files, null, Nov11.AddDays(3)));
    }

    [Fact]
    public void KnownFileId_ComparesFileUploadTimes_NotInstallTime()
    {
        var files = new List<NexusModFile> { File(1, Nov11, "OLD_VERSION"), File(3, Nov11.AddDays(10)) };
        // Old download installed after the new upload: still out of date
        Assert.True(LumaNexusUpdate.HasNewerFile(files, 1, Nov11.AddDays(30)));
        Assert.False(LumaNexusUpdate.HasNewerFile(files, 3, Nov11.AddDays(11)));
    }

    [Fact]
    public void KnownFileIdDeletedFromPage_FallsBackToInstallTime()
    {
        var files = new List<NexusModFile> { File(3, Nov11.AddDays(10)) };
        Assert.False(LumaNexusUpdate.HasNewerFile(files, 99, Nov11.AddDays(12)));
        Assert.True(LumaNexusUpdate.HasNewerFile(files, 99, Nov11.AddDays(5)));
    }

    [Fact]
    public void NoMainFiles_CannotTell()
    {
        Assert.Null(LumaNexusUpdate.HasNewerFile(new List<NexusModFile>(), null, Nov11));
        Assert.Null(LumaNexusUpdate.HasNewerFile(new List<NexusModFile> { File(1, Nov11, "OPTIONAL") }, null, Nov11));
    }

    [Theory]
    [InlineData("Luma-1351-1-2-1762844874.zip", 5)]
    [InlineData("luma-1351-1-2-1762844874 (1).zip", 5)]
    [InlineData("Luma-1351-1-2-1762844874 - Copy.zip", 5)]
    [InlineData("Luma-1351-1-1-1760000000.7z", 4)]
    [InlineData("Something else.zip", null)]
    public void MatchesArchiveByNexusFileName(string archive, int? expected)
    {
        var files = new List<NexusModFile>
        {
            File(4, Nov11.AddDays(-30), "OLD_VERSION", "Luma-1351-1-1-1760000000.7z"),
            File(5, Nov11, "MAIN", "Luma-1351-1-2-1762844874.zip"),
        };
        Assert.Equal(expected, LumaNexusUpdate.MatchArchive(files, @"C:\Users\x\Downloads\" + archive));
    }
}
