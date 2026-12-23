using Silk.NET.OpenGL;
using VideoMixer.Core;

namespace VideoMixer.Desktop.Rendering;

public sealed partial class MixerSurface
{
    private int ApplyBeatMultiEcho(int source, EffectDefinition effect, TemporalHistory history, bool paused)
    {
        var spacing = .125 * (1 << (int)Math.Round(effect.Parameter("beatSpacing") * 4));
        if (history.EchoSpacing != spacing)
        {
            history.EchoSpacing = spacing;
            history.EchoSamples = 0;
        }

        var gl = _gl!;
        gl.Disable(EnableCap.Blend);
        if (!paused)
        {
            var bucket = (long)Math.Floor(_frameBeat / spacing + 1e-8);
            var gap = bucket - history.EchoBucket;
            // A missed subdivision or a backwards beat reset invalidates the run.
            if (gap is < 0 or > 1) history.EchoSamples = 0;
            if (gap != 0 || history.EchoSamples == 0)
            {
                CaptureTemporalTile(source, history.Targets[0].Fbo, (int)(bucket & 3), 2, BeatEchoTileSize());
                history.EchoBucket = bucket;
                history.EchoSamples = Math.Min(4, history.EchoSamples + 1);
            }
        }

        if (!_programs.TryGetValue("effect:beat-multi-echo", out var program))
            _programs["effect:beat-multi-echo"] = program = Compile(ShaderLibrary.Header(_es) + BeatMultiEchoFragment);
        var destination = source == 0 ? 1 : 0;
        BindTarget(destination);
        Use(program, 0);
        BindInput(Target(source).Texture);
        gl.ActiveTexture(TextureUnit.Texture1);
        gl.BindTexture(TextureTarget.Texture2D, history.Targets[0].Texture);
        gl.Uniform1(program.Uniform("uEchoAtlas"), 1);
        gl.Uniform1(program.Uniform("uNewest"), (int)(history.EchoBucket & 3));
        gl.Uniform1(program.Uniform("uCopyCount"), Math.Max(0, history.EchoSamples - 1));
        gl.Uniform1(program.Uniform("uStepOffset"), (float)((effect.Parameter("stepOffset") - .5) * .3));
        gl.Uniform1(program.Uniform("uFalloff"), (float)(.2 + effect.Parameter("falloff") * .7));
        gl.Uniform1(program.Uniform("uMix"), (float)(effect.Mix * effect.Amount));
        Draw();
        LastEffectPasses++;
        return destination;
    }

    private void CaptureTemporalTile(int source, uint atlas, int slot, int columns, (uint Width, uint Height) tile)
    {
        if (!_programs.TryGetValue("sampling:copy", out var copy))
            _programs["sampling:copy"] = copy = Compile(EffectShaders.Copy(_es));
        var (width, height) = tile;
        var gl = _gl!;
        gl.BindFramebuffer(FramebufferTarget.Framebuffer, atlas);
        gl.Viewport((slot % columns) * (int)width, (slot / columns) * (int)height, width, height);
        Use(copy, 0);
        BindInput(Target(source).Texture);
        gl.Uniform1(copy.Uniform("uOpacity"), 1f);
        Draw();
        LastEffectPasses++;
    }

    private (uint Width, uint Height) BeatEchoTileSize()
    {
        var (width, height) = TemporalSize();
        return (Math.Max(1u, width / 2), Math.Max(1u, height / 2));
    }

    private const string BeatMultiEchoFragment = """
        in vec2 vUv;
        out vec4 outputColor;
        uniform sampler2D uTexture;
        uniform sampler2D uEchoAtlas;
        uniform int uNewest;
        uniform int uCopyCount;
        uniform float uStepOffset;
        uniform float uFalloff;
        uniform float uMix;

        vec4 earlier(int slot, vec2 uv) {
            if (any(lessThan(uv, vec2(0.0))) || any(greaterThan(uv, vec2(1.0)))) return vec4(0.0);
            vec2 tile = vec2(slot & 1, slot >> 1);
            // Keep linear filtering within this frame's half-texel inset.
            vec2 inset = 1.0 / vec2(textureSize(uEchoAtlas, 0));
            return texture(uEchoAtlas, (tile + clamp(uv, inset, 1.0 - inset)) * .5);
        }

        void main() {
            vec4 source = texture(uTexture, vUv);
            vec4 echoes = vec4(0.0);
            for (int age = 3; age >= 1; age--) {
                if (age > uCopyCount) continue;
                vec2 uv = vUv - vec2(uStepOffset * float(age), 0.0);
                vec4 past = earlier((uNewest + 4 - age) & 3, uv) * pow(uFalloff, float(age));
                echoes = past + echoes * (1.0 - past.a);
            }
            outputColor = mix(source, echoes + source * (1.0 - echoes.a), uMix);
        }
        """;
}
