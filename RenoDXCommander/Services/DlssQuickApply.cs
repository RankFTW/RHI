// DlssQuickApply.cs -- puts the user's DLSS / Streamline defaults (Settings > DLSS / Streamline) on one game: DLL versions,
// NVIDIA Override, presets and render scales. The one place that does it, for the Quick Apply buttons and for RHI.Cli, the
// MCP tools and the Console, so all of them follow the same rules. The VAC question comes before it, from the caller.
using RenoDXCommander.ViewModels;

namespace RenoDXCommander.Services;

/// <param name="Applied">What was done, as "name=value" (RHI.Cli's reply).</param>
/// <param name="Failed">Names of the things that couldn't be set; the log has why.</param>
/// <param name="Errors">Messages for the user about DLLs that couldn't be replaced.</param>
internal sealed record DlssQuickApplyResult(List<string> Applied, List<string> Failed, List<string> Errors);

internal static class DlssQuickApply
{
    private const string Custom = "Custom";

    /// <summary>One DLL of the game, with its default. <paramref name="CanChange"/> = it's there and not a 1.x version, which newer ones can't replace.</summary>
    internal sealed record Part(string Name, string? DllPath, bool CanChange, string DefaultVersion, bool DefaultOverride = false);

    /// <summary>
    /// Whether to turn NVIDIA Override on (true) or off (false), or leave it (null). A default DLL version turns it off: with
    /// it on, the driver uses its own DLL and the version would do nothing.
    /// </summary>
    internal static bool? OverrideChange(Part part, bool active) =>
        !part.CanChange ? null
        : part.DefaultOverride ? true
        : active && part.DefaultVersion.Length > 0 ? false
        : null;

    /// <summary>Whether the part's default version goes into the game: not over a 1.x DLL, nor while the driver supplies the DLL.</summary>
    internal static bool SwapsDll(Part part, bool overrideActive) =>
        part.CanChange && !overrideActive && part.DefaultVersion.Length > 0 && !string.IsNullOrEmpty(part.DllPath);

    internal static bool IsVersion1(string? installedVersion) => installedVersion?.StartsWith("1.", StringComparison.Ordinal) == true;

    /// <summary>Call on the UI thread: reads and updates the card there. Driver calls, downloads and file copies run in the background.</summary>
    internal static async Task<DlssQuickApplyResult> RunAsync(GameCardViewModel card, SettingsViewModel settings,
        IDlssStreamlineService dlls, DlssPresetService driver)
    {
        var result = new DlssQuickApplyResult([], [], []);
        if (card.DlssDetection is not { } found) return result;

        string name = card.GameName, path = card.InstallPath ?? "";
        var sr = new Part("dlss", found.DlssPath, card.HasDlss && !IsVersion1(card.DlssInstalledVersion), settings.DefaultDlssVersion ?? "", settings.DefaultSrDriverOverride);
        var rr = new Part("dlssd", found.DlssdPath, card.HasDlssd && !IsVersion1(card.DlssdInstalledVersion), settings.DefaultDlssdVersion ?? "", settings.DefaultRrDriverOverride);
        var fg = new Part("dlssg", found.DlssgPath, card.HasDlssg, settings.DefaultDlssgVersion ?? "", settings.DefaultFgDriverOverride); // 1.x frame generation can be upgraded
        var nr = new Part("dlssnr", found.DlssnrPath, FeatureFlags.DlssNr && card.HasDlssnr, settings.DefaultDlssnrVersion ?? "");
        var sl = new Part("streamline", found.StreamlineFolder, card.HasStreamline && !IsVersion1(card.StreamlineInstalledVersion), settings.DefaultStreamlineVersion ?? "");
        uint srPreset = settings.DefaultSrPreset, rrPreset = settings.DefaultRrPreset, fgPreset = settings.DefaultFgPreset, nrPreset = settings.DefaultNrPreset;
        uint srScale = settings.DefaultSrRenderScale, rrScale = settings.DefaultRrRenderScale;

        // What NVIDIA Override was switched to; null = not touched
        bool? srSet = null, rrSet = null, fgSet = null;
        await Task.Run(async () =>
        {
            bool Override(Part part, Func<string, string, bool> read, Func<string, string, bool, bool> write, ref bool? set)
            {
                if (!driver.IsSupported || !part.CanChange) return false;
                bool active = read(name, path);
                if (OverrideChange(part, active) is not { } on) return active;
                bool ok = write(name, path, on);
                Report($"{part.Name}Override={(on ? "on" : "off")}", ok);
                if (!ok) return active;
                set = on;
                return on;
            }
            void Report(string what, bool ok)
            {
                (ok ? result.Applied : result.Failed).Add(what);
                if (!ok) CrashReporter.Log($"[DlssQuickApply.RunAsync] '{name}': {what} failed");
            }

            bool srActive = Override(sr, driver.IsSrDriverOverrideActive, driver.SetSrDriverOverride, ref srSet);
            bool rrActive = Override(rr, driver.IsRrDriverOverrideActive, driver.SetRrDriverOverride, ref rrSet);
            bool fgActive = Override(fg, driver.IsFgDriverOverrideActive, driver.SetFgDriverOverride, ref fgSet);

            async Task Swap(Part part, bool overrideActive, Func<string, string, Task<bool>> swap)
            {
                if (!SwapsDll(part, overrideActive)) return;
                try
                {
                    bool ok;
                    if (!part.DefaultVersion.Equals(Custom, StringComparison.OrdinalIgnoreCase))
                        ok = await swap(part.DllPath!, part.DefaultVersion).ConfigureAwait(false);
                    else if (part == sl)
                    {
                        ok = dlls.HasCustomStreamline();
                        if (ok) await dlls.SwapStreamlineCustomAsync(part.DllPath!).ConfigureAwait(false);
                    }
                    else
                    {
                        ok = dlls.HasCustomDll(part.DllPath!);
                        if (ok) await dlls.SwapDlssCustomAsync(part.DllPath!).ConfigureAwait(false);
                    }
                    Report($"{part.Name}={part.DefaultVersion}", ok);
                }
                catch (DlssSwapException ex)
                {
                    Report($"{part.Name}={part.DefaultVersion}", false);
                    if (!result.Errors.Contains(ex.Message)) result.Errors.Add(ex.Message);
                }
            }
            await Swap(sr, srActive, dlls.SwapDlssAsync).ConfigureAwait(false);
            await Swap(rr, rrActive, dlls.SwapDlssdAsync).ConfigureAwait(false);
            await Swap(fg, fgActive, dlls.SwapDlssgAsync).ConfigureAwait(false);
            await Swap(sl, false, dlls.SwapStreamlineAsync).ConfigureAwait(false);
            await Swap(nr, false, dlls.SwapDlssnrAsync).ConfigureAwait(false);

            void Set(string what, Part part, uint value, Func<string, string, uint, bool> write)
            {
                if (driver.IsSupported && value != 0 && part.CanChange) Report($"{what}={value}", write(name, path, value));
            }
            Set("srPreset", sr, srPreset, driver.SetSrPreset);
            Set("rrPreset", rr, rrPreset, driver.SetRrPreset);
            Set("fgPreset", fg, fgPreset, driver.SetFgPreset);
            Set("nrPreset", nr, nrPreset, driver.SetNrPreset);
            Set("srScale", sr, srScale, driver.SetSrRenderScale);
            Set("rrScale", rr, rrScale, driver.SetRrRenderScale);
        });

        if (srSet is { } s) card.CachedSrDriverOverride = s;
        if (rrSet is { } r) card.CachedRrDriverOverride = r;
        if (fgSet is { } f) card.CachedFgDriverOverride = f;
        card.RefreshDlssVersions(dlls);
        CrashReporter.Log($"[DlssQuickApply.RunAsync] '{name}': applied {(result.Applied.Count > 0 ? string.Join(", ", result.Applied) : "nothing")}"
            + (result.Failed.Count > 0 ? $"; failed {string.Join(", ", result.Failed)}" : ""));
        return result;
    }
}
