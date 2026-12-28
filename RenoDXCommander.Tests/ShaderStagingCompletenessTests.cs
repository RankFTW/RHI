using System.IO.Compression;
using System.Text.Json;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>
/// Phase 1 regression tests for audit findings #1 (incomplete/busy shader staging must not
/// delete working game shaders, textures or headers) and #17a (shader picker and CLI cache
/// checks must agree on staging root, missing timestamp, texture-first lists and missing later files).
/// </summary>
[Collection("ReShade staging and auxiliary records")]
public partial class ShaderStagingCompletenessTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rhi-p1-shaders-" + Guid.NewGuid().ToString("N"));
    private readonly string _packId = "Phase1Test_" + Guid.NewGuid().ToString("N")[..8];
    private readonly string _pack2Id = "Phase1Other_" + Guid.NewGuid().ToString("N")[..8];
    private readonly string _game1;
    private readonly string _game2;
    private readonly ShaderPackService _svc;

    public ShaderStagingCompletenessTests()
    {
        Directory.CreateDirectory(_root);
        _game1 = Path.Combine(_root, "Game1");
        _game2 = Path.Combine(_root, "Game2");
        Directory.CreateDirectory(_game1);
        Directory.CreateDirectory(_game2);

        _svc = new ShaderPackService(new HttpClient(), TestEnvironment.NewReleaseClient());
        _svc.ApplyManifestOverrides(new RemoteManifest
        {
            ShaderPacks = new Dictionary<string, ManifestShaderPack>(StringComparer.OrdinalIgnoreCase)
            {
                [_packId] = new ManifestShaderPack
                {
                    DisplayName = "Phase1 Test Pack",
                    Category = "Recommended",
                    Kind = "DirectUrl",
                    Url = "https://example.invalid/phase1.zip",
                },
                [_pack2Id] = new ManifestShaderPack
                {
                    DisplayName = "Phase1 Other Pack",
                    Category = "Recommended",
                    Kind = "DirectUrl",
                    Url = "https://example.invalid/phase1-other.zip",
                },
            },
        });
    }

    [Fact]
    public async Task BulkDiscoveryMatchesIndividualChecksForTemporaryAndMultipartArchives()
    {
        var zip = CreatePackArchiveAndSeedStaging(_packId, [("Shaders/A.fx", "A")]);
        var temp = zip + ".tmp";
        var multi = zip + ".archive";
        try
        {
            File.Move(zip, temp);
            Assert.False(_svc.IsPackCached(_packId));
            Assert.False((await _svc.GetAllPackCacheStatesAsync())[_packId].IsCached);
            File.Move(temp, multi);
            Assert.True(_svc.IsPackCached(_packId));
            Assert.True((await _svc.GetAllPackCacheStatesAsync())[_packId].IsCached);
        }
        finally
        {
            File.Delete(temp);
            File.Delete(multi);
        }
    }

    public void Dispose()
    {
        try
        {
            foreach (var id in new[] { _packId, _pack2Id })
            {
                var shDir = Path.Combine(ShaderPackService.ShadersDir, id);
                if (Directory.Exists(shDir)) Directory.Delete(shDir, recursive: true);
                var txDir = Path.Combine(ShaderPackService.TexturesDir, id);
                if (Directory.Exists(txDir)) Directory.Delete(txDir, recursive: true);
                var zip = Path.Combine(DownloadPaths.Shaders, $"shaders_{id}.zip");
                if (File.Exists(zip)) File.Delete(zip);
            }
            SettingsFile.Update(d =>
            {
                foreach (var id in new[] { _packId, _pack2Id })
                {
                    d.Remove($"ShaderPack_{id}_Files");
                    d.Remove($"ShaderPack_{id}_CacheTimestamp");
                    d.Remove($"ShaderPack_{id}_Version");
                    d.Remove($"ShaderPack_{id}_UnverifiedRepair");
                }
            }, "ShaderStagingCompletenessTests.Dispose");
            if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
        }
        catch (IOException) { /* best-effort temp cleanup */ }
    }

    private string CreatePackArchiveAndSeedStaging(string packId, (string EntryPath, string Content)[] entries, bool writeTimestamp = true)
    {
        Directory.CreateDirectory(DownloadPaths.Shaders);
        var zipPath = Path.Combine(DownloadPaths.Shaders, $"shaders_{packId}.zip");
        if (File.Exists(zipPath)) File.Delete(zipPath);

        var recorded = new List<string>();
        using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            foreach (var (entryPath, content) in entries)
            {
                var e = zip.CreateEntry(entryPath);
                using var sw = new StreamWriter(e.Open());
                sw.Write(content);

                // Mirror extraction layout: Shaders\<packId>\... or Textures\<packId>\...
                var normalized = entryPath.Replace('\\', '/');
                if (normalized.StartsWith("Shaders/", StringComparison.OrdinalIgnoreCase))
                {
                    var relSub = normalized["Shaders/".Length..].Replace('/', Path.DirectorySeparatorChar);
                    var dest = Path.Combine(ShaderPackService.ShadersDir, packId, relSub);
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    File.WriteAllText(dest, content);
                    recorded.Add(Path.Combine("Shaders", packId, relSub));
                }
                else if (normalized.StartsWith("Textures/", StringComparison.OrdinalIgnoreCase))
                {
                    var relSub = normalized["Textures/".Length..].Replace('/', Path.DirectorySeparatorChar);
                    var dest = Path.Combine(ShaderPackService.TexturesDir, packId, relSub);
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    File.WriteAllText(dest, content);
                    recorded.Add(Path.Combine("Textures", packId, relSub));
                }
            }
        }

        var ts = File.GetLastWriteTimeUtc(zipPath).Ticks.ToString();
        var json = JsonSerializer.Serialize(recorded);
        SettingsFile.Update(d =>
        {
            d[$"ShaderPack_{packId}_Files"] = json;
            if (writeTimestamp)
                d[$"ShaderPack_{packId}_CacheTimestamp"] = ts;
            else
                d.Remove($"ShaderPack_{packId}_CacheTimestamp");
        }, "ShaderStagingCompletenessTests.Seed");

        return zipPath;
    }

    // ── #1: Incomplete staging preserves working files & repairs from archive ──

    [Fact]
    public void MissingExtractedEffect_WithIntactArchiveAndTimestamp_RepairsAndPreservesBothGames()
    {
        CreatePackArchiveAndSeedStaging(_packId, new[]
        {
            ("Shaders/EffectA.fx", "// Effect A"),
            ("Shaders/EffectB.fx", "// Effect B"),
            ("Textures/Lut.png", "PNG-LUT"),
        });

        _svc.SyncGameFolder(_game1, new[] { _packId });
        _svc.SyncGameFolder(_game2, new[] { _packId });

        var g1EffectA = Path.Combine(_game1, ShaderPackService.GameReShadeShaders, "Shaders", _packId, "EffectA.fx");
        var g2EffectA = Path.Combine(_game2, ShaderPackService.GameReShadeShaders, "Shaders", _packId, "EffectA.fx");
        Assert.True(File.Exists(g1EffectA));
        Assert.True(File.Exists(g2EffectA));

        // Remove one extracted effect from staging while retaining the archive and matching timestamp
        var stagedEffectA = Path.Combine(ShaderPackService.ShadersDir, _packId, "EffectA.fx");
        File.Delete(stagedEffectA);
        Assert.False(File.Exists(stagedEffectA));

        // Sync both games: staging is repaired from the cached archive and neither game loses EffectA.fx
        _svc.SyncGameFolder(_game1, new[] { _packId });
        _svc.SyncGameFolder(_game2, new[] { _packId });

        Assert.True(File.Exists(stagedEffectA));
        Assert.Equal("// Effect A", File.ReadAllText(g1EffectA));
        Assert.Equal("// Effect A", File.ReadAllText(g2EffectA));
    }

    [Fact]
    public void MissingStagedSources_WithoutArchive_PreservesDeployedShadersTexturesAndHeaders()
    {
        var zipPath = CreatePackArchiveAndSeedStaging(_packId, new[]
        {
            ("Shaders/EffectA.fx", "// Effect A"),
            ("Textures/Lut.png", "PNG-LUT"),
        });

        // Also seed a staged ReShade.fxh header so both games receive it
        Directory.CreateDirectory(ShaderPackService.ShadersDir);
        var stagedHeader = Path.Combine(ShaderPackService.ShadersDir, "ReShade.fxh");
        bool headerExistedBefore = File.Exists(stagedHeader);
        string? prevHeaderContent = headerExistedBefore ? File.ReadAllText(stagedHeader) : null;
        File.WriteAllText(stagedHeader, "// ReShade header");

        try
        {
            _svc.SyncGameFolder(_game1, new[] { _packId });
            _svc.SyncGameFolder(_game2, new[] { _packId });

            // Simulate failed download / purged staging with no archive to repair from
            File.Delete(zipPath);
            File.Delete(Path.Combine(ShaderPackService.ShadersDir, _packId, "EffectA.fx"));
            File.Delete(Path.Combine(ShaderPackService.TexturesDir, _packId, "Lut.png"));
            File.Delete(stagedHeader);

            _svc.SyncGameFolder(_game1, new[] { _packId });
            _svc.SyncGameFolder(_game2, new[] { _packId });

            foreach (var g in new[] { _game1, _game2 })
            {
                Assert.True(File.Exists(Path.Combine(g, ShaderPackService.GameReShadeShaders, "Shaders", _packId, "EffectA.fx")));
                Assert.True(File.Exists(Path.Combine(g, ShaderPackService.GameReShadeShaders, "Textures", _packId, "Lut.png")));
                Assert.True(File.Exists(Path.Combine(g, ShaderPackService.GameReShadeShaders, "Shaders", "ReShade.fxh")));
            }
        }
        finally
        {
            if (headerExistedBefore && prevHeaderContent != null)
                File.WriteAllText(stagedHeader, prevHeaderContent);
            else if (!headerExistedBefore && File.Exists(stagedHeader))
                File.Delete(stagedHeader);
        }
    }

    [Fact]
    public void MalformedOrMissingMetadata_WithoutArchive_DefersPruningAndPreservesWorkingFiles()
    {
        var zipPath = CreatePackArchiveAndSeedStaging(_packId, new[]
        {
            ("Shaders/EffectA.fx", "// Effect A"),
            ("Textures/Lut.png", "PNG-LUT"),
        });

        _svc.SyncGameFolder(_game1, new[] { _packId });
        _svc.SyncGameFolder(_game2, new[] { _packId });

        // Remove archive so repair cannot rebuild metadata
        File.Delete(zipPath);

        // 1. Malformed JSON metadata
        SettingsFile.Update(d => d[$"ShaderPack_{_packId}_Files"] = "{malformed-json", "Test.Malformed");
        _svc.SyncGameFolder(_game1, new[] { _packId });
        _svc.SyncGameFolder(_game2, new[] { _packId });
        Assert.True(File.Exists(Path.Combine(_game1, ShaderPackService.GameReShadeShaders, "Shaders", _packId, "EffectA.fx")));
        Assert.True(File.Exists(Path.Combine(_game2, ShaderPackService.GameReShadeShaders, "Textures", _packId, "Lut.png")));

        // 2. Missing metadata key
        SettingsFile.Update(d => d.Remove($"ShaderPack_{_packId}_Files"), "Test.MissingKey");
        _svc.SyncGameFolder(_game1, new[] { _packId });
        _svc.SyncGameFolder(_game2, new[] { _packId });
        Assert.True(File.Exists(Path.Combine(_game1, ShaderPackService.GameReShadeShaders, "Shaders", _packId, "EffectA.fx")));
        Assert.True(File.Exists(Path.Combine(_game2, ShaderPackService.GameReShadeShaders, "Textures", _packId, "Lut.png")));
    }

    [Fact]
    public void DeliberateExclusions_PackDeselection_And_ExplicitOff_StillRemoveFiles()
    {
        CreatePackArchiveAndSeedStaging(_packId, new[]
        {
            ("Shaders/Keep.fx", "// Keep"),
            ("Shaders/Drop.fx", "// Drop"),
        });
        CreatePackArchiveAndSeedStaging(_pack2Id, new[]
        {
            ("Shaders/Other.fx", "// Other"),
        });

        _svc.SyncGameFolder(_game1, new[] { _packId, _pack2Id });
        var keep = Path.Combine(_game1, ShaderPackService.GameReShadeShaders, "Shaders", _packId, "Keep.fx");
        var drop = Path.Combine(_game1, ShaderPackService.GameReShadeShaders, "Shaders", _packId, "Drop.fx");
        var other = Path.Combine(_game1, ShaderPackService.GameReShadeShaders, "Shaders", _pack2Id, "Other.fx");
        Assert.True(File.Exists(keep));
        Assert.True(File.Exists(drop));
        Assert.True(File.Exists(other));

        // 1. Explicit file exclusion removes Drop.fx only
        var exclusions = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase)
        {
            [_packId] = new(StringComparer.OrdinalIgnoreCase) { "Drop.fx" },
        };
        _svc.SyncGameFolder(_game1, new[] { _packId, _pack2Id }, exclusions);
        Assert.True(File.Exists(keep));
        Assert.False(File.Exists(drop));
        Assert.True(File.Exists(other));

        // 2. Explicit pack deselection removes Pack2's Other.fx while keeping Pack1's Keep.fx
        _svc.SyncGameFolder(_game1, new[] { _packId }, exclusions);
        Assert.True(File.Exists(keep));
        Assert.False(File.Exists(other));

        // 3. Explicit Off removes managed folder
        _svc.SyncGameFolder(_game1, selectedPackIds: null);
        Assert.False(Directory.Exists(Path.Combine(_game1, ShaderPackService.GameReShadeShaders)));
    }

    // ── #17a: Picker vs CLI parity (staging root, missing timestamp, texture-first, missing later file) ──

    [Fact]
    public async Task PickerAndCli_Agree_WhenTimestampMissing_ShaderFirst_TextureFirst_And_LaterFileMissing()
    {
        // Shader-first pack with NO cache timestamp
        CreatePackArchiveAndSeedStaging(_packId, new[]
        {
            ("Shaders/First.fx", "// First"),
            ("Shaders/Second.fx", "// Second"),
        }, writeTimestamp: false);

        // Texture-first pack with NO cache timestamp
        CreatePackArchiveAndSeedStaging(_pack2Id, new[]
        {
            ("Textures/FirstTex.png", "PNG-1"),
            ("Shaders/LaterFx.fx", "// Later"),
        }, writeTimestamp: false);

        var pickerStates = await _svc.GetAllPackCacheStatesAsync();
        Assert.True(_svc.IsPackCached(_packId));
        Assert.True(pickerStates[_packId].IsCached);
        Assert.True(_svc.IsPackCached(_pack2Id));
        Assert.True(pickerStates[_pack2Id].IsCached);

        // Remove a LATER file from each pack (first file still exists, and write a matching timestamp too)
        var zip1 = Path.Combine(DownloadPaths.Shaders, $"shaders_{_packId}.zip");
        var zip2 = Path.Combine(DownloadPaths.Shaders, $"shaders_{_pack2Id}.zip");
        SettingsFile.Update(d =>
        {
            d[$"ShaderPack_{_packId}_CacheTimestamp"] = File.GetLastWriteTimeUtc(zip1).Ticks.ToString();
            d[$"ShaderPack_{_pack2Id}_CacheTimestamp"] = File.GetLastWriteTimeUtc(zip2).Ticks.ToString();
        }, "Test.SetMatchingTimestamps");

        File.Delete(Path.Combine(ShaderPackService.ShadersDir, _packId, "Second.fx"));
        File.Delete(Path.Combine(ShaderPackService.ShadersDir, _pack2Id, "LaterFx.fx"));

        var afterMissing = await _svc.GetAllPackCacheStatesAsync();
        Assert.False(_svc.IsPackCached(_packId));
        Assert.False(afterMissing[_packId].IsCached);
        Assert.False(_svc.IsPackCached(_pack2Id));
        Assert.False(afterMissing[_pack2Id].IsCached);
    }

    [Fact]
    public void BusyPackLock_DefersPruningAndPreservesWorkingFiles()
    {
        CreatePackArchiveAndSeedStaging(_packId, new[]
        {
            ("Shaders/EffectA.fx", "// Effect A"),
        });
        _svc.SyncGameFolder(_game1, new[] { _packId });
        var deployed = Path.Combine(_game1, ShaderPackService.GameReShadeShaders, "Shaders", _packId, "EffectA.fx");
        Assert.True(File.Exists(deployed));

        // Hold the pack lock (simulating a concurrent download/extraction) while metadata is cleared
        var packLock = ShaderPackService.GetPackLock(_packId);
        Assert.True(packLock.Wait(0));
        try
        {
            Assert.True(_svc.IsPackBusy(_packId));
            SettingsFile.Update(d => d.Remove($"ShaderPack_{_packId}_Files"), "Test.BusyMissingMeta");
            _svc.SyncGameFolder(_game1, new[] { _packId });
            Assert.True(File.Exists(deployed));
        }
        finally
        {
            packLock.Release();
        }
    }

    // ── Astra follow-up cases for #1 ──────────────────────────────────────────

    [Fact]
    public void BusyPack_WithValidMetadata_DoesNotCopyPartialStagedFile_ThenAppliesFinishedUpdate()
    {
        CreatePackArchiveAndSeedStaging(_packId, new[]
        {
            ("Shaders/EffectA.fx", "good A"),
            ("Shaders/EffectB.fx", "good B"),
        });
        _svc.SyncGameFolder(_game1, new[] { _packId });

        var g1A = Path.Combine(_game1, ShaderPackService.GameReShadeShaders, "Shaders", _packId, "EffectA.fx");
        var g1B = Path.Combine(_game1, ShaderPackService.GameReShadeShaders, "Shaders", _packId, "EffectB.fx");
        var stagedA = Path.Combine(ShaderPackService.ShadersDir, _packId, "EffectA.fx");
        Assert.Equal("good A", File.ReadAllText(g1A));
        Assert.Equal("good B", File.ReadAllText(g1B));

        // Hold pack lock with previous metadata intact and overwrite staged A with partial mid-write data
        var packLock = ShaderPackService.GetPackLock(_packId);
        Assert.True(packLock.Wait(0));
        try
        {
            File.WriteAllText(stagedA, "partial");
            _svc.SyncGameFolder(_game1, new[] { _packId });

            Assert.Equal("good A", File.ReadAllText(g1A));
            Assert.Equal("good B", File.ReadAllText(g1B));
        }
        finally
        {
            packLock.Release();
        }

        // Finish writing the update and sync again: finished update must now apply
        File.WriteAllText(stagedA, "finished A v2");
        _svc.SyncGameFolder(_game1, new[] { _packId });
        Assert.Equal("finished A v2", File.ReadAllText(g1A));
        Assert.Equal("good B", File.ReadAllText(g1B));
    }

    [Fact]
    public void IncompleteRepairArchive_IsRejected_AndPreservesMissingEffectAcrossRepeatedSyncs()
    {
        var zipPath = CreatePackArchiveAndSeedStaging(_packId, new[]
        {
            ("Shaders/EffectA.fx", "good A"),
            ("Shaders/EffectB.fx", "good B"),
        });
        _svc.SyncGameFolder(_game1, new[] { _packId });

        var g1A = Path.Combine(_game1, ShaderPackService.GameReShadeShaders, "Shaders", _packId, "EffectA.fx");
        var g1B = Path.Combine(_game1, ShaderPackService.GameReShadeShaders, "Shaders", _packId, "EffectB.fx");
        var stagedB = Path.Combine(ShaderPackService.ShadersDir, _packId, "EffectB.fx");
        Assert.Equal("good A", File.ReadAllText(g1A));
        Assert.Equal("good B", File.ReadAllText(g1B));

        // Replace cached ZIP with an incomplete archive missing EffectB.fx and delete staged EffectB.fx,
        // while keeping both recorded paths in metadata.
        File.Delete(zipPath);
        using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            var e = zip.CreateEntry("Shaders/EffectA.fx");
            using var sw = new StreamWriter(e.Open());
            sw.Write("good A");
        }
        File.Delete(stagedB);

        // Sync twice: incomplete archive must be rejected and must NOT shrink FileListKey or delete EffectB on pass 2
        _svc.SyncGameFolder(_game1, new[] { _packId });
        Assert.Equal("good A", File.ReadAllText(g1A));
        Assert.Equal("good B", File.ReadAllText(g1B));

        _svc.SyncGameFolder(_game1, new[] { _packId });
        Assert.Equal("good A", File.ReadAllText(g1A));
        Assert.Equal("good B", File.ReadAllText(g1B));
    }

    [Fact]
    public void MixedPathSeparators_And_MixedValidWithUnrecognisedEntries_PreserveWorkingFiles()
    {
        var zipPath = CreatePackArchiveAndSeedStaging(_packId, new[]
        {
            ("Shaders/EffectA.fx", "good A"),
            ("Shaders/EffectB.fx", "good B"),
        });
        _svc.SyncGameFolder(_game1, new[] { _packId });

        var g1A = Path.Combine(_game1, ShaderPackService.GameReShadeShaders, "Shaders", _packId, "EffectA.fx");
        var g1B = Path.Combine(_game1, ShaderPackService.GameReShadeShaders, "Shaders", _packId, "EffectB.fx");

        // 1. Mixed separators: A with backslashes, B with forward slashes
        var mixedJson = JsonSerializer.Serialize(new[]
        {
            $@"Shaders\{_packId}\EffectA.fx",
            $"Shaders/{_packId}/EffectB.fx",
        });
        SettingsFile.Update(d => d[$"ShaderPack_{_packId}_Files"] = mixedJson, "Test.MixedSeparators");

        Assert.True(_svc.IsPackCached(_packId));
        _svc.SyncGameFolder(_game1, new[] { _packId });
        Assert.Equal("good A", File.ReadAllText(g1A));
        Assert.Equal("good B", File.ReadAllText(g1B));

        // 2. Mixed valid + unrecognised entry (with no archive to repair from): defers pruning and keeps extra deployed file
        File.Delete(zipPath);
        var extraDeployed = Path.Combine(_game1, ShaderPackService.GameReShadeShaders, "Shaders", _packId, "ExtraDeployed.fx");
        File.WriteAllText(extraDeployed, "existing extra");
        var unrecJson = JsonSerializer.Serialize(new[]
        {
            $@"Shaders\{_packId}\EffectA.fx",
            "UnknownRoot/Mystery.fx",
        });
        SettingsFile.Update(d => d[$"ShaderPack_{_packId}_Files"] = unrecJson, "Test.MixedUnrecognised");

        _svc.SyncGameFolder(_game1, new[] { _packId });
        Assert.Equal("good A", File.ReadAllText(g1A));
        Assert.Equal("good B", File.ReadAllText(g1B));
        Assert.Equal("existing extra", File.ReadAllText(extraDeployed));
    }

    [Fact]
    public void SelectedIdAbsentFromCatalogue_DefersPruning_WhileDeliberateDeselectionAndOffStillRemove()
    {
        CreatePackArchiveAndSeedStaging(_packId, new[]
        {
            ("Shaders/EffectA.fx", "good A"),
            ("Shaders/EffectB.fx", "good B"),
        });
        CreatePackArchiveAndSeedStaging(_pack2Id, new[]
        {
            ("Shaders/Other.fx", "good other"),
        });
        _svc.SyncGameFolder(_game1, new[] { _packId, _pack2Id });

        var g1A = Path.Combine(_game1, ShaderPackService.GameReShadeShaders, "Shaders", _packId, "EffectA.fx");
        var g1B = Path.Combine(_game1, ShaderPackService.GameReShadeShaders, "Shaders", _packId, "EffectB.fx");
        var g1Other = Path.Combine(_game1, ShaderPackService.GameReShadeShaders, "Shaders", _pack2Id, "Other.fx");
        Assert.Equal("good A", File.ReadAllText(g1A));
        Assert.Equal("good B", File.ReadAllText(g1B));
        Assert.Equal("good other", File.ReadAllText(g1Other));

        // Simulate missing manifest pack: a service instance whose catalogue has _pack2Id but NOT _packId
        var svcMissingPack = new ShaderPackService(new HttpClient(), TestEnvironment.NewReleaseClient());
        svcMissingPack.ApplyManifestOverrides(new RemoteManifest
        {
            ShaderPacks = new Dictionary<string, ManifestShaderPack>(StringComparer.OrdinalIgnoreCase)
            {
                [_pack2Id] = new ManifestShaderPack
                {
                    DisplayName = "Phase1 Other Pack",
                    Category = "Recommended",
                    Kind = "DirectUrl",
                    Url = "https://example.invalid/phase1-other.zip",
                },
            },
        });

        // Keep _packId selected while absent from catalogue: A and B must survive
        svcMissingPack.SyncGameFolder(_game1, new[] { _packId, _pack2Id });
        Assert.Equal("good A", File.ReadAllText(g1A));
        Assert.Equal("good B", File.ReadAllText(g1B));
        Assert.Equal("good other", File.ReadAllText(g1Other));

        // Deliberate deselection (select only known _pack2Id): A and B are now removed while Other stays
        svcMissingPack.SyncGameFolder(_game1, new[] { _pack2Id });
        Assert.False(File.Exists(g1A));
        Assert.False(File.Exists(g1B));
        Assert.Equal("good other", File.ReadAllText(g1Other));

        // Explicit Off removes managed folder
        svcMissingPack.SyncGameFolder(_game1, selectedPackIds: null);
        Assert.False(Directory.Exists(Path.Combine(_game1, ShaderPackService.GameReShadeShaders)));
    }

    // ── Astra second-review cases for #1 ──────────────────────────────────────

    [Theory]
    [InlineData(false)] // absent FileListKey
    [InlineData(true)]  // unreadable/malformed FileListKey
    public async Task MissingOrUnreadableInventory_PlusIncompleteArchive_PreservesB_AcrossSyncsAndRestart_UntilVerifiedRelease(bool malformedInsteadOfAbsent)
    {
        var zipPath = CreatePackArchiveAndSeedStaging(_packId, new[]
        {
            ("Shaders/EffectA.fx", "good A"),
            ("Shaders/EffectB.fx", "good B"),
        });
        _svc.SyncGameFolder(_game1, new[] { _packId });

        var g1A = Path.Combine(_game1, ShaderPackService.GameReShadeShaders, "Shaders", _packId, "EffectA.fx");
        var g1B = Path.Combine(_game1, ShaderPackService.GameReShadeShaders, "Shaders", _packId, "EffectB.fx");
        var stagedB = Path.Combine(ShaderPackService.ShadersDir, _packId, "EffectB.fx");
        Assert.Equal("good A", File.ReadAllText(g1A));
        Assert.Equal("good B", File.ReadAllText(g1B));

        // Replace cached ZIP with an A-only incomplete archive, delete staged B, and clear/corrupt FileListKey
        File.Delete(zipPath);
        using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            var e = zip.CreateEntry("Shaders/EffectA.fx");
            using var sw = new StreamWriter(e.Open());
            sw.Write("good A");
        }
        File.Delete(stagedB);
        SettingsFile.Update(d =>
        {
            if (malformedInsteadOfAbsent)
                d[$"ShaderPack_{_packId}_Files"] = "{unreadable";
            else
                d.Remove($"ShaderPack_{_packId}_Files");
        }, "Test.MissingOrMalformedInventory");

        // Sync twice on the same instance: B must survive both syncs
        _svc.SyncGameFolder(_game1, new[] { _packId });
        Assert.Equal("good A", File.ReadAllText(g1A));
        Assert.Equal("good B", File.ReadAllText(g1B));

        _svc.SyncGameFolder(_game1, new[] { _packId });
        Assert.Equal("good A", File.ReadAllText(g1A));
        Assert.Equal("good B", File.ReadAllText(g1B));

        // Simulate app restart with a brand-new ShaderPackService instance: B must STILL survive
        var restartedSvc = new ShaderPackService(new HttpClient(), TestEnvironment.NewReleaseClient());
        restartedSvc.ApplyManifestOverrides(new RemoteManifest
        {
            ShaderPacks = new Dictionary<string, ManifestShaderPack>(StringComparer.OrdinalIgnoreCase)
            {
                [_packId] = new ManifestShaderPack
                {
                    DisplayName = "Phase1 Test Pack",
                    Category = "Recommended",
                    Kind = "DirectUrl",
                    Url = "https://example.invalid/phase1.zip",
                },
            },
        });
        restartedSvc.SyncGameFolder(_game1, new[] { _packId });
        Assert.Equal("good A", File.ReadAllText(g1A));
        Assert.Equal("good B", File.ReadAllText(g1B));

        // Confirmed new release (clears UnverifiedRepairKey): may now deliberately retire B
        await restartedSvc.SaveExtractedFilesAndVersionAsync(_packId, new List<string> { Path.Combine("Shaders", _packId, "EffectA.fx") }, "v2.0");
        restartedSvc.SyncGameFolder(_game1, new[] { _packId });
        Assert.Equal("good A", File.ReadAllText(g1A));
        Assert.False(File.Exists(g1B));
    }

    [Fact]
    public void SharedFrameworkHeaders_DuringOtherPackExtraction_PreserveGoodCopies_ThenApplyFinishedHeaders()
    {
        CreatePackArchiveAndSeedStaging(_packId, new[]
        {
            ("Shaders/EffectA.fx", "good A"),
            ("Shaders/EffectB.fx", "good B"),
        });

        Directory.CreateDirectory(ShaderPackService.ShadersDir);
        var rootFxh = Path.Combine(ShaderPackService.ShadersDir, "ReShade.fxh");
        var rootUiFxh = Path.Combine(ShaderPackService.ShadersDir, "ReShadeUI.fxh");
        bool hadFxh = File.Exists(rootFxh);
        bool hadUiFxh = File.Exists(rootUiFxh);
        string? prevFxh = hadFxh ? File.ReadAllText(rootFxh) : null;
        string? prevUiFxh = hadUiFxh ? File.ReadAllText(rootUiFxh) : null;

        try
        {
            File.WriteAllText(rootFxh, "good ReShade.fxh");
            File.WriteAllText(rootUiFxh, "good ReShadeUI.fxh");

            _svc.SyncGameFolder(_game1, new[] { _packId });
            var g1Fxh = Path.Combine(_game1, ShaderPackService.GameReShadeShaders, "Shaders", "ReShade.fxh");
            var g1UiFxh = Path.Combine(_game1, ShaderPackService.GameReShadeShaders, "Shaders", "ReShadeUI.fxh");
            Assert.Equal("good ReShade.fxh", File.ReadAllText(g1Fxh));
            Assert.Equal("good ReShadeUI.fxh", File.ReadAllText(g1UiFxh));

            // Hold CrosireMaster's pack lock, simulate in-progress root headers containing "partial",
            // then sync a DIFFERENT selected pack (_packId). Both game headers must keep their good contents.
            var crosireLock = ShaderPackService.GetPackLock("CrosireMaster");
            Assert.True(crosireLock.Wait(0));
            try
            {
                File.WriteAllText(rootFxh, "partial");
                File.WriteAllText(rootUiFxh, "partial");

                _svc.SyncGameFolder(_game1, new[] { _packId });
                Assert.Equal("good ReShade.fxh", File.ReadAllText(g1Fxh));
                Assert.Equal("good ReShadeUI.fxh", File.ReadAllText(g1UiFxh));
            }
            finally
            {
                crosireLock.Release();
            }

            // Extraction complete: next sync deploys the finished headers
            File.WriteAllText(rootFxh, "finished ReShade.fxh v2");
            File.WriteAllText(rootUiFxh, "finished ReShadeUI.fxh v2");

            _svc.SyncGameFolder(_game1, new[] { _packId });
            Assert.Equal("finished ReShade.fxh v2", File.ReadAllText(g1Fxh));
            Assert.Equal("finished ReShadeUI.fxh v2", File.ReadAllText(g1UiFxh));
        }
        finally
        {
            if (hadFxh && prevFxh != null) File.WriteAllText(rootFxh, prevFxh);
            else if (!hadFxh && File.Exists(rootFxh)) File.Delete(rootFxh);

            if (hadUiFxh && prevUiFxh != null) File.WriteAllText(rootUiFxh, prevUiFxh);
            else if (!hadUiFxh && File.Exists(rootUiFxh)) File.Delete(rootUiFxh);
        }
    }

    // ── Astra third-review cases for #1 ───────────────────────────────────────

    private sealed class StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(respond(request));
    }

    private static byte[] BuildZipBytes(params (string EntryPath, string Content)[] entries)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (entryPath, content) in entries)
            {
                var e = zip.CreateEntry(entryPath);
                using var sw = new StreamWriter(e.Open());
                sw.Write(content);
            }
        }
        return ms.ToArray();
    }

    private ShaderPackService CreateServiceWithHttp(HttpMessageHandler handler, params string[] packIds)
    {
        var http = new HttpClient(handler);
        var svc = new ShaderPackService(http, TestEnvironment.NewReleaseClient());
        var overrides = new Dictionary<string, ManifestShaderPack>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in packIds)
        {
            overrides[id] = new ManifestShaderPack
            {
                DisplayName = "Phase1 HTTP Pack " + id,
                Category = "Recommended",
                Kind = "DirectUrl",
                Url = $"https://example.invalid/{id}.zip",
            };
        }
        svc.ApplyManifestOverrides(new RemoteManifest { ShaderPacks = overrides });
        return svc;
    }

    [Theory]
    [InlineData(false)] // absent FileListKey
    [InlineData(true)]  // malformed FileListKey
    public async Task AsyncEnsurePacks_LocalRepair_PreservesUnverifiedMarker_AcrossSecondRepairAndRestart_UntilNewRelease(bool malformedInsteadOfAbsent)
    {
        var zipPath = CreatePackArchiveAndSeedStaging(_packId, new[]
        {
            ("Shaders/EffectA.fx", "good A"),
            ("Shaders/EffectB.fx", "good B"),
        });

        string currentEtag = "\"v1\"";
        byte[] v2ZipBytes = BuildZipBytes(("Shaders/EffectA.fx", "v2 A"));
        int getCount = 0;

        HttpMessageHandler MakeHandler() => new StubHttpHandler(req =>
        {
            if (req.RequestUri == null || !req.RequestUri.AbsoluteUri.Contains(_packId, StringComparison.OrdinalIgnoreCase))
                return new HttpResponseMessage(System.Net.HttpStatusCode.NotFound);
            if (req.Method == HttpMethod.Head)
            {
                var resp = new HttpResponseMessage(System.Net.HttpStatusCode.OK);
                resp.Headers.ETag = new System.Net.Http.Headers.EntityTagHeaderValue(currentEtag);
                return resp;
            }
            getCount++;
            var dl = new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(v2ZipBytes),
            };
            dl.Headers.ETag = new System.Net.Http.Headers.EntityTagHeaderValue(currentEtag);
            return dl;
        });

        var svc1 = CreateServiceWithHttp(MakeHandler(), _packId);
        svc1.SyncGameFolder(_game1, new[] { _packId });

        var g1A = Path.Combine(_game1, ShaderPackService.GameReShadeShaders, "Shaders", _packId, "EffectA.fx");
        var g1B = Path.Combine(_game1, ShaderPackService.GameReShadeShaders, "Shaders", _packId, "EffectB.fx");
        var stagedA = Path.Combine(ShaderPackService.ShadersDir, _packId, "EffectA.fx");
        var stagedB = Path.Combine(ShaderPackService.ShadersDir, _packId, "EffectB.fx");
        Assert.Equal("good A", File.ReadAllText(g1A));
        Assert.Equal("good B", File.ReadAllText(g1B));

        // Store v1 version token matching HEAD ETag, replace cached ZIP with A-only archive,
        // remove staged B, and clear/corrupt FileListKey.
        File.WriteAllBytes(zipPath, BuildZipBytes(("Shaders/EffectA.fx", "good A")));
        File.Delete(stagedB);
        SettingsFile.Update(d =>
        {
            d[$"ShaderPack_{_packId}_Version"] = currentEtag;
            if (malformedInsteadOfAbsent)
                d[$"ShaderPack_{_packId}_Files"] = "{malformed";
            else
                d.Remove($"ShaderPack_{_packId}_Files");
        }, "Test.AsyncLocalRepairSeed");

        // Pass 1: EnsurePacksAsync (local repair on matching v1 ETag) -> SyncGameFolder
        await svc1.EnsurePacksAsync(new[] { _packId });
        Assert.Equal(0, getCount); // repaired locally without network GET
        svc1.SyncGameFolder(_game1, new[] { _packId });
        Assert.Equal("good A", File.ReadAllText(g1A));
        Assert.Equal("good B", File.ReadAllText(g1B));

        // Pass 2: Second local repair (delete staged A, fresh service instance so cooldown doesn't skip)
        File.Delete(stagedA);
        var svc2 = CreateServiceWithHttp(MakeHandler(), _packId);
        await svc2.EnsurePacksAsync(new[] { _packId });
        Assert.Equal(0, getCount);
        svc2.SyncGameFolder(_game1, new[] { _packId });
        Assert.Equal("good A", File.ReadAllText(g1A));
        Assert.Equal("good B", File.ReadAllText(g1B));

        // Pass 3: Service recreation (restart) with intact A-only list still preserves B
        var svc3 = CreateServiceWithHttp(MakeHandler(), _packId);
        svc3.SyncGameFolder(_game1, new[] { _packId });
        Assert.Equal("good A", File.ReadAllText(g1A));
        Assert.Equal("good B", File.ReadAllText(g1B));

        // Pass 4: Genuinely new release (v2 ETag -> real GET download) clears marker and deliberately retires B
        currentEtag = "\"v2\"";
        ShaderPackService.ClearDirectVersionMemo($"https://example.invalid/{_packId}.zip");
        var svc4 = CreateServiceWithHttp(MakeHandler(), _packId);
        await svc4.EnsurePacksAsync(new[] { _packId });
        Assert.Equal(1, getCount);
        svc4.SyncGameFolder(_game1, new[] { _packId });
        Assert.Equal("v2 A", File.ReadAllText(g1A));
        Assert.False(File.Exists(g1B));
    }

    [Fact]
    public void FreshInstall_DuringUnrelatedPackLock_ReceivesCompleteHeaders_WhileHeaderWriterLockProtectsHeaders()
    {
        CreatePackArchiveAndSeedStaging(_packId, new[]
        {
            ("Shaders/EffectA.fx", "good A"),
        });
        CreatePackArchiveAndSeedStaging(_pack2Id, new[]
        {
            ("Shaders/Unrelated.fx", "unrelated"),
        });

        Directory.CreateDirectory(ShaderPackService.ShadersDir);
        var rootFxh = Path.Combine(ShaderPackService.ShadersDir, "ReShade.fxh");
        var rootUiFxh = Path.Combine(ShaderPackService.ShadersDir, "ReShadeUI.fxh");
        bool hadFxh = File.Exists(rootFxh);
        bool hadUiFxh = File.Exists(rootUiFxh);
        string? prevFxh = hadFxh ? File.ReadAllText(rootFxh) : null;
        string? prevUiFxh = hadUiFxh ? File.ReadAllText(rootUiFxh) : null;

        try
        {
            File.WriteAllText(rootFxh, "complete ReShade.fxh");
            File.WriteAllText(rootUiFxh, "complete ReShadeUI.fxh");

            // 1. Hold lock for an UNRELATED pack (_pack2Id) and sync ready _packId into empty _game2:
            //    _game2 must immediately receive EffectA.fx AND both complete framework headers.
            var unrelatedLock = ShaderPackService.GetPackLock(_pack2Id);
            Assert.True(unrelatedLock.Wait(0));
            try
            {
                _svc.SyncGameFolder(_game2, new[] { _packId });
                Assert.Equal("good A", File.ReadAllText(Path.Combine(_game2, ShaderPackService.GameReShadeShaders, "Shaders", _packId, "EffectA.fx")));
                Assert.Equal("complete ReShade.fxh", File.ReadAllText(Path.Combine(_game2, ShaderPackService.GameReShadeShaders, "Shaders", "ReShade.fxh")));
                Assert.Equal("complete ReShadeUI.fxh", File.ReadAllText(Path.Combine(_game2, ShaderPackService.GameReShadeShaders, "Shaders", "ReShadeUI.fxh")));
            }
            finally
            {
                unrelatedLock.Release();
            }

            // 2. Hold lock for an ACTUAL header writer (CrosireMaster) with partial root headers,
            //    sync into a fresh empty _game3: must NOT copy partial headers; then after release,
            //    next sync deploys the finished headers.
            var game3 = Path.Combine(_root, "Game3");
            Directory.CreateDirectory(game3);
            var g3Fxh = Path.Combine(game3, ShaderPackService.GameReShadeShaders, "Shaders", "ReShade.fxh");
            var g3UiFxh = Path.Combine(game3, ShaderPackService.GameReShadeShaders, "Shaders", "ReShadeUI.fxh");

            var crosireLock = ShaderPackService.GetPackLock("CrosireMaster");
            Assert.True(crosireLock.Wait(0));
            try
            {
                File.WriteAllText(rootFxh, "partial");
                File.WriteAllText(rootUiFxh, "partial");
                _svc.SyncGameFolder(game3, new[] { _packId });
                Assert.False(File.Exists(g3Fxh));
                Assert.False(File.Exists(g3UiFxh));
            }
            finally
            {
                crosireLock.Release();
            }

            File.WriteAllText(rootFxh, "finished ReShade.fxh");
            File.WriteAllText(rootUiFxh, "finished ReShadeUI.fxh");
            _svc.SyncGameFolder(game3, new[] { _packId });
            Assert.Equal("finished ReShade.fxh", File.ReadAllText(g3Fxh));
            Assert.Equal("finished ReShadeUI.fxh", File.ReadAllText(g3UiFxh));
        }
        finally
        {
            if (hadFxh && prevFxh != null) File.WriteAllText(rootFxh, prevFxh);
            else if (!hadFxh && File.Exists(rootFxh)) File.Delete(rootFxh);

            if (hadUiFxh && prevUiFxh != null) File.WriteAllText(rootUiFxh, prevUiFxh);
            else if (!hadUiFxh && File.Exists(rootUiFxh)) File.Delete(rootUiFxh);
        }
    }

    // ── Opus 5.6 & Astra fourth-review follow-up cases for #1 ─────────────────

    private sealed class AsyncStubHttpHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => respond(request, cancellationToken);
    }

    [Fact]
    public async Task OnDemandInstall_WaitsForInFlightVersionCheck_AndDeploysEverythingOnFirstSync()
    {
        CreatePackArchiveAndSeedStaging(_packId, new[]
        {
            ("Shaders/EffectA.fx", "good A"),
            ("Shaders/EffectB.fx", "good B"),
        });

        Directory.CreateDirectory(ShaderPackService.ShadersDir);
        var rootFxh = Path.Combine(ShaderPackService.ShadersDir, "ReShade.fxh");
        var rootUiFxh = Path.Combine(ShaderPackService.ShadersDir, "ReShadeUI.fxh");
        bool hadFxh = File.Exists(rootFxh);
        bool hadUiFxh = File.Exists(rootUiFxh);
        string? prevFxh = hadFxh ? File.ReadAllText(rootFxh) : null;
        string? prevUiFxh = hadUiFxh ? File.ReadAllText(rootUiFxh) : null;

        try
        {
            File.WriteAllText(rootFxh, "good ReShade.fxh");
            File.WriteAllText(rootUiFxh, "good ReShadeUI.fxh");

            string etag = "\"v1\"";
            SettingsFile.Update(d => d[$"ShaderPack_{_packId}_Version"] = etag, "Test.HoldVersionCheck");

            var headStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseHead = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            int headCalls = 0;

            var handler = new AsyncStubHttpHandler(async (req, ct) =>
            {
                if (req.RequestUri == null || !req.RequestUri.AbsoluteUri.Contains(_packId, StringComparison.OrdinalIgnoreCase))
                    return new HttpResponseMessage(System.Net.HttpStatusCode.NotFound);

                if (req.Method == HttpMethod.Head && Interlocked.Increment(ref headCalls) == 1)
                {
                    headStarted.TrySetResult();
                    await releaseHead.Task.WaitAsync(ct);
                }

                var resp = new HttpResponseMessage(System.Net.HttpStatusCode.OK);
                resp.Headers.ETag = new System.Net.Http.Headers.EntityTagHeaderValue(etag);
                return resp;
            });

            var bgSvc = CreateServiceWithHttp(handler, _packId);
            var installSvc = CreateServiceWithHttp(handler, _packId);

            // Start an in-flight version check (simulating Refresh's background pass holding _packId's lock)
            var bgTask = bgSvc.EnsurePacksAsync(new[] { _packId });
            await headStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(installSvc.IsPackBusy(_packId));

            // Start the on-demand install flow into a genuinely empty _game1 while the lock is held
            var installTask = Task.Run(async () =>
            {
                await installSvc.EnsurePacksAsync(new[] { _packId });
                installSvc.SyncGameFolder(_game1, new[] { _packId });
            });

            // Must NOT report completion while the pack lock is still held
            await Task.Delay(150);
            Assert.False(installTask.IsCompleted);

            // Release the held version check and await first completion (NO second sync!)
            releaseHead.TrySetResult();
            await Task.WhenAll(bgTask, installTask).WaitAsync(TimeSpan.FromSeconds(10));

            Assert.Equal("good A", File.ReadAllText(Path.Combine(_game1, ShaderPackService.GameReShadeShaders, "Shaders", _packId, "EffectA.fx")));
            Assert.Equal("good B", File.ReadAllText(Path.Combine(_game1, ShaderPackService.GameReShadeShaders, "Shaders", _packId, "EffectB.fx")));
            Assert.Equal("good ReShade.fxh", File.ReadAllText(Path.Combine(_game1, ShaderPackService.GameReShadeShaders, "Shaders", "ReShade.fxh")));
            Assert.Equal("good ReShadeUI.fxh", File.ReadAllText(Path.Combine(_game1, ShaderPackService.GameReShadeShaders, "Shaders", "ReShadeUI.fxh")));
        }
        finally
        {
            if (hadFxh && prevFxh != null) File.WriteAllText(rootFxh, prevFxh);
            else if (!hadFxh && File.Exists(rootFxh)) File.Delete(rootFxh);

            if (hadUiFxh && prevUiFxh != null) File.WriteAllText(rootUiFxh, prevUiFxh);
            else if (!hadUiFxh && File.Exists(rootUiFxh)) File.Delete(rootUiFxh);
        }
    }

    [Fact]
    public async Task OnDemandInstall_UnblocksCleanly_WhenInFlightPackCheckFails()
    {
        CreatePackArchiveAndSeedStaging(_packId, new[]
        {
            ("Shaders/EffectA.fx", "good A"),
        });

        var headStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var failHead = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int headCalls = 0;

        var handler = new AsyncStubHttpHandler(async (req, ct) =>
        {
            if (req.RequestUri == null || !req.RequestUri.AbsoluteUri.Contains(_packId, StringComparison.OrdinalIgnoreCase))
                return new HttpResponseMessage(System.Net.HttpStatusCode.NotFound);

            if (Interlocked.Increment(ref headCalls) == 1)
            {
                headStarted.TrySetResult();
                await failHead.Task.WaitAsync(ct);
                throw new HttpRequestException("Simulated network failure");
            }
            return new HttpResponseMessage(System.Net.HttpStatusCode.ServiceUnavailable);
        });

        var bgSvc = CreateServiceWithHttp(handler, _packId);
        var installSvc = CreateServiceWithHttp(handler, _packId);

        var bgTask = bgSvc.EnsurePacksAsync(new[] { _packId });
        await headStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        var installTask = Task.Run(async () =>
        {
            await installSvc.EnsurePacksAsync(new[] { _packId });
            installSvc.SyncGameFolder(_game1, new[] { _packId });
        });

        // Trigger failure in the first holder: waiting installer must unblock cleanly without hanging
        failHead.TrySetResult();
        await Task.WhenAll(bgTask, installTask).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.False(installSvc.IsPackBusy(_packId));
        Assert.Equal("good A", File.ReadAllText(Path.Combine(_game1, ShaderPackService.GameReShadeShaders, "Shaders", _packId, "EffectA.fx")));
    }

    [Fact]
    public void LostRootFrameworkHeader_WithWarmCrosireMasterSubfolder_IsRestoredOnFreshEmptyInstall()
    {
        CreatePackArchiveAndSeedStaging(_packId, new[]
        {
            ("Shaders/EffectA.fx", "good A"),
            ("Shaders/EffectB.fx", "good B"),
        });

        var crosireDir = Path.Combine(ShaderPackService.ShadersDir, "CrosireMaster");
        Directory.CreateDirectory(crosireDir);
        var crosireFxh = Path.Combine(crosireDir, "ReShade.fxh");
        var crosireUiFxh = Path.Combine(crosireDir, "ReShadeUI.fxh");
        var rootFxh = Path.Combine(ShaderPackService.ShadersDir, "ReShade.fxh");
        var rootUiFxh = Path.Combine(ShaderPackService.ShadersDir, "ReShadeUI.fxh");

        bool hadCrosireFxh = File.Exists(crosireFxh), hadCrosireUiFxh = File.Exists(crosireUiFxh);
        bool hadRootFxh = File.Exists(rootFxh), hadRootUiFxh = File.Exists(rootUiFxh);
        string? prevCrosireFxh = hadCrosireFxh ? File.ReadAllText(crosireFxh) : null;
        string? prevCrosireUiFxh = hadCrosireUiFxh ? File.ReadAllText(crosireUiFxh) : null;
        string? prevRootFxh = hadRootFxh ? File.ReadAllText(rootFxh) : null;
        string? prevRootUiFxh = hadRootUiFxh ? File.ReadAllText(rootUiFxh) : null;

        try
        {
            File.WriteAllText(crosireFxh, "crosire ReShade.fxh");
            File.WriteAllText(crosireUiFxh, "crosire ReShadeUI.fxh");
            // Delete ONLY the shared root ReShade.fxh while keeping ReShadeUI.fxh and CrosireMaster copies intact
            if (File.Exists(rootFxh)) File.Delete(rootFxh);
            File.WriteAllText(rootUiFxh, "crosire ReShadeUI.fxh");

            // Fresh install into genuinely empty _game2 (warm cache, single sync, no second sync)
            _svc.SyncGameFolder(_game2, new[] { _packId });

            Assert.True(File.Exists(rootFxh));
            Assert.Equal("crosire ReShade.fxh", File.ReadAllText(rootFxh));
            Assert.Equal("good A", File.ReadAllText(Path.Combine(_game2, ShaderPackService.GameReShadeShaders, "Shaders", _packId, "EffectA.fx")));
            Assert.Equal("good B", File.ReadAllText(Path.Combine(_game2, ShaderPackService.GameReShadeShaders, "Shaders", _packId, "EffectB.fx")));
            Assert.Equal("crosire ReShade.fxh", File.ReadAllText(Path.Combine(_game2, ShaderPackService.GameReShadeShaders, "Shaders", "ReShade.fxh")));
            Assert.Equal("crosire ReShadeUI.fxh", File.ReadAllText(Path.Combine(_game2, ShaderPackService.GameReShadeShaders, "Shaders", "ReShadeUI.fxh")));
        }
        finally
        {
            if (hadCrosireFxh && prevCrosireFxh != null) File.WriteAllText(crosireFxh, prevCrosireFxh);
            else if (!hadCrosireFxh && File.Exists(crosireFxh)) File.Delete(crosireFxh);

            if (hadCrosireUiFxh && prevCrosireUiFxh != null) File.WriteAllText(crosireUiFxh, prevCrosireUiFxh);
            else if (!hadCrosireUiFxh && File.Exists(crosireUiFxh)) File.Delete(crosireUiFxh);

            if (hadRootFxh && prevRootFxh != null) File.WriteAllText(rootFxh, prevRootFxh);
            else if (!hadRootFxh && File.Exists(rootFxh)) File.Delete(rootFxh);

            if (hadRootUiFxh && prevRootUiFxh != null) File.WriteAllText(rootUiFxh, prevRootUiFxh);
            else if (!hadRootUiFxh && File.Exists(rootUiFxh)) File.Delete(rootUiFxh);
        }
    }

    [Fact]
    public async Task PostWaitLock_SelectedPack_WaitsRetriesAndCompletesWithoutSecondSync()
    {
        CreatePackArchiveAndSeedStaging(_packId, new[]
        {
            ("Shaders/EffectA.fx", "good A"),
            ("Shaders/EffectB.fx", "good B"),
        });

        Directory.CreateDirectory(ShaderPackService.ShadersDir);
        var rootFxh = Path.Combine(ShaderPackService.ShadersDir, "ReShade.fxh");
        var rootUiFxh = Path.Combine(ShaderPackService.ShadersDir, "ReShadeUI.fxh");
        bool hadFxh = File.Exists(rootFxh), hadUiFxh = File.Exists(rootUiFxh);
        string? prevFxh = hadFxh ? File.ReadAllText(rootFxh) : null;
        string? prevUiFxh = hadUiFxh ? File.ReadAllText(rootUiFxh) : null;

        var packLock = ShaderPackService.GetPackLock(_packId);
        bool holding = false;
        try
        {
            File.WriteAllText(rootFxh, "good ReShade.fxh");
            File.WriteAllText(rootUiFxh, "good ReShadeUI.fxh");

            var lockAcquiredAfterWait = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            // Acquire the selected pack lock strictly AFTER EnsurePacksAsync completes and right before SyncGameFolder
            var opTask = _svc.SyncGameFolderAndAwaitCoreAsync(
                _game2,
                new[] { _packId },
                fileExclusions: null,
                ensurePacks: true,
                progress: null,
                maxAttempts: 5,
                afterEnsureBeforeSync: async () =>
                {
                    await packLock.WaitAsync();
                    holding = true;
                    lockAcquiredAfterWait.TrySetResult();
                },
                cancellationToken: CancellationToken.None);

            await lockAcquiredAfterWait.Task.WaitAsync(TimeSpan.FromSeconds(5));
            // Must NOT complete while the post-wait lock is still held
            await Task.Delay(120);
            Assert.False(opTask.IsCompleted);

            // Release the lock: the single awaited operation must retry and deploy everything without a caller second sync
            holding = false;
            packLock.Release();

            var result = await opTask.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.True(result.Completed);
            Assert.Equal(2, result.Attempts);
            Assert.Equal("good A", File.ReadAllText(Path.Combine(_game2, ShaderPackService.GameReShadeShaders, "Shaders", _packId, "EffectA.fx")));
            Assert.Equal("good B", File.ReadAllText(Path.Combine(_game2, ShaderPackService.GameReShadeShaders, "Shaders", _packId, "EffectB.fx")));
            Assert.Equal("good ReShade.fxh", File.ReadAllText(Path.Combine(_game2, ShaderPackService.GameReShadeShaders, "Shaders", "ReShade.fxh")));
            Assert.Equal("good ReShadeUI.fxh", File.ReadAllText(Path.Combine(_game2, ShaderPackService.GameReShadeShaders, "Shaders", "ReShadeUI.fxh")));
        }
        finally
        {
            if (holding) packLock.Release();
            if (hadFxh && prevFxh != null) File.WriteAllText(rootFxh, prevFxh);
            else if (!hadFxh && File.Exists(rootFxh)) File.Delete(rootFxh);
            if (hadUiFxh && prevUiFxh != null) File.WriteAllText(rootUiFxh, prevUiFxh);
            else if (!hadUiFxh && File.Exists(rootUiFxh)) File.Delete(rootUiFxh);
        }
    }

    [Fact]
    public async Task PostWaitLock_CrosireMaster_WaitsRetriesAndCompletesWithoutSecondSync()
    {
        CreatePackArchiveAndSeedStaging(_packId, new[]
        {
            ("Shaders/EffectA.fx", "good A"),
            ("Shaders/EffectB.fx", "good B"),
        });

        Directory.CreateDirectory(ShaderPackService.ShadersDir);
        var rootFxh = Path.Combine(ShaderPackService.ShadersDir, "ReShade.fxh");
        var rootUiFxh = Path.Combine(ShaderPackService.ShadersDir, "ReShadeUI.fxh");
        bool hadFxh = File.Exists(rootFxh), hadUiFxh = File.Exists(rootUiFxh);
        string? prevFxh = hadFxh ? File.ReadAllText(rootFxh) : null;
        string? prevUiFxh = hadUiFxh ? File.ReadAllText(rootUiFxh) : null;

        var crosireLock = ShaderPackService.GetPackLock("CrosireMaster");
        bool holding = false;
        try
        {
            File.WriteAllText(rootFxh, "good ReShade.fxh");
            File.WriteAllText(rootUiFxh, "good ReShadeUI.fxh");

            var lockAcquiredAfterWait = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            // Acquire CrosireMaster lock strictly AFTER EnsurePacksAsync completes and right before SyncGameFolder
            var opTask = _svc.SyncGameFolderAndAwaitCoreAsync(
                _game2,
                new[] { _packId },
                fileExclusions: null,
                ensurePacks: true,
                progress: null,
                maxAttempts: 5,
                afterEnsureBeforeSync: async () =>
                {
                    await crosireLock.WaitAsync();
                    holding = true;
                    lockAcquiredAfterWait.TrySetResult();
                },
                cancellationToken: CancellationToken.None);

            await lockAcquiredAfterWait.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await Task.Delay(120);
            Assert.False(opTask.IsCompleted);

            // Release CrosireMaster: must retry and deploy both headers + effects on first completion
            holding = false;
            crosireLock.Release();

            var result = await opTask.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.True(result.Completed);
            Assert.Equal(2, result.Attempts);
            Assert.Equal("good A", File.ReadAllText(Path.Combine(_game2, ShaderPackService.GameReShadeShaders, "Shaders", _packId, "EffectA.fx")));
            Assert.Equal("good B", File.ReadAllText(Path.Combine(_game2, ShaderPackService.GameReShadeShaders, "Shaders", _packId, "EffectB.fx")));
            Assert.Equal("good ReShade.fxh", File.ReadAllText(Path.Combine(_game2, ShaderPackService.GameReShadeShaders, "Shaders", "ReShade.fxh")));
            Assert.Equal("good ReShadeUI.fxh", File.ReadAllText(Path.Combine(_game2, ShaderPackService.GameReShadeShaders, "Shaders", "ReShadeUI.fxh")));
        }
        finally
        {
            if (holding) crosireLock.Release();
            if (hadFxh && prevFxh != null) File.WriteAllText(rootFxh, prevFxh);
            else if (!hadFxh && File.Exists(rootFxh)) File.Delete(rootFxh);
            if (hadUiFxh && prevUiFxh != null) File.WriteAllText(rootUiFxh, prevUiFxh);
            else if (!hadUiFxh && File.Exists(rootUiFxh)) File.Delete(rootUiFxh);
        }
    }

    [Fact]
    public async Task PostWaitLock_UnrelatedPack_CompletesImmediatelyOnFirstAttempt()
    {
        CreatePackArchiveAndSeedStaging(_packId, new[]
        {
            ("Shaders/EffectA.fx", "good A"),
            ("Shaders/EffectB.fx", "good B"),
        });

        Directory.CreateDirectory(ShaderPackService.ShadersDir);
        var rootFxh = Path.Combine(ShaderPackService.ShadersDir, "ReShade.fxh");
        var rootUiFxh = Path.Combine(ShaderPackService.ShadersDir, "ReShadeUI.fxh");
        bool hadFxh = File.Exists(rootFxh), hadUiFxh = File.Exists(rootUiFxh);
        string? prevFxh = hadFxh ? File.ReadAllText(rootFxh) : null;
        string? prevUiFxh = hadUiFxh ? File.ReadAllText(rootUiFxh) : null;

        var unrelatedId = "UnrelatedPostWait_" + Guid.NewGuid().ToString("N")[..8];
        var unrelatedLock = ShaderPackService.GetPackLock(unrelatedId);
        bool holding = false;
        try
        {
            File.WriteAllText(rootFxh, "good ReShade.fxh");
            File.WriteAllText(rootUiFxh, "good ReShadeUI.fxh");

            // Acquire an unrelated pack lock after EnsurePacksAsync and keep it held throughout
            var result = await _svc.SyncGameFolderAndAwaitCoreAsync(
                _game2,
                new[] { _packId },
                fileExclusions: null,
                ensurePacks: true,
                progress: null,
                maxAttempts: 5,
                afterEnsureBeforeSync: async () =>
                {
                    await unrelatedLock.WaitAsync();
                    holding = true;
                },
                cancellationToken: CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));

            Assert.True(holding); // Still held — unrelated pack must never block or force a retry
            Assert.True(result.Completed);
            Assert.Equal(1, result.Attempts);
            Assert.Equal("good A", File.ReadAllText(Path.Combine(_game2, ShaderPackService.GameReShadeShaders, "Shaders", _packId, "EffectA.fx")));
            Assert.Equal("good B", File.ReadAllText(Path.Combine(_game2, ShaderPackService.GameReShadeShaders, "Shaders", _packId, "EffectB.fx")));
            Assert.Equal("good ReShade.fxh", File.ReadAllText(Path.Combine(_game2, ShaderPackService.GameReShadeShaders, "Shaders", "ReShade.fxh")));
            Assert.Equal("good ReShadeUI.fxh", File.ReadAllText(Path.Combine(_game2, ShaderPackService.GameReShadeShaders, "Shaders", "ReShadeUI.fxh")));
        }
        finally
        {
            if (holding) unrelatedLock.Release();
            if (hadFxh && prevFxh != null) File.WriteAllText(rootFxh, prevFxh);
            else if (!hadFxh && File.Exists(rootFxh)) File.Delete(rootFxh);
            if (hadUiFxh && prevUiFxh != null) File.WriteAllText(rootUiFxh, prevUiFxh);
            else if (!hadUiFxh && File.Exists(rootUiFxh)) File.Delete(rootUiFxh);
        }
    }

    [Fact]
    public async Task PostWaitLock_CancelledWhileWaiting_ThrowsOperationCanceled()
    {
        CreatePackArchiveAndSeedStaging(_packId, new[]
        {
            ("Shaders/EffectA.fx", "good A"),
        });

        var packLock = ShaderPackService.GetPackLock(_packId);
        bool holding = false;
        using var cts = new CancellationTokenSource();
        try
        {
            var lockAcquired = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            var opTask = _svc.SyncGameFolderAndAwaitCoreAsync(
                _game2,
                new[] { _packId },
                fileExclusions: null,
                ensurePacks: false,
                progress: null,
                maxAttempts: 5,
                afterEnsureBeforeSync: async () =>
                {
                    await packLock.WaitAsync();
                    holding = true;
                    lockAcquired.TrySetResult();
                },
                cancellationToken: cts.Token);

            await lockAcquired.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await Task.Delay(80);
            Assert.False(opTask.IsCompleted);

            cts.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => opTask.WaitAsync(TimeSpan.FromSeconds(5)));
        }
        finally
        {
            if (holding) packLock.Release();
        }
    }

    [Fact]
    public async Task PostWaitLock_MaxAttemptsExhausted_ReportsIncomplete_WhileUnverifiedMetadataDoesNotRetry()
    {
        CreatePackArchiveAndSeedStaging(_packId, new[]
        {
            ("Shaders/EffectA.fx", "good A"),
        });

        // 1. With maxAttempts=1 and a held lock, reports Completed=false with the exact skipped pack ID
        var packLock = ShaderPackService.GetPackLock(_packId);
        await packLock.WaitAsync();
        try
        {
            var incomplete = await _svc.SyncGameFolderAndAwaitCoreAsync(
                _game2,
                new[] { _packId },
                fileExclusions: null,
                ensurePacks: false,
                progress: null,
                maxAttempts: 1,
                afterEnsureBeforeSync: null,
                cancellationToken: CancellationToken.None);

            Assert.False(incomplete.Completed);
            Assert.Equal(1, incomplete.Attempts);
            Assert.Contains(_packId, incomplete.SkippedBusyPacks, StringComparer.OrdinalIgnoreCase);
            Assert.Contains(_packId, incomplete.FormatIncompleteReason(), StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            packLock.Release();
        }

        // 2. Persistent metadata uncertainty (UnverifiedRepair sets deferPruning=true) must NOT trigger retries
        SettingsFile.Update(d => d[$"ShaderPack_{_packId}_UnverifiedRepair"] = "1", "Test.UnverifiedNoRetry");
        var metadataResult = await _svc.SyncGameFolderAndAwaitCoreAsync(
            _game2,
            new[] { _packId },
            fileExclusions: null,
            ensurePacks: false,
            progress: null,
            maxAttempts: 5,
            afterEnsureBeforeSync: null,
            cancellationToken: CancellationToken.None);

        Assert.True(metadataResult.Completed);
        Assert.Equal(1, metadataResult.Attempts);
        Assert.Empty(metadataResult.SkippedBusyPacks);
        Assert.Empty(metadataResult.SkippedBusyHeaderSuppliers);
        Assert.Equal("good A", File.ReadAllText(Path.Combine(_game2, ShaderPackService.GameReShadeShaders, "Shaders", _packId, "EffectA.fx")));
    }

    [Fact]
    public async Task LockedStagedSource_ReportsCopyFailureDistinctFromBusyLocks_ThenRecoversAfterRelease()
    {
        CreatePackArchiveAndSeedStaging(_packId, new[]
        {
            ("Shaders/EffectA.fx", "good A"),
            ("Shaders/EffectB.fx", "good B"),
        });

        Directory.CreateDirectory(ShaderPackService.ShadersDir);
        var rootFxh = Path.Combine(ShaderPackService.ShadersDir, "ReShade.fxh");
        var rootUiFxh = Path.Combine(ShaderPackService.ShadersDir, "ReShadeUI.fxh");
        bool hadFxh = File.Exists(rootFxh), hadUiFxh = File.Exists(rootUiFxh);
        string? prevFxh = hadFxh ? File.ReadAllText(rootFxh) : null;
        string? prevUiFxh = hadUiFxh ? File.ReadAllText(rootUiFxh) : null;

        try
        {
            File.WriteAllText(rootFxh, "good ReShade.fxh");
            File.WriteAllText(rootUiFxh, "good ReShadeUI.fxh");

            var stagedA = Path.Combine(ShaderPackService.ShadersDir, _packId, "EffectA.fx");

            // Hold staged A with FileShare.None without taking the pack semaphore
            using (var locked = new FileStream(stagedA, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                var failedResult = await _svc.SyncGameFolderAndAwaitAsync(
                    _game2, new[] { _packId }, ensurePacks: false);

                Assert.False(failedResult.Completed);
                Assert.True(failedResult.HasCopyFailures);
                Assert.False(failedResult.HasBusySkips);
                Assert.Equal(1, failedResult.Attempts);
                Assert.Empty(failedResult.SkippedBusyPacks);
                Assert.Empty(failedResult.SkippedBusyHeaderSuppliers);
                Assert.Contains(failedResult.FailedCopies, p => p.EndsWith("EffectA.fx", StringComparison.OrdinalIgnoreCase));
                Assert.Contains("failed to copy", failedResult.FormatIncompleteReason(), StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("busy", failedResult.FormatIncompleteReason(), StringComparison.OrdinalIgnoreCase);

                Assert.False(File.Exists(Path.Combine(_game2, ShaderPackService.GameReShadeShaders, "Shaders", _packId, "EffectA.fx")));
                Assert.Equal("good B", File.ReadAllText(Path.Combine(_game2, ShaderPackService.GameReShadeShaders, "Shaders", _packId, "EffectB.fx")));
            }

            // After releasing the file handle, the next awaited deployment recovers completely
            var recovered = await _svc.SyncGameFolderAndAwaitAsync(
                _game2, new[] { _packId }, ensurePacks: false);

            Assert.True(recovered.Completed);
            Assert.False(recovered.HasCopyFailures);
            Assert.False(recovered.HasBusySkips);
            Assert.Equal(1, recovered.Attempts);
            Assert.Equal("good A", File.ReadAllText(Path.Combine(_game2, ShaderPackService.GameReShadeShaders, "Shaders", _packId, "EffectA.fx")));
            Assert.Equal("good B", File.ReadAllText(Path.Combine(_game2, ShaderPackService.GameReShadeShaders, "Shaders", _packId, "EffectB.fx")));
            Assert.Equal("good ReShade.fxh", File.ReadAllText(Path.Combine(_game2, ShaderPackService.GameReShadeShaders, "Shaders", "ReShade.fxh")));
            Assert.Equal("good ReShadeUI.fxh", File.ReadAllText(Path.Combine(_game2, ShaderPackService.GameReShadeShaders, "Shaders", "ReShadeUI.fxh")));
        }
        finally
        {
            if (hadFxh && prevFxh != null) File.WriteAllText(rootFxh, prevFxh);
            else if (!hadFxh && File.Exists(rootFxh)) File.Delete(rootFxh);
            if (hadUiFxh && prevUiFxh != null) File.WriteAllText(rootUiFxh, prevUiFxh);
            else if (!hadUiFxh && File.Exists(rootUiFxh)) File.Delete(rootUiFxh);
        }
    }

    [Fact]
    public async Task LockedStagedSource_PreservesExistingDestinationGameFiles_WhenUpdateCopyFails()
    {
        CreatePackArchiveAndSeedStaging(_packId, new[]
        {
            ("Shaders/EffectA.fx", "old A"),
            ("Shaders/EffectB.fx", "good B"),
        });

        // Initial complete deployment to existing game _game1
        var initial = await _svc.SyncGameFolderAndAwaitAsync(_game1, new[] { _packId }, ensurePacks: false);
        Assert.True(initial.Completed);
        var gameA = Path.Combine(_game1, ShaderPackService.GameReShadeShaders, "Shaders", _packId, "EffectA.fx");
        var gameB = Path.Combine(_game1, ShaderPackService.GameReShadeShaders, "Shaders", _packId, "EffectB.fx");
        Assert.Equal("old A", File.ReadAllText(gameA));
        Assert.Equal("good B", File.ReadAllText(gameB));

        var stagedA = Path.Combine(ShaderPackService.ShadersDir, _packId, "EffectA.fx");

        // 1. Different-size update while staged A is locked: existing game file must stay intact
        File.WriteAllText(stagedA, "updated A v2");
        using (var locked = new FileStream(stagedA, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var res = await _svc.SyncGameFolderAndAwaitAsync(_game1, new[] { _packId }, ensurePacks: false);
            Assert.False(res.Completed);
            Assert.True(res.HasCopyFailures);
            Assert.False(res.HasBusySkips);
            Assert.Equal(1, res.Attempts);
            Assert.Equal("old A", File.ReadAllText(gameA));
            Assert.Equal("good B", File.ReadAllText(gameB));
            Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(gameA)!, "*.rhi_tmp.*"));
        }

        // 2. Same-size newer-timestamp update while staged A is locked: must also report copy failure and preserve existing file
        File.WriteAllText(stagedA, "new A");
        File.SetLastWriteTimeUtc(stagedA, DateTime.UtcNow.AddMinutes(5));
        using (var locked = new FileStream(stagedA, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var res = await _svc.SyncGameFolderAndAwaitAsync(_game1, new[] { _packId }, ensurePacks: false);
            Assert.False(res.Completed);
            Assert.True(res.HasCopyFailures);
            Assert.False(res.HasBusySkips);
            Assert.Equal(1, res.Attempts);
            Assert.Equal("old A", File.ReadAllText(gameA));
            Assert.Equal("good B", File.ReadAllText(gameB));
        }

        // 3. Once released, sync completes and updates EffectA.fx cleanly
        var recovered = await _svc.SyncGameFolderAndAwaitAsync(_game1, new[] { _packId }, ensurePacks: false);
        Assert.True(recovered.Completed);
        Assert.Equal("new A", File.ReadAllText(gameA));
        Assert.Equal("good B", File.ReadAllText(gameB));
    }
}
