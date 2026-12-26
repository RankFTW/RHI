using System.Net.Http;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using Xunit;
using API = RenoDXCommander.Models.GraphicsApiType;
using FakeStore = RenoDXCommander.Tests.InstallFolderMigrationTests.FakeStore;

namespace RenoDXCommander.Tests;

public sealed class ReShadeHostNameTests : IDisposable
{
    private readonly LegacyGraphicsApiDetectionTests _files = new();
    private readonly HttpClient _http = new(new Offline());
    private sealed class Offline : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            throw new InvalidOperationException("No network in this test.");
    }

    public void Dispose()
    {
        _files.Dispose();
        _http.Dispose();
    }

    private static GameCardViewModel Card(string folder, API api, string existing) => new()
    {
        GameName = "Game", InstallPath = folder, GraphicsApi = api, DetectedApis = [api],
        Is32Bit = api == API.DirectX8, RsInstalledFile = existing, RsStatus = GameStatus.Installed,
        RsRecord = new() { GameName = "Game", InstallPath = folder, InstalledAs = existing, AddonType = AuxInstallService.TypeReShade }
    };

    // Capture both the collision check and the file name passed to installation.
    private async Task CheckUpdate(GameCardViewModel card, string? expected, string? user = null,
        string? manifest = null, bool optedOut = false)
    {
        var aux = FakeStore.Create<IAuxInstallService>(out var install);
        var overrides = FakeStore.Create<IDllOverrideService>(out var settings);
        card.DllOverrideEnabled = user != null;
        settings.Handlers["get_ManifestDllOverrideOptOuts"] = _ =>
            optedOut ? new HashSet<string> { card.GameName } : new HashSet<string>();
        settings.Handlers[nameof(IDllOverrideService.GetDllOverride)] = _ => new DllOverrideConfig { ReShadeFileName = user ?? "" };
        List<string?> names = [];
        install.Handlers[nameof(IAuxInstallService.ResolveReShadeDestName)] = args =>
        {
            names.Add((string?)args![2]);
            return args[2];
        };
        install.Handlers[nameof(IAuxInstallService.InstallReShadeAsync)] = args =>
        {
            names.Add((string?)args![4]);
            return Task.FromResult(card.RsRecord!);
        };
        var service = new UpdateOrchestrationService(null!, aux, null!, null!, null!, null!, _http);
        await service.UpdateAllReShadeAsync([card], overrides, null, () => { },
            manifestDllResolver: _ => new ManifestDllNames { ReShade = manifest });
        if (expected == null) Assert.Empty(names);
        else Assert.Equal(new[] { expected, expected }, names);
    }

    [Theory]
    [InlineData("", "shaderapidx11.dll", false)]
    [InlineData("bin", "rendersystemdx11.dll", false)]
    [InlineData("bin/win64", "shaderapidx11.dll", false)]
    [InlineData("bin/win64", "rendersystemdx11.dll", true)]
    public async Task DirectDx11KeepsTheRealRendererNameAcrossUpdates(string subfolder, string module, bool dxgi)
    {
        var root = Path.GetDirectoryName(_files.Image("client.exe", [], x64: true))!;
        var dir = Directory.CreateDirectory(Path.Combine(root, subfolder)).FullName;
        _files.Image(Path.Combine(dir, module), dxgi ? ["dxgi.dll"] : [], ["d3d11.dll"], x64: true);
        var expected = dxgi ? "dxgi.dll" : "d3d11.dll";
        var card = Card(dir, API.DirectX11, expected);
        Assert.Equal(expected, MainViewModel.ReShadeHostName(card));
        await CheckUpdate(card, expected);
        await CheckUpdate(card, "winmm.dll", user: "winmm.dll", manifest: "version.dll");
        await CheckUpdate(card, "version.dll", user: "", manifest: "version.dll");
        await CheckUpdate(card, expected, manifest: "version.dll", optedOut: true);
        Assert.Equal(expected, card.RsRecord!.InstalledAs);
    }

    [Fact]
    public async Task AChangedRendererOrAStaleRecordDoesNotChooseAnotherArchitecture()
    {
        var root = Path.GetDirectoryName(_files.Image("client.exe", [], x64: true))!;
        var card = Card(root, API.DirectX11, "d3d11.dll");
        _files.Image("shaderapidx11.dll", ["d3d11.dll"]);
        Assert.Null(MainViewModel.ReShadeHostName(card));
        await CheckUpdate(card, null);
        _files.Image("shaderapidx11.dll", ["d3d11.dll"], x64: true);
        _files.Image("rendersystemdx11.dll", ["d3d11.dll", "dxgi.dll"], x64: true);
        Assert.Null(MainViewModel.ReShadeHostName(card));
        await CheckUpdate(card, null);
        await CheckUpdate(card, "d3d11.dll", user: "d3d11.dll");
    }

    [Fact]
    public async Task UnclaimedDx8OrBrokenReceiptCannotReplaceTheConverter()
    {
        var root = Path.GetDirectoryName(_files.Image("client.exe", ["d3d8.dll"]))!;
        var card = Card(root, API.DirectX8, "d3d8.dll");
        Assert.Equal("d3d8.dll", MainViewModel.ReShadeHostName(card));
        _files.Image("d3d8.dll", ["user32.dll"]);
        Assert.False(AuxInstallService.IsLegacyProxy(root, "d3d8.dll"));
        Assert.Equal("d3d8.dll", MainViewModel.ReShadeHostName(card));
        var proxy = _files.Image("d3d8.dll", ["d3d9.dll"]);
        var original = File.ReadAllBytes(proxy);
        Assert.Null(MainViewModel.ReShadeHostName(card));
        await CheckUpdate(card, null);
        await CheckUpdate(card, "d3d9.dll", user: "d3d9.dll");
        Assert.False(AuxInstallService.RenameReShadeDll(card.GameName, root, "d3d8.dll", "ReShade32.asi").Renamed);
        Assert.NotNull(AuxInstallService.ReShadeTargetBlockedReason(card.GameName, root, "d3d8.dll"));
        File.WriteAllText(Path.Combine(root, ".rhi-legacy-graphics.json"), "{broken");
        await CheckUpdate(card, null);
        Assert.Equal(original, File.ReadAllBytes(proxy));
        Assert.False(File.Exists(proxy + ".original"));
    }

    private const string Assets = "RHI_NEXUS_LEGACY_TEST_ASSETS";
    public sealed class WrapperFactAttribute : FactAttribute
    {
        public WrapperFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(Assets)))
                Skip = $"Set {Assets} to the pinned dgVoodoo2 and d3d8to9 package directory.";
        }
    }

    [WrapperFact]
    public async Task VerifiedLegacyOutputsAreRecheckedBeforeChangingAProxy()
    {
        var root = Path.GetDirectoryName(_files.Image("player.exe", ["d3d8.dll"]))!;
        var service = new DgVoodooService(_http);
        var assets = Environment.GetEnvironmentVariable(Assets)!;
        foreach (var (route, package, host) in new[]
        {
            (LegacyGraphicsRoute.DgVoodoo11, "dg/dgVoodoo2_87_8.zip", "dxgi.dll"),
            (LegacyGraphicsRoute.DgVoodoo12, "dg/dgVoodoo2_87_8.zip", "dxgi.dll"),
            (LegacyGraphicsRoute.D3D8To9, "89/d3d8.dll", "d3d9.dll"),
        })
        {
            await service.InstallLegacyAsync(Path.Combine(root, "player.exe"), API.DirectX8, route,
                archivePath: Path.Combine(assets, package));
            var card = Card(root, API.DirectX8, "d3d8.dll");
            var proxy = Path.Combine(root, "d3d8.dll");
            var before = File.ReadAllBytes(proxy);
            Assert.Equal(host, MainViewModel.ReShadeHostName(card));
            await CheckUpdate(card, host);
            await CheckUpdate(card, "winmm.dll", user: "winmm.dll", manifest: "version.dll");
            await CheckUpdate(card, "version.dll", manifest: "version.dll");
            await CheckUpdate(card, null, user: "d3d8.dll");
            card.Is32Bit = false;
            await CheckUpdate(card, null);
            card.Is32Bit = true;
            Assert.False(AuxInstallService.RenameReShadeDll(card.GameName, root, "d3d8.dll", host).Renamed);
            var receipt = Path.Combine(root, ".rhi-legacy-graphics.json");
            File.Move(receipt, receipt + ".saved");
            if (route == LegacyGraphicsRoute.D3D8To9) await CheckUpdate(card, null);
            else await CheckUpdate(card, "dxgi.dll");
            File.Move(receipt + ".saved", receipt);
            Assert.Equal(before, File.ReadAllBytes(proxy));
            await service.RemoveLegacyAsync(root);
        }
    }
}
