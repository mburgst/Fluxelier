using System.Collections.Immutable;

namespace Fluxelier.Core;

public sealed record MixGroup(Guid Id,string Name)
{
    public List<EffectDefinition> Effects { get; init; } = [];
    public bool EffectsEnabled { get; set; } = true;
}
public sealed record CueClip(Guid LayerId,Guid ClipId);
public enum CueFollowMode { Off, Next, Jump }
public enum CueFollowClock { Seconds, Beats }
public sealed record CueFollow(CueFollowMode Mode=CueFollowMode.Off,double Delay=4,CueFollowClock Clock=CueFollowClock.Seconds,Guid? TargetId=null)
{
    public bool IsValid => Enum.IsDefined(Mode) && Enum.IsDefined(Clock) && double.IsFinite(Delay) &&
        Delay >= (Clock==CueFollowClock.Beats ? .25 : .1) && Delay <= (Clock==CueFollowClock.Beats ? 65536 : 86400) &&
        (Mode==CueFollowMode.Jump ? TargetId is { } id && id!=Guid.Empty : TargetId is null);
}
public sealed record ShowCue(Guid Id,string Name,string Note,ImmutableArray<CueClip> Clips,Guid? LookId=null,CueFollow? Follow=null);
public sealed class ShowState
{
    public const int MaxCues=64, MaxCueLayers=8;
    public MixGroup A { get; set; }=new(Guid.NewGuid(),"A");
    public MixGroup B { get; set; }=new(Guid.NewGuid(),"B");
    public bool CrossfadeEnabled { get; set; }
    public double Crossfade { get; set; }
    public CrossfadeSettings Mix { get; set; }=CrossfadeSettings.Default;
    public ImmutableArray<ShowCue> Cues { get; set; }=[];
    internal MixGroup? FindGroup(Guid? id) => id == A.Id ? A : id == B.Id ? B : null;
    public static bool ValidName(string? name)=>!string.IsNullOrWhiteSpace(name) && name.Length<=64;
    public static bool ValidCue(ShowCue? cue)=>cue is not null && cue.Id!=Guid.Empty && ValidName(cue.Name) && cue.Note is { Length:<=512 } &&
        !cue.Clips.IsDefaultOrEmpty && cue.Clips.Length<=MaxCueLayers && cue.Clips.All(c=>c is not null && c.LayerId!=Guid.Empty && c.ClipId!=Guid.Empty) &&
        cue.Clips.Select(c=>c.LayerId).Distinct().Count()==cue.Clips.Length && cue.LookId!=Guid.Empty && (cue.Follow is null || cue.Follow.IsValid);
    public static void Validate(MixerProject project)
    {
        var s=project.Show;
        if(s is null || s.A is null || s.B is null || s.A.Id==Guid.Empty || s.B.Id==Guid.Empty || s.A.Id==s.B.Id ||
            !ValidName(s.A.Name) || !ValidName(s.B.Name) || !PerformanceTargets.Unit(s.Crossfade) || s.Mix is not { IsValid: true } ||
            s.Cues.IsDefault || s.Cues.Length>MaxCues || s.Cues.Any(c=>!ValidCue(c)) || s.Cues.Select(c=>c.Id).Distinct().Count()!=s.Cues.Length)
            throw new InvalidDataException("Invalid show groups or cues.");
        foreach(var layer in project.Layers)
            if(!double.IsFinite(layer.TransitionSeconds) || layer.TransitionSeconds is <0 or >10 ||
                layer.GroupId is { } id && id!=s.A.Id && id!=s.B.Id)throw new InvalidDataException("Invalid layer group or fade duration.");
        // Missing cue clips/looks stay visible and never rebind by name.
    }
}

/// <summary>One outgoing source per layer. Runtime only; never restored by undo or a saved session.</summary>
public sealed class ClipTransition(ClipDefinition clip,long revision,double time,bool paused,double requested,double duration,ClipDefinition incoming,
    TransitionStyle style = TransitionStyle.Dissolve)
{
    public Guid Id { get; }=Guid.NewGuid();
    public ClipDefinition Clip { get; }=clip;
    public string Source { get; }=clip.Source;
    public ClipPlayback Range { get; }=clip.Playback;
    public ClipDefinition Incoming { get; }=incoming;
    public string IncomingSource { get; }=incoming.Source;
    public ClipPlayback IncomingRange { get; }=incoming.Playback;
    public long Revision { get; }=revision;
    public double Duration { get; }=duration;
    public TransitionStyle Style { get; }=style;
    public double? Started { get; internal set; }
    public double Time(double now)=>time+(paused ? 0 : Math.Max(0,now-requested));
    public double Progress(double now)=>Started is { } start ? Math.Clamp((now-start)/Duration,0,1) : 0;
}

public sealed class PreparedClipTarget(MixerProject project,LayerState layer,ClipDefinition clip)
{
    public MixerProject Project { get; }=project;
    public LayerState Layer { get; }=layer;
    public ClipDefinition Clip { get; }=clip;
    public string Source { get; }=clip.Source;
    public ClipPlayback Range { get; }=clip.Playback;
    public Guid? Resource { get; }=clip.ResourceId;
    public ClipKeyframeTrack? SpeedRamp { get; }=clip.Automation?.Speed;
    public MediaResolution Resolution { get; }=project.Resolution;
    private readonly bool _portrait = project.IsPortrait(layer);
    private readonly bool _nativeSize = clip.Framing is not null;
    public bool IsCurrent(MixerProject current)=>Clip.Playback==Range && Clip.Automation?.Speed == SpeedRamp && HasCurrentPlacement(current);
    public bool CanReuseBeatLoopHead(MixerProject current)=>
        Range.LoopBeats is not null && Range.HasSameDecodeRange(Clip.Playback) && HasCurrentPlacement(current);

    private bool HasCurrentPlacement(MixerProject current)=>ReferenceEquals(current,Project) && current.Layers.Any(l=>ReferenceEquals(l,Layer)) &&
        Layer.Clips.Any(c=>ReferenceEquals(c,Clip)) && Clip.Source==Source && Clip.ResourceId==Resource && (_nativeSize || current.Resolution==Resolution && current.IsPortrait(Layer) == _portrait) &&
        (Clip.Framing is not null) == _nativeSize;
}

public sealed class CueLaunchPlan(MixerProject project,ShowCue cue,ImmutableArray<PreparedClipTarget> clips,LookSnapshot? look)
{
    public ShowCue Cue { get; }=cue;
    public ImmutableArray<PreparedClipTarget> Clips { get; }=clips;
    public LookSnapshot? Look { get; }=look;
    public bool Uses(LayerState layer)=>Clips.Any(target=>ReferenceEquals(target.Layer,layer));
    public bool IsCurrent(MixerEngine engine)=>ReferenceEquals(engine.Project,project) && project.Show.Cues.Any(c=>ReferenceEquals(c,Cue)) &&
        Clips.All(c=>c.IsCurrent(project)) && (Look is null || project.Performance.Looks.Any(l=>ReferenceEquals(l,Look)) &&
            Look.Values.All(v=>PerformanceTargets.Available(project,v.Target,true)));
}

