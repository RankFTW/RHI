extern alias cli;

using System.Text.Json.Nodes;
using cli::RHI.Cli;
using RenoDXCommander.Services;
using Xunit;
using PipeRequest = cli::RenoDXCommander.Services.ControlRequest;
using PipeReply = cli::RenoDXCommander.Services.ControlReply;

namespace RenoDXCommander.Tests;

public class CliLegacyGraphicsTests
{
    [Theory]
    [InlineData("ddraw", "DirectDraw")]
    [InlineData("glide", "Glide")]
    public void ApiOverridesFollowTheAvailableItems(string api, string expected)
    {
        Assert.Null(ControlCommands.ParseApi(api, ["Auto", "DirectX9"]));
        Assert.Equal(expected, ControlCommands.ParseApi(api, ["Auto", "DirectDraw", "Glide", "DirectX9"]));
    }

    [Fact]
    public void ReadByDefaultAndRequireExplicitRemovalRoute()
    {
        var result = PipeCommand.Parse(["game", "graphics", "Game One", "--store", "Steam"]);
        Assert.Null(result.Error);
        Assert.Equal("game-graphics", result.Request!.Command);
        Assert.Equal("Steam", result.Request.Store);
        Assert.Null(result.Request.Options);
        Assert.NotNull(PipeCommand.Parse(["game", "graphics", "Game", "--action", "uninstall"]).Error);
        Assert.Null(PipeCommand.Parse(["game", "graphics", "Game", "--action", "uninstall", "--route", "dxvk"]).Error);
        Assert.Null(PipeCommand.Parse(["game", "graphics", "Game", "--action", "recover-uninstall", "--force"]).Error);
        Assert.NotNull(PipeCommand.Parse(["game", "graphics", "Game", "--action", "recover-uninstall", "--route", "dxvk"]).Error);
        Assert.NotNull(PipeCommand.Parse(["game", "graphics", "Game", "--action", "status", "--action", "uninstall", "--route", "dxvk"]).Error);
    }

    [Theory]
    [InlineData("dxvk", "dx8", "Game.exe", "variant", "development", true)]
    [InlineData("dgvoodoo11", "glide", "Game.exe", "borderless", "on", true)]
    [InlineData("dgvoodoo12", "ddraw", "Game.exe", "borderless", "off", true)]
    [InlineData("dgvoodoo12", "dx8", @"..\Game.exe", "borderless", "on", false)]
    [InlineData("dgvoodoo12", "dx8", "dir/Game.exe", "borderless", "on", false)]
    [InlineData("dgvoodoo12", "dx8", "Game.exe", "borderless", "auto", false)]
    [InlineData("d3d8to9", "dx8", "Game.exe", "borderless", "off", false)]
    [InlineData("dxvk", "dx9", "Game.exe", "variant", "stable", false)]
    [InlineData("dxvk", "dx8", "Game.exe", "variant", "2", false)]
    [InlineData("dxvk", "dx8", "Game.exe", "custom-file", "other.zip", false)]
    public void PreviewValidatesOptionsBeforeConnecting(string route, string api, string exe, string key, string value, bool valid)
    {
        var command = PipeCommand.Parse(["game", "graphics", "Game", "--action", "preview", "--route", route,
            "--api", api, "--exe", exe, "--" + key, value]);
        Assert.Equal(valid, command.Error == null);
        Assert.Equal(valid, command.Request != null);
    }

    [Fact]
    public async Task McpPassesOnlyValidatedOptions()
    {
        var requests = new List<PipeRequest>();
        Task<PipeReply?> Send(PipeRequest request, TimeSpan timeout)
        {
            requests.Add(request);
            return Task.FromResult<PipeReply?>(PipeReply.Success(new JsonObject()));
        }

        async Task Call(JsonObject args)
        {
            await McpServer.HandleMessageAsync(new JsonObject
            {
                ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "tools/call",
                ["params"] = new JsonObject { ["name"] = "rhi_game_graphics", ["arguments"] = args },
            }, Send);
        }

        await Call(new() { ["game"] = "Game", ["action"] = "install", ["route"] = "d3d8to9",
            ["api"] = "dx8", ["exe"] = "Game.exe", ["force"] = true });
        await Call(new() { ["game"] = "Game", ["action"] = "uninstall", ["route"] = "dxvk", ["force"] = "true" });
        await Call(new() { ["game"] = "Game", ["action"] = "status", ["path"] = "other" });
        var request = Assert.Single(requests);
        Assert.Equal("game-graphics", request.Command);
        Assert.Equal("d3d8to9", request.Options!["route"]);
        Assert.True(bool.Parse(request.Options["force"]));
    }

    [Fact]
    public void PipeAlsoRejectsUnknownKeysAndUnexpectedPaths()
    {
        var request = new ControlRequest(ControlPipe.ProtocolVersion, "game-graphics", "Game",
            Options: new() { ["action"] = "install", ["route"] = "dxvk", ["api"] = "dx8", ["exe"] = "Game.exe" });
        Assert.Null(GraphicsControlOptions.Parse(request, out _));
        Assert.NotNull(GraphicsControlOptions.Parse(request with { Value = "unrelated.zip" }, out _));
        request.Options!["folder"] = "..";
        Assert.NotNull(GraphicsControlOptions.Parse(request, out _));
    }

    [Theory]
    [InlineData("dx9", "x86", null, null)]
    [InlineData("D3D10", "32", "DirectX10", null)]
    [InlineData("vulkan", "32", "Vulkan", null)]
    [InlineData("default", "32", "Auto", null)]
    [InlineData("dx9", "x64", null, "64-bit")]
    public async Task GameOverridesCheckTheWholeRequestBeforeSavingEvenWithForce(
        string api, string bits, string? newApi, string? newBits)
    {
        var parsed = PipeCommand.Parse(["game", "overrides", "Game One", "--store", "Steam",
            "--api", api, "--bitness", bits, "--exclude-updates", "reshade", "--force"]);
        Assert.Null(parsed.Error);
        var request = parsed.Request!;
        Assert.Equal("game-overrides", request.Command);
        Assert.Equal("Steam", request.Store);
        Assert.True(ControlCommands.OptFlag(request.Options, "force"));
        var selected = ControlCommands.ParseApi(request.Options!["api"], DetailPanelBuilder.ApiItems);
        var bitness = ControlCommands.ParseBitness(request.Options["bitness"]);
        Assert.NotNull(selected);
        Assert.NotNull(bitness);

        var root = Directory.CreateTempSubdirectory("rhi-graphics-overrides-");
        try
        {
            var clean = await DetailPanelBuilder.CheckGraphicsOverridesAsync(root.FullName, selected, "DirectX9", bitness, "32-bit");
            Assert.Equal((newApi, newBits, false), clean);
            File.WriteAllText(Path.Combine(root.FullName, NrNexusBridgeInstall.Frontend(32)), "");
            var guarded = await DetailPanelBuilder.CheckGraphicsOverridesAsync(root.FullName, selected, "DirectX9", bitness, "32-bit");
            Assert.Equal((newApi, newBits, newApi != null || newBits != null), guarded);
            Assert.False((await DetailPanelBuilder.CheckGraphicsOverridesAsync(root.FullName)).Blocked);
        }
        finally { root.Delete(recursive: true); }
    }

    [Fact]
    public void SharedFolderAndIncompleteBridgeCannotLookClean()
    {
        var root = Directory.CreateTempSubdirectory("rhi-graphics-cli-");
        try
        {
            Assert.Null(ControlCommands.GraphicsFolderBlock(root.FullName, []));
            Assert.NotNull(ControlCommands.GraphicsFolderBlock(root.FullName, [root.FullName + Path.DirectorySeparatorChar]));
            File.WriteAllText(Path.Combine(root.FullName, NrNexusBridgeInstall.Frontend(32)), "");
            Directory.CreateDirectory(Path.Combine(root.FullName, ".rhi-legacy-graphics.pending"));
            var state = ControlCommands.GraphicsStatus(root.FullName, null, true);
            Assert.Equal("incomplete", state["bridge"]!["state"]!.GetValue<string>());
            Assert.Equal("interrupted", state["legacy"]!["state"]!.GetValue<string>());
        }
        finally { root.Delete(recursive: true); }
    }
}
