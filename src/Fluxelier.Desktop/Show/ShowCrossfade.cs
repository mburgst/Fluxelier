using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

internal sealed partial class ShowWindow
{
    private static readonly ControlTarget CrossfadeTarget = new(ControlAction.Crossfade);
    private readonly ComboBox _mixStyle = new() { ItemsSource = CrossfadeSettings.Styles.Select(entry => entry.Name).ToArray(), HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 40 };
    private readonly ComboBox _mixCurve = new() { ItemsSource = CrossfadeSettings.Curves.Select(entry => entry.Name).ToArray(), HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 40 };
    private readonly NumericUpDown _mixBeats = new() { Minimum = (decimal)CrossfadeSettings.ShortestFade, Maximum = (decimal)CrossfadeSettings.LongestFade, Increment = 1, FormatString = "0.##", MinHeight = 40 };
    private Button _fadeOver = null!, _resumeMix = null!;
    private Action _finishCrossfade = () => { };

    /// <summary>The crossfader with its look, its curve and the fade that runs by itself.</summary>
    private Control BuildCrossfade(List<Control> editing)
    {
        Ui.ConfigureFader(Crossfader, "A/B crossfader");
        _finishCrossfade = GestureSlider.Connect(_engine, Crossfader, () => CrossfadeTarget, () => _refreshing, "A/B crossfade");
        AutomationProperties.SetName(_mixStyle, "Look of the crossfade");
        AutomationProperties.SetName(_mixCurve, "Curve of the crossfade");
        AutomationProperties.SetName(_mixBeats, "Length of a fade in beats");
        ToolTip.SetTip(_mixCurve, "The curve “Both full in the middle” adds both pictures and works with the look Dissolve");
        void Apply()
        {
            if (_refreshing || _mixStyle.SelectedIndex < 0 || _mixCurve.SelectedIndex < 0 || _mixBeats.Value is not { } beats) return;
            _engine.SetCrossfadeSettings(new(CrossfadeSettings.Styles[_mixStyle.SelectedIndex].Style, CrossfadeSettings.Curves[_mixCurve.SelectedIndex].Curve, (double)beats));
        }
        _mixStyle.SelectionChanged += (_, _) => Apply();
        _mixCurve.SelectionChanged += (_, _) => Apply();
        _mixBeats.ValueChanged += (_, _) => Apply();
        _fadeOver = Ui.WithIcon(Button("Fade over", () => _engine.FadeCrossfader()), IconKind.Swap);
        ToolTip.SetTip(_fadeOver, "Moves the crossfader to the other group by itself. Press again on the way to turn around.");
        _resumeMix = Button("Let it move again", () => _engine.ResumeDriver(CrossfadeTarget));
        var learn = Button("Learn MIDI or key", () => { if (!_engine.PerformanceLocked) _learn(CrossfadeTarget); });
        editing.AddRange([_mixStyle, _mixCurve, _mixBeats, learn]);
        var settings = Ui.Columns("*,*,130", Ui.Field("Look", _mixStyle), Ui.Field("Curve", _mixCurve), Ui.Field("Fade · beats", _mixBeats));
        return Ui.Stack(Crossfader, _mixValue, Ui.Row(_fadeOver, learn, _resumeMix), settings);
    }

    private void RefreshCrossfade()
    {
        var show = _project.Show;
        var mix = show.Mix;
        _enabled.IsChecked = show.CrossfadeEnabled;
        Crossfader.Value = show.Crossfade;
        _mixStyle.SelectedIndex = CrossfadeSettings.Styles.ToList().FindIndex(entry => entry.Style == mix.Style);
        _mixCurve.SelectedIndex = CrossfadeSettings.Curves.ToList().FindIndex(entry => entry.Curve == mix.Curve);
        if (!_mixBeats.IsKeyboardFocusWithin) _mixBeats.Value = (decimal)mix.Beats;
        _fadeOver.IsEnabled = show.CrossfadeEnabled;
        _fadeOver.Classes.Set("active", _engine.IsCrossfading);
        _resumeMix.IsVisible = _engine.IsManual(CrossfadeTarget);
        var effective = _engine.SamplePerformance().Read(CrossfadeTarget, show.Crossfade);
        var status = _engine.DriverStatus(CrossfadeTarget);
        _mixValue.Text = $"{show.A.Name} {1 - effective:P0} · {show.B.Name} {effective:P0}" + (status == "Manual" ? "" : " · " + status);
    }
}
