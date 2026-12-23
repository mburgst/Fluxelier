using System.Buffers;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace VideoMixer.Media;

/// <summary>One readback slot handed from the Program GL callback to the Spout sender.</summary>
internal sealed class SpoutOutput
{
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _ready = new(0, 1);
    private readonly byte[] _pixels;
    private readonly byte[] _row;
    private int _slotInUse;
    private int _wakePending;
    private long _lastSample;
    private int _blackout;
    private bool _lastBlackout;
    private bool _sampleBlackout;
    private string _status = "Starting Spout output…";

    internal SpoutOutput(string name, int height)
    {
        if (height is not (720 or 1080)) throw new ArgumentOutOfRangeException(nameof(height));
        Name = name;
        Height = height;
        Width = height * 16 / 9;
        _pixels = new byte[Width * Height * 4];
        _row = ArrayPool<byte>.Shared.Rent(Width * 4);
        Completion = Task.Run(RunAsync);
    }

    internal string Name { get; }
    internal int Width { get; }
    internal int Height { get; }
    internal Task Completion { get; }
    internal string Status => Volatile.Read(ref _status);

    internal void SetBlackout(bool value)
    {
        var old = Interlocked.Exchange(ref _blackout, value ? 1 : 0);
        if (value && old == 0 && !Completion.IsCompleted && !_stop.IsCancellationRequested) Wake();
    }

    private void Wake()
    {
        if (Interlocked.Exchange(ref _wakePending, 1) == 0) _ready.Release();
    }

    internal void Sample(Action<byte[]> readProgram)
    {
        var now = Stopwatch.GetTimestamp();
        var black = Volatile.Read(ref _blackout) != 0;
        if (Completion.IsCompleted || _stop.IsCancellationRequested ||
            (black == _lastBlackout && Stopwatch.GetElapsedTime(_lastSample, now).TotalMilliseconds < 1000d / 30) ||
            Interlocked.CompareExchange(ref _slotInUse, 1, 0) != 0) return;
        try
        {
            if (!black) readProgram(_pixels);
            _sampleBlackout = black;
            _lastSample = now;
            _lastBlackout = black;
            Volatile.Write(ref _slotInUse, 2);
            Wake();
        }
        catch
        {
            Volatile.Write(ref _slotInUse, 0);
            throw;
        }
    }

    private async Task RunAsync()
    {
        try
        {
            using var sender = SpoutNative.Open(Name, send: true);
            var sending = $"Sending {Width} × {Height} as {Name}";
            while (true)
            {
                await _ready.WaitAsync(_stop.Token).ConfigureAwait(false);
                Volatile.Write(ref _wakePending, 0);
                _stop.Token.ThrowIfCancellationRequested();
                var buffered = Interlocked.CompareExchange(ref _slotInUse, 3, 2) == 2;
                var blackout = Volatile.Read(ref _blackout) != 0;
                // Blackout can reach receivers even when the Program window is minimized and GL is idle.
                if (!buffered && (!blackout || Interlocked.CompareExchange(ref _slotInUse, 3, 0) != 0)) continue;
                if (!buffered || _sampleBlackout || blackout) FillBlack();
                else FlipRows();
                var result = SpoutNative.Send(sender, _pixels, (uint)Width, (uint)Height);
                if (result <= 0) throw new InvalidOperationException("The Spout sender could not publish Program. Check the graphics adapter and sender name.");
                Volatile.Write(ref _status, sending);
                Volatile.Write(ref _slotInUse, 0);
            }
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException or DllNotFoundException or
            BadImageFormatException or EntryPointNotFoundException)
        {
            Volatile.Write(ref _status, error.Message);
        }
        finally { ArrayPool<byte>.Shared.Return(_row); }
    }

    private void FillBlack() => MemoryMarshal.Cast<byte, uint>(_pixels.AsSpan()).Fill(0xff000000);

    private void FlipRows()
    {
        var stride = Width * 4;
        var scratch = _row.AsSpan(0, stride);
        for (var y = 0; y < Height / 2; y++)
        {
            var top = _pixels.AsSpan(y * stride, stride);
            var bottom = _pixels.AsSpan((Height - 1 - y) * stride, stride);
            top.CopyTo(scratch);
            bottom.CopyTo(top);
            scratch.CopyTo(bottom);
        }
    }

    internal async Task StopAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        await Completion.ConfigureAwait(false);
    }

    internal void Fail(string message)
    {
        Volatile.Write(ref _status, message);
        _stop.Cancel();
    }
}
