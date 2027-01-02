extern alias cli;

using System.IO.Pipes;
using System.Text;
using System.Text.Json.Nodes;
using cli::RHI.Cli;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using Xunit;

namespace RenoDXCommander.Tests;

public class CaptureServiceTests
{
    [Theory]
    [InlineData("Performance", 1080, 60, 20, "hevc", "auto", "aac192")]
    [InlineData("Balanced", 1440, 60, 40, "av1", "auto", "aac192")]
    [InlineData("HighQuality", 0, 60, 80, "av1", "auto", "flac")]
    [InlineData("Ultra", 0, 120, 120, "av1", "auto", "flac")]
    [InlineData("Sharing", 1080, 60, 12, "h264", "tonemap", "aac192")]
    public void CapturePreset_AppliesAndPersistsOnlyQualitySettings(string name, int height, int fps,
        int bitrate, string codec, string hdr, string audio)
    {
        var st = new SettingsViewModel
        {
            CaptureTarget = "desktop", CaptureColorRange = "full", CaptureReplaySeconds = 90,
            CaptureAudioEnabled = false, CaptureMicEnabled = true, CaptureMaxFileSizeMb = 99,
            CaptureOutputFolder = "Clips", CaptureRecordHotkey = "80,0,0,1",
        };
        st.ApplyCapturePreset(name);
        Assert.Equal(name, st.CapturePreset);
        Assert.Equal((height, fps, bitrate, codec, hdr, audio, "limited"),
            (st.CaptureMaxHeight, st.CaptureFps, st.CaptureBitrateMbps, st.CaptureCodec,
             st.CaptureHdrMode, st.CaptureAudioQuality, st.CaptureColorRange));
        Assert.Equal(("desktop", 90, false, true, 99, "Clips", "80,0,0,1"),
            (st.CaptureTarget, st.CaptureReplaySeconds, st.CaptureAudioEnabled, st.CaptureMicEnabled,
             st.CaptureMaxFileSizeMb, st.CaptureOutputFolder, st.CaptureRecordHotkey));
        var saved = new Dictionary<string, string>();
        st.SaveSettingsToDict(saved);
        var loaded = new SettingsViewModel();
        loaded.LoadSettingsFromDict(saved);
        Assert.Equal(name, loaded.CapturePreset);
        loaded.CaptureMicEnabled = false;
        Assert.Equal(name, loaded.CapturePreset);
        loaded.CaptureBitrateMbps = 35;
        Assert.Equal("Custom", loaded.CapturePreset);
        loaded.ApplyCapturePreset("Custom");
        Assert.Equal(35, loaded.CaptureBitrateMbps);
    }

    [Fact]
    public void CapturePreset_DefaultsOnlyNewInstallationsToBalanced()
    {
        var st = new SettingsViewModel();
        Assert.Equal(("Balanced", "av1", 1440), (st.CapturePreset, st.CaptureCodec, st.CaptureMaxHeight));
        st.LoadSettingsFromDict(new() { ["CaptureBitrateMbps"] = "100", ["CaptureFps"] = "120" });
        Assert.Equal(("Custom", "hevc", 0, 100, 120),
            (st.CapturePreset, st.CaptureCodec, st.CaptureMaxHeight, st.CaptureBitrateMbps, st.CaptureFps));
    }

    [Fact]
    public void CapturePreset_FallsBackWithoutOverridingManualOrSharingChoices()
    {
        var preferred = new CaptureStartOptions(Codec: "av1", Preset: "Balanced");
        var caps = new CaptureCapabilities("", "", ["hevc", "h264"], true, false, true);
        Assert.Equal("hevc", CapturePresets.ResolveEncoder(preferred, caps).Codec);
        var sdr = caps with { Codecs = ["h264"], Hdr10Supported = false };
        Assert.Equal(preferred with { Codec = "h264", HdrMode = "tonemap" },
            CapturePresets.ResolveEncoder(preferred, sdr));
        var manual = preferred with { Preset = "Custom" };
        Assert.Equal(manual, CapturePresets.ResolveEncoder(manual, sdr));
        var sharing = preferred with { Codec = "h264", Preset = "Sharing", HdrMode = "tonemap" };
        Assert.Equal(sharing, CapturePresets.ResolveEncoder(sharing, caps));
    }

    [Fact]
    public async Task ClipboardOnlySnip_CreatesBottomUpWindowsBitmap()
    {
        // Two red pixels above two blue pixels, with no backing file.
        var png = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAIAAAD91JpzAAAAEUlEQVR4nGP4z8AARAxg8j8AG/ID/fPnS7EAAAAASUVORK5CYII=");
        var dib = await CaptureClipboardHelper.BuildDibAsync(png);
        Assert.Equal(56, dib.Length);
        Assert.Equal(40, BitConverter.ToInt32(dib, 0));
        Assert.Equal(2, BitConverter.ToInt32(dib, 4));
        Assert.Equal(2, BitConverter.ToInt32(dib, 8));
        Assert.Equal(32, BitConverter.ToInt16(dib, 14));
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, dib[40..44]);
        Assert.Equal(new byte[] { 0, 0, 255, 255 }, dib[48..52]);
    }

    [Theory]
    [InlineData("desktop", "Borderlands® 4", 42, "Borderlands® 4", 0)]
    [InlineData("desktop", "Borderlands® 4", 0, "Borderlands® 4", 0)]
    [InlineData("auto", "Borderlands® 4", 42, "Borderlands® 4", 42)]
    [InlineData("desktop", null, 0, "Desktop", 0)]
    [InlineData("auto", null, 0, "Desktop", 0)]
    public void CaptureTarget_SeparatesOutputFolderFromWindow(string target, string? game, long hwnd,
        string folder, long expectedHwnd)
    {
        var resolved = CaptureProtocol.ResolveTarget(target, game, hwnd);
        Assert.Equal(expectedHwnd, resolved.Hwnd);
        var root = Path.Combine(Path.GetTempPath(), "rhi-cap-root");
        foreach (bool replay in new[] { false, true })
        {
            var path = CaptureProtocol.BuildOutputPath(root, resolved.GameName, replay);
            Assert.Equal(Path.Combine(root, folder), Path.GetDirectoryName(path));
        }
        foreach (bool snip in new[] { false, true })
        {
            var grouped = CaptureProtocol.BuildScreenshotPath(root, resolved.GameName, perGame: true, isSnip: snip);
            Assert.Equal(Path.Combine(root, folder), Path.GetDirectoryName(grouped));
            var flat = CaptureProtocol.BuildScreenshotPath(root, resolved.GameName, perGame: false, isSnip: snip);
            Assert.Equal(root, Path.GetDirectoryName(flat));
            Assert.StartsWith(folder + "_", Path.GetFileName(flat));
        }
    }

    [Fact]
    public void CaptureProtocol_SanitizeAndOutputPath()
    {
        Assert.Equal("Desktop", CaptureProtocol.SanitizeName(null));
        Assert.Equal("Desktop", CaptureProtocol.SanitizeName("   "));
        Assert.Equal("Cyberpunk 2077", CaptureProtocol.SanitizeName("Cyberpunk: 2077"));
        Assert.Equal(
            AuxInstallService.SanitizeDirectoryName("The Chronicles of Myrtana: Archolos"),
            CaptureProtocol.SanitizeName("The Chronicles of Myrtana: Archolos"));

        var root = Path.Combine(Path.GetTempPath(), "rhi-cap-root");
        var ts = new DateTime(2026, 12, 29, 10, 15, 30);
        var rec = CaptureProtocol.BuildOutputPath(root, "Control", isReplay: false, ts);
        Assert.Equal(Path.Combine(root, "Control", "Control_2026-12-29_10-15-30.mp4"), rec);

        var rep = CaptureProtocol.BuildOutputPath(root, "Control", isReplay: true, ts);
        Assert.Equal(Path.Combine(root, "Control", "Control_Replay_2026-12-29_10-15-30.mp4"), rep);

        var snip = CaptureProtocol.BuildOutputPath(root, "Desktop", isReplay: false, ts, isSnip: true);
        Assert.Equal(Path.Combine(root, "Desktop", "Desktop_Snip_2026-12-29_10-15-30.mp4"), snip);

        var shot = CaptureProtocol.BuildScreenshotPath(root, "Control", perGame: true, isSnip: true, timestamp: ts);
        Assert.Equal(Path.Combine(root, "Control", "Control_Snip_2026-12-29_10-15-30.png"), shot);

        Assert.Equal(CaptureProtocol.TargetDesktop, CaptureProtocol.NormalizeTarget("desktop"));
        Assert.Equal(CaptureProtocol.TargetAuto, CaptureProtocol.NormalizeTarget("anything"));

        // Verify default capture hotkey strings have the right modifier slots (vk,ctrl,shift,alt)
        var (rVk, rShift, rCtrl, rAlt) = HotkeyManager.ParseHotkeyString(SettingsViewModel.DefaultCaptureRegionRecordHotkey);
        Assert.Equal((120, true, false, true), (rVk, rShift, rCtrl, rAlt));
        var (sVk, sShift, sCtrl, sAlt) = HotkeyManager.ParseHotkeyString(SettingsViewModel.DefaultCaptureSnipImageHotkey);
        Assert.Equal((83, true, false, true), (sVk, sShift, sCtrl, sAlt));
    }

    [Fact]
    public void CaptureProtocol_EstimateReplayRamMb_ScalesReasonably()
    {
        Assert.Equal(0, CaptureProtocol.EstimateReplayRamMb(0, 40));
        int mb60 = CaptureProtocol.EstimateReplayRamMb(60, 40);
        Assert.InRange(mb60, 300, 400);
        Assert.True(CaptureProtocol.EstimateReplayRamMb(120, 40) > mb60);
    }

    [Fact]
    public void SettingsViewModel_CaptureSettingsRoundTrip()
    {
        var vm = new SettingsViewModel
        {
            CaptureEnabled = true,
            CaptureReplayEnabled = true,
            CaptureReplayOnlyInGame = false,
            CaptureReplaySeconds = 120,
            CaptureCodec = CaptureProtocol.CodecAv1,
            CaptureHdrMode = CaptureProtocol.HdrTonemap,
            CaptureFps = 120,
            CaptureMaxHeight = 1440,
            CaptureBitrateMbps = 80,
            CaptureMaxFileSizeMb = 99,
            CaptureMethod = CaptureProtocol.MethodDxgi,
            CaptureTarget = CaptureProtocol.TargetDesktop,
            CaptureReplayIndicator = false,
            CaptureRecordIndicator = false,
            CaptureIndicatorCorner = CaptureProtocol.CornerTopLeft,
            CaptureSoundEnabled = false,
            CaptureSaveSnipToDisk = false,
            CaptureOutputFolder = @"D:\Clips",
            CaptureIncludeCursor = true,
            CaptureAudioEnabled = false,
            CaptureAudioChannels = CaptureProtocol.AudioChannelsSurround,
            CaptureMicEnabled = true,
            CaptureMicDeviceId = "mic-1",
            CaptureSeparateMicTrack = false,
            CaptureRecordHotkey = "119,0,0,1",
            CaptureReplaySaveHotkey = "122,0,0,1",
            CaptureOverlayHotkey = "88,0,0,1",
            CaptureRegionRecordHotkey = "119,1,0,1",
            CaptureSnipImageHotkey = "82,1,0,1",
        };
        var dict = new Dictionary<string, string>();
        vm.SaveSettingsToDict(dict);

        var loaded = new SettingsViewModel();
        loaded.LoadSettingsFromDict(dict);

        Assert.True(loaded.CaptureEnabled);
        Assert.True(loaded.CaptureReplayEnabled);
        Assert.False(loaded.CaptureReplayOnlyInGame);
        Assert.Equal(120, loaded.CaptureReplaySeconds);
        Assert.Equal(CaptureProtocol.CodecAv1, loaded.CaptureCodec);
        Assert.Equal(CaptureProtocol.HdrTonemap, loaded.CaptureHdrMode);
        Assert.Equal(120, loaded.CaptureFps);
        Assert.Equal(1440, loaded.CaptureMaxHeight);
        Assert.Equal(80, loaded.CaptureBitrateMbps);
        Assert.Equal(99, loaded.CaptureMaxFileSizeMb);
        Assert.Equal(CaptureProtocol.MethodDxgi, loaded.CaptureMethod);
        Assert.Equal(CaptureProtocol.TargetDesktop, loaded.CaptureTarget);
        Assert.False(loaded.CaptureReplayIndicator);
        Assert.False(loaded.CaptureRecordIndicator);
        Assert.Equal(CaptureProtocol.CornerTopLeft, loaded.CaptureIndicatorCorner);
        Assert.False(loaded.CaptureSoundEnabled);
        Assert.False(loaded.CaptureSaveSnipToDisk);
        Assert.Equal(@"D:\Clips", loaded.CaptureOutputFolder);
        Assert.True(loaded.CaptureIncludeCursor);
        Assert.False(loaded.CaptureAudioEnabled);
        Assert.Equal(CaptureProtocol.AudioChannelsSurround, loaded.CaptureAudioChannels);
        Assert.Equal(CaptureProtocol.AudioChannelsStereo, CaptureProtocol.NormalizeAudioChannels("anything"));
        Assert.True(loaded.CaptureMicEnabled);
        Assert.Equal("mic-1", loaded.CaptureMicDeviceId);
        Assert.False(loaded.CaptureSeparateMicTrack);
        Assert.Equal("119,0,0,1", loaded.CaptureRecordHotkey);
        Assert.Equal("122,0,0,1", loaded.CaptureReplaySaveHotkey);
        Assert.Equal("88,0,0,1", loaded.CaptureOverlayHotkey);
        Assert.Equal("119,1,0,1", loaded.CaptureRegionRecordHotkey);
        Assert.Equal("82,1,0,1", loaded.CaptureSnipImageHotkey);
    }

    [Fact]
    public void CaptureMethod_RetiredDesktopDuplicationSelectionDoesNotOverrideDefault()
    {
        var settings = new SettingsViewModel();
        var saved = new Dictionary<string, string> { ["CaptureMethod"] = "dxgi" };
        settings.LoadSettingsFromDict(saved);
        Assert.Equal(CaptureProtocol.MethodAuto, settings.CaptureMethod);
        settings.SaveSettingsToDict(saved);
        Assert.DoesNotContain("CaptureMethod", saved.Keys);
    }

    [Theory]
    [InlineData("auto", "auto")]
    [InlineData("WGC", "wgc")]
    [InlineData(" dxgi ", "dxgi")]
    [InlineData("unknown", "auto")]
    public void CaptureMethod_NormalizesSavedValuesAndRecordingRequests(string value, string expected)
    {
        var settings = new SettingsViewModel();
        Assert.Equal("auto", settings.CaptureMethod);
        settings.LoadSettingsFromDict(new Dictionary<string, string> { ["CaptureMethodOverride"] = value });
        Assert.Equal(expected, settings.CaptureMethod);
        var request = new JsonObject();
        CaptureService.WriteStartOptions(request, new CaptureStartOptions(CaptureMethod: value));
        Assert.Equal(expected, request["captureMethod"]!.GetValue<string>());
    }

    [Fact]
    public void CaptureService_ParsesSessionPerformanceForLogsAndControlReplies()
    {
        var reply = JsonNode.Parse("""
            {"ok":true,"droppedFrames":2,
             "performance":{"captureMethod":"dxgi","requestedTarget":"region","captureTarget":"region",
                            "sourceFps":175,"dxgiCombinedFrames":9,
                            "wgcBatchedFrames":0,"wgcEqualTimestamps":0,"wgcRejectedFrames":0,"wgcSupersededFrames":0,
                            "wgcRetryHits":0,"wgcRetries":0,"wgcLongIntervals":0,"wgcMaxIntervalMs":0,"captureFps":57.5,"encodedFps":60,"missedFrames":2,"repeatedFrames":12,
                            "encoderStalls":0,"maxWriteMs":10.25,"queuePeakPercent":42,"worstFrameMs":33.3,
                            "maxArrivalGapMs":80,"maxPumpGapMs":7,"maxEncoderWaitMs":0,"longestHoldMs":83.3,"holdStartSec":5.5,
                            "holdPumpGapMs":3,"holdEncoderWaitMs":0,"gpuSamples":45,
                            "gpuBusyAvgPct":91.2,"gpuBusyPeakPct":100,"gpuEncodeAvgPct":14.6,"gpuEncodePeakPct":35,
                            "gpu3DAvgPct":77,"gpu3DPeakPct":98,"helper3DAvgPct":2,"helper3DPeakPct":4,"holdGpu3DPct":96,"holdHelper3DPct":3,
                            "helperGpuAvgPct":8,"helperGpuPeakPct":23,"holdGpuBusyPct":99.5,"holdGpuEncodePct":20,"holdHelperGpuPct":15}}
            """)!.AsObject();

        var result = CaptureService.ParseSaveResult(reply);
        Assert.Equal(2, result.DroppedFrames);
        Assert.True(JsonNode.DeepEquals(reply["performance"], result.Performance));
        Assert.Equal($" (session {result.Performance!.ToJsonString()})", CaptureService.FormatPerformance(result));
    }

    [Fact]
    public void CaptureService_ReportsWindowFallbackAndFiltersUnknownSourceFields()
    {
        var reply = JsonNode.Parse("""
            {"captureMethod":"wgc","requestedTarget":"window","captureTarget":"desktop","outputPath":"private"}
            """)!.AsObject();
        var source = CaptureService.ParseCaptureSource(reply);
        Assert.Equal("window", source["requestedTarget"]!.GetValue<string>());
        Assert.Equal("desktop", source["captureTarget"]!.GetValue<string>());
        Assert.Equal("wgc", source["captureMethod"]!.GetValue<string>());
        Assert.False(source.ContainsKey("outputPath"));
        Assert.Empty(CaptureService.ParseCaptureSource(new JsonObject()));
        Assert.Empty(CaptureService.ParseCaptureSource(JsonNode.Parse("""
            {"captureMethod":false,"requestedTarget":"auto","captureTarget":{}}
            """)!.AsObject()));
    }

    [Theory]
    [InlineData("""{"ok":true}""")]
    [InlineData("""{"ok":true,"performance":{"captureTarget":"bad","requestedTarget":true,"gpuSamples":"bad","gpuBusyPeakPct":[]}}""")]
    [InlineData("""{"ok":true,"performance":false}""")]
    [InlineData("""{"ok":true,"performance":{"missedFrames":"bad","extra":42}}""")]
    public void CaptureService_PerformanceIsOptional(string json)
    {
        var result = CaptureService.ParseSaveResult(JsonNode.Parse(json)!.AsObject());
        Assert.True(result.Ok);
        Assert.Null(result.Performance);
        Assert.Empty(CaptureService.FormatPerformance(result));
    }

    [Fact]
    public async Task CaptureService_MissingHelperReturnsGracefulError()
    {
        var missing = Path.Combine(Path.GetTempPath(), "rhi-missing-" + Guid.NewGuid().ToString("N"), "RHI.Capture.exe");
        using var svc = new CaptureService(missing, "RHI_Capture_Test_" + Guid.NewGuid().ToString("N"));
        Assert.False(svc.IsHelperAvailable);
        var res = await svc.StartRecordingAsync(Path.Combine(Path.GetTempPath(), "out.mp4"), new CaptureStartOptions());
        Assert.False(res.Ok);
        Assert.Equal("helper_missing", res.ErrorCode);
    }

    [Fact]
    public async Task CaptureService_PipeProtocolRoundTripAgainstMockServer()
    {
        var pipeName = "RHI_Capture_Test_" + Guid.NewGuid().ToString("N");
        var fakeHelper = Path.Combine(Path.GetTempPath(), "rhi-fake-cap-" + Guid.NewGuid().ToString("N") + ".exe");
        File.WriteAllText(fakeHelper, "");
        try
        {
            using var cts = new CancellationTokenSource(5000);
            var serverTask = Task.Run(async () =>
            {
                using var server = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                await server.WaitForConnectionAsync(cts.Token);
                var utf8 = new UTF8Encoding(false);
                using var reader = new StreamReader(server, utf8, false, 4096, leaveOpen: true);
                using var writer = new StreamWriter(server, utf8, 4096, leaveOpen: true) { AutoFlush = true, NewLine = "\n" };
                var reqLine = await reader.ReadLineAsync(cts.Token);
                var req = JsonNode.Parse(reqLine!)!.AsObject();
                Assert.Equal(1, req["v"]!.GetValue<int>());
                Assert.Equal("capabilities", req["cmd"]!.GetValue<string>());
                await writer.WriteLineAsync("{\"v\":1,\"ok\":true,\"gpuVendor\":\"NVIDIA\",\"gpuName\":\"RTX 5090\",\"codecs\":[\"hevc\",\"av1\",\"h264\"],\"hdr10Supported\":true,\"av1Hdr10Supported\":true,\"wgcBorderlessSupported\":true}");
            }, cts.Token);

            // Connect directly to our mock server (helper isn't launched because pipe already answers? Wait: ProbeCapabilitiesAsync auto-launches if !IsHelperRunning)
            // Verify SerializeRequest produces the exact v1 JSON line contract.
            var json = CaptureProtocol.SerializeRequest("capabilities");
            using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            await client.ConnectAsync(2000, cts.Token);
            var utf8Client = new UTF8Encoding(false);
            using var writerC = new StreamWriter(client, utf8Client, 4096, leaveOpen: true) { AutoFlush = true, NewLine = "\n" };
            using var readerC = new StreamReader(client, utf8Client, false, 4096, leaveOpen: true);
            await writerC.WriteLineAsync(json);
            var reply = JsonNode.Parse((await readerC.ReadLineAsync(cts.Token))!)!.AsObject();
            Assert.True(reply["ok"]!.GetValue<bool>());
            Assert.Equal("NVIDIA", reply["gpuVendor"]!.GetValue<string>());
            await serverTask;
        }
        finally
        {
            try { File.Delete(fakeHelper); } catch { }
        }
    }

    [Theory]
    [InlineData("status")]
    [InlineData("capabilities")]
    [InlineData("record-start")]
    [InlineData("record-stop")]
    [InlineData("replay-start")]
    [InlineData("replay-stop")]
    [InlineData("replay-save")]
    public void Cli_CaptureCommand_ParsesAllActions(string action)
    {
        var parsed = PipeCommand.Parse(["capture", action]);
        Assert.Null(parsed.Error);
        Assert.Equal("capture", parsed.Request!.Command);
        Assert.Equal(action, parsed.Request.Value);
    }
}
