// MainWindow.EscapeKey.cs -- Esc closes what's open on the game page that isn't a dialog (dialogs already close
// on Esc themselves): a component's / the game's ⚙ settings shown in place (Tabs) or in the Spotlight panel,
// then the Spotlight slide-in panel itself. One step per press, like the controller's B.
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    /// <summary>Called once from the constructor: listens on the window's root for Esc nothing else handled.</summary>
    private void SetUpEscapeKey()
    {
        // Added on the original root: a scaling Canvas wrapped round it later still lets the event bubble here
        if (Content is UIElement root)
            root.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler(Root_EscapeKeyDown), handledEventsToo: false);
    }

    private void Root_EscapeKeyDown(object sender, KeyRoutedEventArgs e)
    {
        try
        {
            if (e.Key != Windows.System.VirtualKey.Escape) return;
            if (ViewModel.CurrentPage != AppPage.GameView) return;
            // Open drop-downs, menus and flyouts close on Esc by themselves
            if (Content?.XamlRoot is not { } xamlRoot || TopPopup(xamlRoot, null) != null) return;

            var layout = _detailPanelBuilder.Layout;
            if (layout.IsCogOpen)
            {
                bool inPanel = layout.IsCogInPanel;
                var anchor = layout.InlineCogAnchor;
                layout.CloseCog(ContentDialogResult.None);
                e.Handled = true;
                AfterLayout(() =>
                {
                    if (inPanel) { if (layout.FirstInPanel() is Control first) first.Focus(FocusState.Keyboard); }
                    else if (anchor is { IsLoaded: true }) anchor.Focus(FocusState.Keyboard);
                });
                return;
            }
            if (layout.IsPanelOpen)
            {
                var key = layout.PanelKey;
                layout.ClosePanel();
                e.Handled = true;
                AfterLayout(() => layout.SpotTileFor(key)?.Focus(FocusState.Keyboard));
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            CrashReporter.Log($"[MainWindow.Root_EscapeKeyDown] {ex.Message}");
        }
    }
}
