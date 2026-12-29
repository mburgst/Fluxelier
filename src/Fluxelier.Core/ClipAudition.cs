namespace Fluxelier.Core;

/// <summary>A private performance snapshot. Only Launch touches the original engine, after identity checks.</summary>
public sealed class ClipAudition
{
    private readonly MixerEngine _owner;
    private readonly MixerProject _project;
    private readonly LayerState? _layer;
    private readonly MediaResource? _resource;
    private readonly bool _sourceOnly;
    private readonly ClipDefinition _original,_template;
    private readonly OutputConfiguration? _nativeCanvas;
    private readonly EffectDefinition[] _layerEffects,_masterEffects;
    private readonly bool _layerEnabled,_masterEnabled;
    private readonly double _bpm;
    public string Name => _template.Name;
    public string Source => _template.Source;
    public SourceKind Kind => _template.Kind;
    public ClipPlayback Playback => _template.Playback;
    public string LayerName { get; }
    public bool CanLaunch => !_sourceOnly;
    public bool IsCurrent => _sourceOnly && _resource is null ? ReferenceEquals(_owner.Project,_project) : _resource is not null ? ReferenceEquals(_owner.Project,_project) && _project.Resources.Any(r => ReferenceEquals(r,_resource)) :
        ReferenceEquals(_owner.Project,_project) && ReferenceEquals(_owner.Find(_layer!.Id),_layer)
        && _layer.Clips.Any(c => ReferenceEquals(c,_original)) && _original.Source==_template.Source && _original.ResourceId==_template.ResourceId;
    private ClipAudition(MixerEngine owner,LayerState layer,ClipDefinition clip)
    {
        _owner=owner; _project=owner.Project; _layer=layer; _original=clip; _template=MixerEngine.CopyClip(clip);
        if (clip.Framing is not null) _nativeCanvas = _project.IsPortrait(layer) ? OutputConfiguration.ForScreen(FeedScreen.Portrait) : _project.Outputs;
        var performance=owner.SamplePerformance(); _template.Effects=clip.Effects.Zip(_template.Effects)
            .Select(pair=>performance.Resolve(pair.First) with { Id = pair.Second.Id }).ToList();
        LayerName=layer.Name; _bpm=_project.TempoBpm;
        _layerEffects=layer.Effects.Select(e => performance.Resolve(e).Duplicate()).ToArray(); _layerEnabled=layer.EffectsEnabled;
        _masterEffects=_project.MasterEffects.Select(e => performance.Resolve(e).Duplicate()).ToArray(); _masterEnabled=_project.MasterEffectsEnabled;
    }
    public static ClipAudition? Capture(MixerEngine owner,Guid layerId,Guid clipId)
    {
        var layer=owner.Find(layerId); var clip=layer?.Clips.FirstOrDefault(c => c?.Id==clipId);
        return layer is not null && clip is not null && !clip.Kind.IsLiveInput() && clip.Kind != SourceKind.Patch ? new(owner,layer,clip) : null;
    }
    private ClipAudition(MixerEngine owner,ClipDefinition source,MediaResource? resource)
    {
        _owner=owner; _project=owner.Project; _resource=resource; _sourceOnly=true; _original=_template=source;
        LayerName=resource is null ? "Source only" : "Media library · source only"; _bpm=_project.TempoBpm;
        _layerEffects=[]; _masterEffects=[];
    }
    /// <summary>For a source that the set does not have yet.</summary>
    public static ClipAudition? CaptureSource(MixerEngine owner,ClipDefinition source) =>
        source.Kind.IsLiveInput() || source.Kind==SourceKind.Patch ? null : new(owner,MixerEngine.CopyClip(source),null);
    public static ClipAudition? CaptureResource(MixerEngine owner,Guid resourceId) =>
        owner.Project.Resources.FirstOrDefault(r => r.Id==resourceId) is { } resource && !resource.Kind.IsLiveInput() ? new(owner,resource.CreateClip(),resource) : null;
    public MixerEngine CreateEngine(TimeProvider? timeProvider=null)
    {
        var engine=new MixerEngine(new(1,1),timeProvider); var layer=engine.Project.Layers[0];
        if (_nativeCanvas is { } canvas)
            engine.Project.Outputs = engine.Project.Outputs with { Enabled = canvas.Enabled, CanvasWidth = canvas.CanvasWidth, CanvasHeight = canvas.CanvasHeight };
        // Audition shows a source on black; its live blend mode needs the actual lower layers.
        // Without other layers an adjustment clip would stay black. A generator shows what its effects do.
        engine.SetClip(layer.Id,0,MixerEngine.CopyClip(_template) with { ResourceId=null,Blend=BlendMode.Normal,
            Source=GeneratorCatalog.IsAdjustment(_template) ? GeneratorCatalog.StarterNames[0] : _template.Source });
        layer.Effects=_layerEffects.Select(e => e.Duplicate()).ToList(); layer.EffectsEnabled=_layerEnabled;
        engine.Project.MasterEffects=_masterEffects.Select(e => e.Duplicate()).ToList(); engine.Project.MasterEffectsEnabled=_masterEnabled;
        engine.SetTempo(_bpm); engine.ClearHistory(); return engine;
    }
    public bool Launch()
    {
        if (!CanLaunch || !IsCurrent) return false;
        _owner.Execute(new(ControlAction.LaunchClip,_layer!.Id,_layer.Clips.FindIndex(c => ReferenceEquals(c,_original))));
        return true;
    }
}
