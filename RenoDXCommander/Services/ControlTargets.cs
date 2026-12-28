namespace RenoDXCommander.Services;

/// <summary>
/// What control pipe requests can install and remove, built from RHI's own lists: the components that backup restore
/// and Tune can both install and remove (InstallForTuneAsync / UninstallForTune), every Extra Tune presets can
/// install (TuneExtraIds.All), and Neural Rendering (the method Tune's NR step installs). Names come from RHI's labels, so a renamed or added Extra follows on its own.
/// </summary>
public static class ControlTargets
{
    public enum Kind { Component, Extra, NeuralRendering, NeuralSliders, Experimental }

    /// <summary>The Neural Rendering section (one method at a time; install / remove through the section's own code).</summary>
    public const string NeuralRenderingId = "NeuralRendering";

    /// <summary>The Neural Sliders add-on, which works beside an installed Neural Rendering method.</summary>
    public const string NeuralSlidersId = "NeuralSliders";

    /// <summary>Reflex2Warp, an Experimental section item.</summary>
    public const string Reflex2WarpId = Reflex2WarpService.Component;

    /// <summary>One thing a request can name.</summary>
    /// <param name="AppId">RHI's id: a BackupComponents constant or a TuneExtraIds value.</param>
    public record Target(string AppId, string Label, Kind Kind)
    {
        /// <summary>The name in replies: the label in kebab case ("Universal MFG Unlocker" → "universal-mfg-unlocker").</summary>
        public string Name => Kebab(Label);

        /// <summary>Spellings that match, after <see cref="Normalize"/>: the label and RHI's id.</summary>
        public IReadOnlyList<string> Aliases => AppId == TuneExtraIds.Dlssg2030
            ? [Normalize(Label), Normalize(AppId), Normalize("20/30 FG Unlock")]
            : new[] { Normalize(Label), Normalize(AppId) }.Distinct().ToArray();
    }

    // The components UninstallForTune (MainWindow.Tune.cs) can remove; InstallForTuneAsync installs all of them.
    // DXVK is reached as an Extra (its row can remove it too).
    private static readonly string[] RemovableComponents =
    {
        BackupComponents.ReShade, BackupComponents.RenoDx, BackupComponents.Luma,
        BackupComponents.ReLimiter, BackupComponents.DisplayCommander, BackupComponents.OptiScaler,
        BackupComponents.ReFramework, BackupComponents.DofFix,
    };

    public static readonly IReadOnlyList<Target> All =
        RemovableComponents.Select(id => new Target(id, BackupComponents.Label(id), Kind.Component))
            .Concat(TuneExtraIds.All.Select(id => new Target(id, DetailPanelBuilder.TuneExtraLabel(id), Kind.Extra)))
            .Append(new Target(NeuralRenderingId, "Neural Rendering", Kind.NeuralRendering))
            .Append(new Target(NeuralSlidersId, "Neural Sliders", Kind.NeuralSliders))
            .Append(new Target(Reflex2WarpId, "Reflex2Warp", Kind.Experimental))
            .ToArray();

    /// <summary>BackupComponents that status reports but requests can't change (no remove path, or reached as an Extra).</summary>
    public static readonly IReadOnlyList<string> ReadOnlyComponents =
        BackupComponents.InstallOrder.Where(id => All.All(t => t.AppId != id)).ToArray();

    /// <summary>The target a request names, in any spelling: "universal-mfg-unlocker", "UniversalMfg", "universal_mfg".</summary>
    public static Target? Find(string? name)
    {
        var wanted = Normalize(name ?? "");
        return wanted.Length == 0 ? null : All.FirstOrDefault(t => t.Aliases.Contains(wanted));
    }

    public static Target? ByAppId(string appId) => All.FirstOrDefault(t => t.AppId == appId);

    public static bool IsExtra(string appId) => ByAppId(appId)?.Kind == Kind.Extra;

    /// <summary>The reply name for any BackupComponents or TuneExtraIds id, changeable or not.</summary>
    public static string NameOf(string appId) => ByAppId(appId)?.Name ?? Kebab(BackupComponents.Label(appId));

    /// <summary>Lower case, letters and digits only: how names are compared.</summary>
    public static string Normalize(string s) => new(s.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    /// <summary>Lower case, every run of other characters turned into one dash: "20/30 FG Unlock" → "20-30-fg-unlock".</summary>
    public static string Kebab(string s)
    {
        var chars = new List<char>();
        foreach (var c in s)
        {
            if (char.IsLetterOrDigit(c)) chars.Add(char.ToLowerInvariant(c));
            else if (chars.Count > 0 && chars[^1] != '-') chars.Add('-');
        }
        return new string(chars.ToArray()).TrimEnd('-');
    }
}
