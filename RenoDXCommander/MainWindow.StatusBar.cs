// MainWindow.StatusBar.cs — bottom-left status bar text.
// Priority: short-lived message > loading/refresh progress > unsaved settings > running background activity
// > offline/error notice > idle "Last checked … · next check in …".

using Microsoft.UI.Dispatching;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    private DispatcherQueueTimer? _statusBarTimer;
    private string? _statusBarMessage;
    private DateTime _statusBarMessageUntilUtc;

    /// <summary>Starts the 15-second refresh that keeps the idle countdown current.</summary>
    private void StartStatusBarTimer()
    {
        if (_statusBarTimer != null) return;
        // A release its author pulled: RHI stayed on the newer one; Component Updates asks what to do (PulledReleases)
        PulledReleases.Detected += p => DispatcherQueue?.TryEnqueue(() => ShowStatusBarMessage(
            $"{p.Component} {p.Current} was pulled by its author. RHI kept it: open Updates (bottom right) to roll back to {p.Latest} or keep {p.Current}.",
            TimeSpan.FromSeconds(45)));
        _statusBarTimer = DispatcherQueue.CreateTimer();
        _statusBarTimer.Interval = TimeSpan.FromSeconds(15);
        _statusBarTimer.IsRepeating = true;
        _statusBarTimer.Tick += (_, _) =>
        {
            if (IsShuttingDown) { _statusBarTimer?.Stop(); return; }
            if (!AppWindow.IsVisible) return; // closed to tray
            RefreshStatusBar();
        };
        _statusBarTimer.Start();
        RefreshStatusBar();
    }

    private void StopStatusBarTimer() => _statusBarTimer?.Stop();

    /// <summary>Shows a one-off message (e.g. "Shortcut created") for a while, then goes back to normal.</summary>
    internal void ShowStatusBarMessage(string message, TimeSpan duration)
    {
        _statusBarMessage = message;
        _statusBarMessageUntilUtc = DateTime.UtcNow + duration;
        RefreshStatusBar();
        _ = Task.Delay(duration + TimeSpan.FromMilliseconds(100)).ContinueWith(_ =>
            DispatcherQueue?.TryEnqueue(RefreshStatusBar), TaskScheduler.Default);
    }

    /// <summary>Recomputes the status bar text. UI thread only.</summary>
    internal void RefreshStatusBar()
    {
        try
        {
            var text = GetStatusBarText(DateTime.UtcNow);
            StatusBarText.Text = text;
            // The text trims on narrow windows; the tooltip shows it in full
            Microsoft.UI.Xaml.Controls.ToolTipService.SetToolTip(StatusBarText, string.IsNullOrEmpty(text) ? null : text);
        }
        catch (Exception ex) { CrashReporter.Log($"[MainWindow.RefreshStatusBar] {ex.Message}"); }
    }

    private string GetStatusBarText(DateTime nowUtc)
    {
        if (_statusBarMessage != null)
        {
            if (nowUtc < _statusBarMessageUntilUtc) return _statusBarMessage;
            _statusBarMessage = null;
        }

        var vm = ViewModel;
        if (vm.IsLoading)
            return vm.StatusText + (string.IsNullOrEmpty(vm.SubStatusText) ? "" : $"  —  {vm.SubStatusText}");

        return StatusBarNotice(vm.HasSettingsSaveError, vm.CurrentActivityText, vm.IsOfflineStatus,
            vm.StatusText, vm.SubStatusText)
            ?? FormatIdleStatus(vm.Settings.BackgroundUpdateChecks, vm.Settings.LastUpdateCheckUtc,
                vm.NextUpdateCheckUtc, nowUtc);
    }

    // Null lets the idle countdown through. A scan cannot clear an outstanding save error.
    internal static string? StatusBarNotice(bool saveError, string? activity, bool offline,
        string status, string? subStatus)
    {
        if (saveError)
            return L("Couldn't save settings. Check that settings.json is readable and writable.");
        if (!string.IsNullOrEmpty(activity)) return activity;
        if (offline || status.StartsWith("Error", StringComparison.OrdinalIgnoreCase)
            || status.StartsWith(L("Error loading"), StringComparison.OrdinalIgnoreCase))
            return status + (string.IsNullOrEmpty(subStatus) ? "" : $"  —  {subStatus}");
        return null;
    }

    /// <summary>"Last checked 18m ago · next check in 3h 41m" (Minimal mode: "Last full check … · next data refresh in …").</summary>
    internal static string FormatIdleStatus(string? backgroundChecks, string? lastUtcText, DateTime? nextUtc, DateTime nowUtc)
    {
        bool minimal = string.Equals(backgroundChecks, "Minimal", StringComparison.OrdinalIgnoreCase);
        var last = SettingsHandler.FormatLastUpdateCheck(lastUtcText, nowUtc);
        // FormatLastUpdateCheck's sentence-start words, lower case mid-sentence (compared in the active language)
        var lastText = last == L("Just now") ? L("just now") : last == L("Not yet") ? L("not yet") : last;
        var text = minimal ? L("Last full check: {0}", lastText) : L("Last checked: {0}", lastText);
        if (nextUtc != null)
        {
            var remaining = nextUtc.Value - nowUtc;
            var next = remaining <= TimeSpan.FromMinutes(1)
                ? L("under a minute")
                : L("{0}h {1:00}m", (int)remaining.TotalHours, remaining.Minutes);
            text += "  ·  " + (minimal ? L("Next data refresh in {0}", next) : L("Next check in {0}", next));
        }
        return text;
    }
}
