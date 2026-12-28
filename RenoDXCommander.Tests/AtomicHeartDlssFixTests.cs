using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using Xunit;
using Fake = RenoDXCommander.Tests.InstallFolderMigrationTests.FakeStore;

namespace RenoDXCommander.Tests;

public class AtomicHeartDlssFixTests
{
    [Theory]
    [InlineData("Atomic Heart", true)]
    [InlineData("atomicheart", true)]
    [InlineData("ATOMIC HEART", true)]
    [InlineData("Atomic Heart Demo", false)]
    [InlineData("Control", false)]
    public void OnlyAtomicHeart(string name, bool expected)
        => Assert.Equal(expected, MainViewModel.IsAtomicHeart(name));

    [Fact]
    public void KeepsGlobalsAndExistingPicksWithoutDuplicatingTheFix()
    {
        List<string> global = ["Global tool"];
        List<string> own = ["My add-on", "Global tool"];
        var picks = MainViewModel.DlssFixExtras(own, global, "DLSS Fix");
        Assert.Equal(new[] { "My add-on", "DLSS Fix" }, picks);
        Assert.Equal(picks, MainViewModel.DlssFixExtras(picks, global, "DLSS Fix"));
        Assert.Equal(new[] { "Global tool", "My add-on", "DLSS Fix" },
            ReShadeModes.ResolveAddons(ReShadeModes.GlobalSelect, picks, global));
        Assert.Empty(MainViewModel.DlssFixExtras(null, ["DLSS Fix"], "DLSS Fix"));
        Assert.Single(global);
        Assert.Equal(2, own.Count);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task StagesOnlyWhenMissingAndChecksDownload(bool ready, bool succeeds)
    {
        var service = Fake.Create<IAddonPackService>(out var fake);
        var fix = new AddonEntry("renodx-dlssfix", "DLSS Fix", null, null, null, null, null, null);
        fake.Handlers["get_AvailablePacks"] = _ => new[] { fix };
        fake.Handlers["IsDownloaded"] = _ => ready;
        bool downloaded = false;
        fake.Handlers["DownloadAddonAsync"] = args =>
        {
            Assert.Same(fix, args![0]);
            downloaded = true;
            ready = succeeds;
            return Task.CompletedTask;
        };
        bool needed = !ready;
        if (succeeds) Assert.Equal("DLSS Fix", await MainViewModel.StageDlssFixAsync(service, () => Task.FromResult(true)));
        else await Assert.ThrowsAsync<IOException>(() => MainViewModel.StageDlssFixAsync(service, () => Task.FromResult(true)));
        Assert.Equal(needed, downloaded);
    }

    [Fact]
    public async Task DecliningOrMissingDialogDoesNotEvenLookUpThePackage()
    {
        var service = Fake.Create<IAddonPackService>(out var fake);
        Assert.Null(await MainViewModel.StageDlssFixAsync(service, null));
        var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = MainViewModel.StageDlssFixAsync(service, () => answer.Task);
        Assert.False(pending.IsCompleted);
        Assert.Empty(fake.Calls);
        answer.SetResult(false);
        Assert.Null(await pending);
        Assert.Empty(fake.Calls);
    }

    [Fact]
    public void ExistingIniProcessUsesRealInterposerAndPreservesOtherEarlyLoadEntries()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var folder = root.FullName;
            var ini = Path.Combine(folder, "reshade.ini");
            File.WriteAllText(ini, "[ADDON]\r\nAddonPath=addons\r\nLoadFromDllMain=other.addon64\r\n[GENERAL]\r\nKeep=1\r\n");
            string Create(string name)
            {
                string file = Path.Combine(folder, name);
                File.WriteAllText(file, "fixture");
                return file;
            }
            var card = new GameCardViewModel { GameName = "Atomic Heart", InstallPath = folder,
                DlssDetection = new() { DlssPath = Create("nvngx_dlss.dll") } };
            var detector = Fake.Create<IDlssStreamlineService>(out var fake);
            var log = Fake.Create<ICrashReporter>(out _);
            string common = Create("sl.common.dll");
            string interposer = Create("sl.interposer.dll");
            fake.Handlers["Detect"] = _ => new DlssDetectionResult
            {
                DlssPath = card.DlssDetection.DlssPath, StreamlineFolder = folder, StreamlineInterposerPath = common
            };
            for (int i = 0; i < 2; i++)
                MainViewModel.ApplyOrRemoveDlssFixIni(card, ["DLSS Fix"], detector, log);
            Assert.False(MainViewModel.DlssFixConfigured(folder));
            root.CreateSubdirectory("addons");
            Create("addons/renodx-dlssfix.addon64");
            Assert.True(MainViewModel.DlssFixConfigured(folder));
            var data = AuxInstallService.ParseIni(File.ReadAllLines(ini));
            Assert.Equal("other.addon64,renodx-dlssfix.addon64", data["ADDON"]["LoadFromDllMain"]);
            Assert.Equal(interposer, data["RENODX-DLSSFIX"]["StreamlinePath"]);
            Assert.Equal(card.DlssDetection.DlssPath, data["RENODX-DLSSFIX"]["DLSSPath"]);
            Assert.Equal("1", data["GENERAL"]["Keep"]);
        }
        finally { root.Delete(true); }
    }
}
