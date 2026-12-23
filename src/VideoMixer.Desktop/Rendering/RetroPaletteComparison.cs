using System.Collections.Immutable;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Controls;
using Avalonia.Threading;
using Silk.NET.OpenGL;
using VideoMixer.Core;
using VideoMixer.Media;

namespace VideoMixer.Desktop.Rendering;

internal sealed class RetroPaletteComparison : OpenGlControlBase
{
    private sealed record Preview(ThumbnailPixels Image, ImmutableArray<uint> Colors, float Method, float Strength, float CellSize, float Zoom, Point Center);
    private readonly record struct PaneLayout(int RightOffset, int X, int Bottom, int Width, int Height);
    internal const int PaneGap = 12;
    private static readonly Point ImageCenter = new(.5, .5);
    private static readonly Cursor PanCursor = new(StandardCursorType.Hand);
    private static readonly Cursor DragCursor = new(StandardCursorType.SizeAll);

    private Preview? _preview;
    private IPointer? _panPointer;
    private Point _lastPanPosition;
    private Size _panSize;
    private ThumbnailPixels? _uploaded;
    private TaskCompletionSource<ThumbnailPixels>? _capture;
    private GL? _gl;
    private GpuProgram? _program;
    private uint _vao, _texture;
    private string? _error;
    public event Action<string?>? RenderErrorChanged;

    public RetroPaletteComparison() => SizeChanged += (_, _) =>
    {
        EndPan();
        RequestNextFrameRendering();
    };

    public void Show(ThumbnailPixels image, ImmutableArray<uint> colors, double method, double strength, double cellSize, double zoom)
    {
        var old = Volatile.Read(ref _preview);
        var sameImage = ReferenceEquals(old?.Image, image);
        if (!sameImage || old!.Zoom != (float)zoom) EndPan();
        var center = sameImage ? ClampCenter(old!.Center, zoom) : ImageCenter;
        Volatile.Write(ref _preview, new(image, colors, (float)method, (float)strength, (float)cellSize, (float)zoom, center));
        UpdatePointerCursor();
        RequestNextFrameRendering();
    }

    public void CenterView()
    {
        EndPan();
        if (Volatile.Read(ref _preview) is not { } preview || preview.Center == ImageCenter) return;
        Volatile.Write(ref _preview, preview with { Center = ImageCenter });
        RequestNextFrameRendering();
    }

    public void Clear()
    {
        Volatile.Write(ref _preview, null);
        EndPan();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (e.Handled || _panPointer is not null || e.Pointer.Type != PointerType.Mouse ||
            e.GetCurrentPoint(this).Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed ||
            Volatile.Read(ref _preview) is not { Zoom: > 1 } preview) return;

        var position = e.GetPosition(this);
        var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        var size = PixelSize.FromSize(Bounds.Size, scale);
        var pane = FitPanes(size.Width, size.Height, scale, preview.Image);
        var left = new Rect(pane.X / scale, (size.Height - pane.Bottom - pane.Height) / scale,
            pane.Width / scale, pane.Height / scale);
        var right = new Rect(left.X + pane.RightOffset / scale, left.Y, left.Width, left.Height);
        if (left.Width <= 0 || left.Height <= 0 || !left.Contains(position) && !right.Contains(position)) return;

        _panPointer = e.Pointer;
        _lastPanPosition = position;
        _panSize = left.Size;
        e.Pointer.Capture(this);
        UpdatePointerCursor();
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!ReferenceEquals(_panPointer, e.Pointer)) return;
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || Volatile.Read(ref _preview) is not { Zoom: > 1 } preview)
        {
            EndPan();
            return;
        }
        var position = e.GetPosition(this);
        var delta = position - _lastPanPosition;
        _lastPanPosition = position;
        var center = ClampCenter(new(preview.Center.X - delta.X / (_panSize.Width * preview.Zoom),
            preview.Center.Y - delta.Y / (_panSize.Height * preview.Zoom)), preview.Zoom);
        if (center != preview.Center)
        {
            Volatile.Write(ref _preview, preview with { Center = center });
            RequestNextFrameRendering();
        }
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!ReferenceEquals(_panPointer, e.Pointer) || e.InitialPressMouseButton != MouseButton.Left) return;
        EndPan();
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (ReferenceEquals(_panPointer, e.Pointer)) EndPan();
    }

    private void EndPan()
    {
        var pointer = _panPointer;
        _panPointer = null;
        if (pointer?.Captured == this) pointer.Capture(null);
        UpdatePointerCursor();
    }

    private void UpdatePointerCursor() =>
        Cursor = _panPointer is not null ? DragCursor : Volatile.Read(ref _preview) is { Zoom: > 1 } ? PanCursor : null;

    private static Point ClampCenter(Point center, double zoom)
    {
        var half = .5 / zoom;
        return new(Math.Clamp(center.X, half, 1 - half), Math.Clamp(center.Y, half, 1 - half));
    }

    private static PaneLayout FitPanes(int width, int height, double scale, ThumbnailPixels image)
    {
        var gap = Math.Min(width / 3, (int)Math.Round(PaneGap * scale));
        var paneWidth = (width - gap) / 2;
        if (paneWidth < 1 || height < 1) return default;
        var fit = Math.Min(paneWidth / (double)image.Width, height / (double)image.Height);
        var fittedWidth = Math.Clamp((int)Math.Round(image.Width * fit), 1, paneWidth);
        var fittedHeight = Math.Clamp((int)Math.Round(image.Height * fit), 1, height);
        return new(paneWidth + gap, (paneWidth - fittedWidth) / 2, (height - fittedHeight) / 2, fittedWidth, fittedHeight);
    }

    protected override void OnOpenGlInit(GlInterface gl)
    {
        _gl = GL.GetApi(gl.GetProcAddress);
        _vao = _gl.GenVertexArray();
        _texture = _gl.GenTexture();
    }

    protected override void OnOpenGlRender(GlInterface gl, int framebuffer)
    {
        if (_gl is not { } api) return;
        var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        var size = PixelSize.FromSize(Bounds.Size, scale);
        try
        {
            api.BindFramebuffer(FramebufferTarget.Framebuffer, (uint)framebuffer);
            api.Disable(EnableCap.ScissorTest);
            api.Disable(EnableCap.Blend);
            api.Disable(EnableCap.DepthTest);
            api.ClearColor(0, 0, 0, 0);
            api.Clear(ClearBufferMask.ColorBufferBit);
            if (Volatile.Read(ref _preview) is not { } preview) return;
            var pane = FitPanes(size.Width, size.Height, scale, preview.Image);
            if (pane.Width == 0) return;

            var es = GlVersion.Type == GlProfileType.OpenGLES;
            var program = _program ??= GpuProgram.Compile(api, ShaderLibrary.Vertex(es, zoom: true), EffectShaders.Fragment(es, EffectKind.RetroPalette));
            api.BindVertexArray(_vao);
            api.ActiveTexture(TextureUnit.Texture0);
            api.BindTexture(TextureTarget.Texture2D, _texture);
            if (!ReferenceEquals(preview.Image, _uploaded)) Upload(api, preview.Image);
            api.UseProgram(program.Handle);
            api.Uniform1(program.Uniform("uTexture"), 0);
            api.Uniform1(program.Uniform("uMix"), 1f);
            api.Uniform1(program.Uniform("uPreviewZoom"), preview.Zoom);
            api.Uniform2(program.Uniform("uPreviewCenter"), (float)preview.Center.X, (float)(1 - preview.Center.Y));
            api.Uniform3(program.Uniform("iResolution"), (float)preview.Image.Width, (float)preview.Image.Height, 1f);
            api.Uniform1(program.Uniform("u_ditherMethod"), preview.Method);
            api.Uniform1(program.Uniform("u_ditherStrength"), preview.Strength);
            api.Uniform1(program.Uniform("u_ditherSize"), preview.CellSize);
            RetroPaletteShaders.BindCustomColors(api, program, preview.Colors);

            DrawPane(pane.X, 0f);
            DrawPane(pane.RightOffset + pane.X, 1f);
            UpdateError(null);
            CompleteCapture(api, size.Width, size.Height);

            void DrawPane(int left, float amount)
            {
                api.Viewport(left, pane.Bottom, (uint)pane.Width, (uint)pane.Height);
                api.Uniform1(program.Uniform("uAmount"), amount);
                api.DrawArrays(PrimitiveType.Triangles, 0, 3);
            }
        }
        catch (Exception error)
        {
            UpdateError(error.Message);
            Interlocked.Exchange(ref _capture, null)?.TrySetException(error);
        }
    }

    private unsafe void Upload(GL gl, ThumbnailPixels image)
    {
        var pixels = new byte[image.Rgba.Length];
        var stride = image.Width * 4;
        for (var y = 0; y < image.Height; y++)
            image.Rgba.AsSpan(y * stride, stride).CopyTo(pixels.AsSpan((image.Height - 1 - y) * stride, stride));
        if (!image.Premultiplied)
            for (var i = 0; i < pixels.Length; i += 4)
                for (var channel = 0; channel < 3; channel++)
                    pixels[i + channel] = (byte)((pixels[i + channel] * pixels[i + 3] + 127) / 255);

        gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Nearest);
        gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Nearest);
        gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
        gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
        fixed (byte* data = pixels)
            gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.Rgba8, (uint)image.Width, (uint)image.Height, 0,
                PixelFormat.Rgba, PixelType.UnsignedByte, data);
        _uploaded = image;
    }

    internal async Task<ThumbnailPixels> CaptureAsync()
    {
        var request = new TaskCompletionSource<ThumbnailPixels>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (Interlocked.CompareExchange(ref _capture, request, null) is not null)
            throw new InvalidOperationException("The palette comparison already has a pending capture.");
        try
        {
            RequestNextFrameRendering();
            return await request.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally { Interlocked.CompareExchange(ref _capture, null, request); }
    }

    private unsafe void CompleteCapture(GL gl, int width, int height)
    {
        if (Volatile.Read(ref _capture) is not { } capture) return;
        var pixels = new byte[checked(width * height * 4)];
        fixed (byte* data = pixels)
            gl.ReadPixels(0, 0, (uint)width, (uint)height, PixelFormat.Rgba, PixelType.UnsignedByte, data);
        var row = new byte[width * 4];
        for (var y = 0; y < height / 2; y++)
        {
            var top = pixels.AsSpan(y * row.Length, row.Length);
            var bottom = pixels.AsSpan((height - 1 - y) * row.Length, row.Length);
            top.CopyTo(row);
            bottom.CopyTo(top);
            row.CopyTo(bottom);
        }
        capture.TrySetResult(new(width, height, pixels, true));
    }

    private void UpdateError(string? message)
    {
        if (_error == message) return;
        _error = message;
        Dispatcher.UIThread.Post(() => RenderErrorChanged?.Invoke(message));
    }

    protected override void OnOpenGlDeinit(GlInterface gl)
    {
        if (_gl is { } api)
        {
            if (_program is not null) api.DeleteProgram(_program.Handle);
            api.DeleteTexture(_texture);
            api.DeleteVertexArray(_vao);
        }
        ResetContext();
    }

    protected override void OnOpenGlLost() => ResetContext();

    private void ResetContext()
    {
        _gl?.Dispose();
        _gl = null;
        _vao = _texture = 0;
        _program = null;
        _uploaded = null;
        Interlocked.Exchange(ref _capture, null)?.TrySetException(new InvalidOperationException("The palette preview was closed or reset."));
    }
}
