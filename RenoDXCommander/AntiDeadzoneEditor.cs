using System.IO;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

/// <summary>One editor for the Extras cog and the running game's overlay. A null folder edits an install draft.</summary>
internal sealed class AntiDeadzoneEditor
{
    private readonly string? _folder;
    private readonly TextBlock _error = new() { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
    private bool _saving;
    private StickSettings? _pending;
    internal StackPanel Body { get; } = new() { Spacing = 6 };
    internal StickSettings Value { get; private set; }

    internal AntiDeadzoneEditor(StickSettings initial, string? folder)
    {
        Value = initial;
        _folder = folder;
        var enabled = new ToggleSwitch { Header = AntiDeadzoneService.Name, IsOn = initial.Enabled };
        Body.Children.Add(enabled);
        string[] shapes = ["circle", "square", "cross"];
        var shape = CogDialog.MakeCombo([L("Circle"), L("Square"), L("Cross")], Array.IndexOf(shapes, initial.Shape));
        shape.Header = L("Deadzone shape");
        Body.Children.Add(shape);
        bool resetting = false;
        var left = AddSlider(L("Left stick anti-deadzone"), initial.Left);
        var leftBuffer = AddSlider(L("Left stick buffer"), initial.LeftBuffer);
        var right = AddSlider(L("Right stick anti-deadzone"), initial.Right);
        var rightBuffer = AddSlider(L("Right stick buffer"), initial.RightBuffer);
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
            if (resetting || shape.SelectedIndex < 0) return;
            var next = new StickSettings(enabled.IsOn, shapes[shape.SelectedIndex], left.Value, leftBuffer.Value, right.Value, rightBuffer.Value);
            if (next == Value) return;
            Value = next;
            if (_folder == null) return;
            _pending = next;
            if (!_saving) _ = FlushAsync();
        }

        enabled.Toggled += (_, _) => Changed();
        shape.SelectionChanged += (_, _) => Changed();
        foreach (var s in new[] { left, leftBuffer, right, rightBuffer }) s.ValueChanged += (_, _) => Changed();
        reset.Click += (_, _) =>
        {
            resetting = true;
            enabled.IsOn = true;
            shape.SelectedIndex = 0;
            left.Value = leftBuffer.Value = right.Value = rightBuffer.Value = 0;
            resetting = false;
            Changed();
        };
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
