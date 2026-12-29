using RenoDXCommander.ViewModels;
using Xunit;
using Bridge = RenoDXCommander.Services.NrNexusBridgeInstall;

namespace RenoDXCommander.Tests;

public sealed partial class NrNexusBridgePackageTests
{
    [Theory]
    [InlineData(32)]
    [InlineData(64)]
    public async Task GraphicsOverridesFollowTheInstalledReceiptUntilRemoval(int bits)
    {
        InstallWithAddonPath("plugins", bits);
        Assert.False(File.Exists(FileInGame(Bridge.Frontend(bits))));
        var bound = Bridge.InstalledTarget(GameRoot);
        Assert.True((await DetailPanelBuilder.CheckGraphicsOverridesAsync(GameRoot, "OpenGL", "DirectX10")).Blocked);
        Assert.True((await DetailPanelBuilder.CheckGraphicsOverridesAsync(GameRoot, "Auto", "DirectX10")).Blocked);
        Assert.False((await DetailPanelBuilder.CheckGraphicsOverridesAsync(GameRoot, "Auto", "Auto")).Blocked);
        Assert.True((await DetailPanelBuilder.CheckGraphicsOverridesAsync(GameRoot,
            bitness: "Auto", savedBitness: $"{bits}-bit")).Blocked);
        Assert.Equal(bound.Executable, Bridge.InstalledTarget(GameRoot).Executable);
        Bridge.Uninstall(GameRoot, Log);
        Assert.False((await DetailPanelBuilder.CheckGraphicsOverridesAsync(GameRoot, "OpenGL", "DirectX10")).Blocked);
    }

    [Fact]
    public void LaunchEditsAllowBindingRepairAndExternalLaunchersWithoutChangingTheOwner()
    {
        var game = AddGame("Alpha.exe");
        var sibling = AddGame("Beta.exe");
        var card = new GameCardViewModel { InstallPath = GameRoot };
        var outside = Path.Combine(_root, "SteamLauncher.exe");
        Assert.True(MainViewModel.SameLaunchExe(game, game.ToUpperInvariant().Replace('\\', '/')));
        string? Preferred(string value, string? manifest) => MainViewModel.PreferredNexusExe(card, value, manifest);
        Assert.Equal(game, Preferred(outside, "Alpha.exe"));
        Assert.Null(Preferred(outside, null));
        Assert.True(MainViewModel.MatchesNexusBinding(game, Preferred(game, "Beta.exe"), [sibling], editingLauncher: true));
        Assert.False(MainViewModel.MatchesNexusBinding(game, Preferred("", "Beta.exe"), [], editingLauncher: true));
        Assert.False(MainViewModel.MatchesNexusBinding(game, Preferred(outside, null), [sibling], editingLauncher: true));
        Assert.False(MainViewModel.MatchesNexusBinding(game, game, [game], editingLauncher: true));
        Assert.True(MainViewModel.MatchesNexusBinding(game, sibling, [game], editingLauncher: true));
        Assert.False(MainViewModel.MatchesNexusBinding(game, sibling, [game]));
    }
}
