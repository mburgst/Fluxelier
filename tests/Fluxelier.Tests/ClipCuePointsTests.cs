using Fluxelier.Core;
using Xunit;

namespace Fluxelier.Tests;

public sealed class ClipCuePointsTests
{
    private static MixerEngine SetWithPoints()
    {
        var engine = new MixerEngine();
        var layer = engine.Project.Layers[0];
        var video = MediaResource.FromClip(new() { Name = "Loop", Kind = SourceKind.Video, Source = "loop.mkv" });
        engine.Project.Resources.Add(video);
        engine.PlaceResources([video.Id], layer.Id, 0);
        var clip = layer.Clips[0]!;
        clip.Playback = new(0, 20);
        clip.CuePoints = new(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16);
        foreach (var slot in new[] { 7, 8, 15 })
            Assert.True(engine.Bind(new("Pads", MidiMessageKind.Note, 0, slot, 127), new(ControlAction.SelectedClipCuePoint, Slot: slot)));
        engine.ClearHistory();
        return engine;
    }

    [Fact]
    public void AllPointsAndTheirBindingsSurviveSerialization()
    {
        var source = SetWithPoints().Project;
        var saved = ProjectStorage.CreateSnapshot(source);
        ProjectStorage.Validate(saved, new());
        var points = saved.Layers[0].Clips[0]!.CuePoints!;
        Assert.Equal(source.Layers[0].Clips[0]!.CuePoints, points);
        Assert.Equal(Enumerable.Range(1, 16).Select(n => (double?)n), Enumerable.Range(0, 16).Select(points.At));
        Assert.Equal([7, 8, 15], saved.MidiBindings.Select(binding => binding.Target.Slot));
    }

    [Fact]
    public void Schema47KeepsOnlyTheOriginalEightPointsAndMappings()
    {
        var project = SetWithPoints().Project;
        project.Version = 47;
        ProjectStorage.Validate(project, new());
        Assert.Equal(new ClipCuePoints(1, 2, 3, 4, 5, 6, 7, 8), project.Layers[0].Clips[0]!.CuePoints);
        Assert.Equal(7, Assert.Single(project.MidiBindings).Target.Slot);
    }

    [Fact]
    public void TheSixteenthPointRespectsOutAndTheUndoBoundary()
    {
        var engine = SetWithPoints();
        var layer = engine.Project.Layers[0];
        var clip = layer.Clips[0]!;
        var original = clip.CuePoints!;
        engine.Execute(new(ControlAction.LaunchClip, layer.Id, 0));
        var revision = layer.PlaybackRevision;
        Assert.False(engine.SetClipCuePoints(layer.Id, clip, original, original.With(15, 20)));
        Assert.False(engine.SetClipCuePoints(layer.Id, clip, original, original.With(8, double.NaN)));
        Assert.Equal(0, engine.UndoCount);
        var edited = original.With(15, 19.5).With(8, null);
        Assert.True(engine.SetClipCuePoints(layer.Id, clip, original, edited));
        Assert.False(engine.SetClipCuePoints(layer.Id, clip, original, new()));
        Assert.Equal(1, engine.UndoCount);
        Assert.True(engine.SetClipPlayback(layer.Id, clip.Id, new(0, 19.5)));
        Assert.Null(clip.CuePoints!.Sixteen);
        Assert.True(engine.Undo());
        Assert.Equal(edited, clip.CuePoints);
        Assert.True(engine.Undo());
        Assert.Equal(original, clip.CuePoints);
        Assert.Same(clip, layer.ActiveClip);
        Assert.Equal(revision, layer.PlaybackRevision);
    }

    [Fact]
    public void KeyboardAndCcJumpToTheSelectedClipUnderEditLock()
    {
        var engine = SetWithPoints();
        var jumps = new List<int>();
        engine.SelectedClipCuePointRequested = index => { jumps.Add(index); return true; };
        var key = KeyboardControl.Message(60, true, false, false, true);
        var cc = new MidiMessage("Faders", MidiMessageKind.ControlChange, 0, 52, 127);
        Assert.True(engine.Bind(key, new(ControlAction.SelectedClipCuePoint, Slot: 8)));
        Assert.True(engine.Bind(cc, new(ControlAction.SelectedClipCuePoint, Slot: 15)));
        Assert.False(engine.Bind(cc, new(ControlAction.SelectedClipCuePoint, Slot: 16)));
        engine.SetPerformanceLocked(true);
        foreach (var message in new[] { key, key with { Value = 0 }, cc, cc, cc with { Value = 0 }, cc })
            Assert.True(engine.ApplyMappedMidi(message));
        engine.Execute(new(ControlAction.SelectedClipCuePoint, Slot: -1));
        engine.Execute(new(ControlAction.SelectedClipCuePoint, Slot: 16));
        Assert.Equal([8, 15, 15], jumps);
    }

    [Fact]
    public void ASeventeenthTargetIsInvalidInTheSet()
    {
        var project = SetWithPoints().Project;
        project.MidiBindings.Add(new("Pads", MidiMessageKind.Note, 0, 20, new(ControlAction.SelectedClipCuePoint, Slot: 16)));
        Assert.Throws<InvalidDataException>(() => ProjectStorage.Validate(project, new()));
    }
}
