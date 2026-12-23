using VideoMixer.Core;
using Xunit;

namespace VideoMixer.Tests;

public class EditingTests
{
    private static MixerEngine Demo() { var engine = new MixerEngine(); engine.SeedDemo(); return engine; }

    [Fact]
    public void ArrangementUndoPreservesPlaybackAndSubsequentLiveControls()
    {
        var e = Demo(); var l = e.Project.Layers[0]; var clip = l.ActiveClip!;
        e.Bind(new("Pad", MidiMessageKind.Note, 0, 3, 127), new(ControlAction.LaunchClip, l.Id, 0));
        e.ClearHistory(); e.Execute(new(ControlAction.PauseLayer, l.Id)); var time = l.TimeSeconds; var revision = l.PlaybackRevision;
        Assert.True(e.MoveClips(l.Id, [clip.Id], l.Id, 9).Success);
        e.Execute(new(ControlAction.LayerOpacity, l.Id), .3); e.Execute(new(ControlAction.Blackout)); e.SetSlotBank(1);
        Assert.True(e.Undo());
        Assert.Same(l, e.Project.Layers[0]); Assert.Same(clip, l.ActiveClip); Assert.Equal(0, l.ActiveSlot);
        Assert.Equal(time, l.TimeSeconds); Assert.Equal(revision, l.PlaybackRevision); Assert.True(l.Paused);
        Assert.Equal(.3, l.Opacity); Assert.True(e.Project.Blackout); Assert.Equal(0, e.Project.SlotBank);
        Assert.Equal(0, Assert.Single(e.Project.MidiBindings).Target.Slot);
        Assert.True(e.Redo()); Assert.Same(clip, l.ActiveClip); Assert.Equal(9, l.ActiveSlot);
        Assert.Equal(9, Assert.Single(e.Project.MidiBindings).Target.Slot);
    }

    [Fact]
    public void UndoNeverRestartsStoppedRemovedOrCrossLayerPlayback()
    {
        var e = Demo(); var l = e.Project.Layers[0]; var other = e.Project.Layers[1]; var clip = l.ActiveClip!;
        e.MoveClips(l.Id, [clip.Id], l.Id, 3); e.StopAll(); e.Undo(); Assert.Null(l.ActiveClip);
        e.Execute(new(ControlAction.LaunchClip, l.Id));
        e.MoveClips(l.Id, [clip.Id], other.Id, 0); e.Undo(); Assert.Null(l.ActiveClip); Assert.Null(other.ActiveClip);
        e.Execute(new(ControlAction.LaunchClip, l.Id)); e.DeleteClips(l.Id, [clip.Id]); e.Undo();
        Assert.Same(clip, l.Clips[0]); Assert.Null(l.ActiveClip);
        e.Redo(); Assert.Null(l.Clips[0]);
    }

    [Fact]
    public void GroupDeleteRestoresEffectsMappingsAndRejectsStaleGroupsAtomically()
    {
        var e = Demo(); var l = e.Project.Layers[0]; var clips = l.Clips.Take(2).OfType<ClipDefinition>().ToArray();
        var fx = e.AddEffect(new(EffectScope.Clip, l.Id, clips[0].Id), EffectKind.Invert)!;
        e.Bind(new("Knob", MidiMessageKind.ControlChange, 0, 1, 1), new(ControlAction.EffectMix, l.Id, EffectId: fx.Id));
        e.ClearHistory();
        Assert.False(e.DeleteClips(l.Id, [clips[0].Id, Guid.NewGuid()])); Assert.Equal(0, e.UndoCount);
        Assert.True(e.DeleteClips(l.Id, clips.Select(c => c.Id))); Assert.Empty(e.Project.MidiBindings);
        Assert.True(e.Undo()); Assert.Same(clips[0], l.Clips[0]); Assert.Same(fx, clips[0].Effects[0]); Assert.Single(e.Project.MidiBindings);
        e.Redo(); Assert.Null(l.Clips[0]); Assert.Null(l.Clips[1]); Assert.Empty(e.Project.MidiBindings);
    }

    [Fact]
    public void ClipClipboardFreezesParametersPreservesOrderAndCreatesIndependentCopies()
    {
        var e = Demo(); var l = e.Project.Layers[0]; var a = l.Clips[0]!; var b = l.Clips[2]!;
        var fx = e.AddEffect(new(EffectScope.Clip, l.Id, a.Id), EffectKind.Blur)!;
        a.OriginUrl = "https://example.org/original"; a.Attribution = "Author";
        var copied = e.CopyClips(l.Id, [b.Id, a.Id]); fx.Amount = .9;
        Assert.Equal(new[] { a.Name, b.Name }, copied.Select(c => c.Name)); Assert.Equal(.3, copied[0].Effects[0].Amount);
        var target = e.Project.Layers[3];
        Assert.True(e.InsertClips(target.Id, 0, copied.Select(MixerEngine.CopyClip).ToArray()).Success);
        Assert.True(e.InsertClips(target.Id, 0, copied.Select(MixerEngine.CopyClip).ToArray()).Success);
        Assert.Equal(4, target.Clips.OfType<ClipDefinition>().Select(c => c.Id).Distinct().Count());
        Assert.Equal(2, target.Clips.OfType<ClipDefinition>().SelectMany(c => c.Effects).Select(f => f.Id).Distinct().Count());
        Assert.Equal(a.Attribution, target.Clips[0]!.Attribution); Assert.Equal(a.OriginUrl, target.Clips[0]!.OriginUrl);
        Assert.Equal(a.Source, target.Clips[0]!.Source); Assert.Null(target.ActiveClip);
        Assert.Empty(e.CopyClips(l.Id, [Guid.NewGuid()]));
    }

    [Fact]
    public void EffectReplacementUndoRestoresExactIdsMappingsAndBypass()
    {
        var e = Demo(); var addr = new EffectAddress(EffectScope.Master);
        var original = e.AddEffect(addr, EffectKind.Invert)!;
        e.SetChainEnabled(addr, false); e.Bind(new("Knob", MidiMessageKind.ControlChange, 0, 4, 1), new(ControlAction.EffectMix, EffectId: original.Id));
        e.ClearHistory();
        Assert.True(e.ApplyEffectPreset(addr, EffectPresetCatalog.All[0])); Assert.True(e.ChainEnabled(addr)); Assert.Empty(e.Project.MidiBindings);
        var ids = e.EffectsAt(addr)!.Select(f => f.Id).ToArray();
        Assert.Equal(1, e.UndoCount); e.Undo(); Assert.Same(original, Assert.Single(e.EffectsAt(addr)!));
        Assert.False(e.ChainEnabled(addr)); Assert.Equal(original.Id, Assert.Single(e.Project.MidiBindings).Target.EffectId);
        e.Redo(); Assert.Equal(ids, e.EffectsAt(addr)!.Select(f => f.Id)); Assert.True(e.ChainEnabled(addr));
    }

    [Fact]
    public void PresetAppendPreservesIdsAndBypassAndCapacityFailureDoesNothing()
    {
        var e = Demo(); var addr = new EffectAddress(EffectScope.Layer, e.Project.Layers[0].Id);
        var first = e.AddEffect(addr, EffectKind.Invert)!; e.SetChainEnabled(addr, false); e.ClearHistory();
        Assert.True(e.ApplyEffectPreset(addr, EffectPresetCatalog.All[1], append: true));
        Assert.Same(first, e.EffectsAt(addr)![0]); Assert.False(e.ChainEnabled(addr)); e.Undo(); Assert.Single(e.EffectsAt(addr)!);
        for (var i = 1; i < 16; i++) e.AddEffect(addr, EffectKind.Blur);
        e.ClearHistory(); var before = e.EffectsAt(addr)!.ToArray();
        Assert.False(e.ApplyEffectPreset(addr, EffectPresetCatalog.All[0], append: true));
        Assert.Equal(before, e.EffectsAt(addr)!); Assert.Equal(0, e.UndoCount);
        Assert.Throws<InvalidDataException>(() => e.ApplyEffectPreset(addr, new("Invalid", [new(EffectKind.Blur,double.NaN)])));
        Assert.Equal(before, e.EffectsAt(addr)!);
    }

    [Fact]
    public void EffectSliderUpdatesCoalesceButGesturesAndMidiStaySeparate()
    {
        var e = Demo(); var fx = e.AddEffect(new(EffectScope.Master), EffectKind.Blur)!;
        var target = new ControlTarget(ControlAction.EffectParameter, EffectId: fx.Id); e.ClearHistory();
        e.EditEffect(target,.4); e.EditEffect(target,.5); e.EditEffect(target,.6);
        Assert.Equal(1, e.UndoCount); e.EndEditGroup(); e.EditEffect(target,.8); Assert.Equal(2, e.UndoCount);
        e.Undo(); Assert.Equal(.6, fx.Amount); e.Undo(); Assert.Equal(.3,fx.Amount);
        e.Redo(); Assert.Equal(.6,fx.Amount);
        var count = e.UndoCount; e.Execute(target,.95); Assert.Equal(count,e.UndoCount);
        e.Undo(); Assert.Equal(.3,fx.Amount);
    }

    [Fact]
    public void HistoryIsBoundedNoopsKeepRedoAndLoadResetsIt()
    {
        var e = Demo(); var addr = new EffectAddress(EffectScope.Master);
        for (var i = 0; i < 110; i++) { var fx = e.AddEffect(addr, EffectKind.Invert)!; e.RemoveEffect(addr,fx.Id); }
        Assert.Equal(MixerEngine.HistoryLimit,e.UndoCount); e.Undo(); Assert.NotNull(e.RedoLabel);
        e.MoveEffect(addr,e.EffectsAt(addr)![0].Id,-1); Assert.NotNull(e.RedoLabel);
        e.AddEffect(addr,EffectKind.Blur); Assert.Null(e.RedoLabel);
        e.Load(Demo().Project); Assert.Equal(0,e.UndoCount); Assert.False(e.Undo()); Assert.False(e.Redo());
    }

    [Fact]
    public void LayerRemovalRenameAndColorAreUndoable()
    {
        var e = Demo(); var l = e.Project.Layers[0]; var clip = l.Clips[0]!; var color = clip.PadColor;
        Assert.False(e.RenameClip(l.Id,clip.Id,"  ")); Assert.False(e.RenameLayer(l.Id,"line\nbreak"));
        e.RenameClip(l.Id,clip.Id,"My clip"); e.RenameLayer(l.Id,"Front"); e.SetClipColor(l.Id,0,3);
        e.Undo(); Assert.Equal(color,clip.PadColor); e.Undo(); Assert.Equal("Layer 1",l.Name); e.Undo(); Assert.Equal("Aurora",clip.Name);
        e.RemoveLayer(l.Id); Assert.DoesNotContain(l,e.Project.Layers); e.Undo(); Assert.Same(l,e.Project.Layers[0]); Assert.Null(l.ActiveClip);
    }

    [Fact]
    public async Task PresetFilesRoundtripWithoutProjectIdsOrMutableLiveReferences()
    {
        var e = Demo(); var addr = new EffectAddress(EffectScope.Master); var fx = e.AddEffect(addr,EffectKind.Twirl)!;
        fx.Mix = .4; fx.Enabled = false;
        var preset = EffectPreset.Capture("My preset", e.EffectsAt(addr)!,false); fx.Amount = .9;
        var path = Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".vfx.json");
        try
        {
            await EffectPresetStorage.SaveAsync(path,preset); var json = await File.ReadAllTextAsync(path);
            Assert.DoesNotContain(fx.Id.ToString(),json);
            var loaded = await EffectPresetStorage.LoadAsync(path);
            Assert.Equal(.65,loaded.Effects[0].Amount); Assert.Equal(.4,loaded.Effects[0].Mix); Assert.False(loaded.Effects[0].Enabled); Assert.False(loaded.ChainEnabled);
            foreach (var invalid in new[] { "{}", "{\"Name\":\"x\",\"Version\":99,\"Effects\":[]}", "{\"Name\":\"x\",\"Effects\":[{\"Kind\":\"Unknown\"}]}", new string(' ',256*1024+1) })
            {
                await File.WriteAllTextAsync(path,invalid); await Assert.ThrowsAnyAsync<Exception>(() => EffectPresetStorage.LoadAsync(path));
            }
        }
        finally { File.Delete(path); }
    }
}
