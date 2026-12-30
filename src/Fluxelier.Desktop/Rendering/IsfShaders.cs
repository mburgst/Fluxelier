using System.Text;
using System.Text.RegularExpressions;
using Fluxelier.Core;

namespace Fluxelier.Desktop.Rendering;

internal static partial class IsfShaders
{
    [GeneratedRegex(@"\bgl_FragColor\b|\bgl_FragData\s*\[\s*0\s*\]", RegexOptions.CultureInvariant)]
    private static partial Regex LegacyOutput();
    [GeneratedRegex(@"\bgl_Position\b", RegexOptions.CultureInvariant)]
    private static partial Regex Position();

    [GeneratedRegex(@"^[ \t]*(?:(?:highp|mediump|lowp)[ \t]+)?(?:float|int|bool|[ib]?vec[234]|mat[234])\s+(\w+)\s*\(", RegexOptions.CultureInvariant | RegexOptions.Multiline)]
    private static partial Regex Declared();

    // GLSL ES does not let a shader declare these again, but desktop GLSL does. So a shader's own ones get another name.
    private static readonly HashSet<string> BuiltIn = ["abs", "acos", "acosh", "all", "any", "asin", "asinh", "atan", "atanh", "ceil", "clamp", "cos", "cosh", "cross",
        "degrees", "determinant", "distance", "dot", "equal", "exp", "exp2", "floor", "fract", "inverse", "inversesqrt", "isinf", "isnan", "length", "log", "log2", "max", "min",
        "mix", "mod", "modf", "normalize", "not", "outerProduct", "pow", "radians", "reflect", "refract", "round", "roundEven", "sign", "sin", "sinh", "smoothstep", "sqrt", "step",
        "tan", "tanh", "texture", "transpose", "trunc"];

    /// <summary>The code of a shader between lines that rename its own versions of known functions.</summary>
    private static void AddBody(StringBuilder source, string body)
    {
        // Some shaders already keep theirs away from GLSL ES.
        bool Guarded(int place) => body.LastIndexOf("#ifndef GL_ES", place, StringComparison.Ordinal) is >= 0 and var start && body.IndexOf("#endif", start, place - start, StringComparison.Ordinal) < 0;
        var own = Declared().Matches(body).Where(match => BuiltIn.Contains(match.Groups[1].Value) && !Guarded(match.Index)).Select(match => match.Groups[1].Value).Distinct().ToArray();
        foreach (var name in own) source.Append("#define ").Append(name).Append(" flux_").AppendLine(name);
        source.AppendLine(body);
        foreach (var name in own) source.Append("#undef ").AppendLine(name);
    }

    private const string Globals = """
        uniform vec3 iResolution;
        uniform float iTime;
        uniform float iTimeDelta;
        uniform int iFrame;
        #define RENDERSIZE iResolution.xy
        #define TIME iTime
        #define TIMEDELTA iTimeDelta
        #define FRAMEINDEX iFrame
        #define PASSINDEX 0
        #define DATE vec4(2000.0, 1.0, 1.0, iTime)
        #define isf_FragNormCoord vUv
        #define vv_FragNormCoord vUv
        #define texture2D texture
        """;

    private static void AddInputs(StringBuilder source, IsfFilter filter)
    {
        foreach (var input in filter.Inputs)
        {
            var type = input.Type switch
            {
                IsfInputType.Float => "float", IsfInputType.Bool => "bool", IsfInputType.Choice => "int", IsfInputType.Point => "vec2", _ => "vec4"
            };
            source.Append("uniform ").Append(type).Append(' ').Append(input.Name).AppendLine(";");
        }
    }

    internal static string Fragment(IsfFilter filter)
    {
        var source = new StringBuilder().AppendLine(BlendShaders.EffectMix);
        source.AppendLine("in vec2 vUv;\nout vec4 outputColor;\nuniform sampler2D fluxImage;\nuniform float uAmount;\nuniform float uMix;").AppendLine(Globals);
        if (filter.NeedsImage) source.AppendLine("#define inputImage fluxImage");
        AddInputs(source, filter);
        source.AppendLine("""
            vec4 fluxRead(sampler2D image, vec2 uv) {
                vec4 pixel=texture(image,uv);
                return pixel.a>0.00001 ? vec4(pixel.rgb/pixel.a,pixel.a) : vec4(0.0);
            }
            #define IMG_NORM_PIXEL(img, uv) fluxRead(img, uv)
            #define IMG_PIXEL(img, p) fluxRead(img, (p)/vec2(textureSize(img,0)))
            #define IMG_THIS_PIXEL(img) fluxRead(img, vUv)
            #define IMG_THIS_NORM_PIXEL(img) fluxRead(img, vUv)
            #define IMG_SIZE(img) vec2(textureSize(img,0))
            #define varying in
            vec4 fluxResult;
            #define main fluxFilter
            """);
        AddBody(source, LegacyOutput().Replace(filter.FragmentBody,"fluxResult"));
        source.Append("""

            #undef main
            void main() {
                vec4 original=texture(fluxImage,vUv);

            """).AppendLine(filter.NeedsImage ? "    fluxResult=fluxRead(fluxImage,vUv);" : "    fluxResult=vec4(0.0);").AppendLine("""
                fluxFilter();
                vec4 filterColor=clamp(fluxResult,0.0,1.0);
                filterColor.rgb*=filterColor.a;
                outputColor=fluxMix(original,filterColor,uAmount*uMix);
            }
            """);
        return source.ToString();
    }

    /// <summary>The place of the picture stays ours. What the shader computes for its fragments comes from its own code.</summary>
    internal static string? Vertex(IsfFilter filter)
    {
        if (filter.Vertex is not { } body) return null;
        var source = new StringBuilder("out vec2 vUv;\n").AppendLine(Globals);
        AddInputs(source, filter);
        source.AppendLine("""
            vec4 fluxPosition;
            void isf_vertShaderInit() { }
            void vv_vertShaderInit() { }
            #define varying out
            #define main fluxPrepare
            """);
        AddBody(source, Position().Replace(body, "fluxPosition"));
        source.AppendLine("""

            #undef main
            void main() {
                vUv = vec2((gl_VertexID << 1) & 2, gl_VertexID & 2);
                gl_Position = vec4(vUv * 2.0 - 1.0, 0.0, 1.0);
                fluxPosition = gl_Position;
                fluxPrepare();
            }
            """);
        return source.ToString();
    }
}
