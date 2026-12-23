using System.Diagnostics;

namespace VideoMixer.Desktop;

internal enum BenchmarkFramePhase
{
    // Commit marks the UI callback inside Avalonia's commit, before serialization.
    Submitted, FenceArmed, FenceWake, Resume, Prepare, FenceReady, Publish, SnapshotPublish, Commit, SlotWait, SlotRetired,
    FenceDeadline, FenceRecovered, ConsumerStart, ConsumerReady, ConsumerDrawIssued, ConsumerReleaseStart, ConsumerReleaseEnd,
    Produce, MailboxStage, MailboxTake, AcquireStart, AcquireEnd, MutexReleaseStart, MutexReleaseEnd,
    AnimationPoll, AnimationEmpty, AnimationHold, DrawPoll, LateMailboxTake, DrawFrame, ProducerRequested, WindowFrame,
    ProducerReleaseStart, ProducerReleaseEnd, AnimationPark, ReaderSignalStart, ReaderSignalEnd,
    ReaderFenceReturned, NativeMailboxStage, OutputWakePosted,
    GlContextStart, GlContextReady, GlSlotRentStart, GlSlotRentEnd, GlRenderStart, GlRenderEnd,
    GlStateStart, GlStateReady, GlMediaReady, GlResourcePrepEnd, GlCanvasReadStart, GlCanvasReadEnd,
    GlCanvasTargetRentStart, GlCanvasTargetRentEnd,
    GlShowStart, GlShowEnd, GlMasterEffectsEnd, GlCanvasCopyStart, GlCanvasCopyEnd,
    GlPresentationStart, GlPresentationEnd, GlReadbackEnd, GlMediaSubmitStart, GlMediaSubmitEnd, GlCleanupEnd,
    GlFenceSignalStart, GlFenceSignalEnd, GlFlushStart, GlFlushEnd,
    FenceObservedOnRender, FencePollGpuReady, MailboxDrawWake, RenderStallLookAhead,
    VisualRenderStart, VisualLeaseReady, VisualImageReady, VisualDrawIssued, VisualLeaseReleased,
    DxgiPeerComplete, DxgiPeerSkipped, DxgiReserveSubmit
}

internal sealed record BenchmarkFrameSchedule(string Output, bool SampleLimitReached, int Events,
    BenchmarkFramePhaseTiming[] Phases, BenchmarkFramePolls Polls, BenchmarkNewFrameCadence NewFrames,
    BenchmarkNewFrameGap[] LargestNewFrameGaps, bool GlTraceSampleLimitReached, BenchmarkGlSubmission[] SlowestGlSubmissions,
    BenchmarkFenceHandoffEvents FenceHandoffEvents, bool VisualTraceSampleLimitReached, BenchmarkVisualDraw[] SlowestVisualDraws,
    int RenderLookAheads, int DxgiCoalescedFrames, int DxgiPeerSkips, BenchmarkNewFrameCadence? FreshTargetReleases,
    int DxgiTextureReserves);

internal sealed record BenchmarkNewFrameCadence(int Count, double PerSecond, double? LongestIntervalMilliseconds,
    int IntervalsOver25Milliseconds, bool SampleLimitReached, double? IntervalP95Milliseconds,
    double? IntervalP99Milliseconds, int IntervalsOver33Point3Milliseconds);

internal sealed record BenchmarkNewFrameGap(double StartedAtMilliseconds, double IntervalMilliseconds,
    ulong PreviousFenceValue, ulong NextFenceValue, BenchmarkGapSchedule Scheduling);

internal sealed record BenchmarkGlSubmission(double StartedAtMilliseconds, double IntervalMilliseconds,
    ulong? FenceValue, BenchmarkGapSchedule Scheduling);

internal sealed record BenchmarkVisualDraw(double StartedAtMilliseconds, double IntervalMilliseconds,
    ulong? FenceValue, BenchmarkGapSchedule Scheduling);

internal sealed record BenchmarkFramePolls(int Animation, int Empty, int Held, int Draw);

internal sealed record BenchmarkFenceHandoffEvents(int RenderObservations, int ReadyByPoll, int DrawWakes);

internal sealed record BenchmarkFramePhaseTiming(string From, string To, int Samples,
    double P95Milliseconds, double MaximumMilliseconds);

internal sealed record BenchmarkGapSchedule(string Output, BenchmarkGapPhase[] Phases,
    BenchmarkFrameEvent[] Events, int OmittedEvents);

internal sealed record BenchmarkGapPhase(string From, string To, double OverlapMilliseconds);
internal sealed record BenchmarkFrameEvent(string Phase, double AtMilliseconds, ulong? FenceValue);

/// <summary>One opt-in timeline per output. UI and waiter threads append without allocating or taking a lock.</summary>
internal sealed class BenchmarkFrameTimeline
{
    private const int Capacity = 131072;
    private const int CadenceCapacity = 16384;
    private const int VisualCapacity = 65536;
    private readonly MarkedPhase[] _marks = new MarkedPhase[Capacity];
    private readonly MarkedPhase[] _cadenceMarks = new MarkedPhase[CadenceCapacity];
    private readonly MarkedPhase[] _glMarks = new MarkedPhase[Capacity];
    private readonly MarkedPhase[] _visualMarks = new MarkedPhase[VisualCapacity];
    private long _until;
    private int _count, _cadenceCount, _glCount, _visualCount;

    internal struct MarkedPhase
    {
        internal BenchmarkFramePhase Phase;
        internal int Order;
        internal ulong FenceValue;
        internal long At;
    }

    internal void BeginWindow(long end) => Volatile.Write(ref _until, end);

    internal void Mark(BenchmarkFramePhase phase, ulong fenceValue = 0)
    {
        var at = Stopwatch.GetTimestamp();
        if (at >= Volatile.Read(ref _until)) return;
        // Empty animation polls can saturate the diagnostic trace before the sample ends.
        if (phase == BenchmarkFramePhase.WindowFrame) Append(_cadenceMarks, ref _cadenceCount, phase, fenceValue, at);
        else if (phase is >= BenchmarkFramePhase.GlContextStart and <= BenchmarkFramePhase.GlFlushEnd or BenchmarkFramePhase.DxgiReserveSubmit)
            Append(_glMarks, ref _glCount, phase, fenceValue, at);
        else if (phase >= BenchmarkFramePhase.VisualRenderStart && phase <= BenchmarkFramePhase.DxgiPeerSkipped)
            Append(_visualMarks, ref _visualCount, phase, fenceValue, at);
        else Append(_marks, ref _count, phase, fenceValue, at);
    }

    private static void Append(MarkedPhase[] buffer, ref int count, BenchmarkFramePhase phase, ulong fenceValue, long at)
    {
        var index = Interlocked.Increment(ref count) - 1;
        if (index >= buffer.Length) return;
        ref var entry = ref buffer[index];
        entry.Phase = phase;
        entry.Order = index;
        entry.FenceValue = fenceValue;
        Volatile.Write(ref entry.At, at);
    }

    internal BenchmarkFrameTimelineReport Read(string output)
    {
        var count = Volatile.Read(ref _count);
        var cadenceCount = Volatile.Read(ref _cadenceCount);
        var glCount = Volatile.Read(ref _glCount);
        var visualCount = Volatile.Read(ref _visualCount);
        var marks = new List<MarkedPhase>(Math.Min(count, _marks.Length) + Math.Min(cadenceCount, _cadenceMarks.Length) +
            Math.Min(glCount, _glMarks.Length) + Math.Min(visualCount, _visualMarks.Length));
        CopyPublished(_marks, count, marks);
        CopyPublished(_cadenceMarks, cadenceCount, marks);
        CopyPublished(_glMarks, glCount, marks);
        CopyPublished(_visualMarks, visualCount, marks);
        marks.Sort(static (left, right) =>
        {
            var byTime = left.At.CompareTo(right.At);
            if (byTime != 0) return byTime;
            // Stopwatch samples can coincide. Preserve phase order within each recorder.
            var byBuffer = BufferOrder(left.Phase).CompareTo(BufferOrder(right.Phase));
            return byBuffer != 0 ? byBuffer : left.Order.CompareTo(right.Order);
        });
        return new(output, count > _marks.Length, cadenceCount > _cadenceMarks.Length,
            glCount > _glMarks.Length, visualCount > _visualMarks.Length, marks.ToArray());
    }

    private static int BufferOrder(BenchmarkFramePhase phase) => phase switch
    {
        BenchmarkFramePhase.WindowFrame => 3,
        >= BenchmarkFramePhase.VisualRenderStart and <= BenchmarkFramePhase.DxgiPeerSkipped => 2,
        >= BenchmarkFramePhase.GlContextStart and <= BenchmarkFramePhase.GlFlushEnd or BenchmarkFramePhase.DxgiReserveSubmit => 1,
        _ => 0
    };

    private static void CopyPublished(MarkedPhase[] buffer, int count, List<MarkedPhase> marks)
    {
        for (var index = 0; index < Math.Min(count, buffer.Length); index++)
            if (Volatile.Read(ref buffer[index].At) > 0) marks.Add(buffer[index]);
    }
}

internal sealed class BenchmarkFrameTimelineReport
{
    private const int MaxGapEvents = 64;
    private readonly string _output;
    private readonly bool _sampleLimitReached, _cadenceLimitReached, _glLimitReached, _visualLimitReached;
    private readonly BenchmarkFrameTimeline.MarkedPhase[] _marks;
    private readonly VisualPass[] _visualPasses;
    private readonly (string From, string To, (long Start, long End)[] Spans)[] _phases;

    private struct VisualPass
    {
        internal long Taken, Started, LeaseReady, ImageReady, DrawIssued, Released;
        internal ulong FenceValue;
    }

    internal BenchmarkFrameTimelineReport(string output, bool sampleLimitReached, bool cadenceLimitReached, bool glLimitReached,
        bool visualLimitReached,
        BenchmarkFrameTimeline.MarkedPhase[] marks)
    {
        _output = output;
        _sampleLimitReached = sampleLimitReached || cadenceLimitReached || glLimitReached || visualLimitReached;
        _cadenceLimitReached = cadenceLimitReached;
        _glLimitReached = glLimitReached;
        _visualLimitReached = visualLimitReached;
        _marks = marks;
        _visualPasses = ReadVisualPasses(marks);
        _phases =
        [
            Pair(BenchmarkFramePhase.Submitted, BenchmarkFramePhase.FenceArmed, requireMatchingFence: true),
            Pair(BenchmarkFramePhase.FenceArmed, BenchmarkFramePhase.FenceWake, requireMatchingFence: true),
            Pair(BenchmarkFramePhase.FenceArmed, BenchmarkFramePhase.FenceReady, requireMatchingFence: true),
            Pair(BenchmarkFramePhase.FenceArmed, BenchmarkFramePhase.FenceDeadline, requireMatchingFence: true),
            Pair(BenchmarkFramePhase.FenceArmed, BenchmarkFramePhase.FenceRecovered, requireMatchingFence: true),
            Pair(BenchmarkFramePhase.GlFlushEnd, BenchmarkFramePhase.FenceWake, requireMatchingFence: true),
            Pair(BenchmarkFramePhase.GlFlushEnd, BenchmarkFramePhase.FencePollGpuReady, requireMatchingFence: true),
            Pair(BenchmarkFramePhase.FenceWake, BenchmarkFramePhase.Resume, requireMatchingFence: true),
            Pair(BenchmarkFramePhase.OutputWakePosted, BenchmarkFramePhase.Resume, requireMatchingFence: true),
            Pair(BenchmarkFramePhase.Resume, BenchmarkFramePhase.Prepare, requireMatchingFence: true),
            Pair(BenchmarkFramePhase.SlotWait, BenchmarkFramePhase.SlotRetired),
            Pair(BenchmarkFramePhase.SlotRetired, BenchmarkFramePhase.Resume),
            Pair(BenchmarkFramePhase.ConsumerStart, BenchmarkFramePhase.ConsumerReady),
            Pair(BenchmarkFramePhase.ConsumerReady, BenchmarkFramePhase.ConsumerDrawIssued),
            Pair(BenchmarkFramePhase.ConsumerReleaseStart, BenchmarkFramePhase.ConsumerReleaseEnd),
            Pair(BenchmarkFramePhase.FenceReady, BenchmarkFramePhase.Publish, requireMatchingFence: true),
            Pair(BenchmarkFramePhase.FenceReady, BenchmarkFramePhase.SnapshotPublish, requireMatchingFence: true),
            Pair(BenchmarkFramePhase.FenceReady, BenchmarkFramePhase.MailboxStage, requireMatchingFence: true),
            Pair(BenchmarkFramePhase.ProducerReleaseStart, BenchmarkFramePhase.ProducerReleaseEnd, requireMatchingFence: true),
            Pair(BenchmarkFramePhase.MailboxStage, BenchmarkFramePhase.MailboxTake, requireMatchingFence: true),
            Pair(BenchmarkFramePhase.MailboxStage, BenchmarkFramePhase.LateMailboxTake, requireMatchingFence: true),
            Pair(BenchmarkFramePhase.FenceWake, BenchmarkFramePhase.NativeMailboxStage, requireMatchingFence: true),
            Pair(BenchmarkFramePhase.FenceWake, BenchmarkFramePhase.MailboxTake, requireMatchingFence: true),
            Pair(BenchmarkFramePhase.FenceObservedOnRender, BenchmarkFramePhase.FencePollGpuReady, requireMatchingFence: true),
            Pair(BenchmarkFramePhase.FencePollGpuReady, BenchmarkFramePhase.MailboxTake, requireMatchingFence: true),
            Pair(BenchmarkFramePhase.MailboxStage, BenchmarkFramePhase.MailboxDrawWake, requireMatchingFence: true),
            Pair(BenchmarkFramePhase.MailboxDrawWake, BenchmarkFramePhase.DrawFrame, requireMatchingFence: true),
            Pair(BenchmarkFramePhase.MailboxTake, BenchmarkFramePhase.RenderStallLookAhead, requireMatchingFence: true),
            Pair(BenchmarkFramePhase.RenderStallLookAhead, BenchmarkFramePhase.DrawFrame, requireMatchingFence: true),
            Pair(BenchmarkFramePhase.NativeMailboxStage, BenchmarkFramePhase.MailboxTake, requireMatchingFence: true),
            Pair(BenchmarkFramePhase.MailboxTake, BenchmarkFramePhase.DrawFrame, requireMatchingFence: true),
            Pair(BenchmarkFramePhase.GlRenderStart, BenchmarkFramePhase.WindowFrame, requireMatchingFence: true),
            Pair(BenchmarkFramePhase.DrawFrame, BenchmarkFramePhase.DxgiPeerComplete, requireMatchingFence: true),
            Pair(BenchmarkFramePhase.DrawFrame, BenchmarkFramePhase.DxgiPeerSkipped, requireMatchingFence: true),
            Pair(BenchmarkFramePhase.LateMailboxTake, BenchmarkFramePhase.DrawFrame, requireMatchingFence: true),
            Pair(BenchmarkFramePhase.ProducerRequested, BenchmarkFramePhase.Produce),
            Consecutive(BenchmarkFramePhase.AnimationPoll),
            Consecutive(BenchmarkFramePhase.ConsumerDrawIssued),
            Consecutive(BenchmarkFramePhase.WindowFrame),
            Pair(BenchmarkFramePhase.AcquireStart, BenchmarkFramePhase.AcquireEnd),
            Pair(BenchmarkFramePhase.MutexReleaseStart, BenchmarkFramePhase.MutexReleaseEnd),
            Pair(BenchmarkFramePhase.ReaderSignalStart, BenchmarkFramePhase.ReaderSignalEnd, requireMatchingFence: true),
            Pair(BenchmarkFramePhase.ReaderSignalEnd, BenchmarkFramePhase.ReaderFenceReturned, requireMatchingFence: true),
            Pair(BenchmarkFramePhase.Publish, BenchmarkFramePhase.Commit),
            Pair(BenchmarkFramePhase.Commit, BenchmarkFramePhase.Submitted),
            Pair(BenchmarkFramePhase.Produce, BenchmarkFramePhase.Submitted),
            Pair(BenchmarkFramePhase.GlContextStart, BenchmarkFramePhase.GlContextReady),
            Pair(BenchmarkFramePhase.GlSlotRentStart, BenchmarkFramePhase.GlSlotRentEnd),
            Pair(BenchmarkFramePhase.GlRenderStart, BenchmarkFramePhase.GlRenderEnd),
            Pair(BenchmarkFramePhase.GlStateStart, BenchmarkFramePhase.GlStateReady),
            Pair(BenchmarkFramePhase.GlStateReady, BenchmarkFramePhase.GlMediaReady),
            Pair(BenchmarkFramePhase.GlMediaReady, BenchmarkFramePhase.GlResourcePrepEnd),
            Pair(BenchmarkFramePhase.GlCanvasReadStart, BenchmarkFramePhase.GlCanvasReadEnd),
            Pair(BenchmarkFramePhase.GlCanvasTargetRentStart, BenchmarkFramePhase.GlCanvasTargetRentEnd),
            Pair(BenchmarkFramePhase.GlShowStart, BenchmarkFramePhase.GlShowEnd),
            Pair(BenchmarkFramePhase.GlShowEnd, BenchmarkFramePhase.GlMasterEffectsEnd),
            Pair(BenchmarkFramePhase.GlCanvasCopyStart, BenchmarkFramePhase.GlCanvasCopyEnd),
            Pair(BenchmarkFramePhase.GlPresentationStart, BenchmarkFramePhase.GlPresentationEnd),
            Pair(BenchmarkFramePhase.GlPresentationEnd, BenchmarkFramePhase.GlReadbackEnd),
            Pair(BenchmarkFramePhase.GlMediaSubmitStart, BenchmarkFramePhase.GlMediaSubmitEnd),
            Pair(BenchmarkFramePhase.GlMediaSubmitEnd, BenchmarkFramePhase.GlCleanupEnd),
            Pair(BenchmarkFramePhase.GlFenceSignalStart, BenchmarkFramePhase.GlFenceSignalEnd),
            Pair(BenchmarkFramePhase.GlFlushStart, BenchmarkFramePhase.GlFlushEnd),
            VisualPhase(BenchmarkFramePhase.MailboxTake, BenchmarkFramePhase.VisualRenderStart, pass => (pass.Taken, pass.Started)),
            VisualPhase(BenchmarkFramePhase.VisualRenderStart, BenchmarkFramePhase.VisualLeaseReady, pass => (pass.Started, pass.LeaseReady)),
            VisualPhase(BenchmarkFramePhase.VisualLeaseReady, BenchmarkFramePhase.VisualImageReady, pass => (pass.LeaseReady, pass.ImageReady)),
            VisualPhase(BenchmarkFramePhase.VisualImageReady, BenchmarkFramePhase.VisualDrawIssued, pass => (pass.ImageReady, pass.DrawIssued)),
            VisualPhase(BenchmarkFramePhase.VisualDrawIssued, BenchmarkFramePhase.VisualLeaseReleased, pass => (pass.DrawIssued, pass.Released)),
            VisualPhase(BenchmarkFramePhase.VisualRenderStart, BenchmarkFramePhase.VisualLeaseReleased, pass => (pass.Started, pass.Released))
        ];
    }

    private static VisualPass[] ReadVisualPasses(BenchmarkFrameTimeline.MarkedPhase[] marks)
    {
        var takes = new Dictionary<ulong, long>();
        var passes = new List<VisualPass>();
        VisualPass pass = default;
        foreach (var mark in marks)
        {
            switch (mark.Phase)
            {
                case BenchmarkFramePhase.MailboxTake when mark.FenceValue != 0:
                    takes[mark.FenceValue] = mark.At;
                    break;
                case BenchmarkFramePhase.VisualRenderStart:
                    pass = new VisualPass { Started = mark.At, FenceValue = mark.FenceValue };
                    break;
                case BenchmarkFramePhase.VisualLeaseReady:
                    pass.LeaseReady = mark.At;
                    break;
                case BenchmarkFramePhase.VisualImageReady:
                    pass.ImageReady = mark.At;
                    if (mark.FenceValue != 0) pass.FenceValue = mark.FenceValue;
                    break;
                case BenchmarkFramePhase.VisualDrawIssued:
                    pass.DrawIssued = mark.At;
                    if (mark.FenceValue != 0) pass.FenceValue = mark.FenceValue;
                    break;
                case BenchmarkFramePhase.VisualLeaseReleased when pass.Started != 0:
                    pass.Released = mark.At;
                    // A late take occurring inside this callback has no pre-render wait interval.
                    if (pass.DrawIssued != 0 && takes.Remove(pass.FenceValue, out var taken) && taken <= pass.Started)
                        pass.Taken = taken;
                    passes.Add(pass);
                    pass = default;
                    break;
            }
        }
        return passes.ToArray();
    }

    private (string From, string To, (long Start, long End)[] Spans) VisualPhase(BenchmarkFramePhase from, BenchmarkFramePhase to,
        Func<VisualPass, (long Start, long End)> span) =>
        (from.ToString(), to.ToString(), _visualPasses.Select(span).Where(value => value.Start != 0 && value.End >= value.Start).ToArray());

    private (string From, string To, (long Start, long End)[] Spans) Consecutive(BenchmarkFramePhase phase)
    {
        var spans = new List<(long Start, long End)>();
        long previous = 0;
        foreach (var mark in _marks)
        {
            if (mark.Phase != phase) continue;
            if (previous != 0) spans.Add((previous, mark.At));
            previous = mark.At;
        }
        return (phase.ToString(), phase.ToString(), spans.ToArray());
    }

    private (string From, string To, (long Start, long End)[] Spans) Pair(BenchmarkFramePhase from, BenchmarkFramePhase to,
        bool requireMatchingFence = false)
    {
        var spans = new List<(long Start, long End)>();
        if (requireMatchingFence)
        {
            var pending = new Dictionary<ulong, long>();
            foreach (var mark in _marks)
            {
                if (mark.FenceValue == 0) continue;
                if (mark.Phase == from) pending[mark.FenceValue] = mark.At;
                else if (mark.Phase == to && pending.Remove(mark.FenceValue, out var start)) spans.Add((start, mark.At));
            }
        }
        else
        {
            long start = 0;
            foreach (var mark in _marks)
            {
                if (mark.Phase == from) start = mark.At;
                else if (mark.Phase == to && start != 0)
                {
                    spans.Add((start, mark.At));
                    start = 0;
                }
            }
        }
        return (from.ToString(), to.ToString(), spans.ToArray());
    }

    internal BenchmarkFrameSchedule Describe(long from, long to, BenchmarkTargetRelease[]? targetReleases)
    {
        var phases = new List<BenchmarkFramePhaseTiming>();
        foreach (var phase in _phases)
        {
            var durations = phase.Spans.Where(span => span.Start >= from && span.End < to)
                .Select(span => span.End - span.Start).Order().ToArray();
            if (durations.Length == 0) continue;
            phases.Add(new(phase.From, phase.To, durations.Length,
                Milliseconds(durations[(int)Math.Ceiling(durations.Length * .95) - 1]), Milliseconds(durations[^1])));
        }
        var sample = _marks.Where(mark => mark.At >= from && mark.At < to);
        var polls = new BenchmarkFramePolls(sample.Count(mark => mark.Phase == BenchmarkFramePhase.AnimationPoll),
            sample.Count(mark => mark.Phase == BenchmarkFramePhase.AnimationEmpty),
            sample.Count(mark => mark.Phase == BenchmarkFramePhase.AnimationHold),
            sample.Count(mark => mark.Phase == BenchmarkFramePhase.DrawPoll));
        var newFrames = sample.Where(mark => mark.Phase == BenchmarkFramePhase.WindowFrame).ToArray();
        var gaps = newFrames.Zip(newFrames.Skip(1)).OrderByDescending(pair => pair.Second.At - pair.First.At).ToArray();
        var intervals = gaps.Select(gap => Milliseconds(gap.Second.At - gap.First.At)).ToArray();
        var seconds = Stopwatch.GetElapsedTime(from, to).TotalSeconds;
        var cadence = DescribeCadence(newFrames.Length, seconds, intervals, _cadenceLimitReached);
        var released = _cadenceLimitReached || targetReleases is null ? null : DescribeFreshTargetReleases(newFrames, targetReleases, seconds);
        // A redraw of the same visible image can split a gap in TargetCadence.
        var largest = gaps.Take(5).Select(gap => new BenchmarkNewFrameGap(Milliseconds(gap.First.At - from),
            Milliseconds(gap.Second.At - gap.First.At), gap.First.FenceValue, gap.Second.FenceValue,
            ExplainGap(gap.First.At, gap.Second.At, from))).ToArray();
        var fenceEvents = new BenchmarkFenceHandoffEvents(sample.Count(mark => mark.Phase == BenchmarkFramePhase.FenceObservedOnRender),
            sample.Count(mark => mark.Phase == BenchmarkFramePhase.FencePollGpuReady),
            sample.Count(mark => mark.Phase == BenchmarkFramePhase.MailboxDrawWake));
        return new(_output, _sampleLimitReached, sample.Count(), phases.ToArray(), polls, cadence, largest,
            _glLimitReached, DescribeGlSubmissions(from, to), fenceEvents, _visualLimitReached, DescribeVisualDraws(from, to),
            sample.Count(mark => mark.Phase == BenchmarkFramePhase.RenderStallLookAhead),
            sample.Count(mark => mark.Phase == BenchmarkFramePhase.DxgiPeerComplete),
            sample.Count(mark => mark.Phase == BenchmarkFramePhase.DxgiPeerSkipped), released,
            sample.Count(mark => mark.Phase == BenchmarkFramePhase.DxgiReserveSubmit));
    }

    private static BenchmarkNewFrameCadence? DescribeFreshTargetReleases(BenchmarkFrameTimeline.MarkedPhase[] frames,
        BenchmarkTargetRelease[] releases, double seconds)
    {
        var completed = new List<long>(frames.Length);
        var releaseIndex = 0;
        for (var index = 0; index < frames.Length; index++)
        {
            var at = frames[index].At;
            if (at < releases[0].AcquiredAt || at > releases[^1].ReleaseStartedAt)
            {
                // The sample window may clip the very first or last session.
                if (index != 0 && index != frames.Length - 1) return null;
                continue;
            }
            while (releaseIndex < releases.Length && releases[releaseIndex].ReleaseStartedAt < at) releaseIndex++;
            if (releaseIndex >= releases.Length || releases[releaseIndex].AcquiredAt > at) return null;

            // Advance after a match. Two distinct draw marks in one target session
            // do not give a one-to-one mapping between new frames and submissions.
            completed.Add(releases[releaseIndex++].CompletedAt);
        }
        if (completed.Count < 2) return null;
        var intervals = completed.Zip(completed.Skip(1), (previous, next) => Milliseconds(next - previous)).OrderDescending().ToArray();
        return DescribeCadence(completed.Count, seconds, intervals, sampleLimitReached: false);
    }

    private static BenchmarkNewFrameCadence DescribeCadence(int count, double seconds, double[] descendingIntervals, bool sampleLimitReached)
    {
        double? Percentile(double fraction) => descendingIntervals.Length == 0 ? null :
            descendingIntervals[descendingIntervals.Length - (int)Math.Ceiling(descendingIntervals.Length * fraction)];
        return new(count, count / seconds, Percentile(1), descendingIntervals.Count(interval => interval > 25), sampleLimitReached,
            Percentile(.95), Percentile(.99), descendingIntervals.Count(interval => interval > 33.3));
    }

    private BenchmarkVisualDraw[] DescribeVisualDraws(long from, long to) => _visualPasses
        .Where(pass => pass.Started >= from && pass.DrawIssued != 0 && pass.Released < to)
        .OrderByDescending(pass => pass.Released - pass.Started).Take(5).Select(pass =>
            new BenchmarkVisualDraw(Milliseconds(pass.Started - from), Milliseconds(pass.Released - pass.Started),
                pass.FenceValue == 0 ? null : pass.FenceValue, ExplainGap(pass.Started, pass.Released, from))).ToArray();

    private BenchmarkGlSubmission[] DescribeGlSubmissions(long from, long to)
    {
        var spans = new List<(long Start, long End, ulong Fence)>();
        BenchmarkFrameTimeline.MarkedPhase start = default;
        foreach (var mark in _marks)
        {
            if (mark.At < from) continue;
            if (mark.At >= to) break;
            if (mark.Phase == BenchmarkFramePhase.GlContextStart) start = mark;
            else if (mark.Phase == BenchmarkFramePhase.GlFlushEnd && start.At != 0 && start.FenceValue == mark.FenceValue)
            {
                spans.Add((start.At, mark.At, mark.FenceValue));
                start = default;
            }
        }
        return spans.OrderByDescending(span => span.End - span.Start).Take(5).Select(span =>
            new BenchmarkGlSubmission(Milliseconds(span.Start - from), Milliseconds(span.End - span.Start),
                span.Fence == 0 ? null : span.Fence, ExplainGap(span.Start, span.End, from))).ToArray();
    }

    internal BenchmarkGapSchedule ExplainGap(long from, long to, long sampleStart)
    {
        var phases = new List<BenchmarkGapPhase>();
        foreach (var phase in _phases)
        {
            var overlap = phase.Spans.Sum(span => Math.Max(0, Math.Min(to, span.End) - Math.Max(from, span.Start)));
            if (overlap > 0) phases.Add(new(phase.From, phase.To, Milliseconds(overlap)));
        }
        var first = Array.FindIndex(_marks, mark => mark.At >= from);
        var last = Array.FindLastIndex(_marks, mark => mark.At <= to);
        // Include the nearest context mark at either edge if recorded.
        var start = first < 0 ? Math.Max(0, _marks.Length - 1) : Math.Max(0, first - 1);
        var end = Math.Min(_marks.Length, last + 2);
        var count = Math.Max(0, end - start);
        var sample = count <= MaxGapEvents ? _marks.Skip(start).Take(count) :
            _marks.Skip(start).Take(MaxGapEvents / 2).Concat(_marks.Skip(end - MaxGapEvents / 2).Take(MaxGapEvents / 2));
        var events = sample
            .Select(mark => new BenchmarkFrameEvent(mark.Phase.ToString(), Milliseconds(mark.At - sampleStart),
                mark.FenceValue == 0 ? null : mark.FenceValue)).ToArray();
        return new(_output, phases.ToArray(), events, Math.Max(0, count - MaxGapEvents));
    }

    private static double Milliseconds(long ticks) => ticks * 1000d / Stopwatch.Frequency;
}
