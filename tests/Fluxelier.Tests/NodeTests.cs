using System.Buffers.Binary;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using Fluxelier.Core;
using Fluxelier.Network;
using Xunit;

namespace Fluxelier.Tests;

public sealed class NodeTests
{
    [Fact]
    public void InvitationsRequireAnExplicitEndpointSecretAndCertificatePin()
    {
        var invitation = new NodeInvitation("127.0.0.1",45777,new('A',64),new('B',64));
        Assert.Equal(invitation,NodeInvitation.Parse(invitation.ToString()));
        foreach (var bad in new[] { "http://localhost", "vmix://host:0/key/pin", "vmix://user@host:44/"+new string('A',64)+"/"+new string('B',64),
            invitation+"?file=anything",invitation+"#fragment",invitation.ToString().Replace('B','Z'),"vmix://host:44/key/pin" })
            Assert.Throws<FormatException>(() => NodeInvitation.Parse(bad));
    }
    [Fact]
    public void CommandsValidateStableTargetsRejectChangedLayoutsAndDoNotCreateHistory()
    {
        var engine = new MixerEngine(); engine.SeedDemo(); using var session = Session(engine,"Middle");
        var layer = engine.Project.Layers[0]; var original = layer.ActiveClip; var revision = layer.PlaybackRevision; var layout = session.Layout;
        Assert.True(session.Apply(new(1,NodeAction.Master,layout,Value:.4)).Accepted);
        Assert.Equal(.4,engine.Project.MasterOpacity); Assert.Same(original,layer.ActiveClip); Assert.Equal(revision,layer.PlaybackRevision);
        Assert.False(session.Apply(new(2,NodeAction.Master,layout,Value:double.NaN)).Accepted);
        Assert.False(session.Apply(new(3,NodeAction.LayerOpacity,layout,Guid.NewGuid(),Value:.2)).Accepted);
        Assert.False(session.Apply(new(4,NodeAction.LaunchColumn,layout,Slot:64)).Accepted);
        var clip = layer.Clips[1]!;
        engine.MoveClips(layer.Id,[clip.Id],layer.Id,3); var history = engine.UndoCount;
        Assert.False(session.Apply(new(5,NodeAction.LaunchClip,layout,layer.Id,clip.Id)).Accepted);
        Assert.Same(original,layer.ActiveClip);
        Assert.True(session.Apply(new(6,NodeAction.LaunchClip,session.Layout,layer.Id,clip.Id)).Accepted);
        Assert.Same(clip,layer.ActiveClip); Assert.Equal(history,engine.UndoCount);
        Assert.True(session.Apply(new(7,NodeAction.Blackout,session.Layout,Value:1)).Accepted);
        session.Apply(new(8,NodeAction.Blackout,session.Layout,Value:1)); Assert.True(engine.Project.Blackout);
        session.Apply(new(9,NodeAction.Blackout,session.Layout,Value:0)); Assert.False(engine.Project.Blackout);
    }
    [Fact]
    public void RemoteLaunchesRespectLocalQuantizationAndStopCancelsPendingStarts()
    {
        var engine = new MixerEngine(); engine.SeedDemo(); engine.SetLaunchQuantization(LaunchQuantization.Beat);
        using var session = Session(engine,"Left"); var layer = engine.Project.Layers[0]; var active = layer.ActiveClip;
        Assert.True(session.Apply(new(1,NodeAction.LaunchColumn,session.Layout,Slot:1)).Accepted);
        Assert.Same(active,layer.ActiveClip); Assert.Single(engine.QueuedLaunches);
        session.Apply(new(2,NodeAction.StopAll,session.Layout));
        Assert.Empty(engine.QueuedLaunches); Assert.Null(layer.ActiveClip);
    }
    [Fact]
    public async Task ConnectionsResetByAPeerDoNotCloseTheNodeForItsController()
    {
        var engine = new MixerEngine(); engine.SeedDemo(); using var session = Session(engine,"Left");
        await using var server = Server(session); using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        for (var round = 0; round < 25; round++)
            await Task.WhenAll(Enumerable.Range(0,8).Select(_ => LocalOscTests.Reset(server.Port,stop.Token)));
        NodeClient? client = null;
        // Reset clients can hold the few handshake slots for a moment.
        while (client is null)
            try { client = await NodeClient.ConnectAsync(server.Invitation("127.0.0.1")); }
            catch (Exception error) when (error is IOException or SocketException or AuthenticationException) { await Task.Delay(100,stop.Token); }
        client.Dispose();
    }
    [Fact]
    public async Task TwoTlsNodesCanBeControlledIndependentlyAndAsAGroupWithoutReplayingAfterDisconnect()
    {
        var left = new MixerEngine(); left.SeedDemo(); var right = new MixerEngine(); right.SeedDemo();
        using var a = Session(left,"Left"); using var b = Session(right,"Right");
        await using var sa = Server(a); await using var sb = Server(b);
        using var ca = await NodeClient.ConnectAsync(sa.Invitation("127.0.0.1")); using var cb = await NodeClient.ConnectAsync(sb.Invitation("127.0.0.1"));
        Assert.NotEqual(ca.State.NodeId,cb.State.NodeId); Assert.Equal("Left",ca.State.Name);
        var replies = await Task.WhenAll(ca.SendAsync(NodeAction.Master,value:.3),cb.SendAsync(NodeAction.Master,value:.3));
        Assert.All(replies,r => Assert.True(r.Accepted)); Assert.Equal(.3,left.Project.MasterOpacity); Assert.Equal(.3,right.Project.MasterOpacity);
        Assert.True((await ca.SendAsync(NodeAction.LaunchColumn,slot:2)).Accepted);
        Assert.Equal(2,left.Project.Layers[0].ActiveSlot); Assert.Equal(0,right.Project.Layers[0].ActiveSlot);
        var revision = left.Project.Layers[0].PlaybackRevision; ca.Dispose();
        await WaitFor(() => !sa.ControllerConnected);
        using var reconnect = await NodeClient.ConnectAsync(sa.Invitation("127.0.0.1"));
        Assert.Equal(revision,left.Project.Layers[0].PlaybackRevision); Assert.True((await cb.SendAsync(NodeAction.Status)).Accepted);
        Assert.Equal(0,left.UndoCount); Assert.Equal(0,right.UndoCount);
    }
    [Fact]
    public async Task WrongPinWrongKeyAndSecondControllerAreRejectedBeforeEngineCommands()
    {
        var engine = new MixerEngine(); engine.SeedDemo(); using var session = Session(engine,"Node"); await using var server = Server(session);
        var invitation = server.Invitation("127.0.0.1");
        await Assert.ThrowsAnyAsync<AuthenticationException>(() => NodeClient.ConnectAsync(invitation with { Fingerprint = new('0',64) }));
        await Assert.ThrowsAsync<IOException>(() => NodeClient.ConnectAsync(invitation with { Key = new('0',64) }));
        using var client = await NodeClient.ConnectAsync(invitation);
        await Assert.ThrowsAsync<IOException>(() => NodeClient.ConnectAsync(invitation));
        Assert.Equal(1,engine.Project.MasterOpacity); Assert.True((await client.SendAsync(NodeAction.Master,value:.7)).Accepted);
        Assert.Equal(.7,engine.Project.MasterOpacity);
    }
    [Fact]
    public async Task ClientReceivesFreshSnapshotButDoesNotRetryACommandAgainstAnEditedLayout()
    {
        var engine = new MixerEngine(); engine.SeedDemo(); using var session = Session(engine,"Node"); await using var server = Server(session);
        using var client = await NodeClient.ConnectAsync(server.Invitation("127.0.0.1")); var old = client.State.Layout;
        engine.SetClip(engine.Project.Layers[1].Id,0,new() { Name = "New",Kind = SourceKind.Generator,Source = "Prism" });
        var reply = await client.SendAsync(NodeAction.Master,value:.2);
        Assert.False(reply.Accepted); Assert.NotEqual(old,client.State.Layout); Assert.Equal(1,engine.Project.MasterOpacity);
        var staleView = await client.SendAsync(NodeAction.Master,value:.2,expectedLayout:old);
        Assert.False(staleView.Accepted); Assert.Equal(1,engine.Project.MasterOpacity); // New client state must not retarget an old UI gesture.
        Assert.True((await client.SendAsync(NodeAction.Master,value:.2)).Accepted); Assert.Equal(.2,engine.Project.MasterOpacity);
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DuplicateSequencesAndOversizedMessagesCannotExecuteASecondCommand(bool oversized)
    {
        var engine = new MixerEngine(); engine.SeedDemo(); using var session = Session(engine,"Node"); await using var server = Server(session);
        var invitation = server.Invitation("127.0.0.1"); using var socket = new TcpClient(); await socket.ConnectAsync(invitation.Host,invitation.Port);
        using var tls = new SslStream(socket.GetStream(),false,(_,certificate,_,_) => certificate is not null &&
            Convert.ToHexString(SHA256.HashData(certificate.GetRawCertData())) == invitation.Fingerprint);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = invitation.Host },timeout.Token);
        await NodeWire.Write(tls,new NodeHello(1,invitation.Key),timeout.Token); var welcome = await NodeWire.Read<NodeReply>(tls,timeout.Token);
        await NodeWire.Write(tls,new NodeCommand(1,NodeAction.Master,welcome.State!.Layout,Value:.5),timeout.Token);
        Assert.True((await NodeWire.Read<NodeReply>(tls,timeout.Token)).Accepted);
        if (oversized)
        {
            var size = new byte[4]; BinaryPrimitives.WriteInt32BigEndian(size,int.MaxValue); await tls.WriteAsync(size,timeout.Token);
            await Assert.ThrowsAnyAsync<IOException>(() => NodeWire.Read<NodeReply>(tls,timeout.Token));
        }
        else
        {
            await NodeWire.Write(tls,new NodeCommand(1,NodeAction.LaunchColumn,welcome.State.Layout,Slot:2),timeout.Token);
            Assert.False((await NodeWire.Read<NodeReply>(tls,timeout.Token)).Accepted);
        }
        Assert.Equal(.5,engine.Project.MasterOpacity); Assert.Equal(0,engine.Project.Layers[0].ActiveSlot);
        await WaitFor(() => !server.ControllerConnected);
        using var next = await NodeClient.ConnectAsync(invitation); Assert.True((await next.SendAsync(NodeAction.Status)).Accepted);
    }
    [Fact]
    public async Task StoppingHostRevokesItsInvitationAndKeepsLocalPlayback()
    {
        var engine = new MixerEngine(); engine.SeedDemo(); using var session = Session(engine,"Node"); var server = Server(session);
        var invitation = server.Invitation("127.0.0.1"); using var client = await Connect(server);
        var active = engine.Project.Layers[0].ActiveClip; var revision = engine.Project.Layers[0].PlaybackRevision;
        await server.DisposeAsync();
        await Assert.ThrowsAnyAsync<Exception>(() => client.SendAsync(NodeAction.StopAll));
        Assert.Same(active,engine.Project.Layers[0].ActiveClip); Assert.Equal(revision,engine.Project.Layers[0].PlaybackRevision);
        await using var next = Server(session); Assert.NotEqual(invitation.Key,next.Invitation("127.0.0.1").Key);
        Assert.NotEqual(invitation.Fingerprint,next.Invitation("127.0.0.1").Fingerprint);
    }
    private static NodeSession Session(MixerEngine engine,string name) => new(engine,name,() => new(true,1920,1080,60));
    private static async Task<NodeClient> Connect(NodeServer server)
    {
        try { return await NodeClient.ConnectAsync(server.Invitation("127.0.0.1")); }
        catch (Exception e) { await Task.Delay(100); throw new IOException("Node connection failed: "+server.LastConnectionError,e); }
    }
    private static NodeServer Server(NodeSession session)
    {
        var gate = new object();
        return new(IPAddress.Loopback,0,(request,token) => { lock (gate) { token.ThrowIfCancellationRequested(); return Task.FromResult(session.Apply(request)); } });
    }
    private static async Task WaitFor(Func<bool> condition)
    { for (var i = 0; i < 100 && !condition(); i++) await Task.Delay(20); Assert.True(condition()); }
}
