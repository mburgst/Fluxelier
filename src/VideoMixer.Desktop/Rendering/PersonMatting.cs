using System.Diagnostics;
using Silk.NET.OpenGL;
using VideoMixer.Media;

namespace VideoMixer.Desktop.Rendering;

public sealed partial class MixerSurface
{
    private uint _personTexture;
    private PersonMatte? _residentPersonMatte;
    private bool _personTextureUsed;
    private bool _personInputUsed;
    private VideoFrame? _personInput;
    private long _personInputVersion;

    internal long RenderedPersonSourceVersion { get; private set; }

    private (long Version, PersonMatte? Mask) UploadPersonSample(Guid textureId, VideoFrame frame, PersonMatteFrame sample, bool paused)
    {
        _personInputUsed = true;
        if (!ReferenceEquals(_personInput, frame))
        {
            _personInput = frame;
            _personInputVersion = 0;
        }

        lock (sample.Image.SyncRoot)
        {
            var version = sample.SourceVersion;
            if (sample.Mask is { } matte && version > 0 && version >= _personInputVersion &&
                (version == frame.Version || (!paused && Stopwatch.GetElapsedTime(sample.CapturedAt).TotalMilliseconds <= 180)))
            {
                Upload(textureId, sample.Image);
                _personInputVersion = version;
                return (version, matte);
            }
        }

        _personInputVersion = Upload(textureId, frame);
        return (_personInputVersion, null);
    }

    private unsafe void BindPersonMatte(GpuProgram program, PersonMatte? matte)
    {
        var gl = _gl!;
        gl.Uniform1(program.Uniform("uHasPerson"), matte is null ? 0 : 1);
        if (matte is null) return;

        _personTextureUsed = true;
        gl.ActiveTexture(TextureUnit.Texture3);
        if (_personTexture == 0) _personTexture = gl.GenTexture();
        gl.BindTexture(TextureTarget.Texture2D, _personTexture);
        if (!ReferenceEquals(matte, _residentPersonMatte))
        {
            fixed (byte* pixels = matte.Pixels.AsSpan())
            {
                gl.PixelStore(PixelStoreParameter.UnpackAlignment, 1);
                if (_residentPersonMatte is null)
                {
                    SetTextureOptions();
                    gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.R8, PersonMatte.Size, PersonMatte.Size, 0,
                        PixelFormat.Red, PixelType.UnsignedByte, pixels);
                }
                else
                    gl.TexSubImage2D(TextureTarget.Texture2D, 0, 0, 0, PersonMatte.Size, PersonMatte.Size,
                        PixelFormat.Red, PixelType.UnsignedByte, pixels);
            }
            _residentPersonMatte = matte;
        }
        gl.Uniform1(program.Uniform("uPerson"), 3);
        gl.Uniform4(program.Uniform("uPersonBounds"), matte.Left, matte.Top, matte.Right, matte.Bottom);
    }

    private void ReleasePersonTexture()
    {
        if (_personTexture != 0) _gl!.DeleteTexture(_personTexture);
        _personTexture = 0;
        _residentPersonMatte = null;
    }

    private void RetireUnusedPersonSample()
    {
        if (!_personTextureUsed) ReleasePersonTexture();
        if (!_personInputUsed) { _personInput = null; _personInputVersion = 0; }
    }
}
