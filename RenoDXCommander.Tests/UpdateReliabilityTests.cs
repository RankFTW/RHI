using System.Net;
using System.Text.Json;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using Xunit;
using Fake = RenoDXCommander.Tests.InstallFolderMigrationTests.FakeStore;

namespace RenoDXCommander.Tests;

[Collection(SettingsFileCollection.Name)]
public class UpdateReliabilityTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();
    private readonly ICrashReporter _log = Fake.Create<ICrashReporter>(out _);
    private readonly string _stage = RhiPaths.Combine("ue-dof-fix");
    private readonly string _nexus = RhiPaths.Combine("nexus_baselines.json");
    private readonly string _library = RhiPaths.Combine("game_library.json");
    private readonly Dictionary<string, byte[]?> _before = new();

    public UpdateReliabilityTests()
    {
        Assert.Equal(TestEnvironment.DataDir, RhiPaths.DataDir);
        Directory.CreateDirectory(_stage);
        foreach (var path in Directory.EnumerateFiles(_stage, "*", SearchOption.AllDirectories).Append(_library).Append(_nexus))
        {
            _before[path] = File.Exists(path) ? File.ReadAllBytes(path) : null;
            File.Delete(path);
        }
    }

    public void Dispose()
    {
        foreach (var file in Directory.EnumerateFiles(_stage, "*", SearchOption.AllDirectories)) File.Delete(file);
        foreach (var (path, bytes) in _before)
            if (bytes == null) File.Delete(path);
            else File.WriteAllBytes(path, bytes);
        _root.Delete(true);
    }

    private sealed class Response(HttpStatusCode status, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
            => Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
    }

    private DofFixService Dof(HttpClient client, bool offline = false)
    {
        var source = Fake.Create<IGitHubReleaseClient>(out var fake);
        fake.Handlers[nameof(IGitHubReleaseClient.GetReleasesAsync)] = _ =>
            Task.FromResult<IReadOnlyList<GitHubRelease>?>(offline ? null :
                [new GitHubRelease("ue-dof-fix-2.0", null, null, false, false, null, null,
                    [new GitHubAsset(DofFixService.FileName, "https://example.invalid/dof", 3)])]);
        return new(client, _log, source);
    }

    private void Seed()
    {
        File.WriteAllText(Path.Combine(_stage, DofFixService.FileName), "old");
        File.WriteAllText(Path.Combine(_stage, "version.txt"), "1.0");
    }

    private GameCardViewModel Card(string store) => new()
    {
        GameName = "Control", Source = store, InstallPath = _root.CreateSubdirectory(store).FullName,
        Status = GameStatus.UpdateAvailable, Mod = new GameMod { SnapshotUrl = "https://example.invalid/mod" }
    };

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public async Task FailedUpdateNeverRecopiesStaging(bool cached, bool offline)
    {
        if (cached) Seed();
        using var http = new HttpClient(new Response(HttpStatusCode.BadGateway, "bad"));
        var service = Dof(http, offline);
        var target = Card("Steam");
        string path = Path.Combine(target.InstallPath, DofFixService.FileName);
        File.WriteAllText(path, "untouched");
        await service.CheckForUpdateAsync();
        var result = await service.InstallAsync(target.InstallPath, update: true);
        Assert.False(result.Success);
        Assert.Null(result.Version);
        Assert.Equal("untouched", File.ReadAllText(path));
        if (cached) Assert.Equal("1.0", service.StagedVersion);
    }

    [Fact]
    public async Task OfflineInstallationAndSkippedCopyRetainTheirOwnBuild()
    {
        Seed();
        using var http = new HttpClient(new Response(HttpStatusCode.OK, "new"));
        var original = Dof(http, offline: true);
        var steam = Card("Steam");
        var gog = Card("GOG");
        foreach (var card in new[] { steam, gog })
            Assert.Equal(new DofDeployment(true, "1.0"), await original.InstallAsync(card.InstallPath));
        var service = Dof(http);
        await service.CheckForUpdateAsync();
        Assert.True(service.Inspect(steam.InstallPath).Pending);
        Assert.Equal(new DofDeployment(true, "2.0"), await service.InstallAsync(steam.InstallPath, update: true));
        var restart = Dof(http, offline: true);
        Assert.Equal(new DofInstallation(true, "2.0", false), restart.Inspect(steam.InstallPath));
        Assert.Equal(new DofInstallation(true, "1.0", true), restart.Inspect(gog.InstallPath));
        MainViewModel.ApplyDofInstallation(gog, restart.Inspect(gog.InstallPath));
        Assert.Equal(GameStatus.UpdateAvailable, gog.DofFixStatus);
        File.WriteAllText(Path.Combine(gog.InstallPath, DofFixService.FileName), "unknown");
        Assert.Equal(new DofInstallation(true, null, true), restart.Inspect(gog.InstallPath));
    }

    [Fact]
    public async Task DamagedCacheAndTruncatedAssetLeaveThePendingGameUntouched()
    {
        Seed();
        using var http = new HttpClient(new Response(HttpStatusCode.OK, "x"));
        var service = Dof(http);
        var target = Card("Steam");
        target.IsDofFixEligible = true;
        target.DofFixStatus = GameStatus.UpdateAvailable;
        Assert.True((await service.InstallAsync(target.InstallPath)).Success);
        File.WriteAllText(Path.Combine(_stage, DofFixService.FileName), "bad");
        var offline = Dof(http, offline: true);
        Assert.False((await offline.InstallAsync(target.InstallPath)).Success);
        await service.CheckForUpdateAsync();
        var updater = new UpdateOrchestrationService(null!, null!, _log, null!, null!, null!, http);
        Assert.False(await updater.UpdateAllDofFixAsync([target], service, null, () => { }));
        Assert.Equal(GameStatus.UpdateAvailable, target.DofFixStatus);
        Assert.Equal("old", File.ReadAllText(Path.Combine(target.InstallPath, DofFixService.FileName)));
    }

    [Fact]
    public async Task RunningVulkanGroupDefersAndDeclinedTimerUpdateDoesNotDispatch()
    {
        var card = Card("Steam");
        card.IsRunning = true;
        int runs = 0;
        Task Run() { runs++; return Task.CompletedTask; }
        Assert.Throws<IOException>(() => { _ = AutoUpdateService.RetryVulkanGroup([card], () => true, Run); });
        card.IsRunning = false;
        Assert.Null(AutoUpdateService.RetryVulkanGroup([card], () => false, Run));
        Assert.Equal(0, runs);
        await AutoUpdateService.RetryVulkanGroup([card], () => true, Run)!;
        Assert.Equal(1, runs);
    }

    [Fact]
    public void RetrySaveRunsAfterStatusCallbackAndSurvivesReload()
    {
        var updated = Card("Steam");
        var deferred = Card("GOG");
        var declined = Card("Epic");
        updated.RsStatus = deferred.RsStatus = declined.RsStatus = GameStatus.UpdateAvailable;
        Assert.False(AutoUpdateService.RetryCompleted([]));
        Assert.False(AutoUpdateService.RetryCompleted([(declined, "ReShade")]));
        var actions = new Queue<Action>();
        actions.Enqueue(() => updated.RsStatus = GameStatus.Installed);
        int saves = 0;
        void RequestSave(Func<bool> completed) => actions.Enqueue(() =>
        {
            if (!completed()) return;
            saves++;
            var flags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var card in new[] { updated, deferred, declined }) MainViewModel.CaptureUpdateFlags(card, flags);
            new GameLibraryService().Save([], [], [], [], [], updateAvailableSnapshot: flags);
        });
        AutoUpdateService.FinishRetries([], RequestSave);
        Assert.Single(actions);
        AutoUpdateService.FinishRetries([(declined, "ReShade")], RequestSave);
        AutoUpdateService.FinishRetries([(updated, "ReShade"), (declined, "ReShade")], RequestSave);
        while (actions.TryDequeue(out var next)) next();
        Assert.Equal(1, saves);
        Assert.True(File.Exists(_library));
        var saved = new GameLibraryService().Load()!.UpdateAvailableSnapshot!;
        foreach (var card in new[] { updated, deferred, declined })
        {
            card.RsStatus = GameStatus.Installed;
            MainViewModel.RestoreUpdateFlags(card, saved, _ => false, cached: true);
        }
        Assert.Equal(GameStatus.Installed, updated.RsStatus);
        Assert.Equal(GameStatus.UpdateAvailable, deferred.RsStatus);
        Assert.Equal(GameStatus.UpdateAvailable, declined.RsStatus);
    }

    [Fact]
    public async Task UpdateAllResetsOnlySuccessfulStoreAndKeepsLegacySiblingAfterRestart()
    {
        using var http = new HttpClient(new Response(HttpStatusCode.OK,
            """{"data":{"legacyModsByDomain":{"nodes":[{"modId":7,"updatedAt":"2025-01-01T00:00:00Z"}]}}}"""));
        var installer = Fake.Create<IModInstallService>(out var fake);
        var success = Card("Steam");
        var failed = Card("GOG");
        var hidden = Card("Hidden");
        hidden.IsHidden = true;
        var excluded = Card("Excluded");
        excluded.ExcludeFromUpdateAllRenoDx = true;
        var missing = Card("Missing");
        missing.InstallPath = Path.Combine(missing.InstallPath, "missing");
        var emulator = Card("Emulator");
        emulator.IsEmulator = true;
        var noUrl = Card("NoUrl");
        noUrl.Mod = null;
        GameCardViewModel[] cards = [hidden, excluded, failed, missing, emulator, noUrl, success];
        fake.Handlers[nameof(IModInstallService.InstallAsync)] = args =>
        {
            if ((string)args![1]! == failed.InstallPath) throw new IOException("locked");
            return Task.FromResult(new InstalledModRecord());
        };
        File.WriteAllText(_nexus, JsonSerializer.Serialize(new Dictionary<string, NexusBaseline>
        {
            ["Control"] = new() { ModId = 7, FileId = 42, HasUpdate = true, LastKnownUpdate = "2024-01-01T00:00:00Z" }
        }));
        var service = new NexusUpdateService(http, _log);
        service.LoadBaselines();
        var orchestration = new UpdateOrchestrationService(installer, null!, _log, null!, null!, null!, http);
        var done = await orchestration.UpdateAllRenoDxAsync(cards, null!, null, () => { }, () => { });
        Assert.Same(success, Assert.Single(done));
        Assert.Equal(2, fake.Calls.Count(c => c == nameof(IModInstallService.InstallAsync)));
        service.ResetBaselines(done.Select(NexusUpdateService.Key));
        var persisted = JsonSerializer.Deserialize<Dictionary<string, NexusBaseline>>(File.ReadAllText(_nexus))!;
        Assert.Equal(42, persisted["Control|Steam"].FileId);
        Assert.True(persisted["Control"].HasUpdate);
        var restart = new NexusUpdateService(http, _log);
        restart.LoadBaselines();
        Assert.False(restart.HasCachedUpdate("control|steam"));
        foreach (var card in cards.Except(done)) Assert.True(restart.HasCachedUpdate(NexusUpdateService.Key(card)));
        var pending = await restart.CheckForUpdatesAsync([
            ("Control|Steam", "https://www.nexusmods.com/control/mods/7", "2"),
            ("Control|GOG", "https://www.nexusmods.com/control/mods/7", "1")]);
        Assert.Equal("Control|GOG", Assert.Single(pending));
        var cached = new NexusUpdateService(http, _log);
        cached.LoadBaselines();
        foreach (var card in cards) card.Status = GameStatus.Installed;
        MainViewModel.RestoreNexusUpdates(cards.Reverse(), cached);
        Assert.Equal(GameStatus.Installed, success.Status);
        Assert.Equal(GameStatus.UpdateAvailable, failed.Status);
        Assert.Equal(GameStatus.Installed, excluded.Status);
        Assert.True(cached.HasCachedUpdate(NexusUpdateService.Key(excluded)));
    }
}
