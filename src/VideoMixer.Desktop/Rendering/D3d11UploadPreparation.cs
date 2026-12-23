using System.Diagnostics;
using System.Runtime.InteropServices;
using VideoMixer.Media;

namespace VideoMixer.Desktop.Rendering;

/// <summary>One uploader per output group with a private device and up to three images per source.</summary>
internal sealed class D3d11UploadPreparation : IDisposable
{
    internal const int MaximumSources = 12;
    private readonly D3d11Reference _adapter;
    private readonly object _gate = new();
    private readonly List<Source> _sources = new(MaximumSources);
    private readonly AutoResetEvent _wake = new(false);
    private readonly TaskCompletionSource _completed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile bool _stopping;

    internal D3d11UploadPreparation(D3d11Reference adapter)
    {
        _adapter = adapter;
        var thread = new Thread(Run) { IsBackground = true, Name = "Fluxelier D3D11 uploader" };
        thread.Start();
    }

    internal Task Completion => _completed.Task;

    internal Source? Register(VideoFrame frame, VideoUploadScope scope, uint width, uint height, bool packed, long version, long now)
    {
        lock (_gate)
        {
            if (_stopping || _sources.Count == MaximumSources) return null;
            var source = new Source(frame, scope, width, height, packed, version, now);
            _sources.Add(source);
            frame.FileFramePublished += Wake;
            _wake.Set();
            return source;
        }
    }

    internal void Retire(Source source)
    {
        lock (_gate)
        {
            if (_stopping || source.Retired) return;
            source.Retire();
            source.Frame.FileFramePublished -= Wake;
            _wake.Set();
        }
    }

    internal void Wake()
    {
        lock (_gate)
        {
            if (!_stopping) _wake.Set();
        }
    }

    private void Run()
    {
        var active = new List<Source>(MaximumSources);
        var retired = new List<Source>(MaximumSources);
        var writes = new List<Image>(D3d11UploadPool.MaxSlots);
        try
        {
            using var gpuCompleted = new AutoResetEvent(false);
            using var context = new D3d11Interop.TransferContext(_adapter);
            using var pool = new D3d11UploadPool(context);
            using var fence = context.CreateFence();
            WaitHandle[] wakeOrCompletion = [_wake, gpuCompleted];
            ulong submitted = 0;
            var nextSource = 0;
            long lastTrim = 0;
            while (!_stopping)
            {
                lock (_gate)
                {
                    if (_stopping) break;
                    active.Clear();
                    foreach (var source in _sources)
                        if (source.Retired) retired.Add(source);
                        else active.Add(source);
                }

                foreach (var source in retired) source.Discard();
                if (retired.Count != 0)
                {
                    lock (_gate)
                        foreach (var source in retired) _sources.Remove(source);
                    retired.Clear();
                }

                var now = Stopwatch.GetTimestamp();
                if (Stopwatch.GetElapsedTime(lastTrim, now) >= TimeSpan.FromMilliseconds(250))
                {
                    pool.Trim(now, submitted);
                    lastTrim = now;
                }

                for (var offset = 0; offset < active.Count && writes.Count < D3d11UploadPool.MaxSlots; offset++)
                {
                    var source = active[(nextSource + offset) % active.Count];
                    if (!source.Retired && source.Stage(context, pool, submitted) is { } image) writes.Add(image);
                }
                if (writes.Count == 0)
                {
                    pool.RetryUnsubmittedMaps(submitted + 1);
                    _wake.WaitOne(TimeSpan.FromMilliseconds(250));
                    continue;
                }

                nextSource = (nextSource + writes.Count) % active.Count;
                context.Submit(fence, ++submitted);
                fence.SignalEventOnCompletion(submitted, gpuCompleted.SafeWaitHandle);
                while (!_stopping && !HasCompleted(fence, submitted)) WaitHandle.WaitAny(wakeOrCompletion);
                if (_stopping) break;
                var readyAt = Stopwatch.GetTimestamp();
                foreach (var image in writes) image.Complete(readyAt);
                writes.Clear();
            }
        }
        catch (Exception error) when (error is COMException or InvalidOperationException or ArgumentException)
        {
            AppLog.Write("D3D11 background staging unavailable. " + error.Message);
        }
        finally
        {
            Dispose();
            foreach (var source in _sources) source.Discard();
            _sources.Clear();
            _adapter.Dispose();
            _wake.Dispose();
            _completed.TrySetResult();
        }
    }

    private static bool HasCompleted(D3d11Fence fence, ulong submitted)
    {
        var completed = fence.ReadCompletedValue();
        if (completed == ulong.MaxValue) throw new InvalidOperationException("The upload device was removed.");
        return completed >= submitted;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_stopping) return;
            _stopping = true;
            foreach (var source in _sources)
            {
                if (!source.Retired) source.Frame.FileFramePublished -= Wake;
                source.Retire();
            }
            _wake.Set();
        }
    }

    internal sealed class Source(VideoFrame frame, VideoUploadScope scope, uint width, uint height, bool packed, long version, long now)
    {
        internal VideoFrame Frame { get; } = frame;
        internal VideoUploadScope Scope { get; } = scope;
        // A displayed image and an image still being read by the GPU can coexist with the next upload.
        // The extra native texture is allocated only when the first two are occupied.
        internal readonly Image[] Images = [new(), new(), new()];
        internal long LastUse = now;
        private long _attempted = version, _committed = version;
        private int _retired;

        internal bool Retired => Volatile.Read(ref _retired) != 0;
        internal void Retire() => Volatile.Write(ref _retired, 1);
        internal void Commit(long value) => Volatile.Write(ref _committed, value);

        internal Image? Stage(D3d11Interop.TransferContext context, D3d11UploadPool pool, ulong submitted)
        {
            var lowerBound = Math.Max(_attempted, Volatile.Read(ref _committed));
            if (Frame.Version <= lowerBound) return null;
            var image = RentImage(Frame.Version);
            if (image is null) return null;
            var stagingAt = Stopwatch.GetTimestamp();
            var staging = pool.StageLatest(width, height, Frame, lowerBound, packed, submitted + 1, submitted,
                stagingAt, out var captured, out var copyTicks);
            image.StagingTicks = Stopwatch.GetTimestamp() - stagingAt;
            image.PixelCopyTicks = copyTicks;
            _attempted = Math.Max(_attempted, captured);
            if (pool.Unavailable) throw new InvalidOperationException("The private upload device could not map its staging texture.");
            if (staging == 0)
            {
                image.Release();
                return null;
            }

            if (image.Native is null)
                (image.Native, image.SharedHandle) = context.CreateUploadImage(width, height);
            context.CopyUpload(image.Native, staging);
            image.Version = _attempted = captured;
            return image;
        }

        private Image? RentImage(long version)
        {
            if (Images[0].TryBeginUpload()) return Images[0];
            if (Images[1].TryBeginUpload()) return Images[1];
            foreach (var image in Images)
                if (image.TryReplaceUnread(version)) return image;
            return Images[2].TryBeginUpload() ? Images[2] : null;
        }

        internal void Discard()
        {
            foreach (var image in Images) image.Native?.Dispose();
        }
    }

    internal sealed class Image
    {
        private const int Free = 0, Uploading = 1, Ready = 2, Reading = 3;
        private const long StateMask = 3;
        private long _state;
        internal D3d11Reference? Native;
        internal nint SharedHandle;
        internal long Version, ReadyAt, StagingTicks, PixelCopyTicks;
        internal bool TryGetReady(out long observed, out long version)
        {
            observed = Volatile.Read(ref _state);
            version = Version;
            return (observed & StateMask) == Ready && Volatile.Read(ref _state) == observed;
        }

        internal bool TryBeginUpload()
        {
            var observed = Volatile.Read(ref _state);
            return (observed & StateMask) == Free && TryTransition(observed, Uploading);
        }
        internal bool TryReplaceUnread(long newest)
        {
            return TryGetReady(out var observed, out var ready) && newest - ready >= 2 && TryTransition(observed, Uploading);
        }
        internal bool TryRead(long observed) => TryTransition(observed, Reading);
        internal bool TryDiscardReady(long observed) => TryTransition(observed, Free);
        internal void Release() => Volatile.Write(ref _state, NextState(_state, Free));
        internal void Complete(long readyAt)
        {
            ReadyAt = readyAt;
            Volatile.Write(ref _state, NextState(_state, Ready));
        }

        // A ready slot may be recycled before the render owner claims it. Compare the generation as well as the state.
        private bool TryTransition(long observed, int state) =>
            Interlocked.CompareExchange(ref _state, NextState(observed, state), observed) == observed;

        private static long NextState(long observed, int state) => ((observed & ~StateMask) + 4) | (uint)state;
    }
}
