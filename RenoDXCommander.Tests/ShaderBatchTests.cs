using System.Text.Json;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using Xunit;
using Fake = RenoDXCommander.Tests.InstallFolderMigrationTests.FakeStore;

namespace RenoDXCommander.Tests;

[Collection(SettingsFileCollection.Name)]
public class ShaderBatchTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();
    private readonly byte[]? _settings = File.Exists(SettingsFile.FilePath) ? File.ReadAllBytes(SettingsFile.FilePath) : null;
    private readonly ICrashReporter _log = Fake.Create<ICrashReporter>(out _);

    public void Dispose()
    {
        if (_settings == null) File.Delete(SettingsFile.FilePath);
        else File.WriteAllBytes(SettingsFile.FilePath, _settings);
        SettingsFile.InvalidateSnapshot();
        _root.Delete(true);
    }

    private void Inventory(string a, string? b)
    {
        var data = new Dictionary<string, string> { ["ShaderPack_A_Files"] = JsonSerializer.Serialize(new[] { a }) };
        if (b != null) data["ShaderPack_B_Files"] = JsonSerializer.Serialize(new[] { b });
        File.WriteAllText(SettingsFile.FilePath, JsonSerializer.Serialize(data));
        SettingsFile.InvalidateSnapshot();
    }

    [Fact]
    public async Task BatchReusesOnlyMatchingRequirementsAndRefreshesChangedFiles()
    {
        var service = Fake.Create<IShaderPackService>(out var fake);
        var packs = new[] { ("A", "A", ShaderPackService.PackCategory.Extra), ("B", "B", ShaderPackService.PackCategory.Extra) };
        fake.Handlers["get_AvailablePacks"] = _ => packs;
        fake.Handlers[nameof(IShaderPackService.ExpandPackDependencies)] = args => args![0];
        fake.Handlers[nameof(IShaderPackService.EnsurePacksAsync)] = _ =>
        {
            Inventory("first.fx", "second.fx");
            return Task.CompletedTask;
        };
        var batch = new PresetShaderBatch(service, _log);
        string Preset(string store, string id, string effect)
        {
            var file = Path.Combine(_root.CreateSubdirectory(store).FullName, id + ".ini");
            File.WriteAllText(file, $"Techniques=Demo@{effect}.fx");
            return file;
        }
        Inventory("first.fx", null);
        var steam = Preset("Steam", "one", "first");
        var gog = Preset("GOG", "one", "first");
        var extra = Preset("GOG", "two", "second");
        Assert.Equal(["A"], await batch.ResolveAsync([steam]));
        Inventory("first.fx", "second.fx"); // a new settings snapshot, same file lists
        Assert.Equal(["A"], await batch.ResolveAsync([gog]));
        Assert.Equal(1, fake.Calls.Count(c => c == nameof(IShaderPackService.ExpandPackDependencies)));
        Assert.Equal(1, fake.Calls.Count(c => c == nameof(IShaderPackService.EnsurePacksAsync)));
        Assert.Equal(["A", "B"], await batch.ResolveAsync([gog, extra]));
        Assert.Equal(["B"], await batch.ResolveAsync([Preset("GOG", "one", "second")]));
        Inventory("second.fx", "first.fx");
        Assert.Equal(["B"], await batch.ResolveAsync([steam]));
        Assert.Empty(await batch.ResolveAsync([Path.Combine(_root.FullName, "missing.ini")]));
    }

    [Fact]
    public async Task VulkanSerializesOneFolderHonoursLockAndPropagatesFailureAndCancellation()
    {
        var service = Fake.Create<IShaderPackService>(out var fake);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<ShaderSyncResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        int calls = 0;
        fake.Handlers[nameof(IShaderPackService.SyncGameFolderAndAwaitAsync)] = args =>
        {
            Interlocked.Increment(ref calls);
            started.TrySetResult();
            return release.Task;
        };
        var ini = Path.Combine(_root.FullName, "ReShade.ini");
        File.WriteAllText(ini, "locked");
        Task<string?> Deploy(CancellationToken token) => MainViewModel.DeployVulkanFilesAsync(
            _root.FullName, "Control", false, null, null, null, ["A"], service, token);
        var first = Deploy(default);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(first.IsCompleted);
        using var stop = new CancellationTokenSource();
        var waiting = Deploy(stop.Token);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        Assert.Equal(1, calls);
        release.SetResult(new ShaderSyncResult { FailedCopies = ["bad.fx"] });
        var failure = await Assert.ThrowsAsync<IOException>(() => first);
        Assert.Contains("bad.fx", failure.Message);
        fake.Handlers[nameof(IShaderPackService.SyncGameFolderAndAwaitAsync)] = _ => Task.FromResult(new ShaderSyncResult());
        await Deploy(default).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(VulkanFootprintService.Exists(_root.FullName));
        Assert.Equal("locked", File.ReadAllText(ini));
    }

    [Fact]
    public void ShaderResolver_AvoidsRedundantOverlappingPacks()
    {
        var packs = new Dictionary<string, IReadOnlyList<string>>
        {
            ["ZenteonFX"] = new[] { @"Shaders\ZenteonFX\XenonBloom.fx", @"Shaders\ZenteonFX\Other.fx" },
            ["ZenteonPlus"] = new[] { @"Shaders\ZenteonPlus\XenonBloom.fx", @"Shaders\ZenteonPlus\ZenteonPlusOnly.fx", @"Shaders\ZenteonPlus\Extra.fx" },
        };

        // Preset needs a ZenteonPlus-only shader + shared XenonBloom.fx → only ZenteonPlus should be selected
        var (matched1, unresolved1) = ShaderResolver.Resolve(["XenonBloom.fx", "ZenteonPlusOnly.fx"], packs);
        Assert.Empty(unresolved1);
        Assert.Equal(["ZenteonPlus"], matched1.ToArray());

        // Preset needs only shared XenonBloom.fx → only 1 pack should be selected (never both)
        var (matched2, unresolved2) = ShaderResolver.Resolve(["XenonBloom.fx"], packs);
        Assert.Empty(unresolved2);
        Assert.Single(matched2);
    }
}
