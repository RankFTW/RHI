using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using System.Text.Json;
using System.Text.Json.Nodes;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    internal RecommendedModsService RecommendedMods { get; }

    internal async Task ChangeRecommendationAsync(GameCardViewModel card, RecommendedMod mod, string action, string label)
    {
        var folder = card.InstallPath;
        var title = $"{label} · {mod.Name}";
        var warning = action != "uninstall" && (NeedsVacConfirmation(card) || card.IsDxvkBlacklisted)
            ? L("This game uses anti-cheat. Installing mods can lead to a ban.") : "";
        var dialog = new ContentDialog
        {
            XamlRoot = Content.XamlRoot, Title = title,
            Content = string.Join("\n\n", new[] { card.GameName, mod.InstallBase == "GameRoot" ? ViewModel.StoreFolderOf(card) : folder, mod.InstallPath, mod.Warning, warning,
                mod.Source is "GitHub" or "GitHubNightly" ? mod.Repository : mod.Source == "Nexus" ? mod.Url : mod.DownloadUrl }.Where(s => s.Length > 0)),
            PrimaryButtonText = label, CloseButtonText = L("Cancel"), DefaultButton = ContentDialogButton.Close
        };
        if (await DialogService.ShowSafeAsync(dialog) != ContentDialogResult.Primary) return;
        var bar = new ProgressBar { IsIndeterminate = true };
        var download = new Progress<(string message, double percent)>(p =>
        {
            if (IsShuttingDown) return;
            bar.IsIndeterminate = false;
            bar.Value = Math.Clamp(p.percent, 0, 100);
        });
        await using var progress = await DialogService.ShowProgressAsync(new ContentDialog
        {
            XamlRoot = Content.XamlRoot, Title = title, Content = bar
        });
        if (progress == null) return;
        if (card != ViewModel.SelectedGame || !string.Equals(folder, card.InstallPath, StringComparison.OrdinalIgnoreCase) || card.IsRunning || ControlGameBusy(card) != null ||
            !RecommendedMods.ForGame(card.GameName).Contains(mod))
            throw new InvalidOperationException(L("Close the game and try again."));
        Task<bool> ConfirmOverwriteAsync(IReadOnlyList<string> files)
        {
            var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            DispatcherQueue.TryEnqueue(async () =>
            {
                try
                {
                    if (IsShuttingDown) { tcs.TrySetResult(false); return; }
                    await progress.DisposeAsync();
                    const int maxShown = 10;
                    var list = string.Join("\n", files.Take(maxShown).Select(f => "• " + f));
                    if (files.Count > maxShown)
                        list += "\n" + L("...and {0} more", files.Count - maxShown);
                    var confirm = new ContentDialog
                    {
                        XamlRoot = Content.XamlRoot,
                        Title = L("Overwrite existing files?"),
                        Content = new TextBlock
                        {
                            Text = L("Some files for {0} already exist in the game folder (likely from a manual install):\n\n{1}\n\nOverwrite them so RHI can manage this mod?", mod.Name, list),
                            TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap,
                        },
                        PrimaryButtonText = L("Overwrite"),
                        CloseButtonText = L("Cancel"),
                        DefaultButton = ContentDialogButton.Close,
                    };
                    tcs.TrySetResult(await DialogService.ShowSafeAsync(confirm) == ContentDialogResult.Primary);
                }
                catch (Exception ex) { tcs.TrySetException(ex); }
            });
            return tcs.Task;
        }
        try { await ApplyRecommendationAsync(card, mod, action, download, ConfirmOverwriteAsync); }
        catch (RecommendedModsService.NexusPageRequired ex)
        {
            if (!IsShuttingDown) await Windows.System.Launcher.LaunchUriAsync(new Uri(ex.Page));
        }
    }

    private async Task ApplyRecommendationAsync(GameCardViewModel card, RecommendedMod mod, string action,
        IProgress<(string message, double percent)>? progress = null,
        Func<IReadOnlyList<string>, Task<bool>>? confirmOverwrite = null)
    {
        var folder = card.InstallPath;
        var gameRoot = ViewModel.StoreFolderOf(card);
        var key = MainViewModel.DisplayModeKey(card);
        if (!_tuneBusyGames.Add(key)) throw new InvalidOperationException(card.GameName);
        try
        {
            await Task.Run(() => RecommendedMods.ChangeAsync(folder, mod, action, LifetimeToken, gameRoot, progress, confirmOverwrite));
            if (!IsShuttingDown && ViewModel.SelectedGame == card)
                _detailPanelBuilder.Layout.RefreshRecommendations(force: true);
        }
        finally { _tuneBusyGames.Remove(key); }
    }

    private async Task<ControlReply> RecommendedForControlAsync(ControlRequest request, string action)
    {
        var (card, error) = await FindControlGameAsync(request, action != "list");
        if (error != null) return error;
        var mods = RecommendedMods.ForGame(card.GameName);
        if (action == "list")
        {
            var items = new JsonArray();
            foreach (var entry in mods)
            {
                var item = JsonSerializer.SerializeToNode(entry, JsonSerializerOptions.Web)!.AsObject();
                var receipt = await Task.Run(() => RecommendedMods.Installed(card.InstallPath, entry.Id));
                item["installed"] = receipt != null;
                item["installedVersion"] = receipt?.Version;
                item["canInstall"] = RecommendedMods.CanInstall(entry);
                if (entry.Source == "Nexus")
                {
                    item["installedFileId"] = receipt?.NexusFileId;
                    item["downloadUrl"] = RecommendedModsService.FilesPage(entry);
                }
                if (entry.Source != "Manual")
                {
                    try
                    {
                        var package = await Task.Run(() => RecommendedMods.ResolveAsync(entry, LifetimeToken));
                        item["availableVersion"] = package.Version;
                        if (package.NexusFileId is int fileId)
                        {
                            item["availableFileId"] = fileId;
                            item["downloadUrl"] = package.Url;
                        }
                        item["updateAvailable"] = receipt != null && package.Updates(receipt);
                    }
                    catch (RecommendedModsService.NexusPageRequired ex) { item["downloadUrl"] = ex.Page; }
                    catch (Exception ex) { item["checkError"] = ex.Message; }
                }
                items.Add(item);
            }
            foreach (var retired in await Task.Run(() => RecommendedMods.Retired(card.InstallPath, mods).ToArray()))
                items.Add(new JsonObject { ["id"] = retired.Id, ["name"] = retired.Name, ["installed"] = true,
                    ["installedVersion"] = retired.Version, ["retired"] = true });
            return ControlReply.Success(new JsonObject { ["game"] = card.GameName, ["mods"] = items });
        }
        var mod = mods.FirstOrDefault(m => m.Id.Equals(request.Component, StringComparison.OrdinalIgnoreCase));
        if (mod == null && action == "uninstall" && request.Component is { Length: > 0 } id &&
            await Task.Run(() => RecommendedMods.Installed(card.InstallPath, id)) is { } saved)
            mod = new RecommendedMod { Name = saved.Name, Id = id };
        if (mod == null || (mod.Source == "Manual" && action != "uninstall"))
            return ControlErrors.Refused("Choose a managed mod ID from recommended list.");
        if (action != "uninstall" && !RecommendedMods.CanInstall(mod))
            return ControlErrors.Refused("In-app Nexus downloads require a connected Premium account.",
                await RecommendedMods.BrowserPageAsync(mod, LifetimeToken));
        if (ControlGameBusy(card) is { } busy) return busy;
        if (card.IsRunning) return ControlErrors.GameBusy(card.GameName);
        if (action != "uninstall" && !ControlCommands.OptFlag(request.Options, "force"))
        {
            if (NeedsVacConfirmation(card)) return VacConfirmation(card);
            if (card.IsDxvkBlacklisted || mod.Warning.Length > 0)
                return ControlErrors.NeedsConfirmation("mod_warning", (card.IsDxvkBlacklisted ? "Anti-cheat risk. " : "") + mod.Warning);
        }
        return await RunGatedControlChangeAsync($"recommended {action} {mod.Id} {card.GameName}", async () =>
        {
            try
            {
                await ApplyRecommendationAsync(card, mod, action);
                return ControlReply.Success(new JsonObject { ["id"] = mod.Id, ["action"] = action });
            }
            catch (Exception ex) { return ControlErrors.Failed(ex.Message); }
        });
    }
}
