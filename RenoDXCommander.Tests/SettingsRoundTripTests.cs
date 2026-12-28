using System.Text.Json;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>
/// settings.json save → load round trips through GameNameService, in the test run's own data folder
/// (TestEnvironment sets RHI_DATA_DIR). One class so the tests never share settings.json concurrently.
/// </summary>
[Collection(SettingsFileCollection.Name)]
public class SettingsRoundTripTests : IDisposable
{
    private static string SettingsPath => SettingsFile.FilePath;

    public SettingsRoundTripTests() => ResetFiles();
    public void Dispose() => ResetFiles();

    private static void ResetFiles()
    {
        var dir = Path.GetDirectoryName(SettingsPath)!;
        Directory.CreateDirectory(dir);
        foreach (var f in Directory.GetFiles(dir, "settings.json*"))
            File.Delete(f);
        SettingsFile.InvalidateSnapshot();
    }

    private static IDllOverrideService NewDllOverrides()
    {
        var dll = InstallFolderMigrationTests.FakeStore.Create<IDllOverrideService>(out var store);
        store.Handlers["get_ManifestDllOverrideOptOuts"] = _ => new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        store.Handlers[nameof(IDllOverrideService.GetUserOverridesForSave)] =
            _ => new Dictionary<string, DllOverrideConfig>(StringComparer.OrdinalIgnoreCase);
        return dll;
    }

    /// <summary>A fresh service that has loaded settings.json, as at app start.</summary>
    private static GameNameService Load(IDllOverrideService dll)
    {
        SettingsFile.InvalidateSnapshot();
        var svc = new GameNameService(null!, null!, null!, null!);
        svc.LoadNameMappings(dll, new SettingsViewModel(), _ => { }, _ => { });
        return svc;
    }

    /// <summary>Saves now (skips the 250 ms debounce).</summary>
    private static void Save(GameNameService svc, IDllOverrideService dll)
    {
        svc.SaveNameMappings(dll, new SettingsViewModel(), isLoadingSettings: false, "All", new List<CustomFilter>());
        svc.FlushPendingSave();
    }

    [Fact]
    public void GammaOverrideSurvivesReloadAndResetByStore()
    {
        var dll = NewDllOverrides();
        var service = Load(dll);
        service.GammaOverrides["Control|Steam"] = "Never";
        service.GammaOverrides["Control|GOG"] = "Always";
        Save(service, dll);
        service = Load(dll);
        Assert.Equal("Never", service.GammaOverrides["control|steam"]);
        service.GammaOverrides.Remove("Control|Steam");
        Save(service, dll);
        service = Load(dll);
        Assert.Equal("Always", Assert.Single(service.GammaOverrides).Value);
    }

    private static Dictionary<string, string> RawSettings() =>
        JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(SettingsPath))!;

    [Theory]
    [InlineData(null)]
    [InlineData("Max Payne 3|")]
    [InlineData("Max Payne 3")]
    public void ReShade_StableOptOutSurvivesRestartWithoutChangingOtherStore(string? oldKey)
    {
        var dll = NewDllOverrides();
        var service = Load(dll);
        var defaults = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Max Payne 3"] = "6.4.1" };
        var steam = GameKey.From("Max Payne 3", "Steam");
        var gog = GameKey.From("Max Payne 3", "GOG");
        MainViewModel.ReShadeChannels Policy() => new(service.ReShadeChannelOverrides, service.UpdateAllExcludedReShade, defaults);
        if (oldKey != null)
        {
            service.ReShadeChannelOverrides[oldKey] = "6.4.1";
            service.UpdateAllExcludedReShade.Add(oldKey);
        }
        Assert.Equal(oldKey == "Max Payne 3|", Policy().RemoveOldDefaults());
        Assert.True(Policy().Excluded(steam));
        Assert.Equal("6.4.1", Policy().Get(steam));
        Policy().Set(gog, null);
        Save(service, dll);
        service = Load(dll);
        Assert.Equal("Stable", Policy().Get(GameKey.From("max payne 3", "gog")));
        Assert.False(Policy().Excluded(gog));
        Assert.True(Policy().Excluded(steam));
        Assert.Equal("6.4.1", Policy().Get(steam));
        Policy().SetExcluded(steam, false);
        Assert.False(Policy().Excluded(steam));
        Policy().Set(gog, "Nightly");
        Assert.Equal("6.4.1", Policy().Get(steam));
        Assert.Equal("Nightly", Policy().Get(gog));
    }

    [Fact]
    public async Task LockedWrite_RetriesNewestChangeWithoutAnotherSaveRequest()
    {
        var dll = NewDllOverrides();
        var service = Load(dll);
        Save(service, dll);
        using var firstWrite = new ManualResetEventSlim();
        using var retry = new ManualResetEventSlim();
        int attempts = 0;
        var store = (InstallFolderMigrationTests.FakeStore)dll;
        store.Handlers[nameof(IDllOverrideService.GetUserOverridesForSave)] = _ =>
        {
            if (Interlocked.Increment(ref attempts) == 1) firstWrite.Set();
            else retry.Set();
            return new Dictionary<string, DllOverrideConfig>();
        };

        try
        {
            using (File.Open(SettingsPath + ".tmp", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            {
                service.SaveNameMappings(dll, new SettingsViewModel(), false, "First", new());
                Assert.True(firstWrite.Wait(TimeSpan.FromSeconds(5)));
                service.SaveNameMappings(dll, new SettingsViewModel(), false, "Latest", new());
                Assert.True(retry.Wait(TimeSpan.FromSeconds(5)));
                // This synchronous read takes the settings lock after the second write has failed.
                Assert.Equal("All", SettingsFile.Load()["FilterMode"]);
            }
            for (int i = 0; i < 100 && SettingsFile.Load()["FilterMode"] != "Latest"; i++)
                await Task.Delay(50);
            Assert.Equal("Latest", RawSettings()["FilterMode"]);
            Assert.True(attempts >= 3);
        }
        finally { service.FlushPendingSave(); }
    }

    [Fact]
    public void ShutdownFlush_RetriesTransientWriteFailureBeforeReturning()
    {
        var dll = NewDllOverrides();
        var service = Load(dll);
        Save(service, dll);
        using var blocker = File.Open(SettingsPath + ".tmp", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        int attempts = 0;
        ((InstallFolderMigrationTests.FakeStore)dll).Handlers[nameof(IDllOverrideService.GetUserOverridesForSave)] = _ =>
        {
            if (++attempts == 2) blocker.Dispose();
            return new Dictionary<string, DllOverrideConfig>();
        };
        service.SaveNameMappings(dll, new SettingsViewModel(), false, "Final", new());
        service.FlushPendingSave();
        Assert.Equal(2, attempts);
        Assert.Equal("Final", RawSettings()["FilterMode"]);
        service.FlushPendingSave();
        Assert.Equal(2, attempts);
    }

    [Fact]
    public async Task ExhaustedSaveRetries_OverrideIdleCountdownUntilNextSuccessfulSave()
    {
        var dll = NewDllOverrides();
        var service = Load(dll);
        Save(service, dll);
        var failed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var recovered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        service.SettingsSaveErrorChanged += () =>
            (service.HasSettingsSaveError ? failed : recovered).TrySetResult();
        string? Notice(string? activity = null) =>
            MainWindow.StatusBarNotice(service.HasSettingsSaveError, activity, false, "116 games detected", "");

        try
        {
            Assert.Null(Notice());
            using (File.Open(SettingsPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                service.SaveNameMappings(dll, new SettingsViewModel(), false, "First", new());
                await failed.Task.WaitAsync(TimeSpan.FromSeconds(20));
                Assert.Equal("Couldn't save settings. Check that settings.json is readable and writable.", Notice());
                Assert.Equal(Notice(), Notice("Checking for updates"));
            }
            Assert.NotNull(Notice()); // releasing the file alone did not save the edit
            service.SaveNameMappings(dll, new SettingsViewModel(), false, "Latest", new());
            await recovered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal("Latest", RawSettings()["FilterMode"]);
            Assert.Null(Notice());
            Assert.Equal("Checking for updates", Notice("Checking for updates"));
        }
        finally { service.FlushPendingSave(); }
    }

    [Fact]
    public void FailedShutdownFlush_ReportsFailureAndRetainsPendingEditForExplicitRetry()
    {
        var dll = NewDllOverrides();
        var service = Load(dll);
        Save(service, dll);
        var before = File.ReadAllBytes(SettingsPath);
        int failures = 0;
        service.SettingsSaveErrorChanged += () => { if (service.HasSettingsSaveError) failures++; };
        using (File.Open(SettingsPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            service.SaveNameMappings(dll, new SettingsViewModel(), false, "Latest", new());
            service.FlushPendingSave();
        }
        Assert.Equal(1, failures);
        Assert.Equal(before, File.ReadAllBytes(SettingsPath));
        service.FlushPendingSave();
        Assert.Equal("Latest", RawSettings()["FilterMode"]);
        Assert.Equal(1, failures);
    }

    [Fact]
    public void PerGameSettings_SurviveSaveAndLoad()
    {
        var dll = NewDllOverrides();
        var first = Load(dll);
        first.HiddenGames.Add("Game|Steam");
        first.RsIniLockedGames.Add("Game|Epic");
        first.PerGameShaderMode["Game|Steam"] = "Select";
        first.WikiExclusions.Add("Game");
        Save(first, dll);

        var second = Load(dll);
        Assert.Contains("Game|Steam", second.HiddenGames);
        Assert.Contains("Game|Epic", second.RsIniLockedGames);
        Assert.DoesNotContain("Game|Steam", second.RsIniLockedGames); // per-store, not shared
        Assert.Equal("Select", second.PerGameShaderMode["Game|Steam"]);
        Assert.Contains("Game", second.WikiExclusions);
    }

    [Fact]
    public void NexusSrChoices_AreIndependentFromNrAndRestoreBundled()
    {
        var dll = NewDllOverrides();
        var first = Load(dll);
        first.NrNexusSrVersion["Game|Steam"] = "Latest";
        first.NrNexusSrVersion["Game|Epic"] = "310.9.16";
        first.NrDllVersion["Game|Steam"] = "310.8.0";
        Save(first, dll);
        var second = Load(dll);
        Assert.Equal("Latest", second.NrNexusSrVersion["Game|Steam"]);
        Assert.Equal("310.9.16", second.NrNexusSrVersion["Game|Epic"]);
        Assert.Equal("310.8.0", second.NrDllVersion["Game|Steam"]);
        second.NrNexusSrVersion.Clear();
        Save(second, dll);
        var third = Load(dll);
        Assert.Empty(third.NrNexusSrVersion);
        Assert.Equal("310.8.0", third.NrDllVersion["Game|Steam"]);
    }

    [Fact]
    public void ClearingTheLastEntry_IsSaved()
    {
        // A set that becomes empty must be written as empty, not skipped: otherwise the last
        // hidden game / exclusion / mode comes back after a restart.
        var dll = NewDllOverrides();
        var first = Load(dll);
        first.HiddenGames.Add("Game|Steam");
        first.UpdateAllExcludedReShade.Add("Game|Steam");
        first.PerGameShaderMode["Game|Steam"] = "Off";
        Save(first, dll);

        var second = Load(dll);
        Assert.Single(second.HiddenGames);
        second.HiddenGames.Clear();
        second.UpdateAllExcludedReShade.Clear();
        second.PerGameShaderMode.Clear();
        Save(second, dll);

        var raw = RawSettings();
        Assert.Equal("[]", raw["HiddenGames"]);
        Assert.Equal("[]", raw["UpdateAllExcludedReShade"]);

        var third = Load(dll);
        Assert.Empty(third.HiddenGames);
        Assert.Empty(third.UpdateAllExcludedReShade);
        Assert.Empty(third.PerGameShaderMode);
    }

    [Fact]
    public void LegacyUpdateAllExcluded_MigratesToPerComponentSets_AndIsDropped()
    {
        File.WriteAllText(SettingsPath, JsonSerializer.Serialize(new Dictionary<string, string>
        {
            ["UpdateAllExcluded"] = JsonSerializer.Serialize(new List<string> { "Old Game" }),
        }));

        var dll = NewDllOverrides();
        var svc = Load(dll);
        Assert.Contains("Old Game", svc.UpdateAllExcludedReShade);
        Assert.Contains("Old Game", svc.UpdateAllExcludedRenoDx);

        Save(svc, dll);
        var raw = RawSettings();
        Assert.False(raw.ContainsKey("UpdateAllExcluded"));
        Assert.Contains("Old Game", JsonSerializer.Deserialize<List<string>>(raw["UpdateAllExcludedReShade"])!);
    }

    [Fact]
    public void CorruptSettings_RecoverFromBak_AndSavesStillWork()
    {
        var dll = NewDllOverrides();
        var first = Load(dll);
        first.HiddenGames.Add("Kept|Steam");
        Save(first, dll);
        Save(first, dll); // second write rotates the first good file into settings.json.bak
        Assert.True(File.Exists(SettingsPath + ".bak"));

        File.WriteAllText(SettingsPath, "{ \"HiddenGames\": [ trunc");

        var second = Load(dll);
        Assert.Contains("Kept|Steam", second.HiddenGames);
        Assert.NotEmpty(Directory.GetFiles(Path.GetDirectoryName(SettingsPath)!, "settings.json.corrupt-*"));

        second.HiddenGames.Add("New|Epic");
        Save(second, dll);
        var third = Load(dll);
        Assert.Contains("Kept|Steam", third.HiddenGames);
        Assert.Contains("New|Epic", third.HiddenGames);
    }

    [Fact]
    public void CorruptSettings_WithoutBak_StartEmpty_AndSavesStillWork()
    {
        File.WriteAllText(SettingsPath, "not json at all");

        var dll = NewDllOverrides();
        var svc = Load(dll);
        Assert.Empty(svc.HiddenGames);

        svc.HiddenGames.Add("Game|Steam");
        Save(svc, dll);
        Assert.Contains("Game|Steam", Load(dll).HiddenGames);
    }

    [Fact]
    public void UnreadableSettings_BlockSaves_SoTheFileIsNeverOverwritten()
    {
        const string original = "{\"HiddenGames\":\"[\\\"Game|Steam\\\"]\"}";
        File.WriteAllText(SettingsPath, original);

        var dll = NewDllOverrides();
        GameNameService svc;
        using (new FileStream(SettingsPath, FileMode.Open, FileAccess.Read, FileShare.None))
            svc = Load(dll); // locked by "another program": unreadable

        Assert.Empty(svc.HiddenGames);
        svc.HiddenGames.Add("Other|Epic");
        Save(svc, dll);

        Assert.Equal(original, File.ReadAllText(SettingsPath));
        Assert.Contains("Game|Steam", Load(dll).HiddenGames);
    }

    // ── game_library.json: legacy name-only keys become "Name|" ──────────────────────────────

    [Fact]
    public void GameLibrary_LegacyNameOnlyKeys_MigrateToEmptyStoreKeys()
    {
        var path = RhiPaths.Combine("game_library.json");
        var legacy = new SavedGameLibrary
        {
            HiddenGames = new(StringComparer.OrdinalIgnoreCase) { "Legacy Game", "Store Game|Steam" },
            FavouriteGames = new(StringComparer.OrdinalIgnoreCase) { "Fav Game" },
            DxvkEnabledGames = new(StringComparer.OrdinalIgnoreCase) { "Dxvk Game" },
            DxvkInstalledVersions = new(StringComparer.OrdinalIgnoreCase) { ["Dxvk Game"] = "2.6" },
            LastSelectedGame = "Legacy Game",
        };
        try
        {
            File.WriteAllText(path, JsonSerializer.Serialize(legacy));

            var lib = new GameLibraryService().Load();

            Assert.NotNull(lib);
            Assert.Contains("Legacy Game|", lib!.HiddenGames);
            Assert.Contains("Store Game|Steam", lib.HiddenGames); // already composite: unchanged
            Assert.DoesNotContain("Legacy Game", lib.HiddenGames);
            Assert.Contains("Fav Game|", lib.FavouriteGames);
            Assert.Contains("Dxvk Game|", lib.DxvkEnabledGames);
            Assert.Equal("2.6", lib.DxvkInstalledVersions["Dxvk Game|"]);
            Assert.Equal("Legacy Game|", lib.LastSelectedGame);
        }
        finally
        {
            File.Delete(path);
        }
    }
}

/// <summary>Tests that read or write the run's settings.json share this collection, so they never run in parallel.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public class SettingsFileCollection
{
    public const string Name = "SettingsFile";
}
