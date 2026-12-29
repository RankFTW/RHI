using System.Buffers.Binary;
using System.Text;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using Xunit;

namespace RenoDXCommander.Tests;

public sealed class LegacyGraphicsApiDetectionTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("rhi-legacy-graphics-").FullName;

    public void Dispose()
    {
        GraphicsApiDetector.ForgetFolder(_dir);
        Directory.Delete(_dir, recursive: true);
    }

    // Minimal PE32/PE32+ with one data section. No executable content, SDK or installed game.
    internal string Image(string name, string[] direct, string[]? delayed = null, bool x64 = false, bool oldVa = false,
        string? literal = null)
    {
        var data = new byte[0x1200];
        void Word(int p, int value) => BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(p), (ushort)value);
        void Dword(int p, int value) => BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(p), value);
        const int pe = 0x80, opt = pe + 24, imageBase = 0x400000, section = 0x200, rva = 0x1000;
        int headerSize = x64 ? 240 : 224;
        int dirs = opt + (x64 ? 112 : 96);
        Word(0, 0x5A4D);
        Dword(0x3c, pe);
        Dword(pe, 0x4550);
        Word(pe + 4, x64 ? 0x8664 : 0x14c);
        Word(pe + 6, 1);
        Word(pe + 20, headerSize);
        Word(pe + 22, name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? 0x2002 : 2);
        Word(opt, x64 ? 0x20b : 0x10b);
        Dword(opt + (x64 ? 24 : 28), imageBase);
        Dword(opt + 32, 0x1000);
        Dword(opt + 36, section);
        Dword(opt + 56, 0x2000);
        Dword(opt + 60, section);
        Dword(dirs - 4, 16);
        int sh = opt + headerSize;
        Encoding.ASCII.GetBytes(".rdata", data.AsSpan(sh));
        Dword(sh + 8, 0x1000);
        Dword(sh + 12, rva);
        Dword(sh + 16, 0x1000);
        Dword(sh + 20, section);

        int nextName = 0x600;
        void Add(string[] names, bool delay)
        {
            if (names.Length == 0) return;
            int directory = dirs + (delay ? 13 : 1) * 8;
            int stride = delay ? 32 : 20;
            int offset = delay ? 0x100 : 0;
            Dword(directory, rva + offset);
            Dword(directory + 4, (names.Length + 1) * stride);
            foreach (string dll in names)
            {
                if (delay && !oldVa) Dword(section + offset, 1);
                Dword(section + offset + (delay ? 4 : 12), rva + nextName - section + (delay && oldVa ? imageBase : 0));
                nextName += Encoding.ASCII.GetBytes(dll, data.AsSpan(nextName)) + 1;
                offset += stride;
            }
        }
        Add(direct, false);
        Add(delayed ?? [], true);
        if (literal != null) Encoding.Unicode.GetBytes(literal, data.AsSpan(0x900));
        string path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, data);
        return path;
    }

    [Theory]
    [InlineData("d3d10.dll", false, false)]
    [InlineData("d3d10_1.dll", false, true)]
    [InlineData("D3D10_1.DLL", true, false)]
    [InlineData("d3d10.dll", true, true)]
    public void DxgiDoesNotOverrideDx10(string dll, bool x64, bool delay)
    {
        var path = Image("game.exe", delay ? ["dxgi.dll"] : ["dxgi.dll", dll], delay ? [dll] : [], x64);
        Assert.Equal(GraphicsApiType.DirectX10, GraphicsApiDetector.Detect(path));
        Assert.Equal(GraphicsApiType.DirectX10, Assert.Single(GraphicsApiDetector.DetectAllApis(path)));
    }

    [Fact]
    public void DelayLoadedDx10TakesPrecedenceOverAnOlderHelperImport()
    {
        var path = Image("dx10.exe", ["d3d9.dll", "dxgi.dll"], ["d3d10_1.dll"]);
        Assert.Equal(GraphicsApiType.DirectX10, GraphicsApiDetector.Detect(path));
        Assert.True(GraphicsApiDetector.DetectAllApis(path).SetEquals(new[] { GraphicsApiType.DirectX9, GraphicsApiType.DirectX10 }));
    }

    [Fact]
    public void InvalidOrTruncatedFilesSupplyNoEvidence()
    {
        var path = Image("truncated.exe", ["ddraw.dll"]);
        using (var f = File.OpenWrite(path)) f.SetLength(0x210);
        Assert.Equal(GraphicsApiType.Unknown, GraphicsApiDetector.Detect(path));
        Assert.Empty(GraphicsApiDetector.DetectAllApis(path));
        File.WriteAllText(path, "\0ddraw.dll\0");
        Assert.Empty(GraphicsApiDetector.DetectLegacyHints(path));
    }

    [Fact]
    public void RegularDx11RemainsPrimaryOverOptionalDx12()
    {
        var path = Image("game.exe", ["dxgi.dll", "d3d11.dll"], ["d3d12.dll"], x64: true);
        Assert.Equal(GraphicsApiType.DirectX11, GraphicsApiDetector.Detect(path));
        Assert.True(GraphicsApiDetector.DetectAllApis(path).SetEquals(new[] { GraphicsApiType.DirectX11, GraphicsApiType.DirectX12 }));
        Assert.Equal(GraphicsApiType.DirectX12, GraphicsApiDetector.Detect(Image("dxgi-only.exe", ["dxgi.dll"])));
    }

    [Theory]
    [InlineData("DDraw.dll", GraphicsApiType.DirectDraw)]
    [InlineData("d3dim.dll", GraphicsApiType.DirectDraw)]
    [InlineData("D3DImm.dll", GraphicsApiType.DirectDraw)]
    [InlineData("d3dim700.dll", GraphicsApiType.DirectDraw)]
    [InlineData("GLIDE.DLL", GraphicsApiType.Glide)]
    [InlineData("glide2x.dll", GraphicsApiType.Glide)]
    [InlineData("glide3x.dll", GraphicsApiType.Glide)]
    public void LegacyDelayOnlyPe32RecognisesBothRvasAndOldLinkerVas(string dll, GraphicsApiType api)
    {
        foreach (bool oldVa in new[] { false, true })
        {
            var path = Image($"game-{oldVa}.exe", [], [dll], oldVa: oldVa);
            Assert.Equal(api, GraphicsApiDetector.Detect(path));
            Assert.Equal(api, Assert.Single(GraphicsApiDetector.DetectAllApis(path)));
            Assert.Equal(dll.ToLowerInvariant(), Assert.Single(GraphicsApiDetector.DetectLegacyDlls(path)));
        }
    }

    [Fact]
    public void Dx8IsPrimaryOverAuxiliaryDirectDrawAndLiteralGlideIsOnlyAHint()
    {
        var path = Image("game.exe", ["DDraw.dll", "D3D8.dll"], literal: "GLIDE3x.DLL");
        Assert.Equal(GraphicsApiType.DirectX8, GraphicsApiDetector.Detect(path));
        Assert.True(GraphicsApiDetector.DetectAllApis(path).SetEquals(new[] { GraphicsApiType.DirectX8, GraphicsApiType.DirectDraw }));
        Assert.True(GraphicsApiDetector.DetectLegacyDlls(path).SetEquals(new[] { "d3d8.dll", "ddraw.dll" }));
        Assert.Equal("glide3x.dll", Assert.Single(GraphicsApiDetector.DetectLegacyHints(path)));
    }

    [Fact]
    public void EngineModulesCountButWrappersUnrelatedLibrariesAndTheCarrierDoNot()
    {
        var game = Image("game.exe", ["kernel32.dll"]);
        Image("Video_3DFx.dll", ["glide2x.dll"]);
        Image("sw.dll", ["ddraw.dll"]);
        Image("glide2x.dll", ["d3d8.dll"]);
        Image("codec.dll", ["glide3x.dll"]);
        Image("nexus-carrier.exe", ["d3d12.dll"]);
        var carrier = Directory.CreateDirectory(Path.Combine(_dir, "NR-Nexus-Carrier")).FullName;
        Image(Path.Combine(carrier, "D3D12Core.dll"), ["d3d12.dll"]);
        Image(Path.Combine(carrier, "helper.exe"), ["glide.dll"]);
        Assert.Equal(game, new PeHeaderService().FindGameExe(_dir));
        Assert.Null(new PeHeaderService().FindGameExe(carrier));
        Assert.False(MainViewModel.ShipsD3D12Core(_dir));
        Assert.Empty(GraphicsApiDetector.DetectLegacyDlls(carrier));
        Assert.True(GraphicsApiDetector.DetectLegacyDlls(_dir).SetEquals(new[] { "glide2x.dll", "ddraw.dll" }));
    }

    private string UnrealExe(bool x64 = false)
    {
        Image("Core.dll", [], x64: x64);
        Image("Engine.dll", ["Core.dll"], x64: x64);
        return Image("Arena.exe", ["Window.dll", "Core.dll", "Engine.dll"], x64: x64);
    }

    private void Configure(string game, string window, string full) =>
        File.WriteAllText(Path.Combine(_dir, "Arena.ini"), $"""
            [Engine.Engine]
            GameRenderDevice={game}
            WindowedRenderDevice={window}
            RenderDevice=GlideDrv.GlideRenderDevice
            [WinDrv.WindowsClient]
            StartupFullscreen={full}
            [XDrv.XClient]
            StartupFullscreen=True
            """);

    private string DynamicD3D(bool factory = true, bool draw = true, bool d3d = true)
    {
        var module = Image("D3DDrv.dll", ["Core.dll", "Engine.dll", "KERNEL32.dll"], literal: "ddraw.dll");
        using var stream = File.OpenWrite(module);
        stream.Position = 0xa00;
        if (factory) stream.Write("\0DirectDrawCreateEx\0"u8);
        if (draw) stream.Write(new Guid("15e65ec0-3b9c-11d2-b92f-00609797ea5b").ToByteArray());
        if (d3d) stream.Write(new Guid("f5049e77-4861-11d2-a407-00a0c90629a8").ToByteArray());
        return module;
    }

    [Fact]
    public void UnrealSoftwareLeavesOptionalGlideUnselectedAndIgnoresAlternateInis()
    {
        var exe = UnrealExe();
        Image("GlideDrv.dll", ["Engine.dll", "Core.dll", "glide2x.dll"]);
        DynamicD3D();
        const string software = "SoftDrv.SoftwareRenderDevice";
        Configure(software, software, "True");
        File.WriteAllText(Path.Combine(_dir, "Other.ini"), "[Engine.Engine]\nRenderDevice=D3DDrv.D3DRenderDevice");
        Assert.Equal(GraphicsApiType.Unknown, GraphicsApiDetector.Detect(exe));
        Assert.Equal(GraphicsApiType.Glide, Assert.Single(GraphicsApiDetector.DetectAllApis(exe)));
        Assert.Empty(GraphicsApiDetector.DetectLegacyDlls(exe));
        Assert.Empty(GraphicsApiDetector.DetectLegacyDlls(_dir));
        var card = new GameCardViewModel { InstallPath = _dir, GraphicsApi = GraphicsApiType.Unknown };
        Assert.False(MainViewModel.CorrectApisFromPcgw(card, EngineType.UnrealLegacy, new PcgwApiInfo { HasOpenGL = true }));
    }

    [Fact]
    public void UnrealIniAndDriverChangesBypassExeCacheAndSelectOnlyTheStartupDevice()
    {
        var exe = UnrealExe();
        Image("GlideDrv.dll", ["Engine.dll", "Core.dll"], ["glide2x.dll"]);
        var module = DynamicD3D();
        const string glide = "GlideDrv.GlideRenderDevice", d3d = "D3DDrv.D3DRenderDevice";
        Configure(glide, d3d, "True");
        Assert.Equal(GraphicsApiType.Glide, GraphicsApiDetector.UnrealGame(_dir)?.Primary);
        Assert.Equal("glide2x.dll", Assert.Single(GraphicsApiDetector.DetectLegacyDlls(exe)));
        Assert.Equal(GraphicsApiType.Glide, Assert.Single(GraphicsApiDetector.DetectAllApis(exe)));
        Configure(glide, d3d, "False");
        Assert.Equal(GraphicsApiType.DirectDraw, GraphicsApiDetector.Detect(exe));
        Assert.True(GraphicsApiDetector.DetectAllApis(exe).SetEquals(new[] { GraphicsApiType.DirectDraw, GraphicsApiType.Glide }));
        Assert.Equal("ddraw.dll", Assert.Single(GraphicsApiDetector.DetectLegacyDlls(exe)));
        Assert.Equal("ddraw.dll", Assert.Single(GraphicsApiDetector.DetectLegacyDlls(_dir)));
        Assert.Empty(GraphicsApiDetector.DetectLegacyDlls(module)); // no direct import in the DLL
        File.Delete(module);
        Assert.Equal(GraphicsApiType.Unknown, GraphicsApiDetector.Detect(exe));
        Assert.Equal(GraphicsApiType.Glide, Assert.Single(GraphicsApiDetector.DetectAllApis(exe)));
        Assert.Empty(GraphicsApiDetector.DetectLegacyDlls(exe));
        Configure(glide, d3d, "unclear");
        Assert.Equal(GraphicsApiType.Unknown, GraphicsApiDetector.Detect(exe));
    }

    [Theory]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    public void UnrealDynamicD3DRequiresTheFactoryAndBothInterfaces(bool factory, bool draw, bool d3d)
    {
        var exe = UnrealExe();
        DynamicD3D(factory, draw, d3d);
        Configure("D3DDrv.D3DRenderDevice", "D3DDrv.D3DRenderDevice", "True");
        Assert.Equal(GraphicsApiType.Unknown, GraphicsApiDetector.Detect(exe));
        Assert.Empty(GraphicsApiDetector.DetectLegacyDlls(exe));
        Assert.Empty(GraphicsApiDetector.DetectAllApis(exe));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnrealChecksDriverIdentityAndArchitectureWithoutAssumingD3D7(bool x64)
    {
        var exe = UnrealExe(x64);
        File.WriteAllText(Path.ChangeExtension(exe, ".ini"), "[engine.engine]\nRenderDevice = D3DDrv.D3DRenderDevice");
        Image("D3DDrv.dll", ["Core.dll", "Engine.dll", "d3d8.dll"], x64: !x64);
        Image("GlideDrv.dll", ["glide3x.dll"], x64: x64); // unrelated DLL
        Assert.Empty(GraphicsApiDetector.DetectAllApis(exe));
        Assert.Empty(GraphicsApiDetector.DetectLegacyDlls(_dir));
        Image("D3DDrv.dll", ["Core.dll", "Engine.dll", "d3d8.dll", "ddraw.dll"], x64: x64);
        Assert.Equal(GraphicsApiType.DirectX8, GraphicsApiDetector.Detect(exe));
        Assert.Equal("d3d8.dll", Assert.Single(GraphicsApiDetector.DetectLegacyDlls(exe)));
        File.AppendAllText(Path.ChangeExtension(exe, ".ini"), "\nRenderDevice=GlideDrv.GlideRenderDevice\n");
        Assert.Equal(GraphicsApiType.Unknown, GraphicsApiDetector.Detect(exe));
        Assert.Empty(GraphicsApiDetector.DetectLegacyDlls(exe));
    }

    [Theory]
    [InlineData("DirectDraw", GraphicsApiType.DirectDraw)]
    [InlineData("D3D7", GraphicsApiType.DirectDraw)]
    [InlineData("Glide2x", GraphicsApiType.Glide)]
    [InlineData("D3D8", GraphicsApiType.DirectX8)]
    public void LegacyApiAliasesRoundTrip(string token, GraphicsApiType expected)
    {
        Assert.Equal(expected, GraphicsApiDetector.ParseApiString(token));
        Assert.Equal(expected, GraphicsApiDetector.ParseApiString(GraphicsApiDetector.GetLabel(expected)));
    }

    [Theory]
    [InlineData("d3d9.dll", GraphicsApiType.DirectX9)]
    [InlineData("ddraw.dll", GraphicsApiType.DirectDraw)]
    public void DxgiWithLegacyImportStillInfersDx12(string legacyDll, GraphicsApiType legacyApi)
    {
        var path = Image($"dx12-with-{legacyDll}.exe", ["dxgi.dll", legacyDll], x64: true);
        Assert.Equal(GraphicsApiType.DirectX12, GraphicsApiDetector.Detect(path));
        Assert.True(GraphicsApiDetector.DetectAllApis(path).SetEquals(new[] { GraphicsApiType.DirectX12, legacyApi }));
    }

    [Fact]
    public void DelayLoadedDxgiAloneDoesNotInferDx12()
    {
        var path = Image("delay-dxgi.exe", ["kernel32.dll"], ["dxgi.dll"], x64: true);
        Assert.Equal(GraphicsApiType.Unknown, GraphicsApiDetector.Detect(path));
        Assert.Empty(GraphicsApiDetector.DetectAllApis(path));
    }
}
