using Silk.NET.OpenGL;
using VideoMixer.Core;
using VideoMixer.Media;

namespace VideoMixer.Desktop.Rendering;

public sealed partial class MixerSurface
{
    private int ApplyCameraColorCorrection(int source, LiveInputCorrection correction)
    {
        const string key = "source:camera-color";
        if (!_programs.TryGetValue(key, out var program))
            _programs[key] = program = Compile(ShaderLibrary.Header(_es) + CameraColorFragment);
        var transform = CameraColorTransform.From(correction);
        var destination = source == 0 ? 1 : 0;
        BindTarget(destination);
        _gl!.Disable(EnableCap.Blend);
        Use(program, 0);
        BindInput(Target(source).Texture);
        _gl.Uniform3(program.Uniform("uGain"), transform.Gain.X, transform.Gain.Y, transform.Gain.Z);
        _gl.Uniform2(program.Uniform("uBlack"), transform.BlackScale, transform.BlackOffset);
        Draw();
        LastEffectPasses++;
        return destination;
    }

    // Same channel response as the source preview lookup. The stage sees premultiplied RGBA.
    private const string CameraColorFragment = """
        in vec2 vUv;
        out vec4 outputColor;
        uniform sampler2D uTexture;
        uniform vec3 uGain;
        uniform vec2 uBlack;
        void main() {
            vec4 source = texture(uTexture, vUv);
            vec3 encoded = source.a > 0.0 ? source.rgb / source.a : vec3(0.0);
            vec3 linear = mix(encoded / 12.92, pow((encoded + .055) / 1.055, vec3(2.4)), step(vec3(.04045), encoded));
            linear *= uGain;
            encoded = mix(linear * 12.92, 1.055 * pow(linear, vec3(1.0 / 2.4)) - .055, step(vec3(.0031308), linear));
            outputColor = vec4(clamp(encoded * uBlack.x + uBlack.y, 0.0, 1.0) * source.a, source.a);
        }
        """;
}
