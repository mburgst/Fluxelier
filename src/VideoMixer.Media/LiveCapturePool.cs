using System.Diagnostics;
using VideoMixer.Core;

namespace VideoMixer.Media;

/// <summary>One consumer of a shared, latest-frame video device.</summary>
public sealed class LiveCaptureLease : IDisposable, IAsyncDisposable
{
    public const int Width = 640;
    public const int Height = 360;
    private readonly LiveCapturePool _owner;
    private readonly LiveCapture _capture;
    private readonly object _sync = new();
    private Task? _cleanup;

    internal LiveCaptureLease(LiveCapturePool owner, LiveCapture capture)
    {
        _owner = owner;
        _capture = capture;
    }

    internal bool IsTerminal => Volatile.Read(ref _cleanup) is not null || _capture.IsTerminal;
    public bool IsReady => Frame is not null;
    public bool IsStale => Volatile.Read(ref _cleanup) is null && _capture.IsStale;
    public VideoFrame? Frame => Volatile.Read(ref _cleanup) is null ? _capture.FreshFrame : null;
    public string? Error => Volatile.Read(ref _cleanup) is null ? _capture.Error : null;
    public string Status => Volatile.Read(ref _cleanup) is not null ? "Video input stopped" : _capture.Status;

    private Task Release()
    {
        lock (_sync) return _cleanup ??= _owner.Release(_capture);
    }

    public void Dispose() => _ = Release();
    public ValueTask DisposeAsync() => new(Release());
}

internal sealed class LiveCapturePool(ILiveCaptureBackend backend)
{
    private const int MaxDevices = 8;
    private readonly object _sync = new();
    private readonly Dictionary<string, LiveCapture> _active = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Task> _retiring = new(StringComparer.Ordinal);

    public Task<IReadOnlyList<LiveCaptureDevice>> ListDevicesAsync(CancellationToken cancellation) =>
        backend.ListDevicesAsync(cancellation);

    public int ActiveCount
    {
        get { lock (_sync) return _active.Values.Count(capture => !capture.IsTerminal); }
    }

    public LiveCaptureLease Acquire(string id)
    {
        if (!LiveCaptureDeviceId.IsValid(id)) throw new ArgumentException("Invalid video device identifier.", nameof(id));
        lock (_sync)
        {
            PruneRetirements();
            if (_active.TryGetValue(id, out var current) && !current.IsTerminal)
            {
                current.Owners++;
                return new(this, current);
            }

            var wasOpen = current is not null || _retiring.ContainsKey(id);
            if (!wasOpen && _active.Count + _retiring.Keys.Count(key => !_active.ContainsKey(key)) >= MaxDevices)
                throw new InvalidOperationException($"At most {MaxDevices} video devices can be active or stopping.");

            var previous = current?.Stop() ?? _retiring.GetValueOrDefault(id, Task.CompletedTask);
            var capture = new LiveCapture(id, backend, previous);
            _retiring.Remove(id);
            _active[id] = capture;
            return new(this, capture);
        }
    }

    public Task Release(LiveCapture capture)
    {
        lock (_sync)
        {
            if (--capture.Owners > 0) return Task.CompletedTask;
            var retirement = capture.Stop();
            if (ReferenceEquals(_active.GetValueOrDefault(capture.Id), capture))
            {
                _active.Remove(capture.Id);
                if (!retirement.IsCompleted) _retiring[capture.Id] = retirement;
            }
            return retirement;
        }
    }

    public Task StopAll()
    {
        lock (_sync)
        {
            PruneRetirements();
            foreach (var (id, capture) in _active)
            {
                var retirement = capture.Stop();
                if (!retirement.IsCompleted) _retiring[id] = retirement;
            }
            _active.Clear();
            return Task.WhenAll(_retiring.Values);
        }
    }

    private void PruneRetirements()
    {
        foreach (var id in _retiring.Keys.Where(id => _retiring[id].IsCompleted).ToArray()) _retiring.Remove(id);
    }
}

internal sealed class LiveCapture
{
    private static readonly TimeSpan FirstFrameDeadline = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan StallDeadline = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan WatchdogInterval = TimeSpan.FromMilliseconds(100);
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _previous;
    private readonly object _native = new();
    private VideoFrame? _frame;
    private byte[]? _write;
    private long _lastFrame;
    private string? _error;
    private volatile bool _stopped;
    private bool _beganNative;
    public string Id { get; }
    public Task Completion { get; }
    // Owner counts are accessed only under the pool lock.
    public int Owners { get; set; } = 1;
    public bool IsTerminal => _stopped || Volatile.Read(ref _error) is not null || Completion.IsCompleted || IsStale;
    public bool IsStale => Volatile.Read(ref _lastFrame) is var last && last != 0 && Stopwatch.GetElapsedTime(last) >= StallDeadline;
    public VideoFrame? FreshFrame => !IsTerminal && Volatile.Read(ref _lastFrame) != 0 ? _frame : null;
    public string? Error => Volatile.Read(ref _error) ?? (IsStale && !_stopped ? "Video signal stopped. Check the connection, then launch the clip again." : null);
    public string Status => Error is { } error ? error : _stopped ? "Video input stopped" : FreshFrame is null ? "Opening video input…" : "Live video · 640×360";

    public LiveCapture(string id, ILiveCaptureBackend backend, Task previous)
    {
        Id = id;
        _previous = previous;
        Completion = Task.Run(() => Run(backend));
    }

    private async Task Run(ILiveCaptureBackend backend)
    {
        var token = _stop.Token;
        try
        {
            await _previous.WaitAsync(token).ConfigureAwait(false);
            lock (_native)
            {
                token.ThrowIfCancellationRequested();
                _beganNative = true;
            }
            var started = Stopwatch.GetTimestamp();
            _frame = new(LiveCaptureLease.Width, LiveCaptureLease.Height);
            _write = new byte[LiveCaptureLease.Width * LiveCaptureLease.Height * 4];
            // A backend can throw synchronously (including a failed native process open).
            var capture = backend.CaptureAsync(Id, () => _write!, Publish, token);
            while (!capture.IsCompleted && !token.IsCancellationRequested)
            {
                await Task.WhenAny(capture, Task.Delay(WatchdogInterval, token)).ConfigureAwait(false);
                if (token.IsCancellationRequested || capture.IsCompleted) break;
                var last = Volatile.Read(ref _lastFrame);
                if (last == 0 && Stopwatch.GetElapsedTime(started) >= FirstFrameDeadline)
                {
                    Fail("No video frames arrived. Check the device, its signal and whether another app is using it.");
                    break;
                }
                if (last != 0 && Stopwatch.GetElapsedTime(last) >= StallDeadline)
                {
                    Fail("Video signal stopped. Check the connection, then launch the clip again.");
                    break;
                }
            }
            await capture.ConfigureAwait(false);
            if (!token.IsCancellationRequested)
                Fail("Video signal stopped. Check the connection, then launch the clip again.");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (!token.IsCancellationRequested)
                Fail(error is IOException or InvalidOperationException ? error.Message : "Video input failed. Verify the local video capture tools.");
        }
        finally { lock (_native) _stop.Dispose(); }
    }

    private void Publish()
    {
        if (_stopped) return;
        _write = _frame!.Publish(_write!);
        Volatile.Write(ref _lastFrame, Stopwatch.GetTimestamp());
    }

    private void Fail(string error)
    {
        Volatile.Write(ref _error, error);
        Stop();
    }

    public Task Stop()
    {
        lock (_native)
        {
            _stopped = true;
            try { _stop.Cancel(); } catch (ObjectDisposedException) { }
            // Cancelling a request that was still waiting for its predecessor
            // preserves the actual native retirement without chaining more workers.
            return _beganNative ? Completion : _previous;
        }
    }
}
