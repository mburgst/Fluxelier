using Fluxelier.Core;

namespace Fluxelier.Desktop.Rendering;

/// <summary>
/// Draws one slice of an output. A flat slice covers the whole output and looks up its place through the inverse homography. A bent slice brings
/// its own triangles, whose corners carry the place. Everything after that is the same for both.
/// </summary>
internal static class OutputMappingShader
{
    private const string FlatPlace = """
        vec3 point=vec3(vUv.x,1.0-vUv.y,1.0);
            float w=dot(uRow2,point);
            if(abs(w)<0.000001) discard;
            vec2 uv=vec2(dot(uRow0,point),dot(uRow1,point))/w;
            if(any(lessThan(uv,vec2(0.0))) || any(greaterThan(uv,vec2(1.0)))) discard;
        """;
    private const string BentPlace = """
        vec2 place=(gl_FragCoord.xy-uViewport.xy)/uViewport.zw;
            vec3 point=vec3(place.x,1.0-place.y,1.0);
            vec2 uv=clamp(vUv,0.0,1.0);
        """;

    /// <summary>Corners in homogeneous output coordinates, see <see cref="OutputMesh.Triangulate"/>.</summary>
    public static string BentVertex(bool es) => ShaderLibrary.Header(es) + """
        layout(location = 0) in vec3 aPoint;
        layout(location = 1) in vec2 aPlace;
        out vec2 vUv;
        void main() {
            vUv = aPlace;
            gl_Position = vec4(aPoint.x * 2.0 - aPoint.z, aPoint.z - aPoint.y * 2.0, 0.0, aPoint.z);
        }
        """;

    public static string Fragment(bool es, bool bent) => ShaderLibrary.Header(es) + $$"""
        in vec2 vUv;
        out vec4 outputColor;
        uniform sampler2D uTexture;
        {{(bent ? "uniform vec4 uViewport;" : "uniform vec3 uRow0;\nuniform vec3 uRow1;\nuniform vec3 uRow2;")}}
        uniform vec4 uSource;
        uniform float uMaster;
        uniform int uPattern;
        uniform int uTurns;
        uniform vec2 uFlip;
        uniform vec2 uSampleScale;
        uniform vec4 uEdges;
        uniform vec3 uGain;
        uniform vec2 uGamma;
        uniform int uColorCorrection;
        uniform int uSoftEdges;
        uniform int uMaskCount;
        uniform vec2 uMaskPoints[{{OutputPolygonMask.MaximumVertices}}];
        float edgeWeight(float distance,float width) {
            return width>0.0 ? smoothstep(0.0,width,distance) : 1.0;
        }
        void main() {
            {{(bent ? BentPlace : FlatPlace)}}
            if(uMaskCount>0) {
                bool inside=false;
                vec2 a=uMaskPoints[uMaskCount-1];
                for(int i=0;i<uMaskCount;i++) {
                    vec2 b=uMaskPoints[i];
                    if((a.y>point.y)!=(b.y>point.y) && point.x < (b.x-a.x)*(point.y-a.y)/(b.y-a.y)+a.x)
                        inside=!inside;
                    a=b;
                }
                if(!inside) discard;
            }
            uv=(uv-.5)*uSampleScale+.5;
            bool margin=any(lessThan(uv,vec2(0.0))) || any(greaterThan(uv,vec2(1.0)));
            for(int i=0;i<3;i++) { if(i<uTurns) uv=vec2(uv.y,1.0-uv.x); }
            uv=mix(uv,1.0-uv,uFlip);
            vec2 canvas=uSource.xy+uv*uSource.zw;
            vec3 color;
            if(margin) color=vec3(0.0);
            else if(uPattern==1) {
                vec2 cell=fract(canvas*vec2(16.,9.));
                bool line=cell.x<.025 || cell.y<.025;
                bool border=canvas.x<.003 || canvas.y<.003 || canvas.x>.997 || canvas.y>.997;
                color=border ? vec3(1.) : line ? vec3(.3,.9,.7) : vec3(canvas,.18);
                if(abs(canvas.x-.5)<.003 || abs(canvas.y-.5)<.003)color=vec3(1.,.65,.15);
            }
            else if(uPattern==2) {
                float band=floor(min(canvas.x,.99999)*6.);
                color=band<1. ? vec3(1.,0.,0.) : band<2. ? vec3(1.,1.,0.) : band<3. ? vec3(0.,1.,0.) :
                      band<4. ? vec3(0.,1.,1.) : band<5. ? vec3(0.,0.,1.) : vec3(1.,0.,1.);
            }
            else if(uPattern==3) {
                // Profile-space 5% / 10% guides, never persisted as media or enabled on startup.
                vec2 edge=min(point.xy,1.0-point.xy);
                bool outer=abs(edge.x-.05)<.003 || abs(edge.y-.05)<.003;
                bool inner=abs(edge.x-.10)<.003 || abs(edge.y-.10)<.003;
                bool center=abs(point.x-.5)<.002 || abs(point.y-.5)<.002;
                color=outer ? vec3(1.,.65,.15) : inner ? vec3(.3,.9,.7) : center ? vec3(.7) : vec3(.12);
            }
            else color=texture(uTexture,vec2(canvas.x,1.0-canvas.y)).rgb;
            if(uColorCorrection!=0) {
                color=clamp(color*uGain,0.0,1.0);
                if(uGamma.x!=1.0)color=pow(color,vec3(1.0/uGamma.x));
            }
            if(uSoftEdges!=0) {
                float weight=edgeWeight(point.x,uEdges.x)*edgeWeight(1.0-point.x,uEdges.y)*
                    edgeWeight(point.y,uEdges.z)*edgeWeight(1.0-point.y,uEdges.w);
                color*=uGamma.y==1.0 ? weight : pow(weight,1.0/uGamma.y);
            }
            outputColor=vec4(color*uMaster,1.0);
        }
        """;
}
