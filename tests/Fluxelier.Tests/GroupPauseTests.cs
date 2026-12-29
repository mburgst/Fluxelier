using Fluxelier.Core;
using Xunit;

namespace Fluxelier.Tests;

public sealed class GroupPauseTests
{
    private static MixerEngine Running(int count = 2)
    {
        var engine = new MixerEngine();
        foreach (var layer in engine.Project.Layers.Take(count))
        {
            for (int i = 0; i < 2; i++)
                engine.SetClip(layer.Id, i, new() { Name = $"Clip {i}", Kind = SourceKind.Generator, Source = "Rings" });
            engine.Execute(new(ControlAction.LaunchClip, layer.Id));
        }
        return engine;
    }

    [Fact]
    public void OneRuntimeUpdatePreservesManualPausesPlaybackAndHistory()
    {
        var e = Running(4);
        var rows = e.Project.Layers;
        e.Execute(new(ControlAction.PauseLayer, rows[1].Id));
        e.ToggleMute(rows[2].Id);
        e.ToggleSolo(rows[0].Id);
        e.SetPerformanceLocked(true);
        var changes = new List<ChangeKind>();
        e.Changed += changes.Add;
        var before = ProjectStorage.Serialize(e.Project);
        var undo = e.UndoCount;
        var revisions = rows.Select(layer => layer.PlaybackRevision).ToArray();
        Assert.Equal(3, e.ToggleGroupPause());
        Assert.Equal(3, e.GroupPausedCount);
        Assert.All(rows.Take(4), layer => Assert.True(layer.Paused));
        Assert.False(rows[4].Paused);
        var frozen = rows[0].TimeSeconds;
        Assert.Equal(before, ProjectStorage.Serialize(e.Project));
        Assert.Equal(frozen, rows[0].TimeSeconds);
        Assert.Equal(3, e.ToggleGroupPause());
        Assert.Equal(new[] { ChangeKind.PlaybackCompleted, ChangeKind.PlaybackCompleted }, changes);
        Assert.Equal(revisions, rows.Select(layer => layer.PlaybackRevision));
        Assert.Equal(undo, e.UndoCount);
        Assert.Equal([rows[1]], rows.Where(layer => layer.Paused).ToArray());
    }

    [Fact]
    public void OnlyUntouchedPlaybackCanBeResumed()
    {
        var e = Running(5);
        var rows = e.Project.Layers;
        var unchanged = rows[4].ActiveClip!;
        Assert.Equal(5, e.ToggleGroupPause());
        e.Execute(new(ControlAction.StopLayer, rows[0].Id));
        e.Execute(new(ControlAction.LaunchClip, rows[1].Id, 1));
        e.Execute(new(ControlAction.LaunchClip, rows[2].Id, 0));
        e.Execute(new(ControlAction.PauseLayer, rows[2].Id));
        e.Execute(new(ControlAction.PauseLayer, rows[3].Id));
        e.Execute(new(ControlAction.PauseLayer, rows[3].Id));
        Assert.True(e.MoveClips(rows[4].Id, [unchanged.Id], rows[4].Id, 5).Success);
        Assert.Equal(1, e.ToggleGroupPause());
        Assert.Null(rows[0].ActiveClip);
        Assert.Equal(1, rows[1].ActiveSlot);
        Assert.False(rows[1].Paused);
        Assert.True(rows[2].Paused && rows[3].Paused);
        Assert.Equal(unchanged.Id, rows[4].ActiveClip?.Id);
        Assert.False(rows[4].Paused);
        Assert.Equal(0, e.GroupPausedCount);
    }

    [Fact]
    public void EmptyAndRemoteTimelinesAndLiveSourcesAreUnaffected()
    {
        var e = Running(3);
        var rows = e.Project.Layers;
        var shared = new MediaTimeline();
        rows[0].AttachMediaTime(shared);
        // No real device is opened by the core.
        rows[1].Clips[0] = new() { Kind = SourceKind.LiveCapture };
        rows[2].Clips[0] = new() { Kind = SourceKind.Spout };
        Assert.False(e.CanPauseClips);
        Assert.Equal(0, e.ToggleGroupPause());
        Assert.Same(shared, rows[0].SharedMediaTime);
        Assert.DoesNotContain(rows, row => row.Paused);
        e.StopAll();
        Assert.Equal(0, e.ToggleGroupPause());
        var presentation = Running(1);
        presentation.Project.Mode = SetMode.Presentation;
        Assert.Equal(0, presentation.ToggleGroupPause());
        Assert.False(presentation.Project.Layers[0].Paused);
    }

    [Fact]
    public void CancelsScheduledStartsButKeepsAnUnarmedPreparedCue()
    {
        var e = Running();
        var rows = e.Project.Layers;
        var cue = new ShowCue(Guid.NewGuid(), "Cut", "", [new(rows[0].Id, rows[0].Clips[1]!.Id)]);
        Assert.True(e.SaveCue(cue));
        Assert.True(e.PrepareCue(cue.Id));
        var plan = e.PreparedCue;
        e.ToggleGroupPause();
        Assert.Same(plan, e.PreparedCue);
        e.ToggleGroupPause();
        e.SetLaunchQuantization(LaunchQuantization.Bar);
        e.Execute(new(ControlAction.LaunchClip, rows[1].Id, 1));
        Assert.True(e.GoCue());
        Assert.True(e.CueQueued);
        Assert.Single(e.QueuedLaunches);
        e.ToggleGroupPause();
        Assert.False(e.CueQueued);
        Assert.Null(e.PreparedCue);
        Assert.Empty(e.QueuedLaunches);
        e.ToggleGroupPause();
        Assert.All(rows.Take(2), row => Assert.Equal(0, row.ActiveSlot));
    }

    [Fact]
    public void PauseDisarmsFollowAndDoesNotRearmItOnResume()
    {
        var e = Running();
        var layer = e.Project.Layers[0];
        var first = new ShowCue(Guid.NewGuid(), "Opener", "", [new(layer.Id, layer.Clips[0]!.Id)],
            Follow: new(CueFollowMode.Next, 10));
        var second = new ShowCue(Guid.NewGuid(), "Finale", "", [new(layer.Id, layer.Clips[1]!.Id)]);
        Assert.True(e.SaveCue(first) && e.SaveCue(second));
        Assert.True(e.PrepareCue(first.Id) && e.GoCue());
        Assert.True(e.FollowActive);
        e.ToggleGroupPause();
        Assert.False(e.FollowActive);
        e.ToggleGroupPause();
        e.AdvanceShow();
        Assert.False(e.FollowActive);
        Assert.Null(e.PreparedCue);
        Assert.Equal(0, layer.ActiveSlot);
    }

    [Fact]
    public void StopAndProjectReplacementDiscardTheResumeGroup()
    {
        var e = Running();
        e.ToggleGroupPause();
        var copy = ProjectStorage.CreateSnapshot(e.Project);
        e.Load(copy);
        Assert.Equal(0, e.GroupPausedCount);
        e.Execute(new(ControlAction.LaunchClip, copy.Layers[0].Id));
        e.ToggleGroupPause();
        e.StopAll();
        Assert.Equal(0, e.GroupPausedCount);
        Assert.Equal(0, e.ToggleGroupPause());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AutopilotCannotFillEmptyLayersDuringThePause(bool columns)
    {
        var e = Running();
        var empty = e.Project.Layers[1];
        e.Execute(new(ControlAction.StopLayer, empty.Id));
        Assert.True(e.SetAutopilot(new(new(AutopilotOrder.Forward), columns)));
        Assert.True(e.SetAutopilotRunning(true));
        e.ToggleGroupPause();
        e.AdvanceAutopilot(_ => new(true), _ => false, _ => null);
        Assert.Null(empty.ActiveClip);
        Assert.Empty(e.AutopilotPreparations());
        Assert.False(e.AdvanceAutopilotNow());
        e.ToggleGroupPause();
        Assert.True(e.AutopilotRunning);
        e.AdvanceAutopilot(_ => new(true), _ => false, _ => null);
        Assert.True(e.AdvanceAutopilotNow());
    }
}
