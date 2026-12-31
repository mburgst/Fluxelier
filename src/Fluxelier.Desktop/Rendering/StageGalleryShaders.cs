namespace Fluxelier.Desktop.Rendering;

// These pictures use only clip time and frame dimensions. The fragment wrapper premultiplies the result.
internal static class StageGalleryShaders
{
    internal const string NightDrive = """
        void mainImage(out vec4 color, in vec2 fragCoord) {
            float size = min(iResolution.x, iResolution.y);
            vec2 p = (fragCoord - .5*iResolution.xy)/size;
            float aa = 1.0/size;
            float t = iTime;
            float radius = length(p - vec2(0.0, .156));
            vec3 sky = mix(vec3(.69,.047,.39), vec3(.022,.016,.147), smoothstep(.01,.44,p.y));
            sky += vec3(.79,.22,.11)*exp(-6.0*radius);
            vec2 stars = p*31.0;
            float seed = fract(dot(fract(floor(stars)*vec2(.3543,.1654)), vec2(45.46,63.74)));
            float spark = 1.0 - smoothstep(.012,.065+18.0*aa,length(fract(stars)-(.15+.7*fract(seed*vec2(4.0,15.0)))));
            sky += vec3(.50,.81,1.0)*spark*step(.74,seed)*(.74+.26*cos(seed*60.0+t*2.7));

            float cut = smoothstep(.11,.29,p.y);
            float stripe = abs(fract(38.0*p.y)-.5);
            float rays = 1.0-smoothstep(.22+.39*cut,.22+.39*cut+aa*35.0,stripe);
            vec3 sunset = mix(vec3(1.0,.084,.48),vec3(1.0,.92,.35),smoothstep(.0,.32,p.y));
            sky = mix(sky,sunset,rays*(1.0-smoothstep(.196-aa,.196+aa,radius)));

            // Project the road from a fixed horizon. Fade the grid as the rows get closer than a pixel.
            float depth = max(.001,-p.y);
            float lane = p.x/depth;
            float travel = .64/depth - 2.75*t;
            float vertical = abs(fract(lane+.5)-.5)*depth;
            float horizontal = abs(fract(travel+.5)-.5)*depth*depth/.64;
            float resolved = smoothstep(2.0*aa,7.0*aa,depth*depth/.64);
            float grid = min(vertical,mix(1.0,horizontal,resolved));
            vec3 road = vec3(.023,.017,.106);
            road += vec3(.54,.048,.42)*exp(-7.0*depth-4.3*abs(p.x));
            float lines = 1.0-smoothstep(.0008,.0018+aa,grid);
            float edge = abs(abs(p.x)-.92*depth);
            float land = smoothstep(-aa,aa,abs(p.x)-.92*depth);
            float dash = 1.0-smoothstep(.22,.25,abs(fract(travel*.5)-.5));
            float divider = 1.0-smoothstep(.012*depth,.023*depth+aa,abs(p.x));
            road += vec3(.81,.057,.69)*land*(.8*lines+.38*exp(-135.0*grid));
            road += vec3(.038,.88,1.0)*(.49*exp(-56.0*edge)+1.0-smoothstep(.002,.003+aa,edge));
            road += vec3(.98,.68,.88)*dash*divider*resolved;
            color = vec4(mix(road,sky,smoothstep(-aa,aa,p.y)) + vec3(.99,.31,.33)*exp(-110.0*abs(p.y)),1.0);
        }
        """;

    internal const string SeaGlass = """
        void mainImage(out vec4 color, in vec2 fragCoord) {
            vec2 p = (fragCoord - .5*iResolution.xy)/iResolution.y;
            float t = iTime*.59;
            vec2 q = 6.4*p + vec2(.32*t,.25*sin(t));
            vec2 local = fract(q);
            float nearest = 8.0, nextDist = 8.0;
            float shade = 0.0;
            vec2 face = vec2(0.0);
            for (int j=-1; j<=1; ++j) {
                for (int i=-1; i<=1; ++i) {
                    vec2 offset = vec2(float(i),float(j));
                    vec2 cell = floor(q)+offset;
                    vec2 seed = fract(cell*vec2(.3461,.7248) + cell.yx*vec2(.927,.2563));
                    seed = fract(seed*vec2(31.52,25.79)+seed.x*seed.y*42.67);
                    vec2 stone = offset+.5+.31*sin(6.283185*seed+vec2(t,-.85*t));
                    vec2 d = local - stone;
                    float dist = dot(d,d);
                    if (dist < nearest) {
                        nextDist = nearest;
                        nearest = dist;
                        face = d;
                        shade = seed.y;
                    }
                    else nextDist = min(nextDist,dist);
                }
            }
            // The difference between squared distances is linear across an edge.
            float gap = nextDist-nearest;
            float aa = 6.4/iResolution.y;
            float seam = 1.0-smoothstep(.024,.043+aa,gap);
            float bevel = 1.0-smoothstep(.04,.20,gap);
            float caustic = .5+.5*cos(dot(q,vec2(.83,-.72))+t+shade);
            float light = clamp(.43*shade+.39*caustic+.36*p.y+.15,0.0,1.0);
            vec3 tile = mix(vec3(.016,.047,.25),vec3(.012,.76,.76),smoothstep(.03,.81,light));
            tile = mix(tile,vec3(.74,1.0,.83),smoothstep(.73,1.0,light));
            float shine = dot(face,vec2(-.61,.62));
            tile *= 1.0+.56*shine;
            tile += bevel*(shine-.19)*vec3(.06,.68,.54);
            vec3 trim = mix(vec3(.42,.17,.036),vec3(1.0,.89,.54),.5+.5*cos(q.x+1.6*q.y-t));
            color = vec4(mix(tile,trim,seam),1.0);
        }
        """;

    internal const string ChromePool = """
        vec2 ripple(vec2 p, float phase, float rate) {
            float r = sqrt(dot(p,p)+.003);
            return p/r * cos(rate*r-phase) / (1.0+1.6*r);
        }
        void mainImage(out vec4 color, in vec2 fragCoord) {
            vec2 p = (fragCoord - .5*iResolution.xy)/iResolution.y;
            float t = iTime;
            // Tilt the reflecting surface with two travelling ripples over a slow swell.
            vec2 slope = .55*ripple(p+vec2(.37,.13),2.75*t,24.0)
                       + .41*ripple(p-vec2(.43,.15),3.12*t,32.0);
            slope += vec2(.23*sin(5.6*p.y+.84*t),.41*cos(5.1*p.x-.72*t));
            vec3 n = normalize(vec3(slope,1.0));
            vec3 view = normalize(vec3(.37*p.x,.85*p.y,-1.0));
            vec3 ray = reflect(view,n);
            float y = ray.y + .22*ray.x - .11;
            vec3 steel = mix(vec3(.028,.039,.096),vec3(.42,.68,.92),smoothstep(.04,.84,y));
            steel = mix(steel,vec3(.96,.99,1.0),smoothstep(.53,.69,y)*(1.0-smoothstep(.74,.97,y)));
            float ember = smoothstep(.04,.44,-y)*(1.0-smoothstep(.42,.83,-y));
            steel += mix(vec3(.092,.12,.19),vec3(1.0,.38,.095),smoothstep(-.45,.71,ray.x))*ember;
            float bar = 1.0 - smoothstep(.012,.078,abs(y+.12));
            float strip = 1.0 - smoothstep(.015,.068,abs(ray.x+.73));
            steel += vec3(.87,.93,1.0)*(bar+.57*strip);
            color = vec4(steel,1.0);
        }
        """;

    internal const string PaperRain = """
        vec4 sprinkle(vec2 p, float depth, float t, float aa) {
            vec2 q = p+vec2(.17*sin(t*.71+p.y),t*(.76+.14*depth));
            vec2 seed = fract(floor(q)*vec2(.275,.63)+floor(q.yx)*vec2(.783,.315)+depth*.718);
            seed = fract(seed*37.72+seed.x*seed.y*14.19);
            float turn = seed.x*6.283185+t*(1.9+1.6*seed.y);
            vec2 d = fract(q)-.5-.46*(seed-.5)-vec2(.085*sin(turn),.04*cos(turn));
            vec2 axis = vec2(cos(turn),sin(turn));
            vec2 local = vec2(dot(d,axis),dot(d,vec2(-axis.y,axis.x)));
            float tilt = .16+.84*abs(cos(turn*.81+seed.y*4.2));
            vec2 edge = abs(local)-vec2(.113,.071*tilt);
            float alpha = 1.0-smoothstep(-aa,aa,max(edge.x,edge.y));
            vec3 tint = seed.y<.34 ? vec3(.2,.99,.81)
                      : seed.y<.67 ? vec3(1.0,.73,.11) : vec3(1.0,.16,.49);
            float shine = smoothstep(.49,.95,tilt)*smoothstep(-.06,.08,local.x);
            return vec4(mix(tint,vec3(1.0,.97,.85),shine*.77)*(.67+.33*tilt),alpha);
        }
        void mainImage(out vec4 color, in vec2 fragCoord) {
            vec2 p = (fragCoord - .5*iResolution.xy)/iResolution.y;
            vec3 light = vec3(0.0);
            float alpha = 0.0;
            for (int i=0; i<3; ++i) {
                float depth = float(i);
                float scale = 9.0 - 2.25*depth;
                vec4 piece = sprinkle(scale*p,depth,iTime,scale/iResolution.y);
                light = mix(light,piece.rgb,piece.a);
                alpha += piece.a*(1.0-alpha);
            }
            color = vec4(light/max(.001,alpha),alpha);
        }
        """;

    internal const string SignalWeave = """
        void mainImage(out vec4 color, in vec2 fragCoord) {
            vec2 p = (fragCoord - .5*iResolution.xy)/iResolution.y;
            float t = iTime*1.72;
            float aa = .75/iResolution.y;
            float phase = 7.4*p.x-.83*t + .47*sin(4.0*p.x+t);
            float wave = .17*sin(phase);
            float band = .113*cos(phase-.73);
            float bend = .086*sin(p.x*3.1+t*.48);
            vec2 dy = vec2(p.y-bend);
            vec2 shine = vec2(0.0);
            for (int i=-4; i<=4; ++i) {
                float strand = float(i)*.25;
                vec2 y = vec2(wave,-wave)+strand*vec2(band,-band);
                vec2 distanceToLine = abs(dy-y);
                vec2 line = 1.0-smoothstep(vec2(.0013),vec2(.0036+aa),distanceToLine);
                shine += .75*line+.13*exp(-91.0*distanceToLine);
            }
            shine += .17*exp(-22.0*abs(dy-vec2(wave,-wave)));
            vec3 violet = vec3(.52,.21,1.0);
            vec3 gold = vec3(1.0,.74,.12);
            vec3 light = violet*shine.x+gold*shine.y;
            float alpha = min(1.0,shine.x+shine.y);
            color = vec4(light/max(alpha,.001),alpha);
        }
        """;

    internal const string StarFlight = """
        void mainImage(out vec4 color, in vec2 fragCoord) {
            float t = iTime;
            vec2 p = (fragCoord - .5*iResolution.xy)/iResolution.y;
            p -= vec2(.13*sin(.63*t),.072*cos(.85*t));
            float r = length(p);
            float aa = 1.0/iResolution.y;
            float turn = abs(p.x)<.000001 ? sign(p.y)*1.5707963 : atan(p.y,p.x);
            vec3 light = vec3(0.0);
            float alpha = 0.0;
            for (int i=0; i<3; ++i) {
                float k = float(i);
                // Each sector has its own travel phase. Wrap only after the streak has left the frame.
                float lane = (turn/6.283185+.5)*64.0+21.27*k;
                float sector = mod(floor(lane),64.0);
                float seed = fract((sector+1.0)*(sector+37.0)*.09719+k*.37135);
                float life = fract(seed-.19*k+t*(.24+.09*fract(seed*19.1)));
                float head = .021+1.65*life*life;
                float extent = .009+.31*head;
                float offset = fract(lane)-.5-.46*(fract(seed*5.7)-.5);
                float dx = abs(offset)*r*.098175;
                float along = head-r;
                float size = .001+.005*head;
                float fade = smoothstep(.026,.13,head);
                float between = smoothstep(-size-aa,0.0,along)*(1.0-smoothstep(.0,extent,along));
                float core = 1.0-smoothstep(.25*size,size+aa,dx);
                float glow = 1.0-smoothstep(.0,3.8*size+aa,dx);
                float energy = fade*between*(core+.24*glow);
                vec3 tint = mix(vec3(.12,.67,1.0),vec3(.88,.52,1.0),fract(seed*23.5));
                light += mix(tint,vec3(1.0),smoothstep(.41,1.0,energy))*energy;
                alpha += energy;
            }
            color = vec4(light/max(.001,alpha),min(1.0,alpha));
        }
        """;
}
