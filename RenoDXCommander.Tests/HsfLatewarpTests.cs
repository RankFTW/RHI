using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>HSF 0.13's Reflex 2: the folder NGX reads nvngx_latewarp.dll from (as HSF picks it), and the copies HSF.log names.</summary>
public class HsfLatewarpTests
{
    private static Func<string, bool> Files(params string[] present) =>
        p => present.Contains(p, StringComparer.OrdinalIgnoreCase);

    [Fact]
    public void LatewarpFolder_StreamlineFolderWithDlss_Wins()
    {
        var folder = HsfService.LatewarpFolder(
            @"C:\Game\Bin\sl.interposer.dll", @"C:\Game\Other\nvngx_dlss.dll", null, null,
            Files(@"C:\Game\Bin\nvngx_dlssg.dll"));
        Assert.Equal(@"C:\Game\Bin", folder);
    }

    [Fact]
    public void LatewarpFolder_StreamlineWithoutDlss_FallsBackToDlssFolder()
    {
        var folder = HsfService.LatewarpFolder(
            @"C:\Game\Bin\sl.interposer.dll", @"C:\Game\Other\nvngx_dlss.dll", null, null, Files());
        Assert.Equal(@"C:\Game\Other", folder);
    }

    [Fact]
    public void LatewarpFolder_RayReconstructionOnly_UsesItsFolder()
    {
        Assert.Equal(@"C:\Game\RR", HsfService.LatewarpFolder(null, null, @"C:\Game\RR\nvngx_dlssd.dll", null, Files()));
    }

    [Fact]
    public void LatewarpFolder_SkipsHsfsOwnStreamlineAndNvidiaStore()
    {
        var folder = HsfService.LatewarpFolder(
            @"C:\Game\HSF_streamline\sl.interposer.dll",
            @"C:\ProgramData\NVIDIA\NGX\models\dlss\versions\1\files\nvngx_dlss.dll",
            null, @"C:\Game\nvngx_dlssg.dll",
            Files(@"C:\Game\HSF_streamline\nvngx_dlssg.dll"));
        Assert.Equal(@"C:\Game", folder);
    }

    [Fact]
    public void LatewarpFolder_NoDlss_IsNull()
    {
        Assert.Null(HsfService.LatewarpFolder(null, null, null, null, Files()));
    }

    [Fact]
    public void LatewarpFoldersFromLog_ReadsHsfsCopyLine()
    {
        var lines = new[]
        {
            "12:00:01 Reflex 2: starting",
            @"12:00:02 Reflex 2: nvngx_latewarp.dll copied from HSF_streamline to where NGX looks for it: D:\Games\X\Bin\",
            "12:00:03 Reflex 2: ERROR: nvngx_latewarp.dll could not be copied from HSF_streamline to E:\\Y (error 5); put it there by hand",
        };
        Assert.Equal(new[] { @"D:\Games\X\Bin" }, HsfService.LatewarpFoldersFromLog(lines).ToArray());
    }
}
