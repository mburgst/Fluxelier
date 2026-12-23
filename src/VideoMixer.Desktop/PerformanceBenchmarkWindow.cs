using System.Diagnostics;
using System.Globalization;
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

internal sealed record PerformanceBenchmarkOptions(string Report, string Fixture, int SampleSeconds, bool ForceLocalUploads,
    bool EightLayersOnly, bool TraceHandoffs, bool ImmediateHandoff, bool StandardHandoff,
    bool IndependentCanvases, bool IndependentSnapshots, bool InlineStaging, bool EagerPresentation, bool QueuedProduction, bool PollGpuFences,
    bool SnapshotOutput, bool RegisteredFenceWait, bool CommitOutput, bool AnimationOnlyOutput, bool NativeAnimationClock, bool KeyedTextureOutput,
    bool LegacyOutputScheduling, bool LegacyGlSubmission, bool LegacyFenceHandoff, bool LegacyAvaloniaRender, bool LegacyDxgiPacing,
    bool NativeDxgiClock, bool LegacyDxgiTexturePacing,
    Win32CompositionMode? CompositionBackend, string? ProgramPreview)
{
    internal static bool TryParse(string[] args, out PerformanceBenchmarkOptions? options)
    {
        options = null;
        if (args.Length < 4 ||
            !int.TryParse(args[3], NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) || seconds is < 3 or > 60)
            return false;
        var flags = args[4..];
        var backends = flags.Where(flag => flag.StartsWith("--backend=", StringComparison.Ordinal)).ToArray();
        if (backends.Length > 1) return false;
        var backend = ParseCompositionBackend(backends.FirstOrDefault());
        if (backends.Length != 0 && backend is null ||
            flags.Any(flag => flag is "--native-dxgi-clock" or "--legacy-dxgi-texture-pacing") &&
            backend is not (null or Win32CompositionMode.LowLatencyDxgiSwapChain)) return false;
        if (flags.Distinct().Count() != flags.Length ||
            flags.Except(backends).Any(flag => flag is not ("--local-uploads" or "--eight-layers" or "--trace-handoffs"
                or "--immediate-handoff" or "--standard-handoff" or "--independent-canvases" or "--independent-snapshots" or "--inline-staging"
                or "--eager-presentation" or "--queued-production" or "--poll-gpu-fences" or "--snapshot-output" or "--registered-fence-wait"
                or "--commit-output" or "--animation-only-output" or "--native-animation-clock" or "--keyed-texture-output"
                or "--legacy-output-scheduling" or "--legacy-gl-submission" or "--legacy-fence-handoff" or "--legacy-avalonia-render"
                or "--legacy-dxgi-pacing" or "--native-dxgi-clock" or "--legacy-dxgi-texture-pacing"
                or "--preview=full" or "--preview=adaptive")) ||
            flags.Count(flag => flag.StartsWith("--preview=", StringComparison.Ordinal)) > 1 ||
            flags.Count(flag => flag is "--immediate-handoff" or "--standard-handoff") > 1 ||
            flags.Contains("--keyed-texture-output") && flags.Any(flag => flag is "--snapshot-output" or "--standard-handoff"
                or "--immediate-handoff" or "--eager-presentation" or "--queued-production" or "--poll-gpu-fences") ||
            flags.Contains("--registered-fence-wait") && flags.Any(flag => flag is "--poll-gpu-fences" or "--queued-production"
                or "--eager-presentation" or "--standard-handoff" or "--immediate-handoff") ||
            flags.Contains("--commit-output") && flags.Any(flag => flag is "--snapshot-output" or "--poll-gpu-fences"
                or "--queued-production" or "--eager-presentation" or "--standard-handoff" or "--immediate-handoff") ||
            flags.Contains("--animation-only-output") && flags.Any(flag => flag is "--commit-output" or "--registered-fence-wait"
                or "--snapshot-output" or "--poll-gpu-fences" or "--queued-production" or "--eager-presentation"
                or "--standard-handoff" or "--immediate-handoff"))
            return false;
        try
        {
            var output = Path.GetFullPath(args[1]);
            var input = Path.GetFullPath(args[2]);
            if (!Path.GetExtension(output).Equals(".json", StringComparison.OrdinalIgnoreCase) ||
                !Path.GetExtension(input).Equals(".mp4", StringComparison.OrdinalIgnoreCase))
                return false;
            options = new(output, input, seconds, flags.Contains("--local-uploads"), flags.Contains("--eight-layers"),
                flags.Contains("--trace-handoffs"), flags.Contains("--immediate-handoff"), flags.Contains("--standard-handoff"),
                flags.Contains("--independent-canvases"), flags.Contains("--independent-snapshots"), flags.Contains("--inline-staging"),
                flags.Contains("--eager-presentation"), flags.Contains("--queued-production"), flags.Contains("--poll-gpu-fences"),
                flags.Contains("--snapshot-output"), flags.Contains("--registered-fence-wait"), flags.Contains("--commit-output"),
                flags.Contains("--animation-only-output"), flags.Contains("--native-animation-clock"),
                flags.Contains("--keyed-texture-output"), flags.Contains("--legacy-output-scheduling"),
                flags.Contains("--legacy-gl-submission"), flags.Contains("--legacy-fence-handoff"),
                flags.Contains("--legacy-avalonia-render"), flags.Contains("--legacy-dxgi-pacing"),
                flags.Contains("--native-dxgi-clock"), flags.Contains("--legacy-dxgi-texture-pacing"), backend,
                flags.SingleOrDefault(flag => flag.StartsWith("--preview=", StringComparison.Ordinal))?["--preview=".Length..]);
            return true;
        }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or IOException)
        {
            return false;
        }
    }

    internal static Win32CompositionMode? ParseCompositionBackend(string? argument) => argument switch
    {
        "--backend=dxgi" => Win32CompositionMode.LowLatencyDxgiSwapChain,
        "--backend=winui" => Win32CompositionMode.WinUIComposition,
        "--backend=dcomp" => Win32CompositionMode.DirectComposition,
        _ => null
    };
}

internal sealed class PerformanceBenchmarkWindow : Window
{
    private const int CanvasWidth = 1920, CanvasHeight = 1080, WarmupSeconds = 2;
    private const double LayerFadeSeconds = .75;
    private static readonly TimeSpan StartupLimit = TimeSpan.FromSeconds(18);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly PerformanceBenchmarkOptions _options;
    private readonly Window _secondary = new() { ShowActivated = false, ShowInTaskbar = false, Background = Brushes.Black, CanResize = false };
    private readonly CancellationTokenSource _stop = new();
    private bool _finished;

    private sealed record BenchmarkCase(int VideoLayers, int SampleSeconds, BenchmarkOutput[] Outputs,
        IReadOnlyList<DecoderDiagnostic> Decoders, BenchmarkTransition Transition, BenchmarkDecoderWindow DecoderWindow,
        BenchmarkTextureVisibility? TextureVisibility, D3d11MediaSharingDiagnostics TextureSharing, BenchmarkHandoffTrace? Handoffs,
        BenchmarkReadyHandoff[] ReadyHandoffs, BenchmarkDirectDraw[] DirectDraws, long CanvasCopies, long CanvasReads,
        long CanvasDirectRenders, double? ProgramPreviewFramesPerSecond, long? ProgramPreviewNativeUploads, long? ProgramPreviewBatchedDraws);
    private sealed record BenchmarkDirectDraw(bool Active, long Draws, long SlotWaits, int PeakOutputSlots, string? Fallback,
        bool MailboxOutput, long MailboxPublications, long NativeMailboxPublications, long MailboxTakes,
        long LateMailboxTakes, long MailboxEmptyTicks,
        string? WindowCompositor, string TextureTransport, long AnimationParks, long AnimationWakes, long BatchedVideoDraws,
        bool BatchedVideoProgramWarmed);
    private sealed record BenchmarkReadyHandoff(bool Active, bool EventDrivenGpuWait, string? Fallback, long Exports, long NoFreeBuffer, long Superseded,
        long ReusedSnapshots, long SkippedProduction, long MirroredPublications, long GpuWaits, long GpuWakeups, long FenceRecoveries);
    private sealed record BenchmarkDecoderWindow(double ElapsedSeconds, BenchmarkDecoderSample[] Layers);
    private sealed record BenchmarkDecoderSample(string Layer, long PublishedFrames, double PublishedFramesPerSecond);
    private sealed record BenchmarkTransition(double ConfiguredSeconds, double CommandToCompletionMilliseconds,
        double? IncomingDecoderFirstFrameMilliseconds, double CommandToFadeStartMilliseconds,
        double FadeStartToCompletionMilliseconds, double CompletionToObservationMilliseconds);

    public PerformanceBenchmarkWindow(PerformanceBenchmarkOptions options)
    {
        _options = options;
        if (options.TraceHandoffs)
        {
            BenchmarkNativeSurfaces.RegisterOutput(PlatformImpl, 0);
            BenchmarkNativeSurfaces.RegisterOutput(_secondary.PlatformImpl, 1);
        }
        Title = "Fluxelier · Benchmark output 1";
        _secondary.Title = "Fluxelier · Benchmark output 2";
        Background = Brushes.Black;
        CanResize = false;
        ShowActivated = false;
        ShowInTaskbar = false;
        Closing += (_, eventArgs) => CancelClose(eventArgs);
        _secondary.Closing += (_, eventArgs) => CancelClose(eventArgs);
        Opened += (_, _) => _ = Run();
    }

    private void CancelClose(WindowClosingEventArgs eventArgs)
    {
        if (_finished) return;
        eventArgs.Cancel = true;
        _stop.Cancel();
    }

    private async Task Run()
    {
        var cases = new List<BenchmarkCase>();
        string? error = null;
        try
        {
            if (!File.Exists(_options.Fixture)) throw new FileNotFoundException("Benchmark fixture is missing.", _options.Fixture);
            TileWindows();
            foreach (var layers in _options.EightLayersOnly ? new[] { 8 } : new[] { 1, 4, 8 })
                cases.Add(await Measure(layers, _stop.Token));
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
                    passed = error is null,
                    version = Program.Version,
                    runtime = RuntimeInformation.FrameworkDescription,
                    operatingSystem = RuntimeInformation.OSDescription,
                    logicalProcessors = Environment.ProcessorCount,
                    fixture = Path.GetFileName(_options.Fixture),
                    canvasWidth = CanvasWidth,
                    canvasHeight = CanvasHeight,
                    decoderFramesPerSecond = DecodeSettings.For(MediaResolution.FullHD1080).FramesPerSecond,
                    warmupSeconds = WarmupSeconds,
                    forceLocalUploads = _options.ForceLocalUploads,
                    backgroundStaging = !_options.InlineStaging && !_options.ForceLocalUploads,
                    pacedPresentation = !_options.EagerPresentation && !_options.StandardHandoff && !_options.ImmediateHandoff,
                    limitsQueuedProduction = !_options.QueuedProduction && !_options.EagerPresentation &&
                        !_options.StandardHandoff && !_options.ImmediateHandoff,
                    sharedCanvas = !_options.IndependentCanvases && !_options.ImmediateHandoff,
                    sharedSnapshot = !_options.IndependentSnapshots && !_options.StandardHandoff && !_options.ImmediateHandoff,
                    requestedCompositionBackend = _options.CompositionBackend?.ToString(),
                    requestedNativeDxgiClock = _options.NativeDxgiClock,
                    dxgiRenderClock = DxgiRenderPass.ClockMode,
                    programPreview = _options.ProgramPreview,
                    handoffScheduling = _options.ImmediateHandoff ? "immediate" : _options.StandardHandoff ? "backpressure" : "gpu-ready",
                    requestedEventDrivenGpuWait = !_options.PollGpuFences && !_options.QueuedProduction && !_options.EagerPresentation &&
                        !_options.StandardHandoff && !_options.ImmediateHandoff,
                    requestedRegisteredFenceWait = _options.RegisteredFenceWait,
                    requestedCommitOutput = _options.CommitOutput || _options.RegisteredFenceWait,
                    requestedAnimationOnlyOutput = _options.AnimationOnlyOutput,
                    requestedNativeAnimationClock = _options.NativeAnimationClock,
                    requestedSnapshotOutput = _options.SnapshotOutput,
                    requestedKeyedTextureOutput = _options.KeyedTextureOutput,
                    requestedLegacyOutputScheduling = _options.LegacyOutputScheduling,
                    requestedLegacyGlSubmission = _options.LegacyGlSubmission,
                    requestedLegacyFenceHandoff = _options.LegacyFenceHandoff,
                    requestedLegacyAvaloniaRender = _options.LegacyAvaloniaRender,
                    requestedLegacyDxgiPacing = _options.LegacyDxgiPacing,
                    requestedLegacyDxgiTexturePacing = _options.LegacyDxgiTexturePacing,
                    workload = "Two mapped output windows, one saturation effect per video layer, one layer fade after the steady sample.",
                    measurement = "CPU render callbacks, texture upload requests and published source versions. CPU stage times include driver waits.",
                    cases,
                    error
                };
                Directory.CreateDirectory(Path.GetDirectoryName(_options.Report)!);
                await File.WriteAllTextAsync(_options.Report, JsonSerializer.Serialize(report, JsonOptions));
            }
            catch (Exception failure)
            {
                Environment.ExitCode = 1;
                AppLog.Write(failure.ToString());
            }
            finally
            {
                _finished = true;
                _stop.Dispose();
                _secondary.Close();
                Close();
            }
        }
    }

    private void TileWindows()
    {
        var screen = Screens.Primary ?? throw new InvalidOperationException("The benchmark requires an interactive Windows display.");
        var area = screen.WorkingArea;
        var scale = screen.Scaling;
        var width = Math.Max(160, Math.Min(640, (area.Width / scale - 64) / 2));
        Width = _secondary.Width = width;
        Height = _secondary.Height = width * 9 / 16;
        Position = new PixelPoint(area.X + 12, area.Y + 24);
        _secondary.Position = new PixelPoint(area.X + (int)(width * scale) + 32, area.Y + 24);
    }

    private async Task<BenchmarkCase> Measure(int count, CancellationToken cancellation)
    {
        var engine = new MixerEngine();
        engine.SetResolution(MediaResolution.FullHD1080);
        while (engine.Project.Layers.Count < count)
            if (engine.AddLayer() is null) throw new InvalidOperationException("Cannot create the requested benchmark layers.");
        var layers = engine.Project.Layers.Take(count).ToArray();
        foreach (var layer in layers)
        {
            engine.SetClip(layer.Id, 0, MediaImport.FromFile(_options.Fixture));
            engine.Execute(new(ControlAction.LayerOpacity, layer.Id), .85);
            var effect = engine.AddEffect(new(EffectScope.Layer, layer.Id), EffectKind.Saturation)
                ?? throw new InvalidOperationException("Cannot create the benchmark effect.");
            effect.Amount = .65;
        }
        var changingLayer = layers[^1];
        engine.SetClip(changingLayer.Id, 1, new ClipDefinition
        {
            Kind = SourceKind.Video,
            Name = "Benchmark transition",
            Source = _options.Fixture,
            Playback = new(2)
        });
        engine.SetLayerTransition(changingLayer.Id, LayerFadeSeconds);
        var profiles = new[] { new OutputProfile { Name = "Output 1" }, new OutputProfile { Name = "Output 2" } };
        var outputs = new OutputConfiguration { Enabled = true, CanvasWidth = CanvasWidth, CanvasHeight = CanvasHeight, Profiles = [.. profiles] };
        if (!engine.ApplyOutputs(engine.Project, engine.Project.Outputs, outputs))
            throw new InvalidOperationException("Cannot configure both benchmark outputs.");

        await using var media = new MediaPool();
        if (media.FfmpegPath is null) throw new InvalidOperationException("FFmpeg is required for the benchmark.");
        media.Synchronize(engine.Project);
        ClipTransition? measuredTransition = null;
        long fadeCompleted = 0;
        engine.Changed += kind =>
        {
            if (kind == ChangeKind.PlaybackCompleted && fadeCompleted == 0 && measuredTransition is not null && changingLayer.Transition is null)
                fadeCompleted = Stopwatch.GetTimestamp();
            if (kind is ChangeKind.Playback or ChangeKind.PlaybackCompleted) media.Synchronize(engine.Project);
        };
        var renderClock = Stopwatch.StartNew();
        var layerIds = layers.Select(layer => layer.Id).ToArray();
        var sharing = new D3d11MediaSharing(forceUnavailable: _options.ForceLocalUploads, backgroundStaging: !_options.InlineStaging);
        var batches = _options.TraceHandoffs ? new BenchmarkCompositionBatches() : null;
        var targets = _options.TraceHandoffs ? new BenchmarkCompositorTargets() : null;
        using var avaloniaTiming = _options.TraceHandoffs ? new BenchmarkAvaloniaTiming() : null;
        var controlTicks = batches is null ? null : new List<(long Start, long End)>(4096);
        var surfaces = profiles.Select(profile => new MixerSurface(engine, media, renderClock)
        {
            OutputProfileId = profile.Id,
            BenchmarkSamples = new(layerIds, recordFeed: batches is not null, recordCompositorUpdates: batches is not null),
            MediaSharing = sharing,
            PaceVjOutputHandoffs = !_options.ImmediateHandoff,
            UseReadyVjHandoff = !_options.ImmediateHandoff && !_options.StandardHandoff,
            ShareVjComposition = !_options.IndependentCanvases && !_options.ImmediateHandoff,
            ShareIdenticalAvaloniaImages = !_options.IndependentSnapshots,
            PaceReadyOutputProduction = !_options.EagerPresentation,
            LimitQueuedVjProduction = !_options.QueuedProduction,
            PollReadyOutputFences = _options.PollGpuFences,
            UseRegisteredFenceWait = _options.RegisteredFenceWait,
            UseCommitOutput = _options.CommitOutput || _options.RegisteredFenceWait,
            UseAnimationOnlyOutput = _options.AnimationOnlyOutput,
            UseNativeAnimationClock = _options.NativeAnimationClock,
            UseKeyedTextureOutput = _options.KeyedTextureOutput,
            UseLegacyOutputScheduling = _options.LegacyOutputScheduling,
            UseLegacyGlSubmission = _options.LegacyGlSubmission,
            UseLegacyFenceHandoff = _options.LegacyFenceHandoff,
            UseLegacyAvaloniaRender = _options.LegacyAvaloniaRender,
            UseLegacyDxgiPacing = _options.LegacyDxgiPacing,
            UseLegacyDxgiTexturePacing = _options.LegacyDxgiTexturePacing,
            PreferDirectOutput = !_options.SnapshotOutput,
            BenchmarkBatches = batches
        }).ToArray();
        MixerSurface? preview = null;
        Window? previewWindow = null;
        if (_options.ProgramPreview is not null)
        {
            preview = new MixerSurface(engine, media, renderClock)
            {
                RenderPixelLimit = 960 * 540,
                OptimizeProgramPreview = _options.ProgramPreview == "adaptive",
                OutputNeedsRenderTime = _options.ProgramPreview == "adaptive"
                    ? now => surfaces[0].HasOutputPressure(now) || surfaces[1].HasOutputPressure(now) : null
            };
            previewWindow = new Window
            {
                Title = "Fluxelier · Benchmark program preview", Content = preview, Width = 320, Height = 180,
                CanResize = false, ShowActivated = false, ShowInTaskbar = false,
                Position = new PixelPoint(Position.X, Position.Y + (int)(Height * RenderScaling) + 60)
            };
        }
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        timer.Tick += (_, _) =>
        {
            var started = controlTicks is null ? 0 : Stopwatch.GetTimestamp();
            engine.AdvanceTransport();
            engine.AdvancePerformance();
            media.CompletePlayback(engine);
            engine.AdvanceShow();
            if (controlTicks is { Count: < 4096 }) controlTicks.Add((started, Stopwatch.GetTimestamp()));
        };
        Content = targets?.Mark(surfaces[0], 0) ?? surfaces[0];
        _secondary.Content = targets?.Mark(surfaces[1], 1) ?? surfaces[1];
        if (!_secondary.IsVisible) _secondary.Show(this);
        timer.Start();
        try
        {
            previewWindow?.Show(this);
            await WaitUntil(() => surfaces.All(surface => surface.TotalFrames > 0) && (preview is null || preview.TotalFrames > 0),
                "All requested surfaces must render.");
            var textureVisibility = sharing.ReadDiagnostics().ActiveContexts > 0 ? null
                : await surfaces[0].ProbeTextureVisibilityAsync(surfaces[1], cancellation);
            var launch = Stopwatch.GetTimestamp();
            foreach (var surface in surfaces) surface.BenchmarkSamples!.Arm(launch);
            engine.LaunchColumn(0);
            await WaitUntil(() => media.ActiveDecoderCount == count &&
                surfaces.All(surface => surface.BenchmarkSamples!.AllLayersRendered),
                $"Both outputs must render all {count} video layers.");

            await Task.Delay(TimeSpan.FromSeconds(WarmupSeconds), cancellation);
            var decoderSampleStart = Stopwatch.GetTimestamp();
            var initialDecoderFrames = media.Diagnostics().ToDictionary(decoder => decoder.Layer, decoder => decoder.Frames);
            var sampleStart = Stopwatch.GetTimestamp();
            var previewStart = preview?.TotalFrames;
            var nativeUploadStart = preview?.DirectPresentationUploads;
            var previewBatchesStart = preview?.BatchedVideoDraws;
            var sampleEnd = sampleStart + _options.SampleSeconds * Stopwatch.Frequency;
            foreach (var surface in surfaces) surface.BenchmarkSamples!.BeginWindow(sampleStart, sampleEnd);
            avaloniaTiming?.BeginWindow(sampleStart, sampleEnd);
            var initialHandoffs = surfaces.Select(ReadHandoff).ToArray();
            var initialDirectDraws = surfaces.Select(ReadDirectDraws).ToArray();
            var initialCopies = sharing.CanvasCopies;
            var initialDirectRenders = sharing.CanvasDirectRenders;
            var initialReads = sharing.CanvasReads;
            await Task.Delay(TimeSpan.FromSeconds(_options.SampleSeconds), cancellation);
            var previewRate = (preview?.TotalFrames - previewStart) / Stopwatch.GetElapsedTime(sampleStart).TotalSeconds;
            var nativePreviewUploads = preview?.DirectPresentationUploads - nativeUploadStart;
            var previewBatches = preview?.BatchedVideoDraws - previewBatchesStart;
            if (previewRate is <= 0) throw new IOException("The program preview stopped rendering during the sample.");
            var canvasCopies = sharing.CanvasCopies - initialCopies;
            var canvasDirectRenders = sharing.CanvasDirectRenders - initialDirectRenders;
            var canvasReads = sharing.CanvasReads - initialReads;
            var handoffWindow = surfaces.Select((surface, index) =>
            {
                var initial = initialHandoffs[index];
                var current = ReadHandoff(surface);
                return current with
                {
                    Exports = current.Exports - initial.Exports,
                    NoFreeBuffer = current.NoFreeBuffer - initial.NoFreeBuffer,
                    Superseded = current.Superseded - initial.Superseded,
                    ReusedSnapshots = current.ReusedSnapshots - initial.ReusedSnapshots,
                    SkippedProduction = current.SkippedProduction - initial.SkippedProduction,
                    MirroredPublications = current.MirroredPublications - initial.MirroredPublications,
                    GpuWaits = current.GpuWaits - initial.GpuWaits,
                    GpuWakeups = current.GpuWakeups - initial.GpuWakeups,
                    FenceRecoveries = current.FenceRecoveries - initial.FenceRecoveries
                };
            }).ToArray();
            var directDraws = surfaces.Select((surface, index) =>
            {
                var initial = initialDirectDraws[index];
                var current = ReadDirectDraws(surface);
                return current with
                {
                    Draws = current.Draws - initial.Draws,
                    SlotWaits = current.SlotWaits - initial.SlotWaits,
                    MailboxPublications = current.MailboxPublications - initial.MailboxPublications,
                    NativeMailboxPublications = current.NativeMailboxPublications - initial.NativeMailboxPublications,
                    MailboxTakes = current.MailboxTakes - initial.MailboxTakes,
                    LateMailboxTakes = current.LateMailboxTakes - initial.LateMailboxTakes,
                    MailboxEmptyTicks = current.MailboxEmptyTicks - initial.MailboxEmptyTicks,
                    AnimationParks = current.AnimationParks - initial.AnimationParks,
                    AnimationWakes = current.AnimationWakes - initial.AnimationWakes,
                    BatchedVideoDraws = current.BatchedVideoDraws - initial.BatchedVideoDraws
                };
            }).ToArray();
            var decoders = media.Diagnostics();
            var decoderElapsedSeconds = Stopwatch.GetElapsedTime(decoderSampleStart).TotalSeconds;
            CheckErrors();
            var measured = surfaces.Select((surface, index) =>
            {
                var scale = TopLevel.GetTopLevel(surface)?.RenderScaling ?? 1;
                return surface.BenchmarkSamples!.Read(profiles[index].Name, surface.DeviceDescription, surface.CompositionPixels,
                    ((int)(surface.Bounds.Width * scale), (int)(surface.Bounds.Height * scale)));
            }).ToArray();
            if (measured.Where((output, index) => output.RenderCallbacks + handoffWindow[index].MirroredPublications < 2 ||
                output.CompositionWidth != CanvasWidth || output.CompositionHeight != CanvasHeight).Any())
                throw new IOException("The measurement needs two active output contexts at the configured canvas size.");
            if (initialDecoderFrames.Count != count || decoders.Count != count ||
                decoders.Any(decoder => !initialDecoderFrames.TryGetValue(decoder.Layer, out var frames) || decoder.Frames <= frames || decoder.Ended))
                throw new IOException("The benchmark did not have the requested active video decoders.");
            var decoderWindow = new BenchmarkDecoderWindow(decoderElapsedSeconds, decoders.Select(decoder =>
            {
                var published = decoder.Frames - initialDecoderFrames[decoder.Layer];
                return new BenchmarkDecoderSample(decoder.Layer, published, published / decoderElapsedSeconds);
            }).ToArray());

            var brightness = await Task.WhenAll(surfaces.Select(surface => surface.ProbeBrightnessAsync())).WaitAsync(cancellation);
            if (brightness.Any(value => value <= 1)) throw new IOException("Both output windows must display the moving fixture.");
            var switchRequested = Stopwatch.GetTimestamp();
            var commandSeconds = engine.Transport.ReadTime().Seconds;
            engine.Execute(new(ControlAction.LaunchClip, changingLayer.Id, Slot: 1));
            measuredTransition = changingLayer.Transition;
            if (measuredTransition is null || media.ExtraDecoderCount != 1)
                throw new IOException("The benchmark could not start its one-layer transition.");
            await WaitUntil(() => changingLayer.Transition is null && media.ExtraDecoderCount == 0,
                "The requested layer fade must complete.");
            CheckErrors();
            var observed = Stopwatch.GetTimestamp();
            if (measuredTransition.Started is not { } fadeStarted || fadeCompleted == 0)
                throw new IOException("The benchmark did not observe both fade phases on the control owner.");
            var startMilliseconds = (fadeStarted - commandSeconds) * 1000;
            var transition = new BenchmarkTransition(LayerFadeSeconds, Stopwatch.GetElapsedTime(switchRequested, observed).TotalMilliseconds,
                media.Diagnostics().Single(decoder => decoder.Clip == "Benchmark transition").FirstFrameMilliseconds,
                startMilliseconds, Stopwatch.GetElapsedTime(switchRequested, fadeCompleted).TotalMilliseconds - startMilliseconds,
                Stopwatch.GetElapsedTime(fadeCompleted, observed).TotalMilliseconds);
            var textureSharing = sharing.ReadDiagnostics();
            if (_options.ForceLocalUploads && (textureSharing.LocalUploads == 0 || textureSharing.SharedReads != 0))
                throw new IOException("The forced local run did not use only the established upload path.");
            var handoffs = batches is null ? null : BenchmarkHandoffAnalysis.Analyze(profiles.Select(profile => profile.Name).ToArray(),
                surfaces.Select(surface => surface.BenchmarkSamples!.ReadFeedFrames()).ToArray(),
                surfaces.Select(surface => surface.VjOutputBackpressureWaits).ToArray(), sampleStart, sampleEnd, controlTicks!, batches, targets!,
                surfaces.Select((surface, index) => surface.BenchmarkSamples!.FrameTimeline!.Read(profiles[index].Name)).ToArray(), avaloniaTiming,
                directDraws.Select(output => output.Active && output.WindowCompositor == "dxgi").ToArray());
            return new(count, _options.SampleSeconds, measured, decoders, transition, decoderWindow, textureVisibility, textureSharing,
                handoffs, handoffWindow, directDraws, canvasCopies, canvasReads, canvasDirectRenders,
                previewRate, nativePreviewUploads, previewBatches);
        }
        finally
        {
            timer.Stop();
            previewWindow?.Close();
            Content = _secondary.Content = null;
        }

        async Task WaitUntil(Func<bool> ready, string failure)
        {
            var started = Stopwatch.GetTimestamp();
            while (!ready())
            {
                CheckErrors();
                if (Stopwatch.GetElapsedTime(started) >= StartupLimit) throw new TimeoutException(failure);
                await Task.Delay(25, cancellation);
            }
        }

        void CheckErrors()
        {
            if (preview?.RenderError is { } previewError) throw new IOException(previewError);
            foreach (var surface in surfaces)
                if ((surface.BenchmarkSamples!.Error ?? surface.RenderError) is { } error) throw new IOException(error);
            foreach (var layer in layers)
                if (media.ErrorFor(layer.Id) is { } error) throw new IOException(layer.Name + " · " + error);
        }
    }

    private static BenchmarkReadyHandoff ReadHandoff(MixerSurface surface) => new(surface.ReadyVjHandoffActive,
        surface.ReadyVjUsesBatchScheduler, surface.ReadyVjFallback, surface.ReadyVjExports, surface.ReadyVjNoBuffer,
        surface.ReadyVjSuperseded, surface.ReadyVjImageReuses, surface.ReadyVjSkippedProduction, surface.ReadyVjMirroredPublications,
        surface.ReadyVjGpuWaits, surface.ReadyVjGpuWakeups, surface.ReadyVjFenceRecoveries);

    private static BenchmarkDirectDraw ReadDirectDraws(MixerSurface surface) => new(surface.ReadyVjDirectOutput,
        surface.ReadyVjDirectDraws, surface.ReadyVjDirectSlotWaits, surface.ReadyVjPeakSlots, surface.ReadyVjDirectFallback,
        surface.ReadyVjMailboxOutput, surface.ReadyVjMailboxPublications, surface.ReadyVjNativeMailboxPublications,
        surface.ReadyVjMailboxTakes,
        surface.ReadyVjLateMailboxTakes, surface.ReadyVjMailboxEmptyTicks, surface.ReadyVjWindowCompositor,
        surface.ReadyVjDirectTextureTransport, surface.ReadyVjAnimationParks, surface.ReadyVjAnimationWakes,
        surface.BatchedVideoDraws, surface.BatchedVideoProgramWarmed);
}
