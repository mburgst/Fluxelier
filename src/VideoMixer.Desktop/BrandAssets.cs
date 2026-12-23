using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace VideoMixer.Desktop;

internal static class BrandAssets
{
    // Embedded project artwork retained for packaging and asset verification.
    internal static Bitmap Mark { get; } = LoadMark();
    private static Bitmap LoadMark()
    {
        using var stream = AssetLoader.Open(new Uri("avares://Fluxelier/Assets/Branding/app-256.png"));
        return new Bitmap(stream);
    }
}
