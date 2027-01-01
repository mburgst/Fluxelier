using Fluxelier.Core;

namespace Fluxelier.Desktop.Rendering;

internal static class ShaderLibrary
{
    public static string Header(bool es) => es ? "#version 300 es\nprecision highp float;\nprecision highp int;\n" : "#version 330 core\n";
    public static string Vertex(bool es, bool zoom = false) => Header(es) +
        (zoom ? "uniform float uPreviewZoom;\nuniform vec2 uPreviewCenter;\n" : "") + $$"""
        out vec2 vUv;
        void main() {
            vec2 p = vec2((gl_VertexID << 1) & 2, gl_VertexID & 2);
            vUv = {{(zoom ? "uPreviewCenter + (p - vec2(0.5)) / uPreviewZoom" : "p")}};
            gl_Position = vec4(p * 2.0 - 1.0, 0.0, 1.0);
        }
        """;

    public static string Fragment(bool es, string body) => Header(es) + """
        in vec2 vUv;
        out vec4 outputColor;
        uniform vec3 iResolution;
        uniform float iTime;
        uniform float iTimeDelta;
        uniform float iFrameRate;
        uniform int iFrame;
        uniform vec4 iMouse;
        uniform sampler2D uTexture;
        uniform sampler2D iChannel0;
        uniform sampler2D iChannel1;
        uniform sampler2D iChannel2;
        uniform sampler2D iChannel3;
        uniform vec3 iChannelResolution[4];
        uniform float iChannelTime[4];
        """ + "\n" + body + "\n" + """
        void main() {
            vec4 color = vec4(0.0);
            mainImage(color, vUv * iResolution.xy);
            float alpha = clamp(color.a, 0.0, 1.0);
            outputColor = vec4(clamp(color.rgb, 0.0, 1.0) * alpha, alpha);
        }
        """;

    public static string Media => """
        void mainImage(out vec4 color, in vec2 fragCoord) {
            vec2 uv = fragCoord / iResolution.xy;
            color = texture(uTexture, vec2(uv.x, 1.0 - uv.y));
        }
        """;

    public const string SourceView = """
        uniform vec4 uSourceView;
        uniform int uSourceYCoCg, uSourceFine;
        vec2 sourceUv(vec2 uv) {
            return (vec2(uv.x, 1.0 - uv.y) - 0.5) * uSourceView.xy + uSourceView.zw;
        }
        // Hap Q keeps the brightness in alpha and two color differences that grow with the third value.
        vec4 sourceColor(sampler2D image, vec2 p) {
            vec4 color = texture(image, p);
            if (uSourceYCoCg == 0) return color;
            vec2 chroma = (color.xy - 128.0 / 255.0) / (color.z * 255.0 / 8.0 + 1.0);
            return vec4(color.w + chroma.x - chroma.y, color.w + chroma.y, color.w - chroma.x - chroma.y, 1.0);
        }
        vec4 readSource(sampler2D image, vec2 uv) {
            vec2 p = sourceUv(uv);
            vec2 across = dFdx(p) * 0.25, down = dFdy(p) * 0.25;
            if (any(lessThan(p, vec2(0))) || any(greaterThan(p, vec2(1)))) return vec4(0);
            if (uSourceFine == 0) return sourceColor(image, p);
            return (sourceColor(image, p - across - down) + sourceColor(image, p + across - down) +
                sourceColor(image, p - across + down) + sourceColor(image, p + across + down)) * 0.25;
        }
        """;
    public static string NativeMedia => SourceView + "\n" + """
        void mainImage(out vec4 color, in vec2 fragCoord) {
            color = readSource(uTexture, fragCoord / iResolution.xy);
        }
        """;

    public static string Present(bool es) => Header(es) + """
        in vec2 vUv;
        out vec4 outputColor;
        uniform sampler2D uTexture;
        uniform float uMaster;
        void main() { outputColor = vec4(texture(uTexture, vUv).rgb * uMaster, 1.0); }
        """;

    // Original demo generators. No third-party shader assets.
    public static string Generator(string name) => name switch
    {
        GeneratorCatalog.Text or GeneratorCatalog.Countdown or GeneratorCatalog.LowerThird => TitleShaders.Text,
        GeneratorCatalog.Color => TitleShaders.Color,
        GeneratorCatalog.Blank => "void mainImage(out vec4 color, in vec2 fragCoord) { color = vec4(0.0); }",
        GeneratorCatalog.HexTide => GalleryShaders.HexTide,
        GeneratorCatalog.Silk => GalleryShaders.Silk,
        GeneratorCatalog.LightFan => GalleryShaders.LightFan,
        GeneratorCatalog.Ridgeline => GalleryShaders.Ridgeline,
        GeneratorCatalog.Rosette => GalleryShaders.Rosette,
        GeneratorCatalog.InkFlow => GalleryShaders.InkFlow,
        GeneratorCatalog.NightDrive => StageGalleryShaders.NightDrive,
        GeneratorCatalog.SeaGlass => StageGalleryShaders.SeaGlass,
        GeneratorCatalog.ChromePool => StageGalleryShaders.ChromePool,
        GeneratorCatalog.PaperRain => StageGalleryShaders.PaperRain,
        GeneratorCatalog.SignalWeave => StageGalleryShaders.SignalWeave,
        GeneratorCatalog.StarFlight => StageGalleryShaders.StarFlight,
        GeneratorCatalog.MoonBay => MotionGalleryShaders.MoonBay,
        GeneratorCatalog.CubeWave => MotionGalleryShaders.CubeWave,
        GeneratorCatalog.Contours => MotionGalleryShaders.Contours,
        GeneratorCatalog.CoralMaze => MotionGalleryShaders.CoralMaze,
        GeneratorCatalog.BubbleRise => MotionGalleryShaders.BubbleRise,
        GeneratorCatalog.PulseBars => MotionGalleryShaders.PulseBars,
        GeneratorCatalog.Snowfall => MotionGalleryShaders.Snowfall,
        // Only previews draw this symbol. In the mix the clip shows the layers below it.
        GeneratorCatalog.LayersBelow => """
            float sheet(vec2 point, float height) {
                vec2 place = (point-vec2(0.0,height))*vec2(1.0,2.0);
                float distance = abs(place.x)+abs(place.y)-0.62;
                return 1.0-smoothstep(-0.006,0.006,distance);
            }
            void mainImage(out vec4 color, in vec2 fragCoord) {
                vec2 point = (fragCoord-0.5*iResolution.xy)/iResolution.y;
                vec3 picture = vec3(0.05,0.05,0.06);
                picture = mix(picture,vec3(0.22,0.25,0.30),sheet(point,-0.13));
                picture = mix(picture,vec3(0.34,0.40,0.48),sheet(point,-0.02));
                picture = mix(picture,vec3(0.90,0.67,0.36),sheet(point,0.09)*(0.55+0.45*step(0.5,fract((point.x+point.y)*9.0))));
                color = vec4(picture,1.0);
            }
            """,
        GeneratorCatalog.HudScanner => """
            uniform float uHudBeat;
            const float TAU = 6.2831853;
            float stroke(float distance, float width, float aa) {
                return 1.0-smoothstep(width,width+aa,distance);
            }
            void mainImage(out vec4 color, in vec2 fragCoord) {
                float shortEdge = min(iResolution.x,iResolution.y);
                vec2 p = (2.0*fragCoord-iResolution.xy)/shortEdge;
                float radius = length(p);
                float turns = radius > .00001 ? atan(p.y,p.x)/TAU : 0.0;
                float aa = max(2.0/shortEdge,fwidth(radius));
                float rings = .75*stroke(abs(radius-.58),.0014,aa)
                    + .49*stroke(abs(radius-.735),.0010,aa);
                float divisions = abs(fract(turns*48.0+.5)-.5);
                float ticks = stroke(divisions*TAU*radius/48.0,.0010,aa);
                float major = step(abs(fract(turns*12.0+.5)-.5),.05);
                ticks *= step(mix(.675,.645,major),radius)*step(radius,.719) * mix(.60,1.0,major);
                vec2 q = abs(p);
                float crosshair = .84*stroke(min(q.x,q.y),.002,aa)*
                    step(.019,max(q.x,q.y))*step(max(q.x,q.y),.072);
                float reticle = stroke(abs(radius-.46),.0012,aa)*step(.40,abs(fract(turns*4.0+.5)-.5));

                float phase = fract(uHudBeat);
                float sweep = fract(uHudBeat/8.0-turns+.5)-.5;
                float range = smoothstep(.08,.14,radius)*(1.0-smoothstep(.57,.61,radius));
                float arm = stroke(abs(sweep)*TAU*max(radius,.10),.002,aa)*range;
                float tail = .21*step(0.0,sweep)*(1.0-smoothstep(0.0,.078,sweep))*range;
                float pulse = stroke(abs(radius-mix(.595,.668,phase)),.0023,aa)*exp(-5.4*phase);
                float accent = clamp(arm+pulse,0.0,1.0);
                float alpha = min(1.0,rings+ticks+crosshair+reticle+tail+accent);
                color = vec4(mix(vec3(.12,.87,.79),vec3(1.0,.65,.31),accent),alpha);
            }
            """,
        "Tunnel" => """
            void mainImage(out vec4 color, in vec2 fragCoord) {
                vec2 p=(fragCoord*2.0-iResolution.xy)/iResolution.y;
                float r=max(length(p),.04), a=atan(p.y,p.x);
                float ring=pow(.5+.5*cos(8.0/r-iTime*3.0),7.0);
                vec3 tint=.5+.5*cos(a*2.0+vec3(0,2,4)+iTime*.3);
                color=vec4(tint*(.08+ring*.92)*smoothstep(.02,.2,r),1.0);
            }
            """,
        "Plasma" => """
            void mainImage(out vec4 color, in vec2 fragCoord) {
                vec2 p=fragCoord/iResolution.y*5.0;
                float v=sin(p.x+iTime)+sin(p.y-iTime*.7)+sin(length(p-vec2(3,2))*2.0-iTime);
                color=vec4(.5+.5*cos(v+vec3(0,2.1,4.2)),1.0);
            }
            """,
        "Orbit" => """
            void mainImage(out vec4 color, in vec2 fragCoord) {
                vec2 p=(fragCoord*2.0-iResolution.xy)/iResolution.y; vec3 light=vec3(0);
                for(int n=0;n<7;n++) {
                    float k=float(n), a=iTime*.5+k*6.2831853/7.0;
                    vec2 center=vec2(cos(a),sin(a))*(.42+.1*sin(iTime+k));
                    float glow=exp(-length(p-center)*17.0);
                    light+=glow*(.5+.5*cos(k+vec3(0,2,4)));
                }
                color=vec4(light,clamp(max(light.r,max(light.g,light.b)),0.0,1.0));
            }
            """,
        "Checker" => """
            void mainImage(out vec4 color, in vec2 fragCoord) {
                vec2 p=(fragCoord-iResolution.xy*.5)/iResolution.y;
                float a=iTime*.1; p=mat2(cos(a),-sin(a),sin(a),cos(a))*p*12.0;
                float tile=mod(floor(p.x+iTime*.4)+floor(p.y),2.0);
                color=vec4(mix(vec3(.04,.08,.17),vec3(.98,.48,.15),tile),1.0);
            }
            """,
        "Rings" => """
            void mainImage(out vec4 color, in vec2 fragCoord) {
                vec2 p = (fragCoord * 2.0 - iResolution.xy) / iResolution.y;
                float r = length(p + vec2(sin(iTime*.3)*.3, 0.0));
                float ring = pow(.5+.5*cos(r*23.0-iTime*2.0), 14.0);
                vec3 rgb = mix(vec3(.05,.6,.72),vec3(1.,.24,.48),r*.6);
                color = vec4(rgb,ring*.8);
            }
            """,
        "Prism" => """
            void mainImage(out vec4 color, in vec2 fragCoord) {
                vec2 p = (fragCoord*2.0-iResolution.xy)/iResolution.y;
                float a = atan(p.y,p.x)+iTime*.16;
                float v = .5+.5*sin(a*6.0+length(p)*8.0-iTime);
                vec3 rgb = .5+.5*cos(vec3(0.,2.,4.)+v*4.0+iTime*.2);
                color = vec4(rgb*.85,1.0);
            }
            """,
        "Grid" => """
            void mainImage(out vec4 color, in vec2 fragCoord) {
                vec2 p = fragCoord/iResolution.y*12.0+vec2(iTime*.2,-iTime*.15);
                vec2 d = abs(fract(p)-.5);
                float g = smoothstep(.44,.49,max(d.x,d.y));
                vec3 rgb = mix(vec3(.1,.8,.68),vec3(.3,.4,1.),.5+.5*sin(iTime*.3));
                color = vec4(rgb,g*.75);
            }
            """,
        _ => """
            void mainImage(out vec4 color, in vec2 fragCoord) {
                vec2 uv = fragCoord/iResolution.xy;
                float t = iTime*.22;
                float wave = sin(uv.x*5.0+t)+sin(uv.y*7.0-t)+sin((uv.x+uv.y)*4.0+t*.7);
                vec3 a = vec3(.015,.04,.11);
                vec3 b = vec3(.02,.8,.65);
                vec3 c = vec3(.48,.16,.85);
                float ribbon = exp(-pow((uv.y-.5)*3.0+wave*.35,2.0));
                vec3 rgb = mix(a,mix(b,c,.5+.5*sin(uv.x*4.0+t)),ribbon*.85);
                color = vec4(rgb,1.0);
            }
            """
    };
}
