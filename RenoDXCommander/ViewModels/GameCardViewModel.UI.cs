using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.ViewModels;

// UI state: IsSelected, CardHighlighted, ComponentExpanded, sidebar props, visibility, display
public partial class GameCardViewModel
{
    // ── Sidebar item styling (computed from IsSelected + managed state) ────────────
    private string SidebarItemBackgroundRaw => IsRunning ? "#1A3A20" : IsSelected || IsMultiSelected ? "#1A2840" : "Transparent";
    private string SidebarItemBorderBrushRaw => IsRunning ? "#2A5A30" : IsSelected || IsMultiSelected ? "#2A4060" : "Transparent";
    private string SidebarItemForegroundRaw => IsSelected || IsMultiSelected ? "#E2E8FF"
        : IsSidebarRsInstalled ? "#C8D4E8"   // brighter — ReShade is installed
        : "#5A6880";                         // dimmer — ReShade not installed

    // Bound in XAML as strings (each binding makes its own brush), so they carry the colour theme's version
    public string SidebarItemBackground => Services.ThemeService.MapHex(SidebarItemBackgroundRaw);
    public string SidebarItemBorderBrush => Services.ThemeService.MapHex(SidebarItemBorderBrushRaw);
    public string SidebarItemForeground => Services.ThemeService.MapHex(SidebarItemForegroundRaw);

    /// <summary>The colour theme changed: re-read the bound colour strings.</summary>
    public void NotifyThemeChanged() => NotifySidebarProps();

    /// <summary>Same definition as the "N ReShade" count (FilterViewModel.UpdateCounts).</summary>
    private bool IsSidebarRsInstalled => RsStatus == GameStatus.Installed || RsStatus == GameStatus.UpdateAvailable;

    /// <summary>Tooltip for the sidebar row: full name (the text trims) plus what the styling means.</summary>
    public string SidebarTooltip
    {
        get
        {
            var tip = GameName;
            if (IsRunning) tip += "\n" + L("Running now (green background).");
            if (!IsSidebarRsInstalled) tip += "\n" + L("ReShade isn't installed for this game.");
            return tip;
        }
    }

    // SidebarItemForeground is already raised wherever its inputs change (RsStatus, IsSelected,
    // IsRunning, bulk refresh); piggy-back on it so the tooltip stays in sync without touching
    // every notifier.
    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is nameof(SidebarItemForeground) or nameof(GameName))
            base.OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs(nameof(SidebarTooltip)));
    }

    // Card highlight styling (computed from CardHighlighted)
    public string CardBackground => CardHighlighted ? "#1A2840" : "#141820";
    public string CardBorderBrush => CardHighlighted ? "#2A4060" : "#1E2430";

    // ── Card grid: component status dot colors ────────────────────────────────────
    private static string StatusDotColor(GameStatus s, bool installing) =>
        installing   ? "#2196F3"
        : s == GameStatus.Installed       ? "#4CAF50"
        : s == GameStatus.UpdateAvailable ? "#FF9800"
        : "#5A6880";

    public string CardRdxStatusDot  => StatusDotColor(Status, IsInstalling);
    public string CardRsStatusDot   => RequiresVulkanInstall
        ? (RsIsInstalling ? "#2196F3" : _vulkanLayerInstalled ? "#4CAF50" : "#5A6880")
        : StatusDotColor(RsStatus, RsIsInstalling);
    public string CardLumaStatusDot => StatusDotColor(LumaStatus, IsLumaInstalling);

    /// <summary>True when the Luma status dot should be visible on the card grid.</summary>
    public bool CardLumaVisible => LumaFeatureEnabled && LumaMod != null && IsLumaInstalled;

    // ── Card grid: action and info properties ─────────────────────────────────────
    /// <summary>Label for the card's primary action button.</summary>
    public string CardPrimaryActionLabel
    {
        get
        {
            // Both RenoDX and Luma rows are always visible — use RenoDX status for the primary action
            var effectiveStatus = Status;
            var effectiveInstalling = IsInstalling;

            if (effectiveInstalling) return L("Installing...");
            if (IsManaged)
            {
                // Any component has an update available → show update icon
                if (effectiveStatus == GameStatus.UpdateAvailable
                    || RsStatus == GameStatus.UpdateAvailable
                    || LumaStatus == GameStatus.UpdateAvailable)
                    return L("⬆  Manage");
                return L("↺  Manage");
            }
            return L("⬇  Install");
        }
    }

    /// <summary>True when the game has notes or a wiki/name link — shows info indicator on card.</summary>
    public bool HasInfoIndicator => HasNotes || HasNameUrl;

    /// <summary>False when any component is currently installing — disables card install button.</summary>
    public bool CanCardInstall => !IsInstalling && !RsIsInstalling && !IsLumaInstalling && !UlIsInstalling && !DcIsInstalling;

    // ── Per-component install enabled (card install flyout) ───────────────────────
    public bool CardRdxInstallEnabled  => !IsInstalling && Mod?.SnapshotUrl != null && !IsExternalOnly;
    public bool CardRsInstallEnabled   => !RsIsInstalling;
    public bool CardLumaInstallEnabled => !IsLumaInstalling && (LumaMod?.DownloadUrl != null || LumaMod?.NexusUrl != null || LumaMod?.DiscordUrl != null); // no ReShade needed first: Luma's install adds it

    private void NotifySidebarProps()
    {
        OnPropertyChanged(nameof(SidebarItemBackground));
        OnPropertyChanged(nameof(SidebarItemBorderBrush));
        OnPropertyChanged(nameof(SidebarItemForeground));
        OnPropertyChanged(nameof(IsManaged));
    }

    partial void OnIsSelectedChanged(bool value) => NotifySidebarProps();
    partial void OnIsMultiSelectedChanged(bool value) => NotifySidebarProps();
    partial void OnIsRunningChanged(bool value) => NotifySidebarProps();
    partial void OnCardHighlightedChanged(bool value)
    {
        OnPropertyChanged(nameof(CardBackground));
        OnPropertyChanged(nameof(CardBorderBrush));
    }

    /// <summary>Visibility for the individual component detail section.</summary>
    public Visibility ComponentDetailVisibility => ComponentExpanded ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Chevron glyph for expand/collapse.</summary>
    public string ExpandChevron => ComponentExpanded ? "▲" : "▼";

    partial void OnComponentExpandedChanged(bool value)
    {
        OnPropertyChanged(nameof(ComponentDetailVisibility));
        OnPropertyChanged(nameof(ExpandChevron));
    }

    // ── Derived display ───────────────────────────────────────────────────────────

    public string WikiStatusLabel => WikiStatus == "✅" ? L("✅ Working")
                                   : WikiStatus == "🚧" ? L("🚧 In Progress")
                                   : WikiStatus == "?"  ? L("⚠️ May Work")
                                   : WikiStatus == "💬" ? L("💬 Discord")
                                   : WikiStatus == "🌐" ? L("🌐 Nexus")
                                   : WikiStatus == "—" && IsGenericMod ? L("⚠️ May Work")
                                   : "";

    /// <summary>
    /// Returns just the wiki status icon for grid card display.
    /// </summary>
    public string WikiStatusIcon => EffectiveLumaMode ? ""
                                  : WikiStatus == "✅" ? ""
                                  : WikiStatus == "🚧" ? "🚧"
                                  : WikiStatus == "?"  ? "⚠️"
                                  : WikiStatus == "💬" ? "💬"
                                  : WikiStatus == "🌐" ? "🌐"
                                  : WikiStatus == "—" && IsGenericMod ? "⚠️"
                                  : "❓";

    /// <summary>Whether the wiki status icon should be visible on grid cards (hidden in Luma mode).</summary>
    public bool WikiStatusIconVisible => !EffectiveLumaMode;

    // Badge colours change per status to make them visually distinct
    public string WikiStatusBadgeBackground  => WikiStatus == "💬" ? "#201838"
                                              : WikiStatus == "🌐" ? "#182840"
                                              : WikiStatus == "?"  ? "#201C10"
                                              : "#1A2030";
    public string WikiStatusBadgeBorderBrush => WikiStatus == "💬" ? "#3A2860"
                                              : WikiStatus == "🌐" ? "#2A4468"
                                              : WikiStatus == "?"  ? "#403018"
                                              : "#283240";
    public string WikiStatusBadgeForeground  => WikiStatus == "💬" ? "#B898E8"
                                              : WikiStatus == "🌐" ? "#7AACDD"
                                              : WikiStatus == "?"  ? "#D4A856"
                                              : "#A0AABB";

    public string SourceIcon => Source switch
    {
        "Steam" => "🟦", "GOG" => "🟣", "Epic" => "🟤", "EA App" => "🟧",
        "Ubisoft" => "🟠", "Manual" => "🔧", _ => "🎮"
    };

    public string? SourceIconPath => Source switch
    {
        "Steam"      => "Assets/icons/steam.ico",
        "GOG"        => "Assets/icons/gog.ico",
        "Epic"       => "Assets/icons/epic.ico",
        "EA App"     => "Assets/icons/ea.ico",
        "Xbox"       => "Assets/icons/xbox.ico",
        "Ubisoft"    => "Assets/icons/ubisoft.ico",
        "Battle.net" => "Assets/icons/battlenet.ico",
        "Rockstar"   => "Assets/icons/rockstar.ico",
        _            => null
    };

    // Shared UI-thread cache of the 8 store icons (decoded once at 32px instead of per row).
    private static readonly Dictionary<string, Microsoft.UI.Xaml.Media.Imaging.BitmapImage> s_sourceIconBitmaps = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Shared cached BitmapImage for the game's store icon (null when no icon asset exists).</summary>
    public Microsoft.UI.Xaml.Media.Imaging.BitmapImage? SourceIconBitmap
    {
        get
        {
            var path = SourceIconPath;
            if (path == null) return null;
            if (s_sourceIconBitmaps.TryGetValue(path, out var cached))
                return cached;
            var bmp = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage
            {
                DecodePixelWidth = 32,
                UriSource = new Uri($"ms-appx:///{path}"),
            };
            s_sourceIconBitmaps[path] = bmp;
            return bmp;
        }
    }

    /// <summary>
    /// Returns a pack URI for the source icon, or a dummy transparent URI when no icon exists.
    /// </summary>
    public Uri SourceIconUri => SourceIconPath != null
        ? new Uri($"ms-appx:///{SourceIconPath}")
        : new Uri("ms-appx:///Assets/icons/steam.ico");

    public bool HasSourceIcon => SourceIconPath != null;

    public Visibility SourceIconImageVisibility =>
        SourceIconPath != null ? Visibility.Visible : Visibility.Collapsed;

    public Visibility SourceIconTextVisibility =>
        SourceIconPath == null ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Visible when the game is flagged as 32-bit (shows badge next to source/engine).</summary>
    public Visibility Is32BitBadgeVisibility => Is32Bit ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Visible on 32-bit UE cards — shows WIP placeholder instead of install button.</summary>
    public Visibility Is32BitUeWipVisibility =>
        (Is32Bit && IsGenericMod && EngineHint.Contains("Unreal") && !EngineHint.Contains("Legacy"))
            ? Visibility.Visible : Visibility.Collapsed;

    public string InstallPathDisplay
    {
        get
        {
            if (string.IsNullOrEmpty(InstallPath)) return "";
            var parts = InstallPath.TrimEnd('\\', '/').Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
            return parts.Length > 2 ? $"...\\{parts[^2]}\\{parts[^1]}" : InstallPath;
        }
    }

    public string InstalledFileLabel  => InstalledAddonFileName != null ? $"📦 {InstalledAddonFileName}" : "";
    public bool HasNotes              => !string.IsNullOrWhiteSpace(Notes);
    public bool HasDualBitMod         => Mod?.HasBothBitVersions == true;
    public bool HasExtraLinks         => NexusUrl != null || (DiscordUrl != null && EffectiveLumaMode) || IsExternalOnly;
    public bool HasNexusModsUrl       => !string.IsNullOrEmpty(NexusModsUrl);
    public bool HasPcgwUrl            => !string.IsNullOrEmpty(PcgwUrl);
    public bool HasUwFixUrl        => !string.IsNullOrEmpty(UwFixUrl);
    public bool HasUltraPlusUrl    => !string.IsNullOrEmpty(UltraPlusUrl);
    public bool HasNameUrl            => !string.IsNullOrEmpty(NameUrl);
    public string HideButtonLabel     => IsHidden ? L("👁 Show") : L("🚫 Hide");
    public string StarForeground       => IsFavourite ? "#FFD700" : "#282840";
    public Visibility IsFavouriteVisibility      => IsFavourite ? Visibility.Visible : Visibility.Collapsed;
    public Visibility IsNotFavouriteVisibility   => IsFavourite ? Visibility.Collapsed : Visibility.Visible;

    // ── Visibility ────────────────────────────────────────────────────────────────

    public Visibility SourceBadgeVisibility      => string.IsNullOrEmpty(Source) ? Visibility.Collapsed : Visibility.Visible;
    public Visibility GenericBadgeVisibility     => IsGenericMod ? Visibility.Visible : Visibility.Collapsed;
    public string GraphicsApiLabel               => GraphicsApiDetector.GetMultiLabel(DetectedApis, GraphicsApi);
    public bool HasGraphicsApiBadge              => GraphicsApi != GraphicsApiType.Unknown;
    public Visibility NotesButtonVisibility      => HasNotes ? Visibility.Visible : Visibility.Collapsed;
    public Visibility ProgressVisibility         => IsInstalling ? Visibility.Visible : Visibility.Collapsed;
    public Visibility MessageVisibility          => string.IsNullOrEmpty(ActionMessage) ? Visibility.Collapsed : Visibility.Visible;
    public Visibility ExternalBtnVisibility      => IsExternalOnly && !EffectiveLumaMode && CombinedRowVisibility == Visibility.Collapsed ? Visibility.Visible : Visibility.Collapsed;
    public Visibility ExtraLinkVisibility        => HasExtraLinks ? Visibility.Visible : Visibility.Collapsed;
    public Visibility InstalledFileLabelVisible  => !string.IsNullOrEmpty(InstalledAddonFileName) ? Visibility.Visible : Visibility.Collapsed;
    public Visibility InstallOnlyBtnVisibility   => (!IsExternalOnly && Mod?.SnapshotUrl != null
                                                      && Status == GameStatus.Available
                                                      && Is32BitUeWipVisibility == Visibility.Collapsed)
                                                      ? Visibility.Visible : Visibility.Collapsed;
    public Visibility ReinstallRowVisibility     => (!IsExternalOnly && Mod?.SnapshotUrl != null
                                                      && (Status == GameStatus.Installed || Status == GameStatus.UpdateAvailable))
                                                      ? Visibility.Visible : Visibility.Collapsed;
    public Visibility DualBitInstallVisibility   => Visibility.Collapsed;
    public Visibility UpdateBadgeVisibility      => ((Status == GameStatus.UpdateAvailable && !ExcludeFromUpdateAllRenoDx && (!string.IsNullOrEmpty(RdxInstalledVersion) || !string.IsNullOrEmpty(InstalledAddonFileName) || IsExternalOnly || IsEmulator))
                                                      || (RsStatus == GameStatus.UpdateAvailable && !ExcludeFromUpdateAllReShade && !EffectiveLumaMode)
                                                      || (UlStatus == GameStatus.UpdateAvailable && !ExcludeFromUpdateAllUl)
                                                      || (DcStatus == GameStatus.UpdateAvailable && !ExcludeFromUpdateAllDc)
                                                      || (OsStatus == GameStatus.UpdateAvailable && !ExcludeFromUpdateAllOs)
                                                      || (DxvkStatus == GameStatus.UpdateAvailable && !ExcludeFromUpdateAllDxvk)
                                                      || (LumaStatus == GameStatus.UpdateAvailable && !ExcludeFromUpdateAllLuma)
                                                      || (RefStatus == GameStatus.UpdateAvailable && !ExcludeFromUpdateAllRef)
                                                      || (DofFixStatus == GameStatus.UpdateAvailable && !ExcludeFromUpdateAllDofFix))
                                                      ? Visibility.Visible : Visibility.Collapsed;
    public Visibility IsHiddenVisibility         => IsHidden ? Visibility.Visible : Visibility.Collapsed;
    public Visibility IsNotHiddenVisibility      => IsHidden ? Visibility.Collapsed : Visibility.Visible;
    public Visibility NoModVisibility            => Visibility.Collapsed;
    public Visibility SwitchToLumaVisibility     => (Mod == null && string.IsNullOrEmpty(InstalledAddonFileName)
                                                      && !EffectiveLumaMode
                                                      && LumaFeatureEnabled && IsLumaAvailable)
                                                      ? Visibility.Visible : Visibility.Collapsed;

    partial void OnVulkanRenderingPathChanged(string value)
    {
        OnPropertyChanged(nameof(RequiresVulkanInstall));
        OnPropertyChanged(nameof(IsVulkanOnly));
        OnPropertyChanged(nameof(CardRsStatusDot));
    }

    partial void OnIsHiddenChanged(bool value) => OnPropertyChanged(nameof(HideButtonLabel));
    partial void OnIsFavouriteChanged(bool value)
    {
        OnPropertyChanged(nameof(StarForeground));
        OnPropertyChanged(nameof(IsFavouriteVisibility));
        OnPropertyChanged(nameof(IsNotFavouriteVisibility));
    }
    partial void OnInstallPathChanged(string value) => OnPropertyChanged(nameof(InstallPathDisplay));
    partial void OnSourceChanged(string value) => OnPropertyChanged(nameof(SourceBadgeVisibility));

    // ── Mod author computed properties ────────────────────────────────────────────

    /// <summary>
    /// Returns the author(s) to display for this game card.
    /// - Generic UE (not UE-Extended): ShortFuse
    /// - UE-Extended (manifest or toggled): Marat only
    /// - Generic Unity: Voosh
    /// - Named mods: wiki Maintainer field, split on "&amp;"
    /// </summary>
    /// <summary>Display-name overrides for wiki maintainer handles.</summary>
    private static readonly Dictionary<string, string> AuthorDisplayNames =
        new(StringComparer.OrdinalIgnoreCase)
    {
        ["oopydoopy"] = "Jon",
    };

    /// <summary>Donation page URLs keyed by display name (after resolution).</summary>
    private static readonly Dictionary<string, string> AuthorDonationUrls =
        new(StringComparer.OrdinalIgnoreCase)
    {
        ["ShortFuse"] = "https://ko-fi.com/shortfuse",
        ["Jon"]       = "https://ko-fi.com/kickfister",
        ["Forge"]     = "https://ko-fi.com/forge87682",
        ["Voosh"]     = "https://ko-fi.com/notvoosh",
        ["Musa"]      = "https://ko-fi.com/musaqh",
        ["Pumbo"]     = "https://ko-fi.com/pumbo",
        ["Nukem"]     = "https://ko-fi.com/nukem9",
        ["Lilium"]    = "https://ko-fi.com/endlesslyflowering",
        ["Bit Viper"] = "https://ko-fi.com/bitviper",
    };

    /// <summary>Patreon page URLs keyed by display name (manifest "patreonUrls").</summary>
    private static readonly Dictionary<string, string> AuthorPatreonUrls =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>What each author is known for, keyed by display name. Shown in the Donate dialog.</summary>
    internal static readonly Dictionary<string, string> AuthorRoles =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Returns the donation URL for the given author display name, or null if none is known.</summary>
    public static string? GetAuthorDonationUrl(string displayName)
    {
        // Strip "RenoDX: " or "Luma: " prefix before lookup
        var name = displayName;
        var colonIdx = displayName.IndexOf(": ", StringComparison.Ordinal);
        if (colonIdx >= 0) name = displayName.Substring(colonIdx + 2);
        // Ko-fi first; an author with only a Patreon gets that
        if (AuthorDonationUrls.TryGetValue(name, out var url)) return url;
        return AuthorPatreonUrls.TryGetValue(name, out var patreon) ? patreon : null;
    }

    /// <summary>Returns all known author → Patreon URL pairs (manifest-merged).</summary>
    public static IReadOnlyDictionary<string, string> GetAllPatreonUrls()
        => AuthorPatreonUrls;

    /// <summary>Returns a snapshot of all known author → donation URL pairs (manifest-merged).</summary>
    public static IReadOnlyDictionary<string, string> GetAllDonationUrls()
        => AuthorDonationUrls;

    /// <summary>
    /// Merges manifest-provided donation URLs, display-name overrides, and author roles
    /// into the in-memory dictionaries. Manifest entries take priority over hardcoded ones.
    /// </summary>
    public static void MergeManifestAuthorData(
        Dictionary<string, string>? donationUrls,
        Dictionary<string, string>? displayNames,
        Dictionary<string, string>? authorRoles,
        Dictionary<string, string>? patreonUrls = null)
    {
        if (patreonUrls != null)
            foreach (var (key, value) in patreonUrls)
                AuthorPatreonUrls[key] = value;

        if (displayNames != null)
            foreach (var (key, value) in displayNames)
                AuthorDisplayNames[key] = value;

        if (donationUrls != null)
            foreach (var (key, value) in donationUrls)
                AuthorDonationUrls[key] = value;

        if (authorRoles != null)
            foreach (var (key, value) in authorRoles)
                AuthorRoles[key] = value;
    }

    /// <summary>Splits an author string on '&amp;' or ' and ' (case-insensitive), trims, and drops empties.</summary>
    private static IEnumerable<string> SplitAuthors(string raw) =>
        System.Text.RegularExpressions.Regex.Split(raw, @"\s+and\s+|&", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
            .Select(a => a.Trim())
            .Where(a => a.Length > 0);

    /// <summary>Resolves a single author segment to its display name.
    /// Strips parenthesised aliases (e.g. "oopydoopy (Jon)") before lookup.</summary>
    private static string ResolveAuthorName(string raw)
    {
        // Strip trailing parenthesised alias: "oopydoopy (Jon)" → "oopydoopy"
        var parenIdx = raw.IndexOf('(');
        var key = (parenIdx > 0 ? raw[..parenIdx].Trim() : raw);
        return AuthorDisplayNames.TryGetValue(key, out var display) ? display : raw;
    }

    public string[] AuthorList
    {
        get
        {
            bool lumaInstalled = LumaStatus is GameStatus.Installed or GameStatus.UpdateAvailable;
            bool lumaAvailable = LumaMod != null && !string.IsNullOrWhiteSpace(LumaMod.Author);

            // Determine the RenoDX author string (null if none)
            string? rdxAuthor = null;
            if (UseUeExtended || IsManifestUeExtended)
                rdxAuthor = "Marat";
            else if (!string.IsNullOrWhiteSpace(Maintainer))
                rdxAuthor = string.Join(", ", SplitAuthors(Maintainer).Select(ResolveAuthorName));
            else if (IsGenericMod)
            {
                if (EngineHint?.Contains("Unreal", StringComparison.OrdinalIgnoreCase) == true)
                    rdxAuthor = "ShortFuse";
                else if (EngineHint?.Contains("Unity", StringComparison.OrdinalIgnoreCase) == true)
                    rdxAuthor = "Voosh";
            }

            string? lumaAuthor = lumaAvailable ? LumaMod!.Author : null;

            // Both present: prefix both so the user knows which is which
            if (rdxAuthor != null && lumaAuthor != null && (lumaInstalled || lumaAvailable))
            {
                return new[]
                {
                    $"RenoDX: {rdxAuthor}",
                    $"Luma: {lumaAuthor}",
                };
            }

            // Luma installed but no RenoDX author, or Luma author with no RenoDX
            if (lumaInstalled && lumaAuthor != null)
                return new[] { $"Luma: {lumaAuthor}" };

            // Luma available only (not installed) — show Luma author when no RenoDX author
            if (lumaAvailable && rdxAuthor == null)
                return new[] { $"Luma: {lumaAuthor}" };

            // RenoDX only: prefixed too, so the badge says what the name is
            if (rdxAuthor != null)
                return new[] { $"RenoDX: {rdxAuthor}" };

            return Array.Empty<string>();
        }
    }

    /// <summary>True when at least one author name is present.</summary>
    public bool HasAuthors => AuthorList.Length > 0;
}
