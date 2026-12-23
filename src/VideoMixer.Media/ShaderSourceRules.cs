using System.Text.RegularExpressions;

namespace VideoMixer.Media;

public static partial class ShaderSourceRules
{
    public static string Validate(string source,bool textureChannels = false)
    {
        if (System.Text.Encoding.UTF8.GetByteCount(source) > 128 * 1024) throw new InvalidDataException("Shader exceeds 128 KB.");
        var code = Comments().Replace(source, " ");
        if (!MainImage().IsMatch(code) || Version().IsMatch(code) || (!textureChannels && Channels().IsMatch(code)) || Main().IsMatch(code))
            throw new InvalidDataException("Shader needs mainImage, without #version, main(), or iChannel inputs. See samples/pulse.frag.");
        return source;
    }
    public static string ValidateShadertoy(string source,bool textureChannels = false)
    {
        Validate(source,textureChannels);
        var code = Comments().Replace(source," ");
        if (textureChannels && Channels().Matches(code).Any(m => m.Value is not ("iChannel0" or "iChannel1" or "iChannel2" or "iChannel3" or "iChannelResolution" or "iChannelTime")))
            throw new NotSupportedException("Only iChannel0–3, iChannelResolution and iChannelTime are supported.");
        if (Unsupported().IsMatch(code))
            throw new NotSupportedException("Unsupported shader inputs: iDate, audio, VR, custom uniforms and sampler declarations are not available. Image channels require local textures in a shader bundle.");
        if (Includes().IsMatch(code)) throw new NotSupportedException("External shader includes are not supported. Paste Common code before Image code.");
        return source;
    }
    public static int[] TextureChannels(string source) => Channels().Matches(Comments().Replace(source," "))
        .Where(m => m.Value is "iChannel0" or "iChannel1" or "iChannel2" or "iChannel3").Select(m => m.Value[^1]-'0').Distinct().Order().ToArray();
    internal static bool HasImageEntryPoint(string source) => MainImage().IsMatch(Comments().Replace(source," "));
    [GeneratedRegex(@"\b(iDate|iSampleRate|mainSound|mainVR|uTexture|uniform|sampler\w*)\b")]
    private static partial Regex Unsupported();
    [GeneratedRegex(@"^\s*#\s*include", RegexOptions.Multiline)]
    private static partial Regex Includes();
    [GeneratedRegex(@"/\*[\s\S]*?\*/|//[^\r\n]*")]
    private static partial Regex Comments();
    [GeneratedRegex(@"\bvoid\s+mainImage\s*\(")]
    private static partial Regex MainImage();
    [GeneratedRegex(@"^\s*#\s*version", RegexOptions.Multiline)]
    private static partial Regex Version();
    [GeneratedRegex(@"\biChannel\w*\b")]
    private static partial Regex Channels();
    [GeneratedRegex(@"\bvoid\s+main\s*\(")]
    private static partial Regex Main();
}
