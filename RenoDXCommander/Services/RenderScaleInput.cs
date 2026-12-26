// RenderScaleInput.cs -- what typing in the DLSS section's custom render scale box applies. The box stays on the page after a
// value is applied, so it can be edited any number of times. Enter / Esc take the focus off the box, which raises LostFocus
// for the text they just handled: that one must not write to the NVIDIA profile again.
namespace RenoDXCommander.Services;

/// <param name="applied">The scale in use when the box opened (0 = Off).</param>
internal sealed class RenderScaleInput(uint applied)
{
    private string? _handledText;

    /// <summary>The scale applied last (0 = Off).</summary>
    public uint Applied { get; private set; } = applied;

    /// <summary>A typed scale (33 to 100 percent), or null when it isn't one.</summary>
    public static uint? Parse(string? text) =>
        uint.TryParse(text, out var val) && val is >= 33 and <= 100 ? val : null;

    /// <summary>Enter: the scale to apply. Anything that isn't one = Off.</summary>
    public uint Enter(string text)
    {
        _handledText = text;
        return Applied = Parse(text) ?? 0;
    }

    /// <summary>Esc: the text to put back, for the scale applied last.</summary>
    public string Cancel() => _handledText = Applied == 0 ? "" : Applied.ToString();

    /// <summary>The box lost focus: the scale to apply, or null when there's nothing new. Invalid text keeps the last one.</summary>
    public uint? Leave(string text)
    {
        if (text == _handledText) return null;
        _handledText = text;
        return Applied = Parse(text) ?? Applied;
    }
}
