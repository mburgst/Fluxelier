using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using VideoMixer.Core;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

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
        Func<bool> editsLocked, Func<ShowCheckAction, Window, Task<string?>> repairAction)
    {
        _current=current; _diagnostics=diagnostics; _nextCue=nextCue;
        _editsLocked=editsLocked; _repairAction=repairAction;
        Title="Fluxelier · Show check & diagnostics"; Width=820; Height=740; MinWidth=620; MinHeight=500; WindowStartupLocation=WindowStartupLocation.CenterOwner;
        CheckButton=Ui.Button("Check media now",()=> { if(Work.IsCompleted) Work=Check(); },"primary");
        var grid=new Grid { RowDefinitions=new("Auto,Auto,Auto,Auto,*,Auto"),RowSpacing=12,Margin=new Thickness(22) };
        Ui.Place(grid,Ui.Columns("*,Auto", Ui.Text("Prepare your show",24,bold:true), _cueGpuHost),0);
        Ui.Place(grid,Ui.Help("Check files, media metadata, shader resources and clip ranges. Test the selected next cue separately to check first-frame decoding and shader compilation."),0,1);
        Ui.Place(grid,Ui.Card(Ui.Stack(Ui.Text("LIVE DIAGNOSTICS",11,StudioColors.Accent,true),new ScrollViewer { Content=_live,MaxHeight=210 }),12),0,2);
        Ui.Place(grid,Ui.Stack(Summary,_freshness,_actionNotice),0,3);
        Ui.Place(grid,new ScrollViewer { Content=Ui.Stack(BuildCueReadiness(), _results),HorizontalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled },0,4);
        var close = Ui.Button("Close",()=>Close());
        Ui.Place(grid,Ui.DialogFooter(close,CheckButton),0,5); Content=grid;
        _timer.Tick+=(_,_)=>RefreshLive();
        Opened+=(_,_)=> { RefreshLive(); _timer.Start(); Work=Check(); };
        Closed+=(_,_)=> { _closed=true; _timer.Stop(); _stop.Cancel(); _=Release(); };
    }
    private async Task Release()
    {
        try { await Task.WhenAll(Work, RepairWork, CueReadinessWork); }
        finally { _stop.Dispose(); }
    }
    private void RefreshLive()
    {
        _live.Text=_diagnostics();
        var current=_current();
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
        CheckButton.IsEnabled=false; Summary.Text="Inspecting local media…"; _results.Children.Clear(); Report=null;
        _resultActions.Clear(); _actionNotice.Text="";
        try {
            var current=_current(); var snapshot=ProjectStorage.CreateSnapshot(current.Project);
            var report=await ShowPreflight.CheckAsync(snapshot,FfmpegLocator.Find(),FfmpegLocator.FindProbe(),_stop.Token);
            if(_closed)return;
            Report=report; _checkedProject=current.Project; _checkedRevision=current.Revision;
            Summary.Text=$"{report.Resources} resources · {report.Placements} placements · {report.Errors} errors · {report.Warnings} warnings";
            foreach(var item in report.Items.OrderByDescending(i=>i.Severity)) {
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
            RefreshLive();
        } catch(OperationCanceledException) { }
        catch(Exception e) { if(!_closed)Summary.Text="Check failed: "+e.Message; }
        finally { if(!_closed)CheckButton.IsEnabled=true; }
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
    private void OpenShowCheck()
    {
        if(_showCheck is not null) { _showCheck.Activate(); return; }
        _showCheck=new(()=> (_engine.Project,_revision),LiveDiagnostics,
            () => _engine.Project.Show.Cues.FirstOrDefault(cue => cue.Id == _engine.SelectedCueId),
            () => _engine.PerformanceLocked, RunShowCheckAction);
        AttachBlackoutShortcut(_showCheck);
        _showCheck.Closed+=(_,_)=>_showCheck=null;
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
        rows.AddRange(decoders.Select(d=>$"{d.Layer} / {d.Clip}: "+(d.Error is not null ? "ERROR · "+d.Error :
            $"{(d.Paused ? "paused" : d.Ended ? "held / ended" : d.Frames==0 ? "loading" : "playing")} · first {(d.FirstFrameMilliseconds is { } ms ? $"{ms:0} ms" : "pending")} · pipe {d.PipeWaitMilliseconds:0.0} ms · {d.Frames} frames")));
        if(_preview.RenderError is { } error)rows.Add("Program error: "+error);
        rows.AddRange(_engine.Project.Layers.Where(l=>l.ActiveClip?.Playback is { LoopFadeSeconds: >0 } or { LoopBeats: not null })
            .Select(l=>l.Name+" · "+_media.LoopStatus(l.Id)));
        if(_engine.FollowActive)rows.Add(_engine.FollowStatus);
        if(_outputSurface?.RenderError is { } outputError)rows.Add("Output error: "+outputError);
        return string.Join('\n',rows);
    }
}
