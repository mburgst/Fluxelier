using Fluxelier.Core;
using Fluxelier.Network;
using Xunit;

namespace Fluxelier.Tests;

public sealed class ClipColumnLaunchTests
{
    private sealed class Clock : TimeProvider
    {
        public double Seconds { get; set; }
        public override long TimestampFrequency => 1_000_000;
        public override long GetTimestamp() => (long)Math.Round(Seconds * TimestampFrequency);
    }

    private static MixerEngine Set(Clock? clock = null)
    {
        var engine = new MixerEngine(timeProvider: clock ?? new Clock());
        foreach (var layer in engine.Project.Layers.Take(2))
            for (var slot = 0; slot < 3; slot++)
                engine.SetClip(layer.Id, slot, new() { Kind = SourceKind.Generator, Name = $"Tile {slot}", Source = "Rings" });
        engine.ClearHistory();
        return engine;
    }

    [Fact]
    public void ProtectionAppliesToOnePlacementAndPreservesCurrentPlayback()
    {
        var engine = Set();
        var layer = engine.Project.Layers[0];
        var other = engine.Project.Layers[1];
        var tile = layer.Clips[1]!;
        engine.LaunchColumn(0);
        var revision = layer.PlaybackRevision;
        Assert.True(engine.SetClipColumnProtection(layer.Id, [tile.Id], true));
        Assert.False(layer.CanLaunchByColumn(1));
        Assert.True(other.CanLaunchByColumn(1));
        engine.Execute(new(ControlAction.LaunchColumn, Slot: 1));
        Assert.Equal(0, layer.ActiveSlot);
        Assert.Equal(revision, layer.PlaybackRevision);
        Assert.Equal(1, other.ActiveSlot);
        engine.Execute(new(ControlAction.LaunchClip, layer.Id, 1));
        Assert.Same(tile, layer.ActiveClip);
        engine.LaunchColumn(2);
        Assert.Equal(2, layer.ActiveSlot);
        engine.LaunchColumn(1);
        Assert.Equal(2, layer.ActiveSlot);
    }

    [Fact]
    public void ProtectionCancelsOnlyTheMatchingColumnRequestAndUndoNeverRequeues()
    {
        var engine = Set();
        var layer = engine.Project.Layers[0];
        var other = engine.Project.Layers[1];
        var first = layer.Clips[0]!;
        var second = layer.Clips[1]!;
        engine.SetLaunchQuantization(LaunchQuantization.Beat);
        engine.LaunchColumn(1);
        Assert.True(engine.SetClipColumnProtection(layer.Id, [first.Id], true));
        Assert.Equal(second.Id, engine.QueuedFor(layer.Id)!.ClipId);
        Assert.True(engine.SetClipColumnProtection(layer.Id, [first.Id, second.Id], true));
        Assert.Null(engine.QueuedFor(layer.Id));
        Assert.True(engine.QueuedFor(other.Id)!.FromColumn);
        engine.Undo();
        Assert.True(first.IgnoreColumnLaunch);
        Assert.False(second.IgnoreColumnLaunch);
        Assert.Null(engine.QueuedFor(layer.Id));
        engine.Execute(new(ControlAction.LaunchClip, layer.Id, 1));
        var direct = engine.QueuedFor(layer.Id)!;
        Assert.False(direct.FromColumn);
        engine.Redo();
        Assert.True(second.IgnoreColumnLaunch);
        Assert.Equal(direct, engine.QueuedFor(layer.Id));
        engine.LaunchColumn(0);
        Assert.Equal(direct, engine.QueuedFor(layer.Id));
        engine.SetLaunchQuantization(LaunchQuantization.Immediate);
        Assert.Same(second, layer.ActiveClip);
        Assert.Equal(0, other.ActiveSlot);
    }

    [Fact]
    public void NodeCanLaunchTheRemainingColumnWithoutOpeningAProtectedInput()
    {
        var engine = Set();
        var layer = engine.Project.Layers[0];
        var other = engine.Project.Layers[1];
        var input = new ClipDefinition { Kind = SourceKind.LiveCapture, Source = "@device_pnp_mock-camera", Name = "Camera" };
        engine.SetClip(layer.Id, 1, input);
        using var session = new NodeSession(engine, "Stage", () => new(true, 1920, 1080, 60));
        Assert.False(session.Apply(new(1, NodeAction.LaunchColumn, session.Layout, Slot: 1)).Accepted);
        Assert.Null(other.ActiveSlot);
        Assert.True(engine.SetClipColumnProtection(layer.Id, [input.Id], true));
        Assert.True(session.Apply(new(2, NodeAction.LaunchColumn, session.Layout, Slot: 1)).Accepted);
        Assert.Equal(1, other.ActiveSlot);
        Assert.Null(layer.ActiveClip);
        Assert.False(session.Apply(new(3, NodeAction.LaunchClip, session.Layout, layer.Id, input.Id)).Accepted);
        Assert.Null(layer.ActiveClip);
    }

    [Fact]
    public void SelectionEditIsAtomicAndRespectsLockAndStaleIds()
    {
        var engine = Set();
        var layer = engine.Project.Layers[0];
        var ids = layer.Clips.OfType<ClipDefinition>().Select(clip => clip.Id).ToArray();
        Assert.False(engine.SetClipColumnProtection(layer.Id, [ids[0], Guid.NewGuid()], true));
        Assert.False(engine.SetClipColumnProtection(layer.Id, [ids[0], ids[0]], true));
        engine.SetPerformanceLocked(true);
        Assert.False(engine.SetClipColumnProtection(layer.Id, ids, true));
        engine.SetPerformanceLocked(false);
        Assert.All(layer.Clips.OfType<ClipDefinition>(), clip => Assert.False(clip.IgnoreColumnLaunch));
        Assert.True(engine.SetClipColumnProtection(layer.Id, ids, true));
        Assert.True(engine.SetClipColumnProtection(layer.Id, ids, true));
        Assert.Equal(1, engine.UndoCount);
        Assert.All(layer.Clips.OfType<ClipDefinition>(), clip => Assert.True(clip.IgnoreColumnLaunch));
        engine.Undo();
        Assert.All(layer.Clips.OfType<ClipDefinition>(), clip => Assert.False(clip.IgnoreColumnLaunch));
    }

    [Fact]
    public void ProtectingAPreparedTargetOnlyAffectsWholeColumnAutopilot()
    {
        var clock = new Clock();
        var engine = Set(clock);
        var layer = engine.Project.Layers[0];
        var other = engine.Project.Layers[1];
        var tile = layer.Clips[1]!;
        void Tick(double seconds)
        {
            clock.Seconds = seconds;
            engine.AdvanceAutopilot(_ => new(true), _ => false, _ => null);
        }
        var plan = new AutopilotPlan(AutopilotOrder.Forward, AutopilotClock.Beats, 4);
        Assert.True(engine.SetAutopilot(new(plan, WholeColumns: true)));
        Assert.True(engine.SetAutopilotRunning(true));
        Tick(0);
        Assert.Equal(0, layer.ActiveSlot);
        Tick(1.95);
        Assert.Contains(engine.AutopilotPreparations(), target => target.Clip.Id == tile.Id);
        Assert.True(engine.SetClipColumnProtection(layer.Id, [tile.Id], true));
        Assert.DoesNotContain(engine.AutopilotPreparations(), target => target.Clip.Id == tile.Id);
        Tick(2);
        Assert.Equal(0, layer.ActiveSlot);
        Assert.Equal(1, other.ActiveSlot);

        engine.SetAutopilotRunning(false);
        Assert.True(engine.SetAutopilot(new(plan)));
        Assert.True(engine.SetAutopilotRunning(true));
        Tick(2);
        Tick(4);
        Assert.Same(tile, layer.ActiveClip);
    }

    [Fact]
    public void Schema48StoresOnlyPlacementProtectionAndOlderSetsClearIt()
    {
        var engine = Set();
        var layer = engine.Project.Layers[0];
        Assert.True(engine.SetClipColumnProtection(layer.Id, [layer.Clips[1]!.Id], true));
        var copy = ProjectStorage.CreateSnapshot(engine.Project);
        Assert.True(copy.Layers[0].Clips[1]!.IgnoreColumnLaunch);
        Assert.False(copy.Layers[0].Clips[0]!.IgnoreColumnLaunch);
        Assert.False(copy.Layers[0].IgnoreColumnLaunch);
        copy.Version = 47;
        ProjectStorage.Validate(copy, engine.Limits);
        Assert.False(copy.Layers[0].Clips[1]!.IgnoreColumnLaunch);
    }
}
