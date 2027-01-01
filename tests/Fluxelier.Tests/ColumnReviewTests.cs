using Fluxelier.Core;
using Xunit;

namespace Fluxelier.Tests;

public sealed class ColumnReviewTests
{
    private static ClipDefinition Clip(string name) =>
        new() { Name = name, Source = "Prism", Kind = SourceKind.Generator };

    [Fact]
    public void ReviewAndTransportAgreeOnEmptyCellsAndBothKindsOfProtection()
    {
        var engine = new MixerEngine(new(4, 3));
        var rows = engine.Project.Layers;
        foreach (var row in rows)
        {
            engine.SetClip(row.Id, 0, Clip("Queued"));
            if (row != rows[1]) engine.SetClip(row.Id, 1, Clip("Next"));
        }
        engine.SetIgnoreColumnLaunch(rows[2].Id, true);
        engine.SetClipColumnProtection(rows[3].Id, [rows[3].Clips[1]!.Id], true);
        engine.SetLaunchQuantization(LaunchQuantization.Bar);
        foreach (var row in rows) engine.Execute(new(ControlAction.LaunchClip, row.Id));
        var queued = engine.QueuedLaunches.ToArray();
        var before = engine.UndoCount;
        var empty = ColumnReview.Read(engine, 2)!;
        Assert.All(empty.Rows, row => Assert.Equal(ColumnQueueChange.Keep, row.QueueChange));
        Assert.False(empty.CanDraft);
        engine.LaunchColumn(2);
        Assert.Equal(queued, engine.QueuedLaunches);

        var review = ColumnReview.Read(engine, 1)!;
        Assert.Equal([ColumnCell.Target, ColumnCell.Empty, ColumnCell.ProtectedLayer, ColumnCell.ProtectedClip],
            review.Rows.Select(r => r.Cell));
        Assert.Equal([ColumnQueueChange.Replace, ColumnQueueChange.Remove, ColumnQueueChange.Keep, ColumnQueueChange.Keep],
            review.Rows.Select(r => r.QueueChange));
        Assert.Equal(2, review.Rows.Count(r => r.Changes));
        Assert.Equal(rows[0].Clips[1]!.Id, Assert.Single(review.DraftTargets(engine)!).ClipId);
        Assert.Equal(queued, engine.QueuedLaunches);
        Assert.Equal(before, engine.UndoCount);
        engine.LaunchColumn(1);
        Assert.Equal(rows[0].Clips[1]!.Id, engine.QueuedFor(rows[0].Id)!.ClipId);
        Assert.Null(engine.QueuedFor(rows[1].Id));
        Assert.Equal(queued[2], engine.QueuedFor(rows[2].Id));
        Assert.Equal(queued[3], engine.QueuedFor(rows[3].Id));
    }

    [Fact]
    public void ReadsCurrentVisibilityAndRestartsWithoutLaunchingOrResuming()
    {
        var engine = new MixerEngine();
        var rows = engine.Project.Layers;
        for (var index = 0; index < 3; index++) engine.SetClip(rows[index].Id, 0, Clip("Target"));
        engine.SetClip(rows[1].Id, 1, Clip("Playing"));
        engine.Execute(new(ControlAction.LaunchClip, rows[1].Id, 1));
        engine.Execute(new(ControlAction.LaunchClip, rows[2].Id));
        engine.Execute(new(ControlAction.PauseLayer, rows[2].Id));
        engine.ToggleMute(rows[1].Id);
        var revisions = rows.Select(r => r.PlaybackRevision).ToArray();
        var review = ColumnReview.Read(engine, 0)!;
        Assert.Equal([CueChange.Start, CueChange.Switch, CueChange.Restart, CueChange.Keep],
            review.Rows.Take(4).Select(r => r.Action));
        Assert.Equal("Muted", review.Rows[1].HiddenBy);
        Assert.True(review.Rows[2].Paused);
        Assert.True(rows[2].Paused);
        Assert.Equal(revisions, rows.Select(r => r.PlaybackRevision));
        Assert.Null(ColumnReview.Read(engine, -1));
        Assert.Null(ColumnReview.Read(engine, engine.SlotCount));
        engine.Project.Mode = SetMode.Presentation;
        Assert.Null(ColumnReview.Read(engine, 0));
    }

    [Fact]
    public void StaleReviewCannotPopulateACueEvenAfterUnlockOrReplacementWithMatchingIds()
    {
        var engine = new MixerEngine();
        var first = engine.Project.Layers[0];
        engine.SetClip(first.Id, 0, Clip("One"));
        var before = ColumnReview.Read(engine, 0)!;
        engine.SetPerformanceLocked(true);
        Assert.Null(before.DraftTargets(engine));
        engine.SetPerformanceLocked(false);
        Assert.Null(before.DraftTargets(engine));
        var unlocked = ColumnReview.Read(engine, 0)!;
        engine.SetClip(engine.Project.Layers[1].Id, 0, Clip("Two"));
        Assert.Null(unlocked.DraftTargets(engine));
        var both = ColumnReview.Read(engine, 0)!;
        Assert.Equal(2, both.DraftTargets(engine)!.Length);
        engine.Load(ProjectStorage.CreateSnapshot(engine.Project));
        Assert.Null(both.DraftTargets(engine));
        var repeated = ColumnReview.Read(engine, 0)!;
        engine.SetIgnoreColumnLaunch(first.Id, true);
        Assert.Null(repeated.DraftTargets(engine));
    }

    [Fact]
    public void OnlyAnEffectiveColumnCancelsAQueuedCue()
    {
        var engine = new MixerEngine();
        var layer = engine.Project.Layers[0];
        engine.SetClip(layer.Id, 0, Clip("One"));
        var cue = new ShowCue(Guid.NewGuid(), "First", "", [new(layer.Id, layer.Clips[0]!.Id)]);
        Assert.True(engine.SaveCue(cue));
        engine.SetLaunchQuantization(LaunchQuantization.Bar);
        Assert.True(engine.PrepareCue(cue.Id));
        Assert.True(engine.GoCue());
        Assert.False(ColumnReview.Read(engine, 1)!.CancelsCue);
        Assert.True(ColumnReview.Read(engine, 0)!.CancelsCue);
        engine.LaunchColumn(1);
        Assert.True(engine.CueQueued);
        engine.LaunchColumn(0);
        Assert.False(engine.CueQueued);
    }

    [Theory]
    [InlineData(SourceKind.Patch)]
    [InlineData(SourceKind.LiveCapture)]
    public void MatrixOnlyTargetsBlockTheEntireDraftUnlessProtected(SourceKind kind)
    {
        var engine = new MixerEngine();
        var rows = engine.Project.Layers;
        engine.SetClip(rows[0].Id, 0, Clip("Ordinary"));
        rows[1].Clips[0] = new() { Name = "Local", Kind = kind, Source = "fixture" };
        var review = ColumnReview.Read(engine, 0)!;
        Assert.True(review.Rows[1].MatrixOnly);
        Assert.Null(review.DraftTargets(engine));
        rows[1].IgnoreColumnLaunch = true;
        Assert.Single(ColumnReview.Read(engine, 0)!.DraftTargets(engine)!);
    }
}
