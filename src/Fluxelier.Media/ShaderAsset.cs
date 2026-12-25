using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Fluxelier.Media;

public sealed record ShaderTextureInput(int Channel,string Path,bool Nearest = false,bool Repeat = true,bool FlipY = true,string Attribution = "");
// Pixels are straight-alpha RGBA, rows top-to-bottom. No external paths or downloads in a bundle.
public sealed record ShaderTexture(int Channel,int Width,int Height,byte[] Pixels,bool Nearest,bool Repeat,bool FlipY,string SourceName,string Attribution);
public sealed record ShaderAsset(int Version,string Source,ShaderTexture[] Textures,string Name = "",string OriginUrl = "",string Attribution = "")
{
    public const int MaximumBytes = 7*1024*1024;
    public const int MaximumDimension = 512;
    public static bool IsBundle(string path) => Path.GetExtension(path).Equals(".vmshader",StringComparison.OrdinalIgnoreCase);
    public ShaderAsset Validate()
    {
        if (Version != 1 || Source is null || Textures is null || Textures.Length > 4) throw new InvalidDataException("Invalid shader bundle version or texture list.");
        if (Name is null || Name.Length > 512 || OriginUrl is null || OriginUrl.Length > 2048 || Attribution is null || Attribution.Length > 8192)
            throw new InvalidDataException("Invalid shader bundle attribution.");
        if (OriginUrl.Length > 0)
        {
            try { ShadertoyLink.Parse(OriginUrl); }
            catch (FormatException) { throw new InvalidDataException("Invalid shader bundle origin URL."); }
        }
        ShaderSourceRules.ValidateShadertoy(Source,Textures.Length > 0);
        var channels = new HashSet<int>();
        foreach (var texture in Textures)
            if (texture is null || texture.Channel is < 0 or > 3 || !channels.Add(texture.Channel) ||
                texture.Width is < 1 or > MaximumDimension || texture.Height is < 1 or > MaximumDimension ||
                texture.Pixels is null || texture.Pixels.Length != texture.Width*texture.Height*4 ||
                texture.SourceName is null || texture.SourceName.Length > 512 || texture.Attribution is null || texture.Attribution.Length > 4096)
                throw new InvalidDataException("Invalid shader texture: use unique channels 0–3 and RGBA images up to 512 × 512.");
        foreach (var channel in ShaderSourceRules.TextureChannels(Source))
            if (!channels.Contains(channel)) throw new InvalidDataException($"iChannel{channel} needs a local image. Select it in Textures before importing.");
        return this;
    }
    public byte[] Serialize()
    {
        Validate(); var bytes = JsonSerializer.SerializeToUtf8Bytes(this);
        if (bytes.Length > MaximumBytes) throw new InvalidDataException("Shader bundle exceeds 7 MB.");
        return bytes;
    }
    public static ShaderAsset Parse(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length > MaximumBytes) throw new InvalidDataException("Shader bundle exceeds 7 MB.");
        try
        {
            return (JsonSerializer.Deserialize<ShaderAsset>(bytes,new JsonSerializerOptions { MaxDepth = 8,
                UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, AllowDuplicateProperties = false }) ??
                throw new InvalidDataException("Empty shader bundle.")).Validate();
        }
        catch (JsonException error) { throw new InvalidDataException("Invalid shader bundle JSON.",error); }
    }
    public static ShaderAsset Load(string path)
    {
        // Editors may replace the file meanwhile. A file that is still being written is refused rather than read in part.
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        var bundle = IsBundle(path);
        if (stream.Length > (bundle ? MaximumBytes : 128*1024)) throw new InvalidDataException("Shader source exceeds its size limit.");
        var bytes = new byte[(int)stream.Length]; stream.ReadExactly(bytes);
        if (bundle) return Parse(bytes);
        // Local GLSL retains its existing contract; imported Shadertoy code is validated more strictly.
        using var reader = new StreamReader(new MemoryStream(bytes),Encoding.UTF8,detectEncodingFromByteOrderMarks:true);
        return new(1,ShaderSourceRules.Validate(reader.ReadToEnd()),[]);
    }
}
