using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using VideoMixer.Core;

namespace VideoMixer.Desktop;

internal sealed class ClipCuePointsWindow : Window
{
    private readonly TextBox[] _fields = new TextBox[ClipCuePoints.Count];
    private readonly Button[] _jump = new Button[ClipCuePoints.Count];
    private readonly TextBlock _status = Ui.Help("");
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(150) };

    internal ClipCuePointsWindow(ClipDefinition clip, Func<bool> canEdit, Func<int, bool> canJump, Func<int, bool> jump, Action blackout)
    {
        Title = "Cue points · " + clip.Name;
        Width = 480; SizeToContent = SizeToContent.Height; CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var fields = Ui.Stack(Ui.Help("Enter four optional source times within the clip range. Jump uses the saved point in the running clip."),
            Ui.Text(clip.Playback.RangeLabel, 12, StudioColors.Muted, bold: true));
        for (var index = 0; index < _fields.Length; index++)
        {
            var point = index;
            _fields[index] = new TextBox
            {
                MinHeight = 40, MaxLength = 16, PlaceholderText = "hh:mm:ss.fff",
                Text = clip.CuePoints?.At(index) is { } time ? ClipTime.Format(time) : ""
            };
            AutomationProperties.SetName(_fields[index], $"Clip cue point {index+1}");
            _jump[index] = Ui.Button($"Jump {index+1}", () =>
            {
                _status.Text = jump(point) ? $"Jumped to cue point {point+1}." : "Cue point or running clip is unavailable.";
            });
            _jump[index].MinHeight = 40;
            fields.Children.Add(Ui.Columns("54,*,Auto", Ui.Text($"{index+1}"), _fields[index], _jump[index]));
        }
        var apply = Ui.Button("Save cue points", () =>
        {
            if (!canEdit()) return;
            var points = new double?[ClipCuePoints.Count];
            for (var index = 0; index < points.Length; index++)
            {
                if (string.IsNullOrWhiteSpace(_fields[index].Text)) continue;
                if (!ClipTime.TryParse(_fields[index].Text, out var time) || !ClipCuePoints.Valid(clip.Playback, time))
                {
                    _status.Text = $"Cue point {index+1} must be between In and Out.";
                    return;
                }
                points[index] = time;
            }
            Close(new ClipCuePoints(points[0], points[1], points[2], points[3]));
        }, "primary");
        apply.IsDefault = true;
        var cancel = Ui.Button("Close", Close);
        cancel.IsCancel = true;
        fields.Children.Add(_status);
        fields.Children.Add(Ui.DialogFooter(cancel, apply));
        Content = new Border { Padding = new Thickness(16), Child = fields };
        void Refresh()
        {
            apply.IsEnabled = canEdit();
            for (var index = 0; index < _fields.Length; index++)
            {
                _fields[index].IsReadOnly = !apply.IsEnabled;
                _jump[index].IsEnabled = canJump(index);
            }
        }
        _timer.Tick += (_, _) => Refresh();
        Opened += (_, _) => { Refresh(); (apply.IsEnabled ? (Control)_fields[0] : cancel).Focus(); _timer.Start(); };
        Closed += (_, _) => _timer.Stop();
        AddHandler(KeyUpEvent, (_, e) =>
        {
            if (e.Key != Key.F12 || e.KeyModifiers != KeyModifiers.None) return;
            blackout();
            e.Handled = true;
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
    }
}

public sealed partial class MainWindow
{
    private bool _editingCuePoints;

    private async Task OpenClipCuePoints()
    {
        if (_editingCuePoints || IsPresentationSet || _engine.Find(_selectedLayer) is not { } layer ||
            SelectedClip is not { } clip || !ClipPlayback.Supports(clip.Kind)) return;
        _editingCuePoints = true;
        var project = _engine.Project;
        var revision = _engine.PerformanceLockRevision;
        var points = clip.CuePoints;
        var source = clip.Source;
        var range = clip.Playback;
        bool IsCurrent() => ReferenceEquals(project, _engine.Project) && ReferenceEquals(layer, _engine.Find(layer.Id)) &&
            layer.Clips.Any(candidate => ReferenceEquals(candidate, clip)) && clip.Source == source && range.HasSameDecodeRange(clip.Playback);
        bool CanJump(int index) => IsCurrent() && clip.CuePoints?.At(index) is not null && _media.CanJumpToCuePoint(layer, clip);
        bool Jump(int index)
        {
            if (!CanJump(index) || clip.CuePoints?.At(index) is not { } time || !_media.JumpToCuePoint(layer, clip, time)) return false;
            if (_engine.CueQueued || _engine.FollowActive) _engine.CancelCue();
            return true;
        }
        try
        {
            var window = new ClipCuePointsWindow(clip, () => CanEdit(revision) && IsCurrent(), CanJump, Jump,
                () => _engine.Execute(new(ControlAction.Blackout)));
            if (await window.ShowToolDialog<ClipCuePoints?>(this) is { } update && CanEdit(revision) && IsCurrent())
                SetStatus(_engine.SetClipCuePoints(layer.Id, clip, points, update)
                    ? "Cue points saved · Undo available" : "Clip or cue points changed; reopen the editor.");
        }
        finally { _editingCuePoints = false; }
    }
}
