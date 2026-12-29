using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

/// <summary>Where a clip is right now. A click or drag asks for another place; the jump happens on release.</summary>
internal sealed class ClipPositionBar : DrawnControl
{
    private static readonly IBrush Track = Ui.Brush(StudioColors.Border), Played = Ui.Brush("#5C6B52"), Head = Ui.Brush(StudioColors.Live),
        Idle = Ui.Brush(StudioColors.Muted), Cue = Ui.Brush(StudioColors.Accent), Wanted = Ui.Brush(StudioColors.Focus);
    private double? _position, _wanted;
    private IReadOnlyList<double> _cues = [];
    private bool _dragging;

    /// <summary>Places are shares of the range between In and Out.</summary>
    internal event Action<double>? Seek;

    public ClipPositionBar()
    {
        Height = 30;
        MinWidth = 80;
        Focusable = false;
        Cursor = new Cursor(StandardCursorType.Hand);
    }

    internal void Show(double? position, IReadOnlyList<double> cues)
    {
        if (_position == position && _cues.SequenceEqual(cues)) return;
        (_position, _cues) = (position, cues);
        InvalidateVisual();
    }

    protected override void Draw(DrawingContext context)
    {
        var width = Bounds.Width;
        if (width < 4) return;
        var middle = Bounds.Height / 2;
        // The whole area reacts to the pointer, also between the drawn parts.
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        context.DrawRectangle(Track, null, new Rect(0, middle - 4, width, 8), 3, 3);
        if (_position is { } position)
        {
            var x = Math.Clamp(position, 0, 1) * width;
            context.DrawRectangle(Played, null, new Rect(0, middle - 4, x, 8), 3, 3);
            context.DrawRectangle(IsEnabled ? Head : Idle, null, new Rect(Math.Clamp(x - 1.5, 0, width - 3), middle - 10, 3, 20), 1.5, 1.5);
        }
        foreach (var cue in _cues)
        {
            var x = Math.Clamp(cue, 0, 1) * width;
            context.DrawRectangle(Cue, null, new Rect(Math.Clamp(x - 1, 0, width - 2), middle - 8, 2, 16));
        }
        if (_wanted is { } wanted) context.DrawRectangle(Wanted, null, new Rect(Math.Clamp(wanted * width - 1, 0, width - 2), 0, 2, Bounds.Height));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _dragging = true;
        e.Pointer.Capture(this);
        Want(e);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (_dragging) Want(e);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (!_dragging) return;
        var wanted = _wanted;
        Release();
        e.Pointer.Capture(null);
        e.Handled = true;
        if (wanted is { } place) Seek?.Invoke(place);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) => Release();

    private void Want(PointerEventArgs e)
    {
        _wanted = Math.Clamp(e.GetPosition(this).X / Math.Max(1, Bounds.Width), 0, 1);
        InvalidateVisual();
    }

    private void Release()
    {
        _dragging = false;
        _wanted = null;
        InvalidateVisual();
    }
}

public sealed partial class MainWindow
{
    private readonly ClipPositionBar _clipPosition = new();
    private readonly TextBlock _clipPassed = Ui.Text("", 11, StudioColors.Text, true), _clipRemaining = Ui.Text("", 11, StudioColors.Muted);
    private const int PadsPerRow = 8;
    private readonly Button[] _cuePads = new Button[ClipCuePoints.Count];
    private readonly Button _cuePage = new() { Classes = { "cuePad" }, Width = 56, MinHeight = 30 };
    private bool _laterCuePoints;
    private (ClipCuePoints? Points, (double Start, double End)? Range)? _cueMarkState;
    private double[] _cueMarks = [];
    private (ClipCuePoints? Points, bool CanJump, bool CanSet)? _cuePadState;
    private Control _clipTransport = null!;
    // The length of a file without an Out point, read once per clip.
    private (ClipDefinition Clip, string Source, double? Seconds)? _clipLength;

    private Control BuildClipTransport()
    {
        AutomationProperties.SetName(_clipPosition, "Position in the clip");
        ToolTip.SetTip(_clipPosition, "Click to jump in the running clip");
        _clipPosition.Seek += place =>
        {
            if (SelectedClip is { } clip && ClipRange(clip) is { } range) JumpInClip(clip, range.Start + (range.End - range.Start) * place);
        };
        var pads = new Grid { ColumnSpacing = 4, RowDefinitions = new("Auto,Auto") };
        for (var index = 0; index < PadsPerRow; index++) pads.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        for (var index = 0; index < _cuePads.Length; index++)
        {
            var point = index;
            var pad = _cuePads[index] = Ui.Button($"{index + 1}", () => PressCuePad(point), "cuePad");
            pad.HorizontalAlignment = HorizontalAlignment.Stretch;
            pad.ContextFlyout = CuePadMenu(point);
            ToolTip.SetShowOnDisabled(pad, true);
            AutomationProperties.SetName(pad, $"Cue point {index + 1}");
            pad.Maps(new ControlTarget(ControlAction.SelectedClipCuePoint, Slot: index));
            Ui.Place(pads, pad, index % PadsPerRow, index / PadsPerRow);
        }
        _cuePage.Click += (_, _) => { _laterCuePoints = !_laterCuePoints; FitCuePads(); };
        _clipRemaining.TextAlignment = TextAlignment.Right;
        var place = Ui.Columns("32,*,36,Auto", _clipPassed, _clipPosition, _clipRemaining, _cuePage);
        place.ColumnSpacing = 6;
        var transport = Ui.Stack(place, pads);
        transport.Spacing = 3;
        return _clipTransport = transport;
    }

    // Keep Trim, Poster and Excerpts reachable below the pads even on short screens.
    // Changing pages only changes the view. Each button keeps its own absolute mapping.
    private void FitCuePads()
    {
        var compact = _clipInspectorScroll.Bounds.Height < 170;
        _cuePage.IsVisible = compact;
        _cuePage.Content = _laterCuePoints ? "‹ 1–8" : "9–16 ›";
        var label = _laterCuePoints ? "Show cue points 1 to 8" : "Show cue points 9 to 16";
        AutomationProperties.SetName(_cuePage, label);
        ToolTip.SetTip(_cuePage, label);
        for (var index = 0; index < _cuePads.Length; index++)
        {
            var later = index >= PadsPerRow;
            var pad = _cuePads[index];
            pad.IsVisible = !compact || later == _laterCuePoints;
            pad.Margin = later && !compact ? new Thickness(0, 4, 0, 0) : default;
        }
    }

    private MenuFlyout CuePadMenu(int index)
    {
        var set = Ui.MenuAction("Set to the current position", () => MarkCuePoint(index));
        var clear = Ui.MenuAction("Clear", () => SetCuePoint(index, null));
        var menu = new MenuFlyout { Items = { set, clear, new Separator(), Ui.MenuAction("Edit times…", () => _ = OpenClipCuePoints(index)),
            Ui.MenuAction("Learn MIDI or key", () => Learn(new(ControlAction.SelectedClipCuePoint, Slot: index))) } };
        menu.Opening += (_, _) =>
        {
            var editable = !_engine.PerformanceLocked && SelectedClip is not null;
            foreach (var item in menu.Items.OfType<MenuItem>()) item.IsEnabled = editable;
            set.IsEnabled &= CurrentClipSeconds() is not null;
            clear.IsEnabled &= SelectedClip?.CuePoints?.At(index) is not null;
        };
        return menu;
    }

    /// <summary>In and Out of a clip in source seconds. Null until the length of the file is known.</summary>
    private (double Start, double End)? ClipRange(ClipDefinition clip)
    {
        var end = clip.Playback.OutSeconds ?? (_clipLength is { } known && ReferenceEquals(known.Clip, clip) && known.Source == clip.Source ? known.Seconds : null);
        return end > clip.Playback.InSeconds ? (clip.Playback.InSeconds, end.Value) : null;
    }

    private void ReadClipLength(ClipDefinition clip)
    {
        if (clip.Playback.OutSeconds is not null || _clipLength is { } known && ReferenceEquals(known.Clip, clip) && known.Source == clip.Source) return;
        var source = clip.Source;
        _clipLength = (clip, source, null);
        _ = Read();

        async Task Read()
        {
            double? seconds = null;
            try { seconds = (await Task.Run(() => _probes.ReadAsync(clip.Kind, source))).DurationSeconds; }
            catch (Exception) { } // Without a length the bar shows only the running time.
            if (_closing || _clipLength is not { } waiting || !ReferenceEquals(waiting.Clip, clip) || waiting.Source != source) return;
            _clipLength = (clip, source, seconds);
            RefreshClipTransport();
        }
    }

    /// <summary>The place in the source that the selected clip shows now, if it runs.</summary>
    private double? CurrentClipSeconds()
    {
        if (SelectedClip is not { } clip || _engine.Find(_selectedLayer) is not { } layer || !ReferenceEquals(layer.ActiveClip, clip)) return null;
        if (_media.SourceSeconds(layer.Id) is { } seconds) return seconds;
        // FFmpeg repeats a whole file in one run and only counts the total time.
        return ClipRange(clip) is { } range && _media.PassTime(layer) is { Length: > 0 } pass ? range.Start + (range.End - range.Start) * pass.Place : null;
    }

    private void RefreshClipTransport()
    {
        if (_inspector.SelectedIndex != ClipTab || !_inspector.IsVisible) return;
        var clip = SelectedClip;
        var visible = !IsPresentationSet && clip is not null && ClipPlayback.Supports(clip.Kind);
        _clipTransport.IsVisible = visible;
        if (!visible) return;
        ReadClipLength(clip!);
        var layer = _engine.Find(_selectedLayer)!;
        var range = ClipRange(clip!);
        var seconds = CurrentClipSeconds();
        double Place(double value) => (value - range!.Value.Start) / (range.Value.End - range.Value.Start);
        var points = clip!.CuePoints;
        if (_cueMarkState != (points, range))
        {
            _cueMarkState = (points, range);
            _cueMarks = range is null || points is null ? [] : [.. Enumerable.Range(0, ClipCuePoints.Count).Select(points.At).OfType<double>().Select(Place)];
        }
        var canJump = _media.AppearsReadyToJump(layer, clip);
        _clipPosition.IsEnabled = canJump && range is not null;
        _clipPosition.Show(seconds is { } now && range is not null ? Place(now) : null, _cueMarks);
        var length = range is { } known ? known.End - known.Start : (double?)null;
        // The rest of the running clip, or the length of one that waits.
        _clipPassed.Text = seconds is { } at ? LayerRow.Countdown(Math.Floor(Math.Max(0, at))) : "";
        _clipRemaining.Text = _media.PassTime(layer) is { } pass && ReferenceEquals(layer.ActiveClip, clip) ? "−" + LayerRow.Countdown(pass.Remaining)
            : length is { } total ? LayerRow.Countdown(total) : "";
        var canSet = seconds is not null && !_engine.PerformanceLocked;
        if (_cuePadState == (points, canJump, canSet)) return;
        _cuePadState = (points, canJump, canSet);
        for (var index = 0; index < _cuePads.Length; index++)
        {
            var pad = _cuePads[index];
            var point = points?.At(index);
            pad.Classes.Set("set", point is not null);
            pad.IsEnabled = point is not null ? canJump : canSet;
            var tip = point is { } time ? $"Jump to {ClipTime.Format(time)}\nRight-click to move or clear it" : "Press while the clip runs to mark this moment";
            if (!Equals(ToolTip.GetTip(pad), tip)) ToolTip.SetTip(pad, tip);
            AutomationProperties.SetHelpText(pad, tip);
        }
    }

    private void PressCuePad(int index)
    {
        if (SelectedClip is not { } clip) return;
        if (clip.CuePoints?.At(index) is { } time) JumpInClip(clip, time);
        else MarkCuePoint(index);
    }

    private void MarkCuePoint(int index)
    {
        if (CurrentClipSeconds() is { } seconds) SetCuePoint(index, seconds);
        else SetStatus("Play the selected clip to mark the current position.");
    }

    private void SetCuePoint(int index, double? seconds)
    {
        if (!CanEdit() || SelectedClip is not { } clip) return;
        var points = (clip.CuePoints ?? new()).With(index, seconds is { } value ? Math.Round(value, 3) : null);
        if (!_engine.SetClipCuePoints(_selectedLayer, clip, clip.CuePoints, points)) { SetStatus("A cue point has to be between In and Out."); return; }
        SetStatus(seconds is { } set ? $"Cue point {index + 1} · {ClipTime.Format(set)}" : $"Cue point {index + 1} cleared");
        RefreshClipTransport();
    }

    private bool JumpInClip(ClipDefinition clip, double seconds)
    {
        if (_engine.Find(_selectedLayer) is not { } layer || !_media.JumpToCuePoint(layer, clip, seconds))
        {
            SetStatus(clip.Playback.Direction == ClipDirection.Forward ? "Jumping needs the running clip, without a transition." : "Only clips that run forwards can jump.");
            return false;
        }
        if (_engine.CueQueued || _engine.FollowActive) _engine.CancelCue();
        return true;
    }

    private bool JumpToSelectedCuePoint(int index) => SelectedClip is { } clip && clip.CuePoints?.At(index) is { } time && JumpInClip(clip, time);
}
