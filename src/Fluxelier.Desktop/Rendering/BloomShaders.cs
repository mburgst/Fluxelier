using Fluxelier.Core;

namespace Fluxelier.Desktop.Rendering;

/// <summary>Shared SDR highlight filters. All intermediate colors and alpha are premultiplied.</summary>
internal static class BloomShaders
{
    private const string Inputs = """
        in vec2 vUv;
        out vec4 outputColor;
        uniform sampler2D uTexture;
        """;
    private const string HighlightSelection = """
        uniform float uThreshold;
        uniform float uSoftness;
        const vec3 lumaWeights = vec3(.2126,.7152,.0722);
        float highlightWeight(vec4 source) {
            vec3 rgb = source.a > .00001 ? source.rgb/source.a : vec3(0.0);
            float light = dot(rgb,lumaWeights);
            // A threshold of 100% excludes everything. The transition begins above the threshold.
            float weight = light > uThreshold ? 1.0 : 0.0;
            if (uSoftness > .00001)
                weight *= smoothstep(uThreshold,min(1.00001,uThreshold+uSoftness),light);
            return weight;
        }
        """;
    public static string Extract(bool es) => ShaderLibrary.Header(es)+Inputs+"\n"+HighlightSelection+"\n"+"""
        void main() {
            vec4 source = texture(uTexture,vUv);
            outputColor = source*highlightWeight(source);
        }
        """;
    public static string Blur(bool es) => ShaderLibrary.Header(es)+Inputs+"\n"+"""
        uniform vec2 uStep;
        const float weights[7] = float[7](924.0,792.0,495.0,220.0,66.0,12.0,1.0);
        vec4 sampleAt(vec2 uv) {
            if (any(lessThan(uv,vec2(0.0))) || any(greaterThan(uv,vec2(1.0)))) return vec4(0.0);
            return texture(uTexture,uv);
        }
        void main() {
            vec4 sum = texture(uTexture,vUv)*weights[0];
            for (int i=1;i<=6;i++)
                sum += (sampleAt(vUv+uStep*float(i))+sampleAt(vUv-uStep*float(i)))*weights[i];
            outputColor = sum/4096.0;
        }
        """;
    public static string Rays(bool es) => ShaderLibrary.Header(es)+Inputs+"\n"+"""
        uniform vec2 uOrigin;
        uniform float uLength;
        void main() {
            const int taps = 24;
            vec2 ray = (uOrigin - vUv) * uLength;
            vec4 sum = vec4(0.0);
            for (int i = 0; i < taps; i++) {
                float t = (float(i) + .5) / float(taps);
                sum += texture(uTexture, vUv + ray * t) * (1.0 - t);
            }
            outputColor = min(sum * (3.4 / float(taps)), vec4(1.0));
        }
        """;
    public static string Streaks(bool es) => ShaderLibrary.Header(es)+Inputs+"\n"+"""
        uniform float uStep;
        uniform float uDecay;
        uniform int uSeed;
        vec2 lightAt(vec2 uv) {
            if (uv.x < 0.0 || uv.x > 1.0) return vec2(0.0);
            vec4 value = texture(uTexture, uv);
            return uSeed != 0 ? vec2(value.a) : value.rg;
        }
        void main() {
            vec2 light = lightAt(vUv);
            float decay = uDecay;
            for (int i = 1; i <= 5; i++) {
                vec2 offset = vec2(float(i) * uStep, 0.0);
                // Propagate the two directions separately so distance always increases.
                vec2 neighbors = vec2(lightAt(vUv - offset).r, lightAt(vUv + offset).g);
                light = max(light, neighbors * decay);
                decay *= uDecay;
            }
            outputColor = vec4(light, 0.0, max(light.r, light.g));
        }
        """;
    public static string Composite(bool es, EffectKind kind)
    {
        var localHighlights = kind is EffectKind.Halation or EffectKind.AnamorphicStreaks;
        var glow = kind switch
        {
            EffectKind.Halation => """
                // Keep the light that spread past its source. Ignore half a step of RGBA8 quantization.
                vec3 local = original.rgb*highlightWeight(original);
                float spill = max(dot(filtered.rgb-local,lumaWeights)-(.5/255.0),0.0);
                float coverage = clamp(spill*1.35*uAmount,0.0,1.0);
                vec4 glow = vec4(1.0,.26,.08,1.0)*coverage;
                """,
            EffectKind.AnamorphicStreaks => """
                // Leave the source of the streak and flat bright regions neutral.
                float local = original.a * highlightWeight(original);
                float spill = max(max(filtered.r, filtered.g) - local - (.5/255.0), 0.0);
                vec4 glow = vec4(.18, .48, 1.0, 1.0) * (.48 * spill);
                """,
            _ => "vec4 glow = filtered*uAmount;"
        };
        var mix = kind == EffectKind.AnamorphicStreaks ? "uAmount * uMix" : "uMix";
        return ShaderLibrary.Header(es)+BlendShaders.EffectMix+Inputs+"\n"+(localHighlights ? HighlightSelection+"\n" : "")+$$"""
        uniform sampler2D uFiltered;
        uniform float uAmount;
        uniform float uMix;
        void main() {
            vec4 original = texture(uTexture,vUv);
            vec4 filtered = texture(uFiltered,vUv);
            {{glow}}
            float alpha = original.a+glow.a*(1.0-original.a);
            // Extend coverage into transparent surroundings without producing invalid premultiplied RGB.
            vec4 result = vec4(min(original.rgb+glow.rgb,vec3(alpha)),alpha);
            outputColor = fluxMix(original,result,{{mix}});
        }
        """;
    }
}
