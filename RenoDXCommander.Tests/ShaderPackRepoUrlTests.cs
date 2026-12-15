using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

public class ShaderPackRepoUrlTests
{
    [Theory]
    [InlineData("https://github.com/crosire/reshade-shaders/archive/refs/heads/master.zip", "https://github.com/crosire/reshade-shaders")]
    [InlineData("https://api.github.com/repos/EndlesslyFlowering/ReShade_HDR_shaders/releases/latest", "https://github.com/EndlesslyFlowering/ReShade_HDR_shaders")]
    [InlineData("https://gitlab.com/ultra-plus/ultrashade/-/archive/master/ultrashade-master.zip", "https://gitlab.com/ultra-plus/ultrashade")]
    [InlineData("https://gitlab.com/group/sub/proj/-/archive/main/proj.zip", "https://gitlab.com/group/sub/proj")]
    [InlineData("", null)]
    [InlineData(null, null)]
    [InlineData("http://github.com/owner/repo/archive/main.zip", null)]
    [InlineData("https://example.com/shaders.zip", null)]
    public void DeriveRepoUrl_ReturnsExpectedUrl(string? downloadUrl, string? expected)
    {
        Assert.Equal(expected, ShaderPackService.DeriveRepoUrl(downloadUrl));
    }

    [Fact]
    public void BuiltInPacks_ResolveRepoUrls_ExceptSeededLocalPacks()
    {
        using var http = new HttpClient();
        var svc = new ShaderPackService(http, TestEnvironment.NewReleaseClient(http));
        foreach (var (id, _, _) in svc.AvailablePacks)
        {
            var url = svc.GetPackRepoUrl(id);
            if (id == "DLSS5Feeder")
                Assert.Null(url);
            else
                Assert.NotNull(url);
        }
    }
}
