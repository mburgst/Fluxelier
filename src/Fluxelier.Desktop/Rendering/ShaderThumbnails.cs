using System.Collections.Concurrent;
using Silk.NET.OpenGL;
using Fluxelier.Core;
using Fluxelier.Media;

namespace Fluxelier.Desktop.Rendering;

public sealed partial class MixerSurface
{
    private readonly ConcurrentQueue<PosterRequest> _posterRequests = new();
    private readonly ConcurrentQueue<CompileRequest> _compileRequests = new();
    private sealed record CompileRequest(string? Source,IsfFilter? Filter,TaskCompletionSource Completion,CancellationToken Cancellation);
    private uint _posterFbo, _posterTexture;
    private sealed record PosterRequest(ClipDefinition Clip, ShaderRead? Shader, TaskCompletionSource<ThumbnailPixels> Completion, CancellationToken Cancellation);

    internal Task ValidateShaderAsync(ShaderAsset asset,CancellationToken cancellation)
    {
        asset.Validate();
        return ValidateShaderSourceAsync(asset.Source,cancellation);
    }

    // Source from ShaderAsset.Load has already passed the rules for its actual file format.
    internal Task ValidateIsfAsync(IsfFilter filter, CancellationToken cancellation) => ValidateAsync(null, filter, cancellation);
    internal Task ValidateShaderSourceAsync(string source, CancellationToken cancellation) => ValidateAsync(source, null, cancellation);

    private async Task ValidateAsync(string? source, IsfFilter? filter, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation); deadline.CancelAfter(TimeSpan.FromSeconds(10));
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _compileRequests.Enqueue(new(source,filter,completion,deadline.Token)); RequestNextFrameRendering();
        try { await completion.Task.WaitAsync(deadline.Token); }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested && !cancellation.IsCancellationRequested)
        { throw new TimeoutException("GPU shader validation timed out. Keep the validation window visible and try again."); }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        { throw new InvalidOperationException("The GPU validation context was reset. Try the check again."); }
    }

    private void CompileNextShader()
    {
        if (!_compileRequests.TryDequeue(out var request)) return;
        if (request.Cancellation.IsCancellationRequested) { request.Completion.TrySetCanceled(); return; }
        try
        {
            var program = request.Filter is { } filter ? CompileIsf(filter) : Compile(ShaderLibrary.Fragment(_es,request.Source!));
            _gl!.DeleteProgram(program.Handle);
            request.Completion.TrySetResult();
        }
        catch (Exception error) { request.Completion.TrySetException(new InvalidDataException("Shader does not compile on this GPU: "+error.Message)); }
    }

    internal async Task<ThumbnailPixels> CaptureThumbnailAsync(ClipDefinition clip, CancellationToken cancellation)
    {
        // The media browser asks for files that no clip uses yet.
        if (clip.Kind == SourceKind.Shader && IsfFilter.IsIsf(clip.Source)) clip = await Task.Run(() => MediaImport.FromFile(clip.Source), cancellation) with { Id = clip.Id };
        var shader = clip.Kind == SourceKind.Shader ? await Task.Run(() => ReadShader(clip.Source), cancellation) : null;
        var completion = new TaskCompletionSource<ThumbnailPixels>(TaskCreationOptions.RunContinuationsAsynchronously);
        _posterRequests.Enqueue(new(clip, shader, completion, cancellation));
        RequestNextFrameRendering();
        try { return await completion.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellation); }
        catch (TimeoutException)
        {
            // WaitAsync leaves the queued request intact. Retire it before the cache can retry.
            completion.TrySetCanceled();
            throw;
        }
    }

    private unsafe void RenderOneThumbnail(int framebuffer, int fullWidth, int fullHeight)
    {
        CompileNextShader(); // Compile/link only; no draw, live-program replacement or preview-cache pollution.
        PosterRequest? request = null;
        while (_posterRequests.TryDequeue(out var candidate))
        {
            if (candidate.Completion.Task.IsCompleted) continue;
            if (candidate.Cancellation.IsCancellationRequested) { candidate.Completion.TrySetCanceled(); continue; }
            request = candidate; break;
        }
        if (request is null) return;
        var previousError = RenderError;
        try
        {
            const int width = ThumbnailExtractor.Width, height = ThumbnailExtractor.Height;
            if (_posterFbo == 0)
            {
                _posterFbo = _gl!.GenFramebuffer(); _posterTexture = _gl.GenTexture();
                BindInput(_posterTexture); SetTextureOptions();
                _gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.Rgba8, width, height, 0, PixelFormat.Rgba, PixelType.UnsignedByte, null);
                _gl.BindFramebuffer(FramebufferTarget.Framebuffer, _posterFbo);
                _gl.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, TextureTarget.Texture2D, _posterTexture, 0);
                if (_gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer) != GLEnum.FramebufferComplete) throw new IOException("Preview framebuffer is incomplete.");
            }
            if (request.Shader is { } shader)
            {
                if (!_shaderFiles.TryGetValue(request.Clip.Id, out var file)) _shaderFiles[request.Clip.Id] = file = new();
                ApplyShader(file, request.Clip, shader);
            }
            var program = ProgramFor(request.Clip) ?? throw new InvalidDataException(RenderError ?? "Shader preview failed.");
            _gl!.BindFramebuffer(FramebufferTarget.Framebuffer, _posterFbo);
            _gl.Viewport(0, 0, width, height); _gl.Disable(EnableCap.Blend);
            _gl.ClearColor(0, 0, 0, 0); _gl.Clear(ClearBufferMask.ColorBufferBit);
            Use(program, 2.0);
            _gl.Uniform3(program.Uniform("iResolution"), (float)width, (float)height, 1f);
            BindShaderChannels(request.Clip,program);
            BindGeneratorInputs(request.Clip,program,request.Clip.Id,1.15,0,still: true);
            Draw();
            if (GeneratorCatalog.DrawnBy(request.Clip) is { Isf: { } filter } drawing && IsfProgram(filter) is { } drawn)
            {
                Use(drawn, 2.0);
                _gl.Uniform3(drawn.Uniform("iResolution"), (float)width, (float)height, 1f);
                BindInput(Target(0).Texture);
                BindIsf(drawn, drawing, filter);
                Draw();
            }
            var pixels = new byte[width*height*4];
            fixed (byte* data = pixels) _gl.ReadPixels(0, 0, width, height, PixelFormat.Rgba, PixelType.UnsignedByte, data);
            var row = new byte[width*4];
            for (var y = 0; y < height/2; y++)
            {
                var top = pixels.AsSpan(y*row.Length, row.Length); var bottom = pixels.AsSpan((height-1-y)*row.Length, row.Length);
                top.CopyTo(row); bottom.CopyTo(top); row.CopyTo(bottom);
            }
            request.Completion.TrySetResult(new(width, height, pixels, true));
        }
        catch (Exception error) { request.Completion.TrySetException(error); }
        finally
        {
            ReleaseInactiveChannels();
            // A broken inactive clip preview must not replace the live program's diagnostics/state.
            RenderError = previousError;
            _gl!.BindFramebuffer(FramebufferTarget.Framebuffer, (uint)framebuffer);
            _gl.Viewport(0, 0, (uint)fullWidth, (uint)fullHeight);
        }
    }
}
