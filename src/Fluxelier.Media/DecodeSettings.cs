using Fluxelier.Core;

namespace Fluxelier.Media;

public sealed record DecodeSettings(int Width, int Height, int FramesPerSecond = 30)
{
    internal const int MaximumWidth = 3840;
    internal const int MaximumHeight = 2160;
    internal const int NativeEdgeLimit = 16384;
    internal const int NativePixelLimit = 8192 * 4320;
    internal bool UseDedicatedFrameReader { get; init; }
    internal bool NativeSize { get; init; }
    internal bool ScaleWholeSource { get; init; }
    public bool PreferHardwareDecoding { get; init; }
    internal bool ReadAheadOneFrame { get; init; }
    /// <summary>Hap videos deliver the textures of their file instead of pixels in this size.</summary>
    internal bool TakesTextures { get; init; }

    internal static DecodeSettings ForCameraEditor(int width, int height)
    {
        if (width is < 1 or > NativeEdgeLimit || height is < 1 or > NativeEdgeLimit || (long)width * height > NativePixelLimit)
            throw new InvalidDataException($"Original size {width} × {height} exceeds the camera editor's source limits.");
        var factor = Math.Min(1, Math.Min(960d / width, 540d / height));
        return new(Math.Max(16, (int)Math.Round(width * factor)), Math.Max(16, (int)Math.Round(height * factor)), 24)
            { ScaleWholeSource = true };
    }

    internal static DecodeSettings For(MediaResolution resolution, bool portrait) =>
        For(resolution) is var settings && portrait ? settings with { Width = settings.Height, Height = settings.Width } : settings;

    public static DecodeSettings For(MediaResolution resolution) => resolution switch
    {
        MediaResolution.HD720 => new(1280, 720),
        MediaResolution.FullHD1080 => new(1920, 1080),
        MediaResolution.UltraHD2160 => new(MaximumWidth, MaximumHeight),
        _ => new(640, 360)
    };
}
