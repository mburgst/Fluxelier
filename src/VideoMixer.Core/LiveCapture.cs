namespace VideoMixer.Core;

public static class SourceKindExtensions
{
    public static bool IsFileBacked(this SourceKind kind) =>
        kind is SourceKind.Image or SourceKind.Video or SourceKind.Gif or SourceKind.Shader;

    public static bool IsLiveInput(this SourceKind kind) => kind is SourceKind.LiveCapture or SourceKind.Spout;
}

public static class SpoutSenderName
{
    public static bool IsValid(string? name) =>
        name is { Length: > 0 and <= 255 } && name.AsSpan().Trim().Length == name.Length &&
        !name.Any(c => char.IsControl(c) || c == '\\');
}

/// <summary>The persistent, case-sensitive alternative device name reported by the Windows capture provider.</summary>
public static class LiveCaptureDeviceId
{
    private const string Prefix = "@device_";

    public static bool IsValid(string? id) =>
        id is { Length: > 8 and <= 2048 } && id.StartsWith(Prefix, StringComparison.Ordinal) &&
        !char.IsWhiteSpace(id[^1]) && !id.Any(c => char.IsControl(c) || c is ':' or '"');
}
