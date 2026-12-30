using Silk.NET.OpenGL;
using Fluxelier.Core;
using Fluxelier.Media;

namespace Fluxelier.Desktop.Rendering;

public sealed partial class MixerSurface
{
    private const int MaxDepthStages = 8;
    private static readonly Dictionary<EffectKind, string> ModelDepthProgramKeys = Enum.GetValues<EffectKind>()
        .Where(ModelDepthEffects.Supports).ToDictionary(kind => kind, kind => "model-depth:" + kind);
    private readonly Dictionary<(Guid Effect, Guid Branch, Guid Route), DepthStage> _depthStages = [];
    private (uint Fbo, uint Texture) _depthSampleTarget;
    private (int Width, int Height) _depthSampleSize;
    private uint _depthTexture;
    private ModelDepthMap? _residentDepth;

    internal bool AppliedModelDepth { get; private set; }
    internal string? ModelDepthError { get; private set; }

    private int ApplyModelDepth(int source, EffectDefinition effect, TemporalInput input)
    {
        if (media is null || StillScene is not null || engine.Project.Blackout || ModelDepthError is not null || input.EmptyComposite)
            return source;
        try { return RenderModelDepth(media.Depth, source, effect, input); }
        catch (InvalidOperationException error)
        {
            ModelDepthError = "Model depth unavailable · " + error.Message;
            AppLog.Write(ModelDepthError);
            RetireDepthStages(all: true);
            BindTarget(source);
            return source;
        }
    }

    private int RenderModelDepth(ModelDepthWorker worker, int source, EffectDefinition effect, TemporalInput input)
    {
        var (width, height) = ModelDepthDetector.InputSize(_width, _height);
        var key = (effect.Id, input.Branch, HistoryRoute);
        var stage = _depthStages.GetValueOrDefault(key);
        if (stage is not null && (!ReferenceEquals(stage.Project, engine.Project) || !stage.Input.SameSource(input) ||
            stage.Size != (width, height) || stage.Canvas != (_width, _height)))
        {
            stage.Sample.Retire();
            _depthStages.Remove(key);
            stage = null;
        }
        if (stage is null)
        {
            if (_depthStages.Count >= MaxDepthStages) return source;
            _depthStages.Add(key, stage = new(engine.Project, input, (width, height), (_width, _height)));
        }
        stage.Visited = TotalFrames;
        worker.Sample(stage.Sample, width, height, rgba => CaptureDepthInput(source, width, height, rgba));
        if (stage.Sample.Latest is not { } depth) return source;

        var programKey = ModelDepthProgramKeys[effect.Kind];
        if (!_programs.TryGetValue(programKey, out var program))
            _programs[programKey] = program = Compile(ModelDepthShader(effect.Kind));
        var destination = source == 0 ? 1 : 0;
        BindTarget(destination);
        _gl!.Disable(EnableCap.Blend);
        Use(program, 0);
        BindInput(Target(source).Texture);
        BindDepthMap(program, depth);
        BindEffectParameters(program, effect);
        Draw();
        LastEffectPasses++;
        AppliedModelDepth = true;
        return destination;
    }

    private unsafe void CaptureDepthInput(int source, int width, int height, byte[] rgba)
    {
        var gl = _gl!;
        if (_depthSampleSize != (width, height) || _depthSampleTarget.Fbo == 0)
        {
            DeleteTarget(_depthSampleTarget);
            _depthSampleTarget = default;
            _depthSampleTarget = CreateTemporalTarget((uint)width, (uint)height);
            _depthSampleSize = (width, height);
        }
        gl.BindFramebuffer(FramebufferTarget.ReadFramebuffer, Target(source).Fbo);
        gl.BindFramebuffer(FramebufferTarget.DrawFramebuffer, _depthSampleTarget.Fbo);
        gl.BlitFramebuffer(0, 0, _width, _height, 0, 0, width, height, ClearBufferMask.ColorBufferBit, BlitFramebufferFilter.Linear);
        gl.BindFramebuffer(FramebufferTarget.ReadFramebuffer, _depthSampleTarget.Fbo);
        fixed (byte* pixels = rgba) gl.ReadPixels(0, 0, (uint)width, (uint)height, PixelFormat.Rgba, PixelType.UnsignedByte, pixels);
        BindTarget(source);
    }

    private unsafe void BindDepthMap(GpuProgram program, ModelDepthMap map)
    {
        var gl = _gl!;
        gl.ActiveTexture(TextureUnit.Texture2);
        if (_depthTexture == 0)
        {
            _depthTexture = gl.GenTexture();
            gl.BindTexture(TextureTarget.Texture2D, _depthTexture);
            SetTextureOptions();
        }
        else gl.BindTexture(TextureTarget.Texture2D, _depthTexture);
        if (!ReferenceEquals(_residentDepth, map))
        {
            gl.PixelStore(PixelStoreParameter.UnpackAlignment, 1);
            fixed (byte* pixels = map.Nearness)
                gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.R8, (uint)map.Width, (uint)map.Height, 0,
                    PixelFormat.Red, PixelType.UnsignedByte, pixels);
            gl.PixelStore(PixelStoreParameter.UnpackAlignment, 4);
            _residentDepth = map;
        }
        gl.Uniform1(program.Uniform("uDepth"), 2);
    }

    private void RetireDepthStages(bool all = false)
    {
        foreach (var (key, stage) in _depthStages)
        {
            // TotalFrames increments on a successful callback, before the final cleanup.
            if (!all && stage.Visited >= TotalFrames - 1) continue;
            stage.Sample.Retire();
            _depthStages.Remove(key);
        }
        if (_depthStages.Count != 0) return;
        if (_gl is { } gl)
        {
            DeleteTarget(_depthSampleTarget);
            if (_depthTexture != 0) gl.DeleteTexture(_depthTexture);
        }
        _depthSampleTarget = default;
        _depthSampleSize = default;
        _depthTexture = 0;
        _residentDepth = null;
    }

    private string ModelDepthShader(EffectKind kind) => ShaderLibrary.Header(_es) + BlendShaders.EffectMix + """
        in vec2 vUv;
        out vec4 outputColor;
        uniform sampler2D uTexture;
        uniform sampler2D uDepth;
        uniform float uAmount, uMix;
        float distanceAt(vec2 uv) { return 1.0 - texture(uDepth, vec2(uv.x, 1.0 - uv.y)).r; }
        """ + (kind switch
    {
        EffectKind.DepthFog => """
            uniform float uStart, uSoftness, uRed, uGreen, uBlue;
            void main() {
                vec4 base = texture(uTexture, vUv);
                float density = smoothstep(uStart, uStart + mix(0.02, 0.72, uSoftness), distanceAt(vUv));
                vec4 fog = vec4(vec3(uRed, uGreen, uBlue) * base.a, base.a);
                outputColor = fluxMix(base, fog, density * uAmount * uMix);
            }
            """,
        EffectKind.DepthFocus => """
            uniform float uFocus, uWidth;
            void main() {
                vec4 base = texture(uTexture, vUv);
                float distance = distanceAt(vUv);
                float defocus = smoothstep(uWidth * 0.4, uWidth * 0.4 + 0.38, abs(distance - uFocus));
                vec2 size = vec2(textureSize(uTexture, 0));
                vec2 radius = (min(size.x, size.y) * 0.032 * defocus * uAmount) / size;
                vec4 total = base;
                float weight = 1.0;
                for (int i = 0; i < 12; i++) {
                    float angle = float(i) * 2.39996323;
                    vec2 offset = vec2(cos(angle), sin(angle)) * sqrt((float(i) + 1.0) / 12.0);
                    vec2 uv = clamp(vUv + radius * offset, vec2(0.0), vec2(1.0));
                    float samePlane = 1.0 - smoothstep(0.035, 0.19, abs(distanceAt(uv) - distance));
                    total += texture(uTexture, uv) * samePlane;
                    weight += samePlane;
                }
                outputColor = fluxMix(base, total / weight, uMix * defocus);
            }
            """,
        EffectKind.DepthMask => """
            uniform float u_cutoff, u_softness, u_keep;
            void main() {
                vec4 base = texture(uTexture, vUv);
                float distance = distanceAt(vUv);
                float halfWidth = 0.5 * u_softness;
                float nearEdge = u_cutoff - halfWidth;
                float farEdge = u_cutoff + halfWidth;
                float farSide = nearEdge < farEdge
                    ? smoothstep(nearEdge, farEdge, distance)
                    : step(u_cutoff, distance);
                float coverage = mix(1.0 - farSide, farSide, u_keep);
                // Scale RGB and alpha together to retain premultiplied color at the cutout edge.
                outputColor = fluxMix(base, base * coverage, uAmount * uMix);
            }
            """,
        _ => """
            void main() {
                vec4 base = texture(uTexture, vUv);
                vec4 depth = vec4(vec3((1.0 - distanceAt(vUv)) * base.a), base.a);
                outputColor = fluxMix(base, depth, uAmount * uMix);
            }
            """
    });

    private sealed record DepthStage(MixerProject Project, TemporalInput Input, (int, int) Size, (int, int) Canvas)
    {
        internal ModelDepthSample Sample { get; } = new();
        internal long Visited { get; set; }
    }
}
