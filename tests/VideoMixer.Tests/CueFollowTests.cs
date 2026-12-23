using VideoMixer.Core;
using Xunit;

namespace VideoMixer.Tests;

public sealed class CueFollowTests
{
    private sealed class Clock : TimeProvider { public double Seconds; public override long TimestampFrequency=>1_000_000; public override long GetTimestamp()=>(long)(Seconds*TimestampFrequency); }
    private static (MixerEngine Engine,Clock Time,LayerState Layer,ShowCue First,ShowCue Second) Setup(CueFollow? follow=null)
    {
        var time=new Clock(); var e=new MixerEngine(timeProvider:time); e.SeedDemo(); e.StopAll(); var l=e.Project.Layers[0];
        var a=new ShowCue(Guid.NewGuid(),"Opening","",[new(l.Id,l.Clips[0]!.Id)],Follow:follow ?? new(CueFollowMode.Next,2));
        var b=new ShowCue(Guid.NewGuid(),"Next","",[new(l.Id,l.Clips[1]!.Id)]);
        e.SaveCue(a); e.SaveCue(b); e.PrepareCue(a.Id); e.GoCue(); e.ClearHistory(); return(e,time,l,a,b);
    }
    [Fact] public void FollowPreparesAndStartsExactlyOnceWithoutHistoryOrUnrelatedChanges()
    {
        var (e,time,l,_,b)=Setup(); var playback=0; e.Changed+=k=> { if(k==ChangeKind.Playback)playback++; };
        e.Execute(new(ControlAction.MasterOpacity),.3); var revision=l.PlaybackRevision;
        e.AdvanceShow(); Assert.Equal(b.Id,e.PreparedCue!.Cue.Id); Assert.Equal(revision,l.PlaybackRevision);
        time.Seconds=1.99; e.AdvanceShow(); Assert.True(e.FollowActive);
        time.Seconds=2; e.AdvanceShow(); Assert.Equal(b.Id,e.CurrentCueId); Assert.False(e.FollowActive); Assert.Equal(1,playback); Assert.Equal(0,e.UndoCount); Assert.Equal(.3,e.Project.MasterOpacity);
        time.Seconds=100; e.AdvanceShow(); Assert.Equal(1,playback);
    }
    [Fact] public void FollowClockStartsAtActualQuantizedGoAndDoesNotQuantizeAgain()
    {
        var (e,time,l,a,b)=Setup(new(CueFollowMode.Next,.75)); e.StopAll(); e.SetLaunchQuantization(LaunchQuantization.Bar);
        time.Seconds=.2; e.PrepareCue(a.Id); e.GoCue(); Assert.False(e.FollowActive);
        time.Seconds=2; e.AdvanceShow(); Assert.Equal(a.Id,e.CurrentCueId); Assert.True(e.FollowActive);
        time.Seconds=2.74; e.AdvanceShow(); Assert.Same(l.Clips[0],l.ActiveClip);
        time.Seconds=2.75; e.AdvanceShow(); Assert.Equal(b.Id,e.CurrentCueId); Assert.False(e.CueQueued);
    }
    [Fact] public void BeatDelayTracksTempoAndSyncCancelsWithoutResurrection()
    {
        var (e,time,_,a,b)=Setup(new(CueFollowMode.Next,4,CueFollowClock.Beats)); e.AdvanceShow();
        time.Seconds=1; e.SetTempo(60); time.Seconds=2.99; e.AdvanceShow(); Assert.Equal(a.Id,e.CurrentCueId);
        time.Seconds=3; e.AdvanceShow(); Assert.Equal(b.Id,e.CurrentCueId);
        e.PrepareCue(a.Id); e.GoCue(); e.SynchronizeBeat(); Assert.False(e.FollowActive); time.Seconds=20; e.AdvanceShow(); Assert.Equal(a.Id,e.CurrentCueId);
    }
    [Fact] public void ReadinessFailureAtDeadlineCancelsAndDoesNotStartLate()
    {
        var (e,time,l,a,_)=Setup(); var ready=false; e.CueReady=_=>ready; e.AdvanceShow(); var revision=l.PlaybackRevision;
        time.Seconds=2; e.AdvanceShow(); Assert.False(e.FollowActive); Assert.Null(e.PreparedCue); Assert.Contains("not ready",e.CueStatus);
        ready=true; time.Seconds=100; e.AdvanceShow(); Assert.Equal(a.Id,e.CurrentCueId); Assert.Equal(revision,l.PlaybackRevision);
    }
    [Fact] public void FadeOrLoopConflictWaitsBeforePrepareButCannotMissDeadlineAndFireLater()
    {
        var (e,time,_,_,b)=Setup(); var room=false; e.CueCanPrepare=_=>room;
        e.AdvanceShow(); Assert.Null(e.PreparedCue); time.Seconds=.5; room=true; e.AdvanceShow(); Assert.Equal(b.Id,e.PreparedCue!.Cue.Id);
        var (blocked,clock,_,first,_)=Setup(); blocked.CueCanPrepare=_=>false; clock.Seconds=2; blocked.AdvanceShow(); Assert.False(blocked.FollowActive); Assert.Equal(first.Id,blocked.CurrentCueId);
    }
    [Theory] [InlineData("stop")] [InlineData("pause")] [InlineData("launch")] [InlineData("cancel")] [InlineData("prepare")]
    public void ManualInterventionCancelsAutomaticSequence(string action)
    {
        var (e,time,l,a,b)=Setup(); e.AdvanceShow();
        switch(action) {
            case "stop": e.Execute(new(ControlAction.StopLayer,l.Id)); break;
            case "pause": e.Execute(new(ControlAction.PauseLayer,l.Id)); break;
            case "launch": e.Execute(new(ControlAction.LaunchClip,l.Id,2)); break;
            case "prepare": e.PrepareCue(b.Id); break;
            default:e.CancelQueuedLaunches(); break;
        }
        Assert.False(e.FollowActive); var revision=l.PlaybackRevision; time.Seconds=10; e.AdvanceShow(); Assert.Equal(revision,l.PlaybackRevision); Assert.Equal(a.Id,e.CurrentCueId);
    }
    [Fact] public void ChangedTargetStopsFollowAndUndoNeverRearms()
    {
        var (e,time,l,a,b)=Setup(); e.AdvanceShow(); e.SetClipPlayback(l.Id,l.Clips[1]!.Id,new());
        e.SaveCue(b with { Name="Edited" }); Assert.False(e.FollowActive); Assert.Null(e.PreparedCue); e.Undo(); time.Seconds=10; e.AdvanceShow(); Assert.Equal(a.Id,e.CurrentCueId);
    }
    [Fact] public void SameLayerMovesAndReorderingKeepResolvedTargetButCrossLayerMovesCancel()
    {
        var (e,time,l,_,b)=Setup(); var clip=l.Clips[1]!; e.MoveClips(l.Id,[clip.Id],l.Id,5); e.MoveCue(b.Id,-1);
        e.AdvanceShow(); Assert.Equal(b.Id,e.FollowTargetId); time.Seconds=2; e.AdvanceShow(); Assert.Same(clip,l.ActiveClip);
        var (other,_,layer,_,next)=Setup(); other.MoveClips(layer.Id,[next.Clips[0].ClipId],other.Project.Layers[1].Id,0); Assert.False(other.FollowActive); other.Undo(); Assert.False(other.FollowActive);
    }
    [Fact] public void JumpCycleHasOneStartPerTickAndNoCatchUpBurst()
    {
        var (e,time,l,a,_)=Setup(); var self=a with { Follow=new(CueFollowMode.Jump,.1,TargetId:a.Id) }; e.SaveCue(self); e.PrepareCue(self.Id); e.GoCue();
        e.AdvanceShow(); var revision=l.PlaybackRevision; time.Seconds=100; e.AdvanceShow(); Assert.Equal(revision+1,l.PlaybackRevision);
        e.AdvanceShow(); Assert.Equal(revision+1,l.PlaybackRevision); time.Seconds=100.1; e.AdvanceShow(); Assert.Equal(revision+2,l.PlaybackRevision);
    }
    [Fact] public void MissingJumpTargetIsKeptAndNeverReboundByName()
    {
        var (e,time,l,a,_)=Setup(); var missing=Guid.NewGuid(); var cue=a with { Follow=new(CueFollowMode.Jump,1,TargetId:missing) };
        Assert.True(e.SaveCue(cue)); e.PrepareCue(cue.Id); e.GoCue(); Assert.False(e.FollowActive); Assert.Contains("no target",e.CueStatus);
        var copy=ProjectStorage.CreateSnapshot(e.Project); ProjectStorage.Validate(copy,e.Limits); Assert.Equal(missing,copy.Show.Cues[0].Follow!.TargetId);
        time.Seconds=10; e.AdvanceShow(); Assert.Same(l.Clips[0],l.ActiveClip);
    }
    [Fact] public void AutomaticLookIsAppliedOnlyAtCommitAndNaturalClearDoesNotCancelFollow()
    {
        var (e,time,l,a,b)=Setup(); var video=new ClipDefinition { Kind=SourceKind.Video,Source="once.mp4",Playback=new(0,1,ClipPlayMode.OnceClear) };
        e.SetClip(l.Id,0,video); a=a with { Clips=[new(l.Id,video.Id)] }; e.SaveCue(a);
        e.Execute(new(ControlAction.MasterOpacity),.2); var look=e.CaptureLook("Follow look",[new(ControlAction.MasterOpacity)])!;
        e.Execute(new(ControlAction.MasterOpacity),.8); b=b with { LookId=look.Id }; e.SaveCue(b); e.PrepareCue(a.Id); e.GoCue();
        e.AdvanceShow(); Assert.Equal(.8,e.Project.MasterOpacity);
        Assert.True(e.CompleteClipPlayback(l.Id,video.Id,l.PlaybackRevision)); Assert.True(e.FollowActive); Assert.Null(l.ActiveClip);
        time.Seconds=2; e.AdvanceShow(); Assert.Equal(.2,e.Project.MasterOpacity); Assert.Equal(b.Id,e.CurrentCueId);
    }
    [Theory] [InlineData("mode")] [InlineData("clock")] [InlineData("target")] [InlineData("range")]
    public void MalformedSchema13FollowAndLoopFieldsAreRejected(string field)
    {
        var (e,_,l,a,_)=Setup();
        if(field=="range")e.SetClip(l.Id,2,new() { Kind=SourceKind.Video,Source="bad.mp4",Playback=new(0,1,LoopFadeSeconds:2) });
        else {
            var follow=field switch { "mode"=>new CueFollow((CueFollowMode)99),"clock"=>new CueFollow(CueFollowMode.Next,4,(CueFollowClock)99),_=>new CueFollow(CueFollowMode.Jump,4,TargetId:Guid.Empty) };
            e.Project.Show.Cues=e.Project.Show.Cues.SetItem(0,a with { Follow=follow });
        }
        Assert.Throws<InvalidDataException>(()=>ProjectStorage.Validate(e.Project,e.Limits));
    }
    [Theory] [InlineData(0)] [InlineData(-1)] [InlineData(double.NaN)] [InlineData(86401)]
    public void InvalidDelaysAreRejectedAtomically(double delay)
    {
        var (e,_,_,a,_)=Setup(); var cue=a with { Follow=new(CueFollowMode.Next,delay) }; var before=ProjectStorage.Serialize(e.Project);
        Assert.False(e.SaveCue(cue)); Assert.Equal(before,ProjectStorage.Serialize(e.Project));
    }
    [Fact] public void Schema13RoundTripAnd12MigrationKeepOldShowButNeverLoadAutomation()
    {
        var (e,_,l,a,_)=Setup(); var clip=new ClipDefinition { Kind=SourceKind.Video,Source="fixture.mp4",Playback=new(1,5,LoopFadeSeconds:.5) };
        e.SetClip(l.Id,2,clip); e.SetLayerTransition(l.Id,.5); var copy=ProjectStorage.CreateSnapshot(e.Project); ProjectStorage.Validate(copy,e.Limits);
        Assert.Equal(MixerProject.CurrentVersion,copy.Version); Assert.Equal(a.Follow,copy.Show.Cues[0].Follow); Assert.Equal(.5,copy.Layers[0].Clips[2]!.Playback.LoopFadeSeconds);
        e.Load(copy); Assert.False(e.FollowActive); Assert.Null(e.PreparedCue);
        copy.Version=12; ProjectStorage.Validate(copy,e.Limits); Assert.Null(copy.Show.Cues[0].Follow); Assert.Equal(0,copy.Layers[0].Clips[2]!.Playback.LoopFadeSeconds); Assert.Equal(.5,copy.Layers[0].TransitionSeconds);
    }
    [Theory] [InlineData(-.1,2,ClipPlayMode.Loop)] [InlineData(.05,2,ClipPlayMode.Loop)] [InlineData(1.1,2,ClipPlayMode.Loop)] [InlineData(.5,2,ClipPlayMode.OnceHold)] [InlineData(6,20,ClipPlayMode.Loop)]
    public void InvalidLoopOverlapDoesNotEditPlacement(double fade,double end,ClipPlayMode mode)
    {
        var e=new MixerEngine(); var l=e.Project.Layers[0]; var clip=new ClipDefinition { Kind=SourceKind.Video,Source="fixture.mp4" }; e.SetClip(l.Id,0,clip);
        Assert.False(e.SetClipPlayback(l.Id,clip.Id,new(0,end,mode,fade))); Assert.Equal(new(),clip.Playback);
        Assert.False(new ClipPlayback(0,null,LoopFadeSeconds:.5).IsValid);
    }
}
