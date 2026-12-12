// MainWindow.EscapeKey.cs -- Esc closes what's open on the game page that isn't a dialog (dialogs already close
// on Esc themselves): a component's / the game's ⚙ settings shown in place (Tabs) or in the Spotlight panel,
// then the Spotlight slide-in panel itself; while Spotlight's layout is edited, the move in progress, then editing. One step per press, like the controller's B.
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
        if (e.Key != Windows.System.VirtualKey.Escape) return;
        if (CloseInPageLayer()) e.Handled = true;
    }

    /// <summary>
    /// Closes one thing open on the game page that isn't a dialog: the embedded ⚙, else the Spotlight panel.
    /// Returns false when nothing was open (or a drop-down / menu / dialog is, which closes itself).
    /// Shared by Esc and the mouse back button (MainWindow.NavHistory.cs).
    /// </summary>
    private bool CloseInPageLayer()
    {
        try
        {
            if (ViewModel.CurrentPage != AppPage.GameView) return false;
            // Open drop-downs, menus and flyouts close on Esc by themselves
            if (Content?.XamlRoot is not { } xamlRoot || TopPopup(xamlRoot, null) != null) return false;

            var layout = _detailPanelBuilder.Layout;
            if (layout.IsEditing) { layout.EditBack(); return true; }
            if (layout.IsCogOpen)
            {
                bool inPanel = layout.IsCogInPanel;
                var anchor = layout.InlineCogAnchor;
                layout.CloseCog(ContentDialogResult.None);
                AfterLayout(() =>
                {
                    if (inPanel) { if (layout.FirstInPanel() is Control first) first.Focus(FocusState.Keyboard); }
                    else if (anchor is { IsLoaded: true }) anchor.Focus(FocusState.Keyboard);
                });
                return true;
            }
            if (layout.IsPanelOpen)
            {
                var key = layout.PanelKey;
                layout.ClosePanel();
                AfterLayout(() => layout.SpotTileFor(key)?.Focus(FocusState.Keyboard));
                return true;
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            CrashReporter.Log($"[MainWindow.CloseInPageLayer] {ex.Message}");
        }
        return false;
    }
}
