using VideoMixer.Core;

namespace VideoMixer.Media;

public sealed partial class MediaPool
{
    private MediaTimeline? _sharedTimeline;
    private (PreparedClipTarget Target,FileRevision File)[] _sharedFiles=[];
    public void BindMediaTime(CueLaunchPlan plan,MediaTimeline timeline)
    {
        if(_sharedTimeline is { } old)ReleaseMediaTime(old);
        _sharedTimeline=timeline; _sharedFiles=plan.Clips.Select(t=>(t,FileRevision.For(t.Clip))).ToArray();
        foreach(var target in plan.Clips)
            if(_sources.TryGetValue(target.Layer.Id,out var entry) && ReferenceEquals(entry.Clip,target.Clip) && entry.Revision==target.Layer.PlaybackRevision &&
                ClipPlayback.Supports(entry.Clip.Kind))entry.Source.SetMediaTime(timeline);
    }
    public void ReleaseMediaTime(MediaTimeline timeline)
    {
        if(ReferenceEquals(_sharedTimeline,timeline)) { _sharedTimeline=null; _sharedFiles=[]; }
        foreach(var entry in _sources.Values)entry.Source.ReleaseMediaTime(timeline);
        foreach(var entry in _outgoing.Values)entry.Entry.Source.ReleaseMediaTime(timeline);
    }
    public bool MediaTimeSourcesCurrent(CueLaunchPlan plan,MediaTimeline timeline)=>ReferenceEquals(_sharedTimeline,timeline) &&
        _sharedFiles.All(f=>f.Target.IsCurrent(plan.Clips[0].Project) && f.File==FileRevision.For(f.Target.Clip)) && plan.Clips.All(t=>
        t.Clip.Kind is SourceKind.Generator or SourceKind.Shader ||
        t.Layer.ActiveClip is null && t.Range.Mode==ClipPlayMode.OnceClear ||
        _sources.TryGetValue(t.Layer.Id,out var entry) && ReferenceEquals(entry.Clip,t.Clip) && entry.Revision==t.Layer.PlaybackRevision &&
        entry.Clip.Playback==t.Range && entry.File==FileRevision.For(entry.Clip) && entry.Source.Error is null &&
        (t.Clip.Kind==SourceKind.Image || ReferenceEquals(entry.Source.SharedMediaTime,timeline)));
    public double? MediaTimeFrameError(CueLaunchPlan plan,MediaTimeline timeline)
    {
        var errors=plan.Clips.Where(t=>ClipPlayback.Supports(t.Clip.Kind)).Select(t=>_sources.GetValueOrDefault(t.Layer.Id))
            .Where(e=>e is not null && !e.Source.Ended && ReferenceEquals(e.Source.SharedMediaTime,timeline))
            .Select(e=>timeline.Seconds-e!.Source.MediaPositionSeconds/e.Source.Playback.Speed).ToArray();
        return errors.Length==0 ? null : errors.MaxBy(Math.Abs);
    }
}
