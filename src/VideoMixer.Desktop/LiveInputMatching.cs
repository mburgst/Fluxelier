using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform;
using VideoMixer.Core;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

internal sealed partial class LiveInputWindow
{
    private readonly MixerEngine _engine;
    private readonly MixerProject _matchingProject;
    private readonly long _matchingLockRevision;
    private readonly Button _resetMatching;
    private readonly TextBlock _matchingStatus = Ui.Help("");
    private LiveInputCorrection _matchingSaved, _matchingDraft;
    private byte[]? _matchingLookup;
    private bool _settingMatchingSliders;

    internal Slider TemperatureSlider { get; } = new() { Minimum = -100, Maximum = 100 };
    internal Slider TintSlider { get; } = new() { Minimum = -100, Maximum = 100 };
    internal Slider ExposureSlider { get; } = new() { Minimum = -3, Maximum = 3 };
    internal Slider BlackPointSlider { get; } = new() { Minimum = -20, Maximum = 20 };
    internal Button ApplyMatchingButton { get; }

    private Control BuildMatchingPanel()
    {
        Control Parameter(Slider slider, string name, string unit, double step, string hint)
        {
            Ui.ConfigureFader(slider, name);
            slider.Height = slider.MinHeight = 40;
            slider.SmallChange = step;
            slider.LargeChange = step * 5;
            ToolTip.SetTip(slider, hint);
            AutomationProperties.SetHelpText(slider, hint);
            var value = Ui.Text("0" + unit, 12, StudioColors.Text);
            slider.PropertyChanged += (_, change) =>
            {
                if (change.Property != Slider.ValueProperty) return;
                value.Text = $"{slider.Value:0.##}{unit}";
                if (!_settingMatchingSliders) RefreshMatchingDraft();
            };
            var group = Ui.Stack(Ui.Columns("*,Auto", Ui.Text(name, 12, StudioColors.Muted), value), slider);
            group.Spacing = 0;
            return group;
        }

        var sliders = Ui.Stack(
            Parameter(TemperatureSlider, "Temperature", "%", 1, "White balance from cool to warm"),
            Parameter(TintSlider, "Tint", "%", 1, "White balance from green to magenta"),
            Parameter(ExposureSlider, "Exposure", " EV", .1, "Exposure in stops"),
            Parameter(BlackPointSlider, "Black point", "%", .5, "Negative values lift the blacks. Positive values deepen the blacks."));
        sliders.Spacing = 4;
        ApplyMatchingButton.MinHeight = _resetMatching.MinHeight = 40;
        ApplyMatchingButton.HorizontalAlignment = HorizontalAlignment.Stretch;
        AutomationProperties.SetName(ApplyMatchingButton, "Apply camera matching");
        AutomationProperties.SetName(_resetMatching, "Reset camera matching draft");
        var status = Ui.Stack(Ui.Columns("Auto,*", _resetMatching, ApplyMatchingButton), _matchingStatus);
        status.Spacing = 3;
        var panel = new Grid { RowDefinitions = new("Auto,*,Auto"), RowSpacing = 6 };
        Ui.Place(panel, Ui.Text("Camera matching", 15, bold: true), 0);
        Ui.Place(panel, Ui.InspectorScroll(sliders), 0, 1);
        Ui.Place(panel, status, 0, 2);
        return Ui.Card(panel, 8);
    }

    private bool CanEditMatching => !_closed && !_scanning && SelectedDevice is not null &&
        ReferenceEquals(_engine.Project, _matchingProject) && !_engine.PerformanceLocked &&
        _engine.PerformanceLockRevision == _matchingLockRevision;

    private void LoadMatching()
    {
        _matchingSaved = SelectedDevice is { } device ? _matchingProject.LiveInputCorrections.GetValueOrDefault(device.Id) : default;
        SetMatchingSliders(_matchingSaved);
        RefreshControls();
    }

    private void SetMatchingSliders(LiveInputCorrection correction)
    {
        _settingMatchingSliders = true;
        TemperatureSlider.Value = correction.Temperature;
        TintSlider.Value = correction.Tint;
        ExposureSlider.Value = correction.ExposureEv;
        BlackPointSlider.Value = correction.BlackPoint;
        _settingMatchingSliders = false;
        RefreshMatchingDraft();
    }

    private void RefreshMatchingDraft()
    {
        _matchingDraft = new(TemperatureSlider.Value, TintSlider.Value, ExposureSlider.Value, BlackPointSlider.Value);
        _matchingLookup = _matchingDraft == default ? null : CameraColorTransform.From(_matchingDraft).CreatePreviewLookup();
        _matchingStatus.Text = _matchingDraft == _matchingSaved ? "" : "Preview draft";
        RefreshMatchingControls();
        RefreshFrame();
    }

    private void RefreshMatchingControls()
    {
        var enabled = CanEditMatching;
        TemperatureSlider.IsEnabled = TintSlider.IsEnabled = ExposureSlider.IsEnabled = BlackPointSlider.IsEnabled = enabled;
        _resetMatching.IsEnabled = enabled && _matchingDraft != default;
        ApplyMatchingButton.IsEnabled = enabled && _matchingDraft != _matchingSaved;
    }

    private void ApplyMatching()
    {
        if (!CanEditMatching || SelectedDevice is not { } device) return;
        if (!_engine.ApplyLiveInputCorrection(_matchingProject, device.Id, _matchingSaved, _matchingDraft))
        {
            _matchingStatus.Text = "Camera settings changed. Select the input again to edit.";
            return;
        }
        _matchingSaved = _matchingDraft;
        _matchingStatus.Text = "Applied to this input";
        RefreshMatchingControls();
    }

    private unsafe void CopyMatchingPreview(VideoFrame frame, ILockedFramebuffer buffer)
    {
        var rowBytes = frame.Width * 4;
        var lookup = _matchingLookup;
        for (var row = 0; row < frame.Height; row++)
        {
            var source = frame.Pixels.AsSpan(row * rowBytes, rowBytes);
            var destination = new Span<byte>((void*)(buffer.Address + row * buffer.RowBytes), rowBytes);
            CameraColorTransform.CopyPreviewRow(source, destination, lookup);
        }
    }
}
