// MainViewModel.Crcgi.cs -- CRCGI (screen-space global illumination for ReShade): what blocks it in a game, which build
// a game gets (v3: Compute = the Compute Offload add-on, Pixel = a plain effect; Auto picks compute for 64-bit DirectX 11 /
// 12 / Vulkan / DXVK games), install / remove / build switch from the Experimental row and its ⚙, and keeping RHI installs
// up to date at launch and with the 4-hour refresh (nothing is downloaded unless a game uses it). Same shape as URTI
// (MainViewModel.Urti.cs).

using Microsoft.Extensions.DependencyInjection;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.ViewModels;

public partial class MainViewModel
{
    /// <summary>Why CRCGI can't go into this game (a short button label and the full reason), or null when it can.</summary>
    public (string Short, string Long)? CrcgiBlock(GameCardViewModel card)
    {
        if (string.IsNullOrEmpty(card.InstallPath)) return (L("No install folder"), L("This game has no install folder."));
        if (card.IsDxvkBlacklisted) return (L("Anti-cheat game"), L("This game is on RHI's anti-cheat list. CRCGI's add-on hooks the game's rendering: never use it online."));
        if (CrcgiIsNativeDx9(card))
            return (L("Needs DirectX 10 or newer"), L("CRCGI needs DirectX 10 or newer, Vulkan or OpenGL. DirectX 9 games work through DXVK (install DXVK from Extras first)."));
        if (!card.IsRsInstalled) return (L("Install ReShade first"), L("Install ReShade first: CRCGI is a ReShade effect."));
        if (CrcgiReShadeTooOld(card))
            return (L("Update ReShade first"), L("CRCGI needs ReShade 6.9 or newer and this game has {0}: with an older one the game can crash. Update ReShade first.", card.RsInstalledVersion ?? ""));
        return null;
    }

    /// <summary>CRCGI v4 needs ReShade 6.9 (its release notes: the game crashes or the add-on doesn't load otherwise). An unknown version is let through.</summary>
    private static bool CrcgiReShadeTooOld(GameCardViewModel card) => ReShadeOlderThan(card, new Version(6, 9));

    /// <summary>The game's ReShade version is known and older than <paramref name="needed"/>.</summary>
    internal static bool ReShadeOlderThan(GameCardViewModel card, Version needed) =>
        Version.TryParse(new string((card.RsInstalledVersion ?? "").TakeWhile(c => char.IsDigit(c) || c == '.').ToArray()), out var v) && v < needed;

    /// <summary>A DirectX 9 game not running through DXVK (as far as RHI knows: its Graphics API override, else the detected APIs).</summary>
    private bool CrcgiIsNativeDx9(GameCardViewModel card)
    {
        if (card.IsDxvkInstalled) return false;
        if (GetApiOverride(card.GameName, card.Source ?? "") is { Count: > 0 } apis)
            return apis.All(a => a.Equals(nameof(GraphicsApiType.DirectX9), StringComparison.OrdinalIgnoreCase)
                              || a.Equals(nameof(GraphicsApiType.DirectX8), StringComparison.OrdinalIgnoreCase));
        if (card.GraphicsApi is not (GraphicsApiType.DirectX9 or GraphicsApiType.DirectX8)) return false;
        return !card.DetectedApis.Any(a => a is GraphicsApiType.DirectX10 or GraphicsApiType.DirectX11 or GraphicsApiType.DirectX12
                                         or GraphicsApiType.Vulkan or GraphicsApiType.OpenGL);
    }

    /// <summary>The game renders through an API the compute add-on runs on: DirectX 11 / 12 or Vulkan, or anything through DXVK.</summary>
    private bool CrcgiComputeApi(GameCardViewModel card)
    {
        static bool Compute(GraphicsApiType a) => a is GraphicsApiType.DirectX11 or GraphicsApiType.DirectX12 or GraphicsApiType.Vulkan;
        if (card.IsDxvkInstalled) return true;
        if (GetApiOverride(card.GameName, card.Source ?? "") is { Count: > 0 } apis)
            return apis.Any(a => Enum.TryParse<GraphicsApiType>(a, true, out var t) && Compute(t));
        if (card.GraphicsApi != GraphicsApiType.Unknown) return Compute(card.GraphicsApi);
        return card.DetectedApis.Any(Compute);
    }

    /// <summary>
    /// The build this game gets for a choice ("Auto" / "Compute" / "Pixel") with what's staged, and why when it isn't
    /// the one asked for (null otherwise). Compute needs the add-on for the game's bitness (v3 shipped 64-bit only, v4 both) and
    /// ReShade with add-ons; Auto also needs a compute-capable API.
    /// </summary>
    public (string Build, string? Note) ResolveCrcgiBuild(GameCardViewModel card, string choice)
    {
        if (choice == CrcgiService.BuildPixel) return (CrcgiService.BuildPixel, null);
        string? why = CrcgiService.StagedComputeAddon(card.Is32Bit) == null
                ? (CrcgiService.IsStagingReady && card.Is32Bit ? L("This CRCGI release has no 32-bit compute add-on, so this game uses the pixel shader build.")
                   : L("The compute build isn't downloaded, so this game uses the pixel shader build."))
            : card.UseNormalReShade ? L("The compute build needs ReShade with add-on support (this game uses the No Addons channel), so it uses the pixel shader build.")
            : choice == CrcgiService.ChoiceAuto && !CrcgiComputeApi(card) ? L("The compute build runs on DirectX 11, 12 and Vulkan (and through DXVK), so this game uses the pixel shader build.")
            : null;
        return why == null ? (CrcgiService.BuildCompute, null) : (CrcgiService.BuildPixel, why);
    }

    /// <summary>Downloads (or updates) CRCGI and installs it into the game, then its shaders through the shader sync. Returns an error, or null.</summary>
    public async Task<string?> InstallCrcgiAsync(GameCardViewModel card)
    {
        if (CrcgiBlock(card) is { } block) return block.Long;
        var installPath = card.InstallPath!;
        var svc = App.Services.GetRequiredService<CrcgiService>();
        try
        {
            var error = await Task.Run(async () =>
            {
                if (!await svc.EnsureStagingAsync().ConfigureAwait(false))
                    return svc.LastError ?? L("Couldn't download CRCGI. Try again later.");
                var choice = CrcgiService.IsRhiInstalled(installPath) ? CrcgiService.InstalledChoice(installPath) : CrcgiService.ChoiceAuto;
                var oldTechnique = CrcgiService.MarkerValue(installPath, "technique");
                var build = ResolveCrcgiBuild(card, choice).Build;
                svc.Apply(installPath, card.Is32Bit, build, choice, !card.UseNormalReShade);
                // The effect reads the game's depth through Generic Depth (RHI's reshade.ini disables it by default)
                AuxInstallService.WriteShippedAddonsSetting(installPath, enabled: true, [AuxInstallService.GenericDepth]);
                // Tick the effect in the game's preset (the game is closed), so it works straight away
                var uplift = App.Services.GetRequiredService<UpliftService>();
                var token = CrcgiService.StagedTechniqueToken(build);
                if (oldTechnique != null && oldTechnique != token) uplift.DisableTechnique(installPath, oldTechnique);
                if (token != null) uplift.EnableTechnique(installPath, token);
                return null;
            });
            if (error != null) return error;
            await DeployShadersForCardAsync(card.GameName);
            _crashReporter.Log($"[MainViewModel.InstallCrcgi] CRCGI {CrcgiService.StagedVersion} ({CrcgiService.InstalledBuild(installPath)}) installed for '{card.GameName}'");
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _crashReporter.Log($"[MainViewModel.InstallCrcgi] '{card.GameName}' — {ex.Message}");
            return ex is UnauthorizedAccessException
                ? L("Couldn't write into the game folder (access denied). Close the game, or try Admin Mode.")
                : L("Couldn't install CRCGI: {0}", ex.Message);
        }
    }

    /// <summary>Changes the build choice of an RHI install ("Auto" / "Compute" / "Pixel") and swaps the files. Returns an error, or null.</summary>
    public async Task<string?> SetCrcgiBuildAsync(GameCardViewModel card, string choice)
    {
        if (string.IsNullOrEmpty(card.InstallPath) || !CrcgiService.IsRhiInstalled(card.InstallPath)) return L("Install CRCGI first.");
        if (card.IsRunning) return L("Close the game first: its files are in use.");
        var installPath = card.InstallPath;
        var svc = App.Services.GetRequiredService<CrcgiService>();
        try
        {
            var error = await Task.Run(async () =>
            {
                if (!await svc.EnsureStagingAsync().ConfigureAwait(false))
                    return svc.LastError ?? L("Couldn't download CRCGI. Try again later.");
                var build = ResolveCrcgiBuild(card, choice).Build;
                var (oldVersion, oldEffect, oldTechnique) = (CrcgiService.InstalledVersion(installPath),
                    CrcgiService.MarkerValue(installPath, "effect"), CrcgiService.MarkerValue(installPath, "technique"));
                svc.Apply(installPath, card.Is32Bit, build, choice, !card.UseNormalReShade);
                // From v4 each build has its own effect file: the switch and the settings move to it
                var effect = CrcgiService.StagedEffectFor(build);
                if (effect != null && oldEffect != null && effect != oldEffect)
                {
                    if (oldVersion == CrcgiService.StagedVersion
                        && CrcgiPreset.GetSection(CrcgiService.ReadPreset(installPath), oldEffect) is { } values)
                        svc.EditPreset(installPath, t => CrcgiPreset.ReplaceSection(t, effect, values), $"[{oldEffect}] → [{effect}]");
                    SwapCrcgiTechnique(installPath, oldTechnique, CrcgiService.StagedTechniqueToken(build));
                }
                return null;
            });
            if (error != null) return error;
            await DeployShadersForCardAsync(card.GameName);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _crashReporter.Log($"[MainViewModel.SetCrcgiBuild] '{card.GameName}' {choice} — {ex.Message}");
            return ex is UnauthorizedAccessException
                ? L("Couldn't write into the game folder (access denied). Close the game, or try Admin Mode.")
                : L("Couldn't change CRCGI's build: {0}", ex.Message);
        }
    }

    /// <summary>Ticks the new technique in the game's preset in place of the old one, when it changed.</summary>
    private static void SwapCrcgiTechnique(string installPath, string? oldTechnique, string? token)
    {
        if (oldTechnique == null || token == null || oldTechnique == token) return;
        var uplift = App.Services.GetRequiredService<UpliftService>();
        uplift.DisableTechnique(installPath, oldTechnique);
        uplift.EnableTechnique(installPath, token);
    }

    /// <summary>Removes CRCGI from the game, then syncs its shaders so the effect leaves too.</summary>
    public async Task UninstallCrcgiAsync(GameCardViewModel card)
    {
        if (string.IsNullOrEmpty(card.InstallPath)) return;
        var installPath = card.InstallPath;
        var svc = App.Services.GetRequiredService<CrcgiService>();
        await Task.Run(() =>
        {
            var technique = CrcgiService.MarkerValue(installPath, "technique")
                ?? CrcgiService.StagedTechniqueToken(CrcgiService.InstalledBuild(installPath) ?? CrcgiService.BuildPixel);
            svc.Uninstall(installPath);
            AuxInstallService.RestoreGenericDepthDefault(installPath); // RHI's default (off) again, unless URTI / FrameWarp need it
            if (technique != null) App.Services.GetRequiredService<UpliftService>().DisableTechnique(installPath, technique);
        });
        await DeployShadersForCardAsync(card.GameName);
    }

    /// <summary>
    /// Updates CRCGI in the games RHI installed it in (newest release, the build each game's choice resolves to); the
    /// shaders follow through the shader sync. A new major version renames the effect (CRCGI_v2 → v3): the new technique
    /// is ticked in place of the old one, and v2's Injector add-on is removed. A game that's running keeps its files
    /// until the next check.
    /// </summary>
    private async Task RefreshCrcgiInstallsAsync(string caller)
    {
        try
        {
            var cards = _allCards
                .Where(c => !string.IsNullOrEmpty(c.InstallPath) && !c.IsHidden && CrcgiService.IsRhiInstalled(c.InstallPath!))
                .GroupBy(c => c.InstallPath!, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .ToList();
            if (cards.Count == 0) return;

            var svc = App.Services.GetRequiredService<CrcgiService>();
            await svc.CheckForUpdateAsync().ConfigureAwait(false);
            if (!CrcgiService.IsStagingReady || svc.HasUpdate)
                await svc.EnsureStagingAsync().ConfigureAwait(false);
            if (!CrcgiService.IsStagingReady || !_settingsViewModel.AutoUpdateComponents) return;

            int updated = 0;
            foreach (var c in cards)
            {
                if (c.IsRunning) continue;
                var path = c.InstallPath!;
                if (CrcgiReShadeTooOld(c) && CrcgiService.InstalledVersion(path) != CrcgiService.StagedVersion)
                {
                    _crashReporter.Log($"[{caller}] CRCGI {CrcgiService.StagedVersion} not put into '{path}': it needs ReShade 6.9, the game has {c.RsInstalledVersion}");
                    continue;
                }
                try
                {
                    var oldTechnique = CrcgiService.MarkerValue(path, "technique");
                    var choice = CrcgiService.InstalledChoice(path);
                    var build = ResolveCrcgiBuild(c, choice).Build;
                    if (svc.Apply(path, c.Is32Bit, build, choice, !c.UseNormalReShade)) updated++;
                    SwapCrcgiTechnique(path, oldTechnique, CrcgiService.StagedTechniqueToken(build));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
                {
                    _crashReporter.Log($"[{caller}] CRCGI not updated in '{path}' (game running?) — {ex.Message}");
                    continue;
                }
                await DeployShadersForCardAsync(c.GameName).ConfigureAwait(false); // the build's shaders (a no-op when current)
            }
            _crashReporter.Log($"[{caller}] CRCGI {CrcgiService.StagedVersion}: {cards.Count} game(s), {updated} updated");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
                                      or HttpRequestException or TaskCanceledException)
        {
            _crashReporter.Log($"[{caller}] CRCGI refresh failed — {ex.Message}");
        }
    }
}
