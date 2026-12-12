// DetailLayoutHost.FolderSize.cs -- the size of the whole game folder after the install path in the Tabs / Spotlight header.
// Measured in the background a moment after a game is shown, and stopped when another one is.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

internal sealed partial class DetailLayoutHost
{
    private CancellationTokenSource? _sizeCts;
    private string _sizeRoot = "";   // folder being measured

    private void RefreshPath(ViewModels.GameCardViewModel? card)
    {
        var path = _window.HeaderInstallPath.Text;
        // The whole game folder, not the exe's sub-folder the path may point at
        var root = card == null ? "" : _window.ViewModel.StoreFolderOf(card);
        bool fresh = false;
        long? known = root.Length == 0 ? null : GameFolderSize.Known(root, out fresh);
        ShowPath(path, root, known);

        if (root.Equals(_sizeRoot, StringComparison.OrdinalIgnoreCase)) return; // already being measured
        StopMeasuring();
        if (root.Length > 0 && !fresh) MeasureFolderAsync(path, root).SafeFireAndForget("DetailLayoutHost.FolderSize");
    }

    private void StopMeasuring()
    {
        _sizeCts?.Cancel();
        _sizeCts = null;
        _sizeRoot = "";
    }

    private async Task MeasureFolderAsync(string path, string root)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(_window.LifetimeToken);
        _sizeCts = cts;
        _sizeRoot = root;
        try
        {
            await Task.Delay(400, cts.Token); // not for every game on the way while scrolling through the list
            var size = await Task.Run(() => GameFolderSize.Measure(root, cts.Token), cts.Token);
            if (!cts.IsCancellationRequested && size != null) ShowPath(path, root, size);
        }
        catch (OperationCanceledException) { return; } // another game is shown, or RHI is closing
        finally
        {
            if (ReferenceEquals(_sizeCts, cts)) { _sizeCts = null; _sizeRoot = ""; }
        }
    }

    private void ShowPath(string path, string root, long? size)
    {
        if (_hPath == null) return;
        _hPath.Inlines.Clear();
        _hPath.Inlines.Add(new Run { Text = path });
        if (size is { } bytes)
            _hPath.Inlines.Add(new Run { Text = "  \u00B7  " + DataLocationMigrationService.FormatBytes(bytes), Foreground = TabsTheme.B(TabsTheme.TextSecondary) });
        ToolTipService.SetToolTip(_hPath, size == null ? null : L("Size of the whole game folder: {0}", root));
    }
}
