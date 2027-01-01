namespace Fluxelier.Core;

public static class ClipPresentation
{
    public static string ResourceUsage(int clips, int patches)
    {
        var direct = clips == 1 ? "1 clip" : $"{clips} clips";
        var nested = patches == 1 ? "1 node patch" : $"{patches} node patches";
        if (clips == 0) return patches == 0 ? "not in use" : nested;
        return patches == 0 ? direct : $"{direct} · {nested}";
    }

    // Origin and playable format are separate: a downloaded YouTube clip still uses the video decoder.
    public static string TypeLabel(ClipDefinition clip)
    {
        if (clip.Kind == SourceKind.LiveCapture) return "CAPTURE";
        if (clip.Kind == SourceKind.Spout) return "SPOUT";
        if (clip.Kind == SourceKind.Patch) return "PATCH";
        if (Uri.TryCreate(clip.OriginUrl, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
        {
            if (IsHost(uri.Host, "youtube.com") || IsHost(uri.Host, "youtu.be")) return "YOUTUBE";
            if (IsHost(uri.Host, "shadertoy.com")) return "SHADERTOY";
        }
        return clip.Kind switch
        {
            SourceKind.Image => "IMAGE", SourceKind.Video => "VIDEO",
            SourceKind.Gif => clip.Kind.IsAnimatedPng(clip.Source) ? "APNG" : "GIF",
            SourceKind.Shader => "SHADER",
            _ when GeneratorCatalog.DrawnBy(clip)?.Isf is { } shader => shader.FromGlsl ? "GLSL" : "ISF",
            _ when GeneratorCatalog.IsTitle(clip.Source) => "TEXT",
            _ when ColorFill.Supports(clip) => "COLOR",
            _ when GeneratorCatalog.IsBlank(clip) => "BLANK",
            _ when GeneratorCatalog.IsAdjustment(clip) => "ADJUST",
            _ => "GENERATOR"
        };
    }
    private static bool IsHost(string host, string expected) => host.Equals(expected, StringComparison.OrdinalIgnoreCase) || host.EndsWith("."+expected, StringComparison.OrdinalIgnoreCase);
}
