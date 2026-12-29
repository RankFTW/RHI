using System.Diagnostics;
using System.IO;
using System.Reflection.PortableExecutable;
using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

public sealed class AntiDeadzoneTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("RHI-AntiDeadzone-").FullName;
    public void Dispose() => Directory.Delete(_dir, true);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AllProxiesRoundTripWithLiveSettings(bool x86)
    {
        foreach (var dll in AntiDeadzoneService.Names)
        {
            var installed = AntiDeadzoneService.Install(_dir, dll, x86, new());
            string file = Path.Combine(_dir, dll);
            using (var pe = new PEReader(File.OpenRead(file)))
                Assert.Equal(x86 ? Machine.I386 : Machine.Amd64, pe.PEHeaders.CoffHeader.Machine);
            Assert.Equal("RHI.AntiDeadzone", FileVersionInfo.GetVersionInfo(file).InternalName);
            Assert.Equal(installed, AntiDeadzoneService.Read(_dir));
            var (_, apply, error) = ControlCommands.ParseAntiDeadzone("set", new()
                { ["left"] = "12.5", ["right-buffer"] = "4", ["enabled"] = "off", ["shape"] = "cross" });
            Assert.Null(error);
            AntiDeadzoneService.Save(_dir, apply);
            Assert.Equal(new StickSettings(false, "cross", 12.5, 0, 0, 4), AntiDeadzoneService.Read(_dir)!.Settings);
            var (_, reset, _) = ControlCommands.ParseAntiDeadzone("reset", null);
            AntiDeadzoneService.Save(_dir, reset);
            Assert.Equal(installed, AntiDeadzoneService.Read(_dir));
            AntiDeadzoneService.Remove(_dir);
            Assert.Empty(Directory.GetFiles(_dir));
        }
    }

    [Theory]
    [InlineData("version.dll")]
    [InlineData("version.dll.original")]
    [InlineData("RHI.AntiDeadzone.ini")]
    public void NeverOverwritesForeignFiles(string name)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, "foreign");
        Assert.Throws<IOException>(() => AntiDeadzoneService.Install(_dir, "version.dll", false, new()));
        Assert.Equal("foreign", File.ReadAllText(path));
        Assert.Single(Directory.GetFiles(_dir));
    }

    [Fact]
    public void UninstallPreservesReplacedProxyAndBackup()
    {
        var path = Path.Combine(_dir, "version.dll");
        AntiDeadzoneService.Install(_dir, "version.dll", false, new());
        File.WriteAllText(path, "another mod");
        Assert.Throws<IOException>(() => AntiDeadzoneService.Remove(_dir));
        File.WriteAllText(path + ".original", "backup");
        Assert.Throws<IOException>(() => AntiDeadzoneService.Remove(_dir));
        Assert.Equal("backup", File.ReadAllText(path + ".original"));
        Assert.Equal("another mod", File.ReadAllText(path));
    }

    [Fact]
    public void NeverFollowsEditedIniPath()
    {
        AntiDeadzoneService.Install(_dir, "version.dll", false, new());
        var ini = Path.Combine(_dir, AntiDeadzoneService.Ini);
        File.WriteAllText(ini, File.ReadAllText(ini).Replace("version.dll", @"..\version.dll"));
        Assert.Throws<IOException>(() => AntiDeadzoneService.Remove(_dir));
        Assert.True(File.Exists(Path.Combine(_dir, "version.dll")));
    }

    [Theory]
    [InlineData("set", "right", "NaN")]
    [InlineData("set", "left-buffer", "101")]
    [InlineData("set", "enabled", "yesplease")]
    [InlineData("install", "dll-name", @"..\version.dll")]
    [InlineData("set", "dll-name", "version.dll")]
    [InlineData("set", "shape", "triangle")]
    [InlineData("uninstall", "left", "20")]
    public void RejectInvalidInput(string action, string key, string value)
        => Assert.NotNull(ControlCommands.ParseAntiDeadzone(action, new() { [key] = value }).Error);
}
