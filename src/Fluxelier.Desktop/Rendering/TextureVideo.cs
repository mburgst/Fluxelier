using System.Numerics;
using Fluxelier.Media;
using Silk.NET.OpenGL;

namespace Fluxelier.Desktop.Rendering;

/// <summary>Hap videos: the graphics card takes the pictures as they are in the file.</summary>
public sealed partial class MixerSurface
{
    private const InternalFormat Dxt1 = (InternalFormat)0x83F0, Dxt5 = (InternalFormat)0x83F3;
    private byte[] _unpackedPixels = [];

    /// <summary>Without it, the few machines that cannot read these textures unpack them on the processor.</summary>
    internal bool ReadsPackedTextures { get; private set; }
    /// <summary>For tests: how many pictures went to the graphics card without being unpacked.</summary>
    internal long PackedTextureUploads { get; private set; }

    /// <summary>Where the canvas lies on a source, what its colors stand for, and whether it is so large that one sample per pixel would miss parts of it.</summary>
    private readonly record struct SourceView(Vector4 Area, bool YCoCg = false, bool Fine = false)
    {
        internal static readonly SourceView Whole = new(new(1, 1, .5f, .5f));
    }

    private void FindPackedTextures()
    {
        var found = 0;
        _gl!.GetInteger(GetPName.NumExtensions, out var count);
        for (var index = 0u; index < count; index++)
            found |= _gl.GetStringS(StringName.Extensions, index) switch
            {
                "GL_EXT_texture_compression_s3tc" => 3,
                "GL_EXT_texture_compression_dxt1" => 1,
                "GL_ANGLE_texture_compression_dxt5" => 2,
                _ => 0
            };
        ReadsPackedTextures = found == 3;
    }

    /// <summary>Fits a texture into the canvas of its clip and leaves the rest transparent, as FFmpeg does with ordinary pixels.</summary>
    private SourceView FittedView(TextureState texture)
    {
        if (texture.Frame is not { } frame || !texture.KeepsFileSize) return SourceView.Whole;
        var aspect = (double)texture.Width / texture.Height * frame.Canvas.Height / frame.Canvas.Width;
        var (width, height) = aspect > 1 ? (1d, aspect) : (1 / aspect, 1d);
        return new(new((float)width, (float)height, .5f, .5f), texture.Format == FrameFormat.YCoCg, texture.Width * width > _width * 1.3);
    }

    /// <summary>Call under the lock of the frame.</summary>
    private unsafe void UploadPackedTexture(TextureState state, VideoFrame frame)
    {
        var gl = _gl!;
        if (state.Native is not null) ReleaseMediaTexture(state);
        var changesStorage = state.Texture == 0 || state.Format != frame.Format || state.Width != frame.Width || state.Height != frame.Height;
        if (state.Texture == 0) state.Texture = gl.GenTexture();
        BindInput(state.Texture);
        var format = frame.Format == FrameFormat.Dxt1 ? Dxt1 : Dxt5;
        var pixels = frame.Pixels;
        fixed (byte* pointer = pixels)
        {
            if (changesStorage)
            {
                SetTextureOptions();
                gl.CompressedTexImage2D(TextureTarget.Texture2D, 0, format, (uint)frame.Width, (uint)frame.Height, 0, (uint)pixels.Length, pointer);
            }
            else gl.CompressedTexSubImage2D(TextureTarget.Texture2D, 0, 0, 0, (uint)frame.Width, (uint)frame.Height, format, (uint)pixels.Length, pointer);
        }
        PackedTextureUploads++;
    }

    /// <summary>Call under the lock of the frame.</summary>
    private byte[] UnpackPixels(VideoFrame frame)
    {
        var bytes = frame.Width * frame.Height * 4;
        if (_unpackedPixels.Length != bytes) _unpackedPixels = new byte[bytes];
        frame.CopyRgba(_unpackedPixels);
        return _unpackedPixels;
    }
}
