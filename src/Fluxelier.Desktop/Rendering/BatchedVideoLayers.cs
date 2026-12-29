using Silk.NET.OpenGL;
using Fluxelier.Core;
using Fluxelier.Media;

namespace Fluxelier.Desktop.Rendering;

public sealed partial class MixerSurface
{
    private const int MaxBatchedVideoLayers = 8;
    private const string BatchedVideoProgram = "media:batched-videos";
    internal long BatchedVideoDraws { get; private set; }
    internal bool BatchedVideoProgramWarmed => _programs.ContainsKey(BatchedVideoProgram);
    private readonly record struct BatchedLayer(int Index, float Opacity, EffectKind? Effect, float Amount, float Mix);

    private bool TryRenderBatchedVideoLayers(out int destination)
    {
        destination = 2;
        if (UseLegacyGlSubmission || (!ReadyVjHandoffActive && !_multiLayerPreview) || StillScene is not null || media is null ||
            !_programs.TryGetValue(BatchedVideoProgram, out var program)) return false;

        var layers = engine.Project.Layers;
        Span<BatchedLayer> inputs = stackalloc BatchedLayer[MaxBatchedVideoLayers];
        var count = 0;
        for (var index = 0; index < layers.Count; index++)
        {
            var layer = layers[index];
            if (engine.Project.Hides(layer) || !IncludesLayer(layer) || layer.ActiveClip is not { } clip) continue;
            var opacity = _performance.ReadOpacity(layer);
            if (opacity <= 0) continue;
            if (count == inputs.Length || clip.Kind != SourceKind.Video || layer.Transition is not null ||
                !TryFindMediaCompositeStage(layer, clip, out var effect) ||
                effect is not null && !EffectShaders.SupportsBatchedMedia(effect.Kind)) return false;
            if (media.FrameFor(layer.Id) is not { Version: > 0 } frame) continue;
            // Hap needs the per-source fit and, for Hap Q, conversion from YCoCg.
            if (frame.Format != FrameFormat.Rgba) return false;
            inputs[count++] = new(index, (float)opacity, effect?.Kind, (float)(effect?.Amount ?? 0), (float)(effect?.Mix ?? 0));
        }
        if (count < 2) return false;

        Span<uint> textures = stackalloc uint[MaxBatchedVideoLayers];
        Span<float> settings = stackalloc float[MaxBatchedVideoLayers * 4];
        Span<int> effects = stackalloc int[MaxBatchedVideoLayers];
        var ready = 0;
        var effectCount = 0;
        foreach (var input in inputs[..count])
        {
            var layer = layers[input.Index];
            if (media.FrameFor(layer.Id) is not { Version: > 0 } frame) continue;
            var texture = BindMediaTexture(layer.Id, SourceKind.Video, frame, uploadScope: ReadUploadScope(layer, layer.ActiveClip!),
                bindShared: false);
            textures[ready] = texture.Name;
            settings[ready * 4] = input.Opacity;
            settings[ready * 4 + 1] = input.Amount;
            settings[ready * 4 + 2] = input.Mix;
            settings[ready * 4 + 3] = texture.Packed ? 1 : 0;
            effects[ready++] = input.Effect is { } stage ? (int)stage : -1;
            if (input.Effect is not null) effectCount++;
            BenchmarkSamples?.SampleSource(layer.Id, frame, texture.Version);
        }
        if (ready == 0)
        {
            BindTarget(destination, true, 1);
            return true;
        }

        // Match the final ping-pong destination used by the single-layer passes.
        destination = (ready & 1) == 1 ? 2 : 3;
        BindTarget(destination);
        var gl = _gl!;
        gl.Disable(EnableCap.Blend);
        Use(program, 0);
        for (var index = 0; index < ready; index++)
        {
            gl.ActiveTexture((TextureUnit)((int)TextureUnit.Texture0 + index));
            gl.BindTexture(TextureTarget.Texture2D, textures[index]);
        }
        gl.ActiveTexture(TextureUnit.Texture0);
        SetBatchedVideoUniforms(gl, program, ready, settings, effects);
        Draw();
        LastEffectPasses += effectCount;
        BatchedVideoDraws++;
        return true;
    }

    private unsafe void WarmBatchedVideoProgram()
    {
        if (UseLegacyGlSubmission || media is null) return;
        var gl = _gl!;
        uint input = 0, output = 0, framebuffer = 0;
        GpuProgram? program = null;
        try
        {
            program = Compile(EffectShaders.BatchedMedia(_es, MaxBatchedVideoLayers));
            // ANGLE may specialize the linked program on its first draw. Exercise the
            // RGBA8 path here, while this output is still attaching, on private scratch only.
            input = gl.GenTexture();
            BindInput(input);
            uint pixel = uint.MaxValue;
            gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.Rgba8, 1, 1, 0,
                PixelFormat.Rgba, PixelType.UnsignedByte, &pixel);
            SetTextureOptions();
            output = gl.GenTexture();
            BindInput(output);
            gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.Rgba8, 1, 1, 0,
                PixelFormat.Rgba, PixelType.UnsignedByte, null);
            framebuffer = gl.GenFramebuffer();
            gl.BindFramebuffer(FramebufferTarget.Framebuffer, framebuffer);
            gl.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0,
                TextureTarget.Texture2D, output, 0);
            if (gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer) != GLEnum.FramebufferComplete)
                throw new InvalidOperationException("The batched video warm-up target is unavailable.");

            gl.BindVertexArray(_vao);
            gl.Viewport(0, 0, 1, 1);
            gl.Disable(EnableCap.Blend);
            Use(program, 0);
            gl.Uniform3(program.Uniform("iResolution"), 1f, 1f, 1f);
            Span<int> samplers = stackalloc int[MaxBatchedVideoLayers];
            Span<int> effects = stackalloc int[MaxBatchedVideoLayers];
            Span<float> settings = stackalloc float[MaxBatchedVideoLayers * 4];
            settings.Clear();
            for (var index = 0; index < samplers.Length; index++)
            {
                samplers[index] = index;
                effects[index] = (int)EffectKind.Saturation;
                settings[index * 4] = .85f;
                settings[index * 4 + 1] = .6f;
                settings[index * 4 + 2] = 1f;
                settings[index * 4 + 3] = index & 1;
                gl.ActiveTexture((TextureUnit)((int)TextureUnit.Texture0 + index));
                gl.BindTexture(TextureTarget.Texture2D, input);
            }
            fixed (int* units = samplers)
                gl.Uniform1(program.Uniform("uLayers[0]"), (uint)samplers.Length, units);
            SetBatchedVideoUniforms(gl, program, samplers.Length, settings, effects);
            Draw();
            gl.Flush();
            if (gl.GetError() != GLEnum.NoError)
                throw new InvalidOperationException("The batched video warm-up draw failed.");
            _programs[BatchedVideoProgram] = program;
            program = null;
        }
        catch (InvalidOperationException error) { _failed[BatchedVideoProgram] = error.Message; }
        finally
        {
            gl.ActiveTexture(TextureUnit.Texture0);
            gl.BindVertexArray(0);
            gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
            if (framebuffer != 0) gl.DeleteFramebuffer(framebuffer);
            if (input != 0) gl.DeleteTexture(input);
            if (output != 0) gl.DeleteTexture(output);
            if (program is not null)
            {
                gl.UseProgram(0);
                gl.DeleteProgram(program.Handle);
            }
        }
    }

    private static unsafe void SetBatchedVideoUniforms(GL gl, GpuProgram program, int ready, Span<float> settings, Span<int> effects)
    {
        gl.Uniform1(program.Uniform("uLayerCount"), ready);
        fixed (int* kinds = effects)
        fixed (float* values = settings)
        {
            gl.Uniform1(program.Uniform("uEffects[0]"), (uint)ready, kinds);
            gl.Uniform4(program.Uniform("uLayerSettings[0]"), (uint)ready, values);
        }
    }
}
