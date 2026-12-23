using Silk.NET.OpenGL;

namespace VideoMixer.Desktop.Rendering;

internal sealed record BenchmarkTextureVisibility(bool? TextureNameVisible, bool? MatchingPixels, string? Error);

public sealed partial class MixerSurface
{
    private static ReadOnlySpan<byte> ProbeTexturePixels => [37, 141, 213, 163, 229, 59, 113, 87];
    private Action<GL?>? _textureProbeWork;
    private uint _textureProbeName;
    private bool _releaseTextureProbe;

    // The benchmark runs this before playback and samples only after its usual warm-up.
    internal async Task<BenchmarkTextureVisibility> ProbeTextureVisibilityAsync(MixerSurface other, CancellationToken cancellation)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        deadline.CancelAfter(TimeSpan.FromSeconds(4));
        try
        {
            var texture = await RunTextureProbeAsync(CreateProbeTexture, deadline.Token);
            return await other.RunTextureProbeAsync(gl => ReadProbeTexture(gl, texture), deadline.Token);
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            return new(null, null, "The texture visibility probe timed out.");
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            return new(null, null, error.Message);
        }
        finally
        {
            Volatile.Write(ref _releaseTextureProbe, true);
            RequestNextFrameRendering();
        }
    }

    private async Task<T> RunTextureProbeAsync<T>(Func<GL, T> run, CancellationToken cancellation)
    {
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Work(GL? gl)
        {
            if (cancellation.IsCancellationRequested) { completion.TrySetCanceled(cancellation); return; }
            if (gl is null) { completion.TrySetException(new IOException("The texture probe context was reset.")); return; }
            try { completion.TrySetResult(run(gl)); }
            catch (Exception error) { completion.TrySetException(error); }
        }

        Action<GL?> request = Work;
        if (Interlocked.CompareExchange(ref _textureProbeWork, request, null) is not null)
            throw new InvalidOperationException("A texture probe is already running.");
        try { RequestNextFrameRendering(); return await completion.Task.WaitAsync(cancellation); }
        finally { Interlocked.CompareExchange(ref _textureProbeWork, null, request); }
    }

    private unsafe uint CreateProbeTexture(GL gl)
    {
        gl.GetInteger(GetPName.TextureBinding2D, out var previous);
        try
        {
            _textureProbeName = gl.GenTexture();
            gl.BindTexture(TextureTarget.Texture2D, _textureProbeName);
            SetTextureOptions();
            fixed (byte* pixels = ProbeTexturePixels)
                gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.Rgba8, 2, 1, 0, PixelFormat.Rgba, PixelType.UnsignedByte, pixels);
            // Require visibility of completed texels in the other context, not timing of queued work.
            gl.Finish();
            return _textureProbeName;
        }
        finally { gl.BindTexture(TextureTarget.Texture2D, (uint)previous); }
    }

    private static unsafe BenchmarkTextureVisibility ReadProbeTexture(GL gl, uint texture)
    {
        // An unrelated local texture may have the same name. Compare all sentinel bytes.
        if (!gl.IsTexture(texture)) return new(false, false, null);
        gl.GetInteger(GetPName.ReadFramebufferBinding, out var previous);
        var framebuffer = gl.GenFramebuffer();
        try
        {
            gl.BindFramebuffer(FramebufferTarget.ReadFramebuffer, framebuffer);
            gl.FramebufferTexture2D(FramebufferTarget.ReadFramebuffer, FramebufferAttachment.ColorAttachment0, TextureTarget.Texture2D, texture, 0);
            if (gl.CheckFramebufferStatus(FramebufferTarget.ReadFramebuffer) != GLEnum.FramebufferComplete)
                return new(true, false, "The texture could not be read in the second context.");
            Span<byte> actual = stackalloc byte[8];
            actual.Clear();
            fixed (byte* pixels = actual)
                gl.ReadPixels(0, 0, 2, 1, PixelFormat.Rgba, PixelType.UnsignedByte, pixels);
            return new(true, actual.SequenceEqual(ProbeTexturePixels), null);
        }
        finally
        {
            gl.BindFramebuffer(FramebufferTarget.ReadFramebuffer, (uint)previous);
            gl.DeleteFramebuffer(framebuffer);
        }
    }

    private void RunTextureVisibilityProbe()
    {
        if (Volatile.Read(ref _releaseTextureProbe)) ReleaseProbeTexture();
        Interlocked.Exchange(ref _textureProbeWork, null)?.Invoke(_gl);
    }

    private void ReleaseProbeTexture()
    {
        if (_textureProbeName != 0) _gl!.DeleteTexture(_textureProbeName);
        _textureProbeName = 0;
        Volatile.Write(ref _releaseTextureProbe, false);
    }

    private void ResetTextureVisibilityProbe()
    {
        _textureProbeName = 0;
        Volatile.Write(ref _releaseTextureProbe, false);
        Interlocked.Exchange(ref _textureProbeWork, null)?.Invoke(null);
    }
}
