using System.Collections.Immutable;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

/// <summary>What moves one parameter. Every change applies at once and can be undone.</summary>
internal sealed class AnimatePanel : StackPanel
{
    internal enum Mover { Hand, Wave, Curve, Sound, Clip, Macro }
    private sealed record Choice<T>(T Value, string Name) { public override string ToString() => Name; }

    private static readonly Choice<ModulationWave>[] Waves =
    [
        new(ModulationWave.Sine, "Smooth, up and down"), new(ModulationWave.Triangle, "Even, up and down"), new(ModulationWave.Saw, "Rising, then back"),
        new(ModulationWave.Square, "On and off"), new(ModulationWave.Random, "Random steps"), new(ModulationWave.Drift, "Random drift")
    ];
    private static readonly Choice<ModulationWave>[] ClipWaves =
    [
        new(ModulationWave.Saw, "From start to end"), new(ModulationWave.Triangle, "There and back"), new(ModulationWave.Sine, "There and back, smooth"), new(ModulationWave.Square, "First half, second half")
    ];
    private static readonly Choice<SoundBand>[] Bands =
    [
        new(SoundBand.Level, "Whole sound"), new(SoundBand.Bass, "Bass · 40–240 Hz"), new(SoundBand.Mids, "Mids · 240–2600 Hz"), new(SoundBand.Highs, "Highs · above 2.6 kHz"),
        new(SoundBand.Sub, "Sub · 20–60 Hz"), new(SoundBand.Kick, "Kick · 60–120 Hz"), new(SoundBand.LowMids, "Low mids · 120–350 Hz"), new(SoundBand.Voice, "Voice · 350–1200 Hz"),
        new(SoundBand.HighMids, "High mids · 1.2–3 kHz"), new(SoundBand.Presence, "Presence · 3–6.5 kHz"), new(SoundBand.Air, "Air · above 6.5 kHz")
    ];

    private readonly MixerEngine _engine;
    private readonly ControlTarget _target;
    private readonly MixerProject _project;
    private readonly Func<double, string> _format;
    private readonly string _mergeKey;
    private readonly SegmentBar _mover = new("Off", "Wave", "Curve", "Sound", "Clip", "Macro");
    private readonly ComboBox _wave = Box("Shape"), _band = Box("Frequencies"), _macro = Box("Macro"), _unit = Box("Unit");
    private readonly ShapeEditor _shape = new();
    private readonly CheckBox _steps = new() { Content = "Steps", MinHeight = 36 };
    private readonly NumericUpDown _length = new() { Minimum = .125m, Maximum = 128, Increment = 1, FormatString = "0.###", MinHeight = 40, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBlock _lengthLabel = Ui.Text("Length", 12, StudioColors.Muted), _now = Ui.Text("", 13, StudioColors.Live, true), _hint = Ui.Help("");
    private readonly ValueBar _from, _to, _phase = new("Offset") { DefaultValue = 0 };
    private readonly StackPanel _range;
    private readonly Control _waveRow, _shapeRow, _bandRow, _macroRow, _lengthRow;
    private readonly Button _resume, _listen;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(66) };
    private ImmutableArray<double> _points = ParameterDriver.Ramp;
    private bool _showing;

    /// <summary>The panel that is open now. There is never more than one.</summary>
    internal static AnimatePanel? Current { get; private set; }
    internal event Action? CloseRequested;
    internal void Close() => CloseRequested?.Invoke();
    internal SegmentBar Movers => _mover;
    internal ComboBox BandBox => _band;
    internal Button ResumeButton => _resume;
    internal decimal? Length => _length.Value;
    internal ShapeEditor Shape => _shape;

    /// <param name="format">Shows a value from 0 to 1 in the unit of the parameter.</param>
    internal AnimatePanel(MixerEngine engine, ControlTarget target, string name, Func<double, string> format, Action openAudio, Action? openPerform)
    {
        (_engine, _project, _target, _format) = (engine, engine.Project, PerformanceTargets.Canonical(target), format);
        _mergeKey = $"driver:{_target}";
        Spacing = 7;
        Width = 312;
        AutomationProperties.SetName(_mover, "Moved by");
        // Master and the A/B groups play several clips at once.
        _mover[(int)Mover.Clip].IsVisible = engine.LayerOf(_target) is not null;
        (_from, _to) = (new ValueBar("From", format), new ValueBar("To", format));
        AutomationProperties.SetName(_from, "From");
        AutomationProperties.SetName(_to, "To");
        AutomationProperties.SetName(_phase, "Offset");
        _band.ItemsSource = Bands;
        _macro.ItemsSource = engine.Project.Performance.Macros.Select(macro => new Choice<Guid>(macro.Id, macro.Name)).ToArray();

        _waveRow = Row("Shape", _wave);
        _bandRow = Row("Hears", _band);
        _macroRow = Row("Macro", _macro);
        _steps.VerticalAlignment = VerticalAlignment.Center;
        _shapeRow = Ui.Stack(_shape, _steps);
        ((StackPanel)_shapeRow).Spacing = 2;
        _lengthRow = Ui.Columns("64,*,112", _lengthLabel, _length, _unit);
        _range = Ui.Stack(_from, _to);
        _range.Spacing = 4;
        _resume = Ui.Button("Move it again", () => _engine.ResumeDriver(_target), "small");
        ToolTip.SetTip(_resume, "The parameter was moved by hand. This gives it back.");
        _listen = Ui.Button("Choose a sound input…", openAudio, "small");
        var more = Ui.Button("More in Perform…", () => openPerform?.Invoke(), "small");
        more.IsVisible = openPerform is not null;
        _resume.MinHeight = _listen.MinHeight = more.MinHeight = 36;
        var title = Ui.Text(name, 14, bold: true);
        _now.HorizontalAlignment = HorizontalAlignment.Right;
        foreach (var child in new Control[] { Ui.Columns("*,Auto", title, _now), _mover, _waveRow, _shapeRow, _bandRow, _macroRow, _lengthRow, _phase, _range, _hint, _listen, _resume, more })
            Children.Add(child);

        _mover.Chosen += choice => { Start((Mover)choice); Load(); };
        foreach (var box in new[] { _wave, _band, _macro }) box.SelectionChanged += (_, _) => Apply();
        _unit.SelectionChanged += (_, _) => ChangeUnit();
        _steps.IsCheckedChanged += (_, _) => Apply();
        _length.ValueChanged += (_, _) => Apply();
        foreach (var bar in new[] { _from, _to, _phase })
        {
            bar.PropertyChanged += (_, change) => { if (change.Property == Slider.ValueProperty) Apply(); };
            bar.Finished += _engine.EndEditGroup;
        }
        _shape.Changed += points => { _points = points; Apply(); };
        _timer.Tick += (_, _) => ShowNow();
        AttachedToVisualTree += (_, _) => { Current = this; _engine.Changed += Follow; Load(); _timer.Start(); };
        DetachedFromVisualTree += (_, _) => { if (ReferenceEquals(Current, this)) Current = null; _engine.Changed -= Follow; _timer.Stop(); };
    }

    private static ComboBox Box(string name)
    {
        var box = new ComboBox { MinHeight = 40, HorizontalAlignment = HorizontalAlignment.Stretch, MaxDropDownHeight = 420 };
        AutomationProperties.SetName(box, name);
        return box;
    }

    private static Grid Row(string label, Control input) => Ui.Columns("64,*", Ui.Text(label, 12, StudioColors.Muted), input);

    private static T Chosen<T>(ComboBox box, T fallback) => box.SelectedItem is Choice<T> choice ? choice.Value : fallback;
    private static void Choose<T>(ComboBox box, T value) => box.SelectedItem = box.ItemsSource?.OfType<Choice<T>>().FirstOrDefault(choice => Equals(choice.Value, value));

    private bool IsCurrent => ReferenceEquals(_project, _engine.Project);
    private double Base => IsCurrent && PerformanceTargets.Read(_project, _target) is { } value ? value : 0;

    private void Follow(ChangeKind kind)
    {
        if (kind is ChangeKind.Performance or ChangeKind.Structure or ChangeKind.Effects) Load();
    }

    private void Load()
    {
        var (macro, binding, driver) = IsCurrent ? _engine.ReadDriver(_target) : default;
        var mover = macro is not null ? Mover.Macro : driver is null ? Mover.Hand : driver.Clock == ModulationClock.Sound ? Mover.Sound
            : driver.Wave is ModulationWave.Curve or ModulationWave.Steps ? Mover.Curve : driver.Clock == ModulationClock.Clip ? Mover.Clip : Mover.Wave;
        _showing = true;
        try
        {
            _mover.SelectedIndex = (int)mover;
            _wave.ItemsSource = mover == Mover.Clip ? ClipWaves : Waves;
            Choose(_wave, driver?.Wave ?? ModulationWave.Sine);
            Choose(_band, driver?.Band ?? SoundBand.Bass);
            if (macro is { } id) Choose(_macro, id);
            var units = new List<Choice<ModulationClock>> { new(ModulationClock.Beats, "beats"), new(ModulationClock.Seconds, "seconds") };
            if (mover == Mover.Curve && _engine.LayerOf(_target) is not null) units.Add(new(ModulationClock.Clip, "per clip"));
            var clock = driver?.Clock ?? ModulationClock.Beats;
            if (mover is Mover.Wave or Mover.Curve)
            {
                _unit.ItemsSource = units;
                Choose(_unit, clock);
            }
            // In a clip, whole repeats are easier to read than shares of its length.
            var repeats = clock == ModulationClock.Clip;
            _lengthLabel.Text = repeats ? "Repeats" : "Length";
            AutomationProperties.SetName(_length, repeats ? "Repeats per clip" : "Length of a cycle");
            (_length.Minimum, _length.Maximum, _length.Increment) = repeats ? (1, 16, 1) : (.125m, 128, clock == ModulationClock.Beats ? 1 : .5m);
            if (driver is not null && !_length.IsKeyboardFocusWithin) _length.Value = (decimal)Math.Round(repeats ? 1 / driver.Period : driver.Period, 3);
            _points = driver?.Shape ?? _points;
            _steps.IsChecked = driver?.Wave == ModulationWave.Steps;
            _shape.Show(_points, driver?.Wave == ModulationWave.Steps);
            _phase.Value = driver?.Phase ?? 0;
            _from.Value = driver?.From ?? binding?.From ?? 0;
            _to.Value = driver?.To ?? binding?.To ?? 1;
            _unit.IsVisible = mover is Mover.Wave or Mover.Curve;
            _waveRow.IsVisible = mover is Mover.Wave or Mover.Clip;
            _shapeRow.IsVisible = mover == Mover.Curve;
            _bandRow.IsVisible = mover == Mover.Sound;
            _macroRow.IsVisible = mover == Mover.Macro;
            _lengthRow.IsVisible = mover is Mover.Wave or Mover.Curve or Mover.Clip;
            _phase.IsVisible = mover == Mover.Wave;
            _range.IsVisible = mover != Mover.Hand;
            _listen.IsVisible = mover == Mover.Sound && !_engine.HearsSound;
            _resume.IsVisible = _engine.IsManual(_target);
            _hint.Text = mover switch
            {
                Mover.Hand => "Choose what moves this parameter. Your own value stays stored and returns when nothing moves it.",
                Mover.Sound when !_engine.HearsSound => "There is no sound input yet. Until then the parameter keeps its own value.",
                Mover.Clip => "Follows videos, GIFs and APNGs. Other clips have no end and keep your own value.",
                Mover.Curve => "Drag across the field to draw one cycle.",
                Mover.Macro => "One macro can move many parameters, also from a MIDI knob.",
                _ => ""
            };
            _hint.IsVisible = _hint.Text.Length > 0;
            IsEnabled = !_engine.PerformanceLocked && IsCurrent && PerformanceTargets.Available(_project, _target);
        }
        finally { _showing = false; }
        ShowNow();
    }

    /// <summary>A new mover starts around the present value, so that the picture changes but does not jump.</summary>
    private void Start(Mover mover)
    {
        if (!IsCurrent) return;
        if (mover == Mover.Hand) { _engine.RemoveDriver(_target); return; }
        var (macro, binding, driver) = _engine.ReadDriver(_target);
        var value = Base;
        var (from, to) = driver is not null ? (driver.From, driver.To) : binding is not null ? (binding.From, binding.To)
            : mover is Mover.Sound or Mover.Macro or Mover.Clip ? (value < .75 ? (value, 1d) : (0d, value)) : (Math.Max(0, value - .25), Math.Min(1, value + .25));
        if (mover == Mover.Macro)
        {
            // A free macro is the best guess, because the others already have a meaning.
            var free = _project.Performance.Macros.FirstOrDefault(entry => entry.Bindings.IsEmpty) ?? _project.Performance.Macros[0];
            _engine.AssignDriver(_target, macro ?? free.Id, null, from, to);
            return;
        }
        var next = mover switch
        {
            Mover.Sound => new ParameterDriver(_target, from, to, Clock: ModulationClock.Sound),
            Mover.Clip => new ParameterDriver(_target, from, to, ModulationWave.Saw, ModulationClock.Clip, 1),
            Mover.Curve => new ParameterDriver(_target, from, to, ModulationWave.Curve, Shape: _points),
            _ => new ParameterDriver(_target, from, to)
        };
        _engine.AssignDriver(_target, null, next);
    }

    private void ChangeUnit()
    {
        if (_showing || !IsCurrent || _engine.ReadDriver(_target).Driver is not { } driver) return;
        var clock = Chosen(_unit, driver.Clock);
        if (clock == driver.Clock) return;
        _engine.AssignDriver(_target, null, driver with { Clock = clock, Period = clock switch { ModulationClock.Clip => 1, ModulationClock.Seconds => 2, _ => 4 } });
    }

    private void Apply()
    {
        if (_showing || !IsCurrent) return;
        var (macro, _, driver) = _engine.ReadDriver(_target);
        if (macro is { } id)
        {
            _engine.AssignDriver(_target, Chosen(_macro, id), null, _from.Value, _to.Value, _mergeKey);
            return;
        }
        if (driver is null) return;
        var drawn = driver.Wave is ModulationWave.Curve or ModulationWave.Steps && driver.Clock != ModulationClock.Sound;
        var length = _length.Value is { } value && _lengthRow.IsVisible ? driver.Clock == ModulationClock.Clip ? 1 / (double)value : (double)value : driver.Period;
        _engine.AssignDriver(_target, null, driver with
        {
            From = _from.Value, To = _to.Value, Phase = _phase.Value, Period = length, Band = Chosen(_band, driver.Band),
            Wave = drawn ? _steps.IsChecked == true ? ModulationWave.Steps : ModulationWave.Curve : Chosen(_wave, driver.Wave),
            Shape = drawn ? _points : driver.Shape
        }, mergeKey: _mergeKey);
    }

    private void ShowNow()
    {
        if (!IsCurrent) return;
        var value = _engine.SamplePerformance().Read(_target, Base);
        _now.Text = _format(value);
        var driver = _engine.ReadDriver(_target).Driver;
        double? place = driver is not { Clock: ModulationClock.Beats or ModulationClock.Seconds } ? null
            : Cycle(driver.Clock == ModulationClock.Beats ? _engine.Transport.Position : _engine.Transport.ReadTime().Seconds, driver);
        _shape.ShowPlace(place);

        static double Cycle(double time, ParameterDriver driver)
        {
            var turns = time / driver.Period + driver.Phase;
            return turns - Math.Floor(turns);
        }
    }
}
