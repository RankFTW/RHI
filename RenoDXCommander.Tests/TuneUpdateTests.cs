using System.Text.Json;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>Updating a tuned game after its preset changed: what's undone, what stays, and the merged undo record.</summary>
public class TuneUpdateTests
{
    private static TunePreset Preset() => new()
    {
        Id = "p", Name = "Mine", ReShade = true, HdrMod = TuneHdrMod.RenoDx, FrameLimiter = TuneLimiter.ReLimiter,
        DlssSr = "310.5.3", Nvidia = { [TuneItemKeys.SrPreset] = "13", [TuneItemKeys.RrPreset] = "6" },
    };

    private static TunedGameState Tuned(TunePreset p) => new()
    {
        PresetId = p.Id, PresetName = p.Name, Applied = p.Clone(),
        Installed = { BackupComponents.ReShade, BackupComponents.RenoDx, BackupComponents.ReLimiter },
        Dlls = { [TuneDllSlots.Sr] = new TunedDll { Path = "sr.dll", PreviousVersion = "3.1.0", NewVersion = "310.5.3" } },
        NvidiaBefore = { [TuneItemKeys.SrPreset] = "0", [TuneItemKeys.RrPreset] = "0" },
    };

    private static TuneGameFacts Game() => new()
    {
        RsInstalled = true, HasRenoDxMod = true, HasLumaMod = true, RdxInstalled = true, UlInstalled = true, NvidiaReady = true,
        Dlls = { [TuneDllSlots.Sr] = new TuneDllFacts(true, "310.5.3", false, new[] { "310.6.0", "310.5.3" }) },
        NvidiaNow = { [TuneItemKeys.SrPreset] = "13", [TuneItemKeys.RrPreset] = "6" },
    };

    [Fact]
    public void SamePreset_ChangesNothing()
    {
        var p = Preset();
        var split = TuneUpdate.Split(Tuned(p), p, Game());
        Assert.True(TuneUpdate.IsEmpty(split.Undo));
        Assert.Equal(3, split.Keep.Installed.Count);
        Assert.DoesNotContain(TunePlanner.Build(p, TuneUpdate.AfterUndo(Game(), split.Undo)).Steps, s => s.Runs);
    }

    [Fact]
    public void RemovedItems_AreUndone_TheRestStays()
    {
        var st = Tuned(Preset());
        var p = Preset();
        p.FrameLimiter = TuneLimiter.None;
        p.DlssSr = TuneDll.Leave;
        p.Nvidia.Remove(TuneItemKeys.RrPreset);
        var (undo, keep) = TuneUpdate.Split(st, p, Game());
        Assert.Equal(new[] { BackupComponents.ReLimiter }, undo.Installed);
        Assert.Equal(new[] { BackupComponents.ReShade, BackupComponents.RenoDx }, keep.Installed);
        Assert.Contains(TuneDllSlots.Sr, undo.Dlls.Keys);
        Assert.Equal(new[] { TuneItemKeys.RrPreset }, undo.NvidiaBefore.Keys);
        Assert.Equal(new[] { TuneItemKeys.SrPreset }, keep.NvidiaBefore.Keys);
    }

    [Fact]
    public void SwitchingTheHdrMod_UndoesOneAndPlansTheOther()
    {
        var p = Preset();
        var st = Tuned(p);
        p.HdrMod = TuneHdrMod.Luma;
        var split = TuneUpdate.Split(st, p, Game());
        Assert.Equal(new[] { BackupComponents.RenoDx }, split.Undo.Installed);
        var plan = TunePlanner.Build(p, TuneUpdate.AfterUndo(Game(), split.Undo));
        Assert.Contains(plan.Running, s => s.Id == BackupComponents.Luma);
    }

    [Fact]
    public void ReShade_StaysWhileAnythingNeedsIt()
    {
        var nothing = new TunePreset { Id = "p" };
        Assert.Contains(BackupComponents.ReShade, TuneUpdate.Split(Tuned(Preset()), nothing, Game()).Undo.Installed);
        // The user's own Display Commander, or a Vulkan game (shared layer)
        Assert.Contains(BackupComponents.ReShade, TuneUpdate.Split(Tuned(Preset()), nothing, Game() with { DcInstalled = true }).Keep.Installed);
        Assert.Contains(BackupComponents.ReShade, TuneUpdate.Split(Tuned(Preset()), nothing, Game() with { IsVulkan = true }).Keep.Installed);
        // Switched off in the preset, but RenoDX is still in it
        var p = Preset();
        p.ReShade = false;
        Assert.Contains(BackupComponents.ReShade, TuneUpdate.Split(Tuned(Preset()), p, Game()).Keep.Installed);
    }

    [Fact]
    public void ChangedOptions_ReinstallTheComponent_AndItsSettingsFollow()
    {
        var p = Preset();
        p.OptiScaler = true;
        p.OsDllName = "winmm.dll";
        p.Extras["DXVK"] = "";
        var st = Tuned(p);
        st.Installed.AddRange(new[] { "Extra:DXVK", BackupComponents.OptiScaler });
        st.SettingsBefore[TuneSettingKeys.OsDllName] = "";
        st.SettingsBefore[TuneSettingKeys.ExtraPrefix + "DXVK"] = "";
        p.OsDllName = "version.dll";
        var (undo, keep) = TuneUpdate.Split(st, p, Game());
        Assert.Equal(new[] { BackupComponents.OptiScaler }, undo.Installed);
        Assert.Equal(new[] { TuneSettingKeys.OsDllName }, undo.SettingsBefore.Keys);
        Assert.Equal(new[] { "Extra:DXVK" }, keep.SettingsBefore.Keys);

        st.Applied = null; // tuned before RHI kept the preset: an option change isn't known
        Assert.Empty(TuneUpdate.Split(st, p, Game()).Undo.Installed);
    }

    [Fact]
    public void NeuralRendering_OtherMethodOrVersion_IsRedone()
    {
        var p = new TunePreset { Id = "p", NrMethod = "ShortFuse" };
        var st = new TunedGameState { PresetId = "p", Applied = p.Clone(), Installed = { TuneComponentIds.NeuralRendering }, NrMethodInstalled = "ShortFuse" };
        Assert.Equal("ShortFuse", TuneUpdate.Split(st, p, Game()).Keep.NrMethodInstalled);
        p.NrMethod = "Uplift";
        Assert.Equal("ShortFuse", TuneUpdate.Split(st, p, Game()).Undo.NrMethodInstalled);
        p.NrMethod = TuneNr.Auto;
        Assert.Empty(TuneUpdate.Split(st, p, Game()).Undo.Installed); // Auto: what's there is fine
        p.NrDllVersion = "1.2.3";
        Assert.Single(TuneUpdate.Split(st, p, Game()).Undo.Installed);
    }

    [Fact]
    public void FileToNvidiaOverride_PutsTheFileBackFirst()
    {
        var p = Preset();
        var st = Tuned(p);
        p.DlssSr = TuneDll.DriverOverride;
        var undo = TuneUpdate.Split(st, p, Game()).Undo;
        Assert.Contains(TuneDllSlots.Sr, undo.Dlls.Keys);
        var after = TuneUpdate.AfterUndo(Game(), undo);
        Assert.Equal("3.1.0", after.Dlls[TuneDllSlots.Sr].Version);
        Assert.Equal("310.5.3", Game().Dlls[TuneDllSlots.Sr].Version);
        Assert.Equal(TuneDll.DriverOverride, TunePlanner.Build(p, after).Steps.Single(s => s.Id == TuneDllSlots.Sr).Target);
    }

    [Fact]
    public void Merge_KeepsTheValuesFromBeforeTheFirstTune()
    {
        var keep = Tuned(Preset());
        keep.Installed.Remove(BackupComponents.ReShade);
        var added = new TunedGameState
        {
            PresetId = "p", PresetName = "Mine", Applied = Preset(), Installed = { BackupComponents.DofFix, BackupComponents.ReShade },
            Dlls = { [TuneDllSlots.Sr] = new TunedDll { Path = "sr.dll", HadBackup = true, PreviousVersion = "310.5.3", NewVersion = "310.6.0" } },
            NvidiaBefore = { [TuneItemKeys.SrPreset] = "13", [TuneItemKeys.FgPreset] = "1" },
        };
        var all = TuneUpdate.Merge(keep, added);
        Assert.Equal(new[] { BackupComponents.ReShade, BackupComponents.RenoDx, BackupComponents.ReLimiter, BackupComponents.DofFix }, all.Installed);
        var sr = all.Dlls[TuneDllSlots.Sr];
        Assert.Equal((false, "3.1.0", "310.6.0"), (sr.HadBackup, sr.PreviousVersion, sr.NewVersion));
        Assert.Equal("0", all.NvidiaBefore[TuneItemKeys.SrPreset]);
        Assert.Equal("1", all.NvidiaBefore[TuneItemKeys.FgPreset]);
        Assert.Same(added, TuneUpdate.Merge(null, added));
    }

    [Fact]
    public void AppliedPreset_IsSavedAsACopy()
    {
        var store = new TunePresetStore();
        var st = Tuned(Preset());
        store.SetGameState("Game|Steam", st);
        st.Applied!.HdrMod = TuneHdrMod.Luma;
        Assert.Equal(TuneHdrMod.RenoDx, store.GameState("Game|Steam")!.Applied!.HdrMod);
        var back = JsonSerializer.Deserialize<TunedGameState>(JsonSerializer.Serialize(store.GameState("Game|Steam")))!;
        Assert.Equal("310.5.3", back.Applied!.DlssSr);
    }
}
