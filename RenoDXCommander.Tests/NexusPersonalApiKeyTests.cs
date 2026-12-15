using System.Net;
using System.Text;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using Xunit;

namespace RenoDXCommander.Tests;

public class NexusPersonalApiKeyTests
{
    [Theory]
    [InlineData("cyberpunk2077", 1234, 5678, false, "https://www.nexusmods.com/cyberpunk2077/mods/1234?tab=files&file_id=5678")]
    [InlineData("cyberpunk2077", 1234, 5678, true,  "https://www.nexusmods.com/cyberpunk2077/mods/1234?tab=files&file_id=5678&nmm=1")]
    public void BuildDirectFilePageUrl_OnlyAddsNmmWhenRegistered(string domain, int modId, int fileId, bool useNxm, string expected)
    {
        Assert.Equal(expected, NexusDownloadService.BuildDirectFilePageUrl(domain, modId, fileId, useNxm));
    }

    [Fact]
    public void SelectNexusRenoDxAddon_MatchesGameBitnessAndPrefersRenodxPrefix()
    {
        var files = new[]
        {
            @"C:\tmp\other.addon64",
            @"C:\tmp\renodx-game.addon32",
            @"C:\tmp\renodx-game.addon64",
        };
        Assert.Equal(@"C:\tmp\renodx-game.addon64", MainViewModel.SelectNexusRenoDxAddon(files, is32Bit: false));
        Assert.Equal(@"C:\tmp\renodx-game.addon32", MainViewModel.SelectNexusRenoDxAddon(files, is32Bit: true));

        // Falls back to non-renodx addon if no renodx-* prefix is present
        Assert.Equal(@"C:\tmp\custom.addon64", MainViewModel.SelectNexusRenoDxAddon(new[] { @"C:\tmp\custom.addon64" }, is32Bit: false));
        Assert.Null(MainViewModel.SelectNexusRenoDxAddon(new[] { @"C:\tmp\readme.txt" }, is32Bit: false));
    }

    private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public Uri? LastUri { get; private set; }
        public string? LastApiKey { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            LastUri = request.RequestUri;
            LastApiKey = request.Headers.TryGetValues("apikey", out var vals) ? vals.FirstOrDefault() : null;
            return Task.FromResult(respond(request));
        }
    }

    [Fact]
    public async Task RefreshAccountStatusAsync_UpdatesPremiumTierWhenAccountChanges()
    {
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"user_id":42,"name":"RankFTW","is_premium":true}""", Encoding.UTF8, "application/json")
        });
        var settings = new SettingsViewModel { NexusApiKey = "secret-key", NexusUsername = "RankFTW", NexusIsPremium = false };
        var svc = new NexusDownloadService(new HttpClient(handler), settings);

        bool changed = await svc.RefreshAccountStatusAsync();

        Assert.True(changed);
        Assert.True(settings.NexusIsPremium);
        Assert.Equal("RankFTW", settings.NexusUsername);
        Assert.Equal("secret-key", handler.LastApiKey);
    }

    [Fact]
    public async Task GetDownloadUriAsync_UsesCanonicalJsonEndpointAndReturnsCdnUrl()
    {
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""[{"name":"Nexus CDN","short_name":"Nexus","URI":"https://cf-files.nexusmods.com/file.zip"}]""", Encoding.UTF8, "application/json")
        });
        var settings = new SettingsViewModel { NexusApiKey = "secret-key", NexusIsPremium = true };
        var svc = new NexusDownloadService(new HttpClient(handler), settings);

        var uri = await svc.GetDownloadUriAsync("farcry3", 99, 1001);

        Assert.Equal("https://cf-files.nexusmods.com/file.zip", uri);
        Assert.EndsWith("/games/farcry3/mods/99/files/1001/download_link.json", handler.LastUri!.AbsolutePath);
    }
}
