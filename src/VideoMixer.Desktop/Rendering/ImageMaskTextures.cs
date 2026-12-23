using Silk.NET.OpenGL;
using VideoMixer.Core;

namespace VideoMixer.Desktop.Rendering;

public sealed partial class MixerSurface
{
    private readonly Dictionary<ImageMaskData, uint> _maskTextures = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<ImageMaskData> _usedMaskTextures = new(ReferenceEqualityComparer.Instance);
    internal int ResidentMaskTextures => _maskTextures.Count;

    private unsafe void BindImageMask(ImageMaskData image)
    {
        var gl = _gl!;
        gl.ActiveTexture(TextureUnit.Texture2);
        try
        {
            if (!_maskTextures.TryGetValue(image, out var texture))
            {
                var pixels = image.ReadPixels();
                texture = gl.GenTexture(); gl.BindTexture(TextureTarget.Texture2D, texture);
                _maskTextures.Add(image, texture);
                SetTextureOptions();
                gl.PixelStore(PixelStoreParameter.UnpackAlignment, 1);
                fixed (byte* data = pixels)
                    gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.RG8, (uint)image.Width, (uint)image.Height,
                        0, PixelFormat.RG, PixelType.UnsignedByte, data);
            }
            else gl.BindTexture(TextureTarget.Texture2D, texture);
            _usedMaskTextures.Add(image);
        }
        finally { gl.ActiveTexture(TextureUnit.Texture0); }
    }

    private void RetireUnusedImageMasks()
    {
        if (_maskTextures.Count == _usedMaskTextures.Count) return;
        foreach (var image in _maskTextures.Keys.Where(image => !_usedMaskTextures.Contains(image)).ToArray())
        {
            _gl!.DeleteTexture(_maskTextures[image]);
            _maskTextures.Remove(image);
        }
    }
}
