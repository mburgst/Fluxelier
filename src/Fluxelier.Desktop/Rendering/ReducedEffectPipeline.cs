using Silk.NET.OpenGL;
using Fluxelier.Core;

namespace Fluxelier.Desktop.Rendering;

public sealed partial class MixerSurface
{
    // Effects use these two targets in series, separately in each GL context.
    private readonly (uint Fbo, uint Texture)[] _reducedEffectTargets = new (uint, uint)[2];
    private int _reducedEffectWidth, _reducedEffectHeight;
    private bool _reducedEffectTargetsUsed;
    internal (int Width, int Height) ReducedEffectBufferSize => (_reducedEffectWidth, _reducedEffectHeight);
    internal int ReducedEffectTargetAllocationCount { get; private set; }

    private int ApplyBlurredHighlights(int source, EffectDefinition effect)
    {
        EnsureReducedEffectTargets();
        ExtractHighlights(source, effect);
        var gl = _gl!;
        var blur = CachedProgram("bloom:blur", BloomShaders.Blur);

        // Radius is relative to image height. Halation uses a narrower kernel for its edge glow.
        var halation = effect.Kind == EffectKind.Halation;
        var radius = (float)effect.Parameter("radius") * (halation ? .035f : .05f) / 6;
        BindReducedEffectTarget(1);
        Use(blur, 0);
        BindInput(_reducedEffectTargets[0].Texture);
        gl.Uniform2(blur.Uniform("uStep"), radius * _height / _width, 0f);
        Draw();
        BindReducedEffectTarget(0);
        BindInput(_reducedEffectTargets[1].Texture);
        gl.Uniform2(blur.Uniform("uStep"), 0f, radius);
        Draw();
        LastEffectPasses += 2;
        return CompositeReducedEffect(source, effect, LightCompositeProgram(effect.Kind), 0);
    }

    private int ApplyLightRays(int source, EffectDefinition effect)
    {
        EnsureReducedEffectTargets();
        ExtractHighlights(source, effect);
        var rays = CachedProgram("light-rays:radial", BloomShaders.Rays);

        BindReducedEffectTarget(1);
        Use(rays, 0);
        BindInput(_reducedEffectTargets[0].Texture);
        _gl!.Uniform2(rays.Uniform("uOrigin"), (float)effect.Parameter("centerX"), 1f - (float)effect.Parameter("centerY"));
        _gl.Uniform1(rays.Uniform("uLength"), .05f + .95f * (float)effect.Parameter("length"));
        Draw();
        LastEffectPasses++;
        return CompositeReducedEffect(source, effect, LightCompositeProgram(), 1);
    }

    private int ApplyAnamorphicStreaks(int source, EffectDefinition effect)
    {
        EnsureReducedEffectTargets();
        ExtractHighlights(source, effect);
        var streaks = CachedProgram("anamorphic:streaks", BloomShaders.Streaks);

        var gl = _gl!;
        Use(streaks, 0);
        var input = 0;
        var step = 1f / _reducedEffectWidth;
        for (var pass = 0; pass < 3; pass++)
        {
            var output = 1 - input;
            BindReducedEffectTarget(output);
            BindInput(_reducedEffectTargets[input].Texture);
            gl.Uniform1(streaks.Uniform("uSeed"), pass == 0 ? 1 : 0);
            gl.Uniform1(streaks.Uniform("uStep"), step);
            gl.Uniform1(streaks.Uniform("uDecay"), MathF.Exp(-step / .073f));
            Draw();
            input = output;
            // Each pass reaches five steps further in either direction. A stride six times
            // longer joins those ranges without gaps even for a single selected texel.
            step *= 6;
        }
        LastEffectPasses += 3;
        return CompositeReducedEffect(source, effect, LightCompositeProgram(effect.Kind), input);
    }

    private int ApplyTiltShift(int source, EffectDefinition effect)
    {
        EnsureReducedEffectTargets();
        var downsample = CachedProgram("tilt-shift:downsample", TiltShiftShaders.Downsample);
        var blur = CachedProgram("tilt-shift:blur", TiltShiftShaders.Blur);
        var composite = CachedProgram("tilt-shift:composite", TiltShiftShaders.Composite);

        var gl = _gl!;
        var dx = 1f / _reducedEffectWidth;
        var dy = 1f / _reducedEffectHeight;
        BindReducedEffectTarget(0);
        gl.Disable(EnableCap.Blend);
        Use(downsample, 0);
        BindInput(_targets[source].Texture);
        gl.Uniform2(downsample.Uniform("uFootprint"), dx, dy);
        Draw();

        Use(blur, 0);
        var radius = Math.Max(1, (int)Math.Round(.055 * Math.Min(_reducedEffectWidth, _reducedEffectHeight)));
        gl.Uniform1(blur.Uniform("uRadius"), radius);
        BindReducedEffectTarget(1);
        BindInput(_reducedEffectTargets[0].Texture);
        gl.Uniform2(blur.Uniform("uTexelStep"), dx, 0f);
        Draw();
        BindReducedEffectTarget(0);
        BindInput(_reducedEffectTargets[1].Texture);
        gl.Uniform2(blur.Uniform("uTexelStep"), 0f, dy);
        Draw();
        LastEffectPasses += 3;
        return CompositeReducedEffect(source, effect, composite, 0);
    }

    private int ApplyImageParticles(int source, EffectDefinition effect, double seconds)
    {
        EnsureReducedEffectTargets();
        var dots = CachedProgram("image-particles:dots", ImageParticleShaders.Dots, ImageParticleShaders.Vertex);
        var composite = CachedProgram("image-particles:composite", ImageParticleShaders.Composite);

        var rows = 16 + (int)Math.Round(64 * effect.Parameter("density"));
        var columns = Math.Clamp((int)Math.Round((double)_width * rows / _height), 1, 144);
        var gl = _gl!;
        BindReducedEffectTarget(0);
        gl.ClearColor(0, 0, 0, 0);
        gl.Clear(ClearBufferMask.ColorBufferBit);
        BindInput(_targets[source].Texture);
        gl.Enable(EnableCap.Blend);
        gl.BlendFunc(BlendingFactor.One, BlendingFactor.OneMinusSrcAlpha);
        var count = (uint)(columns * rows);
        var linkStrength = (float)effect.Parameter("linkStrength");
        if (linkStrength > 0)
        {
            var links = CachedProgram("image-particles:links", ImageParticleShaders.Links, ImageParticleShaders.LinkVertex);
            UseParticleProgram(links, effect, seconds, columns, rows);
            gl.Uniform1(links.Uniform("uLinkStrength"), linkStrength);
            gl.Uniform1(links.Uniform("uLinkReach"), .03f + .25f * (float)effect.Parameter("linkReach"));
            gl.DrawArraysInstanced(PrimitiveType.Triangles, 0, 6, count * 2);
            LastEffectPasses++;
        }
        UseParticleProgram(dots, effect, seconds, columns, rows);
        gl.Uniform1(dots.Uniform("uDotSize"), (float)effect.Parameter("dotSize"));
        gl.DrawArraysInstanced(PrimitiveType.Triangles, 0, 6, count);
        LastEffectPasses++;
        return CompositeReducedEffect(source, effect, composite, 0);
    }

    private void UseParticleProgram(GpuProgram program, EffectDefinition effect, double seconds, int columns, int rows)
    {
        Use(program, seconds);
        var gl = _gl!;
        gl.Uniform2(program.Uniform("uGrid"), columns, rows);
        gl.Uniform1(program.Uniform("uAmount"), (float)effect.Amount);
        gl.Uniform1(program.Uniform("uMotion"), (float)effect.Parameter("motion"));
        gl.Uniform1(program.Uniform("uMinRadius"), .9f / _reducedEffectHeight);
    }

    private void ExtractHighlights(int source, EffectDefinition effect)
    {
        var extract = CachedProgram("light:extract", BloomShaders.Extract);
        BindReducedEffectTarget(0);
        _gl!.Disable(EnableCap.Blend);
        Use(extract, 0);
        BindInput(_targets[source].Texture);
        SetHighlightSelection(extract, effect);
        Draw();
        LastEffectPasses++;
    }

    private void SetHighlightSelection(GpuProgram program, EffectDefinition effect)
    {
        var (threshold, softness) = effect.Kind switch
        {
            EffectKind.AnamorphicStreaks => (.62f, .16f),
            EffectKind.LightRays => ((float)effect.Parameter("threshold"), .12f),
            _ => ((float)effect.Parameter("threshold"), (float)effect.Parameter("softness"))
        };
        _gl!.Uniform1(program.Uniform("uThreshold"), threshold);
        _gl.Uniform1(program.Uniform("uSoftness"), softness);
    }

    private GpuProgram LightCompositeProgram(EffectKind kind = EffectKind.Bloom)
    {
        var key = kind switch
        {
            EffectKind.Halation => "halation:composite",
            EffectKind.AnamorphicStreaks => "anamorphic:composite",
            _ => "light:composite"
        };
        if (!_programs.TryGetValue(key, out var composite))
            _programs[key] = composite = Compile(BloomShaders.Composite(_es, kind));
        return composite;
    }

    private int CompositeReducedEffect(int source, EffectDefinition effect, GpuProgram composite, int result)
    {
        var gl = _gl!;
        var destination = source == 0 ? 1 : 0;
        BindTarget(destination);
        gl.Disable(EnableCap.Blend);
        Use(composite, 0);
        BindInput(_targets[source].Texture);
        gl.ActiveTexture(TextureUnit.Texture1);
        gl.BindTexture(TextureTarget.Texture2D, _reducedEffectTargets[result].Texture);
        gl.Uniform1(composite.Uniform("uFiltered"), 1);
        gl.Uniform1(composite.Uniform("uAmount"), (float)effect.Amount);
        gl.Uniform1(composite.Uniform("uMix"), (float)effect.Mix);
        gl.Uniform1(composite.Uniform("uEffectBlend"), (int)effect.MixBlend);
        if (effect.Kind is EffectKind.Halation or EffectKind.AnamorphicStreaks)
            SetHighlightSelection(composite, effect);
        else if (effect.Kind == EffectKind.TiltShift)
        {
            var (sin, cos) = Math.SinCos((effect.Parameter("rotation") - .5) * Math.PI);
            gl.Uniform2(composite.Uniform("uBandCenter"), (float)effect.Parameter("centerX"), (float)effect.Parameter("centerY"));
            gl.Uniform2(composite.Uniform("uBandNormal"), (float)-sin, (float)cos);
            gl.Uniform1(composite.Uniform("uBandWidth"), (float)effect.Parameter("width"));
        }
        else if (effect.Kind == EffectKind.PixelSorting)
        {
            var (width, height) = PixelSortSize();
            gl.Uniform2(composite.Uniform("uGrid"), width, height);
            gl.Uniform1(composite.Uniform("uVertical"), effect.Parameter("direction") >= .5 ? 1 : 0);
        }
        Draw();
        LastEffectPasses++;
        return destination;
    }

    private void BindReducedEffectTarget(int index) => BindReducedEffectTarget(index, _reducedEffectWidth, _reducedEffectHeight);

    private void BindReducedEffectTarget(int index, int width, int height)
    {
        _gl!.BindFramebuffer(FramebufferTarget.Framebuffer, _reducedEffectTargets[index].Fbo);
        _gl.Viewport(0, 0, (uint)width, (uint)height);
    }

    private void EnsureReducedEffectTargets()
    {
        _reducedEffectTargetsUsed = true;
        var scale = Math.Min(.5, Math.Min(960.0 / _width, 540.0 / _height));
        var width = Math.Clamp((int)Math.Ceiling(_width * scale), 1, 960);
        var height = Math.Clamp((int)Math.Ceiling(_height * scale), 1, 540);
        if (_reducedEffectWidth == width && _reducedEffectHeight == height) return;
        ReleaseReducedEffectTargets();
        var gl = _gl!;
        try
        {
            for (var i = 0; i < _reducedEffectTargets.Length; i++)
            {
                // Publish each handle immediately so a partial allocation is also cleaned up.
                _reducedEffectTargets[i].Fbo = gl.GenFramebuffer();
                _reducedEffectTargets[i].Texture = gl.GenTexture();
                AttachColorStorage(_reducedEffectTargets[i], width, height, "Reduced effect framebuffer is incomplete.");
                ReducedEffectTargetAllocationCount++;
            }
            _reducedEffectWidth = width;
            _reducedEffectHeight = height;
        }
        catch { ReleaseReducedEffectTargets(); throw; }
    }

    private void ReleaseReducedEffectTargets()
    {
        ReleaseLumaMeshDepth();
        foreach (var target in _reducedEffectTargets) DeleteTarget(target);
        Array.Clear(_reducedEffectTargets);
        _reducedEffectWidth = 0;
        _reducedEffectHeight = 0;
    }
}
