namespace VideoMixer.Desktop.Rendering;

internal static class GradingShaders
{
    internal const string AlphaContour = """
        vec2 radius = (0.001 + 0.049*u_width) * min(iResolution.x,iResolution.y)/iResolution.xy;
        float outside = a;
        float inside = a;
        for (int ring = 1; ring <= 3; ring++) {
            float distance = float(ring)/3.0;
            float weight = 1.0-u_softness*(distance*.9);
            for (int ray = 0; ray < 12; ray++) {
                float angle = float(ray)*0.52359878;
                float neighbor = sampleAt(vUv+vec2(cos(angle),sin(angle))*radius*distance).a;
                outside = max(outside, mix(a,neighbor,weight));
                inside = min(inside, mix(a,neighbor,weight));
            }
        }
        vec3 edge = vec3(u_red,u_green,u_blue);
        float outerAlpha = u_side < .25 || u_side > .75 ? (outside-a)*uAmount : 0.0;
        float innerAlpha = u_side > .25 ? (a-inside)*uAmount : 0.0;
        result = vec4(mix(rgb, edge, innerAlpha/max(a,.00001))*a+edge*outerAlpha, a+outerAlpha);
        """;

    internal const string CurveHelpers = """
        float curve(float x, vec4 values, float end) {
            float p = clamp(x,0.0,1.0)*4.0;
            int segment = min(3,int(p));
            float next = segment == 3 ? end : values[segment+1];
            return mix(values[segment],next,p-float(segment));
        }
        """;

    internal const string ColorCurves = """
        float luma = dot(rgb,vec3(.2126,.7152,.0722));
        float value = curve(luma,vec4(u_luma0,u_luma1,u_luma2,u_luma3),u_luma4);
        vec3 graded = clamp(rgb+vec3(value-luma),0.0,1.0);
        graded.r = curve(graded.r,vec4(u_red0,u_red1,u_red2,u_red3),u_red4);
        graded.g = curve(graded.g,vec4(u_green0,u_green1,u_green2,u_green3),u_green4);
        graded.b = curve(graded.b,vec4(u_blue0,u_blue1,u_blue2,u_blue3),u_blue4);
        result = premul(mix(rgb,graded,uAmount*readMask()),a);
        """;

    internal const string LutHelpers = """
        #ifdef GL_ES
        precision highp sampler3D;
        #endif
        uniform sampler3D uLut;
        uniform vec3 uLutMin;
        uniform vec3 uLutMax;
        uniform int uLutSize;
        vec3 lookupColor(vec3 rgb) {
            ivec3 last = ivec3(uLutSize-1);
            vec3 cell = clamp((rgb-uLutMin)/(uLutMax-uLutMin),0.0,1.0)*vec3(last);
            ivec3 origin = ivec3(floor(cell));
            vec3 f = fract(cell);
            ivec3 first;
            ivec3 second;
            if (f.x >= f.y && f.x >= f.z) {
                first = ivec3(1,0,0);
                second = f.y >= f.z ? ivec3(1,1,0) : ivec3(1,0,1);
            } else if (f.y >= f.z) {
                first = ivec3(0,1,0);
                second = f.x >= f.z ? ivec3(1,1,0) : ivec3(0,1,1);
            } else {
                first = ivec3(0,0,1);
                second = f.x >= f.y ? ivec3(1,0,1) : ivec3(0,1,1);
            }
            float high = max(f.x,max(f.y,f.z));
            float low = min(f.x,min(f.y,f.z));
            float mid = f.x+f.y+f.z-high-low;
            return (1.0-high)*texelFetch(uLut,origin,0).rgb
                 + (high-mid)*texelFetch(uLut,min(origin+first,last),0).rgb
                 + (mid-low)*texelFetch(uLut,min(origin+second,last),0).rgb
                 + low*texelFetch(uLut,min(origin+ivec3(1),last),0).rgb;
        }
        """;
}
