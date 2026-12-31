using Avalonia;
using Silk.NET.OpenGL;
using Fluxelier.Core;
using Fluxelier.Media;

namespace Fluxelier.Desktop.Rendering;

public sealed partial class MixerSurface
{
    private long _renderedCanvasSequence;
    private bool _renderedForMirrors;
    internal bool ShareIdenticalAvaloniaImages { get; init; }
    internal bool PaceReadyOutputProduction { get; init; }
    internal bool LimitQueuedVjProduction { get; init; } = true;
    internal MixerEngine OutputEngine => engine;
    internal MediaPool? OutputMedia => media;
    internal bool ShareVjComposition { get; init; }

    private OutputImageKey? ReadOutputImageKey(PixelSize pixels)
    {
        if ((_renderedCanvasSequence == 0 && !_renderedForMirrors) || !_canPresentUnwarped || TestPattern != OutputTestPattern.Off ||
            RenderError is not null) return null;
        return new(_renderedCanvasSequence, pixels, _outputAspect, OutputMaster);
    }

    private readonly record struct OutputImageKey(long Canvas, PixelSize Size, double Aspect, float Master);

    internal bool AcceptsSharedComposition(int width, int height)
    {
        if (!ShareVjComposition || width != _width || height != _height) return false;
        var config = OutputOverride ?? engine.Project.Outputs;
        return config.Enabled && (OutputProfileId is not { } id ||
            config.Profiles.Any(profile => profile.Id == id && !profile.UseSelectedLayers &&
                !profile.Slices.Any(slice => slice.Enabled && slice.Input != OutputSliceSource.Profile)));
    }

    private int CountShareableCanvasLayers(int width, int height)
    {
        var project = engine.Project;
        if (SplitOutput || !ShareVjComposition || !_paceSharedUploads || !_outputConfig.Enabled || _missingOutput ||
            _outputProfile is { UseSelectedLayers: true } || project.Show.CrossfadeEnabled ||
            (project.MasterEffectsEnabled && project.MasterEffects.Count != 0) || _performance.HasOverrides ||
            width > 1920 || height > 1080) return 0;

        var layers = 0;
        foreach (var layer in project.Layers)
        {
            if (project.Hides(layer) || layer.Opacity <= 0 || layer.ActiveClip is not { } clip) continue;
            if (layer.Transition is not null || !TryFindMediaCompositeStage(layer, clip, out _))
                return 0;
            layers++;
        }
        return layers;
    }

    private uint RenderOutputCanvas(int width, int height, BenchmarkFrameTimeline? timeline, ulong fence)
    {
        var layers = _recordingAlpha ? 0 : CountShareableCanvasLayers(width, height);
        var sharing = layers >= 2 ? MediaSharing : null;
        _renderedForMirrors = sharing is not null && _canPresentUnwarped && TestPattern == OutputTestPattern.Off &&
            _readyOutput?.CanOmitCanvasCopy() == true;
        if (_renderedForMirrors) sharing = null;

        timeline?.Mark(BenchmarkFramePhase.GlCanvasReadStart, fence);
        var canvas = 0u;
        var found = sharing is not null && sharing.TryReadCanvas(this, width, height, out canvas, out _renderedCanvasSequence);
        timeline?.Mark(BenchmarkFramePhase.GlCanvasReadEnd, fence);
        if (found) return canvas;

        if (sharing is not null && !UseLegacyGlSubmission)
        {
            timeline?.Mark(BenchmarkFramePhase.GlCanvasTargetRentStart, fence);
            var direct = sharing.TryBeginDirectCanvas(this, width, height);
            timeline?.Mark(BenchmarkFramePhase.GlCanvasTargetRentEnd, fence);
            if (direct.Fbo != 0)
                return RenderDirectCanvas(sharing, layers % 2 == 0 ? 3 : 2, direct, timeline, fence);
        }

        var composite = RenderCompositedShow(timeline, fence);
        if (sharing is not null && StillScene is null && RenderError is null)
        {
            timeline?.Mark(BenchmarkFramePhase.GlCanvasCopyStart, fence);
            _renderedCanvasSequence = sharing.CopyCanvas(this, width, height, composite);
            timeline?.Mark(BenchmarkFramePhase.GlCanvasCopyEnd, fence);
        }
        return _targets[composite].Texture;
    }

    private int RenderCompositedShow(BenchmarkFrameTimeline? timeline, ulong fence)
    {
        timeline?.Mark(BenchmarkFramePhase.GlShowStart, fence);
        var composition = RenderShow();
        timeline?.Mark(BenchmarkFramePhase.GlShowEnd, fence);
        _gl!.Disable(EnableCap.Blend);
        var composite = ApplyChain(composition, engine.Project.MasterEffects, clock.Elapsed.TotalSeconds,
            engine.Project.MasterEffectsEnabled, _masterSources.Finish(Guid.Empty));
        timeline?.Mark(BenchmarkFramePhase.GlMasterEffectsEnd, fence);
        return composite;
    }

    private uint RenderDirectCanvas(D3d11MediaSharing sharing, int target, (uint Fbo, uint Texture) direct,
        BenchmarkFrameTimeline? timeline, ulong fence)
    {
        var local = _targets[target];
        _targets[target] = direct;
        try
        {
            var composite = RenderCompositedShow(timeline, fence);
            if (RenderError is null)
            {
                // A video can gain or lose its first frame during this render. The actual
                // composition target wins; copy only when the predicted parity changed.
                var copied = composite != target;
                if (copied)
                {
                    timeline?.Mark(BenchmarkFramePhase.GlCanvasCopyStart, fence);
                    BlitComposition(composite, direct.Fbo);
                    timeline?.Mark(BenchmarkFramePhase.GlCanvasCopyEnd, fence);
                }
                _renderedCanvasSequence = sharing.CommitDirectCanvas(this, direct.Texture, copied);
            }
            return _targets[composite].Texture;
        }
        finally { _targets[target] = local; }
    }

    private void BlitComposition(int source, uint destinationFramebuffer)
    {
        var gl = _gl!;
        gl.BindFramebuffer(FramebufferTarget.ReadFramebuffer, Target(source).Fbo);
        gl.BindFramebuffer(FramebufferTarget.DrawFramebuffer, destinationFramebuffer);
        gl.BlitFramebuffer(0, 0, _width, _height, 0, 0, _width, _height, ClearBufferMask.ColorBufferBit,
            BlitFramebufferFilter.Nearest);
    }

    internal void CopyCompositionTo(int source, uint destination)
    {
        var gl = _gl!;
        var read = Target(source);
        var scratch = Target(source == 2 ? 3 : 2);
        gl.BindFramebuffer(FramebufferTarget.ReadFramebuffer, read.Fbo);
        gl.BindFramebuffer(FramebufferTarget.DrawFramebuffer, scratch.Fbo);
        gl.FramebufferTexture2D(FramebufferTarget.DrawFramebuffer, FramebufferAttachment.ColorAttachment0,
            TextureTarget.Texture2D, destination, 0);
        try
        {
            if (gl.CheckFramebufferStatus(FramebufferTarget.DrawFramebuffer) != GLEnum.FramebufferComplete)
                throw new InvalidOperationException("The shared canvas is not renderable.");
            gl.BlitFramebuffer(0, 0, _width, _height, 0, 0, _width, _height, ClearBufferMask.ColorBufferBit,
                BlitFramebufferFilter.Nearest);
        }
        finally
        {
            gl.FramebufferTexture2D(FramebufferTarget.DrawFramebuffer, FramebufferAttachment.ColorAttachment0,
                TextureTarget.Texture2D, scratch.Texture, 0);
        }
    }
}
