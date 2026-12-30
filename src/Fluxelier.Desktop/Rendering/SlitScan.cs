using Silk.NET.OpenGL;
using Fluxelier.Core;

namespace Fluxelier.Desktop.Rendering;

public sealed partial class MixerSurface
{
    private const int SlitScanGridSize = 5;
    private const int SlitScanCapacity = SlitScanGridSize * SlitScanGridSize;
    private const int SlitScanStripCount = 64;
    private const double SlitScanSampleInterval = 1d / 12;

    private sealed class SlitScanHistory
    {
        private readonly double[] _sampleTimes = new double[SlitScanCapacity];
        private int _count;
        public int NextSlot { get; private set; }

        private static int PreviousSlot(int slot) => (slot + SlitScanCapacity - 1) % SlitScanCapacity;

        public bool NeedsSample(double seconds, bool paused) => _count == 0 ||
            (!paused && seconds - _sampleTimes[PreviousSlot(NextSlot)] >= SlitScanSampleInterval);

        public void Add(double seconds)
        {
            _sampleTimes[NextSlot] = seconds;
            NextSlot = (NextSlot + 1) % SlitScanCapacity;
            _count = Math.Min(SlitScanCapacity, _count + 1);
        }

        public void Clear()
        {
            _count = 0;
            NextSlot = 0;
        }

        public void SelectStrips(double seconds, double span, Span<float> strips)
        {
            // The live input replaces any capture at the current time. Walk the remaining timestamps
            // once, so gaps at low render rates don't change the requested age of a strip.
            var remaining = _count;
            var candidate = PreviousSlot(NextSlot);
            while (remaining > 0 && _sampleTimes[candidate] >= seconds)
            {
                candidate = PreviousSlot(candidate);
                remaining--;
            }

            var newerSlot = -1;
            var newerTime = seconds;
            var oldestTime = seconds - span;
            for (var strip = 0; strip < SlitScanStripCount; strip++)
            {
                var targetTime = seconds - span * (strip / (SlitScanStripCount - 1d));
                while (remaining > 0 && _sampleTimes[candidate] > targetTime)
                {
                    newerSlot = candidate;
                    newerTime = _sampleTimes[candidate];
                    candidate = PreviousSlot(candidate);
                    remaining--;
                }

                // At warm-up and after stalls, clamp to a real sample within the window.
                var olderSlot = remaining > 0 && _sampleTimes[candidate] >= oldestTime ? candidate : newerSlot;
                var fraction = olderSlot == newerSlot ? 0f :
                    (float)((newerTime - targetTime) / (newerTime - _sampleTimes[olderSlot]));
                strips[3 * strip] = newerSlot;
                strips[3 * strip + 1] = olderSlot;
                strips[3 * strip + 2] = fraction;
            }
        }
    }

    private (uint Width, uint Height) SlitScanTileSize() => TemporalSize(TemporalWidthLimit / 2, TemporalHeightLimit / 2);

    private unsafe int ApplySlitScan(int source, EffectDefinition effect, (uint Fbo, uint Texture) atlas,
        SlitScanHistory history, double seconds, bool paused)
    {
        var gl = _gl!;
        gl.Disable(EnableCap.Blend);
        if (history.NeedsSample(seconds, paused))
        {
            CaptureTemporalTile(source, atlas.Fbo, history.NextSlot, SlitScanGridSize, SlitScanTileSize());
            history.Add(seconds);
        }

        Span<float> strips = stackalloc float[SlitScanStripCount * 3];
        history.SelectStrips(seconds, effect.Parameter("timeSpan") * TemporalEffects.MaximumSlitScanSeconds, strips);
        const string key = "effect:slit-scan";
        var program = CachedProgram(key,
            static es => ShaderLibrary.Header(es) + BlendShaders.EffectMix + "\n" + SlitScanFragment);
        var destination = source == 0 ? 1 : 0;
        BindTarget(destination);
        Use(program, 0);
        BindInput(Target(source).Texture);
        gl.ActiveTexture(TextureUnit.Texture1);
        gl.BindTexture(TextureTarget.Texture2D, atlas.Texture);
        gl.Uniform1(program.Uniform("uAtlas"), 1);
        gl.Uniform1(program.Uniform("uDirection"), (int)Math.Round(effect.Parameter("direction") * 3));
        gl.Uniform1(program.Uniform("uMix"), (float)(effect.Amount * effect.Mix));
        gl.Uniform1(program.Uniform("uEffectBlend"), (int)effect.MixBlend);
        fixed (float* data = strips)
            gl.Uniform3(program.Uniform("uStrips[0]"), SlitScanStripCount, data);
        Draw();
        LastEffectPasses++;
        return destination;
    }

    private static readonly string SlitScanFragment = $$"""
        in vec2 vUv;
        out vec4 outputColor;
        uniform sampler2D uTexture;
        uniform sampler2D uAtlas;
        uniform int uDirection;
        uniform float uMix;
        uniform vec3 uStrips[{{SlitScanStripCount}}];
        const int GRID = {{SlitScanGridSize}};

        vec4 sampleFrame(int slot, vec4 current) {
            if (slot < 0) return current;
            vec2 tile = vec2(slot % GRID, slot / GRID);
            vec2 inset = (.5 * float(GRID)) / vec2(textureSize(uAtlas, 0));
            vec2 uv = (tile + clamp(vUv, inset, 1.0 - inset)) / float(GRID);
            return texture(uAtlas, uv);
        }

        void main() {
            float position = uDirection < 2 ? vUv.x : 1.0 - vUv.y;
            if ((uDirection & 1) != 0) position = 1.0 - position;
            int strip = min(int(position * float({{SlitScanStripCount}})), {{SlitScanStripCount - 1}});
            vec3 blend = uStrips[strip];
            vec4 source = texture(uTexture, vUv);
            vec4 old = sampleFrame(int(blend.x), source);
            if (blend.z > 0.0) old = mix(old, sampleFrame(int(blend.y), source), blend.z);
            outputColor = fluxMix(source, old, uMix);
        }
        """;
}
