// NrNexusFg.cs -- NR Nexus's frame generation settings ([RenoDX.DLSS5] in reshade.ini) as NR Nexus reads them (version-specific)
// (fg_route_config.hpp / fg_route_persistence.hpp in williamstosh/DLSS5-NR-Nexus). The ⚙ and RHI.Cli's component-config
// both write through Complete, so a change always comes with the keys that belong to it.
//
// A route = the algorithm that makes the frames + the output that shows them:
//   NRIndependentFGBackend 0 AMD FSR, 1 XeSS-FG on its own, 2 NVIDIA VFG on its own, 3 NVIDIA Streamline (the default)
//   NRDLSSMFGModel (backend 3 only) 0 DLSS-G, 1 XeSS-FG (the default), 2 NVIDIA VFG, 3 Frayxel-FG (2.2+)
//   NRIndependentXeFGHighMultiplierPacing (backend 1 only) 1 Intel SDK, 3 Nexus
// Each backend has its own multiplier keys. Streamline Dynamic (NRDLSSMFGDynamic*) needs 2.0.

using System.Globalization;

namespace RenoDXCommander.Services;

internal static class NrNexusFg
{
    internal enum Algorithm { XessFg, DlssG, Vfg, Fsr, Frayxel }
    internal enum Output { Streamline, IntelSdk, Nexus, AmdFsr }

    internal const string Enabled = "NRIndependentFG";
    internal const string Input = "NRFrameGenerationInput";
    internal const string Backend = "NRIndependentFGBackend";
    internal const string Model = "NRDLSSMFGModel";
    internal const string OpticalFlow = "NRTemporalGuideEstimation";
    internal const string SceneFeed = "NRSceneFeed";
    internal const string FrayxelQuality = "NRIndependentFGFrayxelQuality";
    internal const string FrayxelHud = "NRIndependentFGFrayxelHudProtection";
    internal const string Fullscreen = "NRFullscreenMode";

    // Frozen Nexus v3.0.0 and v2.2/v2.3 runtime declarations (fg_input.hpp,
    // ui/independent_fg_panel.hpp, dlssnr.hpp) and the versioned installer contract.
    internal static Version? ParseVersion(string? version) =>
        Version.TryParse(version?.Split('-', '+')[0], out var v) ? v : null;
    internal static bool IsV3(string? version) => ParseVersion(version) is { Major: 3, Minor: 0, Build: 0 };
    internal static bool HasFrayxel(string? version) => IsV3(version) || ParseVersion(version) is { Major: 2, Minor: >= 2 };
    internal static bool KnownVersion(string? version) => ParseVersion(version) is { Major: 1 or 2 } || IsV3(version);

    // A missing value uses the installed version's default. A saved but invalid
    // value has no selected choice; do not present or persist a fabricated value.
    internal static int Selection(IReadOnlyDictionary<string, string> vals, string key, int min, int max, int fallback) =>
        vals.ContainsKey(key) ? Number(vals, key, min, max, -1) : fallback;

    internal static int FullscreenMaximum(string? version) => IsV3(version) ? 2 : 1;
    internal static int InputMaximum(string? version) => IsV3(version) ? 5 : 4;
    internal static int EnabledMaximum(string? version) => 2;
    // v3 still reads historical Native-only=2 as enabled, but presents a
    // single On/Off control. A new UI change writes 0 or 1 only.
    internal static int EnabledSelection(IReadOnlyDictionary<string, string> vals, string? version)
    {
        int value = Selection(vals, Enabled, 0, EnabledMaximum(version), 0);
        return IsV3(version) && value == 2 ? 1 : value;
    }
    internal static int ModelMaximum(string? version) => HasFrayxel(version) ? 3 : 2;

    internal static bool StreamlineDynamic(IReadOnlyDictionary<string, string> vals, string? version)
    {
        if (!IsV3(version)) return IsV2(version) && Number(vals, SlDynamic, 0, 1, 0) == 1;
        // Mirrors v3.0.0 fg_route_config.hpp MfgRate: an explicit historical
        // fixed rate must not turn into Auto just because Dynamic is absent.
        var rate = new[] { SlDynamic, SlMultiplier, SlDynamicTarget, SlDynamicMaximum };
        var local = new[] { XefgFrames, XefgAuto, "NRIndependentXeFGDynamicMaxMultiplier",
            VfgMultiplier, VfgAuto, "NRIndependentVFGDynamicMaxMultiplier", "NRIndependentFGDynamicTargetFps" };
        var backend = Number(vals, Backend, 0, 3, -1);
        bool legacy = backend == 1 && Number(vals, XefgStreamline, 0, 1, 0) == 1;
        bool previouslyIndependent = backend >= 0 ? backend != 3 : Number(vals, Model, 0, 3, -1) < 0;
        bool implicitAuto = !rate.Any(vals.ContainsKey) && !legacy && !(previouslyIndependent && local.Any(vals.ContainsKey));
        return Number(vals, SlDynamic, 0, 1, implicitAuto ? 1 : 0) == 1;
    }

    internal static IReadOnlyList<string> KnownKeys(string? version)
    {
        var keys = KnownKeys(IsV2(version)).ToList();
        if (!KnownVersion(version) || IsV3(version)) keys.Remove(OpticalFlow);
        if (IsV3(version)) keys.Add(SceneFeed);
        if (HasFrayxel(version)) keys.AddRange([FrayxelQuality, FrayxelHud]);
        return keys;
    }

    // Only these changed settings need the version-specific value rules. Other
    // existing raw settings retain component-config's existing behavior.
    internal static int? ValueMaximum(string key, string? version) =>
        !KnownVersion(version) ? null : key.Equals(Fullscreen, StringComparison.OrdinalIgnoreCase) ? FullscreenMaximum(version)
        : key.Equals(Input, StringComparison.OrdinalIgnoreCase) ? InputMaximum(version)
        : key.Equals(Enabled, StringComparison.OrdinalIgnoreCase) ? EnabledMaximum(version)
        : key.Equals(Model, StringComparison.OrdinalIgnoreCase) ? ModelMaximum(version)
        : key.Equals(SceneFeed, StringComparison.OrdinalIgnoreCase) && IsV3(version) ? 1
        : key.Equals(FrayxelQuality, StringComparison.OrdinalIgnoreCase) && HasFrayxel(version) ? 2
        : key.Equals(FrayxelHud, StringComparison.OrdinalIgnoreCase) && HasFrayxel(version) ? 1
        : null;

    internal static bool ValidChoice(string value, int maximum) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n >= 0 && n <= maximum;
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
            _ => (Number(vals, Model, 0, 3, 1) switch { 0 => Algorithm.DlssG, 2 => Algorithm.Vfg, 3 => Algorithm.Frayxel, _ => Algorithm.XessFg }, Output.Streamline),
        };

    // Read through the exact installed version. An unknown explicit route is
    // left unselected; an unrelated edit must not convert it to XeSS-FG.
    internal static (Algorithm Algorithm, Output Output)? ReadRoute(IReadOnlyDictionary<string, string> vals, string? version)
    {
        var backend = Selection(vals, Backend, 0, 3, 3);
        if (backend < 0 || (backend == 3 && Selection(vals, Model, 0, ModelMaximum(version), 1) < 0)
            || (backend == 1 && Selection(vals, XefgPacing, 0, 3, 0) < 0)) return null;
        return ReadRoute(vals);
    }

    /// <summary>The keys that select a route. An output the algorithm doesn't offer becomes its recommended one.</summary>
    internal static Dictionary<string, string?> RouteChanges(Algorithm algorithm, Output output)
    {
        if (!OutputsFor(algorithm).Contains(output)) output = OutputsFor(algorithm)[0];
        if (output == Output.Streamline)
            return new() { [Backend] = "3", [Model] = algorithm switch { Algorithm.DlssG => "0", Algorithm.Vfg => "2", Algorithm.Frayxel => "3", _ => "1" } };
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

    internal static Dictionary<string, string?> Complete(IReadOnlyDictionary<string, string> current,
        IReadOnlyDictionary<string, string?> changes, string? version)
    {
        if (KnownVersion(version) && !IsV3(version)) return Complete(current, changes, IsV2(version));
        var all = new Dictionary<string, string?>(changes, StringComparer.OrdinalIgnoreCase);
        if (IsV3(version))
        {
            if (changes.ContainsKey(TensorCore)) all[TensorCoreVersion] = "1";
            bool route = changes.Any(kv => (kv.Key.Equals(Backend, StringComparison.OrdinalIgnoreCase)
                || kv.Key.Equals(Model, StringComparison.OrdinalIgnoreCase)
                || kv.Key.Equals(XefgPacing, StringComparison.OrdinalIgnoreCase))
                && current.GetValueOrDefault(kv.Key) != kv.Value);
            if (route)
            {
                // Same retired route keys as v3.0.0 FgRouteSelectionChanges.
                if (current.ContainsKey(XefgStreamline)) all[XefgStreamline] = null;
                if (current.ContainsKey(PendingEdit)) all[PendingEdit] = null;
                if (changes.GetValueOrDefault(Backend) == "2" && current.ContainsKey(VfgPreferDriver))
                    all[VfgPreferDriver] = null;
            }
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
