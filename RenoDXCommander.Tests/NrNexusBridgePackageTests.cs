using System.Buffers.Binary;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RenoDXCommander.Services;
using Xunit;
using Xunit.Abstractions;
using Package = RenoDXCommander.Services.NrNexusPackage;

namespace RenoDXCommander.Tests;

[Collection("Nexus package install")]
public sealed partial class NrNexusBridgePackageTests(ITestOutputHelper output) : IDisposable
{
    private const string Version = "2.3.0";
    private const string Source = "0123456789abcdef0123456789abcdef01234567";
    private const string Front32 = "Bridge/renodx-dlss5-bridge.addon32";
    private const string Carrier = "Bridge/nexus-carrier.exe";
    private const string Nr = "NR-Nexus/nvngx_dlssnr.dll";
    private const string Notice = "licenses/ReShade/Runtime/ReShade-LICENSE.md";
    private readonly string _root = Directory.CreateTempSubdirectory("rhi-nexus-bridge-").FullName;
    private readonly LegacyGraphicsApiDetectionTests _images = new();
    private readonly HttpClient _offline = new(new Transport());
    private string Target => Path.Combine(_root, "stage");
    private NrNexusBridgePackage Resolver => new(_offline, _root, output.WriteLine);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public void Dispose()
    {
        _offline.Dispose();
        _images.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    private sealed class Transport(byte[]? archive = null) : HttpMessageHandler
    {
        public int Calls { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            if (archive == null) throw new InvalidOperationException("Unexpected network access during offline stage.");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(archive) });
        }
    }

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
    private static byte[] Encode(object value) => JsonSerializer.SerializeToUtf8Bytes(value, Json);

    // Synthetic Win32 version resources. No real runtime, executable code or DLL load.
    private static byte[] VersionInfo(string original, bool dxvk, string productVersion)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.Unicode);
        void Pad() { while (stream.Position % 4 != 0) writer.Write((byte)0); }
        void Block(string key, int length, bool text, Action body)
        {
            Pad();
            long pos = stream.Position;
            writer.Write((ushort)0);
            writer.Write((ushort)length);
            writer.Write((ushort)(text ? 1 : 0));
            writer.Write(Encoding.Unicode.GetBytes(key + "\0"));
            Pad();
            body();
            long end = stream.Position;
            stream.Position = pos;
            writer.Write((ushort)(end - pos));
            stream.Position = end;
        }
        void Value(string name, string value) => Block(name, value.Length + 1, true,
            () => writer.Write(Encoding.Unicode.GetBytes(value + "\0")));
        Block("VS_VERSION_INFO", 52, false, () =>
        {
            var v = System.Version.Parse(productVersion);
            uint ms = ((uint)v.Major << 16) | (uint)v.Minor;
            uint ls = ((uint)Math.Max(0, v.Build) << 16) | (uint)Math.Max(0, v.Revision);
            foreach (uint word in new uint[] { 0xfeef04bd, 0x10000, ms, ls, ms, ls, 0x3f, 0, 0x40004, 2, 0, 0, 0 })
                writer.Write(word);
            Block("StringFileInfo", 0, true, () => Block("040904B0", 0, true, () =>
            {
                Value("FileVersion", productVersion);
                Value("ProductVersion", productVersion);
                Value("OriginalFilename", original);
                Value("ProductName", dxvk ? "DXVK" : "NR Nexus");
                if (dxvk) Value("FileDescription", "Direct3D 9 Runtime");
            }));
            Block("VarFileInfo", 0, true, () => Block("Translation", 4, false, () =>
            {
                writer.Write((ushort)0x409);
                writer.Write((ushort)1200);
            }));
        });
        return stream.ToArray();
    }

    private byte[] Pe(string filename, bool x86 = false, bool host = false, string? fault = null, string[]? exports = null,
        bool dxvk = false, string? import = null, string productVersion = Version)
    {
        var bytes = File.ReadAllBytes(_images.Image(Path.GetFileName(filename), [], x64: !x86));
        void Word(int p, int v) => BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(p), (ushort)v);
        void Dword(int p, uint v) => BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(p), v);
        void Put(int p, string text) => Encoding.ASCII.GetBytes(text, bytes.AsSpan(p));
        int sh = 0x98 + (x86 ? 224 : 240), dirs = 0x98 + (x86 ? 96 : 112);
        bool dll = !filename.EndsWith(".exe", StringComparison.Ordinal);
        Word(0x80 + 22, (dll ? 0x2002 : 2) | (x86 ? 0x100 : 0x20));
        Word(0x98 + 68, 3);
        Dword(sh + 36, 0x40000040);
        if (host)
        {
            Put(sh, ".rdata");
            Dword(dirs, 0x1000);
            exports ??= ["ReShadeNexusVirtualFullscreenV1", "ReShadeNexusReadVirtualFullscreenV1",
                "ReShadeNexusSetFullscreenPolicyV1", "ReShadeNexusSelectFullscreenV1", "ReShadeNexusDelegateWglSwap"];
            Put(0x400, "NR-VK-FSE/1 create\0NR-WGL-FSE/2 policy=\0NR-D3D9-EX/2");
            if (fault != "dxvk") Put(0x480, "NR-DXVK-FSE/1 policy=");
            if (fault != "pixel") Put(0x4c0, "NR-WGL-PFD/1");
        }
        else
        {
            Put(sh, ".rsrc");
            Dword(dirs + 16, 0x1000); Dword(dirs + 20, 0x1000);
            Word(0x20e, 1); Dword(0x210, 16); Dword(0x214, 0x80000018);
            Word(0x226, 1); Dword(0x228, 1); Dword(0x22c, 0x80000030);
            Word(0x23e, 1); Dword(0x240, 0x409); Dword(0x244, 0x48);
            var version = VersionInfo(Path.GetFileName(filename), dxvk, productVersion);
            Dword(0x248, 0x1100); Dword(0x24c, (uint)version.Length);
            version.CopyTo(bytes, 0x300);
        }
        if (import != null)
        {
            Dword(dirs + 8, 0x1500); Dword(dirs + 12, 40);
            Dword(0x70c, 0x1540);
            Put(0x740, import + "\0");
        }
        if (exports != null)
        {
            Dword(dirs, 0x1700);
            Dword(dirs + 4, 0x300);
            Dword(0x914, (uint)exports.Length); Dword(0x918, (uint)exports.Length);
            Dword(0x91c, 0x1740); Dword(0x920, 0x1760); Dword(0x924, 0x1780);
            for (int i = 0; i < exports.Length; i++)
            {
                Dword(0x940 + 4 * i, fault == "forward" && i == 2 ? 0x1800u : (uint)(0x1b00 + 8 * i));
                Dword(0x960 + 4 * i, (uint)(0x17a0 + 64 * i));
                Word(0x980 + 2 * i, i);
                Put(0x9a0 + 64 * i, fault == "export" && i == 4 ? "Other" : exports[i]);
            }
        }
        return bytes;
    }

    private string Zip(string name, Dictionary<string, byte[]> files)
    {
        var path = Path.Combine(_root, name);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (key, bytes) in files)
        {
            using var entry = zip.CreateEntry(key).Open();
            entry.Write(bytes);
        }
        return path;
    }

    private sealed record Assets(string Bridge, string Full, string Core, string Index);

    private static GitHubAsset OnlineAsset(string path)
    {
        var name = Path.GetFileName(path);
        var data = File.ReadAllBytes(path);
        return new(name, $"https://github.com/williamstosh/DLSS5-NR-Nexus/releases/download/v{Version}/{name}",
            data.Length, "sha256:" + Hash(data));
    }

    private Assets Make(string? fault = null, bool local = false, bool withSr = false, bool schema2 = false, string version = Version)
    {
        string suffix = local ? "-local-dev" : "";
        string tag = local ? "unpublished" : "v" + version;
        string stem = $"v{version}-{Source[..8]}{suffix}";
        var kit = new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            [Front32] = Pe(Front32, x86: fault != "bits", productVersion: version),
            ["Bridge/renodx-dlss5-bridge.addon64"] = Pe("renodx-dlss5-bridge.addon64", productVersion: version),
            [Carrier] = Pe(Carrier, productVersion: version),
            ["Bridge/Manage.ps1"] = [1],
            ["Bridge/Inspect.ps1"] = [2],
            ["Vulkan/GameFiles.ps1"] = [3],
            ["Vulkan/Compatibility.ini"] = [4],
            ["licenses/LICENSE"] = [5],
            ["licenses/THIRD_PARTY_NOTICES.md"] = [6],
            ["licenses/ReShade/LICENSE.md"] = [7],
            ["licenses/RenoDX/LICENSE"] = [8],
            ["licenses/NVIDIA-DLSS/LICENSE.txt"] = [9],
            [Notice] = [10],
        };
        foreach (var bits in new[] { 32, 64 })
        {
            bool x86 = bits == 32;
            var image = kit[x86 ? "Bridge/ReShade32.dll" : "dxgi.dll"] = Pe($"host{bits}.dll", x86, true, x86 ? fault : null,
                schema2 ? ["ReShadeRegisterAddon", "ReShadeRegisterEvent", "ReShadeGetImGuiFunctionTable",
                    "CreateDXGIFactory", "D3D10CreateDevice", "wglSwapBuffers", "vkNegotiateLoaderLayerInterfaceVersion"] : null);
            var layer = kit[x86 ? "Bridge/ReShade32.json" : "Vulkan/ReShade64.json"] =
                Encode(new { layer = new { name = "VK_LAYER_reshade", library_path = $@".\ReShade{bits}.dll" } });
            kit[x86 ? "Bridge/SOURCE32.json" : "licenses/ReShade/SOURCE.json"] = JsonSerializer.SerializeToUtf8Bytes(new
            {
                schema = "nr-nexus-reshade-source/1", architecture = x86 ? "x86" : "x64",
                configuration = "Release", fullAddonLevel = 2, addonApi = 21, dll = "dxgi.dll",
                sourceTag = "v6.9.1", sourceRevision = schema2 ? "564c6c1b0c5fe5861ce3adc3ce8573ef9ecd492a" : Source,
                sourceTree = schema2 ? "ecf9b280689bbd757b57fb303791cd16d4a3165d" : Source, fileVersion = "6.9.1.1",
                productVersion = "6.9.1 UNOFFICIAL", buildLockSha256 = Hash([1]), noticeLockSha256 = Hash([2]),
                compatibility = schema2 && fault != "mixed-host" ? null : new { rule = "d3d10-system-compiler/1" },
                bridgeHdr = schema2 ? null : new
                {
                    rule = fault == "host" ? "bridge-hdr-metadata/5" : "bridge-hdr-metadata/6",
                    metadataRule = fault == "metadata" ? "bridge-hdr-metadata/1" : "bridge-hdr-metadata/2",
                    fullscreen = new { rule = fault == "fullscreen" ? "bridge-fullscreen/2" : "bridge-fullscreen/3" },
                    vulkanFullscreen = new { rule = "bridge-vulkan-fullscreen/1" },
                    wglFullscreen = new { rule = fault == "wgl" ? "bridge-wgl-fullscreen/2" : "bridge-wgl-fullscreen/3" },
                },
                dllBytes = image.Length, dllSha256 = Hash(image),
                vulkanManifest = new { path = $"Vulkan/ReShade{bits}.json", sourcePath = $"setup/ReShade{bits}.json", sha256 = Hash(layer) },
                notices = new[] { new { path = Notice, sha256 = Hash(kit[Notice]) } },
            }, new JsonSerializerOptions(Json) { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull });
        }

        if (schema2) AddCompanions(kit, fault, version);
        var full = new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["renodx-dlss5.addon64"] = Pe("renodx-dlss5.addon64", productVersion: version),
            ["reshade-shaders/Shaders/NR Nexus.fx"] = [1],
            ["NR-Nexus/VERSION.txt"] = Encoding.UTF8.GetBytes($"Version: {version}\nTag: {tag}\nSource: {(fault == "source" ? "different" : Source)}\n"),
            ["NR-Nexus/DEPENDENCIES.json"] = [2],
            ["NR-Nexus/nexus-temporal.dll"] = Pe("nexus-temporal.dll", productVersion: version),
            [Nr] = Pe("nvngx_dlssnr.dll", productVersion: version),
            ["NR-Nexus/gameinput/x86/GameInputRedist.dll"] = Pe("GameInputRedist.dll", x86: fault != "gameinput-x86-bits"),
            ["NR-Nexus/gameinput/x64/GameInputRedist.dll"] = Pe("GameInputRedist.dll", x86: fault == "gameinput-x64-bits"),
            ["NR-Nexus/gameinput/x86/GameInputRawInputProxy.exe"] = Pe("GameInputRawInputProxy.exe", x86: fault != "gameinput-proxy-x86-bits"),
            ["NR-Nexus/gameinput/x64/GameInputRawInputProxy.exe"] = Pe("GameInputRawInputProxy.exe", x86: fault == "gameinput-proxy-x64-bits"),
            ["NR-Nexus/licenses/RenoFX/LICENSE"] = [3],
            ["NR-Nexus/licenses/temporal/NVIDIA-VFG/Notice.txt"] = [4],
        };
        if (withSr) full["NR-Nexus/nvngx_dlss.dll"] = Pe("nvngx_dlss.dll", productVersion: version);
        kit["Vulkan/PAYLOAD.json"] = Encode(full.Select(pair => new { path = pair.Key, sha256 = Hash(pair.Value) }));
        foreach (var (name, bytes) in kit.Where(p => p.Key.StartsWith("licenses/", StringComparison.Ordinal)))
            full.Add(name, bytes);
        kit["licenses/Vulkan-Headers/Apache-2.0.txt"] = [11];
        var fullPath = Zip("NR-Nexus-" + stem + "-windows-x64.zip", full);
        var corePath = Zip($"RHI-Nexus-v{version}-core.zip", full.Where(p => p.Key != Nr).ToDictionary());
        static Package.Asset Asset(string path) => new(Path.GetFileName(path), new FileInfo(path).Length, Hash(File.ReadAllBytes(path)));
        var index = new Package.Index(1, version, Asset(fullPath), Asset(corePath),
            new() { ["dlssnr"] = new("1", "test", "https://example.invalid/") },
            full.Select(pair => new Package.Row(pair.Key, pair.Key.StartsWith("licenses/", StringComparison.Ordinal)
                ? "NR-Nexus/" + pair.Key : pair.Key, pair.Value.Length, Hash(pair.Value),
                pair.Key == Nr ? "dlssnr" : null, pair.Key == Nr ? "nr.dll" : null)).ToArray());
        var indexPath = Path.Combine(_root, "index.json");
        File.WriteAllBytes(indexPath, Encode(index));
        kit["Bridge/PAYLOAD.json"] = Encode(new
        {
            schema = schema2 && fault != "mixed-schema" ? 2 : 1, version = version, tag, source = Source, fullSha256 = index.Full.Sha256,
            coreSha256 = fault == "base" ? Hash([45]) : index.Core.Sha256,
            files = kit.Select(pair => new { path = pair.Key, bytes = pair.Value.Length, sha256 = Hash(pair.Value) }),
        });
        if (fault == "missing") kit.Remove(Front32);
        if (fault == "damaged") kit[Carrier][0x180] ^= 1;
        if (fault == "duplicate") kit["BRIDGE/NEXUS-CARRIER.EXE"] = kit[Carrier];
        if (fault == "traversal") kit["licenses/../../escape.txt"] = [1];
        if (fault == "reserved") kit["licenses/CON.txt"] = [1];
        if (fault == "extra") kit["licenses/extra.txt"] = [1];
        return new(Zip("Bridge-Nexus-" + stem + ".zip", kit), fullPath, corePath, indexPath);
    }

    [Theory]
    [InlineData("Bridge/ReShade32.dll", 32)]
    [InlineData("Bridge/renodx-dlss5-bridge.addon32", 32)]
    [InlineData("Bridge/nexus-wgl32.dll", 32)]
    [InlineData("Bridge/DX10/x86/nexus-dx10.dll", 32)]
    [InlineData("Bridge/VulkanWSI/x86/nexus-vulkan-wsi32.dll", 32)]
    [InlineData("NR-Nexus/gameinput/x86/GameInputRedist.dll", 32)]
    [InlineData("NR-Nexus-Carrier/NR-Nexus/gameinput/x86/GameInputRawInputProxy.exe", 32)]
    [InlineData("NR-Nexus-Carrier/NR-Nexus/gameinput/x64/GameInputRedist.dll", 64)]
    [InlineData("NR-Nexus/gameinput/x64/GameInputRawInputProxy.exe", 64)]
    [InlineData("Bridge/renodx-dlss5-bridge.addon64", 64)]
    [InlineData("Bridge/nexus-carrier.exe", 64)]
    public void ComponentBitsMatchNexusPackagePaths(string path, int expected) =>
        Assert.Equal(expected, NrNexusBridgePackage.ComponentBits(path));

    [Theory]
    [InlineData("missing")]
    [InlineData("damaged")]
    [InlineData("duplicate")]
    [InlineData("traversal")]
    [InlineData("reserved")]
    [InlineData("extra")]
    [InlineData("source")]
    [InlineData("base")]
    [InlineData("host")]
    [InlineData("metadata")]
    [InlineData("fullscreen")]
    [InlineData("wgl")]
    [InlineData("dxvk")]
    [InlineData("pixel")]
    [InlineData("export")]
    [InlineData("forward")]
    [InlineData("bits")]
    [InlineData("gameinput-x86-bits")]
    [InlineData("gameinput-x64-bits")]
    [InlineData("gameinput-proxy-x86-bits")]
    [InlineData("gameinput-proxy-x64-bits")]
    public void BadKitDoesNotPublishEitherStage(string fault)
    {
        var assets = Make(fault);
        Assert.Throws<InvalidDataException>(() => Resolver.StageLocal(assets.Bridge, assets.Full, assets.Index, Target));
        Assert.False(Directory.Exists(Target));
        Assert.False(Directory.Exists(Path.Combine(_root, "nr-nexus-bridge")));
        Assert.False(File.Exists(Path.Combine(_root, "escape.txt")));
    }

    [Fact]
    public void FullAndCoreShareObjectsWithoutMixingStages()
    {
        var assets = Make(local: true);
        Assert.Throws<InvalidDataException>(() => Resolver.StageLocal(assets.Bridge, assets.Core, assets.Index, Target));
        var full = Resolver.StageLocal(assets.Bridge, assets.Full, assets.Index, Target);
        var core = Resolver.StageLocal(assets.Bridge, assets.Core, assets.Index, Path.Combine(_root, "core"));
        Assert.Equal(full.Directory, core.Directory);
        Assert.Equal(Source, core.Source);
        Assert.Equal(full.Files[Nr].Sha256, core.Files[Nr].Sha256);
        Assert.NotEqual(full.Files[Nr].FullPath, core.Files[Nr].FullPath);
        Assert.Equal(full.Files[Carrier].FullPath, core.Files[Carrier].FullPath);
        Assert.True(full.Files.Values.All(f => File.Exists(f.FullPath)));
        Assert.Equal(full.Version, Resolver.VerifyCached(Target).Version);
        File.AppendAllText(core.Files[Front32].FullPath, "unexpected");
        Assert.Throws<InvalidDataException>(() => Resolver.VerifyCached(Target));
    }

    [Fact]
    public async Task DownloadRequiresOfficialAssetAndMatchingDigestAndReusesKit()
    {
        var assets = Make();
        var bytes = File.ReadAllBytes(assets.Bridge);
        var handler = new Transport(bytes);
        using var client = new HttpClient(handler);
        var asset = OnlineAsset(assets.Bridge);
        var online = new NrNexusBridgePackage(client, Path.Combine(_root, "separate-cache"), output.WriteLine);
        Resolver.StageLocal(assets.Bridge, assets.Full, assets.Index, Target);
        await Assert.ThrowsAsync<InvalidDataException>(() => online.StageAsync(asset with { Url = "https://example.invalid/test" }, Target));
        Assert.Equal(0, handler.Calls);
        await Assert.ThrowsAsync<InvalidDataException>(() => online.StageAsync(asset with { Digest = "sha256:" + Hash([0]) }, Target));
        var first = await online.StageAsync(asset, Target);
        Assert.Equal(first.Directory, (await online.StageAsync(asset, Target)).Directory);
        Assert.Equal(2, handler.Calls);
        File.AppendAllText(first.Files[Nr].FullPath, "unexpected");
        Assert.Throws<InvalidDataException>(() => online.VerifyCached(Target));
        await Assert.ThrowsAsync<InvalidDataException>(() => online.StageAsync(asset, Target));
        var fresh = new NrNexusBridgePackage(client, Path.Combine(_root, "empty-cache"), output.WriteLine);
        await Assert.ThrowsAsync<InvalidDataException>(() => fresh.StageAsync(asset, Target));
        Assert.Equal(2, handler.Calls);
    }

    [Theory]
    [InlineData("Bridge/renodx-dlss5-bridge.addon32", false)]
    [InlineData("Bridge/nexus-carrier.exe", true)]
    [InlineData("Bridge/PAYLOAD.json", false)]
    [InlineData("rhi-bridge.json", true)]
    [InlineData("rhi-bridge.json", false)]
    public async Task OnlineRepairRevalidatesAndReplacesOnlyTheMatchingKit(string file, bool missing)
    {
        var assets = Make();
        var first = Resolver.StageLocal(assets.Bridge, assets.Full, assets.Index, Target);
        var path = Path.Combine(first.Directory, file);
        var good = File.ReadAllBytes(path);
        if (missing) File.Delete(path);
        else File.AppendAllText(path, "damaged");
        if (missing && file == "rhi-bridge.json")
            Assert.Throws<FileNotFoundException>(() => Resolver.StageLocal(assets.Bridge, Target));
        else Assert.Throws<InvalidDataException>(() => Resolver.StageLocal(assets.Bridge, Target));
        var handler = new Transport(File.ReadAllBytes(assets.Bridge));
        using var client = new HttpClient(handler);
        var online = new NrNexusBridgePackage(client, _root, output.WriteLine);
        var result = await online.StageAsync(OnlineAsset(assets.Bridge), Target);
        Assert.Equal(first.Directory, result.Directory);
        Assert.Equal(good, File.ReadAllBytes(path));
        Assert.Equal(result.Source, online.VerifyCached(Target).Source);
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task RepairNeverReplacesUnknownFilesOrCommitsAnInvalidDownload()
    {
        var assets = Make();
        var first = Resolver.StageLocal(assets.Bridge, assets.Full, assets.Index, Target);
        var path = first.Files[Front32].FullPath;
        File.WriteAllText(path, "damaged");
        var asset = OnlineAsset(assets.Bridge);
        var badDownload = new Transport([1, 2, 3]);
        using var bad = new HttpClient(badDownload);
        var failed = new NrNexusBridgePackage(bad, _root, output.WriteLine);
        await Assert.ThrowsAsync<InvalidDataException>(() => failed.StageAsync(asset, Target));
        Assert.Equal(1, badDownload.Calls);
        Assert.Equal("damaged", File.ReadAllText(path));
        Assert.True(File.Exists(first.Files[Carrier].FullPath));
        var handler = new Transport(File.ReadAllBytes(assets.Bridge));
        using var good = new HttpClient(handler);
        var online = new NrNexusBridgePackage(good, _root, output.WriteLine);
        await Assert.ThrowsAsync<InvalidDataException>(() => online.StageAsync(asset with { Digest = "sha256:" + Hash([0]) }, Target));
        var extra = Path.Combine(first.Directory, "licenses", "player.txt");
        File.WriteAllText(extra, "mine");
        await Assert.ThrowsAsync<InvalidDataException>(() => online.StageAsync(asset, Target));
        Assert.Equal("mine", File.ReadAllText(extra));
        Assert.Equal("damaged", File.ReadAllText(path));
        File.Delete(extra);
        File.Delete(Path.Combine(first.Directory, "rhi-bridge.json"));
        File.Delete(Path.Combine(first.Directory, "Bridge", "PAYLOAD.json"));
        await Assert.ThrowsAsync<InvalidDataException>(() => online.StageAsync(asset, Target));
        Assert.Equal(0, handler.Calls);
        Assert.Equal("damaged", File.ReadAllText(path));
    }

    [Fact]
    public void LocalArchiveChecksumAndExistingDataAreProtected()
    {
        var assets = Make();
        File.WriteAllText(assets.Bridge + ".sha256", Hash([1]) + "  " + Path.GetFileName(assets.Bridge) + "\n");
        Assert.Throws<InvalidDataException>(() => Resolver.StageLocal(assets.Bridge, assets.Full, assets.Index, Target));
        string marker = Path.Combine(Directory.CreateDirectory(Target).FullName, "unrelated.txt");
        File.WriteAllText(marker, "leave");
        Assert.ThrowsAny<IOException>(() => Resolver.StageLocal(assets.Bridge, assets.Full, assets.Index, Target));
        Assert.Equal("leave", File.ReadAllText(marker));
    }

    [Fact]
    public void OldNativeReceiptIsReadableButCannotBindAnArchivePair()
    {
        var assets = Make();
        Resolver.StageLocal(assets.Bridge, assets.Full, assets.Index, Target);
        var current = Package.ReadVerifiedReceipt(Target, Version);
        File.WriteAllBytes(Path.Combine(Target, "rhi-payload.json"), Encode(new { current.Version, current.Files }));
        Assert.Null(Package.ReadVerifiedReceipt(Target, Version).Full);
        Assert.Throws<InvalidDataException>(() => Resolver.VerifyCached(Target));
    }

    [Fact]
    public void AChangedBridgeManifestCannotReassignAnAlreadyStagedFile()
    {
        var assets = Make();
        var kit = Resolver.StageLocal(assets.Bridge, assets.Full, assets.Index, Target);
        var file = kit.Files[Carrier];
        var bytes = File.ReadAllBytes(file.FullPath);
        bytes[0x180] ^= 1;
        File.WriteAllBytes(file.FullPath, bytes);
        var manifest = Path.Combine(kit.Directory, "Bridge", "PAYLOAD.json");
        File.WriteAllText(manifest, File.ReadAllText(manifest).Replace(file.Sha256, Hash(bytes)));
        Assert.Throws<InvalidDataException>(() => Resolver.VerifyCached(Target));
    }

    public sealed class BridgeAssetsFactAttribute : FactAttribute
    {
        public BridgeAssetsFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("RHI_NEXUS_BRIDGE_TEST_ASSETS")))
                Skip = "Set RHI_NEXUS_BRIDGE_TEST_ASSETS to a directory containing the matching Bridge, Full, Core and index.";
        }
    }

    [BridgeAssetsFact]
    public void ActualBridgeAndFullCoreAssets()
    {
        var folder = Environment.GetEnvironmentVariable("RHI_NEXUS_BRIDGE_TEST_ASSETS")!;
        var bridge = Assert.Single(Directory.GetFiles(folder, "Bridge-Nexus-v*.zip"));
        var indexPath = Assert.Single(Directory.GetFiles(folder, "RHI-Nexus-*-manifest.json"));
        var index = JsonSerializer.Deserialize<Package.Index>(File.ReadAllBytes(indexPath), Json)!;
        // Cold offline Core cannot manufacture missing runtime objects or leave a partial install.
        Assert.Throws<InvalidDataException>(() => Resolver.StageLocal(bridge,
            Path.Combine(folder, index.Core.Name), indexPath, Target));
        Assert.False(Directory.Exists(Target));
        var full = Resolver.StageLocal(bridge, Path.Combine(folder, index.Full.Name), indexPath, Target);
        var core = Resolver.StageLocal(bridge, Path.Combine(folder, index.Core.Name), indexPath, Path.Combine(_root, "core"));
        Assert.Equal(full.Source, core.Source);
        Assert.Equal(full.Files.Count, core.Files.Count);
        foreach (var (path, file) in full.Files)
            Assert.Equal(file.Sha256, core.Files[path].Sha256);
        CheckSourceAssets(full, core);
    }
}
