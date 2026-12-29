using Fluxelier.Core;
using Fluxelier.Midi;
using Xunit;

namespace Fluxelier.Tests;

public sealed class ClipTriggerTests
{
    private sealed class Clock : TimeProvider
    {
        public double Seconds { get; set; }
        public override long TimestampFrequency => 1_000_000;
        public override long GetTimestamp() => (long)Math.Round(Seconds * TimestampFrequency);
    }

    private static (MixerEngine Engine, Clock Time, LayerState Layer, ClipDefinition[] Clips) Fixture(params ClipTrigger[] triggers)
    {
        var time = new Clock();
        var engine = new MixerEngine(timeProvider: time);
        var layer = engine.Project.Layers[0];
        var clips = triggers.Select((trigger, slot) => new ClipDefinition
            { Kind = SourceKind.Generator, Name = $"Clip {slot}", Source = GeneratorCatalog.StarterNames[0], Trigger = trigger }).ToArray();
        for (var slot = 0; slot < clips.Length; slot++) engine.SetClip(layer.Id, slot, clips[slot]);
        engine.ClearHistory();
        return (engine, time, layer, clips);
    }
    private static ControlTarget Launch(LayerState layer, int slot) => new(ControlAction.LaunchClip, layer.Id, slot);

    [Fact]
    public void HeldClipsPlayOnlyWhilePressedAndIgnoreTheGrid()
    {
        var (engine, _, layer, clips) = Fixture(ClipTrigger.Normal, ClipTrigger.Hold);
        engine.SetLaunchQuantization(LaunchQuantization.Bar);
        engine.Execute(Launch(layer, 1));
        Assert.Same(clips[1], layer.ActiveClip);
        Assert.Empty(engine.QueuedLaunches);
        engine.Execute(Launch(layer, 1), 0);
        Assert.Null(layer.ActiveClip);

        // The release of a key does not stop another clip, and ordinary clips ignore it.
        engine.Execute(Launch(layer, 1));
        engine.SetLaunchQuantization(LaunchQuantization.Immediate);
        engine.Execute(Launch(layer, 0));
        engine.Execute(Launch(layer, 1), 0);
        engine.Execute(Launch(layer, 0), 0);
        Assert.Same(clips[0], layer.ActiveClip);
    }

    [Fact]
    public void TogglesStopTheirOwnClipOrCancelTheirQueuedStart()
    {
        var (engine, time, layer, clips) = Fixture(ClipTrigger.Normal, ClipTrigger.Toggle);
        engine.Execute(Launch(layer, 1));
        engine.Execute(Launch(layer, 1), 0);
        Assert.Same(clips[1], layer.ActiveClip);
        engine.Execute(Launch(layer, 1));
        Assert.Null(layer.ActiveClip);

        engine.Execute(Launch(layer, 0));
        engine.SetLaunchQuantization(LaunchQuantization.Bar);
        engine.Execute(Launch(layer, 1));
        Assert.Equal(clips[1].Id, engine.QueuedFor(layer.Id)?.ClipId);
        engine.Execute(Launch(layer, 1));
        Assert.Null(engine.QueuedFor(layer.Id));
        time.Seconds = 4;
        engine.AdvanceTransport();
        Assert.Same(clips[0], layer.ActiveClip);
        // A normal clip restarts with every launch.
        var revision = layer.PlaybackRevision;
        engine.SetLaunchQuantization(LaunchQuantization.Immediate);
        engine.Execute(Launch(layer, 0));
        Assert.Equal(revision + 1, layer.PlaybackRevision);
    }

    [Theory]
    [InlineData(MidiMessageKind.Note)]
    [InlineData(MidiMessageKind.ControlChange)]
    public void ControllersReleaseTheClipTheyHaveStartedEvenAfterARemap(MidiMessageKind kind)
    {
        var (engine, _, layer, clips) = Fixture(ClipTrigger.Normal, ClipTrigger.Hold);
        var pad = new MidiMessage("Pad", kind, 0, 10, 0);
        Assert.True(engine.Bind(pad with { Value = kind == MidiMessageKind.Note ? 100 : 0 }, Launch(layer, 1)));
        engine.ApplyMidi(pad with { Value = 100 });
        Assert.Same(clips[1], layer.ActiveClip);
        engine.ApplyMidi(pad);
        Assert.Null(layer.ActiveClip);

        engine.ApplyMidi(pad with { Value = 100 });
        Assert.Same(clips[1], layer.ActiveClip);
        // Another mapping, a new connection or a different bank must not leave the clip running.
        engine.Bind(pad with { Number = 11, Value = 1 }, Launch(layer, 0));
        Assert.Null(layer.ActiveClip);
    }

    [Fact]
    public void ApcPadsReleaseHeldClipsAfterABankChange()
    {
        var (engine, _, layer, clips) = Fixture(ClipTrigger.Hold);
        engine.AddClipBank();
        engine.SetSlotBank(0);
        var pad = new MidiMessage("APC mini mk2", MidiMessageKind.Note, 0, ApcMiniProfile.NoteFor(0, 0), 127);
        engine.ApplyMidi(pad, ControllerProfile.ApcMini.Resolve(pad, engine.Project));
        Assert.Same(clips[0], layer.ActiveClip);
        engine.SetSlotBank(1);
        engine.ApplyMappedMidi(pad with { Value = 0 });
        Assert.Null(layer.ActiveClip);
    }

    [Fact]
    public void ColumnsCuesAndTheAutopilotStartHeldClipsNormally()
    {
        var (engine, _, layer, clips) = Fixture(ClipTrigger.Hold, ClipTrigger.Toggle);
        engine.LaunchColumn(1);
        engine.LaunchColumn(1);
        Assert.Same(clips[1], layer.ActiveClip);
        engine.LaunchColumn(0);
        Assert.Same(clips[0], layer.ActiveClip);
    }

    [Fact]
    public void AReleasedClipLeavesTheLayerToTheAutopilot()
    {
        var (engine, time, layer, clips) = Fixture(ClipTrigger.Normal, ClipTrigger.Hold, ClipTrigger.Normal);
        engine.SetClipAutopilot(layer.Id, [clips[1].Id], included: false);
        void Tick() => engine.AdvanceAutopilot(_ => new(true), _ => false, _ => null);
        engine.SetAutopilotRunning(true);
        Tick();
        Assert.NotNull(layer.ActiveClip);
        time.Seconds = 1;
        engine.Execute(Launch(layer, 1));
        Tick();
        time.Seconds = 1.2;
        engine.Execute(Launch(layer, 1), 0);
        Assert.Null(layer.ActiveClip);
        Tick();
        Tick();
        Assert.True(layer.ActiveClip is { SkipAutopilot: false });
    }

    [Fact]
    public void StartModesAreUndoableAndStored()
    {
        var (engine, _, layer, clips) = Fixture(ClipTrigger.Normal, ClipTrigger.Hold);
        Assert.True(engine.SetClipTrigger(layer.Id, [clips[0].Id, clips[1].Id], ClipTrigger.Toggle));
        Assert.False(engine.SetClipTrigger(layer.Id, [clips[0].Id], ClipTrigger.Toggle));
        var copy = ProjectStorage.CreateSnapshot(engine.Project);
        Assert.Equal(ClipTrigger.Toggle, copy.Layers[0].Clips[1]!.Trigger);
        Assert.True(engine.Undo());
        Assert.Equal((ClipTrigger.Normal, ClipTrigger.Hold), (clips[0].Trigger, clips[1].Trigger));
        engine.SetPerformanceLocked(true);
        Assert.False(engine.SetClipTrigger(layer.Id, [clips[0].Id], ClipTrigger.Hold));

        copy.Version = 45;
        ProjectStorage.Validate(copy, new());
        Assert.Equal(ClipTrigger.Normal, copy.Layers[0].Clips[1]!.Trigger);
        copy.Layers[0].Clips[0]!.Trigger = (ClipTrigger)7;
        Assert.Throws<InvalidDataException>(() => ProjectStorage.Validate(copy, new()));
    }

    [Fact]
    public void SoloLeavesOnlyTheChosenLayersInTheMix()
    {
        var engine = new MixerEngine();
        var layers = engine.Project.Layers;
        bool[] Hidden() => layers.Take(3).Select(engine.Project.Hides).ToArray();
        engine.Execute(new(ControlAction.MuteLayer, layers[1].Id));
        Assert.Equal([false, true, false], Hidden());
        engine.Execute(new(ControlAction.SoloLayer, layers[0].Id));
        engine.Execute(new(ControlAction.SoloLayer, layers[1].Id));
        // Mute wins over solo.
        Assert.Equal([false, true, true], Hidden());
        engine.ToggleMute(layers[1].Id);
        Assert.Equal([false, false, true], Hidden());
        engine.ToggleSolo(layers[0].Id);
        engine.ToggleSolo(layers[1].Id);
        Assert.Equal([false, false, false], Hidden());

        engine.ToggleSolo(layers[0].Id);
        Assert.True(ProjectStorage.CreateSnapshot(engine.Project).Layers[0].Solo);
        // Feeds are independent of each other.
        engine.SetProjectMode(SetMode.Presentation);
        Assert.Equal([false, false, false], Hidden());
        Assert.True(engine.Bind(new("Pad", MidiMessageKind.Note, 0, 1, 1), new(ControlAction.SoloLayer, layers[2].Id)));
        Assert.False(engine.Bind(new("Pad", MidiMessageKind.Note, 0, 2, 1), new(ControlAction.SoloLayer)));
    }

    [Theory]
    [InlineData(LaunchQuantization.TwoBeats, 2)]
    [InlineData(LaunchQuantization.TwoBars, 8)]
    [InlineData(LaunchQuantization.FourBars, 16)]
    public void LongerGridStepsCountFromSyncOne(LaunchQuantization step, int beats)
    {
        var (engine, time, layer, _) = Fixture(ClipTrigger.Normal, ClipTrigger.Normal);
        engine.SetLaunchQuantization(step);
        time.Seconds = 18.6; // Beat 37.2 at 120 BPM.
        engine.Execute(Launch(layer, 0));
        Assert.Equal(Math.Floor(37.2 / beats) * beats + beats, engine.QueuedFor(layer.Id)!.Beat, 9);
        // From now on this moment is beat 1. A phrase of four bars is not cut short.
        engine.SynchronizeBeat();
        Assert.Equal(36, engine.Transport.Position, 9);
        Assert.Equal(36 + beats, engine.QueuedFor(layer.Id)!.Beat, 9);
        Assert.Equal(LaunchGrid.Choices.Count, Enum.GetValues<LaunchQuantization>().Length);
        Assert.Equal(LaunchGrid.Choices.Select(choice => LaunchGrid.Beats(choice.Value)).Order(), LaunchGrid.Choices.Select(choice => LaunchGrid.Beats(choice.Value)));
    }

    [Fact]
    public void RandomModulationIsRepeatableAndDifferentPerTarget()
    {
        var opacity = new ControlTarget(ControlAction.LayerOpacity, Guid.NewGuid());
        var steps = new ParameterDriver(opacity, .2, .8, ModulationWave.Random, ModulationClock.Beats, 2);
        var values = Enumerable.Range(0, 400).Select(step => PerformanceTargets.Wave(steps, step * 2 + .1, 0)).ToArray();
        Assert.All(values, value => Assert.InRange(value, .2, .8));
        Assert.InRange(values.Average(), .46, .54);
        Assert.InRange(values.Max() - values.Min(), .55, .6);
        Assert.Equal(values[7], PerformanceTargets.Wave(steps, 15.9, 123), 12);
        Assert.NotEqual(values[7], PerformanceTargets.Wave(steps with { Target = opacity with { LayerId = Guid.NewGuid() } }, 15.9, 0));

        // Drift passes through the same values without a jump.
        var drift = steps with { Wave = ModulationWave.Drift };
        Assert.Equal(values[7], PerformanceTargets.Wave(drift, 14, 0), 9);
        var last = PerformanceTargets.Wave(drift, 0, 0);
        for (var beat = 0d; beat < 100; beat += .01)
        {
            var next = PerformanceTargets.Wave(drift, beat, 0);
            Assert.InRange(Math.Abs(next - last), 0, .01);
            last = next;
        }
    }
}
