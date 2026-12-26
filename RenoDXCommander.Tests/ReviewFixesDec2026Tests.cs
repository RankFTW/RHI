extern alias cli;

using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>The fixes from the code review of 26 Dec 2026.</summary>
public class ReviewFixesDec2026Tests
{
    // ── Library saves ──

    [Fact]
    public void NewestOnlyWriter_WritesTheLastSnapshot_AndNeverLeavesFlushWaiting()
    {
        // The old loop got stuck about once in 6,000 double saves
        string? written = null;
        var writer = new NewestOnlyWriter<string>(s => written = s, _ => { });
        for (int i = 0; i < 60_000; i++)
        {
            writer.Queue($"{i}a");
            if (i % 3 == 0) Thread.SpinWait(i % 400);
            writer.Queue($"{i}b");
            Assert.True(writer.Flush(TimeSpan.FromSeconds(20)), $"round {i}");
            Assert.Equal($"{i}b", written);
        }
    }

    [Fact]
    public async Task NewestOnlyWriter_OneAtATime_FromManyThreads()
    {
        int running = 0, overlaps = 0, writes = 0;
        var writer = new NewestOnlyWriter<object>(_ =>
        {
            if (Interlocked.Increment(ref running) > 1) Interlocked.Increment(ref overlaps);
            Interlocked.Increment(ref writes);
            Thread.SpinWait(200);
            Interlocked.Decrement(ref running);
        }, _ => { });
        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => { for (int i = 0; i < 5_000; i++) writer.Queue(new object()); })));
        Assert.True(writer.Flush(TimeSpan.FromSeconds(20)));
        Assert.Equal(0, overlaps);
        Assert.InRange(writes, 1, 40_000);
    }

    [Fact]
    public void NewestOnlyWriter_FlushGivesUp_AndAFailedWriteDoesntStopTheNext()
    {
        using var gate = new ManualResetEventSlim();
        var errors = new List<string>();
        var done = new List<string>();
        var writer = new NewestOnlyWriter<string>(s =>
        {
            if (s == "slow") gate.Wait();
            if (s == "bad") throw new IOException("disk");
            done.Add(s);
        }, ex => errors.Add(ex.Message));
        writer.Queue("slow");
        Assert.False(writer.Flush(TimeSpan.FromMilliseconds(100)));
        gate.Set();
        Assert.True(writer.Flush(TimeSpan.FromSeconds(20)));
        writer.Queue("bad");
        Assert.True(writer.Flush(TimeSpan.FromSeconds(20)));
        writer.Queue("good");
        Assert.True(writer.Flush(TimeSpan.FromSeconds(20)));
        Assert.Equal(new[] { "disk" }, errors);
        Assert.Equal(new[] { "slow", "good" }, done);
    }

    // ── Custom render scale box ──

    [Fact]
    public void RenderScaleBox_AppliesEveryEdit_AndEachOnlyOnce()
    {
        var box = new RenderScaleInput(0);
        Assert.Equal(50u, box.Enter("50"));
        Assert.Null(box.Leave("50"));         // the focus loss Enter causes
        Assert.Equal(60u, box.Enter("60"));   // the second edit did nothing before
        Assert.Null(box.Leave("60"));
        Assert.Equal(70u, box.Leave("70"));   // typed, then clicked elsewhere
        Assert.Null(box.Leave("70"));
        Assert.Equal(70u, box.Leave("7"));    // invalid keeps the last one
        Assert.Equal("70", box.Cancel());
        Assert.Null(box.Leave("70"));
        Assert.Equal(70u, box.Applied);
        Assert.Equal(0u, box.Enter("abc"));   // Enter on anything else = Off
        Assert.Null(box.Leave("abc"));
        Assert.Equal("", box.Cancel());
        Assert.Equal(33u, box.Enter("33"));
    }

    // ── DLSS Quick Apply ──

    private static DlssQuickApply.Part Sr(bool canChange = true, string version = "310.9.16", bool wantsOverride = false, string? path = @"C:\g\nvngx_dlss.dll")
        => new("dlss", path, canChange, version, wantsOverride);

    [Theory]
    [InlineData("1.0.13.0", true)]
    [InlineData("1.", true)]
    [InlineData("310.1.0", false)]
    [InlineData("2.3.1", false)]
    [InlineData(null, false)]
    public void QuickApply_KnowsVersion1(string? version, bool expected) => Assert.Equal(expected, DlssQuickApply.IsVersion1(version));

    [Fact]
    public void QuickApply_LeavesVersion1Alone()
    {
        Assert.False(DlssQuickApply.SwapsDll(Sr(canChange: false), overrideActive: false));
        Assert.Null(DlssQuickApply.OverrideChange(Sr(canChange: false, wantsOverride: true), active: false));
        Assert.Null(DlssQuickApply.OverrideChange(Sr(canChange: false), active: true));
    }

    [Fact]
    public void QuickApply_OverrideAndVersion()
    {
        Assert.True(DlssQuickApply.OverrideChange(Sr(wantsOverride: true), active: false));
        Assert.False(DlssQuickApply.SwapsDll(Sr(wantsOverride: true), overrideActive: true)); // the driver supplies the DLL
        Assert.False(DlssQuickApply.OverrideChange(Sr(), active: true)!.Value);               // a default version turns it off
        Assert.Null(DlssQuickApply.OverrideChange(Sr(version: ""), active: true));            // no default: left on
        Assert.Null(DlssQuickApply.OverrideChange(Sr(), active: false));
        Assert.True(DlssQuickApply.SwapsDll(Sr(), overrideActive: false));
        Assert.True(DlssQuickApply.SwapsDll(Sr(version: "Custom"), overrideActive: false));
        Assert.False(DlssQuickApply.SwapsDll(Sr(version: ""), overrideActive: false));
        Assert.False(DlssQuickApply.SwapsDll(Sr(path: null), overrideActive: false));
    }

    [Fact]
    public void QuickApply_ForceReachesRhi()
    {
        var parsed = PipeCommandWithForce();
        Assert.Equal("true", parsed.Options!["force"]);
        static cli::RenoDXCommander.Services.ControlRequest PipeCommandWithForce() => cli::RHI.Cli.PipeCommand.Parse(["dlss", "quick-apply", "Control", "--force"]).Request!;
    }

    // ── Commands ──

    [Theory]
    [InlineData("suspend")] // written, but RHI answered "Unknown command"
    [InlineData("resume")]
    [InlineData("hide")]
    [InlineData("mods-back")]
    public void GameCommands_AreAccepted(string action)
    {
        var request = cli::RHI.Cli.PipeCommand.Parse(["game", action, "Control"]).Request;
        Assert.True(MainWindow.IsExpandedGameCommand(request!.Command));
    }

    // ── Profile caches ──

    [Fact]
    public async Task ProfileCacheChanges_DontWaitForAScan()
    {
        var svc = new DlssPresetService();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        using (await DlssPresetService.HoldSessionLockForTestsAsync())
        {
            watch.Restart();
            svc.ApplyManifestProfileConfig(new RemoteManifest());
            svc.ForgetProfileName("NoSuchGame");
            Assert.True(watch.ElapsedMilliseconds < 1_000, $"{watch.ElapsedMilliseconds} ms");
            Assert.Equal(2, svc.WaitingCacheChangesForTests);
        }
        svc.ForgetProfileName("NoSuchGame2"); // the next one applies them all, in order
        Assert.Equal(0, svc.WaitingCacheChangesForTests);
    }

    // ── MFG Unlock updates ──

    [Fact]
    public void MfgUnlock_ALockedGameDoesntStopTheOthers()
    {
        var tried = new List<string>();
        int updated = MfgUnlockService.UpdateEach(["a", "running", "denied", "b", "current"], p =>
        {
            tried.Add(p);
            if (p == "running") throw new IOException("in use");
            if (p == "denied") throw new UnauthorizedAccessException("no");
            return p != "current";
        });
        Assert.Equal(2, updated);
        Assert.Equal(5, tried.Count);
    }

    // ── Freeze detector ──

    [Fact]
    public async Task Probe_TimesOutWithoutAnUnobservedException()
    {
        int unobserved = 0;
        void Count(object? s, UnobservedTaskExceptionEventArgs e)
        {
            if (e.Exception.InnerException is TimeoutException) Interlocked.Increment(ref unobserved);
        }
        TaskScheduler.UnobservedTaskException += Count;
        try
        {
            Assert.True(await MainViewModel.AnsweredAsync(Task.CompletedTask));
            for (int i = 0; i < 5; i++)
                Assert.False(await MainViewModel.AnsweredAsync(new TaskCompletionSource().Task, TimeSpan.FromMilliseconds(10)));
            for (int i = 0; i < 3; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); }
            Assert.Equal(0, unobserved);
        }
        finally { TaskScheduler.UnobservedTaskException -= Count; }
    }

    [Theory]
    [InlineData(0, 5_000_000, false)] // first tick
    [InlineData(1_000, 2_000, false)]
    [InlineData(1_000, 6_000, false)]
    [InlineData(1_000, 3_600_000, true)]
    public void Heartbeat_KnowsThePcSlept(long last, long now, bool slept) => Assert.Equal(slept, MainViewModel.SleptBetweenTicks(last, now));

    // ── Console lines ──

    private static List<ConsoleEntry> Lines(int from, int count) =>
        Enumerable.Range(from, count).Select(i => new ConsoleEntry($"{i}", ConsoleEntryKind.Log)).ToList();

    [Theory]
    [InlineData(10, 3, 3)]      // one by one
    [InlineData(2000, 500, 500)] // in one go
    [InlineData(100, 0, 40)]
    [InlineData(1990, 0, 2000)] // a reply longer than what's left
    [InlineData(5, 9, 2)]       // more dropped than shown
    public void ConsoleLines_KeepTheNewestInOrder(int start, int removed, int added)
    {
        const int max = 2000;
        var list = new ConsoleLineList();
        list.ReplaceAll(Lines(0, start));
        list.Shift(removed, Lines(start, added), max);
        var expected = Lines(0, start).Skip(removed).Concat(Lines(start, added)).TakeLast(max).Select(e => e.Text);
        Assert.Equal(expected, list.Select(e => e.Text));
    }

    [Fact]
    public void ConsoleLines_ABigChangeIsOneNotification()
    {
        var list = new ConsoleLineList();
        int told = 0;
        list.CollectionChanged += (_, _) => told++;
        list.Shift(0, Lines(0, 1500), 2000);
        Assert.Equal(1, told);
        list.Shift(1, Lines(1500, 1), 2000);
        Assert.Equal(3, told);
    }

    // ── Languages ──

    [Fact]
    public void Languages_CopiesNotKeptUpToDateAreRemoved()
    {
        var folder = Directory.CreateTempSubdirectory("rhi-lang-").FullName;
        try
        {
            foreach (var code in new[] { "de", "fr", "ja" })
            {
                File.WriteAllText(Path.Combine(folder, code + ".json"), "{}");
                File.WriteAllText(Path.Combine(folder, code + ".json.etag"), "x");
            }
            var kept = LanguageUpdateService.SelectCodesToSync(["de", "fr", "ja"], "de", new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "de", "fr" });
            LanguageUpdateService.RemoveOthers(folder, kept);
            Assert.Equal(new[] { "de.json", "de.json.etag", "ja.json", "ja.json.etag" }, Directory.GetFiles(folder).Select(f => Path.GetFileName(f)).Order());
        }
        finally { Directory.Delete(folder, true); }
    }
}
