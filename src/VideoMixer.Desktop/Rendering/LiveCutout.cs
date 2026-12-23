using Silk.NET.OpenGL;
using VideoMixer.Core;

namespace VideoMixer.Desktop.Rendering;

public sealed partial class MixerSurface
{
    private const double CutoutCalibrationSeconds = 1.35;
    private const uint CutoutMotionColumns = 20, CutoutMotionRows = 12;

    private int ApplyBackgroundCutout(int source, EffectDefinition effect, double seconds, TemporalInput input,
        TemporalHistory history, bool newSourceFrame, bool filePlate)
    {
        if (!_programs.TryGetValue("effect:live-cutout", out var program))
            _programs["effect:live-cutout"] = program = Compile(ShaderLibrary.Header(_es) + LiveCutoutFragment);

        var gl = _gl!;
        var destination = source == 0 ? 1 : 0;
        var (width, height) = TemporalSize();
        var plate = history.Targets[0];
        var mask = history.Targets[1];
        if (!filePlate && history.CutoutMotion.Texture == 0)
            history.CutoutMotion = CreateTemporalTarget(CutoutMotionColumns, CutoutMotionRows + 1);
        var motion = history.CutoutMotion;
        var threshold = effect.Parameter("threshold");
        var softness = effect.Parameter("softness");
        var refineFile = filePlate && HandCutoutEffect.IsAssisted(effect);
        var refreshOnQuiet = !filePlate && effect.Id != input.SourceEffect;
        var update = !history.Seeded || newSourceFrame;
        if (!history.Seeded) history.PlateStarted = seconds;

        gl.Disable(EnableCap.Blend);
        Use(program, 0);
        BindInput(Target(source).Texture);
        gl.Uniform1(program.Uniform("uPlate"), 1);
        gl.Uniform1(program.Uniform("uAux"), 2);
        gl.Uniform1(program.Uniform("uFilePlate"), filePlate ? 1 : 0);
        gl.Uniform1(program.Uniform("uRefineFile"), refineFile ? 1 : 0);
        gl.Uniform1(program.Uniform("uRefreshOnQuiet"), refreshOnQuiet ? 1 : 0);
        if (!history.Seeded || (!filePlate && update && seconds - history.PlateStarted < CutoutCalibrationSeconds))
        {
            // Bootstrap the plate before requiring several seconds of quiet for a later refresh.
            BindCutoutTextures(0, 0);
            gl.BindFramebuffer(FramebufferTarget.Framebuffer, plate.Fbo);
            gl.Viewport(0, 0, width, height);
            DrawMode(0);
            if (!filePlate) SaveMotionGrid(0);
        }
        else if (update || (history.CutoutMaskReady && (threshold != history.CutoutThreshold || softness != history.CutoutSoftness)))
        {
            if (update && !filePlate)
            {
                // Reuse one pixel of the free ping-pong target for the exposure and activity estimate.
                if (!_programs.TryGetValue("effect:live-cutout-statistics", out var statisticsProgram))
                    _programs["effect:live-cutout-statistics"] = statisticsProgram = Compile(ShaderLibrary.Header(_es) + CutoutStatisticsFragment);
                Use(statisticsProgram, 0);
                BindCutoutTextures(plate.Texture, motion.Texture);
                gl.Uniform1(statisticsProgram.Uniform("uPlate"), 1);
                gl.Uniform1(statisticsProgram.Uniform("uAux"), 2);
                var ticks = (float)Math.Clamp(Math.Round((seconds - history.SampleTime) * 30), 1, 8);
                gl.Uniform1(statisticsProgram.Uniform("uTickStep"), ticks);
                BindTarget(destination);
                gl.Viewport(0, 0, 1, 1);
                Draw();
                LastEffectPasses++;

                Use(program, 0);
                var statistics = Target(destination).Texture;
                if (refreshOnQuiet)
                {
                    // The original Motion cutout refreshes the plate after sustained stillness.
                    BindCutoutTextures(0, statistics);
                    gl.BindFramebuffer(FramebufferTarget.Framebuffer, plate.Fbo);
                    gl.Viewport(0, 0, width, height);
                    DrawMode(5);
                }
                SaveMotionGrid(statistics);
            }

            BindCutoutTextures(plate.Texture, motion.Texture);
            BindTarget(destination);
            gl.Viewport(0, 0, width, height);
            gl.Uniform2(program.Uniform("uDifference"), (float)threshold, (float)Math.Max(1d / 255, softness * .3));
            DrawMode(2);
            BindCutoutTextures(0, Target(destination).Texture);
            gl.BindFramebuffer(FramebufferTarget.Framebuffer, mask.Fbo);
            gl.Viewport(0, 0, width, height);
            gl.Uniform2(program.Uniform("uMaskSize"), (int)width, (int)height);
            DrawMode(7);
            history.CutoutMaskReady = true;
            history.CutoutThreshold = threshold;
            history.CutoutSoftness = softness;
        }
        if (update)
        {
            history.Seeded = true;
            history.SampledFrame = input.Frame;
            history.SampledVersion = input.FrameVersion;
            history.SampleTime = seconds;
        }

        BindCutoutTextures(refineFile ? plate.Texture : 0, history.CutoutMaskReady ? mask.Texture : 0);
        BindTarget(destination);
        gl.Uniform1(program.Uniform("uMix"), (float)(effect.Mix * effect.Amount));
        var person = refineFile && history.CutoutMaskReady && effect.Id == input.PersonEffect ? input.Person : null;
        BindPersonMatte(program, person);
        if (person is not null) BindSourceView(program, SourceView(input.Framing, input.Frame, seconds));
        if (person is not null) RenderedPersonSourceVersion = input.FrameVersion;
        var hand = history.CutoutMaskReady && effect.Id == input.SourceEffect ? input.Hand : null;
        gl.Uniform1(program.Uniform("uHandActive"), hand is null ? 0 : 1);
        if (hand is not null && input.Frame is { } frame)
        {
            SetHandGeometry(program, hand, (float)frame.Width / frame.Height, 1);
            RenderedHand = hand;
        }
        DrawMode(history.CutoutMaskReady ? 3 : 4);
        return destination;

        void BindCutoutTextures(uint plateTexture, uint auxiliaryTexture)
        {
            gl.ActiveTexture(TextureUnit.Texture1);
            gl.BindTexture(TextureTarget.Texture2D, plateTexture);
            gl.ActiveTexture(TextureUnit.Texture2);
            gl.BindTexture(TextureTarget.Texture2D, auxiliaryTexture);
        }

        void SaveMotionGrid(uint statistics)
        {
            BindCutoutTextures(0, statistics);
            gl.BindFramebuffer(FramebufferTarget.Framebuffer, motion.Fbo);
            gl.Viewport(0, 0, CutoutMotionColumns, CutoutMotionRows + 1);
            gl.Uniform1(program.Uniform("uSeedGrid"), statistics == 0 ? 1 : 0);
            DrawMode(6);
        }

        void DrawMode(int mode)
        {
            gl.Uniform1(program.Uniform("uMode"), mode);
            Draw();
            LastEffectPasses++;
        }
    }

    private const string CutoutShaderInputs = """
        uniform sampler2D uTexture;
        uniform sampler2D uPlate;
        uniform sampler2D uAux;
        const float biasRange = .24;
        const float settleTicks = 158.5; // 159 ticks at 30 Hz.
        const ivec2 motionSize = ivec2(20, 12);
        vec2 motionUV(ivec2 cell) { return (vec2(cell) + .5) / vec2(motionSize); }
        """;

    private const string CutoutStatisticsFragment = CutoutShaderInputs + "\n" + """
        out vec4 outputColor;
        uniform float uTickStep;

        vec3 estimateBias() {
            vec3 shifts[15];
            vec2 size = vec2(textureSize(uPlate, 0));
            for (int i = 0; i < 15; ++i) {
                vec2 uv = vec2(.1 + .2 * float(i % 5), .25 + .25 * float(i / 5));
                uv = (floor(uv * size) + .5) / size;
                vec4 now = texture(uTexture, uv);
                vec4 reference = texture(uPlate, uv);
                shifts[i] = min(now.a, reference.a) > .5 ? now.rgb / now.a - reference.rgb / reference.a : vec3(0.0);
            }
            // Sort each color independently so a foreground change in a minority of samples does not shift the plate.
            for (int i = 1; i < 15; ++i) {
                for (int j = i; j > 0; --j) {
                    vec3 lower = min(shifts[j-1], shifts[j]);
                    shifts[j] = max(shifts[j-1], shifts[j]);
                    shifts[j-1] = lower;
                }
            }
            return clamp(shifts[7] / (2.0 * biasRange) + .5, 0.0, 1.0);
        }

        float quietState() {
            float last = texelFetch(uAux, ivec2(0, motionSize.y), 0).a;
            int changed = 0;
            for (int y = 0; y < motionSize.y; ++y) {
                for (int x = 0; x < motionSize.x; ++x) {
                    ivec2 cell = ivec2(x, y);
                    vec4 delta = abs(texture(uTexture, motionUV(cell)) - texelFetch(uAux, cell, 0));
                    if (max(max(delta.r, delta.g), max(delta.b, delta.a)) > .106) ++changed;
                    if (changed >= 9) return 0.0;
                }
            }
            // Small isolated changes slow the timer without undoing several seconds of quiet.
            float step = changed >= 4 ? -3.0 * uTickStep : uTickStep;
            return clamp(floor(last * 255.0 + .5) + step, 0.0, 255.0) / 255.0;
        }

        void main() { outputColor = vec4(estimateBias(), quietState()); }
        """;

    private const string LiveCutoutFragment = CutoutShaderInputs + "\n" + HandMaskFunctions + "\n" + """
        in vec2 vUv;
        out vec4 outputColor;
        uniform vec2 uDifference;
        uniform float uMix;
        uniform int uMode;
        uniform int uSeedGrid;
        uniform int uFilePlate;
        uniform int uRefineFile;
        uniform sampler2D uPerson;
        uniform vec4 uSourceView;
        uniform vec4 uPersonBounds;
        uniform int uHasPerson;
        uniform int uRefreshOnQuiet;
        uniform int uHandActive;
        uniform ivec2 uMaskSize;

        float maskAt(ivec2 cell) {
            return texelFetch(uAux, clamp(cell, ivec2(0), uMaskSize - 1), 0).r;
        }

        float fillMask(ivec2 cell) {
            float center = maskAt(cell);
            float support = max(max(maskAt(cell + ivec2(1,0)), maskAt(cell - ivec2(1,0))),
                max(maskAt(cell + ivec2(0,1)), maskAt(cell - ivec2(0,1))));
            float filtered = min(center, support);
            if (filtered > .98) return filtered;
            // A supported rim can fill a palm interior even when some colors match the reference.
            vec4 rim = vec4(0.0);
            for (int step = 1; step <= 8; ++step) {
                ivec2 x = ivec2(step, 0);
                ivec2 y = ivec2(0, step);
                rim = max(rim, vec4(maskAt(cell-x), maskAt(cell+x), maskAt(cell-y), maskAt(cell+y)));
            }
            return max(filtered, min(min(rim.r, rim.g), min(rim.b, rim.a)));
        }

        float maxChannel(vec3 rgb) { return max(rgb.r, max(rgb.g, rgb.b)); }

        float plateGain(vec3 current, vec3 reference) {
            return dot(current, reference) / max(dot(reference, reference), 1e-5);
        }

        float materialChange(vec3 current, vec3 reference) {
            return maxChannel(abs(current - plateGain(current, reference) * reference));
        }

        float plateOpening(vec4 current, vec4 reference) {
            if (min(current.a, reference.a) < .99) return 0.0;

            vec3 plate = reference.rgb;
            float colorSpread = maxChannel(plate) - min(plate.r, min(plate.g, plate.b));
            float coloredPlate = smoothstep(.09, .15, colorSpread);
            if (coloredPlate <= 0.0) return 0.0;

            float gain = plateGain(current.rgb, plate);
            float sameMaterial = 1.0 - smoothstep(.018, .038, maxChannel(abs(current.rgb - gain * plate)));
            float currentSpread = maxChannel(current.rgb) - min(current.r, min(current.g, current.b));
            float relativeSpread = currentSpread / max(gain * colorSpread, 1e-4);
            // A shadow also retains the plate's relative color spread; similarly colored fabric can lose it.
            float shadowedPlate = smoothstep(.44, .58, gain) * smoothstep(.83, .92, relativeSpread);
            float litPlate = smoothstep(.66, .78, gain);
            float exposureMatch = max(litPlate, shadowedPlate) * (1.0 - smoothstep(1.18, 1.38, gain));
            return coloredPlate * sameMaterial * exposureMatch;
        }

        float refinePerson(vec4 current, float matte) {
            if (current.a < .99) return matte;

            vec2 uv = (vec2(vUv.x, 1.0 - vUv.y) - .5) * uSourceView.xy + uSourceView.zw;
            vec2 margin = max(vec2(.04), (uPersonBounds.zw - uPersonBounds.xy) * vec2(.35, .28));
            if (any(lessThan(uv, uPersonBounds.xy - margin)) || any(greaterThan(uv, uPersonBounds.zw + margin)))
                return matte;

            vec3 plate = texture(uPlate, vUv).rgb;
            float probability = texture(uPerson, uv).r;
            float chroma = materialChange(current.rgb, plate);
            float difference = max(maxChannel(abs(current.rgb - plate)), 2.1 * chroma);
            // Only promote pixels the captured plate actually explains as new foreground.
            float filled = smoothstep(.82, .96, probability) * smoothstep(.035, .07, difference);
            // Near the person, a change in plate brightness alone is weak foreground evidence.
            float support = max(smoothstep(.55, .77, probability), smoothstep(.021, .06, chroma));
            // Deep occlusion supported by the person mask also covers dark hands, shoes and clothing.
            if (maxChannel(plate) > .25) {
                float occlusion = 1.0 - smoothstep(.18, .23, plateGain(current.rgb, plate));
                support = max(support, occlusion * smoothstep(.60, .73, probability));
            }
            return max(matte * support, filled);
        }

        vec4 refineEdge(vec4 current, float matte) {
            if (matte < .008 || current.a < .99) return current * matte;

            vec2 stepUv = max(2.0 / vec2(textureSize(uAux, 0)), vec2(1.0 / 128.0, 1.0 / 72.0));
            float left = texture(uAux, vUv - vec2(stepUv.x, 0)).r;
            float right = texture(uAux, vUv + vec2(stepUv.x, 0)).r;
            float bottom = texture(uAux, vUv - vec2(0, stepUv.y)).r;
            float top = texture(uAux, vUv + vec2(0, stepUv.y)).r;
            if (min(min(left, right), min(bottom, top)) > .8) return current * matte;

            vec3 plate = texture(uPlate, vUv).rgb;
            vec2 inward = vec2(right - left, top - bottom);
            float edge = length(inward);
            if (edge > .22) {
                vec2 coreUv = vUv + (inward / edge) * stepUv * 2.5;
                if (texture(uAux, coreUv).r > .9) {
                    vec3 foreground = texture(uTexture, coreUv).rgb;
                    vec3 contrast = foreground - plate;
                    float contrastSquared = dot(contrast, contrast);
                    if (contrastSquared > .018) {
                        vec3 difference = current.rgb - plate;
                        float coverage = clamp(dot(difference, contrast) / contrastSquared, 0.0, 1.0);
                        float residual = maxChannel(abs(difference - contrast * coverage));
                        // Trust a nearby foreground color only where the current pixel fits the mixture.
                        float confidence = 1.0 - smoothstep(.025, .09, residual);
                        matte = min(matte, mix(matte, coverage, confidence));
                    }
                }
            }
            // Recover premultiplied foreground from the source and its captured background plate.
            return vec4(clamp(current.rgb - (1.0 - matte) * plate, 0.0, matte), matte);
        }

        void main() {
            if (uMode == 6) {
                ivec2 cell = ivec2(gl_FragCoord.xy);
                outputColor = cell.y < motionSize.y ? texture(uTexture, motionUV(cell))
                    : (uSeedGrid == 1 ? vec4(0.0) : texelFetch(uAux, ivec2(0), 0));
                return;
            }
            if (uMode == 7) {
                outputColor = vec4(fillMask(ivec2(gl_FragCoord.xy)));
                return;
            }
            vec4 current = texture(uTexture, vUv);
            if (uMode == 0) {
                outputColor = current;
            } else if (uMode == 5) {
                if (texelFetch(uAux, ivec2(0), 0).a * 255.0 < settleTicks) discard;
                outputColor = current;
            } else if (uMode == 2) {
                vec4 reference = texture(uPlate, vUv);
                vec4 exposure = uFilePlate == 1 ? vec4(.5, .5, .5, 0.0) : texelFetch(uAux, ivec2(0, motionSize.y), 0);
                vec3 bias = (exposure.rgb - .5) * (2.0 * biasRange);
                vec3 corrected = clamp(reference.rgb + reference.a * bias, 0.0, reference.a);
                vec4 delta = abs(current - vec4(corrected, reference.a));
                float change = max(max(delta.r, delta.g), max(delta.b, delta.a));
                if (uRefineFile == 1 && min(current.a, reference.a) > .99)
                    change = max(change, 2.1 * materialChange(current.rgb, corrected));
                float alpha = uRefreshOnQuiet == 1 && exposure.a * 255.0 >= settleTicks ? 0.0
                    : smoothstep(uDifference.x, uDifference.x + uDifference.y, max(0.0, change - 2.0 / 255.0));
                outputColor = vec4(alpha);
            } else if (uMode == 3) {
                float mask = texture(uAux, vUv).r;
                if (uHasPerson == 1) mask = refinePerson(current, mask);
                if (uHandActive == 1) mask = max(mask, handAlpha(vec2(vUv.x, 1.0 - vUv.y)));
                // A coarse silhouette or spatial fill can bridge an opening between limbs.
                // Give pixels matching the colored plate the last word before edge reconstruction.
                if (uRefineFile == 1 && mask > .008) mask *= 1.0 - plateOpening(current, texture(uPlate, vUv));
                vec4 foreground = uRefineFile == 1 ? refineEdge(current, mask) : current * mask;
                outputColor = mix(current, foreground, uMix);
            } else {
                outputColor = current * (1.0 - uMix);
            }
        }
        """;
}
