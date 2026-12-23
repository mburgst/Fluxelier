using System.Collections.Immutable;
using Silk.NET.OpenGL;
using VideoMixer.Core;

namespace VideoMixer.Desktop.Rendering;

internal static class RetroPaletteShaders
{
    public static unsafe void BindCustomColors(GL gl, GpuProgram program, ImmutableArray<uint> colors)
    {
        gl.Uniform1(program.Uniform("uCustomCount"), colors.Length);
        if (colors.IsEmpty) return;
        fixed (uint* data = colors.AsSpan())
            gl.Uniform1(program.Uniform("uCustomColors[0]"), (uint)colors.Length, data);
    }

    public static readonly string Helpers = $$"""
        uniform int uCustomCount;
        uniform uint uCustomColors[{{RetroPaletteData.MaxColors}}];

        const vec3 colorWeights = vec3(.30, .59, .11);
        const vec3 lumaWeights = vec3(.2126, .7152, .0722);
        const uint ega[16] = uint[16](
            0x000000u, 0x0000AAu, 0x00AA00u, 0x00AAAAu, 0xAA0000u, 0xAA00AAu, 0xAA5500u, 0xAAAAAAu,
            0x555555u, 0x5555FFu, 0x55FF55u, 0x55FFFFu, 0xFF5555u, 0xFF55FFu, 0xFFFF55u, 0xFFFFFFu);
        const uint c64[16] = uint[16](
            0x000000u, 0xFFFFFFu, 0x68372Bu, 0x70A4B2u, 0x6F3D86u, 0x588D43u, 0x352879u, 0xB8C76Fu,
            0x6F4F25u, 0x433900u, 0x9A6759u, 0x444444u, 0x6C6C6Cu, 0x9AD284u, 0x6C5EB5u, 0x959595u);
        const int cga[4] = int[4](0, 11, 13, 15);
        const uint dmg[4] = uint[4](0x142718u, 0x42633Au, 0x829852u, 0xC5CE83u);

        vec3 unpackRgb(uint code) {
            return vec3(uvec3(code >> 16u, code >> 8u, code) & uvec3(255u)) / 255.0;
        }

        vec3 paletteColor(int palette, int index) {
            if (palette == 0) return unpackRgb(ega[index]);
            if (palette == 1) return unpackRgb(c64[index]);
            if (palette == 2) {
                int bits = index < 8 ? index : index - 7;
                float level = index < 8 ? 205.0 / 255.0 : 1.0;
                return level * vec3(ivec3(bits >> 1, bits >> 2, bits) & ivec3(1));
            }
            if (palette == 3) return unpackRgb(ega[cga[index]]);
            return unpackRgb(dmg[index]);
        }

        void limitedPalette(vec3 rgb, int palette, out vec3 nearest, out vec3 alternate) {
            bool custom = uCustomCount > 0;
            bool monochrome = !custom && palette == 5;
            vec3 inputColor = monochrome ? vec3(dot(rgb, lumaWeights)) : rgb;
            int count = custom ? uCustomCount : (palette == 2 ? 15 : (palette == 3 || monochrome ? 4 : 16));
            float firstDistance = 2.0;
            float secondDistance = 2.0;
            nearest = alternate = vec3(0.0);
            for (int i = 0; i < count; i++) {
                vec3 candidate = custom ? unpackRgb(uCustomColors[i]) : paletteColor(palette, i);
                vec3 key = monochrome ? vec3(dot(candidate, lumaWeights)) : candidate;
                vec3 error = inputColor - key;
                float distance = dot(colorWeights, error * error);
                if (distance < firstDistance) {
                    secondDistance = firstDistance;
                    alternate = nearest;
                    firstDistance = distance;
                    nearest = candidate;
                } else if (distance < secondDistance) {
                    secondDistance = distance;
                    alternate = candidate;
                }
            }
            if (count == 1) alternate = nearest;
        }

        void gridPalette(vec3 rgb, float steps, out vec3 nearest, out vec3 alternate) {
            vec3 scaled = rgb * steps;
            vec3 cell = floor(scaled + .5);
            vec3 error = scaled - cell;
            vec3 weight = colorWeights * error * error;
            int channel = weight.x > weight.y ? 0 : 1;
            if (weight.z > weight[channel]) channel = 2;
            nearest = cell / steps;
            cell[channel] = clamp(cell[channel] + sign(error[channel]), 0.0, steps);
            alternate = cell / steps;
        }

        float alternateShare(vec3 sourceColor, vec3 nearest, vec3 alternate, bool monochrome) {
            vec3 direction = alternate - nearest;
            vec3 error = sourceColor - nearest;
            if (monochrome) {
                direction = vec3(dot(direction, lumaWeights));
                error = vec3(dot(error, lumaWeights));
            }
            float extent = dot(colorWeights, direction * direction);
            return clamp(dot(colorWeights, error * direction) / max(extent, .000001), 0.0, 1.0);
        }

        float ditherRank(ivec2 cell, int method) {
            if (method <= 3) {
                int rank = 0;
                for (int bit = 0; bit < method; bit++) {
                    ivec2 pair = (cell >> bit) & ivec2(1);
                    rank = 4 * rank + 2 * (pair.x ^ pair.y) + pair.y;
                }
                return (float(rank) + .5) / float(1 << (2 * method));
            }
            if (method == 4) {
                const int clusters[16] = int[16](12,5,6,13, 4,0,1,7, 11,3,2,8, 15,10,9,14);
                return (float(clusters[(cell.x & 3) + 4 * (cell.y & 3)]) + .5) / 16.0;
            }
            return (65535.0 * retroNoise(vec2(cell), 0.0) + .5) / 65536.0;
        }
        """;

    public const string Body = """
        int palette = int(u_palette * 6.0 + .5);
        int method = int(u_ditherMethod * 5.0 + .5);
        vec3 nearest, alternate;
        if (uCustomCount == 0 && (palette == 4 || palette == 6))
            gridPalette(rgb, palette == 4 ? 2.0 : 3.0, nearest, alternate);
        else
            limitedPalette(rgb, palette, nearest, alternate);

        vec3 mapped = nearest;
        if (method > 0 && u_ditherStrength > 0.0) {
            float size = max(1.0, round((1.0 + 11.0 * u_ditherSize) * iResolution.y / 1080.0));
            vec2 pixel = vec2(vUv.x, 1.0 - vUv.y) * iResolution.xy;
            float rank = ditherRank(ivec2(floor(pixel / size)), method);
            float share = alternateShare(rgb, nearest, alternate, uCustomCount == 0 && palette == 5) * u_ditherStrength;
            if (rank < share) mapped = alternate;
        }
        result = mix(original, premul(mapped, a), uAmount);
        """;
}
