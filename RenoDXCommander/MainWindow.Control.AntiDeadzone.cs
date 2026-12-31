using System.IO;
using System.Text.Json.Nodes;
using RenoDXCommander.Services;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    private async Task<ControlReply> RunAntiDeadzoneAsync(ControlRequest request)
    {
        string action = request.Value?.Trim().ToLowerInvariant() ?? "status";
        var (dll, apply, issue) = ControlCommands.ParseAntiDeadzone(action, request.Options);
        if (issue != null) return ControlErrors.Usage(issue);
        var (card, error) = await FindControlGameAsync(request, needsFolder: action != "status");
        if (error != null) return error;
        var dir = card.InstallPath ?? "";

        async Task<ControlReply> ExecuteAsync()
        {
            try
            {
                if (action is "install" or "uninstall")
                {
                    if (card.IsRunning) return ControlErrors.GameRunning(card.GameName);
                    var problem = await ViewModel.ChangeAntiDeadzoneAsync(card, dll, apply(ViewModel.Settings.GetDefaultAntiDeadzoneSettings()), action == "uninstall");
                    if (problem != null) return ControlErrors.Failed(problem);
                    _detailPanelBuilder.RequestExtrasRebuild(card);
                }
                var p = await Task.Run(() => action is "reset" or "set"
                    ? AntiDeadzoneService.Save(dir, apply) : AntiDeadzoneService.Read(dir));
                return ControlReply.Success(new JsonObject
                {
                    ["game"] = card.GameName, ["installed"] = p != null, ["dllName"] = p?.Dll,
                    ["enabled"] = p?.Settings.Enabled, ["shape"] = p?.Settings.Shape,
                    ["left"] = p?.Settings.Left, ["leftBuffer"] = p?.Settings.LeftBuffer,
                    ["right"] = p?.Settings.Right, ["rightBuffer"] = p?.Settings.RightBuffer,
                });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                CrashReporter.Log($"[MainWindow.RunAntiDeadzone] {ex.Message}");
                return ControlErrors.Failed(ex.Message);
            }
        }
        if (action == "status") return await ExecuteAsync();
        if (ControlGameBusy(card) != null) return ControlErrors.GameBusy(card.GameName);
        return await RunGatedControlChangeAsync($"anti-deadzone {action} {card.GameName}", ExecuteAsync);
    }
}
