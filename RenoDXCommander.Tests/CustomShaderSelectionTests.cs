using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>
/// Regression tests for per-folder custom shader selection, per-folder exclusions,
/// legacy "__custom__" / "__custom_files__" compatibility, and mirror pruning.
/// </summary>
[Collection("ReShade staging and auxiliary records")]
public class CustomShaderSelectionTests : IDisposable
{
    private readonly string _gameDir = Path.Combine(Path.GetTempPath(), "rhi-custom-sel-" + Guid.NewGuid().ToString("N"));
    private readonly ShaderPackService _svc = new(new HttpClient(), TestEnvironment.NewReleaseClient());
    private readonly List<string> _exclusionKeysToClean = new();

    private string GameShadersDir => Path.Combine(_gameDir, ShaderPackService.GameReShadeShaders, "Shaders");
    private string GameTexturesDir => Path.Combine(_gameDir, ShaderPackService.GameReShadeShaders, "Textures");

    public CustomShaderSelectionTests()
    {
        Directory.CreateDirectory(_gameDir);
        ResetCustomDir();
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_gameDir))
                Directory.Delete(_gameDir, recursive: true);
        }
        catch (IOException) { /* best-effort temp cleanup */ }

        try
        {
            if (Directory.Exists(ShaderPackService.CustomDir))
                Directory.Delete(ShaderPackService.CustomDir, recursive: true);
        }
        catch (IOException) { /* best-effort temp cleanup */ }

        if (_exclusionKeysToClean.Count > 0)
        {
            SettingsFile.Update(d =>
            {
                foreach (var id in _exclusionKeysToClean)
                    d.Remove($"excluded_{id}");
            }, "CustomShaderSelectionTests.Dispose");
        }
    }

    private static void ResetCustomDir()
    {
        if (Directory.Exists(ShaderPackService.CustomDir))
            Directory.Delete(ShaderPackService.CustomDir, recursive: true);
        Directory.CreateDirectory(ShaderPackService.CustomShadersDir);
        Directory.CreateDirectory(ShaderPackService.CustomTexturesDir);
    }

    private static void WriteCustomShader(string relPath, string content = "// custom")
    {
        var full = Path.Combine(ShaderPackService.CustomShadersDir, relPath);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
    }

    private static void WriteCustomTexture(string relPath, string content = "tex")
    {
        var full = Path.Combine(ShaderPackService.CustomTexturesDir, relPath);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
    }

    private void SetExclusions(string packId, params string[] files)
    {
        _exclusionKeysToClean.Add(packId);
        _svc.SetExcludedFiles(packId, files);
    }

    // ── Helper mapping tests ──────────────────────────────────────────────────

    [Theory]
    [InlineData(@"Shaders\RootEffect.fx", "General")]
    [InlineData(@"Textures\root_lut.png", "General")]
    [InlineData(@"Shaders\PackA\EffectA.fx", "PackA")]
    [InlineData(@"Shaders\PackA\Sub\Inner.fx", "PackA")]
    [InlineData(@"Textures\PackA\lut.png", "PackA")]
    [InlineData(@"Shaders/Pack-B/ExtraEffect.fx", "Pack-B")]
    [InlineData(@"Shaders\Shaders\Nested.fx", "Shaders")]
    [InlineData(@"Textures\Textures\Nested.png", "Textures")]
    public void GetCustomFolderName_MapsRootAndSubfolders(string relPath, string expected)
    {
        Assert.Equal(expected, ShaderPackService.GetCustomFolderName(relPath));
    }

    [Theory]
    [InlineData("RootEffect.fx", "General")]
    [InlineData(@"PackA\EffectA.fx", "PackA")]
    [InlineData(@"Shaders\Nested.fx", "Shaders")]
    [InlineData(@"Textures/Nested.png", "Textures")]
    public void GetCustomSubPathFolderName_PreservesLiteralShadersOrTexturesSubfolder(string subRelPath, string expected)
    {
        Assert.Equal(expected, ShaderPackService.GetCustomSubPathFolderName(subRelPath));
    }

    [Theory]
    [InlineData("__custom_files__", true)]
    [InlineData("__CUSTOM_FILES__", true)]
    [InlineData("__custom_files___General", true)]
    [InlineData("__custom_files___Pack-B", true)]
    [InlineData("__custom__", false)]
    [InlineData("Lilium", false)]
    [InlineData("__custom_files", false)]
    public void IsCustomFilePackId_MatchesLegacyAndPerFolderIdsOnly(string id, bool expected)
    {
        Assert.Equal(expected, ShaderPackService.IsCustomFilePackId(id));
    }

    // ── UI checkbox model tests ───────────────────────────────────────────────

    [Fact]
    public void ComputeCustomFolderStates_UnselectedFolderStaysUncheckedWhenOtherCustomFoldersSelected()
    {
        var customFiles = new[]
        {
            @"Shaders\RootEffect.fx",
            @"Shaders\RootSkip.fx",
            @"Textures\root_lut.png",
            @"Shaders\PackA\EffectA.fx",
            @"Shaders\PackA\EffectB.fx",
            @"Shaders\Pack-B\ExtraEffect.fx",
        };
        var selected = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Lilium",
            ShaderPackService.GetCustomFolderPackId("General"),
            ShaderPackService.GetCustomFolderPackId("Pack-B"),
        };
        var exclusions = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase)
        {
            [ShaderPackService.GetCustomFolderPackId("General")] = new(StringComparer.OrdinalIgnoreCase)
            {
                "RootSkip.fx",
                "root_lut.png",
            },
        };

        var states = ShaderPopupHelper.ComputeCustomFolderStates(customFiles, selected, exclusions);
        var byFolder = states.ToDictionary(s => s.FolderName, StringComparer.OrdinalIgnoreCase);

        Assert.Equal(3, states.Count);

        // General: selected with 2 excluded -> indeterminate
        Assert.Null(byFolder["General"].PackChecked);
        Assert.True(byFolder["General"].Files.Single(f => f.LeafName == "RootEffect.fx").IsChecked);
        Assert.False(byFolder["General"].Files.Single(f => f.LeafName == "RootSkip.fx").IsChecked);
        Assert.False(byFolder["General"].Files.Single(f => f.LeafName == "root_lut.png").IsChecked);

        // PackA: not selected -> unchecked
        Assert.False(byFolder["PackA"].PackChecked);
        Assert.All(byFolder["PackA"].Files, f => Assert.False(f.IsChecked));

        // Pack-B: selected with no exclusions -> checked
        Assert.True(byFolder["Pack-B"].PackChecked);
        Assert.All(byFolder["Pack-B"].Files, f => Assert.True(f.IsChecked));
    }

    [Fact]
    public void ComputeCustomFolderStates_PerFolderExclusionsDoNotBleedAcrossFolders()
    {
        var customFiles = new[]
        {
            @"Shaders\Shared.fx",
            @"Shaders\Other.fx",
            @"Shaders\PackA\Shared.fx",
        };
        var generalId = ShaderPackService.GetCustomFolderPackId("General");
        var packAId = ShaderPackService.GetCustomFolderPackId("PackA");
        var selected = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { generalId, packAId };
        var exclusions = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase)
        {
            [generalId] = new(StringComparer.OrdinalIgnoreCase) { "Shared.fx" },
        };

        var states = ShaderPopupHelper.ComputeCustomFolderStates(customFiles, selected, exclusions);
        var byFolder = states.ToDictionary(s => s.FolderName, StringComparer.OrdinalIgnoreCase);

        Assert.Null(byFolder["General"].PackChecked);
        Assert.False(byFolder["General"].Files.Single(f => f.LeafName == "Shared.fx").IsChecked);
        Assert.True(byFolder["General"].Files.Single(f => f.LeafName == "Other.fx").IsChecked);

        Assert.True(byFolder["PackA"].PackChecked);
        Assert.True(byFolder["PackA"].Files.Single(f => f.LeafName == "Shared.fx").IsChecked);
    }

    [Fact]
    public void ComputeCustomFolderStates_LegacyBareCustomFilePackIdSelectsAllAndAppliesLegacyExclusions()
    {
        var customFiles = new[]
        {
            @"Shaders\RootEffect.fx",
            @"Shaders\PackA\EffectA.fx",
            @"Shaders\PackA\EffectB.fx",
        };
        var selected = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ShaderPackService.CustomFilePackId,
        };
        var exclusions = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase)
        {
            [ShaderPackService.CustomFilePackId] = new(StringComparer.OrdinalIgnoreCase) { "EffectB.fx" },
        };

        var states = ShaderPopupHelper.ComputeCustomFolderStates(customFiles, selected, exclusions);
        var byFolder = states.ToDictionary(s => s.FolderName, StringComparer.OrdinalIgnoreCase);

        Assert.True(byFolder["General"].PackChecked);
        Assert.Null(byFolder["PackA"].PackChecked);
        Assert.True(byFolder["PackA"].Files.Single(f => f.LeafName == "EffectA.fx").IsChecked);
        Assert.False(byFolder["PackA"].Files.Single(f => f.LeafName == "EffectB.fx").IsChecked);
    }

    [Fact]
    public void ComputeCustomFolderStates_AllFilesExcludedYieldsFalse()
    {
        var customFiles = new[] { @"Shaders\PackA\OnlyOne.fx" };
        var packAId = ShaderPackService.GetCustomFolderPackId("PackA");
        var selected = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { packAId };
        var exclusions = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase)
        {
            [packAId] = new(StringComparer.OrdinalIgnoreCase) { "OnlyOne.fx" },
        };

        var states = ShaderPopupHelper.ComputeCustomFolderStates(customFiles, selected, exclusions);
        Assert.Single(states);
        Assert.False(states[0].PackChecked);
        Assert.False(states[0].Files[0].IsChecked);
    }

    // ── Deployment & mirror tests ─────────────────────────────────────────────

    [Fact]
    public async Task SyncGameFolder_DeploysOnlySelectedCustomFoldersAndPrunesUnselectedOnSwitch()
    {
        WriteCustomShader("RootEffect.fx", "general");
        WriteCustomTexture("root_lut.png", "general-tex");
        WriteCustomShader(@"PackA\EffectA.fx", "pack-a");
        WriteCustomTexture(@"PackA\pack_a_lut.png", "pack-a-tex");
        WriteCustomShader(@"Pack-B\ExtraEffect.fx", "pack-b");

        var generalId = ShaderPackService.GetCustomFolderPackId("General");
        var packAId = ShaderPackService.GetCustomFolderPackId("PackA");
        var packBId = ShaderPackService.GetCustomFolderPackId("Pack-B");

        // 1. Deploy General + PackA
        var firstResult = await _svc.SyncGameFolderAndAwaitAsync(
            _gameDir, [generalId, packAId], ensurePacks: false);
        Assert.True(firstResult.Completed);
        Assert.True(File.Exists(Path.Combine(GameShadersDir, "RootEffect.fx")));
        Assert.True(File.Exists(Path.Combine(GameTexturesDir, "root_lut.png")));
        Assert.True(File.Exists(Path.Combine(GameShadersDir, "PackA", "EffectA.fx")));
        Assert.True(File.Exists(Path.Combine(GameTexturesDir, "PackA", "pack_a_lut.png")));
        Assert.False(File.Exists(Path.Combine(GameShadersDir, "Pack-B", "ExtraEffect.fx")));

        // 2. Switch to General + Pack-B (PackA unselected -> pruned by mirror)
        var secondResult = await _svc.SyncGameFolderAndAwaitAsync(
            _gameDir, [generalId, packBId], ensurePacks: false);
        Assert.True(secondResult.Completed);
        Assert.True(File.Exists(Path.Combine(GameShadersDir, "RootEffect.fx")));
        Assert.True(File.Exists(Path.Combine(GameTexturesDir, "root_lut.png")));
        Assert.True(File.Exists(Path.Combine(GameShadersDir, "Pack-B", "ExtraEffect.fx")));
        Assert.False(File.Exists(Path.Combine(GameShadersDir, "PackA", "EffectA.fx")));
        Assert.False(Directory.Exists(Path.Combine(GameShadersDir, "PackA")));
        Assert.False(Directory.Exists(Path.Combine(GameTexturesDir, "PackA")));
    }

    [Fact]
    public async Task SyncGameFolder_PerFolderExclusionsDoNotBleedAcrossFolders()
    {
        WriteCustomShader("Shared.fx", "general-shared");
        WriteCustomShader("KeepGeneral.fx", "general-keep");
        WriteCustomTexture("SkipGeneral.png", "general-skip-tex");
        WriteCustomShader(@"PackA\Shared.fx", "pack-a-shared");

        var generalId = ShaderPackService.GetCustomFolderPackId("General");
        var packAId = ShaderPackService.GetCustomFolderPackId("PackA");
        SetExclusions(generalId, "Shared.fx", "SkipGeneral.png");

        var result = await _svc.SyncGameFolderAndAwaitAsync(
            _gameDir, [generalId, packAId], ensurePacks: false);
        Assert.True(result.Completed);

        Assert.False(File.Exists(Path.Combine(GameShadersDir, "Shared.fx")));
        Assert.False(File.Exists(Path.Combine(GameTexturesDir, "SkipGeneral.png")));
        Assert.True(File.Exists(Path.Combine(GameShadersDir, "KeepGeneral.fx")));
        Assert.True(File.Exists(Path.Combine(GameShadersDir, "PackA", "Shared.fx")));
    }

    [Fact]
    public async Task SyncGameFolder_LiteralShadersSubfolderIsNotTreatedAsGeneral()
    {
        WriteCustomShader("Root.fx", "root");
        WriteCustomShader(@"Shaders\Nested.fx", "nested-shaders-folder");

        var generalId = ShaderPackService.GetCustomFolderPackId("General");
        var shadersFolderId = ShaderPackService.GetCustomFolderPackId("Shaders");

        var onlyGeneral = await _svc.SyncGameFolderAndAwaitAsync(
            _gameDir, [generalId], ensurePacks: false);
        Assert.True(onlyGeneral.Completed);
        Assert.True(File.Exists(Path.Combine(GameShadersDir, "Root.fx")));
        Assert.False(File.Exists(Path.Combine(GameShadersDir, "Shaders", "Nested.fx")));

        var withShadersFolder = await _svc.SyncGameFolderAndAwaitAsync(
            _gameDir, [shadersFolderId], ensurePacks: false);
        Assert.True(withShadersFolder.Completed);
        Assert.False(File.Exists(Path.Combine(GameShadersDir, "Root.fx")));
        Assert.True(File.Exists(Path.Combine(GameShadersDir, "Shaders", "Nested.fx")));
    }

    [Fact]
    public async Task SyncGameFolder_LegacyCustomSentinelDeploysAllIgnoringExclusions()
    {
        WriteCustomShader("RootEffect.fx", "general");
        WriteCustomShader(@"PackA\EffectA.fx", "pack-a");

        var generalId = ShaderPackService.GetCustomFolderPackId("General");
        SetExclusions(generalId, "RootEffect.fx");

        var result = await _svc.SyncGameFolderAndAwaitAsync(
            _gameDir, [ShaderPackService.CustomShaderSentinel], ensurePacks: false);
        Assert.True(result.Completed);
        Assert.True(File.Exists(Path.Combine(GameShadersDir, "RootEffect.fx")));
        Assert.True(File.Exists(Path.Combine(GameShadersDir, "PackA", "EffectA.fx")));
    }

    [Fact]
    public async Task SyncGameFolder_LegacyBareCustomFilePackIdDeploysAllRespectingLegacyExclusions()
    {
        WriteCustomShader("RootEffect.fx", "general");
        WriteCustomShader(@"PackA\EffectA.fx", "pack-a");
        WriteCustomShader(@"PackA\EffectSkip.fx", "skip");

        SetExclusions(ShaderPackService.CustomFilePackId, "EffectSkip.fx");

        var result = await _svc.SyncGameFolderAndAwaitAsync(
            _gameDir, [ShaderPackService.CustomFilePackId], ensurePacks: false);
        Assert.True(result.Completed);
        Assert.True(File.Exists(Path.Combine(GameShadersDir, "RootEffect.fx")));
        Assert.True(File.Exists(Path.Combine(GameShadersDir, "PackA", "EffectA.fx")));
        Assert.False(File.Exists(Path.Combine(GameShadersDir, "PackA", "EffectSkip.fx")));
    }

    [Fact]
    public void CustomCacheAndShaderFileQueries_RespectIndividualFolders()
    {
        WriteCustomShader("RootEffect.fx", "general");
        WriteCustomShader(@"PackA\EffectA.fx", "pack-a");
        WriteCustomShader(@"Pack-B\ExtraEffect.fx", "pack-b");

        var packAId = ShaderPackService.GetCustomFolderPackId("PackA");
        var missingId = ShaderPackService.GetCustomFolderPackId("DoesNotExist");

        Assert.True(_svc.IsPackCached(ShaderPackService.CustomFilePackId));
        Assert.True(_svc.IsPackCached(packAId));
        Assert.False(_svc.IsPackCached(missingId));

        var packAFiles = _svc.GetPackShaderFiles([packAId]);
        Assert.Equal(["EffectA.fx"], packAFiles);

        var allCustomFiles = _svc.GetPackShaderFiles([ShaderPackService.CustomFilePackId]);
        Assert.Equal(["EffectA.fx", "ExtraEffect.fx", "RootEffect.fx"], allCustomFiles);
    }

    [Fact]
    public void SyncGameFolder_ShadersOffWithExtraComponentFiles_PreservesUnmanagedUserShaders()
    {
        // User has their own unmanaged reshade-shaders folder (no RHI marker)
        var userShader = Path.Combine(GameShadersDir, "MyUserShader.fx");
        var userHeader = Path.Combine(GameShadersDir, "ReShade.fxh");
        Directory.CreateDirectory(GameShadersDir);
        File.WriteAllText(userShader, "// user shader");
        File.WriteAllText(userHeader, "// user header");

        // Component (e.g. GITC Uplift / URTI) supplies extra files
        var stagingDir = Path.Combine(_gameDir, "_comp_staging");
        Directory.CreateDirectory(stagingDir);
        var compShader = Path.Combine(stagingDir, "Uplift.fx");
        var compHeader = Path.Combine(stagingDir, "ReShade.fxh");
        File.WriteAllText(compShader, "// uplift shader");
        File.WriteAllText(compHeader, "// component header");

        var prevExtras = ShaderPackService.ExtraGameFiles;
        ShaderPackService.ExtraGameFiles = _ => new[]
        {
            (@"Shaders\Uplift.fx", compShader),
            (@"Shaders\ReShade.fxh", compHeader),
        };
        try
        {
            var result = _svc.SyncGameFolderWithResult(_gameDir, selectedPackIds: null);

            Assert.True(result.Completed);
            Assert.False(Directory.Exists(Path.Combine(_gameDir, ShaderPackService.GameReShadeOriginal)));
            Assert.False(_svc.IsManagedByRdxc(_gameDir));
            Assert.Equal("// user shader", File.ReadAllText(userShader));
            Assert.Equal("// user header", File.ReadAllText(userHeader));
            Assert.Equal("// uplift shader", File.ReadAllText(Path.Combine(GameShadersDir, "Uplift.fx")));
        }
        finally
        {
            ShaderPackService.ExtraGameFiles = prevExtras;
        }
    }
}
