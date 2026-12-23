using System.Diagnostics;
using Silk.NET.OpenGL;
using VideoMixer.Core;
using VideoMixer.Media;

namespace VideoMixer.Desktop.Rendering;

public sealed partial class MixerSurface
{
    internal HandLandmarkResult? RenderedHand { get; private set; }

    private long RenderHandSource(Guid textureId, VideoFrame camera, EffectDefinition effect, bool paused)
    {
        if (engine.Project.Blackout || effect.Mix <= 0) return 0;
        var sample = UploadHandSample(textureId, camera, paused, requireHand: true);
        if (sample.Hand is not { } hand) return 0;
        if (!_programs.TryGetValue("source:hand-cutout", out var program))
            _programs["source:hand-cutout"] = program = Compile(ShaderLibrary.Header(_es) + HandCutoutFragment);

        Use(program, 0);
        BindInput(_textures[textureId].Texture);
        SetHandGeometry(program, hand, (float)camera.Width / camera.Height, (float)(.65 + effect.Amount * .35));
        _gl!.Uniform1(program.Uniform("uOpacity"), (float)effect.Mix);
        Draw();
        LastEffectPasses++;
        RenderedHand = hand;
        return sample.Version;
    }

    private (VideoFrame? Frame, long Version, HandLandmarkResult? Hand) UploadHandSample(Guid textureId,
        VideoFrame camera, bool paused, bool requireHand)
    {
        if (media?.HandFrameFor(camera) is not { } analyzed) return default;
        lock (analyzed.Image.SyncRoot)
        {
            var hand = analyzed.Hand;
            if (analyzed.SourceVersion == 0 || (requireHand && hand is null) ||
                // The assisted matte can use the live image while its matching landmarks are pending.
                (!requireHand && analyzed.SourceVersion != camera.Version) ||
                (!paused && Stopwatch.GetElapsedTime(analyzed.CapturedAt).TotalMilliseconds > 350)) return default;
            Upload(textureId, analyzed.Image);
            return (analyzed.Image, analyzed.SourceVersion, hand);
        }
    }

    private unsafe void SetHandGeometry(GpuProgram program, HandLandmarkResult hand, float aspect, float coverage)
    {
        float* coordinates = stackalloc float[42];
        var left = float.PositiveInfinity;
        var top = float.PositiveInfinity;
        var right = float.NegativeInfinity;
        var bottom = float.NegativeInfinity;
        for (var index = 0; index < 21; index++)
        {
            var point = hand.Points[index];
            var x = point.X * aspect;
            coordinates[index * 2] = x;
            coordinates[index * 2 + 1] = point.Y;
            left = Math.Min(left, x);
            right = Math.Max(right, x);
            top = Math.Min(top, point.Y);
            bottom = Math.Max(bottom, point.Y);
        }
        _gl!.Uniform2(program.Uniform("uHand[0]"), 21, coordinates);
        _gl.Uniform4(program.Uniform("uBounds"), left, top, right, bottom);
        _gl.Uniform1(program.Uniform("uAspect"), aspect);
        _gl.Uniform1(program.Uniform("uCoverage"), coverage);
    }

    private const string HandMaskFunctions = """
        uniform vec2 uHand[21];
        uniform vec4 uBounds;
        uniform float uAspect;
        uniform float uCoverage;

        float cross2(vec2 a, vec2 b) { return a.x * b.y - a.y * b.x; }

        float projected(vec2 p, vec2 start, vec2 end) {
            vec2 axis = end - start;
            return clamp(dot(p - start, axis) / max(dot(axis, axis), 1e-8), 0.0, 1.0);
        }

        float edge(vec2 p, vec2 a, vec2 b) { return length(p - mix(a, b, projected(p, a, b))); }

        float triangle(vec2 p, vec2 a, vec2 b, vec2 c) {
            float d = min(edge(p, a, b), min(edge(p, b, c), edge(p, c, a)));
            vec3 side = vec3(cross2(b-a, p-a), cross2(c-b, p-b), cross2(a-c, p-c));
            bool inside = abs(cross2(b-a, c-a)) > 1e-8 &&
                (all(greaterThanEqual(side, vec3(0.0))) || all(lessThanEqual(side, vec3(0.0))));
            return inside ? -d : d;
        }

        float finger(vec2 p, int first, float radius) {
            float d = 10.0;
            for (int joint = 0; joint < 3; ++joint) {
                vec2 a = uHand[first + joint], b = uHand[first + joint + 1];
                float t = projected(p, a, b);
                float taper = 1.0 - .11 * (float(joint) + t);
                d = min(d, length(p - mix(a, b, t)) - radius * taper);
            }
            return d;
        }

        float handAlpha(vec2 pixel) {
            vec2 p = vec2(pixel.x * uAspect, pixel.y);
            vec2 across = uHand[5] - uHand[17];
            float width = max(length(across), .58 * distance(uHand[0], uHand[9]));
            float padding = width * .29;
            if (any(lessThan(p, uBounds.xy - padding)) || any(greaterThan(p, uBounds.zw + padding))) {
                return 0.0;
            }

            // Fill the palm as a continuous surface. Its interior can match the color of a face behind it.
            vec2 wristA = uHand[0] + across * .26;
            vec2 wristB = uHand[0] - across * .26;
            float palm = min(triangle(p, wristA, wristB, uHand[17]), triangle(p, wristA, uHand[17], uHand[5]));
            palm = min(palm, triangle(p, wristA, uHand[1], uHand[5]));
            palm = min(palm, triangle(p, uHand[5], uHand[1], uHand[2]));
            palm = min(palm, triangle(p, uHand[5], uHand[9], uHand[13]));
            palm = min(palm, triangle(p, uHand[5], uHand[13], uHand[17]));
            float unit = width * uCoverage;
            float d = palm - unit * .08;
            d = min(d, finger(p, 1, unit * .115));
            d = min(d, finger(p, 5, unit * .101));
            d = min(d, finger(p, 9, unit * .103));
            d = min(d, finger(p, 13, unit * .094));
            d = min(d, finger(p, 17, unit * .082));
            return 1.0 - smoothstep(0.0, max(.002, width * .018), d);
        }
        """;

    private const string HandCutoutFragment = HandMaskFunctions + "\n" + """
        in vec2 vUv;
        out vec4 outputColor;
        uniform sampler2D uTexture;
        uniform float uOpacity;

        void main() {
            vec2 pixel = vec2(vUv.x, 1.0 - vUv.y);
            vec4 camera = texture(uTexture, pixel);
            float alpha = handAlpha(pixel) * uOpacity * camera.a;
            outputColor = vec4(camera.rgb * alpha, alpha);
        }
        """;
}
