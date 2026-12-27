using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Channels;

namespace Fluxelier.Network;

/// <summary>
/// Opt-in page for phones and tablets in the local network. The key is part of the link behind the # sign, so it is never sent.
/// Both sides prove that they know it, and every command is signed and counted. The connection itself is not encrypted.
/// </summary>
public sealed class RemoteControlHost : IAsyncDisposable
{
    public const int DefaultPort = 8765, KeyBytes = 16, MaximumPhones = 6;
    private const int MaximumConnections = 48, MaximumRequest = 8 * 1024, MaximumMessage = 1024, NonceBytes = 16;
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(6), SendInterval = TimeSpan.FromMilliseconds(100);
    private static readonly JsonSerializerOptions Format = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
        MaxDepth = 8
    };

    private readonly TcpListener _listener;
    private readonly byte[] _key, _page, _icon;
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _connections = new(MaximumConnections);
    private readonly Channel<RemoteCommand> _commands = Channel.CreateBounded<RemoteCommand>(new BoundedChannelOptions(256) { SingleReader = true });
    private readonly ConcurrentDictionary<Phone, byte> _phones = [];
    private readonly ConcurrentDictionary<Task, byte> _running = [];
    private readonly Task _accepting;
    private Message? _set, _live;
    private RemoteSet? _described;
    private bool _disposed;

    private sealed record Message(byte[] Json);

    public int Port { get; }
    /// <summary>Phones that have proved that they know the key.</summary>
    public int PhoneCount => _phones.Count;
    /// <summary>Preview image of a clip as PNG. Called on any thread.</summary>
    public Func<Guid, byte[]?>? Picture { get; init; }

    public RemoteControlHost(IPAddress address, int port, ReadOnlySpan<byte> key, byte[]? icon = null)
    {
        if (key.Length != KeyBytes) throw new ArgumentException("Invalid remote control key.", nameof(key));
        _key = key.ToArray();
        _icon = icon ?? [];
        using (var page = typeof(RemoteControlHost).Assembly.GetManifestResourceStream("remote.html") ??
            throw new InvalidOperationException("The remote control page is missing."))
        using (var copy = new MemoryStream())
        {
            page.CopyTo(copy);
            _page = copy.ToArray();
        }
        _listener = new(address, port) { ExclusiveAddressUse = true };
        try { _listener.Start(16); }
        catch
        {
            _stop.Dispose();
            throw;
        }
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _accepting = Accept(_stop.Token);
    }

    public static byte[] CreateKey() => RandomNumberGenerator.GetBytes(KeyBytes);
    public static string Link(IPAddress address, int port, ReadOnlySpan<byte> key) => $"http://{address}:{port}/#{Encode(key)}";

    /// <summary>IPv4 addresses a phone could use, those with a router first.</summary>
    public static IReadOnlyList<IPAddress> LocalAddresses()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(adapter => adapter.OperationalStatus == OperationalStatus.Up &&
                    adapter.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
                .Select(adapter => adapter.GetIPProperties())
                .OrderByDescending(network => network.GatewayAddresses.Any(gateway => gateway.Address is { AddressFamily: AddressFamily.InterNetwork } router &&
                    !router.Equals(IPAddress.Any)))
                .SelectMany(network => network.UnicastAddresses.Select(unicast => unicast.Address))
                .Where(address => address.AddressFamily == AddressFamily.InterNetwork && address.GetAddressBytes() is not [169, 254, ..])
                .Distinct().ToArray();
        }
        catch (NetworkInformationException) { return []; }
    }

    public bool TryRead(out RemoteCommand command) => _commands.Reader.TryRead(out command!);

    /// <summary>Called by the control owner. Phones receive the newest state, at most ten times a second. The same set object counts as unchanged.</summary>
    public void Publish(RemoteSet set, RemoteLive live)
    {
        var changed = Replace(ref _live, "live", live);
        if (!ReferenceEquals(set, _described))
        {
            _described = set;
            changed |= Replace(ref _set, "set", set);
        }
        if (changed) foreach (var phone in _phones.Keys) phone.Wake();
    }

    private static bool Replace<T>(ref Message? current, string name, T value)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, T> { [name] = value }, Format);
        if (current is { } before && before.Json.AsSpan().SequenceEqual(json)) return false;
        Volatile.Write(ref current, new(json));
        return true;
    }

    private async Task Accept(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                var client = await _listener.AcceptTcpClientAsync(stop).ConfigureAwait(false);
                if (!_connections.Wait(0, CancellationToken.None))
                {
                    client.Dispose();
                    continue;
                }
                var serving = Task.Run(() => Serve(client, stop), CancellationToken.None);
                _running.TryAdd(serving, 0);
                _ = serving.ContinueWith(done => { _running.TryRemove(done, out _); _connections.Release(); }, TaskScheduler.Default);
            }
            catch (Exception) when (stop.IsCancellationRequested) { return; }
            // A phone can give up while it connects. The next one is independent of it.
            catch (SocketException) { await Task.Delay(50, stop).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing); }
        }
    }

    private async Task Serve(TcpClient client, CancellationToken stop)
    {
        using var owned = client;
        try
        {
            client.NoDelay = true;
            var stream = client.GetStream();
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop);
            deadline.CancelAfter(Patience);
            if (await ReadRequest(stream, deadline.Token).ConfigureAwait(false) is not { } request) return;
            if (request.Path == "/phone" && request.Headers.GetValueOrDefault("Sec-WebSocket-Key") is { Length: 24 } key &&
                string.Equals(request.Headers.GetValueOrDefault("Upgrade"), "websocket", StringComparison.OrdinalIgnoreCase))
            {
                // Another website in the same browser has no business here, even though it could not sign anything.
                if (request.Headers.GetValueOrDefault("Origin") is { } origin && origin != "http://" + request.Headers.GetValueOrDefault("Host"))
                {
                    await Reply(stream, "403 Forbidden", "text/plain", [], deadline.Token).ConfigureAwait(false);
                    return;
                }
                var accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
                await stream.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n" +
                    $"Sec-WebSocket-Accept: {accept}\r\n\r\n"), deadline.Token).ConfigureAwait(false);
                using var socket = WebSocket.CreateFromStream(stream, new WebSocketCreationOptions
                    { IsServer = true, KeepAliveInterval = TimeSpan.FromSeconds(5), KeepAliveTimeout = TimeSpan.FromSeconds(10) });
                await Talk(socket, stop).ConfigureAwait(false);
                return;
            }
            var (status, type, body) = Find(request.Path);
            await Reply(stream, status, type, body, deadline.Token).ConfigureAwait(false);
        }
        // Phones lock their screen, leave the network or close the page at any moment.
        catch (Exception error) when (error is IOException or OperationCanceledException or SocketException or WebSocketException or
            ObjectDisposedException or JsonException or InvalidOperationException) { }
    }

    private sealed record Request(string Path, Dictionary<string, string> Headers);

    private static async Task<Request?> ReadRequest(NetworkStream stream, CancellationToken cancellation)
    {
        var buffer = new byte[MaximumRequest];
        var length = 0;
        int end;
        while ((end = buffer.AsSpan(0, length).IndexOf("\r\n\r\n"u8)) < 0)
        {
            if (length == buffer.Length) return null;
            var count = await stream.ReadAsync(buffer.AsMemory(length), cancellation).ConfigureAwait(false);
            if (count == 0) return null;
            length += count;
        }
        // The browser starts the WebSocket only after our answer, so nothing can follow the header.
        if (end + 4 != length) return null;
        var lines = Encoding.ASCII.GetString(buffer, 0, end).Split("\r\n");
        if (lines[0].Split(' ') is not ["GET", var path, "HTTP/1.1"]) return null;
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines.Skip(1))
            if (line.IndexOf(':') is > 0 and var colon) headers[line[..colon]] = line[(colon + 1)..].Trim();
        return new(path, headers);
    }

    private (string Status, string Type, byte[] Body) Find(string path)
    {
        if (path.IndexOf('?') is >= 0 and var query) path = path[..query];
        if (path == "/") return ("200 OK", "text/html; charset=utf-8", _page);
        if (path == "/icon.png" && _icon.Length > 0) return ("200 OK", "image/png", _icon);
        if (path.Split('/') is ["", "picture", var ticket, var id] && Guid.TryParseExact(id, "D", out var clip) &&
            _phones.Keys.Any(phone => phone.Ticket == ticket) && Picture?.Invoke(clip) is { Length: > 0 } image) return ("200 OK", "image/png", image);
        return ("404 Not Found", "text/plain", []);
    }

    private static async Task Reply(NetworkStream stream, string status, string type, byte[] body, CancellationToken cancellation)
    {
        await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Type: {type}\r\nContent-Length: {body.Length}\r\n" +
            "Connection: close\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nX-Content-Type-Options: nosniff\r\nX-Frame-Options: DENY\r\n" +
            "Content-Security-Policy: default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; img-src 'self' data:; connect-src 'self' ws:\r\n\r\n"),
            cancellation).ConfigureAwait(false);
        await stream.WriteAsync(body, cancellation).ConfigureAwait(false);
        await stream.FlushAsync(cancellation).ConfigureAwait(false);
    }

    /// <summary>Greeting, proof of both sides, then commands in one direction and the newest state in the other.</summary>
    private async Task Talk(WebSocket socket, CancellationToken stop)
    {
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(stop);
        var phone = new Phone();
        try
        {
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop))
            {
                deadline.CancelAfter(Patience);
                var ours = Encode(RandomNumberGenerator.GetBytes(NonceBytes));
                await Send(socket, JsonSerializer.SerializeToUtf8Bytes(new { nonce = ours }, Format), deadline.Token).ConfigureAwait(false);
                if (await Receive(socket, deadline.Token).ConfigureAwait(false) is not { } text) return;
                var answer = JsonSerializer.Deserialize<Proof>(text, Format);
                if (answer is not { Nonce.Length: 22, Value.Length: 64 } ||
                    !Matches(Sign(_key, $"phone:{ours}:{answer.Nonce}"), answer.Value) || _phones.Count >= MaximumPhones)
                {
                    await socket.CloseAsync(WebSocketCloseStatus.PolicyViolation, "", deadline.Token).ConfigureAwait(false);
                    return;
                }
                phone.Key = Convert.FromHexString(Sign(_key, $"session:{ours}:{answer.Nonce}"));
                await Send(socket, JsonSerializer.SerializeToUtf8Bytes(
                    new { proof = Sign(_key, $"fluxelier:{ours}:{answer.Nonce}"), ticket = phone.Ticket }, Format), deadline.Token).ConfigureAwait(false);
            }
            _phones.TryAdd(phone, 0);
            var sending = SendState(socket, phone, ending.Token);
            try { await ReadCommands(socket, phone, ending.Token).ConfigureAwait(false); }
            finally
            {
                await ending.CancelAsync().ConfigureAwait(false);
                await sending.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
        finally
        {
            _phones.TryRemove(phone, out _);
            // A clip that was held on a lost phone must not run on.
            foreach (var held in phone.Held)
                if (!stop.IsCancellationRequested) await _commands.Writer.WriteAsync(held with { Value = 0 }, stop).ConfigureAwait(false);
        }
    }

    private sealed record Proof(string Nonce, [property: JsonPropertyName("proof")] string Value);

    private async Task ReadCommands(WebSocket socket, Phone phone, CancellationToken cancellation)
    {
        for (long expected = 1; await Receive(socket, cancellation).ConfigureAwait(false) is { } text; expected++)
        {
            // Number, signature and command. Nothing can be repeated, reordered or left out unnoticed.
            var signature = text.IndexOf('.');
            var body = signature < 0 ? -1 : text.IndexOf('.', signature + 1);
            if (body < 0 || text[..signature] != expected.ToString(CultureInfo.InvariantCulture) ||
                !Matches(Sign(phone.Key, text[..signature] + "." + text[(body + 1)..]), text[(signature + 1)..body]) ||
                JsonSerializer.Deserialize<RemoteCommand>(text.AsSpan(body + 1), Format) is not { } command ||
                !Enum.IsDefined(command.Action) || !double.IsFinite(command.Value) || command.Slot is < 0 or > 1023)
            {
                await socket.CloseAsync(WebSocketCloseStatus.PolicyViolation, "", cancellation).ConfigureAwait(false);
                return;
            }
            command = command with { Value = Math.Clamp(command.Value, 0, 1) };
            if (command.Action == RemoteAction.Clip)
            {
                phone.Held.RemoveWhere(held => held.Id == command.Id && held.Slot == command.Slot);
                if (command.Value > 0 && phone.Held.Count < 16) phone.Held.Add(command);
            }
            // A full queue slows down this phone instead of losing a command.
            await _commands.Writer.WriteAsync(command, cancellation).ConfigureAwait(false);
        }
    }

    private async Task SendState(WebSocket socket, Phone phone, CancellationToken cancellation)
    {
        Message? set = null, live = null;
        while (!cancellation.IsCancellationRequested)
        {
            if (Volatile.Read(ref _set) is { } newSet && !ReferenceEquals(newSet, set)) await Send(socket, (set = newSet).Json, cancellation).ConfigureAwait(false);
            if (Volatile.Read(ref _live) is { } newLive && !ReferenceEquals(newLive, live)) await Send(socket, (live = newLive).Json, cancellation).ConfigureAwait(false);
            await Task.Delay(SendInterval, cancellation).ConfigureAwait(false);
            await phone.Changed.WaitAsync(cancellation).ConfigureAwait(false);
        }
    }

    private static async Task Send(WebSocket socket, byte[] json, CancellationToken cancellation)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        deadline.CancelAfter(Patience);
        await socket.SendAsync(json, WebSocketMessageType.Text, endOfMessage: true, deadline.Token).ConfigureAwait(false);
    }

    private static async Task<string?> Receive(WebSocket socket, CancellationToken cancellation)
    {
        var buffer = new byte[MaximumMessage];
        var length = 0;
        while (true)
        {
            var part = await socket.ReceiveAsync(buffer.AsMemory(length), cancellation).ConfigureAwait(false);
            if (part.MessageType != WebSocketMessageType.Text) return null;
            length += part.Count;
            if (part.EndOfMessage) return Encoding.UTF8.GetString(buffer, 0, length);
            if (length == buffer.Length) return null;
        }
    }

    private static string Sign(byte[] key, string text) => Convert.ToHexStringLower(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(text)));
    private static bool Matches(string expected, string actual) =>
        CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(actual));
    private static string Encode(ReadOnlySpan<byte> bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        await _stop.CancelAsync().ConfigureAwait(false);
        _listener.Stop();
        await _accepting.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        await Task.WhenAll(_running.Keys).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        _commands.Writer.TryComplete();
        _stop.Dispose();
    }

    private sealed class Phone
    {
        public byte[] Key { get; set; } = [];
        /// <summary>Lets the page load preview images. It is worth nothing after the connection has ended.</summary>
        public string Ticket { get; } = Encode(RandomNumberGenerator.GetBytes(NonceBytes));
        public HashSet<RemoteCommand> Held { get; } = [];
        public SemaphoreSlim Changed { get; } = new(1, 1);
        public void Wake()
        {
            try { Changed.Release(); }
            catch (SemaphoreFullException) { } // It will see the newest state anyway.
        }
    }
}
