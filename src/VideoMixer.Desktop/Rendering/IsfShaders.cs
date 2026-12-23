using System.Text;
using System.Text.RegularExpressions;
using VideoMixer.Core;

namespace VideoMixer.Desktop.Rendering;

internal static partial class IsfShaders
{
    [GeneratedRegex(@"\bgl_FragColor\b", RegexOptions.CultureInvariant)]
    private static partial Regex LegacyOutput();

    internal static string Fragment(IsfFilter filter)
    {
        var source = new StringBuilder("""
            in vec2 vUv;
            out vec4 outputColor;
            uniform sampler2D inputImage;
            uniform vec3 iResolution;
            uniform float iTime;
            uniform float iTimeDelta;
            uniform int iFrame;
            uniform float uAmount;
            uniform float uMix;
            #define RENDERSIZE iResolution.xy
            #define TIME iTime
            #define TIMEDELTA iTimeDelta
            #define FRAMEINDEX iFrame
            #define PASSINDEX 0
            #define isf_FragNormCoord vUv
            #define IMG_NORM_PIXEL(img, uv) fluxRead(img, uv)
            #define IMG_PIXEL(img, p) fluxRead(img, (p)/vec2(textureSize(img,0)))
            #define IMG_THIS_PIXEL(img) fluxRead(img, vUv)
            #define IMG_THIS_NORM_PIXEL(img) fluxRead(img, vUv)
            #define IMG_SIZE(img) vec2(textureSize(img,0))
            """);
        source.AppendLine();
        foreach (var input in filter.Inputs)
        {
            var type = input.Type switch
            {
                IsfInputType.Float => "float", IsfInputType.Bool => "bool", IsfInputType.Choice => "int", _ => "vec4"
            };
            source.Append("uniform ").Append(type).Append(' ').Append(input.Name).AppendLine(";");
        }
        source.AppendLine("""
            vec4 fluxRead(sampler2D image, vec2 uv) {
                vec4 pixel=texture(image,uv);
                return pixel.a>0.00001 ? vec4(pixel.rgb/pixel.a,pixel.a) : vec4(0.0);
            }
            vec4 fluxResult;
            #define main fluxFilter
            """);
        source.AppendLine(LegacyOutput().Replace(filter.FragmentBody,"fluxResult"));
        source.AppendLine("""
            #undef main
            void main() {
                vec4 original=texture(inputImage,vUv);
                fluxResult=fluxRead(inputImage,vUv);
                fluxFilter();
                vec4 filterColor=clamp(fluxResult,0.0,1.0);
                filterColor.rgb*=filterColor.a;
                outputColor=mix(original,filterColor,uAmount*uMix);
            }
            """);
        return source.ToString();
    }
}
