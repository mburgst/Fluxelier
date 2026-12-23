using System.Net;
using VideoMixer.Core;
using VideoMixer.Network;
using Xunit;

namespace VideoMixer.Tests;

public sealed class NodeMediaTimeTests
{
    private sealed class Clock : TimeProvider { public double Ms=100000; public override long TimestampFrequency=>1000000; public override long GetTimestamp()=>(long)(Ms*1000); }
    private sealed class SkewClock(Clock source,double offset,double rate=1) : TimeProvider {
        public double Rate=rate; public override long TimestampFrequency=>1000000; public override long GetTimestamp()=>(long)((source.Ms*Rate+offset)*1000);
    }
    private sealed class Node : IAsyncDisposable
    {
        private readonly object _gate=new();
        public MixerEngine Engine { get; }=new();
        public NodeSession Session { get; }
        public NodeServer Server { get; }
        public NodeClient Client { get; private set; }=null!;
        public ShowCue Cue { get; }
        public LayerState Layer=>Engine.Project.Layers[0];
        public bool Advertise=true,SourcesCurrent=true;
        public int Updates,Starts;
        public Node(TimeProvider clock) {
            Engine.SeedDemo(); Engine.CueReady=_=>true;
            Cue=new(Guid.NewGuid(),"Shared media fixture","",[new(Layer.Id,Layer.Clips[1]!.Id)]); Engine.SaveCue(Cue); Engine.ClearHistory();
            Session=new(Engine,"Shared fixture",()=>new(true,640,360,60),clock) {
                MediaTimeSourcesCurrent=(_,_)=>SourcesCurrent,MediaTimeStarted=(_,_)=>Starts++
            };
            Server=new(IPAddress.Loopback,0,(command,token)=> {
                lock(_gate) {
                    token.ThrowIfCancellationRequested(); if(command.Action==NodeAction.MediaTimeUpdate)Updates++;
                    var reply=Session.Apply(command);
                    return Task.FromResult(Advertise ? reply : reply with { State=reply.State! with { MediaTime=null } });
                }
            },controllerLeft:()=> { lock(_gate)Session.ReleaseControllerCues(); return Task.CompletedTask; });
        }
        public async Task Connect(TimeProvider clock)=>Client=await NodeClient.ConnectAsync(Server.Invitation("127.0.0.1"),clock:clock);
        public void Tick() { lock(_gate) { Session.AdvanceScheduledCues(); Session.AdvanceMediaTime(); } }
        public NodeReply Apply(NodeAction action,NodeMediaTimeRequest? request=null,Guid? sample=null) {
            lock(_gate)return Session.Apply(new(1,action,Session.Layout,MediaTime:request,Clock:sample is { } id ? new(id) : null));
        }
        public async ValueTask DisposeAsync() { Client?.Dispose(); await Server.DisposeAsync(); Session.Dispose(); }
    }
    private static async Task<NodeCueGroup> Start(Clock clock,params Node[] nodes)
    {
        foreach(var node in nodes)await node.Connect(clock);
        var group=new NodeCueGroup(nodes.Select(n=>new NodeCueDestination(n.Client,n.Cue.Id)),clock);
        await group.PrepareAsync(); await group.ScheduleAsync(2000,sharedMediaTime:true);
        Assert.All(group.Participants,p=>Assert.Equal(NodeCueResult.Scheduled,p.Result));
        clock.Ms=group.ControllerStartAtMs!.Value+10;
        foreach(var node in nodes)node.Tick();
        await group.RefreshAsync(); Assert.All(group.Participants,p=>Assert.Equal(NodeCueResult.Started,p.Result)); return group;
    }
    [Theory] [InlineData(.3)] [InlineData(-.3)]
    public void CorrectionsAreContinuousBoundedAndConverge(double initialError)
    {
        var clock=new Clock(); var media=new MediaTimeline(1,clock); var reference=1+initialError;
        for(var i=0;i<35;i++) {
            var before=media.Seconds; Assert.True(media.Correct(reference)); Assert.Equal(before,media.Seconds,9); Assert.InRange(media.Rate,.98,1.02);
            clock.Ms+=2000; reference+=2;
        }
        Assert.InRange(Math.Abs(reference-media.Seconds),0,.003); var at=media.Seconds;
        Assert.False(media.Correct(at+1)); Assert.False(media.Correct(double.NaN)); Assert.False(media.Correct(-1)); Assert.Equal(at,media.Seconds);
        media.FreeRun(); Assert.Equal(1,media.Rate); Assert.Equal(at,media.Seconds); clock.Ms+=1000; Assert.Equal(at+1,media.Seconds,8);
    }
    [Fact] public async Task IndependentClocksCorrectOngoingSkewWithoutPlaybackRevisionOrHistoryChanges()
    {
        var clock=new Clock(); var ca=new SkewClock(clock,4500); var cb=new SkewClock(clock,-7200);
        await using var a=new Node(ca); await using var b=new Node(cb); var group=await Start(clock,a,b);
        var beforeA=a.Layer.TimeSeconds; var beforeB=b.Layer.TimeSeconds;
        Assert.InRange(Math.Abs(beforeA-beforeB),0,.001);
        var revision=a.Layer.PlaybackRevision;
        for(var i=0;i<40;i++) {
            clock.Ms+=2000;
            a.Tick(); b.Tick(); await group.MaintainMediaTimeAsync();
        }
        Assert.Equal(1,a.Starts); Assert.Equal(1,b.Starts); Assert.Equal(revision,a.Layer.PlaybackRevision); Assert.Equal(0,a.Engine.UndoCount);
        Assert.True(a.Updates>=35); Assert.InRange(Math.Abs(a.Layer.TimeSeconds-b.Layer.TimeSeconds),0,.003);
        await group.ReleaseMediaTimeAsync(); Assert.Null(a.Layer.SharedMediaTime); Assert.NotNull(a.Layer.ActiveClip); Assert.Equal(revision,a.Layer.PlaybackRevision);
        var updates=a.Updates; clock.Ms+=3000; await group.MaintainMediaTimeAsync(); Assert.Equal(updates,a.Updates);
    }
    [Theory] [InlineData(1.001)] [InlineData(.999)]
    public async Task ClockRateErrorIsCorrectedWhileLocalMediaTimeNeverJumps(double rate)
    {
        var clock=new Clock(); await using var n=new Node(new SkewClock(clock,5000,rate)); var group=await Start(clock,n); var origin=group.ControllerStartAtMs!.Value;
        for(var i=0;i<60;i++) {
            clock.Ms+=2000; n.Tick(); var before=n.Layer.TimeSeconds; await group.MaintainMediaTimeAsync();
            Assert.Equal(before,n.Layer.TimeSeconds,8);
        }
        Assert.InRange(Math.Abs(n.Layer.TimeSeconds-(clock.Ms-origin)/1000),0,.009);
        Assert.True(n.Session.Snapshot().MediaTime!.Run!.Corrections>=55);
    }
    [Theory] [InlineData("ticket")] [InlineData("sample")] [InlineData("version")] [InlineData("uncertainty")] [InlineData("future")] [InlineData("nan")]
    public async Task InvalidUpdatesNeverChangeTimeline(string invalid)
    {
        var clock=new Clock(); await using var n=new Node(clock); var group=await Start(clock,n); var participant=group.Participants[0];
        var sample=Guid.NewGuid(); Assert.True(n.Apply(NodeAction.ClockProbe,sample:sample).Accepted);
        var request=new NodeMediaTimeRequest(participant.Request.Ticket,n.Cue.Id,sample,group.ControllerStartAtMs!.Value,1);
        request=invalid switch { "ticket"=>request with { Ticket=Guid.NewGuid() },"sample"=>request with { SampleId=Guid.NewGuid() },
            "version"=>request with { Version=2 },"uncertainty"=>request with { UncertaintyMs=26 },"future"=>request with { OriginMs=clock.Ms+1 },_=>request with { OriginMs=double.NaN } };
        var timeline=n.Layer.SharedMediaTime; Assert.False(n.Apply(NodeAction.MediaTimeUpdate,request).Accepted); Assert.Same(timeline,n.Layer.SharedMediaTime); Assert.Equal(0,timeline!.Corrections);
    }
    [Fact] public async Task ProbeIdsAreSingleUseAndLargeCorrectionReleasesWithoutSeekOrReplay()
    {
        var clock=new Clock(); await using var n=new Node(clock); var group=await Start(clock,n); var p=group.Participants[0];
        var sample=Guid.NewGuid(); n.Apply(NodeAction.ClockProbe,sample:sample);
        var request=new NodeMediaTimeRequest(p.Request.Ticket,n.Cue.Id,sample,group.ControllerStartAtMs!.Value,1);
        Assert.True(n.Apply(NodeAction.MediaTimeUpdate,request).Accepted); Assert.False(n.Apply(NodeAction.MediaTimeUpdate,request).Accepted);
        var rev=n.Layer.PlaybackRevision; sample=Guid.NewGuid(); n.Apply(NodeAction.ClockProbe,sample:sample);
        Assert.False(n.Apply(NodeAction.MediaTimeUpdate,request with { SampleId=sample,OriginMs=request.OriginMs-1000 }).Accepted);
        Assert.Null(n.Layer.SharedMediaTime); Assert.NotNull(n.Layer.ActiveClip); Assert.Equal(rev,n.Layer.PlaybackRevision);
        Assert.False(n.Apply(NodeAction.MediaTimeUpdate,request with { SampleId=sample }).Accepted);
    }
    [Theory] [InlineData("expiry")] [InlineData("source")] [InlineData("pause")] [InlineData("stop")] [InlineData("structure")] [InlineData("disconnect")]
    public async Task OwnershipChangesReleaseWithoutRearmingThroughUndo(string reason)
    {
        var clock=new Clock(); await using var n=new Node(clock); var group=await Start(clock,n); var rev=n.Layer.PlaybackRevision;
        clock.Ms+=6000; n.Tick(); Assert.Equal(NodeMediaTimePhase.Holdover,n.Session.Snapshot().MediaTime!.Run!.Phase);
        switch(reason) {
            case "expiry":clock.Ms+=10000;break;
            case "source":n.SourcesCurrent=false;clock.Ms+=600;break;
            case "pause":n.Engine.Execute(new(ControlAction.PauseLayer,n.Layer.Id));break;
            case "stop":n.Engine.StopAll();break;
            case "structure":n.Engine.RenameLayer(n.Layer.Id,"Changed");break;
            case "disconnect":n.Session.ReleaseControllerCues();break;
        }
        n.Tick(); Assert.Null(n.Layer.SharedMediaTime); Assert.Equal(NodeMediaTimePhase.Local,n.Session.Snapshot().MediaTime!.Run!.Phase);
        if(reason is not "stop")Assert.NotNull(n.Layer.ActiveClip);
        if(reason is "expiry" or "source" or "disconnect")Assert.Equal(rev,n.Layer.PlaybackRevision);
        n.Engine.Undo(); n.Tick(); Assert.Null(n.Layer.SharedMediaTime);
        await group.MaintainMediaTimeAsync(); Assert.Null(n.Layer.SharedMediaTime);
    }
    [Fact] public async Task OldNodesCannotSilentlyStartWithoutSharedTime()
    {
        var clock=new Clock(); await using var n=new Node(clock) { Advertise=false }; await n.Connect(clock);
        var group=new NodeCueGroup([new(n.Client,n.Cue.Id)],clock); await group.PrepareAsync(); await group.ScheduleAsync(2000,sharedMediaTime:true);
        Assert.True(group.Finished); Assert.False(group.Timed); Assert.Equal(0,n.Starts); Assert.Null(n.Engine.PreparedCue);
    }
    [Theory] [InlineData("follow")] [InlineData("fade")] [InlineData("beat")]
    public async Task IncompatibleCueTimingIsRejectedBeforeSharedCommit(string timing)
    {
        var clock=new Clock(); await using var n=new Node(clock);
        if(timing!="follow") n.Engine.SetClip(n.Layer.Id,1,new()
        {
            Kind=SourceKind.Video,Source="fixture.mkv",
            Playback=timing=="fade" ? new(0,4,ClipPlayMode.Loop,.5) : new(0,4,LoopBeats:4)
        });
        var cue=n.Cue with { Clips=[new(n.Layer.Id,n.Layer.Clips[1]!.Id)],Follow=timing=="follow" ? new(CueFollowMode.Next) : null };
        n.Engine.SaveCue(cue); await n.Connect(clock); var group=new NodeCueGroup([new(n.Client,cue.Id)],clock);
        await group.PrepareAsync(); await group.ScheduleAsync(2000,sharedMediaTime:true);
        Assert.True(group.Finished); Assert.Equal(0,n.Starts); Assert.Null(n.Engine.PreparedCue); Assert.Null(n.Layer.SharedMediaTime);
    }
    [Fact] public async Task LiveFadersDoNotReleaseButChangedPreparedPlansDoNotResurrectTracking()
    {
        var clock=new Clock(); await using var n=new Node(clock); await Start(clock,n); var time=n.Layer.SharedMediaTime;
        n.Engine.Execute(new(ControlAction.MasterOpacity),.4); n.Engine.Execute(new(ControlAction.LayerOpacity,n.Layer.Id),.3);
        Assert.Same(time,n.Layer.SharedMediaTime); Assert.Equal(0,n.Engine.UndoCount);
        n.Engine.SaveCue(n.Cue with { Name="Edited" }); Assert.Null(n.Layer.SharedMediaTime); n.Engine.Undo(); Assert.Null(n.Layer.SharedMediaTime);
    }
}
