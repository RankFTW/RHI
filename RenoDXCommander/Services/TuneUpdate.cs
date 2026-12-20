// TuneUpdate.cs -- bringing a tuned game up to date after its preset changed (pure, tested in TuneUpdateTests).
// Splits the game's Tune record into what the preset no longer asks for (undone first) and what stays, says what the
// game will look like after the undo (for the preview), and merges the two runs so untuning later still goes back to
// how the game was before it was first tuned. MainWindow.Tune.Update.cs shows and runs it.

using RenoDXCommander.Models;

namespace RenoDXCommander.Services;

/// <summary>A tuned game's record, split for an update.</summary>
public sealed record TuneSplit(TunedGameState Undo, TunedGameState Keep);

public static class TuneUpdate
{
    public static bool IsEmpty(TunedGameState s) => s.Installed.Count == 0 && s.Dlls.Count == 0 && s.NvidiaBefore.Count == 0;

    /// <summary>What of the record the preset no longer asks for, or wants set up differently, and what stays.</summary>
    public static TuneSplit Split(TunedGameState st, TunePreset preset, TuneGameFacts g)
    {
        static TunedGameState Part(TunedGameState s) => new() { PresetId = s.PresetId, PresetName = s.PresetName, TunedUtc = s.TunedUtc, Applied = s.Applied };
        var undo = Part(st);
        var keep = Part(st);

        // ReShade last: whether it stays depends on what else does
        foreach (var id in st.Installed.Where(i => i != BackupComponents.ReShade))
            (Wanted(id, st, preset) ? keep : undo).Installed.Add(id);
        if (st.Installed.Contains(BackupComponents.ReShade))
            (ReShadeNeeded(preset, g, undo) ? keep : undo).Installed.Insert(0, BackupComponents.ReShade);
        if (st.Installed.Contains(TuneComponentIds.NeuralRendering))
            (keep.Installed.Contains(TuneComponentIds.NeuralRendering) ? keep : undo).NrMethodInstalled = st.NrMethodInstalled;

        foreach (var (slot, d) in st.Dlls)
        {
            var want = WantedDll(preset, slot);
            bool stays = !string.IsNullOrEmpty(want)
                && d.DriverOverride == want.Equals(TuneDll.DriverOverride, StringComparison.OrdinalIgnoreCase);
            (stays ? keep : undo).Dlls[slot] = d;
        }

        foreach (var (key, before) in st.NvidiaBefore)
            (preset.Nvidia?.ContainsKey(key) == true ? keep : undo).NvidiaBefore[key] = before;

        // Per-game choices go with the component they were changed for
        foreach (var (key, before) in st.SettingsBefore)
        {
            string owner = key == TuneSettingKeys.OsDllName ? BackupComponents.OptiScaler
                : key.StartsWith(TuneSettingKeys.ExtraPrefix, StringComparison.Ordinal) ? TuneComponentIds.ExtraPrefix + key[TuneSettingKeys.ExtraPrefix.Length..]
                : TuneComponentIds.NeuralRendering;
            bool stays = keep.Installed.Contains(owner, StringComparer.OrdinalIgnoreCase)
                || (!undo.Installed.Contains(owner, StringComparer.OrdinalIgnoreCase) && Wanted(owner, st, preset));
            (stays ? keep : undo).SettingsBefore[key] = before;
        }
        return new TuneSplit(undo, keep);
    }

    /// <summary>
    /// The game as it will be once <paramref name="undo"/> is undone, so the plan can be shown beforehand. A block that
    /// may come from something being undone is left out; the plan is made again from the real game after the undo.
    /// </summary>
    public static TuneGameFacts AfterUndo(TuneGameFacts g, TunedGameState undo)
    {
        bool Gone(string id) => undo.Installed.Contains(id, StringComparer.OrdinalIgnoreCase);
        bool anyExtra = undo.Installed.Any(TuneComponentIds.IsExtra);
        return g with
        {
            RsInstalled = g.RsInstalled && !Gone(BackupComponents.ReShade),
            RdxInstalled = g.RdxInstalled && !Gone(BackupComponents.RenoDx),
            LumaInstalled = g.LumaInstalled && !Gone(BackupComponents.Luma),
            UlInstalled = g.UlInstalled && !Gone(BackupComponents.ReLimiter),
            DcInstalled = g.DcInstalled && !Gone(BackupComponents.DisplayCommander),
            DcFileName = Gone(BackupComponents.DisplayCommander) ? null : g.DcFileName,
            DofFixInstalled = g.DofFixInstalled && !Gone(BackupComponents.DofFix),
            OsInstalled = g.OsInstalled && !Gone(BackupComponents.OptiScaler),
            NrInstalled = Gone(TuneComponentIds.NeuralRendering) ? null : g.NrInstalled,
            ExtrasInstalled = new HashSet<string>(g.ExtrasInstalled.Where(e => !Gone(TuneComponentIds.ExtraPrefix + e)), StringComparer.OrdinalIgnoreCase),
            ExtrasBlocked = anyExtra ? new(StringComparer.OrdinalIgnoreCase) : g.ExtrasBlocked,
            Dlls = g.Dlls.ToDictionary(kv => kv.Key, kv => !undo.Dlls.TryGetValue(kv.Key, out var d) ? kv.Value
                : d.DriverOverride ? kv.Value with { DriverOverride = false }
                // Changed since tuning: the undo leaves the file as it is
                : TunePlanner.SameVersion(kv.Value.Version, d.NewVersion) ? kv.Value with { Version = d.PreviousVersion } : kv.Value,
                StringComparer.OrdinalIgnoreCase),
        };
    }

    /// <summary>
    /// One record for what stayed and what the update added. Where both have something, the older "before" wins: it's
    /// how the game was before Tune.
    /// </summary>
    public static TunedGameState Merge(TunedGameState? keep, TunedGameState added)
    {
        if (keep == null) return added;
        var all = keep.Installed.Concat(added.Installed).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(id => id == BackupComponents.ReShade ? 0 : 1).ToList(); // removed newest first, so ReShade goes last
        var dlls = new Dictionary<string, TunedDll>(keep.Dlls, StringComparer.OrdinalIgnoreCase);
        foreach (var (slot, d) in added.Dlls)
            dlls[slot] = !dlls.TryGetValue(slot, out var old) ? d : new TunedDll
            {
                Path = d.Path,
                HadBackup = old.HadBackup,
                PreviousVersion = old.PreviousVersion,
                NewVersion = d.NewVersion,
                DriverOverride = d.DriverOverride,
            };
        return new TunedGameState
        {
            PresetId = added.PresetId,
            PresetName = added.PresetName,
            TunedUtc = added.TunedUtc,
            Applied = added.Applied,
            Installed = all,
            Dlls = dlls,
            NvidiaBefore = OlderWins(keep.NvidiaBefore, added.NvidiaBefore),
            SettingsBefore = OlderWins(keep.SettingsBefore, added.SettingsBefore),
            NrMethodInstalled = added.NrMethodInstalled ?? keep.NrMethodInstalled,
        };
    }

    private static Dictionary<string, string> OlderWins(Dictionary<string, string> older, Dictionary<string, string> newer)
    {
        var all = new Dictionary<string, string>(newer, StringComparer.OrdinalIgnoreCase);
        foreach (var (k, v) in older) all[k] = v;
        return all;
    }

    private static string WantedDll(TunePreset p, string slot) => slot switch
    {
        TuneDllSlots.Sr => p.DlssSr,
        TuneDllSlots.Rr => p.DlssRr,
        TuneDllSlots.Fg => p.DlssFg,
        _ => p.Streamline,
    } ?? "";

    private static bool Same(string? a, string? b) => (a ?? "").Equals(b ?? "", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The preset still asks for a component Tune installed, set up the same way. Games tuned before RHI kept a copy of
    /// the preset (Applied null) only notice a component that went away or a different Neural Rendering method.
    /// </summary>
    private static bool Wanted(string id, TunedGameState st, TunePreset p)
    {
        var was = st.Applied;
        switch (id)
        {
            case BackupComponents.RenoDx: return p.HdrMod is TuneHdrMod.RenoDx or TuneHdrMod.RenoDxElseLuma;
            case BackupComponents.Luma: return p.HdrMod is TuneHdrMod.Luma or TuneHdrMod.RenoDxElseLuma;
            case BackupComponents.ReLimiter: return p.FrameLimiter == TuneLimiter.ReLimiter;
            case BackupComponents.DisplayCommander: return p.FrameLimiter == TuneLimiter.DisplayCommander;
            case BackupComponents.DofFix: return p.DofFix;
            case BackupComponents.OptiScaler: return p.OptiScaler && (was == null || Same(was.OsDllName, p.OsDllName));
            case TuneComponentIds.NeuralRendering:
                if (string.IsNullOrEmpty(p.NrMethod)) return false;
                bool auto = Same(p.NrMethod, TuneNr.Auto);
                if (!auto && st.NrMethodInstalled != null && !Same(st.NrMethodInstalled, p.NrMethod)) return false;
                return was == null || (Same(was.NrDllVersion, p.NrDllVersion) && (auto || Same(was.NrAddonVersion, p.NrAddonVersion)));
        }
        if (!TuneComponentIds.IsExtra(id)) return true; // unknown: leave it alone
        var extra = TuneComponentIds.ExtraOf(id);
        if (p.Extras == null || !p.Extras.TryGetValue(extra, out var option)) return false;
        return was?.Extras == null || !was.Extras.TryGetValue(extra, out var before) || Same(before, option);
    }

    /// <summary>
    /// ReShade goes only when the preset doesn't ask for it and nothing in the game needs it. In Vulkan games it's
    /// shared with every other Vulkan game, so it always stays.
    /// </summary>
    private static bool ReShadeNeeded(TunePreset p, TuneGameFacts g, TunedGameState undo)
    {
        bool Stays(bool installed, string id) => installed && !undo.Installed.Contains(id);
        return g.IsVulkan || p.ReShade || p.DofFix || !string.IsNullOrEmpty(p.HdrMod) || !string.IsNullOrEmpty(p.FrameLimiter)
            || !string.IsNullOrEmpty(p.NrMethod) || p.Extras?.Count > 0
            || Stays(g.RdxInstalled, BackupComponents.RenoDx) || Stays(g.LumaInstalled, BackupComponents.Luma)
            || Stays(g.UlInstalled, BackupComponents.ReLimiter) || Stays(g.DcInstalled, BackupComponents.DisplayCommander)
            || Stays(g.DofFixInstalled, BackupComponents.DofFix);
    }
}
