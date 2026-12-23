using System.Buffers;
using System.Diagnostics;
using System.Threading.Channels;
using Microsoft.ML.OnnxRuntime;

namespace VideoMixer.Media;

internal sealed class ModelDepthSample
{
    private ModelDepthMap? _map;
    private long _captured, _lastRequest;
    private int _retired, _pending;

    internal bool IsRetired => Volatile.Read(ref _retired) != 0;
    internal ModelDepthMap? Latest => Stopwatch.GetElapsedTime(Volatile.Read(ref _captured)) <= TimeSpan.FromSeconds(1.5)
        ? Volatile.Read(ref _map) : null;

    internal bool TryBegin(long now)
    {
        if (IsRetired || _lastRequest != 0 && Stopwatch.GetElapsedTime(_lastRequest, now).TotalMilliseconds < 200)
            return false;
        if (Interlocked.CompareExchange(ref _pending, 1, 0) != 0) return false;
        _lastRequest = now;
        return true;
    }

    internal void Complete(ModelDepthMap? map, long captured)
    {
        Volatile.Write(ref _map, map);
        Volatile.Write(ref _captured, captured);
        Volatile.Write(ref _pending, 0);
    }

    internal void Retire() => Volatile.Write(ref _retired, 1);
}

/// <summary>One local CPU session and a bounded queue shared by the pool's GL surfaces.</summary>
internal sealed class ModelDepthWorker
{
    private const int Capacity = 4;
    private readonly Channel<Request> _queue = Channel.CreateBounded<Request>(Capacity);
    private readonly CancellationTokenSource _stop = new();
    private readonly object _lifecycle = new();
    private Task? _work;
    private Task? _retirement;
    private int _outstanding;
    private string? _error;

    internal string? Error => Volatile.Read(ref _error);

    internal void Sample(ModelDepthSample sample, int width, int height, Action<byte[]> capture)
    {
        if (Error is not null || _stop.IsCancellationRequested) return;
        if (Interlocked.Increment(ref _outstanding) > Capacity)
        {
            Interlocked.Decrement(ref _outstanding);
            return;
        }
        var now = Stopwatch.GetTimestamp();
        if (!sample.TryBegin(now))
        {
            Interlocked.Decrement(ref _outstanding);
            return;
        }
        var pixels = ArrayPool<byte>.Shared.Rent(width * height * 4);
        var submitted = false;
        try
        {
            capture(pixels);
            lock (_lifecycle)
            {
                if (_retirement is null && Error is null)
                {
                    submitted = _queue.Writer.TryWrite(new(sample, pixels, width, height, now));
                    if (submitted) _work ??= Task.Run(RunAsync);
                }
            }
        }
        finally
        {
            if (!submitted)
            {
                ArrayPool<byte>.Shared.Return(pixels);
                sample.Complete(null, now);
                Interlocked.Decrement(ref _outstanding);
            }
        }
    }

    private async Task RunAsync()
    {
        try
        {
            _stop.Token.ThrowIfCancellationRequested();
            using var detector = new ModelDepthDetector();
            await foreach (var request in _queue.Reader.ReadAllAsync(_stop.Token).ConfigureAwait(false))
            {
                try
                {
                    if (!request.Sample.IsRetired && Stopwatch.GetElapsedTime(request.Captured).TotalSeconds < 1)
                        request.Sample.Complete(detector.Estimate(request.Pixels, request.Width, request.Height, _stop.Token), request.Captured);
                    else request.Sample.Complete(null, request.Captured);
                }
                finally { Release(request); }
            }
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
        catch (OnnxRuntimeException) when (_stop.IsCancellationRequested) { }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or OnnxRuntimeException or DllNotFoundException)
        {
            Volatile.Write(ref _error, "Depth model unavailable · " + error.Message);
        }
        finally
        {
            _queue.Writer.TryComplete();
            while (_queue.Reader.TryRead(out var request)) Release(request);
        }
    }

    private void Release(Request request)
    {
        ArrayPool<byte>.Shared.Return(request.Pixels);
        Interlocked.Decrement(ref _outstanding);
    }

    internal Task Stop()
    {
        lock (_lifecycle)
        {
            if (_retirement is not null) return _retirement;
            _queue.Writer.TryComplete();
            _stop.Cancel();
            return _retirement = FinishAsync();
        }
    }

    private async Task FinishAsync()
    {
        if (_work is not null) await _work.ConfigureAwait(false);
        _stop.Dispose();
    }

    private readonly record struct Request(ModelDepthSample Sample, byte[] Pixels, int Width, int Height, long Captured);
}
