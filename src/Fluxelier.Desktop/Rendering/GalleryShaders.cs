namespace Fluxelier.Desktop.Rendering;

// Original procedural pictures. Each reads only the clip clock and dimensions. ShaderLibrary.Fragment
// converts straight RGB and coverage to premultiplied output, including for generator posters.
internal static class GalleryShaders
{
    internal const string HexTide = """
        void mainImage(out vec4 color, in vec2 fragCoord) {
            vec2 p = (fragCoord - .5 * iResolution.xy) * (8.0 / iResolution.y);
            // The nearest point of two staggered rectangular lattices owns a regular hexagon.
            vec2 period = vec2(1.0, 1.7320508);
            vec2 a = mod(p + .5 * period, period) - .5 * period;
            vec2 b = mod(p, period) - .5 * period;
            vec2 v = dot(a,a) < dot(b,b) ? a : b;
            vec2 tile = p - v;
            vec2 d = abs(v);
            float edge = max(d.x, dot(d, vec2(.5,.8660254)));
            float aa = 5.0 / iResolution.y;
            float plate = 1.0 - smoothstep(.47-aa,.47+aa,edge);
            float rim = smoothstep(.417-aa,.445+aa,edge);
            float phase = .76*tile.x + .39*tile.y + 1.55*sin(tile.y*.81 - iTime*.43);
            float wave = .5 + .5*cos(phase - iTime*1.17);
            float glint = smoothstep(.81,1.0,wave);
            vec3 enamel = mix(vec3(.016,.09,.16), vec3(.025,.75,.66), wave);
            enamel = mix(enamel, vec3(1.0,.62,.18), glint);
            float face = .79 + dot(v,vec2(-.26,.38)) + .11*sign(v.y)*step(d.x,edge-.0001);
            vec3 trim = mix(vec3(.05,.33,.32),vec3(1.0,.95,.66),wave*wave);
            color = vec4(mix(vec3(.018,.029,.063),mix(face*enamel,trim,rim),plate),1.0);
        }
        """;

    internal const string Silk = """
        void mainImage(out vec4 color, in vec2 fragCoord) {
            vec2 p = (fragCoord - .5*iResolution.xy)/iResolution.y;
            float t = iTime*.41;
            float crossFold = sin(3.4*p.x - 2.8*p.y + t);
            float drape = p.y + .21*sin(4.0*p.x + .78*cos(3.0*p.y-t) - t) + .11*crossFold;
            float thread = 14.0*drape + 2.2*sin(2.4*p.x + t) + 1.6*t;
            float sheen = .5 + .5*cos(thread + .45*sin(thread+2.0*p.x));
            float highlight = sheen*sheen;
            highlight *= highlight;
            highlight *= highlight;
            vec3 shadow = mix(vec3(.045,.018,.17),vec3(.32,.021,.22),.5+.5*crossFold);
            vec3 dye = mix(vec3(.3,.17,.98),vec3(1.0,.19,.41),.5+.5*sin(p.x*3.1-drape*4.0+t));
            vec3 satin = mix(shadow,dye,sheen*sheen);
            satin = mix(satin, vec3(1.0,.85,.85), .68*highlight*highlight);
            color = vec4(satin * (.88+.12*cos(5.5*drape+crossFold)),1.0);
        }
        """;

    // Overlapping beams share one coverage value. Empty gaps remain transparent on the layer below.
    internal const string LightFan = """
        float fanLight(vec2 p, float swing, float spread, float aa) {
            float depth = max(.01,p.y);
            float width = .008 + .045*depth;
            float stepX = spread*depth;
            float dx = p.x - swing*depth;
            float lamp = clamp(floor(dx/stepX + .5),-3.0,3.0);
            float offset = abs(dx - stepX*lamp);
            float shaft = 1.0 - smoothstep(.25*width,width+aa,offset);
            float halo = 1.0 - smoothstep(0.0,2.1*width+aa,offset);
            float focus = 1.0 - smoothstep(0.0,.054,length(p));
            float range = smoothstep(-.012,.025,p.y)*(1.0-smoothstep(.15,1.16,p.y));
            return focus + range*(.72*shaft + .27*halo);
        }
        void mainImage(out vec4 color, in vec2 fragCoord) {
            vec2 p = (fragCoord - .5*iResolution.xy)/iResolution.y;
            p.y = .43-p.y;
            float span = min(.49, .28*iResolution.x/iResolution.y);
            float aa = 1.0/iResolution.y;
            float pan = .25*sin(iTime*.72);
            float cyan = fanLight(vec2(p.x+span,p.y),span+.13+pan,.235+.04*cos(iTime*.42),aa);
            float peach = fanLight(vec2(span-p.x,p.y),span+.13-pan,.235-.04*cos(iTime*.42),aa);
            vec3 glow = cyan*vec3(.08,.84,1.0) + peach*vec3(1.0,.36,.19);
            color = vec4(glow/max(.001,max(cyan,peach)), min(1.0,cyan+peach));
        }
        """;

    internal const string Ridgeline = """
        float ridgeHeight(float x) {
            return .062*sin(6.7*x) + .048*abs(sin(14.1*x+.7))
                 + .021*sin(31.0*x+1.4) + .009*cos(64.0*x) + .004*sin(142.0*x);
        }
        void mainImage(out vec4 color, in vec2 fragCoord) {
            vec2 p = (fragCoord - .5*iResolution.xy)/iResolution.y;
            float aa = 1.0/iResolution.y;
            float t = iTime*.06;
            vec2 fromSun = p-vec2(.11*sin(t),.11+.045*cos(t));
            float r = length(fromSun);
            float disc = 1.0-smoothstep(.16-aa,.16+aa,r);
            vec3 sky = mix(vec3(.99,.31,.16),vec3(.105,.055,.32),smoothstep(.0,.54,p.y));
            sky += vec3(.67,.34,.16)*exp(-4.2*r);
            vec3 rgb = mix(sky,vec3(1.0,.92,.63),disc);
            vec3 fog = vec3(.95,.43,.48);
            for (int i=0; i<5; ++i) {
                float k = float(i);
                float x = p.x*(.72+.05*k) + 2.6*k + t*(.14+.09*k*k);
                float h = ridgeHeight(x) - .085*k - .026;
                float air = .52*(1.0-k*.25) + .28*smoothstep(0.0,.19,h-p.y);
                vec3 rock = mix(vec3(.03,.055,.15),fog,air);
                rgb = mix(rgb,rock,1.0-smoothstep(h-aa,h+aa,p.y));
            }
            color = vec4(rgb,1.0);
        }
        """;

    internal const string Rosette = """
        void mainImage(out vec4 color, in vec2 fragCoord) {
            float unit = min(iResolution.x,iResolution.y);
            vec2 p = (fragCoord - .5*iResolution.xy)/unit;
            float radius = length(p);
            float turn = abs(p.x)<.000001 ? sign(p.y)*1.5707963 : atan(p.y,p.x);
            float t = iTime*.36;
            float lobes = cos(turn*8.0-2.0*t);
            float lace = sin(turn*5.0+3.0*t);
            float aa = 1.0/unit;
            vec2 strands = vec2(0.0);
            for (int i=0; i<6; ++i) {
                float k = float(i);
                float band = .146 + k*.036;
                float a = abs(radius - (band+.09*lobes+.03*sin(t+k*.8)));
                float b = abs(radius - (band+.071*lace+.024*cos(2.0*t-k*.65)));
                strands += 1.0 - smoothstep(vec2(.002),vec2(.005+aa),vec2(a,b));
            }
            vec3 gold = vec3(1.0,.65,.15);
            vec3 ice = vec3(.32,.94,1.0);
            float alpha = min(1.0,strands.x+strands.y);
            color = vec4((gold*strands.x+ice*strands.y)/max(.001,alpha),alpha);
        }
        """;

    internal const string InkFlow = """
        void mainImage(out vec4 color, in vec2 fragCoord) {
            vec2 p = (fragCoord - .5*iResolution.xy)/iResolution.y;
            float t = iTime*.29;
            vec2 q = p*3.0;
            // Each shear follows the preceding one to curl long veins into the blue ground.
            for (int i=0; i<4; ++i) {
                float k = float(i);
                q.x += .86*sin(q.y*1.24 + t + k);
                q.y += .68*cos(q.x*1.35 - .76*t - k);
            }
            float field = .63*sin(q.x+q.y*.63+t)+.37*cos(q.x*1.68-q.y);
            float vein = abs(fract(3.2*field)-.5);
            float ink = smoothstep(-.82,.54,field);
            vec3 sea = mix(vec3(.008,.04,.16),vec3(.075,.59,.78),ink);
            vec3 rust = mix(vec3(.64,.19,.08),vec3(1.0,.80,.36),smoothstep(.55,.95,field));
            vec3 rgb = mix(sea,rust,smoothstep(.35,.52,field));
            float pen = 1.0-smoothstep(.012,.065+min(.19,fwidth(field)),vein);
            color = vec4(mix(rgb,vec3(.97,.91,.72),pen*.63),1.0);
        }
        """;
}
