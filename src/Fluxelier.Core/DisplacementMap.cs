using System.Text.Json.Serialization;

namespace Fluxelier.Core;

public sealed record DisplacementMap
{
    public static IReadOnlyList<string> Generators { get; } = [..GeneratorCatalog.StarterNames, GeneratorCatalog.HudScanner, ..GeneratorCatalog.GalleryNames, ..GeneratorCatalog.StageNames, ..GeneratorCatalog.MotionNames];

    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public DisplacementImage? Image { get; }
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public string? Generator { get; }

    public DisplacementMap(DisplacementImage? image, string? generator)
    {
        if (image is null ? generator is null || !Generators.Contains(generator) : generator is not null)
            throw new InvalidDataException("Choose one displacement image or a supported visual generator.");
        Image = image;
        Generator = generator;
    }
}

/// <summary>Portable, immutable red/green offsets, packed in top-down pixel order.</summary>
public sealed record DisplacementImage
{
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public string Name { get; }
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public int Width { get; }
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public int Height { get; }
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public string Offsets { get; }

    public DisplacementImage(string name, int width, int height, string offsets)
    {
        EmbeddedEffectImage.Validate(name, width, height, offsets);
        Name = name;
        Width = width;
        Height = height;
        Offsets = offsets;
    }

    public static DisplacementImage? Encode(string name, int width, int height, ReadOnlySpan<byte> pixels) =>
        EmbeddedEffectImage.Encode(width, height, pixels) is { } offsets ? new(name, width, height, offsets) : null;

    public byte[] ReadPixels() => EmbeddedEffectImage.ReadPixels(Offsets, Width, Height);
}
