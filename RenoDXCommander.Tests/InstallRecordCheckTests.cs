using RenoDXCommander.Models;
using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>Shift + Refresh: when a game's install record is dropped, moved or kept.</summary>
public sealed class InstallRecordCheckTests : IDisposable
{
    private readonly string _old = Directory.CreateTempSubdirectory("rhi-rec-old").FullName;
    private readonly string _new = Directory.CreateTempSubdirectory("rhi-rec-new").FullName;

    public void Dispose()
    {
        Directory.Delete(_old, true);
        Directory.Delete(_new, true);
    }

    private static void Put(string dir, string file, string text = "x")
    {
        var path = Path.Combine(dir, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    [Fact]
    public void Check_FollowsTheFiles()
    {
        InstallRecordState State() => InstallRecordCheck.Check(_old, _new, InstallRecordCheck.HasREFramework);
        Assert.Equal(InstallRecordState.Gone, State());
        Put(_new, "dinput8.dll");
        Assert.Equal(InstallRecordState.Moved, State());
        Put(_old, "dinput8.dll");
        Assert.Equal(InstallRecordState.Present, State());
    }

    [Fact]
    public void Check_KeepsWhatItCantTell()
    {
        static bool No(string dir) => false;
        Assert.Equal(InstallRecordState.Present, InstallRecordCheck.Check("", _new, No));
        Assert.Equal(InstallRecordState.Present, InstallRecordCheck.Check(@"C:\Program Files\WindowsApps\Game_1.0_x64__abc", null, No));
        Assert.Equal(InstallRecordState.Present, InstallRecordCheck.Check(_old, _new, _ => throw new UnauthorizedAccessException()));
        // A drive that isn't plugged in
        var free = Enumerable.Range('D', 23).Select(c => $"{(char)c}:\\").FirstOrDefault(d => !Directory.Exists(d));
        if (free != null) Assert.Equal(InstallRecordState.Present, InstallRecordCheck.Check(free + "Game", null, No));
    }

    [Fact]
    public void Dxvk_NeedsADxvkFile()
    {
        var record = new DxvkInstalledRecord { InstalledDlls = { "d3d11.dll" } };
        Assert.False(InstallRecordCheck.HasDxvk(record, _old));
        Put(_old, "d3d11.dll", "the game's own file, back after verifying");
        Assert.False(InstallRecordCheck.HasDxvk(record, _old));
        Put(_old, "d3d11.dll", "... DXVK_HUD ...");
        Assert.True(InstallRecordCheck.HasDxvk(record, _old));
        Assert.True(InstallRecordCheck.HasDxvk(new DxvkInstalledRecord(), _new)); // nothing to go by
        var plugin = new DxvkInstalledRecord { PluginFolderDlls = { "dxgi.dll" } };
        Assert.False(InstallRecordCheck.HasDxvk(plugin, _old));
        Put(_old, @"OptiScaler\plugins\dxgi.dll", "dxvk");
        Assert.True(InstallRecordCheck.HasDxvk(plugin, _old));
    }

    [Fact]
    public void Luma_GoesByItsAddon()
    {
        var record = new LumaInstalledRecord { InstalledFiles = { "dxgi.dll", "Luma-Game.addon" } };
        Put(_old, "dxgi.dll"); // ReShade, not Luma
        Assert.False(InstallRecordCheck.HasLuma(record, _old));
        Put(_old, "Luma-Game.addon");
        Assert.True(InstallRecordCheck.HasLuma(record, _old));
        var standalone = new LumaInstalledRecord { Standalone = true, InstalledFiles = { "dxgi.dll" } };
        Assert.True(InstallRecordCheck.HasLuma(standalone, _old));
        Assert.False(InstallRecordCheck.HasLuma(standalone, _new));
        Assert.False(InstallRecordCheck.HasLuma(new LumaInstalledRecord(), _old));
    }

    [Fact]
    public void ReShade_OnlyAClearlyOtherFileCounts()
    {
        var record = new AuxInstalledRecord { InstallPath = _old, InstalledAs = "dxgi.dll", AddonType = AuxInstallService.TypeReShade };
        Assert.True(InstallRecordCheck.ReShadeFileIsReShade(record)); // missing: card building handles that
        Put(_old, "dxgi.dll", "ReShade by crosire, reshade.me");
        Assert.True(InstallRecordCheck.ReShadeFileIsReShade(record));
        Put(_old, "dxgi.dll", "the game's own file");
        Assert.False(InstallRecordCheck.ReShadeFileIsReShade(record));
        record.Channel = "Custom";
        Assert.True(InstallRecordCheck.ReShadeFileIsReShade(record));
    }
}
