using Silk.NET.OpenGL;
using VideoMixer.Core;

namespace VideoMixer.Desktop.Rendering;

public sealed partial class MixerSurface
{
    private const int PixelSortMaxCells = 64;

    private (int Width, int Height) PixelSortSize()
    {
        var scale = Math.Min(.5, Math.Min(320d / _width, 180d / _height));
        return (Math.Max(1, (int)(_width * scale)), Math.Max(1, (int)(_height * scale)));
    }

    private int ApplyPixelSorting(int source, EffectDefinition effect)
    {
        var (width, height) = PixelSortSize();
        var vertical = effect.Parameter("direction") >= .5;
        var length = (.01 + .19 * effect.Parameter("maxLength")) * (vertical ? height : width);
        var cells = Math.Clamp((int)Math.Floor(length + 1e-8), 1, PixelSortMaxCells);
        if (cells <= 1) return source;

        EnsureReducedEffectTargets();
        if (!_programs.TryGetValue("pixel-sorting:keys", out var keys))
            _programs["pixel-sorting:keys"] = keys = Compile(ShaderLibrary.Header(_es) + PixelSortKeys);
        if (!_programs.TryGetValue("pixel-sorting:rank", out var rank))
            _programs["pixel-sorting:rank"] = rank = Compile(ShaderLibrary.Header(_es) + PixelSortRank,
                ShaderLibrary.Header(_es) + PixelSortVertex);
        if (!_programs.TryGetValue("pixel-sorting:composite", out var composite))
            _programs["pixel-sorting:composite"] = composite = Compile(ShaderLibrary.Header(_es) + PixelSortComposite);

        var gl = _gl!;
        gl.Disable(EnableCap.Blend);
        BindReducedEffectTarget(0, width, height);
        Use(keys, 0);
        BindInput(_targets[source].Texture);
        gl.Uniform1(keys.Uniform("uThreshold"), (float)effect.Parameter("threshold"));
        Draw();

        BindReducedEffectTarget(1, width, height);
        Use(rank, 0);
        BindInput(_reducedEffectTargets[0].Texture);
        gl.Uniform2(rank.Uniform("uGrid"), width, height);
        gl.Uniform1(rank.Uniform("uVertical"), vertical ? 1 : 0);
        gl.Uniform1(rank.Uniform("uMaxLength"), cells);
        if (!_es) gl.Enable(EnableCap.ProgramPointSize);
        gl.DrawArrays(PrimitiveType.Points, 0, (uint)(width * height));
        if (!_es) gl.Disable(EnableCap.ProgramPointSize);
        LastEffectPasses += 2;
        return CompositeReducedEffect(source, effect, composite, 1);
    }

    private const string PixelSortKeys = """
        in vec2 vUv;
        out vec4 outputColor;
        uniform sampler2D uTexture;
        uniform float uThreshold;
        void main() {
            vec4 source = texture(uTexture, vUv);
            float luma = source.a > 0.00001 ? dot(source.rgb / source.a, vec3(.2126, .7152, .0722)) : 0.0;
            float eligible = source.a > 0.00001 && luma >= uThreshold ? 1.0 : 0.0;
            outputColor = vec4(luma, eligible, 0.0, 1.0);
        }
        """;

    private static readonly string PixelSortVertex = $$"""
        uniform sampler2D uTexture;
        uniform ivec2 uGrid;
        uniform int uVertical;
        uniform int uMaxLength;
        flat out float vDisplacement;
        void main() {
            ivec2 cell = ivec2(gl_VertexID % uGrid.x, gl_VertexID / uGrid.x);
            bool vertical = uVertical != 0;
            ivec2 stepAlong = vertical ? ivec2(0, -1) : ivec2(1, 0);
            int position = vertical ? uGrid.y - 1 - cell.y : cell.x;
            int extent = vertical ? uGrid.y : uGrid.x;
            int begin = (position / uMaxLength) * uMaxLength;
            int end = min(begin + uMaxLength, extent);
            int rank = position;
            vec2 key = texelFetch(uTexture, cell, 0).rg;
            if (key.g > .5) {
                // Shift left past larger keys and right past smaller keys. Equal keys keep their
                // original order, so every cell in a run has a unique destination.
                for (int i = 1; i <= position - begin; i++) {
                    vec2 other = texelFetch(uTexture, cell - i * stepAlong, 0).rg;
                    if (other.g < .5) break;
                    if (other.r > key.r) rank--;
                }
                for (int i = 1; i < end - position; i++) {
                    vec2 other = texelFetch(uTexture, cell + i * stepAlong, 0).rg;
                    if (other.g < .5) break;
                    if (other.r < key.r) rank++;
                }
            }
            ivec2 destination = cell + (rank - position) * stepAlong;
            vDisplacement = float(position - rank + {{PixelSortMaxCells}}) / 255.0;
            gl_Position = vec4((vec2(destination) + .5) * 2.0 / vec2(uGrid) - 1.0, 0.0, 1.0);
            gl_PointSize = 1.0;
        }
        """;

    private const string PixelSortRank = """
        flat in float vDisplacement;
        out vec4 outputColor;
        void main() {
            outputColor = vec4(vDisplacement, 0.0, 0.0, 1.0);
        }
        """;

    private static readonly string PixelSortComposite = $$"""
        in vec2 vUv;
        out vec4 outputColor;
        uniform sampler2D uTexture;
        uniform sampler2D uFiltered;
        uniform ivec2 uGrid;
        uniform int uVertical;
        uniform float uAmount;
        uniform float uMix;
        void main() {
            ivec2 cell = min(ivec2(vUv * vec2(uGrid)), uGrid - 1);
            float shift = round(texelFetch(uFiltered, cell, 0).r * 255.0) - float({{PixelSortMaxCells}});
            vec2 offset = uVertical != 0 ? vec2(0.0, -shift / float(uGrid.y)) : vec2(shift / float(uGrid.x), 0.0);
            outputColor = mix(texture(uTexture, vUv), texture(uTexture, vUv + offset), uAmount * uMix);
        }
        """;
}
