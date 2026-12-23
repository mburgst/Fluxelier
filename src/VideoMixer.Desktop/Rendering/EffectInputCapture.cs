using Silk.NET.OpenGL;
using VideoMixer.Core;
using VideoMixer.Media;

namespace VideoMixer.Desktop.Rendering;

public sealed partial class MixerSurface
{
    private sealed record EffectCapture(MixerProject Project,Guid EffectId,CancellationToken Cancellation,
        TaskCompletionSource<ThumbnailPixels> Completion);
    private EffectCapture? _effectCapture;

    // Request on the control owner. Only the matching GL callback reads pixels.
    internal async Task<ThumbnailPixels> CaptureEffectInputAsync(Guid effectId,CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation); deadline.CancelAfter(TimeSpan.FromSeconds(3));
        var request = new EffectCapture(engine.Project,effectId,deadline.Token,new(TaskCreationOptions.RunContinuationsAsynchronously));
        if (Interlocked.CompareExchange(ref _effectCapture,request,null) is not null) throw new InvalidOperationException("A color snapshot is already being captured.");
        try { RequestReadbackFrame(); return await request.Completion.Task.WaitAsync(deadline.Token); }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        { throw new TimeoutException("No preview frame available. Keep the main preview open and try again."); }
        finally { Interlocked.CompareExchange(ref _effectCapture,null,request); }
    }

    private unsafe void CaptureEffectInput(int source,EffectDefinition effect)
    {
        var request = _effectCapture;
        if (request is null || request.EffectId != effect.Id) return;
        Interlocked.CompareExchange(ref _effectCapture,null,request);
        if (request.Cancellation.IsCancellationRequested) { request.Completion.TrySetCanceled(); return; }
        if (!ReferenceEquals(request.Project,engine.Project)) { request.Completion.TrySetException(new InvalidOperationException("The session has changed.")); return; }
        uint texture = 0, framebuffer = 0;
        try
        {
            // One bounded readback on demand. No screen capture or per-frame CPU transfer.
            var largestSide = Math.Max(_width, _height);
            var boundedSide = Math.Min(ColorSampling.MaximumSnapshotSide, largestSide);
            var width = Math.Max(1, (int)((long)_width * boundedSide / largestSide));
            var height = Math.Max(1, (int)((long)_height * boundedSide / largestSide));
            var gl = _gl!; texture = gl.GenTexture(); framebuffer = gl.GenFramebuffer();
            BindInput(texture); SetTextureOptions();
            gl.TexImage2D(TextureTarget.Texture2D,0,InternalFormat.Rgba8,(uint)width,(uint)height,0,PixelFormat.Rgba,PixelType.UnsignedByte,null);
            gl.BindFramebuffer(FramebufferTarget.Framebuffer,framebuffer);
            gl.FramebufferTexture2D(FramebufferTarget.Framebuffer,FramebufferAttachment.ColorAttachment0,TextureTarget.Texture2D,texture,0);
            if (gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer) != GLEnum.FramebufferComplete) throw new IOException("Color snapshot framebuffer is incomplete.");
            if (!_programs.TryGetValue("sampling:copy",out var copy)) _programs["sampling:copy"] = copy = Compile(EffectShaders.Copy(_es));
            gl.Viewport(0,0,(uint)width,(uint)height); gl.Disable(EnableCap.Blend);
            Use(copy,0); BindInput(_targets[source].Texture); gl.Uniform1(copy.Uniform("uOpacity"),1f); Draw();
            var pixels = new byte[width*height*4];
            fixed (byte* pointer = pixels) gl.ReadPixels(0,0,(uint)width,(uint)height,PixelFormat.Rgba,PixelType.UnsignedByte,pointer);
            var row = new byte[width*4];
            for (var y=0;y<height/2;y++)
            {
                var top = pixels.AsSpan(y*row.Length,row.Length); var bottom = pixels.AsSpan((height-1-y)*row.Length,row.Length);
                top.CopyTo(row); bottom.CopyTo(top); row.CopyTo(bottom);
            }
            request.Completion.TrySetResult(new(width,height,pixels,true));
        }
        catch (Exception error) { request.Completion.TrySetException(error); }
        finally
        {
            if (framebuffer != 0) _gl!.DeleteFramebuffer(framebuffer);
            if (texture != 0) _gl!.DeleteTexture(texture);
            BindTarget(source);
        }
    }

    private void FailPendingCapture(string message)
    {
        var request = Interlocked.Exchange(ref _effectCapture,null);
        if (request is null) return;
        if (request.Cancellation.IsCancellationRequested) request.Completion.TrySetCanceled();
        else request.Completion.TrySetException(new InvalidOperationException(message));
    }
}
