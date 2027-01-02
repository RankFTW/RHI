using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using Xunit;

namespace RenoDXCommander.Tests;

public sealed class RecommendedModsNexusTests : IDisposable
{
    private readonly DirectoryInfo _temp = Directory.CreateTempSubdirectory();
    private readonly FakeNexus _server = new();
    private readonly HttpClient _http;
    private readonly SettingsViewModel _settings = new() { NexusApiKey = "test", NexusIsPremium = true };
    private readonly RecommendedModsService _service;
    private readonly RecommendedMod _mod = new()
    {
        Source = "Nexus", Id = "atomfall-dlaa-fsr", Name = "Atomfall DLAA - FSR",
        Url = "https://www.nexusmods.com/atomfall/mods/15", InstallBase = "GameRoot"
    };

    public RecommendedModsNexusTests()
    {
        _http = new HttpClient(_server);
        _service = new(_http, null!, _temp.FullName, new NexusDownloadService(_http, _settings));
    }

    public void Dispose()
    {
        _http.Dispose();
        _temp.Delete(true);
    }

    private sealed class FakeNexus : HttpMessageHandler
    {
        internal int FileId = 23;
        internal bool DenyLink;
        internal bool Unsafe;
        internal List<(string Url, bool Key)> Requests = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var url = request.RequestUri!.AbsoluteUri;
            Requests.Add((url, request.Headers.Contains("apikey")));
            if (url == "https://api.nexusmods.com/v1/games/atomfall/mods/15/files.json")
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent($$"""
                    {"files":[
                       {"file_id":12,"category_name":"MAIN","uploaded_timestamp":1},
                       {"file_id":99,"category_name":"OPTIONAL","uploaded_timestamp":99},
                       {"file_id":{{FileId}},"version":"4","category_name":"MAIN","uploaded_timestamp":{{FileId}}}
                    ]}
                    """) });
            if (!DenyLink && url == $"https://api.nexusmods.com/v1/games/atomfall/mods/15/files/{FileId}/download_link.json")
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(
                    """[{"short_name":"Nexus","URI":"https://cdn.example.com/package.zip?token=private"}]""") });
            if (url == "https://cdn.example.com/package.zip?token=private")
            {
                using var bytes = new MemoryStream();
                using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create, true))
                {
                    using var writer = new StreamWriter(zip.CreateEntry(Unsafe ? "../escape" : "bin/dxgi.dll").Open());
                    writer.Write(FileId);
                }
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes.ToArray()) });
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden));
        }
    }

    [Fact]
    public async Task PremiumUsesMainAndDetectsReuploadsWithSameVersion()
    {
        var root = _temp.CreateSubdirectory("Atomfall");
        var bin = root.CreateSubdirectory("bin").FullName;
        var dll = Path.Combine(bin, "dxgi.dll");
        Assert.True(_service.CanInstall(_mod));
        await _service.ChangeAsync(bin, _mod, "install", default, root.FullName);
        Assert.Equal("23", File.ReadAllText(dll));
        Assert.Equal(23, _service.Installed(bin, _mod.Id)!.NexusFileId);
        Assert.Equal(new[] { true, true, false }, _server.Requests.Select(r => r.Key));
        await _service.ChangeAsync(bin, _mod, "update", default, root.FullName);
        Assert.Equal(4, _server.Requests.Count);
        _server.FileId++;
        var latest = await _service.ResolveAsync(_mod, default);
        Assert.DoesNotContain("private", latest.Url);
        Assert.True(latest.Updates(_service.Installed(bin, _mod.Id)!));
        await _service.ChangeAsync(bin, _mod, "update", default, root.FullName);
        Assert.Equal("24", File.ReadAllText(dll));
        _server.FileId--;
        var older = await _service.ResolveAsync(_mod, default);
        Assert.False(older.Updates(_service.Installed(bin, _mod.Id)!));
        _settings.NexusIsPremium = false;
        await _service.ChangeAsync(bin, _mod, "uninstall", default, root.FullName);
        Assert.False(File.Exists(dll));
    }

    [Fact]
    public async Task FreeAndDisconnectedUsersHaveBrowserFallbackOnly()
    {
        _settings.NexusIsPremium = false;
        Assert.False(_service.CanInstall(_mod));
        Assert.Equal(_mod.Url + "?tab=files&file_id=23", await _service.BrowserPageAsync(_mod, default));
        Assert.Single(_server.Requests);
        _settings.NexusApiKey = "";
        _settings.NexusIsPremium = true;
        Assert.False(_service.CanInstall(_mod));
        Assert.Equal(_mod.Url + "?tab=files", await _service.BrowserPageAsync(_mod, default));
        Assert.Single(_server.Requests);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DeniedOrFreeRequestsNeverDownload(bool premium)
    {
        _settings.NexusIsPremium = premium;
        _server.DenyLink = true;
        var root = _temp.CreateSubdirectory("Atomfall");
        var ex = await Assert.ThrowsAsync<RecommendedModsService.NexusPageRequired>(() =>
            _service.ChangeAsync(root.FullName, _mod, "install", default, root.FullName));
        Assert.Equal(_mod.Url + "?tab=files&file_id=23", ex.Page);
        Assert.Equal(premium ? 2 : 1, _server.Requests.Count);
        Assert.Empty(root.GetFiles());
    }

    [Fact]
    public async Task RejectsTraversalBeforeDeployment()
    {
        _server.Unsafe = true;
        var root = _temp.CreateSubdirectory("Atomfall");
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            _service.ChangeAsync(root.FullName, _mod, "install", default, root.FullName));
        Assert.Empty(root.GetFiles());
        Assert.Null(_service.Installed(root.FullName, _mod.Id));
    }

    [Theory]
    [InlineData("https://notnexusmods.com/atomfall/mods/15")]
    [InlineData("https://www.nexusmods.com/atomfall/mods/15extra")]
    [InlineData("https://www.nexusmods.com/atomfall/mods/0")]
    [InlineData("https://example.org/?next=nexusmods.com/atomfall/mods/15")]
    public void RejectsInvalidNexusPages(string url) => Assert.NotNull((_mod with { Url = url }).Validate());
}
