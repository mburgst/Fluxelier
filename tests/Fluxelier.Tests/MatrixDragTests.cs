using Fluxelier.Core;
using Xunit;

namespace Fluxelier.Tests;

public sealed class MatrixDragTests
{
    [Fact]
    public void SameRowCopiesInsertBeforeTheOriginalsWithoutChangingRunningOrMappedIdentity()
    {
        var engine = new MixerEngine();
        var layer = engine.Project.Layers[0];
        engine.SetClip(layer.Id, 0, new() { Name = "First", Kind = SourceKind.Generator, Source = "Grid" });
        engine.SetClip(layer.Id, 1, new() { Name = "Second", Kind = SourceKind.Generator, Source = "Prism" });
        var first = layer.Clips[0]!;
        var second = layer.Clips[1]!;
        var effect = engine.AddEffect(new(EffectScope.Clip, layer.Id, first.Id), EffectKind.Invert)!;
        engine.SetEffectMixBlend(effect.Id, BlendMode.Screen);
        engine.Bind(new("Pads", MidiMessageKind.Note, 0, 3, 127), new(ControlAction.LaunchClip, layer.Id, 0));
        engine.Execute(new(ControlAction.LaunchClip, layer.Id, 0));
        engine.Execute(new(ControlAction.PauseLayer, layer.Id));
        engine.ClearHistory();
        var revision = layer.PlaybackRevision;
        var count = engine.Project.Resources.Count;

        var copies = engine.CopyClips(layer.Id, [second.Id, first.Id]);
        Assert.True(engine.InsertClips(layer.Id, 0, copies, preview: true).Success);
        Assert.Equal(0, engine.UndoCount);
        Assert.Equal(0, layer.ActiveSlot);
        Assert.True(engine.InsertClips(layer.Id, 0, copies).Success);
        Assert.Equal(1, engine.UndoCount);
        Assert.Equal(count, engine.Project.Resources.Count);
        Assert.Equal(first.ResourceId, copies[0].ResourceId);
        Assert.Equal(second.ResourceId, copies[1].ResourceId);
        Assert.NotEqual(first.Id, copies[0].Id);
        Assert.NotEqual(second.Id, copies[1].Id);
        var duplicate = Assert.Single(copies[0].Effects);
        Assert.NotEqual(effect.Id, duplicate.Id);
        Assert.Equal(BlendMode.Screen, duplicate.MixBlend);
        Assert.Same(first, layer.Clips[2]);
        Assert.Same(second, layer.Clips[3]);
        Assert.Same(first, layer.ActiveClip);
        Assert.Equal(2, layer.ActiveSlot);
        Assert.Equal(2, Assert.Single(engine.Project.MidiBindings).Target.Slot);
        Assert.True(layer.Paused);
        Assert.Equal(revision, layer.PlaybackRevision);

        engine.Execute(new(ControlAction.LayerOpacity, layer.Id), .25);
        Assert.True(engine.Undo());
        Assert.Same(first, layer.ActiveClip);
        Assert.Equal(0, layer.ActiveSlot);
        Assert.Equal(0, Assert.Single(engine.Project.MidiBindings).Target.Slot);
        Assert.Equal(.25, layer.Opacity);
        Assert.Equal(revision, layer.PlaybackRevision);
        engine.StopAll();
        Assert.True(engine.Redo());
        Assert.Same(copies[0], layer.Clips[0]);
        Assert.Null(layer.ActiveClip);
    }

    [Fact]
    public void CopyPlanCannotReuseTheSpaceOfItsSourceOrPartiallyInsertAStaleSelection()
    {
        var engine = new MixerEngine();
        while (engine.AddClipBank(selectNewBank: false)) { }
        var layer = engine.Project.Layers[0];
        var end = engine.SlotCount - 1;
        engine.SetClip(layer.Id, end, new() { Kind = SourceKind.Generator, Source = "Grid" });
        var original = layer.Clips[end]!;
        engine.ClearHistory();
        var copies = engine.CopyClips(layer.Id, [original.Id]);
        Assert.Empty(engine.CopyClips(layer.Id, [original.Id, Guid.NewGuid()]));
        Assert.True(engine.MoveClips(layer.Id, [original.Id], layer.Id, end, preview: true).Success);
        Assert.False(engine.InsertClips(layer.Id, end, copies, preview: true).Success);
        Assert.False(engine.InsertClips(layer.Id, end, copies).Success);
        Assert.Same(original, layer.Clips[end]);
        Assert.Null(layer.Clips[end - 1]);
        Assert.Equal(0, engine.UndoCount);
        Assert.True(engine.InsertClips(layer.Id, end - 1, copies).Success);
        Assert.Same(copies[0], layer.Clips[end - 1]);
        Assert.Same(original, layer.Clips[end]);
        Assert.Null(layer.ActiveClip);
        Assert.True(engine.Undo());
        Assert.Null(layer.Clips[end - 1]);
        Assert.Same(original, layer.Clips[end]);
    }
}
