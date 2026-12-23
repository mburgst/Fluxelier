using System.Net;
using System.Net.Sockets;
using System.Text;
using VideoMixer.Core;
using VideoMixer.Network;
using Xunit;

namespace VideoMixer.Tests;

public sealed class NodeDiscoveryTests
{
    [Fact]
    public void NodeStartupIsExplicitAndNamesAndPortsAreValidated()
    {
        Assert.Null(NodeStartupOptions.Parse([]));
        Assert.Equal(new NodeStartupOptions("Left screen", 50123, false),
            NodeStartupOptions.Parse(["--node", "--name", " Left screen ", "--port", "50123", "--no-discovery"]));
        foreach (var args in new string[][] { ["--name", "Node"], ["--node", "--name"], ["--node", "--name", " "],
            ["--node", "--name", "Bad\nName"], ["--node", "--port", "0"], ["--node", "--port", "65536"],
            ["--node", "--port", "45777", "--port", "45778"], ["--node", "--arbitrary-process", "anything"] })
            Assert.Throws<ArgumentException>(() => NodeStartupOptions.Parse(args));
    }

    [Fact]
    public void ManualAddressPairingRetainsTheCopiedKeyAndCertificatePin()
    {
        var invitation = new NodeInvitation("192.168.1.50", 50123, new('A', 64), new('B', 64));
        Assert.Equal(invitation, NodeInvitation.Pair("192.168.1.50", 50123, " " + invitation.PairingCode + " "));
        foreach (var host in new[] { "", "https://example.com", "host/path", "user@host", "host:55", "[::1]" })
            Assert.Throws<FormatException>(() => NodeInvitation.Pair(host, 50123, invitation.PairingCode));
        Assert.Throws<FormatException>(() => NodeInvitation.Pair("localhost", 45777, "just-an-ip-is-not-authentication"));
        Assert.Throws<FormatException>(() => NodeInvitation.Pair("localhost", 0, invitation.PairingCode));
    }

    [Fact]
    public void DiscoveryOnlyAcceptsBoundedVersionedMetadata()
    {
        var nonce = new string('A', 32); var node = new NodeAdvertisement(Guid.NewGuid(), "Middle · 4K", 45777);
        var query = NodeDiscovery.Request(nonce); var reply = NodeDiscovery.Reply(nonce, node);
        Assert.Equal(1024, query.Length); Assert.True(reply.Length <= query.Length);
        Assert.True(NodeDiscovery.Read(query, true, out var qn, out var qnode)); Assert.Equal(nonce, qn); Assert.Null(qnode);
        Assert.True(NodeDiscovery.Read(reply, false, out var rn, out var parsed)); Assert.Equal(nonce, rn); Assert.Equal(node, parsed);
        Assert.False(NodeDiscovery.Read(reply, true, out _, out _));
        foreach (var invalid in new[] {
            new byte[1025], Encoding.UTF8.GetBytes("{}"), Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(reply).Replace(".v1", ".v2")),
            NodeDiscovery.Reply("wrong-nonce", node), NodeDiscovery.Reply(nonce,node with { Id = Guid.Empty }),
            NodeDiscovery.Reply(nonce,node with { Name = "bad\nname" }), NodeDiscovery.Reply(nonce,node with { Port = 0 }),
            NodeDiscovery.Reply(nonce,node with { Name = new('x', 97) }) })
            Assert.False(NodeDiscovery.Read(invalid, false, out _, out _));
        var json = Encoding.UTF8.GetString(reply);
        Assert.DoesNotContain("Key", json); Assert.DoesNotContain("Fingerprint", json); Assert.DoesNotContain("vmix://", json);
    }

    [Fact]
    public async Task LoopbackDiscoveryTracksRenamesAndNeverConnectsOrControlsPlayback()
    {
        var engine = new MixerEngine(); engine.SeedDemo();
        using var session = new NodeSession(engine, "Left", () => new(true, 1920, 1080, 60));
        await using var server = new NodeServer(IPAddress.Loopback, 0, (command, _) => Task.FromResult(session.Apply(command)));
        await using var discovery = new NodeDiscoveryHost(new(session.Id, session.Name, server.Port), 0, IPAddress.Loopback);
        var endpoint = new IPEndPoint(IPAddress.Loopback, discovery.Port);
        var initial = Assert.Single(await NodeDiscovery.ScanAsync(endpoint: endpoint));
        Assert.Equal(new(session.Id, "Left", "127.0.0.1", server.Port), initial);
        var layer = engine.Project.Layers[0]; var active = layer.ActiveClip; var revision = layer.PlaybackRevision;
        var layout = session.Layout; session.Rename("Left renamed"); discovery.Rename(session.Name);
        Assert.Equal("Left renamed", Assert.Single(await NodeDiscovery.ScanAsync(endpoint: endpoint)).Name);
        Assert.Equal(layout, session.Layout); Assert.Same(active, layer.ActiveClip); Assert.Equal(revision, layer.PlaybackRevision);
        Assert.Equal(0, engine.UndoCount); Assert.False(server.ControllerConnected);
        using var client = await NodeClient.ConnectAsync(NodeInvitation.Pair(initial.Address, initial.Port, server.Invitation(initial.Address).PairingCode));
        Assert.Equal("Left renamed", client.State.Name);
        Assert.True((await client.SendAsync(NodeAction.Master, value: .4)).Accepted);
        Assert.Equal(.4, engine.Project.MasterOpacity);
    }

    [Fact]
    public async Task MultipleInstancesShareAMulticastPortAndStoppingOneLeavesTheOtherVisible()
    {
        // All traffic stays on the loopback multicast interface; no LAN/firewall setup.
        var first = new NodeAdvertisement(Guid.NewGuid(), "Left", 45777);
        var second = new NodeAdvertisement(Guid.NewGuid(), "Right", 45779);
        var a = new NodeDiscoveryHost(first, 0, IPAddress.Loopback, multicast: true);
        await using var b = new NodeDiscoveryHost(second, a.Port, IPAddress.Loopback, multicast: true);
        var endpoint = new IPEndPoint(NodeDiscovery.Group, a.Port);
        try
        {
            var found = await NodeDiscovery.ScanAsync(endpoint: endpoint, outgoingInterface: IPAddress.Loopback);
            Assert.Equal(2, found.Length); Assert.Contains(found, n => n.Id == first.Id); Assert.Contains(found, n => n.Id == second.Id);
        }
        finally { await a.DisposeAsync(); }
        var remaining = Assert.Single(await NodeDiscovery.ScanAsync(endpoint: endpoint, outgoingInterface: IPAddress.Loopback));
        Assert.Equal(second.Id, remaining.Id);
    }

    [Fact]
    public async Task DiscoveryIgnoresUnsolicitedRepliesAndCancelsPromptly()
    {
        using var udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var scan = NodeDiscovery.ScanAsync(endpoint: (IPEndPoint)udp.Client.LocalEndPoint!);
        var request = await udp.ReceiveAsync();
        await udp.SendAsync(NodeDiscovery.Reply(new('B', 32), new(Guid.NewGuid(), "Spoof", 45777)), request.RemoteEndPoint);
        Assert.Empty(await scan);
        using var stop = new CancellationTokenSource();
        var cancelled = NodeDiscovery.ScanAsync(stop.Token, (IPEndPoint)udp.Client.LocalEndPoint!);
        stop.Cancel(); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled);
    }
}
