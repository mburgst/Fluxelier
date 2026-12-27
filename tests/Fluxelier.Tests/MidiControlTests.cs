using System.Text.Json;
using Fluxelier.Core;
using Fluxelier.Midi;
using Xunit;

namespace Fluxelier.Tests;

public sealed class MidiControlTests
{
    private static MidiMessage Knob(int value = 0,string device = "LPD8",int number = 1,int channel = 0) => new(device,MidiMessageKind.ControlChange,channel,number,value);
    private static MixerEngine Mixer()
    { var engine = new MixerEngine(); engine.SeedDemo(); engine.SetMidiPickup(true); return engine; }
    [Fact]
    public void PickupWaitsWithoutChangeOrHistoryAndCapturesOnCrossingOrNearValue()
    {
        var engine = Mixer(); engine.Execute(new(ControlAction.MasterOpacity),.6);
        engine.Bind(Knob(),new(ControlAction.MasterOpacity)); engine.ClearHistory();
        var events = new List<ChangeKind>(); engine.Changed += events.Add;
        Assert.True(engine.ApplyMappedMidi(Knob(0))); engine.ApplyMappedMidi(Knob(40));
        Assert.Equal(.6,engine.Project.MasterOpacity); Assert.Empty(events); Assert.Equal(0,engine.UndoCount);
        Assert.Equal(MidiInputState.Waiting,engine.LastMidiFeedback!.State); Assert.Equal(.6,engine.LastMidiFeedback.TargetPosition!.Value,8);
        engine.ApplyMappedMidi(Knob(100)); Assert.Equal(100/127d,engine.Project.MasterOpacity,8);
        engine.ApplyMappedMidi(Knob(110)); Assert.Equal(110/127d,engine.Project.MasterOpacity,8);
        Assert.Equal(MidiInputState.Applied,engine.LastMidiFeedback.State);
        engine.ResetMidiInput(); engine.Execute(new(ControlAction.MasterOpacity),.5); engine.ApplyMappedMidi(Knob(63));
        Assert.Equal(63/127d,engine.Project.MasterOpacity,8); // One MIDI step tolerance accepts either adjacent quantized value.
    }
    [Fact]
    public void MouseAndOtherControllerChangesRearmWithoutCrossingAnOldPosition()
    {
        var engine = Mixer(); var target = new ControlTarget(ControlAction.MasterOpacity);
        engine.Bind(Knob(),target); engine.Bind(Knob(device:"Second"),target);
        engine.ApplyMappedMidi(Knob(127)); engine.ApplyMappedMidi(Knob(100));
        engine.Execute(target,.5); engine.ApplyMappedMidi(Knob(20)); // Old 100 -> 20 crosses .5, but the target changed in between.
        Assert.Equal(.5,engine.Project.MasterOpacity); Assert.Equal(MidiInputState.Waiting,engine.LastMidiFeedback!.State);
        engine.ApplyMappedMidi(Knob(64,device:"Second")); engine.ApplyMappedMidi(Knob(120,device:"Second"));
        engine.ApplyMappedMidi(Knob(126)); Assert.Equal(120/127d,engine.Project.MasterOpacity,8); // First movement after another controller takes over waits.
        engine.ApplyMappedMidi(Knob(119)); Assert.Equal(119/127d,engine.Project.MasterOpacity,8);
        Assert.False(engine.ApplyMappedMidi(Knob(0,channel:1))); Assert.Equal(MidiInputState.Unmapped,engine.LastMidiFeedback!.State);
    }
    [Fact]
    public void InvertedRangesReportPhysicalDirectionAndCannotJumpToUnreachableValues()
    {
        var engine = Mixer(); engine.Execute(new(ControlAction.MasterOpacity),.4); engine.Bind(Knob(),new(ControlAction.MasterOpacity));
        Assert.True(engine.EditMidiBinding(engine.Project.MidiBindings[0],.2,.8,true));
        engine.ApplyMappedMidi(Knob(0)); Assert.Equal(.4,engine.Project.MasterOpacity);
        Assert.Equal(2/3d,engine.LastMidiFeedback!.TargetPosition!.Value,8);
        engine.ApplyMappedMidi(Knob(100)); Assert.Equal(.2+(1-100/127d)*.6,engine.Project.MasterOpacity,8);
        engine.Execute(new(ControlAction.MasterOpacity),1); engine.ApplyMappedMidi(Knob(0)); engine.ApplyMappedMidi(Knob(127));
        Assert.Equal(1,engine.Project.MasterOpacity); Assert.Equal(MidiInputState.OutsideRange,engine.LastMidiFeedback!.State);
        engine.SetMidiPickup(false); engine.ApplyMappedMidi(Knob(0)); Assert.Equal(.8,engine.Project.MasterOpacity,8);
        Assert.True(engine.EditMidiBinding(engine.Project.MidiBindings[0],.3,.3,false)); engine.SetMidiPickup(true);
        engine.ApplyMappedMidi(Knob(127)); Assert.Equal(.8,engine.Project.MasterOpacity,8);
        engine.Execute(new(ControlAction.MasterOpacity),.3); engine.ApplyMappedMidi(Knob(0)); Assert.Equal(MidiInputState.Applied,engine.LastMidiFeedback.State);
    }
    [Fact]
    public void PickupCoversLayerEffectsMixAndTempoWhileNotesStayImmediate()
    {
        var engine = Mixer(); var layer = engine.Project.Layers[0]; var fx = engine.AddEffect(new(EffectScope.Master),EffectKind.Invert)!;
        var targets = new[] { new ControlTarget(ControlAction.LayerOpacity,layer.Id),new(ControlAction.EffectParameter,EffectId:fx.Id),
            new(ControlAction.EffectMix,EffectId:fx.Id),new(ControlAction.Tempo),new(ControlAction.EffectAmount,layer.Id) };
        foreach (var target in targets)
        {
            engine.Execute(target,.6); engine.Bind(Knob(),target); engine.ApplyMappedMidi(Knob(0));
            Assert.Equal(MidiInputState.Waiting,engine.LastMidiFeedback!.State);
            engine.ApplyMappedMidi(Knob(76)); Assert.Equal(MidiInputState.Applied,engine.LastMidiFeedback.State);
        }
        Assert.Equal(76/127d,layer.Opacity,8); Assert.Equal(76/127d,fx.Amount,8); Assert.Equal(76/127d,fx.Mix,8);
        Assert.Equal(30+270*76/127d,engine.Project.TempoBpm,8);
        var note = new MidiMessage("Pad",MidiMessageKind.Note,0,1,50); engine.Bind(note,new(ControlAction.MasterOpacity));
        engine.ApplyMappedMidi(note); Assert.Equal(50/127d,engine.Project.MasterOpacity,8);
        engine.ApplyMappedMidi(note with { Value = 0 }); Assert.Equal(50/127d,engine.Project.MasterOpacity,8);
    }
    [Fact]
    public void DeviceProfileSharesPickupAndCustomOverrideRemovalRestoresProfileWithUndo()
    {
        var engine = Mixer(); var layer = engine.Project.Layers[0]; var apc = Knob(0,"APC mini mk2",48);
        var profile = ControllerProfile.ApcMini.Resolve(apc,engine.Project)!;
        engine.ApplyMidi(apc,profile); Assert.Equal(1,layer.Opacity); Assert.Equal(MidiInputState.Waiting,engine.LastMidiFeedback!.State);
        engine.ApplyMidi(apc with { Value = 127 },profile); engine.ApplyMidi(apc with { Value = 64 },profile); Assert.Equal(64/127d,layer.Opacity,8);
        engine.Bind(apc,new(ControlAction.MasterOpacity)); engine.ApplyMidi(apc with { Value = 10 },profile);
        Assert.Equal(1,engine.Project.MasterOpacity); Assert.Equal(64/127d,layer.Opacity,8);
        engine.ApplyMidi(apc with { Value = 127 },profile); engine.ApplyMidi(apc with { Value = 80 },profile);
        var custom = Assert.Single(engine.Project.MidiBindings); Assert.True(engine.RemoveMidiBinding(custom));
        engine.ApplyMidi(apc with { Value = 0 },profile); Assert.Equal(64/127d,layer.Opacity,8);
        engine.ApplyMidi(apc with { Value = 64 },profile); engine.ApplyMidi(apc with { Value = 20 },profile); Assert.Equal(20/127d,layer.Opacity,8);
        engine.Undo(); Assert.Equal(custom,Assert.Single(engine.Project.MidiBindings)); Assert.Equal(20/127d,layer.Opacity,8); Assert.Equal(80/127d,engine.Project.MasterOpacity,8);
    }
    [Fact]
    public void BankMappingsUseEdgesAndBoundsWithoutChangingPlaybackOrPendingLaunches()
    {
        var engine = Mixer(); var layer = engine.Project.Layers[0]; var clip = layer.ActiveClip; var revision = layer.PlaybackRevision;
        engine.AddClipBank(); engine.AddClipBank(); engine.SetSlotBank(0); engine.SetLaunchQuantization(LaunchQuantization.Bar);
        engine.Execute(new(ControlAction.LaunchClip,layer.Id,2)); var pending = Assert.Single(engine.QueuedLaunches);
        engine.Bind(Knob(),new(ControlAction.NextBank)); engine.ApplyMappedMidi(Knob(100)); engine.ApplyMappedMidi(Knob(127));
        Assert.Equal(1,engine.Project.SlotBank); engine.ApplyMappedMidi(Knob(0)); engine.ApplyMappedMidi(Knob(100)); Assert.Equal(2,engine.Project.SlotBank);
        engine.ApplyMappedMidi(Knob(0)); engine.ApplyMappedMidi(Knob(100)); Assert.Equal(2,engine.Project.SlotBank); Assert.Equal(24,engine.SlotCount);
        var pad = new MidiMessage("Pad",MidiMessageKind.Note,0,2,127); engine.Bind(pad,new(ControlAction.PreviousBank));
        engine.ApplyMappedMidi(pad); engine.ApplyMappedMidi(pad with { Value = 0 }); Assert.Equal(1,engine.Project.SlotBank);
        Assert.Same(clip,layer.ActiveClip); Assert.Equal(revision,layer.PlaybackRevision); Assert.Equal(pending,Assert.Single(engine.QueuedLaunches));
    }
    [Fact]
    public void SelectedLoopPresetsUseNotePressesAndRearmedCcEdges()
    {
        var engine = Mixer();
        var requests = new List<int>();
        engine.SelectedClipBeatLengthRequested = beats => { requests.Add(beats); return true; };
        var four = new MidiMessage("Pad", MidiMessageKind.Note, 0, 7, 37);
        var eight = Knob(127, number: 8);
        Assert.True(engine.Bind(four, new(ControlAction.SelectedClipFourBeats)));
        Assert.True(engine.Bind(eight, new(ControlAction.SelectedClipEightBeats)));

        engine.ApplyMidi(eight);
        engine.ApplyMidi(four with { Value = 0 });
        Assert.Empty(requests);
        engine.ApplyMidi(eight with { Value = 0 });
        engine.ApplyMidi(eight);
        engine.ApplyMidi(eight with { Value = 100 });
        engine.ApplyMidi(four);
        Assert.Equal(new[] { 8, 4 }, requests);
        Assert.Equal(MidiInputState.Applied, engine.LastMidiFeedback!.State);

        engine.SetPerformanceLocked(true);
        engine.ApplyMidi(eight with { Value = 0 });
        engine.ApplyMidi(eight);
        engine.ApplyMidi(eight with { Value = 100 });
        engine.ApplyMidi(four);
        Assert.Equal(MidiInputState.Applied, engine.LastMidiFeedback!.State);
        Assert.Equal(new[] { 8, 4, 8, 4 }, requests);
        engine.SetPerformanceLocked(false);
        Assert.True(engine.SetProjectMode(SetMode.Presentation));
        engine.ApplyMidi(four);
        Assert.Equal(MidiInputState.Unavailable, engine.LastMidiFeedback!.State);
        Assert.Equal(4, requests.Count);
    }

    [Fact]
    public void MappingEditsAreAtomicUndoableAndRejectStaleOrInvalidInput()
    {
        var engine = Mixer(); Assert.False(engine.Bind(Knob(),new(ControlAction.LayerOpacity,Guid.NewGuid())));
        var effect = engine.AddEffect(new(EffectScope.Master),EffectKind.Invert)!;
        Assert.False(engine.Bind(Knob(),new(ControlAction.EffectMix,Guid.NewGuid(),EffectId:effect.Id)));
        Assert.False(engine.Bind(Knob(-1),new(ControlAction.MasterOpacity)));
        engine.Bind(Knob(),new(ControlAction.MasterOpacity)); var before = engine.Project.MidiBindings[0]; engine.ClearHistory();
        Assert.False(engine.EditMidiBinding(before,.8,.2,false)); Assert.False(engine.EditMidiBinding(before,double.NaN,1,false));
        Assert.False(engine.EditMidiBinding(before,-1,1,false)); Assert.Equal(0,engine.UndoCount);
        Assert.True(engine.EditMidiBinding(before,.2,.7,true)); var edited = engine.Project.MidiBindings[0]; Assert.Equal(1,engine.UndoCount);
        Assert.False(engine.RemoveMidiBinding(before)); Assert.False(engine.EditMidiBinding(before,0,1,false));
        engine.Execute(new(ControlAction.MasterOpacity),.4); engine.Undo(); Assert.Equal(before,engine.Project.MidiBindings[0]);
        Assert.Equal(.4,engine.Project.MasterOpacity); engine.Redo(); Assert.Equal(edited,engine.Project.MidiBindings[0]);
        Assert.True(engine.RemoveMidiBinding(edited)); Assert.Empty(engine.Project.MidiBindings); engine.Undo(); Assert.Equal(edited,engine.Project.MidiBindings[0]);
    }
    [Fact]
    public void RemovedEffectAndReconnectNeverRetainCapturedHardwarePositions()
    {
        var engine = Mixer(); var address = new EffectAddress(EffectScope.Master); var effect = engine.AddEffect(address,EffectKind.Blur)!;
        engine.Execute(new(ControlAction.EffectMix,EffectId:effect.Id),1); engine.Bind(Knob(),new(ControlAction.EffectMix,EffectId:effect.Id));
        engine.ApplyMappedMidi(Knob(127)); engine.ResetMidiInput(); engine.ApplyMappedMidi(Knob(50)); Assert.Equal(1,effect.Mix);
        engine.ApplyMappedMidi(Knob(127)); engine.RemoveEffect(address,effect.Id); engine.Undo();
        engine.ApplyMappedMidi(Knob(50)); Assert.Equal(1,effect.Mix); Assert.Equal(MidiInputState.Waiting,engine.LastMidiFeedback!.State);
        engine.SetMidiPickup(false); engine.ApplyMappedMidi(Knob(50)); Assert.Equal(50/127d,effect.Mix,8);
        engine.SetMidiPickup(true); engine.ApplyMappedMidi(Knob(0)); Assert.Equal(50/127d,effect.Mix,8);
    }
    [Fact]
    public async Task SessionPersistsPickupAndRangesButDropsRuntimeAndMigratesSchemaFive()
    {
        using var folder = new TestMediaFolder(); var path = Path.Combine(folder.Root,"midi.mix.json"); var engine = Mixer();
        engine.Bind(Knob(),new(ControlAction.MasterOpacity)); engine.EditMidiBinding(engine.Project.MidiBindings[0],.1,.9,true);
        engine.Bind(Knob(number:2),new(ControlAction.NextBank)); engine.ApplyMappedMidi(Knob(0));
        Assert.True(engine.Bind(Knob(number:3), new(ControlAction.SelectedClipFourBeats)));
        Assert.True(engine.Bind(Knob(number:4), new(ControlAction.SelectedClipEightBeats)));
        await ProjectStorage.SaveAsync(path,engine.Project); var json = await File.ReadAllTextAsync(path);
        Assert.DoesNotContain("LastMidiFeedback",json); Assert.DoesNotContain("Captured",json);
        var restored = await ProjectStorage.LoadAsync(path,engine.Limits); Assert.True(restored.MidiPickupEnabled); Assert.Equal(MixerProject.CurrentVersion,restored.Version);
        Assert.Equal(engine.Project.MidiBindings,restored.MidiBindings); engine.Load(restored); Assert.Null(engine.LastMidiFeedback);
        var legacy = JsonSerializer.Serialize(new { Version = 5,engine.Project.Layers,engine.Project.Resources, TempoBpm = 137.5 });
        await File.WriteAllTextAsync(path,legacy); restored = await ProjectStorage.LoadAsync(path,engine.Limits);
        Assert.False(restored.MidiPickupEnabled); Assert.Equal(137.5,restored.TempoBpm); Assert.Equal(MixerProject.CurrentVersion,restored.Version);
        Assert.Equal(engine.Project.Resources.Select(r => r.Id),restored.Resources.Select(r => r.Id));
    }
    [Fact]
    public void AmbiguousOrUnsafePersistedMappingsAreRejected()
    {
        var engine = Mixer(); engine.Bind(Knob(),new(ControlAction.MasterOpacity)); var binding = engine.Project.MidiBindings[0];
        engine.Project.MidiBindings.Add(binding); Assert.Throws<InvalidDataException>(() => ProjectStorage.Validate(engine.Project,engine.Limits));
        engine.Project.MidiBindings = [binding with { Maximum = 1e300 }]; Assert.Throws<InvalidDataException>(() => ProjectStorage.Validate(engine.Project,engine.Limits));
        engine.Project.MidiBindings = [binding with { Minimum = .8, Maximum = .2 }]; Assert.Throws<InvalidDataException>(() => ProjectStorage.Validate(engine.Project,engine.Limits));
        var fixedSlot = new ControlTarget(ControlAction.SelectedClipFourBeats, Slot: 1);
        Assert.False(engine.Bind(Knob(), fixedSlot));
        engine.Project.MidiBindings = [binding with { Target = fixedSlot }];
        Assert.Throws<InvalidDataException>(() => ProjectStorage.Validate(engine.Project, engine.Limits));
    }
}
