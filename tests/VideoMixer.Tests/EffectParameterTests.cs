using System.Collections.Immutable;
using System.Text.Json;
using VideoMixer.Core;
using Xunit;

namespace VideoMixer.Tests;

public sealed class EffectParameterTests
{
    private static MixerEngine Engine() { var engine = new MixerEngine(); engine.SeedDemo(); return engine; }
    private static ControlTarget Target(EffectDefinition effect,string? key) => new(ControlAction.EffectParameter,EffectId:effect.Id,ParameterKey:key);

    [Fact]
    public void IndependentKeysUndoWithoutRollingBackLiveValuesOrPlayback()
    {
        var e = Engine(); var layer = e.Project.Layers[0]; e.Execute(new(ControlAction.LaunchClip,layer.Id));
        e.Execute(new(ControlAction.PauseLayer,layer.Id)); var active = layer.ActiveClip; var revision = layer.PlaybackRevision;
        var fx = e.AddEffect(new(EffectScope.Clip,layer.Id,active!.Id),EffectKind.Transform)!; e.ClearHistory();
        e.EditEffect(Target(fx,"x"),.7); e.EditEffect(Target(fx,"y"),.6);
        Assert.Equal(2,e.UndoCount);
        e.Execute(Target(fx,"rotation"),.8); e.Execute(new(ControlAction.MasterOpacity),.3);
        e.Undo(); Assert.Equal(.5,fx.Parameter("y")); Assert.Equal(.7,fx.Parameter("x"));
        Assert.Equal(.8,fx.Parameter("rotation")); Assert.Equal(.3,e.Project.MasterOpacity);
        Assert.Same(active,layer.ActiveClip); Assert.Equal(revision,layer.PlaybackRevision); Assert.True(layer.Paused);
        e.StopAll(); e.Undo(); e.Redo(); Assert.Null(layer.ActiveClip); Assert.Equal(.7,fx.Parameter("x"));
    }
    [Fact]
    public void ClipboardDuplicateAndPresetValuesRemainIndependent()
    {
        var e = Engine(); var address = new EffectAddress(EffectScope.Master); var fx = e.AddEffect(address,EffectKind.ChromaKey)!;
        e.EditEffect(Target(fx,"softness"),.2); var frozen = fx.Parameters;
        var clip = e.Project.Layers[0].Clips[0]!; clip.Effects.Add(fx.Duplicate());
        var copied = MixerEngine.CopyClip(clip);
        var preset = EffectPreset.Capture("Green",[fx],true); e.DuplicateEffect(address,fx.Id); var duplicate = e.EffectsAt(address)![1];
        e.EditEffect(Target(fx,"softness"),.7);
        Assert.Equal(.2,frozen["softness"]); Assert.Equal(.2,duplicate.Parameter("softness"));
        Assert.Equal(.2,copied.Effects[0].Parameter("softness")); Assert.NotEqual(clip.Effects[0].Id,copied.Effects[0].Id);
        e.ApplyEffectPreset(address,preset); Assert.Equal(.2,e.EffectsAt(address)![0].Parameter("softness"));
        e.Execute(Target(e.EffectsAt(address)![0],"softness"),.9); Assert.Equal(.2,preset.Instantiate()[0].Parameter("softness"));
    }
    [Theory]
    [InlineData("typo",.5)]
    [InlineData("softness",double.NaN)]
    public void InvalidEditsHaveNoSideEffects(string key,double value)
    {
        var e = Engine(); var fx = e.AddEffect(new(EffectScope.Master),EffectKind.ChromaKey)!; e.ClearHistory(); var events = 0;
        e.Changed += _ => events++;
        e.EditEffect(Target(fx,key),value); e.Execute(Target(fx,key),value);
        e.Execute(new(ControlAction.MasterOpacity,ParameterKey:"softness"),.2);
        Assert.Empty(fx.Parameters); Assert.Equal(0,events); Assert.Equal(0,e.UndoCount);
        Assert.False(e.IsValidMidiTarget(Target(fx,"bad")));
    }
    [Fact]
    public void NamedMidiTargetsPreservePickupAndSurviveReordering()
    {
        var e = Engine(); var address = new EffectAddress(EffectScope.Master); var fx = e.AddEffect(address,EffectKind.ChromaKey)!;
        e.AddEffect(address,EffectKind.Invert); e.SetMidiPickup(true); e.Execute(Target(fx,"softness"),.7);
        var knob = new MidiMessage("fixture",MidiMessageKind.ControlChange,0,40,0); e.Bind(knob,Target(fx,"softness"));
        e.ClearHistory(); var changes = 0; e.Changed += _ => changes++;
        e.ApplyMappedMidi(knob); Assert.Equal(.7,fx.Parameter("softness")); Assert.Equal(0,changes); Assert.Equal(MidiInputState.Waiting,e.LastMidiFeedback!.State);
        e.MoveEffect(address,fx.Id,1); e.ApplyMappedMidi(knob with { Value = 90 }); Assert.Equal(90/127d,fx.Parameter("softness"));
        e.EditEffect(Target(fx,"softness"),.2); e.ApplyMappedMidi(knob with { Value = 91 }); Assert.Equal(.2,fx.Parameter("softness"));
        Assert.Equal(MidiInputState.Waiting,e.LastMidiFeedback!.State); Assert.Contains("Softness",e.DescribeMidiTarget(Target(fx,"softness")));
        e.RemoveEffect(address,fx.Id); Assert.Empty(e.Project.MidiBindings); e.Undo(); Assert.Single(e.Project.MidiBindings);
        e.Execute(Target(fx,"invert"),.8); Assert.Equal(1,fx.Parameter("invert"));
    }
    [Fact]
    public async Task ProjectAndPresetRoundtripKeepNamedParametersAndRejectInvalidData()
    {
        var e = Engine(); var fx = e.AddEffect(new(EffectScope.Master),EffectKind.ChromaKey)!;
        e.EditEffect(Target(fx,"red"),.25); e.EditEffect(Target(fx,"invert"),1);
        e.Bind(new("fixture",MidiMessageKind.ControlChange,0,1,0),Target(fx,"red"));
        var path = Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".json");
        try
        {
            await ProjectStorage.SaveAsync(path,e.Project); var loaded = await ProjectStorage.LoadAsync(path,e.Limits);
            Assert.Equal(MixerProject.CurrentVersion,loaded.Version); Assert.Equal(.25,loaded.MasterEffects[0].Parameter("red")); Assert.Equal("red",loaded.MidiBindings[0].Target.ParameterKey);
            await EffectPresetStorage.SaveAsync(path,EffectPreset.Capture("Key",[fx],true)); var preset = await EffectPresetStorage.LoadAsync(path);
            Assert.Equal(2,preset.Version); Assert.Equal(1,preset.Instantiate()[0].Parameter("invert"));
            await File.WriteAllTextAsync(path,"{\"Version\":1,\"Name\":\"Legacy\",\"Effects\":[{\"Kind\":\"Invert\",\"Amount\":0.4}]}");
            Assert.Equal(.4,(await EffectPresetStorage.LoadAsync(path)).Instantiate()[0].Amount);
            foreach (var parameters in new[] { ImmutableDictionary<string,double>.Empty.Add("bad",.5),
                ImmutableDictionary<string,double>.Empty.Add("red",2), ImmutableDictionary<string,double>.Empty.Add("invert",.2) })
            { fx.Parameters = parameters; Assert.Throws<InvalidDataException>(() => ProjectStorage.Validate(e.Project,e.Limits)); }
            fx.Parameters = ImmutableDictionary<string,double>.Empty;
            e.Project.MidiBindings[0] = e.Project.MidiBindings[0] with { Target = Target(fx,"unknown") };
            Assert.Throws<InvalidDataException>(() => ProjectStorage.Validate(e.Project,e.Limits));
        }
        finally { File.Delete(path); }
    }
    [Theory]
    [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)] [InlineData(5)] [InlineData(6)] [InlineData(7)] [InlineData(8)]
    public async Task LegacySessionsKeepOriginalEffectsAndMidiAmount(int version)
    {
        var e = Engine(); var fx = e.AddEffect(new(EffectScope.Master),EffectKind.Invert)!; fx.Amount = .6;
        e.Bind(new("legacy",MidiMessageKind.ControlChange,0,7,0),Target(fx,null)); e.Project.Version = version;
        var path = Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".json");
        try
        {
            await File.WriteAllTextAsync(path,JsonSerializer.Serialize(e.Project)); var loaded = await ProjectStorage.LoadAsync(path,e.Limits);
            Assert.Equal(MixerProject.CurrentVersion,loaded.Version); Assert.Equal(.6,loaded.MasterEffects[0].Amount); Assert.Empty(loaded.MasterEffects[0].Parameters);
            Assert.Null(loaded.MidiBindings[0].Target.ParameterKey);
        }
        finally { File.Delete(path); }
    }
}
