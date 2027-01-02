using System.Reflection;
using System.Text.Json.Nodes;
using RenoDXCommander.Models;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander.Services;

/// <summary>
/// What a control pipe request may do to a game, and the JSON it gets back. No UI here, so it is unit-tested;
/// MainWindow.Control.cs runs the installs themselves.
/// </summary>
public static partial class ControlCommands
{
    /// <summary>
    /// The cards an update of <paramref name="targets"/> passes to the ReShade update. Vulkan games share one ReShade layer,
    /// so when a target uses it, every Vulkan game goes along: their update exclusions and channels decide about the layer.
    /// While one of them runs, no Vulkan game is updated and <c>Running</c> is its name.
    /// </summary>
    internal static (List<GameCardViewModel> Cards, string? Running) ReShadeUpdateCards(
        IReadOnlyList<GameCardViewModel> targets, IReadOnlyList<GameCardViewModel> allCards)
    {
        var cards = targets.Where(c => !c.RequiresVulkanInstall).ToList();
        if (!targets.Any(c => c.RequiresVulkanInstall && !c.IsLumaMode && c.RsStatus is GameStatus.Installed or GameStatus.UpdateAvailable))
            return (cards, null);
        var vulkan = allCards.Where(c => c.RequiresVulkanInstall && !c.IsHidden).ToList();
        if (vulkan.FirstOrDefault(c => c.IsRunning) is { } running) return (cards, running.GameName);
        cards.AddRange(vulkan);
        return (cards, null);
    }

    /// <summary>The game a request names, or the error to send back instead.</summary>
    public static ControlReply? FindGame(IEnumerable<GameCardViewModel> cards, ControlRequest request, out GameCardViewModel card)
    {
        card = null!;
        if (string.IsNullOrWhiteSpace(request.Game))
            return ControlErrors.NeedsGame(request.Command);

        var match = ControlGameMatch.Find(cards, c => c.GameName, c => c.Source ?? "", request.Game, request.Store);
        if (match.Matches.Count == 0)
            return ControlErrors.NotFound(request.Game, request.Store, match.Suggestions);
        if (match.Matches.Count > 1)
            return ControlErrors.Ambiguous(request.Game, match.Matches.Select(c => c.Source ?? ""));

        card = match.Matches[0];
        return null;
    }

    /// <summary>Commands that don't touch game folders, so they also work while a game's mods are set aside (safe mode).</summary>
    public static bool WorksInSafeMode(string command) => command is
        "list" or "status" or "launch" or "report" or "game-mods-back" or "dlss-status" or "dlss-versions" or "display-mode-list"
        or "game-hide" or "game-unhide" or "game-pin" or "game-unpin" or "game-launch-args" or "game-size" or "game-times"
        or "game-notes" or "game-info" or "recommended-list" or "custom-dll-list" or "tune-list" or "tune-options" or "monitors" or "display-mode-options"
        or "zerohook" or "ultraplus-manager" or "starlit-observatory" or "capture";

    /// <summary>What a refusal depends on besides the card. Read before the request runs (the folder check off the UI thread).</summary>
    public record RefusalContext(bool TuneRunning, bool FolderFound, bool LumaWarningDismissed);

    /// <summary>
    /// Cases a request can't go through because the button handles them with its own dialog (missing folder,
    /// RTX HDR, the Luma + RenoDX warning) or doesn't offer them (ReShade that came with Luma). Null when it may run.
    /// Extras get their own reason from TuneExtraBlocked afterwards (UI thread).
    /// </summary>
    public static ControlReply? Refusal(GameCardViewModel card, string id, bool installing, RefusalContext context)
    {
        if (context.TuneRunning || card.IsInstalling || card.RsIsInstalling)
            return ControlErrors.GameBusy(card.GameName);
        if (!context.FolderFound)
            return ControlErrors.FolderMissing(card.GameName, card.InstallPath);

        return id switch
        {
            BackupComponents.ReShade when !installing && card.RsStatus is not (GameStatus.Installed or GameStatus.UpdateAvailable)
                                          && card.IsLumaInstalled => ControlErrors.ReShadeFromLuma(card.GameName),
            BackupComponents.RenoDx when installing => RenoDxRefusal(card, context),
            BackupComponents.Luma when installing && card.IsRdxInstalled && !context.LumaWarningDismissed
                => ControlErrors.LumaOnRenoDx(card.GameName),
            // Their rows only show in games they're for
            BackupComponents.ReFramework when installing && !card.IsREEngineGame
                => ControlErrors.NotForGame(id, $"{card.GameName} isn't an RE Engine game."),
            BackupComponents.DofFix when installing && !card.IsDofFixEligible
                => ControlErrors.NotForGame(id, $"RHI doesn't offer it for {card.GameName}."),
            _ => null,
        };
    }

    private static ControlReply? RenoDxRefusal(GameCardViewModel card, RefusalContext context)
    {
        if (card.IsExternalOnly) return ControlErrors.ExternalMod(card.GameName, card.ExternalUrl);
        if (card.IsRtxHdrEnabled) return ControlErrors.HdrFeatureOn(card.GameName, "RTX HDR");
        if (card.IsAutoHdrEnabled) return ControlErrors.HdrFeatureOn(card.GameName, "Auto HDR");
        if (RenoDxModState(card) != "available") return ControlErrors.NoMod(card.GameName);
        if (card.IsLumaInstalled && !context.LumaWarningDismissed) return ControlErrors.LumaInstalled(card.GameName);
        return null;
    }

    /// <summary>An install request for a component that's installed and current runs nothing (a reinstall would only
    /// redo the same files, and a cancelled warning would look like success).</summary>
    public static bool NothingToInstall(GameCardViewModel card, string id, Func<GameCardViewModel, string, bool> isInstalled)
        => isInstalled(card, id) && ComponentState(card, id).Status != GameStatus.UpdateAvailable;

    /// <summary>What decides whether an install changed anything: status plus version and file.</summary>
    public static (GameStatus Status, string? Version, string? File) Snapshot(GameCardViewModel card, string id) => ComponentState(card, id);

    public static bool FolderExists(string? path) => !string.IsNullOrEmpty(path) && Directory.Exists(path);

    /// <summary>The message the component's row shows after an action (why it failed, when it did).</summary>
    public static string? ActionMessage(GameCardViewModel card, string id)
    {
        var message = id switch
        {
            BackupComponents.ReShade => card.RsActionMessage,
            BackupComponents.RenoDx => card.ActionMessage,
            BackupComponents.Luma => card.LumaActionMessage,
            BackupComponents.ReLimiter => card.UlActionMessage,
            BackupComponents.DisplayCommander => card.DcActionMessage,
            BackupComponents.OptiScaler => card.OsActionMessage,
            BackupComponents.ReFramework => card.RefActionMessage,
            BackupComponents.Dxvk => card.DxvkActionMessage,
            BackupComponents.DofFix => card.DofFixActionMessage,
            _ => card.ActionMessage,
        };
        return string.IsNullOrWhiteSpace(message) ? null : message.Trim();
    }

    // ── Results ──────────────────────────────────────────────────────────────

    /// <summary>game-times: minutes, null where IGDB has no figure.</summary>
    public static JsonObject TimeToBeatJson(string game, string store, TimeToBeat? times, int playedMinutes) => new()
    {
        ["game"] = game,
        ["store"] = store,
        ["found"] = times != null,
        ["mainMinutes"] = times?.Main is > 0 and var main ? main : null,
        ["extrasMinutes"] = times?.Extras is > 0 and var extras ? extras : null,
        ["completeMinutes"] = times?.Complete is > 0 and var complete ? complete : null,
        ["players"] = times?.Players,
        ["source"] = times == null ? null : times.Url ?? "IGDB",
        ["playedMinutes"] = playedMinutes,
    };

    /// <param name="busyWith">The change request running now ("install reshade Cloudpunk"), if any.</param>
    public static JsonObject PingResult(bool loading, int games, string? busyWith)
    {
        var ping = new JsonObject
        {
            ["app"] = "RHI",
            ["version"] = typeof(ControlCommands).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion,
            ["pid"] = Environment.ProcessId,
            ["loading"] = loading,
            ["games"] = games,
        };
        if (busyWith != null) ping["busyWith"] = busyWith;
        return ping;
    }

    /// <param name="extrasInstalled">The extras installed per card (read off the UI thread); none when absent.</param>
    public static JsonObject ListResult(IEnumerable<GameCardViewModel> cards, Func<GameCardViewModel, string, bool> isInstalled,
                                        IReadOnlyDictionary<GameCardViewModel, IReadOnlyList<string>>? extrasInstalled = null)
    {
        var games = new JsonArray();
        foreach (var card in cards.OrderBy(c => c.GameName, StringComparer.OrdinalIgnoreCase))
        {
            var extras = extrasInstalled != null && extrasInstalled.TryGetValue(card, out var e) ? e : Array.Empty<string>();
            var installed = StatusComponents.Where(id => isInstalled(card, id)).Concat(extras).Select(ControlTargets.NameOf);
            bool anyUpdate = card.Status == GameStatus.UpdateAvailable
                || card.RsStatus == GameStatus.UpdateAvailable
                || card.LumaStatus == GameStatus.UpdateAvailable
                || card.UlStatus == GameStatus.UpdateAvailable
                || card.DcStatus == GameStatus.UpdateAvailable
                || card.OsStatus == GameStatus.UpdateAvailable
                || card.DxvkStatus == GameStatus.UpdateAvailable;
            var obj = new JsonObject
            {
                ["name"] = card.GameName,
                ["store"] = card.Source,
                ["installPath"] = card.InstallPath,
                ["graphicsApi"] = card.GraphicsApi.ToString(),
                ["engine"] = NullIfBlank(card.EngineHint),
                ["hidden"] = card.IsHidden,
                ["pinned"] = card.IsFavourite,
                ["updateAvailable"] = anyUpdate,
                ["installed"] = new JsonArray(installed.Select(x => (JsonNode)x).ToArray()),
            };
            if (card.HasDlss || card.HasDlssd || card.HasDlssg || card.HasDlssnr)
            {
                obj["dlss"] = new JsonObject
                {
                    ["sr"] = card.HasDlss ? (card.DlssInstalledVersion ?? "present") : null,
                    ["rr"] = card.HasDlssd ? (card.DlssdInstalledVersion ?? "present") : null,
                    ["fg"] = card.HasDlssg ? (card.DlssgInstalledVersion ?? "present") : null,
                    ["nr"] = card.HasDlssnr ? (card.DlssnrInstalledVersion ?? "present") : null,
                };
            }
            games.Add(obj);
        }
        return new JsonObject { ["games"] = games };
    }

    /// <summary>One extra in a reply: installed (read off the UI thread) and why it can't be installed, if it can't.</summary>
    public record ExtraState(string Id, bool Installed, string? Blocked, string? Version = null);

    public static JsonObject ExtraResult(ExtraState extra, bool? changed = null, bool reinstalled = false)
    {
        var result = new JsonObject { ["id"] = ControlTargets.NameOf(extra.Id) };
        if (changed != null) result["changed"] = changed;
        if (reinstalled) result["reinstalled"] = true;
        result["installed"] = extra.Installed;
        if (extra.Installed && extra.Version != null) result["version"] = extra.Version;
        if (extra.Blocked != null && !extra.Installed) result["blocked"] = extra.Blocked;
        return result;
    }

    public static JsonObject StatusResult(GameCardViewModel card, bool folderFound, Func<GameCardViewModel, string, bool> isInstalled,
                                          IReadOnlyList<ExtraState>? extras = null, NrState? neuralRendering = null,
                                          IReadOnlyList<ExtraState>? experimental = null, IReadOnlyList<string>? antiCheat = null)
    {
        var antiCheats = new List<string>();
        if (card.IsVacProtected) antiCheats.Add("Valve Anti-Cheat (VAC)");
        antiCheats.AddRange(antiCheat ?? []);
        var components = StatusComponents.Select(id => (JsonNode)ComponentResult(card, id, isInstalled));
        var extraNodes = (extras ?? Array.Empty<ExtraState>()).Select(x => (JsonNode)ExtraResult(x));
        return new JsonObject
        {
            ["name"] = card.GameName,
            ["store"] = card.Source,
            ["installPath"] = card.InstallPath,
            ["folderFound"] = folderFound,
            ["bitness"] = card.Is32Bit ? 32 : 64,
            ["graphicsApi"] = card.GraphicsApi.ToString(),
            ["engine"] = NullIfBlank(card.EngineHint),
            ["running"] = card.IsRunning,
            ["antiCheat"] = new JsonArray(antiCheats.Select(a => (JsonNode)a).ToArray()),
            ["antiCheatListed"] = card.IsDxvkBlacklisted,
            ["safeMode"] = SafeModeService.Default.IsActive(card.InstallPath),
            ["hidden"] = card.IsHidden,
            ["renodxMod"] = RenoDxModState(card),
            ["components"] = new JsonArray(components.ToArray()),
            ["extras"] = new JsonArray(extraNodes.ToArray()),
            ["experimental"] = new JsonArray((experimental ?? Array.Empty<ExtraState>()).Select(x => (JsonNode)ExtraResult(x)).ToArray()),
            ["neuralRendering"] = neuralRendering == null ? null : NrResult(neuralRendering),
        };
    }

    // ── Neural Rendering ──────────────────────────────────────────────────────

    /// <summary>A Neural Rendering method in a game: RHI's key and why it can't be used there, if it can't.</summary>
    public record NrMethodState(string Key, string? Blocked);

    /// <param name="Installed">The method in the game folder (RHI's key), or null.</param>
    /// <param name="Version">The installed method's add-on version when RHI can read it (GITC Uplift), else null.</param>
    /// <param name="NrDllVersion">nvngx_dlssnr.dll's version from the card's DLSS detection, or null.</param>
    /// <param name="Selected">The method the section shows for the game (saved choice, else installed, else auto).</param>
    /// <param name="SlidersInstalled">Whether the Neural Sliders add-on is in the game.</param>
    /// <param name="SlidersBlocked">Why Neural Sliders can't be installed there, or null.</param>
    public record NrState(string? Installed, string? Version, string? NrDllVersion, string Selected, string Auto,
                          IReadOnlyList<NrMethodState> Methods, bool SlidersInstalled = false, string? SlidersBlocked = null, JsonObject? GraphicsDependency = null);

    /// <summary>Why the Neural Sliders add-on can't go into a game: it's 64-bit only and needs a Neural Rendering method.</summary>
    public static string? SlidersBlocked(bool is32Bit, bool methodInstalled)
        => is32Bit ? "Neural Sliders is 64-bit only and this is a 32-bit game."
         : methodInstalled ? null : "Neural Sliders needs a Neural Rendering method in the game; install neural-rendering first.";

    public static JsonObject SlidersResult(NrState nr, bool? changed = null)
    {
        var result = new JsonObject { ["id"] = ControlTargets.NameOf(ControlTargets.NeuralSlidersId) };
        if (changed != null) result["changed"] = changed;
        result["installed"] = nr.SlidersInstalled;
        if (!nr.SlidersInstalled && nr.SlidersBlocked != null) result["blocked"] = nr.SlidersBlocked;
        return result;
    }

    /// <summary>The reply name of a method: its label in kebab case ("GITC Uplift" → "gitc-uplift").</summary>
    public static string NrMethodName(string key) => ControlTargets.Kebab(DetailPanelBuilder.NrMethodLabel(key));

    /// <summary>The method a request names, by label or RHI's key in any spelling ("gitc-uplift", "Uplift"), among
    /// <paramref name="offered"/>; null when none matches.</summary>
    public static string? FindNrMethod(string? name, IEnumerable<string> offered)
    {
        var wanted = ControlTargets.Normalize(name ?? "");
        if (wanted.Length == 0) return null;
        return offered.FirstOrDefault(k => ControlTargets.Normalize(k) == wanted
                                           || ControlTargets.Normalize(DetailPanelBuilder.NrMethodLabel(k)) == wanted);
    }

    internal static bool NrInstallIsNoop(NrState before, string method, string addon, string nr, string converter, bool nexusComplete)
    {
        if (before.Installed != method || addon.Length != 0 || nr.Length != 0 || converter.Length != 0) return false;
        if (method != DetailPanelBuilder.NrMethodNrNexus) return true;
        return nexusComplete && (before.GraphicsDependency == null
            || before.GraphicsDependency["verified"]?.GetValue<bool>() == true);
    }

    public static JsonObject NrResult(NrState nr, bool? changed = null, string? removedMethod = null)
    {
        var result = new JsonObject { ["id"] = ControlTargets.NameOf(ControlTargets.NeuralRenderingId) };
        if (changed != null) result["changed"] = changed;
        result["installed"] = nr.Installed != null;
        result["method"] = nr.Installed == null ? null : NrMethodName(nr.Installed);
        result["methodLabel"] = nr.Installed == null ? null : DetailPanelBuilder.NrMethodLabel(nr.Installed);
        result["version"] = NullIfBlank(nr.Version);
        result["nrDllVersion"] = NullIfBlank(nr.NrDllVersion);
        if (removedMethod != null) result["replaced"] = NrMethodName(removedMethod);
        result["selectedMethod"] = NrMethodName(nr.Selected);
        result["autoMethod"] = NrMethodName(nr.Auto);
        result["methods"] = new JsonArray(nr.Methods.Select(m => (JsonNode)new JsonObject
        {
            ["name"] = NrMethodName(m.Key),
            ["label"] = DetailPanelBuilder.NrMethodLabel(m.Key),
            ["available"] = m.Blocked == null,
            ["blocked"] = m.Blocked,
        }).ToArray());
        result["sliders"] = SlidersResult(nr);
        if (nr.GraphicsDependency != null) result["graphicsDependency"] = nr.GraphicsDependency;
        return result;
    }

    /// <param name="changed">For install / uninstall replies: whether the request changed anything. Null in status.</param>
    /// <param name="note">Optional human-readable note (e.g. why ReLimiter fell back to v3 instead of v4).</param>
    public static JsonObject ComponentResult(GameCardViewModel card, string id, Func<GameCardViewModel, string, bool> isInstalled,
                                             bool? changed = null, string? note = null)
    {
        var (status, version, file) = ComponentState(card, id);
        var result = new JsonObject { ["id"] = ControlTargets.NameOf(id) };
        if (ControlTargets.ByAppId(id) == null) result["changeable"] = false;
        if (changed != null) result["changed"] = changed;
        result["installed"] = isInstalled(card, id);
        result["updateAvailable"] = status == GameStatus.UpdateAvailable;
        result["version"] = NullIfBlank(version);
        result["file"] = NullIfBlank(file);
        if (!string.IsNullOrWhiteSpace(note)) result["note"] = note;
        return result;
    }

    private static (GameStatus Status, string? Version, string? File) ComponentState(GameCardViewModel card, string id) => id switch
    {
        BackupComponents.ReShade => (card.RsStatus, card.RsInstalledVersion, card.RsInstalledFile),
        BackupComponents.RenoDx => (card.Status, card.RdxInstalledVersion, card.InstalledAddonFileName),
        BackupComponents.Luma => (card.LumaStatus, null, null),
        BackupComponents.ReFramework => (card.RefStatus, card.RefInstalledVersion, null),
        BackupComponents.ReLimiter => (card.UlStatus, card.UlInstalledVersion, card.UlInstalledFile),
        BackupComponents.DisplayCommander => (card.DcStatus, card.DcInstalledVersion, card.DcInstalledFile),
        BackupComponents.OptiScaler => (card.OsStatus, card.OsInstalledVersion, card.OsInstalledFile),
        BackupComponents.Dxvk => (card.DxvkStatus, card.DxvkInstalledVersion, null),
        BackupComponents.DofFix => (card.DofFixStatus, card.DofFixInstalledVersion, null),
        _ => (GameStatus.NotInstalled, null, null),
    };

    // Same test as the install path: InstallForRestoreAsync skips a card without a Mod, InstallModAsync one without a
    // snapshot unless it's an emulator bundle
    private static string RenoDxModState(GameCardViewModel card)
    {
        if (card.Mod != null && (card.Mod.SnapshotUrl != null || card.IsEmulator) && !card.IsExternalOnly) return "available";
        return card.IsExternalOnly ? "external" : "none";
    }

    /// <summary>The components status reports: the changeable ones, then those it only reports (DXVK is under extras).</summary>
    public static IEnumerable<string> StatusComponents
        => ControlTargets.All.Where(t => t.Kind == ControlTargets.Kind.Component).Select(t => t.AppId)
                             .Concat(ControlTargets.ReadOnlyComponents);

    /// <summary>Everything requests can name: reply name, label, kind and the spellings that match.</summary>
    public static JsonObject DescribeResult()
    {
        var targets = ControlTargets.All.Select(t => (JsonNode)new JsonObject
        {
            ["name"] = t.Name,
            ["label"] = t.Label,
            ["kind"] = t.Kind switch
            {
                ControlTargets.Kind.Component => "component",
                ControlTargets.Kind.NeuralRendering => "neural-rendering",
                ControlTargets.Kind.NeuralSliders => "neural-sliders",
                ControlTargets.Kind.Experimental => "experimental",
                _ => "extra",
            },
            ["aliases"] = new JsonArray(t.Aliases.Select(a => (JsonNode)a).ToArray()),
        });
        var nrMethods = DetailPanelBuilder.TuneNrMethods.Select(k => (JsonNode)new JsonObject
        {
            ["name"] = NrMethodName(k),
            ["label"] = DetailPanelBuilder.NrMethodLabel(k),
            ["aliases"] = new JsonArray(new[] { ControlTargets.Normalize(DetailPanelBuilder.NrMethodLabel(k)), ControlTargets.Normalize(k) }
                                            .Distinct().Select(a => (JsonNode)a).ToArray()),
        });
        return new JsonObject
        {
            ["targets"] = new JsonArray(targets.ToArray()),
            ["statusOnly"] = new JsonArray(ControlTargets.ReadOnlyComponents.Select(id => (JsonNode)ControlTargets.NameOf(id)).ToArray()),
            ["neuralRenderingMethods"] = new JsonArray(nrMethods.ToArray()),
            ["gameGraphics"] = "game-graphics actions: status (default), preview, install, uninstall, recover-uninstall, pipeline. Routes: dgvoodoo11, dgvoodoo12, d3d8to9, dxvk (DX8 pair). Preview, install and pipeline require api and exe (filename only). Pipeline takes auto or reduce-stutter for DX8 on DXVK Stable 3.2.1.",
            ["neuralRenderingOptions"] = "install neural-rendering takes options method (default: the game's selected method), addon-version, nr-dll-version (default: latest) and graphics-route (optional Bridge converter route)",
            ["matching"] = "case, spaces, dashes, underscores and slashes are ignored",
        };
    }

    /// <summary>
    /// Resolves a user/CLI preset string (e.g. "K", "Preset K", "Default", "Latest", "0x0B", "11")
    /// against an NVAPI preset table. Returns null if not recognized.
    /// </summary>
    public static (string Name, uint Value)? ResolvePreset((string Name, uint Value)[] table, string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var trimmed = raw.Trim();
        // Exact match on preset name (e.g. "Default", "Preset K", "NVIDIA Recommended")
        foreach (var entry in table)
            if (entry.Name.Equals(trimmed, StringComparison.OrdinalIgnoreCase))
                return entry;
        // Short letter match: "K" → "Preset K", "E" → "Preset E", "Latest" → "NVIDIA Recommended" / "Latest"
        var withPrefix = "Preset " + trimmed;
        foreach (var entry in table)
            if (entry.Name.Equals(withPrefix, StringComparison.OrdinalIgnoreCase)
                || entry.Name.StartsWith(withPrefix + " ", StringComparison.OrdinalIgnoreCase))
                return entry;
        if (trimmed.Equals("latest", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("recommended", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var entry in table)
                if (entry.Name.Contains("Recommended", StringComparison.OrdinalIgnoreCase)
                    || entry.Name.Contains("Latest", StringComparison.OrdinalIgnoreCase))
                    return entry;
        }
        // Numeric hex (0x...) or decimal value
        if (trimmed.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            && uint.TryParse(trimmed[2..], System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out var hexVal))
            return (FormatPresetName(table, hexVal), hexVal);
        if (uint.TryParse(trimmed, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var decVal))
            return (FormatPresetName(table, decVal), decVal);
        return null;
    }

    public static string FormatPresetName((string Name, uint Value)[] table, uint value)
    {
        foreach (var entry in table)
            if (entry.Value == value) return entry.Name;
        return value == 0 ? "Default" : $"0x{value:X}";
    }

    /// <summary>ReShade's startup banner: "shown" / "on" or "hidden" / "off".</summary>
    public static bool TryParseStartupBanner(string? raw, out bool hidden)
    {
        var value = raw?.Trim().ToLowerInvariant();
        hidden = value is "hidden" or "off";
        return hidden || value is "shown" or "on";
    }

    /// <summary>Parses on / off (or true / false).</summary>
    public static bool TryParseOnOff(string? raw, out bool on)
    {
        var value = raw?.Trim().ToLowerInvariant();
        on = value is "on" or "true";
        return on || value is "off" or "false";
    }

    /// <summary>
    /// Parses a Background FPS limit value: "off" / "0" = Off, 5-1000 = a cap (the cog's custom range),
    /// and, when <paramref name="allowGlobal"/>, "global" = follow the global limit (<paramref name="value"/> = null).
    /// </summary>
    public static bool TryParseBackgroundFps(string? raw, bool allowGlobal, out uint? value)
    {
        value = null;
        var t = raw?.Trim() ?? "";
        if (allowGlobal && t.Equals("global", StringComparison.OrdinalIgnoreCase)) return true;
        if (t.Equals("off", StringComparison.OrdinalIgnoreCase) || t == "0") { value = 0; return true; }
        if (uint.TryParse(t, out var f) && f is >= 5 and <= 1000) { value = f; return true; }
        return false;
    }

    private static string? NullIfBlank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;
}

/// <summary>Every error a control request can get, so the code that refuses reads as one line.</summary>
public static class ControlErrors
{
    private static ControlReply Fail(string code, string message, string? hint = null, string? reason = null)
        => ControlReply.Fail(code, message, hint, reason);

    public static ControlReply NeedsConfirmation(string reason, string message, string? hint = null)
        => Fail(ControlErrorCodes.NeedsConfirmation, message,
                hint ?? "Pass force: true (or --force) to proceed without prompting.", reason);

    public static ControlReply Closing() => Fail(ControlErrorCodes.Internal, "RHI is closing.");

    public static ControlReply Unexpected(Exception ex) => Fail(ControlErrorCodes.Internal, ex.Message, "RHI's log has the details.");

    public static ControlReply UnknownCommand(string command)
        => Fail(ControlErrorCodes.Usage, $"Unknown command '{command}'.",
                "Commands: ping, describe, list, status, install, uninstall, launch, check-updates, update, dlss-status, dlss-quick-apply, dlss-restore, dlss-preset, shaders-list, shaders-deploy, display-mode-list, display-mode-set, report, driver-status, driver-check, game-hide, game-unhide, game-pin, game-unpin, game-mods-back, game-launch-args, game-remove, game-uninstall, game-set-folder, game-reset-folder, game-overrides, game-graphics, game-size, game-times, game-notes, game-info, refresh, recommended-list, recommended-install, recommended-update, recommended-uninstall, custom-dll-list, custom-dll-install, custom-dll-uninstall, reshade-settings, reshade-write-all, optiscaler-settings, addons, component-config, tune-list, tune-options, tune-preset, tune, untune, display-mode-edit, display-mode-custom, display-mode-options, display-layout, monitors, anti-deadzone, gyro4all, shaders-remove, app-update, cache-clear, zerohook, ultraplus-manager, starlit-observatory, capture.");

    public static ControlReply Loading()
        => Fail(ControlErrorCodes.Loading, "RHI is still building its game list.", "Retry in a few seconds.");

    public static ControlReply NeedsGame(string command) => Fail(ControlErrorCodes.Usage, $"'{command}' needs a game name.");

    public static ControlReply NotFound(string game, string? store, IReadOnlyList<string> suggestions)
    {
        var where = string.IsNullOrWhiteSpace(store) ? "" : $" in {store}";
        var hint = suggestions.Count > 0 ? "Close names: " + string.Join(", ", suggestions) : "Run 'list' for every name.";
        return Fail(ControlErrorCodes.NotFound, $"No game called '{game}'{where}.", hint);
    }

    public static ControlReply Ambiguous(string game, IEnumerable<string> stores)
        => Fail(ControlErrorCodes.Ambiguous, $"'{game}' is in several stores.", "Pass the store: " + string.Join(", ", stores));

    public static ControlReply BadComponent(string command, string? component)
    {
        var message = string.IsNullOrWhiteSpace(component) ? $"'{command}' needs a component." : $"Unknown component '{component}'.";
        return Fail(ControlErrorCodes.Usage, message,
                    "Names: " + string.Join(", ", ControlTargets.All.Select(t => t.Name)) + ". RHI.Cli describe lists them with their spellings.");
    }

    public static ControlReply NrBadMethod(string? method)
        => Fail(ControlErrorCodes.Usage, $"Unknown Neural Rendering method '{method}'.",
                "Methods: " + string.Join(", ", DetailPanelBuilder.TuneNrMethods.Select(ControlCommands.NrMethodName)) + ".");

    public static ControlReply NrNotForBulk(string command)
        => Fail(ControlErrorCodes.Usage, $"'{command}' can't change Neural Rendering or Neural Sliders.",
                "Install or uninstall neural-rendering and neural-sliders one game at a time.");

    public static ControlReply ExperimentalNotForBulk(string command)
        => Fail(ControlErrorCodes.Usage, $"'{command}' can't change Experimental items.", "Install or uninstall them one game at a time.");

    public static ControlReply NotForGame(string id, string reason)
        => Fail(ControlErrorCodes.Refused, $"{ControlTargets.NameOf(id)} can't be installed here: {reason}");

    public static ControlReply Usage(string message, string? hint = null) => Fail(ControlErrorCodes.Usage, message, hint);

    public static ControlReply Refused(string message, string? hint = null) => Fail(ControlErrorCodes.Refused, message, hint);

    public static ControlReply Failed(string message, string? hint = null) => Fail(ControlErrorCodes.Failed, message, hint);

    public static ControlReply SafeMode(IEnumerable<string> games)
        => Fail(ControlErrorCodes.Refused, $"{string.Join(", ", games)} is in safe mode, with its mods set aside.",
                "They come back when the game closes, or with: game mods-back <game>.");

    public static ControlReply GameRunning(string game) => Fail(ControlErrorCodes.Refused, $"{game} is running.", "Close it and try again.");

    public static ControlReply ExtraBlocked(string id, string reason)
        => Fail(ControlErrorCodes.Refused, $"{ControlTargets.NameOf(id)} can't be installed here: {reason}");

    public static ControlReply ExtraFailed(string id, string message)
        => Fail(ControlErrorCodes.Failed, message, message == DetailPanelBuilder.TuneCancelled
                ? $"A dialog for {ControlTargets.NameOf(id)} was cancelled in RHI's window."
                : id is ControlTargets.NeuralRenderingId or ControlTargets.NeuralSlidersId ? "The game's Neural Rendering section in RHI shows why."
                : id == ControlTargets.Reflex2WarpId ? "The game's Experimental section in RHI shows why."
                : "The game's Extras section in RHI shows why.");

    public static ControlReply LumaOnRenoDx(string game)
        => Fail(ControlErrorCodes.Refused, $"{game} has RenoDX installed; RHI warns before adding Luma on top of it.",
                "Install Luma from RHI's window to see that warning, or tick its \"Don't show again\".");

    public static ControlReply Busy(string? busyWith)
        => Fail(ControlErrorCodes.Busy, $"Another request is changing a game{(busyWith == null ? "" : $" ({busyWith})")}.",
                "Nothing was done; retry when it finishes. A long wait usually means a dialog is open in RHI's window.");

    public static ControlReply GameBusy(string game)
        => Fail(ControlErrorCodes.Busy, $"{game} is already being changed in RHI.", "Retry when it finishes.");

    public static ControlReply FolderMissing(string game, string path)
        => Fail(ControlErrorCodes.Refused, $"{game}'s folder wasn't found ('{path}').",
                "The game may have moved or updated: Refresh in RHI, or pick its folder there.");

    public static ControlReply ReShadeFromLuma(string game)
        => Fail(ControlErrorCodes.Refused, $"{game}'s ReShade came with its Luma mod.", "Remove Luma in RHI to remove its ReShade.");

    public static ControlReply LumaInstalled(string game)
        => Fail(ControlErrorCodes.Refused, $"{game} has Luma installed; RHI warns before adding RenoDX on top of it.",
                "Install RenoDX from RHI's window to see that warning, or tick its \"Don't show again\".");

    public static ControlReply NotUpdated(string id, string? rowMessage)
        => Fail(ControlErrorCodes.Failed, rowMessage ?? $"{BackupComponents.Label(id)} wasn't updated.",
                "A dialog may have been cancelled, or RHI skipped it; the game's page in RHI shows why.");

    public static ControlReply ExternalMod(string game, string? url)
        => Fail(ControlErrorCodes.Refused, $"{game}'s mod is an external download RHI can't install.", string.IsNullOrEmpty(url) ? null : url);

    public static ControlReply HdrFeatureOn(string game, string feature)
        => Fail(ControlErrorCodes.Refused, $"{feature} is on for {game}.", "Turn it off in RHI before installing RenoDX.");

    public static ControlReply NoMod(string game) => Fail(ControlErrorCodes.Refused, $"There's no RenoDX mod RHI can download for {game}.");

    public static ControlReply NotInstalled(string id, string? rowMessage)
        => Fail(ControlErrorCodes.Failed, rowMessage ?? $"{BackupComponents.Label(id)} wasn't installed.",
                "A dialog may have been cancelled, or RHI refused; the game's page in RHI shows why.");

    public static ControlReply StillInstalled(string id, string? rowMessage)
        => Fail(ControlErrorCodes.Failed, rowMessage ?? $"{BackupComponents.Label(id)} is still installed.",
                "The game may be running; the game's page in RHI shows why.");
}
