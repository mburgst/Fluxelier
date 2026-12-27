namespace Fluxelier.Core;

public sealed partial class MixerEngine
{
    private FollowRun? _follow;
    public bool FollowActive=>_follow is not null;
    public Guid? FollowTargetId=>_follow?.Target.Cue.Id;
    public string FollowStatus=>_follow is { } run
        ? $"AUTO → {run.Target.Cue.Name} · {Math.Max(0,run.Due-ReadFollowClock(run.Action)):0.0} {(run.Action.Clock==CueFollowClock.Beats ? "beats" : "s")}" : "Follow inactive";
    private double ReadFollowClock(CueFollow action)=>action.Clock==CueFollowClock.Beats ? Transport.Position : Transport.ReadTime().Seconds;

    private void ArmFollow(CueLaunchPlan origin)
    {
        if(origin.Cue.Follow is not { Mode:not CueFollowMode.Off } action)return;
        var cues=Project.Show.Cues;
        var target=action.Mode==CueFollowMode.Jump ? cues.FirstOrDefault(c=>c.Id==action.TargetId) : cues.ElementAtOrDefault(cues.IndexOf(origin.Cue)+1);
        if(target is null) { CueStatus="Now · "+origin.Cue.Name+" · follow ended: no target cue."; return; }
        var next=BuildCuePlan(target);
        if(next is null) { CueStatus="Follow stopped · "+CueStatus; return; }
        _follow=new(origin,next,action,ReadFollowClock(action)+action.Delay);
        Changed?.Invoke(ChangeKind.Transport);
    }
    private void AdvanceFollow()
    {
        if(_follow is not { } run)return;
        if(!run.IsCurrent(this) || IsRecordingGesture) { CancelCue(); CueStatus="Follow stopped: targets changed or gesture recording started."; return; }
        // Preparation waits for the shared extra decoder slot; never evict an active fade.
        if(PreparedCue is null && CanPrepareCue(run.Target))SetPreparedCue(run.Target);
        if(ReadFollowClock(run.Action)+1e-9<run.Due)return;
        if(!ReferenceEquals(PreparedCue,run.Target) || CueReady?.Invoke(run.Target)==false) {
            CancelCue(); CueStatus="Follow missed: next cue was not ready at its deadline. Prepare / Go manually."; return;
        }
        // The follow delay already defines the deadline. Do not quantize it a second time,
        // and never catch up multiple missed cues after a slow owner tick.
        CommitCue(run.Target);
    }
    private sealed class FollowRun(CueLaunchPlan origin,CueLaunchPlan target,CueFollow action,double due)
    {
        private readonly long[] _revisions=origin.Clips.Select(t=>t.Layer.PlaybackRevision).ToArray();
        public CueLaunchPlan Target { get; }=target;
        public bool Uses(LayerState layer)=>origin.Uses(layer) || Target.Uses(layer);
        public CueFollow Action { get; }=action;
        public double Due { get; }=due;
        public bool IsCurrent(MixerEngine engine)=>origin.IsCurrent(engine) && Target.IsCurrent(engine) &&
            origin.Clips.Select((t,i)=>t.Layer.PlaybackRevision==_revisions[i] &&
                // Natural OnceClear may leave a layer empty; it is not a manual cancellation.
                (t.Layer.ActiveClip is null || ReferenceEquals(t.Layer.ActiveClip,t.Clip))).All(x=>x);
    }
}
