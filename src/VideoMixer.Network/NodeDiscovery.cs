using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;

namespace VideoMixer.Network;

// Discovery is an untrusted, ephemeral directory. It never carries an invitation,
// key or certificate, and never establishes a control connection.
public sealed record NodeAdvertisement(Guid Id, string Name, int Port);
public sealed record DiscoveredNode(Guid Id, string Name, string Address, int Port)
{
    public override string ToString() => $"{Name} · {Address}:{Port}";
}

public static class NodeDiscovery
{
    public const int Port = 45778;
    internal static readonly IPAddress Group = IPAddress.Parse("239.255.77.77");
    internal const int MaxPacket = 1024;
    private const string Protocol = "VideoMixer.discovery.v1";
    private sealed record Packet(string Protocol, string Kind, string Nonce, NodeAdvertisement? Node);

    public static IPAddress[] Addresses()
    {
        var addresses = new List<IPAddress>();
        try
        {
            foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
                try
                {
                    if (adapter.OperationalStatus != OperationalStatus.Up) continue;
                    addresses.AddRange(adapter.GetIPProperties().UnicastAddresses.Select(a => a.Address)
                        .Where(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a)));
                }
                catch (NetworkInformationException) { /* An adapter may disappear during enumeration. */ }
        }
        catch (NetworkInformationException) { }
        return addresses.Distinct().Append(IPAddress.Loopback).ToArray();
    }

    internal static byte[] Request(string nonce)
    {
        var data = JsonSerializer.SerializeToUtf8Bytes(new Packet(Protocol, "query", nonce, null));
        // A response is no larger than its request; avoid UDP amplification.
        var padded = new byte[MaxPacket]; Array.Fill(padded, (byte)' '); data.CopyTo(padded, 0); return padded;
    }
    internal static byte[] Reply(string nonce, NodeAdvertisement node) =>
        JsonSerializer.SerializeToUtf8Bytes(new Packet(Protocol, "node", nonce, node));

    internal static bool Read(byte[] data, bool query, out string nonce, out NodeAdvertisement? node)
    {
        nonce = ""; node = null;
        if (data.Length > MaxPacket || (query && data.Length != MaxPacket)) return false;
        try
        {
            var packet = JsonSerializer.Deserialize<Packet>(data, new JsonSerializerOptions { MaxDepth = 4 });
            if (packet is null || packet.Protocol != Protocol || packet.Kind != (query ? "query" : "node") ||
                packet.Nonce is not { Length: 32 } || !packet.Nonce.All(Uri.IsHexDigit)) return false;
            if (query ? packet.Node is not null : packet.Node is null) return false;
            if (packet.Node is { } n && (n.Id == Guid.Empty || n.Port is < 1 or > 65535 || n.Name is null ||
                NodeStartupOptions.ValidateName(n.Name) != n.Name)) return false;
            nonce = packet.Nonce; node = packet.Node; return true;
        }
        catch (Exception e) when (e is JsonException or ArgumentException) { return false; }
    }

    // An explicit endpoint is for loopback verification; ordinary UI searches use
    // link-local multicast on each active IPv4 interface, never a subnet scan.
    public static async Task<DiscoveredNode[]> ScanAsync(CancellationToken cancellation = default, IPEndPoint? endpoint = null, IPAddress? outgoingInterface = null)
    {
        cancellation.ThrowIfCancellationRequested();
        using var udp = new UdpClient(new IPEndPoint(IPAddress.Any, 0));
        udp.Client.ReceiveBufferSize = MaxPacket * 64;
        udp.Ttl = 1; udp.MulticastLoopback = true;
        udp.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 1);
        var nonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)); var query = Request(nonce);
        if (endpoint is not null)
        {
            if (outgoingInterface is not null)
                udp.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, outgoingInterface.GetAddressBytes());
            await udp.SendAsync(query, endpoint, cancellation);
        }
        else
        {
            var sent = false;
            foreach (var address in Addresses())
            {
                try
                {
                    udp.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, address.GetAddressBytes());
                    await udp.SendAsync(query, new IPEndPoint(Group, Port), cancellation); sent = true;
                }
                catch (SocketException) { /* A disappearing/VPN interface must not hide other interfaces. */ }
            }
            if (!sent) throw new IOException("No IPv4 interface is available for discovery. Enter the node address manually.");
        }
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        deadline.CancelAfter(TimeSpan.FromMilliseconds(1200));
        var found = new Dictionary<(Guid, string, int), DiscoveredNode>();
        try
        {
            for (var packets = 0; packets < 256 && found.Count < 64; packets++)
            {
                var response = await udp.ReceiveAsync(deadline.Token);
                if (!Read(response.Buffer, false, out var receivedNonce, out var node) || receivedNonce != nonce) continue;
                // The source IP is authoritative for addressing; never follow an address supplied in JSON.
                var address = response.RemoteEndPoint.Address.ToString();
                found[(node!.Id, address, node.Port)] = new(node.Id, node.Name, address, node.Port);
            }
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested) { }
        cancellation.ThrowIfCancellationRequested();
        return found.Values.OrderBy(n => n.Name, StringComparer.OrdinalIgnoreCase).ThenBy(n => n.Address).ToArray();
    }
}

public sealed class NodeDiscoveryHost : IAsyncDisposable
{
    private readonly UdpClient _udp;
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _receive;
    private NodeAdvertisement _advertisement;
    private string? _error;
    public string? Error => Volatile.Read(ref _error);
    public int Port => ((IPEndPoint)_udp.Client.LocalEndPoint!).Port;
    public void Rename(string name) => Volatile.Write(ref _advertisement, _advertisement with { Name = NodeStartupOptions.ValidateName(name) });

    public NodeDiscoveryHost(NodeAdvertisement advertisement, int port = NodeDiscovery.Port, IPAddress? interfaceAddress = null, bool multicast = false)
    {
        NodeStartupOptions.ValidateName(advertisement.Name);
        if (advertisement.Id == Guid.Empty || advertisement.Port is < 1 or > 65535) throw new ArgumentException("Invalid node advertisement.");
        _advertisement = advertisement;
        _udp = new UdpClient(AddressFamily.InterNetwork);
        try
        {
            _udp.ExclusiveAddressUse = false;
            _udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            _udp.Client.ReceiveBufferSize = NodeDiscovery.MaxPacket * 64;
            _udp.Client.Bind(new IPEndPoint(multicast ? IPAddress.Any : interfaceAddress ?? IPAddress.Any, port));
            if (interfaceAddress is null || multicast)
            {
                var joined = false;
                foreach (var address in interfaceAddress is null ? NodeDiscovery.Addresses() : [interfaceAddress])
                    try { _udp.JoinMulticastGroup(NodeDiscovery.Group, address); joined = true; }
                    catch (SocketException) { }
                if (!joined) throw new IOException("Discovery could not join any IPv4 interface. Manual pairing is available.");
            }
            _receive = Receive();
        }
        catch { _udp.Dispose(); _stop.Dispose(); throw; }
    }
    private async Task Receive()
    {
        long lastReply = 0;
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                UdpReceiveResult request;
                try { request = await _udp.ReceiveAsync(_stop.Token); Volatile.Write(ref _error, null); }
                catch (SocketException) when (!_stop.IsCancellationRequested)
                {
                    // Windows can report an ICMP error from an earlier unicast reply
                    // here. Keep serving other requesters instead of losing discovery.
                    Volatile.Write(ref _error, "Discovery receive failed; retrying. Manual pairing is available.");
                    await Task.Delay(100, _stop.Token); continue;
                }
                if (Stopwatch.GetElapsedTime(lastReply).TotalMilliseconds < 25 ||
                    !NodeDiscovery.Read(request.Buffer, true, out var nonce, out _)) continue;
                var reply = NodeDiscovery.Reply(nonce, Volatile.Read(ref _advertisement));
                if (reply.Length > NodeDiscovery.MaxPacket) continue;
                lastReply = Stopwatch.GetTimestamp();
                try { await _udp.SendAsync(reply, request.RemoteEndPoint, _stop.Token); }
                catch (SocketException) { /* One unreachable requester must not stop discovery. */ }
            }
        }
        catch (Exception e) when (e is OperationCanceledException or SocketException or ObjectDisposedException) { }
    }
    public async ValueTask DisposeAsync()
    {
        _stop.Cancel(); _udp.Dispose(); await _receive; _stop.Dispose();
    }
}
