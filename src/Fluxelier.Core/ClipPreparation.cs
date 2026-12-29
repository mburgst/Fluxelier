namespace Fluxelier.Core;

public static class ClipPoster
{
    public static bool IsValid(SourceKind kind,ClipPlayback playback,double? seconds) => seconds is null ||
        ClipPlayback.Supports(kind) && double.IsFinite(seconds.Value) && seconds>=playback.InSeconds &&
        seconds<=ClipPlayback.MaximumSeconds && (playback.OutSeconds is null || seconds<playback.OutSeconds);
}

/// <summary>Placement-bound draft, following same-layer moves but rejecting changed sources/ranges/posters.</summary>
public sealed class ClipPosterDraft(MixerEngine engine,LayerState layer,ClipDefinition clip)
{
    private readonly MixerProject _project=engine.Project;
    private readonly string _source=clip.Source;
    private readonly Guid? _resource=clip.ResourceId;
    private readonly ClipPlayback _range=clip.Playback;
    private readonly double? _poster=clip.PosterSeconds;
    private readonly long _lockRevision=engine.PerformanceLockRevision;
    public bool IsCurrent => !engine.PerformanceLocked && _lockRevision==engine.PerformanceLockRevision &&
        ReferenceEquals(engine.Project,_project) && ReferenceEquals(engine.Find(layer.Id),layer) &&
        layer.Clips.Any(c => ReferenceEquals(c,clip)) && clip.Source==_source && clip.ResourceId==_resource && clip.Playback==_range && clip.PosterSeconds==_poster;
    public bool Apply(double? seconds) => IsCurrent && engine.SetClipPoster(layer.Id,clip.Id,seconds);
}

public sealed partial class MixerEngine
{
    /// <summary>Protect placements in a single row. A stale selection must not apply a partial edit.</summary>
    public bool SetClipColumnProtection(Guid layerId, IReadOnlyCollection<Guid> clipIds, bool enabled)
    {
        if (PerformanceLocked || Project.Mode != SetMode.Vj || Find(layerId) is not { } layer || clipIds.Count == 0) return false;
        var targets = layer.Clips.OfType<ClipDefinition>().Where(clip => clipIds.Contains(clip.Id)).ToArray();
        if (targets.Length != clipIds.Count) return false;
        var changed = targets.Where(clip => clip.IgnoreColumnLaunch != enabled).ToArray();
        if (changed.Length == 0) return true;

        void Apply(bool protect)
        {
            foreach (var clip in changed) clip.IgnoreColumnLaunch = protect;
            if (protect && QueuedFor(layerId) is { FromColumn: true } queued && changed.Any(clip => clip.Id == queued.ClipId))
                _queued.Remove(layerId);
            Changed?.Invoke(ChangeKind.Presentation);
        }
        Apply(enabled);
        RecordEdit("Clip column protection", () => Apply(!enabled), () => Apply(enabled));
        return true;
    }

    public bool SetClipPoster(Guid layerId,Guid clipId,double? seconds)
    {
        if (PerformanceLocked) return false;
        if(Find(layerId)?.Clips.FirstOrDefault(c => c?.Id==clipId) is not { } clip || !ClipPoster.IsValid(clip.Kind,clip.Playback,seconds)) return false;
        var before=clip.PosterSeconds; if(before==seconds) return true;
        void Apply(double? value) { clip.PosterSeconds=value; Changed?.Invoke(ChangeKind.Presentation); }
        Apply(seconds); RecordEdit("Clip poster",() => Apply(before),() => Apply(seconds)); return true;
    }
    public bool SetIgnoreColumnLaunch(Guid layerId,bool enabled)
    {
        if (PerformanceLocked) return false;
        if(Find(layerId) is not { } layer) return false;
        var before=layer.IgnoreColumnLaunch; if(before==enabled) return true;
        void Apply(bool value) {
            layer.IgnoreColumnLaunch=value;
            if(value && _queued.GetValueOrDefault(layerId)?.FromColumn==true) _queued.Remove(layerId);
            Changed?.Invoke(ChangeKind.Presentation);
        }
        Apply(enabled); RecordEdit("Column launch protection",() => Apply(before),() => Apply(enabled)); return true;
    }
}
