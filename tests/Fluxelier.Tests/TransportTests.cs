using System.Text.Json;
using Fluxelier.Core;
using Fluxelier.Media;
using Fluxelier.Midi;
using Xunit;

namespace Fluxelier.Tests;

public sealed class TransportTests
{
    private static (MixerEngine Engine,ManualTime Time) Demo(MixerLimits? limits = null)
    { var time = new ManualTime(); var engine = new MixerEngine(limits,time); engine.SeedDemo(); return (engine,time); }
    [Fact]
    public void TempoChangesPreservePhaseAndInvalidTempoLeavesStateUnchanged()
    {
        var (engine,time) = Demo(); time.Advance(.75); Assert.Equal(1.5,engine.Transport.Position,8);
        Assert.True(engine.SetTempo(60)); Assert.Equal(1.5,engine.Transport.Position,8);
        time.Advance(.5); Assert.Equal(2,engine.Transport.Position,8);
        foreach (var value in new[] { double.NaN,double.PositiveInfinity,29,301 }) Assert.False(engine.SetTempo(value));
        Assert.Equal(60,engine.Project.TempoBpm); Assert.Equal(60,engine.Transport.Bpm);
        Assert.Equal(0,engine.UndoCount);
    }
    [Fact]
    public void TappingEstimatesTempoAlignsPhaseAndResetsAfterLongPause()
    {
        var (engine,time) = Demo(); time.Advance(.14); engine.TapTempo(); Assert.Equal(0,engine.Transport.Position,8);
        time.Advance(.4); engine.TapTempo(); Assert.Equal(150,engine.Project.TempoBpm);
        time.Advance(.4); engine.TapTempo(); Assert.Equal(2,engine.Transport.Position,8); Assert.Equal(3,engine.Transport.TapCount);
        time.Advance(.02); engine.TapTempo(); Assert.Equal(3,engine.Transport.TapCount); Assert.Equal(150,engine.Project.TempoBpm);
        time.Advance(4); engine.TapTempo(); Assert.Equal(1,engine.Transport.TapCount);
        time.Advance(.6); engine.TapTempo(); Assert.Equal(100,engine.Project.TempoBpm); Assert.Equal(2,engine.Transport.TapCount);
    }
    [Fact]
    public void BeatQueueKeepsPlayingUntilBoundaryAndLateTicksNeverRetrigger()
    {
        var (engine,time) = Demo(); var layer = engine.Project.Layers[0]; var old = layer.ActiveClip; var revision = layer.PlaybackRevision;
        engine.SetLaunchQuantization(LaunchQuantization.Beat); time.Advance(.1);
        engine.Execute(new(ControlAction.LaunchClip,layer.Id,2));
        Assert.Same(old,layer.ActiveClip); Assert.Equal(revision,layer.PlaybackRevision); Assert.Equal(1,Assert.Single(engine.QueuedLaunches).Beat);
        time.Advance(.39); engine.AdvanceTransport(); Assert.Same(old,layer.ActiveClip);
        time.Advance(.01); engine.AdvanceTransport(); Assert.Same(layer.Clips[2],layer.ActiveClip); Assert.Empty(engine.QueuedLaunches);
        Assert.Equal(revision+1,layer.PlaybackRevision);
        time.Advance(10); engine.AdvanceTransport(); Assert.Equal(revision+1,layer.PlaybackRevision);
        engine.Execute(new(ControlAction.LaunchClip,layer.Id,2)); Assert.Single(engine.QueuedLaunches); // Explicit repeat retriggers on the next beat, not on the current boundary.
        Assert.Equal(revision+1,layer.PlaybackRevision); time.Advance(3); engine.AdvanceTransport(); Assert.Equal(revision+2,layer.PlaybackRevision);
    }
    [Fact]
    public void LatestRequestWinsGridChangesRescheduleAndImmediateReleasesQueued()
    {
        var (engine,time) = Demo(); var layer = engine.Project.Layers[0];
        engine.SetLaunchQuantization(LaunchQuantization.Beat); time.Advance(.1);
        engine.Execute(new(ControlAction.LaunchClip,layer.Id,1)); engine.Execute(new(ControlAction.LaunchClip,layer.Id,3));
        Assert.Equal(layer.Clips[3]!.Id,Assert.Single(engine.QueuedLaunches).ClipId);
        engine.SetLaunchQuantization(LaunchQuantization.Bar); Assert.Equal(4,Assert.Single(engine.QueuedLaunches).Beat);
        time.Advance(.4); engine.AdvanceTransport(); Assert.Equal(0,layer.ActiveSlot);
        engine.SetTempo(60); time.Advance(2.9); engine.AdvanceTransport(); Assert.Equal(0,layer.ActiveSlot);
        time.Advance(.1); engine.AdvanceTransport(); Assert.Equal(3,layer.ActiveSlot);
        engine.Execute(new(ControlAction.LaunchClip,layer.Id,2)); engine.SetLaunchQuantization(LaunchQuantization.Immediate);
        Assert.Equal(2,layer.ActiveSlot); Assert.Empty(engine.QueuedLaunches);
    }
    [Fact]
    public void StopCancelAndEditingCannotResurrectQueuedClipsThroughUndo()
    {
        var (engine,time) = Demo(); var a = engine.Project.Layers[0]; var b = engine.Project.Layers[1]; var clip = a.Clips[2]!;
        engine.SetLaunchQuantization(LaunchQuantization.Beat);
        engine.Execute(new(ControlAction.LaunchClip,a.Id,2)); engine.CancelQueuedLaunches(); time.Advance(1); engine.AdvanceTransport(); Assert.Equal(0,a.ActiveSlot);
        engine.Execute(new(ControlAction.LaunchClip,a.Id,2)); engine.Execute(new(ControlAction.StopLayer,a.Id)); time.Advance(1); engine.AdvanceTransport(); Assert.Null(a.ActiveClip);
        engine.Execute(new(ControlAction.LaunchClip,a.Id,2)); engine.MoveClips(a.Id,[clip.Id],a.Id,9);
        Assert.Equal(clip.Id,Assert.Single(engine.QueuedLaunches).ClipId); time.Advance(.5); engine.AdvanceTransport(); Assert.Equal(9,a.ActiveSlot);
        engine.Execute(new(ControlAction.LaunchClip,a.Id,9)); engine.MoveClips(a.Id,[clip.Id],b.Id,0);
        Assert.Empty(engine.QueuedLaunches); engine.Undo(); time.Advance(.5); engine.AdvanceTransport(); Assert.Null(a.ActiveClip); Assert.Null(b.ActiveClip);
        engine.Execute(new(ControlAction.LaunchClip,a.Id,9)); engine.DeleteClips(a.Id,[clip.Id]); Assert.Empty(engine.QueuedLaunches);
        engine.Undo(); time.Advance(.5); engine.AdvanceTransport(); Assert.Null(a.ActiveClip);
        engine.Execute(new(ControlAction.LaunchClip,a.Id,9)); engine.StopAll(); Assert.Empty(engine.QueuedLaunches);
        engine.Execute(new(ControlAction.LaunchClip,a.Id,9)); var replacement = new MixerEngine(); engine.Load(replacement.Project);
        Assert.Empty(engine.QueuedLaunches); Assert.Equal(0,engine.Transport.Position,8);
    }
    [Fact]
    public void SyncResetsToBarStartAndReplansPendingBeatWithoutRestartingPlayback()
    {
        var (engine,time) = Demo(); var layer = engine.Project.Layers[0]; var active = layer.ActiveClip; var revision = layer.PlaybackRevision;
        engine.SetLaunchQuantization(LaunchQuantization.Beat); time.Advance(5.75);
        engine.Execute(new(ControlAction.LaunchClip,layer.Id,1)); Assert.Equal(12,Assert.Single(engine.QueuedLaunches).Beat);
        engine.SynchronizeBeat(); Assert.Equal(8,engine.Transport.Position,8); Assert.Equal(9,Assert.Single(engine.QueuedLaunches).Beat);
        Assert.Same(active,layer.ActiveClip); Assert.Equal(revision,layer.PlaybackRevision);
        time.Advance(.5); engine.AdvanceTransport(); Assert.Equal(1,layer.ActiveSlot);
    }
    [Fact]
    public void ColumnLaunchBatchesDynamicLayersPreservesEmptyCellsAndBankIndependentMappings()
    {
        var (engine,time) = Demo(new(MaxLayers:16)); var first = engine.Project.Layers[0];
        foreach (var i in new[] { 1,2 }) engine.SetClip(engine.Project.Layers[i].Id,1,new() { Name = "Column fixture "+i, Kind = SourceKind.Generator, Source = "Prism" });
        engine.SetClip(engine.Project.Layers[15].Id,1,new() { Name = "Last", Kind = SourceKind.Generator, Source = "Rings" });
        var emptyColumnLayer = engine.Project.Layers[3]; engine.SetClip(emptyColumnLayer.Id,0,new() { Name = "Keep", Kind = SourceKind.Generator, Source = "Prism" });
        engine.Execute(new(ControlAction.LaunchClip,emptyColumnLayer.Id,0)); var keep = emptyColumnLayer.ActiveClip;
        var events = new List<ChangeKind>(); engine.Changed += events.Add; engine.SetLaunchQuantization(LaunchQuantization.Bar); events.Clear();
        engine.Execute(new(ControlAction.LaunchClip,emptyColumnLayer.Id,0)); engine.LaunchColumn(1);
        Assert.Equal(4,engine.QueuedLaunches.Count); Assert.DoesNotContain(engine.QueuedLaunches,q => q.LayerId == emptyColumnLayer.Id);
        Assert.Single(engine.QueuedLaunches.Select(q => q.Beat).Distinct()); Assert.Same(keep,emptyColumnLayer.ActiveClip);
        events.Clear(); time.Advance(2); engine.AdvanceTransport(); Assert.Equal(new[] { ChangeKind.Playback },events);
        Assert.All(new[] { 0,1,2,15 },i => Assert.Equal(1,engine.Project.Layers[i].ActiveSlot)); Assert.Same(keep,emptyColumnLayer.ActiveClip);
        engine.AddClipBank(); engine.Bind(new("Pad",MidiMessageKind.Note,0,5,127),new(ControlAction.LaunchColumn,Slot:1));
        engine.SetSlotBank(1); engine.ApplyMappedMidi(new("Pad",MidiMessageKind.Note,0,5,127));
        Assert.Equal(first.Clips[1]!.Id,engine.QueuedFor(first.Id)!.ClipId);
        engine.Execute(new(ControlAction.CancelQueued)); Assert.Empty(engine.QueuedLaunches);
    }
    [Fact]
    public void MidiTapAndColumnUseCcEdgesAndQueuedApcPadRetainsItsConfiguredColor()
    {
        var (engine,time) = Demo(); var layer = engine.Project.Layers[0];
        var control = new MidiMessage("Knob",MidiMessageKind.ControlChange,0,1,100); engine.Bind(control,new(ControlAction.TapTempo));
        engine.ApplyMappedMidi(control); time.Advance(.5); engine.ApplyMappedMidi(control); Assert.Equal(1,engine.Transport.TapCount);
        engine.ApplyMappedMidi(control with { Value = 0 }); engine.ApplyMappedMidi(control); Assert.Equal(2,engine.Transport.TapCount);
        engine.SetLaunchQuantization(LaunchQuantization.Beat);
        var pad = ControllerProfile.ApcMini.Resolve(new("APC mini mk2",MidiMessageKind.Note,0,ApcMiniProfile.NoteFor(0,1),127),engine.Project)!;
        var color = layer.Clips[1]!.PadColor; engine.Execute(pad);
        var led = ControllerProfile.ApcMini.Leds(engine.Project,engine.QueuedLaunches).Single(l => l.Note == ApcMiniProfile.NoteFor(0,1));
        Assert.Equal(9,led.Color); Assert.Equal(6,led.Channel); Assert.Equal(color,layer.Clips[1]!.PadColor);
        engine.CancelQueuedLaunches(); Assert.Equal(color,ControllerProfile.ApcMini.Leds(engine.Project,engine.QueuedLaunches).Single(l => l.Note == led.Note).Color);
        engine.Execute(new(ControlAction.Tempo),.5); Assert.Equal(165,engine.Project.TempoBpm);
    }
    [Fact]
    public async Task SchemaFivePersistsTempoGridAndMappingsButNeverQueuedLaunchesOrPhase()
    {
        using var folder = new TestMediaFolder(); var (engine,time) = Demo(); var path = Path.Combine(folder.Root,"tempo.mix.json");
        engine.SetTempo(137.5); engine.SetLaunchQuantization(LaunchQuantization.Bar); time.Advance(.75);
        engine.Execute(new(ControlAction.LaunchClip,engine.Project.Layers[0].Id,1));
        engine.Bind(new("Pad",MidiMessageKind.Note,0,10,127),new(ControlAction.LaunchColumn,Slot:2));
        await ProjectStorage.SaveAsync(path,engine.Project); var json = await File.ReadAllTextAsync(path);
        Assert.DoesNotContain("QueuedLaunch",json); Assert.DoesNotContain("Position",json);
        var loaded = await ProjectStorage.LoadAsync(path,engine.Limits); Assert.Equal(MixerProject.CurrentVersion,loaded.Version); Assert.Equal(137.5,loaded.TempoBpm); Assert.Equal(LaunchQuantization.Bar,loaded.LaunchQuantization);
        engine.Load(loaded); Assert.Empty(engine.QueuedLaunches); Assert.Equal(0,engine.Transport.Position,8); Assert.Equal(137.5,engine.Transport.Bpm);
        var legacy = JsonSerializer.Serialize(new { Version = 4, engine.Project.Name,engine.Project.Layers,engine.Project.Resources, MidiBindings = Array.Empty<MidiBinding>() },new JsonSerializerOptions { IgnoreReadOnlyProperties = true });
        await File.WriteAllTextAsync(path,legacy); var migrated = await ProjectStorage.LoadAsync(path,engine.Limits);
        Assert.Equal(MixerProject.CurrentVersion,migrated.Version); Assert.Equal(120,migrated.TempoBpm); Assert.Equal(LaunchQuantization.Immediate,migrated.LaunchQuantization);
        Assert.Equal(engine.Project.Resources.Select(r => r.Id),migrated.Resources.Select(r => r.Id));
    }
    [Fact]
    public void InvalidTempoGridAndColumnMappingsRejectLoadWithoutReplacingPlayback()
    {
        var (engine,_) = Demo(); var original = engine.Project;
        foreach (var bpm in new[] { 0d,301,double.NaN })
        { var bad = new MixerEngine(); bad.Project.TempoBpm = bpm; Assert.Throws<InvalidDataException>(() => engine.Load(bad.Project)); Assert.Same(original,engine.Project); }
        var invalid = new MixerEngine(); invalid.Project.LaunchQuantization = (LaunchQuantization)999;
        Assert.Throws<InvalidDataException>(() => engine.Load(invalid.Project));
        invalid.Project.LaunchQuantization = LaunchQuantization.Immediate;
        Assert.False(invalid.Bind(new("Pad",MidiMessageKind.Note,0,2,127),new(ControlAction.LaunchColumn,Slot:64)));
        invalid.Project.MidiBindings.Add(new("Pad",MidiMessageKind.Note,0,2,new(ControlAction.LaunchColumn,Slot:64)));
        Assert.Throws<InvalidDataException>(() => engine.Load(invalid.Project)); Assert.Same(original,engine.Project);
    }
    [Fact]
    public async Task QueuedMediaKeepsCurrentDecoderUntilBoundaryAndCancellingDoesNotRestartIt()
    {
        var time = new ManualTime(); var engine = new MixerEngine(timeProvider:time); var layer = engine.Project.Layers[0];
        var demos = DemoLibrary.Load(DemoLibrary.FindDirectory()!).Where(c => c.Kind == SourceKind.Video).Take(2).ToArray();
        engine.InsertClips(layer.Id,0,demos); engine.Execute(new(ControlAction.LaunchClip,layer.Id));
        using var media = new MediaPool(); media.Synchronize(engine.Project); var frame = media.FrameFor(layer.Id)!;
        engine.Execute(new(ControlAction.PauseLayer,layer.Id)); media.Synchronize(engine.Project);
        engine.SetLaunchQuantization(LaunchQuantization.Beat); engine.Execute(new(ControlAction.LaunchClip,layer.Id,1)); media.Synchronize(engine.Project);
        Assert.Same(frame,media.FrameFor(layer.Id)); Assert.True(layer.Paused);
        engine.CancelQueuedLaunches(); media.Synchronize(engine.Project); Assert.Same(frame,media.FrameFor(layer.Id));
        engine.Execute(new(ControlAction.LaunchClip,layer.Id,1)); time.Advance(.5); engine.AdvanceTransport(); media.Synchronize(engine.Project);
        Assert.NotSame(frame,media.FrameFor(layer.Id)); Assert.False(layer.Paused);
        for (var i = 0; i < 150 && media.FrameFor(layer.Id)!.Version == 0 && media.ErrorFor(layer.Id) is null; i++) await Task.Delay(30);
        Assert.Null(media.ErrorFor(layer.Id)); Assert.True(media.FrameFor(layer.Id)!.Version > 0);
    }
    private sealed class ManualTime : TimeProvider
    {
        private long _ticks;
        public override long TimestampFrequency => 1_000_000;
        public override long GetTimestamp() => _ticks;
        public void Advance(double seconds) => _ticks += (long)Math.Round(seconds*TimestampFrequency);
    }
}
