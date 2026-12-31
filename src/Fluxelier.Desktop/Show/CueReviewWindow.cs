using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Threading;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private CueReviewWindow? _cueReview;

    private void OpenCueReview()
    {
        if (_cueReview is not null) { _cueReview.Activate(); return; }
        if (IsPresentationSet || _engine.SelectedCueId is null) return;
        var review = _cueReview = new CueReviewWindow(_engine, cue =>
        {
            var ready = CuePreparation.ReadyForSelection(_engine, _media, cue.Id) is not null;
            var (label, color, detail) = LiveCueReadiness(cue, _engine.PreparedCue, ready);
            if (_engine.PreparedCue is { } plan && plan.Cue.Id != cue.Id)
                return ($"{label} instead · {plan.Cue.Name}", StudioColors.Pending);
            if (_engine.IsRecordingGesture) return ("Go locked · recording gesture", StudioColors.Pending);
            if (label == "Unavailable") return (detail, color);
            return (label, color);
        });
        review.Closed += (_, _) => _cueReview = null;
        review.ShowTool(this);
    }
}

/// <summary>A local read-only comparison. Never prepares a cue or requests new media.</summary>
internal sealed class CueReviewWindow : Window
{
    private readonly MixerEngine _engine;
    private readonly MixerProject _project;
    private readonly Func<ShowCue, (string Label, string Color)> _readiness;
    private readonly TextBlock _title = Ui.Text("", 23, bold: true);
    private readonly TextBlock _status = Ui.Text("", 14, bold: true);
    private readonly TextBlock _summary = Ui.Text("", 14);
    private readonly TextBlock _detail = Ui.Text("", 13, StudioColors.Muted);
    private readonly TextBlock _warning = Ui.Text("", 13, StudioColors.Pending, true);
    private readonly StackPanel _rows = new() { Spacing = 5 };
    private readonly ScrollViewer _scroll;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(300) };
    internal CheckBox TargetsOnly { get; } = new() { Content = "Targets only", MinHeight = 38 };
    internal CueReview? Snapshot { get; private set; }
    internal int VisibleRows => _rows.Children.Count;
    internal string? Warning => _warning.Text;
    internal string? Readiness => _status.Text;

    internal CueReviewWindow(MixerEngine engine, Func<ShowCue, (string Label, string Color)> readiness)
    {
        _engine = engine;
        _project = engine.Project;
        _readiness = readiness;
        Title = $"{Program.ProductName} · Review next cue";
        (Width, Height, MinWidth, MinHeight) = (830, 530, 640, 380);
        Background = Ui.Brush(StudioColors.Background);
        var page = new Grid { Margin = new Thickness(18), RowDefinitions = new("Auto,Auto,Auto,*,Auto,Auto"), RowSpacing = 9 };
        var heading = Ui.Stack(Ui.Text("NEXT CUE  ·  LOCAL", 11, StudioColors.Accent, true), _title);
        heading.Spacing = 3;
        Ui.Place(page, Ui.Columns("3*,2*", heading, _status), 0);
        _status.HorizontalAlignment = HorizontalAlignment.Right;
        AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);
        Ui.Place(page, Ui.Columns("*,Auto", _summary, TargetsOnly), 0, 1);
        Ui.Place(page, Columns(Cell("LAYER"), Cell("CURRENT CLIP"), Cell("CUE TARGET"), Cell("ACTION")), 0, 2);
        _scroll = new ScrollViewer
        {
            Content = _rows, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        Ui.Place(page, _scroll, 0, 3);
        Ui.Place(page, _warning, 0, 4);
        var close = Ui.Button("Close", Close);
        close.MinHeight = 40;
        close.IsCancel = true;
        var details = Ui.Stack(_detail, Ui.Help("Current mix settings only. Prepare checks local media. No clips start here."));
        details.Spacing = 3;
        Ui.Place(page, Ui.Columns("*,Auto", details, close), 0, 5);
        Content = page;
        TargetsOnly.IsCheckedChanged += (_, _) => DisplayRows(reset: true);
        _timer.Tick += (_, _) => { if (WindowState != WindowState.Minimized) UpdateReview(); };
        Opened += (_, _) =>
        {
            _engine.Changed += Changed;
            _timer.Start();
            UpdateReview();
        };
        Closed += (_, _) =>
        {
            _timer.Stop();
            _engine.Changed -= Changed;
        };
    }

    private void Changed(ChangeKind kind)
    {
        if (!ReferenceEquals(_project, _engine.Project) || _engine.Project.Mode != SetMode.Vj) Close();
    }

    private void UpdateReview()
    {
        var next = CueReview.Read(_engine);
        var changed = !ReferenceEquals(next?.Cue, Snapshot?.Cue);
        if (changed || next is not null && !next.Rows.SequenceEqual(Snapshot!.Rows))
        {
            Snapshot = next;
            DisplayRows(changed);
        }
        else Snapshot = next;
        TargetsOnly.IsEnabled = next is not null;
        Label(_title, next?.Cue.Name ?? "Select a cue in Show or Next");
        if (next is null)
        {
            Label(_summary, "");
            Label(_status, "");
            Label(_detail, "");
            Label(_warning, "");
            return;
        }
        var (label, color) = _readiness(next.Cue);
        var blocked = next.MissingLook || next.Rows.Any(row => row.Change is CueChange.Missing or CueChange.Unsupported);
        Label(_status, blocked ? "Check targets" : label);
        _status.Foreground = Ui.Brush(blocked ? StudioColors.Danger : color);
        var kept = next.Rows.Count(row => !row.IsTarget && row.Current is not null);
        var hidden = next.Rows.Count(row => row.IsTarget && row.HiddenBy is not null);
        var count = next.Cue.Clips.Length;
        Label(_summary, $"{count} {(count == 1 ? "target" : "targets")}     {kept} unchanged" +
            (hidden == 0 ? "" : $"     {hidden} hidden now"));
        var timing = LaunchGrid.Choices.First(x => x.Value == _project.LaunchQuantization).Name;
        Label(_detail, $"Grid · {timing}" + (next.Look is null ? "" : $"     Look · {next.Look}") +
            (next.Follow is null ? "" : $"     Follow · {next.Follow}"));
        var warnings = new List<string>();
        if (next.MissingLook) warnings.Add("Missing look");
        if (blocked) warnings.Add("This cue cannot start");
        if (_project.Blackout) warnings.Add("Blackout on");
        if (_project.MasterOpacity == 0) warnings.Add("Master at 0%");
        if (_engine.FollowActive) warnings.Add(_engine.FollowStatus);
        Label(_warning, string.Join("  ·  ", warnings));
        _warning.IsVisible = warnings.Count > 0;
    }

    private static void Label(TextBlock block, string text)
    {
        if (block.Text == text) return;
        block.Text = text;
        ToolTip.SetTip(block, text);
    }

    private static Grid Columns(Control layer, Control current, Control next, Control action)
    {
        var grid = Ui.Columns("1.2*,1.5*,1.5*,104", layer, current, next, action);
        grid.Margin = new Thickness(10, 0);
        return grid;
    }

    private static TextBlock Cell(string label, string color = StudioColors.Muted, bool strong = false)
    {
        var cell = Ui.Text(label, strong ? 14 : 12, color, strong);
        ToolTip.SetTip(cell, label);
        return cell;
    }

    private void DisplayRows(bool reset)
    {
        _rows.Children.Clear();
        if (reset) _scroll.Offset = default;
        if (Snapshot is null) return;
        foreach (var row in Snapshot.Rows)
        {
            if (TargetsOnly.IsChecked == true && !row.IsTarget) continue;
            var color = row.Change switch
            {
                CueChange.Missing or CueChange.Unsupported => StudioColors.Danger,
                CueChange.Start => StudioColors.Live,
                CueChange.Keep => StudioColors.Muted,
                _ => StudioColors.Accent
            };
            var name = row.LayerNumber == 0 ? row.Layer : $"{row.LayerNumber:00}   {row.Layer}";
            var layer = Ui.Stack(Cell(name, StudioColors.Text, true));
            layer.Spacing = 3;
            if (row.HiddenBy is { } reason) layer.Children.Add(Cell(reason, StudioColors.Pending));
            var current = Ui.Stack(Cell(row.Current ?? "—", StudioColors.Muted, true));
            current.Spacing = 3;
            if (row.Paused) current.Children.Add(Cell("Paused", StudioColors.Selection));
            var next = Ui.Stack(Cell(row.Target ?? (row.IsTarget ? "Missing clip" : "—"), row.IsTarget ? StudioColors.Text : StudioColors.Muted, true));
            next.Spacing = 3;
            if (row.Queued is { } queue) next.Children.Add(Cell((row.IsTarget ? "Go clears queue · " : "Still queued · ") + queue, StudioColors.Pending));
            var action = row.Change == CueChange.Unsupported ? "Matrix only" : row.Change.ToString();
            var content = Columns(layer, current, next, Cell(action, color, true));
            _rows.Children.Add(new Border
            {
                Child = content, MinHeight = 51, Padding = new Thickness(0, 7),
                Background = Ui.Brush(row.IsTarget ? StudioColors.Raised : StudioColors.Surface),
                BorderBrush = Ui.Brush(color), BorderThickness = new Thickness(3, 0, 0, 0), CornerRadius = new CornerRadius(4)
            });
        }
    }
}
