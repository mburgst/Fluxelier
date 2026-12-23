using VideoMixer.Core;
using Xunit;

namespace VideoMixer.Tests;

public class EngineTests
{
    [Fact]
    public void LayersAreDynamicAndBounded()
    {
        var engine = new MixerEngine();
        Assert.Equal(8, engine.Project.Layers.Count);
        Assert.Null(engine.AddLayer());
        var removedId = engine.Project.Layers[3].Id;
        Assert.True(engine.RemoveLayer(removedId));
        var added = engine.AddLayer();
        Assert.NotNull(added);
        Assert.NotEqual(removedId, added.Id);
        Assert.Equal(8, added.Clips.Count);
        while (engine.Project.Layers.Count > 1) engine.RemoveLayer(engine.Project.Layers[0].Id);
        Assert.False(engine.RemoveLayer(engine.Project.Layers[0].Id));
    }

    [Fact]
    public void CoreCanSupportMoreThanApcBank()
    {
        var engine = new MixerEngine(new(16, 12));
        Assert.Equal(16, engine.Project.Layers.Count);
        Assert.Equal(12, engine.Project.Layers[15].Clips.Count);
    }

    [Fact]
    public void LaunchChangesOnlyTheTargetLayerAndEmptySlotDoesNotStopIt()
    {
        var engine = new MixerEngine(); engine.SeedDemo();
        var one = engine.Project.Layers[0]; var two = engine.Project.Layers[1];
        engine.SetClip(two.Id,2,new() { Name = "Other layer fixture", Kind = SourceKind.Generator, Source = "Rings" });
        engine.Execute(new(ControlAction.LaunchClip, two.Id, 2));
        Assert.Equal(0, one.ActiveSlot); Assert.Equal(2, two.ActiveSlot);
        engine.SetClip(one.Id, 7, null);
        engine.Execute(new(ControlAction.LaunchClip, one.Id, 7));
        Assert.Equal(0, one.ActiveSlot);
        engine.SetClip(one.Id, 0, null);
        Assert.Null(one.ActiveSlot);
        engine.StopAll(); Assert.All(engine.Project.Layers, l => Assert.Null(l.ActiveSlot));
    }

    [Fact]
    public void MappingsSurviveLayerRemovalBeforeTheirTarget()
    {
        var engine = new MixerEngine();
        var target = engine.Project.Layers[3];
        var message = new MidiMessage("LPD8", MidiMessageKind.ControlChange, 0, 12, 64);
        engine.Bind(message, new(ControlAction.LayerOpacity, target.Id));
        engine.RemoveLayer(engine.Project.Layers[0].Id);
        Assert.True(engine.ApplyMappedMidi(message));
        Assert.Equal(64 / 127.0, target.Opacity, 5);
        engine.RemoveLayer(target.Id);
        Assert.Empty(engine.Project.MidiBindings);
    }

    [Fact]
    public void LearnUsesDeviceChannelAndMessageTypeAndReplacesDuplicates()
    {
        var engine = new MixerEngine();
        var message = new MidiMessage("A", MidiMessageKind.ControlChange, 0, 1, 0);
        engine.Bind(message, new(ControlAction.MasterOpacity));
        engine.Bind(message, new(ControlAction.LayerOpacity, engine.Project.Layers[0].Id));
        Assert.Single(engine.Project.MidiBindings);
        Assert.False(engine.ApplyMappedMidi(message with { Device = "B" }));
        Assert.False(engine.ApplyMappedMidi(message with { Channel = 1 }));
        Assert.True(engine.ApplyMappedMidi(message));
        Assert.Equal(0, engine.Project.Layers[0].Opacity);
        Assert.Equal(1, engine.Project.MasterOpacity);
    }

    [Fact]
    public void NoteReleaseDoesNotToggleBlackout()
    {
        var engine = new MixerEngine();
        var press = new MidiMessage("A", MidiMessageKind.Note, 0, 1, 127);
        engine.Bind(press, new(ControlAction.Blackout));
        engine.ApplyMappedMidi(press);
        engine.ApplyMappedMidi(press with { Value = 0 });
        Assert.True(engine.Project.Blackout);
    }

    [Fact]
    public void ParametersRejectNonFiniteValuesAndClampRange()
    {
        var engine = new MixerEngine();
        engine.Execute(new(ControlAction.MasterOpacity), double.NaN);
        Assert.Equal(1, engine.Project.MasterOpacity);
        engine.Execute(new(ControlAction.MasterOpacity), -4);
        Assert.Equal(0, engine.Project.MasterOpacity);
    }

    [Fact]
    public async Task SaveLoadPreservesEightLayersAndMappings()
    {
        var engine = new MixerEngine(); engine.SeedDemo();
        engine.Project.Layers[7].Opacity = .37;
        engine.SetClipBlend(engine.Project.Layers[0].Id, engine.Project.Layers[0].Clips[0]!.Id, BlendMode.Add);
        engine.Bind(new("LPD8", MidiMessageKind.ControlChange, 2, 7, 23), new(ControlAction.EffectAmount, engine.Project.Layers[7].Id));
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".mix.json");
        try
        {
            await ProjectStorage.SaveAsync(path, engine.Project);
            var restored = await ProjectStorage.LoadAsync(path, engine.Limits);
            Assert.Equal(8, restored.Layers.Count);
            Assert.Equal(.37, restored.Layers[7].Opacity);
            Assert.Equal(BlendMode.Add, restored.Layers[0].Clips[0]!.Blend);
            Assert.Equal(engine.Project.Layers[0].Clips[0]!.Id, restored.Layers[0].Clips[0]!.Id);
            Assert.Equal(engine.Project.Layers[0].Clips[0]!.Source, restored.Layers[0].Clips[0]!.Source);
            Assert.Equal(engine.Project.MidiBindings[0], restored.MidiBindings[0]);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void InvalidLoadDoesNotReplaceTheRunningProject()
    {
        var engine = new MixerEngine(); var before = engine.Project;
        Assert.Throws<InvalidDataException>(() => engine.Load(new MixerProject { Version = 42 }));
        Assert.Same(before, engine.Project);
    }

    [Fact]
    public void DuplicateLayerIdsAreRejected()
    {
        var engine = new MixerEngine(); engine.Project.Layers[1] = engine.Project.Layers[0];
        Assert.Throws<InvalidDataException>(() => ProjectStorage.Validate(engine.Project, engine.Limits));
    }
}
