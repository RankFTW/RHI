// DetailPanelBuilder.Extras.Conflicts.cs — Extras that can't be installed in the same game. One table, checked
// both ways: a row's install button is disabled (labelled "Remove X first") while a conflicting extra is
// installed. Only fresh installs are blocked; an extra that's already installed can still be reinstalled
// or updated, and every row's remove button stays available.

using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;
using RenoDXCommander.ViewModels;
using System.Collections.Generic;
using System.Linq;

namespace RenoDXCommander;

internal enum ExtraKind { OptiScaler, DlssEnabler, UniversalMfg, MfgUnlockAddon, Dlssg2030, RtxEncore, Hsf, AnrStandalone }

public partial class DetailPanelBuilder
{
    /// <summary>Pairs of extras that can't be installed in the same game.</summary>
    internal static readonly (ExtraKind A, ExtraKind B)[] ExclusiveExtras =
    {
        (ExtraKind.OptiScaler,     ExtraKind.DlssEnabler),
        (ExtraKind.DlssEnabler,    ExtraKind.UniversalMfg),
        (ExtraKind.DlssEnabler,    ExtraKind.MfgUnlockAddon),
        (ExtraKind.DlssEnabler,    ExtraKind.Dlssg2030),
        (ExtraKind.DlssEnabler,    ExtraKind.Hsf),
        (ExtraKind.Hsf,            ExtraKind.Dlssg2030),
        (ExtraKind.UniversalMfg,   ExtraKind.MfgUnlockAddon),
        (ExtraKind.UniversalMfg,   ExtraKind.Dlssg2030),
        (ExtraKind.MfgUnlockAddon, ExtraKind.Dlssg2030),
        (ExtraKind.RtxEncore,      ExtraKind.OptiScaler),
        (ExtraKind.RtxEncore,      ExtraKind.DlssEnabler),
        (ExtraKind.RtxEncore,      ExtraKind.UniversalMfg),
        (ExtraKind.RtxEncore,      ExtraKind.MfgUnlockAddon),
        (ExtraKind.RtxEncore,      ExtraKind.Dlssg2030),
        (ExtraKind.AnrStandalone,  ExtraKind.OptiScaler),
        (ExtraKind.AnrStandalone,  ExtraKind.DlssEnabler),
        (ExtraKind.AnrStandalone,  ExtraKind.RtxEncore),
    };

    internal static string ExtraDisplayName(ExtraKind kind) => kind switch
    {
        ExtraKind.OptiScaler     => "OptiScaler",
        ExtraKind.DlssEnabler    => "DLSS Enabler",
        ExtraKind.UniversalMfg   => "Universal MFG Unlocker",
        ExtraKind.MfgUnlockAddon => "MFG Unlock",
        ExtraKind.Dlssg2030      => "DLSSG for SM86",
        ExtraKind.RtxEncore      => "RTX Encore",
        ExtraKind.Hsf            => "HSF",
        ExtraKind.AnrStandalone  => AnrStandaloneService.DisplayName,
        _                        => kind.ToString(),
    };

    /// <summary>Short names for the button label (it's narrow in Tabs / Spotlight).</summary>
    private static string ExtraShortName(ExtraKind kind) => kind switch
    {
        ExtraKind.UniversalMfg  => "Universal MFG",
        ExtraKind.Dlssg2030     => "DLSSG for SM86",
        ExtraKind.AnrStandalone => AnrStandaloneService.ShortName,
        _                       => ExtraDisplayName(kind),
    };

    // Per-build memoization so the 7 ExtraBlocker calls during BuildExtrasSection scan disk once instead of 7x
    private GameCardViewModel? _extrasConflictCacheCard;
    private HashSet<ExtraKind>? _extrasConflictCacheSet;
    private bool? _extrasUnityBridgeInstalled;

    internal void BeginExtrasConflictBatch(GameCardViewModel card)
    {
        _extrasConflictCacheCard = card;
        _extrasConflictCacheSet = null;
        _extrasUnityBridgeInstalled = null;
    }

    internal void EndExtrasConflictBatch()
    {
        _extrasConflictCacheCard = null;
        _extrasConflictCacheSet = null;
        _extrasUnityBridgeInstalled = null;
    }

    private bool IsUnityBridgeInstalledCached(GameCardViewModel card)
    {
        if (ReferenceEquals(card, _extrasConflictCacheCard) && _extrasUnityBridgeInstalled.HasValue)
            return _extrasUnityBridgeInstalled.Value;
        bool installed = UnityBridgeService.IsInstalledIn(card.InstallPath ?? "");
        if (ReferenceEquals(card, _extrasConflictCacheCard))
            _extrasUnityBridgeInstalled = installed;
        return installed;
    }

    /// <summary>The extras installed in this game, using the same checks as the rows.</summary>
    internal HashSet<ExtraKind> GetInstalledExtras(GameCardViewModel card)
    {
        if (ReferenceEquals(card, _extrasConflictCacheCard) && _extrasConflictCacheSet != null)
            return _extrasConflictCacheSet;

        var vm          = _window.ViewModel;
        var gn          = card.GameName;
        var gs          = card.Source ?? "";
        var installPath = card.InstallPath ?? "";
        var set = new HashSet<ExtraKind>();
        if (card.IsOsInstalled)      set.Add(ExtraKind.OptiScaler);
        if (card.Rtx40MfgInstalled)  set.Add(ExtraKind.UniversalMfg);
        if (card.MfgAdaInstalled)    set.Add(ExtraKind.MfgUnlockAddon);
        if (!string.IsNullOrEmpty(installPath))
        {
            if (HsfService.IsInstalledIn(installPath, card.Is32Bit)) set.Add(ExtraKind.Hsf);
            if (App.Services.GetRequiredService<DlssEnablerService>().IsStandaloneInstalledIn(installPath, vm.GetDeInstalledAs(gn, gs)))
                set.Add(ExtraKind.DlssEnabler);
            if (App.Services.GetRequiredService<Dlssg20_30Service>().IsInstalledIn(installPath, vm.GetDlssg2030InstalledAs(gn, gs)))
                set.Add(ExtraKind.Dlssg2030);
            if (App.Services.GetRequiredService<RtxEncoreService>().IsInstalledIn(installPath, vm.GetRtxEncoreInstalledAs(gn, gs)))
                set.Add(ExtraKind.RtxEncore);
            if (AnrStandaloneService.IsInstalledIn(installPath))
                set.Add(ExtraKind.AnrStandalone);
        }
        if (ReferenceEquals(card, _extrasConflictCacheCard))
            _extrasConflictCacheSet = set;
        return set;
    }

    /// <summary>
    /// The installed extra that blocks installing <paramref name="self"/>, or null. Null when
    /// <paramref name="self"/> is already installed: reinstalling or updating it is still allowed.
    /// </summary>
    internal ExtraKind? ExtraBlocker(GameCardViewModel card, ExtraKind self)
    {
        var installed = GetInstalledExtras(card);
        if (installed.Contains(self)) return null;
        foreach (var (a, b) in ExclusiveExtras)
        {
            if (a == self && installed.Contains(b)) return b;
            if (b == self && installed.Contains(a)) return a;
        }
        return null;
    }

    /// <summary>Why <paramref name="self"/> can't be installed while <paramref name="blocker"/> is (row tooltip and Tune).</summary>
    internal static string ExtraBlockReason(ExtraKind self, ExtraKind blocker) =>
        L("{0} is installed in this game and can't be used together with {1}. Remove {0} first.", ExtraDisplayName(blocker), ExtraDisplayName(self));

    /// <summary>Disables an Extras install button because <paramref name="blocker"/> is installed.</summary>
    private static void ApplyExtraBlock(Button installBtn, TextBlock? label, ExtraKind self, ExtraKind blocker, string? reason = null)
    {
        reason ??= ExtraBlockReason(self, blocker);
        installBtn.IsEnabled        = false;
        installBtn.IsHitTestVisible = false;
        installBtn.Opacity          = 0.35;
        installBtn.Content          = L("Remove {0} first", ExtraShortName(blocker));
        ToolTipService.SetToolTip(installBtn, reason);
        // Disabled buttons show no tooltip: put the reason on the row's label too
        if (label != null)
        {
            var existing = ToolTipService.GetToolTip(label) as string;
            ToolTipService.SetToolTip(label, string.IsNullOrEmpty(existing) ? reason : $"{existing}\n\n{reason}");
        }
        CrashReporter.Log($"[DetailPanelBuilder.ApplyExtraBlock] {self} blocked by {blocker}");
    }
}
