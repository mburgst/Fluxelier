namespace Fluxelier.Desktop.Rendering;

// Clip time drives these single-pass generators. ShaderLibrary.Fragment premultiplies the result.
internal static class MotionGalleryShaders
{
    internal const string MoonBay = """
        void mainImage(out vec4 color, in vec2 fragCoord) {
            float size = min(iResolution.x, iResolution.y);
            vec2 p = (fragCoord - .5*iResolution.xy)/size;
            float t = iTime;
            float aa = 1.0/size;
            p.y += .035;
            p.x -= .062*sin(t*.15);
            float r = length(p - vec2(.0,.224));
            vec3 gold = vec3(1.0,.62,.22);
            vec3 sky = mix(vec3(.18,.37,.57),vec3(.02,.035,.15),smoothstep(.0,.49,p.y));
            sky += gold*(.31*exp(-16.0*max(.0,p.y)) + .49*exp(-8.0*abs(r-.14)));
            vec2 stars = p*27.0;
            float seed = fract(dot(fract(floor(stars)*vec2(.3281,.6859)),vec2(57.21,23.44)));
            float spark = 1.0-smoothstep(.018,.069+11.0*aa,length(fract(stars)-(.15+.7*fract(seed*vec2(7.0,13.3)))));
            sky += vec3(.79,.88,1.0)*spark*step(.77,seed)*(.74+.26*sin(t*1.8+seed*57.0));
            vec3 moon = mix(gold,vec3(1.0,.98,.79),smoothstep(.07,.34,p.y));
            sky = mix(sky,moon,1.0-smoothstep(.137-aa,.137+aa,r));

            // Two headlands frame the bright gap at the horizon.
            float land = .086*smoothstep(.14,.81,abs(p.x));
            land *= .92+.22*sin(21.0*p.x)+.115*sin(42.0*p.x+.42)+.074*sin(85.0*p.x);
            sky = mix(sky,vec3(.031,.085,.20),smoothstep(-aa,aa,land-p.y));
            sky = mix(sky,vec3(.016,.039,.115),smoothstep(-aa,aa,.7*land-.018*sin(19.0*p.x)-p.y));

            // Long, broken highlights broaden towards the foreground.
            float depth = max(.0,-p.y);
            float wave = 195.0*depth/(.68+depth) - 2.0*t;
            float offset = .088*sin(4.21*wave+1.6*t)+.038*sin(7.3*wave+t);
            float surface = sin(wave+1.53*sin(13.0*p.x+.34*wave+t))
                          + .53*sin(41.0*p.x-1.92*wave+.8*t);
            float ray = exp(-abs(p.x+offset)/(.116+.31*depth));
            float glitter = smoothstep(.44,.77,ray+.31*surface);
            vec3 water = mix(vec3(.029,.20,.34),vec3(.012,.024,.10),smoothstep(.0,.45,depth));
            water += vec3(.03,.24,.31)*smoothstep(.57,1.45,surface);
            water += gold*ray*.29 + mix(gold,vec3(1.0,.94,.71),ray)*glitter;
            color = vec4(mix(water,sky,smoothstep(-aa,aa,p.y)),1.0);
        }
        """;

    internal const string CubeWave = """
        void mainImage(out vec4 color, in vec2 fragCoord) {
            float size = min(iResolution.x,iResolution.y);
            vec2 p = 8.0*(fragCoord-.5*iResolution.xy)/size;
            float t = iTime;
            float aa = 8.0/size;
            vec3 rgb = vec3(.012,.015,.072);
            // Diamond bases occupy alternating columns in half-height rows. At most six
            // rows reach the pixel, so the first hit from the foreground is the visible tower.
            for (int i=0; i<6; i++) {
                float row = floor(2.0*p.y)-4.0+float(i);
                vec2 id = vec2(floor(p.x)+mod(row-floor(p.x),2.0),.5*row);
                vec2 q = p-id;
                float crest = .5+.5*cos(.94*length(id*vec2(1.0,1.53))-1.81*t+.7*sin(.52*id.x+t*.37));
                float h = .09+1.36*crest;
                float halfTop = .5*(1.0-abs(q.x));
                if (q.y < -halfTop || q.y > h+halfTop) continue;
                vec3 top = mix(vec3(.18,.11,.63),vec3(.12,.99,.92),smoothstep(.0,.65,crest));
                top = mix(top,vec3(1.0,.31,.54),smoothstep(.61,.96,crest));
                top += vec3(.025,.24,.075)*smoothstep(.93,1.0,crest);
                float rise = q.y+halfTop;
                vec3 side = top*mix(vec3(.21,.17,.42),vec3(.61,.57,.77),step(.0,q.x));
                side *= .57+.43*clamp(rise/h,.0,1.0);
                float face = smoothstep(-aa,aa,rise-h);
                rgb = mix(side,top,face);
                float seam = min(abs(rise-h),h+halfTop-q.y);
                rgb *= .48+.52*smoothstep(.0,.013+aa,seam);
                break;
            }
            color = vec4(rgb,1.0);
        }
        """;

    internal const string Contours = """
        void mainImage(out vec4 color, in vec2 fragCoord) {
            vec2 p = (fragCoord-.5*iResolution.xy)/min(iResolution.x,iResolution.y);
            float t = .32*iTime;
            vec2 q = 6.7*p+vec2(.47*t,.19*t);
            q += .78*vec2(sin(1.31*q.y+t),cos(1.12*q.x-.71*t));
            float land = 3.5*sin(q.x)+2.25*cos(1.17*q.y)+1.4*cos(q.x+q.y+t);
            land += .73*sin(2.14*q.x-1.57*q.y-.81*t);
            float aa = max(.01,.56*fwidth(land));
            float minor = abs(fract(land+.5)-.5);
            float major = abs(fract(land*.25+.5)-.5)*4.0;
            vec3 jade = vec3(.08,.84,.64);
            vec3 base = mix(vec3(.011,.029,.114),vec3(.018,.32,.32),smoothstep(-7.0,6.0,land));
            base += vec3(.035,.022,.018)*fract(floor(land)*.5);
            float thin = (1.0-smoothstep(.008,.045+aa,minor))*(1.0-smoothstep(.24,.57,aa));
            float bold = 1.0-smoothstep(.031,.084+aa,major);
            vec3 rgb = mix(base,jade,thin*.81);
            rgb = mix(rgb,vec3(1.0,.73,.28),bold);
            color = vec4(rgb+vec3(.18,.094,.035)*exp(-9.0*major),1.0);
        }
        """;

    internal const string CoralMaze = """
        void mainImage(out vec4 color, in vec2 fragCoord) {
            float size = min(iResolution.x,iResolution.y);
            float t = iTime;
            float scale = 5.17+.54*sin(t*.38);
            float aa = .72*scale/size;
            vec2 p = scale*(fragCoord-.5*iResolution.xy)/size+vec2(.41*t,.57*sin(t*.58));
            vec2 id = floor(p);
            vec2 q = fract(p);
            float flip = fract(dot(fract(id*vec2(.5473,.3471)),vec2(21.37,36.57)));
            if (flip > .5) q.x = 1.0-q.x;
            // Each arc meets the next tile at a right angle, with a matching stripe pattern.
            vec2 d = q.x+q.y < 1.0 ? q : 1.0-q;
            float band = abs(length(d)-.5);
            vec3 ink = vec3(.016,.134,.153);
            vec3 coral = vec3(.98,.26,.23);
            vec3 cream = vec3(1.0,.91,.67);
            vec3 rgb = mix(coral,ink,smoothstep(.209-aa,.209+aa,band));
            rgb = mix(rgb,cream,1.0-smoothstep(.076-aa,.076+aa,band));
            rgb = mix(rgb,ink,(1.0-smoothstep(.012-aa,.012+aa,band))*.91);
            rgb = mix(rgb,cream,(1.0-smoothstep(.014-aa,.014+aa,abs(band-.266)))*.85);
            float bead = 1.0-smoothstep(.076-aa,.076+aa,length(q-.5));
            color = vec4(mix(rgb,cream,bead),1.0);
        }
        """;

    // The moving cells each carry one shape. Accumulate depth planes as associated color,
    // then return straight color to the same fragment wrapper as the opaque generators.
    private const string Particles = """
        vec2 particleSeed(vec2 id) {
            vec2 k = fract(id*vec2(.4371,.7293)+id.yx*vec2(.2197,.4131));
            return fract(k*vec2(36.79,73.43)+k.x*k.y*31.86);
        }
        vec4 straightColor(vec4 c) {
            return vec4(c.rgb/max(c.a,.0001),c.a);
        }
        """;

    internal const string BubbleRise = Particles + "\n" + """
        vec4 bubble(vec2 p, float depth, float t, float aa) {
            p.y -= t*(.42+.1*depth);
            p.x += .13*sin(1.7*p.y+t*.87)+.72*depth;
            vec2 seed = particleSeed(floor(p));
            vec2 q = fract(p)-.5-.32*(seed-.5);
            float radius = .14+.148*fract(3.21*seed.x+1.4*seed.y);
            q /= radius;
            float dist = length(q);
            float edge = min(.27,aa/radius);
            float mask = 1.0-smoothstep(1.0-edge,1.0+edge,dist);
            float film = 6.3*seed.y + 3.8*q.y + q.x*1.6 + 6.0*dist*dist + t;
            vec3 tint = .65+.35*cos(film+vec3(.0,2.1,4.2));
            float rim = smoothstep(.60,1.0,dist);
            vec2 glint = q-vec2(-.45,.54);
            float arc = exp(-8.0*dot(glint,glint)-97.0*(dist-.73)*(dist-.73));
            float pin = 1.0-smoothstep(.04,.097+edge,length(q-vec2(.34,-.67)));
            float alpha = mask*min(1.0,.065+.89*rim+.8*arc+.87*pin);
            vec3 rgb = mix(tint,vec3(1.0),min(1.0,arc+pin));
            return vec4(rgb*alpha,alpha);
        }
        void mainImage(out vec4 color, in vec2 fragCoord) {
            float size = min(iResolution.x,iResolution.y);
            vec2 p = (fragCoord-.5*iResolution.xy)/size;
            vec4 farPlane = .73*bubble(5.5*p,0.0,iTime,5.5/size);
            vec4 nearPlane = bubble(2.58*p,1.0,iTime,2.58/size);
            color = straightColor(nearPlane+farPlane*(1.0-nearPlane.a));
        }
        """;

    internal const string PulseBars = """
        void mainImage(out vec4 color, in vec2 fragCoord) {
            vec2 uv = fragCoord/iResolution.xy;
            float t = iTime;
            float x = 35.0*uv.x;
            float i = floor(x);
            float wave = .48+.26*cos(.47*i-2.95*t)+.18*cos(.92*i+4.73*t)+.085*sin(7.46*t-2.52*i);
            float h = floor(2.0+14.0*wave);
            float y = abs(uv.y-.5)*38.0;
            float cell = abs(fract(y)-.5);
            vec2 aa = vec2(21.0,19.0)/iResolution.xy;
            float bars = 1.0-smoothstep(.38-aa.x,.38+aa.x,abs(fract(x)-.5));
            float slices = 1.0-smoothstep(.41-aa.y,.41+aa.y,cell);
            float body = 1.0-smoothstep(h-aa.y,h+aa.y,y);
            float peak = 1.0-smoothstep(.44-aa.y,.44+aa.y,abs(y-h-1.5));
            vec3 tint = mix(vec3(.05,.95,1.0),vec3(.52,.25,1.0),smoothstep(.0,18.0,i));
            tint = mix(tint,vec3(1.0,.106,.53),smoothstep(18.0,34.0,i));
            tint = mix(tint,vec3(1.0,.87,.96),.39*smoothstep(.1,15.0,y)+.49*peak);
            float glow = (1.0-smoothstep(h-.7,h+.94,y))*.158;
            color = vec4(tint,glow+(1.0-glow)*bars*max(body*slices,peak));
        }
        """;

    internal const string Snowfall = Particles + "\n" + """
        float flake(vec2 p, float depth, float aa) {
            float t = iTime;
            p += vec2(.23*sin(.85*t+.95*depth)+depth*4.4,t*(.48+.12*depth));
            vec2 seed = particleSeed(floor(p));
            vec2 q = fract(p)-.5-.36*(seed-.5);
            float angle = t*(seed.x-.5)*2.65+seed.y*6.28;
            float c = cos(angle), s = sin(angle);
            q = abs(mat2(c,s,-s,c)*q);
            // Fold the first quadrant onto the nearest of the six crystal arms.
            if (q.y > .57735*q.x)
                q = abs(vec2(dot(q,vec2(.5,.866025)),dot(q,vec2(-.866025,.5))));
            float radius = .145+.132*seed.y;
            float spine = max(q.y,q.x-radius);
            float offset = q.x-q.y*.7;
            float fork = min(abs(offset-.36*radius),abs(offset-.64*radius));
            float branches = max(.81*fork,q.y-.24*radius);
            float width = .009+.033*radius;
            return 1.0-smoothstep(width-aa,width+aa,min(spine,branches));
        }
        void mainImage(out vec4 color, in vec2 fragCoord) {
            float size = min(iResolution.x,iResolution.y);
            vec2 p = (fragCoord-.5*iResolution.xy)/size;
            float farLayer = flake(8.7*p,0.0,5.6/size)*.52;
            float middle = flake(5.2*p,1.0,3.54/size)*.84;
            float front = flake(2.71*p,2.0,1.9/size);
            vec4 flakes = vec4(.22,.62,1.0,1.0)*farLayer;
            flakes = mix(flakes,vec4(.54,.89,1.0,1.0),middle);
            color = straightColor(mix(flakes,vec4(.99,.996,1.0,1.0),front));
        }
        """;
}
