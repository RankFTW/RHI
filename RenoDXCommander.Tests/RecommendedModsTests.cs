using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

public class RecommendedModsTests : IDisposable
{
    private readonly DirectoryInfo _temp = Directory.CreateTempSubdirectory();
    public void Dispose() => _temp.Delete(true);

    private sealed class Server : HttpMessageHandler
    {
        internal byte[] Data = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Data) });
    }

    private static byte[] Zip(params (string Path, string Contents)[] entries)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
            foreach (var (path, contents) in entries)
            {
                using var writer = new StreamWriter(zip.CreateEntry(path).Open());
                writer.Write(contents);
            }
        return stream.ToArray();
    }

    private static readonly RecommendedMod Mod = new()
    {
        Name = "Mod", Id = "example", Source = "Direct", Url = "https://example.com",
        DownloadUrl = "https://example.com/a.zip", Version = "1", ArchiveRoot = "root", InstallPath = "mods"
    };

    [Fact]
    public async Task CatalogueMatchesNormalizedGameAndKeepsCacheOnInvalidRefresh()
    {
        var server = new Server { Data = """{"Game™":[{"id":"mod","name":"Mod","url":"https://example.com"}]}"""u8.ToArray() };
        using var http = new HttpClient(server);
        var service = new RecommendedModsService(http, null!, _temp.FullName);
        await service.RefreshAsync(() => { }, default);
        Assert.Single(service.ForGame("game"));
        Assert.Empty(service.ForGame("Another game"));
        server.Data = "{}!"u8.ToArray();
        var offline = new RecommendedModsService(http, null!, _temp.FullName);
        await offline.RefreshAsync(() => { }, default);
        Assert.Equal("mod", Assert.Single(offline.ForGame("GAME")).Id);
        Assert.Throws<InvalidDataException>(() => RecommendedModsService.Parse("""{"game":[],"Game™":[]}"""));
        Assert.Throws<InvalidDataException>(() => RecommendedModsService.Parse("""{"G":[{"name":"x","id":"x","url":"file:///x"}]}"""));
    }

    [Fact]
    public async Task GitHubRequiresExactlyOneMatchingReleaseZip()
    {
        var server = new Server { Data = """
            {"tag_name":"v2","assets":[
                {"name":"mod-x64.zip","browser_download_url":"https://example.com/x64.zip"},
                {"name":"mod-x86.zip","browser_download_url":"https://example.com/x86.zip"}]}
            """u8.ToArray() };
        using var http = new HttpClient(server);
        var releases = new GitHubReleaseClient(http, new GitHubETagCache(Path.Combine(_temp.FullName, "cache")));
        var service = new RecommendedModsService(http, releases, _temp.FullName);
        var mod = Mod with { Source = "GitHub", Repository = "owner/project" };
        await Assert.ThrowsAsync<InvalidDataException>(() => service.ResolveAsync(mod, default));
        var package = await service.ResolveAsync(mod with { AssetPattern = "*-x64.zip" }, default);
        Assert.Equal("v2", package.Version);
        Assert.Equal("https://example.com/x64.zip", package.Url);
    }

    [Fact]
    public async Task UnpublishedGamesUseLocalCopyWithoutChangingRemoteCache()
    {
        const string game = """{"Game":[{"id":"gd3d11","name":"Nightly","url":"https://example.com"}]}""";
        var path = Path.Combine(_temp.FullName, "recommended-mods.local.json");
        File.WriteAllText(path, game);
        var server = new Server { Data = "{}"u8.ToArray() };
        using var http = new HttpClient(server);
        var service = new RecommendedModsService(http, null!, _temp.FullName);
        await service.RefreshAsync(() => { }, default);
        Assert.Equal("Nightly", Assert.Single(service.ForGame("GAME")).Name);
        Assert.Equal("{}", File.ReadAllText(Path.Combine(_temp.FullName, "recommended-mods.json")));
        server.Data = System.Text.Encoding.UTF8.GetBytes(game.Replace("Nightly", "Published"));
        await service.RefreshAsync(() => { }, default);
        Assert.Equal("Published", Assert.Single(service.ForGame("Game")).Name);
        File.Delete(path);
        server.Data = "{}"u8.ToArray();
        await service.RefreshAsync(() => { }, default);
        Assert.Empty(service.ForGame("Game"));
    }

    [Fact]
    public async Task NightlySkipsDebugDraftAndStableAssets()
    {
        var server = new Server { Data = """
            [{"tag_name":"nightly-1","prerelease":true,"published_at":"2026-12-25T01:00:00Z"},
             {"tag_name":"nightly-3","prerelease":true,"draft":true,"published_at":"2027-01-01T01:00:00Z"},
             {"tag_name":"v3","prerelease":false,"published_at":"2027-01-02T01:00:00Z"},
             {"tag_name":"nightly-2","prerelease":true,"published_at":"2026-12-31T01:00:00Z","assets":[
                {"name":"GD3D11-git-abc-debug.zip","browser_download_url":"https://example.com/debug.zip"},
                {"name":"GD3D11-git-abc.zip","browser_download_url":"https://example.com/game.zip"}]}]
            """u8.ToArray() };
        using var http = new HttpClient(server);
        var releases = new GitHubReleaseClient(http, new GitHubETagCache(Path.Combine(_temp.FullName, "cache")));
        var service = new RecommendedModsService(http, releases, _temp.FullName);
        var mod = Mod with { Source = "GitHubNightly", Repository = "kirides/GD3D11", AssetPattern = "GD3D11-git-*.zip" };
        Assert.Null(mod.Validate());
        var package = await service.ResolveAsync(mod, default);
        Assert.Equal("nightly-2", package.Version);
        Assert.Equal("https://example.com/game.zip", package.Url);
    }

    [Fact]
    public async Task GameRootInstallsFullPackageAndPreservesSettingsOnUpdateAndRemoval()
    {
        var root = _temp.CreateSubdirectory("Archolos");
        var selected = root.CreateSubdirectory("System").FullName;
        var settings = Path.Combine(selected, "GD3D11", "UserSettings.ini");
        Directory.CreateDirectory(Path.GetDirectoryName(settings)!);
        File.WriteAllText(settings, "custom");
        var mod = Mod with { InstallBase = "GameRoot", ArchiveRoot = "", InstallPath = "." };
        var server = new Server { Data = Zip(("System/ddraw.dll", "old"), ("Data/GD3D11_Snow.vdf", "data")) };
        using var http = new HttpClient(server);
        var service = new RecommendedModsService(http, null!, _temp.FullName);
        await Assert.ThrowsAsync<IOException>(() => service.ChangeAsync(selected, mod, "install", default, _temp.CreateSubdirectory("other").FullName));
        var archive1 = Environment.GetEnvironmentVariable("RHI_TEST_GD3D11_OLD");
        var archive2 = Environment.GetEnvironmentVariable("RHI_TEST_GD3D11_NEW");
        if (archive1 != null && archive2 != null) server.Data = File.ReadAllBytes(archive1);
        await service.ChangeAsync(selected, mod, "install", default, root.FullName);
        Assert.True(File.Exists(Path.Combine(selected, "ddraw.dll")));
        Assert.True(File.Exists(Path.Combine(root.FullName, "Data", "GD3D11_Snow.vdf")));
        server.Data = archive2 != null && archive1 != null ? File.ReadAllBytes(archive2) :
            Zip(("System/ddraw.dll", "new"), ("Data/GD3D11_Snow.vdf", "snow"));
        await service.ChangeAsync(selected, mod with { Version = "2" }, "update", default, root.FullName);
        Assert.Equal("2", service.Installed(selected, mod.Id)!.Version);
        Assert.Equal("custom", File.ReadAllText(settings));
        await service.ChangeAsync(selected, new RecommendedMod { Id = mod.Id }, "uninstall", default, root.FullName);
        Assert.False(File.Exists(Path.Combine(selected, "ddraw.dll")));
        Assert.False(File.Exists(Path.Combine(root.FullName, "Data", "GD3D11_Snow.vdf")));
        Assert.Equal("custom", File.ReadAllText(settings));
    }

    [Theory]
    [InlineData("root/../bad")]
    [InlineData("root/NUL.txt")]
    [InlineData("root/file:stream")]
    [InlineData("root/a.original")]
    [InlineData("root/dir./evil")]
    [InlineData("root/DLL")]
    public void RejectsUnsafeOrDuplicateZipPaths(string path)
    {
        var file = Path.Combine(_temp.FullName, "mod.zip");
        File.WriteAllBytes(file, Zip(("root/dll", "one"), (path, "two")));
        Assert.Throws<InvalidDataException>(() => RecommendedModsService.Extract(file, Mod, _temp.FullName, default));
    }

    [Fact]
    public async Task ManageZipProtectsConflictsEditsAndRemovesObsoleteFiles()
    {
        var server = new Server { Data = Zip(("root/main.dll", "a"), ("root/sub/extra", "b"), ("other", "c")) };
        using var http = new HttpClient(server);
        var service = new RecommendedModsService(http, null!, _temp.FullName);
        var game = _temp.CreateSubdirectory("game").FullName;
        var file = Path.Combine(game, "mods", "main.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "existing");
        await Assert.ThrowsAsync<RecommendedModsService.ExistingFilesConflictException>(() => service.ChangeAsync(game, Mod, "install", default));
        Assert.Equal("existing", File.ReadAllText(file));
        File.Delete(file);
        await service.ChangeAsync(game, Mod, "install", default);
        Assert.Equal("a", File.ReadAllText(file));
        Assert.Empty(service.Retired(game, [Mod]));
        Assert.Equal(Mod.Id, Assert.Single(service.Retired(game, [])).Id);
        var extra = Path.Combine(game, "mods", "sub", "extra");
        Assert.Equal("b", File.ReadAllText(extra));
        Assert.False(File.Exists(Path.Combine(game, "mods", "other")));
        server.Data = Zip(("root/main.dll", "new"));
        await service.ChangeAsync(game, Mod with { Version = "2" }, "update", default);
        Assert.Equal("2", service.Installed(game, Mod.Id)!.Version);
        Assert.Equal("new", File.ReadAllText(file));
        Assert.False(File.Exists(extra));
        File.WriteAllText(file, "edited");
        await Assert.ThrowsAsync<IOException>(() => service.ChangeAsync(game, Mod, "uninstall", default));
        Assert.Equal("edited", File.ReadAllText(file));
        File.WriteAllText(file, "new");
        await service.ChangeAsync(game, Mod, "uninstall", default);
        Assert.False(File.Exists(file));
        Assert.Null(service.Installed(game, Mod.Id));
    }

    [Fact]
    public void FailedCopyRestoresPreviousBuild()
    {
        var game = _temp.CreateSubdirectory("game").FullName;
        var zip = Path.Combine(_temp.FullName, "archive.zip");
        var record = Path.Combine(_temp.FullName, "record.json");
        File.WriteAllBytes(zip, Zip(("root/file", "previous")));
        var files = RecommendedModsService.Extract(zip, Mod, _temp.FullName, default);
        var old = new RecommendedModsService.Receipt("1", files);
        RecommendedModsService.Commit(game, record, _temp.FullName, null, old);
        var next = new RecommendedModsService.Receipt("2", new(files) { ["missing"] = "abc" });
        Assert.ThrowsAny<IOException>(() => RecommendedModsService.Commit(game, record, _temp.FullName, old, next));
        Assert.Equal("previous", File.ReadAllText(Path.Combine(game, "mods", "file")));
        Assert.Contains("\"version\":\"1\"", File.ReadAllText(record));
    }

    [Fact]
    public void CommitOverwritesExistingUnmanagedFilesOnlyWhenConfirmed()
    {
        var game = _temp.CreateSubdirectory("game-overwrite").FullName;
        var existing = Path.Combine(game, "mods", "file");
        Directory.CreateDirectory(Path.GetDirectoryName(existing)!);
        File.WriteAllText(existing, "manual");
        var zip = Path.Combine(_temp.FullName, "archive-ow.zip");
        var record = Path.Combine(_temp.FullName, "record-ow.json");
        File.WriteAllBytes(zip, Zip(("root/file", "managed")));
        var files = RecommendedModsService.Extract(zip, Mod, _temp.FullName, default);
        var next = new RecommendedModsService.Receipt("1", files);

        var ex = Assert.Throws<RecommendedModsService.ExistingFilesConflictException>(
            () => RecommendedModsService.Commit(game, record, _temp.FullName, null, next));
        Assert.Contains(Path.Combine("mods", "file"), ex.Files);
        Assert.Equal("manual", File.ReadAllText(existing));

        RecommendedModsService.Commit(game, record, _temp.FullName, null, next, overwriteExisting: true);
        Assert.Equal("managed", File.ReadAllText(existing));
        Assert.True(File.Exists(record));
    }
}
