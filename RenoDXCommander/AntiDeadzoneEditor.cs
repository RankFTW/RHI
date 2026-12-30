using System.IO;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

/// <summary>One editor for the Extras cog, Settings defaults, and the running game's overlay. A null folder edits an in-memory draft.</summary>
internal sealed class AntiDeadzoneEditor
{
    private static readonly string[] Shapes = ["circle", "square", "cross"];
    private readonly string? _folder;
    private readonly Action<StickSettings>? _onChanged;
    private readonly ToggleSwitch _enabled;
    private readonly ComboBox _shape;
    private readonly Slider _left, _leftBuffer, _right, _rightBuffer;
    private readonly TextBlock _error = new() { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
    private bool _saving;
    private bool _syncing;
    private StickSettings? _pending;
    internal StackPanel Body { get; } = new() { Spacing = 6 };
    internal StickSettings Value { get; private set; }

    internal AntiDeadzoneEditor(StickSettings initial, string? folder, Action<StickSettings>? onChanged = null, bool showEnabledToggle = true)
    {
        Value = initial;
        _folder = folder;
        _onChanged = onChanged;
        _enabled = new ToggleSwitch { Header = AntiDeadzoneService.Name, IsOn = initial.Enabled };
        if (showEnabledToggle) Body.Children.Add(_enabled);
        _shape = CogDialog.MakeCombo([L("Circle"), L("Square"), L("Cross")], Math.Max(0, Array.IndexOf(Shapes, initial.Shape)));
        _shape.Header = L("Deadzone shape");
        Body.Children.Add(_shape);
        _left = AddSlider(L("Left stick anti-deadzone"), initial.Left);
        _leftBuffer = AddSlider(L("Left stick buffer"), initial.LeftBuffer);
        _right = AddSlider(L("Right stick anti-deadzone"), initial.Right);
        _rightBuffer = AddSlider(L("Right stick buffer"), initial.RightBuffer);
        var reset = new Button { Content = L("Reset to defaults") };
        Body.Children.Add(reset);
        Body.Children.Add(_error);

        Slider AddSlider(string label, double value)
        {
            var slider = new Slider { Minimum = 0, Maximum = 100, StepFrequency = 0.5, Value = value,
                HorizontalAlignment = HorizontalAlignment.Stretch, Header = $"{label}  {value:0.##}%" };
            AutomationProperties.SetName(slider, label);
            Body.Children.Add(slider);
            slider.ValueChanged += (_, e) => slider.Header = $"{label}  {e.NewValue:0.##}%";
            return slider;
        }

        void Changed()
        {
            if (_syncing || _shape.SelectedIndex < 0) return;
            var next = new StickSettings(_enabled.IsOn, Shapes[_shape.SelectedIndex], _left.Value, _leftBuffer.Value, _right.Value, _rightBuffer.Value);
            if (next == Value) return;
            Value = next;
            _onChanged?.Invoke(next);
            if (_folder == null) return;
            _pending = next;
            if (!_saving) _ = FlushAsync();
        }

        _enabled.Toggled += (_, _) => Changed();
        _shape.SelectionChanged += (_, _) => Changed();
        foreach (var s in new[] { _left, _leftBuffer, _right, _rightBuffer }) s.ValueChanged += (_, _) => Changed();
        reset.Click += (_, _) =>
        {
            _syncing = true;
            _enabled.IsOn = true;
            _shape.SelectedIndex = 0;
            _left.Value = _leftBuffer.Value = _right.Value = _rightBuffer.Value = 0;
            _syncing = false;
            Changed();
        };
    }

    internal void SetValue(StickSettings value)
    {
        if (value == Value) return;
        _syncing = true;
        Value = value;
        _enabled.IsOn = value.Enabled;
        _shape.SelectedIndex = Math.Max(0, Array.IndexOf(Shapes, value.Shape));
        _left.Value = value.Left;
        _leftBuffer.Value = value.LeftBuffer;
        _right.Value = value.Right;
        _rightBuffer.Value = value.RightBuffer;
        _syncing = false;
    }

    // Preserve the last drag position even when the user closes the overlay immediately.
    private async Task FlushAsync()
    {
        _saving = true;
        try
        {
            while (_pending is { } next)
            {
                _pending = null;
                await Task.Run(() => AntiDeadzoneService.Save(_folder!, _ => next));
                _error.Visibility = Visibility.Collapsed;
                if (_pending != null) await Task.Delay(30);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            CrashReporter.Log($"[AntiDeadzoneEditor.Save] {ex.Message}");
            _error.Text = ex.Message;
            _error.Visibility = Visibility.Visible;
        }
        finally { _saving = false; }
    }
}
