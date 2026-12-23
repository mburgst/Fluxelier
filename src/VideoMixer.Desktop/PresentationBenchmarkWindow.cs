using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using VideoMixer.Core;
using VideoMixer.Desktop.Rendering;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

internal sealed record PresentationBenchmarkOptions(string Report, string Fixture)
{
    internal static bool TryParse(string[] args, out PresentationBenchmarkOptions? options)
    {
        options = null;
        if (args.Length != 3 || !".json".Equals(Path.GetExtension(args[1]), StringComparison.OrdinalIgnoreCase) ||
            !".mp4".Equals(Path.GetExtension(args[2]), StringComparison.OrdinalIgnoreCase)) return false;
        try { options = new(Path.GetFullPath(args[1]), Path.GetFullPath(args[2])); return true; }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or IOException) { return false; }
    }
}

internal sealed class PresentationBenchmarkWindow : Window
{
    private const int FrameWidth = 1920, FrameHeight = 1080;
    private const double FadeSeconds = .75;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private readonly PresentationBenchmarkOptions _options;
    private readonly CancellationTokenSource _stop = new();
    private bool _finished;

    private sealed record BenchmarkCase(int Feeds, string Device, int TileWidth, int TileHeight,
        PhaseOutput[] Steady, SourceGapBreakdown LongestSteadySourceGap, BenchmarkCycle[] Cycles, long DirectPresentationUploads,
        string[] CompositorThreads);
    private sealed record BenchmarkCycle(string Transition, double RequestToStartMilliseconds, double OwnerStartSpreadMilliseconds,
        double FadeMilliseconds, double PreloadMilliseconds, double FadeEndMediaSyncMilliseconds, int ShowTargetAllocations, int PeakExtraDecoders,
        BenchmarkCompositionPhase FadeComposition, BenchmarkCompositionPhase PreloadComposition,
        PhaseOutput[] Fade, PhaseOutput[] Preload, GapBreakdown LongestFadeGap, GapBreakdown LongestPreloadGap,
        SourceGapBreakdown LongestFadeSourceGap, SourceGapBreakdown LongestPreloadSourceGap, PreloadDecoderTiming[] PreloadDecoders);
    private sealed record PhaseOutput(int Feed, int Callbacks, GapSummary Render, GapSummary Source,
        double CallbackCpuP95Milliseconds, double UploadCpuP95Milliseconds, double CompositionCpuP95Milliseconds, long UploadBytes);
    private sealed record GapSummary(int Count, double P99Milliseconds, double MaximumMilliseconds, int Over50Milliseconds);
    private sealed record GapBreakdown(int Feed, double DurationMilliseconds, double StartFromPhaseMilliseconds, int OverlappingCallbacks,
        double RenderMilliseconds, double UploadMilliseconds, double NativeUploadMilliseconds, double TextureStorageMilliseconds,
        double ShaderCompileMilliseconds, double ControlMilliseconds, int Uploads, int StorageChanges, long UploadBytes,
        int MeasuredCompositorUpdates, double BeforeCallbackMilliseconds, double AfterCallbackMilliseconds,
        double BetweenUpdatesAndControlMilliseconds, double CompositionBatchWaitMilliseconds, double BatchWaitDuringPreviousRenderMilliseconds,
        double CompositorRenderMilliseconds, int ControlTicks, double GcPauseMilliseconds);
    private sealed record PreloadDecoderTiming(int Feed, double? OutgoingStopStarted, double? OutgoingStopReturned,
        double? Requested, double? WorkerStarted, double? LaunchStarted, double? ProcessStarted, double? FirstFrame);
    private sealed record SourceGapBreakdown(int Feed, double DurationMilliseconds, double StartFromPhaseMilliseconds,
        bool SameDecoder, long PreviousVersion, long Version, int RepeatedCallbacks, double LongestRenderIntervalMilliseconds,
        int DecoderPublications, double FirstNewReadStartedFromPreviousRenderMilliseconds, double FirstNewWaitToReadMilliseconds,
        double FirstNewReadMilliseconds, int FirstNewReadCalls, double FirstNewWaitBeforePublishMilliseconds, double FirstNewPublishMilliseconds,
        double FirstNewPublishedFromPreviousRenderMilliseconds, double SampledFrameAgeMilliseconds);

    private sealed class Cycle(PlaylistTransition transition, long requested, int initialAllocations, int feeds)
    {
        public PlaylistTransition Transition { get; } = transition;
        public long Requested { get; } = requested;
        public int InitialAllocations { get; } = initialAllocations;
        public long Started { get; set; }
        public double OwnerStartSpreadMilliseconds { get; set; }
        public long Ended { get; set; }
        public long Ready { get; set; }
        public double FadeEndMediaSyncMilliseconds { get; set; }
        public int PeakExtraDecoders { get; set; }
        public int Allocations { get; set; }
        public List<(long Start, long End)> Control { get; } = [];
        public FileFrameDecodeSamples?[] Outgoing { get; } = new FileFrameDecodeSamples?[feeds];
        public FileFrameDecodeSamples?[] Preloading { get; } = new FileFrameDecodeSamples?[feeds];
    }

    internal PresentationBenchmarkWindow(PresentationBenchmarkOptions options)
    {
        _options = options;
        Title = "Fluxelier · Presentation benchmark";
        ShowActivated = false;
        ShowInTaskbar = false;
        CanResize = false;
        Background = Brushes.Black;
        Opened += (_, _) => _ = Run();
        Closing += (_, args) =>
        {
            if (_finished) return;
            args.Cancel = true;
            _stop.Cancel();
        };
    }

    private async Task Run()
    {
        var cases = new List<BenchmarkCase>();
        string? error = null;
        try
        {
            if (!File.Exists(_options.Fixture)) throw new FileNotFoundException("Benchmark fixture is missing.", _options.Fixture);
            foreach (var count in new[] { 1, 4, 8 }) cases.Add(await Measure(count, _stop.Token));
        }
        catch (Exception failure)
        {
            error = failure.Message;
            AppLog.Write(failure.ToString());
            Environment.ExitCode = 1;
        }
        finally
        {
            try
            {
                var report = new
                {
                    passed = error is null, version = Program.Version, runtime = RuntimeInformation.FrameworkDescription,
                    logicalProcessors = Environment.ProcessorCount, fixture = Path.GetFileName(_options.Fixture),
                    compositionWidth = FrameWidth, compositionHeight = FrameHeight,
                    decoderFramesPerSecond = DecodeSettings.For(MediaResolution.FullHD1080).FramesPerSecond,
                    configuredFadeSeconds = FadeSeconds,
                    workload = "One visible render surface per local feed, three simultaneous prepared transitions, automatic preparation after each fade.",
                    measurement = "Completed application callbacks, sampled source versions and decoder pacing/read/publication. Phase gaps include intervals overlapping the phase.",
                    cases, error
                };
                Directory.CreateDirectory(Path.GetDirectoryName(_options.Report)!);
                await File.WriteAllTextAsync(_options.Report, JsonSerializer.Serialize(report, Json));
            }
            catch (Exception failure)
            {
                AppLog.Write(failure.ToString());
                Environment.ExitCode = 1;
            }
            finally { _finished = true; _stop.Dispose(); Close(); }
        }
    }

    private async Task<BenchmarkCase> Measure(int count, CancellationToken cancellation)
    {
        var engine = new MixerEngine(new(count));
        engine.SetProjectMode(SetMode.Presentation);
        engine.SetResolution(MediaResolution.FullHD1080);
        if (!engine.ApplyOutputs(engine.Project, engine.Project.Outputs,
            new() { Enabled = true, CanvasWidth = FrameWidth, CanvasHeight = FrameHeight }))
            throw new InvalidOperationException("Could not configure the Full HD feed canvas.");
        var feeds = engine.Project.Layers;
        foreach (var feed in feeds)
        {
            engine.SetClip(feed.Id, 0, new() { Name = "First", Source = _options.Fixture, Kind = SourceKind.Video });
            engine.SetClip(feed.Id, 1, new() { Name = "Second", Source = _options.Fixture, Kind = SourceKind.Video, Playback = new(2) });
            engine.SetPlaylistDefaults(feed.Id, new(90, PlaylistTransition.Dissolve, FadeSeconds));
            foreach (var clip in feed.Clips.OfType<ClipDefinition>()) engine.SetPlaylistItem(feed.Id, clip.Id, new(PlaylistAdvance.Timed, 90));
        }
        await using var media = new MediaPool { MeasureFileFrames = true };
        if (media.FfmpegPath is null) throw new InvalidOperationException("FFmpeg is required for the benchmark.");
        media.Synchronize(engine.Project);
        var clock = Stopwatch.StartNew();
        var batches = new BenchmarkCompositionBatches();
        var surfaces = feeds.Select(feed => new MixerSurface(engine, media, clock)
        {
            PlaylistFeedId = feed.Id,
            BenchmarkSamples = new([feed.Id], recordFeed: true, recordCompositorUpdates: true),
            BenchmarkBatches = batches
        }).ToArray();
        var (tileWidth, tileHeight) = ShowSurfaces(surfaces);
        var cycles = new List<Cycle>();
        Cycle? measuring = null;
        engine.Changed += OnChanged;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        timer.Tick += (_, _) =>
        {
            var start = Stopwatch.GetTimestamp();
            var measurement = measuring;
            media.CompletePlayback(engine);
            engine.AdvanceShow();
            if (measurement is not { } cycle) return;
            cycle.Control.Add((start, Stopwatch.GetTimestamp()));
            cycle.PeakExtraDecoders = Math.Max(cycle.PeakExtraDecoders, media.ExtraDecoderCount);
            for (var i = 0; i < feeds.Count; i++)
            {
                if (cycle.Ended == 0) cycle.Outgoing[i] ??= media.OutgoingFrameFor(feeds[i].Id)?.DecodeSamples;
                else cycle.Preloading[i] ??= media.PreparedFrame(feeds[i].Id)?.DecodeSamples;
            }
            if (cycle.Ended != 0 && cycle.Ready == 0 && AllReady()) cycle.Ready = Stopwatch.GetTimestamp();
        };
        timer.Start();
        try
        {
            await WaitUntil(() => surfaces.All(s => s.TotalFrames > 0), "Feed surfaces did not render.");
            var launched = Stopwatch.GetTimestamp();
            foreach (var surface in surfaces) surface.BenchmarkSamples!.Arm(launched);
            foreach (var feed in feeds) engine.StartPlaylist(feed.Id);
            await WaitUntil(() => AllReady() && surfaces.All(s => s.BenchmarkSamples!.AllLayersRendered),
                "Initial videos and their next frames did not become ready.");
            await Task.Delay(1500, cancellation);
            var steadyStart = Stopwatch.GetTimestamp();
            await Task.Delay(3000, cancellation);
            var steadyEnd = Stopwatch.GetTimestamp();

            foreach (var transition in new[] { PlaylistTransition.Dissolve, PlaylistTransition.Wipe, PlaylistTransition.Push })
            {
                foreach (var feed in feeds) engine.SetPlaylistDefaults(feed.Id, feed.Playlist with { Transition = transition });
                var cycle = new Cycle(transition, Stopwatch.GetTimestamp(), surfaces.Sum(s => s.ShowTargetAllocationCount), count);
                measuring = cycle;
                foreach (var feed in feeds)
                    if (!engine.StartPlaylist(feed.Id, feed.Clips[1 - feed.ActiveSlot!.Value]!.Id))
                        throw new InvalidOperationException("Could not start the prepared benchmark slide.");
                await WaitUntil(() => cycle.Ready != 0, "A simultaneous fade or the following preload did not finish.");
                cycle.Allocations = surfaces.Sum(s => s.ShowTargetAllocationCount) - cycle.InitialAllocations;
                if (cycle.PeakExtraDecoders > count) throw new IOException("The feed decoder budget was exceeded.");
                cycles.Add(cycle);
                measuring = null;
                await Task.Delay(350, cancellation);
            }
            VerifyOutputs();
            var traces = surfaces.Select(s => s.BenchmarkSamples!.ReadFeedFrames()).ToArray();
            PhaseOutput[] Phase(long start, long end) => traces.Select((trace, i) => Summarize(i + 1, trace, start, end)).ToArray();
            var result = cycles.Select(c => new BenchmarkCycle(c.Transition.ToString(), Elapsed(c.Requested, c.Started),
                c.OwnerStartSpreadMilliseconds, Elapsed(c.Started, c.Ended), Elapsed(c.Ended, c.Ready),
                c.FadeEndMediaSyncMilliseconds, c.Allocations, c.PeakExtraDecoders,
                batches.Summarize(c.Requested, c.Ended), batches.Summarize(c.Ended, c.Ready),
                Phase(c.Requested, c.Ended), Phase(c.Ended, c.Ready),
                ExplainLongestRenderGap(traces, c.Requested, c.Ended, c.Control, batches),
                ExplainLongestRenderGap(traces, c.Ended, c.Ready, c.Control, batches),
                ExplainLongestSourceGap(traces, c.Requested, c.Ended), ExplainLongestSourceGap(traces, c.Ended, c.Ready),
                ReadPreloadDecoders(c))).ToArray();
            return new(count, surfaces[0].DeviceDescription, tileWidth, tileHeight, Phase(steadyStart, steadyEnd),
                ExplainLongestSourceGap(traces, steadyStart, steadyEnd), result, surfaces.Sum(s => s.DirectPresentationUploads), batches.ThreadNames());
        }
        finally { timer.Stop(); engine.Changed -= OnChanged; Content = null; }

        bool AllReady() => feeds.All(f => f.ActiveClip is not null && media.PreparedFrame(f.Id)?.Version > 0);

        void OnChanged(ChangeKind kind)
        {
            if (kind != ChangeKind.PlaybackCompleted) return;
            var timestamp = Stopwatch.GetTimestamp();
            if (measuring is { } cycle)
            {
                if (cycle.Started == 0 && feeds.All(f => f.Transition?.Started is not null))
                {
                    cycle.Started = timestamp;
                    var starts = feeds.Select(f => f.Transition!.Started!.Value).ToArray();
                    cycle.OwnerStartSpreadMilliseconds = 1000 * (starts.Max() - starts.Min());
                }
                if (cycle.Started != 0 && cycle.Ended == 0 && feeds.All(f => f.Transition is null))
                    cycle.Ended = timestamp;
            }
            media.Synchronize(engine.Project);
            if (measuring is { } finished && finished.Ended == timestamp)
                finished.FadeEndMediaSyncMilliseconds = Elapsed(timestamp, Stopwatch.GetTimestamp());
        }

        async Task WaitUntil(Func<bool> done, string failure)
        {
            var requested = Stopwatch.GetTimestamp();
            while (!done())
            {
                foreach (var feed in feeds)
                    if (engine.ReadPlaylist(feed.Id).Error is { } error) throw new IOException(error);
                if (Stopwatch.GetElapsedTime(requested).TotalSeconds > 18) throw new TimeoutException(failure);
                await Task.Delay(20, cancellation);
            }
        }

        void VerifyOutputs()
        {
            foreach (var surface in surfaces)
            {
                if (surface.BenchmarkSamples!.Error is { } error) throw new IOException(error);
                if (surface.CompositionPixels != (FrameWidth, FrameHeight)) throw new IOException("The feed did not render at Full HD.");
            }
            if (media.ActiveDecoderCount != count || media.Diagnostics().Any(d => d.Error is not null || d.Ended))
                throw new IOException("The workload must have one playing video decoder per feed.");
        }
    }

    private (int Width, int Height) ShowSurfaces(MixerSurface[] surfaces)
    {
        var screen = Screens.Primary ?? throw new InvalidOperationException("The benchmark requires an interactive display.");
        var columns = Math.Min(surfaces.Length, 4);
        var rows = (surfaces.Length + columns - 1) / columns;
        var area = screen.WorkingArea;
        var width = Math.Min(320, (int)((area.Width / screen.Scaling - 48) / columns));
        var height = width * 9 / 16;
        var grid = new Grid();
        for (var i = 0; i < columns; i++) grid.ColumnDefinitions.Add(new ColumnDefinition(width, GridUnitType.Pixel));
        for (var i = 0; i < rows; i++) grid.RowDefinitions.Add(new RowDefinition(height, GridUnitType.Pixel));
        for (var i = 0; i < surfaces.Length; i++) Ui.Place(grid, surfaces[i], i % columns, i / columns);
        Width = width * columns; Height = height * rows;
        Position = new PixelPoint(area.X + 12, area.Y + 24);
        Content = grid;
        return (width, height);
    }

    private static PhaseOutput Summarize(int feed, BenchmarkRenderFrame[] trace, long start, long end)
    {
        var render = new List<double>();
        var source = new List<double>();
        var callback = new List<double>();
        var upload = new List<double>();
        var composition = new List<double>();
        long previousRender = 0, previousSource = 0, previousVersion = 0, bytes = 0;
        var previousGeneration = 0;
        foreach (var frame in trace)
        {
            if (frame.End >= start && previousRender != 0 && previousRender < end) render.Add(Elapsed(previousRender, frame.End));
            previousRender = frame.End;
            if (frame.Version > 0 && (frame.Source != previousGeneration || frame.Version != previousVersion))
            {
                if (frame.End >= start && previousSource != 0 && previousSource < end) source.Add(Elapsed(previousSource, frame.End));
                previousSource = frame.End;
                previousVersion = frame.Version;
                previousGeneration = frame.Source;
            }
            if (frame.End < start || frame.Start >= end) continue;
            callback.Add(Elapsed(frame.Start, frame.End));
            upload.Add(Elapsed(0, frame.UploadCpu));
            composition.Add(Elapsed(0, frame.CompositionCpu));
            bytes += frame.UploadBytes;
        }
        if (render.Count == 0 || source.Count == 0) throw new IOException("Insufficient render or video samples for a phase.");
        return new(feed, callback.Count, Gaps(render), Gaps(source), Percentile(callback, .95), Percentile(upload, .95),
            Percentile(composition, .95), bytes);
    }

    private static GapSummary Gaps(List<double> frames) =>
        new(frames.Count, Percentile(frames, .99), frames[^1], frames.Count(ms => ms > 50));

    private static SourceGapBreakdown ExplainLongestSourceGap(BenchmarkRenderFrame[][] traces, long start, long end)
    {
        var gap = (Feed: -1, From: 0, To: 0);
        long duration = 0;
        for (var feed = 0; feed < traces.Length; feed++)
        {
            var trace = traces[feed];
            var previous = -1;
            for (var i = 0; i < trace.Length; i++)
            {
                var frame = trace[i];
                if (frame.Version == 0) continue;
                if (previous >= 0)
                {
                    var from = trace[previous];
                    if (from.Source == frame.Source && from.Version == frame.Version) continue;
                    if (from.End >= end) break;
                    if (frame.End >= start && frame.End - from.End > duration)
                    {
                        gap = (feed, previous, i);
                        duration = frame.End - from.End;
                    }
                }
                previous = i;
            }
        }

        if (gap.Feed < 0) throw new IOException("The phase has no source intervals.");
        var frames = traces[gap.Feed];
        var before = frames[gap.From];
        var after = frames[gap.To];
        var sameDecoder = before.Source == after.Source;
        var threshold = sameDecoder ? before.Version : 0;
        var decoder = after.DecodeSamples ?? throw new IOException("Decoder trace unavailable.");
        FileFrameDecodeSample first = default, sampled = default;
        var publications = 0;
        foreach (var sample in decoder.Frames)
        {
            if (first.Version == 0 && sample.Version > threshold) first = sample;
            if (sample.Version == after.Version) sampled = sample;
            if (sample.Published > before.End && sample.Published <= after.End) publications++;
        }
        if (first.Version == 0 || sampled.Version == 0) throw new IOException("A sampled source version is missing from the decoder trace.");
        long maxRender = 0;
        var repeats = 0;
        for (var i = gap.From + 1; i <= gap.To; i++)
        {
            maxRender = Math.Max(maxRender, frames[i].End - frames[i - 1].End);
            if (frames[i].Source == before.Source && frames[i].Version == before.Version) repeats++;
        }
        return new(gap.Feed + 1, Elapsed(before.End, after.End), Elapsed(start, before.End), sameDecoder,
            before.Version, after.Version, repeats, Elapsed(0, maxRender), publications,
            Elapsed(before.End, first.ReadStarted), Elapsed(first.PacingStarted, first.ReadStarted),
            Elapsed(first.ReadStarted, first.ReadCompleted), first.ReadCalls,
            Elapsed(first.ReadCompleted, first.PublishStarted), Elapsed(first.PublishStarted, first.Published),
            Elapsed(before.End, first.Published), Elapsed(sampled.Published, after.End));
    }

    private static PreloadDecoderTiming[] ReadPreloadDecoders(Cycle cycle)
    {
        double? At(long timestamp) => timestamp == 0 ? null : Elapsed(cycle.Ended, timestamp);
        return cycle.Preloading.Select((media, index) =>
        {
            var stopped = cycle.Outgoing[index]?.ReadLifecycle() ?? default;
            var started = media?.ReadLifecycle() ?? default;
            return new PreloadDecoderTiming(index + 1, At(stopped.StopStarted), At(stopped.StopReturned),
                At(started.Requested), At(started.WorkerStarted), At(started.LaunchStarted), At(started.ProcessStarted), At(started.FirstFrame));
        }).ToArray();
    }

    private static GapBreakdown ExplainLongestRenderGap(BenchmarkRenderFrame[][] traces, long start, long end,
        IReadOnlyList<(long Start, long End)> controlTicks, BenchmarkCompositionBatches batches)
    {
        var gap = (Feed: -1, From: 0L, To: 0L, GcPause: 0L);
        for (var feed = 0; feed < traces.Length; feed++)
        {
            var frames = traces[feed];
            for (var i = 1; i < frames.Length && frames[i - 1].End < end; i++)
            {
                var from = frames[i - 1].End;
                var to = frames[i].End;
                if (to >= start && to - from > gap.To - gap.From)
                    gap = (feed, from, to, frames[i].GcPauseTicks - frames[i - 1].GcPauseTicks);
            }
        }
        if (gap.Feed < 0) throw new IOException("The phase has no render intervals.");
        long Overlap(long from, long to) => Math.Max(0, Math.Min(to, gap.To) - Math.Max(from, gap.From));
        var callbacks = traces.SelectMany(trace => trace.Where(f => f.End > gap.From && f.Start < gap.To)).ToArray();
        var updates = traces.SelectMany(trace => trace.Where(f => f.UpdateStart > 0 && f.UpdateEnd > gap.From && f.UpdateStart < gap.To)).ToArray();
        var before = updates.Sum(f => Overlap(f.UpdateStart, f.Start));
        var after = updates.Sum(f => Overlap(f.End, f.UpdateEnd));
        var control = controlTicks.Where(t => t.End > gap.From && t.Start < gap.To).ToArray();
        var ticks = control.Sum(t => Overlap(t.Start, t.End));
        var render = callbacks.Sum(f => Overlap(f.Start, f.End));
        // The gap can cut through another feed's callback. Its stages are tallied in proportion to the overlap.
        double Sum(Func<BenchmarkRenderFrame, long> select) => callbacks.Sum(f =>
            select(f) * (double)Overlap(f.Start, f.End) / Math.Max(1, f.End - f.Start))
            * 1000 / Stopwatch.Frequency;
        var batch = batches.Measure(gap.From, gap.To);
        return new(gap.Feed + 1, Elapsed(gap.From, gap.To), Elapsed(start, gap.From), callbacks.Length,
            Elapsed(0, render), Sum(f => f.UploadCpu), Sum(f => f.NativeUploadCpu), Sum(f => f.TextureStorageCpu),
            Sum(f => f.ShaderCompileCpu), Elapsed(0, ticks), callbacks.Sum(f => f.Uploads), callbacks.Sum(f => f.StorageChanges),
            callbacks.Sum(f => f.UploadBytes), updates.Length, Elapsed(0, before), Elapsed(0, after),
            Elapsed(0, Math.Max(0, gap.To - gap.From - render - before - after - ticks)),
            Elapsed(0, batch.Waiting), Elapsed(0, batch.WaitingDuringPreviousRender), Elapsed(0, batch.Rendering),
            control.Length, TimeSpan.FromTicks(gap.GcPause).TotalMilliseconds);
    }

    private static double Percentile(List<double> values, double quantile)
    {
        values.Sort();
        return values.Count == 0 ? 0 : values[(int)Math.Ceiling(values.Count * quantile) - 1];
    }

    private static double Elapsed(long start, long end) => Stopwatch.GetElapsedTime(start, end).TotalMilliseconds;
}
