using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Runtime.InteropServices;

namespace VideoMixer.Desktop;

internal enum BenchmarkAvaloniaClockPhase
{
    ClockWait, NativeTick, AnimationCallback, TargetUpdate, TargetPreRender, TargetRender, TargetSurfaceAcquire, TargetSurfaceRelease,
    DxgiCallback
}

internal sealed record BenchmarkAvaloniaTimingSummary(bool SampleLimitReached, bool UpdateMeterAvailable,
    bool RenderMeterAvailable, BenchmarkAvaloniaPhaseSummary[] Phases, BenchmarkAvaloniaClockCadence[] Cadence,
    BenchmarkAvaloniaTargetSummary[] Targets, BenchmarkDwmClockProbe DwmClock,
    BenchmarkAvaloniaTargetSurfacePhaseSummary[] TargetSurfacePhases);

internal sealed record BenchmarkDwmClockProbe(bool Attempted, int UnsignaledWaits, uint LastUnsignaledStatus, string? UnavailableReason);
internal sealed record BenchmarkAvaloniaPhaseSummary(string Phase, int Count, double? P95Milliseconds, double? MaximumMilliseconds);
internal sealed record BenchmarkAvaloniaClockCadence(string Phase, int Ticks, double? IntervalP95Milliseconds,
    double? MaximumIntervalMilliseconds, int IntervalsOver25Milliseconds);
internal sealed record BenchmarkAvaloniaTargetSummary(string Output, int RenderPasses, double? P95Milliseconds, double? MaximumMilliseconds,
    int PreRenderSamples, double? PreRenderP95Milliseconds, double? PreRenderMaximumMilliseconds);
internal sealed record BenchmarkAvaloniaTargetSurfacePhaseSummary(string Output, string Phase, int Count,
    double? P95Milliseconds, double MaximumMilliseconds);
internal sealed record BenchmarkAvaloniaGapTiming(BenchmarkAvaloniaGapPhase[] Phases, BenchmarkAvaloniaEvent[] Events, int OmittedEvents);
internal sealed record BenchmarkAvaloniaGapPhase(string Phase, int Records, double OverlapMilliseconds);
internal sealed record BenchmarkAvaloniaEvent(string Phase, double StartedAtMilliseconds, double DurationMilliseconds, int? Output);
internal readonly record struct BenchmarkTargetRelease(long AcquiredAt, long ReleaseStartedAt, long CompletedAt);

/// <summary>Collects timing only in the steady benchmark window. Meter samples omit the outer surface acquisition and EndDraw.</summary>
internal sealed class BenchmarkAvaloniaTiming : IDisposable
{
    private const int Capacity = 65536;
    private const int MaximumClockWaitMilliseconds = 45;
    private const string MeterName = "Avalonia.Diagnostic.Meter";
    private const string UpdateInstrument = "avalonia.comp.update.time", RenderInstrument = "avalonia.comp.render.time";
    private static BenchmarkAvaloniaTiming? s_active;
    private readonly MeterListener _meter = new();
    private readonly Measurement[] _events = new Measurement[Capacity];
    private long _from, _to;
    private int _written, _meters;
    private int _unsignaledWaits;
    private uint _lastUnsignaledStatus;
    private string? _clockUnavailableReason;
    private bool _clockProbeAttempted;

    internal struct Measurement
    {
        internal BenchmarkAvaloniaClockPhase Phase;
        internal int Thread;
        internal int? Output;
        internal bool SurfaceCompleted;
        internal long Start, End;
    }

    internal BenchmarkAvaloniaTiming()
    {
        _meter.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Meter.Name != MeterName || instrument is not Histogram<double>) return;
            var bit = instrument.Name switch { UpdateInstrument => 1, RenderInstrument => 2, _ => 0 };
            if (bit == 0) return;
            Interlocked.Or(ref _meters, bit);
            listener.EnableMeasurementEvents(instrument, bit == 1 ? BenchmarkAvaloniaClockPhase.TargetUpdate : BenchmarkAvaloniaClockPhase.TargetRender);
        };
        _meter.SetMeasurementEventCallback<double>((_, milliseconds, _, state) =>
        {
            var until = Volatile.Read(ref _to);
            if (until == 0) return;
            var end = Stopwatch.GetTimestamp();
            var start = end - (long)Math.Round(milliseconds * Stopwatch.Frequency / 1000d);
            Record(start, end, (BenchmarkAvaloniaClockPhase)state!);
        });
        _meter.Start();
    }

    internal void BeginWindow(long from, long to)
    {
        _from = from;
        Volatile.Write(ref _to, to);
        Volatile.Write(ref s_active, this);
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
        {
            _clockProbeAttempted = true;
            new Thread(ObserveDwmClock) { Name = "Fluxelier benchmark compositor clock", IsBackground = true }.Start();
        }
    }

    internal static void ObserveClock(long start, long end, BenchmarkAvaloniaClockPhase phase) =>
        Volatile.Read(ref s_active)?.Record(start, end, phase);

    internal static void ObserveTargetSurface(long start, long end, BenchmarkAvaloniaClockPhase phase, int? output,
        bool surfaceCompleted = false) => Volatile.Read(ref s_active)?.Record(start, end, phase, output, surfaceCompleted);

    private void ObserveDwmClock()
    {
        try
        {
            while (true)
            {
                var start = Stopwatch.GetTimestamp();
                var until = Volatile.Read(ref _to);
                if (start >= until) return;
                var timeout = Math.Clamp((int)Math.Ceiling((until - start) * 1000d / Stopwatch.Frequency), 1, MaximumClockWaitMilliseconds);
                var status = DCompositionWaitForCompositorClock(0, 0, (uint)timeout);
                var end = Stopwatch.GetTimestamp();
                if (end > until || Volatile.Read(ref _to) == 0) return;
                Record(start, end, BenchmarkAvaloniaClockPhase.ClockWait);
                if (status == 0)
                {
                    Record(end, end, BenchmarkAvaloniaClockPhase.NativeTick);
                    continue;
                }

                Volatile.Write(ref _lastUnsignaledStatus, status);
                Interlocked.Increment(ref _unsignaledWaits);
                // A sleeping or occluded display can return immediately. Keep the passive probe parked.
                if (Stopwatch.GetElapsedTime(start, end).TotalMilliseconds < timeout / 2d)
                    Thread.Sleep(timeout);
            }
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            Volatile.Write(ref _clockUnavailableReason, error.GetType().Name);
        }
    }

    [DllImport("dcomp.dll", ExactSpelling = true)]
    private static extern uint DCompositionWaitForCompositorClock(uint count, nint handles, uint timeoutInMilliseconds);

    private void Record(long start, long end, BenchmarkAvaloniaClockPhase phase, int? output = null, bool surfaceCompleted = false)
    {
        if (Volatile.Read(ref _to) <= start || end < _from || start > end) return;
        var index = Interlocked.Increment(ref _written) - 1;
        if ((uint)index >= _events.Length) return;
        ref var slot = ref _events[index];
        slot.Phase = phase;
        slot.Thread = Environment.CurrentManagedThreadId;
        slot.Output = output;
        slot.SurfaceCompleted = surfaceCompleted;
        slot.Start = start;
        Volatile.Write(ref slot.End, end);
    }

    internal BenchmarkAvaloniaTimingReport Read(string[] names, BenchmarkCompositorTargets.TargetMark[] markers)
    {
        var count = Volatile.Read(ref _written);
        var measurements = new List<Measurement>(Math.Min(count, Capacity));
        for (var index = 0; index < Math.Min(count, Capacity); index++)
            if (Volatile.Read(ref _events[index].End) > 0) measurements.Add(_events[index]);
        measurements.Sort(static (left, right) => left.Start.CompareTo(right.Start));
        var meters = Volatile.Read(ref _meters);
        var dwmClock = new BenchmarkDwmClockProbe(_clockProbeAttempted, Volatile.Read(ref _unsignaledWaits),
            Volatile.Read(ref _lastUnsignaledStatus), Volatile.Read(ref _clockUnavailableReason));
        return new(measurements, markers, names, count > Capacity, (meters & 1) != 0, (meters & 2) != 0, dwmClock);
    }

    public void Dispose()
    {
        Interlocked.CompareExchange(ref s_active, null, this);
        Volatile.Write(ref _to, 0);
        _meter.Dispose();
    }
}

internal sealed class BenchmarkAvaloniaTimingReport
{
    private const int GapEventLimit = 32;
    private readonly string[] _names;
    private readonly bool _overflowed, _updateMeter, _renderMeter;
    private readonly BenchmarkDwmClockProbe _dwmClock;
    private readonly (BenchmarkAvaloniaTiming.Measurement Measure, int? Output)[] _records;

    internal BenchmarkAvaloniaTimingReport(List<BenchmarkAvaloniaTiming.Measurement> measurements,
        BenchmarkCompositorTargets.TargetMark[] markers, string[] names, bool overflowed, bool updateMeter, bool renderMeter,
        BenchmarkDwmClockProbe dwmClock)
    {
        _names = names;
        _overflowed = overflowed;
        _updateMeter = updateMeter;
        _renderMeter = renderMeter;
        _dwmClock = dwmClock;
        var records = new List<(BenchmarkAvaloniaTiming.Measurement Measure, int? Output)>(measurements.Count);
        var markersByThread = markers.GroupBy(marker => marker.Thread).ToDictionary(group => group.Key, group => group.ToArray());
        var markerIndexByThread = new Dictionary<int, int>();
        var lastUpdateByThread = new Dictionary<int, BenchmarkAvaloniaTiming.Measurement>();
        foreach (var measurement in measurements)
        {
            var output = measurement.Output;
            if (measurement.Phase == BenchmarkAvaloniaClockPhase.TargetUpdate)
                lastUpdateByThread[measurement.Thread] = measurement;
            // The Avalonia histograms have no target tags. A render pass can be identified
            // only when exactly one of our output markers on its thread falls inside it.
            if (measurement.Phase == BenchmarkAvaloniaClockPhase.TargetRender)
            {
                if (markersByThread.TryGetValue(measurement.Thread, out var threadMarkers))
                {
                    var markerIndex = markerIndexByThread.GetValueOrDefault(measurement.Thread);
                    while (markerIndex < threadMarkers.Length && threadMarkers[markerIndex].At < measurement.Start) markerIndex++;
                    if (markerIndex < threadMarkers.Length && threadMarkers[markerIndex].At <= measurement.End &&
                        (markerIndex + 1 == threadMarkers.Length || threadMarkers[markerIndex + 1].At > measurement.End))
                        output = threadMarkers[markerIndex].Output;
                    markerIndexByThread[measurement.Thread] = markerIndex;
                }

                // In the pinned server loop each target is updated then rendered on one
                // thread. This span includes surface readiness/acquisition and any scheduling.
                if (lastUpdateByThread.Remove(measurement.Thread, out var update) && output.HasValue && update.End <= measurement.Start)
                    records.Add((new BenchmarkAvaloniaTiming.Measurement
                    {
                        Phase = BenchmarkAvaloniaClockPhase.TargetPreRender, Thread = measurement.Thread,
                        Start = update.End, End = measurement.Start
                    }, output));
            }
            records.Add((measurement, output));
        }
        records.Sort(static (left, right) => left.Measure.Start.CompareTo(right.Measure.Start));
        _records = records.ToArray();
    }

    internal BenchmarkTargetRelease[]? TargetReleases(int output, long from, long to)
    {
        if (_overflowed) return null;
        var releases = new List<BenchmarkTargetRelease>();
        BenchmarkAvaloniaTiming.Measurement acquire = default;
        foreach (var (measure, index) in _records)
        {
            if (index != output) continue;
            if (measure.Phase == BenchmarkAvaloniaClockPhase.TargetSurfaceAcquire)
            {
                if (acquire.End != 0) return null;
                acquire = measure;
            }
            else if (measure.Phase == BenchmarkAvaloniaClockPhase.TargetSurfaceRelease)
            {
                if (measure.SurfaceCompleted && acquire.End >= from && acquire.End <= measure.Start &&
                    acquire.Thread == measure.Thread && measure.End < to)
                    releases.Add(new(acquire.End, measure.Start, measure.End));
                acquire = default;
            }
        }
        return releases.Count == 0 ? null : releases.ToArray();
    }

    internal BenchmarkAvaloniaTimingSummary Summarize(long from, long to)
    {
        var measurements = _records.Where(record => record.Measure.Start >= from && record.Measure.End <= to).ToArray();
        var phases = measurements.GroupBy(record => record.Measure.Phase).Select(group =>
        {
            var durations = group.Select(record => Milliseconds(record.Measure.End - record.Measure.Start)).Order().ToArray();
            return new BenchmarkAvaloniaPhaseSummary(group.Key.ToString(), durations.Length, P95(durations), durations.LastOrDefault());
        }).ToArray();
        var cadence = measurements.Where(record => record.Measure.Phase is BenchmarkAvaloniaClockPhase.NativeTick or BenchmarkAvaloniaClockPhase.DxgiCallback)
            .GroupBy(record => record.Measure.Phase).Select(group =>
            {
                var starts = group.Select(record => record.Measure.Start).ToArray();
                var intervals = starts.Zip(starts.Skip(1), (first, next) => Milliseconds(next - first)).Order().ToArray();
                return new BenchmarkAvaloniaClockCadence(group.Key.ToString(), starts.Length, P95(intervals),
                    intervals.Length > 0 ? intervals[^1] : null, intervals.Count(static interval => interval > 25));
            }).ToArray();
        var targets = _names.Select((name, output) =>
        {
            var render = Durations(BenchmarkAvaloniaClockPhase.TargetRender);
            var preRender = Durations(BenchmarkAvaloniaClockPhase.TargetPreRender);
            return new BenchmarkAvaloniaTargetSummary(name, render.Length, P95(render), render.Length > 0 ? render[^1] : null,
                preRender.Length, P95(preRender), preRender.Length > 0 ? preRender[^1] : null);

            double[] Durations(BenchmarkAvaloniaClockPhase phase) => measurements
                .Where(record => record.Output == output && record.Measure.Phase == phase)
                .Select(record => Milliseconds(record.Measure.End - record.Measure.Start)).Order().ToArray();
        }).ToArray();
        var surfacePhases = measurements.Where(record => record.Output is int output && (uint)output < _names.Length &&
            record.Measure.Phase is BenchmarkAvaloniaClockPhase.TargetSurfaceAcquire or BenchmarkAvaloniaClockPhase.TargetSurfaceRelease)
            .GroupBy(record => (Output: record.Output!.Value, record.Measure.Phase)).Select(group =>
            {
                var durations = group.Select(record => Milliseconds(record.Measure.End - record.Measure.Start)).Order().ToArray();
                return new BenchmarkAvaloniaTargetSurfacePhaseSummary(_names[group.Key.Output], group.Key.Phase.ToString(),
                    durations.Length, P95(durations), durations[^1]);
            }).ToArray();
        return new(_overflowed, _updateMeter, _renderMeter, phases, cadence, targets, _dwmClock, surfacePhases);
    }

    internal BenchmarkAvaloniaGapTiming ExplainGap(long from, long to, long sampleStart)
    {
        var records = _records.Where(record => record.Measure.Start <= to && record.Measure.End >= from).ToArray();
        var phases = records.GroupBy(record => record.Measure.Phase).Select(group =>
        {
            var overlap = group.Sum(record => Math.Max(0, Math.Min(to, record.Measure.End) - Math.Max(from, record.Measure.Start)));
            return new BenchmarkAvaloniaGapPhase(group.Key.ToString(), group.Count(), Milliseconds(overlap));
        }).ToArray();
        var reported = records.Length <= GapEventLimit ? records :
            records.Take(GapEventLimit / 2).Concat(records.TakeLast(GapEventLimit / 2)).ToArray();
        var events = reported.Select(record => new BenchmarkAvaloniaEvent(record.Measure.Phase.ToString(),
            Milliseconds(record.Measure.Start - sampleStart), Milliseconds(record.Measure.End - record.Measure.Start), record.Output)).ToArray();
        return new(phases, events, records.Length - events.Length);
    }

    private static double? P95(double[] sorted) => sorted.Length > 0 ? sorted[(int)Math.Ceiling(sorted.Length * .95) - 1] : null;
    private static double Milliseconds(long ticks) => ticks * 1000d / Stopwatch.Frequency;
}

