using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Fluxelier.Core;

namespace Fluxelier.Media;

/// <summary>
/// Shows Program on lamps in the network. The GL callback hands over a small picture, and a dedicated thread turns it into colors and
/// sends them. The packets have no answer, so an unreachable controller is not noticed here.
/// </summary>
internal sealed class LedOutput : IProgramReader, IDisposable
{
    internal const int PictureWidth = 320, PictureHeight = 180, FramesPerSecond = 40;
    private const int FrameBuffers = 4;
    // Controllers return to their own program if nothing arrives for some time. A paused picture is therefore sent again.
    private static readonly TimeSpan Repeat = TimeSpan.FromMilliseconds(800);
    private readonly ConcurrentQueue<byte[]> _free = [];
    private readonly BlockingCollection<byte[]> _filled = [];
    private readonly Socket _socket = new(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp) { EnableBroadcast = true };
    private readonly byte[] _packet = new byte[DdpPacket.HeaderBytes + DdpPacket.MaximumData];
    private readonly Thread _thread;
    private readonly long _origin = Stopwatch.GetTimestamp();
    private readonly Lock _colors = new();
    private Lane[] _lanes;
    private long _lastSlot = -1, _frames;
    private string? _error;
    private bool _disposed;

    private sealed class Lane(LedFixture fixture)
    {
        public LedFixture Fixture { get; } = fixture;
        public LedSampler Sampler { get; } = new(fixture, PictureWidth, PictureHeight);
        public IPEndPoint Target { get; } = new(IPAddress.Parse(fixture.Address), fixture.Protocol == LedProtocol.Ddp ? DdpPacket.Port : ArtNetPacket.Port);
        public bool Uses(Lane other) => Target.Equals(other.Target) && Fixture.Universe == other.Fixture.Universe && Fixture.Lamps >= other.Fixture.Lamps;
    }

    /// <summary>Tests receive on a port of their own.</summary>
    internal int? PortForTest { get; init; }
    internal long Frames => Interlocked.Read(ref _frames);
    internal string? Error => Volatile.Read(ref _error);

    internal LedOutput(IEnumerable<LedFixture> fixtures)
    {
        _lanes = Lanes(fixtures);
        for (var i = 0; i < FrameBuffers; i++) _free.Enqueue(new byte[PictureWidth * PictureHeight * 4]);
        _thread = new(Run) { IsBackground = true, Name = "Lamps" };
        _thread.Start();
    }

    private static Lane[] Lanes(IEnumerable<LedFixture> fixtures) => fixtures.Where(fixture => fixture.Problem is null).Select(fixture => new Lane(fixture)).ToArray();

    /// <summary>Takes effect with the next frame. Lamps that no longer belong to the list go out.</summary>
    internal void Update(IEnumerable<LedFixture> fixtures) => Volatile.Write(ref _lanes, Lanes(fixtures));

    internal byte[]? CopyColors(Guid fixture)
    {
        lock (_colors) return Array.Find(Volatile.Read(ref _lanes), lane => lane.Fixture.Id == fixture)?.Sampler.Colors.ToArray();
    }

    public int Width => PictureWidth;
    public int Height => PictureHeight;

    public bool IsDue(long now)
    {
        var slot = (now - _origin) * FramesPerSecond / Stopwatch.Frequency;
        if (slot <= _lastSlot || _filled.IsAddingCompleted || Volatile.Read(ref _lanes).Length == 0) return false;
        _lastSlot = slot;
        return true;
    }

    public bool TryRent(out byte[] pixels)
    {
        if (_free.TryDequeue(out pixels!)) return true;
        pixels = [];
        return false;
    }

    public void Return(byte[] pixels) => _free.Enqueue(pixels);
    public void CountMissed() { }

    public void Submit(byte[] pixels, long timestamp)
    {
        try { _filled.Add(pixels); }
        catch (InvalidOperationException) { _free.Enqueue(pixels); }
    }

    private void Run()
    {
        var shown = Volatile.Read(ref _lanes);
        byte sequence = 0;
        while (!_filled.IsCompleted)
        {
            var arrived = _filled.TryTake(out var pixels, Repeat);
            var lanes = Volatile.Read(ref _lanes);
            if (!ReferenceEquals(lanes, shown))
            {
                TurnOff(shown.Where(old => !lanes.Any(lane => lane.Uses(old))), sequence);
                shown = lanes;
            }
            if (arrived)
            {
                lock (_colors) foreach (var lane in shown) lane.Sampler.Read(pixels);
                _free.Enqueue(pixels!);
            }
            if (Interlocked.Read(ref _frames) == 0 && !arrived) continue;
            foreach (var lane in shown) Send(lane, lane.Sampler.Colors, sequence);
            sequence++;
            if (arrived) Interlocked.Increment(ref _frames);
        }
        TurnOff(shown, sequence);
    }

    private void TurnOff(IEnumerable<Lane> lanes, byte sequence)
    {
        foreach (var lane in lanes) Send(lane, new byte[lane.Sampler.Colors.Length], sequence);
    }

    private void Send(Lane lane, byte[] colors, byte sequence)
    {
        var target = PortForTest is { } port ? new IPEndPoint(lane.Target.Address, port) : lane.Target;
        try
        {
            void SendPacket(int length) => _socket.SendTo(_packet, 0, length, SocketFlags.None, target);
            if (lane.Fixture.Protocol == LedProtocol.Ddp) DdpPacket.Send(colors, sequence, _packet, SendPacket);
            else ArtNetPacket.Send(colors, lane.Fixture.Universe, sequence, _packet, SendPacket);
            Volatile.Write(ref _error, null);
        }
        // A cable can come back. The next frame tries again.
        catch (SocketException error) { Volatile.Write(ref _error, $"{lane.Fixture.Name} · {error.Message}"); }
    }

    /// <summary>The lamps go out before the connection ends.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _filled.CompleteAdding();
        _thread.Join(TimeSpan.FromSeconds(2));
        _socket.Dispose();
    }
}
