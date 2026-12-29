using Fluxelier.Core;

namespace Fluxelier.Network;

public sealed record NodeCueRequest(Guid Ticket,Guid CueId,int Version=1,NodeCueSchedule? Schedule=null);
public sealed record NodeCueInfo(Guid Id,string Name,int Layers,bool Follows);
public enum NodeCuePhase { Preparing, Ready, Invalid, Started, Armed, Scheduled, Missed, Cancelled }
public sealed record NodeCueState(Guid Ticket,Guid CueId,NodeCuePhase Phase,string Detail,double? StartAtMs=null,double? ActualStartMs=null,double? UncertaintyMs=null);
public sealed record NodeCueCapability(NodeCueInfo[] Catalog,NodeCueState? Preparation,int Version=1);

public sealed partial class NodeSession
{
    private sealed record CueLease(NodeCueRequest Request,Guid Layout,CueLaunchPlan Plan,(LayerState Layer,long Revision,bool Paused)[] Live);
    private CueLease? _cueLease;
    private NodeCueState? _cueState;
    private bool _cueInvalidated;
    private NodeCueSchedule? _schedule;
    private bool _scheduleCommitted;
    private double _lastScheduleTick;
    public Func<CueLaunchPlan,string?> CuePreparationDetail { get; set; }=_=>null;

    private NodeCueCapability CueSnapshot()
    {
        RefreshCue();
        if (_engine.Project.Mode == SetMode.Presentation) return new([], null);
        return new(_engine.Project.Show.Cues.Select(c=>new NodeCueInfo(c.Id,Short(c.Name),c.Clips.Length,c.Follow is { Mode:not CueFollowMode.Off })).ToArray(),_cueState);
    }
    private void RefreshCue()
    {
        if(_cueLease is not { } lease)return;
        if(_cueInvalidated || Layout!=lease.Layout || !ReferenceEquals(_engine.PreparedCue,lease.Plan) || !lease.Plan.IsCurrent(_engine) ||
            _engine.CueQueued || _engine.QueuedLaunches.Count>0 || _engine.IsRecordingGesture ||
            lease.Live.Any(l=>l.Layer.PlaybackRevision!=l.Revision || l.Layer.Paused!=l.Paused)) {
            FailCue(NodeCuePhase.Invalid,"Something changed on the node. Prepare again."); return;
        }
        var output=_output();
        var ready=_engine.CueReady?.Invoke(lease.Plan)==true && output.Open && output.Error is null;
        if(_schedule is { } schedule) {
            var now=NodeTiming.Now(_clock);
            if(now<_lastScheduleTick || !ready) { FailCue(NodeCuePhase.Missed,"The cue was not ready in time. It does not start late."); return; }
            _lastScheduleTick=now;
            _cueState=new(lease.Request.Ticket,lease.Request.CueId,_scheduleCommitted ? NodeCuePhase.Scheduled : NodeCuePhase.Armed,
                _scheduleCommitted ? "Scheduled" : "Ready · waiting for the others",schedule.StartAtMs,UncertaintyMs:schedule.UncertaintyMs);
            return;
        }
        var detail=!output.Open ? "Open the output of the node first." : output.Error is not null ? "Its output reports an error." :
            ready ? "Ready" : CuePreparationDetail(lease.Plan) ?? "Loading";
        _cueState=new(lease.Request.Ticket,lease.Request.CueId,ready ? NodeCuePhase.Ready : NodeCuePhase.Preparing,Short(detail));
    }
    private string? ApplyCue(NodeCommand command)
    {
        if(command.Cue is not { Version:1 } request || request.Ticket==Guid.Empty || request.CueId==Guid.Empty)return "Invalid cue request or extension version.";
        if(command.Action is not (NodeAction.CueArm or NodeAction.CueCommit) && request.Schedule is not null)return "Unexpected start schedule.";
        RefreshCue();
        if(command.Action==NodeAction.CuePrepare) {
            if(_cueLease is not null || _engine.PreparedCue is not null || _engine.FollowActive || _engine.CueQueued || _engine.QueuedLaunches.Count>0 || _engine.IsRecordingGesture)
                return "The node is busy with a cue, a queued start or a gesture of its own. Cancel that first.";
            if(_cueState?.Ticket==request.Ticket)return "This preparation is used up. Prepare again.";
            if(_engine.CueReady is null || !_engine.PrepareCue(request.CueId) || _engine.PreparedCue is not { } plan)return "The cue cannot be prepared. Its clips may be missing, or a transition is running.";
            _cueInvalidated=false;
            _cueLease=new(request,Layout,plan,plan.Clips.Select(t=>(t.Layer,t.Layer.PlaybackRevision,t.Layer.Paused)).ToArray());
            RefreshCue(); return null;
        }
        if(_cueState is not { } state || state.Ticket!=request.Ticket || state.CueId!=request.CueId)return "This preparation is over. Prepare again.";
        if(command.Action==NodeAction.CueCancel) {
            // Cancellation arriving after the start must report what happened, never erase the acknowledgement.
            if(_cueLease is not null)FailCue(NodeCuePhase.Cancelled,"Cancelled");
            return null;
        }
        if(command.Action==NodeAction.CueCheck)return null;
        if(_cueLease is not { } current)return "This preparation is over. Nothing started.";
        if(command.Action==NodeAction.CueArm) {
            var now=NodeTiming.Now(_clock);
            if(state.Phase!=NodeCuePhase.Ready || request.Schedule is not { } scheduled || !ValidSchedule(scheduled,now) ||
                scheduled.StartAtMs-now<NodeTiming.MinimumArmLeadMs)return "There was not enough time or the clocks did not match. Nothing starts.";
            if(scheduled.SharedMediaTime && !CanShareMediaTime(current.Plan))return "This cue cannot keep media in step. Turn off Follow, Loop fade and Set tempo in its clips, or start without it.";
            _schedule=scheduled; _scheduleCommitted=false; _lastScheduleTick=now; RefreshCue(); return null;
        }
        if(command.Action==NodeAction.CueCommit) {
            var now=NodeTiming.Now(_clock);
            if(state.Phase!=NodeCuePhase.Armed || request.Schedule is not { } scheduled || scheduled!=_schedule || !ValidSchedule(scheduled,now) ||
                scheduled.StartAtMs-now<NodeTiming.MinimumCommitLeadMs)return "The start came too late. Nothing starts.";
            _scheduleCommitted=true; RefreshCue(); return null;
        }
        if(state.Phase!=NodeCuePhase.Ready)return "Cue is not ready. Nothing started.";
        return StartCue(current,state,NodeTiming.Now(_clock));
    }
    private string? StartCue(CueLease current,NodeCueState state,double now)
    {
        var shared=_schedule?.SharedMediaTime==true;
        // Consume the lease before committing; the resulting playback event must never re-arm it.
        _cueLease=null; _schedule=null; _scheduleCommitted=false;
        if(!_engine.GoPreparedCueImmediately(current.Plan)) {
            if(ReferenceEquals(_engine.PreparedCue,current.Plan))_engine.CancelCue();
            _cueState=state with { Phase=NodeCuePhase.Invalid,Detail="The node did not start it. Prepare again." }; return _cueState.Detail;
        }
        if(shared && state.StartAtMs is { } origin)StartMediaTime(current.Plan,current.Request,origin);
        _cueState=state with { Phase=NodeCuePhase.Started,ActualStartMs=now,Detail=state.StartAtMs is { } due ?
            $"Started · {now-due:0.0} ms after the common moment" : "Started" }; return null;
    }
    /// <summary>Called by the host's control-owner tick, never a worker thread or GL callback.</summary>
    public void AdvanceScheduledCues()
    {
        if(_schedule is not { } schedule)return;
        var now=NodeTiming.Now(_clock);
        if(_cueInvalidated || now<_lastScheduleTick) { RefreshCue(); return; }
        _lastScheduleTick=now;
        if(!_scheduleCommitted) {
            if(now>=schedule.StartAtMs-NodeTiming.MinimumCommitLeadMs)FailCue(NodeCuePhase.Missed,"The other nodes were not ready in time. Nothing started.");
            return;
        }
        if(now<schedule.StartAtMs)return;
        // The idle 16 ms tick must not stat every prepared media file. Status/commands and
        // the actual deadline revalidate media; owner edits are latched above immediately.
        RefreshCue();
        if(_schedule is null || _cueLease is not { } lease || _cueState is not { } state)return;
        now=NodeTiming.Now(_clock);
        if(now-schedule.StartAtMs>NodeTiming.MaximumLatenessMs) { FailCue(NodeCuePhase.Missed,"The node missed the moment. It does not start late."); return; }
        StartCue(lease,state,now);
    }
    private void FailCue(NodeCuePhase phase,string detail)
    {
        var state=_cueState;
        ReleaseLease();
        if(state is not null)_cueState=state with { Phase=phase,Detail=detail };
    }
    private void ReleaseLease()
    {
        var lease=_cueLease; _cueLease=null; _schedule=null; _scheduleCommitted=false;
        if(lease is not null && ReferenceEquals(_engine.PreparedCue,lease.Plan))_engine.CancelCue();
    }
    private void ObserveCueChange(ChangeKind kind)
    {
        if(_cueLease is not { } lease)return;
        // Latch invalidation: undo or toggling pause twice must not resurrect an obsolete ticket.
        if(kind is ChangeKind.Playback or ChangeKind.Structure || !ReferenceEquals(_engine.PreparedCue,lease.Plan) ||
            !lease.Plan.IsCurrent(_engine) || _engine.QueuedLaunches.Count>0)_cueInvalidated=true;
    }
    /// <summary>Dispatch on the control owner before accepting another controller. Never stops live playback.</summary>
    public void ReleaseControllerCues() { ReleaseLease(); _cueState=null; _clockSamples.Clear(); ReleaseMediaRun("The controller is gone. The node goes on by itself."); }
}

public sealed partial class NodeClient
{
    internal async Task<NodeReply> ScheduledCueAsync(NodeAction action,NodeCueRequest request,Guid layout,double budgetMs,CancellationToken cancellation)
    {
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        deadline.CancelAfter(TimeSpan.FromMilliseconds(Math.Clamp(budgetMs,1,1000)));
        // The deadline includes waiting behind other requests in this connection's serial gate.
        return await CueAsync(action,request,layout,deadline.Token);
    }
    public Task<NodeReply> CueAsync(NodeAction action,NodeCueRequest request,Guid layout,CancellationToken cancellation=default)
    {
        if(action is not (NodeAction.CuePrepare or NodeAction.CueCheck or NodeAction.CueGo or NodeAction.CueCancel or NodeAction.CueArm or NodeAction.CueCommit))throw new ArgumentOutOfRangeException(nameof(action));
        return Exchange(new(0,action,layout,Cue:request),TimeSpan.FromSeconds(action is NodeAction.CueArm or NodeAction.CueCommit ? 1 : 4),cancellation);
    }
}
