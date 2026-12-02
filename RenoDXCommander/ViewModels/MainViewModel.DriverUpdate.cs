// MainViewModel.DriverUpdate.cs -- NVIDIA driver update settings and the check (startup + periodic). The dialogs are in
// MainWindow.DriverUpdate.cs, the card in SettingsHandler.DriverUpdates.cs. Plan: docs/nvidia-driver-updates-plan.md.

using Microsoft.Extensions.DependencyInjection;
using RenoDXCommander.Services;

namespace RenoDXCommander.ViewModels;

public partial class MainViewModel
{
    public INvidiaDriverUpdateService DriverUpdates => App.Services.GetRequiredService<INvidiaDriverUpdateService>();

    /// <summary>Raised on the UI thread after a driver check changed what is known (new answer).</summary>
    public event Action? DriverUpdateChanged;

    private int _driverCheckRunning;

    /// <summary>Checks for a new NVIDIA driver (6 h cache) and tells the UI. Quiet on any failure.</summary>
    public async Task RunDriverUpdateCheckAsync(string reason, bool force = false)
    {
        if (_backgroundStopped) return;
        if (Interlocked.Exchange(ref _driverCheckRunning, 1) == 1) return;
        try
        {
            var svc = DriverUpdates;
            await svc.CheckAsync(force, CancellationToken.None).ConfigureAwait(false);
            if (_backgroundStopped) return;
            DispatcherQueue?.TryEnqueue(() => DriverUpdateChanged?.Invoke());
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Net.Http.HttpRequestException)
        {
            CrashReporter.Log($"[MainViewModel.RunDriverUpdateCheckAsync] {reason}: {ex.Message}");
        }
        finally { Interlocked.Exchange(ref _driverCheckRunning, 0); }
    }

    /// <summary>Settings › Driver Settings › Driver updates: changes one value and saves.</summary>
    public void SetDriverUpdateOption(string key, string value)
    {
        var s = _settingsViewModel;
        switch (key)
        {
            case "Notify": s.DriverUpdateNotify = value == "true"; break;
            case "Branch": s.DriverUpdateBranch = value == "Studio" ? "Studio" : "GameReady"; break;
            case "SeenVersion": s.DriverUpdateSeenVersion = value; break;
            case "Mode": s.DriverInstallMode = value is "Full" or "Custom" ? value : "DriverOnly"; break;
            case "Components": s.DriverInstallComponents = value; break;
            case "Clean": s.DriverCleanInstall = value == "true"; break;
            case "LastSeenDriver": s.LastSeenDriverVersion = value; break;
            default: return;
        }
        CrashReporter.Log($"[MainViewModel.SetDriverUpdateOption] {key} = {value}");
        SaveNameMappings();
    }
}
