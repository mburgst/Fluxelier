using VideoMixer.Core;
using Xunit;

namespace VideoMixer.Tests;

public sealed class PerformanceConceptTests
{
    private sealed class Clock : TimeProvider
    {
        public double Seconds;
        public override long TimestampFrequency => 1_000_000;
        public override long GetTimestamp() => (long)(Seconds*TimestampFrequency);
    }
    [Theory]
    [InlineData(EffectKind.BeatPulse)] [InlineData(EffectKind.BeatMotion)]
    [InlineData(EffectKind.LightLeak)]
    public void BeatWaveHasDefinedPeaksPeriodsAndPrecision(EffectKind kind)
    {
        var fx=EffectCatalog.Create(kind);
        foreach(var rate in Enumerable.Range(0,6))
        {
            EffectParameters.Set(fx,"rate",rate/5d); var period=Math.Pow(2,rate-2);
            Assert.Equal(1,BeatModulation.Evaluate(fx,0),10);
            Assert.Equal(0,BeatModulation.Evaluate(fx,period/2),10);
            Assert.Equal(.5,BeatModulation.Evaluate(fx,period/4),10);
            Assert.Equal(.5,BeatModulation.Evaluate(fx,period*1_000_000_000+period/4),10);
            Assert.Equal(1,BeatModulation.Evaluate(fx,period),10);
        }
        EffectParameters.Set(fx,"rate",.4); EffectParameters.Set(fx,"phase",.25);
        Assert.Equal(0,BeatModulation.Evaluate(fx,.25),10);
        EffectParameters.Set(fx,"shape",.5); Assert.Equal(.5,BeatModulation.Evaluate(fx,0),10);
        EffectParameters.Set(fx,"shape",1); EffectParameters.Set(fx,"phase",0); EffectParameters.Set(fx,"duty",0);
        Assert.Equal(1,BeatModulation.Evaluate(fx,.049)); Assert.Equal(0,BeatModulation.Evaluate(fx,.051));
        EffectParameters.Set(fx,"duty",1); Assert.Equal(1,BeatModulation.Evaluate(fx,.949)); Assert.Equal(0,BeatModulation.Evaluate(fx,.951));
    }
    [Fact]
    public void BeatEvaluationDoesNotWriteManualValuesOrHistoryAndTempoPreservesPhase()
    {
        var clock=new Clock(); var e=new MixerEngine(timeProvider:clock); e.SeedDemo();
        var fx=e.AddEffect(new(EffectScope.Master),EffectKind.BeatPulse)!; var original=fx.Parameters;
        e.ClearHistory(); var changed=0; e.Changed+=_ => changed++;
        clock.Seconds=.125; Assert.Equal(.5,BeatModulation.Evaluate(fx,e.Transport.Position),10);
        for(var i=0;i<1000;i++) BeatModulation.Evaluate(fx,i*.01);
        Assert.Equal(0,changed); Assert.Equal(0,e.UndoCount); Assert.Same(original,fx.Parameters);
        e.SetTempo(60); Assert.Equal(.5,BeatModulation.Evaluate(fx,e.Transport.Position),10);
        clock.Seconds+=.25; Assert.Equal(0,BeatModulation.Evaluate(fx,e.Transport.Position),10);
    }
    [Theory]
    [InlineData(EffectKind.BeatPulse,"target")] [InlineData(EffectKind.BeatMotion,"motion")]
    [InlineData(EffectKind.LightLeak,"shape")]
    public async Task BeatControlsUseUndoMidiAndExistingStorage(EffectKind kind,string choice)
    {
        var e=new MixerEngine(); e.SeedDemo(); var layer=e.Project.Layers[0]; var active=layer.ActiveClip;
        e.Execute(new(ControlAction.PauseLayer,layer.Id)); var revision=layer.PlaybackRevision;
        var fx=e.AddEffect(new(EffectScope.Clip,layer.Id,active!.Id),kind)!; e.ClearHistory();
        var phase=new ControlTarget(ControlAction.EffectParameter,EffectId:fx.Id,ParameterKey:"phase");
        e.EditEffect(phase,.7); Assert.Equal(1,e.UndoCount);
        e.Execute(new(ControlAction.EffectParameter,EffectId:fx.Id,ParameterKey:choice),1); e.Execute(new(ControlAction.MasterOpacity),.4);
        e.Undo(); Assert.Equal(0,fx.Parameter("phase")); Assert.Equal(1,fx.Parameter(choice)); Assert.Equal(.4,e.Project.MasterOpacity);
        Assert.Same(active,layer.ActiveClip); Assert.True(layer.Paused); Assert.Equal(revision,layer.PlaybackRevision);
        e.SetMidiPickup(true); e.Execute(phase,.7); var cc=new MidiMessage("test",MidiMessageKind.ControlChange,0,15,0); e.Bind(cc,phase);
        e.ApplyMappedMidi(cc); Assert.Equal(MidiInputState.Waiting,e.LastMidiFeedback!.State); Assert.Equal(.7,fx.Parameter("phase"));
        e.ApplyMappedMidi(cc with { Value=90 }); Assert.Equal(90/127d,fx.Parameter("phase"));
        var path=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".json");
        try {
            await ProjectStorage.SaveAsync(path,e.Project); var project=await ProjectStorage.LoadAsync(path,e.Limits);
            Assert.Equal(MixerProject.CurrentVersion,project.Version); Assert.Equal(kind,project.Layers[0].Clips[0]!.Effects[0].Kind);
            await EffectPresetStorage.SaveAsync(path,EffectPreset.Capture("Beat",[fx],true));
            var preset=await EffectPresetStorage.LoadAsync(path); Assert.Equal(2,preset.Version); Assert.Equal(fx.Parameters,preset.Instantiate()[0].Parameters);
        } finally { File.Delete(path); }
    }
    [Fact]
    public void BeatPresetsAreSearchableAndIndependent()
    {
        var store=new PresetLibraryStore(Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".json"));
        var items=store.Query("beat"); Assert.Equal(5,items.Count);
        Assert.Contains(items, item => item.Preset.Name == "Beat Skip");
        Assert.Equal(EffectPresetCatalog.All.Count,store.Query().Count);
        foreach(var item in items) { var a=item.Preset.Instantiate(); var b=item.Preset.Instantiate(); Assert.NotEqual(a[0].Id,b[0].Id); }
    }
    [Fact]
    public void AuditionFreezesLookAndPlaybackWithoutTouchingLiveState()
    {
        var e=new MixerEngine(); e.SeedDemo(); var layer=e.Project.Layers[0]; var clip=layer.ActiveClip!;
        clip.Blend=BlendMode.Multiply; clip.Effects.Add(EffectCatalog.Create(EffectKind.BeatPulse));
        layer.Effects.Add(EffectCatalog.Create(EffectKind.Invert)); e.Project.MasterEffects.Add(EffectCatalog.Create(EffectKind.BeatMotion));
        e.Execute(new(ControlAction.PauseLayer,layer.Id)); e.Execute(new(ControlAction.MasterOpacity),.3); e.Project.Blackout=true;
        var revision=layer.PlaybackRevision; e.ClearHistory(); var changes=0; e.Changed+=_=>changes++;
        var snapshot=ClipAudition.Capture(e,layer.Id,clip.Id)!; var preview=snapshot.CreateEngine(); var copy=preview.Project.Layers[0].Clips[0]!;
        Assert.NotEqual(clip.Id,copy.Id); Assert.NotEqual(clip.Effects[0].Id,copy.Effects[0].Id); Assert.Equal(BlendMode.Normal,copy.Blend);
        Assert.Equal(1,preview.Project.MasterOpacity); Assert.False(preview.Project.Blackout);
        clip.Effects[0].Amount=.12; layer.Effects[0].Enabled=false;
        Assert.Equal(.65,copy.Effects[0].Amount); Assert.True(preview.Project.Layers[0].Effects[0].Enabled);
        preview.Execute(new(ControlAction.LaunchClip,preview.Project.Layers[0].Id)); preview.StopAll();
        Assert.Equal(0,changes); Assert.Equal(0,e.UndoCount); Assert.Same(clip,layer.ActiveClip); Assert.True(layer.Paused); Assert.Equal(revision,layer.PlaybackRevision);
    }
    [Fact]
    public void OriginalSizeAuditionFreezesCanvasWithoutOutputRouting()
    {
        var engine = new MixerEngine();
        var layer = engine.Project.Layers[0];
        engine.SetClip(layer.Id, 0, new() { Kind = SourceKind.Image, Source = "poster.png", Framing = new() });
        var portrait = engine.Project.Outputs with { Enabled = true, CanvasWidth = 1080, CanvasHeight = 1920 };
        Assert.True(engine.ApplyOutputs(engine.Project, engine.Project.Outputs, portrait));
        var snapshot = ClipAudition.Capture(engine, layer.Id, layer.Clips[0]!.Id)!;
        Assert.True(engine.ApplyOutputs(engine.Project, portrait, portrait with { Enabled = false }));
        var preview = snapshot.CreateEngine().Project.Outputs;
        Assert.True(preview.Enabled);
        Assert.Equal((1080, 1920), preview.FramingCanvasSize);
        Assert.NotEqual(portrait.Profiles[0].Id, preview.Profiles[0].Id);
        Assert.Equal((1920, 1080), engine.Project.Outputs.FramingCanvasSize);
    }

    [Fact]
    public void AuditionLaunchFollowsSameLayerMovesAndUsesQuantization()
    {
        var time=new Clock(); var e=new MixerEngine(timeProvider:time); e.SeedDemo(); var layer=e.Project.Layers[0]; var clip=layer.Clips[1]!;
        var snapshot=ClipAudition.Capture(e,layer.Id,clip.Id)!;
        e.MoveClips(layer.Id,[clip.Id],layer.Id,12); Assert.True(snapshot.IsCurrent);
        e.SetLaunchQuantization(LaunchQuantization.Beat); Assert.True(snapshot.Launch()); Assert.NotSame(clip,layer.ActiveClip);
        Assert.Equal(clip.Id,Assert.Single(e.QueuedLaunches).ClipId);
        time.Seconds=.5; e.AdvanceTransport(); Assert.Same(clip,layer.ActiveClip);
        e.MoveClips(layer.Id,[clip.Id],e.Project.Layers[1].Id,0); Assert.False(snapshot.IsCurrent); Assert.False(snapshot.Launch());
    }
    [Theory]
    [InlineData("source")] [InlineData("resource")] [InlineData("clip")] [InlineData("project")]
    public void StaleAuditionNeverLaunchesReplacement(string change)
    {
        var e=new MixerEngine(); e.SeedDemo(); var layer=e.Project.Layers[0]; var clip=layer.Clips[1]!;
        var snapshot=ClipAudition.Capture(e,layer.Id,clip.Id)!;
        switch(change) {
            case "source": clip.Source="Grid"; break;
            case "resource": clip.ResourceId=Guid.NewGuid(); break;
            case "clip": e.SetClip(layer.Id,1,MixerEngine.CopyClip(clip)); break;
            case "project": e.Load(new MixerEngine().Project); break;
        }
        Assert.False(snapshot.IsCurrent); Assert.False(snapshot.Launch());
    }
}
