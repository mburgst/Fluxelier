using Fluxelier.Core;

namespace Fluxelier.Desktop.Rendering;

/// <summary>Sources that draw what a clip says: letters and plain colors.</summary>
internal static class TitleShaders
{
    /// <summary>
    /// The sheet holds the letters in red, their order in green and what lies behind them, a shadow or an outline, in blue. So the
    /// shader can move every letter by itself and nothing has to be drawn again while the text stays the same.
    /// </summary>
    public const string Text = """
        uniform vec4 uSheet;      // left, top, width and height of the sheet in the picture
        uniform vec4 uBox;        // left, top, right and bottom of the box behind it, all zero without one
        uniform vec3 uBoxShape;   // corner radius and width of the bar at its left in parts of the short side, and how solid it is
        uniform vec3 uTitleColor;
        uniform vec4 uMove;       // motion, seconds since the start, beat phase, number of letters
        uniform vec2 uLine;       // height of a line and of the whole picture in parts of the sheet

        vec3 sheet(vec2 place) {
            if (place.x < 0.0 || place.y < 0.0 || place.x > 1.0 || place.y > 1.0) return vec3(0.0);
            return texture(uTexture, place).rgb;
        }
        float orderAt(vec2 place) {
            if (place.x < 0.0 || place.y < 0.0 || place.x > 1.0 || place.y > 1.0) return 0.0;
            ivec2 size = textureSize(uTexture, 0);
            return floor(texelFetch(uTexture, min(ivec2(place * vec2(size)), size - 1), 0).g * 255.0 + 0.5);
        }
        float rounded(vec2 point, vec4 area, float radius) {
            vec2 center = 0.5 * (area.xy + area.zw);
            vec2 corner = abs(point - center) - 0.5 * (area.zw - area.xy) + radius;
            return clamp(0.5 - (length(max(corner, 0.0)) + min(max(corner.x, corner.y), 0.0) - radius), 0.0, 1.0);
        }
        vec4 over(vec3 top, float alpha, vec4 below) {
            float total = alpha + below.a * (1.0 - alpha);
            return vec4(total > 0.0 ? (top * alpha + below.rgb * below.a * (1.0 - alpha)) / total : top, total);
        }
        void mainImage(out vec4 color, in vec2 fragCoord) {
            vec2 uv = vec2(fragCoord.x, iResolution.y - fragCoord.y) / iResolution.xy;
            float shortSide = min(iResolution.x, iResolution.y);
            int motion = int(uMove.x + 0.5);
            float time = uMove.y;
            float count = max(1.0, uMove.w);
            vec2 place = (uv - uSheet.xy) / uSheet.zw;
            float grow = 1.0;

            if (motion == 4) place.y += sin(place.x * 9.0 - time * 3.6) * uLine.x * 0.14;
            if (motion == 5) place = (place - 0.5) / (1.0 + 0.16 * exp(-4.5 * uMove.z)) + 0.5;
            // A ticker enters at the right and follows itself without a long gap. Credits run through before they start again.
            if (motion == 6) {
                float way = uv.x - 1.0 + time * 0.16 * iResolution.y / iResolution.x * 1.778;
                place.x = way < 0.0 ? -1.0 : mod(way, uSheet.z + 0.1) / uSheet.z;
            }
            if (motion == 7) {
                float way = 1.0 + uSheet.w;
                place.y = (uv.y - 1.0 + mod(time * 0.11, way)) / uSheet.w;
            }

            vec3 ink = sheet(place);
            float order = orderAt(place) - 1.0;
            if (motion >= 1 && motion <= 3) {
                // Long texts share an order, so the time per letter follows the real number of letters.
                float shown = min(count, 254.0);
                float letter = order * count / shown;
                float pace = motion == 1 ? 15.0 : 24.0;
                if (uBox.z > uBox.x && uBoxShape.y > 0.0) {
                    grow = 1.0 - pow(1.0 - clamp(time / 0.45, 0.0, 1.0), 3.0);
                    time = max(0.0, time - 0.25);
                }
                float age = time - letter / pace;
                if (order < 0.0) ink = vec3(0.0);
                else if (motion == 1) ink *= step(0.0, age);
                else if (motion == 3) ink *= smoothstep(0.0, 0.5, age);
                else if (age < 0.5) {
                    float rest = pow(1.0 - clamp(age / 0.5, 0.0, 1.0), 3.0);
                    vec2 from = place - vec2(0.0, rest * uLine.x);
                    ink = abs(orderAt(from) - 1.0 - order) < 0.5 ? sheet(from) : vec3(0.0);
                }
            }

            vec4 picture = vec4(0.0);
            if (uBox.z > uBox.x) {
                vec4 area = uBox * iResolution.xyxy;
                area.z = mix(area.x, area.z, grow);
                vec2 point = uv * iResolution.xy;
                float radius = min(uBoxShape.x * shortSide, 0.5 * max(0.0, area.z - area.x));
                picture = vec4(0.047, 0.071, 0.118, rounded(point, area, radius) * uBoxShape.z);
                if (uBoxShape.y > 0.0) {
                    vec4 bar = vec4(area.x, mix(area.y, area.w, 0.125), area.x + uBoxShape.y * shortSide, mix(area.y, area.w, 0.875));
                    picture = over(vec3(0.204, 0.863, 0.722), rounded(point, bar, 0.0), picture);
                }
            }
            picture = over(vec3(0.0), clamp(ink.b, 0.0, 1.0), picture);
            color = over(uTitleColor, clamp(ink.r, 0.0, 1.0), picture);
        }
        """;

    public const string Color = """
        uniform vec3 uFillFrom;
        uniform vec3 uFillTo;
        uniform vec4 uFillShape;  // shape and direction
        void mainImage(out vec4 color, in vec2 fragCoord) {
            vec2 point = fragCoord / iResolution.xy - 0.5;
            float place = 0.0;
            if (uFillShape.x > 1.5) place = length(point * iResolution.xy) / length(0.5 * iResolution.xy);
            else if (uFillShape.x > 0.5) {
                vec2 way = uFillShape.yz;
                place = dot(vec2(point.x, -point.y), way) / (abs(way.x) + abs(way.y)) + 0.5;
            }
            // A little noise below one step of brightness hides the stripes of a slow change.
            float noise = fract(sin(dot(fragCoord, vec2(12.9898, 78.233))) * 43758.5453) - 0.5;
            color = vec4(mix(uFillFrom, uFillTo, smoothstep(0.0, 1.0, place)) + noise * step(0.5, uFillShape.x) / 255.0, 1.0);
        }
        """;
}
