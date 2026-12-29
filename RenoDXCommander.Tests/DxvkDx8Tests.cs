using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using Xunit;

namespace RenoDXCommander.Tests;

public sealed class DxvkDx8Tests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("rhi-dx8-").FullName;
    private readonly string game;
    private string At(string name) => Path.Combine(game, name);
    private static readonly string[] Pair = ["d3d8.dll", "d3d9.dll"];

    public DxvkDx8Tests()
    {
        game = Directory.CreateDirectory(Path.Combine(root, "game")).FullName;
        foreach (var arch in new[] { "x32", "x64" })
        {
            Directory.CreateDirectory(Path.Combine(root, arch));
            foreach (var name in Pair)
                WriteDll(Path.Combine(root, arch, name), arch == "x32", name);
        }
        DxvkService.WriteDx8Receipt(root, DxvkVariant.Stable, "v1");
    }

    public void Dispose() => Directory.Delete(root, recursive: true);

    // Inert PE headers with a different payload for each member.
    private static void WriteDll(string path, bool x86, string payload)
    {
        using var file = File.Create(path);
        file.SetLength(0x400);
        using var writer = new BinaryWriter(file);
        file.Position = 0; writer.Write((ushort)0x5a4d);
        file.Position = 0x3c; writer.Write(0x80);
        file.Position = 0x80; writer.Write(0x4550);
        writer.Write((ushort)(x86 ? 0x14c : 0x8664));
        file.Position = 0x94;
        writer.Write((ushort)(x86 ? 224 : 240));
        writer.Write((ushort)0x2002);
        writer.Write((ushort)(x86 ? 0x10b : 0x20b));
        file.Position = 0x200;
        writer.Write("dxvk-" + payload);
    }

    private DxvkInstalledRecord Install()
    {
        var hashes = DxvkService.ReadDx8Pair(root, DxvkVariant.Stable, "v1", true);
        DxvkService.ChangeDx8Files(tx => DxvkService.CopyDx8Pair(tx, Path.Combine(root, "x32"), game, hashes), () => true);
        return new() { InstallPath = game, InstalledDlls = [.. Pair], Dx8FileHashes = hashes, DxvkVersion = "v1" };
    }

    [Theory]
    [InlineData(true, "x32")]
    [InlineData(false, "x64")]
    public void UsesOneArchitectureAndRecoversDx8FromVulkan(bool x86, string arch)
    {
        var choice = DxvkService.DetermineRequiredDlls(GraphicsApiType.DirectX8, x86);
        Assert.Equal(arch, choice.archFolder);
        Assert.Equal(Pair, choice.dllNames);
        Assert.Single(DxvkService.DetermineRequiredDlls(GraphicsApiType.DirectX9, x86).dllNames);
        Assert.Equal(new[] { "d3d10core.dll", "dxgi.dll" }, DxvkService.DetermineRequiredDlls(GraphicsApiType.DirectX10, x86).dllNames);
        var record = new DxvkInstalledRecord { InstalledDlls = choice.dllNames };
        var card = new GameCardViewModel { GraphicsApi = GraphicsApiType.Vulkan };
        MainViewModel.RememberDxvkNativeApi(card, record);
        Assert.Contains(GraphicsApiType.DirectX8, card.DetectedApis);
        Assert.DoesNotContain(GraphicsApiType.DirectX9, card.DetectedApis);
        Assert.Equal(GraphicsApiType.DirectX8, DxvkService.InstallApi(card, record));
        Assert.Equal(2, DxvkService.ReadDx8Pair(root, DxvkVariant.Stable, "v1", x86).Count);
    }

    [Fact]
    public void RepairDistinguishesOldDx8FromDx9AndMissingMembers()
    {
        var card = new GameCardViewModel { GraphicsApi = GraphicsApiType.Vulkan, InstallPath = game };
        var old = new DxvkInstalledRecord { InstalledDlls = ["d3d9.dll"], DeployedConf = true };
        Assert.True(MainViewModel.RestoreDxvkCard(card, old, File.Exists));
        card.DetectedApis.Add(GraphicsApiType.DirectX8);
        Assert.False(MainViewModel.RestoreDxvkCard(card, old, File.Exists));
        Assert.Equal(GameStatus.UpdateAvailable, card.DxvkStatus);
        var config = At("dxvk.conf");
        File.WriteAllText(config, DxvkService.DefaultDxvkConfContent);
        Assert.True(DxvkService.LegacyDx8Config(config, old));
        File.AppendAllText(config, "# custom");
        Assert.False(DxvkService.LegacyDx8Config(config, old));
        var pair = Install();
        Assert.True(MainViewModel.RestoreDxvkCard(card, pair, File.Exists));
        File.Delete(At(Pair[1]));
        Assert.False(MainViewModel.RestoreDxvkCard(card, pair, File.Exists));
        Assert.Equal(GraphicsApiType.DirectX8, card.GraphicsApi);
        Assert.Equal(GameStatus.UpdateAvailable, card.DxvkStatus);
    }

    [Fact]
    public void GraphicsStatusVerifiesBothHashesAndGameBitness()
    {
        var record = Install();
        Assert.True(ControlCommands.VerifiedDx8Pair(game, record, true));
        Assert.False(ControlCommands.VerifiedDx8Pair(game, record, false));
        File.AppendAllText(At(Pair[1]), "changed");
        Assert.False(ControlCommands.VerifiedDx8Pair(game, record, true));
        File.Delete(At(Pair[1]));
        Assert.False(ControlCommands.VerifiedDx8Pair(game, record, true));
    }

    [Fact]
    public void MixedVersionOrWrongMachineDoesNotReachTheGame()
    {
        Assert.Throws<InvalidDataException>(() => DxvkService.ReadDx8Pair(root, DxvkVariant.Stable, "v2", true));
        Assert.Throws<InvalidDataException>(() => DxvkService.ReadDx8Pair(root, DxvkVariant.LiliumHdr, "v1", true));
        WriteDll(Path.Combine(root, "x32", Pair[1]), true, "v2");
        Assert.Throws<InvalidDataException>(() => DxvkService.ReadDx8Pair(root, DxvkVariant.Stable, "v1", true));
        WriteDll(Path.Combine(root, "x32", Pair[1]), false, "v1");
        DxvkService.WriteDx8Receipt(root, DxvkVariant.Stable, "v1");
        Assert.Throws<InvalidDataException>(() => DxvkService.ReadDx8Pair(root, DxvkVariant.Stable, "v1", true));
        Assert.Empty(Directory.EnumerateFileSystemEntries(game));
    }

    [Theory]
    [InlineData("d3d8.dll")]
    [InlineData("d3d9.dll")]
    public void HeldOrReplacedProxyStopsBothOperations(string name)
    {
        File.WriteAllText(At(name), "manual dxvk");
        var card = new GameCardViewModel { InstallPath = game, GraphicsApi = GraphicsApiType.DirectX8 };
        var owners = new Dictionary<string, string> { [name] = "another plug-in" };
        Assert.Equal(name, DxvkService.FindHeldName(card, null, owners)?.Name);
        Assert.NotNull(DxvkService.CheckDx8Targets(game, null, false));
        File.Delete(At(name));
        var record = Install();
        File.WriteAllText(At(name), "manual dxvk replacement");
        Assert.Null(DxvkService.DetectDx8Pair(game, record));
        Assert.NotNull(DxvkService.CheckDx8Targets(game, record, false));
        Assert.Throws<IOException>(() => DxvkService.ChangeDx8Files(tx => DxvkService.RemoveDx8Pair(tx, record), () => true));
        Assert.Equal("manual dxvk replacement", File.ReadAllText(At(name)));
        Assert.All(Pair, p => Assert.True(File.Exists(At(p))));
    }

    [Fact]
    public void FailureOnSecondCopyOrRecordWriteRollsBackBoth()
    {
        var hashes = DxvkService.ReadDx8Pair(root, DxvkVariant.Stable, "v1", true);
        var source = Path.Combine(root, "x32");
        File.Delete(Path.Combine(source, Pair[1]));
        Assert.ThrowsAny<IOException>(() => DxvkService.ChangeDx8Files(tx => DxvkService.CopyDx8Pair(tx, source, game, hashes), () => true));
        Assert.Empty(Directory.EnumerateFileSystemEntries(game));
        WriteDll(Path.Combine(source, Pair[1]), true, Pair[1]);
        var record = Install();
        Assert.Equal("v1", DxvkService.DetectDx8Pair(game, record));
        WriteDll(Path.Combine(source, Pair[0]), true, "new");
        hashes[Pair[0]] = DxvkService.Dx8Hash(Path.Combine(source, Pair[0]));
        Assert.Throws<IOException>(() => DxvkService.ChangeDx8Files(tx => DxvkService.CopyDx8Pair(tx, source, game, hashes), () => false));
        Assert.Equal("v1", DxvkService.DetectDx8Pair(game, record));
        Assert.Throws<IOException>(() => DxvkService.ChangeDx8Files(tx => DxvkService.RemoveDx8Pair(tx, record), () => false));
        Assert.Equal("v1", DxvkService.DetectDx8Pair(game, record));
        File.WriteAllText(At("dxvk.conf"), "user-edited");
        DxvkService.ChangeDx8Files(tx => DxvkService.RemoveDx8Pair(tx, record), () => true);
        Assert.All(Pair, p => Assert.False(File.Exists(At(p))));
        Assert.Equal("user-edited", File.ReadAllText(At("dxvk.conf")));
    }
}
