using SkiaSharp;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

internal static class EffectImageDecoder
{
    private const int MaximumFileBytes = 64 * 1024 * 1024;
    private const long MaximumSourcePixels = 40_000_000;

    public static ThumbnailPixels Read(string path, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        using var input = File.OpenRead(path);
        if (input.Length is 0 or > MaximumFileBytes)
            throw new InvalidDataException("Choose an image up to 64 MiB.");
        using var codec = SKCodec.Create(input);
        if (codec is null || codec.EncodedFormat is not (SKEncodedImageFormat.Png or SKEncodedImageFormat.Jpeg or
            SKEncodedImageFormat.Bmp or SKEncodedImageFormat.Webp or SKEncodedImageFormat.Gif))
            throw new InvalidDataException("Choose a PNG, JPEG, BMP, WebP or GIF image.");

        var source = codec.Info;
        if (source.Width <= 0 || source.Height <= 0 || (long)source.Width * source.Height > MaximumSourcePixels)
            throw new InvalidDataException("Choose an image up to 40 megapixels.");
        var target = BoundedSize(source.Width, source.Height);
        var scale = Math.Min(1f, ColorSampling.MaximumSnapshotSide / (float)Math.Max(source.Width, source.Height));
        var scaled = codec.GetScaledDimensions(scale);
        using var srgb = SKColorSpace.CreateSrgb();
        var info = new SKImageInfo(scaled.Width, scaled.Height, SKColorType.Rgba8888, SKAlphaType.Premul, srgb);
        using var decoded = new SKBitmap(info);
        if (decoded.GetPixels() == IntPtr.Zero ||
            codec.GetPixels(info, decoded.GetPixels(), decoded.RowBytes, SKCodecOptions.Default) != SKCodecResult.Success)
            throw new InvalidDataException("The selected image could not be decoded completely.");

        cancellation.ThrowIfCancellationRequested();
        using var resized = decoded.Width <= ColorSampling.MaximumSnapshotSide && decoded.Height <= ColorSampling.MaximumSnapshotSide ? null :
            decoded.Resize(new SKImageInfo(target.Width, target.Height, SKColorType.Rgba8888, SKAlphaType.Premul, srgb),
                new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear))
            ?? throw new InvalidDataException("The image could not be resized.");
        return CopyOriented(resized ?? decoded, codec.EncodedOrigin, cancellation);
    }

    private static SKSizeI BoundedSize(int width, int height)
    {
        var scale = Math.Min(1, ColorSampling.MaximumSnapshotSide / (double)Math.Max(width, height));
        return new(Math.Max(1, (int)Math.Round(width * scale)), Math.Max(1, (int)Math.Round(height * scale)));
    }

    private static ThumbnailPixels CopyOriented(SKBitmap bitmap, SKEncodedOrigin origin, CancellationToken cancellation)
    {
        var transpose = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or
            SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var width = transpose ? bitmap.Height : bitmap.Width;
        var height = transpose ? bitmap.Width : bitmap.Height;
        var lastX = bitmap.Width - 1;
        var lastY = bitmap.Height - 1;
        var source = bitmap.GetPixelSpan();
        var result = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            cancellation.ThrowIfCancellationRequested();
            for (var x = 0; x < width; x++)
            {
                var (sx, sy) = origin switch
                {
                    SKEncodedOrigin.TopRight => (lastX - x, y),
                    SKEncodedOrigin.BottomRight => (lastX - x, lastY - y),
                    SKEncodedOrigin.BottomLeft => (x, lastY - y),
                    SKEncodedOrigin.LeftTop => (y, x),
                    SKEncodedOrigin.RightTop => (y, lastY - x),
                    SKEncodedOrigin.RightBottom => (lastX - y, lastY - x),
                    SKEncodedOrigin.LeftBottom => (lastX - y, x),
                    _ => (x, y)
                };
                source.Slice(sy * bitmap.RowBytes + sx * 4, 4).CopyTo(result.AsSpan((y * width + x) * 4, 4));
            }
        }
        return new(width, height, result, true);
    }
}
