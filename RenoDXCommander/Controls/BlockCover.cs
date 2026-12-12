using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace RenoDXCommander.Controls;

/// <summary>Lies over a Spotlight section while the layout is being edited: an outline that can be grabbed anywhere and focused (DetailLayoutHost.LayoutEditor.cs).</summary>
public sealed class BlockCover : ContentControl
{
    public string Key { get; }

    public BlockCover(string key)
    {
        Key = key;
        IsTabStop = true;
        UseSystemFocusVisuals = true;
        CornerRadius = new CornerRadius(16);
        HorizontalAlignment = HorizontalAlignment.Stretch;
        VerticalAlignment = VerticalAlignment.Stretch;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeAll);
    }
}
