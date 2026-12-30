using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Fluxelier.Core;
using Fluxelier.Network;
using Xunit;

namespace Fluxelier.Tests;

/// <summary>All connections stay on the loopback interface.</summary>
public sealed class RemoteControlTests
{
    private static readonly byte[] Picture = [1, 2, 3];
    private static readonly RemoteLive Dark = new(0, true, false, 120, false, false, false, false, 0, new(null, null, false, false, ""), [], []);
    private static RemoteControlHost Host(byte[] key) => new(IPAddress.Loopback, 0, key) { Picture = _ => Picture };
    private static string Sign(byte[] key, string text) => Convert.ToHexStringLower(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(text)));

    /// <summary>The part of the page that talks to the computer.</summary>
    private sealed class Phone : IDisposable
    {
        private readonly ClientWebSocket _socket = new();
        private byte[] _session = [];
        private long _count;
        public string Ticket { get; private set; } = "";
        public WebSocketCloseStatus? Closed => _socket.CloseStatus;

        public static async Task<Phone> Connect(int port, byte[] key, string? origin = null)
        {
            var phone = new Phone();
            if (origin is not null) phone._socket.Options.SetRequestHeader("Origin", origin);
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            await phone._socket.ConnectAsync(new($"ws://127.0.0.1:{port}/phone"), limit.Token);
            var theirs = (await phone.Read())!.RootElement.GetProperty("nonce").GetString();
            var ours = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
            await phone.SendText(JsonSerializer.Serialize(new { nonce = ours, proof = Sign(key, $"phone:{theirs}:{ours}") }));
            if (await phone.Read() is not { } answer) return phone;
            Assert.Equal(Sign(key, $"fluxelier:{theirs}:{ours}"), answer.RootElement.GetProperty("proof").GetString());
            phone.Ticket = answer.RootElement.GetProperty("ticket").GetString()!;
            phone._session = Convert.FromHexString(Sign(key, $"session:{theirs}:{ours}"));
            return phone;
        }
        public Task SendText(string text) => _socket.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, CancellationToken.None);
        public string Signed(string json, long? number = null)
        {
            var count = number ?? ++_count;
            return $"{count}.{Sign(_session, $"{count}.{json}")}.{json}";
        }
        public Task Send(string json) => SendText(Signed(json));
        public async Task<JsonDocument?> Read()
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            var buffer = new byte[64 * 1024];
            var length = 0;
            while (true)
            {
                var part = await _socket.ReceiveAsync(buffer.AsMemory(length), limit.Token);
                if (part.MessageType == WebSocketMessageType.Close) return null;
                length += part.Count;
                if (part.EndOfMessage) return JsonDocument.Parse(buffer.AsMemory(0, length));
            }
        }
        public void Dispose() { _socket.Abort(); _socket.Dispose(); }
    }

    private static async Task<List<RemoteCommand>> Commands(RemoteControlHost host, int count)
    {
        var commands = new List<RemoteCommand>();
        for (var wait = 0; wait < 400 && commands.Count < count; wait++)
        {
            while (host.TryRead(out var command)) commands.Add(command);
            if (commands.Count < count) await Task.Delay(10);
        }
        return commands;
    }

    [Fact]
    public async Task SignedCommandsArriveInOrderAndEverythingElseEndsTheConnection()
    {
        var key = RemoteControlHost.CreateKey();
        await using var host = Host(key);
        var layer = Guid.NewGuid();
        using (var phone = await Phone.Connect(host.Port, key))
        {
            for (var step = 0; step < 50; step++) await phone.Send(JsonSerializer.Serialize(new { action = "opacity", id = layer, value = step / 100d }));
            await phone.Send("""{"action":"master","value":7}""");
            var commands = await Commands(host, 51);
            Assert.Equal(Enumerable.Range(0, 50).Select(step => new RemoteCommand(RemoteAction.Opacity, layer, 0, step / 100d)), commands.Take(50));
            Assert.Equal(new(RemoteAction.Master, null, 0, 1), commands[50]);
        }
        // Repeated, reordered, changed and unknown messages. Each one ends its connection without a command.
        var attempts = new Func<Phone, Task>[]
        {
            async phone => { var once = phone.Signed("""{"action":"tap"}"""); await phone.SendText(once); await phone.SendText(once); },
            async phone => { await phone.Send("""{"action":"tap"}"""); await phone.SendText(phone.Signed("""{"action":"blackout"}""", 7)); },
            async phone => { await phone.Send("""{"action":"tap"}"""); await phone.SendText(phone.Signed("""{"action":"blackout","value":0}""").Replace("\"value\":0", "\"value\":1")); },
            async phone => { await phone.Send("""{"action":"tap"}"""); await phone.Send("""{"action":"deleteEverything"}"""); },
            async phone => { await phone.Send("""{"action":"tap"}"""); await phone.Send("""{"action":3}"""); },
            async phone => { await phone.Send("""{"action":"tap"}"""); await phone.SendText("hello"); }
        };
        foreach (var attempt in attempts)
        {
            using var phone = await Phone.Connect(host.Port, key);
            await attempt(phone);
            Assert.Equal(RemoteAction.Tap, Assert.Single(await Commands(host, 1)).Action);
            try { while (await phone.Read() is not null) { } }
            catch (WebSocketException) { }
            await Task.Delay(50);
            Assert.False(host.TryRead(out _));
        }
        await WaitUntil(() => host.PhoneCount == 0);
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var wait = 0; wait < 500 && !condition(); wait++) await Task.Delay(10);
        Assert.True(condition());
    }

    [Fact]
    public async Task OnlyTheRightKeyOpensTheRemoteAndOtherPagesAreRefused()
    {
        var key = RemoteControlHost.CreateKey();
        await using var host = Host(key);
        using (var stranger = await Phone.Connect(host.Port, RemoteControlHost.CreateKey()))
            Assert.Equal(WebSocketCloseStatus.PolicyViolation, stranger.Closed);
        Assert.Equal(0, host.PhoneCount);
        await Assert.ThrowsAsync<WebSocketException>(() => Phone.Connect(host.Port, key, origin: "http://example.org"));
        using (var own = await Phone.Connect(host.Port, key, origin: $"http://127.0.0.1:{host.Port}")) Assert.NotEmpty(own.Ticket);

        var phones = new List<Phone>();
        await WaitUntil(() => host.PhoneCount == 0);
        for (var index = 0; index < RemoteControlHost.MaximumPhones; index++) phones.Add(await Phone.Connect(host.Port, key));
        await WaitUntil(() => host.PhoneCount == RemoteControlHost.MaximumPhones);
        using (var tooMany = await Phone.Connect(host.Port, key)) Assert.Equal(WebSocketCloseStatus.PolicyViolation, tooMany.Closed);
        phones.ForEach(phone => phone.Dispose());
        await WaitUntil(() => host.PhoneCount == 0);
        Assert.Throws<ArgumentException>(() => new RemoteControlHost(IPAddress.Loopback, 0, new byte[4]));
    }

    [Fact]
    public async Task ThePageIsPublicAndPicturesNeedALivingConnection()
    {
        var key = RemoteControlHost.CreateKey();
        await using var host = Host(key);
        using var client = new HttpClient { BaseAddress = new($"http://127.0.0.1:{host.Port}") };
        using (var page = await client.GetAsync("/"))
        {
            Assert.Equal("text/html", page.Content.Headers.ContentType?.MediaType);
            Assert.Contains("default-src 'none'", page.Headers.GetValues("Content-Security-Policy").Single());
            var text = await page.Content.ReadAsStringAsync();
            Assert.Contains("<title>Fluxelier</title>", text);
            // The page loads nothing from the internet.
            Assert.DoesNotContain("https://", text);
            Assert.DoesNotContain(RemoteControlHost.Link(IPAddress.Loopback, 1, key).Split('#')[1], text);
        }
        var clip = Guid.NewGuid();
        string ticket;
        using (var phone = await Phone.Connect(host.Port, key))
        {
            ticket = phone.Ticket;
            await WaitUntil(() => host.PhoneCount == 1);
            Assert.Equal(Picture, await client.GetByteArrayAsync($"/picture/{ticket}/{clip}?2"));
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/picture/other/{clip}")).StatusCode);
        }
        await WaitUntil(() => host.PhoneCount == 0);
        foreach (var path in new[] { $"/picture/{ticket}/{clip}", "/../settings.json", "/phone", "/icon.png" })
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(path)).StatusCode);

        // Something that is no browser at all.
        using var raw = new TcpClient();
        await raw.ConnectAsync(IPAddress.Loopback, host.Port);
        await raw.GetStream().WriteAsync(new byte[] { 22, 3, 1, 2, 0, 13, 10, 13, 10 });
        Assert.Equal(0, await raw.GetStream().ReadAsync(new byte[16]));
    }

    [Fact]
    public async Task PhonesReceiveTheNewestStateAndHeldClipsEndWithTheConnection()
    {
        var key = RemoteControlHost.CreateKey();
        await using var host = Host(key);
        var set = new RemoteSet("Friday", false, [], [], []);
        host.Publish(set, Dark);
        var layer = Guid.NewGuid();
        using (var phone = await Phone.Connect(host.Port, key))
        {
            Assert.Equal("Friday", (await phone.Read())!.RootElement.GetProperty("set").GetProperty("name").GetString());
            Assert.True((await phone.Read())!.RootElement.GetProperty("live").GetProperty("blackout").GetBoolean());
            // A fast fader produces far more states than a phone needs.
            // Publish in bursts. A one-millisecond delay per sample can stretch a short
            // gesture to several seconds at Windows' default timer resolution.
            for (var step = 1; step <= 300; step++)
            {
                host.Publish(set, Dark with { Master = step / 300d });
                if (step % 10 == 0) await Task.Delay(10);
            }
            var received = 0;
            double master;
            do
            {
                master = (await phone.Read())!.RootElement.GetProperty("live").GetProperty("master").GetDouble();
                received++;
            } while (master < 1);
            Assert.InRange(received, 1, 40);

            await phone.Send($$"""{"action":"clip","id":"{{layer}}","slot":3,"value":1}""");
            await phone.Send($$"""{"action":"clip","id":"{{layer}}","slot":4,"value":1}""");
            await phone.Send($$"""{"action":"clip","id":"{{layer}}","slot":4,"value":0}""");
            Assert.Equal(3, (await Commands(host, 3)).Count);
        }
        Assert.Equal(new(RemoteAction.Clip, layer, 3, 0), Assert.Single(await Commands(host, 1)));
    }

    [Fact]
    public void LinksHaveTheKeyBehindTheHashAndFitIntoASmallCode()
    {
        var link = RemoteControlHost.Link(IPAddress.Parse("192.168.178.123"), 65535, Enumerable.Repeat((byte)0xFB, 16).ToArray());
        Assert.Equal("http://192.168.178.123:65535/#-_v7-_v7-_v7-_v7-_v7-w", link);
        Assert.Equal(33, QrCode.Encode(link).Size);
        Assert.All(RemoteControlHost.LocalAddresses(), address => Assert.False(IPAddress.IsLoopback(address)));
    }

    private static ClipDefinition Clip(string name, SourceKind kind = SourceKind.Generator, ClipTrigger trigger = ClipTrigger.Normal) =>
        new() { Kind = kind, Name = name, Source = kind == SourceKind.Generator ? GeneratorCatalog.StarterNames[0] : Path.GetFullPath(name + ".png"), Trigger = trigger };

    [Fact]
    public void ASessionOnlyOffersLiveControls()
    {
        var engine = new MixerEngine();
        var layer = engine.Project.Layers[1];
        engine.SetClip(layer.Id, 0, Clip("Tunnel"));
        engine.SetClip(layer.Id, 2, Clip("Flash", trigger: ClipTrigger.Hold));
        engine.SetPerformanceLocked(true);
        var went = 0;
        var session = new RemoteSession(engine) { CueReady = () => true, GoCue = () => went++ };
        void Do(RemoteAction action, Guid? id = null, int slot = 0, double value = 1) => session.Apply(new(action, id, slot, value));

        var set = session.DescribeSet();
        Assert.Equal(["Tunnel", null, "Flash"], set.Layers[1].Clips.Take(3).Select(clip => clip?.Name));
        Assert.Equal("hold", set.Layers[1].Clips[2]!.Start);
        Do(RemoteAction.Clip, layer.Id, 2);
        Assert.Equal(2, session.DescribeLive().Layers[1].Slot);
        Do(RemoteAction.Clip, layer.Id, 2, 0);
        Assert.Null(session.DescribeLive().Layers[1].Slot);
        Do(RemoteAction.Column);
        Do(RemoteAction.Opacity, layer.Id, 0, .25);
        Do(RemoteAction.Solo, layer.Id);
        Do(RemoteAction.Macro, slot: 7, value: .5);
        Do(RemoteAction.Macro, slot: 99);
        var live = session.DescribeLive();
        Assert.Equal((0, .25, true, .5), (live.Layers[1].Slot, live.Layers[1].Opacity, live.Layers[1].Solo, live.Macros[7]));
        // The phone names the state it wants, so two taps on two phones do not cancel each other.
        Do(RemoteAction.Blackout);
        Do(RemoteAction.Blackout);
        Assert.True(engine.Project.Blackout);
        Do(RemoteAction.Autopilot);
        Do(RemoteAction.Autopilot);
        Assert.True(engine.AutopilotRunning);
        engine.AdvanceAutopilot(_ => new(true), _ => false, _ => null);
        engine.AdvanceAutopilot(_ => new(true), _ => false, _ => null);
        live = session.DescribeLive();
        Assert.Equal(2, live.Layers[1].Next);
        Assert.Matches("^next in [0-9]+ beats$", live.Layers[1].Note);
        Do(RemoteAction.CueGo);
        Assert.Equal(1, went);
        Do(RemoteAction.FeedPlay, layer.Id);
        Do(RemoteAction.StopAll);
        Assert.Null(layer.ActiveClip);
        Assert.False(engine.AutopilotRunning);
        Assert.Equal(0, engine.UndoCount - 2);
    }

    [Fact]
    public void FeedsCanBeStartedPausedAndContinued()
    {
        var engine = new MixerEngine();
        var feed = engine.Project.Layers[0];
        engine.SetClip(feed.Id, 0, Clip("Menu", SourceKind.Image));
        engine.SetClip(feed.Id, 1, Clip("Shader"));
        engine.SetClip(feed.Id, 3, Clip("Offer", SourceKind.Image));
        engine.SetProjectMode(SetMode.Presentation);
        var session = new RemoteSession(engine);
        void Tick() { var targets = engine.PlaylistPreparations(); engine.AdvancePlaylists(targets.Contains(targets.FirstOrDefault()!) ? _ => new(true) : _ => default, _ => false, _ => null); }
        Assert.Equal([true, false, false, true], session.DescribeSet().Layers[0].Clips.Take(4).Select(clip => clip is not null));
        session.Apply(new(RemoteAction.FeedPlay, feed.Id, 3));
        Tick();
        Assert.Equal((3, 0), (feed.ActiveSlot, session.DescribeLive().Layers[0].Next));
        session.Apply(new(RemoteAction.FeedPause, feed.Id));
        Assert.True(session.DescribeLive().Layers[0].Paused);
        session.Apply(new(RemoteAction.FeedPlay, feed.Id, Value: 0));
        Assert.Equal((3, false), (feed.ActiveSlot, session.DescribeLive().Layers[0].Paused));
        session.Apply(new(RemoteAction.FeedPlay, feed.Id, Value: 0));
        for (var step = 0; step < 3; step++) { engine.AdvanceShow(); Tick(); }
        Assert.Equal(0, feed.ActiveSlot);
        session.Apply(new(RemoteAction.Stop, feed.Id));
        Assert.Null(feed.ActiveClip);
    }
}
