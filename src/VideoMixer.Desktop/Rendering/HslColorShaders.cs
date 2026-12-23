using VideoMixer.Core;

namespace VideoMixer.Desktop.Rendering;

internal static class HslColorShaders
{
    public const string Helpers = """
        float hueDegrees(vec3 color, float highest, float chroma) {
            float sector = highest == color.r ? (color.g - color.b) / chroma
                : highest == color.g ? (color.b - color.r) / chroma + 2.0
                : (color.r - color.g) / chroma + 4.0;
            return mod(60.0 * sector, 360.0);
        }
        float bandWeight(float hue, float previous, float center, float next) {
            return smoothstep(previous, center, hue) * (1.0 - smoothstep(center, next, hue));
        }
        float adjustHslChannel(float value, float offset) {
            return offset < 0.0 ? value * (1.0 + offset) : mix(value, 1.0, offset);
        }
        vec3 fromHsl(float hue, float saturation, float lightness) {
            vec3 primary = clamp(abs(mod(hue / 60.0 + vec3(0.0, 4.0, 2.0), 6.0) - 3.0) - 1.0, 0.0, 1.0);
            float chroma = (1.0 - abs(2.0 * lightness - 1.0)) * saturation;
            return lightness + (primary - .5) * chroma;
        }
        """;

    public static string Body { get; } = $$"""
        float highest = max(rgb.r, max(rgb.g, rgb.b));
        float lowest = min(rgb.r, min(rgb.g, rgb.b));
        float chroma = highest - lowest;
        if (chroma > .01) {
            float hue = hueDegrees(rgb, highest, chroma);
            float redHue = hue > 180.0 ? hue - 360.0 : hue;
            // Select and blend corrections before rotating the hue.
            vec3 adjustment = 2.0 * ({{BandAdjustments()}});
            float warm = smoothstep(-8.0, 14.0, redHue) * (1.0 - smoothstep(42.0, 62.0, redHue));
            adjustment *= smoothstep(.01, .08, chroma) * (1.0 - u_skinProtection * warm);
            if (any(notEqual(adjustment, vec3(0.0)))) {
                float lightness = (highest + lowest) * .5;
                float saturation = clamp(chroma / max(1.0 - abs(2.0 * lightness - 1.0), .00001), 0.0, 1.0);
                vec3 corrected = fromHsl(hue + 60.0 * adjustment.x,
                    adjustHslChannel(saturation, adjustment.y), adjustHslChannel(lightness, adjustment.z));
                result = mix(original, premul(corrected, a), uAmount);
            }
        }
        """;

    private static string BandAdjustments()
    {
        var bands = HslColorMixer.Bands;
        return string.Join("\n        + ", bands.Select((band, index) =>
        {
            var previous = index == 0 ? bands[^1].HueDegrees - 360 : bands[index - 1].HueDegrees;
            var next = index == bands.Length - 1 ? 360 : bands[index + 1].HueDegrees;
            var hue = index == 0 ? "redHue" : "hue";
            var uniforms = string.Join(", ", band.Parameters.Select(parameter => parameter.UniformName));
            return FormattableString.Invariant($"bandWeight({hue}, {previous}.0, {band.HueDegrees}.0, {next}.0) * (vec3({uniforms}) - .5)");
        }));
    }
}
