using RenoDXCommander.Models;
using RenoDXCommander.ViewModels;
using Xunit;

namespace RenoDXCommander.Tests;

public class LumaMatchingTests
{
    [Fact]
    public void IsIncompatibleLumaMatch_BlocksDeadSpace2008ModFor64BitRemake()
    {
        var deadSpaceLuma = new LumaMod { Name = "Dead Space" };

        // 64-bit Dead Space (2023 Remake) must NOT match Luma's 32-bit 2008 Dead Space mod
        Assert.True(MainViewModel.IsIncompatibleLumaMatch(deadSpaceLuma, is32Bit: false));

        // 32-bit Dead Space (2008 original) MUST still match
        Assert.False(MainViewModel.IsIncompatibleLumaMatch(deadSpaceLuma, is32Bit: true));
    }

    [Fact]
    public void IsIncompatibleLumaMatch_Blocks32BitAssetsAndDgVoodooModsFor64BitGames()
    {
        var x32Mod = new LumaMod { Name = "Old Game", DownloadUrl = "https://github.com/Filoppi/Luma-Framework/releases/latest/download/Luma-Old_Game_x32.zip" };
        var dgMod = new LumaMod { Name = "DX9 Game", RequiresDgVoodoo = true };
        var x64Mod = new LumaMod { Name = "Prey", DownloadUrl = "https://github.com/Filoppi/Luma-Framework/releases/latest/download/Luma-Prey.zip" };

        Assert.True(MainViewModel.IsIncompatibleLumaMatch(x32Mod, is32Bit: false));
        Assert.True(MainViewModel.IsIncompatibleLumaMatch(dgMod, is32Bit: false));
        Assert.False(MainViewModel.IsIncompatibleLumaMatch(x64Mod, is32Bit: false));
        Assert.False(MainViewModel.IsIncompatibleLumaMatch(x32Mod, is32Bit: true));
        Assert.False(MainViewModel.IsIncompatibleLumaMatch(dgMod, is32Bit: true));
    }
}
