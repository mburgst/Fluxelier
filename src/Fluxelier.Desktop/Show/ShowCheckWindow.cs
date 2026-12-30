using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using Fluxelier.Core;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

internal sealed partial class ShowCheckWindow : Window
{
    private readonly Func<(MixerProject Project,long Revision)> _current;
    private readonly Func<string> _diagnostics;
    private readonly Func<bool> _editsLocked;
    private readonly Func<ShowCheckAction, Window, Task<string?>> _repairAction;
    private readonly CancellationTokenSource _stop=new();
    private readonly DispatcherTimer _timer=new() { Interval=TimeSpan.FromSeconds(1) };
    private readonly TextBlock _live=Ui.Help("");
    internal TextBlock Summary { get; }=Ui.Help("Ready to inspect the session and its entire media library.");
    private readonly TextBlock _freshness=Ui.Help("");
    private readonly TextBlock _actionNotice=Ui.Help("");
    private readonly StackPanel _results=new() { Spacing=8 };
    private readonly List<(Button Button, ShowCheckAction Action)> _resultActions = [];
    internal Button CheckButton { get; }
    internal ShowCheckReport? Report { get; private set; }
    internal Task Work { get; private set; }=Task.CompletedTask;
    internal Task RepairWork { get; private set; } = Task.CompletedTask;
    internal Button? ResultActionButton(ShowCheckAction action) => _resultActions.FirstOrDefault(row => row.Action == action).Button;
    private MixerProject? _checkedProject; private long _checkedRevision; private bool _closed;
    private bool _repairing;
    public ShowCheckWindow(Func<(MixerProject,long)> current, Func<string> diagnostics, Func<ShowCue?> nextCue,
        Func<bool> editsLocked, Func<ShowCheckAction, Window, Task<string?>> repairAction, MediaChecks mediaChecks,
        Func<ReadinessSnapshot> readiness, Action mapping, Action nodes, bool overview)
    {
        _current = current;
        _diagnostics = diagnostics;
        _nextCue = nextCue;
        _editsLocked = editsLocked;
        _repairAction = repairAction;
        _mediaChecks = mediaChecks;
        _readiness = readiness;
        Title = "Fluxelier · Show readiness";
        Width = 820;
        Height = overview ? 590 : 670;
        MinWidth = 620;
        MinHeight = 500;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        CheckButton = Ui.Button("Check media now", StartCheck, "primary");
        _cancelScan = Ui.Button("Cancel check", () => _scan?.Cancel());
        _viewReport = Ui.Button("View report", () => ShowPage(1), "small");
        _mapping = Ui.Button("Output mapping…", mapping, "small");
        var grid = new Grid { RowDefinitions = new("Auto,Auto,*,Auto"), RowSpacing = 14, Margin = new Thickness(22) };
        var heading = Ui.Columns("*,Auto", Ui.Text("Show readiness", 24, bold: true), _cueGpuHost);
        Ui.Place(grid, heading, 0);
        _pages.HorizontalAlignment = HorizontalAlignment.Left;
        _pages.Chosen += ShowPage;
        Ui.Place(grid, _pages, 0, 1);
        _sections =
        [
            BuildOverview(nodes),
            Ui.Stack(Ui.Help("Check original files, metadata, shader resources and clip ranges. Use Next cue to test the first frame separately."),
                Summary, _freshness, _results),
            BuildCueReadiness(),
            Ui.Card(Ui.Stack(Ui.Text("Live diagnostics", 16, bold: true), _live))
        ];
        for (var index = 0; index < _sections.Length; index++)
        {
            var scroll = new ScrollViewer
            {
                Content = _sections[index], AllowAutoHide = false, Padding = new Thickness(0, 0, 8, 0),
                HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled
            };
            _sections[index] = scroll;
            Ui.Place(grid, scroll, 0, 2);
        }
        var footer = Ui.DialogFooter(Ui.Button("Close", Close), _cancelScan, CheckButton);
        Ui.Place(grid, Ui.Stack(_actionNotice, footer), 0, 3);
        Content = grid;
        _timer.Tick += (_, _) => RefreshLive();
        Opened += (_, _) =>
        {
            _mediaChecks.Match(_current().Project);
            if (overview && _mediaChecks.Last is { } result) DisplayReport(result);
            else if (overview && _mediaChecks.Failure is { } failure) Summary.Text = failure;
            ShowPage(overview ? 0 : 1);
            _timer.Start();
            if (!overview) StartCheck();
        };
        Closed += (_, _) => { _closed = true; _timer.Stop(); _stop.Cancel(); _ = Release(); };
    }

    internal void StartCheck()
    {
        if (!_closed && Work.IsCompleted && !_mediaChecks.Busy && !_repairing) Work = Check();
    }

    private async Task Release()
    {
        try { await Task.WhenAll(Work, RepairWork, CueReadinessWork); }
        finally { _stop.Dispose(); }
    }
    private void RefreshLive()
    {
        var current = _current();
        _mediaChecks.Match(current.Project);
        if (_checkedProject is not null && !ReferenceEquals(current.Project, _checkedProject))
        {
            _checkedProject = null;
            Report = null;
            _resultActions.Clear();
            _results.Children.Clear();
            _actionNotice.Text = "";
            Summary.Text = "The set changed. Check the current files again.";
        }
        if (CurrentPage == 0) RefreshOverview();
        if (CurrentPage == 1 && Report is not null && _results.Children.Count == 0 && _mediaChecks.Last is { } result)
            BuildReportCards(result);
        if (CurrentPage == 3) _live.Text = _diagnostics();
        _actionNotice.IsVisible = !string.IsNullOrEmpty(_actionNotice.Text);
        _cancelScan.IsVisible = _scan is not null;
        _cancelScan.IsEnabled = _scan is { IsCancellationRequested: false };
        CheckButton.IsEnabled = !_mediaChecks.Busy && !_repairing;
        var matches = ReferenceEquals(current.Project,_checkedProject) && current.Revision==_checkedRevision;
        _freshness.Text=Report is null ? "" : matches
            ? _editsLocked() ? "Snapshot is current. Unlock edits to use repair actions." : "Snapshot matches the current session. Files can still change on disk."
            : "Session changed since this check. Run Check media now to update the report.";
        var editsLocked = _editsLocked();
        foreach (var (button, action) in _resultActions)
            button.IsEnabled = matches && !_repairing && !(action.EditsSet && editsLocked);
        RefreshCueReadiness();
    }
    private async Task Check()
    {
        CheckButton.IsEnabled = false;
        Summary.Text = "Inspecting local media…";
        _results.Children.Clear();
        Report = null;
        _resultActions.Clear();
        _actionNotice.Text = "";
        using var scan = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        _scan = scan;
        try
        {
            var current = _current();
            var pending = _mediaChecks.Run(current.Project, current.Revision, scan.Token);
            RefreshLive();
            var result = await pending;
            if (_closed) return;
            if (result is not null) DisplayReport(result);
            else Summary.Text = scan.IsCancellationRequested ? "Check cancelled." :
                _mediaChecks.Failure ?? "The set changed. Check the current files again.";
        }
        finally
        {
            _scan = null;
            if (!_closed) RefreshLive();
        }
    }

    private void DisplayReport(MediaChecks.Result current)
    {
        var report = current.Report;
        Report = report;
        _checkedProject = current.Project;
        _checkedRevision = current.Revision;
        Summary.Text = $"{current.At:HH:mm:ss} · {current.Summary}";
    }

    // Large sets can have hundreds of findings. Build repair controls only on the Media page.
    private void BuildReportCards(MediaChecks.Result current)
    {
        foreach (var item in current.Report.Items.OrderByDescending(i => i.Severity))
        {
            var heading=Ui.Text(item.Severity+" · "+item.Subject,12,item.Severity==CheckSeverity.Error ? StudioColors.Danger : item.Severity==CheckSeverity.Warning ? StudioColors.Pending : StudioColors.Live,true);
            ToolTip.SetTip(heading,item.Subject);
            var card = Ui.Stack(heading, Ui.Help(item.Detail));
            if (item.Actions.Count != 0)
            {
                var actions = new WrapPanel { ItemSpacing = 8, LineSpacing = 8 };
                foreach (var action in item.Actions)
                {
                    var button = CreateActionButton(action, current.Project, current.Revision);
                    _resultActions.Add((button, action));
                    actions.Children.Add(button);
                }
                card.Children.Add(actions);
            }
            _results.Children.Add(Ui.Card(card,10));
        }
    }
    private Button CreateActionButton(ShowCheckAction action, MixerProject project, long revision, Func<bool>? isCurrent = null)
    {
        var label = action.Kind switch
        {
            ShowCheckActionKind.SystemInfo => "System info…",
            ShowCheckActionKind.InspectResource => "Inspect media…",
            ShowCheckActionKind.RelinkResource => "Relink media…",
            ShowCheckActionKind.PreviewLiveInput => "Open input preview…",
            ShowCheckActionKind.RevealClip => "Show in matrix",
            ShowCheckActionKind.TrimClip => "Trim & playback…",
            ShowCheckActionKind.ChoosePoster => "Choose poster…",
            ShowCheckActionKind.RevealSlice => "Show slice…",
            ShowCheckActionKind.RevealCue => "Show cue",
            _ => throw new ArgumentOutOfRangeException(nameof(action))
        };
        var button = Ui.Button(label, () =>
        {
            if (!_closed && !_repairing) RepairWork = RunRepairAction(action, project, revision, isCurrent);
        });
        button.MinHeight = 44;
        if (action.Kind == ShowCheckActionKind.RevealClip && project.Layers.FirstOrDefault(layer => layer.Id == action.LayerId) is { } layer)
        {
            var slot = layer.Clips.FindIndex(clip => clip?.Id == action.ClipId);
            if (slot >= 0 && layer.Clips[slot] is { Patch: not null } patch)
            {
                var location = $"Show {layer.Name} / {slot + 1:00} · {patch.Name}";
                button.Content = Ui.Text(location, 13);
                button.MaxWidth = 380;
                Avalonia.Automation.AutomationProperties.SetName(button, location);
                ToolTip.SetTip(button, location);
            }
        }
        button.IsEnabled = CanRunAction(action, project, revision);
        return button;
    }

    private bool CanRunAction(ShowCheckAction action, MixerProject project, long revision)
    {
        var current = _current();
        return !_repairing && ReferenceEquals(current.Project, project) && current.Revision == revision &&
            !(action.EditsSet && _editsLocked());
    }

    private async Task RunRepairAction(ShowCheckAction action, MixerProject project, long revision, Func<bool>? isCurrent)
    {
        // Timers update the visible affordance, but revalidate before any action reaches the control owner.
        if (!CanRunAction(action, project, revision) || isCurrent?.Invoke() == false)
        {
            _actionNotice.Text = action.EditsSet && _editsLocked() ? MixerEngine.PerformanceLockMessage
                : "The set changed. Run the check again before using this result.";
            RefreshLive();
            return;
        }
        _repairing = true;
        _actionNotice.Text = "";
        try
        {
            var notice = await _repairAction(action, this);
            if (!_closed) _actionNotice.Text = notice ?? "";
        }
        catch (Exception error)
        {
            if (!_closed) _actionNotice.Text = error.Message;
            AppLog.Write(error.ToString());
        }
        finally
        {
            _repairing = false;
            if (!_closed) RefreshLive();
        }
    }
}

public sealed partial class MainWindow
{
    private ShowCheckWindow? _showCheck;
    private void OpenReadiness() => OpenShowCheckPage(overview: true);
    private void OpenShowCheck() => OpenShowCheckPage(overview: false);

    private void OpenShowCheckPage(bool overview)
    {
        if (_showCheck is not null)
        {
            _showCheck.ShowPage(overview ? 0 : 1);
            if (!overview) _showCheck.StartCheck();
            _showCheck.Activate();
            return;
        }
        _showCheck = new(() => (_engine.Project, _revision), LiveDiagnostics,
            () => _engine.Project.Show.Cues.FirstOrDefault(cue => cue.Id == _engine.SelectedCueId),
            () => _engine.PerformanceLocked, RunShowCheckAction, _mediaChecks, ReadReadiness,
            OpenOutputMapping, OpenNodes, overview);
        _showCheck.Closed += (_, _) => _showCheck = null;
        _showCheck.ShowTool(this);
    }

    private string LiveDiagnostics()
    {
        string Surface(string name,Rendering.MixerSurface surface) {
            var timing=surface.CpuTimings.Read();
            return $"{name}: {surface.FramesPerSecond:0} FPS · {surface.LastEffectPasses} FX passes · CPU callback median {timing.Median:0.0} / p95 {timing.P95:0.0} ms ({timing.Count} samples)";
        }
        var rows=new List<string> { Surface("Program",_preview) };
        if(_outputSurface is not null)rows.Add(Surface("Output",_outputSurface));
        rows.Add("CPU callback includes uploads/driver waits; it is not GPU execution time. Pipe wait excludes deliberate frame pacing.");
        var decoders=_media.Diagnostics();
        rows.Add($"{decoders.Count} active media decoder(s) · {_media.ExtraDecoderCount} prepared/outgoing/loop · {_media.RetiringCount} retiring · first frame measured since decoder request");
        var patchDecoders = _media.PatchDecoderCount;
        if (patchDecoders > 0) rows.Add($"{patchDecoders} / {MediaPool.MaximumPatchDecoders} patch file decoders in use");
        foreach (var layer in _engine.Project.Layers)
            if (_media.PatchFor(layer.Id)?.Error is { } patchError) rows.Add($"{layer.Name} / {layer.ActiveClip?.Name} · {patchError}");
        rows.AddRange(decoders.Select(d=>$"{d.Layer} / {d.Clip} · {d.Decoder} · "+(d.Error is not null ? "ERROR · "+d.Error :
            $"{(d.Paused ? "paused" : d.Ended ? "held / ended" : d.Frames==0 ? "loading" : "playing")} · first {(d.FirstFrameMilliseconds is { } ms ? $"{ms:0} ms" : "pending")} · pipe {d.PipeWaitMilliseconds:0.0} ms · {d.Frames} frames")));
        if(_preview.RenderError is { } error)rows.Add("Program error: "+error);
        rows.AddRange(_engine.Project.Layers.Where(l=>l.ActiveClip?.Playback is { LoopFadeSeconds: >0 } or { LoopBeats: not null })
            .Select(l=>l.Name+" · "+_media.LoopStatus(l.Id)));
        if(_engine.FollowActive)rows.Add(_engine.FollowStatus);
        if(_outputSurface?.RenderError is { } outputError)rows.Add("Output error: "+outputError);
        return string.Join('\n',rows);
    }
}
