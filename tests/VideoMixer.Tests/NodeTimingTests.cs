using System.Net;
using VideoMixer.Core;
using VideoMixer.Network;
using Xunit;

namespace VideoMixer.Tests;

public sealed class NodeTimingTests
{
    private sealed class Clock : TimeProvider { public double Ms=100000; public override long TimestampFrequency=>1000; public override long GetTimestamp()=>(long)Ms; }
    private sealed class OffsetClock(Clock source,double offset) : TimeProvider {
        public double Offset=offset; public override long TimestampFrequency=>1000; public override long GetTimestamp()=>(long)(source.Ms+Offset);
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
        public bool Ready=true,AdvertiseTiming=true,DropCommit;
        public int Arms,Commits,Probes;
        public Action<NodeCommand>? Before,After;
        public Node(TimeProvider clock) {
            Engine.SeedDemo(); Engine.CueReady=_=>Ready;
            Cue=new(Guid.NewGuid(),"Scheduled fixture","",[new(Layer.Id,Layer.Clips[1]!.Id)]); Engine.SaveCue(Cue); Engine.ClearHistory();
            Session=new(Engine,"Timing fixture",()=>new(true,640,360,60),clock);
            Server=new(IPAddress.Loopback,0,(command,token)=> {
                lock(_gate) {
                    token.ThrowIfCancellationRequested();
                    if(command.Action==NodeAction.CueArm)Arms++;
                    if(command.Action==NodeAction.CueCommit)Commits++;
                    if(command.Action==NodeAction.ClockProbe)Probes++;
                    Before?.Invoke(command); var reply=Session.Apply(command); After?.Invoke(command);
                    if(command.Action==NodeAction.CueCommit && DropCommit)throw new IOException("Lost commit reply fixture");
                    return Task.FromResult(AdvertiseTiming ? reply : reply with { State=reply.State! with { Timing=null } });
                }
            },controllerLeft:()=> { lock(_gate)Session.ReleaseControllerCues(); return Task.CompletedTask; });
        }
        public async Task Connect(TimeProvider clock)=>Client=await NodeClient.ConnectAsync(Server.Invitation("127.0.0.1"),clock:clock);
        public void Tick() { lock(_gate)Session.AdvanceScheduledCues(); }
        public NodeReply Apply(NodeAction action,NodeCueRequest? request=null,Guid? sample=null) {
            lock(_gate)return Session.Apply(new(1,action,Session.Layout,Cue:request,Clock:sample is { } id ? new(id) : null));
        }
        public NodeCueRequest Prepare(double nodeNow,double lead=2000) {
            var sample=Guid.NewGuid(); Assert.True(Apply(NodeAction.ClockProbe,sample:sample).Accepted);
            var request=new NodeCueRequest(Guid.NewGuid(),Cue.Id); Assert.True(Apply(NodeAction.CuePrepare,request).Accepted);
            return request with { Schedule=new(sample,nodeNow+lead,1) };
        }
        public async ValueTask DisposeAsync() { Client?.Dispose(); await Server.DisposeAsync(); Session.Dispose(); }
    }
    private static NodeClockSample Sample(double sent,double offset,double outbound=4,double inbound=4,double processing=2)=>
        new(Guid.NewGuid(),sent,sent+outbound+offset,sent+outbound+offset+processing,sent+outbound+processing+inbound);

    [Theory] [InlineData(5000)] [InlineData(-5000)]
    public void FourTimestampsExcludeServerProcessingAndBoundAsymmetricUncertainty(double offset)
    {
        var samples=Enumerable.Range(0,5).Select(i=>Sample(1000+i*30,offset,3,7,20)).ToArray();
        var estimate=NodeClockEstimate.FromSamples(Guid.NewGuid(),samples)!;
        Assert.Equal(10,estimate.RoundTripMs); Assert.Equal(offset-2,estimate.OffsetMs); Assert.True(Math.Abs(estimate.OffsetMs-offset)<=estimate.UncertaintyMs);
        Assert.True(estimate.Usable(estimate.MeasuredAtMs+14000)); Assert.False(estimate.Usable(estimate.MeasuredAtMs+15001)); Assert.False(estimate.Usable(estimate.MeasuredAtMs-1));
    }
    [Fact] public void EstimatorRejectsMalformedUnstableAndOverBudgetSamplesButToleratesSlowOutliers()
    {
        var good=Enumerable.Range(0,5).Select(i=>Sample(1000+i*200,300)).ToArray();
        var slow=good.ToArray(); slow[0]=Sample(1000,300,100,100); Assert.NotNull(NodeClockEstimate.FromSamples(Guid.NewGuid(),slow));
        Assert.Null(NodeClockEstimate.FromSamples(Guid.NewGuid(),[good[0],good[1]]));
        Assert.Null(NodeClockEstimate.FromSamples(Guid.NewGuid(),[good[0],good[0],good[0]]));
        Assert.Null(NodeClockEstimate.FromSamples(Guid.NewGuid(),good.Select(s=>s with { NodeReceivedMs=double.NaN }).ToArray()));
        Assert.Null(NodeClockEstimate.FromSamples(Guid.NewGuid(),good.Select(s=>s with { ReceivedMs=s.SentMs-1 }).ToArray()));
        Assert.Null(NodeClockEstimate.FromSamples(Guid.NewGuid(),good.Select(s=>s with { NodeSentMs=s.NodeReceivedMs-1 }).ToArray()));
        var unstable=good.ToArray(); unstable[2]=Sample(1400,330); Assert.Null(NodeClockEstimate.FromSamples(Guid.NewGuid(),unstable));
        Assert.Null(NodeClockEstimate.FromSamples(Guid.NewGuid(),Enumerable.Range(0,5).Select(i=>Sample(1000+i*200,300,30,30)).ToArray()));
    }
    [Fact] public async Task DifferentNodeClocksResolveToOneControllerDeadlineAndStartOnceOnOwnerTick()
    {
        var clock=new Clock(); await using var a=new Node(new OffsetClock(clock,4500)); await using var b=new Node(new OffsetClock(clock,-7200));
        await a.Connect(clock); await b.Connect(clock); a.Engine.SetLaunchQuantization(LaunchQuantization.Bar); a.Engine.ClearHistory();
        var group=new NodeCueGroup([new(a.Client,a.Cue.Id),new(b.Client,b.Cue.Id)],clock); await group.PrepareAsync(); await group.ScheduleAsync(2000);
        Assert.False(group.Finished); Assert.All(group.Participants,p=>Assert.Equal(NodeCueResult.Scheduled,p.Result));
        Assert.Equal(4500,group.Participants[0].ClockEstimate!.OffsetMs); Assert.Equal(-7200,group.Participants[1].ClockEstimate!.OffsetMs);
        Assert.Equal(5,a.Probes); Assert.Equal(5,b.Probes); Assert.Equal(0,a.Layer.ActiveSlot); Assert.Equal(0,b.Layer.ActiveSlot);
        clock.Ms=group.ControllerStartAtMs!.Value-1; a.Tick(); b.Tick(); Assert.Equal(0,a.Layer.ActiveSlot);
        clock.Ms++; a.Tick(); b.Tick(); await group.RefreshAsync();
        Assert.True(group.Finished); Assert.All(group.Participants,p=> { Assert.Equal(NodeCueResult.Started,p.Result); Assert.Equal(p.TimingResult!.StartAtMs,p.TimingResult.ActualStartMs); });
        Assert.Equal(1,a.Layer.ActiveSlot); Assert.Equal(1,b.Layer.ActiveSlot); Assert.False(a.Engine.CueQueued); Assert.Equal(0,a.Engine.UndoCount);
        var revision=a.Layer.PlaybackRevision; await group.ScheduleAsync(); await group.GoAsync(); a.Tick(); Assert.Equal(1,a.Commits); Assert.Equal(revision,a.Layer.PlaybackRevision);
    }
    [Theory] [InlineData("unknown")] [InlineData("expired")] [InlineData("early")] [InlineData("far")] [InlineData("nan")] [InlineData("uncertain")] [InlineData("version")]
    public async Task InvalidClockProofOrScheduleCannotArm(string invalid)
    {
        var clock=new Clock(); await using var n=new Node(clock); var request=n.Prepare(clock.Ms); var schedule=request.Schedule!;
        schedule=invalid switch {
            "unknown"=>schedule with { SampleId=Guid.NewGuid() },"early"=>schedule with { StartAtMs=clock.Ms+100 },"far"=>schedule with { StartAtMs=clock.Ms+11000 },
            "nan"=>schedule with { StartAtMs=double.NaN },"uncertain"=>schedule with { UncertaintyMs=26 },"version"=>schedule with { Version=2 },_=>schedule
        };
        if(invalid=="expired") { clock.Ms+=16000; schedule=schedule with { StartAtMs=clock.Ms+2000 }; }
        Assert.False(n.Apply(NodeAction.CueArm,request with { Schedule=schedule }).Accepted); Assert.Equal(0,n.Layer.ActiveSlot);
    }
    [Fact] public async Task ArmNeedsMatchingTimelyCommitAndExpiresWithoutStarting()
    {
        var clock=new Clock(); await using var n=new Node(clock); var request=n.Prepare(clock.Ms);
        Assert.False(n.Apply(NodeAction.CueCommit,request).Accepted); Assert.True(n.Apply(NodeAction.CueArm,request).Accepted);
        Assert.False(n.Apply(NodeAction.CueArm,request).Accepted); Assert.False(n.Apply(NodeAction.CueGo,request with { Schedule=null }).Accepted);
        Assert.False(n.Apply(NodeAction.CueCommit,request with { Schedule=request.Schedule! with { StartAtMs=request.Schedule.StartAtMs+10 } }).Accepted);
        clock.Ms+=1800; Assert.False(n.Apply(NodeAction.CueCommit,request).Accepted); n.Tick();
        Assert.Equal(NodeCuePhase.Missed,n.Session.Snapshot().Cues!.Preparation!.Phase); Assert.Null(n.Engine.PreparedCue); Assert.Equal(0,n.Layer.ActiveSlot);
        clock.Ms+=10000; n.Tick(); Assert.Equal(0,n.Layer.ActiveSlot);
    }
    [Theory] [InlineData("late")] [InlineData("backward")] [InlineData("media")] [InlineData("edit-undo")] [InlineData("stop")] [InlineData("disconnect")] [InlineData("cancel-queued")]
    public async Task CommittedDeadlineCannotSurviveStalenessOrBeCaughtUpLater(string change)
    {
        var clock=new Clock(); await using var n=new Node(clock); var request=n.Prepare(clock.Ms);
        Assert.True(n.Apply(NodeAction.CueArm,request).Accepted); Assert.True(n.Apply(NodeAction.CueCommit,request).Accepted);
        Assert.False(n.Apply(NodeAction.CueCommit,request).Accepted);
        switch(change) {
            case "late": clock.Ms+=2101; break;
            case "backward": clock.Ms--; break;
            case "media": n.Ready=false; clock.Ms+=2000; break;
            case "edit-undo": n.Engine.SaveCue(n.Cue with { Name="edited" }); n.Engine.Undo(); clock.Ms+=2000; break;
            case "stop": n.Engine.StopAll(); clock.Ms+=2000; break;
            case "disconnect": n.Session.ReleaseControllerCues(); clock.Ms+=2000; break;
            case "cancel-queued": n.Engine.CancelQueuedLaunches(); clock.Ms+=2000; break;
        }
        n.Tick(); Assert.NotEqual(1,n.Layer.ActiveSlot); Assert.Null(n.Engine.PreparedCue);
        n.Ready=true; clock.Ms=120000; n.Tick(); Assert.NotEqual(1,n.Layer.ActiveSlot);
    }
    [Fact] public async Task LocalBusyNodeAndClockDiscontinuityPreventAllCommitRequests()
    {
        var clock=new Clock(); var other=new OffsetClock(clock,1000); await using var a=new Node(clock); await using var b=new Node(other);
        await a.Connect(clock); await b.Connect(clock); var group=new NodeCueGroup([new(a.Client,a.Cue.Id),new(b.Client,b.Cue.Id)],clock);
        await group.PrepareAsync(); b.Before=c=> { if(c.Action==NodeAction.ClockProbe && b.Probes==3)other.Offset+=100; };
        await group.ScheduleAsync(); Assert.True(group.Finished); Assert.Equal(0,a.Arms); Assert.Equal(0,b.Commits); Assert.Null(a.Engine.PreparedCue);
        b.Before=c=> { if(c.Action==NodeAction.CueArm)b.Engine.StopAll(); }; group=new([new(a.Client,a.Cue.Id),new(b.Client,b.Cue.Id)],clock);
        await group.PrepareAsync(); await group.ScheduleAsync(); Assert.True(group.Finished); Assert.Equal(0,a.Commits); Assert.Equal(0,b.Commits);
        clock.Ms+=4000; a.Tick(); b.Tick(); Assert.Equal(0,a.Layer.ActiveSlot); Assert.Null(b.Layer.ActiveClip);
    }
    [Fact] public async Task CommitFailureCancelsOtherPendingNodesWithoutAReplay()
    {
        var clock=new Clock(); await using var a=new Node(clock); await using var b=new Node(clock) { DropCommit=true };
        await a.Connect(clock); await b.Connect(clock); var group=new NodeCueGroup([new(a.Client,a.Cue.Id),new(b.Client,b.Cue.Id)],clock);
        await group.PrepareAsync(); await group.ScheduleAsync(); Assert.True(group.Finished);
        Assert.Equal(NodeCueResult.Cancelled,group.Participants[0].Result); Assert.Equal(NodeCueResult.Unconfirmed,group.Participants[1].Result);
        for(var i=0;i<100 && b.Server.ControllerConnected;i++)await Task.Delay(20);
        clock.Ms+=4000; a.Tick(); b.Tick(); Assert.Equal(0,a.Layer.ActiveSlot); Assert.Equal(0,b.Layer.ActiveSlot);
        await group.ScheduleAsync(); Assert.Equal(1,a.Commits); Assert.Equal(1,b.Commits);
    }
    [Fact] public async Task CancelAfterActualStartReportsStartedAndDoesNotStopPlayback()
    {
        var clock=new Clock(); await using var n=new Node(clock); await n.Connect(clock);
        var group=new NodeCueGroup([new(n.Client,n.Cue.Id)],clock); await group.PrepareAsync(); await group.ScheduleAsync(2000);
        clock.Ms+=2008; n.Tick(); var revision=n.Layer.PlaybackRevision; await group.CancelAsync();
        Assert.Equal(NodeCueResult.Started,group.Participants[0].Result); Assert.Equal(8,group.Participants[0].TimingResult!.ActualStartMs-group.Participants[0].TimingResult!.StartAtMs);
        Assert.Equal(1,n.Layer.ActiveSlot); Assert.Equal(revision,n.Layer.PlaybackRevision);
    }
    [Fact] public async Task LostCommitReplyAfterExecutionRemainsUnconfirmedAndNeverRollsBackTheStart()
    {
        var clock=new Clock(); await using var n=new Node(clock) { DropCommit=true }; await n.Connect(clock);
        n.After=command=> { if(command.Action==NodeAction.CueCommit) { clock.Ms=command.Cue!.Schedule!.StartAtMs+5; n.Session.AdvanceScheduledCues(); } };
        var group=new NodeCueGroup([new(n.Client,n.Cue.Id)],clock); await group.PrepareAsync(); await group.ScheduleAsync(2000);
        Assert.True(group.Finished); Assert.Equal(NodeCueResult.Unconfirmed,group.Participants[0].Result); Assert.Equal(1,n.Layer.ActiveSlot);
        var revision=n.Layer.PlaybackRevision; await group.ScheduleAsync(); await group.CancelAsync(); Assert.Equal(1,n.Commits); Assert.Equal(revision,n.Layer.PlaybackRevision);
    }
    [Fact] public async Task OlderNodeNeverSilentlyFallsBackToImmediateGo()
    {
        var clock=new Clock(); await using var n=new Node(clock) { AdvertiseTiming=false }; await n.Connect(clock);
        var group=new NodeCueGroup([new(n.Client,n.Cue.Id)],clock); await group.PrepareAsync(); await group.ScheduleAsync();
        Assert.True(group.Finished); Assert.Equal(0,n.Probes); Assert.Equal(0,n.Arms); Assert.Equal(0,n.Layer.ActiveSlot);
    }
    [Fact] public async Task RealMonotonicLoopbackSamplesAreFreshAndConnectionOwned()
    {
        await using var n=new Node(TimeProvider.System); await n.Connect(TimeProvider.System);
        var estimate=await n.Client.MeasureClockAsync(); Assert.NotNull(estimate); Assert.True(estimate.Usable(n.Client.ClockNowMs));
        Assert.True(Math.Abs(estimate.OffsetMs)<=estimate.UncertaintyMs); n.Client.Dispose(); Assert.Null(n.Client.ClockEstimate);
        for(var i=0;i<100 && n.Server.ControllerConnected;i++)await Task.Delay(20);
        await n.Connect(TimeProvider.System); var request=new NodeCueRequest(Guid.NewGuid(),n.Cue.Id);
        Assert.True((await n.Client.CueAsync(NodeAction.CuePrepare,request,n.Client.State.Layout)).Accepted);
        Assert.False((await n.Client.CueAsync(NodeAction.CueArm,request with { Schedule=new(estimate.SampleId,n.Client.ClockNowMs+2000,2) },n.Client.State.Layout)).Accepted);
    }
}
