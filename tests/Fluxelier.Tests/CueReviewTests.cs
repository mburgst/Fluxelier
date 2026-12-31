using Fluxelier.Core;
using Xunit;

namespace Fluxelier.Tests;

public sealed class CueReviewTests
{
    private static ClipDefinition Clip(string name) =>
        new() { Name = name, Source = "Prism", Kind = SourceKind.Generator };

    [Fact]
    public void SeparatesNewSwitchRestartAndPausedKeepWithoutChangingPlayback()
    {
        var engine = new MixerEngine(new(10, 4));
        var rows = engine.Project.Layers;
        foreach (var index in new[] { 0, 1, 2, 9 })
        {
            engine.SetClip(rows[index].Id, 0, Clip("Current"));
            if (index != 2) engine.Execute(new(ControlAction.LaunchClip, rows[index].Id));
        }
        engine.SetClip(rows[1].Id, 1, Clip("Next"));
        engine.Execute(new(ControlAction.PauseLayer, rows[9].Id));
        var cue = new ShowCue(Guid.NewGuid(), "Change", "",
            [new(rows[2].Id, rows[2].Clips[0]!.Id), new(rows[0].Id, rows[0].Clips[0]!.Id), new(rows[1].Id, rows[1].Clips[1]!.Id)]);
        Assert.True(engine.SaveCue(cue));
        Assert.True(engine.PrepareCue(cue.Id));
        engine.SetPerformanceLocked(true);
        var plan = engine.PreparedCue;
        var history = engine.UndoCount;
        var revisions = rows.Select(l => l.PlaybackRevision).ToArray();
        var changes = 0;
        engine.Changed += _ => changes++;

        var review = Assert.IsType<CueReview>(CueReview.Read(engine));
        Assert.Equal([CueChange.Restart, CueChange.Switch, CueChange.Start, CueChange.Keep], review.Rows.Select(row => row.Change));
        Assert.Equal("2 · Next", review.Rows[1].Target);
        Assert.True(review.Rows[3].Paused);
        Assert.Equal(10, review.Rows[3].LayerNumber);
        Assert.Equal(revisions, rows.Select(l => l.PlaybackRevision));
        Assert.Same(plan, engine.PreparedCue);
        Assert.Equal(history, engine.UndoCount);
        Assert.Equal(0, changes);
    }

    [Fact]
    public void ResolvesMovedSlotsAndNeverRebindsByNameAcrossLayers()
    {
        var engine = new MixerEngine();
        var layer = engine.Project.Layers[0];
        var clip = Clip("Waves");
        engine.SetClip(layer.Id, 0, clip);
        Assert.True(engine.SaveCue(new(Guid.NewGuid(), "Reveal", "", [new(layer.Id, clip.Id)])));
        Assert.True(engine.MoveClips(layer.Id, [clip.Id], layer.Id, 4).Success);
        var row = Assert.Single(CueReview.Read(engine)!.Rows);
        Assert.Equal("5 · Waves", row.Target);
        Assert.True(engine.MoveClips(layer.Id, [clip.Id], engine.Project.Layers[1].Id, 2).Success);
        engine.SetClip(layer.Id, 4, Clip("Waves"));
        Assert.Equal(CueChange.Missing, Assert.Single(CueReview.Read(engine)!.Rows).Change);
        Assert.True(engine.RemoveLayer(layer.Id));
        Assert.Equal(0, Assert.Single(CueReview.Read(engine)!.Rows).LayerNumber);
    }

    [Fact]
    public void ReportsCurrentVisibilityForNestedGroupsSoloAndZeroFaders()
    {
        var engine = new MixerEngine();
        var layer = engine.Project.Layers[0];
        engine.SetClip(layer.Id, 0, Clip("Halo"));
        Assert.True(engine.SaveCue(new(Guid.NewGuid(), "Glow", "", [new(layer.Id, layer.Clips[0]!.Id)])));
        string? Reason() => Assert.Single(CueReview.Read(engine)!.Rows).HiddenBy;
        var stage = engine.CreateLayerGroup("Stage")!;
        Assert.NotNull(engine.CreateLayerGroup("Detail", stage.Id, layer.Id));
        engine.MixLayerGroup(stage.Id, muted: true);
        Assert.Equal("Stage muted", Reason());
        engine.MixLayerGroup(stage.Id, muted: false, opacity: 0);
        Assert.Equal("Stage at 0%", Reason());
        engine.MixLayerGroup(stage.Id, opacity: 1);
        engine.ToggleSolo(engine.Project.Layers[1].Id);
        Assert.Equal("Hidden by solo", Reason());
        engine.ClearAllSolos();
        engine.Execute(new(ControlAction.LayerOpacity, layer.Id), 0);
        Assert.Equal("Layer at 0%", Reason());
        engine.ToggleMute(layer.Id);
        Assert.Equal("Muted", Reason());
    }

    [Fact]
    public void ReviewDoesNotCancelQueuedClipsOrArmFollow()
    {
        var engine = new MixerEngine();
        var first = engine.Project.Layers[0];
        var other = engine.Project.Layers[1];
        engine.SetClip(first.Id, 0, Clip("Entrance"));
        engine.SetClip(other.Id, 0, Clip("Standby"));
        var cue = new ShowCue(Guid.NewGuid(), "First", "", [new(first.Id, first.Clips[0]!.Id)],
            Guid.NewGuid(), new(CueFollowMode.Next, 8, CueFollowClock.Beats));
        Assert.True(engine.SaveCue(cue));
        Assert.True(engine.SaveCue(new(Guid.NewGuid(), "Finale", "", cue.Clips)));
        engine.SelectCue(cue.Id);
        engine.SetLaunchQuantization(LaunchQuantization.Bar);
        engine.Execute(new(ControlAction.LaunchClip, first.Id));
        engine.Execute(new(ControlAction.LaunchClip, other.Id));
        var review = Assert.IsType<CueReview>(CueReview.Read(engine));
        Assert.True(review.MissingLook);
        Assert.Equal("Finale after 8 beats", review.Follow);
        Assert.Equal("Entrance", review.Rows[0].Queued);
        Assert.Equal("Standby", review.Rows[1].Queued);
        Assert.False(review.Rows[1].IsTarget);
        Assert.Equal(2, engine.QueuedLaunches.Count);
        Assert.False(engine.FollowActive);
        Assert.True(engine.RemoveCue(cue.Id));
        Assert.Null(CueReview.Read(engine));
    }
}
