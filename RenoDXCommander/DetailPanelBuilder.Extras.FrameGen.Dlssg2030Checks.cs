// DetailPanelBuilder.Extras.FrameGen.Dlssg2030Checks.cs — DLSSG for SM86 install checks for RTX, driver, GPU scheduling and OptiScaler
// (warn, not block: OptiScaler used for upscaling or GPU spoofing is fine, its frame generation isn't).

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Linq;

namespace RenoDXCommander;

public partial class DetailPanelBuilder
{
    private async Task<string?> Sm86WarningAsync()
    {
        var cards = await GpuInfoService.GetNvidiaGpusAsync();
        bool? hags = null;
        try { hags = await Task.Run(NvidiaGpuScheduling.IsEnabled); }
        catch (EntryPointNotFoundException ex)
        {
            CrashReporter.Log($"[DetailPanelBuilder.Sm86WarningAsync] Scheduling query unavailable: {ex.Message}");
        }
        return Sm86Warning(cards, _dlssPresetService.DriverVersionString, hags);
    }

    internal static string? Sm86Warning(IReadOnlyList<NvidiaGpu> cards, string driver, bool? hags)
    {
        var issues = new List<string>();
        if (!cards.Any(g => g.Family is GpuFamily.Rtx20 or GpuFamily.Rtx30 or GpuFamily.Rtx40 or GpuFamily.Rtx50))
            issues.Add(L("RHI could not confirm an RTX 20, 30, 40 or 50 series GPU."));
        if (!NvidiaDriverHelpers.TryParseVersion(driver, out var major, out _))
            issues.Add(L("Check that NVIDIA driver R580 or newer is installed. RHI could not read the version."));
        else if (major < 580)
            issues.Add(L("NVIDIA driver {0} is installed. Update to R580 or newer.", driver));
        if (hags == false)
            issues.Add(L("Turn on Hardware-accelerated GPU scheduling in Windows Graphics settings and restart Windows."));
        else if (hags == null)
            issues.Add(L("RHI could not confirm Hardware-accelerated GPU scheduling. Check Windows Graphics settings."));
        return issues.Count == 0 ? null : string.Join("\n\n", issues);
    }

    /// <summary>OptiScaler is in the game: Continue / Cancel. True = go on with the install.</summary>
    private static Task<bool> ConfirmDlssg2030WithOptiScalerAsync(XamlRoot? xamlRoot)
        => ConfirmSm86Async(xamlRoot, L("OptiScaler is installed"),
            L("OptiScaler is installed in this game. Turn off OptiScaler's frame generation: two frame generation mods in one game usually means no generated frames. "
              + "OptiScaler used only for upscaling or GPU spoofing is fine."));

    private static async Task<bool> ConfirmSm86Async(XamlRoot? xamlRoot, string title, string message)
    {
        if (xamlRoot == null) return true;
        var dialog = new ContentDialog
        {
            Title = title,
            Content = new TextBlock
            {
                Text = message,
                TextWrapping = TextWrapping.Wrap,
                FontSize = 13,
                LineHeight = 20,
                Foreground = UIFactory.Brush(ResourceKeys.TextPrimaryBrush),
            },
            PrimaryButtonText = L("Continue"),
            CloseButtonText = L("Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = xamlRoot,
            RequestedTheme = ElementTheme.Dark,
        };
        var go = await DialogService.ShowSafeAsync(dialog) == ContentDialogResult.Primary;
        CrashReporter.Log($"[DetailPanelBuilder.ConfirmSm86Async] {title} {(go ? "continue" : "cancelled")}");
        return go;
    }
}
