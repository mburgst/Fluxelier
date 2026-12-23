using VideoMixer.Core;

namespace VideoMixer.Media;

/// <summary>One paused head, then a bounded overlap. All state changes run on the control owner.</summary>
public sealed partial class MediaPool
{
    private readonly Dictionary<Guid,LoopSource> _loops=[];
    private readonly Dictionary<Guid,(PlaybackSource Entry,ClipPlayback Range,string Error)> _loopFailures=[];
    public bool CanPrepare(MixerProject project,IReadOnlyList<PreparedClipTarget> targets)=>
        project.Mode == SetMode.Vj && targets.Count<=ShowState.MaxCueLayers && targets.Select(t=>t.Layer.Id).Distinct().Count()==targets.Count &&
        targets.All(t=>!t.Clip.Kind.IsLiveInput() && t.IsCurrent(project) && t.Layer.Transition is null &&
            (!_loops.TryGetValue(t.Layer.Id,out var loop) || !loop.Blending));
    public LoopVisual? LoopFor(Guid layer)=>_loops.TryGetValue(layer,out var loop) && loop.Blending
        ? new(loop.Id,loop.Head.Frame,loop.Progress) : null;
    public bool IsLoopTexture(Guid id)=>_loops.Values.Any(l=>l.Id==id && l.Blending);
    public long LoopCount(Guid layer)=>_loopCounts.GetValueOrDefault(layer);
    private readonly Dictionary<Guid,long> _loopCounts=[];
    public string LoopStatus(Guid layer)
    {
        if(!_sources.TryGetValue(layer,out var entry) || entry.Clip.Playback is { LoopFadeSeconds: 0, LoopBeats: null })return "Loop crossfade off";
        if(_prepared.ContainsKey(layer) || _outgoing.ContainsKey(layer) || entry.Layer.Transition is not null)
            return "Loop preparation suspended · cue preparation / clip fade uses the extra decoder";
        if(entry.File!=FileRevision.For(entry.Clip))return "Loop source changed · relaunch clip";
        if(_loopFailures.TryGetValue(layer,out var failure))return "Loop preparation failed · relaunch to retry · "+failure.Error;
        return _loops.TryGetValue(layer,out var loop) ? loop.Head.Error is { } error ? "Loop preparation failed · "+error :
            loop.Blending ? $"Loop crossfade · {loop.Progress:P0}" : loop.Head.Frame.Version>0 ? "Loop head ready" : "Preparing loop head" : "Waiting for loop decoder";
    }
    private void PruneLoops(MixerProject project)
    {
        foreach(var id in _loops.Keys.ToArray()) {
            var loop=_loops[id]; var entry=loop.Entry;
            var targetCurrent = loop.Target.Range.LoopBeats is not null
                ? loop.Target.CanReuseBeatLoopHead(project) : loop.Target.IsCurrent(project);
            if(!targetCurrent || !_sources.TryGetValue(id,out var active) || !ReferenceEquals(active,entry) ||
                !ReferenceEquals(entry.Layer.ActiveClip,entry.Clip) || entry.Layer.PlaybackRevision!=entry.Revision ||
                entry.Layer.Transition is not null || _prepared.ContainsKey(id) || entry.File!=FileRevision.For(entry.Clip))RemoveLoop(id);
        }
        foreach(var id in _loopCounts.Keys.Where(id=>!project.Layers.Any(l=>l.Id==id && l.ActiveClip is not null)).ToArray())_loopCounts.Remove(id);
        foreach(var id in _loopFailures.Keys.ToArray()) {
            var failure=_loopFailures[id];
            if (_sources.TryGetValue(id, out var entry) && ReferenceEquals(entry, failure.Entry) &&
                ReferenceEquals(entry.Layer.ActiveClip, entry.Clip) && entry.Layer.PlaybackRevision == entry.Revision &&
                (failure.Range == entry.Clip.Playback ||
                    failure.Range.LoopBeats is not null && failure.Range.HasSameDecodeRange(entry.Clip.Playback))) continue;
            _loopFailures.Remove(id);
        }
    }
    private void AdvanceLoops(MixerProject project)
    {
        if(!ReferenceEquals(_project,project))return;
        PruneLoops(project);
        foreach(var entry in _sources.Values.ToArray()) {
            var layer=entry.Layer; var range=entry.Clip.Playback; var fade=range.LoopFadeSeconds;
            var beatLoop = range.LoopBeats is not null;
            if((fade<=0 && !beatLoop) || !range.IsValid || entry.Source.Playback != range ||
                layer.Transition is not null || _prepared.ContainsKey(layer.Id) || _outgoing.ContainsKey(layer.Id) ||
                entry.Source.Error is not null || entry.File!=FileRevision.For(entry.Clip) || _loopFailures.ContainsKey(layer.Id))continue;
            if(!_loops.TryGetValue(layer.Id,out var loop)) {
                if(!HasCleanupRoom)continue;
                if (entry.InputFile != FileRevision.ForPath(entry.Source.InputPath)) continue;
                loop=new(entry,new(project,layer,entry.Clip),Create(entry.Clip,project.Resolution,true,pinnedPath:entry.Source.InputPath),entry.Source.NextBeatPass); _loops[layer.Id]=loop;
                entry.Source.HoldLoopBoundary(true);
                loop.Head.HoldLoopBoundary(true);
            }
            if(loop.Head.Error is { } error) { _loopFailures[layer.Id]=(entry,range,error); RemoveLoop(layer.Id); continue; }
            if (beatLoop)
            {
                var pass = entry.Source.CurrentBeatPass;
                if (!layer.Paused && loop.Head.Frame.Version > 0 && pass >= loop.BeatDeadline)
                {
                    loop.Head.ContinueBeatLoopFrom(entry.Source, pass);
                    loop.Head.SetPaused(false);
                    AdoptLoopHead(loop);
                }
                continue;
            }
            if(!loop.Blending && !layer.Paused && loop.Head.Frame.Version>0 &&
                (entry.Source.AtLoopBoundary || entry.Source.PositionSeconds+1e-8>=range.OutSeconds!.Value-range.InSeconds-fade))loop.Blending=true;
            loop.Head.SetPaused(!loop.Blending || layer.Paused);
            if(!loop.Blending || layer.Paused || loop.Progress<1)continue;
            AdoptLoopHead(loop);
        }
    }
    private void AdoptLoopHead(LoopSource loop)
    {
        // Transfer the held frame and decoder without restarting the layer.
        var entry = loop.Entry;
        var id = entry.Layer.Id;
        loop.Head.HoldLoopBoundary(false);
        _sources[id] = entry with { Source = loop.Head };
        _loops.Remove(id);
        Retire(entry.Source);
        _loopCounts[id] = LoopCount(id) + 1;
    }
    private void RemoveLoop(Guid id)
    {
        if(!_loops.Remove(id,out var loop))return;
        loop.Entry.Source.HoldLoopBoundary(false); Retire(loop.Head);
    }
    private sealed class LoopSource(PlaybackSource entry,PreparedClipTarget target,FfmpegFrameSource head,long beatDeadline)
    {
        public Guid Id { get; }=Guid.NewGuid();
        public PlaybackSource Entry { get; }=entry;
        public PreparedClipTarget Target { get; }=target;
        public FfmpegFrameSource Head { get; }=head;
        public long BeatDeadline { get; }=beatDeadline;
        public bool Blending { get; set; }
        public double Progress=>Head.AtLoopBoundary ? 1 : Math.Clamp(Head.PositionSeconds/Target.Range.LoopFadeSeconds,0,1);
    }
}
public sealed record LoopVisual(Guid TextureId,VideoFrame Frame,double Amount);
