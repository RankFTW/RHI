using System.IO.Compression;
using System.Net;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>Release packages RHI stages and installs, end to end with made-up zips in the current layouts: CRCGI v4 and URTI v108 / v109.</summary>
public class ExtrasPackageTests : IDisposable
{
    private sealed class Zips(Dictionary<string, byte[]> files) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(files.TryGetValue(request.RequestUri!.ToString(), out var bytes)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    private sealed class Releases(params GitHubRelease[] releases) : IGitHubReleaseClient
    {
        public bool IsRateLimited => false;
        public Task<GitHubRelease?> GetReleaseAsync(string apiUrl, bool forceRefresh = false) => Task.FromResult<GitHubRelease?>(releases[0]);
        public Task<IReadOnlyList<GitHubRelease>?> GetReleasesAsync(string apiUrl, bool forceRefresh = false) => Task.FromResult<IReadOnlyList<GitHubRelease>?>(releases);
        public Task<string?> GetJsonAsync(string apiUrl, bool forceRefresh = false) => Task.FromResult<string?>(null);
        public void Invalidate(string apiUrl) { }
    }

    private static GitHubRelease Release(string tag, string asset, bool pre = false) =>
        new(tag, tag, null, false, pre, null, null, new[] { new GitHubAsset(asset, "https://example.com/" + asset) });

    private static byte[] Zip(params (string Path, string Text)[] files)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (path, text) in files)
                using (var w = new StreamWriter(zip.CreateEntry(path).Open())) w.Write(text);
        return ms.ToArray();
    }

    private readonly string _game = Path.Combine(Path.GetTempPath(), "rhi-extras-" + Guid.NewGuid().ToString("N"));
    public ExtrasPackageTests() => Directory.CreateDirectory(_game);
    public void Dispose() => Directory.Delete(_game, true);
    private string InGame(string name) => Path.Combine(_game, name);

    // ── CRCGI v4 ──────────────────────────────────────────────────────────────

    private const string PixelFx = "CRCGI_v4_0_PixelShader.fx";
    private static readonly string[] Modules = { "CRCGI_v4_0_01_Setup.fxh", "CRCGI_v4_0_06_Resolve.fxh" };

    private static byte[] CrcgiV4(bool withModules = true)
    {
        var files = new List<(string, string)>
        {
            ("LICENSE", "x"),
            ("Compute Shader/CRCGI_v4_0_Compute.addon64", "compute64"), ("Compute Shader/CRCGI_v4_0_Compute.addon32", "compute32"),
            ("Compute Shader/ComputeOffload/CRCGI_v4_0.hlsl", "h"), ("Compute Shader/ComputeOffload/CRCGI_v4_0.compute.ini", "i"),
            ("Compute Shader/reshade-shaders/Shaders/CRCGI_v4_0.fx", "technique CRCGI_v4_0 < > {}"),
            ("Pixel Shaders/Effects/" + PixelFx, "// CRCGI\n" + string.Join("\n", Modules.Select(m => $"#include \"{m}\""))),
            ("Pixel Shaders/Optional Add-on/CRCGI_v4_0_Pixel.addon64", "pixel64"), ("Pixel Shaders/Optional Add-on/CRCGI_v4_0_Pixel.addon32", "pixel32"),
            ("Standalone Shaders/CTAO.fx", "x"), ("Standalone Shaders/CRCGI_Tonemapper.fx", "x"),
        };
        if (withModules)
        {
            files.Add(("Pixel Shaders/Effects/" + Modules[0], "#include \"ReShade.fxh\""));
            files.Add(("Pixel Shaders/Effects/" + Modules[1], "technique CRCGI_v4_0 <\n>\n{}"));
        }
        return Zip(files.ToArray());
    }

    private static CrcgiService Crcgi(byte[] zip) => new(
        new HttpClient(new Zips(new() { ["https://example.com/CRCGI_v4.zip"] = zip })), new CrashReporterService(), new Releases(Release("v4", "CRCGI_v4.zip")));

    [Fact]
    public async Task CrcgiV4_StagesEveryPixelFile_RepairsAnIncompleteCopy_AndInstallsEitherBuild()
    {
        if (Directory.Exists(CrcgiService.StagingDir)) Directory.Delete(CrcgiService.StagingDir, true);

        // What RHI up to 2.9.7.2 beta 2 staged: v4's effect without its modules, renamed
        var pixel = Path.Combine(CrcgiService.StagingDir, "pixel");
        Directory.CreateDirectory(pixel);
        File.WriteAllText(Path.Combine(pixel, "CRCGI_v4_0.fx"), $"#include \"{Modules[0]}\"");
        File.WriteAllText(Path.Combine(CrcgiService.StagingDir, "effect.txt"), "CRCGI_v4_0.fx");
        File.WriteAllText(Path.Combine(CrcgiService.StagingDir, "version.txt"), "4");
        Assert.False(CrcgiService.IsStagingReady);

        // A download that lacks them isn't used either
        Assert.False(await Crcgi(CrcgiV4(withModules: false)).EnsureStagingAsync());

        var svc = Crcgi(CrcgiV4());
        Assert.True(await svc.EnsureStagingAsync());
        Assert.Equal(PixelFx, CrcgiService.StagedEffect); // its add-on finds the effect by this name
        Assert.Equal("CRCGI_v4_0@CRCGI_v4_0_PixelShader.fx", CrcgiService.StagedTechniqueToken(CrcgiService.BuildPixel));
        Assert.Equal("CRCGI_v4_0@CRCGI_v4_0.fx", CrcgiService.StagedTechniqueToken(CrcgiService.BuildCompute));
        Assert.Equal("CRCGI_v4_0_Compute.addon32", CrcgiService.StagedComputeAddon(is32Bit: true));

        // Pixel build: the effect, every module and the add-on
        svc.Apply(_game, false, CrcgiService.BuildPixel, CrcgiService.BuildPixel, addonSupport: true);
        Assert.Equal("pixel64", File.ReadAllText(InGame("CRCGI_v4_0_Pixel.addon64")));
        var shaders = CrcgiService.ShaderFilesFor(_game);
        Assert.Equal(Modules.Append(PixelFx).OrderBy(x => x), shaders.Select(s => Path.GetFileName(s.Rel)).OrderBy(x => x));
        Assert.All(shaders, s => Assert.True(File.Exists(s.Source)));

        // Without add-on support: no add-on
        svc.Apply(_game, false, CrcgiService.BuildPixel, CrcgiService.BuildPixel, addonSupport: false);
        Assert.False(File.Exists(InGame("CRCGI_v4_0_Pixel.addon64")));

        // Compute build
        svc.Apply(_game, false, CrcgiService.BuildCompute, CrcgiService.ChoiceAuto, addonSupport: true);
        Assert.True(File.Exists(InGame("CRCGI_v4_0_Compute.addon64")));
        Assert.Equal("CRCGI_v4_0.fx", CrcgiService.MarkerValue(_game, "effect"));
        Assert.Equal(new[] { "CRCGI_v4_0.compute.ini", "CRCGI_v4_0.fx", "CRCGI_v4_0.hlsl" }, CrcgiService.ShaderFilesFor(_game).Select(s => Path.GetFileName(s.Rel)).OrderBy(x => x));

        // A v3 install that wasn't updated keeps its own three files: v4's would break it
        File.WriteAllText(InGame(CrcgiService.MarkerName), "version=3\r\neffect=CRCGI_v3.fx\r\ntechnique=CRCGI_v3@CRCGI_v3.fx\r\nbuild=Compute\r\nchoice=Auto\r\n");
        var dir = Directory.CreateDirectory(InGame(@"reshade-shaders\Shaders")).FullName;
        foreach (var f in new[] { "CRCGI_v3.fx", "CRCGI_v3.hlsl", "CRCGI_v3.compute.ini", "Other.fx" }) File.WriteAllText(Path.Combine(dir, f), "x");
        var kept = CrcgiService.ShaderFilesFor(_game);
        Assert.Equal(new[] { "CRCGI_v3.compute.ini", "CRCGI_v3.fx", "CRCGI_v3.hlsl" }, kept.Select(s => Path.GetFileName(s.Rel)).OrderBy(x => x));
        Assert.All(kept, s => Assert.False(File.Exists(s.Source)));

        svc.Uninstall(_game);
        Assert.False(File.Exists(InGame("CRCGI_v4_0_Compute.addon64")));
        Assert.False(CrcgiService.IsInstalledIn(_game));
    }

    // ── URTI v108 / v109 ──────────────────────────────────────────────────────

    [Fact]
    public void Urti_EachVersionHasItsOwnLatestRelease()
    {
        var releases = new[] { Release("v110", "URTI-Unreal.zip", pre: true), Release("v109", "URTI-Unreal.zip"), Release("v108", "URTI.zip"), Release("v107", "URTI.zip") };
        Assert.Equal("v109", UrtiService.LatestFor(UrtiService.Unreal, releases)?.Tag);
        Assert.Equal("v108", UrtiService.LatestFor(UrtiService.General, releases)?.Tag);
        Assert.Null(UrtiService.LatestFor(UrtiService.General, releases.Take(2)));
    }

    [Fact]
    public async Task Urti_SwitchingVersions_KeepsEachUrtiIni_AndRemovesEverything()
    {
        var svc = new UrtiService(new HttpClient(new Zips(new()
        {
            ["https://example.com/URTI-Unreal.zip"] = Zip(("urti.addon64", "unreal"), ("urti.ini", "inject=1\n"), ("README.txt", "x"), ("install_urti.ps1", "x")),
            ["https://example.com/URTI.zip"] = Zip(("URTI/urti.addon64", "general"), ("URTI/urti.ini", "live=1\n"),
                ("URTI/reshade-shaders/Shaders/urti.fx", "x"), ("URTI/reshade-shaders/Shaders/urti_depth.fx", "x"),
                ("URTI/reshade-shaders/Shaders/ReShade.fxh", "x"), ("URTI/reshade-shaders/Shaders/ReShadeUI.fxh", "x")),
        })), new CrashReporterService(), new Releases(Release("v109", "URTI-Unreal.zip"), Release("v108", "URTI.zip")));
        Assert.True(await svc.EnsureStagingAsync(UrtiService.Unreal));
        Assert.True(await svc.EnsureStagingAsync(UrtiService.General));
        Assert.Equal(("109", "108"), (UrtiService.StagedVersion(UrtiService.Unreal), UrtiService.StagedVersion(UrtiService.General)));

        // An install from before v109: the marker has only a version
        File.WriteAllText(InGame(UrtiService.Addon64), "general");
        File.WriteAllText(InGame(UrtiService.IniName), "live=0\n"); // changed by the player since
        File.WriteAllText(InGame(UrtiService.MarkerName), "version=108");
        RhiInstallManifest.SetComponent(_game, UrtiService.Component, new[] { UrtiService.Addon64, UrtiService.MarkerName, UrtiService.IniName });
        Assert.Equal(UrtiService.General, UrtiService.InstalledVariant(_game));
        Assert.Equal(UrtiService.ChoiceAuto, UrtiService.InstalledChoice(_game));
        Assert.True(UrtiService.NeedsGenericDepth(_game));
        Assert.Equal(4, UrtiService.ShaderFilesFor(_game).Count);

        svc.Install(_game, UrtiService.Unreal, UrtiService.ChoiceAuto);
        Assert.Equal(("unreal", "inject=1\n"), (File.ReadAllText(InGame(UrtiService.Addon64)), File.ReadAllText(InGame(UrtiService.IniName))));
        Assert.Equal("109", UrtiService.InstalledVersion(_game));
        Assert.False(UrtiService.NeedsGenericDepth(_game));
        Assert.Empty(UrtiService.ShaderFilesFor(_game));

        svc.Install(_game, UrtiService.General, UrtiService.General.Id); // back: the player's settings are still there
        Assert.Equal(("general", "live=0\n"), (File.ReadAllText(InGame(UrtiService.Addon64)), File.ReadAllText(InGame(UrtiService.IniName))));
        Assert.Equal(UrtiService.General.Id, UrtiService.InstalledChoice(_game));

        svc.Uninstall(_game);
        Assert.DoesNotContain(Directory.GetFiles(_game), f => Path.GetFileName(f).Contains("urti", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Urti_PlayersOwnIni_IsKeptAndNeverRemoved()
    {
        foreach (var f in new[] { UrtiService.Addon64, UrtiService.IniName }) // staged by hand here
        {
            Directory.CreateDirectory(UrtiService.Unreal.StagingDir);
            File.WriteAllText(Path.Combine(UrtiService.Unreal.StagingDir, f), "staged");
        }
        File.WriteAllText(InGame(UrtiService.IniName), "mine");
        var svc = new UrtiService(new HttpClient(new Zips(new())), new CrashReporterService(), new Releases());
        svc.Install(_game, UrtiService.Unreal, UrtiService.ChoiceAuto);
        Assert.Equal("mine", File.ReadAllText(InGame(UrtiService.IniName)));
        svc.Uninstall(_game);
        Assert.Equal("mine", File.ReadAllText(InGame(UrtiService.IniName)));
    }

    // ── MFG Unlock's Frame Warp ───────────────────────────────────────────────

    [Fact]
    public void MfgLatewarp_IsPlacedBesideTheAddon_AndOnlyRhisCopyIsRemoved()
    {
        var staged = InGame("staged.bin");
        File.WriteAllText(staged, "nvidia");
        var dll = InGame("nvngx_latewarp.dll");

        Assert.False(MfgUnlockLatewarp.IsEnabled(_game));
        Dlssg20_30Service.WriteIniValue(InGame(MfgUnlockLatewarp.IniName), "FrameWarp", "Enabled", "1");
        Assert.True(MfgUnlockLatewarp.IsEnabled(_game));

        Assert.True(MfgUnlockLatewarp.Place(_game, staged));
        Assert.True(File.Exists(dll));
        MfgUnlockLatewarp.Remove(_game, _ => false);
        Assert.False(File.Exists(dll));
        Assert.False(File.Exists(dll + ".original"));
        Assert.False(File.Exists(InGame(MfgUnlockLatewarp.MarkerName)));

        // HSF or Reflex2Warp uses the same folder: RHI's copy stays for them
        MfgUnlockLatewarp.Place(_game, staged);
        MfgUnlockLatewarp.Remove(_game, _ => true);
        Assert.True(File.Exists(dll));
        File.Delete(dll); File.Delete(dll + ".original");

        // One that was already there is used and never claimed
        File.WriteAllText(dll, "game's own");
        Assert.True(MfgUnlockLatewarp.Place(_game, staged));
        MfgUnlockLatewarp.Remove(_game, _ => false);
        Assert.Equal("game's own", File.ReadAllText(dll));
        File.Delete(dll);

        // The player's own path
        Dlssg20_30Service.WriteIniValue(InGame(MfgUnlockLatewarp.IniName), "FrameWarp", "RuntimePath", staged);
        Assert.Equal(staged, MfgUnlockLatewarp.Find(_game));
    }
}
