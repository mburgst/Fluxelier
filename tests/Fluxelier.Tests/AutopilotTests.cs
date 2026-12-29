using Fluxelier.Core;
using Xunit;

namespace Fluxelier.Tests;

public sealed class AutopilotTests
{
    private sealed class Clock : TimeProvider
    {
        public double Seconds { get; set; }
        public override long TimestampFrequency => 1_000_000;
        public override long GetTimestamp() => (long)Math.Round(Seconds * TimestampFrequency);
    }

    /// <summary>120 BPM, so one beat takes half a second.</summary>
    private sealed class Show
    {
        public Clock Time { get; } = new();
        public MixerEngine Engine { get; }
        public Func<PreparedClipTarget, PlaylistPreparation> Media { get; set; } = _ => new(true);
        public Func<Guid, bool> Ended { get; set; } = _ => false;
        public Func<LayerState, ClipPassTime?> PassTime { get; set; } = _ => null;
        public LayerState Layer => Engine.Project.Layers[0];
        public Show(int seed = 1) => Engine = new(timeProvider: Time) { RandomSource = new(seed) };
        public double Beat => Time.Seconds * 2;

        public void Tick()
        {
            Engine.AdvanceTransport();
            Engine.AutopilotPreparations();
            Engine.AdvanceAutopilot(Media, Ended, PassTime);
            Engine.AdvanceShow();
        }
        public void To(double beat) { Time.Seconds = beat / 2; Tick(); }
        /// <summary>Runs like the control timer and reports each change of the first layer.</summary>
        public List<(double Beat, string Clip)> Run(double beats, double step = 1 / 32d)
        {
            var changes = new List<(double, string)>();
            var revision = Layer.PlaybackRevision;
            for (var end = Beat + beats; Beat < end - 1e-9;)
            {
                To((Math.Floor(Beat / step + 1e-6) + 1) * step);
                if (Layer.PlaybackRevision == revision || Layer.ActiveClip is null) continue;
                revision = Layer.PlaybackRevision;
                changes.Add((Math.Round(Beat, 3), Layer.ActiveClip.Name));
            }
            return changes;
        }
        public ClipDefinition[] Fill(LayerState layer, params int[] slots)
        {
            foreach (var slot in slots) Engine.SetClip(layer.Id, slot, Clip($"{layer.Name} {slot}"));
            return slots.Select(slot => layer.Clips[slot]!).ToArray();
        }
    }
    private static ClipDefinition Clip(string name, SourceKind kind = SourceKind.Generator) => new()
    { Kind = kind, Name = name, Source = kind == SourceKind.Generator ? GeneratorCatalog.StarterNames[0] : Path.GetFullPath(name + ".mp4") };
    private static void Launch(Show show, int slot, int layer = 0) =>
        show.Engine.Execute(new(ControlAction.LaunchClip, show.Engine.Project.Layers[layer].Id, slot));

    [Fact]
    public void LayersChangeTogetherOnTheBarWithoutCatchingUp()
    {
        var show = new Show();
        var layers = show.Engine.Project.Layers;
        show.Fill(layers[0], 0, 1, 2, 3);
        show.Fill(layers[5], 0, 4, 7);
        show.To(3.3);
        Assert.True(show.Engine.SetAutopilotRunning(true));
        show.Tick();
        // Empty layers start at once.
        Assert.NotNull(layers[0].ActiveClip);
        Assert.NotNull(layers[5].ActiveClip);
        Assert.Null(layers[1].ActiveClip);

        var (first, sixth) = (layers[0].PlaybackRevision, layers[5].PlaybackRevision);
        show.To(15.99);
        Assert.Equal((first, sixth), (layers[0].PlaybackRevision, layers[5].PlaybackRevision));
        show.To(16);
        Assert.Equal((first + 1, sixth + 1), (layers[0].PlaybackRevision, layers[5].PlaybackRevision));
        // A control tick that is several rounds late makes one change.
        show.To(100);
        show.To(100.01);
        Assert.Equal(first + 2, layers[0].PlaybackRevision);
        // The round after a late change is on the bar again.
        Assert.Equal([112], show.Run(20).Select(change => change.Beat));
    }

    [Fact]
    public void ShuffledRoundsPlayEveryClipOnceAndNeverRepeatAcrossRounds()
    {
        var show = new Show(7);
        show.Fill(show.Layer, 0, 2, 3, 5, 7);
        show.Engine.SetAutopilot(new(new(AutopilotOrder.Shuffle, AutopilotClock.Beats, 1)));
        show.Engine.SetAutopilotRunning(true);
        show.Tick();
        var names = show.Run(200).Select(change => change.Clip).Prepend(show.Layer.ActiveClip!.Name).ToArray();
        names = [.. names.Skip(1)];
        Assert.InRange(names.Length, 195, 200);
        Assert.DoesNotContain(names.Zip(names.Skip(1)), pair => pair.First == pair.Second);
        // Each run of five neighbors inside a round is complete: no clip is ever missing for more than two rounds.
        foreach (var name in names.Distinct())
        {
            var places = names.Select((entry, index) => (entry, index)).Where(item => item.entry == name).Select(item => item.index).ToArray();
            Assert.InRange(places.Zip(places.Skip(1), (a, b) => b - a).Max(), 1, 9);
        }
        Assert.Equal(5, names.Distinct().Count());
    }

    [Fact]
    public void RandomNeverStartsTheRunningClipAgain()
    {
        var show = new Show(3);
        show.Fill(show.Layer, 0, 1, 2);
        show.Engine.SetAutopilot(new(new(AutopilotOrder.Random, AutopilotClock.Seconds, 1)));
        show.Engine.SetAutopilotRunning(true);
        show.Tick();
        var names = show.Run(200).Select(change => change.Clip).ToArray();
        Assert.InRange(names.Length, 90, 100);
        Assert.DoesNotContain(names.Zip(names.Skip(1)), pair => pair.First == pair.Second);
        Assert.Equal(3, names.Distinct().Count());
    }

    [Fact]
    public void OrderedRoundsContinueAfterAManualLaunchAndLeaveOutMarkedClips()
    {
        var show = new Show();
        var clips = show.Fill(show.Layer, 1, 2, 4, 6);
        Assert.True(show.Engine.SetClipAutopilot(show.Layer.Id, [clips[2].Id], included: false));
        show.Engine.SetAutopilot(new(new(AutopilotOrder.Forward, AutopilotClock.Beats, 4)));
        show.Engine.SetAutopilotRunning(true);
        show.Tick();
        Assert.Same(clips[0], show.Layer.ActiveClip);
        Assert.Equal([(4, "Layer 1 2"), (8, "Layer 1 6"), (12, "Layer 1 1")], show.Run(12));

        // The clip that was left out can still be launched by hand.
        show.To(13);
        Launch(show, 4);
        Assert.Same(clips[2], show.Layer.ActiveClip);
        Assert.Equal([(16, "Layer 1 6"), (20, "Layer 1 1")], show.Run(7));

        Assert.True(show.Engine.SetAutopilot(new(new(AutopilotOrder.Backward, AutopilotClock.Beats, 4))));
        Assert.Equal([(24, "Layer 1 6"), (28, "Layer 1 2"), (32, "Layer 1 1"), (36, "Layer 1 6")], show.Run(16));
    }

    [Theory]
    [InlineData(17, 32)] // Early in the round: the clip takes the place of the one before.
    [InlineData(23.5, 32)]
    [InlineData(25, 48)] // Shortly before the change it stays for the next round.
    [InlineData(31.9, 48)]
    public void AManualLaunchWinsAndKeepsTheRoundOnTheBar(double launched, double next)
    {
        var show = new Show();
        var clips = show.Fill(show.Layer, 0, 1, 2);
        show.Engine.SetAutopilotRunning(true);
        show.To(launched);
        Launch(show, 2);
        show.Tick();
        Assert.Equal(next, show.Run(32).First(change => change.Clip != clips[2].Name).Beat);
    }

    [Fact]
    public void StoppingALayerByHandKeepsItEmptyUntilTheNextLaunch()
    {
        var show = new Show();
        show.Fill(show.Layer, 0, 1, 2);
        show.Engine.SetAutopilotRunning(true);
        show.Tick();
        show.Engine.Execute(new(ControlAction.StopLayer, show.Layer.Id));
        Assert.Empty(show.Run(64));
        Assert.Null(show.Layer.ActiveClip);
        Assert.Contains("Stopped", show.Engine.ReadAutopilot(show.Layer.Id).Note);
        Launch(show, 1);
        Assert.Equal([80], show.Run(24).Select(change => change.Beat));

        show.Engine.StopAll();
        Assert.False(show.Engine.AutopilotRunning);
        Assert.Empty(show.Run(64));
    }

    [Fact]
    public void CuesPausesAndQueuedLaunchesComeFirst()
    {
        var show = new Show();
        var clips = show.Fill(show.Layer, 0, 1, 2);
        var other = show.Engine.Project.Layers[1];
        show.Fill(other, 0, 1, 2);
        show.Engine.SetAutopilotRunning(true);
        show.Tick();

        var cue = new ShowCue(Guid.NewGuid(), "Drop", "", [new(show.Layer.Id, clips[2].Id)]);
        Assert.True(show.Engine.SaveCue(cue));
        Assert.True(show.Engine.PrepareCue(cue.Id));
        var revision = other.PlaybackRevision;
        Assert.Empty(show.Run(39));
        Assert.True(other.PlaybackRevision > revision);
        Assert.NotNull(show.Engine.PreparedCue);
        Assert.Contains("Waiting", show.Engine.ReadAutopilot(show.Layer.Id).Note);
        show.Engine.GoCue();
        Assert.Same(clips[2], show.Layer.ActiveClip);
        Assert.Equal([48], show.Run(16).Select(change => change.Beat));

        show.Engine.Execute(new(ControlAction.PauseLayer, show.Layer.Id));
        Assert.Empty(show.Run(40));
        show.Engine.Execute(new(ControlAction.PauseLayer, show.Layer.Id));
        Assert.Equal([112], show.Run(24).Select(change => change.Beat));

        show.Engine.SetLaunchQuantization(LaunchQuantization.Bar);
        show.To(127.5);
        Launch(show, show.Layer.ActiveSlot == 0 ? 1 : 0);
        var queued = show.Layer.Clips[show.Engine.QueuedFor(show.Layer.Id) is null ? 0 : show.Layer.ActiveSlot == 0 ? 1 : 0]!;
        show.To(128);
        Assert.Same(queued, show.Layer.ActiveClip);
    }

    [Fact]
    public void PassCountFollowsPlaybackThroughSpeedChangesAndPause()
    {
        var show = new Show();
        var layer = show.Layer;
        var engine = show.Engine;
        engine.SetClip(layer.Id, 0, Clip("Loop", SourceKind.Video));
        engine.SetClip(layer.Id, 1, Clip("Next"));
        Assert.True(engine.SetAutopilot(new(new(AutopilotOrder.Forward, AutopilotClock.Passes, 3))));
        Launch(show, 0);
        Assert.True(engine.SetAutopilotRunning(true));
        var pass = new ClipPassTime(2, 8) { Index = 17 };
        show.PassTime = _ => pass;
        show.Tick();
        var status = engine.ReadAutopilot(layer.Id);
        Assert.Equal((1, 3, 18d), (status.Pass, status.TotalPasses, status.Remaining!.Value));
        Assert.Empty(engine.AutopilotPreparations());
        // Elapsed wall time cannot advance a stalled decoder.
        show.To(120);
        Assert.Equal(0, layer.ActiveSlot);
        pass = new(1, 2) { Index = 18 };
        show.Tick();
        Assert.Equal(2, engine.ReadAutopilot(layer.Id).Pass);
        Assert.Single(engine.AutopilotPreparations());
        engine.Execute(new(ControlAction.PauseLayer, layer.Id));
        show.To(140);
        Assert.Contains("Waiting", engine.ReadAutopilot(layer.Id).Note);
        Assert.Empty(engine.AutopilotPreparations());
        engine.Execute(new(ControlAction.PauseLayer, layer.Id));
        pass = new(4, 8) { Index = 19 };
        show.Tick();
        Assert.Equal(3, engine.ReadAutopilot(layer.Id).Pass);
        Assert.Equal(0, layer.ActiveSlot);
        // Several skipped boundaries produce just one change.
        pass = new(7, 8) { Index = 26 };
        show.Tick();
        show.Tick();
        Assert.Equal(1, layer.ActiveSlot);
        Assert.Equal(0, engine.ReadAutopilot(layer.Id).Pass);
        show.To(159.9);
        Assert.Equal(1, layer.ActiveSlot);
        show.To(160);
        Assert.Equal(0, layer.ActiveSlot);
    }

    [Fact]
    public void ManualStartsOneShotsAndUnknownDurationsHaveDefinedPassBehavior()
    {
        var show = new Show();
        var layer = show.Layer;
        var engine = show.Engine;
        engine.SetClip(layer.Id, 0, Clip("Loop", SourceKind.Gif));
        engine.SetClip(layer.Id, 1, Clip("Once", SourceKind.Video) with { Playback = new(Mode: ClipPlayMode.OnceHold) });
        engine.SetClip(layer.Id, 2, Clip("No duration", SourceKind.Video));
        Assert.True(engine.SetLayerAutopilot(layer.Id, new(AutopilotOrder.Forward, AutopilotClock.Passes, 2)));
        Launch(show, 0);
        Assert.True(engine.SetAutopilotRunning(true));
        long index = 0;
        show.PassTime = _ => new ClipPassTime(.5, 1) { Index = index };
        show.Tick();
        index++;
        show.Tick();
        Assert.Equal(2, engine.ReadAutopilot(layer.Id).Pass);
        Launch(show, 0);
        show.Tick();
        Assert.Equal(1, engine.ReadAutopilot(layer.Id).Pass);
        index++;
        show.Tick();
        Assert.Equal(0, layer.ActiveSlot);
        index++;
        show.Tick();
        Assert.Equal(1, layer.ActiveSlot);
        show.Tick();
        Assert.Equal(1, engine.ReadAutopilot(layer.Id).TotalPasses);
        show.Ended = _ => true;
        show.Tick();
        Assert.Equal(2, layer.ActiveSlot);
        show.PassTime = _ => null;
        show.To(2 * AutopilotPlan.PassFallbackSeconds - .1);
        Assert.Equal(2, layer.ActiveSlot);
        show.To(2 * AutopilotPlan.PassFallbackSeconds);
        Assert.Equal(0, layer.ActiveSlot);
    }

    [Fact]
    public void PassCountsAreBoundedSerializableAndIndependentOfWholeColumns()
    {
        var engine = new MixerEngine();
        var layer = engine.Project.Layers[0];
        var plan = new AutopilotPlan(AutopilotOrder.Forward, AutopilotClock.Passes, AutopilotPlan.MaximumPasses);
        Assert.False(engine.SetAutopilot(new(plan, WholeColumns: true)));
        Assert.True(engine.SetAutopilot(new(plan)));
        Assert.True(engine.SetLayerAutopilot(layer.Id, plan with { Length = 1 }));
        var copy = ProjectStorage.CreateSnapshot(engine.Project);
        Assert.Equal(plan, copy.Autopilot.Plan);
        Assert.Equal(1, copy.Layers[0].Autopilot!.Length);
        Assert.True(engine.Undo());
        Assert.Null(layer.Autopilot);
        Assert.True(engine.Redo());
        Assert.Equal(1, layer.Autopilot!.Length);
    }

    [Theory]
    [InlineData(1, 2.06, true)]  // The control tick skipped the final 50 ms.
    [InlineData(3, 2.06, false)] // The minimum has not elapsed.
    [InlineData(1, 2.55, false)] // Do not catch up late.
    [InlineData(1, 4.06, false)] // Nor after missing an entire pass.
    public void ClipEndRecognizesOnlyAFreshEligibleBoundary(double minimum, double now, bool changes)
    {
        var show = new Show();
        show.Engine.SetClip(show.Layer.Id, 0, Clip("Loop", SourceKind.Video));
        show.Engine.SetClip(show.Layer.Id, 1, Clip("Next"));
        show.Engine.SetAutopilot(new(new(AutopilotOrder.Forward, AutopilotClock.ClipEnd, minimum)));
        Launch(show, 0);
        show.Engine.SetAutopilotRunning(true);
        show.PassTime = _ => new(2 - show.Time.Seconds % 2, 2) { Index = (long)(show.Time.Seconds / 2) };
        show.Tick();
        show.To(3.8); // 1.90 seconds at 120 BPM.
        Assert.Equal(0, show.Layer.ActiveSlot);
        show.To(now * 2);
        Assert.Equal(changes ? 1 : 0, show.Layer.ActiveSlot);
    }

    [Fact]
    public void LoopsChangeAtTheirEndIncludingTheFade()
    {
        var show = new Show();
        show.Engine.SetClip(show.Layer.Id, 0, Clip("Loop", SourceKind.Video));
        show.Engine.SetClip(show.Layer.Id, 1, Clip("Next"));
        show.Engine.SetAutopilot(new(new(AutopilotOrder.Forward, AutopilotClock.ClipEnd, 5)));
        Launch(show, 0);
        // A loop of three seconds ends at 3, 6 and 9 seconds. The first end after the shortest time counts.
        show.PassTime = _ => new(3 - show.Time.Seconds % 3, 3);
        show.Engine.SetAutopilotRunning(true);
        var change = Assert.Single(show.Run(12));
        Assert.Equal("Next", change.Clip);
        Assert.InRange(change.Beat / 2, 5.94, 5.98);

        // The next clip has no end of its own. It stays for the shortest time.
        change = Assert.Single(show.Run(11));
        Assert.InRange(change.Beat / 2, 10.94, 11);

        // With a fade the change begins earlier, so that the clip has faded out when it ends.
        show.Engine.SetLayerTransition(show.Layer.Id, 1);
        change = Assert.Single(show.Run(18));
        Assert.InRange(change.Beat / 2, 16.94, 17.04);
    }

    [Fact]
    public void OneShotsChangeAtTheirEndAndUnknownEndsDoNotStopTheShow()
    {
        var show = new Show();
        var once = Clip("Once", SourceKind.Video) with { Playback = new(Mode: ClipPlayMode.OnceHold) };
        var clear = Clip("Clear", SourceKind.Video) with { Playback = new(Mode: ClipPlayMode.OnceClear) };
        show.Engine.SetClip(show.Layer.Id, 0, once);
        show.Engine.SetClip(show.Layer.Id, 1, clear);
        show.Engine.SetClip(show.Layer.Id, 2, Clip("Broken", SourceKind.Video));
        show.Engine.SetAutopilot(new(new(AutopilotOrder.Forward, AutopilotClock.ClipEnd, 4)));
        show.Engine.SetAutopilotRunning(true);
        show.Tick();
        Assert.Same(once, show.Layer.ActiveClip);
        // A one-shot is not kept standing for the shortest time.
        var ended = false;
        show.Ended = _ => ended;
        show.To(4);
        ended = true;
        show.Tick();
        ended = false;
        Assert.Same(clear, show.Layer.ActiveClip);
        show.To(8);
        Assert.True(show.Engine.CompleteClipPlayback(show.Layer.Id, clear.Id, show.Layer.PlaybackRevision));
        show.Tick();
        Assert.Equal("Broken", show.Layer.ActiveClip?.Name);
        // Its end stays unknown, for example after a decoding error.
        show.To(8 + 2 * 13.9);
        Assert.Equal("Broken", show.Layer.ActiveClip?.Name);
        show.To(8 + 2 * 14.1);
        Assert.Same(once, show.Layer.ActiveClip);
    }

    [Fact]
    public void LateMediaStartsOnABeatAndMissingMediaIsLeftOut()
    {
        var show = new Show();
        show.Fill(show.Layer, 0, 1, 2);
        show.Engine.SetAutopilot(new(new(AutopilotOrder.Forward, AutopilotClock.Beats, 4)));
        show.Engine.SetAutopilotRunning(true);
        show.Tick();
        var ready = false;
        show.Media = target => target.Clip.Name.EndsWith('1') ? new(ready) : new(true);
        Assert.Empty(show.Run(5.4));
        ready = true;
        Assert.Equal([6, 8], show.Run(4).Select(change => change.Beat));

        show.Media = target => target.Clip.Name.EndsWith('0') ? new(true) : new(false, "Media file is missing.");
        // Clip 2 is running. Clip 0 follows, then nothing else can be opened.
        Assert.Equal(["Layer 1 0"], show.Run(20).Select(change => change.Clip));
        Assert.Contains("trying again", show.Engine.ReadAutopilot(show.Layer.Id).Note);
        show.Media = _ => new(true);
        Assert.Equal("Layer 1 1", show.Run(70)[0].Clip);
        Assert.Null(show.Engine.ReadAutopilot(show.Layer.Id).Note);
    }

    [Fact]
    public void WholeColumnsChangeTogetherAndSpareProtectedAndPausedLayers()
    {
        var show = new Show();
        var layers = show.Engine.Project.Layers;
        for (var layer = 0; layer < 3; layer++) show.Fill(layers[layer], 0, 1, 2);
        show.Fill(layers[3], 0, 1);
        show.Engine.SetIgnoreColumnLaunch(layers[1].Id, true);
        Launch(show, 0, layer: 1);
        Assert.False(show.Engine.SetAutopilot(new(new(Clock: AutopilotClock.ClipEnd), WholeColumns: true)));
        Assert.True(show.Engine.SetAutopilot(new(new(AutopilotOrder.Forward, AutopilotClock.Beats, 8), WholeColumns: true)));
        show.Engine.SetAutopilotRunning(true);
        show.Tick();
        int?[] Slots() => layers.Take(4).Select(layer => layer.ActiveSlot).ToArray();
        Assert.Equal([0, 0, 0, 0], Slots());
        Assert.Equal(0, show.Engine.CurrentColumn);
        show.Engine.Execute(new(ControlAction.PauseLayer, layers[2].Id));
        show.To(8);
        Assert.Equal([1, 0, 0, 1], Slots());
        // The column has no clip on layer 4, so the running one stays, as with a launch by hand.
        show.To(16);
        Assert.Equal([2, 0, 0, 1], Slots());
        // A column launched by hand counts from there.
        show.To(17);
        show.Engine.LaunchColumn(1);
        show.Tick();
        show.To(24);
        Assert.Equal([2, 0, 2, 1], Slots());
        Assert.Equal(2, show.Engine.CurrentColumn);
    }

    [Fact]
    public void LayersFollowTheSetOrTheirOwnPlan()
    {
        var show = new Show();
        var layers = show.Engine.Project.Layers;
        for (var layer = 0; layer < 3; layer++) show.Fill(layers[layer], 0, 1, 2);
        Assert.True(show.Engine.SetLayerAutopilot(layers[1].Id, new(AutopilotOrder.Forward, AutopilotClock.Beats, 4)));
        show.Engine.ToggleLayerAutopilot(layers[2].Id);
        show.Engine.SetAutopilotRunning(true);
        show.Tick();
        var before = layers.Take(3).Select(layer => layer.PlaybackRevision).ToArray();
        for (var beat = 1; beat <= 16; beat++) show.To(beat);
        Assert.Equal([1, 4, 0], layers.Take(3).Select((layer, index) => layer.PlaybackRevision - before[index]));
        show.Tick();
        var status = show.Engine.ReadAutopilot(layers[0].Id);
        Assert.True(status is { Active: true, InBeats: true, Remaining: 16, Next: not null });
        Assert.False(show.Engine.ReadAutopilot(layers[2].Id).Active);
        // Under edit lock the live switches still work, the plans do not.
        show.Engine.SetPerformanceLocked(true);
        Assert.False(show.Engine.SetLayerAutopilot(layers[1].Id, null));
        Assert.False(show.Engine.SetAutopilot(AutopilotSettings.Default with { WholeColumns = true }));
        show.Engine.ToggleLayerAutopilot(layers[2].Id);
        show.Tick();
        Assert.NotNull(layers[2].ActiveClip);
        Assert.True(show.Engine.SetAutopilotRunning(false));
        Assert.Empty(show.Run(40));
    }

    [Fact]
    public void NextNowFollowsTheLaunchGridAndSyncMovesTheRounds()
    {
        var show = new Show();
        show.Fill(show.Layer, 0, 1, 2);
        show.Engine.SetAutopilotRunning(true);
        show.Tick();
        show.Engine.SetLaunchQuantization(LaunchQuantization.Bar);
        show.To(5);
        show.Tick();
        Assert.True(show.Engine.AdvanceAutopilotNow());
        Assert.Equal([8, 16], show.Run(12).Select(change => change.Beat));

        // Sync 1 names beat 17.5 as the first of a bar. The round keeps its length from there.
        show.To(17.5);
        show.Engine.SynchronizeBeat();
        Assert.Equal([33.5], show.Run(18).Select(change => change.Beat));
    }

    [Fact]
    public void ControllersToggleTheAutopilot()
    {
        var show = new Show();
        Assert.False(show.Engine.CanRunAutopilot);
        show.Engine.Execute(new(ControlAction.Autopilot));
        Assert.False(show.Engine.AutopilotRunning);
        show.Fill(show.Layer, 0, 1, 2);
        var pad = new MidiMessage("Pad", MidiMessageKind.Note, 0, 1, 100);
        var button = new MidiMessage("Pad", MidiMessageKind.ControlChange, 0, 2, 127);
        Assert.True(show.Engine.Bind(pad, new(ControlAction.Autopilot)));
        Assert.True(show.Engine.Bind(button with { Value = 0 }, new(ControlAction.AutopilotNext)));
        show.Engine.ApplyMidi(pad);
        show.Engine.ApplyMidi(pad with { Value = 0 });
        Assert.True(show.Engine.AutopilotRunning);
        show.Tick();
        show.To(3);
        var revision = show.Layer.PlaybackRevision;
        show.Engine.ApplyMidi(button);
        show.Engine.ApplyMidi(button);
        show.Tick();
        show.Tick();
        Assert.Equal(revision + 1, show.Layer.PlaybackRevision);
        show.Engine.ApplyMidi(pad);
        Assert.False(show.Engine.AutopilotRunning);
    }

    [Fact]
    public void PlansAreSavedWithTheSetWhichOpensStopped()
    {
        var show = new Show();
        var clips = show.Fill(show.Layer, 0, 1, 2);
        show.Engine.ClearHistory();
        show.Engine.SetAutopilot(new(new(AutopilotOrder.Random, AutopilotClock.Seconds, 12.5), WholeColumns: true));
        show.Engine.SetLayerAutopilot(show.Layer.Id, new(AutopilotOrder.Backward, AutopilotClock.ClipEnd, 6));
        show.Engine.SetClipAutopilot(show.Layer.Id, [clips[1].Id], included: false);
        Assert.Equal(3, show.Engine.UndoCount);
        show.Engine.ToggleLayerAutopilot(show.Engine.Project.Layers[4].Id);
        show.Engine.SetAutopilotRunning(true);
        show.Tick();
        Assert.Equal(3, show.Engine.UndoCount);

        var copy = ProjectStorage.CreateSnapshot(show.Engine.Project);
        var loaded = new MixerEngine();
        loaded.Load(copy);
        Assert.False(loaded.AutopilotRunning);
        Assert.Equal(show.Engine.Project.Autopilot, loaded.Project.Autopilot);
        Assert.Equal(show.Layer.Autopilot, loaded.Project.Layers[0].Autopilot);
        Assert.True(loaded.Project.Layers[0].Clips[1]!.SkipAutopilot);
        Assert.True(loaded.Project.Layers[4].SkipAutopilot);

        Assert.True(show.Engine.Undo());
        Assert.False(clips[1].SkipAutopilot);
        Assert.True(show.Engine.Undo());
        Assert.Null(show.Layer.Autopilot);
        Assert.True(show.Engine.Undo());
        Assert.Equal(AutopilotSettings.Default, show.Engine.Project.Autopilot);
        Assert.True(show.Engine.AutopilotRunning);
    }

    [Fact]
    public void OlderSetsGetTheDefaultsAndInvalidPlansAreRejected()
    {
        var project = new MixerEngine().Project;
        project.Version = 45;
        project.Autopilot = null!;
        project.Layers[0].Autopilot = new(Length: -1);
        ProjectStorage.Validate(project, new());
        Assert.Equal(AutopilotSettings.Default, project.Autopilot);
        Assert.Null(project.Layers[0].Autopilot);

        foreach (var plan in new AutopilotPlan[] { new(Length: 0), new(Length: 2.5), new(Length: double.NaN), new((AutopilotOrder)9), new(Clock: (AutopilotClock)9),
                     new(Clock: AutopilotClock.Beats, Length: AutopilotPlan.MaximumBeats + 1),
                     new(Clock: AutopilotClock.Passes, Length: 1.5), new(Clock: AutopilotClock.Passes, Length: AutopilotPlan.MaximumPasses + 1) })
        {
            var engine = new MixerEngine();
            Assert.False(engine.SetAutopilot(new(plan)));
            Assert.False(engine.SetLayerAutopilot(engine.Project.Layers[0].Id, plan));
            engine.Project.Autopilot = new(plan);
            Assert.Throws<InvalidDataException>(() => ProjectStorage.Validate(engine.Project, new()));
            engine.Project.Autopilot = AutopilotSettings.Default;
            engine.Project.Layers[2].Autopilot = plan;
            Assert.Throws<InvalidDataException>(() => ProjectStorage.Validate(engine.Project, new()));
        }
        Assert.True(new MixerEngine().SetAutopilot(new(new(Clock: AutopilotClock.Seconds, Length: 2.5))));
    }

    [Fact]
    public void LiveInputsAreNeverStartedAutomatically()
    {
        var show = new Show();
        var clips = show.Fill(show.Layer, 0, 1);
        show.Layer.Clips[2] = new() { Kind = SourceKind.LiveCapture, Name = "Camera", Source = "camera" };
        show.Engine.SetAutopilot(new(new(AutopilotOrder.Forward, AutopilotClock.Beats, 1)));
        show.Engine.SetAutopilotRunning(true);
        Assert.Equal(["Layer 1 0", "Layer 1 1"], show.Run(8).Select(change => change.Clip).Distinct().Order());
    }
}
