using Fluxelier.Core;

namespace Fluxelier.Desktop.Rendering;

// Original GLSL implementation. Standard mode definitions: W3C Compositing and Blending Level 1.
// Inputs are premultiplied RGBA; composition starts on an opaque black canvas.
internal static class BlendShaders
{
    public static string Fragment(bool es, BlendMode mode, bool preserveAlpha = false, bool placed = false, TransitionStyle? treated = null) => ShaderLibrary.Header(es) + """
        in vec2 vUv;
        out vec4 outputColor;
        uniform sampler2D uTexture;
        uniform sampler2D uBackdrop;
        uniform float uOpacity;
        """ + "\n" + Source(placed, treated, BlendCatalog.IsMatte(mode)) + "\n" +
        (BlendCatalog.IsMatte(mode) ? Matte(mode, preserveAlpha) : ColorBlend(mode, preserveAlpha));

    // Multiply the existing premultiplied picture, including its coverage on isolated
    // targets. Premultiplied RGB already includes the matte's own alpha.
    private static string Matte(BlendMode mode, bool preserveAlpha) => $$"""
        void main() {
            vec4 source=readSource();
            vec4 backdrop=texture(uBackdrop,vUv);
            float mask={{(mode == BlendMode.AlphaMatte ? "source.a" : "dot(source.rgb,vec3(.2126,.7152,.0722))")}};
            float coverage=mix(1.0,clamp(mask,0.0,1.0),uOpacity);
            outputColor={{(preserveAlpha ? "backdrop*coverage" : "vec4(backdrop.rgb*coverage,1.0)")}};
        }
        """;

    private static string ColorBlend(BlendMode mode, bool preserveAlpha) => """
        float dodge(float b, float s) { return b <= 0.0 ? 0.0 : s >= 1.0 ? 1.0 : min(1.0,b/(1.0-s)); }
        float burn(float b, float s) { return b >= 1.0 ? 1.0 : s <= 0.0 ? 0.0 : 1.0-min(1.0,(1.0-b)/s); }
        float hard(float b, float s) { return s <= .5 ? 2.0*b*s : 1.0-2.0*(1.0-b)*(1.0-s); }
        float soft(float b, float s) {
            float d = b <= .25 ? ((16.0*b-12.0)*b+4.0)*b : sqrt(b);
            return s <= .5 ? b-(1.0-2.0*s)*b*(1.0-b) : b+(2.0*s-1.0)*(d-b);
        }
        float vivid(float b, float s) { return s <= .5 ? burn(b,2.0*s) : dodge(b,2.0*s-1.0); }
        float pin(float b, float s) { return s <= .5 ? min(b,2.0*s) : max(b,2.0*s-1.0); }
        float divide(float b, float s) { return s <= 0.0 ? 1.0 : min(1.0,b/s); }
        float lum(vec3 c) { return dot(c,vec3(.3,.59,.11)); }
        float low(vec3 c) { return min(c.r,min(c.g,c.b)); }
        float high(vec3 c) { return max(c.r,max(c.g,c.b)); }
        vec3 setLum(vec3 c, float l) {
            c += l-lum(c);
            float n=low(c), x=high(c);
            if(n<0.0) c=l+(c-l)*l/max(l-n,.000001);
            if(x>1.0) c=l+(c-l)*(1.0-l)/max(x-l,.000001);
            return c;
        }
        vec3 setSat(vec3 c, float s) {
            float n=low(c), range=high(c)-n;
            return range>0.0 ? (c-n)*s/range : vec3(0.0);
        }
        vec3 blend(vec3 b, vec3 s) {
        """ + "\n" + Body(mode) + "\n" + """
        }
        """ + "\n" + Composite(preserveAlpha);

    private static string Source(bool placed, TransitionStyle? treated, bool matte) => treated is { } style ? $$"""
        uniform vec3 iResolution;
        uniform float uAmount;
        uniform float uSide;
        const int uStyle = {{(int)style}};
        {{TransitionShaders.Share}}
        {{TransitionShaders.Treatment(style)}}
        vec4 readSource() { return treated(uTexture, vUv, uSide); }
        """ : placed ? $$"""
        uniform vec4 uPlace;
        vec4 readSource() {
            vec2 point=(vUv-.5-uPlace.yz)/uPlace.x+.5;
            bool inside=all(greaterThanEqual(point,vec2(0.0))) && all(lessThan(point,vec2(1.0)));
            // A moving transition only modifies the part covered by its rectangle.
            return inside ? texture(uTexture,point) : vec4({{(matte ? "1.0" : "0.0")}});
        }
        """ : "vec4 readSource() { return texture(uTexture,vUv); }";

    private static string Composite(bool preserveAlpha) => preserveAlpha ? """
        void main() {
            vec4 source=readSource()*uOpacity;
            vec4 backdrop=texture(uBackdrop,vUv);
            vec3 s=source.a>0.0 ? clamp(source.rgb/source.a,0.0,1.0) : vec3(0.0);
            vec3 b=backdrop.a>0.0 ? clamp(backdrop.rgb/backdrop.a,0.0,1.0) : vec3(0.0);
            float alpha=source.a+backdrop.a*(1.0-source.a);
            vec3 color=source.rgb*(1.0-backdrop.a)+backdrop.rgb*(1.0-source.a)
                +source.a*backdrop.a*blend(b,s);
            outputColor=vec4(clamp(color,0.0,alpha),alpha);
        }
        """ : """
        void main() {
            vec4 source=readSource();
            vec3 backdrop=texture(uBackdrop,vUv).rgb;
            vec3 straight=source.a>0.0 ? clamp(source.rgb/source.a,0.0,1.0) : vec3(0.0);
            float alpha=clamp(source.a*uOpacity,0.0,1.0);
            outputColor=vec4(clamp(mix(backdrop,blend(backdrop,straight),alpha),0.0,1.0),1.0);
        }
        """;

    private static string Channels(string function, bool reverse = false) => reverse
        ? $"return vec3({function}(s.r,b.r),{function}(s.g,b.g),{function}(s.b,b.b));"
        : $"return vec3({function}(b.r,s.r),{function}(b.g,s.g),{function}(b.b,s.b));";
    private static string Body(BlendMode mode) => mode switch
    {
        BlendMode.Normal => "return s;",
        // Preserve the original additive mode: clamp after alpha-weighted addition.
        BlendMode.Add => "return b+s;",
        BlendMode.Multiply => "return b*s;",
        BlendMode.Screen => "return b+s-b*s;",
        BlendMode.Darken => "return min(b,s);",
        BlendMode.Lighten => "return max(b,s);",
        BlendMode.Overlay => Channels("hard", true),
        BlendMode.SoftLight => Channels("soft"),
        BlendMode.HardLight => Channels("hard"),
        BlendMode.ColorDodge => Channels("dodge"),
        BlendMode.ColorBurn => Channels("burn"),
        BlendMode.LinearBurn => "return max(vec3(0.0),b+s-1.0);",
        BlendMode.LinearLight => "return clamp(b+2.0*s-1.0,0.0,1.0);",
        BlendMode.VividLight => Channels("vivid"),
        BlendMode.PinLight => Channels("pin"),
        BlendMode.HardMix => "return step(vec3(.5),vec3(vivid(b.r,s.r),vivid(b.g,s.g),vivid(b.b,s.b)));",
        BlendMode.Difference => "return abs(b-s);",
        BlendMode.Exclusion => "return b+s-2.0*b*s;",
        BlendMode.Subtract => "return max(vec3(0.0),b-s);",
        BlendMode.Divide => Channels("divide"),
        BlendMode.Hue => "return setLum(setSat(s,high(b)-low(b)),lum(b));",
        BlendMode.Saturation => "return setLum(setSat(b,high(s)-low(s)),lum(b));",
        BlendMode.Color => "return setLum(s,lum(b));",
        BlendMode.Luminosity => "return setLum(b,lum(s));",
        _ => throw new ArgumentOutOfRangeException(nameof(mode))
    };
}
