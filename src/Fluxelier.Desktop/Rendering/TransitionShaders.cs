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
        // Smooth noise between the values of neighboring cells.
        float softNoise(vec2 point) {
            vec2 cell = floor(point);
            vec2 part = fract(point);
            part = part * part * (3.0 - 2.0 * part);
            return mix(mix(cellNoise(cell), cellNoise(cell + vec2(1.0, 0.0)), part.x),
                mix(cellNoise(cell + vec2(0.0, 1.0)), cellNoise(cell + vec2(1.0, 1.0)), part.x), part.y);
        }
        float clouds(vec2 point) {
            float field = softNoise(point) * 0.6 + softNoise(point * 2.3 + 9.0) * 0.28 + softNoise(point * 5.1 + 21.0) * 0.12;
            return clamp((field - 0.25) / 0.5, 0.0, 1.0);
        }
        // How far a column of the melting picture has run down.
        float meltDrop(float x, float aspect) {
            float delay = cellNoise(vec2(floor(x * aspect * 44.0), 5.0)) * 0.35 + softNoise(vec2(x * aspect * 4.0, 2.0)) * 0.65;
            float fall = clamp(uAmount * 1.6 - delay * 0.6, 0.0, 1.0);
            return fall * fall * 1.02;
        }
        // Zero where the fire is now, negative where it has been.
        float burnFront(vec2 uv, float aspect) { return clouds(uv * vec2(aspect, 1.0) * 2.4 + 40.0) - mix(-0.12, 1.02, uAmount); }
        float incomingShare(float brightness) {
            float aspect = iResolution.x / iResolution.y;
            vec2 centered = (vUv - 0.5) * vec2(aspect, 1.0);
            if ({{Is(TransitionStyle.Wipe)}}) return reveal(vUv.x, uAmount, 0.035);
            if ({{Is(TransitionStyle.WipeUp)}}) return reveal(vUv.y, uAmount, 0.05);
            if ({{Is(TransitionStyle.WipeDiagonal)}}) return reveal((vUv.x + 1.0 - vUv.y) * 0.5, uAmount, 0.04);
            if ({{Is(TransitionStyle.Chevron)}}) return reveal((vUv.x + abs(vUv.y - 0.5) * 0.8) / 1.4, uAmount, 0.018);
            if ({{Is(TransitionStyle.Wave)}}) {
                float crest = sin(vUv.x * 12.56637 - uAmount * 6.2831853);
                return reveal((vUv.y + 0.1 * (1.0 + crest)) / 1.2, uAmount, 0.03);
            }
            if ({{Is(TransitionStyle.Staircase)}}) return reveal((floor(vUv.x * 12.0) / 11.0 + vUv.y) * 0.5, uAmount, 0.008);
            if ({{Is(TransitionStyle.Zipper)}}) {
                float row = floor(vUv.y * 16.0);
                float across = mod(row, 2.0) < 1.0 ? vUv.x : 1.0 - vUv.x;
                return reveal(across * 0.65 + row / 15.0 * 0.35, uAmount, 0.008);
            }
            if ({{Is(TransitionStyle.Split)}}) return reveal(abs(vUv.x - 0.5) * 2.0, uAmount, 0.03);
            if ({{Is(TransitionStyle.Iris)}}) return reveal(length(centered) / length(vec2(aspect, 1.0) * 0.5), uAmount, 0.03);
            if ({{Is(TransitionStyle.Corners)}}) {
                vec2 corner = min(vUv, 1.0 - vUv) * vec2(aspect, 1.0);
                return reveal(length(corner) / length(vec2(aspect, 1.0) * 0.5), uAmount, 0.025);
            }
            if ({{Is(TransitionStyle.Cross)}}) return reveal(min(abs(vUv.x - 0.5), abs(vUv.y - 0.5)) * 2.0, uAmount, 0.025);
            if ({{Is(TransitionStyle.Star)}}) {
                // Fold the ten edges into a single half-point and measure distance along its normal.
                float radius = length(centered);
                float angle = radius > 0.0 ? atan(centered.x, centered.y) : 0.0;
                float wedge = abs(mod(angle + 0.6283185, 1.256637) - 0.6283185);
                return reveal(radius * cos(1.256637 - wedge) / length(vec2(aspect, 1.0) * 0.5), uAmount, 0.014);
            }
            if ({{Is(TransitionStyle.Rings)}}) return reveal(fract(length(centered) * 6.0), uAmount, 0.055);
            if ({{Is(TransitionStyle.Clock)}}) return reveal(fract(atan(centered.x, centered.y) / 6.2831853), uAmount, 0.004);
            if ({{Is(TransitionStyle.Blinds)}}) return reveal(fract(vUv.x * 12.0), uAmount, 0.06);
            if ({{Is(TransitionStyle.Checker)}}) {
                vec2 fields = vUv * vec2(floor(8.0 * aspect + 0.5), 8.0);
                float second = mod(floor(fields.x) + floor(fields.y), 2.0);
                return reveal(fract(fields.x), clamp(uAmount * 2.0 - second, 0.0, 1.0), 0.05);
            }
            if ({{Is(TransitionStyle.Tiles)}}) return appear(cellNoise(floor(vUv * vec2(floor(9.0 * aspect + 0.5), 9.0)) + 7.0), 0.2);
            if ({{Is(TransitionStyle.Halftone)}}) {
                vec2 dots = centered * 18.0;
                float distanceToDot = length(fract(dots + 0.5) - 0.5) * 1.41421356;
                return reveal(mix(distanceToDot, vUv.x, 0.38), uAmount, 0.025);
            }
            if ({{Is(TransitionStyle.Lattice)}}) {
                vec2 axes = vec2(centered.x + centered.y, centered.x - centered.y);
                vec2 strips = abs(fract(axes * 6.0 + 0.5) - 0.5);
                return reveal(min(strips.x, strips.y) * 2.0, uAmount, 0.04);
            }
            if ({{Is(TransitionStyle.Weave)}}) {
                vec2 fields = centered * 8.0;
                vec2 ribbon = abs(fract(fields) - 0.5);
                float across = mod(floor(fields.x) + floor(fields.y), 2.0);
                return reveal(mix(ribbon.x, ribbon.y, across) * 2.0, uAmount, 0.04);
            }
            if ({{Is(TransitionStyle.Rain)}}) {
                float column = floor(centered.x * 20.0);
                float delay = cellNoise(vec2(column, 17.0)) * 0.45;
                float row = floor((1.0 - vUv.y) * 20.0) / 19.0;
                return reveal(mix(delay, 1.0, row), uAmount, 0.016);
            }
            // The grain has the same size on every output.
            if ({{Is(TransitionStyle.Grain)}}) return appear(cellNoise(floor(vUv * vec2(360.0 * aspect, 360.0)) + 3.0), 0.12);
            if ({{Is(TransitionStyle.Luma)}}) return appear(1.0 - brightness, 0.35);
            if ({{Is(TransitionStyle.Glitch)}}) {
                float strip = floor(vUv.y * 27.0);
                float moment = floor(uAmount * 16.0);
                float block = floor(vUv.x * 5.0 + cellNoise(vec2(strip, moment)) * 5.0);
                return cellNoise(vec2(strip * 1.7 + block * 11.0, moment + 1.0)) < uAmount ? 1.0 : 0.0;
            }
            if ({{Is(TransitionStyle.Bars)}}) return reveal(fract((1.0 - vUv.y) * 9.0), uAmount, 0.06);
            if ({{Is(TransitionStyle.Diamond)}}) return reveal((abs(centered.x) + abs(centered.y)) / ((aspect + 1.0) * 0.5), uAmount, 0.03);
            if ({{Is(TransitionStyle.Edges)}})
                return reveal(min(min(vUv.x, 1.0 - vUv.x) * aspect, min(vUv.y, 1.0 - vUv.y)) * 2.0 / min(aspect, 1.0), uAmount, 0.03);
            if ({{Is(TransitionStyle.Fan)}}) return reveal(fract(atan(centered.x, centered.y) / 6.2831853 * 8.0), uAmount, 0.02);
            if ({{Is(TransitionStyle.Spiral)}}) {
                float turn = fract(atan(centered.y, centered.x) / 6.2831853);
                float way = floor(length(centered) * 5.0 - turn) + turn + 1.0;
                return reveal(way / (length(vec2(aspect, 1.0)) * 2.5 + 2.0), uAmount, 0.012);
            }
            if ({{Is(TransitionStyle.Clouds)}}) return reveal(clouds(vUv * vec2(aspect, 1.0) * 3.2), uAmount, 0.09);
            if ({{Is(TransitionStyle.Melt)}}) return smoothstep(0.0, 0.004, vUv.y + meltDrop(vUv.x, aspect) - 1.0);
            if ({{Is(TransitionStyle.Burn)}}) return 1.0 - smoothstep(-0.015, 0.0, burnFront(vUv, aspect));
            if ({{Is(TransitionStyle.Flash)}}) return smoothstep(0.42, 0.58, uAmount);
            if ({{string.Join(" || ", TransitionCatalog.All.Where(entry => TransitionCatalog.Treats(entry.Style)).Select(entry => Is(entry.Style)))}}) return smoothstep(0.3, 0.7, uAmount);
            return uAmount;
        }
        """;

    /// <summary>
    /// Changes one picture on its way through a transition. Side 0 is the leaving picture and starts unchanged, side 1 the arriving one
    /// and ends unchanged. Each style has a program of its own, so no other style costs time. Needs the functions of Share.
    /// </summary>
    internal static string Treatment(TransitionStyle style) => $$"""
        // Outside its frame a picture continues as its own mirror image.
        vec2 folded(vec2 uv) { return 1.0 - abs(1.0 - mod(uv, 2.0)); }
        vec4 treated(sampler2D picture, vec2 uv, float side) {
            float aspect = iResolution.x / iResolution.y;
            vec2 centered = (uv - 0.5) * vec2(aspect, 1.0);
            float peak = 1.0 - abs(uAmount * 2.0 - 1.0);
            float swell = peak * peak * (3.0 - 2.0 * peak);
        {{Body(style)}}
        }
        """;

    private static string Body(TransitionStyle style) => style switch
    {
        TransitionStyle.Mosaic => """
            if (swell < 0.02) return texture(picture, uv);
            float rows = mix(200.0, 9.0, swell);
            vec2 fields = vec2(rows * aspect, rows);
            vec2 block = floor(uv * fields);
            vec4 sum = vec4(0.0);
            for (int index = 0; index < 5; index++) {
                vec2 place = index == 4 ? vec2(0.5) : vec2(index < 2 ? 0.25 : 0.75, index % 2 == 0 ? 0.25 : 0.75);
                sum += textureLod(picture, min((block + place) / fields, 1.0), 0.0);
            }
            return sum / 5.0;
            """,
        TransitionStyle.SoftFocus => """
            float radius = swell * 0.05;
            // A different angle for each pixel turns the copies of a wide blur into fine grain.
            float start = cellNoise(floor(uv * iResolution.xy)) * 6.2831853;
            vec4 sum = vec4(0.0);
            for (int index = 0; index < 24; index++) {
                float angle = start + float(index) * 2.3999632;
                float reach = sqrt((float(index) + 0.5) / 24.0) * radius;
                sum += textureLod(picture, folded(uv + vec2(cos(angle) / aspect, sin(angle)) * reach), 0.0);
            }
            return sum / 24.0;
            """,
        TransitionStyle.Rush => """
            float rest = 1.0 - uAmount;
            float scale = side < 0.5 ? 1.0 + 0.7 * uAmount * uAmount : 1.0 - 0.4 * rest * rest;
            float shift = cellNoise(floor(uv * iResolution.xy));
            vec4 sum = vec4(0.0);
            for (int index = 0; index < 18; index++) {
                float stretch = 1.0 - swell * 0.34 * (float(index) + shift) / 18.0;
                sum += textureLod(picture, folded((uv - 0.5) * stretch / scale + 0.5), 0.0);
            }
            return sum / 18.0;
            """,
        TransitionStyle.Swirl => """
            float rest = 1.0 - uAmount;
            float reach = max(0.0, 1.0 - length(centered) * 1.1);
            float turn = (side < 0.5 ? uAmount * uAmount : -rest * rest) * 9.0 * reach * reach;
            vec2 turned = vec2(centered.x * cos(turn) - centered.y * sin(turn), centered.x * sin(turn) + centered.y * cos(turn));
            return texture(picture, folded(turned / vec2(aspect, 1.0) + 0.5));
            """,
        TransitionStyle.Ripple => """
            float far = length(centered);
            float wave = sin(far * 34.0 - uAmount * 22.0) * 0.04 * swell;
            return texture(picture, folded(uv + centered / max(far, 0.0001) * wave / vec2(aspect, 1.0)));
            """,
        TransitionStyle.ColorSplit => """
            vec2 drift = vec2(0.08 * swell, 0.012 * swell);
            vec4 red = texture(picture, folded(uv + drift));
            vec4 green = texture(picture, uv);
            vec4 blue = texture(picture, folded(uv - drift));
            return vec4(red.r, green.g, blue.b, max(red.a, max(green.a, blue.a)));
            """,
        TransitionStyle.Monochrome => """
            vec4 color = texture(picture, uv);
            float gray = dot(color.rgb, vec3(0.2126, 0.7152, 0.0722));
            return vec4(mix(color.rgb, vec3(gray), swell), color.a);
            """,
        TransitionStyle.Negative => """
            vec4 color = texture(picture, uv);
            return vec4(mix(color.rgb, vec3(color.a) - color.rgb, swell), color.a);
            """,
        TransitionStyle.Lens => """
            float lens = 1.0 - smoothstep(0.0, 0.5 * min(aspect, 1.0), length(centered));
            return texture(picture, mix(uv, vec2(0.5), lens * 0.82 * swell));
            """,
        TransitionStyle.Whip => """
            float pan = (side < 0.5 ? 0.07 : -0.07) * swell;
            vec4 sum = vec4(0.0);
            for (int tap = -4; tap <= 4; tap++) {
                float offset = pan + float(tap) * 0.012 * swell;
                sum += textureLod(picture, folded(uv + vec2(offset, 0.0)), 0.0);
            }
            return sum / 9.0;
            """,
        TransitionStyle.Melt => """
            return texture(picture, side < 0.5 ? vec2(uv.x, min(uv.y + meltDrop(uv.x, aspect), 1.0)) : uv);
            """,
        TransitionStyle.Flash => """
            vec4 color = texture(picture, uv);
            return vec4(mix(color.rgb, vec3(color.a), smoothstep(0.3, 0.95, peak)), color.a);
            """,
        TransitionStyle.Burn => """
            vec4 color = texture(picture, uv);
            if (side > 0.5) return color;
            float heat = 1.0 - smoothstep(0.0, 0.1, burnFront(uv, aspect));
            vec3 ember = mix(vec3(0.75, 0.16, 0.01), vec3(1.0, 0.86, 0.42), smoothstep(0.55, 1.0, heat));
            return vec4(mix(color.rgb, ember * color.a, smoothstep(0.0, 0.5, heat)), color.a);
            """,
        _ => throw new ArgumentOutOfRangeException(nameof(style))
    };

    /// <summary>Mixes two finished pictures that both change on the way.</summary>
    internal static string TreatedMix(bool es, TransitionStyle style) => ShaderLibrary.Header(es) + $$"""
        in vec2 vUv;
        out vec4 outputColor;
        uniform sampler2D uTexture;
        uniform sampler2D uSecond;
        uniform vec3 iResolution;
        uniform float uAmount;
        const int uStyle = {{(int)style}};
        {{Share}}
        {{Treatment(style)}}
        void main() { outputColor = mix(treated(uTexture, vUv, 0.0), treated(uSecond, vUv, 1.0), incomingShare(0.0)); }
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
        string.Join(" || ", TransitionCatalog.Varied.Where(style => style != TransitionStyle.Push && TransitionCatalog.Moves(style)).Select(Is));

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
