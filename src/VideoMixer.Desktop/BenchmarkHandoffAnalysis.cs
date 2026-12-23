using System.Diagnostics;

namespace VideoMixer.Desktop;

internal sealed record BenchmarkHandoffTrace(BenchmarkCompositionPhase Composition, string[] CompositorThreads,
    bool BatchSampleLimitReached, bool TargetSampleLimitReached, double[] TargetDrawsPerSecond,
    BenchmarkOutputHandoffTrace[] Outputs, BenchmarkTargetCadence[] TargetCadence, BenchmarkTargetCompletion TargetCompletion,
    BenchmarkBatchPublications Publications, BenchmarkFrameSchedule[] FrameScheduling, BenchmarkControlSchedule ControlScheduling,
    BenchmarkAvaloniaTimingSummary? AvaloniaTiming);

internal sealed record BenchmarkControlSchedule(int Ticks, double? IntervalP95Milliseconds, double? MaximumIntervalMilliseconds);

internal sealed record BenchmarkGapControlSchedule(int Ticks, double? PreviousTickAgeMilliseconds, double? FollowingTickDelayMilliseconds);

internal sealed record BenchmarkTargetCompletion(int Passes, double? AfterLastDrawP95Milliseconds,
    double? AfterLastDrawP99Milliseconds, double? AfterLastDrawMaximumMilliseconds);

internal sealed record BenchmarkTargetCadence(string Output, int Draws, double? IntervalP99Milliseconds,
    double? LongestIntervalMilliseconds, int IntervalsOver25Milliseconds, BenchmarkDrawGap[] LargestGaps);

internal sealed record BenchmarkDrawGap(double StartedAtMilliseconds, double IntervalMilliseconds,
    double BatchWaitMilliseconds, double BeforeFirstTargetMilliseconds, double BetweenTargetsMilliseconds,
    double AfterLastTargetMilliseconds, double OverlappingInlineStagingMilliseconds, double WaitingDuringPreviousRenderMilliseconds,
    BenchmarkGapSchedule[] FrameScheduling, BenchmarkGapControlSchedule ControlScheduling, BenchmarkAvaloniaGapTiming? AvaloniaTiming);

internal sealed record BenchmarkOutputHandoffTrace(string Output, int BracketedUpdates, int UnbracketedCallbacks,
    int UpdatesBeforePreviousHandoff, long BackpressureWaits, BenchmarkHandoffGap[] LargestGaps);

internal sealed record BenchmarkHandoffGap(double StartedAtMilliseconds, double IntervalMilliseconds,
    int OverlappingCallbacks, double BeforeGlMilliseconds, double GlCallbackMilliseconds, double UploadMilliseconds,
    double AfterGlMilliseconds, double ControlMilliseconds, double OutsideMeasuredUiMilliseconds,
    double BatchWaitMilliseconds, double WaitingDuringPreviousRenderMilliseconds, double CompositorRenderMilliseconds,
    double GcPauseMilliseconds, bool PreviousHandoffPendingAtNextUpdate, long FirstLayerVersionsAdvanced,
    double StagingMilliseconds, double DirectUploadMilliseconds, double GpuCopyMilliseconds, double SharedSubmissionMilliseconds,
    double CompositorBeforeTargetsMilliseconds, double CompositorBetweenTargetsMilliseconds, double CompositorAfterTargetsMilliseconds,
    double StagingMapMilliseconds, double StagingTransferMilliseconds, double StagingUnmapMilliseconds, double PreparedImportMilliseconds,
    BenchmarkGapSchedule[] FrameScheduling, BenchmarkGapControlSchedule ControlScheduling, BenchmarkAvaloniaGapTiming? AvaloniaTiming);

internal static class BenchmarkHandoffAnalysis
{
    private const int ReportedGaps = 5;

    internal static BenchmarkHandoffTrace Analyze(string[] names, BenchmarkRenderFrame[][] outputs, long[] backpressureWaits, long from, long to,
        IReadOnlyList<(long Start, long End)> controls, BenchmarkCompositionBatches batches, BenchmarkCompositorTargets targets,
        BenchmarkFrameTimelineReport[] schedules, BenchmarkAvaloniaTiming? avaloniaTiming, bool[] dxgiOutputs)
    {
        var frames = outputs.SelectMany(output => output).ToArray();
        var targetMarks = targets.Read();
        var clock = avaloniaTiming?.Read(names, targetMarks);
        var targetPasses = batches.TargetPasses(targetMarks);
        var afterLastDraw = targetPasses.Where(pass => pass.LastTarget >= from && pass.Rendered <= to)
            .Select(pass => Milliseconds(pass.Rendered - pass.LastTarget)).Order().ToArray();
        var targetCompletion = new BenchmarkTargetCompletion(afterLastDraw.Length,
            Percentile(afterLastDraw, .95), Percentile(afterLastDraw, .99), Percentile(afterLastDraw, 1));
        var targetCadence = new BenchmarkTargetCadence[names.Length];
        var targetRate = new double[names.Length];
        var summaries = new BenchmarkOutputHandoffTrace[outputs.Length];
        for (var output = 0; output < outputs.Length; output++)
        {
            var draws = targetMarks.Where(mark => mark.Output == output && mark.At >= from && mark.At < to)
                .Select(mark => mark.At).ToArray();
            var drawPairs = draws.Zip(draws.Skip(1), (previous, next) => (previous, next))
                .OrderBy(gap => gap.next - gap.previous).ToArray();
            var intervals = drawPairs.Select(gap => Milliseconds(gap.next - gap.previous)).ToArray();
            targetRate[output] = draws.Length / Stopwatch.GetElapsedTime(from, to).TotalSeconds;
            targetCadence[output] = new(names[output], draws.Length,
                Percentile(intervals, .99), Percentile(intervals, 1), intervals.Count(interval => interval > 25),
                drawPairs.TakeLast(ReportedGaps).Reverse().Select(gap => ExplainDrawGap(gap.previous, gap.next, from, frames, batches,
                    targetPasses, schedules, controls, clock)).ToArray());
            var measured = outputs[output].Where(frame => frame.Start >= from && frame.End <= to).ToArray();
            var bracketed = measured.Count(HasUpdateMarkers);
            var gaps = measured.Zip(measured.Skip(1), (previous, next) => (previous, next))
                .OrderByDescending(gap => gap.next.End - gap.previous.End).Take(ReportedGaps)
                .Select(gap => Explain(gap.previous, gap.next, from, frames, controls, batches, targetPasses, schedules, clock)).ToArray();
            summaries[output] = new(names[output], bracketed, measured.Length - bracketed,
                measured.Count(frame => HasUpdateMarkers(frame) && frame.PreviousHandoffPending), backpressureWaits[output], gaps);
        }
        var controlStarts = controls.Where(tick => tick.Start >= from && tick.Start < to).Select(tick => tick.Start).ToArray();
        var controlIntervals = controlStarts.Zip(controlStarts.Skip(1), (previous, next) => Milliseconds(next - previous)).Order().ToArray();
        return new(batches.Summarize(from, to), batches.ThreadNames(), batches.SampleLimitReached, targets.SampleLimitReached,
            targetRate, summaries, targetCadence, targetCompletion, batches.DescribePublications(from, to),
            schedules.Select((schedule, output) => schedule.Describe(from, to,
                dxgiOutputs[output] ? clock?.TargetReleases(output, from, to) : null)).ToArray(),
            new(controlStarts.Length, Percentile(controlIntervals, .95), Percentile(controlIntervals, 1)), clock?.Summarize(from, to));
    }

    private static double? Percentile(double[] sorted, double fraction) =>
        sorted.Length == 0 ? null : sorted[(int)Math.Ceiling(sorted.Length * fraction) - 1];

    private static BenchmarkDrawGap ExplainDrawGap(long from, long to, long sampleStart,
        BenchmarkRenderFrame[] frames, BenchmarkCompositionBatches batches, BenchmarkTargetPass[] passes,
        BenchmarkFrameTimelineReport[] schedules, IReadOnlyList<(long Start, long End)> controls, BenchmarkAvaloniaTimingReport? clock)
    {
        long Overlap(long start, long end) => Math.Max(0, Math.Min(to, end) - Math.Max(from, start));
        var staging = frames.Sum(frame => frame.SharedUpload.Staging * ((double)Overlap(frame.Start, frame.End) /
            Math.Max(1, frame.End - frame.Start)));
        var batch = batches.Measure(from, to);
        return new(Milliseconds(from - sampleStart), Milliseconds(to - from), Milliseconds(batch.Waiting),
            Milliseconds(passes.Sum(pass => Overlap(pass.Processed, pass.FirstTarget))),
            Milliseconds(passes.Sum(pass => Overlap(pass.FirstTarget, pass.LastTarget))),
            Milliseconds(passes.Sum(pass => Overlap(pass.LastTarget, pass.Rendered))), Milliseconds(staging),
            Milliseconds(batch.WaitingDuringPreviousRender), schedules.Select(schedule => schedule.ExplainGap(from, to, sampleStart)).ToArray(),
            ExplainControlScheduling(from, to, controls), clock?.ExplainGap(from, to, sampleStart));
    }

    private static BenchmarkHandoffGap Explain(BenchmarkRenderFrame previous, BenchmarkRenderFrame next, long sampleStart,
        BenchmarkRenderFrame[] frames, IReadOnlyList<(long Start, long End)> controls, BenchmarkCompositionBatches batches,
        BenchmarkTargetPass[] targetPasses, BenchmarkFrameTimelineReport[] schedules, BenchmarkAvaloniaTimingReport? clock)
    {
        var from = previous.End;
        var to = next.End;
        long Overlap(long start, long end) => Math.Max(0, Math.Min(to, end) - Math.Max(from, start));
        long before = 0, render = 0, after = 0;
        var callbacks = 0;
        double uploads = 0, staging = 0, direct = 0, copy = 0, submission = 0;
        double map = 0, transfer = 0, unmap = 0, prepared = 0;
        foreach (var frame in frames)
        {
            var callback = Overlap(frame.Start, frame.End);
            if (callback != 0)
            {
                render += callback;
                var fraction = (double)callback / Math.Max(1, frame.End - frame.Start);
                uploads += frame.UploadCpu * fraction;
                staging += frame.SharedUpload.Staging * fraction;
                direct += frame.SharedUpload.Direct * fraction;
                copy += frame.SharedUpload.Copy * fraction;
                submission += frame.SharedUpload.Submission * fraction;
                map += frame.SharedUpload.Map * fraction;
                transfer += frame.SharedUpload.Transfer * fraction;
                unmap += frame.SharedUpload.Unmap * fraction;
                prepared += frame.SharedUpload.PreparedImport * fraction;
                callbacks++;
            }
            if (!HasUpdateMarkers(frame)) continue;
            before += Overlap(frame.UpdateStart, frame.Start);
            after += Overlap(frame.End, frame.UpdateEnd);
        }

        var control = controls.Sum(tick => Overlap(tick.Start, tick.End));
        var unmeasured = Math.Max(0, to - from - before - render - after - control);
        var batch = batches.Measure(from, to);
        var beforeTargets = targetPasses.Sum(pass => Overlap(pass.Processed, pass.FirstTarget));
        var betweenTargets = targetPasses.Sum(pass => Overlap(pass.FirstTarget, pass.LastTarget));
        var afterTargets = targetPasses.Sum(pass => Overlap(pass.LastTarget, pass.Rendered));
        var versions = previous.Source == next.Source && previous.Version != 0 ? Math.Max(0, next.Version - previous.Version) : 0;
        return new(Milliseconds(from - sampleStart), Milliseconds(to - from), callbacks,
            Milliseconds(before), Milliseconds(render), Milliseconds(uploads), Milliseconds(after), Milliseconds(control),
            Milliseconds(unmeasured), Milliseconds(batch.Waiting), Milliseconds(batch.WaitingDuringPreviousRender),
            Milliseconds(batch.Rendering), TimeSpan.FromTicks(Math.Max(0, next.GcPauseTicks - previous.GcPauseTicks)).TotalMilliseconds,
            HasUpdateMarkers(next) && next.PreviousHandoffPending, versions,
            Milliseconds(staging), Milliseconds(direct), Milliseconds(copy), Milliseconds(submission),
            Milliseconds(beforeTargets), Milliseconds(betweenTargets), Milliseconds(afterTargets),
            Milliseconds(map), Milliseconds(transfer), Milliseconds(unmap), Milliseconds(prepared),
            schedules.Select(schedule => schedule.ExplainGap(from, to, sampleStart)).ToArray(), ExplainControlScheduling(from, to, controls),
            clock?.ExplainGap(from, to, sampleStart));
    }

    private static BenchmarkGapControlSchedule ExplainControlScheduling(long from, long to,
        IReadOnlyList<(long Start, long End)> controls)
    {
        var ticks = 0;
        long previous = 0, following = 0;
        foreach (var (start, _) in controls)
        {
            if (start < from) previous = start;
            else if (start <= to) ticks++;
            else
            {
                following = start;
                break;
            }
        }
        return new(ticks, previous == 0 ? null : Milliseconds(from - previous), following == 0 ? null : Milliseconds(following - to));
    }

    private static bool HasUpdateMarkers(BenchmarkRenderFrame frame) =>
        frame.UpdateStart > 0 && frame.UpdateStart <= frame.Start && frame.UpdateEnd >= frame.End;

    private static double Milliseconds(double ticks) => ticks * 1000 / Stopwatch.Frequency;
}
