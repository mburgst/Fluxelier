using Fluxelier.Core;

namespace Fluxelier.Desktop.Rendering;

/// <summary>Original GLSL. Decides for each pixel how much of the incoming picture it shows, or places whole pictures.</summary>
internal static class TransitionShaders
{
    private static string Is(TransitionStyle style) => $"uStyle == {(int)style}";

    /// <summary>Needs uStyle, uAmount, vUv and iResolution. vUv starts at the bottom left.</summary>
    internal static string Share { get; } = $$"""
        float cellNoise(vec2 cell) {
            vec3 point = fract(vec3(cell.xyx) * 0.1031);
            point += dot(point, point.yzx + 33.33);
            return fract((point.x + point.y) * point.z);
        }
        // A soft edge that travels from place 0 to place 1.
        float reveal(float place, float amount, float feather) {
            float edge = mix(-feather, 1.0 + feather, amount);
            return 1.0 - smoothstep(edge - feather, edge + feather, place);
        }
        // Each part has its own moment between 0 and 1 and needs the given share of the time.
        float appear(float moment, float share) {
            return smoothstep(moment * (1.0 - share), moment * (1.0 - share) + share, uAmount);
        }
        float incomingShare(float brightness) {
            float aspect = iResolution.x / iResolution.y;
            vec2 centered = (vUv - 0.5) * vec2(aspect, 1.0);
            if ({{Is(TransitionStyle.Wipe)}}) return reveal(vUv.x, uAmount, 0.035);
            if ({{Is(TransitionStyle.WipeUp)}}) return reveal(vUv.y, uAmount, 0.05);
            if ({{Is(TransitionStyle.WipeDiagonal)}}) return reveal((vUv.x + 1.0 - vUv.y) * 0.5, uAmount, 0.04);
            if ({{Is(TransitionStyle.Split)}}) return reveal(abs(vUv.x - 0.5) * 2.0, uAmount, 0.03);
            if ({{Is(TransitionStyle.Iris)}}) return reveal(length(centered) / length(vec2(aspect, 1.0) * 0.5), uAmount, 0.03);
            if ({{Is(TransitionStyle.Clock)}}) return reveal(fract(atan(centered.x, centered.y) / 6.2831853), uAmount, 0.004);
            if ({{Is(TransitionStyle.Blinds)}}) return reveal(fract(vUv.x * 12.0), uAmount, 0.06);
            if ({{Is(TransitionStyle.Checker)}}) {
                vec2 fields = vUv * vec2(floor(8.0 * aspect + 0.5), 8.0);
                float second = mod(floor(fields.x) + floor(fields.y), 2.0);
                return reveal(fract(fields.x), clamp(uAmount * 2.0 - second, 0.0, 1.0), 0.05);
            }
            if ({{Is(TransitionStyle.Tiles)}}) return appear(cellNoise(floor(vUv * vec2(floor(9.0 * aspect + 0.5), 9.0)) + 7.0), 0.2);
            // The grain has the same size on every output.
            if ({{Is(TransitionStyle.Grain)}}) return appear(cellNoise(floor(vUv * vec2(360.0 * aspect, 360.0)) + 3.0), 0.12);
            if ({{Is(TransitionStyle.Luma)}}) return appear(1.0 - brightness, 0.35);
            if ({{Is(TransitionStyle.Glitch)}}) {
                float strip = floor(vUv.y * 27.0);
                float moment = floor(uAmount * 16.0);
                float block = floor(vUv.x * 5.0 + cellNoise(vec2(strip, moment)) * 5.0);
                return cellNoise(vec2(strip * 1.7 + block * 11.0, moment + 1.0)) < uAmount ? 1.0 : 0.0;
            }
            return uAmount;
        }
        """;

    /// <summary>Needs uOldPlace and uNewPlace (scale, offset x, offset y, opacity). A picture has no pixels outside its frame.</summary>
    internal const string Placement = """
        uniform vec4 uOldPlace;
        uniform vec4 uNewPlace;
        vec2 placed(vec4 place) { return (vUv - 0.5 - place.yz) / place.x + 0.5; }
        bool inside(vec2 point) { return all(greaterThanEqual(point, vec2(0.0))) && all(lessThan(point, vec2(1.0))); }
        """;

    /// <summary>Styles that place pictures, apart from Push, which keeps its own path with exact filtering.</summary>
    internal static string UsesPlacement { get; } =
        string.Join(" || ", new[] { TransitionStyle.PushUp, TransitionStyle.Slide, TransitionStyle.Zoom, TransitionStyle.Dip }.Select(Is));

    /// <summary>Mixes two finished pictures. For layers of a mix both already contain everything below the layer.</summary>
    internal static string Mix(bool es) => ShaderLibrary.Header(es) + $$"""
        in vec2 vUv;
        out vec4 outputColor;
        uniform sampler2D uTexture;
        uniform sampler2D uSecond;
        uniform vec3 iResolution;
        uniform float uAmount;
        uniform int uStyle;
        {{Share}}
        {{Placement}}
        void main() {
            if ({{Is(TransitionStyle.Push)}}) {
                float x = vUv.x + uAmount;
                outputColor = x < 1.0 ? texture(uTexture, vec2(x, vUv.y)) : texture(uSecond, vec2(x - 1.0, vUv.y));
                return;
            }
            if ({{UsesPlacement}}) {
                vec2 first = placed(uOldPlace);
                vec2 second = placed(uNewPlace);
                vec4 color = vec4(0.0, 0.0, 0.0, 1.0);
                if (inside(first)) color = mix(color, texture(uTexture, first), uOldPlace.w);
                if (inside(second)) color = mix(color, texture(uSecond, second), uNewPlace.w);
                outputColor = color;
                return;
            }
            vec4 arriving = texture(uSecond, vUv);
            outputColor = mix(texture(uTexture, vUv), arriving, incomingShare(dot(arriving.rgb, vec3(0.2126, 0.7152, 0.0722))));
        }
        """;
}
