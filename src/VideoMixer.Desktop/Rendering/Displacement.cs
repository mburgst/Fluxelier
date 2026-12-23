using Silk.NET.OpenGL;
using VideoMixer.Core;

namespace VideoMixer.Desktop.Rendering;

public sealed partial class MixerSurface
{
    private readonly Dictionary<DisplacementImage, uint> _displacementTextures = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<DisplacementImage> _usedDisplacementImages = new(ReferenceEqualityComparer.Instance);
    internal int ResidentDisplacementTextures => _displacementTextures.Count;

    private int ApplyDisplacement(int source, EffectDefinition effect, DisplacementMap map, double seconds)
    {
        var key = "displacement:" + (map.Generator ?? "image");
        if (!_programs.TryGetValue(key, out var program))
            _programs[key] = program = Compile(DisplacementFragment(_es, map.Generator));

        var destination = source == 0 ? 1 : 0;
        BindTarget(destination);
        _gl!.Disable(EnableCap.Blend);
        Use(program, seconds);
        BindInput(Target(source).Texture);
        BindEffectParameters(program, effect);
        if (map.Image is { } image) BindDisplacementImage(program, image);
        if (map.Generator == GeneratorCatalog.HudScanner)
            _gl.Uniform1(program.Uniform("uHudBeat"), (float)(_frameBeat % 8));
        Draw();
        LastEffectPasses++;
        return destination;
    }

    private unsafe void BindDisplacementImage(GpuProgram program, DisplacementImage image)
    {
        var gl = _gl!;
        gl.ActiveTexture(TextureUnit.Texture2);
        try
        {
            if (!_displacementTextures.TryGetValue(image, out var texture))
            {
                var pixels = image.ReadPixels();
                texture = gl.GenTexture();
                _displacementTextures.Add(image, texture);
                gl.BindTexture(TextureTarget.Texture2D, texture);
                SetTextureOptions();
                gl.PixelStore(PixelStoreParameter.UnpackAlignment, 1);
                fixed (byte* data = pixels)
                    gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.RG8, (uint)image.Width, (uint)image.Height,
                        0, PixelFormat.RG, PixelType.UnsignedByte, data);
                gl.PixelStore(PixelStoreParameter.UnpackAlignment, 4);
            }
            else gl.BindTexture(TextureTarget.Texture2D, texture);
            _usedDisplacementImages.Add(image);
            gl.Uniform1(program.Uniform("uMap"), 2);
        }
        finally { gl.ActiveTexture(TextureUnit.Texture0); }
    }

    private void RetireUnusedDisplacementImages()
    {
        if (_displacementTextures.Count == _usedDisplacementImages.Count) return;
        foreach (var image in _displacementTextures.Keys.Where(image => !_usedDisplacementImages.Contains(image)).ToArray())
        {
            _gl!.DeleteTexture(_displacementTextures[image]);
            _displacementTextures.Remove(image);
        }
    }

    private static string DisplacementFragment(bool es, string? generator) => ShaderLibrary.Header(es) + """
        in vec2 vUv;
        out vec4 outputColor;
        uniform sampler2D uTexture;
        uniform vec3 iResolution;
        uniform float iTime;
        uniform float uAmount, uMix;
        """ + "\n" + (generator is null ? """
        uniform sampler2D uMap;
        vec2 displacementAt(vec2 uv) {
            vec2 encoded = texture(uMap, vec2(uv.x, 1.0 - uv.y)).rg;
            return clamp((encoded * 255.0 - 128.0) / 127.0, -1.0, 1.0);
        }
        """ : ShaderLibrary.Generator(generator) + "\n" + """
        vec2 displacementAt(vec2 uv) {
            vec4 field = vec4(0.0);
            mainImage(field, uv * iResolution.xy);
            return (2.0 * clamp(field.rg, 0.0, 1.0) - 1.0) * clamp(field.a, 0.0, 1.0);
        }
        """) + "\n" + """
        void main() {
            float radius = 0.2 * uAmount * min(iResolution.x, iResolution.y);
            vec2 offset = displacementAt(vUv) * radius / iResolution.xy;
            vec4 original = texture(uTexture, vUv);
            vec4 warped = texture(uTexture, clamp(vUv + offset, 0.0, 1.0));
            outputColor = mix(original, warped, uMix);
        }
        """;
}
