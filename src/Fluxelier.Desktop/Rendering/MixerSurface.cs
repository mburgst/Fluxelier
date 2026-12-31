using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.OpenGL;
using Avalonia.Rendering.Composition;
using Silk.NET.OpenGL;
using Fluxelier.Core;
using Fluxelier.Media;

namespace Fluxelier.Desktop.Rendering;

public sealed record FrameProbe(double Red, double Green, double Blue, ulong Fingerprint)
{ public double Brightness => (Red + Green + Blue) / 3; }

/// <summary>Source → clip chain → layer chain → composition → master chain → master gain.</summary>
public sealed partial class MixerSurface(MixerEngine engine, MediaPool? media, Stopwatch clock) : Decorator
{
    internal StillCueScene? StillScene { get; init; }
    internal bool ContinuousRendering { get; set; } = true;
    private GL? _gl;
    private uint _vao;
    private int _width, _height;
    private int _maxTextureSize;
    private bool _es;
    // Two scratch targets for sources/effects; two for composition, never sampling the draw target.
    private readonly (uint Fbo, uint Texture)[] _targets = new (uint, uint)[4];
    private readonly Dictionary<string, GpuProgram> _programs = [];
    // Program lookups run for every layer and stage of a frame. Keep their keys instead of formatting them again.
    private static readonly Dictionary<EffectKind, string> EffectProgramKeys =
        Enum.GetValues<EffectKind>().ToDictionary(kind => kind, kind => "effect:" + kind);
    private static readonly Dictionary<BlendMode, string> BlendProgramKeys =
        Enum.GetValues<BlendMode>().ToDictionary(mode => mode, mode => "blend:" + mode);
    private static readonly Dictionary<BlendMode, string> PatchMixProgramKeys =
        Enum.GetValues<BlendMode>().ToDictionary(mode => mode, mode => "patch:mix:" + mode);
    private readonly Dictionary<string, string> _generatorKeys = [];
    private readonly Dictionary<Guid, TextureState> _textures = [];
    internal int ResidentMediaTextures => _textures.Count + (_sparePresentationTexture is null ? 0 : 1);
    private readonly Dictionary<string, string> _failed = [];
    private readonly HashSet<string> _loggedErrors = [];
    private readonly Stopwatch _fpsClock = Stopwatch.StartNew();
    private int _frames;
    private double _frameBeat;
    private bool _paceSharedUploads;
    private PerformanceFrame _performance=new(0,new Dictionary<ControlTarget,double>());
    private TaskCompletionSource<FrameProbe>? _probe;
    private (double X,double Y) _probePoint=(.5,.5);
    private GpuProgram? _present;
    public string DeviceDescription { get; private set; } = "GPU initializing…";
    public string? RenderError { get; private set; }
    public double FramesPerSecond { get; private set; }
    public long TotalFrames { get; private set; }
    internal long OutputFrameCount => TotalFrames + ReadyVjMirroredPublications;
    public int LastEffectPasses { get; private set; }
    public FrameTimings CpuTimings { get; }=new();
    internal BenchmarkRenderSamples? BenchmarkSamples { get; init; }
    internal BenchmarkCompositionBatches? BenchmarkBatches { get; init; }
    private Action? _beginMeasuredUpdate, _endMeasuredUpdate;
    internal D3d11MediaSharing? MediaSharing { get; init; }
    private bool HasPendingOutputFrame => _probe is not null || Volatile.Read(ref _monitorCapture) is not null ||
        Volatile.Read(ref _effectCapture) is not null || _posterRequests.Count != 0 || _compileRequests.Count != 0 ||
        Volatile.Read(ref _textureProbeWork) is not null || Volatile.Read(ref _releaseTextureProbe);

    internal Task<FrameProbe> ProbeAsync()=>ProbeAtAsync(.5,.5);
    internal Task<FrameProbe> ProbeAtAsync(double x,double y)
    {
        if(!double.IsFinite(x) || !double.IsFinite(y) || x is <0 or >1 || y is <0 or >1)throw new ArgumentOutOfRangeException(nameof(x));
        if (_probe is not null) throw new InvalidOperationException("A frame probe is already pending.");
        _probePoint=(x,y);
        _probe = new(TaskCreationOptions.RunContinuationsAsynchronously);
        RequestReadbackFrame();
        return _probe.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }
    internal async Task<double> ProbeBrightnessAsync() => (await ProbeAsync()).Brightness;

    internal void RefreshStillFrame() => RequestNextFrameRendering();

    private void OnOpenGlInit(GlInterface gl)
    {
        CpuTimings.Clear();
        try
        {
            _gl = GL.GetApi(gl.GetProcAddress); _es = _renderVersion.Type == GlProfileType.OpenGLES;
            _gl.GetInteger(GetPName.MaxTextureSize, out _maxTextureSize);
            FindPackedTextures();
            if (_es && OperatingSystem.IsWindows() && !ForceGlPresentationUploads) _presentationResolver = gl.GetProcAddress;
            _vao = _gl.GenVertexArray();
            for (var i = 0; i < _targets.Length; i++) _targets[i] = (_gl.GenFramebuffer(), _gl.GenTexture());
            _present = Compile(ShaderLibrary.Present(_es));
            DeviceDescription = $"{gl.Renderer} · {gl.Version}";
            AppLog.Write("GPU " + DeviceDescription);
            MediaSharing?.Attach(this, _gl, gl.GetProcAddress, _es, ElementComposition.GetElementVisual(this)?.Compositor);
            if (OptimizeProgramPreview && _es && OperatingSystem.IsWindows()) WarmBatchedVideoProgram();
        }
        catch (Exception error) { Report(error); }
    }

    private void OnOpenGlRender(GlInterface gl, int fb, object? productionCycle = null, ulong benchmarkFence = 0)
    {
        if (_gl is null || _present is null) return;
        // An on-demand capture can render before the paced successor fires.
        // The new callback owns the next request, including Presentation's batch wait.
        if (_previewTimer is { IsEnabled: true }) _previewTimer.Stop();
        var started=Stopwatch.GetTimestamp();
        var timeline = BenchmarkSamples?.FrameTimeline;
        BenchmarkSamples?.BeginCallback();
        var completed = false;
        try
        {
            timeline?.Mark(BenchmarkFramePhase.GlStateStart, benchmarkFence);
            _renderedCanvasSequence = 0;
            _renderedForMirrors = false;
            RenderError = null; LastEffectPasses = 0; _reducedEffectTargetsUsed = false; RenderedHand = null;
            _patchTargetsUsed = 0;
            _groupTargetsUsed = 0;
            LastPatchCopies = 0;
            _lumaMeshDepthUsed = false;
            AppliedModelDepth = false;
            _usedMaskTextures.Clear();
            _usedDisplacementImages.Clear();
            _usedLutTextures.Clear();
            _usedTitles.Clear();
            _usedIsf.Clear();
            _personTextureUsed = false; _personInputUsed = false; RenderedPersonSourceVersion = 0;
            _performance=StillScene?.Performance ?? engine.SamplePerformance(); _frameBeat = StillScene?.Beat ?? _performance.Beat;
            var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
            var fullWidth = Math.Max(16, (int)(Bounds.Width * scale));
            var fullHeight = Math.Max(16, (int)(Bounds.Height * scale));
            ReadOutputConfiguration();
            _multiLayerPreview = IsMultiLayerPreview();
            var viewWidth = Math.Max(16, Math.Min(fullWidth, (int)(fullHeight * 16.0 / 9)));
            var viewHeight = Math.Max(16, (int)(viewWidth * 9.0 / 16));
            var width = StillScene is null ? viewWidth : Math.Min(640, viewWidth);
            var height = StillScene is null ? viewHeight : Math.Min(360, viewHeight);
            var spout = ProgramSpoutOutput is { Completion.IsCompleted: false } activeSpout ? activeSpout : null;
            var camera = ProgramVirtualCamera is { Completion.IsCompleted: false, HasRecentRequest: true } activeCamera ? activeCamera : null;
            var recorder = ProgramRecorder is { IsRunning: true } activeRecorder ? activeRecorder : null;
            if (recorder is { PreserveAlpha: true } && AlphaRecordingIssue() is { } problem)
            {
                recorder.RejectFrame(problem);
                recorder = null;
            }
            _recordingAlpha = recorder is { PreserveAlpha: true };
            var still = Volatile.Read(ref _stillRequest);
            var exportHeight = Math.Max(Math.Max(spout?.Height ?? 0, camera is null ? 0 : VirtualCameraOutput.Height),
                Math.Max(recorder?.Height ?? 0, still is null ? 0 : StillHeight));
            var exportWidth = exportHeight * 16 / 9;
            if (_portraitFeed)
            {
                // Drawn in the size of its window like a landscape picture.
                var turned = _outputProfile is { } screen && screen.Width > screen.Height;
                var (across, up) = exportHeight != 0 ? (exportWidth, exportHeight) : turned ? (fullHeight, fullWidth) : (fullWidth, fullHeight);
                width = Math.Max(16, Math.Min(across, up * 9 / 16));
                height = Math.Max(16, width * 16 / 9);
            }
            else if(_outputConfig.Enabled) {
                var pixelLimit = Math.Max(RenderPixelLimit, exportWidth * exportHeight);
                var factor=Math.Min(1,Math.Sqrt(pixelLimit/(double)(_outputConfig.CanvasWidth*_outputConfig.CanvasHeight)));
                width=Math.Max(16,(int)Math.Round(_outputConfig.CanvasWidth*factor)); height=Math.Max(16,(int)Math.Round(_outputConfig.CanvasHeight*factor));
            }
            else if (exportWidth != 0) { width = exportWidth; height = exportHeight; }
            EnsureTargets(width, height);
            _gl.BindVertexArray(_vao);
            _gl.Disable(EnableCap.DepthTest); _gl.Disable(EnableCap.ScissorTest); _gl.Disable(EnableCap.CullFace);
            _gl.ColorMask(true, true, true, true);
            _gl.BlendEquation(BlendEquationModeEXT.FuncAdd);
            timeline?.Mark(BenchmarkFramePhase.GlStateReady, benchmarkFence);
            var sharesVjBatch = MediaSharing is { CanPaceUploads: true } && engine.Project.Mode == SetMode.Vj && StillScene is null;
            _paceSharedUploads = sharesVjBatch && !engine.Project.Blackout && _probe is null &&
                Volatile.Read(ref _monitorCapture) is null && Volatile.Read(ref _effectCapture) is null;
            MediaSharing?.BeginFrame(this, sharesVjBatch, productionCycle);
            timeline?.Mark(BenchmarkFramePhase.GlMediaReady, benchmarkFence);
            PruneResources();
            _showTargetsUsed = false;
            BeginTemporalFrame();
            var compositionStarted = BenchmarkSamples is null ? 0 : Stopwatch.GetTimestamp();
            PreparePresentationGraphics();
            timeline?.Mark(BenchmarkFramePhase.GlResourcePrepEnd, benchmarkFence);
            uint canvas = 0;
            if (SplitOutput)
            {
                // A mapped output or its editor, never the Program export surface.
                RenderSlicePasses(fb, fullWidth, fullHeight);
                BenchmarkSamples?.RecordComposition(compositionStarted);
            }
            else
            {
                canvas = RenderOutputCanvas(width, height, timeline, benchmarkFence);
                _gl.Disable(EnableCap.Blend);
                // The lamps need only a small picture, so they do not change the size of the canvas.
                RenderProgramExports(spout, camera, recorder, still, ProgramLeds, canvas, exportWidth, exportHeight);
                BenchmarkSamples?.RecordComposition(compositionStarted);
                var presentationStarted = BenchmarkSamples is null ? 0 : Stopwatch.GetTimestamp();
                timeline?.Mark(BenchmarkFramePhase.GlPresentationStart, benchmarkFence);
                _gl.BindFramebuffer(FramebufferTarget.Framebuffer, (uint)fb);
                _gl.Viewport(0, 0, (uint)fullWidth, (uint)fullHeight);
                _gl.ClearColor(0, 0, 0, 1); _gl.Clear(ClearBufferMask.ColorBufferBit);
                if(_outputConfig.Enabled)PresentMapped(canvas,fullWidth,fullHeight);
                else PresentUnwarped(canvas, (fullWidth - viewWidth) / 2, (fullHeight - viewHeight) / 2, viewWidth, viewHeight, OutputMaster);
                timeline?.Mark(BenchmarkFramePhase.GlPresentationEnd, benchmarkFence);
                BenchmarkSamples?.RecordPresentation(presentationStarted);
            }
            FailPendingCapture("This effect has no live input. Launch its clip and unmute its layer, or enter a color manually.");
            CompleteProbe(fullWidth, fullHeight);
            CaptureOutput(canvas,fb,fullWidth,fullHeight);
            RenderOneThumbnail(fb, fullWidth, fullHeight);
            if (BenchmarkSamples is not null) RunTextureVisibilityProbe();
            timeline?.Mark(BenchmarkFramePhase.GlReadbackEnd, benchmarkFence);
            _gl.BindVertexArray(0);
            TotalFrames++;
            RecordOutputProgress();
            completed = true;
        }
        catch (Exception error) { ProgramVirtualCamera?.Invalidate(); ReleaseTemporalHistories(); Report(error); _probe?.TrySetException(error); _probe = null; FailPendingCapture("Preview rendering failed: "+error.Message); FailMonitorCapture("Output rendering failed."); }
        finally
        {
            timeline?.Mark(BenchmarkFramePhase.GlMediaSubmitStart, benchmarkFence);
            MediaSharing?.EndFrame(this, flush: !ReadyVjHandoffActive);
            timeline?.Mark(BenchmarkFramePhase.GlMediaSubmitEnd, benchmarkFence);
            if (!_reducedEffectTargetsUsed) ReleaseReducedEffectTargets();
            else if (!_lumaMeshDepthUsed) ReleaseLumaMeshDepth();
            if (!_showTargetsUsed && _showWidth != 0) ReleaseShowTargets();
            RetireUnusedPersonSample();
            RetireUnusedTemporalHistories();
            RetireDepthStages(all: !completed || engine.Project.Blackout);
            RetireUnused(_maskTextures, _usedMaskTextures);
            RetireUnused(_displacementTextures, _usedDisplacementImages);
            RetireUnused(_lutTextures, _usedLutTextures);
            RetireUnusedTitles();
            ReleasePatchTargets(_patchTargetsUsed);
            ReleaseGroupTargets(_groupTargetsUsed);
            timeline?.Mark(BenchmarkFramePhase.GlCleanupEnd, benchmarkFence);
            var ended = Stopwatch.GetTimestamp();
            CpuTimings.Add(Stopwatch.GetElapsedTime(started, ended).TotalMilliseconds);
            BenchmarkSamples?.EndCallback(started, ended, completed, RenderError);
        }
        if (StillScene is not null || !ContinuousRendering) return;
        if (QueuePresentationFrame()) ResetVjOutputFrameScheduling();
        else if (!QueueVjOutputFrame() && _readyOutput?.ArmsFenceOnSubmission != true) RequestLiveFrame();
    }

    private void RecordOutputProgress()
    {
        _lastRenderedAt = Stopwatch.GetTimestamp();
        if (PaceVjOutputHandoffs && !ReadyVjDirectOutput) _callbackPressure.Record(_lastRenderedAt);
        if (++_frames <= 10 || _fpsClock.Elapsed.TotalSeconds < 1) return;
        FramesPerSecond = _frames / _fpsClock.Elapsed.TotalSeconds;
        _frames = 0;
        _fpsClock.Restart();
    }

    internal void RequestLiveFrame()
    {
        if (DeferProgramPreview()) return;
        if (ReadyVjUsesBatchScheduler)
        {
            RequestNextFrameRendering();
            return;
        }
        if (BenchmarkSamples is { RecordCompositorUpdates: true } samples &&
            ElementComposition.GetElementVisual(this)?.Compositor is { } compositor)
        {
            compositor.RequestCompositionUpdate(_beginMeasuredUpdate ??= samples.BeginCompositorUpdate);
            RequestNextFrameRendering();
            compositor.RequestCompositionUpdate(_endMeasuredUpdate ??= () => EndMeasuredUpdate());
        }
        else RequestNextFrameRendering();
    }

    private void EndMeasuredUpdate(bool requestBatch = true)
    {
        var samples = BenchmarkSamples!;
        if (samples.EndCompositorUpdate() && requestBatch && BenchmarkBatches is { } batches &&
            ElementComposition.GetElementVisual(this)?.Compositor is { } compositor)
        {
            var batch = compositor.RequestCompositionBatchCommitAsync();
            samples.ObserveHandoff(batch.Rendered);
            batches.Observe(batch);
        }
    }

    private static bool IsEffectActive(EffectDefinition effect)
    {
        if (!effect.Enabled || effect.Mix <= 0) return false;
        if (effect.Kind == EffectKind.ImageMask && effect.ImageMask is null) return false;
        if (effect.Kind == EffectKind.Displacement) return effect.DisplacementMap is not null && effect.Amount > 0;
        if (effect.Kind == EffectKind.CubeLut) return effect.Lut is not null && effect.Amount > 0;
        if (effect.Kind == EffectKind.IsfFilter) return effect.Isf is not null && effect.Amount > 0;
        if (effect.Kind == EffectKind.Halation && effect.Parameter("radius") <= 0) return false;
        if (effect.Kind == EffectKind.SlitScan) return effect.Amount > 0 && effect.Parameter("timeSpan") > 0;
        if (effect.Kind == EffectKind.HslColorMixer) return effect.Amount > 0 && HslColorMixer.HasAdjustments(effect);
        if (effect.Kind == EffectKind.ColorCurves) return effect.Amount > 0 && ColorCurves.HasAdjustments(effect);
        if (ModelDepthEffects.Supports(effect.Kind)) return effect.Amount > 0;
        if (effect.Amount > 0) return true;
        return effect.Kind is not (EffectKind.Bloom or EffectKind.Halation or EffectKind.PrismaticShards or EffectKind.LightRays
            or EffectKind.ImageParticles or EffectKind.ContourLines or EffectKind.FluidWarp or EffectKind.ImageMask
            or EffectKind.ReliefLight or EffectKind.GoldenHour or EffectKind.MatteEditorial or EffectKind.BleachBypass
            or EffectKind.VintageGlass or EffectKind.AnamorphicStreaks or EffectKind.TiltShift
            or EffectKind.PixelSorting or EffectKind.RetroPalette or EffectKind.LumaMesh
            or EffectKind.AlphaContour or EffectKind.DirectionalBlur or EffectKind.RadialBlur or EffectKind.VhsGlitch
            or EffectKind.AutoScroll or EffectKind.PolarWarp or EffectKind.CameraShake or EffectKind.Stipple or EffectKind.BlockShuffle)
            && !BeatModulation.Supports(effect.Kind);
    }

    private readonly record struct SourceDetailInput(uint Texture, SourceView View, uint LoopHead = 0, float LoopMix = 0);

    private int ApplyChain(int source, IReadOnlyList<EffectDefinition> chain, double seconds, bool enabled, TemporalInput input,
        ClipAutomation? automation = null, double? sourceSeconds = null, SourceDetailInput? sourceDetail = null)
    {
        if (!enabled && _effectCapture is null) return source;
        for (var index = 0; index < chain.Count; index++)
        {
            var original = chain[index];
            var effect = _performance.Resolve(automation is not null && sourceSeconds is { } position
                ? automation.Evaluate(original,position) : original);
            if (effect.Id == input.SourceEffect) continue; // Assisted cutout already read the aligned camera source.
            if (StillScene is not null && TemporalEffects.Supports(effect.Kind)) continue;
            if(!_suppressCapture)CaptureEffectInput(source,effect);
            if (effect.Kind == EffectKind.HandCutout) continue; // The camera source owns this stage.
            if (!enabled || !IsEffectActive(effect)) continue;
            var sourceTransform = effect.Kind == EffectKind.Transform ? sourceDetail : null;
            // After the first active stage, effects read the previous stage at composition resolution.
            sourceDetail = null;
            if (effect.Isf is { } filter)
            {
                source = ApplyIsfFilter(source, effect, filter, seconds);
                continue;
            }
            if (effect.Kind is EffectKind.Bloom or EffectKind.Halation)
            {
                source = ApplyBlurredHighlights(source,effect);
                continue;
            }
            if (effect.Kind == EffectKind.Displacement)
            {
                if (!engine.Project.Blackout) source = ApplyDisplacement(source, effect, effect.DisplacementMap!, seconds);
                continue;
            }
            if (effect.Kind == EffectKind.LightRays)
            {
                source = ApplyLightRays(source,effect);
                continue;
            }
            if (effect.Kind == EffectKind.AnamorphicStreaks)
            {
                source = ApplyAnamorphicStreaks(source, effect);
                continue;
            }
            if (effect.Kind == EffectKind.TiltShift)
            {
                source = ApplyTiltShift(source, effect);
                continue;
            }
            if (effect.Kind == EffectKind.PixelSorting)
            {
                source = ApplyPixelSorting(source, effect);
                continue;
            }
            if (effect.Kind == EffectKind.ImageParticles)
            {
                source = ApplyImageParticles(source,effect,seconds);
                continue;
            }
            if (effect.Kind == EffectKind.LumaMesh)
            {
                source = ApplyLumaMesh(source, effect);
                continue;
            }
            if (ModelDepthEffects.Supports(effect.Kind))
            {
                source = ApplyModelDepth(source, effect, input);
                continue;
            }
            if (TemporalEffects.Supports(effect.Kind))
            {
                source = ApplyTemporalEffect(source, effect, seconds, input);
                continue;
            }
            var key = sourceTransform is null ? EffectProgramKeys[effect.Kind] : "effect:source-transform";
            if (!_programs.TryGetValue(key, out var program))
                _programs[key] = program = Compile(EffectShaders.Fragment(_es, effect.Kind, sourceTransform is not null));
            var destination = source == 0 ? 1 : 0;
            BindTarget(destination); _gl!.Disable(EnableCap.Blend);
            Use(program, seconds); BindInput(sourceTransform?.Texture ?? _targets[source].Texture);
            if (sourceTransform is { } detail)
            {
                BindSourceView(program, detail.View);
                if (detail.LoopHead != 0)
                {
                    _gl.ActiveTexture(TextureUnit.Texture1);
                    _gl.BindTexture(TextureTarget.Texture2D, detail.LoopHead);
                }
                _gl.Uniform1(program.Uniform("uLoopHead"), detail.LoopHead == 0 ? 0 : 1);
                _gl.Uniform1(program.Uniform("uLoopMix"), detail.LoopMix);
            }
            if (EffectParameters.SupportsImageMask(effect.Kind))
            {
                _gl.Uniform1(program.Uniform("uHasMask"), effect.ImageMask is null ? 0 : 1);
                _gl.Uniform1(program.Uniform("uMask"), 2);
                if (effect.ImageMask is { } image) BindImageMask(image);
            }
            if (effect.Kind == EffectKind.CubeLut && effect.Lut is { } lut)
                BindCubeLut(program, lut);
            if (effect.Kind == EffectKind.RetroPalette)
                RetroPaletteShaders.BindCustomColors(_gl, program, effect.CustomPalette?.Colors ?? []);
            BindEffectParameters(program, effect);
            if (BeatModulation.Supports(effect.Kind))
                _gl.Uniform1(program.Uniform("uBeatWave"),(float)BeatModulation.Evaluate(effect,_frameBeat));
            Draw(); source = destination; LastEffectPasses++;
        }
        return source;
    }

    private void BindEffectParameters(GpuProgram program, EffectDefinition effect)
    {
        _gl!.Uniform1(program.Uniform("uAmount"), (float)effect.Amount);
        _gl.Uniform1(program.Uniform("uMix"), (float)effect.Mix);
        _gl.Uniform1(program.Uniform("uEffectBlend"), (int)effect.MixBlend);
        var descriptors = EffectParameters.For(effect.Kind);
        for (var i = 0; i < descriptors.Count; i++)
        {
            var parameter = descriptors[i];
            var value = effect.Parameters.TryGetValue(parameter.Key, out var saved) ? saved : parameter.Default;
            _gl.Uniform1(program.Uniform(parameter.UniformName), (float)value);
        }
    }

    private void Use(GpuProgram program, double seconds)
    {
        _gl!.UseProgram(program.Handle);
        if (program.Uniform("iResolution") is >= 0 and var resolution)
            _gl.Uniform3(resolution, (float)_width, (float)_height, 1f);
        if (program.Uniform("iTime") is >= 0 and var time)
            _gl.Uniform1(time, (float)seconds);
        // Stateless virtual 60 Hz timeline: previews, output and paused clips agree regardless of render FPS.
        if (program.Uniform("iFrame") is >= 0 and var frame)
            _gl.Uniform1(frame, (int)Math.Min(int.MaxValue,Math.Floor(Math.Max(0,seconds)*60)));
        if (program.StandardDefaultsSet) return;
        _gl.Uniform1(program.Uniform("iTimeDelta"), 1f/60f);
        _gl.Uniform1(program.Uniform("iFrameRate"), 60f);
        _gl.Uniform4(program.Uniform("iMouse"), 0f,0f,0f,0f);
        _gl.Uniform1(program.Uniform("uTexture"), 0);
        program.StandardDefaultsSet = true;
    }
    private void Draw() => _gl!.DrawArrays(PrimitiveType.Triangles, 0, 3);

    private void BindGeneratorInputs(ClipDefinition clip, GpuProgram program, Guid branch, double beat, double seconds, bool still = false)
    {
        if (clip.Kind != SourceKind.Generator) return;
        if (clip.Source == GeneratorCatalog.HudScanner)
            _gl!.Uniform1(program.Uniform("uHudBeat"), (float)(beat % 8));
        else if (TitleGraphic.Supports(clip)) BindTitle(clip, branch, program, seconds, beat, still);
        else if (ColorFill.Supports(clip)) BindFill(clip, program);
    }

    private void BindInput(uint texture) { _gl!.ActiveTexture(TextureUnit.Texture0); _gl.BindTexture(TextureTarget.Texture2D, texture); }
    private void BindTarget(int target, bool clear = false, float alpha = 0)
    {
        _gl!.BindFramebuffer(FramebufferTarget.Framebuffer, Target(target).Fbo);
        _gl.Viewport(0, 0, (uint)_width, (uint)_height);
        if (clear) { _gl.ClearColor(0, 0, 0, alpha); _gl.Clear(ClearBufferMask.ColorBufferBit); }
    }
    /// <summary>Attaches linear, clamped RGBA8 storage to existing handles. The caller releases them after a failure.</summary>
    private unsafe void AttachColorStorage((uint Fbo, uint Texture) target, int width, int height, string incomplete)
    {
        var gl = _gl!;
        BindInput(target.Texture);
        SetTextureOptions();
        gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.Rgba8, (uint)width, (uint)height, 0,
            PixelFormat.Rgba, PixelType.UnsignedByte, null);
        gl.BindFramebuffer(FramebufferTarget.Framebuffer, target.Fbo);
        gl.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0,
            TextureTarget.Texture2D, target.Texture, 0);
        if (gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer) != GLEnum.FramebufferComplete)
            throw new InvalidOperationException(incomplete);
    }

    private void DeleteTarget((uint Fbo, uint Texture) target)
    {
        if (target.Texture != 0) _gl!.DeleteTexture(target.Texture);
        if (target.Fbo != 0) _gl!.DeleteFramebuffer(target.Fbo);
    }

    // Removing the current entry keeps a Dictionary enumeration valid.
    private void RetireUnused<TKey>(Dictionary<TKey, uint> textures, HashSet<TKey> used) where TKey : notnull
    {
        if (textures.Count == used.Count) return;
        foreach (var (key, texture) in textures)
        {
            if (used.Contains(key)) continue;
            _gl!.DeleteTexture(texture);
            textures.Remove(key);
        }
    }

    private void EnsureTargets(int width, int height)
    {
        if (_width == width && _height == height) return;
        ReleaseTemporalHistories();
        ReleaseGroupTargets();
        ReleasePatchTargets();
        foreach (var target in _targets) AttachColorStorage(target, width, height, "GPU framebuffer is incomplete.");
        _width = width; _height = height;
    }
    private unsafe long Upload(Guid layer, VideoFrame frame, bool allowPackedRgb = false, bool countLocalMedia = false)
    {
        var gl = _gl!;
        if (!_textures.TryGetValue(layer, out var state)) _textures[layer] = state = new TextureState();
        if (state.Texture != 0 && ReferenceEquals(state.Frame, frame) && state.Version == frame.Version &&
            state.PackingPermitted == allowPackedRgb)
        {
            BindInput(state.Texture);
            return state.Version;
        }
        var uploadStarted = BenchmarkSamples is null ? 0 : Stopwatch.GetTimestamp();
        lock (frame.SyncRoot)
        {
            var locked = BenchmarkSamples is null ? 0 : Stopwatch.GetTimestamp();
            var pixels = frame.Pixels;
            var width = frame.Width;
            var packedRgb = false;
            if (frame.Format != FrameFormat.Rgba)
            {
                if (ReadsPackedTextures && Math.Max(frame.Width, frame.Height) <= _maxTextureSize)
                {
                    UploadPackedTexture(state, frame);
                    (state.Version, state.Frame, state.Width, state.Height) = (frame.Version, frame, frame.Width, frame.Height);
                    (state.Format, state.KeepsFileSize, state.PackedRgb, state.PackingPermitted) = (frame.Format, true, false, allowPackedRgb);
                    BenchmarkSamples?.RecordUpload(uploadStarted, locked, pixels.Length, locked);
                    return state.Version;
                }
                pixels = UnpackPixels(frame);
                allowPackedRgb = countLocalMedia = false;
            }
            if (allowPackedRgb && frame.TryGetOpaqueRgb24(out var packed))
            {
                packedRgb = true;
                pixels = packed;
                width = frame.Width / 4 * 3;
            }
            if (state.Texture != 0 && state.Version == frame.Version && ReferenceEquals(state.Frame, frame) && state.PackedRgb == packedRgb)
            {
                state.PackingPermitted = allowPackedRgb;
                BindInput(state.Texture);
                return state.Version;
            }
            var changesStorage = state.Width != width || state.Height != frame.Height || state.Format != FrameFormat.Rgba;
            var nativeStarted = BenchmarkSamples is null ? 0 : Stopwatch.GetTimestamp();
            if (!countLocalMedia || !TryUploadLocalVideo(state, width, frame.Height, pixels, ref changesStorage))
            {
                if (layer == _preparedPresentationTextureId) ReleaseSparePresentationTexture();
                if (state.Native is not null) ReleaseMediaTexture(state);
                if (state.Texture == 0)
                {
                    state.Texture = gl.GenTexture();
                    changesStorage = true;
                }
                BindInput(state.Texture);
                fixed (byte* pointer = pixels)
                {
                    gl.PixelStore(PixelStoreParameter.UnpackAlignment, 1);
                    if (changesStorage)
                    {
                        SetTextureOptions();
                        gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.Rgba8, (uint)width, (uint)frame.Height, 0, PixelFormat.Rgba, PixelType.UnsignedByte, pointer);
                    }
                    else
                        gl.TexSubImage2D(TextureTarget.Texture2D, 0, 0, 0, (uint)width, (uint)frame.Height, PixelFormat.Rgba, PixelType.UnsignedByte, pointer);
                }
            }
            state.Version = frame.Version; state.Frame = frame; state.Width = width; state.Height = frame.Height; state.PackedRgb = packedRgb;
            state.PackingPermitted = allowPackedRgb;
            (state.Format, state.KeepsFileSize) = (FrameFormat.Rgba, frame.Format != FrameFormat.Rgba);
            BenchmarkSamples?.RecordUpload(uploadStarted, locked, (long)width * frame.Height * 4, nativeStarted, changesStorage);
            if (countLocalMedia) MediaSharing?.RecordLocalUpload();
            return state.Version;
        }
    }

    private void SetTextureOptions()
    {
        _gl!.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
    }

    private string GeneratorProgramKey(string source) =>
        _generatorKeys.TryGetValue(source, out var key) ? key : _generatorKeys[source] = "generator:" + source;

    private GpuProgram? ProgramFor(ClipDefinition clip)
    {
        var key = clip.Kind == SourceKind.Generator ? GeneratorProgramKey(clip.Source) : "media";
        string? body = null;
        if (clip.Framing is not null) { key = "media:native"; body = ShaderLibrary.NativeMedia; }
        if (clip.Kind == SourceKind.Shader)
        {
            var entry = ShaderFileFor(clip);
            if (entry.Error is not null) { Report(new InvalidOperationException(entry.Error)); return null; }
            if (entry.Bundle && entry.Asset is null)
            {
                try { entry.Asset = ShaderAsset.Load(clip.Source); }
                catch (Exception error) { Report(error); return null; }
            }
            key = entry.Key!; body = entry.Body;
        }
        if (_programs.TryGetValue(key, out var cached)) return cached;
        if (_failed.TryGetValue(key, out var failed)) { RenderError = failed; return null; }
        try
        {
            body ??= clip.Kind == SourceKind.Generator ? ShaderLibrary.Generator(clip.Source) : ShaderLibrary.Media;
            return _programs[key] = Compile(ShaderLibrary.Fragment(_es, body));
        }
        catch (Exception error) { _failed[key] = clip.Name + ": " + error.Message; Report(new InvalidOperationException(_failed[key])); return null; }
    }
    private void PruneResources()
    {
        PruneMediaTextures();
        if (_shaderFiles.Count == 0) return;
        ReleaseInactiveChannels();
        foreach (var (id, file) in _shaderFiles)
        {
            if (IsShaderPlaced(id)) continue;
            if (file.Key is { } key) { if (_programs.Remove(key, out var old)) _gl!.DeleteProgram(old.Handle); _failed.Remove(key); }
            ReleaseChannels(file);
            _shaderFiles.Remove(id);
        }
    }

    private bool IsShaderPlaced(Guid id)
    {
        foreach (var layer in engine.Project.Layers)
            foreach (var clip in layer.Clips)
                if (clip is { Kind: SourceKind.Shader } && clip.Id == id) return true;
        return false;
    }

    private static bool IsOutgoing(MixerProject project, Guid transition)
    {
        foreach (var layer in project.Layers)
            if (layer.Transition?.Id == transition) return true;
        return false;
    }

    private void PruneMediaTextures()
    {
        var project = engine.Project;
        var visible = ActivePlaylistFeed is { } feed ? engine.Find(feed) : null;
        PresentationTextureScope? scope = visible is null ? null : new(project, visible.Id, project.Resolution, project.IsPortrait(visible));
        var recycle = _presentationTextureScope == scope && _presentationResolver is not null && !project.Blackout &&
            visible is { ActiveClip.Kind: SourceKind.Video, Transition: null, Muted: false };
        _presentationTextureScope = scope;
        if (!recycle) ReleaseSparePresentationTexture();

        ReconcilePresentationTexture(recycle);
        foreach (var (id, texture) in _textures)
        {
            if (id == _preparedPresentationTextureId) continue;
            var keep = project.Mode == SetMode.Presentation
                ? (visible?.Id == id && visible?.ActiveClip is { } clip && PlaylistSettings.Supports(clip.Kind)) || visible?.Transition?.Id == id
                : engine.Find(id)?.ActiveClip?.Kind is SourceKind.Image or SourceKind.Video or SourceKind.Gif or SourceKind.LiveCapture or SourceKind.Spout ||
                  IsOutgoing(project, id) || media?.IsLoopTexture(id) == true ||
                  !project.Blackout && media?.IsPatchTexture(id) == true;
            if (keep) continue;
            ReleaseMediaTexture(texture, recycle);
            _textures.Remove(id);
        }
    }
    /// <summary>Compiles a program on first use. Pass static functions so that cache hits allocate nothing.</summary>
    private GpuProgram CachedProgram(string key, Func<bool, string> fragment, Func<bool, string>? vertex = null)
    {
        if (!_programs.TryGetValue(key, out var program))
            _programs[key] = program = Compile(fragment(_es), vertex?.Invoke(_es));
        return program;
    }

    private GpuProgram Compile(string fragmentSource, string? vertexSource = null)
    {
        var started = BenchmarkSamples is null ? 0 : Stopwatch.GetTimestamp();
        try { return GpuProgram.Compile(_gl!, vertexSource ?? ShaderLibrary.Vertex(_es), fragmentSource); }
        finally { BenchmarkSamples?.RecordShaderCompile(started); }
    }
    private unsafe void CompleteProbe(int width, int height)
    {
        if (_probe is not { } probe) return;
        _probe = null;
        var pixels = new byte[width*height*4];
        fixed (byte* data = pixels) _gl!.ReadPixels(0, 0, (uint)width, (uint)height, PixelFormat.Rgba, PixelType.UnsignedByte, data);
        double red = 0, green = 0, blue = 0; ulong hash = 14695981039346656037;
        foreach (var value in pixels) hash = unchecked((hash ^ value)*1099511628211);
        // Center the even-sized test sample at the nearest pixel boundary.
        var centerX = Math.Clamp((int)Math.Round(width * _probePoint.X), 8, width - 8);
        var centerY = Math.Clamp((int)Math.Round(height * (1 - _probePoint.Y)), 8, height - 8);
        for (var y = centerY-8; y < centerY+8; y++)
            for (var x = centerX-8; x < centerX+8; x++)
            { var i = (y*width+x)*4; red += pixels[i]; green += pixels[i+1]; blue += pixels[i+2]; }
        probe.SetResult(new(red/256, green/256, blue/256, hash));
    }
    private void Report(Exception error)
    {
        RenderError = error.Message;
        if (_loggedErrors.Add(error.Message)) AppLog.Write("Render error: " + error);
    }
    private void OnOpenGlDeinit(GlInterface gl)
    {
        FailMonitorCapture("Output was closed.");
        FailPendingCapture("The preview was closed. Enter a color manually or reopen the preview.");
        if (_gl is null) return;
        MediaSharing?.Detach(this, contextLost: false);
        ReleaseProbeTexture();
        foreach (var program in _programs.Values) _gl.DeleteProgram(program.Handle);
        foreach (var file in _shaderFiles.Values) ReleaseChannels(file);
        foreach (var texture in _maskTextures.Values) _gl.DeleteTexture(texture);
        foreach (var texture in _displacementTextures.Values) _gl.DeleteTexture(texture);
        foreach (var texture in _lutTextures.Values) _gl.DeleteTexture(texture);
        foreach (var title in _titleTextures.Values) _gl.DeleteTexture(title.Texture);
        foreach (var program in _isfPrograms.Values)
            if (program is not null) _gl.DeleteProgram(program.Handle);
        foreach (var texture in _textures.Values) ReleaseMediaTexture(texture);
        ReleaseSparePresentationTexture();
        if (_present is not null) _gl.DeleteProgram(_present.Handle);
        ReleaseReducedEffectTargets(); ReleaseShowTargets(); ReleaseMonitorTargets(); ReleaseTemporalHistories(); ReleasePersonTexture();
        ReleasePatchTargets();
        ReleaseGroupTargets();
        ReleaseMeshes();
        RetireDepthStages(all: true);
        ReleaseProgramExportTarget();
        ReleaseReadbacks(_recordingReadbacks);
        ReleaseReadbacks(_ledReadbacks);
        foreach (var target in _targets) DeleteTarget(target);
        if (_posterFbo != 0) { _gl.DeleteFramebuffer(_posterFbo); _gl.DeleteTexture(_posterTexture); }
        _gl.DeleteVertexArray(_vao); ResetContext();
    }
    private void OnOpenGlLost()
    {
        ProgramSpoutOutput?.SetBlackout(true);
        MediaSharing?.Detach(this, contextLost: true);
        ResetContext();
    }
    private void ResetContext()
    {
        ResetPreviewPacing();
        _callbackPressure.Reset();
        CancelQueuedPresentationFrame();
        ResetVjOutputFrameScheduling();
        ResetTextureVisibilityProbe();
        ResetPresentationUploads();
        _gl?.Dispose(); _gl = null; _present = null; _width = 0; _height = 0;
        ReleaseMeshes();
        RetireDepthStages(all: true);
        ProgramVirtualCamera?.Invalidate();
        ReleaseProgramExportTarget();
        ReleaseReadbacks(_recordingReadbacks);
        ReleaseReadbacks(_ledReadbacks);
        _programs.Clear(); _textures.Clear(); _shaderFiles.Clear(); _failed.Clear(); _loggedErrors.Clear(); RenderError = null;
        ModelDepthError = null;
        _maskTextures.Clear(); _usedMaskTextures.Clear();
        _displacementTextures.Clear(); _usedDisplacementImages.Clear();
        _lutTextures.Clear(); _usedLutTextures.Clear();
        _titleTextures.Clear(); _usedTitles.Clear();
        _isfPrograms.Clear(); _usedIsf.Clear();
        _preparedPresentation = null; _presentationWarmupFailed = false;
        ForgetTemporalContext();
        _personTexture = 0; _residentPersonMatte = null; _personInput = null; _personInputVersion = 0;
        _posterFbo = 0; _posterTexture = 0; Array.Clear(_showTargets); _showWidth=0; _showHeight=0;
        Array.Clear(_reducedEffectTargets); _reducedEffectWidth = 0; _reducedEffectHeight = 0; _reducedEffectTargetsUsed = false;
        Array.Clear(_patchTargets); _patchTargetsUsed = 0;
        Array.Clear(_groupTargets); _groupDepth = _groupTargetsUsed = 0;
        _lumaMeshDepth = 0; _lumaMeshDepthUsed = false;
        FailPendingCapture("The rendering context was reset. Try capturing again.");
        FailMonitorCapture("Output context closed or reset."); _monitorFbo=_monitorTexture=0; _monitorWidth=_monitorHeight=0; _lastRenderedAt=0;
        while (_posterRequests.TryDequeue(out var request)) request.Completion.TrySetCanceled();
        while (_compileRequests.TryDequeue(out var request)) request.Completion.TrySetCanceled();
    }
    private sealed class TextureState
    {
        public uint Texture;
        public long Version = -1;
        public VideoFrame? Frame;
        public int Width, Height;
        public FrameFormat Format;
        // The texture of a Hap video still has to be fitted into the canvas.
        public bool KeepsFileSize;
        public bool PackedRgb;
        public bool PackingPermitted;
        public D3d11Texture? Native;
    }
}

