using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RenoDXCommander.Services;
using Xunit;
using API = RenoDXCommander.Models.GraphicsApiType;
using Route = RenoDXCommander.Services.LegacyGraphicsRoute;

namespace RenoDXCommander.Tests;

public sealed class LegacyGraphicsServiceTests : IDisposable
{
    private readonly LegacyGraphicsApiDetectionTests _files = new();
    private readonly HttpClient _http = new(new NoDownload());

    private sealed class NoDownload : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            throw new NotSupportedException("Network access during an offline check.");
    }

    public void Dispose()
    {
        _http.Dispose();
        _files.Dispose();
    }

    [Theory]
    [InlineData("ddraw.dll", API.DirectDraw, false, Route.DgVoodoo11, "DDraw.dll,D3DImm.dll,dgVoodoo.conf")]
    [InlineData("d3dim700.dll", API.DirectDraw, false, Route.DgVoodoo12, "DDraw.dll,D3DImm.dll,dgVoodoo.conf")]
    [InlineData("glide.dll", API.Glide, false, Route.DgVoodoo11, "Glide.dll,dgVoodoo.conf")]
    [InlineData("GLIDE2X.DLL", API.Glide, true, Route.DgVoodoo12, "Glide2x.dll,dgVoodoo.conf")]
    [InlineData("glide3x.dll", API.Glide, true, Route.DgVoodoo11, "Glide3x.dll,dgVoodoo.conf")]
    [InlineData("d3d8.dll", API.DirectX8, false, Route.D3D8To9, "D3D8.dll")]
    [InlineData("d3d8.dll", API.DirectX8, false, Route.DgVoodoo12, "D3D8.dll,dgVoodoo.conf")]
    [InlineData("d3d9.dll", API.DirectX9, true, Route.DgVoodoo12, "D3D9.dll,dgVoodoo.conf")]
    public void PreviewUsesTheExactPeAndImportedAbi(string import, API api, bool x64, Route route, string files)
    {
        string exe = _files.Image("game.exe", [], [import], x64);
        var plan = DgVoodooService.PreviewLegacy(exe, api, route, forceBorderless: route != Route.D3D8To9);
        Assert.Equal(x64, plan.Is64Bit);
        Assert.Equal(route != Route.D3D8To9, plan.ForceBorderless);
        Assert.Equal(files, string.Join(",", plan.Files));
        Assert.Single(Directory.GetFileSystemEntries(Path.GetDirectoryName(exe)!));
        Assert.Null(DgVoodooService.VerifiedLegacy(Path.GetDirectoryName(exe)!));
    }

    [Theory]
    [InlineData("d3d8.dll", API.DirectX8, true, Route.D3D8To9)]
    [InlineData("d3d8.dll", API.DirectX8, true, Route.DgVoodoo11)]
    [InlineData("ddraw.dll", API.DirectDraw, true, Route.DgVoodoo12)]
    [InlineData("d3d8.dll", API.DirectDraw, false, Route.DgVoodoo11)]
    [InlineData("glide.dll", API.Glide, false, Route.D3D8To9)]
    [InlineData("kernel32.dll", API.Glide, false, Route.DgVoodoo12)]
    public void UnsupportedOrUnprovenInputIsNotSubstituted(string import, API api, bool x64, Route route)
    {
        string exe = _files.Image("game.exe", [import], x64: x64, literal: "glide3x.dll");
        Assert.Throws<InvalidOperationException>(() => DgVoodooService.PreviewLegacy(exe, api, route));
    }

    [Theory]
    [InlineData("D3D8.dll")]
    [InlineData("d3d8.dll.original")]
    [InlineData("dgVoodoo.conf")]
    [InlineData("dxvk.conf")]
    [InlineData("ddraw.dll")]
    [InlineData("d3d9.dll")]
    [InlineData("Glide2x.dll")]
    public async Task ExistingFilesPreventDeploymentBeforeDownload(string file)
    {
        string exe = _files.Image("game.exe", ["d3d8.dll"]);
        string dir = Path.GetDirectoryName(exe)!;
        string target = Path.Combine(dir, file);
        File.WriteAllText(target, "player file");
        var service = new DgVoodooService(_http);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.InstallLegacyAsync(exe, API.DirectX8, Route.DgVoodoo11));
        Assert.Equal("player file", File.ReadAllText(target));
        Assert.False(DgVoodooService.HasLegacyInstall(dir));
    }

    [Theory]
    [InlineData(Route.D3D8To9)]
    [InlineData(Route.DgVoodoo11)]
    public async Task LocalInputMustMatchEntireOfficialPackage(Route route)
    {
        string exe = _files.Image("game.exe", ["d3d8.dll"]);
        var service = new DgVoodooService(_http);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.InstallLegacyAsync(exe, API.DirectX8, route, archivePath: exe));
        Assert.Contains("SHA-256", error.Message);
        Assert.Single(Directory.GetFileSystemEntries(Path.GetDirectoryName(exe)!));
    }

    [Theory]
    [InlineData(Route.DgVoodoo11, "d3d11_fl11_0")]
    [InlineData(Route.DgVoodoo12, "d3d12_fl11_0")]
    public void OnlyAnExactCurrentOrHistoricalConfigCanBeClaimed(Route route, string output)
    {
        string dir = Path.GetDirectoryName(_files.Image("game.exe", ["d3d8.dll"]))!;
        string record = Path.Combine(dir, ".rhi-legacy-graphics.json");
        var install = new LegacyGraphicsInstall(API.DirectX8, route, "2.87.8", false, true, ["D3D8.dll", "dgVoodoo.conf"]);
        const string banner = "; Managed by RHI\r\n[General]\r\n";
        const string fake = "\r\n[GeneralExt]\r\nFullscreenAttributes = fake\r\n";
        const string glide = "\r\n[Glide]\r\n3DfxWatermark = false\r\n\r\n[DirectX]\r\n";
        const string tail = "DisableAndPassThru = false\r\ndgVoodooWatermark = false\r\n";
        string api = $"OutputAPI = {output}\r\n";
        string fixedWindow = banner + "FullScreenMode = false\r\nScalingMode = stretched_ar\r\n" + api + fake + glide
            + "AppControlledScreenMode = false\r\n" + tail + "\r\n";
        string current = fixedWindow.Replace("FullscreenAttributes", "WindowedAttributes = borderless,fullscreensize\r\nFullscreenAttributes");
        string historical = banner + api + fake + glide + tail;
        string follow = banner + api + glide + tail;

        void Claim(bool force, string config)
        {
            var hashes = new Dictionary<string, string>
            {
                ["D3D8.dll"] = "B146E52AB045CE870174CA888A14C3E40B43CF3C7F3C4321737066B63DB5FF93",
                ["dgVoodoo.conf"] = Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(config))),
            };
            File.WriteAllBytes(record, JsonSerializer.SerializeToUtf8Bytes(new
            {
                Schema = 1, Executable = "game.exe", Install = install with { ForceBorderless = force }, Hashes = hashes,
            }));
        }

        Claim(true, current);
        Assert.True(DgVoodooService.GetLegacyInstall(dir)?.ForceBorderless);
        Claim(true, fixedWindow);
        Assert.True(DgVoodooService.GetLegacyInstall(dir)?.ForceBorderless);
        Claim(true, historical);
        Assert.True(DgVoodooService.GetLegacyInstall(dir)?.ForceBorderless);
        Claim(false, follow);
        Assert.False(DgVoodooService.GetLegacyInstall(dir)?.ForceBorderless);
        Claim(false, historical);
        Assert.Throws<InvalidOperationException>(() => DgVoodooService.GetLegacyInstall(dir));
        Claim(true, historical + "; player change");
        Assert.Throws<InvalidOperationException>(() => DgVoodooService.GetLegacyInstall(dir));
        Claim(true, current.Replace("Mode = false", "Mode = true"));
        Assert.Throws<InvalidOperationException>(() => DgVoodooService.GetLegacyInstall(dir));
    }

    [Theory]
    [InlineData(32)]
    [InlineData(64)]
    public async Task EvenAnIncompleteBridgeReservesTheConverter(int bits)
    {
        string exe = _files.Image("game.exe", ["d3d9.dll"], x64: bits == 64);
        string dir = Path.GetDirectoryName(exe)!;
        File.WriteAllText(Path.Combine(dir, NrNexusBridgeInstall.Frontend(bits)), "bridge");
        var service = new DgVoodooService(_http);
        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.InstallLegacyAsync(exe, API.DirectX9, Route.DgVoodoo11));
        Assert.Contains("Remove NR Nexus Bridge", refused.Message);

        string pending = Directory.CreateDirectory(Path.Combine(dir, ".rhi-legacy-graphics.pending")).FullName;
        string dll = Path.Combine(dir, "D3D9.dll");
        File.WriteAllText(dll, "unmodified");
        var conflict = await Assert.ThrowsAsync<InvalidOperationException>(() => service.RemoveLegacyAsync(dir));
        Assert.Contains("Remove NR Nexus Bridge", conflict.Message);
        Assert.True(Directory.Exists(pending));
        Assert.Equal("unmodified", File.ReadAllText(dll));
    }

    [Fact]
    public async Task RemovalChecksTheRequestedRouteAfterAcquiringTheFolderLock()
    {
        string dir = Path.GetDirectoryName(_files.Image("game.exe", ["d3d8.dll"]))!;
        var service = new DgVoodooService(_http);
        var gate = DgVoodooService.LegacyFolderLock(dir);
        await gate.WaitAsync();
        Task removal;
        string pending = Path.Combine(dir, ".rhi-legacy-graphics.pending");
        try
        {
            removal = service.RemoveLegacyAsync(dir, default, Route.D3D8To9, requireRecovery: false);
            Directory.CreateDirectory(pending);
        }
        finally { gate.Release(); }

        var interrupted = await Assert.ThrowsAsync<InvalidOperationException>(() => removal);
        Assert.Contains("transaction changed", interrupted.Message);
        Assert.True(Directory.Exists(pending));
        Directory.Delete(pending);
        var recovered = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.RemoveLegacyAsync(dir, default, null, requireRecovery: true));
        Assert.Contains("transaction changed", recovered.Message);
        var removed = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.RemoveLegacyAsync(dir, default, Route.D3D8To9, requireRecovery: false));
        Assert.Contains("route changed", removed.Message);
        await service.RemoveLegacyAsync(dir);
    }

    [Fact]
    public async Task ACorruptOrPendingRecordDoesNotAuthoriseRemoval()
    {
        string exe = _files.Image("game.exe", ["d3d8.dll"]);
        string dir = Path.GetDirectoryName(exe)!;
        string record = Path.Combine(dir, ".rhi-legacy-graphics.json");
        string target = Path.Combine(dir, "d3d8.dll");
        File.WriteAllText(target, "player file");
        File.WriteAllText(record, """{"Schema":1,"Files":["game.exe","d3d8.dll"]}""");
        var service = new DgVoodooService(_http);
        Assert.True(DgVoodooService.HasLegacyInstall(dir));
        Assert.Throws<InvalidOperationException>(() => DgVoodooService.VerifiedLegacy(dir));
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.RemoveLegacyAsync(dir));
        string pending = Directory.CreateDirectory(Path.Combine(dir, ".rhi-legacy-graphics.pending")).FullName;
        File.WriteAllText(Path.Combine(pending, "journal.json"), "null");
        Assert.True(DgVoodooService.HasPendingLegacy(dir));
        Assert.Throws<InvalidOperationException>(() => DgVoodooService.VerifiedLegacy(dir));
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.RemoveLegacyAsync(dir));
        Assert.True(File.Exists(exe));
        Assert.Equal("player file", File.ReadAllText(target));
    }
}
