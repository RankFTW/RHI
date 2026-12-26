extern alias cli;

using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using cli::RHI.Cli;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using Xunit;
using PipeRequest = cli::RenoDXCommander.Services.ControlRequest;
using PipeReply = cli::RenoDXCommander.Services.ControlReply;
using Bridge = RenoDXCommander.Services.NrNexusBridgeInstall;

namespace RenoDXCommander.Tests;

[Collection("Nexus package install")]
public sealed class DxvkDx8PipelineTests
{
    private const string Option = "dxvk.enableGraphicsPipelineLibrary";
    private const string Original = "# " + Option + " = Auto\n[Game.exe]\r\ndxgi.enableHDR = True\n# π";

    // Inert files and a record in TestEnvironment's isolated data directory.
    internal sealed class Pair : IDisposable
    {
        private readonly LegacyGraphicsApiDetectionTests images = new();
        private readonly HttpClient http = new();
        internal readonly DxvkService Service;
        internal readonly DxvkInstalledRecord Record;
        internal string Root => Record.InstallPath;
        internal string Conf => Path.Combine(Root, "dxvk.conf");

        internal Pair(bool x86 = true, string config = Original)
        {
            Service = new(http, null!, null!, TestEnvironment.NewReleaseClient(http));
            Record = new()
            {
                GameName = "Pipeline-" + Guid.NewGuid().ToString("N"), Store = "Manual",
                InstallPath = Path.GetDirectoryName(images.Image("Game.exe", ["d3d8.dll"], x64: !x86))!,
                DxvkVersion = "v3.2.1", InstalledDlls = ["d3d8.dll", "d3d9.dll"], DeployedConf = true,
                Dx8FileHashes = new(),
            };
            foreach (var name in Record.InstalledDlls)
                Record.Dx8FileHashes[name] = DxvkService.Dx8Hash(images.Image(name, ["vulkan-1.dll"], x64: !x86, literal: name));
            File.WriteAllText(Conf, config, new UTF8Encoding(true));
            Record.Dx8FileHashes["dxvk.conf"] = DxvkService.Dx8Hash(Conf);
            Service.SaveRecord(Record);
        }

        internal Dx8PipelineSetting Set(bool enabled, bool x86 = true, string store = "Manual") =>
            Service.SetDx8Pipeline(Record.GameName, store, Root, x86, enabled);

        internal JsonNode Status(bool x86) =>
            ControlCommands.GraphicsStatus(Root, Service.FindRecord(Record.GameName, Root), x86)["dxvk"]!;

        public void Dispose()
        {
            Service.RemoveRecord(Record.GameName, Root);
            http.Dispose();
            images.Dispose();
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ManagedPairRoundTripsExactlyAndKeepsDllsAndVersion(bool x86)
    {
        using var pair = new Pair(x86);
        var original = File.ReadAllBytes(pair.Conf);
        Assert.Equal("auto", pair.Status(x86)["pipeline"]!.GetValue<string>());
        Assert.False(pair.Set(false, x86).Changed);
        var enabled = pair.Set(true, x86);
        Assert.Null(enabled.Error);
        Assert.True(enabled.Changed);
        Assert.True(enabled.ReduceStutter);
        Assert.Equal("v3.2.1", enabled.Record!.DxvkVersion);
        Assert.Equal("reduce-stutter", pair.Status(x86)["pipeline"]!.GetValue<string>());
        Assert.EndsWith(Option + " = True\r\n" + Original, File.ReadAllText(pair.Conf));
        Assert.Equal(DxvkService.Dx8Hash(pair.Conf), enabled.Record.Dx8FileHashes!["dxvk.conf"]);
        Assert.False(pair.Set(true, x86).Changed);
        Assert.True(pair.Set(false, x86).Changed);
        Assert.Equal(original, File.ReadAllBytes(pair.Conf));
        Assert.Equal("auto", pair.Status(x86)["pipeline"]!.GetValue<string>());
        foreach (var name in pair.Record.InstalledDlls)
            Assert.Equal(pair.Record.Dx8FileHashes![name], DxvkService.Dx8Hash(Path.Combine(pair.Root, name)));
    }

    [Fact]
    public void ExplicitTemplateDeploymentPreservesTheChoice()
    {
        using var pair = new Pair();
        Assert.True(pair.Set(true).Changed);
        var updated = pair.Service.DeployDx8Conf(pair.Record.GameName, pair.Record.Store, pair.Root, 0);
        Assert.True(DxvkService.ReadDx8Pipeline(pair.Root, updated, true).ReduceStutter);
        Assert.True(pair.Set(false).Changed);
        Assert.DoesNotContain(Option + " = True", File.ReadAllText(pair.Conf));
    }

    [Theory]
    [InlineData("old")]
    [InlineData("development")]
    [InlineData("lilium")]
    [InlineData("wrong-store")]
    [InlineData("wrong-bits")]
    [InlineData("edited-dll")]
    [InlineData("missing-dll")]
    [InlineData("dx9")]
    [InlineData("proxy")]
    [InlineData("plugin")]
    [InlineData("edited-config")]
    [InlineData("unowned-config")]
    [InlineData("missing-config")]
    [InlineData("incomplete-bridge")]
    public void RefusesUnexpectedOwnershipOrUnsupportedVersion(string problem)
    {
        using var pair = new Pair();
        var record = pair.Record;
        switch (problem)
        {
            case "old": record.DxvkVersion = "v2.0"; break;
            case "development": record.DxvkVersion = "v3.2.1-dev"; break;
            case "lilium": record.IsLiliumHdrMode = true; break;
            case "edited-dll": File.AppendAllText(Path.Combine(pair.Root, "d3d9.dll"), "changed"); break;
            case "missing-dll": File.Delete(Path.Combine(pair.Root, "d3d8.dll")); break;
            case "dx9": record.InstalledDlls.Remove("d3d8.dll"); break;
            case "proxy": record.IsProxyMode = true; break;
            case "plugin": record.InOptiScalerPlugins = true; break;
            case "edited-config": File.AppendAllText(pair.Conf, "\n# my notes"); break;
            case "unowned-config": record.Dx8FileHashes!.Remove("dxvk.conf"); break;
            case "missing-config": File.Delete(pair.Conf); break;
            case "incomplete-bridge": File.WriteAllText(Path.Combine(pair.Root, NrNexusBridgeInstall.Frontend(32)), "partial"); break;
        }
        pair.Service.SaveRecord(record);
        var before = File.Exists(pair.Conf) ? File.ReadAllBytes(pair.Conf) : null;
        var result = pair.Set(true, problem != "wrong-bits", problem == "wrong-store" ? "Steam" : "Manual");
        Assert.NotNull(result.Error);
        Assert.False(result.Changed);
        Assert.Null(result.ReduceStutter);
        Assert.Equal(before, File.Exists(pair.Conf) ? File.ReadAllBytes(pair.Conf) : null);
        Assert.Equal(record.DxvkVersion, pair.Service.FindRecord(record.GameName, pair.Root)!.DxvkVersion);
    }

    [Theory]
    [InlineData("dxvk.enableGraphicsPipelineLibrary = False")]
    [InlineData("# Comment\n[Other.exe]\n  DXVK.enableGraphicsPipelineLibrary\t= True")]
    [InlineData("[Game.exe]\r\ndxvk.enableGraphicsPipelineLibrary=Auto # keep")]
    public void NeverShadowsExistingSettingsEvenInManagedTemplates(string config)
    {
        using var pair = new Pair(config: config);
        var before = File.ReadAllBytes(pair.Conf);
        Assert.NotNull(pair.Set(true).Error);
        Assert.NotNull(pair.Set(false).Error);
        Assert.Null(pair.Status(true)["pipeline"]);
        Assert.NotNull(pair.Status(true)["pipelineError"]);
        Assert.Equal(before, File.ReadAllBytes(pair.Conf));
    }

    [Fact]
    public void CliAndPipeRequireTheDedicatedDx8Action()
    {
        string[] target = ["game", "graphics", "Game", "--action", "pipeline", "--route", "dxvk", "--api", "dx8"];
        string[] command = [.. target, "--exe", "Game.exe", "--pipeline", "reduce-stutter"];
        var parsed = PipeCommand.Parse(command);
        Assert.Null(parsed.Error);
        Assert.Equal("reduce-stutter", parsed.Request!.Options!["pipeline"]);
        Assert.NotNull(PipeCommand.Parse([.. target, "--pipeline", "auto"]).Error);
        Assert.NotNull(PipeCommand.Parse([.. command, "--force"]).Error);
        Assert.NotNull(PipeCommand.Parse([.. command, "--variant", "stable"]).Error);
        Assert.NotNull(PipeCommand.Parse([.. command, "--pipeline", "auto"]).Error);
        Assert.NotNull(PipeCommand.Parse(["game", "graphics", "Game", "--pipeline", "auto"]).Error);
        var request = new ControlRequest(ControlPipe.ProtocolVersion, "game-graphics", "Game", Options: new(parsed.Request.Options));
        Assert.Null(GraphicsControlOptions.Parse(request, out var valid));
        Assert.Equal("reduce-stutter", valid.Pipeline);
        foreach (var (name, value) in new[] { ("action", "install"), ("route", "d3d8to9"), ("api", "dx9"),
            ("exe", @"..\game.exe"), ("pipeline", "false"), ("force", "false"), ("borderless", "off") })
        {
            var changed = request with { Options = new(request.Options!) { [name] = value } };
            Assert.NotNull(GraphicsControlOptions.Parse(changed, out _));
        }
    }

    [Fact]
    public async Task McpAcceptsOnlyTheSameModes()
    {
        var requests = new List<PipeRequest>();
        Task<PipeReply?> Send(PipeRequest request, TimeSpan timeout)
        {
            requests.Add(request);
            return Task.FromResult<PipeReply?>(PipeReply.Success(new JsonObject()));
        }
        foreach (var mode in new[] { "1", "auto", "reduce-stutter" })
        {
            var args = new JsonObject { ["game"] = "Game", ["action"] = "pipeline", ["route"] = "dxvk",
                ["api"] = "dx8", ["exe"] = "Game.exe", ["pipeline"] = mode };
            await McpServer.HandleMessageAsync(new JsonObject
            {
                ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "tools/call",
                ["params"] = new JsonObject { ["name"] = "rhi_game_graphics", ["arguments"] = args },
            }, Send);
        }
        Assert.Equal(new[] { "auto", "reduce-stutter" }, requests.Select(r => r.Options!["pipeline"]));
    }
}

public sealed partial class NrNexusBridgePackageTests
{
    [Fact]
    public void DxvkDx8PipelineTests_MatchingBridgeKeepsLaunchProfileAfterBothChanges()
    {
        using var pair = new DxvkDx8PipelineTests.Pair();
        var exe = Path.Combine(pair.Root, "Game.exe");
        var target = Bridge.Select(pair.Root, exe, GraphicsApiType.DirectX8, true, pair.Record);
        Bridge.Install(pair.Root, target, Staged(), null, Version, null, Log);
        var initial = Bridge.LaunchProfile(pair.Root);
        Assert.NotNull(initial?.LayerDirectory);
        foreach (bool enabled in new[] { true, false })
        {
            var result = pair.Set(enabled);
            Assert.Null(result.Error);
            Assert.True(result.Changed);
            Assert.Equal(initial, Bridge.LaunchProfile(pair.Root));
        }
        Bridge.Uninstall(pair.Root, Log);
        Assert.Equal("auto", pair.Status(true)["pipeline"]!.GetValue<string>());
    }
}
