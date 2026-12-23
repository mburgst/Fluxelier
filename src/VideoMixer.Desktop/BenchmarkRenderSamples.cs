using System.Diagnostics;
using Avalonia.Rendering.Composition.Transport;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

internal sealed record BenchmarkOutput(string Name, string Device, int CompositionWidth, int CompositionHeight,
    int WindowPixelWidth, int WindowPixelHeight, int SampledCallbacks, long RenderCallbacks, bool SampleLimitReached,
    double RenderCallbacksPerSecond, double CallbackMedianMilliseconds, double CallbackP95Milliseconds,
    double CallbackP99Milliseconds, double IntervalP99Milliseconds, int IntervalsOver50Milliseconds,
    double FirstAllLayersMilliseconds, long SourceVersionGaps, long RepeatedSourceSamples,
    long TextureUploadCount, long TextureUploadBytes, double UploadCpuTotalMilliseconds,
    double UploadLockWaitTotalMilliseconds, double UploadCpuP95Milliseconds,
    double CompositionWithoutUploadCpuP95Milliseconds, double PresentationCpuP95Milliseconds,
    double IntervalsWithin17MillisecondsPercent, double UploadCpuP99Milliseconds, double NativeUploadCpuP95Milliseconds,
    BenchmarkFrameCadence Cadence);

internal sealed record BenchmarkFrameCadence(double IntervalP95Milliseconds, double LongestIntervalMilliseconds,
    int IntervalsOver25Milliseconds, double LongestRunWithoutIntervalOver25Milliseconds,
    long DeferredSourceSamples, double MaximumReusedTextureAgeMilliseconds, double LongestIntervalBeforeCallbackMilliseconds,
    double LongestIntervalCallbackMilliseconds, double LongestIntervalUploadMilliseconds);

internal readonly record struct BenchmarkRenderFrame(long Start, long End, int Source, long Version, long UploadBytes,
    long UploadCpu, long NativeUploadCpu, long TextureStorageCpu, long CompositionCpu, long ShaderCompileCpu,
    int Uploads, int StorageChanges, FileFrameDecodeSamples? DecodeSamples, long UpdateStart, long UpdateEnd, long GcPauseTicks,
    bool PreviousHandoffPending, BenchmarkSharedUploadPhases SharedUpload);

internal readonly record struct BenchmarkSharedUploadPhases(long Staging, long Direct, long Copy, long Submission,
    long Map, long Transfer, long Unmap, long PreparedImport);

internal readonly record struct BenchmarkCompositionPhase(int Batches, int PeakUpdates, double LongestBatchWaitMilliseconds,
    double LongestCompositorRenderMilliseconds);

internal readonly record struct BenchmarkTargetPass(long Processed, long FirstTarget, long LastTarget, long Rendered);
internal readonly record struct BenchmarkBatchPublications(int Batches, int Images, double? PublicationToCommitP95Milliseconds,
    double? PublicationToCommitMaximumMilliseconds, double? CommitToProcessedP95Milliseconds,
    double? CommitToProcessedMaximumMilliseconds, int SnapshotJobs, double? ProcessedToSnapshotP95Milliseconds,
    double? ProcessedToSnapshotMaximumMilliseconds, int ObservedDirectFrames, double? DirectPublicationToDrawP95Milliseconds,
    double? DirectPublicationToDrawMaximumMilliseconds);

internal sealed class BenchmarkCompositionBatches
{
    private readonly List<BatchTiming> _batches = [];
    private readonly List<DirectTiming> _directFrames = [];
    private CompositionBatch? _previous;
    internal bool SampleLimitReached { get; private set; }

    private sealed class BatchTiming(long start)
    {
        public long Start = start;
        public long FirstPublication, Commit;
        public long Processed;
        public long Rendered;
        public string? ThreadName;
        public int Updates, Publications;
        public List<SnapshotTiming>? Snapshots;
    }

    private sealed class SnapshotTiming { public long Completed; }
    private sealed class DirectTiming(long published)
    {
        public readonly long Published = published;
        public long Drawn;
        public void RecordDraw(long at) => Volatile.Write(ref Drawn, at);
    }

    internal Action<long>? TrackDirectFrame()
    {
        if (_directFrames.Count >= 16384)
        {
            SampleLimitReached = true;
            return null;
        }
        var frame = new DirectTiming(Stopwatch.GetTimestamp());
        _directFrames.Add(frame);
        return frame.RecordDraw;
    }

    internal void Observe(CompositionBatch batch)
    {
        if (Track(batch) is { } timing)
        {
            timing.Start = Stopwatch.GetTimestamp();
            if (timing.Publications != 0) timing.Commit = timing.Start;
            timing.Updates++;
        }
    }

    internal void ObservePublication(CompositionBatch batch, Task? snapshot = null)
    {
        if (Track(batch) is not { } timing) return;
        if (timing.Publications++ == 0)
        {
            timing.FirstPublication = Stopwatch.GetTimestamp();
            timing.Commit = timing.FirstPublication;
        }
        if (snapshot is null) return;
        var job = new SnapshotTiming();
        (timing.Snapshots ??= []).Add(job);
        _ = snapshot.ContinueWith(static (task, state) =>
            {
                if (task.IsCompletedSuccessfully) Volatile.Write(ref ((SnapshotTiming)state!).Completed, Stopwatch.GetTimestamp());
            }, job, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    private BatchTiming? Track(CompositionBatch batch)
    {
        if (ReferenceEquals(_previous, batch)) return _batches[^1];
        if (_batches.Count >= 16384)
        {
            SampleLimitReached = true;
            return null;
        }
        _previous = batch;
        var timing = new BatchTiming(Stopwatch.GetTimestamp());
        _batches.Add(timing);
        _ = batch.Processed.ContinueWith(static (_, state) =>
            {
                var entry = (BatchTiming)state!;
                Volatile.Write(ref entry.ThreadName, Thread.CurrentThread.Name);
                Volatile.Write(ref entry.Processed, Stopwatch.GetTimestamp());
            },
            timing, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        _ = batch.Rendered.ContinueWith(static (_, state) =>
                Volatile.Write(ref ((BatchTiming)state!).Rendered, Stopwatch.GetTimestamp()),
            timing, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        return timing;
    }

    internal string[] ThreadNames() => _batches.Select(batch => Volatile.Read(ref batch.ThreadName)).OfType<string>().Distinct().ToArray();

    internal BenchmarkTargetPass[] TargetPasses(BenchmarkCompositorTargets.TargetMark[] marks)
    {
        var passes = new List<BenchmarkTargetPass>();
        var index = 0;
        foreach (var batch in _batches)
        {
            var processed = Volatile.Read(ref batch.Processed);
            var rendered = Volatile.Read(ref batch.Rendered);
            if (processed == 0 || rendered == 0) continue;
            while (index < marks.Length && marks[index].At < processed) index++;
            var first = index;
            while (index < marks.Length && marks[index].At <= rendered) index++;
            if (first < index)
                passes.Add(new(processed, marks[first].At, marks[index - 1].At, rendered));
        }
        return passes.ToArray();
    }

    internal BenchmarkCompositionPhase Summarize(long from, long to)
    {
        long wait = 0, render = 0;
        int count = 0, peakUpdates = 0;
        foreach (var batch in _batches)
        {
            if (batch.Start < from) continue;
            if (batch.Start >= to) break;
            var processed = Volatile.Read(ref batch.Processed);
            var rendered = Volatile.Read(ref batch.Rendered);
            if (processed == 0 || rendered == 0) continue;
            count++;
            peakUpdates = Math.Max(peakUpdates, Math.Max(batch.Updates, batch.Publications));
            wait = Math.Max(wait, processed - batch.Start);
            render = Math.Max(render, rendered - processed);
        }
        return new(count, peakUpdates, Stopwatch.GetElapsedTime(0, wait).TotalMilliseconds,
            Stopwatch.GetElapsedTime(0, render).TotalMilliseconds);
    }

    internal BenchmarkBatchPublications DescribePublications(long from, long to)
    {
        var toCommit = new List<long>();
        var toProcessed = new List<long>();
        var toSnapshot = new List<long>();
        var toDirectDraw = new List<long>();
        int images = 0;
        foreach (var batch in _batches)
        {
            var processed = Volatile.Read(ref batch.Processed);
            if (batch.FirstPublication < from || batch.FirstPublication >= to ||
                batch.Commit < batch.FirstPublication || processed < batch.Commit) continue;
            images += batch.Publications;
            toCommit.Add(batch.Commit - batch.FirstPublication);
            toProcessed.Add(processed - batch.Commit);
            if (batch.Snapshots is { } snapshots)
                foreach (var job in snapshots)
                {
                    var completed = Volatile.Read(ref job.Completed);
                    if (completed >= processed && completed <= to) toSnapshot.Add(completed - processed);
                }
        }
        foreach (var frame in _directFrames)
        {
            var drawn = Volatile.Read(ref frame.Drawn);
            if (frame.Published >= from && frame.Published < to && drawn >= frame.Published && drawn <= to)
                toDirectDraw.Add(drawn - frame.Published);
        }
        return new(toCommit.Count, images, Measure(toCommit, .95), Measure(toCommit, 1),
            Measure(toProcessed, .95), Measure(toProcessed, 1), toSnapshot.Count, Measure(toSnapshot, .95), Measure(toSnapshot, 1),
            toDirectDraw.Count, Measure(toDirectDraw, .95), Measure(toDirectDraw, 1));

        static double? Measure(List<long> timings, double percentile)
        {
            if (timings.Count == 0) return null;
            timings.Sort();
            return Stopwatch.GetElapsedTime(0, timings[(int)Math.Ceiling(timings.Count * percentile) - 1]).TotalMilliseconds;
        }
    }

    internal (long Waiting, long WaitingDuringPreviousRender, long Rendering) Measure(long from, long to)
    {
        long Overlap(long start, long end) => Math.Max(0, Math.Min(to, end) - Math.Max(from, start));
        long waiting = 0, waitingDuringPreviousRender = 0, rendering = 0, previousProcessed = 0, previousRendered = 0;
        foreach (var batch in _batches)
        {
            if (batch.Start >= to) break;
            var processed = Volatile.Read(ref batch.Processed);
            var rendered = Volatile.Read(ref batch.Rendered);
            waiting += Overlap(batch.Start, processed);
            waitingDuringPreviousRender += Overlap(Math.Max(batch.Start, previousProcessed), Math.Min(processed, previousRendered));
            rendering += Overlap(processed, rendered);
            previousRendered = rendered;
            previousProcessed = processed;
        }
        return (waiting, waitingDuringPreviousRender, rendering);
    }
}

/// <summary>Opt-in counters for one render context. No image reads or allocations during measurement.</summary>
internal sealed class BenchmarkRenderSamples(IReadOnlyList<Guid> layerIds, bool recordFeed = false, bool recordCompositorUpdates = false)
{
    private const int Capacity = 16384;
    private readonly Dictionary<Guid, int> _indices = layerIds.Select((id, index) => (id, index))
        .ToDictionary(item => item.id, item => item.index);
    private readonly (VideoFrame? Frame, long Version)[] _current = new (VideoFrame?, long)[layerIds.Count];
    private readonly (VideoFrame? Frame, long Version)[] _previous = new (VideoFrame?, long)[layerIds.Count];
    private readonly double[] _cpu = new double[Capacity];
    private readonly double[] _intervals = new double[Capacity];
    private readonly double[] _uploadCpu = new double[Capacity];
    private readonly double[] _nativeUploadCpu = new double[Capacity];
    private readonly double[] _compositionWithoutUploadCpu = new double[Capacity];
    private readonly double[] _presentationCpu = new double[Capacity];
    private readonly BenchmarkRenderFrame[]? _feedFrames = recordFeed ? new BenchmarkRenderFrame[Capacity] : null;
    private int _feedFrameCount, _feedSourceNumber;
    private int _framesAtUpdateStart;
    private long _updateStarted;
    private Task? _lastHandoff;
    private bool _previousHandoffPending;
    private VideoFrame? _feedSource;
    private readonly object _gate = new();
    private long _launch, _firstAll, _from, _until, _last, _callbacks, _gaps, _repeats;
    private long _uploadCount, _uploadBytes, _uploadTicks, _uploadLockTicks;
    private long _frameUploadCount, _frameUploadBytes, _frameUploadTicks, _frameUploadLockTicks;
    private long _frameCompositionTicks, _framePresentationTicks;
    private long _frameNativeUploadTicks, _frameTextureStorageTicks, _frameShaderCompileTicks;
    private long _frameStagingTicks, _frameDirectUploadTicks, _frameGpuCopyTicks, _frameSharedSubmissionTicks;
    private long _frameMapTicks, _frameTransferTicks, _frameUnmapTicks, _framePreparedImportTicks;
    private long _frameDeferredReads, _frameOldestReusedTextureTicks, _deferredReads, _oldestReusedTextureTicks;
    private long _longestInterval, _cadenceRunStart, _longestCadenceRun;
    private long _beforeLongestCallback, _longestIntervalCallback, _longestIntervalUpload;
    private int _frameStorageChanges;
    private int _count, _intervalCount, _longIntervals, _intervalsOver17Milliseconds, _intervalsOver25Milliseconds;
    private string? _error;

    internal bool RecordCompositorUpdates { get; } = recordCompositorUpdates;
    internal BenchmarkFrameTimeline? FrameTimeline { get; } = recordCompositorUpdates ? new() : null;

    // These markers run in the same composition batch as Avalonia's OpenGL control update.
    internal void BeginCompositorUpdate()
    {
        _framesAtUpdateStart = _feedFrameCount;
        _updateStarted = Stopwatch.GetTimestamp();
        _previousHandoffPending = _lastHandoff is { IsCompleted: false };
    }

    internal void ObserveHandoff(Task rendered) => _lastHandoff = rendered;

    internal bool EndCompositorUpdate()
    {
        var ended = Stopwatch.GetTimestamp();
        var rendered = false;
        lock (_gate)
        {
            if (_feedFrames is { } frames && _feedFrameCount == _framesAtUpdateStart + 1 &&
                frames[_framesAtUpdateStart].UpdateStart == _updateStarted)
            {
                frames[_framesAtUpdateStart] = frames[_framesAtUpdateStart] with { UpdateEnd = ended };
                rendered = true;
            }
        }
        _updateStarted = 0;
        _previousHandoffPending = false;
        return rendered;
    }

    internal void Arm(long launch)
    {
        lock (_gate) _launch = launch;
    }

    internal bool AllLayersRendered
    {
        get { lock (_gate) return _firstAll != 0; }
    }

    internal void ObserveMirroredLayers()
    {
        lock (_gate)
            if (_launch != 0 && _firstAll == 0) _firstAll = Stopwatch.GetTimestamp();
    }

    internal string? Error
    {
        get { lock (_gate) return _error; }
    }

    internal void BeginWindow(long start, long end)
    {
        lock (_gate)
        {
            _from = start;
            _until = end;
        }
        FrameTimeline?.BeginWindow(end);
    }

    internal void BeginCallback()
    {
        Array.Clear(_current);
        _frameUploadCount = _frameUploadBytes = _frameUploadTicks = _frameUploadLockTicks = 0;
        _frameCompositionTicks = _framePresentationTicks = 0;
        _frameNativeUploadTicks = _frameTextureStorageTicks = _frameShaderCompileTicks = 0;
        _frameStagingTicks = _frameDirectUploadTicks = _frameGpuCopyTicks = _frameSharedSubmissionTicks = 0;
        _frameMapTicks = _frameTransferTicks = _frameUnmapTicks = _framePreparedImportTicks = 0;
        _frameDeferredReads = _frameOldestReusedTextureTicks = 0;
        _frameStorageChanges = 0;
    }

    internal void RecordUpload(long started, long locked, long bytes, long nativeStarted = 0, bool changesStorage = false)
    {
        var end = Stopwatch.GetTimestamp();
        _frameUploadTicks += end - started;
        _frameUploadLockTicks += locked - started;
        if (nativeStarted != 0)
        {
            var nativeTicks = end - nativeStarted;
            _frameNativeUploadTicks += nativeTicks;
            if (changesStorage)
            {
                _frameTextureStorageTicks += nativeTicks;
                _frameStorageChanges++;
            }
        }
        if (bytes > 0)
        {
            _frameUploadCount++;
            _frameUploadBytes += bytes;
        }
    }

    internal void RecordShaderCompile(long started) => _frameShaderCompileTicks += Stopwatch.GetTimestamp() - started;

    internal void RecordStaging(long started) => _frameStagingTicks += Stopwatch.GetTimestamp() - started;
    internal void RecordStagingMap(long started) => _frameMapTicks += Stopwatch.GetTimestamp() - started;
    internal void RecordStagingTransfer(long started) => _frameTransferTicks += Stopwatch.GetTimestamp() - started;
    internal void RecordStagingUnmap(long started) => _frameUnmapTicks += Stopwatch.GetTimestamp() - started;
    internal void RecordPreparedUpload(long started) => _framePreparedImportTicks += Stopwatch.GetTimestamp() - started;
    internal void RecordDirectSharedUpload(long started) => _frameDirectUploadTicks += Stopwatch.GetTimestamp() - started;
    internal void RecordSharedCopy(long started) => _frameGpuCopyTicks += Stopwatch.GetTimestamp() - started;
    internal void RecordSharedSubmission(long started) => _frameSharedSubmissionTicks += Stopwatch.GetTimestamp() - started;

    internal void RecordDeferredSource(long textureAgeTicks)
    {
        _frameDeferredReads++;
        _frameOldestReusedTextureTicks = Math.Max(_frameOldestReusedTextureTicks, textureAgeTicks);
    }

    internal void RecordComposition(long started) =>
        _frameCompositionTicks = Math.Max(0, Stopwatch.GetTimestamp() - started - _frameUploadTicks);

    internal void RecordPresentation(long started) =>
        _framePresentationTicks = Stopwatch.GetTimestamp() - started;

    internal void SampleSource(Guid layerId, VideoFrame frame, long version)
    {
        if (version > 0 && _indices.TryGetValue(layerId, out var index))
            _current[index] = (frame, version);
    }

    internal void SampleSharedCanvas(BenchmarkRenderSamples producer)
    {
        foreach (var (layer, index) in _indices)
            if (producer._indices.TryGetValue(layer, out var from)) _current[index] = producer._current[from];
        _frameDeferredReads = producer._frameDeferredReads;
        _frameOldestReusedTextureTicks = producer._frameOldestReusedTextureTicks;
    }

    internal void EndCallback(long start, long end, bool completed, string? error)
    {
        lock (_gate)
        {
            if (error is not null) _error ??= error;
            if (!completed || error is not null) return;
            if (_feedFrames is { } frames && _feedFrameCount < frames.Length)
            {
                var sample = _current[0];
                if (!ReferenceEquals(sample.Frame, _feedSource))
                {
                    _feedSource = sample.Frame;
                    _feedSourceNumber++;
                }
                frames[_feedFrameCount++] = new(start, end, _feedSourceNumber, sample.Version, _frameUploadBytes,
                    _frameUploadTicks, _frameNativeUploadTicks, _frameTextureStorageTicks, _frameCompositionTicks,
                    _frameShaderCompileTicks, (int)_frameUploadCount, _frameStorageChanges, sample.Frame?.DecodeSamples,
                    _updateStarted, 0, GC.GetTotalPauseDuration().Ticks, _previousHandoffPending,
                    new(_frameStagingTicks, _frameDirectUploadTicks, _frameGpuCopyTicks, _frameSharedSubmissionTicks,
                        _frameMapTicks, _frameTransferTicks, _frameUnmapTicks, _framePreparedImportTicks));
            }
            if (_firstAll == 0 && _launch != 0 && start >= _launch)
            {
                var all = true;
                foreach (var sample in _current) all &= sample.Version > 0;
                if (all) _firstAll = end;
            }
            if (_from == 0 || start < _from || end > _until) return;
            _callbacks++;
            _uploadCount += _frameUploadCount;
            _uploadBytes += _frameUploadBytes;
            _uploadTicks += _frameUploadTicks;
            _uploadLockTicks += _frameUploadLockTicks;
            _deferredReads += _frameDeferredReads;
            _oldestReusedTextureTicks = Math.Max(_oldestReusedTextureTicks, _frameOldestReusedTextureTicks);
            if (_count < Capacity)
            {
                _cpu[_count] = Stopwatch.GetElapsedTime(start, end).TotalMilliseconds;
                _uploadCpu[_count] = Milliseconds(_frameUploadTicks);
                _nativeUploadCpu[_count] = Milliseconds(_frameNativeUploadTicks);
                _compositionWithoutUploadCpu[_count] = Milliseconds(_frameCompositionTicks);
                _presentationCpu[_count] = Milliseconds(_framePresentationTicks);
                _count++;
            }
            if (_last != 0)
            {
                var elapsedTicks = end - _last;
                var interval = Milliseconds(elapsedTicks);
                if (_intervalCount < Capacity) _intervals[_intervalCount++] = interval;
                if (elapsedTicks > _longestInterval)
                {
                    _longestInterval = elapsedTicks;
                    _beforeLongestCallback = Math.Max(0, start - _last);
                    _longestIntervalCallback = end - start;
                    _longestIntervalUpload = _frameUploadTicks;
                }
                if (interval > 17) _intervalsOver17Milliseconds++;
                if (interval > 50) _longIntervals++;
                if (interval > 25)
                {
                    _intervalsOver25Milliseconds++;
                    _cadenceRunStart = end;
                }
                else _longestCadenceRun = Math.Max(_longestCadenceRun, end - _cadenceRunStart);
            }
            else _cadenceRunStart = end;
            _last = end;
            for (var index = 0; index < _current.Length; index++)
            {
                var sample = _current[index];
                if (sample.Version == 0) continue;
                var previous = _previous[index];
                if (ReferenceEquals(sample.Frame, previous.Frame))
                {
                    if (sample.Version == previous.Version) _repeats++;
                    else if (sample.Version > previous.Version) _gaps += sample.Version - previous.Version - 1;
                }
                _previous[index] = sample;
            }
        }
    }

    internal BenchmarkRenderFrame[] ReadFeedFrames()
    {
        lock (_gate)
        {
            if (_feedFrames is not { } frames || _feedFrameCount == frames.Length)
                throw new InvalidOperationException("Feed trace unavailable or its capacity was reached.");
            return frames.AsSpan(0, _feedFrameCount).ToArray();
        }
    }

    internal BenchmarkOutput Read(string name, string device, (int Width, int Height) composition, (int Width, int Height) window)
    {
        lock (_gate)
        {
            Array.Sort(_cpu, 0, _count);
            Array.Sort(_intervals, 0, _intervalCount);
            Array.Sort(_uploadCpu, 0, _count);
            Array.Sort(_nativeUploadCpu, 0, _count);
            Array.Sort(_compositionWithoutUploadCpu, 0, _count);
            Array.Sort(_presentationCpu, 0, _count);
            return new(name, device, composition.Width, composition.Height, window.Width, window.Height,
                _count, _callbacks, _callbacks > Capacity, _callbacks / Stopwatch.GetElapsedTime(_from, _until).TotalSeconds,
                Percentile(_cpu, _count, .5), Percentile(_cpu, _count, .95), Percentile(_cpu, _count, .99),
                Percentile(_intervals, _intervalCount, .99), _longIntervals,
                _firstAll == 0 ? 0 : Stopwatch.GetElapsedTime(_launch, _firstAll).TotalMilliseconds, _gaps, _repeats,
                _uploadCount, _uploadBytes, Milliseconds(_uploadTicks), Milliseconds(_uploadLockTicks),
                Percentile(_uploadCpu, _count, .95), Percentile(_compositionWithoutUploadCpu, _count, .95),
                Percentile(_presentationCpu, _count, .95),
                _callbacks > 1 ? 100 * (1 - _intervalsOver17Milliseconds / (double)(_callbacks - 1)) : 0,
                Percentile(_uploadCpu, _count, .99), Percentile(_nativeUploadCpu, _count, .95),
                new(Percentile(_intervals, _intervalCount, .95), Milliseconds(_longestInterval), _intervalsOver25Milliseconds,
                    Milliseconds(_longestCadenceRun), _deferredReads, Milliseconds(_oldestReusedTextureTicks),
                    Milliseconds(_beforeLongestCallback), Milliseconds(_longestIntervalCallback), Milliseconds(_longestIntervalUpload)));
        }
    }

    private static double Milliseconds(long ticks) => ticks * 1000d / Stopwatch.Frequency;

    private static double Percentile(double[] sorted, int count, double quantile) =>
        count == 0 ? 0 : sorted[(int)Math.Ceiling(count * quantile) - 1];
}
