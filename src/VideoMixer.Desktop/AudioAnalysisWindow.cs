using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using VideoMixer.Core;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

internal sealed class AudioAnalysisWindow : Window
{
    private sealed record MacroChoice(Guid? Id,string Name)
    {
        public override string ToString() => Name;
    }

    private readonly MixerEngine _engine;
    private readonly MixerProject _project;
    private readonly ComboBox _devices = new() { MinHeight = 40, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ComboBox[] _targets = new ComboBox[3];
    private readonly ProgressBar[] _meters = new ProgressBar[3];
    private readonly NumericUpDown _attack = Number(10,1000,45,5), _release = Number(20,3000,350,10), _gain = Number(1,8,2,.25m);
    private readonly Button _start, _refresh;
    private readonly TextBlock _status = Ui.Help("Choose an input, then start analysis.");
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(50) };
    private AudioInputCapture? _capture;
    private AudioBands _bands;
    private long _lastTick;
    private bool _closing, _enumerating;

    internal AudioAnalysisWindow(MixerEngine engine)
    {
        _engine = engine;
        _project = engine.Project;
        Title = "Audio analysis";
        Width = 535; Height = 470; MinWidth = 475; MinHeight = 440;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _start = Ui.Button("Start input", () => _ = Toggle(), "primary");
        _refresh = Ui.Button("Refresh inputs", () => _ = Refresh());
        _start.MinHeight = _refresh.MinHeight = 40;
        var choices = new[] { new MacroChoice(null,"No assignment") }
            .Concat(_project.Performance.Macros.Select(macro => new MacroChoice(macro.Id,macro.Name))).ToArray();
        var bands = Ui.Stack();
        string[] labels = ["Bass","Mid","High"];
        for (var index = 0; index < labels.Length; index++)
        {
            _targets[index] = new() { ItemsSource = choices, SelectedIndex = 0, MinHeight = 40, HorizontalAlignment = HorizontalAlignment.Stretch };
            _meters[index] = new() { Minimum = 0, Maximum = 1, Height = 16, VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(_targets[index],labels[index]+" macro assignment");
            AutomationProperties.SetName(_meters[index],labels[index]+" input level");
            bands.Children.Add(Ui.Columns("54,*,160",Ui.Text(labels[index]),_meters[index],_targets[index]));
        }
        var inputs = Ui.Columns("*,Auto",_devices,_refresh);
        AutomationProperties.SetName(_devices,"Audio capture device");
        var close = Ui.Button("Close", Close);
        close.IsCancel = true;
        var form = Ui.Stack(Ui.Help("Audio controls macros while this window is open."), Ui.Field("Audio input",inputs),
            Ui.Columns("*,*,*",Ui.Field("Attack · ms",_attack),Ui.Field("Release · ms",_release),Ui.Field("Input gain",_gain)),
            bands, _status);
        var layout = new Grid { Margin = new Thickness(16), RowDefinitions = new("*,Auto"), RowSpacing = 8 };
        Ui.Place(layout, Ui.InspectorScroll(form), 0);
        Ui.Place(layout, Ui.DialogFooter(close, _start), 0, 1);
        Content = layout;
        _devices.SelectionChanged += (_,_) => _start.IsEnabled = _capture is not null || _devices.SelectedItem is AudioInputCapture.Device;
        Opened += (_,_) => _ = Refresh();
        _timer.Tick += (_,_) => Update();
        Closed += (_,_) => { _closing = true; _engine.Changed -= Changed; _ = Stop(); };
        _engine.Changed += Changed;
        AddHandler(KeyUpEvent,(_,e) =>
        {
            if (e.Key != Key.F12 || e.KeyModifiers != KeyModifiers.None) return;
            _engine.Execute(new(ControlAction.Blackout));
            e.Handled = true;
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    private static NumericUpDown Number(decimal minimum, decimal maximum, decimal value, decimal step) => new()
        { Minimum=minimum, Maximum=maximum, Value=value, Increment=step, MinHeight=40, FormatString="0.##" };

    private void Changed(ChangeKind change)
    {
        if (change == ChangeKind.Structure && !ReferenceEquals(_project,_engine.Project)) Close();
    }

    private async Task Refresh()
    {
        if (_capture is not null || _enumerating) return;
        _enumerating = true;
        _refresh.IsEnabled = _start.IsEnabled = false;
        try
        {
            var devices = await Task.Run(AudioInputCapture.EnumerateDevices);
            if (_closing) return;
            _devices.ItemsSource = devices;
            _devices.SelectedIndex = -1;
            _status.Text = devices.Length > 0 ? "Choose an input, then start analysis." : "No audio inputs found.";
        }
        finally { if (!_closing) _refresh.IsEnabled = true; _enumerating = false; }
    }

    private async Task Toggle()
    {
        if (_capture is not null) { await Stop(); return; }
        if (_enumerating || _devices.SelectedItem is not AudioInputCapture.Device selected) return;
        _capture = new(selected);
        _bands = default;
        _lastTick = Stopwatch.GetTimestamp();
        _devices.IsEnabled = _refresh.IsEnabled = false;
        _start.Content = "Stop input";
        _status.Text = "Waiting for audio input…";
        _timer.Start();
    }

    private void Update()
    {
        if (_capture is not { } capture) return;
        if (capture.Error is { } problem) { _ = Stop(problem); return; }
        if (capture.Latest is not { } latest || Stopwatch.GetElapsedTime(latest.Timestamp).TotalSeconds > .5)
        {
            _status.Text = "Waiting for audio input…";
            foreach (var meter in _meters) meter.Value = 0;
            _lastTick = Stopwatch.GetTimestamp();
            return;
        }
        var current = Stopwatch.GetTimestamp();
        var elapsed = Stopwatch.GetElapsedTime(_lastTick,current).TotalSeconds;
        _lastTick = current;
        var gain = (double)(_gain.Value ?? 1);
        double Scale(double level) => Math.Clamp(level*gain,0,1);
        _bands = _bands.Smooth(new(Scale(latest.Levels.Bass),Scale(latest.Levels.Mid),Scale(latest.Levels.High)),elapsed,
            Math.Max(.01,(double)(_attack.Value ?? 45)/1000),Math.Max(.02,(double)(_release.Value ?? 350)/1000));
        if (_targets.Select(target => (target.SelectedItem as MacroChoice)?.Id).Where(id => id is not null).ToArray() is { } ids &&
            ids.Distinct().Count() != ids.Length)
        {
            _status.Text = "Assign different macro targets to the three bands.";
            return;
        }
        _status.Text = "Analyzing local input · macro controls active";
        for (var index = 0; index < _targets.Length; index++)
        {
            var value = _bands.At(index);
            _meters[index].Value = value;
            if (_targets[index].SelectedItem is MacroChoice { Id: { } id } &&
                _engine.FindMacro(id) is { } macro && Math.Abs(macro.Value-value) > .002)
                _engine.Execute(new(ControlAction.MacroValue,MacroId:id),value);
        }
    }

    private async Task Stop(string? problem = null)
    {
        _timer.Stop();
        var capture = _capture;
        _capture = null;
        if (capture is null) return;
        _start.IsEnabled = false;
        try { await capture.DisposeAsync(); }
        finally
        {
            if (!_closing)
            {
                foreach (var meter in _meters) meter.Value = 0;
                _start.Content = "Start input";
                _devices.IsEnabled = _refresh.IsEnabled = _start.IsEnabled = true;
                _status.Text = problem ?? "Audio input stopped.";
            }
        }
    }
}
