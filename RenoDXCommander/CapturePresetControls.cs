using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

// Both capture panels edit the same settings. Refresh once after a batch of changes,
// without treating programmatic selections as user edits or restarting replay again.
internal sealed class CapturePresetControls
{
    public bool Updating { get; private set; }

    public void Attach(SettingsViewModel st, ComboBox preset, TextBlock summary,
        ComboBox codec, ComboBox hdr, ComboBox range, ComboBox fps, ComboBox resolution,
        ComboBox bitrate, ComboBox audio, Action refreshStatus)
    {
        var dispatcher = preset.DispatcherQueue;
        bool queued = false;
        void Refresh()
        {
            queued = false;
            Updating = true;
            try
            {
                preset.SelectedIndex = Array.IndexOf(CapturePresets.Names, st.CapturePreset);
                summary.Text = CapturePresets.Description(st.CapturePreset, st.CaptureBitrateMbps);
                codec.SelectedIndex = st.CaptureCodec switch { CaptureProtocol.CodecAv1 => 1, CaptureProtocol.CodecH264 => 2, _ => 0 };
                hdr.SelectedIndex = st.CaptureHdrMode switch { CaptureProtocol.HdrTonemap => 1, CaptureProtocol.HdrSdr => 2, _ => 0 };
                range.SelectedIndex = st.CaptureColorRange == CaptureProtocol.RangeFull ? 1 : 0;
                fps.SelectedIndex = st.CaptureFps switch { 30 => 0, 120 => 2, _ => 1 };
                resolution.SelectedIndex = st.CaptureMaxHeight switch { 1440 => 1, 1080 => 2, _ => 0 };
                bitrate.SelectedIndex = Array.IndexOf(CapturePresets.Bitrates, st.CaptureBitrateMbps);
                audio.SelectedIndex = st.CaptureAudioQuality switch { CaptureProtocol.AudioAac128 => 0, CaptureProtocol.AudioFlac => 2, _ => 1 };
                refreshStatus();
            }
            finally { Updating = false; }
        }

        void Changed(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (queued || e.PropertyName is not (nameof(st.CapturePreset) or nameof(st.CaptureCodec)
                or nameof(st.CaptureHdrMode) or nameof(st.CaptureColorRange) or nameof(st.CaptureFps)
                or nameof(st.CaptureMaxHeight) or nameof(st.CaptureBitrateMbps) or nameof(st.CaptureAudioQuality))) return;
            queued = dispatcher.TryEnqueue(Refresh);
        }

        preset.Loaded += (_, _) =>
        {
            st.PropertyChanged += Changed;
            Refresh();
        };
        preset.Unloaded += (_, _) => st.PropertyChanged -= Changed;
    }
}
