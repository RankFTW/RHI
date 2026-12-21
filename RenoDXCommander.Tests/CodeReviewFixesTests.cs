using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RHI.DropHelper;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>Fixes from the December 2026 code review: files that could be lost, failures that were hidden.</summary>
public class CodeReviewFixesTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("rhi-review-").FullName;
    private string P(string name) => Path.Combine(_dir, name);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); }
        catch (IOException) { /* temp folder; ignore */ }
    }

    // ── Drop helper ───────────────────────────────────────────────────────────

    [Fact]
    public void Drop_FileAlreadyInTheWatchFolder_IsKept_AndAnnounced()
    {
        File.WriteAllText(P("renodx-x.addon64"), "mod");
        using var watcher = new FileSystemWatcher(_dir) { NotifyFilter = NotifyFilters.FileName };
        using var seen = new ManualResetEventSlim();
        watcher.Renamed += (_, e) => { if (e.Name == "renodx-x.addon64") seen.Set(); };
        watcher.EnableRaisingEvents = true;
        var noted = new List<string>();

        var saved = DropFiles.Save(P("renodx-x.addon64"), _dir, noted.Add);

        Assert.Equal(P("renodx-x.addon64"), saved);
        Assert.Equal("mod", File.ReadAllText(saved));
        Assert.Equal(new[] { saved }, noted);
        Assert.Single(Directory.GetFiles(_dir));
        Assert.True(seen.Wait(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public void Drop_FileInUse_StaysWhereItIs()
    {
        File.WriteAllText(P("a.zip"), "mod");
        using (File.Open(P("a.zip"), FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.ThrowsAny<IOException>(() => DropFiles.Save(P("a.zip"), _dir, _ => { }));
        Assert.Equal("mod", File.ReadAllText(P("a.zip")));
    }

    [Fact]
    public void Drop_OtherFileOfThatName_IsNotReplaced()
    {
        var from = Directory.CreateDirectory(P("from")).FullName;
        File.WriteAllText(Path.Combine(from, "a.zip"), "new");
        File.WriteAllText(P("a.zip"), "mine");

        Assert.Equal(P("a (1).zip"), DropFiles.Save(Path.Combine(from, "a.zip"), _dir, _ => { }));
        Assert.Equal(P("a (2).zip"), DropFiles.Save(Encoding.UTF8.GetBytes("link"), "a.zip", _dir, _ => { }));
        Assert.Equal(P("a.zip"), DropFiles.Save(Encoding.UTF8.GetBytes("mine"), "a.zip", _dir, _ => { }));

        Assert.Equal("mine", File.ReadAllText(P("a.zip")));
        Assert.Equal("new", File.ReadAllText(P("a (1).zip")));
        Assert.Equal("new", File.ReadAllText(Path.Combine(from, "a.zip")));
    }

    // ── OptiScaler uninstall ──────────────────────────────────────────────────

    [Fact]
    public void OptiScaler_ManifestWithoutFiles_IsNotAFileList()
    {
        Assert.False(OptiScalerService.HasOptiScalerFileList(null));
        Assert.False(OptiScalerService.HasOptiScalerFileList(new RhiInstallManifest { NrMethod = "x" }));
        Assert.True(OptiScalerService.HasOptiScalerFileList(new RhiInstallManifest { Files = ["libxess.dll"] }));
    }

    // ── DXVK ──────────────────────────────────────────────────────────────────

    [Fact]
    public void Dxvk_FailedInstall_PutsEverythingBack()
    {
        File.WriteAllText(P("dxgi.dll.original"), "game");
        File.WriteAllText(P("dxgi.dll"), "dxvk");
        File.WriteAllText(P("d3d11.dll"), "someone else's"); // there before, not backed up
        var undo = new DxvkService.StandardInstallUndo([], ["dxgi.dll"]);
        undo.NoteDeploying(P("d3d11.dll"));
        undo.NoteDeploying(P("d3d10core.dll"));
        File.WriteAllText(P("d3d10core.dll"), "dxvk");

        DxvkService.UndoStandardFiles(_dir, undo);

        Assert.Equal("game", File.ReadAllText(P("dxgi.dll")));
        Assert.False(File.Exists(P("dxgi.dll.original")));
        Assert.Equal("someone else's", File.ReadAllText(P("d3d11.dll")));
        Assert.False(File.Exists(P("d3d10core.dll")));
    }

    [Fact]
    public void Dxvk_ForeignConf_IsBackedUpOnce()
    {
        var conf = P("dxvk.conf");
        Assert.False(DxvkService.BackupForeignConf(conf, null));
        File.WriteAllText(conf, "mine");
        Assert.False(DxvkService.BackupForeignConf(conf, new DxvkInstalledRecord { DeployedConf = true })); // RHI's own
        Assert.True(DxvkService.BackupForeignConf(conf, null));
        File.WriteAllText(conf, "other");
        Assert.False(DxvkService.BackupForeignConf(conf, null));
        Assert.Equal("mine", File.ReadAllText(conf + ".original"));
    }

    // ── State files ───────────────────────────────────────────────────────────

    [Fact]
    public void SafeMode_UnreadableOnce_KeepsItsList()
    {
        var state = P("safe_mode.json");
        File.WriteAllText(state, """[{"GameName":"A","Store":"Steam","InstallPath":"C:\\Games\\A","Files":[]}]""");
        var safe = new SafeModeService(state);
        using (File.Open(state, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.False(safe.AnyActive);
            var game = Directory.CreateDirectory(P("game")).FullName;
            Assert.NotNull(safe.TurnOn("B", "Steam", game, [])); // refused: its record couldn't be saved
        }
        Assert.Equal("A", Assert.Single(safe.GetAll()).GameName);
        Assert.Equal("A", Assert.Single(new SafeModeService(state).GetAll()).GameName);
    }

    [Fact]
    public void LaunchSessions_DamagedFile_ComesBackFromBackup()
    {
        var path = P("launch_sessions.json");
        var store = new LaunchSessionStore(path);
        store.Add(new LaunchSession { GameName = "A", Store = "Steam", InstallPath = @"C:\A" });
        store.Add(new LaunchSession { GameName = "B", Store = "Steam", InstallPath = @"C:\B" });
        File.WriteAllText(path, "{ broken");
        Assert.Equal("A", Assert.Single(new LaunchSessionStore(path).GetAll()).GameName);
    }

    // ── Suspend ───────────────────────────────────────────────────────────────

    [Fact]
    public void Resume_ProcessStillThere_CountsAsFrozen()
    {
        using var me = Process.GetCurrentProcess();
        var alive = new SuspendedProcessInfo(me.Id, me.StartTime.ToUniversalTime().Ticks);
        SuspendedGameEntry Entry(SuspendedProcessInfo p) => new("A|Steam", "A", "Steam", DateTime.UtcNow, [p], []);
        Assert.True(GameSuspendService.StillFrozen(Entry(alive), resumed: 0));
        Assert.False(GameSuspendService.StillFrozen(Entry(alive), resumed: 1));
        Assert.False(GameSuspendService.StillFrozen(Entry(new(999999, 1)), resumed: 0));
    }

    // ── Admin scripts ─────────────────────────────────────────────────────────

    /// <summary>Runs the script the way the elevated helper does, but without elevation.</summary>
    private static int RunScript(string body)
    {
        using var script = ElevatedScript.Write(body);
        using var p = Process.Start(new ProcessStartInfo("powershell.exe", ElevatedScript.ArgumentsFor(script.Path)) { UseShellExecute = false, CreateNoWindow = true })!;
        Assert.True(p.WaitForExit(30_000));
        return p.ExitCode;
    }

    [Fact]
    public void ElevatedScript_KeepsSpecialCharacters()
    {
        const string name = "Ragnarök™ ® Assassin's Creed’s 日本";
        var codes = string.Join(",", name.Select(c => (int)c));
        Assert.Equal(0, RunScript($"$n = {ElevatedScript.Quote(name)}\nif ((($n.ToCharArray() | ForEach-Object {{ [int]$_ }}) -join ',') -ne '{codes}') {{ exit 7 }}"));
    }

    [Fact]
    public void ElevatedScript_ErrorsAreNotSuccess()
    {
        Assert.Equal(ElevatedScript.Error, RunScript("Add-Type -Path 'C:\\nope\\missing.dll'"));
        Assert.Equal(ElevatedScript.ProfileNotFound, RunScript("exit 2"));
    }

    [Fact]
    public void DriverScripts_AreValidPowerShell()
    {
        const string name = "Assassin's Creed™";
        foreach (var body in new[]
        {
            DlssPresetService.BuildDwordScript(name, (0x0005F543u, 2u), (0x10835000u, 1u)),
            DlssPresetService.BuildReBarScript(@"C:\O'Brien\NvAPIWrapper.dll", name, 1, 0),
        })
        {
            Assert.Contains("'Assassin''s Creed™'", body);
            using var script = ElevatedScript.Write(body);
            Assert.Equal(0, RunScript($"$e = $null\n[void][System.Management.Automation.Language.Parser]::ParseFile({ElevatedScript.Quote(script.Path)}, [ref]$null, [ref]$e)\nif ($e.Count -ne 0) {{ exit 9 }}"));
        }
    }

    [Fact]
    public void GuardedTempFile_CantBeSwapped_AndIsRemoved()
    {
        string path;
        using (var file = new GuardedTempFile("a.ps1", [1, 2, 3]))
        {
            path = file.Path;
            Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(path));
            Assert.ThrowsAny<IOException>(() => File.WriteAllText(path, "evil"));
            Assert.ThrowsAny<IOException>(() => File.Delete(path));
            Assert.ThrowsAny<IOException>(() => File.Move(path, path + "x"));
            Assert.ThrowsAny<IOException>(() => Directory.Move(Path.GetDirectoryName(path)!, Path.GetDirectoryName(path) + "x"));
        }
        Assert.False(Directory.Exists(Path.GetDirectoryName(path)));
    }

    // ── Forwarding pipe ───────────────────────────────────────────────────────

    [Fact]
    public async Task Pipe_ReadsOneLine_AndRefusesTooMuch()
    {
        Task<string?> Read(string s) => SingleInstanceService.ReadMessageAsync(
            new MemoryStream(Encoding.UTF8.GetBytes(s)), TimeSpan.FromSeconds(5), CancellationToken.None);
        Assert.Equal("--launch:Ragnarök", await Read("--launch:Ragnarök\r\nrest"));
        Assert.Equal("--activate", await Read("--activate"));
        Assert.Null(await Read("\n"));
        Assert.Null(await Read(new string('x', SingleInstanceService.MaxMessageBytes + 5000)));
    }

    [Fact]
    public async Task Pipe_LocalClientConnects_SilentClientTimesOut()
    {
        var name = "rhi-test-" + Guid.NewGuid().ToString("N");
        using var server = NamedPipeServerStreamAcl.Create(name, PipeDirection.InOut, 2, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous, 0, 0, SingleInstanceService.BuildSecurity());
        using var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
        await Task.WhenAll(server.WaitForConnectionAsync(), client.ConnectAsync(5000));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            SingleInstanceService.ReadMessageAsync(server, TimeSpan.FromMilliseconds(200), CancellationToken.None));
    }
}
