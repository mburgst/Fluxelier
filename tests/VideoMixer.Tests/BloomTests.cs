using VideoMixer.Core;
using Xunit;

namespace VideoMixer.Tests;

public sealed class BloomTests
{
    [Theory]
    [InlineData(EffectScope.Clip)] [InlineData(EffectScope.Layer)] [InlineData(EffectScope.Master)]
    public void BloomEditsPreservePlaybackAndUnrelatedLiveValues(EffectScope scope)
    {
        var e = new MixerEngine(); e.SeedDemo(); var layer = e.Project.Layers[0];
        e.Execute(new(ControlAction.LaunchClip,layer.Id)); e.Execute(new(ControlAction.PauseLayer,layer.Id));
        var clip = layer.ActiveClip!; var revision = layer.PlaybackRevision;
        var fx = e.AddEffect(new(scope,layer.Id,clip.Id),EffectKind.Bloom)!;
        e.ClearHistory(); e.EditEffect(new(ControlAction.EffectParameter,EffectId:fx.Id,ParameterKey:"radius"),.9);
        e.Execute(new(ControlAction.EffectParameter,EffectId:fx.Id,ParameterKey:"threshold"),.8);
        e.Execute(new(ControlAction.MasterOpacity),.3); e.Undo();
        Assert.Equal(.4,fx.Parameter("radius")); Assert.Equal(.8,fx.Parameter("threshold"));
        Assert.Equal(.3,e.Project.MasterOpacity); Assert.Same(clip,layer.ActiveClip); Assert.True(layer.Paused);
        Assert.Equal(revision,layer.PlaybackRevision); e.StopAll(); e.Redo(); Assert.Null(layer.ActiveClip);
    }
    [Theory]
    [InlineData("Soft glow")] [InlineData("Neon halo")]
    public void GlowPresetsHaveIndependentParametersAndIdentities(string name)
    {
        var preset = EffectPresetCatalog.All.Single(p => p.Name == name); EffectPresetStorage.Validate(preset);
        var first = preset.Instantiate(); var second = preset.Instantiate();
        var a = first.Single(e => e.Kind == EffectKind.Bloom); var b = second.Single(e => e.Kind == EffectKind.Bloom);
        var radius = b.Parameter("radius"); EffectParameters.Set(a,"radius",.99);
        Assert.Equal(radius,b.Parameter("radius")); Assert.NotEqual(a.Id,b.Id);
        Assert.Equal(radius,preset.Instantiate().Single(e => e.Kind == EffectKind.Bloom).Parameter("radius"));
    }
    [Fact]
    public async Task BloomSessionAndPresetRoundtripKeepAllSettingsAndMidiAddress()
    {
        var e = new MixerEngine(); e.SeedDemo(); var fx = e.AddEffect(new(EffectScope.Master),EffectKind.Bloom)!;
        e.EditEffect(new(ControlAction.EffectParameter,EffectId:fx.Id),.7);
        e.EditEffect(new(ControlAction.EffectMix,EffectId:fx.Id),.4);
        foreach(var (key,value) in new[] { ("threshold",.3),("softness",.2),("radius",.9) }) EffectParameters.Set(fx,key,value);
        var target = new ControlTarget(ControlAction.EffectParameter,EffectId:fx.Id,ParameterKey:"radius");
        e.Bind(new("fixture",MidiMessageKind.ControlChange,0,1,0),target);
        var path = Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".json");
        try
        {
            await ProjectStorage.SaveAsync(path,e.Project); var loaded = await ProjectStorage.LoadAsync(path,e.Limits);
            Assert.Equal(MixerProject.CurrentVersion,loaded.Version); var restored = loaded.MasterEffects.Single();
            Assert.Equal(EffectKind.Bloom,restored.Kind); Assert.Equal(fx.Id,restored.Id); Assert.Equal(target,loaded.MidiBindings.Single().Target);
            Assert.Equal(fx.Parameters,restored.Parameters); Assert.Equal(.7,restored.Amount); Assert.Equal(.4,restored.Mix);
            await EffectPresetStorage.SaveAsync(path,EffectPreset.Capture("Bloom fixture",[fx],false));
            var preset = await EffectPresetStorage.LoadAsync(path); Assert.False(preset.ChainEnabled);
            Assert.Equal(fx.Parameters,preset.Instantiate().Single().Parameters);
        }
        finally { File.Delete(path); }
    }
    [Fact]
    public void BloomMidiPickupWaitsAndRearmsAfterReset()
    {
        var e = new MixerEngine(); e.SeedDemo(); var fx = e.AddEffect(new(EffectScope.Master),EffectKind.Bloom)!;
        var target = new ControlTarget(ControlAction.EffectParameter,EffectId:fx.Id,ParameterKey:"radius");
        var knob = new MidiMessage("fixture",MidiMessageKind.ControlChange,0,5,0);
        e.Bind(knob,target); e.SetMidiPickup(true); e.ClearHistory(); var changed=0; e.Changed += _ => changed++;
        e.ApplyMappedMidi(knob); Assert.Equal(MidiInputState.Waiting,e.LastMidiFeedback!.State);
        Assert.Equal(0,changed); Assert.Equal(0,e.UndoCount); Assert.Equal(.4,fx.Parameter("radius"));
        e.ApplyMappedMidi(knob with {Value=100}); Assert.Equal(100/127d,fx.Parameter("radius"));
        e.ResetEffect(fx.Id); Assert.Equal(.4,fx.Parameter("radius"));
        e.ApplyMappedMidi(knob with {Value=101}); Assert.Equal(.4,fx.Parameter("radius")); Assert.Equal(MidiInputState.Waiting,e.LastMidiFeedback!.State);
    }
}
