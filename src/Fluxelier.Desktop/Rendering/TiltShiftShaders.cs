namespace Fluxelier.Desktop.Rendering;

internal static class TiltShiftShaders
{
    private const string Input = """
        in vec2 vUv;
        out vec4 outputColor;
        uniform sampler2D uTexture;
        """;

    public static string Downsample(bool es) => ShaderLibrary.Header(es) + Input + "\n" + """
        uniform vec2 uFootprint;
        void main() {
            vec2 d = uFootprint * .25;
            outputColor = .25 * (
                texture(uTexture, vUv + d) + texture(uTexture, vUv - d) +
                texture(uTexture, vUv + vec2(d.x, -d.y)) + texture(uTexture, vUv + vec2(-d.x, d.y)));
        }
        """;

    public static string Blur(bool es) => ShaderLibrary.Header(es) + Input + "\n" + """
        uniform vec2 uTexelStep;
        uniform int uRadius;
        void main() {
            float peak = float(uRadius + 1);
            vec4 sum = texture(uTexture, vUv) * peak;
            for (int i = 1; i <= uRadius; i += 2) {
                // A linear sample combines two adjacent weights of the tent filter.
                float nearWeight = peak - float(i);
                float farWeight = nearWeight - 1.0;
                float weight = nearWeight + farWeight;
                vec2 offset = (float(i) + farWeight / weight) * uTexelStep;
                sum += (texture(uTexture, vUv + offset) + texture(uTexture, vUv - offset)) * weight;
            }
            outputColor = sum / (peak * peak);
        }
        """;

    public static string Composite(bool es) => ShaderLibrary.Header(es) + BlendShaders.EffectMix + Input + "\n" + """
        uniform sampler2D uFiltered;
        uniform vec3 iResolution;
        uniform vec2 uBandCenter;
        uniform vec2 uBandNormal;
        uniform float uBandWidth;
        uniform float uAmount;
        uniform float uMix;
        void main() {
            vec2 point = vec2(vUv.x, 1.0 - vUv.y);
            vec2 displacement = (point - uBandCenter) * iResolution.xy / min(iResolution.x, iResolution.y);
            float distanceToBand = abs(dot(displacement, uBandNormal));
            float halfWidth = .5 * uBandWidth;
            float defocus = smoothstep(halfWidth, halfWidth + .13, distanceToBand);
            outputColor = fluxMix(texture(uTexture, vUv), texture(uFiltered, vUv), defocus * uAmount * uMix);
        }
        """;
}
