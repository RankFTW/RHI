using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

public class ReservedDllNamesTests
{
    [Theory]
    [InlineData("version.dll", "Cyber Engine Tweaks")]
    [InlineData("WINMM.DLL", "RED4ext")]
    [InlineData(@"bin\x64\version.dll", "Cyber Engine Tweaks")]
    public void Cyberpunk_ReservesCetAndRed4ext(string name, string mod)
        => Assert.Equal(mod, ReservedDllNames.ReservedBy("Cyberpunk 2077", name));

    [Fact]
    public void Cyberpunk_OtherNamesFree()
    {
        Assert.False(ReservedDllNames.IsReserved("Cyberpunk 2077", "dxgi.dll"));
        Assert.False(ReservedDllNames.IsReserved("Cyberpunk 2077", "dinput8.dll"));
    }

    [Fact]
    public void OtherGames_NothingReserved()
    {
        Assert.False(ReservedDllNames.IsReserved("Elden Ring", "version.dll"));
        Assert.False(ReservedDllNames.IsReserved(null, "winmm.dll"));
        Assert.Empty(ReservedDllNames.For("Elden Ring"));
    }

    [Fact]
    public void Allowed_DropsReservedKeepsOrder()
        => Assert.Equal(new[] { "dinput8.dll", "dbghelp.dll" },
            ReservedDllNames.Allowed("Cyberpunk 2077", new[] { "version.dll", "dinput8.dll", "winmm.dll", "dbghelp.dll" }));
}
