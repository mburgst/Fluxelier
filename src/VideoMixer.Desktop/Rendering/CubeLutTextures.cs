using Silk.NET.OpenGL;
using VideoMixer.Core;

namespace VideoMixer.Desktop.Rendering;

public sealed partial class MixerSurface
{
    private readonly Dictionary<CubeLutData, uint> _lutTextures = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<CubeLutData> _usedLutTextures = new(ReferenceEqualityComparer.Instance);
    internal int ResidentLutTextures => _lutTextures.Count;

    private unsafe void BindCubeLut(GpuProgram program, CubeLutData lut)
    {
        var gl = _gl!;
        gl.ActiveTexture(TextureUnit.Texture1);
        try
        {
            if (!_lutTextures.TryGetValue(lut, out var texture))
            {
                texture = gl.GenTexture();
                gl.BindTexture(TextureTarget.Texture3D, texture);
                gl.TexParameter(TextureTarget.Texture3D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Nearest);
                gl.TexParameter(TextureTarget.Texture3D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Nearest);
                gl.PixelStore(PixelStoreParameter.UnpackAlignment, 1);
                var size = (uint)lut.Size;
                var pixels = lut.CreateTexturePixels();
                fixed (ushort* input = pixels)
                    gl.TexImage3D(TextureTarget.Texture3D, 0, InternalFormat.Rgba16f, size, size, size,
                        0, PixelFormat.Rgba, PixelType.HalfFloat, input);
                _lutTextures.Add(lut, texture);
            }
            else gl.BindTexture(TextureTarget.Texture3D, texture);
            _usedLutTextures.Add(lut);
            gl.Uniform1(program.Uniform("uLut"), 1);
            gl.Uniform1(program.Uniform("uLutSize"), lut.Size);
            gl.Uniform3(program.Uniform("uLutMin"), lut.Minimum.Red, lut.Minimum.Green, lut.Minimum.Blue);
            gl.Uniform3(program.Uniform("uLutMax"), lut.Maximum.Red, lut.Maximum.Green, lut.Maximum.Blue);
        }
        finally { gl.ActiveTexture(TextureUnit.Texture0); }
    }

    private void RetireUnusedCubeLuts()
    {
        if (_lutTextures.Count == _usedLutTextures.Count) return;
        foreach (var lut in _lutTextures.Keys.Where(lut => !_usedLutTextures.Contains(lut)).ToArray())
        {
            _gl!.DeleteTexture(_lutTextures[lut]);
            _lutTextures.Remove(lut);
        }
    }
}
