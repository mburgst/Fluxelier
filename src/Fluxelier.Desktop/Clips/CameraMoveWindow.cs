using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Fluxelier.Core;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

internal sealed class CameraMoveWindow : Window
{
    internal sealed record Edit(CameraMove? Move);
    private readonly ClipDefinition _clip;
    private readonly (int Width, int Height) _canvas;
    private readonly string? _ffmpeg;
    private readonly double _tempo;
    private readonly CameraMoveView _source = new(true) { Focusable = true };
    private readonly CameraMoveView _preview = new(false);
    private readonly ComboBox _endpoint = new() { Name = "EditTarget" };
    private readonly ComboBoxItem _returnPointsItem = new() { Content = "Return points" };
    private readonly Button _deletePoint;
    private readonly ComboBox _path = new() { Name = "OutwardPath", ItemsSource = new[] { "Straight", "Sine wave" } };
    private readonly ComboBox _returnPath = new() { Name = "ReturnPath", ItemsSource = new[] { "Use outward path", "Straight", "Sine wave" } };
    private readonly ComboBox _joins = new() { Name = "OutwardJoins", ItemsSource = new[] { "Direct", "Smooth" } };
    private readonly ComboBox _returnJoins = new() { Name = "ReturnJoins", ItemsSource = new[] { "Match outward", "Direct", "Smooth" } };
    private readonly ComboBox _loop = new() { ItemsSource = new[] { "Once", "Restart", "Ping-pong" } };
    private readonly NumericUpDown _duration, _returnDuration, _amplitude, _cycles, _accelerate, _brake;
    private readonly NumericUpDown _startHold, _endHold;
    private readonly NumericUpDown _returnAccelerate, _returnBrake;
    private readonly CheckBox _ease = new() { Content = "Ease in/out", MinHeight = 36 };
    private readonly TextBlock _rampHint = Ui.Help("Acceleration and braking must fit within the outward time.");
    private bool _customRamps, _settingDefaultRamps;
    private readonly NumericUpDown _returnAmplitude, _returnCycles;
    private readonly NumericUpDown _strength, _returnStrength;
    private readonly NumericUpDown _pointStrength = Number(0, 100, null, 5);
    private readonly NumericUpDown _beforeStrength = Number(0, 100, null, 5);
    private readonly NumericUpDown _afterStrength = Number(0, 100, null, 5);
    private readonly TextBlock _pointStrengthCaption = Ui.Help("Point strength · %");
    private readonly TextBlock _beforeCaption = Ui.Help("");
    private readonly TextBlock _afterCaption = Ui.Help("");
    private readonly CheckBox _linkGripAngles = new() { Name = "LinkGripAngles", Content = "Link grip angles" };
    private readonly ComboBox _gripLengthMode = new() { Name = "GripLengthMode", ItemsSource = new[] { "Independent", "Equal", "Proportional" } };
    private bool _syncingPointStrength;
    private const decimal DefaultStrengthPercent = (decimal)CameraMove.DefaultSmoothingStrength * 100;
    private bool _syncingPath;
    private readonly TextBlock _time = Ui.Help("");
    private readonly TextBlock _status = Ui.Help("Opening source…");
    private readonly Button _play, _replay, _apply;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly Stopwatch _clock = new();
    private readonly CancellationTokenSource _stop = new();
    private CameraMove _move;
    private DecodeSettings? _settings;
    private FfmpegFrameSource? _decoder;
    private WriteableBitmap? _bitmap;
    private long _version;
    private bool _ready, _hasPlayed, _atEnd, _playWhenReady, _showPlayback;
    private Task _opening = Task.CompletedTask;
    internal Task Cleanup { get; private set; } = Task.CompletedTask;

    internal CameraMoveWindow(ClipDefinition clip, (int Width, int Height) canvas, string? ffmpeg, double tempo, SetMode mode)
    {
        _clip = clip with { Playback = PlaylistSettings.PlaybackFor(mode, clip) };
        _canvas = canvas;
        _ffmpeg = ffmpeg;
        _tempo = tempo;
        _move = clip.Framing?.Travel ?? new(new(.25, .5, .65), new(.75, .5, .65));
        Title = "Camera move · " + clip.Name;
        Width = 1040; Height = 700; MinWidth = 680; MinHeight = 490;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _duration = Number(.1m, 3600, (decimal)_move.Seconds, .1m);
        _duration.Name = "DurationSeconds";
        _returnDuration = Number(.1m, 3600, (decimal?)_move.ReturnSeconds, .1m);
        _returnDuration.Name = "ReturnDurationSeconds";
        _returnDuration.PlaceholderText = $"{_duration.Value:0.##}";
        _time.Name = "CameraMoveTime";
        _amplitude = Number(-50, 50, (decimal)(_move.Amplitude * 100), 1);
        _cycles = Number(1, 8, _move.Cycles, 1);
        _path.SelectedIndex = (int)_move.Path;
        _returnPath.SelectedIndex = _move.ReturnPath is { } savedPath ? (int)savedPath.Path + 1 : 0;
        _joins.SelectedIndex = _move.SmoothWaypoints ? 1 : 0;
        _returnJoins.SelectedIndex = _move.ReturnSmoothWaypoints switch { true => 2, false => 1, null => 0 };
        _strength = Number(0, 100, (decimal?)_move.SmoothingStrength * 100 ?? DefaultStrengthPercent, 5);
        _returnStrength = Number(0, 100, (decimal?)_move.ReturnSmoothingStrength * 100, 5);
        _strength.Name = "OutwardSmoothingStrength";
        _returnStrength.Name = "ReturnSmoothingStrength";
        _strength.PlaceholderText = $"{DefaultStrengthPercent:0}";
        ToolTip.SetTip(_strength, "0% follows the direct path. Lower values make tighter turns, higher values make wider turns.");
        ToolTip.SetTip(_returnStrength, "Strength of smooth return turns. Clear to use the outward strength.");
        _endpoint.ItemsSource = new object[] { "Start · green", "End · orange", "Outward points", _returnPointsItem };
        _endpoint.SelectedIndex = 0;
        var returnSettings = _move.ReturnPath ?? _move.LegPath(false);
        _returnAmplitude = Number(-50, 50, (decimal)(returnSettings.Amplitude * 100), 1);
        _returnCycles = Number(1, 8, returnSettings.Cycles, 1);
        _returnAmplitude.Name = "ReturnWaveHeight";
        _returnCycles.Name = "ReturnWaveCycles";
        _loop.SelectedIndex = (int)_move.Loop;
        _ease.IsChecked = _move.EaseInOut;
        var ramps = _move.RampTimes;
        _customRamps = ramps is not null;
        _accelerate = Number(0, 3600, (decimal)(ramps?.AccelerateSeconds ?? _move.Seconds / 2), .1m);
        _brake = Number(0, 3600, (decimal)(ramps?.BrakeSeconds ?? _move.Seconds / 2), .1m);
        _accelerate.Name = "AccelerateSeconds";
        _brake.Name = "BrakeSeconds";
        _accelerate.FormatString = _brake.FormatString = "0.##########";
        _returnAccelerate = Number(0, 3600, (decimal?)_move.ReturnAccelerateSeconds, .1m);
        _returnBrake = Number(0, 3600, (decimal?)_move.ReturnBrakeSeconds, .1m);
        _returnAccelerate.Name = "ReturnAccelerateSeconds";
        _returnBrake.Name = "ReturnBrakeSeconds";
        _returnAccelerate.FormatString = _returnBrake.FormatString = _accelerate.FormatString;
        _startHold = Number(0, CameraMove.MaxHoldSeconds, (decimal)_move.StartHoldSeconds, .1m);
        _endHold = Number(0, CameraMove.MaxHoldSeconds, (decimal)_move.EndHoldSeconds, .1m);
        _startHold.Name = "StartHoldSeconds";
        _endHold.Name = "EndHoldSeconds";
        _returnDuration.IsEnabled = _startHold.IsEnabled = _endHold.IsEnabled = _move.Loop == CameraLoop.PingPong;
        ToolTip.SetTip(_startHold, "Hold the starting crop before each outward leg, including the first.");
        ToolTip.SetTip(_endHold, "Hold the ending crop before each return leg.");
        ToolTip.SetTip(_accelerate, "Time spent speeding up from the start crop.");
        ToolTip.SetTip(_brake, "Time spent slowing down before the end crop.");
        ToolTip.SetTip(_returnAccelerate, "Time spent speeding up from the end crop. Clear to inherit the outward setting.");
        ToolTip.SetTip(_returnBrake, "Time spent slowing down before the start crop. Clear to inherit the outward setting.");
        ToolTip.SetTip(_duration, "Travel time from the start crop to the end crop.");
        ToolTip.SetTip(_returnDuration, "Travel time back to the start crop. Clear the field to match the outward time.");
        _play = Ui.Button("Play preview", TogglePlay);
        _replay = Ui.Button("Replay", Replay);
        _apply = Ui.Button("Apply", () => { if (_ready && OptionsValid) Close(new Edit(_move)); }, "primary");
        var remove = Ui.Button("Remove move", () => Close(new Edit(null)));
        remove.IsVisible = clip.Framing?.Travel is not null;
        var cancel = Ui.Button("Cancel", Close);
        cancel.IsCancel = true;
        var panes = new Grid { ColumnDefinitions = new("3*,2*"), RowDefinitions = new("Auto,*"), ColumnSpacing = 12, RowSpacing = 6 };
        Ui.Place(panes, Ui.Text("Source · " + clip.Name, 14, bold: true), 0);
        Ui.Place(panes, Ui.Text($"Crop preview · {canvas.Width} × {canvas.Height}", 14, bold: true), 1);
        Ui.Place(panes, _source, 0, 1); Ui.Place(panes, _preview, 1, 1);
        var root = new Grid { Margin = new Thickness(16), RowDefinitions = new("*,Auto,Auto,Auto,Auto"), RowSpacing = 10 };
        Ui.Place(root, panes, 0);
        var draw = new ToggleButton { Content = "Draw frame", Classes = { "booth" }, MinHeight = 36, FontWeight = Avalonia.Media.FontWeight.Normal };
        draw.IsCheckedChanged += (_, _) => _source.DrawNew = draw.IsChecked == true;
        _deletePoint = Ui.Button("Delete point", _source.DeleteWaypoint);
        _deletePoint.IsVisible = false;
        var tool = new Grid { Children = { draw, _deletePoint } };
        _pointStrength.Name = "WaypointSmoothingStrength";
        _beforeStrength.Name = "WaypointBeforeStrength";
        _afterStrength.Name = "WaypointAfterStrength";
        _pointStrength.ClipValueToMinMax = _beforeStrength.ClipValueToMinMax = _afterStrength.ClipValueToMinMax = true;
        ToolTip.SetTip(_pointStrength, "Default for both sides of this point. Clear to use the strength of this direction.");
        ToolTip.SetTip(_beforeStrength, "Smoothing as the camera approaches this point. Clear to use the point strength, scaled by the grip ratio in Proportional mode.");
        ToolTip.SetTip(_afterStrength, "Smoothing as the camera leaves this point. Clear to use the point strength, scaled by the grip ratio in Proportional mode.");
        ToolTip.SetTip(_linkGripAngles, "Rotate both grips together at this point. Double-click either grip to restore their automatic direction.");
        ToolTip.SetTip(_gripLengthMode, "Equal gives both grips the same length. Proportional keeps their current ratio when you drag either grip or edit its percentage.");
        var pointFields = Ui.Columns("1.2*,*,*", StrengthField(_pointStrengthCaption, _pointStrength),
            StrengthField(_beforeCaption, _beforeStrength), StrengthField(_afterCaption, _afterStrength));
        pointFields.IsVisible = false;
        const string frameHelp = "Draw frame lets you drag a new crop anywhere. Turn it off to move the frame or resize a corner. Arrow keys move the frame. + and − zoom.";
        var editHelp = Ui.Help(frameHelp);
        var selectors = Ui.Columns("1.2*,Auto,*", Ui.Field("Edit in source", _endpoint), tool, Ui.Field("Loop", _loop));
        var lengthCaption = Ui.Help("Grip lengths");
        lengthCaption.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetLabeledBy(_gripLengthMode, lengthCaption);
        var gripLinks = new WrapPanel { ItemSpacing = 12, LineSpacing = 4,
            Children = { _linkGripAngles, Ui.Columns("Auto,Auto", lengthCaption, _gripLengthMode) } };
        gripLinks.IsVisible = false;
        Ui.Place(root, Ui.Columns("3*,3.5*", Ui.Stack(selectors, gripLinks), Ui.Stack(pointFields, editHelp, _status, _rampHint)), 0, 1);
        Ui.Place(root, PathTable(), 0, 2);
        Ui.Place(root, TimingTable(), 0, 3);
        Ui.Place(root, Ui.Columns("Auto,Auto,*,Auto,Auto,Auto", _play, _replay, _time, remove, cancel, _apply), 0, 4);
        Content = root;
        _endpoint.SelectionChanged += (_, _) =>
        {
            bool? leg = _endpoint.SelectedIndex switch { 2 => false, 3 => true, _ => null };
            _source.SetWaypointLeg(leg);
            draw.IsVisible = !leg.HasValue;
            _deletePoint.IsVisible = leg.HasValue;
            pointFields.IsVisible = leg.HasValue;
            gripLinks.IsVisible = leg.HasValue;
            editHelp.Text = leg.HasValue
                ? "With Smooth, rotate ● Before or ■ After to aim the curve. Pull outward for a wider turn. Double-click a grip for its automatic angle."
                : frameHelp;
            if (leg.HasValue) { UpdateViews(); RefreshButtons(); }
            else SelectFrame();
        };
        _path.SelectionChanged += (_, _) => UpdateDraftPreview();
        _joins.SelectionChanged += (_, _) => UpdateDraftPreview();
        _returnJoins.SelectionChanged += (_, _) => UpdateDraftPreview();
        _strength.ValueChanged += (_, _) => UpdateDraftPreview();
        _returnStrength.ValueChanged += (_, _) => UpdateDraftPreview();
        _pointStrength.ValueChanged += (_, _) => EditPointStrength(null, _pointStrength.Value);
        _beforeStrength.ValueChanged += (_, _) => EditPointStrength(true, _beforeStrength.Value);
        _afterStrength.ValueChanged += (_, _) => EditPointStrength(false, _afterStrength.Value);
        _linkGripAngles.IsCheckedChanged += (_, _) => EditGripLink();
        _gripLengthMode.SelectionChanged += (_, _) => EditGripLink();
        _returnPath.SelectionChanged += (_, _) =>
        {
            if (_returnPath.SelectedIndex == 0 && _source.WaypointLeg == true) _source.SetWaypointLeg(true);
            UpdateDraftPreview();
        };
        _loop.SelectionChanged += (_, _) => EditOptions();
        _ease.IsCheckedChanged += (_, _) => UpdateDraftPreview();
        _startHold.ValueChanged += (_, _) => UpdateDraftPreview();
        _endHold.ValueChanged += (_, _) => UpdateDraftPreview();
        _returnDuration.ValueChanged += (_, _) => UpdateDraftPreview();
        _returnAccelerate.ValueChanged += (_, _) => UpdateDraftPreview();
        _returnBrake.ValueChanged += (_, _) => UpdateDraftPreview();
        _accelerate.ValueChanged += (_, _) => EditRampTime();
        _brake.ValueChanged += (_, _) => EditRampTime();
        _duration.ValueChanged += (_, _) =>
        {
            _returnDuration.PlaceholderText = $"{_duration.Value:0.##}";
            if (!_customRamps && _duration.Value is { } duration)
            {
                _settingDefaultRamps = true;
                _accelerate.Value = _brake.Value = duration / 2;
                _settingDefaultRamps = false;
            }
            if (IsPingPong) UpdateDraftPreview(); else EditOptions();
        };
        _amplitude.ValueChanged += (_, _) => UpdateDraftPreview();
        _cycles.ValueChanged += (_, _) => UpdateDraftPreview();
        _returnAmplitude.ValueChanged += (_, _) => { if (!_syncingPath) UpdateDraftPreview(); };
        _returnCycles.ValueChanged += (_, _) => { if (!_syncingPath) UpdateDraftPreview(); };
        _source.Edited += crop =>
        {
            _move = _endpoint.SelectedIndex == 1 ? _move with { End = crop } : _move with { Start = crop };
            SelectFrame();
        };
        _source.WaypointInspectionChanged += () => { UpdateViews(); RefreshButtons(); };
        _source.GripEdited += EditGrip;
        _source.WaypointsEdited += (returning, points) =>
        {
            if (returning)
            {
                var path = _move.LegPath(true) with { Waypoints = points };
                _move = _move with { ReturnPath = path };
                _returnPath.SelectedIndex = (int)path.Path + 1;
            }
            else _move = _move with { Waypoints = points };
            UpdateViews();
            RefreshButtons();
        };
        _timer.Tick += (_, _) => Tick();
        _accelerate.IsEnabled = _brake.IsEnabled = _move.EaseInOut;
        UpdateReturnRampFields();
        UpdatePathFields();
        _rampHint.IsVisible = false;
        RefreshButtons();
        Opened += (_, _) => _opening = LoadSource();
        Closed += (_, _) =>
        {
            _stop.Cancel(); _timer.Stop(); _clock.Stop();
            _decoder?.Dispose();
            _source.Frame = _preview.Frame = null;
            _bitmap?.Dispose();
            Cleanup = Drain();
        };
    }

    private static NumericUpDown Number(decimal min, decimal max, decimal? value, decimal step) => new()
    {
        Minimum = min, Maximum = max, Increment = step, Value = value, FormatString = "0.##", MinHeight = 36,
        HorizontalAlignment = HorizontalAlignment.Stretch
    };

    private Grid PathTable()
    {
        var grid = new Grid { ColumnDefinitions = new("Auto,1.3*,1.2*,*,*,0.8*"), RowDefinitions = new("Auto,Auto,Auto"), ColumnSpacing = 8, RowSpacing = 3 };
        Ui.Place(grid, Ui.Help("Path"), 1);
        Ui.Place(grid, Ui.Help("Waypoint joins"), 2);
        Ui.Place(grid, Ui.Help("Strength · %"), 3);
        Ui.Place(grid, Ui.Help("Wave height · %"), 4);
        Ui.Place(grid, Ui.Help("Cycles"), 5);
        AddPath(1, "Outward", "━", _path, _joins, _strength, _amplitude, _cycles);
        AddPath(2, "Return", "┄", _returnPath, _returnJoins, _returnStrength, _returnAmplitude, _returnCycles);
        return grid;

        void AddPath(int row, string leg, string line, ComboBox path, ComboBox joins, NumericUpDown strength, NumericUpDown amplitude, NumericUpDown cycles)
        {
            Ui.Place(grid, Ui.Text($"{leg}  {line}"), 0, row);
            path.HorizontalAlignment = joins.HorizontalAlignment = HorizontalAlignment.Stretch;
            AutomationProperties.SetName(path, leg + " path");
            AutomationProperties.SetName(joins, leg + " waypoint joins");
            AutomationProperties.SetName(strength, leg + " smoothing strength in percent");
            ToolTip.SetTip(joins, "Smooth curves pass through the waypoints and turn gradually on either side.");
            AutomationProperties.SetName(amplitude, leg + " wave height in percent");
            AutomationProperties.SetName(cycles, leg + " wave cycles");
            Ui.Place(grid, path, 1, row);
            Ui.Place(grid, joins, 2, row);
            Ui.Place(grid, strength, 3, row);
            Ui.Place(grid, amplitude, 4, row);
            Ui.Place(grid, cycles, 5, row);
        }
    }

    private void UpdatePathFields()
    {
        _amplitude.IsEnabled = _cycles.IsEnabled = _path.SelectedIndex == (int)CameraPath.Sine;
        _returnPath.IsEnabled = _returnJoins.IsEnabled = IsPingPong;
        _strength.IsEnabled = _joins.SelectedIndex == 1;
        _returnStrength.IsEnabled = IsPingPong && (_returnJoins.SelectedIndex == 2 || _returnJoins.SelectedIndex == 0 && _strength.IsEnabled);
        _returnStrength.PlaceholderText = $"{_strength.Value ?? DefaultStrengthPercent:0.##}";
        _returnPointsItem.IsEnabled = IsPingPong;
        if (!IsPingPong && _endpoint.SelectedIndex == 3) _endpoint.SelectedIndex = 2;
        _returnAmplitude.IsEnabled = _returnCycles.IsEnabled = IsPingPong && _returnPath.SelectedIndex == 2;
        if (_returnPath.SelectedIndex != 0) return;
        _syncingPath = true;
        _returnAmplitude.Value = _amplitude.Value;
        _returnCycles.Value = _cycles.Value;
        _syncingPath = false;
    }

    private Grid TimingTable()
    {
        var grid = new Grid { ColumnDefinitions = new("Auto,*,*,*,*"), RowDefinitions = new("Auto,Auto,Auto"), ColumnSpacing = 8, RowSpacing = 3 };
        Ui.Place(grid, _ease, 0);
        Ui.Place(grid, Ui.Help("Travel · s"), 1);
        Ui.Place(grid, Ui.Help("Accelerate · s"), 2);
        Ui.Place(grid, Ui.Help("Brake · s"), 3);
        Ui.Place(grid, Ui.Help("Hold before travel · s"), 4);
        AddLeg(1, "Outward", _duration, _accelerate, _brake, _startHold);
        AddLeg(2, "Return", _returnDuration, _returnAccelerate, _returnBrake, _endHold);
        return grid;

        void AddLeg(int row, string leg, NumericUpDown duration, NumericUpDown accelerate, NumericUpDown brake, NumericUpDown hold)
        {
            Ui.Place(grid, Ui.Text(leg), 0, row);
            AutomationProperties.SetName(duration, leg + " travel time in seconds");
            AutomationProperties.SetName(accelerate, leg + " acceleration time in seconds");
            AutomationProperties.SetName(brake, leg + " braking time in seconds");
            AutomationProperties.SetName(hold, leg + " hold before travel in seconds");
            Ui.Place(grid, duration, 1, row);
            Ui.Place(grid, accelerate, 2, row);
            Ui.Place(grid, brake, 3, row);
            Ui.Place(grid, hold, 4, row);
        }
    }

    private void UpdateReturnRampFields()
    {
        _returnAccelerate.IsEnabled = _returnBrake.IsEnabled = IsPingPong && _ease.IsChecked == true;
        var ramps = _move.LegRamps(true);
        _returnAccelerate.PlaceholderText = $"{ramps.Accelerate:0.##########}";
        _returnBrake.PlaceholderText = $"{ramps.Brake:0.##########}";
    }

    private async Task LoadSource()
    {
        try
        {
            if (_ffmpeg is null) throw new FileNotFoundException("Install FFmpeg to open the camera editor.");
            var info = await MediaProbe.ReadAsync(_clip.Kind, _clip.Source, FfmpegLocator.FindProbe(), _stop.Token, inspectImageOrientation: true);
            _stop.Token.ThrowIfCancellationRequested();
            var width = (info.SwapsDisplayAxes ? info.Height : info.Width) ?? 0;
            var height = (info.SwapsDisplayAxes ? info.Width : info.Height) ?? 0;
            _settings = DecodeSettings.ForCameraEditor(width, height);
            var geometry = new CameraGeometry((double)width / height, (double)_canvas.Width / _canvas.Height);
            _source.Geometry = _preview.Geometry = geometry;
            if (_clip.Framing?.Travel is null)
            {
                var vertical = geometry.SourceAspect < geometry.CanvasAspect;
                var start = vertical ? new CameraCrop(.5, .2, .65) : new CameraCrop(.2, .5, .65);
                var end = vertical ? new CameraCrop(.5, .8, .65) : new CameraCrop(.8, .5, .65);
                if (_clip.Framing is { } framing)
                {
                    var size = _canvas.Width / (width * framing.Scale * geometry.MaxWidth);
                    start = new(.5 - framing.X / (width * framing.Scale), .5 - framing.Y / (height * framing.Scale), size);
                }
                _move = _move with { Start = geometry.Constrain(start), End = geometry.Constrain(end) };
            }
            _status.Text = $"{width} × {height} source pixels";
            ReplaceDecoder();
            _timer.Start();
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
        catch (Exception error) { _status.Text = error.GetBaseException().Message; }
    }

    private async Task Drain()
    {
        try
        {
            await _opening;
            if (_decoder is { } decoder) await decoder.Completion;
        }
        finally { _stop.Dispose(); }
    }

    private void ReplaceDecoder()
    {
        var previous = _decoder;
        previous?.Dispose();
        _decoder = new(_clip, _ffmpeg!, _settings, true, previous?.Completion, false, _tempo);
        _source.Frame = _preview.Frame = null;
        _source.InvalidateVisual(); _preview.InvalidateVisual();
        _ready = false; _version = 0;
        RefreshButtons();
    }

    private bool RampsFit => _accelerate.Value is >= 0 and { } accelerate && _brake.Value is >= 0 and { } brake &&
        accelerate + brake <= _duration.Value;
    private bool ReturnRampsFit => (_returnAccelerate.Value ?? 0) + (_returnBrake.Value ?? 0) <= (_returnDuration.Value ?? _duration.Value);
    private bool IsPingPong => _loop.SelectedIndex == (int)CameraLoop.PingPong;
    private bool OptionsValid => (!IsPingPong || _returnDuration.Value is (null or (>= .1m and <= 3600)) &&
        _startHold.Value is >= 0 and <= CameraMove.MaxHoldSeconds &&
        _endHold.Value is >= 0 and <= CameraMove.MaxHoldSeconds) &&
        (_ease.IsChecked != true || RampsFit && (!IsPingPong || ReturnRampsFit)) &&
        _duration.Value is >= .1m and <= 3600 && _strength.Value is null or (>= 0 and <= 100) &&
        _returnStrength.Value is null or (>= 0 and <= 100) && (_path.SelectedIndex == 0 || ValidWave(_amplitude, _cycles)) &&
        (!IsPingPong || _returnPath.SelectedIndex != 2 || ValidWave(_returnAmplitude, _returnCycles));

    private static bool ValidWave(NumericUpDown amplitude, NumericUpDown cycles) => amplitude.Value is >= -50 and <= 50 &&
        cycles.Value is { } count && count is >= 1 and <= 8 && decimal.Truncate(count) == count;

    private void ReadOptions()
    {
        UpdatePathFields();
        _returnDuration.IsEnabled = _startHold.IsEnabled = _endHold.IsEnabled = IsPingPong;
        _accelerate.IsEnabled = _brake.IsEnabled = _ease.IsChecked == true;
        _rampHint.IsVisible = _ease.IsChecked == true && (!RampsFit || IsPingPong && !ReturnRampsFit);
        _rampHint.Text = RampsFit ? "Acceleration and braking must fit within the return time." : "Acceleration and braking must fit within the outward time.";
        if (OptionsValid)
        {
            _move = _move with
            {
                Seconds = (double)_duration.Value!.Value, Path = (CameraPath)_path.SelectedIndex, Loop = (CameraLoop)_loop.SelectedIndex,
                SmoothWaypoints = _joins.SelectedIndex == 1,
                ReturnSmoothWaypoints = IsPingPong ? _returnJoins.SelectedIndex switch { 2 => true, 1 => false, _ => null } : _move.ReturnSmoothWaypoints,
                SmoothingStrength = _strength.Value == DefaultStrengthPercent ? null : (double?)_strength.Value / 100,
                ReturnSmoothingStrength = IsPingPong ? (double?)_returnStrength.Value / 100 : _move.ReturnSmoothingStrength,
                EaseInOut = _ease.IsChecked == true, RampTimes = _customRamps && RampsFit
                    ? new((double)_accelerate.Value!.Value, (double)_brake.Value!.Value) : null,
                StartHoldSeconds = IsPingPong ? (double)_startHold.Value!.Value : _move.StartHoldSeconds,
                EndHoldSeconds = IsPingPong ? (double)_endHold.Value!.Value : _move.EndHoldSeconds,
                ReturnSeconds = IsPingPong ? (double?)_returnDuration.Value : _move.ReturnSeconds,
                ReturnAccelerateSeconds = IsPingPong ? (double?)_returnAccelerate.Value : _move.ReturnAccelerateSeconds,
                ReturnBrakeSeconds = IsPingPong ? (double?)_returnBrake.Value : _move.ReturnBrakeSeconds
            };
            if (_move.Path == CameraPath.Sine)
                _move = _move with { Amplitude = (double)_amplitude.Value!.Value / 100, Cycles = (int)_cycles.Value!.Value };
            if (IsPingPong)
            {
                var previous = _move.ReturnPath ?? _move.LegPath(false);
                _move = _move with { ReturnPath = _returnPath.SelectedIndex switch
                {
                    1 => previous with { Path = CameraPath.Straight },
                    2 => previous with { Path = CameraPath.Sine, Amplitude = (double)_returnAmplitude.Value!.Value / 100, Cycles = (int)_returnCycles.Value!.Value },
                    _ => null
                } };
            }
        }
        UpdateReturnRampFields();
    }

    private void EditOptions()
    {
        ReadOptions();
        SelectFrame();
    }

    private void EditRampTime()
    {
        if (_settingDefaultRamps) return;
        _customRamps = true;
        UpdateDraftPreview();
    }

    private void UpdateDraftPreview()
    {
        ReadOptions();
        UpdateViews();
        RefreshButtons();
    }

    private void SelectFrame()
    {
        _decoder?.SetPaused(true);
        _clock.Reset(); _atEnd = false; _playWhenReady = false; _showPlayback = false;
        UpdateViews(); RefreshButtons();
    }

    private CameraWaypoints? SelectedWaypoints =>
        _source.WaypointLeg is { } leg && _move.LegPath(leg).Waypoints is { } points &&
        (uint)_source.SelectedWaypoint < points.Points.Length ? points : null;

    private static Control StrengthField(TextBlock caption, NumericUpDown input)
    {
        AutomationProperties.SetLabeledBy(input, caption);
        var field = Ui.Stack(caption, input);
        field.Spacing = 5;
        return field;
    }

    private void EditPointStrength(bool? before, decimal? percent)
    {
        if (_syncingPointStrength || !_pointStrength.IsEnabled || SelectedWaypoints is not { } points) return;
        var returning = _source.WaypointLeg == true;
        var index = _source.SelectedWaypoint;
        var point = points.Points[index];
        var value = (double?)percent / 100;
        if (before is { } approach)
        {
            var sides = point.SideOverrides(returning).WithStrength(approach, value);
            point = returning ? point with { ReturnSides = sides } : point with { OutwardSides = sides };
        }
        else point = returning ? point with { ReturnSmoothingStrength = value } : point with { SmoothingStrength = value };
        if (points.Points[index] == point) RefreshPointStrength(); // A proportional pair may already be at its limit.
        else StorePoint(points, index, returning, point);
    }

    private void EditGrip(bool before, double? strength, double? degrees)
    {
        if (!_pointStrength.IsEnabled || SelectedWaypoints is not { } points) return;
        var index = _source.SelectedWaypoint;
        var returning = _source.WaypointLeg == true;
        var point = points.Points[index];
        var sides = point.SideOverrides(returning);
        var angles = point.GripAngles(returning);
        sides = sides.WithStrength(before, strength);
        angles = angles.WithRay(before, degrees);
        StorePoint(points, index, returning, returning ? point with { ReturnSides = sides, ReturnAngles = angles }
            : point with { OutwardSides = sides, OutwardAngles = angles });
    }

    private void EditGripLink()
    {
        if (_syncingPointStrength || !_linkGripAngles.IsEnabled || _gripLengthMode.SelectedIndex < 0 || SelectedWaypoints is not { } points) return;
        var index = _source.SelectedWaypoint;
        var returning = _source.WaypointLeg == true;
        var point = points.Points[index];
        var angles = point.GripAngles(returning).WithLink(_linkGripAngles.IsChecked == true);
        var sides = point.SideOverrides(returning).WithMode((CameraGripLengthMode)_gripLengthMode.SelectedIndex,
            _move.WaypointSmoothingStrength(point, returning));
        StorePoint(points, index, returning, returning ? point with { ReturnAngles = angles, ReturnSides = sides }
            : point with { OutwardAngles = angles, OutwardSides = sides });
    }

    private void StorePoint(CameraWaypoints points, int index, bool returning, CameraWaypoint point)
    {
        if (points.Points[index] == point) return;
        var edited = points with { Points = points.Points.SetItem(index, point) };
        // Editing a grip keeps a linked return attached to the same point positions.
        _move = returning && _move.ReturnPath is { } path
            ? _move with { ReturnPath = path with { Waypoints = edited } }
            : _move with { Waypoints = edited };
        RefreshPointStrength();
        UpdateViews();
    }

    private void RefreshPointStrength()
    {
        var returning = _source.WaypointLeg == true;
        var points = SelectedWaypoints;
        var index = _source.SelectedWaypoint;
        _gripLengthMode.IsEnabled = _linkGripAngles.IsEnabled = _pointStrength.IsEnabled = _beforeStrength.IsEnabled = _afterStrength.IsEnabled =
            points is not null && _source.IsEnabled && _move.LegSmoothWaypoints(returning);
        _pointStrengthCaption.Text = points is null ? "Point strength · %" :
            $"Point {(returning ? points.Points.Length - index : index + 1)} strength · %";
        _syncingPointStrength = true;
        _pointStrength.PlaceholderText = points is null ? "" : $"{_move.LegSmoothingStrength(returning) * 100:0.##}";
        _pointStrength.Value = points is null ? null : (decimal?)points.Points[index].StrengthOverride(returning) * 100;
        var sides = points is null ? default : points.Points[index].SideOverrides(returning);
        var commonPercent = points is null ? 0 : _move.WaypointSmoothingStrength(points.Points[index], returning) * 100;
        _beforeStrength.PlaceholderText = points is null ? "" : $"{commonPercent * sides.Weight(true):0.##}";
        _afterStrength.PlaceholderText = points is null ? "" : $"{commonPercent * sides.Weight(false):0.##}";
        var angles = points is null ? default : points.Points[index].GripAngles(returning);
        _beforeCaption.Text = angles.Before is { } before ? $"● Before · %  ({before:0.##}°)" : "● Before · %";
        _afterCaption.Text = angles.Ray(false) is { } after ? $"■ After · %  ({after:0.##}°)" : "■ After · %";
        _linkGripAngles.IsChecked = angles.Linked;
        _gripLengthMode.SelectedIndex = (int)sides.Mode;
        _beforeStrength.Value = (decimal?)sides.Strength(true) * 100;
        _afterStrength.Value = (decimal?)sides.Strength(false) * 100;
        _syncingPointStrength = false;
    }

    private void RefreshButtons()
    {
        _source.IsEnabled = _ready && (!_source.WaypointLeg.HasValue || OptionsValid);
        _deletePoint.IsEnabled = _source.IsEnabled && _source.SelectedWaypoint >= 0;
        RefreshPointStrength();
        _apply.IsEnabled = _ready && OptionsValid;
        _play.IsEnabled = _ready && (OptionsValid || _clock.IsRunning);
        _replay.IsEnabled = _apply.IsEnabled && _hasPlayed;
        _play.Content = _clock.IsRunning ? "Pause" : _showPlayback && !_atEnd ? "Resume" : "Play preview";
    }

    private void TogglePlay()
    {
        if (!_ready || !OptionsValid && !_clock.IsRunning) return;
        if (_clock.IsRunning)
        {
            _clock.Stop(); _decoder?.SetPaused(true); UpdateViews(); RefreshButtons();
        }
        else if (_showPlayback && !_atEnd) StartClock();
        else Replay();
    }

    private void Replay()
    {
        if (!_ready || !OptionsValid) return;
        _showPlayback = true; _atEnd = false; _clock.Reset();
        if (_hasPlayed && ClipPlayback.Supports(_clip.Kind))
        {
            _playWhenReady = true;
            ReplaceDecoder();
        }
        else StartClock();
        UpdateViews();
    }

    private void StartClock()
    {
        _playWhenReady = false; _hasPlayed = true; _showPlayback = true;
        _decoder?.SetPaused(false); _clock.Start(); RefreshButtons();
    }

    private void Tick()
    {
        if (_decoder is not { } decoder) return;
        if (decoder.Error is { } error)
        {
            _ready = false; _status.Text = error; _clock.Stop(); _timer.Stop(); RefreshButtons(); return;
        }
        var frame = decoder.Frame;
        bool updated = frame.Version > _version;
        if (updated)
        {
            _bitmap ??= new(new PixelSize(frame.Width, frame.Height), new Vector(96, 96), PixelFormat.Rgba8888, AlphaFormat.Unpremul);
            using (var buffer = _bitmap.Lock())
            lock (frame.SyncRoot)
            {
                int stride = frame.Width * 4;
                if (buffer.RowBytes == stride) Marshal.Copy(frame.Pixels, 0, buffer.Address, frame.Pixels.Length);
                else for (int y = 0; y < frame.Height; y++)
                    Marshal.Copy(frame.Pixels, y * stride, buffer.Address + y * buffer.RowBytes, stride);
                _version = frame.Version;
            }
            _source.Frame = _preview.Frame = _bitmap;
            if (!_ready)
            {
                _ready = true;
                if (_playWhenReady) StartClock(); else RefreshButtons();
            }
        }
        if (_clock.IsRunning && _move.Loop == CameraLoop.Once && _clock.Elapsed.TotalSeconds >= _move.Seconds)
        {
            _atEnd = true; _clock.Stop(); decoder.SetPaused(true); RefreshButtons(); updated = true;
        }
        if (updated || _clock.IsRunning) UpdateViews();
    }

    private void UpdateViews()
    {
        bool returning = false;
        double holdRemaining = 0;
        var seconds = _showPlayback ? _move.PositionAt(_clock.Elapsed.TotalSeconds, out returning, out holdRemaining)
            : _endpoint.SelectedIndex is 1 or 3 ? _move.Seconds : 0;
        double? inspected = null;
        var ordinal = 0;
        if (!_showPlayback && _source.WaypointLeg is { } leg && _move.LegPath(leg).Waypoints is { } points &&
            (uint)_source.SelectedWaypoint < points.Points.Length)
        {
            returning = leg;
            // Before playback, show the edited side of the join while its grip is held.
            var offset = _source.InspectingBefore is { } before ? (before == leg ? .2 : -.2) : 0;
            inspected = (_source.SelectedWaypoint + 1d + offset) / (points.Points.Length + 1);
            ordinal = leg ? points.Points.Length - _source.SelectedWaypoint : _source.SelectedWaypoint + 1;
        }
        _source.EditEnd = _endpoint.SelectedIndex == 1;
        _source.Move = _preview.Move = _move;
        _source.Seconds = _preview.Seconds = seconds;
        _source.Returning = _preview.Returning = returning;
        _source.InspectedProgress = _preview.InspectedProgress = inspected;
        _source.InvalidateVisual(); _preview.InvalidateVisual();
        if (inspected.HasValue)
        {
            var position = _source.InspectingBefore switch { true => "Before point", false => "After point", null => "Point" };
            _time.Text = $"{(returning ? "Return" : "Outward")} · {position} {ordinal}";
        }
        else if (holdRemaining > 0)
            _time.Text = $"{(seconds == 0 ? "Start hold" : "End hold")} · {Math.Ceiling(holdRemaining * 10) / 10:0.0} s";
        else if (_showPlayback && _move.Loop == CameraLoop.PingPong)
        {
            var duration = _move.LegDuration(returning);
            _time.Text = $"{(returning ? "Return" : "Outward")} · {(returning ? duration - seconds : seconds):0.0} / {duration:0.0} s";
        }
        else _time.Text = $"{seconds:0.0} / {_move.Seconds:0.0} s";
    }
}

public sealed partial class MainWindow
{
    private bool _cameraEditorOpen;

    private async Task EditCameraMove()
    {
        if (_cameraEditorOpen || !CanEdit() || SelectedClip is not { } clip || !ClipFraming.Supports(clip.Kind) || _engine.Find(_selectedLayer) is not { } owner) return;
        _cameraEditorOpen = true;
        try
        {
            var project = _engine.Project;
            var layer = _selectedLayer;
            var revision = _engine.PerformanceLockRevision;
            var source = clip.Source;
            var resource = clip.ResourceId;
            var range = clip.Playback;
            var version = ClipPlaybackWindow.ReadSourceVersion(source);
            var canvas = project.FramingCanvas(owner);
            var mode = project.Mode;
            var original = clip.Framing;
            var dialog = new CameraMoveWindow(clip, canvas, _media.FfmpegPath, project.TempoBpm, mode);
            AttachBlackoutShortcut(dialog);
            var edit = await dialog.ShowToolDialog<CameraMoveWindow.Edit?>(this);
            await dialog.Cleanup;
            if (edit is null) return;
            var current = ReferenceEquals(project, _engine.Project) && CanEdit(revision) && mode == project.Mode && canvas == project.FramingCanvas(owner) &&
                source == clip.Source && resource == clip.ResourceId && range == clip.Playback && original == clip.Framing &&
                ClipPlaybackWindow.ReadSourceVersion(source) == version;
            var framing = (original ?? new ClipFraming()) with { Travel = edit.Move };
            SetStatus(current && _engine.SetClipFraming(layer, clip, framing)
                ? edit.Move is null ? "Camera move removed" : "Camera move applied"
                : "Clip, source or canvas changed. Reopen Camera move.");
        }
        catch (Exception error) { SetStatus("Camera move: " + error.GetBaseException().Message); }
        finally { _cameraEditorOpen = false; }
    }
}
