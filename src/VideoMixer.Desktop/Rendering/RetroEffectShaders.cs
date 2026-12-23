using VideoMixer.Core;

namespace VideoMixer.Desktop.Rendering;

internal static class RetroEffectShaders
{
    public static string Helpers(EffectKind kind) =>
        kind is EffectKind.Vhs or EffectKind.VhsGlitch or EffectKind.FilmGrain or EffectKind.RetroPalette ? Noise : "";

    // A bounded unsigned hash keeps temporal grain repeatable on a frozen source clock.
    private const string Noise = """
        float retroNoise(vec2 cell, float frame) {
            uvec2 point = uvec2(cell);
            uint value = point.x*2699535379u + point.y*1597334677u + uint(frame)*1779033703u;
            value ^= value >> 16u;
            value *= 3644798167u;
            value ^= value >> 16u;
            return float(value & 65535u) / 65535.0;
        }
        """;

    public const string Crt = """
        vec2 screen = 2.0*vUv-1.0;
        vec2 warped = screen*(1.0 + .28*uAmount*u_curvature*dot(screen,screen));
        vec2 tubeUv = .5+.5*warped;
        vec4 tube = sampleAt(tubeUv);
        float density = mix(65.0, 280.0, u_density);
        float row = tubeUv.y*density;
        float rowDetail = 1.0-smoothstep(.32,.72,fwidth(row));
        float scan = mix(.5, .5+.5*cos(6.2831853*row), rowDetail);
        float beam = 1.0-.51*uAmount*u_scanlines*scan;
        float phosphor = tubeUv.x*density*.74*iResolution.x/iResolution.y;
        float maskDetail = 1.0-smoothstep(.18,.57,fwidth(phosphor));
        vec3 grille = .5+.5*cos(6.2831853*(vec3(phosphor)+vec3(0.0,.3333333,.6666667)));
        vec3 mask = 1.0-.5*uAmount*u_mask*maskDetail*(1.0-grille);
        float edge = 1.0-.48*u_vignette*uAmount*smoothstep(.23,1.18,length(screen));
        result = premul(straight(tube)*mask*beam*edge,tube.a);
        """;

    public const string Vhs = """
        const vec3 luma = vec3(.299,.587,.114);
        float frame = floor(mod(iTime,120.0)*24.0);
        float line = floor(vUv.y*240.0);
        float band = 1.0-smoothstep(.008,.075,abs(vUv.y-fract(.74+mod(iTime,120.0)*.075)));
        float lineNoise = retroNoise(vec2(line,17.0),frame)-.5;
        float jitter = .021*u_jitter*lineNoise + .054*u_tracking*band*(lineNoise+.28);
        vec2 tapeUv = clamp(vUv+vec2(uAmount*jitter,0.0),0.0,1.0);
        vec4 tape = sampleAt(tapeUv);
        vec3 signal = straight(tape);
        float brightness = dot(signal,luma);
        if (u_bleed*uAmount > 0.0) {
            vec2 offset = vec2(.030*u_bleed*uAmount,0.0);
            vec3 trail = straight(sampleAt(clamp(tapeUv-offset,0.0,1.0)));
            vec3 farTrail = straight(sampleAt(clamp(tapeUv-2.0*offset,0.0,1.0)));
            vec3 chroma = signal-brightness;
            vec3 delayedChroma = .67*(trail-dot(trail,luma))+.33*(farTrail-dot(farTrail,luma));
            signal = vec3(brightness)+mix(chroma,delayedChroma,.73*u_bleed*uAmount);
        }
        float staticNoise = retroNoise(floor(vUv*vec2(520.0,240.0)),frame+29.0)-.5;
        float dropout = step(.975,retroNoise(vec2(line,181.0),frame+77.0));
        float dropoutStart = retroNoise(vec2(line,209.0),frame+43.0);
        float streak = (1.0-smoothstep(.045,.16,abs(vUv.x-dropoutStart)))*dropout;
        signal += uAmount*(staticNoise*(.04*u_jitter+.25*u_tracking*band)
            +.54*u_dropout*streak);
        result = premul(signal,tape.a);
        """;

    public const string VhsGlitch = """
        float seconds = max(iTime,0.0);
        float elapsed = seconds-4.0*u_startDelay;
        float progress = fract(elapsed*mix(.25,2.0,u_rate)) / .46;
        if (elapsed >= 0.0 && progress < 1.0) {
            float burst = smoothstep(0.0,.17,progress)*(1.0-smoothstep(.72,1.0,progress));
            float frame = mod(floor(seconds*24.0),65536.0);
            float line = floor(vUv.y*min(320.0,iResolution.y));
            float rowNoise = retroNoise(vec2(line,19.0),frame);

            // The input rolls past a dark gap in the signal before locking back in.
            float direction = progress < .5 ? 1.0 : -1.0;
            float roll = direction*1.22*u_roll*sin(3.14159265*progress)*burst;
            float sourceY = vUv.y+roll;
            float trackingEdge = direction > 0.0 ? 1.0 : 0.0;
            float seam = (1.0-smoothstep(.002,.08,abs(sourceY-trackingEdge)))*smoothstep(0.0,.08,abs(roll));
            float strip = floor(vUv.y*18.0+retroNoise(vec2(17.0,11.0),frame));
            float stripNoise = retroNoise(vec2(strip,53.0),frame);
            float tear = step(.68,stripNoise)*.26*(retroNoise(vec2(strip,73.0),frame)-.5);
            float jitter = (rowNoise-.5)*(.015+.09*seam);
            vec2 tapeUv = vec2(clamp(vUv.x+u_tear*burst*(tear+jitter),0.0,1.0),sourceY);
            vec3 signal = straight(sampleAt(tapeUv));
            if (u_bleed > 0.0) {
                const vec3 luma = vec3(.299,.587,.114);
                float delay = u_bleed*(.018+.046*seam);
                vec4 trailing = sampleAt(vec2(clamp(tapeUv.x-delay,0.0,1.0),sourceY));
                vec3 difference = straight(trailing)-signal;
                signal += .8*u_bleed*trailing.a*(difference-dot(difference,luma));
            }

            vec2 cells = min(vec2(400.0,360.0),iResolution.xy);
            float speckle = retroNoise(floor(vUv*cells),frame+29.0);
            float fleck = .68*smoothstep(.974,1.0,speckle);
            float streakCenter = retroNoise(vec2(line,209.0),frame+43.0);
            float streak = step(.965,rowNoise)*(1.0-smoothstep(.004,.085,abs(vUv.x-streakCenter)));
            float noise = .015+.045*(speckle-.5)+fleck+.52*streak;
            vec3 tint = mix(vec3(.17,.43,.85),vec3(.86,.43,.14),rowNoise);
            signal += vec3(noise*u_static)+tint*(u_bleed*seam*(.12+.40*rowNoise*rowNoise));
            result = mix(original,premul(signal,a),uAmount*burst);
        }
        """;

    public const string Dither = """
        float cellSize = 1.0+floor(u_cellSize*15.0);
        vec2 grid = max(floor(vec2(iResolution.x/iResolution.y,1.0)*1080.0/cellSize),vec2(1.0));
        vec2 cell = floor(vUv*grid);
        ivec2 pattern = ivec2(mod(cell,4.0));
        ivec2 lowBits = pattern & ivec2(1);
        ivec2 highBits = pattern / 2;
        int fineRank = 2*(lowBits.x ^ lowBits.y)+lowBits.y;
        int coarseRank = 2*(highBits.x ^ highBits.y)+highBits.y;
        float rank = (float(4*fineRank+coarseRank)+.5)/16.0;
        float cutoff = clamp(u_cutoff+(rank-.5)*uAmount,.00001,.99999);
        vec3 cellRgb = straight(sampleAt((cell+.5)/grid));
        float tone = dot(cellRgb,vec3(.2126,.7152,.0722));
        vec3 darkInk = vec3(u_darkRed,u_darkGreen,u_darkBlue);
        vec3 lightInk = vec3(u_lightRed,u_lightGreen,u_lightBlue);
        result = premul(mix(darkInk,lightInk,step(cutoff,tone)),a);
        """;

    public const string Grain = """
        float grainSize = .85+5.15*u_size;
        vec2 reference = vec2(iResolution.x/iResolution.y,1.0)*1080.0;
        vec2 grid = min(reference/grainSize,iResolution.xy);
        vec2 cell = floor(vUv*grid);
        float frame = floor(mod(iTime,1800.0)*40.0*u_rate);
        float mono = retroNoise(cell,frame)-.5;
        vec3 noise = vec3(mono);
        if (u_color > 0.0) {
            vec3 separate = vec3(mono,retroNoise(cell,frame+1013.0)-.5,retroNoise(cell,frame+4051.0)-.5);
            noise = mix(noise,separate,u_color);
        }
        float luminance = dot(clamp(rgb,0.0,1.0),vec3(.2126,.7152,.0722));
        float response = mix(1.0,.28+.72*sqrt(1.0-luminance),u_shadows);
        result = premul(rgb+noise*.44*uAmount*response,a);
        """;

    public const string FilmLook = """
        const vec3 luma = vec3(.2126,.7152,.0722);
        vec3 levels = clamp(rgb,0.0,1.0);
        vec3 contrast = (2.0*levels-1.0)*levels*(1.0-levels);
        vec3 tones = levels + (u_contrast-.5)*1.75*contrast;
        tones = tones*(1.0-.25*u_fade)+.11*u_fade;
        float midtone = dot(tones,luma);
        float shadows = 1.0-smoothstep(.05,.58,midtone);
        float highlights = smoothstep(.42,.97,midtone);
        float warmth = 2.0*((u_shadowsTint-.5)*shadows+(u_highlightsTint-.5)*highlights);
        tones += warmth*vec3(.16,.045,-.18);
        tones = mix(vec3(dot(tones,luma)),tones,2.0*u_saturation);
        vec3 weights = vec3(u_monoRed,u_monoGreen,u_monoBlue);
        float totalWeight = dot(weights,vec3(1.0));
        vec3 monoWeights = totalWeight > .00001 ? weights/totalWeight : luma;
        vec3 graded = mix(tones,vec3(dot(tones,monoWeights)),u_monochrome);
        result = premul(mix(rgb,graded,uAmount),a);
        """;
}
