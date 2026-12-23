using System.Net;
using VideoMixer.Core;
using VideoMixer.Network;
using Xunit;

namespace VideoMixer.Tests;

public sealed class NodeCueTests
{
    [Fact] public void ReadinessLostAtFinalCommitCannotBeReportedAsStarted()
    {
        var engine=new MixerEngine(); engine.SeedDemo(); var layer=engine.Project.Layers[0];
        var cue=new ShowCue(Guid.NewGuid(),"Final check","",[new(layer.Id,layer.Clips[1]!.Id)]); engine.SaveCue(cue); engine.PrepareCue(cue.Id);
        var checks=0; engine.CueReady=_=>++checks==1;
        Assert.False(engine.GoPreparedCueImmediately(engine.PreparedCue!)); Assert.Equal(0,layer.ActiveSlot); Assert.Null(engine.PreparedCue);
    }
    private sealed class Fixture : IAsyncDisposable
    {
        private readonly object _gate=new();
        public MixerEngine Engine { get; }=new();
        public NodeSession Session { get; }
        public NodeServer Server { get; }
        public NodeClient Client { get; private set; }=null!;
        public LayerState Layer=>Engine.Project.Layers[0];
        public ShowCue Cue { get; }
        public bool Ready=true,Open=true,DropGoReply;
        public string? OutputError;
        public int GoRequests;
        public Action? BeforeGo;
        public Fixture() {
            Engine.SeedDemo(); Engine.CueReady=_=>Ready;
            Cue=new(Guid.NewGuid(),"Incoming","",[new(Layer.Id,Layer.Clips[1]!.Id)]); Engine.SaveCue(Cue); Engine.ClearHistory();
            Session=new(Engine,"Fixture",()=>new(Open,640,360,60,OutputError));
            Server=new(IPAddress.Loopback,0,(command,token)=> {
                lock(_gate) {
                    token.ThrowIfCancellationRequested(); if(command.Action==NodeAction.CueGo)BeforeGo?.Invoke(); var reply=Session.Apply(command);
                    if(command.Action==NodeAction.CueGo) { GoRequests++; if(DropGoReply)throw new IOException("Lost acknowledgement fixture"); }
                    return Task.FromResult(reply);
                }
            },controllerLeft:()=> { lock(_gate)Session.ReleaseControllerCues(); return Task.CompletedTask; });
        }
        public async Task Connect()=>Client=await NodeClient.ConnectAsync(Server.Invitation("127.0.0.1"));
        public void Edit(Action action) { lock(_gate)action(); }
        public NodeReply Apply(NodeAction action,NodeCueRequest request,Guid? layout=null) {
            lock(_gate)return Session.Apply(new(1,action,layout??Session.Layout,Cue:request));
        }
        public NodeCueRequest Request()=>new(Guid.NewGuid(),Cue.Id);
        public async ValueTask DisposeAsync() { Client?.Dispose(); await Server.DisposeAsync(); Session.Dispose(); }
    }
    [Fact] public async Task PrepareIsRuntimeOnlyGoIsImmediateAndOneShotDespiteLocalQuantization()
    {
        await using var f=new Fixture(); f.Engine.SetLaunchQuantization(LaunchQuantization.Bar); f.Engine.ClearHistory();
        var before=f.Layer.ActiveClip; var revision=f.Layer.PlaybackRevision; var request=f.Request();
        Assert.True(f.Apply(NodeAction.CuePrepare,request).Accepted); Assert.Same(before,f.Layer.ActiveClip); Assert.Equal(revision,f.Layer.PlaybackRevision);
        Assert.Equal(NodeCuePhase.Ready,f.Session.Snapshot().Cues!.Preparation!.Phase);
        Assert.True(f.Apply(NodeAction.CueGo,request).Accepted); Assert.Same(f.Layer.Clips[1],f.Layer.ActiveClip); Assert.False(f.Engine.CueQueued);
        Assert.Empty(f.Engine.QueuedLaunches); Assert.Equal(0,f.Engine.UndoCount); var started=f.Layer.PlaybackRevision;
        Assert.False(f.Apply(NodeAction.CueGo,request).Accepted); Assert.False(f.Apply(NodeAction.CuePrepare,request).Accepted); Assert.Equal(started,f.Layer.PlaybackRevision);
        f.Session.ReleaseControllerCues(); Assert.Equal(started,f.Layer.PlaybackRevision);
    }
    [Theory] [InlineData(false,true)] [InlineData(true,false)]
    public async Task ReadinessRequiresHeldMediaAndOpenOutput(bool media,bool output)
    {
        await using var f=new Fixture { Ready=media,Open=output }; var request=f.Request();
        Assert.True(f.Apply(NodeAction.CuePrepare,request).Accepted); Assert.False(f.Apply(NodeAction.CueGo,request).Accepted); Assert.Equal(0,f.Layer.ActiveSlot);
        f.Ready=f.Open=true; f.OutputError="fixture error"; Assert.False(f.Apply(NodeAction.CueGo,request).Accepted);
        f.OutputError=null; Assert.True(f.Apply(NodeAction.CueGo,request).Accepted);
    }
    [Fact] public async Task ExistingLocalPreparationAndFollowAreNeverTakenOverOrCancelled()
    {
        await using var f=new Fixture(); f.Engine.PrepareCue(f.Cue.Id); var local=f.Engine.PreparedCue;
        var request=f.Request(); Assert.False(f.Apply(NodeAction.CuePrepare,request).Accepted); f.Session.ReleaseControllerCues(); Assert.Same(local,f.Engine.PreparedCue);
        f.Engine.CancelCue(); Assert.True(f.Apply(NodeAction.CuePrepare,request).Accepted);
        f.Engine.PrepareCue(f.Cue.Id); local=f.Engine.PreparedCue;
        Assert.False(f.Apply(NodeAction.CueGo,request).Accepted); Assert.Same(local,f.Engine.PreparedCue); f.Session.ReleaseControllerCues(); Assert.Same(local,f.Engine.PreparedCue);
        f.Engine.CancelCue(); f.Engine.SaveCue(f.Cue with { Follow=new(CueFollowMode.Jump,4,TargetId:f.Cue.Id) }); f.Engine.PrepareCue(f.Cue.Id); f.Engine.GoCue();
        Assert.True(f.Engine.FollowActive); Assert.False(f.Apply(NodeAction.CuePrepare,f.Request()).Accepted); Assert.True(f.Engine.FollowActive);
    }
    [Theory] [InlineData("move")] [InlineData("edit-undo")] [InlineData("pause-twice")] [InlineData("stop")] [InlineData("queue")] [InlineData("load")]
    public async Task LocalChangesInvalidatePermanentlyWithoutResurrectingPlayback(string change)
    {
        await using var f=new Fixture(); var request=f.Request(); var layout=f.Session.Layout;
        Assert.True(f.Apply(NodeAction.CuePrepare,request).Accepted);
        switch(change) {
            case "move": f.Engine.MoveClips(f.Layer.Id,[f.Layer.Clips[1]!.Id],f.Layer.Id,3); break;
            case "edit-undo": f.Engine.SaveCue(f.Cue with { Name="Changed" }); f.Engine.Undo(); break;
            case "pause-twice": f.Engine.Execute(new(ControlAction.PauseLayer,f.Layer.Id)); f.Engine.Execute(new(ControlAction.PauseLayer,f.Layer.Id)); break;
            case "stop": f.Engine.StopAll(); break;
            case "queue": f.Engine.SetLaunchQuantization(LaunchQuantization.Beat); f.Engine.Execute(new(ControlAction.LaunchClip,f.Layer.Id,2)); f.Engine.CancelQueuedLaunches(); break;
            case "load": f.Engine.Load(ProjectStorage.CreateSnapshot(f.Engine.Project)); break;
        }
        var revision=f.Layer.PlaybackRevision;
        Assert.False(f.Apply(NodeAction.CueGo,request,layout).Accepted); Assert.Equal(NodeCuePhase.Invalid,f.Session.Snapshot().Cues!.Preparation!.Phase);
        Assert.Null(f.Engine.PreparedCue); Assert.Equal(revision,f.Layer.PlaybackRevision);
        Assert.True(f.Apply(NodeAction.CueCancel,request,layout).Accepted); // Cleanup may cross a stale layout, never launches anything.
    }
    [Fact] public async Task WrongTicketVersionAndCueCannotLaunchOrCancelOwnedPreparation()
    {
        await using var f=new Fixture(); var request=f.Request(); Assert.False(f.Apply(NodeAction.CuePrepare,request with { Version=2 }).Accepted);
        Assert.False(f.Apply(NodeAction.CuePrepare,request with { CueId=Guid.NewGuid() }).Accepted);
        Assert.True(f.Apply(NodeAction.CuePrepare,request).Accepted); var plan=f.Engine.PreparedCue;
        Assert.False(f.Apply(NodeAction.CueCancel,f.Request()).Accepted); Assert.False(f.Apply(NodeAction.CueGo,request with { CueId=Guid.NewGuid() }).Accepted); Assert.Same(plan,f.Engine.PreparedCue);
        f.Engine.Execute(new(ControlAction.MasterOpacity),.3); f.Engine.Execute(new(ControlAction.LayerOpacity,f.Layer.Id),.4);
        Assert.True(f.Apply(NodeAction.CueGo,request).Accepted); Assert.Equal(.3,f.Engine.Project.MasterOpacity); Assert.Equal(.4,f.Layer.Opacity);
    }
    [Fact] public async Task TwoNodesWaitForAllReadyAndThenTransferOneExplicitGoEach()
    {
        await using var a=new Fixture(); await using var b=new Fixture { Ready=false }; await a.Connect(); await b.Connect();
        var group=new NodeCueGroup([new(a.Client,a.Cue.Id),new(b.Client,b.Cue.Id)]); await group.PrepareAsync();
        Assert.False(group.Ready); await group.GoAsync(); Assert.Equal(0,a.GoRequests); Assert.Equal(0,b.GoRequests);
        b.Edit(()=>b.Ready=true); await group.RefreshAsync(); Assert.True(group.Ready); await group.GoAsync();
        Assert.True(group.Finished); Assert.All(group.Participants,p=>Assert.Equal(NodeCueResult.Started,p.Result)); Assert.Equal(1,a.GoRequests); Assert.Equal(1,b.GoRequests);
        await group.GoAsync(); Assert.Equal(1,a.GoRequests); Assert.Equal(1,b.GoRequests);
    }
    [Fact] public async Task FreshBarrierRejectsChangedNodeBeforeAnyGoAndReleasesOtherPreparation()
    {
        await using var a=new Fixture(); await using var b=new Fixture(); await a.Connect(); await b.Connect();
        var group=new NodeCueGroup([new(a.Client,a.Cue.Id),new(b.Client,b.Cue.Id)]); await group.PrepareAsync(); Assert.True(group.Ready);
        b.Edit(()=>b.Engine.StopAll()); await group.GoAsync(); Assert.True(group.Finished);
        Assert.Equal(0,a.GoRequests); Assert.Equal(0,b.GoRequests); Assert.Null(a.Engine.PreparedCue); Assert.Null(b.Layer.ActiveClip); Assert.Equal(0,a.Layer.ActiveSlot);
    }
    [Fact] public async Task LostGoAcknowledgementIsUnconfirmedAndNeverReplayedOrRolledBack()
    {
        await using var a=new Fixture(); await using var b=new Fixture { DropGoReply=true }; await a.Connect(); await b.Connect();
        var group=new NodeCueGroup([new(a.Client,a.Cue.Id),new(b.Client,b.Cue.Id)]); await group.PrepareAsync(); await group.GoAsync();
        Assert.Equal(NodeCueResult.Started,group.Participants[0].Result); Assert.Equal(NodeCueResult.Unconfirmed,group.Participants[1].Result);
        Assert.Equal(1,a.Layer.ActiveSlot); Assert.Equal(1,b.Layer.ActiveSlot); await group.GoAsync(); await group.CancelAsync();
        Assert.Equal(1,a.GoRequests); Assert.Equal(1,b.GoRequests); Assert.Equal(1,b.Layer.ActiveSlot);
    }
    [Fact] public async Task RejectionAfterBarrierReportsPartialStartWithoutStoppingAcknowledgedNode()
    {
        await using var a=new Fixture(); await using var b=new Fixture(); await a.Connect(); await b.Connect();
        b.BeforeGo=()=>b.Engine.StopAll();
        var group=new NodeCueGroup([new(a.Client,a.Cue.Id),new(b.Client,b.Cue.Id)]); await group.PrepareAsync(); await group.GoAsync();
        Assert.Equal(NodeCueResult.Started,group.Participants[0].Result); Assert.Equal(NodeCueResult.Rejected,group.Participants[1].Result);
        Assert.Equal(1,a.Layer.ActiveSlot); Assert.Null(b.Layer.ActiveClip); Assert.Null(b.Engine.PreparedCue);
        await group.GoAsync(); Assert.Equal(1,b.GoRequests);
    }
    [Fact] public async Task FailedGroupPreparationReleasesOnlyItsOwnLease()
    {
        await using var a=new Fixture(); await using var b=new Fixture(); await a.Connect(); await b.Connect();
        b.Edit(()=>b.Engine.PrepareCue(b.Cue.Id)); var local=b.Engine.PreparedCue;
        var group=new NodeCueGroup([new(a.Client,a.Cue.Id),new(b.Client,b.Cue.Id)]); await group.PrepareAsync();
        Assert.True(group.Finished); Assert.Null(a.Engine.PreparedCue); Assert.Same(local,b.Engine.PreparedCue); Assert.Equal(0,a.GoRequests);
    }
    [Fact] public async Task SuccessfulRemoteGoFollowSurvivesControllerDisconnect()
    {
        await using var f=new Fixture(); f.Engine.SaveCue(f.Cue with { Follow=new(CueFollowMode.Jump,4,TargetId:f.Cue.Id) });
        await f.Connect(); var group=new NodeCueGroup([new(f.Client,f.Cue.Id)]); await group.PrepareAsync(); await group.GoAsync();
        Assert.True(f.Engine.FollowActive); f.Client.Dispose();
        for(var i=0;i<100 && f.Server.ControllerConnected;i++)await Task.Delay(20);
        Assert.False(f.Server.ControllerConnected); Assert.True(f.Engine.FollowActive); Assert.Equal(1,f.Layer.ActiveSlot);
    }
    [Fact] public async Task DisconnectReleasesPendingOnlyAndNewPairingNeverReplays()
    {
        await using var f=new Fixture(); await f.Connect(); var group=new NodeCueGroup([new(f.Client,f.Cue.Id)]); await group.PrepareAsync();
        f.Client.Dispose(); for(var i=0;i<100 && f.Server.ControllerConnected;i++)await Task.Delay(20);
        Assert.False(f.Server.ControllerConnected); Assert.Null(f.Engine.PreparedCue); Assert.Equal(0,f.Layer.ActiveSlot);
        await f.Connect(); Assert.Null(f.Client.State.Cues!.Preparation); Assert.Equal(0,f.GoRequests);
        await group.GoAsync(); Assert.Equal(0,f.GoRequests);
    }
    private sealed class Clock : TimeProvider { public long Seconds; public override long TimestampFrequency=>1; public override long GetTimestamp()=>Seconds; }
    [Fact] public async Task ExpiredAndCancelledGroupsNeverStartAndLeaveFadersUntouched()
    {
        await using var f=new Fixture(); await f.Connect(); var clock=new Clock(); var group=new NodeCueGroup([new(f.Client,f.Cue.Id)],clock);
        await group.PrepareAsync(); f.Edit(()=>f.Engine.Execute(new(ControlAction.MasterOpacity),.25)); clock.Seconds=121; await group.GoAsync();
        Assert.True(group.Finished); Assert.Null(f.Engine.PreparedCue); Assert.Equal(.25,f.Engine.Project.MasterOpacity); Assert.Equal(0,f.GoRequests);
        group=new([new(f.Client,f.Cue.Id)]); await group.PrepareAsync(); await group.CancelAsync(); Assert.Null(f.Engine.PreparedCue); Assert.Equal(0,f.Layer.ActiveSlot);
    }
    [Fact] public async Task UnsupportedMissingDuplicateAndExcessParticipantsFailBeforeSending()
    {
        await using var f=new Fixture(); await f.Connect();
        Assert.Throws<ArgumentException>(()=>new NodeCueGroup([]));
        Assert.Throws<ArgumentException>(()=>new NodeCueGroup([new(f.Client,Guid.NewGuid())]));
        Assert.Throws<ArgumentException>(()=>new NodeCueGroup([new(f.Client,f.Cue.Id),new(f.Client,f.Cue.Id)]));
        Assert.Throws<ArgumentException>(()=>new NodeCueGroup(Enumerable.Repeat(new NodeCueDestination(f.Client,f.Cue.Id),9)));
        Assert.Null(f.Engine.PreparedCue);
    }
}
