using System.Diagnostics;
using VideoMixer.Core;
using VideoMixer.Desktop.Rendering;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

/// <summary>Demo-only engines owned by the UI thread. Never receives the live engine or its media.</summary>
internal sealed class PresetPreview : IDisposable
{
    private readonly MixerEngine _before = new(new(1,1));
    private readonly MixerEngine _after = new(new(1,1));
    private readonly MediaPool _media = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private EffectPreset? _preset;
    public MixerSurface Before { get; }
    public MixerSurface After { get; }
    public PresetPreview()
    {
        Before = new(_before,_media,_clock);
        After = new(_after,_media,_clock);
        SetGenerator("Prism");
    }
    public void SetGenerator(string name)
    {
        if (!GeneratorCatalog.Names.Contains(name)) return;
        foreach (var engine in new[] { _before,_after })
        {
            var layer = engine.Project.Layers[0];
            engine.SetClip(layer.Id,0,new() { Name=name,Source=name,Kind=SourceKind.Generator });
            engine.Execute(new(ControlAction.LaunchClip,layer.Id));
        }
        var now = Stopwatch.GetTimestamp();
        _before.Project.Layers[0].RestartPlayback(now);
        _after.Project.Layers[0].RestartPlayback(now);
        SetPreset(_preset);
        _before.ClearHistory();
    }
    public void SetPreset(EffectPreset? preset)
    {
        _preset = preset;
        var layer = _after.Project.Layers[0];
        _after.ApplyEffectPreset(new(EffectScope.Clip,layer.Id,layer.Clips[0]!.Id),preset ?? new("No preset",[]));
        _after.ClearHistory();
    }
    public void Dispose() { _before.StopAll(); _after.StopAll(); _media.Dispose(); }
}
