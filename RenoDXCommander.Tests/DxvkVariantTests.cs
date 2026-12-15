using System.Net;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>
/// Games can use different DXVK variants, so nothing about one variant may leak into another.
/// Only uses checks that never write to RHI's data folder.
/// </summary>
public class DxvkVariantTests
{
    /// <summary>nightly.link offers a build; the GitHub API fails.</summary>
    private sealed class NightlyOnly : HttpMessageHandler
    {
        public bool NightlyDown;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            bool ok = request.RequestUri!.Host == "nightly.link" && !NightlyDown;
            return Task.FromResult(ok
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(
                    "<a href=\"https://nightly.link/doitsujin/dxvk/workflows/artifacts/master/dxvk-master-0000000000000000000000000000000000000000.zip\">") }
                : new HttpResponseMessage(HttpStatusCode.InternalServerError));
        }
    }

    [Fact]
    public async Task UpdateFound_BelongsToItsVariantOnly()
    {
        var web = new NightlyOnly();
        var http = new HttpClient(web);
        var service = new DxvkService(http, null!, null!, TestEnvironment.NewReleaseClient(http));

        await service.CheckForUpdateAsync(DxvkVariant.Development);
        await service.CheckForUpdateAsync(DxvkVariant.Stable);    // fails: must not pick up Development's result
        await service.CheckForUpdateAsync(DxvkVariant.LiliumHdr);

        Assert.True(service.HasUpdate(DxvkVariant.Development));
        Assert.False(service.HasUpdate(DxvkVariant.Stable));
        Assert.False(service.HasUpdate(DxvkVariant.LiliumHdr));

        web.NightlyDown = true;
        await service.CheckForUpdateAsync(DxvkVariant.Development);
        Assert.True(service.HasUpdate(DxvkVariant.Development)); // a failed check keeps what was known
    }

    [Theory]
    [InlineData("v2.7.1-HDR-mod-v0.3.3", DxvkVariant.LiliumHdr, "0.3.3")]
    [InlineData("v2.7.1", DxvkVariant.Stable, "v2.7.1")]
    [InlineData("abc-v1", DxvkVariant.Development, "abc-v1")]
    [InlineData(null, DxvkVariant.Stable, "unknown")]
    public void VersionShown_FollowsTheGivenVariant(string? staged, DxvkVariant variant, string shown) =>
        Assert.Equal(shown, DxvkService.FormatVersionForDisplay(staged, variant));
}
