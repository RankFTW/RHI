extern alias cli;

using System.Diagnostics;
using cli::RHI.Cli;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>RHI.Cli: turning the command line into a request, and the agent skill it prints and installs.</summary>
public class CliTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rhi-cli-tests-" + Guid.NewGuid().ToString("N"));

    public CliTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    // ── Command line ─────────────────────────────────────────────────────────

    [Fact]
    public void Parse_StatusWithStore_NamesTheGameAndStore()
    {
        var parsed = PipeCommand.Parse(new[] { "status", "Cyberpunk 2077", "--store", "GOG" });

        Assert.Null(parsed.Error);
        Assert.Equal("status", parsed.Request!.Command);
        Assert.Equal("Cyberpunk 2077", parsed.Request.Game);
        Assert.Equal("GOG", parsed.Request.Store);
        Assert.Equal(TimeSpan.FromSeconds(30), parsed.Timeout);
    }

    [Fact]
    public void Parse_Install_TakesTheComponentThenTheGame_AndWaitsLonger()
    {
        var parsed = PipeCommand.Parse(new[] { "install", "reshade", "Baldur's Gate 3" });

        Assert.Equal("reshade", parsed.Request!.Component);
        Assert.Equal("Baldur's Gate 3", parsed.Request.Game);
        Assert.Equal(TimeSpan.FromSeconds(600), parsed.Timeout);
    }

    [Fact]
    public void Parse_InstallNeuralRendering_PassesMethodAndVersions()
    {
        var parsed = PipeCommand.Parse(new[] { "install", "neural-rendering", "Forza Horizon 4", "--method", "gitc-uplift",
                                               "--addon-version", "2.1.0", "--nr-dll-version", "310.9.16" });

        Assert.Equal("neural-rendering", parsed.Request!.Component);
        Assert.Equal("Forza Horizon 4", parsed.Request.Game);
        Assert.Equal("gitc-uplift", parsed.Request.Options!["method"]);
        Assert.Equal("2.1.0", parsed.Request.Options["addon-version"]);
        Assert.Equal("310.9.16", parsed.Request.Options["nr-dll-version"]);
    }

    [Fact]
    public void Parse_TimeoutOption_OverridesTheDefault()
        => Assert.Equal(TimeSpan.FromSeconds(5), PipeCommand.Parse(new[] { "--timeout", "5", "ping" }).Timeout);

    [Theory]
    [InlineData("frobnicate")]
    [InlineData("ping", "extra")]
    [InlineData("status")]
    [InlineData("install", "reshade")]
    [InlineData("status", "Game", "--store")]
    [InlineData("ping", "--timeout", "0")]
    [InlineData("ping", "--timeout", "soon")]
    [InlineData("ping", "--timeout", "5000000")]
    [InlineData("ping", "--verbose")]
    [InlineData("--store", "Steam")]
    public void Parse_RejectsBadCommandLines(params string[] args)
    {
        var parsed = PipeCommand.Parse(args);
        Assert.Null(parsed.Request);
        Assert.False(string.IsNullOrEmpty(parsed.Error));
    }

    // ── Skill ────────────────────────────────────────────────────────────────

    private const string FrontMatter = "---\nname: rhi-cli\nmetadata:\n  rhi-version: source\n  rhi-cli: source\n---\n"
                                       + "Compare `rhi-version` with RHI.Cli --version.\nrhi-version: in the body stays\n";

    [Fact]
    public void Stamp_SetsVersionAndPathInTheFrontMatterOnly()
    {
        var stamped = Skill.Stamp(FrontMatter, "2.9.7", @"C:\Program Files\RHI\RHI.Cli.exe");

        Assert.Contains("  rhi-version: 2.9.7\n", stamped);
        Assert.Contains(@"  rhi-cli: 'C:\Program Files\RHI\RHI.Cli.exe'", stamped);
        Assert.Contains("rhi-version: in the body stays", stamped);
    }

    [Fact]
    public void Stamp_DoublesSingleQuotesInThePath()
        => Assert.Contains(@"rhi-cli: 'D:\Mark''s Games\RHI.Cli.exe'", Skill.Stamp(FrontMatter, "1", @"D:\Mark's Games\RHI.Cli.exe"));

    [Fact]
    public void Text_IsTheEmbeddedSkillStampedWithThisVersion()
    {
        var text = Skill.Text();
        Assert.StartsWith("---\nname: rhi-cli\n", text.Replace("\r\n", "\n"));
        Assert.Contains($"rhi-version: {Skill.Version}", text);
        Assert.DoesNotContain("rhi-cli: source", text);
    }

    [Fact]
    public void Install_WritesOncePerRealFolder_EvenThroughAJunction()
    {
        var real = Path.Combine(_root, "real");
        var link = Path.Combine(_root, "link");
        var other = Path.Combine(_root, "other");
        Directory.CreateDirectory(real);
        // A junction needs no admin rights or Developer Mode, unlike a symlink
        using (var mklink = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{real}\"")
               { CreateNoWindow = true, UseShellExecute = false })!)
            mklink.WaitForExit();
        Assert.True(Directory.Exists(link));

        var written = Skill.Install(new[] { real, link, other }).Done;

        Assert.Equal(new[] { Path.Combine(real, "rhi-cli", "SKILL.md"), Path.Combine(other, "rhi-cli", "SKILL.md") }, written);
        Assert.Contains($"rhi-version: {Skill.Version}", File.ReadAllText(written[1]));
    }

    [Fact]
    public void Install_ReplacesAHardLinkedSkillInsteadOfWritingThroughIt()
    {
        var victim = Path.Combine(_root, "victim.txt");
        File.WriteAllText(victim, "keep me");
        var skillDir = Path.Combine(_root, "skills", "rhi-cli");
        Directory.CreateDirectory(skillDir);
        using (var mklink = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /H \"{Path.Combine(skillDir, "SKILL.md")}\" \"{victim}\"")
               { CreateNoWindow = true, UseShellExecute = false })!)
            mklink.WaitForExit();

        Skill.Install(new[] { Path.Combine(_root, "skills") });

        Assert.Equal("keep me", File.ReadAllText(victim));
    }

    [Fact]
    public void Uninstall_RemovesOnlyThisSkill()
    {
        var mine = Path.Combine(_root, "mine");
        var foreign = Path.Combine(_root, "foreign", "rhi-cli");
        Skill.Install(new[] { mine });
        Directory.CreateDirectory(foreign);
        File.WriteAllText(Path.Combine(foreign, "SKILL.md"), "---\nname: something-else\n---\n");

        var outcome = Skill.Uninstall(new[] { mine, Path.Combine(_root, "foreign"), Path.Combine(_root, "absent") });

        Assert.False(Directory.Exists(Path.Combine(mine, "rhi-cli")));
        Assert.True(File.Exists(Path.Combine(foreign, "SKILL.md")));
        Assert.Single(outcome.Done);
        Assert.Single(outcome.Failed);
    }

    [Theory]
    [InlineData("---\nname: rhi-cli\ndescription: x\n---\n", true)]
    [InlineData("﻿---\r\ndescription: x\r\nname: rhi-cli\r\n---\r\n", true)]
    [InlineData("---\nname: rhi-cli-extra\n---\n", false)]
    [InlineData("name: rhi-cli\n", false)]
    public void IsThisSkill_MatchesTheFrontMatterName(string text, bool expected) => Assert.Equal(expected, Skill.IsThisSkill(text));
}
