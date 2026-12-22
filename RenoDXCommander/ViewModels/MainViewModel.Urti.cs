// MainViewModel.Urti.cs — URTI (ray-traced reflections for DirectX 12 games, a ReShade add-on): which of its two versions
// a game gets (v109+ for Unreal Engine games, v108 for Red Dead Redemption 2 and the rest), what blocks it in a game, install / remove from the Extras row, and keeping RHI installs up to date at launch and with the 4-hour
// refresh (nothing is downloaded unless a game uses it).

using Microsoft.Extensions.DependencyInjection;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.ViewModels;

public partial class MainViewModel
{
    /// <summary>The URTI version a game gets for a choice ("Auto", or a version's id): Auto = the Unreal one for Unreal Engine 4 / 5 games.</summary>
    public UrtiService.Variant UrtiVariantFor(GameCardViewModel card, string choice) =>
        UrtiService.VariantById(choice)
        ?? (card.EngineHint?.Contains("Unreal", StringComparison.OrdinalIgnoreCase) == true
            && !card.EngineHint.Contains("Legacy", StringComparison.OrdinalIgnoreCase) ? UrtiService.Unreal : UrtiService.General);

    /// <summary>The version this game has (RHI's install), else the one it would get.</summary>
    public UrtiService.Variant UrtiVariantOf(GameCardViewModel card) =>
        UrtiService.InstalledVariant(card.InstallPath ?? "") ?? UrtiVariantFor(card, UrtiService.ChoiceAuto);

    /// <summary>Why URTI can't go into this game (a short button label and the full reason), or null when it can.</summary>
    public (string Short, string Long)? UrtiBlock(GameCardViewModel card)
    {
        if (string.IsNullOrEmpty(card.InstallPath)) return (L("No install folder"), L("This game has no install folder."));
        if (card.Is32Bit) return (L("64-bit games only"), L("URTI is a 64-bit add-on: it works in 64-bit DirectX 12 games only."));
        if (card.IsDxvkInstalled || card.RequiresVulkanInstall)
            return (L("DirectX 12 games only"), L("URTI works in DirectX 12 games only (not Vulkan or DXVK)."));
        if (!UrtiIsDx12(card)) return (L("DirectX 12 games only"), L("URTI works in DirectX 12 games only. If this game runs DirectX 12, set it in the game's settings ⚙ › Graphics API."));
        if (card.IsDxvkBlacklisted) return (L("Anti-cheat game"), L("This game is on RHI's anti-cheat list. URTI hooks the game's rendering: never use it online."));
        // The Unreal version traces in the picture's depth: no ray tracing hardware needed
        if (UrtiVariantOf(card) == UrtiService.General && GpuInfoService.Cached is { Count: > 0 } gpus && GpuInfoService.Primary(gpus) is { Family: GpuFamily.NotRtx } gpu)
            return (L("Needs ray tracing GPU"), L("URTI needs a graphics card with DirectX 12 ray tracing (DXR 1.1): NVIDIA RTX 20 or newer, or AMD RX 6000 or newer. This PC has {0}.", gpu.Name));
        if (!card.IsRsInstalled) return (L("Install ReShade first"), L("Install ReShade first: URTI is a ReShade add-on."));
        if (card.UseNormalReShade) return (L("Needs ReShade with addons"), L("URTI needs ReShade with add-on support. Change this game's ReShade channel from No Addons."));
        return null;
    }

    /// <summary>
    /// The game runs DirectX 12 as far as RHI knows: the API set in its Graphics API override when there is one,
    /// else DirectX 12 among the detected APIs.
    /// </summary>
    private bool UrtiIsDx12(GameCardViewModel card)
    {
        if (GetApiOverride(card.GameName, card.Source ?? "") is { Count: > 0 } apis)
            return apis.Contains(nameof(GraphicsApiType.DirectX12), StringComparer.OrdinalIgnoreCase);
        return card.GraphicsApi == GraphicsApiType.DirectX12 || card.DetectedApis.Contains(GraphicsApiType.DirectX12);
    }

    /// <summary>URTI needs ReShade 6.8. A note when the installed one is older, else null.</summary>
    public static string? UrtiReShadeVersionNote(GameCardViewModel card)
    {
        return !ReShadeOlderThan(card, new Version(6, 8)) ? null
            : L("ReShade {0} is installed here. URTI needs ReShade 6.8 or newer (with add-on support): update ReShade if it doesn't start.", card.RsInstalledVersion ?? "");
    }

    /// <summary>
    /// Downloads (or updates) URTI and installs it into the game, then its effects through the shader sync.
    /// <paramref name="choice"/>: the version to use ("Auto", "Unreal", "General"; null = the game's saved choice).
    /// Returns an error, or null.
    /// </summary>
    public async Task<string?> InstallUrtiAsync(GameCardViewModel card, string? choice = null)
    {
        if (UrtiBlock(card) is { } block) return block.Long;
        var installPath = card.InstallPath!;
        var svc = App.Services.GetRequiredService<UrtiService>();
        try
        {
            choice ??= UrtiService.InstalledChoice(installPath);
            var variant = UrtiVariantFor(card, choice);
            var error = await Task.Run(async () =>
            {
                if (!await svc.EnsureStagingAsync(variant).ConfigureAwait(false))
                    return svc.LastError ?? L("Couldn't download URTI. Try again later.");
                InstallUrtiVariant(svc, installPath, variant, choice);
                return null;
            });
            if (error != null) return error;
            await DeployShadersForCardAsync(card.GameName);
            _crashReporter.Log($"[MainViewModel.InstallUrti] URTI {variant.Id} {UrtiService.StagedVersion(variant)} installed for '{card.GameName}'");
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _crashReporter.Log($"[MainViewModel.InstallUrti] '{card.GameName}' — {ex.Message}");
            return ex is UnauthorizedAccessException
                ? L("Couldn't write into the game folder (access denied). Close the game, or try Admin Mode.")
                : L("Couldn't install URTI: {0}", ex.Message);
        }
    }

    /// <summary>Puts a staged version's files in, with the ReShade settings it needs (the caller syncs the shaders).</summary>
    private static void InstallUrtiVariant(UrtiService svc, string installPath, UrtiService.Variant variant, string choice)
    {
        svc.Install(installPath, variant, choice);
        var uplift = App.Services.GetRequiredService<UpliftService>();
        if (variant == UrtiService.General)
        {
            // URTI gets the game's depth through Generic Depth (RHI's reshade.ini disables it by default)
            AuxInstallService.WriteShippedAddonsSetting(installPath, enabled: true, [AuxInstallService.GenericDepth]);
            // The "URTI" effect is the switch that draws the reflections: tick it in the game's preset (the game is closed)
            uplift.EnableTechnique(installPath, UrtiService.TechniqueToken);
        }
        else
        {
            // No effect and no Generic Depth: undo what General needed, if it was here before
            AuxInstallService.RestoreGenericDepthDefault(installPath);
            uplift.DisableTechnique(installPath, UrtiService.TechniqueToken);
        }
    }

    /// <summary>Removes URTI from the game, then syncs its shaders so its effects leave too.</summary>
    public async Task UninstallUrtiAsync(GameCardViewModel card)
    {
        if (string.IsNullOrEmpty(card.InstallPath)) return;
        var installPath = card.InstallPath;
        var svc = App.Services.GetRequiredService<UrtiService>();
        await Task.Run(() =>
        {
            svc.Uninstall(installPath);
            AuxInstallService.RestoreGenericDepthDefault(installPath); // RHI's default (off) again
            App.Services.GetRequiredService<UpliftService>().DisableTechnique(installPath, UrtiService.TechniqueToken);
        });
        await DeployShadersForCardAsync(card.GameName);
    }

    /// <summary>
    /// Updates URTI in the games RHI installed it in (its version's newest release); the effects follow through the shader
    /// sync. A game left on Auto also moves to the version made for its engine (installs from before v109).
    /// A game that's running keeps its files until the next check.
    /// </summary>
    private async Task RefreshUrtiInstallsAsync(string caller)
    {
        try
        {
            var cards = _allCards
                .Where(c => !string.IsNullOrEmpty(c.InstallPath) && UrtiService.IsRhiInstalled(c.InstallPath!))
                .GroupBy(c => c.InstallPath!, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .ToList();
            if (cards.Count == 0) return;

            var svc = App.Services.GetRequiredService<UrtiService>();
            await svc.CheckForUpdateAsync().ConfigureAwait(false);
            var wanted = cards.ToDictionary(c => c, c => UrtiVariantFor(c, UrtiService.InstalledChoice(c.InstallPath!)));
            foreach (var v in wanted.Values.Distinct())
                if (!UrtiService.IsStagingReady(v) || svc.HasUpdate(v))
                    await svc.EnsureStagingAsync(v).ConfigureAwait(false);
            if (!_settingsViewModel.AutoUpdateComponents) return;

            int updated = 0;
            foreach (var c in cards)
            {
                if (c.IsRunning) continue;
                var (path, variant) = (c.InstallPath!, wanted[c]);
                if (!UrtiService.IsStagingReady(variant)) continue;
                try
                {
                    if (UrtiService.InstalledVariant(path) != variant)
                    {
                        InstallUrtiVariant(svc, path, variant, UrtiService.InstalledChoice(path));
                        updated++;
                    }
                    else
                    {
                        // Installs from before RHI kept Generic Depth on for URTI
                        AuxInstallService.ApplyShippedAddonsSettingToGame(path);
                        if (svc.UpdateInstalled(path)) updated++;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
                {
                    _crashReporter.Log($"[{caller}] URTI not updated in '{path}' (game running?) — {ex.Message}");
                    continue;
                }
                await DeployShadersForCardAsync(c.GameName).ConfigureAwait(false); // new effects (a no-op when current)
            }
            _crashReporter.Log($"[{caller}] URTI: {cards.Count} game(s), {updated} updated");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
                                      or HttpRequestException or TaskCanceledException)
        {
            _crashReporter.Log($"[{caller}] URTI refresh failed — {ex.Message}");
        }
    }
}
