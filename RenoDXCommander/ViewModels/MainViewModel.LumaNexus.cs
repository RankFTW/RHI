// MainViewModel.LumaNexus.cs -- Nexus update check for Luma mods that are only on Nexus Mods
// (and Luma installed from Nexus by a Premium account).
using Microsoft.Extensions.DependencyInjection;
using RenoDXCommander.Models;
using RenoDXCommander.Services;

namespace RenoDXCommander.ViewModels;

public partial class MainViewModel
{
    /// <summary>Baseline key for Luma mods checked by Nexus date, kept apart from RenoDX Nexus baselines (keyed by game name).</summary>
    internal static string LumaNexusKey(string gameName) => "Luma|" + gameName;

    /// <summary>
    /// Nexus update check for Luma mods.
    /// With a Nexus API key: the mod's file list decides. An install with a known Nexus file ID is out of date when a
    /// newer MAIN file was uploaded after that file; one without is out of date when the newest MAIN file was
    /// uploaded after the install. Without a key (or when the list can't be read), the mod page's "updated" date is
    /// compared with a baseline instead; that date also changes on page edits.
    /// </summary>
    private async Task CheckLumaNexusUpdatesAsync(IReadOnlyList<GameCardViewModel> cards)
    {
        if (_settingsViewModel.GlobalSkipLumaUpdates) return;
        try
        {
            var installed = cards
                .Where(c => c.LumaStatus is GameStatus.Installed or GameStatus.UpdateAvailable
                         && !c.IsHidden
                         && c.LumaNexusUrl != null
                         && c.LumaRecord != null)
                .ToList();

            // Mods whose updates only come from Nexus: Nexus installs (file ID known) and Nexus-only mods.
            var checkable = installed
                .Where(c => c.LumaRecord!.NexusFileId != null || c.LumaMod?.DownloadUrl == null)
                .ToList();
            if (checkable.Count == 0) return;

            _crashReporter.Log($"[MainViewModel.CheckLumaNexusUpdatesAsync] Checking {checkable.Count} Luma Nexus mod(s) for updates");

            var found = new List<GameCardViewModel>();
            var upToDate = new List<GameCardViewModel>();
            var dateCheck = new List<GameCardViewModel>();

            var nexusDl = App.Services.GetRequiredService<NexusDownloadService>();
            if (FeatureFlags.NexusMods && nexusDl.IsApiKeyConfigured)
            {
                var filesByMod = new Dictionary<string, List<NexusModFile>>(StringComparer.OrdinalIgnoreCase);
                foreach (var card in checkable)
                {
                    var parsed = NexusUpdateService.ParseNexusUrl(card.LumaNexusUrl);
                    if (parsed == null) { dateCheck.Add(card); continue; }

                    var modKey = $"{parsed.Value.Domain}/{parsed.Value.ModId}";
                    if (!filesByMod.TryGetValue(modKey, out var files))
                    {
                        files = await nexusDl.GetModFilesAsync(parsed.Value.Domain, parsed.Value.ModId).ConfigureAwait(false);
                        filesByMod[modKey] = files;
                    }

                    var record = card.LumaRecord!;
                    var newer = LumaNexusUpdate.HasNewerFile(files, record.NexusFileId, record.InstalledAt);
                    var latest = LumaNexusUpdate.LatestMainFile(files);
                    _crashReporter.Log($"[MainViewModel.CheckLumaNexusUpdatesAsync] '{card.GameName}': installed "
                        + (record.NexusFileId != null ? $"file {record.NexusFileId}" : "file unknown")
                        + $" at {record.InstalledAt:o}, newest main file "
                        + (latest != null ? $"{latest.FileId} '{latest.Version}' uploaded {LumaNexusUpdate.UploadedUtc(latest):o}" : "none")
                        + $" ({files.Count} file(s)) → {(newer == null ? "page date check" : newer == true ? "update" : "up to date")}");

                    if (newer == null) dateCheck.Add(card);
                    else if (newer == true) found.Add(card);
                    else upToDate.Add(card);
                }

                foreach (var card in upToDate)
                    _nexusUpdateService.ClearUpdate(card.LumaRecord!.NexusFileId != null ? card.GameName : LumaNexusKey(card.GameName));
            }
            else
            {
                dateCheck.AddRange(checkable);
            }

            if (dateCheck.Count > 0)
            {
                // Premium installs whose purple badge is already set aren't re-checked by date (the flag would only come back).
                var premium = dateCheck.Where(c => c.LumaRecord!.NexusFileId != null && c.LumaStatus == GameStatus.Installed).ToList();
                var nexusOnly = dateCheck.Where(c => c.LumaRecord!.NexusFileId == null).ToList();
                var toCheck = premium.Select(c => (c.GameName, c.LumaNexusUrl!, (string?)c.LumaRecord!.NexusFileId!.Value.ToString()))
                    .Concat(nexusOnly.Select(c => (LumaNexusKey(c.GameName), c.LumaNexusUrl!, (string?)c.LumaRecord!.InstalledAt.ToString("o"))))
                    .ToList();
                if (toCheck.Count > 0)
                {
                    var updated = await _nexusUpdateService.CheckForUpdatesAsync(toCheck).ConfigureAwait(false);
                    foreach (var card in premium.Concat(nexusOnly))
                    {
                        if (updated.Contains(card.GameName) || updated.Contains(LumaNexusKey(card.GameName))) found.Add(card);
                        else upToDate.Add(card);
                    }
                }
            }

            if (found.Count == 0 && !upToDate.Any(c => c.LumaStatus == GameStatus.UpdateAvailable)) return;

            DispatcherQueue?.TryEnqueue(() =>
            {
                foreach (var card in found)
                    if (card.LumaStatus == GameStatus.Installed) card.LumaStatus = GameStatus.UpdateAvailable;
                foreach (var card in upToDate)
                    if (card.LumaStatus == GameStatus.UpdateAvailable) card.LumaStatus = GameStatus.Installed;
                NotifyUpdateButtonChanged();
            });
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[MainViewModel.CheckLumaNexusUpdatesAsync] Luma Nexus update check failed — {ex.Message}");
        }
    }

    /// <summary>
    /// After a dropped Luma archive is installed: finds the Nexus file it came from by its file name, so the
    /// update check can compare file IDs. Needs a Nexus API key; does nothing for mods not on Nexus. Never throws.
    /// </summary>
    internal async Task MatchLumaNexusFileAsync(GameCardViewModel card, LumaInstalledRecord record, string archivePath)
    {
        try
        {
            var parsed = NexusUpdateService.ParseNexusUrl(card.LumaNexusUrl);
            if (parsed == null) return;
            var nexusDl = App.Services.GetRequiredService<NexusDownloadService>();
            if (!FeatureFlags.NexusMods || !nexusDl.IsApiKeyConfigured) return;

            var files = await nexusDl.GetModFilesAsync(parsed.Value.Domain, parsed.Value.ModId).ConfigureAwait(false);
            var fileId = LumaNexusUpdate.MatchArchive(files, Path.GetFileName(archivePath));
            if (fileId == null)
            {
                _crashReporter.Log($"[MainViewModel.MatchLumaNexusFileAsync] '{Path.GetFileName(archivePath)}' matches no Nexus file of {parsed.Value.Domain}/mods/{parsed.Value.ModId} ({files.Count} file(s))");
                return;
            }

            record.NexusFileId = fileId;
            _lumaService.SaveLumaRecord(record);
            _crashReporter.Log($"[MainViewModel.MatchLumaNexusFileAsync] '{card.GameName}': archive is Nexus file {fileId}");
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[MainViewModel.MatchLumaNexusFileAsync] Failed for '{card.GameName}' — {ex.Message}");
        }
    }

    /// <summary>Clears the Nexus update flag of a Luma mod checked by page date (install, or the Update button opened Nexus).</summary>
    internal void ResetLumaNexusBaseline(string gameName) =>
        _nexusUpdateService.ResetBaseline(LumaNexusKey(gameName));
}
