using VideoMixer.Core;

namespace VideoMixer.Media;

public static class ColorSampling
{
    public const int MaximumSnapshotSide = 512;

    /// <summary>Top-left pixel coordinates; reject transparent pixels whose RGB is undefined.</summary>
    public static bool TryRead(ThumbnailPixels pixels,int x,int y,out RgbColor color)
    {
        color = default;
        if (pixels.Width <= 0 || pixels.Height <= 0 || x < 0 || y < 0 || x >= pixels.Width || y >= pixels.Height ||
            (long)pixels.Rgba.Length != (long)pixels.Width*pixels.Height*4) return false;
        var index = (y*pixels.Width+x)*4; var alpha = pixels.Rgba[index+3];
        if (alpha < 8) return false;
        byte Channel(int offset) => (byte)Math.Clamp(Math.Round(pixels.Rgba[index+offset]*(pixels.Premultiplied ? 255d/alpha : 1)),0,255);
        color = new(Channel(0),Channel(1),Channel(2)); return true;
    }
}
