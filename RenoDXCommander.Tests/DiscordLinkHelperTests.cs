using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

public class DiscordLinkHelperTests
{
    [Theory]
    [InlineData("https://discord.com/channels/1/2", "discord://-/channels/1/2")]
    [InlineData("https://discord.com/channels/1/2/3", "discord://-/channels/1/2/3")]
    [InlineData("https://discord.com/channels/1/2/threads/3/4", "discord://-/channels/1/3/4")] // a thread opened beside its channel
    [InlineData("https://discord.com/channels/1/2/threads/3", "discord://-/channels/1/3")]
    [InlineData("https://discord.gg/renodx", "discord://-/invite/renodx")]
    [InlineData("https://discord.com/invite/renodx", "discord://-/invite/renodx")]
    [InlineData("https://discord.com/download", null)]
    [InlineData("https://www.nexusmods.com/maxpayne3/mods/218", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void TryToAppUri(string? url, string? expected) =>
        Assert.Equal(expected, DiscordLinkHelper.TryToAppUri(url)?.OriginalString);

    [Fact]
    public void LinkTarget_LeavesOtherLinksAlone() =>
        Assert.Equal("https://github.com/clshortfuse/renodx", DiscordLinkHelper.LinkTarget("https://github.com/clshortfuse/renodx").OriginalString);
}
