using System.Diagnostics;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using Xunit;
using Launch = RenoDXCommander.Services.NrNexusBridgeLaunch;

namespace RenoDXCommander.Tests;

/// <summary>Launch plans only. No game, Vulkan runtime, registry writes or process-wide environment changes.</summary>
public class NrNexusBridgeLaunchTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rhi bridge " + Guid.NewGuid().ToString("N"));
    private string Game => Path.Combine(_root, "Example.exe");
    private string Layer => Path.Combine(_root, "NR-Nexus-Carrier", "Vulkan");

    public NrNexusBridgeLaunchTests()
    {
        Directory.CreateDirectory(Layer);
        File.WriteAllText(Game, "test");
    }

    public void Dispose() => Directory.Delete(_root, true);

    private NrNexusLaunchProfile Vulkan(int bits, bool dpi = false)
    {
        File.WriteAllText(Path.Combine(Layer, $"ReShade{bits}.dll"), "");
        File.WriteAllText(Path.Combine(Layer, $"ReShade{bits}.json"), "");
        return new(Game, Layer, bits, dpi);
    }

    private ProcessStartInfo Start()
    {
        var start = new ProcessStartInfo(Game) { WorkingDirectory = _root, UseShellExecute = true };
        start.Environment.Clear(); // synthetic child environment
        return start;
    }

    private NrNexusLaunchProfile WithWsi(int bits)
    {
        string wsi = Directory.CreateDirectory(Path.Combine(_root, "NR-Nexus-Carrier", "VulkanWSI")).FullName;
        File.WriteAllText(Path.Combine(wsi, $"nexus-vulkan-wsi{bits}.dll"), "");
        File.WriteAllText(Path.Combine(wsi, $"nexus-vulkan-wsi{bits}.json"), "");
        return Vulkan(bits) with { WsiDirectory = wsi };
    }

    [Theory]
    [InlineData(32)]
    [InlineData(64)]
    public void ExplicitWsiAndImplicitReShadeHaveSeparatePathsAndBothMustLoad(int bits)
    {
        var start = Start();
        var profile = WithWsi(bits);
        start.Environment["VK_ADD_LAYER_PATH"] = @"D:\Other";
        start.Environment["VK_ADD_IMPLICIT_LAYER_PATH"] = @"D:\Implicit";
        start.Environment["VK_LOADER_LAYERS_ENABLE"] = "VK_LAYER_example";
        var original = Environment.GetEnvironmentVariable("VK_LOADER_LAYERS_ENABLE");
        string expected = Assert.IsType<string>(Launch.Apply(start, profile, false, []));
        string wsi = Path.Combine(profile.WsiDirectory!, $"nexus-vulkan-wsi{bits}.dll");
        Assert.Equal(profile.WsiDirectory + @";D:\Other", start.Environment["VK_ADD_LAYER_PATH"]);
        Assert.Equal(Layer + @";D:\Implicit", start.Environment["VK_ADD_IMPLICIT_LAYER_PATH"]);
        Assert.Equal("VK_LAYER_example," + Launch.WsiName, start.Environment["VK_LOADER_LAYERS_ENABLE"]);
        Assert.Equal(original, Environment.GetEnvironmentVariable("VK_LOADER_LAYERS_ENABLE"));
        Assert.Equal(Launch.LayerStatus.Unconfirmed, Launch.Identify(expected, [expected], wsi));
        Assert.Equal(Launch.LayerStatus.Unconfirmed, Launch.Identify(expected, [wsi], wsi));
        Assert.Equal(Launch.LayerStatus.Local, Launch.Identify(expected, [wsi, expected], wsi));
        Assert.Equal(Launch.LayerStatus.Other, Launch.Identify(expected, [expected, Path.Combine(_root, Path.GetFileName(wsi))], wsi));
        Assert.Equal(Launch.LayerStatus.Other, Launch.Identify(expected, [expected, wsi, Path.Combine(_root, Path.GetFileName(expected))], wsi));
    }

    [Theory]
    [InlineData("VK_LAYER_PATH", "custom")]
    [InlineData("VK_LOADER_LAYERS_DISABLE", "~explicit~")]
    [InlineData("VK_LOADER_LAYERS_DISABLE", "VK_LAYER_NR_Nexus_*")]
    public void WsiConflictsDoNotChangeTheChildEnvironment(string key, string value)
    {
        var start = Start();
        start.Environment[key] = value;
        Assert.Throws<InvalidOperationException>(() => Launch.Apply(start, WithWsi(32), false, []));
        Assert.True(start.UseShellExecute);
        Assert.Single(start.Environment);
        Assert.Equal(value, start.Environment[key]);
    }

    [Fact]
    public void NoDuplicateWsiAndNoUnexpectedFilesInItsSearchDirectory()
    {
        var start = Start();
        var profile = WithWsi(64);
        start.Environment["VK_LOADER_LAYERS_ENABLE"] = Launch.WsiName + ",VK_LAYER_example";
        Launch.Apply(start, profile, false, []);
        Assert.Equal(Launch.WsiName + ",VK_LAYER_example", start.Environment["VK_LOADER_LAYERS_ENABLE"]);
        var spaced = Start();
        spaced.Environment["VK_LOADER_LAYERS_ENABLE"] = " " + Launch.WsiName;
        Launch.Apply(spaced, profile, false, []);
        Assert.Equal(" " + Launch.WsiName + "," + Launch.WsiName, spaced.Environment["VK_LOADER_LAYERS_ENABLE"]);
        File.WriteAllText(Path.Combine(profile.WsiDirectory!, "other.json"), "{}");
        Assert.Throws<InvalidDataException>(() => Launch.Apply(Start(), profile, false, []));
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("-game example", false)]
    [InlineData("-VULKAN -novid", true)]
    [InlineData("\"-vulkan\" -novid", true)]
    [InlineData("+exec \"my -vulkan config\" -vulkan2", false)]
    public void PreserveUserArgumentsForBuiltInAndNativeRenderers(string before, bool vulkan)
    {
        var profile = WithWsi(32);
        var other = Start();
        var builtin = Start();
        other.Arguments = builtin.Arguments = before;
        Launch.Apply(other, profile, false, []);
        Launch.Apply(builtin, profile with { BuiltInDxvk = true }, false, []);
        Assert.Equal(before, other.Arguments);
        Assert.Equal(before, builtin.Arguments);
        Assert.Equal(vulkan, Launch.RequestsVulkan(before));
    }

    [Theory]
    [InlineData("-D3D9")]
    [InlineData("-novulkan")]
    [InlineData("-shaderapi shaderapidx9")]
    [InlineData("-vulkan -opengl")]
    public void RefuseCompetingRendererBeforeEditingTheChild(string args)
    {
        var start = Start();
        start.Arguments = args;
        var profile = WithWsi(32) with { BuiltInDxvk = true };
        Assert.Throws<InvalidOperationException>(() => Launch.Apply(start, profile, false, []));
        Assert.Equal(args, start.Arguments);
        Assert.True(start.UseShellExecute);
        Assert.Empty(start.Environment);
    }

    [Fact]
    public void Normal_priority_and_arguments_are_preserved()
    {
        const string args = "-demo \"a file.dem\"";
        var user = Path.Combine(_root, "User.exe");
        File.WriteAllText(user, "");
        var direct = Assert.IsType<ProcessStartInfo>(Launch.DirectTarget(_root, user, "Example.exe", true, args));
        Assert.Equal(user, direct.FileName);
        Assert.Equal(_root, direct.WorkingDirectory);
        Assert.Equal(args, direct.Arguments);
        Assert.True(direct.UseShellExecute);
        Assert.Equal(Game, Launch.DirectTarget(_root, null, "Example.exe", true, args)?.FileName);
        Assert.Null(Launch.DirectTarget(_root, null, "../Example.exe", true, args));
        Assert.Null(Launch.DirectTarget(_root, null, null, true, args));
        Assert.Equal(Game, Launch.DirectTarget(_root, null, null, false, args)?.FileName);
        Assert.False(Launch.NeedsEnvironment(null));
        Assert.Null(Launch.Apply(direct, new(Game, null, 64, false), true, ["DPIUNAWARE"]));
        Assert.True(direct.UseShellExecute);
    }

    [Fact]
    public void ASharedFolderNeverGuessesAnotherCardsSourceExecutable()
    {
        var profile = new NrNexusLaunchProfile(Game, null, 32, false, SourceApi: GraphicsApiType.DirectX9);
        var owner = Launch.TargetForCard(_root, null, null, false, "-dx9", profile, null);
        Assert.Same(profile, owner.Profile);
        Assert.Equal(Game, owner.Start!.FileName);
        Assert.Null(Launch.Apply(owner.Start, profile, false, []));
        Assert.Throws<InvalidOperationException>(() =>
            Launch.TargetForCard(_root, null, null, false, "-vulkan", profile, "unbound"));
        Assert.Throws<InvalidOperationException>(() =>
            Launch.TargetForCard(_root, Game, null, true, "-dx9", profile, "duplicate"));
        var store = Launch.TargetForCard(_root, null, null, true, "-vulkan", profile, "unbound");
        Assert.Null(store.Start);
        Assert.Null(store.Profile);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SiblingKeepsItsExplicitExecutableAndArgumentsWithoutTheOwnersVulkanOrDpiOptions(bool user)
    {
        var profile = WithWsi(32) with { BuiltInDxvk = true, DpiAware = true };
        var sibling = Path.Combine(_root, "Other.exe");
        File.WriteAllText(sibling, "");
        var (start, plan) = Launch.TargetForCard(_root, user ? sibling : null, user ? "Example.exe" : "Other.exe",
            true, "-dx9 -novid", profile, "different target");
        Assert.Null(plan);
        Assert.Equal(sibling, start!.FileName);
        Assert.Equal("-dx9 -novid", start.Arguments);
        Assert.True(start.UseShellExecute);
        var native = new NrNexusLaunchProfile(Game, null, 32, false, SourceApi: GraphicsApiType.DirectX9);
        Assert.Throws<InvalidOperationException>(() => Launch.Apply(start, native, false, []));
        Assert.True(start.UseShellExecute);
    }

    [Theory]
    [InlineData(32)]
    [InlineData(64)]
    public void Child_gets_its_own_layer_first_and_keeps_other_layers(int bits)
    {
        const string add = "VK_ADD_IMPLICIT_LAYER_PATH";
        var inherited = Environment.GetEnvironmentVariable(add);
        var start = Start();
        start.Environment[add] = @"D:\Other Layers;Z:\Another";
        start.Environment["VK_LAYER_PATH"] = @"D:\Explicit";
        start.Environment["__COMPAT_LAYER"] = "DPIUNAWARE";
        var expected = Launch.Apply(start, Vulkan(bits), false, []);
        Assert.False(start.UseShellExecute);
        Assert.Equal(Path.Combine(Layer, $"ReShade{bits}.dll"), expected);
        Assert.Equal(Layer + @";D:\Other Layers;Z:\Another", start.Environment[add]);
        Assert.Equal(@"D:\Explicit", start.Environment["VK_LAYER_PATH"]);
        Assert.Equal("DPIUNAWARE", start.Environment["__COMPAT_LAYER"]);
        Assert.Equal(inherited, Environment.GetEnvironmentVariable(add));
        Assert.Equal(Launch.LayerStatus.Local, Launch.Identify(expected!, ["kernel32.dll", expected!.ToUpperInvariant()]));
        Assert.Equal(Launch.LayerStatus.Other, Launch.Identify(expected!, [Path.Combine(_root, $"ReShade{bits}.dll")]));
        Assert.Equal(Launch.LayerStatus.Unconfirmed, Launch.Identify(expected!, ["vulkan-1.dll"]));
    }

    [Theory]
    [InlineData("VK_IMPLICIT_LAYER_PATH", "custom")]
    [InlineData("DISABLE_VK_LAYER_reshade_1", "1")]
    [InlineData("RESHADE_BASE_PATH_OVERRIDE", "somewhere")]
    [InlineData("VK_LOADER_LAYERS_DISABLE", "VK_LAYER_x, ~implicit~")]
    [InlineData("VK_LOADER_LAYERS_DISABLE", "~all~")]
    [InlineData("VK_LOADER_LAYERS_DISABLE", "VK_LAYER_resh*")]
    [InlineData("__COMPAT_LAYER", "~ RUNASADMIN")]
    public void Vulkan_conflicts_refuse_without_partial_DPI_changes(string key, string value)
    {
        var start = Start();
        start.Environment[key] = value;
        Assert.Throws<InvalidOperationException>(() => Launch.Apply(start, Vulkan(32, true), false, []));
        Assert.True(start.UseShellExecute);
        Assert.Equal(value, start.Environment[key]);
        Assert.Single(start.Environment);
    }

    [Fact]
    public void Reject_wrong_executable_store_elevation_and_mixed_layer_directory()
    {
        var profile = Vulkan(32);
        Assert.Throws<InvalidOperationException>(() => Launch.Apply(null, profile, false, []));
        Assert.Throws<InvalidOperationException>(() => Launch.Apply(new ProcessStartInfo(Game + ".other"), profile, false, []));
        Assert.Throws<InvalidOperationException>(() => Launch.Apply(Start(), profile, true, []));
        Assert.Throws<InvalidOperationException>(() => Launch.Apply(Start(), profile, false, ["~ RUNASADMIN"]));
        Assert.Throws<InvalidDataException>(() => Launch.Apply(Start(), profile with { Bits = 64 }, false, []));
        Assert.Throws<InvalidDataException>(() => Launch.Apply(Start(), profile with { LayerDirectory = Layer + ";" }, false, []));
        File.WriteAllText(Path.Combine(Layer, "unexpected.json"), "{}");
        Assert.Throws<InvalidDataException>(() => Launch.Apply(Start(), profile, false, []));
    }

    [Fact]
    public void DPI_is_opt_in_respects_user_flags_and_rejects_existing_scaling_overrides()
    {
        var profile = new NrNexusLaunchProfile(Game, null, 32, true);
        var start = Start();
        start.Environment["__COMPAT_LAYER"] = "~ DISABLEDXMAXIMIZEDWINDOWEDMODE";
        Assert.Null(Launch.Apply(start, profile, false, []));
        Assert.False(start.UseShellExecute);
        Assert.Equal("~ DISABLEDXMAXIMIZEDWINDOWEDMODE HIGHDPIAWARE", start.Environment["__COMPAT_LAYER"]);
        Assert.Null(Launch.Apply(start, profile, false, []));
        Assert.Single(start.Environment);
        Assert.Equal("~ DISABLEDXMAXIMIZEDWINDOWEDMODE HIGHDPIAWARE", start.Environment["__COMPAT_LAYER"]);
        Assert.Throws<InvalidOperationException>(() => Launch.Apply(Start(), profile, false, ["~ GdiDpiScaling"]));
        start.Environment["__COMPAT_LAYER"] = "DPIUNAWARE";
        Assert.Throws<InvalidOperationException>(() => Launch.Apply(start, profile, false, []));
    }
}
