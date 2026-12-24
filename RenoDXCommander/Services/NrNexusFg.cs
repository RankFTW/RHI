// NrNexusFg.cs -- NR Nexus's frame generation settings ([RenoDX.DLSS5] in reshade.ini) as NR Nexus 2.0 reads them
// (fg_route_config.hpp / fg_route_persistence.hpp in williamstosh/DLSS5-NR-Nexus). The ⚙ and RHI.Cli's component-config
// both write through Complete, so a change always comes with the keys that belong to it.
//
// A route = the algorithm that makes the frames + the output that shows them:
//   NRIndependentFGBackend 0 AMD FSR, 1 XeSS-FG on its own, 2 NVIDIA VFG on its own, 3 NVIDIA Streamline (the default)
//   NRDLSSMFGModel (backend 3 only) 0 DLSS-G, 1 XeSS-FG (the default), 2 NVIDIA VFG
//   NRIndependentXeFGHighMultiplierPacing (backend 1 only) 1 Intel SDK, 3 Nexus
// Each backend has its own multiplier keys. Streamline Dynamic (NRDLSSMFGDynamic*) needs 2.0.

using System.Globalization;

namespace RenoDXCommander.Services;

internal static class NrNexusFg
{
    internal enum Algorithm { XessFg, DlssG, Vfg, Fsr }
    internal enum Output { Streamline, IntelSdk, Nexus, AmdFsr }

    internal const string Enabled = "NRIndependentFG";
    internal const string Input = "NRFrameGenerationInput";
    internal const string Backend = "NRIndependentFGBackend";
    internal const string Model = "NRDLSSMFGModel";
    internal const string OpticalFlow = "NRTemporalGuideEstimation";
    internal const string SlMultiplier = "NRDLSSMFGMultiplier";
    internal const string SlDynamic = "NRDLSSMFGDynamic";
    internal const string SlDynamicMaximum = "NRDLSSMFGDynamicMaximum";
    internal const string SlDynamicTarget = "NRDLSSMFGDynamicTarget";
    internal const string SlLimiter = "NRStreamlineLimiter";
    internal const string SlLimitFps = "NRStreamlineLimitFps";
    internal const string VfgQuality = "NRIndependentVFGModel";
    internal const string VfgMultiplier = "NRIndependentVFGMultiplier";
    internal const string VfgAuto = "NRIndependentVFGDynamic";
    internal const string XefgFrames = "NRIndependentXeFGFrames";
    internal const string XefgAuto = "NRIndependentXeFGDynamic";
    internal const string XefgPacing = "NRIndependentXeFGHighMultiplierPacing";
    internal const string TensorCore = "NRIndependentXeFGTensorCore";
    /// <summary>1.x only: 2.0 turns it into the Streamline output (see <see cref="LegacyUpgrade"/>).</summary>
    internal const string XefgStreamline = "NRIndependentXeFGStreamline";
    /// <summary>Without it (or at 0) 2.0 turns Tensor Core on once, over whatever the user chose.</summary>
    internal const string TensorCoreVersion = "NRXeFGTensorCoreConfigVersion";
    private const string PendingEdit = "UIPendingFgSelection";
    private const string VfgPreferDriver = "NRIndependentVFGPreferDriverPacing";

    /// <summary>The settings component-config knows even when the file doesn't list them yet.</summary>
    internal static IReadOnlyList<string> KnownKeys(bool v2)
    {
        var keys = new List<string>
        {
            Enabled, Input, Backend, Model, OpticalFlow, SlMultiplier, VfgQuality, VfgMultiplier, VfgAuto,
            XefgFrames, XefgAuto, XefgPacing, TensorCore,
        };
        keys.AddRange(v2 ? [SlDynamic, SlDynamicMaximum, SlDynamicTarget] : [XefgStreamline]);
        return keys;
    }

    /// <summary>True for NR Nexus 2.0 and newer, and when the version isn't known (a manual install).</summary>
    internal static bool IsV2(string? version)
        => !Version.TryParse(version?.Split('-', '+')[0], out var v) || v.Major >= 2;

    /// <summary>The key's value when it's a number in range, else the fallback (how NR Nexus reads them).</summary>
    internal static int Number(IReadOnlyDictionary<string, string> vals, string key, int min, int max, int fallback)
        => vals.TryGetValue(key, out var raw) && int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var n)
           && n >= min && n <= max ? n : fallback;

    /// <summary>The outputs an algorithm offers, the recommended one first.</summary>
    internal static IReadOnlyList<Output> OutputsFor(Algorithm algorithm) => algorithm switch
    {
        Algorithm.XessFg => [Output.Streamline, Output.IntelSdk, Output.Nexus],
        Algorithm.Vfg => [Output.Streamline, Output.Nexus],
        Algorithm.Fsr => [Output.AmdFsr],
        _ => [Output.Streamline],
    };

    internal static (Algorithm Algorithm, Output Output) ReadRoute(IReadOnlyDictionary<string, string> vals)
        => Number(vals, Backend, 0, 3, 3) switch
        {
            0 => (Algorithm.Fsr, Output.AmdFsr),
            1 => (Algorithm.XessFg, Number(vals, XefgPacing, 0, 3, 0) >= 2 ? Output.Nexus : Output.IntelSdk),
            2 => (Algorithm.Vfg, Output.Nexus),
            _ => (Number(vals, Model, 0, 2, 1) switch { 0 => Algorithm.DlssG, 2 => Algorithm.Vfg, _ => Algorithm.XessFg }, Output.Streamline),
        };

    /// <summary>The keys that select a route. An output the algorithm doesn't offer becomes its recommended one.</summary>
    internal static Dictionary<string, string?> RouteChanges(Algorithm algorithm, Output output)
    {
        if (!OutputsFor(algorithm).Contains(output)) output = OutputsFor(algorithm)[0];
        if (output == Output.Streamline)
            return new() { [Backend] = "3", [Model] = algorithm switch { Algorithm.DlssG => "0", Algorithm.Vfg => "2", _ => "1" } };
        return algorithm switch
        {
            Algorithm.XessFg => new() { [Backend] = "1", [XefgPacing] = output == Output.Nexus ? "3" : "1" },
            Algorithm.Vfg => new() { [Backend] = "2" },
            _ => new() { [Backend] = "0" },
        };
    }

    /// <summary>
    /// What 2.0 does at the next launch with 1.x's "XeSS-FG with Streamline pacing": it becomes the Streamline output with
    /// XeSS-FG's multiplier. Empty when the file doesn't use it.
    /// </summary>
    internal static Dictionary<string, string?> LegacyUpgrade(IReadOnlyDictionary<string, string> vals)
    {
        if (Number(vals, Backend, 0, 3, 3) != 1 || Number(vals, XefgStreamline, 0, 1, 0) != 1) return new();
        bool auto = Number(vals, XefgAuto, 0, 1, 0) == 1;
        var changes = new Dictionary<string, string?>
        {
            [Backend] = "3", [Model] = "1", [XefgStreamline] = null,
            [SlMultiplier] = Text(1 + Number(vals, XefgFrames, 1, 5, 1)),
            [SlDynamic] = auto ? "1" : "0",
            [SlDynamicMaximum] = Text(Number(vals, "NRIndependentXeFGDynamicMaxMultiplier", 2, 6, 4)),
            [SlDynamicTarget] = Text(Number(vals, "NRIndependentFGDynamicTargetFps", 20, 1000, 0)),
        };
        int cap = Number(vals, "NRIndependentFGOutputFps", 20, 1000, 0);
        if (!auto && cap > 0 && !vals.ContainsKey(SlLimiter) && !vals.ContainsKey(SlLimitFps))
        {
            changes[SlLimiter] = "0";
            changes[SlLimitFps] = Text(cap);
        }
        return changes;
    }

    /// <summary>
    /// The changes plus what has to go with them (null = remove the key). Any change also finishes a pending 1.x upgrade:
    /// 2.0 would otherwise do it at launch and overwrite what was just chosen.
    /// </summary>
    internal static Dictionary<string, string?> Complete(IReadOnlyDictionary<string, string> current,
        IReadOnlyDictionary<string, string?> changes, bool v2)
    {
        var all = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        if (v2)
            foreach (var (key, value) in LegacyUpgrade(current)) all[key] = value;
        foreach (var (key, value) in changes) all[key] = value;

        // Also on 1.x, where the marker does nothing yet: the choice then survives the update to 2.0
        if (changes.Keys.Contains(TensorCore, StringComparer.OrdinalIgnoreCase)) all[TensorCoreVersion] = "1";

        bool route = changes.Keys.Any(k => k.Equals(Backend, StringComparison.OrdinalIgnoreCase) || k.Equals(Model, StringComparison.OrdinalIgnoreCase));
        if (v2 && route)
        {
            if (current.ContainsKey(XefgStreamline)) all[XefgStreamline] = null;
            if (current.ContainsKey(VfgPreferDriver)) all[VfgPreferDriver] = null;
            if (current.ContainsKey(PendingEdit)) all[PendingEdit] = null;
        }
        return all;
    }

    /// <summary>Whether Tensor Core is on: 2.0 has it on unless it was turned off since its one-time upgrade.</summary>
    internal static bool TensorCoreOn(IReadOnlyDictionary<string, string> vals, bool v2)
    {
        if (!v2) return Number(vals, TensorCore, 0, 1, 0) == 1;
        bool upgraded = vals.TryGetValue(TensorCoreVersion, out var marker) && marker != "0";
        return !upgraded || Number(vals, TensorCore, 0, 1, 1) == 1;
    }

    /// <summary>Applies changes to a copy of the values (null removes).</summary>
    internal static Dictionary<string, string> Overlay(IReadOnlyDictionary<string, string> vals, IReadOnlyDictionary<string, string?> changes)
    {
        var result = new Dictionary<string, string>(vals, StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in changes)
            if (value == null) result.Remove(key);
            else result[key] = value;
        return result;
    }

    internal static string Text(int n) => n.ToString(CultureInfo.InvariantCulture);
}
