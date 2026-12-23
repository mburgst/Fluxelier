using VideoMixer.Core;

namespace VideoMixer.Network;

public enum NodeMediaTimePhase { Tracking, Holdover, Local }
public sealed record NodeMediaTimeRequest(Guid Ticket,Guid CueId,Guid SampleId,double OriginMs=0,double UncertaintyMs=0,int Version=1);
public sealed record NodeMediaTimeState(Guid Ticket,Guid CueId,NodeMediaTimePhase Phase,double Seconds,double Rate,double PhaseErrorSeconds,double? FrameErrorSeconds,double AgeMs,long Corrections,string Detail);
public sealed record NodeMediaTimeCapability(NodeMediaTimeState? Run,int Version=1);

public sealed partial class NodeSession
{
    private sealed record MediaRun(CueLaunchPlan Plan,NodeCueRequest Request,MediaTimeline Clock,(LayerState Layer,long Revision)[] Layers);
    private MediaRun? _mediaRun;
    private NodeMediaTimeState? _mediaState;
    private double _mediaUpdated,_mediaTick,_mediaValidation;
    private Guid _mediaSample;
    public Action<CueLaunchPlan,MediaTimeline> MediaTimeStarted { get; set; }=(_,_)=>{};
    public Action<MediaTimeline> MediaTimeReleased { get; set; }=_=>{};
    public Func<CueLaunchPlan,MediaTimeline,bool> MediaTimeSourcesCurrent { get; set; }=(_,_)=>true;
    public Func<CueLaunchPlan,MediaTimeline,double?> MediaTimeFrameError { get; set; }=(_,_)=>null;
    private static bool CanShareMediaTime(CueLaunchPlan plan)=>plan.Cue.Follow is null or { Mode:CueFollowMode.Off } &&
        plan.Clips.All(t=>!ClipPlayback.Supports(t.Clip.Kind) || t.SpeedRamp is null &&
            t.Range is { LoopFadeSeconds: 0, LoopBeats: null, Direction: ClipDirection.Forward });
    private bool MediaRunCurrent(MediaRun run)=>run.Plan.IsCurrent(_engine) && run.Layers.All(l=>l.Layer.PlaybackRevision==l.Revision && !l.Layer.Paused) &&
        run.Plan.Clips.All(t=>ReferenceEquals(t.Layer.ActiveClip,t.Clip) && ReferenceEquals(t.Layer.SharedMediaTime,run.Clock) ||
            t.Layer.ActiveClip is null && t.Range.Mode==ClipPlayMode.OnceClear);
    private void StartMediaTime(CueLaunchPlan plan,NodeCueRequest request,double origin)
    {
        ReleaseMediaRun("Replaced by a new shared cue");
        var now=NodeTiming.Now(_clock); var timeline=new MediaTimeline(Math.Max(0,(now-origin)/1000),_clock);
        foreach(var target in plan.Clips)target.Layer.AttachMediaTime(timeline);
        _mediaRun=new(plan,request,timeline,plan.Clips.Select(t=>(t.Layer,t.Layer.PlaybackRevision)).ToArray());
        _mediaUpdated=_mediaTick=_mediaValidation=now; _mediaSample=Guid.Empty;
        MediaTimeStarted(plan,timeline);
        _mediaState=new(request.Ticket,request.CueId,NodeMediaTimePhase.Tracking,timeline.Seconds,1,0,null,0,0,"Shared media time · running");
    }
    private NodeMediaTimeCapability MediaTimeSnapshot()
    {
        if(_mediaRun is { } run) {
            var age=Math.Max(0,NodeTiming.Now(_clock)-_mediaUpdated);
            _mediaState=new(run.Request.Ticket,run.Request.CueId,age>5000 ? NodeMediaTimePhase.Holdover : NodeMediaTimePhase.Tracking,
                run.Clock.Seconds,run.Clock.Rate,run.Clock.ErrorSeconds,MediaTimeFrameError(run.Plan,run.Clock),age,run.Clock.Corrections,
                age>5000 ? "Holdover · awaiting a fresh clock estimate" : "Shared media time · bounded drift correction");
        }
        return new(_mediaState);
    }
    public void AdvanceMediaTime()
    {
        if(_mediaRun is not { } run)return;
        var now=NodeTiming.Now(_clock);
        if(now<_mediaTick || now-_mediaUpdated>NodeTiming.MaximumAgeMs) { ReleaseMediaRun("Clock updates expired or clock changed · local playback continues"); return; }
        _mediaTick=now;
        if(run.Layers.All(l=>l.Layer.ActiveClip is null)) { ReleaseMediaRun("Cue completed · shared time released"); return; }
        if(!MediaRunCurrent(run)) { ReleaseMediaRun("Playback or cue changed locally · shared time released"); return; }
        if(now-_mediaValidation>=500) {
            _mediaValidation=now;
            if(!MediaTimeSourcesCurrent(run.Plan,run.Clock))ReleaseMediaRun("Media source changed or decoder failed · local playback continues");
        }
    }
    private string? ApplyMediaTime(NodeCommand command)
    {
        if(command.MediaTime is not { Version:1 } request || request.Ticket==Guid.Empty || request.CueId==Guid.Empty)return "Invalid media-time request.";
        AdvanceMediaTime();
        if(_mediaRun is not { } run || run.Request.Ticket!=request.Ticket || run.Request.CueId!=request.CueId)return "Shared media run is no longer current. No automatic reattachment.";
        if(command.Action==NodeAction.MediaTimeRelease) { ReleaseMediaRun("Shared time released · local playback continues"); return null; }
        var now=NodeTiming.Now(_clock);
        if(request.SampleId==Guid.Empty || request.SampleId==_mediaSample || !_clockSamples.TryGetValue(request.SampleId,out var sampled) ||
            now<sampled || now-sampled>NodeTiming.MaximumAgeMs || !NodeTiming.ValidTime(request.OriginMs) || request.OriginMs>now ||
            !double.IsFinite(request.UncertaintyMs) || request.UncertaintyMs is <1 or >NodeTiming.MaximumUncertaintyMs)return "Clock sample or uncertainty is invalid. Existing media time is unchanged.";
        if(!MediaTimeSourcesCurrent(run.Plan,run.Clock)) { ReleaseMediaRun("Media changed · shared time released"); return "Media source is no longer current."; }
        if(!run.Clock.Correct((now-request.OriginMs)/1000)) { ReleaseMediaRun("Phase correction exceeds 500 ms · local playback continues"); return "Correction too large; explicit new cue preparation required."; }
        _clockSamples.Remove(request.SampleId); _mediaSample=request.SampleId; _mediaUpdated=now; return null;
    }
    private void ObserveMediaTimeChange(ChangeKind kind)
    {
        if(_mediaRun is { } run && (kind is ChangeKind.Playback or ChangeKind.Structure || !MediaRunCurrent(run)))
            ReleaseMediaRun("Playback changed locally · shared time released");
    }
    private void ReleaseMediaRun(string reason)
    {
        if(_mediaRun is not { } run)return;
        _mediaRun=null;
        var seconds=run.Clock.Seconds;
        foreach(var (layer,_) in run.Layers)layer.ReleaseMediaTime(run.Clock);
        MediaTimeReleased(run.Clock); run.Clock.FreeRun();
        _mediaState=new(run.Request.Ticket,run.Request.CueId,NodeMediaTimePhase.Local,seconds,1,run.Clock.ErrorSeconds,null,0,run.Clock.Corrections,reason);
    }
}

public sealed partial class NodeClient
{
    public Task<NodeReply> MediaTimeAsync(NodeMediaTimeRequest request,Guid layout,bool release=false,CancellationToken cancellation=default)=>
        Exchange(new(0,release ? NodeAction.MediaTimeRelease : NodeAction.MediaTimeUpdate,layout,MediaTime:request),TimeSpan.FromSeconds(2),cancellation);
}
