using Silk.NET.OpenGL;
using VideoMixer.Core;

namespace VideoMixer.Desktop.Rendering;

public sealed partial class MixerSurface
{
    private uint _lumaMeshDepth;
    private bool _lumaMeshDepthUsed;
    internal bool HasLumaMeshDepth => _lumaMeshDepth != 0;

    private int ApplyLumaMesh(int source, EffectDefinition effect)
    {
        EnsureReducedEffectTargets();
        var surface = effect.Parameter("mode") >= .5;
        var key = surface ? "luma-mesh:surface" : "luma-mesh:wire";
        if (!_programs.TryGetValue(key, out var program))
            _programs[key] = program = Compile(ShaderLibrary.Header(_es) + (surface ? LumaMeshSurface : LumaMeshWire),
                ShaderLibrary.Header(_es) + LumaMeshProjection + "\n" + (surface ? LumaMeshSurfaceVertex : LumaMeshWireVertex));
        if (!_programs.TryGetValue("luma-mesh:composite", out var composite))
            _programs["luma-mesh:composite"] = composite = Compile(ShaderLibrary.Header(_es) + LumaMeshComposite);

        var rows = 8 + (int)Math.Round(40 * effect.Parameter("density"));
        var columns = Math.Clamp(1 + (int)Math.Round((rows - 1) * (double)_width / _height), 2, 96);
        var (sinTilt, cosTilt) = Math.SinCos(effect.Parameter("tilt") * 80 * Math.PI / 180);

        var gl = _gl!;
        BindReducedEffectTarget(0);
        gl.ClearColor(0, 0, 0, 0);
        Use(program, 0);
        BindInput(_targets[source].Texture);
        gl.Uniform2(program.Uniform("uGrid"), columns, rows);
        gl.Uniform2(program.Uniform("uTilt"), (float)cosTilt, (float)sinTilt);
        gl.Uniform1(program.Uniform("uHeight"), .55f * (float)effect.Parameter("height"));
        if (surface)
            DrawLumaMeshSurface((uint)((columns - 1) * (rows - 1)));
        else
            DrawLumaMeshWire(program, columns, rows);
        LastEffectPasses++;
        return CompositeReducedEffect(source, effect, composite, 0);
    }

    private void DrawLumaMeshWire(GpuProgram program, int columns, int rows)
    {
        var gl = _gl!;
        var spacing = Math.Min((float)_reducedEffectWidth / (columns - 1), (float)_reducedEffectHeight / (rows - 1));
        gl.Uniform2(program.Uniform("uTargetSize"), (float)_reducedEffectWidth, (float)_reducedEffectHeight);
        gl.Uniform1(program.Uniform("uLineRadius"), Math.Clamp(.23f * spacing, .58f, 1.15f));
        gl.Clear(ClearBufferMask.ColorBufferBit);
        gl.Enable(EnableCap.Blend);
        gl.BlendFunc(BlendingFactor.One, BlendingFactor.OneMinusSrcAlpha);
        var edges = (columns - 1) * rows + (rows - 1) * columns;
        gl.DrawArraysInstanced(PrimitiveType.Triangles, 0, 6, (uint)edges);
    }

    private void DrawLumaMeshSurface(uint cells)
    {
        var gl = _gl!;
        var allocate = _lumaMeshDepth == 0;
        if (allocate)
        {
            _lumaMeshDepth = gl.GenRenderbuffer();
            if (_lumaMeshDepth == 0) throw new InvalidOperationException("Could not allocate the Luma Mesh depth buffer.");
            gl.BindRenderbuffer(RenderbufferTarget.Renderbuffer, _lumaMeshDepth);
            gl.RenderbufferStorage(RenderbufferTarget.Renderbuffer, InternalFormat.DepthComponent16,
                (uint)_reducedEffectWidth, (uint)_reducedEffectHeight);
            gl.BindRenderbuffer(RenderbufferTarget.Renderbuffer, 0);
        }

        gl.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthAttachment,
            RenderbufferTarget.Renderbuffer, _lumaMeshDepth);
        try
        {
            if (allocate && gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer) != GLEnum.FramebufferComplete)
                throw new InvalidOperationException("Luma Mesh surface framebuffer is incomplete.");
            gl.Disable(EnableCap.Blend);
            gl.Enable(EnableCap.DepthTest);
            gl.DepthFunc(DepthFunction.Less);
            gl.DepthMask(true);
            if (_es) gl.ClearDepth(1f);
            else gl.ClearDepth(1d);
            gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
            gl.DrawArraysInstanced(PrimitiveType.Triangles, 0, 6, cells);
            _lumaMeshDepthUsed = true;
        }
        finally
        {
            gl.Disable(EnableCap.DepthTest);
            gl.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthAttachment,
                RenderbufferTarget.Renderbuffer, 0);
        }
    }

    private void ReleaseLumaMeshDepth()
    {
        if (_lumaMeshDepth == 0) return;
        _gl!.DeleteRenderbuffer(_lumaMeshDepth);
        _lumaMeshDepth = 0;
    }

    private const string LumaMeshProjection = """
        uniform sampler2D uTexture;
        uniform ivec2 uGrid;
        uniform vec2 uTilt;
        uniform float uHeight;

        vec3 viewKnot(vec2 uv) {
            vec4 source = textureLod(uTexture, uv, 0.0);
            vec3 rgb = source.a > .00001 ? clamp(source.rgb / source.a, 0.0, 1.0) : vec3(0.0);
            float elevation = (dot(rgb, vec3(.2126, .7152, .0722)) - .5) * uHeight;
            vec2 plane = .78 * (uv - .5);
            float viewY = uTilt.x * plane.y + uTilt.y * elevation;
            float depth = uTilt.x * elevation - uTilt.y * plane.y;
            return vec3(plane.x, viewY, depth);
        }

        vec4 projectKnot(vec3 view) {
            return vec4(2.0 * view.xy, -view.z, 1.0 - view.z / 2.4);
        }
        """;

    private const string LumaMeshWireVertex = """
        uniform vec2 uTargetSize;
        uniform float uLineRadius;
        out vec2 vSourceUv;
        out float vAcross;

        const vec2 corners[6] = vec2[6](vec2(0,-1), vec2(1,-1), vec2(1,1),
            vec2(0,-1), vec2(1,1), vec2(0,1));

        void main() {
            // Each adjacent pair occurs once. Draw a thin screen-space quad along its 3D edge.
            int horizontalCount = (uGrid.x - 1) * uGrid.y;
            int index = gl_InstanceID;
            bool horizontal = index < horizontalCount;
            if (!horizontal) index -= horizontalCount;
            int width = horizontal ? uGrid.x - 1 : uGrid.x;
            ivec2 knot = ivec2(index % width, index / width);
            ivec2 stepAlong = horizontal ? ivec2(1, 0) : ivec2(0, 1);
            vec2 uvA = vec2(knot) / vec2(uGrid - 1);
            vec2 uvB = vec2(knot + stepAlong) / vec2(uGrid - 1);
            vec4 a = projectKnot(viewKnot(uvA));
            vec4 b = projectKnot(viewKnot(uvB));
            vec2 delta = (b.xy / b.w - a.xy / a.w) * uTargetSize;
            vec2 normal = vec2(-delta.y, delta.x) / max(length(delta), .00001);
            vec2 corner = corners[gl_VertexID];
            gl_Position = mix(a, b, corner.x);
            gl_Position.xy += normal * (2.0 * uLineRadius * corner.y * gl_Position.w) / uTargetSize;
            vSourceUv = mix(uvA, uvB, corner.x);
            vAcross = corner.y;
        }
        """;

    private const string LumaMeshWire = """
        in vec2 vSourceUv;
        in float vAcross;
        out vec4 outputColor;
        uniform sampler2D uTexture;
        void main() {
            vec4 source = texture(uTexture, vSourceUv);
            float coverage = 1.0 - smoothstep(.18, 1.0, abs(vAcross));
            vec3 base = vec3(.09, .15, .185);
            outputColor = vec4(.8 * source.rgb + base * source.a, source.a) * coverage;
        }
        """;

    private const string LumaMeshSurfaceVertex = """
        uniform vec3 iResolution;
        out vec2 vSourceUv;
        out vec3 vView;
        const ivec2 corners[6] = ivec2[6](ivec2(0,0), ivec2(1,0), ivec2(1,1),
            ivec2(0,0), ivec2(1,1), ivec2(0,1));

        void main() {
            int columns = uGrid.x - 1;
            ivec2 cell = ivec2(gl_InstanceID % columns, gl_InstanceID / columns);
            vSourceUv = vec2(cell + corners[gl_VertexID]) / vec2(uGrid - 1);
            vec3 view = viewKnot(vSourceUv);
            vView = vec3(view.x * iResolution.x / iResolution.y, view.yz);
            gl_Position = projectKnot(view);
        }
        """;

    private const string LumaMeshSurface = """
        in vec2 vSourceUv;
        in vec3 vView;
        out vec4 outputColor;
        uniform sampler2D uTexture;
        void main() {
            vec3 face = cross(dFdx(vView), dFdy(vView));
            vec3 normal = face / max(length(face), .00000001);
            float light = max(0.0, dot(normal, normalize(vec3(-.4, .6, .75))));
            vec4 source = texture(uTexture, vSourceUv);
            if (source.a < .00001) discard;
            outputColor = vec4(source.rgb * (.52 + .48 * light), source.a);
        }
        """;

    private const string LumaMeshComposite = """
        in vec2 vUv;
        out vec4 outputColor;
        uniform sampler2D uTexture;
        uniform sampler2D uFiltered;
        uniform float uAmount;
        uniform float uMix;
        void main() {
            outputColor = mix(texture(uTexture, vUv), texture(uFiltered, vUv), uAmount * uMix);
        }
        """;
}
