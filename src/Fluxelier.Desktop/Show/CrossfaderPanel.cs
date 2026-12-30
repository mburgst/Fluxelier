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
        _crossfadeAuto.ContextRequested += (_, args) => { CrossfadeMenu(_engine, Learn).ShowAt(_crossfadeAuto, true); args.Handled = true; };
        _crossfader.ContextRequested += (_, args) => { CrossfadeMenu(_engine, Learn).ShowAt(_crossfader, true); args.Handled = true; };
        _crossfader.Maps(CrossfadeTarget);
        _crossfadeAuto.Maps(new ControlTarget(ControlAction.CrossfadeAuto));
        return _crossfadeRow = Ui.Columns("Auto,*,Auto,Auto", _crossfadeA, _crossfader, _crossfadeB, _crossfadeAuto);
    }

    /// <summary>Look, curve and length of the crossfader.</summary>
    internal static MenuFlyout CrossfadeMenu(MixerEngine engine, Action<ControlTarget> learn)
    {
        var mix = engine.Project.Show.Mix;
        var menu = new MenuFlyout();
        void Choices<T>(string name, IEnumerable<(T Value, string Label)> choices, T current, Func<T, CrossfadeSettings> change)
        {
            var group = new MenuItem { Header = name };
            foreach (var (value, label) in choices)
            {
                var item = Ui.MenuAction(label, () => engine.SetCrossfadeSettings(change(value)));
                item.ToggleType = MenuItemToggleType.Radio;
                item.IsChecked = Equals(value, current);
                group.Items.Add(item);
            }
            group.IsEnabled = !engine.PerformanceLocked;
            menu.Items.Add(group);
        }
        var current = TransitionCatalog.Get(mix.Style);
        var looks = new MenuItem { Header = "Look · " + current.Name, IsEnabled = !engine.PerformanceLocked };
        foreach (var family in CrossfadeSettings.Styles.GroupBy(entry => entry.Family).OrderBy(group => group.Key))
        {
            var group = new MenuItem { Header = family.Key == current.Family ? family.Key + " · " + current.Name : family.Key };
            foreach (var entry in family)
            {
                var item = Ui.MenuAction(entry.Name, () => engine.SetCrossfadeSettings(engine.Project.Show.Mix with { Style = entry.Style }));
                item.ToggleType = MenuItemToggleType.Radio;
                item.IsChecked = entry.Style == current.Style;
                ToolTip.SetTip(item, entry.Hint);
                group.Items.Add(item);
            }
            looks.Items.Add(group);
        }
        menu.Items.Add(looks);
        Choices("Curve", CrossfadeSettings.Curves, mix.Curve, curve => mix with { Curve = curve });
        Choices("Length of a fade", new[] { .5, 1, 2, 4, 8, 16, 32 }.Select(beats => (beats, $"{beats:0.##} {(beats == 1 ? "beat" : "beats")}")), mix.Beats, beats => mix with { Beats = beats });
        menu.Items.Add(new Separator());
        menu.Items.Add(Ui.MenuAction("Learn MIDI or key for the crossfader", () => learn(CrossfadeTarget)));
        menu.Items.Add(Ui.MenuAction("Learn MIDI or key for the fade", () => learn(new(ControlAction.CrossfadeAuto))));
        return menu;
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
            ToolTip.SetTip(_crossfadeAuto, $"Fade to the other group in {show.Mix.Beats:0.##} beats · {TransitionCatalog.Get(show.Mix.Style).Name}\nPress again on the way to turn around · right-click for look, curve and length");
            ToolTip.SetTip(_crossfader, $"{show.A.Name} {1 - value:P0} · {show.B.Name} {value:P0}" + (_engine.IsDriven(CrossfadeTarget) ? "\n" + _engine.DriverStatus(CrossfadeTarget) : ""));
        }
        finally { _showingCrossfade = false; }
    }
}
