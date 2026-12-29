using Fluxelier.Core;
using Xunit;

namespace Fluxelier.Tests;

public sealed class LayerAndCrossfaderTests
{
    private sealed class Clock : TimeProvider
    {
        internal double Seconds;
        public override long TimestampFrequency => 1_000_000;
        public override long GetTimestamp() => (long)(Seconds * TimestampFrequency);
    }

    private static ClipDefinition Clip(string name) => new() { Kind = SourceKind.Generator, Name = name, Source = GeneratorCatalog.StarterNames[0] };

    [Fact]
    public void AMovedLayerKeepsWhatBelongsToIt()
    {
        var engine = new MixerEngine();
        var (first, second) = (engine.Project.Layers[0], engine.Project.Layers[1]);
        engine.SetClip(first.Id, 3, Clip("Running"));
        engine.Execute(new(ControlAction.LaunchClip, first.Id, 3));
        engine.Project.MidiBindings.Add(new("Pads", MidiMessageKind.Note, 0, 5, new(ControlAction.LaunchClip, first.Id, 3)));
        engine.ClearHistory();
        Assert.True(engine.MoveLayer(first.Id, 1));
        Assert.Equal([second, first], engine.Project.Layers.Take(2));
        Assert.Equal(("Running", first.Id), (first.ActiveClip!.Name, engine.Project.MidiBindings.Single().Target.LayerId!.Value));
        Assert.True(engine.Undo());
        Assert.Equal([first, second], engine.Project.Layers.Take(2));
        Assert.NotNull(first.ActiveClip);

        Assert.False(engine.MoveLayer(first.Id, 0));
        Assert.False(engine.MoveLayer(first.Id, engine.Project.Layers.Count));
        Assert.False(engine.MoveLayer(Guid.NewGuid(), 1));
        engine.SetPerformanceLocked(true);
        Assert.False(engine.MoveLayer(first.Id, 1));
    }

    [Fact]
    public void AClearedLayerIsBackWithOneUndo()
    {
        var engine = new MixerEngine();
        var layer = engine.Project.Layers[0];
        for (var slot = 0; slot < 3; slot++) engine.SetClip(layer.Id, slot * 2, Clip("Clip " + slot));
        engine.ClearHistory();
        Assert.True(engine.ClearLayer(layer.Id));
        Assert.All(layer.Clips, Assert.Null);
        Assert.False(engine.ClearLayer(layer.Id));
        Assert.Equal(1, engine.UndoCount);
        Assert.True(engine.Undo());
        Assert.Equal([0, 2, 4], layer.Clips.Select((clip, slot) => (clip, slot)).Where(entry => entry.clip is not null).Select(entry => entry.slot));
    }

    [Fact]
    public void OnlyUnnamedRowsOfAPresentationAreCalledFeeds()
    {
        var project = new MixerEngine().Project;
        project.Layers[1].Name = "Foyer";
        Assert.Equal(("Layer 1", "Foyer"), (project.NameOf(project.Layers[0]), project.NameOf(project.Layers[1])));
        project.Mode = SetMode.Presentation;
        Assert.Equal(("Feed 1", "Foyer"), (project.NameOf(project.Layers[0]), project.NameOf(project.Layers[1])));
        project.Layers[0].Name = "Layer cake";
        Assert.Equal("Layer cake", project.NameOf(project.Layers[0]));
    }

    [Fact]
    public void ACrossfadeRunsByItselfTurnsAroundAndYieldsToTheHand()
    {
        var clock = new Clock();
        var engine = new MixerEngine(timeProvider: clock);
        var show = engine.Project.Show;
        void Wait(double seconds) { clock.Seconds += seconds; engine.AdvanceShow(); }
        engine.SetTempo(120);
        Assert.False(engine.FadeCrossfader());
        engine.SetCrossfadeEnabled(true);
        Assert.True(engine.SetCrossfadeSettings(new(Beats: 4)));
        Assert.False(engine.SetCrossfadeSettings(new(TransitionStyle.Random)));
        Assert.False(engine.SetCrossfadeSettings(new(Beats: 1000)));

        engine.Execute(new(ControlAction.CrossfadeAuto));
        Assert.True(engine.IsCrossfading);
        Wait(1);
        Assert.Equal(.5, show.Crossfade, 6);
        // Back takes only the share of the time that the way still has.
        engine.Execute(new(ControlAction.CrossfadeAuto));
        Wait(.5);
        Assert.Equal(.25, show.Crossfade, 6);
        Wait(1);
        Assert.Equal((0d, false), (show.Crossfade, engine.IsCrossfading));

        engine.Execute(new(ControlAction.CrossfadeAuto));
        Wait(.5);
        engine.Execute(new(ControlAction.Crossfade), .8);
        Wait(1);
        Assert.Equal((.8, false), (show.Crossfade, engine.IsCrossfading));
    }

    [Fact]
    public void EveryCurveKeepsBothEnds()
    {
        foreach (var (curve, _) in CrossfadeSettings.Curves)
        {
            var mix = new CrossfadeSettings(Curve: curve);
            Assert.Equal((0d, 1d), (mix.Shape(0), mix.Shape(1)));
            for (var step = 0; step < 20; step++) Assert.True(mix.Shape(step / 20d) <= mix.Shape((step + 1) / 20d));
        }
    }

    [Fact]
    public void SixteenCuePointsCanBeSetClearedAndTrimmed()
    {
        var points = Enumerable.Range(0, ClipCuePoints.Count).Aggregate(new ClipCuePoints(), (all, index) => all.With(index, index + 1));
        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16], Enumerable.Range(0, ClipCuePoints.Count).Select(index => points.At(index)!.Value));
        Assert.Null(points.At(ClipCuePoints.Count));
        Assert.Throws<ArgumentOutOfRangeException>(() => points.With(ClipCuePoints.Count, 1));
        Assert.Equal(new ClipCuePoints(Three: 3, Four: 4, Five: 5), points.Inside(new(3, 6)));
        Assert.Equal(new ClipCuePoints(Eight: 8, Nine: 9, Ten: 10), points.Inside(new(8, 11)));
        Assert.Equal(new ClipCuePoints(Sixteen: 16), points.Inside(new(16, 17)));
        Assert.Null(points.Inside(new(20, 30)));
        Assert.True(new ClipCuePoints(Eight: 2).With(7, null).IsEmpty);
        Assert.True(new ClipCuePoints(Sixteen: 2).With(15, null).IsEmpty);
    }

    [Fact]
    public void AMappedKeyJumpsInTheSelectedClipAndMappingsLeaveTogether()
    {
        var engine = new MixerEngine();
        var asked = new List<int>();
        engine.SelectedClipCuePointRequested = point => { asked.Add(point); return true; };
        ControlTarget point7 = new(ControlAction.SelectedClipCuePoint, Slot: 6), stop = new(ControlAction.StopAll);
        engine.Project.MidiBindings.AddRange([new("Pads", MidiMessageKind.Note, 0, 1, point7), new("Pads", MidiMessageKind.Note, 0, 2, point7), new("Pads", MidiMessageKind.Note, 0, 3, stop)]);
        engine.ApplyMappedMidi(new("Pads", MidiMessageKind.Note, 0, 1, 127));
        Assert.Equal([6], asked);
        var layer = engine.Project.Layers[0];
        engine.SetClip(layer.Id, 0, Clip("Running"));
        engine.Execute(new(ControlAction.LaunchClip, layer.Id, 0));
        engine.ApplyMappedMidi(new("Pads", MidiMessageKind.Note, 0, 3, 127));
        Assert.Null(layer.ActiveClip);

        engine.ClearHistory();
        Assert.Equal(2, engine.RemoveMidiBindings(point7));
        Assert.Equal(stop, engine.Project.MidiBindings.Single().Target);
        Assert.True(engine.Undo());
        Assert.Equal(3, engine.Project.MidiBindings.Count);
    }
}
