// MainViewModel.CardMerge.cs -- what a scan may change on a card that's already shown.
// A scan reads the install records first and needs seconds to build its cards. Whatever is installed, updated or removed
// in that time (by the user, the auto-updater or RHI.Cli) is newer than the scan, so those components keep the shown card's state.

using RenoDXCommander.Models;

namespace RenoDXCommander.ViewModels;

public partial class MainViewModel
{
    /// <summary>
    /// Copies a freshly scanned card onto the one in the list (in place, so WinUI bindings fire), except the
    /// components in <paramref name="keep"/>. UI thread; copies values only, no file access.
    /// </summary>
    internal static void MergeFreshCard(GameCardViewModel e, GameCardViewModel f, CardParts keep)
    {
        // An update the check already found stays marked when the fresh scan only says Installed
        if (!keep.HasFlag(CardParts.RenoDx))
        {
            e.Status = (e.Status == GameStatus.UpdateAvailable && f.Status == GameStatus.Installed) ? GameStatus.UpdateAvailable : f.Status;
            e.InstalledRecord = f.InstalledRecord;
            e.InstalledAddonFileName = f.InstalledAddonFileName;
            e.RdxInstalledVersion = f.RdxInstalledVersion;
        }
        if (!keep.HasFlag(CardParts.ReShade))
        {
            e.RsStatus = (e.RsStatus == GameStatus.UpdateAvailable && f.RsStatus == GameStatus.Installed) ? GameStatus.UpdateAvailable : f.RsStatus;
            e.RsRecord = f.RsRecord;
            e.RsInstalledFile = f.RsInstalledFile;
            e.RsInstalledVersion = f.RsInstalledVersion;
        }
        if (!keep.HasFlag(CardParts.ReLimiter))
        {
            e.UlStatus = (e.UlStatus == GameStatus.UpdateAvailable && f.UlStatus == GameStatus.Installed) ? GameStatus.UpdateAvailable : f.UlStatus;
            e.UlInstalledFile = f.UlInstalledFile;
            e.UlInstalledVersion = f.UlInstalledVersion;
        }
        if (!keep.HasFlag(CardParts.DisplayCommander))
        {
            e.DcStatus = (e.DcStatus == GameStatus.UpdateAvailable && f.DcStatus == GameStatus.Installed) ? GameStatus.UpdateAvailable : f.DcStatus;
            e.DcInstalledFile = f.DcInstalledFile;
            e.DcInstalledVersion = f.DcInstalledVersion;
        }
        if (!keep.HasFlag(CardParts.OptiScaler))
        {
            e.OsStatus = (e.OsStatus == GameStatus.UpdateAvailable && f.OsStatus == GameStatus.Installed) ? GameStatus.UpdateAvailable : f.OsStatus;
            e.OsInstalledFile = f.OsInstalledFile;
            e.OsInstalledVersion = f.OsInstalledVersion;
        }
        if (!keep.HasFlag(CardParts.REFramework))
        {
            e.RefStatus = (e.RefStatus == GameStatus.UpdateAvailable && f.RefStatus == GameStatus.Installed) ? GameStatus.UpdateAvailable : f.RefStatus;
            e.RefRecord = f.RefRecord;
            e.RefInstalledVersion = f.RefInstalledVersion;
        }
        if (!keep.HasFlag(CardParts.Luma))
        {
            e.LumaStatus = (e.LumaStatus == GameStatus.UpdateAvailable && f.LumaStatus == GameStatus.Installed) ? GameStatus.UpdateAvailable : f.LumaStatus;
            e.LumaRecord = f.LumaRecord;
        }
        // DXVK decides which API the game runs on, so those go together
        if (!keep.HasFlag(CardParts.Dxvk))
        {
            e.GraphicsApi = f.GraphicsApi;
            e.DetectedApis = f.DetectedApis;
            e.IsDualApiGame = f.IsDualApiGame;
            e.DxvkStatus = (e.DxvkStatus == GameStatus.UpdateAvailable && f.DxvkStatus == GameStatus.Installed) ? GameStatus.UpdateAvailable : f.DxvkStatus;
            e.DxvkInstalledVersion = f.DxvkInstalledVersion;
            e.DxvkRecord = f.DxvkRecord;
            e.DxvkEnabled = f.DxvkEnabled;
        }
        if (!keep.HasFlag(CardParts.AntiDeadzone)) e.AntiDeadzoneDll = f.AntiDeadzoneDll;
        if (!keep.HasFlag(CardParts.Gyro4All))
        {
            e.Gyro4AllRecord = f.Gyro4AllRecord;
        }
        if (!keep.HasFlag(CardParts.DofFix))
        {
            e.DofFixStatus = (e.DofFixStatus == GameStatus.UpdateAvailable && f.DofFixStatus == GameStatus.Installed) ? GameStatus.UpdateAvailable : f.DofFixStatus;
            e.DofFixInstalledVersion = f.DofFixInstalledVersion;
        }
        // Update mutable properties in-place so WinUI bindings fire
        e.Mod                = f.Mod;
        e.NexusModsUrl       = f.NexusModsUrl;
        e.PcgwUrl            = f.PcgwUrl;
        e.UwFixUrl        = f.UwFixUrl;
        e.UwFixSource     = f.UwFixSource;
        e.UltraPlusUrl    = f.UltraPlusUrl;
        e.EngineHint         = f.EngineHint;
        e.Is32Bit            = f.Is32Bit;
        e.WikiStatus         = f.WikiStatus;
        e.Maintainer         = f.Maintainer;
        e.InstallPath        = f.InstallPath;
        e.Source             = f.Source;
        e.IsGenericMod       = f.IsGenericMod;
        e.IsExternalOnly     = f.IsExternalOnly;
        e.ExternalUrl        = f.ExternalUrl;
        e.ExternalLabel      = f.ExternalLabel;
        e.NexusUrl           = f.NexusUrl;
        e.DiscordUrl         = f.DiscordUrl;
        e.NameUrl            = f.NameUrl;
        e.Notes              = f.Notes;
        e.NotesUrl           = f.NotesUrl;
        e.NotesUrlLabel      = f.NotesUrlLabel;
        e.UseUeExtended      = f.UseUeExtended;
        e.IsRtxHdrEnabled    = f.IsRtxHdrEnabled;
        e.DetectedGame           = f.DetectedGame;
        // A Luma mod dropped in during the scan isn't in the fresh card yet
        if (!keep.HasFlag(CardParts.Luma) || f.LumaMod != null) e.LumaMod = f.LumaMod;
        e.IsLumaMode             = false;
        e.LumaNotes              = f.LumaNotes;
        e.LumaNotesUrl           = f.LumaNotesUrl;
        e.LumaNotesUrlLabel      = f.LumaNotesUrlLabel;
        e.LumaHdrSupported       = f.LumaHdrSupported;
        e.LumaDlssFsrSupported   = f.LumaDlssFsrSupported;
        e.IsNativeHdrGame        = f.IsNativeHdrGame;
        e.IsManifestUeExtended   = f.IsManifestUeExtended;
        e.EngineIniProjectOverride = f.EngineIniProjectOverride;
        e.GameConfigRootPath      = f.GameConfigRootPath;
        e.DllOverrideEnabled      = f.DllOverrideEnabled;
        e.ExcludeFromUpdateAllReShade = f.ExcludeFromUpdateAllReShade;
        e.ExcludeFromUpdateAllRenoDx  = f.ExcludeFromUpdateAllRenoDx;
        e.ExcludeFromUpdateAllUl      = f.ExcludeFromUpdateAllUl;
        e.ExcludeFromUpdateAllDc      = f.ExcludeFromUpdateAllDc;
        e.UseNormalReShade        = f.UseNormalReShade;
        e.ShaderModeOverride      = f.ShaderModeOverride;

        // ── Manifest per-game flags ──────────────────────────────
        // The cache phase only knows last session's manifest, and no Steam data: without these the
        // anti-cheat list / DXVK API overrides stayed as they were until Refresh.
        e.IsDxvkBlacklisted       = f.IsDxvkBlacklisted;
        if (e.DetectedGame != null && f.DetectedGame != null)
            e.DetectedGame.IsVacProtected = f.DetectedGame.IsVacProtected;
        e.HasDxvkApiOverride      = f.HasDxvkApiOverride;
        // A game update can change the engine (RE Framework row), and the emulator's add-on
        // list comes from the manifest, which the cache phase may not have had.
        e.IsREEngineGame          = f.IsREEngineGame;
        if (f.IsEmulator) e.EmulatorAddonNames = f.EmulatorAddonNames;

        // ── DOF Fix (eligibility uses the manifest's skip / force lists, unknown in the cache phase) ──
        e.IsDofFixEligible        = f.IsDofFixEligible;

        e.ExcludeFromUpdateAllDxvk = f.ExcludeFromUpdateAllDxvk;

        // ── DLSS / Streamline fields ─────────────────────────────
        // The fresh card's versions and backup flags were re-read from disk just before this
        // UI step (see below), so this only copies values: no file access on the UI thread.
        if (f.DlssDetection != null)
            e.CopyDlssStateFrom(f);
    }

    /// <summary>The card in the list for the same game and store as <paramref name="card"/>, which may be a scan's own copy.</summary>
    internal static GameCardViewModel? ShownCardFor(GameCardViewModel card, IReadOnlyList<GameCardViewModel> shown)
        => shown.FirstOrDefault(c => ReferenceEquals(c, card))
           ?? shown.FirstOrDefault(c => GameKey.FromCard(card.GameName, card.Source).Matches(c.GameName, c.Source));

    /// <summary>
    /// Refresh builds every card anew. A game whose components changed or are being worked on since
    /// <paramref name="scanStart"/> keeps its old card, updated from the fresh one: a running install reports to that
    /// card, and the fresh one was built from records older than a finished one. UI thread.
    /// </summary>
    internal static List<GameCardViewModel> KeepCardsInUse(List<GameCardViewModel> fresh, IReadOnlyList<GameCardViewModel> shown,
        CardInstallSnapshot scanStart, Action<string>? log = null)
    {
        var inUse = new Dictionary<string, (GameCardViewModel Card, CardParts Parts)>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in shown)
        {
            var parts = scanStart.ChangedSince(c);
            if (parts != CardParts.None) inUse.TryAdd(GameKey.FromCard(c.GameName, c.Source).ToKey(), (c, parts));
        }
        if (inUse.Count == 0) return fresh;

        return fresh.Select(f =>
        {
            if (!inUse.Remove(GameKey.FromCard(f.GameName, f.Source).ToKey(), out var old)) return f;
            log?.Invoke($"[MainViewModel.KeepCardsInUse] '{f.GameName}': {old.Parts} changed during the scan — kept");
            MergeFreshCard(old.Card, f, old.Parts);
            return old.Card;
        }).ToList();
    }
}
