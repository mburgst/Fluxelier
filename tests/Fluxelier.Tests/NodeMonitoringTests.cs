using System.Diagnostics;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using Fluxelier.Core;
using Fluxelier.Network;
using Xunit;

namespace Fluxelier.Tests;

public sealed class NodeMonitoringTests
{
    private sealed class Clock : TimeProvider
    {
        public long Now;
        public override long TimestampFrequency=>1000;
        public override long GetTimestamp()=>Now;
    }
    [Fact] public async Task PreviewAndChunkAcknowledgementsDoNotRefreshOldControlStatus()
    {
        var engine=new MixerEngine(); using var session=new NodeSession(engine,"Status age",()=>new(true,640,360,60)) { MonitorCapability=()=>new(true) };
        var clock=new Clock(); var output=Guid.NewGuid();
        await using var server=new NodeServer(IPAddress.Loopback,0,(cmd,_)=>Task.FromResult(cmd.Action==NodeAction.DeployChunk ? new NodeReply(cmd.Sequence,true,null,null) : session.Apply(cmd)),
            monitor:(req,_)=>Task.FromResult(new NodeMonitorReply(req.Sequence,true,null,new(session.Id,req.Layout,output,1,req.Width,req.Height,new byte[req.Width*req.Height*3]))));
        using var client=await NodeClient.ConnectAsync(server.Invitation("127.0.0.1"),clock:clock);
        using var monitor=await client.OpenMonitorAsync(); clock.Now=5000;
        Assert.True((await monitor.PollAsync(output)).Accepted); Assert.Equal(5000,client.StatusAgeMs);
        Assert.True((await client.SendAsync(NodeAction.DeployChunk)).Accepted); Assert.Equal(5000,client.StatusAgeMs);
        Assert.Equal(NodeCondition.NoAnswer,NodeMonitoring.Condition(client.State,true,client.StatusAgeMs));
        Assert.True((await client.SendAsync(NodeAction.Status)).Accepted); Assert.Equal(0,client.StatusAgeMs);
    }
    private sealed class Node : IAsyncDisposable
    {
        private readonly object _gate=new();
        public MixerEngine Engine { get; }=new();
        public NodeSession Session { get; }
        public NodeServer Server { get; }
        public NodeClient Client { get; private set; }=null!;
        public Guid Output { get; }=Guid.NewGuid();
        public bool Allowed=true,Advertise=true,InvalidFrame;
        public int Captures;
        public TaskCompletionSource Entered=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource? Hold;
        public Node() {
            Engine.SeedDemo(); Engine.ClearHistory(); Session=new(Engine,"Monitor fixture",()=>new(true,640,360,60)) { MonitorCapability=()=>Advertise ? new(Allowed) : null };
            Server=new(IPAddress.Loopback,0,(cmd,token)=> { lock(_gate) { token.ThrowIfCancellationRequested(); return Task.FromResult(Session.Apply(cmd)); } },
                controllerLeft:()=> { lock(_gate)Session.ReleaseControllerCues(); return Task.CompletedTask; },monitor:async(req,token)=> {
                    Interlocked.Increment(ref Captures); Entered.TrySetResult(); if(Hold is not null)await Hold.Task.WaitAsync(token);
                    return new(req.Sequence,true,null,new(Session.Id,req.Layout,req.Output,Captures,req.Width,req.Height,new byte[InvalidFrame ? 1 : req.Width*req.Height*3]));
                });
        }
        public async Task Connect()=>Client=await NodeClient.ConnectAsync(Server.Invitation("127.0.0.1"));
        public void Edit(Action edit) { lock(_gate)edit(); }
        public async ValueTask DisposeAsync() { Hold?.TrySetResult(); Client?.Dispose(); await Server.DisposeAsync(); Session.Dispose(); }
    }
    private static async Task<(TcpClient Socket,SslStream Tls,NodeMonitorReply Reply)> Raw(Node node,Guid ticket,string? key=null)
    {
        var invitation=node.Server.Invitation("127.0.0.1"); var socket=new TcpClient(); await socket.ConnectAsync(invitation.Host,invitation.Port);
        var tls=new SslStream(socket.GetStream(),false,(_,_,_,_)=>true); await tls.AuthenticateAsClientAsync(invitation.Host);
        await NodeWire.Write(tls,new NodeHello(1,key??invitation.Key,ticket),CancellationToken.None);
        return(socket,tls,await NodeWire.Read<NodeMonitorReply>(tls,CancellationToken.None));
    }
    [Fact] public async Task BlockedPreviewDoesNotQueueControlOrChangePlaybackAndClosingItKeepsControl()
    {
        await using var node=new Node { Hold=new(TaskCreationOptions.RunContinuationsAsynchronously) }; await node.Connect();
        using var monitor=await node.Client.OpenMonitorAsync(); var revision=node.Engine.Project.Layers[0].PlaybackRevision;
        var frame=monitor.PollAsync(node.Output); await node.Entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        var control=await node.Client.SendAsync(NodeAction.Master,value:.35).WaitAsync(TimeSpan.FromSeconds(1));
        Assert.True(control.Accepted); Assert.False(frame.IsCompleted); Assert.Equal(.35,node.Engine.Project.MasterOpacity);
        node.Hold.TrySetResult(); var received=await frame; Assert.True(received.Accepted); Assert.Equal(43200,received.Frame!.Rgb.Length);
        Assert.Equal(revision,node.Engine.Project.Layers[0].PlaybackRevision); Assert.Equal(0,node.Engine.UndoCount);
        monitor.Dispose(); Assert.True((await node.Client.SendAsync(NodeAction.Blackout,value:1)).Accepted); Assert.True(node.Client.Connected);
    }
    [Theory] [InlineData(false)] [InlineData(true)]
    public async Task MissingCapabilityOrHostPermissionDoesNotExposeImages(bool old)
    {
        await using var node=new Node { Allowed=false,Advertise=!old }; await node.Connect();
        Assert.Null(node.Client.State.Monitor?.Ticket); await Assert.ThrowsAsync<InvalidOperationException>(()=>node.Client.OpenMonitorAsync());
        Assert.Equal(0,node.Captures); Assert.True((await node.Client.SendAsync(NodeAction.Master,value:.4)).Accepted);
    }
    [Theory] [InlineData("ticket")] [InlineData("key")] [InlineData("second")]
    public async Task MonitorAuthenticationAndOneConnectionLimit(string kind)
    {
        await using var node=new Node(); await node.Connect(); using var first=kind=="second" ? await node.Client.OpenMonitorAsync() : null;
        var raw=await Raw(node,kind=="ticket" ? Guid.NewGuid() : node.Client.State.Monitor!.Ticket!.Value,kind=="key" ? new string('0',64) : null);
        using(raw.Socket)using(raw.Tls)Assert.False(raw.Reply.Accepted);
        Assert.True((await node.Client.SendAsync(NodeAction.Status)).Accepted); Assert.Equal(0,node.Captures);
    }
    [Theory] [InlineData("version")] [InlineData("dimensions")] [InlineData("sequence")] [InlineData("control")]
    public async Task InvalidMonitorRequestsCannotInvokeControl(string kind)
    {
        await using var node=new Node(); await node.Connect(); var raw=await Raw(node,node.Client.State.Monitor!.Ticket!.Value);
        using(raw.Socket)using(raw.Tls) {
            Assert.True(raw.Reply.Accepted); var token=CancellationToken.None;
            if(kind=="control")await NodeWire.Write(raw.Tls,new NodeCommand(1,NodeAction.StopAll,node.Session.Layout),token);
            else {
                var request=new NodeMonitorRequest(1,node.Session.Layout,node.Output);
                request=kind switch { "version"=>request with { Version=2 },"dimensions"=>request with { Width=10000 },_=>request with { Sequence=2 } };
                await NodeWire.Write(raw.Tls,request,token);
            }
            Assert.False((await NodeWire.Read<NodeMonitorReply>(raw.Tls,token)).Accepted);
        }
        Assert.Equal(0,node.Captures); Assert.NotNull(node.Engine.Project.Layers[0].ActiveClip); Assert.True((await node.Client.SendAsync(NodeAction.Status)).Accepted);
    }
    [Theory] [InlineData(false)] [InlineData(true)]
    public async Task RevokedPermissionOrLayoutDiscardsInFlightImage(bool layout)
    {
        await using var node=new Node { Hold=new(TaskCreationOptions.RunContinuationsAsynchronously) }; await node.Connect(); using var monitor=await node.Client.OpenMonitorAsync();
        var frame=monitor.PollAsync(node.Output); await node.Entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        node.Edit(()=> { if(layout)node.Engine.RenameLayer(node.Engine.Project.Layers[0].Id,"Changed"); else node.Allowed=false; });
        node.Hold.TrySetResult(); var result=await frame; Assert.False(result.Accepted); Assert.Null(result.Frame); Assert.True(node.Client.Connected);
    }
    [Fact] public async Task DisconnectRevokesOldTicketAndCancelsCaptureWithoutStoppingLocalOutput()
    {
        await using var node=new Node { Hold=new(TaskCreationOptions.RunContinuationsAsynchronously) }; await node.Connect(); var ticket=node.Client.State.Monitor!.Ticket!.Value;
        using var monitor=await node.Client.OpenMonitorAsync(); var frame=monitor.PollAsync(node.Output); await node.Entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        node.Client.Dispose(); await Assert.ThrowsAnyAsync<Exception>(()=>frame);
        for(var i=0;i<100 && node.Server.ControllerConnected;i++)await Task.Delay(10);
        Assert.False(node.Server.ControllerConnected); Assert.NotNull(node.Engine.Project.Layers[0].ActiveClip);
        await node.Connect(); Assert.NotEqual(ticket,node.Client.State.Monitor!.Ticket);
        var raw=await Raw(node,ticket); using(raw.Socket)using(raw.Tls)Assert.False(raw.Reply.Accepted);
    }
    [Fact] public async Task MalformedFrameStopsOnlyMonitorAndRequestsAreRateBounded()
    {
        await using var node=new Node(); await node.Connect(); using var monitor=await node.Client.OpenMonitorAsync();
        var first=await monitor.PollAsync(node.Output,320,180); Assert.Equal(172800,first.Frame!.Rgb.Length);
        var timer=Stopwatch.StartNew(); Assert.True((await monitor.PollAsync(node.Output,320,180)).Accepted); Assert.True(timer.ElapsedMilliseconds>=400);
        node.InvalidFrame=true; await Assert.ThrowsAnyAsync<IOException>(()=>monitor.PollAsync(node.Output)); Assert.True(node.Client.Connected);
        Assert.True((await node.Client.SendAsync(NodeAction.Master,value:.7)).Accepted);
    }
    [Fact] public void ConditionNamesTheMostImportantProblemFirst()
    {
        var engine=new MixerEngine(); using var session=new NodeSession(engine,"Health",()=>new(true,640,360,60));
        var output=new NodeRenderStatus(Guid.NewGuid(),null,"Program",640,360,100,20,60,2,3,2);
        var state=session.Snapshot() with { Health=new([output],[]) };
        NodeCondition Of(NodeState value,bool connected=true,double age=0)=>NodeMonitoring.Condition(value,connected,age);
        Assert.Equal(NodeCondition.Running,Of(state,age:100)); Assert.Equal(NodeCondition.Offline,Of(state,connected:false,age:100));
        Assert.Equal(NodeCondition.NoAnswer,Of(state,age:3001)); Assert.Equal(NodeCondition.NoOutput,Of(state with { Health=new([],[]) }));
        Assert.Equal(NodeCondition.Stalled,Of(state with { Health=new([output with { FrameAgeMs=3000 }],[]) }));
        Assert.Equal(NodeCondition.Error,Of(state with { Health=new([output],[new("L","C",3,false,false,null,0,"Decode failed")]) }));
        Assert.Equal(NodeCondition.Slow,Of(state with { Health=new([output with { Fps=12 }],[]) }));
        Assert.Equal(NodeCondition.Blackout,Of(state with { Blackout=true }));
        var run=new NodeMediaTimeState(Guid.NewGuid(),Guid.NewGuid(),NodeMediaTimePhase.Holdover,1,1,0,null,6000,2,"");
        Assert.Equal(NodeCondition.MediaTime,Of(state with { MediaTime=new(run) }));
        Assert.Equal(NodeCondition.MediaTime,Of(state with { MediaTime=new(run with { Phase=NodeMediaTimePhase.Tracking,FrameErrorSeconds=.4 }) }));
    }
}
