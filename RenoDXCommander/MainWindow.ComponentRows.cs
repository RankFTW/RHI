// MainWindow.ComponentRows.cs -- one table of the Components section's rows (controls + click
// handlers). The Tabs layout's Overview cards copy their state from these rows and call the same
// handlers, so every per-component rule stays in DetailPanelBuilder.UpdateDetailComponentRows.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

/// <summary>A Components section row: its controls and what each of its buttons does.</summary>
internal sealed record ComponentRowRef(
    string Key,
    string Caption,
    string FallbackName,
    Grid Row,
    TextBlock? Label,
    TextBlock Status,
    Button Info,
    Button Install,
    Button Cog,
    Button Delete,
    ProgressBar Progress,
    TextBlock Message,
    RoutedEventHandler OnInfo,
    RoutedEventHandler OnInstall,
    RoutedEventHandler OnCog,
    RoutedEventHandler OnDelete,
    Microsoft.UI.Xaml.Input.PointerEventHandler OnStatus);

public sealed partial class MainWindow
{
    private IReadOnlyList<ComponentRowRef>? _componentRows;

    /// <summary>The Components rows in display order (same order as the Classic section).</summary>
    internal IReadOnlyList<ComponentRowRef> ComponentRows => _componentRows ??= new[]
    {
        new ComponentRowRef("Ref", L("Mod framework"), "RE Framework", DetailRefRow, null, DetailRefStatus,
            DetailRefInfoBtn, DetailRefInstallBtn, DetailRefCogBtn, DetailRefDeleteBtn, DetailRefProgress, DetailRefMessage,
            InfoButton_Click, InstallRefButton_Click, RefCogButton_Click, UninstallRefButton_Click,
            DetailRefStatus_PointerPressed),
        new ComponentRowRef("Rs", L("Injector"), "ReShade", DetailRsRow, null, DetailRsStatus,
            DetailRsInfoBtn, DetailRsInstallBtn, DetailRsIniBtn, DetailRsDeleteBtn, DetailRsProgress, DetailRsMessage,
            InfoButton_Click, InstallRsButton_Click, RsCogButton_Click, UninstallRsButton_Click,
            DetailRsStatus_PointerPressed),
        new ComponentRowRef("Rdx", L("HDR mod"), "RenoDX", DetailRdxRow, DetailRdxLabel, DetailRdxStatus,
            DetailRdxInfoBtn, DetailRdxInstallBtn, DetailUeExtendedBtn, DetailRdxDeleteBtn, DetailRdxProgress, DetailRdxMessage,
            InfoButton_Click, InstallButton_Click, RdxCogButton_Click, UninstallButton_Click,
            DetailRdxStatus_PointerPressed),
        new ComponentRowRef("Luma", L("HDR mod"), "Luma", DetailLumaRow, DetailLumaLabel, DetailLumaStatus,
            DetailLumaInfoBtn, DetailLumaInstallBtn, DetailLumaIniBtn, DetailLumaDeleteBtn, DetailLumaProgress, DetailLumaMessage,
            InfoButton_Click, InstallLumaButton_Click, LumaCogButton_Click, UninstallLumaButton_Click,
            DetailLumaStatus_PointerPressed),
        new ComponentRowRef("DofFix", L("Recommended"), "DOF Fix", DetailDofFixRow, DetailDofFixLabel, DetailDofFixStatus,
            DetailDofFixInfoBtn, DetailDofFixInstallBtn, DetailDofFixCogBtn, DetailDofFixDeleteBtn, DetailDofFixProgress, DetailDofFixMessage,
            DofFixInfoButton_Click, InstallDofFixButton_Click, DofFixCogButton_Click, UninstallDofFixButton_Click,
            DetailDofFixStatus_PointerPressed),
        new ComponentRowRef("Ul", L("Frame limiter · choose one"), "ReLimiter", DetailUlRow, DetailUlLabel, DetailUlStatus,
            DetailUlInfoBtn, DetailUlInstallBtn, DetailUlIniBtn, DetailUlDeleteBtn, DetailUlProgress, DetailUlMessage,
            InfoButton_Click, InstallUlButton_Click, UlCogButton_Click, UninstallUlButton_Click,
            DetailUlStatus_PointerPressed),
        new ComponentRowRef("Dc", L("Frame limiter · choose one"), "Display Commander", DetailDcRow, DetailDcLabel, DetailDcStatus,
            DetailDcInfoBtn, DetailDcInstallBtn, DetailDcIniBtn, DetailDcDeleteBtn, DetailDcProgress, DetailDcMessage,
            InfoButton_Click, InstallDcButton_Click, DcCogButton_Click, UninstallDcButton_Click,
            DetailDcStatus_PointerPressed),
    };

    /// <summary>"No RenoDX mod available" note under the rows (shown by UpdateDetailComponentRows).</summary>
    internal Border NoModMessage => DetailNoModMsg;
}
