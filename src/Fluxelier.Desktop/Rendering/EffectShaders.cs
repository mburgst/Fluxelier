using Fluxelier.Core;

namespace Fluxelier.Desktop.Rendering;

internal static class EffectShaders
{
    private const string Premultiply = """
        vec3 straight(vec4 c) { return c.a > 0.00001 ? c.rgb/c.a : vec3(0.0); }
        vec4 premul(vec3 rgb, float a) { return vec4(clamp(rgb, 0.0, 1.0)*a, a); }
        """;

    private const string FluidField = """
        vec2 flowCorner(vec2 cell) {
            vec3 p = fract(vec3(cell.xyx) * vec3(.1031,.1030,.0973));
            p += dot(p, p.yzx + 33.33);
            return fract((p.xx + p.yz)*p.zy)*2.0 - 1.0;
        }
        vec2 fluidField(vec2 p) {
            vec2 cell = floor(p);
            vec2 f = fract(p);
            f = f*f*(3.0 - 2.0*f);
            return mix(
                mix(flowCorner(cell), flowCorner(cell + vec2(1.0,0.0)), f.x),
                mix(flowCorner(cell + vec2(0.0,1.0)), flowCorner(cell + 1.0), f.x), f.y);
        }
        """;

    private const string MaskCoverage = """
        uniform sampler2D uMask;
        uniform int uHasMask;
        float maskAt(vec2 uv) {
            if (any(lessThan(uv,vec2(0.0))) || any(greaterThan(uv,vec2(1.0)))) return 0.0;
            vec2 channels = texture(uMask,uv).rg;
            return u_channel < .5 ? channels.r : channels.g;
        }
        float readMask() {
            if (uHasMask == 0) return 1.0;
            vec2 maskSize = vec2(textureSize(uMask,0));
            float ratio = (iResolution.x/iResolution.y)/(maskSize.x/maskSize.y);
            vec2 fit = vec2(max(1.0,ratio),max(1.0,1.0/ratio));
            vec2 p = (vec2(vUv.x,1.0-vUv.y)-.5)*fit+.5;
            float coverage = maskAt(p);
            if (u_softness > .00001) {
                vec2 d = fit * min(iResolution.x,iResolution.y)/iResolution.xy * (.03*u_softness);
                coverage = coverage*.28
                    + .12*(maskAt(p+vec2(d.x,0.0)) + maskAt(p-vec2(d.x,0.0))
                         + maskAt(p+vec2(0.0,d.y)) + maskAt(p-vec2(0.0,d.y)))
                    + .06*(maskAt(p+d*.7) + maskAt(p-d*.7)
                         + maskAt(p+vec2(d.x,-d.y)*.7) + maskAt(p-vec2(d.x,-d.y)*.7));
            }
            return u_invert > .5 ? 1.0-coverage : coverage;
        }
        """;

    private const string MediaSampling = """
        vec4 rgba8(vec4 c) { return floor(clamp(c, 0.0, 1.0)*255.0+0.5)/255.0; }
        vec4 sampleMedia(sampler2D image, int packedRgb, vec2 point) {
            vec2 uv = vec2(point.x, 1.0-point.y);
            if (packedRgb == 0) return texture(image, uv);
            // Four RGB pixels occupy three RGBA texels. This path is sampled 1:1.
            ivec2 p = clamp(ivec2(uv*iResolution.xy), ivec2(0), ivec2(iResolution.xy)-1);
            int address = 3*p.x;
            ivec2 word = ivec2(address >> 2, p.y);
            int offset = address & 3;
            vec4 current = texelFetch(image, word, 0);
            if (offset == 0) return vec4(current.rgb, 1.0);
            if (offset == 1) return vec4(current.gba, 1.0);
            vec4 next = texelFetch(image, word + ivec2(1,0), 0);
            return offset == 2 ? vec4(current.ba, next.r, 1.0) : vec4(current.a, next.rg, 1.0);
        }
        """;

    internal static bool SupportsMediaComposite(EffectKind kind) => kind is
        EffectKind.Desaturate or EffectKind.Invert or EffectKind.Brightness or EffectKind.Contrast or EffectKind.Saturation or
        EffectKind.HueShift or EffectKind.Vignette or EffectKind.Posterize or EffectKind.Threshold or
        EffectKind.Scanlines or EffectKind.Sepia or EffectKind.Solarize or
        EffectKind.GoldenHour or EffectKind.MatteEditorial or EffectKind.BleachBypass;

    private static readonly EffectKind[] BatchedMediaStages =
        [EffectKind.Saturation, EffectKind.Desaturate, EffectKind.Invert, EffectKind.Brightness, EffectKind.Contrast];

    internal static bool SupportsBatchedMedia(EffectKind kind) => BatchedMediaStages.Contains(kind);

    internal static string BatchedMedia(bool es, int layerLimit)
    {
        // Constant sampler indices work on OpenGL ES 3, including Windows ANGLE.
        var layers = string.Join('\n', Enumerable.Range(0, layerLimit).Select(index =>
            $"if (uLayerCount > {index}) accumulated = overLayer(accumulated, uLayers[{index}], uLayerSettings[{index}], uEffects[{index}]);"));
        var effects = string.Join('\n', BatchedMediaStages.Select(kind => $"case {(int)kind}: {Body(kind)} break;"));
        return ShaderLibrary.Header(es) + $$"""
            in vec2 vUv;
            out vec4 outputColor;
            uniform vec3 iResolution;
            uniform int uLayerCount;
            uniform sampler2D uLayers[{{layerLimit}}];
            uniform vec4 uLayerSettings[{{layerLimit}}];
            uniform int uEffects[{{layerLimit}}];
            """ + "\n" + Premultiply + "\n" + MediaSampling + "\n" + $$"""
            vec3 overLayer(vec3 backdrop, sampler2D image, vec4 settings, int effect) {
                vec4 color = sampleMedia(image, int(settings.w), vUv);
                vec4 original = rgba8(premul(color.rgb, color.a));
                vec4 result = original;
                vec3 rgb = straight(original);
                float a = original.a;
                float uAmount = settings.y;
                switch (effect) {
                    {{effects}}
                    default: break;
                }
                vec4 source = rgba8(mix(original, result, settings.z));
                vec3 straightSource = source.a > 0.0 ? clamp(source.rgb / source.a, 0.0, 1.0) : vec3(0.0);
                float alpha = clamp(source.a * settings.x, 0.0, 1.0);
                // Preserve the RGBA8 boundary between separately rendered layers.
                return rgba8(vec4(mix(backdrop, straightSource, alpha), 1.0)).rgb;
            }
            void main() {
                vec3 accumulated = vec3(0.0);
                {{layers}}
                outputColor = vec4(accumulated, 1.0);
            }
            """;
    }

    internal static string MediaComposite(bool es, EffectKind? kind, bool onBlack = false) => ShaderLibrary.Header(es) +
        (kind is { } stage ? ParameterUniforms(stage) : "") + "\n" + """
        in vec2 vUv;
        out vec4 outputColor;
        uniform sampler2D uTexture;
        uniform sampler2D uBackdrop;
        uniform float uOpacity;
        uniform float uAmount;
        uniform float uMix;
        uniform vec3 iResolution;
        uniform int uPackedRgb;
        """ + "\n" + Premultiply + "\n" + MediaSampling + "\n" + """
        void main() {
            vec4 color = sampleMedia(uTexture, uPackedRgb, vUv);
            vec4 original = rgba8(premul(color.rgb, color.a));
            vec4 source = original;
        """ + "\n" + (kind is { } effect ? """
            vec4 result = original;
            vec3 rgb = straight(original);
            float a = original.a;
        """ + "\n" + Body(effect) + "\n" + """
            source = rgba8(mix(original, result, uMix));
        """ : "") + "\n" + (onBlack ? "vec3 backdrop = vec3(0.0);" : "vec3 backdrop = texture(uBackdrop, vUv).rgb;") + "\n" + """
            vec3 straightSource = source.a>0.0 ? clamp(source.rgb/source.a,0.0,1.0) : vec3(0.0);
            float alpha = clamp(source.a*uOpacity,0.0,1.0);
            outputColor = vec4(clamp(mix(backdrop,straightSource,alpha),0.0,1.0),1.0);
        }
        """;

    internal static string PresentationMediaFade(bool es) => ShaderLibrary.Header(es) + """
        in vec2 vUv;
        out vec4 outputColor;
        uniform sampler2D uTexture;
        uniform sampler2D uSecond;
        uniform vec3 iResolution;
        uniform int uFirstPacked;
        uniform int uSecondPacked;
        uniform int uStyle;
        uniform float uAmount;
        uniform float uOpacity;
        """ + "\n" + MediaSampling + "\n" + TransitionShaders.Share + "\n" + TransitionShaders.Placement + "\n" + $$"""
        vec3 compositePixel(sampler2D image, int packedRgb, vec2 point) {
            vec4 color = sampleMedia(image, packedRgb, point);
            vec4 source = rgba8(vec4(color.rgb * color.a, color.a));
            // Preserve the two RGBA8 roundings of media and of its normal blend over black.
            vec3 straight = source.a > 0.0 ? clamp(source.rgb / source.a, 0.0, 1.0) : vec3(0.0);
            return rgba8(vec4(straight * clamp(source.a * uOpacity, 0.0, 1.0), 1.0)).rgb;
        }
        vec3 shiftedPixel(sampler2D image, int packedRgb, float x) {
            // Reproduce linear filtering of the intermediate image after opacity and alpha.
            float width = iResolution.x;
            float at = x * width - 0.5;
            float left = floor(at);
            vec2 centers = (clamp(vec2(left, left + 1.0), 0.0, width - 1.0) + 0.5) / width;
            vec3 a = compositePixel(image, packedRgb, vec2(centers.x, vUv.y));
            vec3 b = compositePixel(image, packedRgb, vec2(centers.y, vUv.y));
            return mix(a, b, fract(at));
        }
        void main() {
            if (uStyle == {{(int)TransitionStyle.Push}}) {
                float x = vUv.x + uAmount;
                vec3 color = x < 1.0 ? shiftedPixel(uTexture, uFirstPacked, x)
                    : shiftedPixel(uSecond, uSecondPacked, x - 1.0);
                outputColor = vec4(color, 1.0);
                return;
            }
            if ({{TransitionShaders.UsesPlacement}}) {
                vec2 first = placed(uOldPlace);
                vec2 second = placed(uNewPlace);
                vec3 moved = inside(first) ? compositePixel(uTexture, uFirstPacked, first) * uOldPlace.w : vec3(0.0);
                if (inside(second)) moved = mix(moved, compositePixel(uSecond, uSecondPacked, second), uNewPlace.w);
                outputColor = vec4(moved, 1.0);
                return;
            }
            float incoming = incomingShare(uStyle == {{(int)TransitionStyle.Luma}}
                ? dot(compositePixel(uSecond, uSecondPacked, vUv), vec3(0.2126, 0.7152, 0.0722)) : 0.0);
            vec3 color;
            if (incoming <= 0.0) color = compositePixel(uTexture, uFirstPacked, vUv);
            else if (incoming >= 1.0) color = compositePixel(uSecond, uSecondPacked, vUv);
            else color = mix(compositePixel(uTexture, uFirstPacked, vUv),
                compositePixel(uSecond, uSecondPacked, vUv), incoming);
            outputColor = vec4(color, 1.0);
        }
        """;

    // Intermediate textures contain premultiplied RGBA. Color operators work in straight RGB,
    // spatial operators sample premultiplied RGBA; the final wet/dry mix stays premultiplied.
    private static string ParameterUniforms(EffectKind kind) =>
        string.Join("\n", EffectParameters.For(kind).Select(parameter => "uniform float " + parameter.UniformName + ";"));

    public static string Fragment(bool es, EffectKind kind, bool sourceDetail = false) => ShaderLibrary.Header(es) + BlendShaders.EffectMix + ParameterUniforms(kind) + "\n" + """
        in vec2 vUv;
        out vec4 outputColor;
        uniform sampler2D uTexture;
        uniform vec3 iResolution;
        uniform float iTime;
        uniform float uAmount;
        uniform float uMix;
        uniform float uBeatWave;
        """ + "\n" + (sourceDetail ? ShaderLibrary.SourceView + "\n" + """
        uniform sampler2D uLoopHead;
        uniform float uLoopMix;
        vec2 inputExtent() { return 1.0 / uSourceView.xy; }
        vec2 inputCenter() { return .5 + vec2(1.0,-1.0)*(.5-uSourceView.zw)/uSourceView.xy; }
        vec4 readInput(vec2 uv) {
            vec4 source = readSource(uTexture, uv);
            source.rgb *= source.a;
            if (uLoopMix > 0.0) {
                vec4 head = readSource(uLoopHead, uv);
                head.rgb *= head.a;
                source = mix(source, head, uLoopMix);
            }
            return source;
        }
        vec4 sampleAt(vec2 uv) { return readInput(uv); }
        """ : """
        vec2 inputExtent() { return vec2(1.0); }
        vec2 inputCenter() { return vec2(.5); }
        vec4 readInput(vec2 uv) { return texture(uTexture, uv); }
        vec4 sampleAt(vec2 uv) {
            if (any(lessThan(uv, vec2(0.0))) || any(greaterThan(uv, vec2(1.0)))) return vec4(0.0);
            return readInput(uv);
        }
        """) + "\n" + Premultiply + "\n" + RetroEffectShaders.Helpers(kind) + "\n" +
        (EffectParameters.SupportsImageMask(kind) ? MaskCoverage : "") + "\n" +
        (kind switch { EffectKind.FluidWarp => FluidField,
            EffectKind.HslColorMixer => HslColorShaders.Helpers,
            EffectKind.RetroPalette => RetroPaletteShaders.Helpers,
            EffectKind.ColorCurves => GradingShaders.CurveHelpers,
            EffectKind.CubeLut => GradingShaders.LutHelpers, _ => "" }) + "\n" + """
        void main() {
            vec4 original = readInput(vUv);
            vec4 result = original;
            vec3 rgb = straight(original);
            float a = original.a;
        """ + "\n" + Body(kind) + "\n" + """
            outputColor = fluxMix(original, result, uMix);
        }
        """;

    private static string Body(EffectKind kind) => kind switch
    {
        EffectKind.AlphaContour => GradingShaders.AlphaContour,
        EffectKind.ColorCurves => GradingShaders.ColorCurves,
        EffectKind.CubeLut => "result = premul(mix(rgb, lookupColor(rgb), uAmount*readMask()), a);",
        EffectKind.DirectionalBlur => """
            float angle = u_angle*6.2831853;
            vec2 shift = vec2(cos(angle), sin(angle)) * min(iResolution.x,iResolution.y)/iResolution.xy * uAmount*.18;
            result = vec4(0.0);
            for (int tap = -4; tap <= 4; tap++) {
                float index = float(tap);
                result += sampleAt(vUv+shift*(index*.25))*(5.0-abs(index));
            }
            result /= 25.0;
            """,
        EffectKind.RadialBlur => """
            vec2 center = vec2(u_centerX,1.0-u_centerY);
            vec2 aspect = iResolution.xy/min(iResolution.x,iResolution.y);
            vec2 point = (vUv-center)*aspect;
            result = vec4(0.0);
            for (int tap = -4; tap <= 4; tap++) {
                float index = float(tap);
                float shift = index*.25*uAmount;
                vec2 at = point*(1.0+shift*.65);
                if (u_style > .5) {
                    float angle = shift*1.1;
                    at = mat2(cos(angle),sin(angle),-sin(angle),cos(angle))*point;
                }
                result += sampleAt(center+at/aspect)*(5.0-abs(index));
            }
            result /= 25.0;
            """,
        EffectKind.BeatPulse => "float gain = 1.0-uAmount+uAmount*uBeatWave; result = u_target < .5 ? premul(rgb*gain,a) : original*gain;",
        EffectKind.LightLeak => """
            float travel = u_beatAnimation * (1.0 - uBeatWave);
            float intensity = 1.0 - travel;
            float y = (1.0 - vUv.y) - (.38 + .29 * travel);
            float reach = .30 + .16 * intensity;
            float flare = 1.0 - smoothstep(.015, reach, length(vec2(vUv.x + .24 * y, .65 * y)));
            float spill = 1.0 - smoothstep(.02, reach * 1.25, length(vec2(vUv.x, .50 * (y - .20))));
            vec3 light = vec3(.96, .18, .065) * (.52 * spill) + vec3(1.0, .70, .34) * (.50 * flare * flare);
            vec3 exposed = mix(rgb, vec3(1.0), clamp(light * intensity, 0.0, 1.0));
            result = mix(original, premul(exposed, a), uAmount);
            """,
        EffectKind.Crt => RetroEffectShaders.Crt,
        EffectKind.Vhs => RetroEffectShaders.Vhs,
        EffectKind.VhsGlitch => RetroEffectShaders.VhsGlitch,
        EffectKind.AutoScroll => StageEffectShaders.AutoScroll,
        EffectKind.PolarWarp => StageEffectShaders.PolarWarp,
        EffectKind.CameraShake => StageEffectShaders.CameraShake,
        EffectKind.Stipple => StageEffectShaders.Stipple,
        EffectKind.BlockShuffle => StageEffectShaders.BlockShuffle,
        EffectKind.Dither1Bit => RetroEffectShaders.Dither,
        EffectKind.RetroPalette => RetroPaletteShaders.Body,
        EffectKind.FilmGrain => RetroEffectShaders.Grain,
        EffectKind.FilmLook => RetroEffectShaders.FilmLook,
        EffectKind.HslColorMixer => HslColorShaders.Body,
        EffectKind.GoldenHour => """
            float luma = dot(rgb, vec3(.2126, .7152, .0722));
            vec3 softTone = mix(vec3(luma), rgb, .90) * .91 + .022;
            float warmth = smoothstep(.10, .86, luma);
            vec3 look = softTone + warmth * vec3(.090, .042, -.067);
            result = mix(original, premul(look, a), uAmount);
            """,
        EffectKind.MatteEditorial => """
            float luma = dot(rgb, vec3(.2126, .7152, .0722));
            vec3 muted = mix(vec3(luma), rgb, .72);
            float shadowLift = .075 * (1.0 - smoothstep(0.0, .60, luma));
            vec3 look = muted * .91 + .025 + shadowLift;
            result = mix(original, premul(look, a), uAmount);
            """,
        EffectKind.BleachBypass => """
            float luma = dot(rgb, vec3(.2126, .7152, .0722));
            float silver = smoothstep(.055, .945, luma);
            vec3 look = vec3(silver) + .32 * (rgb - luma);
            result = mix(original, premul(look, a), uAmount);
            """,
        EffectKind.VintageGlass => """
            vec2 radial = vUv - .5;
            float rim = smoothstep(.35, 1.18, 2.0 * length(radial));
            vec2 tap = (.0055 * rim) * vec2(iResolution.y / iResolution.x, 1.0);
            vec2 dx = vec2(tap.x, 0.0), dy = vec2(0.0, tap.y);
            vec4 softened = 4.0 * original + texture(uTexture, vUv - dx) + texture(uTexture, vUv + dx)
                + texture(uTexture, vUv - dy) + texture(uTexture, vUv + dy);
            vec3 color = straight(softened);

            vec2 offset = (.0085 * rim) * radial;
            vec4 red = texture(uTexture, vUv + offset);
            vec4 blue = texture(uTexture, vUv - offset);
            // Transparent neighbors carry no color into the separated channels.
            color.r = mix(color.r, straight(red).r, .48 * rim * red.a);
            color.b = mix(color.b, straight(blue).b, .48 * rim * blue.a);
            result = mix(original, premul(color * (1.0 - .26 * rim), a), uAmount);
            """,
        EffectKind.ContourLines => """
            // A small screen-relative filter keeps thin contours stable across the input's SDR steps.
            vec2 tap = max(1.0, iResolution.y / 540.0) / iResolution.xy;
            vec4 field = original * 2.0
                + texture(uTexture, vUv + vec2(tap.x, 0.0)) + texture(uTexture, vUv - vec2(tap.x, 0.0))
                + texture(uTexture, vUv + vec2(0.0, tap.y)) + texture(uTexture, vUv - vec2(0.0, tap.y));
            float elevation = dot(straight(field), vec3(.2126, .7152, .0722));
            float level = elevation * mix(4.0, 48.0, u_density);
            float slope = length(vec2(dFdx(level), dFdy(level)));
            float distanceToLine = abs(fract(level + .5) - .5);
            float halfWidth = min(.36, slope * mix(.8, 5.0, u_lineWidth) * iResolution.y / 2160.0);
            float aa = clamp(slope * .65, .001, .12);
            float contours = 1.0 - smoothstep(halfWidth - aa, halfWidth + aa, distanceToLine);
            // Flat fields and steep, undersampled edges should not light up as stripes.
            contours *= smoothstep(.00008, .0012, slope * iResolution.y / 540.0)
                * (1.0 - smoothstep(.33, .85, slope));

            vec3 ink = mix(vec3(.015 + elevation * .09), vec3(.83, .91, .94), contours);
            if (u_scanStrength > 0.0) {
                float scanX = mix(-.1, 1.1, fract(.5 + iTime * (1.5 * u_scanRate)));
                float gap = abs(vUv.x - scanX);
                float halo = 1.0 - smoothstep(.012, .075, gap);
                float beam = 1.0 - smoothstep(.001, .005, gap);
                ink += vec3(.29, .75, 1.0) * u_scanStrength * (halo * (.12 + .22 * contours) + .42 * beam);
            }
            result = mix(original, premul(ink, a), uAmount);
            """,
        EffectKind.PrismaticShards => """
            vec2 aspect = iResolution.xy / iResolution.y;
            const mat2 tilt = mat2(.93969262, -.34202014, .34202014, .93969262);
            vec2 grid = tilt * ((vUv - .5) * aspect) / mix(.075, .70, u_shardSize);
            grid.x += .5 * mod(floor(grid.y), 2.0);
            vec2 cell = floor(grid), local = fract(grid);
            float diagonal = mix(local.x, 1.0 - local.x, mod(cell.x + cell.y, 2.0)) + local.y - 1.0;
            float side = step(0.0, diagonal);

            // Hold the shard layout and direction while Offset moves.
            uint shard = uint(int(cell.x) + 512) * 191u + uint(int(cell.y) + 512) * 409u + uint(side) * 73u;
            shard = (shard ^ (shard >> 13u)) * 144763817u;
            shard ^= shard >> 16u;
            float travel = mix(.055, .185, float(shard & 255u) / 255.0);
            float slope = mix(-.09, .66, float((shard >> 8u) & 255u) / 255.0);
            vec2 axis = vec2(1.0, slope) / aspect;
            vec2 readAt = vUv + axis * (uAmount * travel * (2.0 * side - 1.0));
            result = sampleAt(readAt);

            vec2 cellEdges = min(local, 1.0 - local);
            float seam = min(min(cellEdges.x, cellEdges.y), abs(diagonal) * .70710678);
            float fringe = u_colorFringe * (1.0 - smoothstep(.015, .18, seam));
            if (fringe > 0.0) {
                vec2 separation = axis * (.034 * uAmount * fringe);
                vec4 red = sampleAt(readAt + separation), blue = sampleAt(readAt - separation);
                result = vec4(red.r, result.g, blue.b, max(result.a, max(red.a, blue.a)));
            }
            """,
        EffectKind.GradientMap => """
            vec3 shadows = vec3(u_shadowRed, u_shadowGreen, u_shadowBlue);
            vec3 midtones = vec3(u_midRed, u_midGreen, u_midBlue);
            vec3 highlights = vec3(u_highlightRed, u_highlightGreen, u_highlightBlue);
            float luma = clamp(dot(rgb, vec3(.2126, .7152, .0722)), 0.0, 1.0);
            float midpoint = mix(.05, .95, u_midpoint);
            vec3 mapped = luma <= midpoint
                ? mix(shadows, midtones, luma / midpoint)
                : mix(midtones, highlights, (luma - midpoint) / (1.0 - midpoint));
            result = premul(mix(rgb, mapped, uAmount), a);
            """,
        EffectKind.BeatMotion => """
            float travel = uAmount*(2.0*uBeatWave-1.0);
            vec2 p = vUv-.5;
            int motion = int(floor(u_motion*3.0+.5));
            if (motion == 0) p /= pow(2.0,uAmount*uBeatWave);
            else if (motion == 1) {
                float angle = travel*1.5707963;
                p.x *= iResolution.x/iResolution.y;
                p = mat2(cos(angle),-sin(angle),sin(angle),cos(angle))*p;
                p.x *= iResolution.y/iResolution.x;
            }
            else if (motion == 2) p.x -= travel*.5;
            else p.y -= travel*.5;
            result = sampleAt(p+.5);
            """,
        EffectKind.Desaturate => "result = premul(mix(rgb, vec3(dot(rgb, vec3(.2126,.7152,.0722))), uAmount), a);",
        EffectKind.Invert => "result = premul(mix(rgb, 1.0-rgb, uAmount), a);",
        EffectKind.Brightness => "result = premul(rgb * (2.0*uAmount), a);",
        EffectKind.Contrast => "result = premul((rgb-.5)*pow(4.0, 2.0*(uAmount-.5))+.5, a);",
        EffectKind.Saturation => "result = premul(mix(vec3(dot(rgb, vec3(.2126,.7152,.0722))), rgb, 2.0*uAmount), a);",
        EffectKind.HueShift => """
            vec3 axis = normalize(vec3(1.0));
            float angle = (uAmount-.5)*6.2831853;
            result = premul(rgb*cos(angle)+cross(axis,rgb)*sin(angle)+axis*dot(axis,rgb)*(1.0-cos(angle)), a);
            """,
        EffectKind.Pixelate => """
            float cell = 1.0 + floor(uAmount*80.0);
            // Define block size against a 1080-line reference, independent of preview/output size.
            vec2 grid = max(floor(vec2(iResolution.x/iResolution.y,1.0)*1080.0/cell),vec2(1.0));
            result = sampleAt((floor(vUv*grid)+.5)/grid);
            """,
        EffectKind.Blur => """
            vec2 d = vec2(uAmount*.018) * vec2(iResolution.y/iResolution.x,1.0);
            result = original*4.0;
            result += (sampleAt(vUv+vec2(d.x,0))+sampleAt(vUv-vec2(d.x,0))+sampleAt(vUv+vec2(0,d.y))+sampleAt(vUv-vec2(0,d.y)))*2.0;
            result += sampleAt(vUv+d)+sampleAt(vUv-d)+sampleAt(vUv+vec2(d.x,-d.y))+sampleAt(vUv+vec2(-d.x,d.y));
            result /= 16.0;
            """,
        EffectKind.Mirror => "result = sampleAt(mix(vUv, abs(vUv*2.0-1.0), uAmount));",
        EffectKind.Zoom => "result = sampleAt((vUv-.5)/pow(4.0, 2.0*(uAmount-.5))+.5);",
        EffectKind.Rotate => """
            float angle = (uAmount-.5)*6.2831853;
            vec2 p = (vUv-.5)*vec2(iResolution.x/iResolution.y,1.0);
            p = mat2(cos(angle),-sin(angle),sin(angle),cos(angle))*p;
            result = sampleAt(p*vec2(iResolution.y/iResolution.x,1.0)+.5);
            """,
        EffectKind.Kaleidoscope => """
            vec2 p = (vUv-.5)*vec2(iResolution.x/iResolution.y,1.0);
            float sector = 6.2831853/floor(2.0+uAmount*14.0);
            float angle = abs(mod(atan(p.y,p.x),sector)-sector*.5);
            vec2 q = length(p)*vec2(cos(angle),sin(angle));
            result = sampleAt(q*vec2(iResolution.y/iResolution.x,1.0)+.5);
            """,
        EffectKind.Vignette => """
            vec2 centerOffset = vec2(vUv.x, 1.0 - vUv.y) - vec2(u_centerX, u_centerY);
            float edge = smoothstep(u_radius, u_radius + max(u_feather, 0.0001), length(centerOffset));
            result = premul(rgb * (1.0 - uAmount * edge), a);
            """,
        EffectKind.Posterize => "float levels = floor(2.0+(1.0-uAmount)*30.0); result = premul(floor(rgb*(levels-1.0)+.5)/(levels-1.0),a);",
        EffectKind.Threshold => "result = premul(vec3(step(uAmount,dot(rgb,vec3(.2126,.7152,.0722)))),a);",
        EffectKind.RgbShift => """
            float offset = uAmount*.04;
            vec4 red = sampleAt(vUv+vec2(offset,0.0));
            vec4 blue = sampleAt(vUv-vec2(offset,0.0));
            float alpha = max(a,max(red.a,blue.a));
            result = vec4(red.r,original.g,blue.b,alpha);
            """,
        EffectKind.EdgeDetect => """
            vec2 d = 1.0/iResolution.xy;
            vec3 edge = abs(straight(sampleAt(vUv+vec2(d.x,0)))-straight(sampleAt(vUv-vec2(d.x,0))))
                      +abs(straight(sampleAt(vUv+vec2(0,d.y)))-straight(sampleAt(vUv-vec2(0,d.y))));
            result = premul(mix(rgb,edge*3.0,uAmount),a);
            """,
        EffectKind.Strobe => "result = original * step(.5,fract(iTime*(1.0+uAmount*19.0)));",
        EffectKind.ChromaticAberration => """
            vec2 offset = (vUv-.5)*uAmount*.16;
            vec4 red = sampleAt(vUv+offset), blue = sampleAt(vUv-offset);
            result = vec4(red.r,original.g,blue.b,max(a,max(red.a,blue.a)));
            """,
        EffectKind.Halftone => """
            vec2 reference = vec2(iResolution.x/iResolution.y,1.0)*1080.0;
            float cell = 4.0+uAmount*40.0;
            vec2 center = (floor(vUv*reference/cell)+.5)*cell/reference;
            vec4 ink = sampleAt(center);
            float luminance = dot(straight(ink),vec3(.2126,.7152,.0722));
            float radius = sqrt(max(0.0,1.0-luminance))*.7072;
            float distanceToCenter = length(fract(vUv*reference/cell)-.5);
            float aa = max(fwidth(distanceToCenter),.008);
            float paper = smoothstep(radius-aa,radius+aa,distanceToCenter);
            result = premul(vec3(paper),a);
            """,
        EffectKind.Scanlines => """
            float stripe = .5+.5*cos(vUv.y*180.0*6.2831853);
            result = premul(rgb*(1.0-uAmount*.65*stripe),a);
            """,
        EffectKind.Sepia => """
            vec3 toned = vec3(dot(rgb,vec3(.393,.769,.189)),dot(rgb,vec3(.349,.686,.168)),dot(rgb,vec3(.272,.534,.131)));
            result = premul(mix(rgb,toned,uAmount),a);
            """,
        EffectKind.Solarize => "result = premul(mix(rgb,1.0-rgb,step(vec3(uAmount),rgb)),a);",
        EffectKind.Sharpen => """
            vec2 d = vec2(iResolution.y/iResolution.x,1.0)/540.0;
            vec3 neighbors = straight(sampleAt(vUv+vec2(d.x,0)))+straight(sampleAt(vUv-vec2(d.x,0)))
                +straight(sampleAt(vUv+vec2(0,d.y)))+straight(sampleAt(vUv-vec2(0,d.y)));
            result = premul(rgb+(rgb-neighbors*.25)*uAmount*2.0,a);
            """,
        EffectKind.Twirl => """
            vec2 p = (vUv-.5)*vec2(iResolution.x/iResolution.y,1.0);
            float angle = (uAmount-.5)*12.5663706*pow(max(0.0,1.0-length(p)/.8),2.0);
            p = mat2(cos(angle),-sin(angle),sin(angle),cos(angle))*p;
            result = sampleAt(p*vec2(iResolution.y/iResolution.x,1.0)+.5);
            """,
        EffectKind.WaveDistortion => "result = sampleAt(vUv+vec2(sin(vUv.y*31.4159265+iTime*2.0)*uAmount*.08,0));",
        EffectKind.FluidWarp => """
            vec2 aspect = iResolution.xy/min(iResolution.x,iResolution.y);
            vec2 p = (vUv-.5)*aspect/mix(.05,.55,u_structureSize) + vec2(8.7,14.2);
            float phase = 6.2831853*fract(iTime*u_speed);
            vec2 drift = vec2(cos(phase),sin(phase))*.65;
            vec2 broad = fluidField(p+drift);
            vec2 folds = fluidField(mat2(.8,.6,-.6,.8)*p*1.9 + vec2(20.3,36.7) - drift - broad*.55);
            vec2 displaced = vUv + (broad*.78+folds*.22)*(.22*uAmount)/aspect;
            vec2 mirrored = abs(mod(displaced+1.0,2.0)-1.0);
            result = texture(uTexture,mirrored);
            """,
        EffectKind.ImageMask => "result = original*mix(1.0,readMask(),uAmount);",
        EffectKind.ReliefLight => """
            vec2 tap = max(1.0,iResolution.y/540.0)/iResolution.xy;
            const vec3 luma = vec3(.2126,.7152,.0722);
            vec2 slope = 4.0 * vec2(
                dot(texture(uTexture,vUv+vec2(tap.x,0.0)).rgb - texture(uTexture,vUv-vec2(tap.x,0.0)).rgb,luma),
                dot(texture(uTexture,vUv+vec2(0.0,tap.y)).rgb - texture(uTexture,vUv-vec2(0.0,tap.y)).rgb,luma));
            vec3 normal = normalize(vec3(-slope,1.0));
            float angle = 6.2831853*u_direction;
            vec3 light = normalize(vec3(cos(angle),sin(angle),.72));
            vec3 halfVector = normalize(light+vec3(0.0,0.0,1.0));
            float highlight = pow(max(dot(normal,halfVector),0.0),mix(4.0,90.0,u_sharpness));
            float diffuse = dot(normal,light)-light.z;
            float relief = smoothstep(.008,.20,length(slope));
            vec3 color = rgb + (rgb*diffuse*.85 + vec3(highlight*.72))*relief;
            result = mix(original,premul(color,a),uAmount);
            """,
        EffectKind.LumaKey => """
            float luma = dot(rgb,vec3(.2126,.7152,.0722));
            float keep = u_softness < .00001 ? step(uAmount,luma) : smoothstep(uAmount-u_softness*.5,uAmount+u_softness*.5,luma);
            if (u_invert > .5) keep = 1.0-keep;
            result = premul(rgb,a*keep);
            """,
        EffectKind.ChromaKey => """
            vec3 key = vec3(u_red,u_green,u_blue);
            float distanceToKey = length(rgb-key)/1.7320508;
            float keep = u_softness < .00001 ? step(uAmount+.00001,distanceToKey) : smoothstep(uAmount,uAmount+u_softness,distanceToKey);
            if (u_invert > .5) keep = 1.0-keep;
            vec3 dominant = max(key-max(key.gbr,key.brg),vec3(0.0));
            dominant /= max(max(dominant.r,max(dominant.g,dominant.b)),.00001);
            vec3 excess = max(rgb-max(rgb.gbr,rgb.brg),vec3(0.0));
            result = premul(rgb-dominant*excess*u_spill,a*keep);
            """,
        EffectKind.ColorReplace => """
            // Compare in 8-bit straight RGB so zero tolerance can match a pipette sample.
            vec3 source = roundEven(vec3(u_red, u_green, u_blue) * 255.0);
            vec3 sampled = roundEven(clamp(rgb, 0.0, 1.0) * 255.0);
            float difference = distance(sampled, source) / 441.672956;
            float edge = uAmount + u_softness;
            float coverage = edge > uAmount
                ? 1.0 - smoothstep(uAmount, edge, difference)
                : step(difference, uAmount);
            vec3 replacement = vec3(u_replacementRed, u_replacementGreen, u_replacementBlue);
            result = mix(original, premul(replacement, a), coverage);
            """,
        EffectKind.Transform => """
            vec2 pivot = vec2(u_pivotX,1.0-u_pivotY);
            vec2 position = vec2(u_x-.5,.5-u_y)*2.0;
            float aspect = iResolution.x/iResolution.y;
            float angle = (u_rotation-.5)*6.2831853;
            float c = cos(angle), s = sin(angle);
            vec2 scale = vec2(u_scaleX,u_scaleY)*2.0*pow(4.0,2.0*(uAmount-.5));
            if (u_travel > .5) {
                vec2 units = vec2(aspect,1.0);
                vec2 extent = inputExtent()*scale*units;
                vec2 rotated = (abs(c)*extent + abs(s)*extent.yx)/units;
                vec2 center = pivot + mat2(c,s,-s,c)*((inputCenter()-pivot)*scale*units)/units;
                // Zero keeps the authored position. Each end aligns the matching edge of the transformed bounds.
                position = mix(vec2(0), position*(rotated-1.0)*.5 + abs(position)*(.5-center), greaterThan(rotated,vec2(1.0)));
            }
            vec2 p = (vUv-pivot-position)*vec2(aspect,1.0);
            p = mat2(c,-s,s,c)*p;
            if (min(scale.x,scale.y) < .00001) result = vec4(0.0);
            else result = sampleAt(p/scale/vec2(aspect,1.0)+pivot);
            """,
        EffectKind.ShapeMask => """
            float aspect = iResolution.x/iResolution.y;
            vec2 p = (vUv-vec2(u_centerX,1.0-u_centerY))*vec2(aspect,1.0);
            float angle = (u_rotation-.5)*6.2831853;
            p = mat2(cos(angle),-sin(angle),sin(angle),cos(angle))*p;
            vec2 halfSize = vec2(u_width*aspect,u_height)*.5;
            float keep = 0.0;
            if (min(halfSize.x,halfSize.y) > .00001) {
                vec2 q = abs(p)-halfSize;
                float distanceToEdge = length(max(q,vec2(0.0)))+min(max(q.x,q.y),0.0);
                if (u_shape > .5) distanceToEdge = (length(p/halfSize)-1.0)*min(halfSize.x,halfSize.y);
                keep = u_softness < .00001 ? step(distanceToEdge,0.0) : 1.0-smoothstep(-u_softness,0.0,distanceToEdge);
            }
            if (u_invert > .5) keep = 1.0-keep;
            result = original*mix(1.0,keep,uAmount);
            """,
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    public static string Copy(bool es) => ShaderLibrary.Header(es) + """
        in vec2 vUv; out vec4 outputColor;
        uniform sampler2D uTexture; uniform float uOpacity;
        void main() { outputColor = texture(uTexture,vUv)*uOpacity; }
        """;
}
