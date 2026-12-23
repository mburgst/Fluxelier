namespace VideoMixer.Core;

public sealed record ClipExcerpt(string Name,ClipPlayback Playback);

/// <summary>UI-owner draft: freezes source settings, but follows the anchor's current slot in its original layer.</summary>
public sealed class ClipExcerptDraft
{
    public const int MaximumEntries = 256;
    private readonly MixerEngine _engine;
    private readonly MixerProject _project;
    private readonly LayerState _layer;
    private readonly ClipDefinition _anchor,_template;
    private readonly long _lockRevision;
    internal ClipExcerptDraft(MixerEngine engine,LayerState layer,ClipDefinition clip)
    {
        _engine=engine; _project=engine.Project; _layer=layer; _anchor=clip;
        _lockRevision=engine.PerformanceLockRevision;
        _template=MixerEngine.CopyClip(clip);
        var frame=engine.SamplePerformance(); _template.Effects=clip.Effects.Select(e=>frame.Resolve(e).Duplicate()).ToList();
        SourceName=clip.Name; LayerName=layer.Name;
    }
    public string SourceName { get; }
    public string LayerName { get; }
    public bool IsCurrent => _lockRevision==_engine.PerformanceLockRevision &&
        ReferenceEquals(_engine.Project,_project) && ReferenceEquals(_engine.Find(_layer.Id),_layer)
        && _layer.Clips.Any(c => ReferenceEquals(c,_anchor)) && _anchor.Source==_template.Source && _anchor.ResourceId==_template.ResourceId;
    private int Start => _layer.Clips.FindIndex(c => ReferenceEquals(c,_anchor))+1;
    public int AvailableSlots => IsCurrent ? Math.Max(0,_engine.Limits.MaxSlotsPerLayer-Start-_layer.Clips.Skip(Start).Count(c => c is not null)) : 0;
    public ClipPlacementResult Insert(IReadOnlyList<ClipExcerpt> excerpts,bool preview=false)
    {
        if (_engine.PerformanceLocked) return ClipPlacementResult.Failed(MixerEngine.PerformanceLockMessage);
        if(!IsCurrent) return ClipPlacementResult.Failed("Original clip, source or session changed. Close and reopen Create excerpts.");
        if(excerpts is null || excerpts.Count==0 || excerpts.Count>_engine.Limits.MaxSlotsPerLayer)
            return ClipPlacementResult.Failed("Add at least one excerpt to the list.");
        if(excerpts.Any(e => e is null || string.IsNullOrWhiteSpace(e.Name) || e.Name.Trim().Length>128 || e.Name.Any(char.IsControl)
            || e.Playback is null || !e.Playback.IsValid))
            return ClipPlacementResult.Failed("Every excerpt needs a name and a valid In/Out range.");
        if(excerpts.Count>AvailableSlots)
            return ClipPlacementResult.Failed($"Only {AvailableSlots} slots available to the right in this layer. Nothing changed.");
        var clips=excerpts.Select(e => MixerEngine.CopyClip(_template) with { Name=e.Name.Trim(),Playback=e.Playback,PosterSeconds=null,
            CuePoints=_template.CuePoints?.Inside(e.Playback) }).ToArray();
        return _engine.InsertClips(_layer.Id,Start,clips,preview);
    }
}

public sealed partial class MixerEngine
{
    public ClipExcerptDraft? BeginClipExcerpts(Guid layerId,Guid clipId)
    {
        if (PerformanceLocked) return null;
        var layer=Find(layerId); var clip=layer?.Clips.FirstOrDefault(c => c?.Id==clipId);
        return layer is not null && clip is not null && ClipPlayback.Supports(clip.Kind) ? new(this,layer,clip) : null;
    }
}
