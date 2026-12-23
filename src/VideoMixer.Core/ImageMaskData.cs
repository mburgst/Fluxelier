using System.Buffers.Text;
using System.IO.Compression;
using System.Text.Json.Serialization;

namespace VideoMixer.Core;

/// <summary>Portable, immutable coverage image, packed as top-down pairs of alpha and alpha-weighted luminance.</summary>
public sealed record ImageMaskData
{
    public const int MaximumDimension = EmbeddedEffectImage.MaximumDimension;

    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public string Name { get; }
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public int Width { get; }
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public int Height { get; }
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public string Coverage { get; }

    public ImageMaskData(string name, int width, int height, string coverage)
    {
        EmbeddedEffectImage.Validate(name, width, height, coverage);
        Name = name;
        Width = width;
        Height = height;
        Coverage = coverage;
    }

    /// <summary>Returns null when the pixels need further downsampling to fit in a preset.</summary>
    public static ImageMaskData? Encode(string name, int width, int height, ReadOnlySpan<byte> pixels) =>
        EmbeddedEffectImage.Encode(width, height, pixels) is { } coverage ? new(name, width, height, coverage) : null;

    public byte[] ReadPixels() => EmbeddedEffectImage.ReadPixels(Coverage, Width, Height);
}

/// <summary>Bounded, packed pairs of bytes used by embedded effect images.</summary>
internal static class EmbeddedEffectImage
{
    internal const int MaximumDimension = 512;
    private const int MaximumCompressedBytes = 10 * 1024;
    private const int MaximumEncodedLength = (MaximumCompressedBytes + 2) / 3 * 4;

    internal static void Validate(string name, int width, int height, string data)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 128 || name.Any(ch => char.IsControl(ch) || ch is '/' or '\\') ||
            width is < 1 or > MaximumDimension || height is < 1 or > MaximumDimension ||
            string.IsNullOrEmpty(data) || data.Length > MaximumEncodedLength)
            throw new InvalidDataException("Invalid effect image metadata.");
        using var decoder = Open(data);
        Span<byte> block = stackalloc byte[4096];
        try
        {
            for (var remaining = width * height * 2; remaining > 0; remaining -= block.Length)
                decoder.ReadExactly(block[..Math.Min(remaining, block.Length)]);
        }
        catch (EndOfStreamException error) { throw new InvalidDataException("Incomplete effect image pixels.", error); }
        if (decoder.ReadByte() != -1) throw new InvalidDataException("Invalid effect image length.");
    }

    internal static string? Encode(int width, int height, ReadOnlySpan<byte> pixels)
    {
        if (width is < 1 or > MaximumDimension || height is < 1 or > MaximumDimension || pixels.Length != width * height * 2)
            throw new ArgumentException("Expected two bytes per effect image pixel.");
        using var output = new MemoryStream();
        using (var encoder = new ZLibStream(output, CompressionLevel.Optimal, leaveOpen: true))
            encoder.Write(pixels);
        if (output.Length > MaximumCompressedBytes) return null;
        return Base64Url.EncodeToString(output.GetBuffer().AsSpan(0, (int)output.Length));
    }

    internal static byte[] ReadPixels(string data, int width, int height)
    {
        using var decoder = Open(data);
        var pixels = new byte[width * height * 2];
        decoder.ReadExactly(pixels);
        return pixels;
    }

    private static ZLibStream Open(string data)
    {
        byte[] bytes;
        try { bytes = Base64Url.DecodeFromChars(data); }
        catch (FormatException error) { throw new InvalidDataException("Invalid effect image data.", error); }
        if (bytes.Length is 0 or > MaximumCompressedBytes) throw new InvalidDataException("Invalid effect image size.");
        return new ZLibStream(new MemoryStream(bytes, writable: false), CompressionMode.Decompress);
    }
}
