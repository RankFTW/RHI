using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

// No Windows assembly directory or real ReShade install is involved.
[Collection(SettingsFileCollection.Name)]
public class GacSymlinkRecoveryTests : IDisposable
{
    private const string Name = "d3d9.dll";
    private const string UserIni = "; user formatting\r\n[GENERAL]\r\nKey=value\r\n";
    private readonly string _root = Directory.CreateTempSubdirectory("rhi-gac-test-").FullName;
    private string Game => Path.Combine(_root, "Terraria");
    private string Gac => Path.Combine(_root, "XNA");
    private string Dll => Path.Combine(Game, Name);
    private string Ini => Path.Combine(Game, "ReShade.ini");
    private string Source => Path.Combine(_root, "stage.dll");
    private string DllLink => Path.Combine(Gac, Name);
    private string IniLink => Path.Combine(Gac, "ReShade.ini");

    public GacSymlinkRecoveryTests()
    {
        Directory.CreateDirectory(Game);
        Directory.CreateDirectory(Gac);
        File.WriteAllText(Source, "ReShade from crosire build 1");
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private Task Install(bool merge = true, Func<Task>? finish = null,
        Action<string, string>? link = null, bool updateOnly = false) =>
        AuxInstallService.InstallGacSymlinkAsync("Terraria", Game, Gac, Name, Source, finish ?? (() => Task.CompletedTask),
            mergeIni: merge, createLink: link, updateOnly: updateOnly);

    private void Remove(bool removeIni = true) => AuxInstallService.UninstallGacSymlink(Game, Gac, Name, removeIni);

    private void NoScratch() =>
        Assert.Empty(Directory.GetFiles(_root, "*.rhi-gac-*", SearchOption.AllDirectories));

    [Theory]
    [InlineData("game")]
    [InlineData("dll")]
    [InlineData("ini")]
    [InlineData("dangling")]
    [InlineData("foreign")]
    [InlineData("redirectedGameIni")]
    public async Task ForeignSlotsAreRefusedBeforeChangingAnything(string kind)
    {
        var foreign = Path.Combine(_root, "foreign");
        if (kind != "dangling") File.WriteAllText(foreign, "other game");
        if (kind == "redirectedGameIni") File.CreateSymbolicLink(Ini, foreign);
        else File.WriteAllText(Ini, UserIni);
        if (kind == "game") File.WriteAllText(Dll, "another mod");
        if (kind == "dll") File.WriteAllText(DllLink, "XNA DLL");
        if (kind == "ini") File.WriteAllText(IniLink, "XNA INI");
        if (kind is "dangling" or "foreign") File.CreateSymbolicLink(IniLink, foreign);

        await Assert.ThrowsAsync<ReShadeInstallRefusedException>(() => Install());
        Assert.Throws<ReShadeInstallRefusedException>(() => Remove());
        Assert.Equal(kind == "redirectedGameIni" ? "other game" : UserIni, File.ReadAllText(Ini));
        if (kind == "game") Assert.Equal("another mod", File.ReadAllText(Dll));
        else Assert.False(File.Exists(Dll));
        if (kind == "dll") Assert.Equal("XNA DLL", File.ReadAllText(DllLink));
        if (kind == "ini") Assert.Equal("XNA INI", File.ReadAllText(IniLink));
        if (kind is "dangling" or "foreign") Assert.Equal(foreign, new FileInfo(IniLink).LinkTarget);
        if (kind != "dangling") Assert.Equal("other game", File.ReadAllText(foreign));
        NoScratch();
    }

    [Fact]
    public async Task BridgeOwnedGameRefusesBothGacOperationsBeforeMutation()
    {
        var frontend = Path.Combine(Game, NrNexusBridgeInstall.Frontend(32));
        File.WriteAllText(frontend, "existing Bridge frontend");
        File.WriteAllText(Ini, UserIni);
        bool finished = false;
        await Assert.ThrowsAsync<ReShadeInstallRefusedException>(() => Install(finish: () =>
        {
            finished = true;
            return Task.CompletedTask;
        }));
        Assert.Throws<ReShadeInstallRefusedException>(() => Remove());
        Assert.False(finished);
        Assert.Equal("existing Bridge frontend", File.ReadAllText(frontend));
        Assert.Equal(UserIni, File.ReadAllText(Ini));
        Assert.Equal(2, Directory.GetFiles(Game).Length);
        Assert.Empty(Directory.GetFileSystemEntries(Gac));
        NoScratch();
    }

    [Fact]
    public async Task SecondLinkFailureRestoresIniAndRemovesOnlyTheNewLink()
    {
        File.WriteAllText(Ini, UserIni);
        int calls = 0;
        await Assert.ThrowsAsync<IOException>(() => Install(link: (path, target) =>
        {
            if (++calls == 2) throw new IOException("injected failure");
            File.CreateSymbolicLink(path, target);
        }));
        Assert.Equal(2, calls);
        Assert.Empty(Directory.GetFileSystemEntries(Gac));
        Assert.Equal(Ini, Assert.Single(Directory.GetFiles(Game)));
        Assert.Equal(UserIni, File.ReadAllText(Ini));
        NoScratch();
    }

    [Fact]
    public async Task MatchingRelativeLinksAndLegacyDllSurviveShaderFailure()
    {
        File.WriteAllText(Dll, "ReShade from crosire old");
        File.WriteAllText(Ini, UserIni);
        var relative = Path.GetRelativePath(Gac, Dll);
        File.CreateSymbolicLink(DllLink, relative);
        File.CreateSymbolicLink(IniLink, Ini);
        Assert.Equal(Name, AuxInstallService.FindGacReShadeDll(Game, Gac));
        await Assert.ThrowsAsync<IOException>(() => Install(finish: () => throw new IOException("shader sync failed")));
        Assert.Equal(relative, new FileInfo(DllLink).LinkTarget);
        Assert.Equal(Ini, new FileInfo(IniLink).LinkTarget);
        Assert.Equal("ReShade from crosire old", File.ReadAllText(DllLink));
        Assert.Equal(UserIni, File.ReadAllText(IniLink));
        Assert.Equal(2, Directory.GetFiles(Game).Length);
        NoScratch();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UpgradeAndRemovalRespectExistingIniAndUnrelatedDxgi(bool locked)
    {
        var old = Path.Combine(Game, "dxgi.dll");
        File.WriteAllText(old, "ReShade from crosire not linked");
        File.WriteAllText(Ini, UserIni);
        await Install(!locked);
        if (locked) Assert.Equal(UserIni, File.ReadAllText(IniLink));
        else Assert.Contains(Game, File.ReadAllText(IniLink));
        File.WriteAllText(Source, "ReShade from crosire build 2");
        await Install(!locked, updateOnly: true);
        Assert.Equal(File.ReadAllText(Source), File.ReadAllText(DllLink));
        Remove(!locked);
        Assert.Empty(Directory.GetFileSystemEntries(Gac));
        Assert.Equal(UserIni, File.ReadAllText(Ini));
        Assert.Equal("ReShade from crosire not linked", File.ReadAllText(old));
        Assert.Equal(2, Directory.GetFiles(Game).Length);
        NoScratch();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LockedFilePreventsInstallAndRemovalThenRetrySucceeds(bool lockDll)
    {
        await Install();
        using (File.Open(lockDll ? Dll : Ini, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.ThrowsAny<IOException>(() => Remove());
            await Assert.ThrowsAnyAsync<IOException>(() => Install());
            Assert.Equal(Dll, new FileInfo(DllLink).LinkTarget);
            Assert.Equal(Ini, new FileInfo(IniLink).LinkTarget);
        }
        Assert.Equal(File.ReadAllText(Source), File.ReadAllText(DllLink));
        Remove();
        Assert.Empty(Directory.GetFileSystemEntries(Game));
        Assert.Empty(Directory.GetFileSystemEntries(Gac));
    }

    [Fact]
    public async Task MissingLinkCanBeRepairedOnlyWithAnIntactReceipt()
    {
        await Install();
        File.Delete(DllLink);
        await Assert.ThrowsAsync<ReShadeInstallRefusedException>(() => Install(updateOnly: true));
        await Install();
        Assert.Equal(Dll, new FileInfo(DllLink).LinkTarget);
        File.Delete(DllLink);
        File.Delete(Path.Combine(Game, ".rhi-gac.json"));
        await Assert.ThrowsAsync<ReShadeInstallRefusedException>(() => Install());
        Assert.False(File.Exists(DllLink));
        Assert.Equal(File.ReadAllText(Source), File.ReadAllText(Dll));
    }

    [Fact]
    public async Task SameSizeDllReplacementWithReShadeMarkersIsPreserved()
    {
        await Install();
        File.WriteAllText(Dll, "ReShade from crosire build 2");
        Assert.Throws<ReShadeInstallRefusedException>(() => Remove());
        await Assert.ThrowsAsync<ReShadeInstallRefusedException>(() => Install());
        Assert.Equal("ReShade from crosire build 2", File.ReadAllText(DllLink));
        Assert.Equal(Ini, new FileInfo(IniLink).LinkTarget);
    }

    [Fact]
    public async Task MatchingDanglingLinkReusedThenChangedIniKeptOnRemoval()
    {
        File.CreateSymbolicLink(DllLink, Dll);
        await Install();
        File.WriteAllText(Ini, UserIni);
        Remove();
        Assert.Equal(UserIni, File.ReadAllText(Ini));
        Assert.Empty(Directory.GetFileSystemEntries(Gac));
        Assert.Equal(Ini, Assert.Single(Directory.GetFiles(Game)));
    }
}
