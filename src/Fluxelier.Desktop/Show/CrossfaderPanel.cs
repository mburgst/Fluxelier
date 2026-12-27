using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private static readonly ControlTarget CrossfadeTarget = new(ControlAction.Crossfade);
    private readonly Slider _crossfader = new() { Minimum = 0, Maximum = 1 };
    private readonly TextBlock _crossfadeA = Ui.Text("A", 12, StudioColors.Text, true), _crossfadeB = Ui.Text("B", 12, StudioColors.Text, true);
    private Button _crossfadeAuto = null!;
    private Control _crossfadeRow = null!;
    private Action _finishCrossfade = () => { };
    private bool _showingCrossfade;

    /// <summary>The A/B mixer of a set that uses it. Its groups, look and length are in the Show window.</summary>
    private Control BuildCrossfader()
    {
        Ui.ConfigureFader(_crossfader, "A/B crossfader");
        _finishCrossfade = GestureSlider.Connect(_engine, _crossfader, () => CrossfadeTarget, () => _updating || _showingCrossfade, "A/B crossfade");
        _crossfadeA.MaxWidth = _crossfadeB.MaxWidth = 64;
        _crossfadeAuto = Ui.WithIcon(Ui.Button("Fade to the other group", () => _engine.FadeCrossfader()), IconKind.Swap, IconRoom.IconOnly);
        _crossfadeAuto.MinHeight = 36;
        _crossfadeAuto.Padding = new Thickness(9, 4);
        AutomationProperties.SetName(_crossfadeAuto, "Fade to the other group");
        return _crossfadeRow = Ui.Columns("Auto,*,Auto,Auto", _crossfadeA, _crossfader, _crossfadeB, _crossfadeAuto);
    }

    private void RefreshCrossfader()
    {
        var show = _engine.Project.Show;
        _crossfadeRow.IsVisible = !IsPresentationSet && show.CrossfadeEnabled;
        if (!_crossfadeRow.IsVisible) return;
        _showingCrossfade = true;
        try
        {
            var value = _engine.SamplePerformance().Read(CrossfadeTarget, show.Crossfade);
            _crossfader.Value = show.Crossfade;
            _crossfadeA.Text = show.A.Name;
            _crossfadeB.Text = show.B.Name;
            _crossfadeA.Foreground = Ui.Brush(value < .999 ? StudioColors.Live : StudioColors.Muted);
            _crossfadeB.Foreground = Ui.Brush(value > .001 ? StudioColors.Live : StudioColors.Muted);
            _crossfadeAuto.Classes.Set("active", _engine.IsCrossfading);
            ToolTip.SetTip(_crossfadeAuto, $"Fade to the other group in {show.Mix.Beats:0.##} beats · {TransitionCatalog.Get(show.Mix.Style).Name}\nPress again on the way to turn around");
            ToolTip.SetTip(_crossfader, $"{show.A.Name} {1 - value:P0} · {show.B.Name} {value:P0}" + (_engine.IsDriven(CrossfadeTarget) ? "\n" + _engine.DriverStatus(CrossfadeTarget) : ""));
        }
        finally { _showingCrossfade = false; }
    }
}
