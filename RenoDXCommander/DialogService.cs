using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using Windows.Foundation;

namespace RenoDXCommander;

/// <summary>
/// Core scaffolding for DialogService: constructor, shared fields, and helper methods.
/// Update/patch-notes dialogs live in DialogService.Update.cs;
/// game-specific dialogs live in DialogService.Game.cs.
/// </summary>
public partial class DialogService
{
    private readonly MainWindow _window;
    private readonly DispatcherQueue _dispatcherQueue;
    private readonly IUpdateService _updateService;
    private readonly IOptiScalerWikiService _optiScalerWikiService;
    private readonly IHdrDatabaseService _hdrDatabaseService;

    private static readonly string PatchNotesDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "RHI");

    public DialogService(MainWindow window)
    {
        _window = window;
        _dispatcherQueue = window.DispatcherQueue;
        _updateService = App.Services.GetRequiredService<IUpdateService>();
        _optiScalerWikiService = App.Services.GetRequiredService<IOptiScalerWikiService>();
        _hdrDatabaseService = App.Services.GetRequiredService<IHdrDatabaseService>();
    }

    private MainViewModel ViewModel => _window.ViewModel;

    /// <summary>Looks up a SolidColorBrush from the merged theme resource dictionaries.</summary>
    private static SolidColorBrush Brush(string key) =>
        (SolidColorBrush)Application.Current.Resources[key];

    // ── Helpers ──────────────────────────────────────────────────────────────────

    private static GameCardViewModel? GetCardFromSender(object sender) => sender switch
    {
        Button btn          when btn.Tag  is GameCardViewModel c => c,
        MenuFlyoutItem item when item.Tag is GameCardViewModel c => c,
        _ => null
    };

    // ── Safe dialog guard ────────────────────────────────────────────────────────
    // WinUI3 only allows one ContentDialog open at a time. A second ShowAsync()
    // throws a COMException, and if that's in an async-void handler the exception
    // can leave callers with inconsistent modal state. Ownership includes the
    // closing animation, not just the calls to ShowAsync and Hide.

    private static readonly DialogCoordinator _dialogs = new();

    /// <summary>
    /// Shows a <see cref="ContentDialog"/> safely. Waits up to ten seconds for
    /// another dialog to finish, then returns <see cref="ContentDialogResult.None"/>
    /// on timeout or shutdown (treated as "cancelled" by callers).
    /// Every <c>ContentDialog.ShowAsync()</c> in the app should go through this.
    /// </summary>
    public static async Task<ContentDialogResult> ShowSafeAsync(ContentDialog dialog)
    {
        // Dismissible dialogs (those with a Close button, i.e. Esc-closeable — never progress dialogs)
        // also close on Mouse4 Back anywhere in the window or clicking outside the dialog box (issue #208).
        var attached = new List<(UIElement Element, PointerEventHandler Handler)>();
        TypedEventHandler<ContentDialog, ContentDialogOpenedEventArgs>? openedHandler = null;
        if (!string.IsNullOrEmpty(dialog.CloseButtonText))
        {
            bool dismissed = false;
            void Attach(UIElement? target)
            {
                if (target == null || attached.Any(a => ReferenceEquals(a.Element, target))) return;
                PointerEventHandler h = (_, e) =>
                {
                    if (dismissed) return;
                    if (TryDismissDialogOnPointer(dialog, e)) dismissed = true;
                };
                target.AddHandler(UIElement.PointerPressedEvent, h, handledEventsToo: true);
                attached.Add((target, h));
            }

            Attach(dialog);
            openedHandler = (_, _) =>
            {
                // In WinUI 3, ContentDialog's dimmed smoke layer is a sibling in PopupRoot (not inside
                // dialog or another Popup), so clicks outside the dialog never reach dialog itself.
                // Attaching to the topmost visual ancestor (PopupRoot / RootVisual) and XamlRoot.Content
                // catches both outside clicks and Mouse4 Back anywhere in the window.
                Attach(TopVisualAncestor(dialog));
                Attach(dialog.XamlRoot?.Content);
            };
            dialog.Opened += openedHandler;
        }
        try
        {
            DialogLook.Apply(dialog);
            Task<ContentDialogResult>? result = null;
            await using var session = await _dialogs.OpenAsync(
                () => result = dialog.ShowAsync().AsTask(), dialog.Hide, TimeSpan.FromSeconds(10));
            if (session == null) return ContentDialogResult.None;
            await session.Completion;
            return await result!;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DialogService.ShowSafeAsync] Dialog failed — {ex.Message}");
            return ContentDialogResult.None;
        }
        finally
        {
            if (openedHandler != null)
                dialog.Opened -= openedHandler;
            foreach (var (el, h) in attached)
                el.RemoveHandler(UIElement.PointerPressedEvent, h);
        }
    }

    private static bool TryDismissDialogOnPointer(ContentDialog dialog, PointerRoutedEventArgs e)
    {
        try
        {
            if (dialog.XamlRoot == null || HasPopupAboveDialog(dialog)) return false;
            var props = e.GetCurrentPoint(null).Properties;
            if (props.IsXButton1Pressed)
            {
                e.Handled = true;
                dialog.Hide();
                return true;
            }
            if (props.IsLeftButtonPressed)
            {
                var box = FindNamedChild(dialog, "BackgroundElement") as FrameworkElement ?? dialog;
                if (box.ActualWidth > 0 && box.ActualHeight > 0)
                {
                    var pt = e.GetCurrentPoint(box).Position;
                    if (pt.X < 0 || pt.Y < 0 || pt.X > box.ActualWidth || pt.Y > box.ActualHeight)
                    {
                        e.Handled = true;
                        dialog.Hide();
                        return true;
                    }
                }
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            CrashReporter.Log($"[DialogService.TryDismissDialogOnPointer] {ex.Message}");
        }
        return false;
    }

    private static UIElement? TopVisualAncestor(DependencyObject node)
    {
        UIElement? top = node as UIElement;
        DependencyObject? cur = VisualTreeHelper.GetParent(node);
        while (cur != null)
        {
            if (cur is UIElement el) top = el;
            cur = VisualTreeHelper.GetParent(cur);
        }
        return top;
    }

    /// <summary>True when a ComboBox dropdown, MenuFlyout or other popup is open above <paramref name="dialog"/> in Z-order.</summary>
    private static bool HasPopupAboveDialog(ContentDialog dialog)
    {
        if (dialog.XamlRoot == null) return false;
        // GetOpenPopupsForXamlRoot is ordered topmost-first; stop as soon as we reach dialog's own popup
        // so the smoke-layer popup behind it is ignored.
        foreach (var p in VisualTreeHelper.GetOpenPopupsForXamlRoot(dialog.XamlRoot))
        {
            if (!p.IsOpen || p.Child == null || p.Child is ToolTip) continue;
            if (ReferenceEquals(p.Child, dialog) || IsDescendantOf(dialog, p.Child)) return false;
            if (p.IsHitTestVisible && p.Child.IsHitTestVisible) return true;
        }
        return false;
    }

    private static DependencyObject? FindNamedChild(DependencyObject root, string name)
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is FrameworkElement fe && string.Equals(fe.Name, name, StringComparison.Ordinal))
                return fe;
            if (FindNamedChild(child, name) is { } found) return found;
        }
        return null;
    }

    private static bool IsDescendantOf(DependencyObject node, DependencyObject ancestor)
    {
        DependencyObject? cur = node;
        while (cur != null)
        {
            if (ReferenceEquals(cur, ancestor)) return true;
            cur = VisualTreeHelper.GetParent(cur);
        }
        return false;
    }

    /// <summary>
    /// Opens a progress dialog. Dispose the returned session with await using;
    /// disposal hides the dialog and waits for WinUI to remove its modal overlay.
    /// </summary>
    internal static async Task<DialogSession?> ShowProgressAsync(ContentDialog dialog, int timeoutSeconds = 15)
    {
        try
        {
            DialogLook.Apply(dialog);
            return await _dialogs.OpenAsync(() => dialog.ShowAsync().AsTask(), dialog.Hide,
                TimeSpan.FromSeconds(timeoutSeconds));
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DialogService.ShowProgressAsync] Dialog failed — {ex.Message}");
            return null;
        }
    }

    public static bool IsDialogOpen => _dialogs.IsOpen;
    internal static void Stop() => _dialogs.Stop();
}
