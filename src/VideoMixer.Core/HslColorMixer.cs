using System.Collections.Immutable;

namespace VideoMixer.Core;

public sealed class HslColorBand(string key, string name, int hueDegrees)
{
    public int HueDegrees { get; } = hueDegrees;
    public ImmutableArray<EffectParameterDescriptor> Parameters { get; } =
    [
        new(key + "Hue", name + " Hue", .5, -60, 60, "°"),
        new(key + "Saturation", name + " Saturation", .5, -100, 100),
        new(key + "Lightness", name + " Lightness", .5, -100, 100)
    ];

    public override string ToString() => name;
}

public static class HslColorMixer
{
    public static ImmutableArray<HslColorBand> Bands { get; } =
    [
        new("red", "Red", 0), new("orange", "Orange", 30),
        new("yellow", "Yellow", 60), new("green", "Green", 120),
        new("cyan", "Cyan", 180), new("blue", "Blue", 240),
        new("purple", "Purple", 280), new("magenta", "Magenta", 320)
    ];

    public static EffectParameterDescriptor SkinProtection { get; } = new("skinProtection", "Skin-tone protection", 0);
    public static ImmutableArray<EffectParameterDescriptor> Parameters { get; } = [.. Bands.SelectMany(b => b.Parameters), SkinProtection];

    public static bool HasAdjustments(EffectDefinition effect)
    {
        foreach (var (key, value) in effect.Parameters)
            if (value != .5 && key != SkinProtection.Key) return true;
        return false;
    }
}
