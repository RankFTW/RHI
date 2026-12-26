using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

public sealed partial class NrNexusBridgePackageTests
{
    [Fact]
    public async Task LongCachePathsValidateVersionResourcesAndReuseTheSameDownload()
    {
        var assets = Make();
        Resolver.StageLocal(assets.Bridge, assets.Full, assets.Index, Target);
        var data = Path.Combine(_root, new string('a', 85), new string('b', 85));
        var handler = new Transport(File.ReadAllBytes(assets.Bridge));
        using var client = new HttpClient(handler);
        var online = new NrNexusBridgePackage(client, data, output.WriteLine);
        var asset = OnlineAsset(assets.Bridge);
        var first = await online.StageAsync(asset, Target);
        Assert.True(first.Files[Front32].FullPath.Length >= 260);
        Assert.Equal(first.Directory, online.VerifyCached(Target).Directory);
        Assert.Equal(first.Directory, (await online.StageAsync(asset, Target)).Directory);
        Assert.Equal(1, handler.Calls);
    }
}
