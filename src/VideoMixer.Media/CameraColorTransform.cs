using System.Numerics;
using VideoMixer.Core;

namespace VideoMixer.Media;

public readonly record struct CameraColorTransform(Vector3 Gain, float BlackScale, float BlackOffset)
{
    private const float TemperatureStops = .65f;
    private const float TintRedBlueStops = .20f;
    private const float TintGreenStops = .35f;

    public static CameraColorTransform From(LiveInputCorrection correction)
    {
        var warmth = (float)correction.Temperature / 100f * TemperatureStops;
        var tint = (float)correction.Tint / 100f;
        var exposure = (float)correction.ExposureEv;
        var gain = new Vector3(
            MathF.Pow(2, exposure + warmth + tint * TintRedBlueStops),
            MathF.Pow(2, exposure - tint * TintGreenStops),
            MathF.Pow(2, exposure - warmth + tint * TintRedBlueStops));
        var black = (float)correction.BlackPoint / 100f;
        var scale = black >= 0 ? 1f / (1f - black) : 1f + black;
        return new(gain, scale, black >= 0 ? -black * scale : -black);
    }

    internal static LiveInputCorrection FromChannelStops(float red, float green, float blue, int blackPoint)
    {
        var warmth = (red - blue) / 2;
        var tint = ((red + blue) / 2 - green) / (TintRedBlueStops + TintGreenStops);
        var exposure = green + tint * TintGreenStops;
        return new(Math.Round(Math.Clamp(warmth / TemperatureStops * 100, -100, 100), 1),
            Math.Round(Math.Clamp(tint * 100, -100, 100), 1), Math.Round(Math.Clamp(exposure, -3, 3), 2), blackPoint);
    }

    public byte[] CreatePreviewLookup()
    {
        var lookup = new byte[3 * 256];
        for (var level = 0; level < 256; level++)
        {
            var linear = ToLinear(level / 255f);
            lookup[level] = (byte)MathF.Round(Apply(linear, Gain.X) * 255);
            lookup[256 + level] = (byte)MathF.Round(Apply(linear, Gain.Y) * 255);
            lookup[512 + level] = (byte)MathF.Round(Apply(linear, Gain.Z) * 255);
        }
        return lookup;
    }

    public static void CopyPreviewRow(ReadOnlySpan<byte> source, Span<byte> destination, byte[]? lookup)
    {
        if (lookup is null)
        {
            source.CopyTo(destination);
            return;
        }
        for (var pixel = 0; pixel < source.Length; pixel += 4)
        {
            destination[pixel] = lookup[source[pixel]];
            destination[pixel + 1] = lookup[256 + source[pixel + 1]];
            destination[pixel + 2] = lookup[512 + source[pixel + 2]];
            destination[pixel + 3] = source[pixel + 3];
        }
    }

    internal static float ToLinear(float encoded) =>
        encoded <= .04045f ? encoded / 12.92f : MathF.Pow((encoded + .055f) / 1.055f, 2.4f);

    internal float Apply(float linear, float gain)
    {
        linear *= gain;
        var encoded = linear <= .0031308f ? linear * 12.92f : 1.055f * MathF.Pow(linear, 1f / 2.4f) - .055f;
        return Math.Clamp(encoded * BlackScale + BlackOffset, 0, 1);
    }
}
