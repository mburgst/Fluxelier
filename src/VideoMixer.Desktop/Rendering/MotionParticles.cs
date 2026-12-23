using Silk.NET.OpenGL;
using VideoMixer.Core;

namespace VideoMixer.Desktop.Rendering;

public sealed partial class MixerSurface
{
    private int ApplyMotionParticles(int source, EffectDefinition effect, TemporalHistory history, TemporalInput input, double seconds)
    {
        if (input.Paused) return source;
        var gl = _gl!;
        gl.Disable(EnableCap.Blend);
        var fresh = !history.Seeded || seconds-history.SampleTime >= 1d/30 &&
            (input.Frame is null || input.FrameVersion != history.SampledVersion);
        if (fresh)
        {
            if (history.Seeded)
            {
                history.Read = history.Write;
                history.Write = 1-history.Write;
            }
            CaptureTemporalTile(source, history.Targets[history.Write].Fbo, 0, 1, TemporalSize(240,135));
            history.SampleTime = seconds;
            history.SampledVersion = input.FrameVersion;
            history.Seeded = true;
        }
        if (history.Read < 0) return source;

        EnsureReducedEffectTargets();
        if (!_programs.TryGetValue("motion-particles:dots", out var dots))
            _programs["motion-particles:dots"] = dots = Compile(ImageParticleShaders.Dots(_es), ShaderLibrary.Header(_es)+MotionParticleVertex);
        if (!_programs.TryGetValue("motion-particles:composite", out var composite))
            _programs["motion-particles:composite"] = composite = Compile(ShaderLibrary.Header(_es)+MotionParticleComposite);
        BindReducedEffectTarget(0);
        gl.ClearColor(0,0,0,0);
        gl.Clear(ClearBufferMask.ColorBufferBit);
        Use(dots,0);
        BindInput(history.Targets[history.Write].Texture);
        gl.ActiveTexture(TextureUnit.Texture1);
        gl.BindTexture(TextureTarget.Texture2D, history.Targets[history.Read].Texture);
        gl.Uniform1(dots.Uniform("uPrevious"), 1);
        var rows = 12+(int)Math.Round(22*effect.Parameter("density"));
        var columns = Math.Clamp((int)Math.Round((double)_width*rows/_height),1,56);
        gl.Uniform2(dots.Uniform("uGrid"), columns, rows);
        gl.Uniform1(dots.Uniform("uTravel"), (float)effect.Amount);
        gl.Uniform1(dots.Uniform("uSize"), (float)effect.Parameter("dotSize"));
        gl.Uniform1(dots.Uniform("uThreshold"), (float)(.11-.095*effect.Parameter("sensitivity")));
        gl.Enable(EnableCap.Blend);
        gl.BlendFunc(BlendingFactor.One, BlendingFactor.OneMinusSrcAlpha);
        gl.DrawArraysInstanced(PrimitiveType.Triangles,0,6,(uint)(columns*rows));
        gl.Disable(EnableCap.Blend);
        LastEffectPasses++;
        return CompositeReducedEffect(source, effect, composite, 0);
    }

    private const string MotionParticleVertex = """
        uniform sampler2D uTexture;
        uniform sampler2D uPrevious;
        uniform vec3 iResolution;
        uniform ivec2 uGrid;
        uniform float uTravel;
        uniform float uSize;
        uniform float uThreshold;
        out vec2 vDot;
        flat out vec4 vColor;
        const vec2 corners[6] = vec2[6](vec2(-1,-1),vec2(1,-1),vec2(1,1),vec2(-1,-1),vec2(1,1),vec2(-1,1));
        float shade(vec4 col) { return dot(col,vec4(.2126,.7152,.0722,.25)); }
        float before(vec2 uv) { return shade(textureLod(uPrevious,uv,0.0)); }
        void main() {
            ivec2 cell=ivec2(gl_InstanceID%uGrid.x,gl_InstanceID/uGrid.x);
            vec2 uv=(vec2(cell)+.5)/vec2(uGrid);
            vec2 stepSize=1.0/vec2(textureSize(uTexture,0));
            float xx=.003, yy=.003, xy=0.0, xt=0.0, yt=0.0, delta=0.0;
            for(int y=-1;y<=1;y++) for(int x=-1;x<=1;x++) {
                vec2 at=uv+vec2(float(x),float(y))*stepSize*2.0;
                vec2 g=vec2(before(at+vec2(stepSize.x,0.0))-before(at-vec2(stepSize.x,0.0)),
                            before(at+vec2(0.0,stepSize.y))-before(at-vec2(0.0,stepSize.y)))*.5;
                float temporal=shade(textureLod(uTexture,at,0.0))-before(at);
                xx+=g.x*g.x; yy+=g.y*g.y; xy+=g.x*g.y;
                xt+=g.x*temporal; yt+=g.y*temporal; delta+=abs(temporal);
            }
            vec2 velocity=clamp(vec2(xy*yt-yy*xt,xy*xt-xx*yt)/(xx*yy-xy*xy),vec2(-5.0),vec2(5.0));
            vec2 center=uv+velocity*stepSize*(1.0+12.0*uTravel);
            float opacity=smoothstep(uThreshold,uThreshold+.12,delta/9.0)*smoothstep(.15,.9,length(velocity));
            vec4 incoming=textureLod(uTexture,uv,0.0);
            vec4 previous=textureLod(uPrevious,uv,0.0);
            vColor=(previous.a>incoming.a ? previous : incoming)*opacity;
            vDot=corners[gl_VertexID];
            vec2 radius=iResolution.yy/iResolution.xy*(.14+.52*uSize)/float(uGrid.y);
            gl_Position=vec4((center+vDot*radius)*2.0-1.0,0.0,1.0);
        }
        """;

    private const string MotionParticleComposite = """
        in vec2 vUv;
        out vec4 outputColor;
        uniform sampler2D uTexture;
        uniform sampler2D uFiltered;
        uniform float uAmount;
        uniform float uMix;
        void main() {
            vec4 source=texture(uTexture,vUv);
            vec4 dots=texture(uFiltered,vUv)*uAmount*uMix;
            outputColor=dots+source*(1.0-dots.a);
        }
        """;
}
