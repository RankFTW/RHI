using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

public class UltraPlusManagerLauncherTests
{
    [Theory]
    [InlineData("UltraPlusManager.exe", true, true)]
    [InlineData("UltraPlusManager.exe", false, false)]
    [InlineData("UltraPlusManager-Setup.exe", true, false)]
    [InlineData("UltraPlusManager-Setup.exe", false, false)]
    public void OnlyInstalledManagerNeedsDeElevation(string name, bool elevated, bool viaDesktop)
    {
        var exe = System.IO.Path.Combine(@"C:\Games & Tools\UltraPlus Manager", name);
        var start = UltraPlusManagerLauncher.StartInfo(exe, elevated);
        Assert.Equal(!viaDesktop, start.UseShellExecute);
        if (viaDesktop)
        {
            Assert.Equal("explorer.exe", System.IO.Path.GetFileName(start.FileName));
            Assert.Equal(exe, Assert.Single(start.ArgumentList));
        }
        else
        {
            Assert.Equal(exe, start.FileName);
            Assert.Empty(start.ArgumentList);
        }
    }
}
