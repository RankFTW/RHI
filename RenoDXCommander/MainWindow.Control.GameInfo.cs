// MainWindow.Control.GameInfo.cs -- the control pipe's game-notes and game-info: what Spotlight's Notes, Play activity,
// Recent changes, News and About cards show (JSON in Services/ControlCommands.GameInfo.cs).

using Microsoft.Extensions.DependencyInjection;
using RenoDXCommander.Models;
using RenoDXCommander.Services;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    /// <summary>Reads a game's notes, or replaces them (a value) or removes them (the option clear).</summary>
    private async Task<ControlReply> RunGameNotesForControlAsync(ControlRequest request)
    {
        var (card, error) = await FindControlGameAsync(request, needsFolder: false);
        if (error != null) return error;
        bool clear = request.Options?.ContainsKey("clear") == true;
        if (clear && request.Value != null) return ControlErrors.Usage("Use either --set or --clear.");
        var key = GameKey.FromCard(card.GameName, card.Source).ToKey();
        if (clear || request.Value != null)
        {
            _overlayWindow?.SaveNotes();
            _detailPanelBuilder.Layout.SaveNotesCard(); // so what's being typed isn't saved over this a moment later
            var text = clear ? "" : request.Value!;
            await Task.Run(() => GameJournalStore.SetNotes(key, text));
            CrashReporter.Log($"[MainWindow.Control] game-notes {card.GameName}: {(clear ? "removed" : $"{text.Length} characters")}");
        }
        return ControlReply.Success(ControlCommands.NotesJson(card.GameName, card.Source, GameJournalStore.GetNotes(key)));
    }

    private async Task<ControlReply> RunGameInfoForControlAsync(ControlRequest request)
    {
        var (card, error) = await FindControlGameAsync(request, needsFolder: false);
        if (error != null) return error;
        var what = request.Options?.GetValueOrDefault("what")?.Trim().ToLowerInvariant();
        string name = card.GameName, store = card.Source;
        var key = GameKey.FromCard(name, store).ToKey();
        int? appId = DetailPanelBuilder.ResolveCommunityAppId(card, ViewModel.Manifest);
        int? steamId = card.DetectedGame?.SteamAppId;
        var http = App.Services.GetRequiredService<HttpClient>();
        switch (what)
        {
            case "activity":
                var (sessions, total) = await Task.Run(() =>
                {
                    GameLastPlayed.Refresh();
                    return (PlaySessionStore.Get(key, steamId), DetailLayoutHost.PlayedMinutes(appId, key));
                });
                var lastKnown = GameLastPlayed.Get(card);
                return ControlReply.Success(ControlCommands.ActivityJson(name, store, sessions, total, lastKnown, DateOnly.FromDateTime(DateTime.Now), TimeZoneInfo.Local));
            case "changes":
                return ControlReply.Success(ControlCommands.ChangesJson(name, store, GameChangeLog.Get(key)));
            case "news" or "about":
                return await Task.Run(async () =>
                {
                    if (await SteamGameInfoService.FindAppIdAsync(http, name, appId, LifetimeToken) is not { } id)
                        return ControlErrors.Refused($"{name} wasn't found on Steam.", "Only games that are also on Steam have news and details.");
                    var reply = what == "news"
                        ? await SteamGameInfoService.GetNewsAsync(http, id, LifetimeToken) is { } news ? ControlCommands.NewsJson(name, store, id, news) : null
                        : await SteamGameInfoService.GetAboutAsync(http, id, LifetimeToken) is { } about ? ControlCommands.AboutJson(name, store, id, about) : null;
                    return reply != null ? ControlReply.Success(reply) : ControlErrors.Refused("Steam has nothing for this game, or couldn't be reached. Try again later.");
                });
            default:
                return ControlErrors.Usage("Missing or unknown 'what'.", "Use: activity, changes, news, about.");
        }
    }
}
