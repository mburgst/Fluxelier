using Silk.NET.OpenGL;
using VideoMixer.Core;

namespace VideoMixer.Desktop.Rendering;

public sealed partial class MixerSurface
{
    internal int ResidentShaderTextures => _shaderFiles.Values.Sum(f => f.ChannelTextures.Count(t => t != 0));
    private unsafe void BindShaderChannels(ClipDefinition clip,GpuProgram program)
    {
        if (clip.Kind != SourceKind.Shader || !_shaderFiles.TryGetValue(clip.Id,out var file) || file.Asset is not { } asset) return;
        var gl = _gl!;
        try
        {
            for (var channel = 0; channel < 4; channel++)
            {
                var texture = asset.Textures.FirstOrDefault(t => t.Channel == channel);
                gl.ActiveTexture((TextureUnit)((int)TextureUnit.Texture1+channel));
                gl.Uniform1(program.Uniform("iChannel"+channel),channel+1);
                gl.Uniform1(program.Uniform($"iChannelTime[{channel}]"),0f); // Static images have no playback clock.
                gl.Uniform3(program.Uniform($"iChannelResolution[{channel}]"),(float)(texture?.Width ?? 0),(float)(texture?.Height ?? 0),texture is null ? 0f : 1f);
                if (texture is null) { gl.BindTexture(TextureTarget.Texture2D,0); continue; }
                if (file.ChannelTextures[channel] == 0)
                {
                    file.ChannelTextures[channel] = gl.GenTexture(); gl.BindTexture(TextureTarget.Texture2D,file.ChannelTextures[channel]);
                    gl.TexParameter(TextureTarget.Texture2D,TextureParameterName.TextureMinFilter,(int)(texture.Nearest ? TextureMinFilter.Nearest : TextureMinFilter.Linear));
                    gl.TexParameter(TextureTarget.Texture2D,TextureParameterName.TextureMagFilter,(int)(texture.Nearest ? TextureMagFilter.Nearest : TextureMagFilter.Linear));
                    var wrap = texture.Repeat ? TextureWrapMode.Repeat : TextureWrapMode.ClampToEdge;
                    gl.TexParameter(TextureTarget.Texture2D,TextureParameterName.TextureWrapS,(int)wrap);
                    gl.TexParameter(TextureTarget.Texture2D,TextureParameterName.TextureWrapT,(int)wrap);
                    var pixels = texture.Pixels;
                    if (texture.FlipY)
                    {
                        pixels = new byte[texture.Pixels.Length]; var stride = texture.Width*4;
                        for (var y = 0; y < texture.Height; y++) texture.Pixels.AsSpan(y*stride,stride).CopyTo(pixels.AsSpan((texture.Height-1-y)*stride,stride));
                    }
                    fixed (byte* data = pixels) gl.TexImage2D(TextureTarget.Texture2D,0,InternalFormat.Rgba8,(uint)texture.Width,(uint)texture.Height,0,PixelFormat.Rgba,PixelType.UnsignedByte,data);
                }
                else gl.BindTexture(TextureTarget.Texture2D,file.ChannelTextures[channel]);
            }
        }
        finally { gl.ActiveTexture(TextureUnit.Texture0); }
    }
    private void ReleaseChannels(ShaderFile file)
    {
        for (var i = 0; i < 4; i++) if (file.ChannelTextures[i] != 0) { _gl!.DeleteTexture(file.ChannelTextures[i]); file.ChannelTextures[i] = 0; }
        file.Asset = null;
    }
    private void ReleaseInactiveChannels()
    {
        var active = engine.Project.Layers.Where(l => IncludesLayer(l) && !l.Muted && _performance.Read(new(ControlAction.LayerOpacity,l.Id),l.Opacity)>0).SelectMany(l => new[] { l.ActiveClip?.Id,l.Transition?.Clip.Id }).OfType<Guid>().ToHashSet();
        foreach (var file in _shaderFiles) if (!active.Contains(file.Key)) ReleaseChannels(file.Value);
    }
}

