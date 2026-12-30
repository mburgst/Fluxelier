using Silk.NET.OpenGL;
using Fluxelier.Core;
using Fluxelier.Media;

namespace Fluxelier.Desktop.Rendering;

public sealed partial class MixerSurface
{
    private const int MaxTemporalInstances = 8;
    private const int TemporalWidthLimit = 480, TemporalHeightLimit = 270;
    private const double TemporalStep = 1d / 60;
    private readonly Dictionary<TemporalHistoryKey, TemporalHistory> _temporalHistories = [];
    private readonly List<TemporalHistoryKey> _unusedTemporal = new(MaxTemporalInstances);
    private readonly CompositeSources _defaultMaster = new(), _defaultA = new(), _defaultB = new();
    private CompositeSources _masterSources => _activePass?.Master ?? _defaultMaster;
    private CompositeSources _groupASources => _activePass?.A ?? _defaultA;
    private CompositeSources _groupBSources => _activePass?.B ?? _defaultB;
    private CompositeSources? _activeGroupSources;
    private MixerProject? _temporalProject;
    private long _temporalFrame;
    private bool _trackMasterTemporalSources;

    internal int ResidentTemporalTargets => _temporalHistories.Values.Sum(history =>
        history.Targets.Length + (history.CutoutMotion.Texture == 0 ? 0 : 1));

    internal (long Version, bool MaskReady, double PlateAge)? ReadCameraCutoutState(Guid layer, Guid effect)
    {
        if (!_temporalHistories.TryGetValue(new(effect, layer, EffectKind.FrameDifference), out var history) || !history.BackgroundCutout)
            return null;
        return (history.SampledVersion, history.CutoutMaskReady, history.SampleTime - history.PlateStarted);
    }

    private readonly record struct TemporalHistoryKey(Guid Effect, Guid Branch, EffectKind Kind, Guid Route = default);

    private readonly record struct TemporalInput(Guid Branch, Guid Layer, ClipDefinition? Clip, string? Source,
        ClipPlayback? Range, long Revision, VideoFrame? Frame, GpuProgram? Program, long FrameVersion = 0, bool Paused = false,
        Guid? SourceEffect = null, HandLandmarkResult? Hand = null, Guid? PersonEffect = null, PersonMatte? Person = null,
        LiveInputCorrection CameraCorrection = default, long SeekRevision = 0, bool EmptyComposite = false, ClipFraming? Framing = null)
    {
        public bool SameSource(TemporalInput other) => Layer == other.Layer && Source == other.Source &&
            (ReferenceEquals(Range, other.Range) || Range is { } range && other.Range is { } otherRange && range.HasSameDecodeRange(otherRange)) &&
            Revision == other.Revision && SeekRevision == other.SeekRevision && SourceEffect == other.SourceEffect && CameraCorrection == other.CameraCorrection &&
            Framing == other.Framing && ReferenceEquals(Clip, other.Clip) && ReferenceEquals(Program, other.Program) &&
            // A paused live capture displays a per-layer snapshot in place of the shared frame.
            (Clip?.Kind == SourceKind.LiveCapture || ReferenceEquals(Frame, other.Frame));
    }

    private sealed class CompositeSources
    {
        private List<TemporalInput> _previous = [], _current = [];
        private long _revision;

        public void Add(TemporalInput input) => _current.Add(input);
        public void BeginFrame() => _current.Clear();

        public TemporalInput Finish(Guid branch)
        {
            var changed = _previous.Count != _current.Count;
            for (var index = 0; !changed && index < _current.Count; index++)
                changed = _current[index].Branch != _previous[index].Branch || !_current[index].SameSource(_previous[index]);
            if (changed) _revision++;
            (_previous, _current) = (_current, _previous);
            _current.Clear();
            return new(branch, Guid.Empty, null, null, null, _revision, null, null, EmptyComposite: _previous.Count == 0);
        }

        public void Clear()
        {
            if (_previous.Count != 0) _revision++;
            _previous.Clear();
            _current.Clear();
        }
    }

    private sealed class TemporalHistory(TemporalInput input, EffectKind kind)
    {
        public readonly (uint Fbo, uint Texture)[] Targets = new (uint, uint)[
            kind is EffectKind.BeatMultiEcho or EffectKind.SlitScan or EffectKind.Freeze or EffectKind.BeatStutter ? 1 : 2];
        public readonly SlitScanHistory? SlitScan = kind == EffectKind.SlitScan ? new() : null;
        public TemporalInput Input = input;
        public long VisitedFrame;
        public double LastTime;
        public double SampleTime;
        public double Delta;
        public VideoFrame? SampledFrame;
        public long SampledVersion;
        public bool BackgroundCutout;
        public bool CutoutMaskReady;
        public (uint Fbo, uint Texture) CutoutMotion;
        public double PlateStarted;
        public double CutoutThreshold, CutoutSoftness;
        public int Read = -1;
        public int Write;
        public bool Seeded;
        public long EchoBucket;
        public int EchoSamples;
        public double EchoSpacing;
    }

    private void BeginTemporalFrame()
    {
        if (!ReferenceEquals(_temporalProject, engine.Project) || engine.Project.Blackout)
        {
            ReleaseTemporalHistories();
            _temporalProject = engine.Project;
            _branchSources.Clear();
            foreach (var pass in _slicePasses) pass.Clear();
            _masterSources.Clear();
            _groupASources.Clear();
            _groupBSources.Clear();
        }
        _temporalFrame++;
        _masterSources.BeginFrame();
        if (!engine.Project.Show.CrossfadeEnabled || engine.Project.Mode != SetMode.Vj)
        {
            _groupASources.Clear();
            _groupBSources.Clear();
            foreach (var pass in _slicePasses)
            {
                pass.A.Clear();
                pass.B.Clear();
                if (!SplitOutput) pass.Master.Clear();
            }
        }
        _trackMasterTemporalSources = !engine.Project.Blackout && engine.Project.MasterEffectsEnabled && HasActiveMasterHistory();
    }

    private bool HasActiveMasterHistory()
    {
        foreach (var effect in engine.Project.MasterEffects)
        {
            if (!TemporalEffects.Supports(effect.Kind) && !ModelDepthEffects.Supports(effect.Kind)) continue;
            var active = _performance.Resolve(effect);
            if (active.Amount > 0 && IsEffectActive(active)) return true;
        }
        return false;
    }

    private void RetireUnusedTemporalHistories()
    {
        // Dictionary.Remove is safe during enumeration on .NET Core 3 and later.
        foreach (var (key, branch) in _branchSources)
            if (branch.Frame != _temporalFrame) _branchSources.Remove(key);
        _unusedTemporal.Clear();
        foreach (var (key, history) in _temporalHistories)
            if (history.VisitedFrame != _temporalFrame) _unusedTemporal.Add(key);
        foreach (var key in _unusedTemporal)
            if (_temporalHistories.Remove(key, out var history)) DeleteTemporalTargets(history);
        _unusedTemporal.Clear();
    }

    private int ApplyTemporalEffect(int source, EffectDefinition effect, double seconds, TemporalInput input)
    {
        if (effect.Amount <= 0 || engine.Project.Blackout || !double.IsFinite(seconds) || input.EmptyComposite) return source;

        var difference = effect.Kind == EffectKind.FrameDifference;
        var cameraDifference = difference && input.Clip?.Kind == SourceKind.LiveCapture;
        var cutout = difference && effect.Parameter("output") >= .5;
        var filePlate = cutout && input.Clip?.Kind is SourceKind.Video or SourceKind.Gif && effect.Parameter("reference") >= .5;
        var backgroundCutout = cutout && (cameraDifference || filePlate);
        var key = new TemporalHistoryKey(effect.Id, input.Branch, effect.Kind, HistoryRoute);
        if (!_temporalHistories.TryGetValue(key, out var history))
        {
            // Rendering the outgoing branch precedes the incoming branch. Its old history can move
            // to the transition ID without being shared with the newly launched source.
            var previousKey = new TemporalHistoryKey(effect.Id, input.Layer, effect.Kind, HistoryRoute);
            if (input.Branch != input.Layer && _temporalHistories.TryGetValue(previousKey, out var outgoing) &&
                outgoing.Input.SameSource(input))
            {
                _temporalHistories.Remove(previousKey);
                _temporalHistories.Add(key, history = outgoing);
                history.Input = input;
            }
            else
            {
                if (_temporalHistories.Count >= MaxTemporalInstances)
                {
                    RenderError ??= "Temporal effect limit reached (8 per output). Additional stages pass through.";
                    return source;
                }
                _temporalHistories.Add(key, history = CreateTemporalHistory(input, effect.Kind));
            }
        }
        if (!history.Input.SameSource(input) || seconds < history.LastTime - .001 || history.BackgroundCutout != backgroundCutout)
        {
            history.Input = input;
            history.Read = -1;
            history.Write = 0;
            history.Seeded = false;
            history.EchoSamples = 0;
            history.SlitScan?.Clear();
            history.BackgroundCutout = backgroundCutout;
            history.CutoutMaskReady = false;
            if (!backgroundCutout && history.CutoutMotion.Texture != 0)
            {
                DeleteTarget(history.CutoutMotion);
                history.CutoutMotion = default;
            }
        }
        history.VisitedFrame = _temporalFrame;
        history.LastTime = seconds;
        if (effect.Kind == EffectKind.BeatMultiEcho)
            return ApplyBeatMultiEcho(source, effect, history, input.Paused);
        if (effect.Kind is EffectKind.Freeze or EffectKind.BeatStutter)
            return ApplyHeldFrame(source, effect, history);
        if (effect.Kind == EffectKind.MotionParticles)
            return ApplyMotionParticles(source, effect, history, input, seconds);
        if (history.SlitScan is { } slitScan)
            return ApplySlitScan(source, effect, history.Targets[0], slitScan, seconds, input.Paused);

        var newSourceFrame = (cameraDifference || filePlate) && (!input.Paused || input.SourceEffect == effect.Id || input.PersonEffect == effect.Id) &&
            (input.FrameVersion != history.SampledVersion ||
            !ReferenceEquals(input.Frame, history.SampledFrame));
        if (backgroundCutout)
            return ApplyBackgroundCutout(source, effect, seconds, input, history, newSourceFrame, filePlate);

        var program = CachedProgram("effect:temporal",
            static es => ShaderLibrary.Header(es) + BlendShaders.EffectMix + "\n" + TemporalFragment);

        var echo = effect.Kind == EffectKind.Echo;
        var interval = echo
            ? TemporalEffects.MinimumEchoSeconds + effect.Parameter("interval") *
                (TemporalEffects.MaximumEchoSeconds - TemporalEffects.MinimumEchoSeconds)
            : TemporalStep;
        var delta = seconds - history.SampleTime;
        // A camera can be slower than the GL surface. Redrawing its last image must not clear the motion matte.
        var advance = !history.Seeded || (cameraDifference ? newSourceFrame : delta >= interval);
        if (advance && history.Seeded)
        {
            history.Read = history.Write;
            history.Write = 1 - history.Write;
            history.Delta = delta;
        }

        var mode = effect.Kind switch
        {
            EffectKind.FrameDifference => effect.Parameter("output") < .5 ? 4 : 5,
            _ when history.Read < 0 => 0,
            EffectKind.Trails => 1,
            EffectKind.Echo => 2,
            _ => 3
        };
        var currentTexture = Target(source).Texture;
        var oldTexture = history.Read < 0 ? currentTexture : history.Targets[history.Read].Texture;
        var gl = _gl!;
        gl.Disable(EnableCap.Blend);

        Use(program, 0);
        BindInput(currentTexture);
        gl.ActiveTexture(TextureUnit.Texture1);
        gl.BindTexture(TextureTarget.Texture2D, oldTexture);
        gl.Uniform1(program.Uniform("uPrevious"), 1);
        gl.Uniform1(program.Uniform("uMode"), mode);
        if (difference)
            gl.Uniform2(program.Uniform("uDifference"), (float)effect.Parameter("threshold"),
                (float)Math.Max(1d / 255, effect.Parameter("softness") * .3));
        if (mode is 1 or 3)
        {
            var halfLife = TemporalEffects.MinimumDecaySeconds + effect.Parameter("decay") *
                (TemporalEffects.MaximumDecaySeconds - TemporalEffects.MinimumDecaySeconds);
            gl.Uniform1(program.Uniform("uKeep"), (float)Math.Pow(.5, history.Delta / halfLife));
        }
        if (mode == 3)
        {
            var integrationTime = Math.Min(.25, history.Delta);
            var rotation = (effect.Parameter("rotation") - .5) * 2 * Math.PI * integrationTime;
            var scale = 1 / Math.Pow(.5 + effect.Parameter("zoom"), integrationTime);
            gl.Uniform3(program.Uniform("uWarp"), (float)Math.Cos(rotation), (float)Math.Sin(rotation), (float)scale);
            gl.Uniform2(program.Uniform("uDrift"), (float)((effect.Parameter("shiftX") - .5) * integrationTime),
                (float)((effect.Parameter("shiftY") - .5) * integrationTime));
        }

        var destination = source == 0 ? 1 : 0;
        BindTarget(destination);
        gl.Uniform1(program.Uniform("uMix"), (float)(effect.Mix * effect.Amount));
        gl.Uniform1(program.Uniform("uEffectBlend"), (int)effect.MixBlend);
        Draw();
        LastEffectPasses++;

        if (advance)
        {
            var (width, height) = TemporalSize();
            gl.BindFramebuffer(FramebufferTarget.Framebuffer, history.Targets[history.Write].Fbo);
            gl.Viewport(0, 0, width, height);
            gl.Uniform1(program.Uniform("uMix"), 1f);
            // Store the recurrence before display blending so changing modes never colors the history.
            gl.Uniform1(program.Uniform("uEffectBlend"), 0);
            if (echo || difference) gl.Uniform1(program.Uniform("uMode"), 0);
            Draw();
            LastEffectPasses++;
            if (cameraDifference)
            {
                history.SampledFrame = input.Frame;
                history.SampledVersion = input.FrameVersion;
            }
            history.SampleTime = seconds;
            history.Seeded = true;
        }
        return destination;
    }

    private int ApplyHeldFrame(int source, EffectDefinition effect, TemporalHistory history)
    {
        var stutter = effect.Kind == EffectKind.BeatStutter;
        var position = stutter ? _frameBeat / (.25 * (1 << (int)Math.Round(effect.Parameter("rate") * 5))) : 0;
        var bucket = (long)Math.Floor(position);
        var gl = _gl!;
        gl.Disable(EnableCap.Blend);
        if (!history.Seeded || bucket != history.EchoBucket)
        {
            CaptureTemporalTile(source, history.Targets[0].Fbo, 0, 1, HeldFrameSize());
            history.Seeded = true;
            history.EchoBucket = bucket;
        }

        if (stutter && position - bucket >= effect.Parameter("hold")) return source;
        var program = CachedProgram("effect:temporal",
            static es => ShaderLibrary.Header(es) + BlendShaders.EffectMix + "\n" + TemporalFragment);
        var destination = source == 0 ? 1 : 0;
        BindTarget(destination);
        Use(program, 0);
        BindInput(Target(source).Texture);
        gl.ActiveTexture(TextureUnit.Texture1);
        gl.BindTexture(TextureTarget.Texture2D, history.Targets[0].Texture);
        gl.Uniform1(program.Uniform("uPrevious"), 1);
        gl.Uniform1(program.Uniform("uMode"), 2);
        gl.Uniform1(program.Uniform("uMix"), (float)(effect.Mix * effect.Amount));
        gl.Uniform1(program.Uniform("uEffectBlend"), (int)effect.MixBlend);
        Draw();
        LastEffectPasses++;
        return destination;
    }

    private (uint Width, uint Height) HeldFrameSize()
    {
        var scale = Math.Min(1, Math.Min(960d / _width, 540d / _height));
        return ((uint)Math.Max(1, (int)(_width * scale)), (uint)Math.Max(1, (int)(_height * scale)));
    }

    private (uint Width, uint Height) TemporalSize(int widthLimit = TemporalWidthLimit, int heightLimit = TemporalHeightLimit)
    {
        var factor = Math.Min(.5, Math.Min((double)widthLimit / _width, (double)heightLimit / _height));
        return ((uint)Math.Max(1, (int)(_width * factor)), (uint)Math.Max(1, (int)(_height * factor)));
    }

    private TemporalHistory CreateTemporalHistory(TemporalInput input, EffectKind kind)
    {
        var history = new TemporalHistory(input, kind);
        var (width, height) = kind switch
        {
            EffectKind.BeatMultiEcho => AtlasSize(BeatEchoTileSize(), 2),
            EffectKind.SlitScan => AtlasSize(SlitScanTileSize(), SlitScanGridSize),
            EffectKind.Freeze or EffectKind.BeatStutter => HeldFrameSize(),
            EffectKind.MotionParticles => TemporalSize(240, 135),
            _ => TemporalSize()
        };
        try
        {
            for (var index = 0; index < history.Targets.Length; index++)
                history.Targets[index] = CreateTemporalTarget(width, height);
            return history;
        }
        catch
        {
            DeleteTemporalTargets(history);
            throw;
        }
    }

    private static (uint Width, uint Height) AtlasSize((uint Width, uint Height) tile, uint size) =>
        (tile.Width * size, tile.Height * size);

    private (uint Fbo, uint Texture) CreateTemporalTarget(uint width, uint height)
    {
        (uint Fbo, uint Texture) target = (_gl!.GenFramebuffer(), _gl.GenTexture());
        try
        {
            AttachColorStorage(target, (int)width, (int)height, "Temporal effect framebuffer is incomplete.");
            return target;
        }
        catch
        {
            DeleteTarget(target);
            throw;
        }
    }

    private void DeleteTemporalTargets(TemporalHistory history)
    {
        foreach (var target in history.Targets) DeleteTarget(target);
        DeleteTarget(history.CutoutMotion);
    }

    private void ReleaseTemporalHistories()
    {
        foreach (var history in _temporalHistories.Values) DeleteTemporalTargets(history);
        _temporalHistories.Clear();
        _unusedTemporal.Clear();
    }

    private void ForgetTemporalContext()
    {
        _temporalHistories.Clear();
        _unusedTemporal.Clear();
        _masterSources.Clear();
        _groupASources.Clear();
        _groupBSources.Clear();
        foreach (var pass in _slicePasses) pass.Clear();
        _activeGroupSources = null;
        _branchSources.Clear();
        Array.Clear(_activeBranches);
        _temporalProject = null;
        _trackMasterTemporalSources = false;
    }

    private const string TemporalFragment = """
        in vec2 vUv;
        out vec4 outputColor;
        uniform sampler2D uTexture;
        uniform sampler2D uPrevious;
        uniform vec3 iResolution;
        uniform vec3 uWarp;
        uniform vec2 uDrift;
        uniform vec2 uDifference;
        uniform int uMode;
        uniform float uKeep;
        uniform float uMix;

        void main() {
            vec4 current = texture(uTexture, vUv);
            if (uMode == 0) {
                outputColor = current;
                return;
            }
            if (uMode == 4 || uMode == 5) {
                // Compare at the retained texture's sample centers so static detail stays still
                // even when the source and its history have different resolutions.
                vec2 size = vec2(textureSize(uPrevious, 0));
                vec2 center = (floor(vUv * size) + .5) / size;
                vec4 delta = abs(texture(uTexture, center) - texture(uPrevious, center));
                float change = max(max(delta.r, delta.g), max(delta.b, delta.a));
                float mask = smoothstep(uDifference.x, uDifference.x + uDifference.y,
                    max(0.0, change - 1.0 / 255.0));
                vec4 wet = uMode == 5 ? current * mask : vec4(vec3(mask * current.a), current.a);
                outputColor = fluxMix(current, wet, uMix);
                return;
            }
            vec2 uv = vUv;
            if (uMode == 3) {
                vec2 aspect = vec2(iResolution.x / iResolution.y, 1.0);
                mat2 inverseRotation = mat2(uWarp.x, -uWarp.y, uWarp.y, uWarp.x);
                uv = vec2(.5) + inverseRotation * ((uv - vec2(.5) - uDrift) * aspect) * uWarp.z / aspect;
            }
            vec4 old = vec4(0.0);
            if (all(greaterThanEqual(uv, vec2(0.0))) && all(lessThanEqual(uv, vec2(1.0))))
                old = texture(uPrevious, uv);
            vec4 wet;
            if (uMode == 2)
                wet = old;
            else {
                // Both inputs stay premultiplied throughout the recurrence.
                old *= uKeep;
                wet = uMode == 1 ? max(current, old) : old + current * (1.0 - old.a);
            }
            outputColor = fluxMix(current, wet, uMix);
        }
        """;
}
