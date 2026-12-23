using VideoMixer.Core;
using VideoMixer.Media;
using Xunit;

namespace VideoMixer.Tests;

public sealed class ShowPreparationTests
{
    private sealed class Clock : TimeProvider { public double Seconds; public override long TimestampFrequency=>1_000_000; public override long GetTimestamp()=>(long)(Seconds*TimestampFrequency); }
    private static (MixerEngine Engine,LayerState Layer,ClipDefinition Clip) Video()
    {
        var e=new MixerEngine(); var l=e.Project.Layers[0];
        e.SetClip(l.Id,0,new() { Kind=SourceKind.Video,Source=Path.GetFullPath("fixture.mp4"),Name="Excerpt",Playback=new(1,4) });
        e.Execute(new(ControlAction.LaunchClip,l.Id)); e.Execute(new(ControlAction.PauseLayer,l.Id)); e.ClearHistory(); return(e,l,l.Clips[0]!);
    }
    [Fact] public void PosterIsPlacementLocalUndoableAndDoesNotSeek()
    {
        var (e,l,c)=Video(); var revision=l.PlaybackRevision;
        e.SetClip(l.Id,1,MixerEngine.CopyClip(c)); e.ClearHistory();
        Assert.True(e.SetClipPoster(l.Id,c.Id,2)); Assert.Null(l.Clips[1]!.PosterSeconds); Assert.Equal(1,e.UndoCount);
        e.Execute(new(ControlAction.MasterOpacity),.3); e.Undo(); Assert.Null(c.PosterSeconds); e.Redo(); Assert.Equal(2,c.PosterSeconds);
        Assert.Same(c,l.ActiveClip); Assert.True(l.Paused); Assert.Equal(revision,l.PlaybackRevision); Assert.Equal(.3,e.Project.MasterOpacity);
    }
    [Theory] [InlineData(-1)] [InlineData(.9)] [InlineData(4)] [InlineData(double.NaN)] [InlineData(double.PositiveInfinity)]
    public void PosterRejectsInvalidTimes(double seconds) { var (e,l,c)=Video(); Assert.False(e.SetClipPoster(l.Id,c.Id,seconds)); Assert.Equal(0,e.UndoCount); }
    [Fact] public void RangeChangeClearsOutOfRangePosterAndUndoRestoresBoth()
    {
        var (e,l,c)=Video(); e.SetClipPoster(l.Id,c.Id,2); e.ClearHistory();
        e.SetClipPlayback(l.Id,c.Id,new(3,4)); Assert.Null(c.PosterSeconds); Assert.Equal(1,e.UndoCount);
        e.Undo(); Assert.Equal(new ClipPlayback(1,4),c.Playback); Assert.Equal(2,c.PosterSeconds);
    }
    [Fact] public void PosterDraftFollowsSameLayerMoveButRejectsStaleSourceRangeAndProject()
    {
        var (e,l,c)=Video(); var draft=new ClipPosterDraft(e,l,c); e.MoveClips(l.Id,[c.Id],l.Id,3); Assert.True(draft.Apply(2));
        draft=new(e,l,c); e.SetClipPlayback(l.Id,c.Id,new(1.5,3)); Assert.False(draft.Apply(2.5));
        draft=new(e,l,c); c.Source+=".new"; Assert.False(draft.Apply(2.5));
        draft=new(e,l,c); e.MoveClips(l.Id,[c.Id],e.Project.Layers[1].Id,0); Assert.False(draft.Apply(2.5));
        draft=new(e,e.Project.Layers[1],c); e.Load(ProjectStorage.CreateSnapshot(new MixerEngine().Project)); Assert.False(draft.Apply(2.5));
    }
    [Fact] public void ProtectedColumnsPreserveManualLaunchAndCancelOnlyPendingColumnRequests()
    {
        var clock=new Clock(); var e=new MixerEngine(timeProvider:clock); e.SeedDemo(); var a=e.Project.Layers[0]; var b=e.Project.Layers[1];
        e.SetClip(b.Id,0,new() { Kind=SourceKind.Generator,Source="Grid" }); e.SetClip(b.Id,1,new() { Kind=SourceKind.Generator,Source="Rings" });
        e.SetIgnoreColumnLaunch(a.Id,true); e.LaunchColumn(1); Assert.Equal(0,a.ActiveSlot); Assert.Equal(1,b.ActiveSlot);
        e.Execute(new(ControlAction.LaunchClip,a.Id,1)); Assert.Equal(1,a.ActiveSlot);
        e.SetLaunchQuantization(LaunchQuantization.Beat); e.Execute(new(ControlAction.LaunchClip,a.Id,2)); e.LaunchColumn(0);
        Assert.Contains(e.QueuedLaunches,q=>q.LayerId==a.Id && !q.FromColumn);
        e.SetIgnoreColumnLaunch(b.Id,true); Assert.DoesNotContain(e.QueuedLaunches,q=>q.LayerId==b.Id); e.Undo(); Assert.DoesNotContain(e.QueuedLaunches,q=>q.LayerId==b.Id);
        clock.Seconds=.5; e.AdvanceTransport(); Assert.Equal(2,a.ActiveSlot); Assert.Equal(1,b.ActiveSlot);
    }
    [Fact] public void LibraryAuditionNeverPlacesOrLaunchesAndInvalidatesRemovedResource()
    {
        var (e,l,c)=Video(); c.Effects.Add(EffectCatalog.Create(EffectKind.Invert)); var count=l.Clips.Count; var revision=l.PlaybackRevision;
        var audition=ClipAudition.CaptureResource(e,c.ResourceId!.Value)!; var preview=audition.CreateEngine();
        Assert.False(audition.CanLaunch); Assert.False(audition.Launch()); Assert.True(audition.IsCurrent);
        var copy=preview.Project.Layers[0].Clips[0]!; Assert.Empty(copy.Effects); Assert.Equal(new ClipPlayback(),copy.Playback);
        Assert.NotEqual(c.Id,copy.Id); Assert.Equal(count,l.Clips.Count); Assert.Equal(0,e.UndoCount); Assert.Equal(revision,l.PlaybackRevision);
        e.Project.Resources.Clear(); Assert.False(audition.IsCurrent);
    }
    [Fact] public void Schema10PersistsPresentationAndSchema9MigratesDefaults()
    {
        var (e,l,c)=Video(); e.SetClipPoster(l.Id,c.Id,2); e.SetIgnoreColumnLaunch(l.Id,true);
        var copy=ProjectStorage.CreateSnapshot(e.Project); ProjectStorage.Validate(copy,e.Limits);
        Assert.Equal(MixerProject.CurrentVersion,copy.Version); Assert.Equal(2,copy.Layers[0].Clips[0]!.PosterSeconds); Assert.True(copy.Layers[0].IgnoreColumnLaunch);
        copy.Version=9; ProjectStorage.Validate(copy,e.Limits); Assert.Null(copy.Layers[0].Clips[0]!.PosterSeconds); Assert.False(copy.Layers[0].IgnoreColumnLaunch);
        copy.Layers[0].Clips[0]!.PosterSeconds=5; Assert.Throws<InvalidDataException>(()=>ProjectStorage.Validate(copy,e.Limits));
    }
    [Fact] public void TimingsAreBoundedAndRejectInvalidMeasurements()
    {
        var samples=new FrameTimings(); for(var i=0;i<200;i++) samples.Add(i);
        samples.Add(double.NaN); samples.Add(-1); var stats=samples.Read(); Assert.Equal(120,stats.Count); Assert.Equal(139,stats.Median); Assert.Equal(193,stats.P95);
        samples.Clear(); Assert.Equal(0,samples.Read().Count);
    }
    [Fact] public async Task PreflightFindsMissingFilesAndDoesNotMutateTheProject()
    {
        var (e,l,c)=Video(); c.Source=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".mp4");
        // Resource and placement share source identity in a valid session.
        var resource=e.Project.Resources.Single(r=>r.Id==c.ResourceId); var index=e.Project.Resources.IndexOf(resource);
        e.Project.Resources[index]=resource with { Source=c.Source };
        var bytes=ProjectStorage.Serialize(e.Project); var report=await ShowPreflight.CheckAsync(ProjectStorage.CreateSnapshot(e.Project),null,null);
        Assert.Equal(2,report.Errors); Assert.Equal(1,report.Placements); Assert.Equal(bytes,ProjectStorage.Serialize(e.Project));
        var actions = report.Items.SelectMany(item => item.Actions).ToArray();
        Assert.Equal(new ShowCheckAction(ShowCheckActionKind.SystemInfo), actions[0]);
        Assert.Equal(new ShowCheckAction(ShowCheckActionKind.RelinkResource, ResourceId: resource.Id), actions[1]);
        Assert.False(actions[0].EditsSet);
        Assert.True(actions[1].EditsSet);
        using var stop=new CancellationTokenSource(); stop.Cancel(); await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>ShowPreflight.CheckAsync(e.Project,null,null,stop.Token));
    }
}
