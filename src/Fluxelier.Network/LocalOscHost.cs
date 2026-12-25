using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;

namespace Fluxelier.Network;

public readonly record struct OscControl(string Address, double Value);

/// <summary>Opt-in OSC and HTTP OSCQuery for companion software on the same machine.</summary>
public sealed class LocalOscHost : IAsyncDisposable
{
    private const int MaximumPacket = 256, MaximumHttpRequest = 2048;
    private readonly TcpListener _query;
    private readonly UdpClient _osc;
    private readonly CancellationTokenSource _stop = new();
    private readonly Channel<OscControl> _commands = Channel.CreateBounded<OscControl>(new BoundedChannelOptions(64)
        { SingleReader = true, SingleWriter = true, FullMode = BoundedChannelFullMode.DropWrite });
    private readonly Task _receiving, _serving;
    public int Port { get; }
    private static readonly IReadOnlyDictionary<string, (char Type, string Description)> Addresses = BuildAddresses();
    private bool _disposed;

    public LocalOscHost(int port)
    {
        _query = new(IPAddress.Loopback, port);
        _query.ExclusiveAddressUse = true;
        var udp = new UdpClient(AddressFamily.InterNetwork);
        try
        {
            _query.Start(4);
            Port = ((IPEndPoint)_query.LocalEndpoint).Port;
            udp.ExclusiveAddressUse = true;
            udp.Client.Bind(new IPEndPoint(IPAddress.Loopback, Port));
            _osc = udp;
        }
        catch
        {
            udp.Dispose();
            _query.Stop();
            _stop.Dispose();
            throw;
        }
        _receiving = Receive(_stop.Token);
        _serving = Serve(_stop.Token);
    }

    public bool TryRead(out OscControl command) => _commands.Reader.TryRead(out command);

    public static bool TryParse(ReadOnlySpan<byte> packet, out OscControl command)
    {
        command = default;
        if (packet.Length is 0 or > MaximumPacket || !ReadOscString(ref packet, out var address) ||
            !Addresses.TryGetValue(address, out var endpoint) || !ReadOscString(ref packet, out var tags) ||
            tags.Length != 2 || tags[0] != ',') return false;
        var type = tags[1];
        double value;
        if (type is 'T' or 'F' && endpoint.Type == 'i' && packet.IsEmpty) value = type == 'T' ? 1 : 0;
        else if (packet.Length == 4 && type == endpoint.Type)
        {
            var raw = BinaryPrimitives.ReadInt32BigEndian(packet);
            value = type == 'i' ? raw : BitConverter.Int32BitsToSingle(raw);
        }
        else return false;
        if (endpoint.Type == 'f' && value is not (>= 0 and <= 1)) return false;
        if (endpoint.Type == 'i' && (address.EndsWith("/beats",StringComparison.Ordinal) ? value is not (4 or 8) : value is not (0 or 1))) return false;
        command = new(address, value);
        return true;
    }

    private static bool ReadOscString(ref ReadOnlySpan<byte> packet, out string value)
    {
        value = "";
        var length = packet.IndexOf((byte)0);
        if (length <= 0) return false;
        var padded = (length+4)&~3;
        if (padded > packet.Length || packet[length..padded].IndexOfAnyExcept((byte)0) >= 0) return false;
        value = Encoding.ASCII.GetString(packet[..length]);
        packet = packet[padded..];
        return true;
    }

    private async Task Receive(CancellationToken cancellation)
    {
        try
        {
            while (!cancellation.IsCancellationRequested)
            {
                var datagram = await _osc.ReceiveAsync(cancellation).ConfigureAwait(false);
                if (TryParse(datagram.Buffer, out var command)) _commands.Writer.TryWrite(command);
            }
        }
        catch (Exception error) when (cancellation.IsCancellationRequested && error is (OperationCanceledException or SocketException or ObjectDisposedException)) { }
        finally { _commands.Writer.TryComplete(); }
    }

    private async Task Serve(CancellationToken cancellation)
    {
        while (!cancellation.IsCancellationRequested)
        {
            try
            {
                using var client = await _query.AcceptTcpClientAsync(cancellation).ConfigureAwait(false);
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                deadline.CancelAfter(TimeSpan.FromSeconds(2));
                await Reply(client.GetStream(), deadline.Token).ConfigureAwait(false);
            }
            catch (Exception) when (cancellation.IsCancellationRequested) { return; }
            // Companion software may disconnect at any point. The next request is independent of it.
            catch (Exception error) when (error is IOException or OperationCanceledException or SocketException or InvalidOperationException)
            {
                await Task.Delay(20, cancellation).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
    }

    private async Task Reply(NetworkStream stream, CancellationToken cancellation)
    {
        var request = new byte[MaximumHttpRequest];
        var length = 0;
        while (length < request.Length)
        {
            var count = await stream.ReadAsync(request.AsMemory(length), cancellation).ConfigureAwait(false);
            if (count == 0) return;
            length += count;
            if (request.AsSpan(0,length).IndexOf("\r\n\r\n"u8) >= 0) break;
        }
        var newline = request.AsSpan(0,length).IndexOf("\r\n"u8);
        var words = newline > 0 ? Encoding.ASCII.GetString(request,0,newline).Split(' ') : [];
        var reply = words is ["GET", var target, "HTTP/1.1" or "HTTP/1.0"]
            ? Query(target) : ("400 Bad Request", Array.Empty<byte>());
        var header = Encoding.ASCII.GetBytes("HTTP/1.1 "+reply.Item1+"\r\nContent-Type: application/json\r\nContent-Length: "+
            reply.Item2.Length+"\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(header, cancellation).ConfigureAwait(false);
        await stream.WriteAsync(reply.Item2, cancellation).ConfigureAwait(false);
    }

    private (string,byte[]) Query(string target)
    {
        if (target == "/?HOST_INFO")
            return ("200 OK", JsonSerializer.SerializeToUtf8Bytes(new
            {
                NAME = "Fluxelier", OSC_IP = "127.0.0.1", OSC_PORT = Port, OSC_TRANSPORT = "UDP",
                EXTENSIONS = new { ACCESS = true }
            }));
        var parts = target.Split('?',2);
        var path = parts[0];
        if (path.Length > 1) path = path.TrimEnd('/');
        if (parts.Length > 1 && parts[1] == "VALUE") return ("204 No Content", []);
        var entry = Describe(path);
        return entry is null ? ("404 Not Found", []) : ("200 OK", JsonSerializer.SerializeToUtf8Bytes(entry));
    }

    private static object? Describe(string path)
    {
        if (Addresses.TryGetValue(path, out var endpoint))
            return new { FULL_PATH = path, TYPE = endpoint.Type.ToString(), ACCESS = 2, DESCRIPTION = endpoint.Description };
        var prefix = path.TrimEnd('/')+"/";
        var kids = Addresses.Keys.Where(address => address.StartsWith(prefix,StringComparison.Ordinal))
            .Select(address => address[prefix.Length..].Split('/',2)[0]).Distinct().ToArray();
        return kids.Length == 0 ? null : new { FULL_PATH = path, ACCESS = 0,
            CONTENTS = kids.ToDictionary(child => child, child => Describe(prefix+child)) };
    }

    private static Dictionary<string, (char Type, string Description)> BuildAddresses()
    {
        var values = new Dictionary<string, (char,string)>(StringComparer.Ordinal)
        {
            ["/fluxelier/master"] = ('f',"Master opacity from 0 to 1"),
            ["/fluxelier/blackout"] = ('i',"Blackout on (1) or off (0)"),
            ["/fluxelier/cue/go"] = ('i',"Go with the prepared cue"),
            ["/fluxelier/cue/cancel"] = ('i',"Cancel cue preparation or pending Go"),
            ["/fluxelier/clip/beats"] = ('i',"Set the selected beat loop to 4 or 8 beats")
        };
        for (var index = 1; index <= 8; index++)
        {
            values.Add($"/fluxelier/macro/{index}",('f',"Macro value from 0 to 1"));
            values.Add($"/fluxelier/layer/{index}/opacity",('f',"Layer opacity from 0 to 1"));
        }
        return values;
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        _stop.Cancel();
        _osc.Dispose();
        _query.Stop();
        try { await Task.WhenAll(_receiving,_serving).ConfigureAwait(false); }
        finally { _stop.Dispose(); }
    }
}
