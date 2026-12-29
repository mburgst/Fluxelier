using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

internal sealed class ClipCuePointsWindow : Window
{
    private readonly TextBox[] _fields = new TextBox[ClipCuePoints.Count];
    private readonly Button[] _jump = new Button[ClipCuePoints.Count];
    private readonly TextBlock _status = Ui.Help("");
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(150) };

    internal ClipCuePointsWindow(ClipDefinition clip, Func<bool> canEdit, Func<int, bool> canJump, Func<int, bool> jump, int firstPoint = 0)
    {
        Title = "Cue points · " + clip.Name;
        Width = 780; Height = 624; MinWidth = 390; MinHeight = 360;
        Background = Ui.Brush(StudioColors.Background);
        var saved = clip.CuePoints ?? new ClipCuePoints();
        var range = clip.Playback;
        var original = new string[ClipCuePoints.Count];
        var clear = new Button[ClipCuePoints.Count];
        var first = new StackPanel { Spacing = 6 };
        var second = new StackPanel { Spacing = 6 };
        var count = Ui.Text("", 13, StudioColors.Muted);
        var help = Ui.Help("Enter seconds or hh:mm:ss.fff. Jump uses the saved time in the running clip. Clear a field to remove the point on save.");
        void CountFields()
        {
            var filled = _fields.Count(field => !string.IsNullOrWhiteSpace(field.Text));
            count.Text = $"{filled} of {ClipCuePoints.Count} filled";
        }
        for (var index = 0; index < _fields.Length; index++)
        {
            var point = index;
            var time = saved.At(index);
            var label = Ui.Text($"{index + 1:00}", 13, time is null ? StudioColors.Muted : StudioColors.Accent, true);
            original[index] = time is { } value ? ClipTime.Format(value) : "";
            var field = _fields[index] = new TextBox
            {
                MinHeight = 40, MaxLength = 16, PlaceholderText = "hh:mm:ss.fff", Text = original[index]
            };
            AutomationProperties.SetName(field, $"Clip cue point {index + 1}");
            var go = _jump[index] = Ui.Button($"Jump {index + 1}", () =>
            {
                _status.Text = jump(point) ? $"Jumped to saved point {point + 1}." : "Cue point or running clip is unavailable.";
            });
            go.MinHeight = 40;
            go.HorizontalAlignment = HorizontalAlignment.Stretch;
            ToolTip.SetShowOnDisabled(go, true);
            ToolTip.SetTip(go, time is null ? "Save a time to enable this jump." : $"Jump to {original[index]} in the running clip.");
            var remove = clear[index] = Ui.BarButton($"Clear cue point {index + 1}", IconKind.Close, () =>
            {
                if (!canEdit()) return;
                field.Text = "";
                field.Focus();
            }, IconRoom.IconOnly, $"Clear point {index + 1}");
            remove.Width = remove.MinHeight = 40;
            field.PropertyChanged += (_, change) =>
            {
                if (change.Property != TextBox.TextProperty) return;
                remove.IsEnabled = canEdit() && !string.IsNullOrWhiteSpace(field.Text);
                _status.Text = "";
                CountFields();
            };
            (index < ClipCuePoints.Count / 2 ? first : second).Children.Add(Ui.Columns("22,*,84,40", label, field, go, remove));
        }
        CountFields();
        var columns = new Grid { RowDefinitions = new("Auto,Auto"), ColumnDefinitions = new("*,*"), ColumnSpacing = 12 };
        var right = Ui.Card(second, 10);
        Ui.Place(columns, Ui.Card(first, 10), 0);
        Ui.Place(columns, right, 1);
        var scroll = Ui.InspectorScroll(columns);
        scroll.SizeChanged += (_, e) =>
        {
            var wide = e.NewSize.Width >= 690;
            if (columns.ColumnDefinitions.Count == (wide ? 2 : 1)) return;
            columns.ColumnDefinitions = new(wide ? "*,*" : "*");
            Grid.SetColumn(right, wide ? 1 : 0);
            Grid.SetRow(right, wide ? 0 : 1);
            right.Margin = wide ? default : new Thickness(0, 10, 0, 0);
        };
        var apply = Ui.Button("Save cue points", () =>
        {
            if (!canEdit()) return;
            var points = saved;
            for (var index = 0; index < ClipCuePoints.Count; index++)
            {
                var field = _fields[index];
                // Preserve exact saved source times when the operator edits another point.
                if (field.Text?.Trim() == original[index]) continue;
                if (string.IsNullOrWhiteSpace(field.Text)) { points = points.With(index, null); continue; }
                if (!ClipTime.TryParse(field.Text, out var time) || !ClipCuePoints.Valid(range, time))
                {
                    _status.Text = $"Point {index + 1} needs a time at or after In and before Out.";
                    field.Focus();
                    field.SelectAll();
                    return;
                }
                points = points.With(index, time);
            }
            Close(points);
        }, "primary");
        apply.IsDefault = true;
        var cancel = Ui.Button("Close", Close);
        cancel.IsCancel = true;
        var header = Ui.Columns("*,Auto", Ui.Text("Clip cue points", 19, bold: true), count);
        var layout = new Grid { Margin = new Thickness(16), RowDefinitions = new("Auto,Auto,*,Auto,Auto"), RowSpacing = 10 };
        Ui.Place(layout, header, 0);
        Ui.Place(layout, Ui.Stack(Ui.Text(range.RangeLabel, 13, StudioColors.Accent, true), help), 0, 1);
        Ui.Place(layout, scroll, 0, 2);
        Ui.Place(layout, _status, 0, 3);
        Ui.Place(layout, Ui.DialogFooter(cancel, apply), 0, 4);
        Content = layout;
        void Refresh()
        {
            var editable = canEdit();
            apply.IsEnabled = editable;
            if (!editable) _status.Text = "Read only. Reopen this clip after unlocking edits or changing the set.";
            for (var index = 0; index < _fields.Length; index++)
            {
                _fields[index].IsReadOnly = !editable;
                clear[index].IsEnabled = editable && !string.IsNullOrWhiteSpace(_fields[index].Text);
                _jump[index].IsEnabled = saved.At(index) is not null && canJump(index);
            }
        }
        _timer.Tick += (_, _) => Refresh();
        Opened += (_, _) =>
        {
            Refresh();
            var field = _fields[firstPoint];
            if (apply.IsEnabled) { field.Focus(); field.SelectAll(); }
            else cancel.Focus();
            _timer.Start();
        };
        Closed += (_, _) => _timer.Stop();
    }
}

public sealed partial class MainWindow
{
    private bool _editingCuePoints;

    private async Task OpenClipCuePoints(int firstPoint = 0)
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
            layer.Clips.Any(candidate => ReferenceEquals(candidate, clip)) && clip.Source == source &&
            clip.CuePoints == points && range.HasSameDecodeRange(clip.Playback);
        bool Editable() => !_engine.PerformanceLocked && revision == _engine.PerformanceLockRevision && IsCurrent();
        bool CanJump(int index) => IsCurrent() && clip.CuePoints?.At(index) is not null && _media.AppearsReadyToJump(layer, clip);
        bool Jump(int index)
        {
            if (!CanJump(index) || clip.CuePoints?.At(index) is not { } time || !_media.JumpToCuePoint(layer, clip, time)) return false;
            if (_engine.CueQueued || _engine.FollowActive) _engine.CancelCue();
            return true;
        }
        try
        {
            var window = new ClipCuePointsWindow(clip, Editable, CanJump, Jump, firstPoint);
            if (await window.ShowToolDialog<ClipCuePoints?>(this) is { } update && Editable())
                SetStatus(_engine.SetClipCuePoints(layer.Id, clip, points, update)
                    ? "Cue points saved · Undo available" : "Clip or cue points changed. Reopen the editor.");
        }
        finally { _editingCuePoints = false; }
    }
}
