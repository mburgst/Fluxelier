namespace VideoMixer.Core;

public static class ColorCurves
{
    public static IReadOnlyList<string> Channels { get; } = Array.AsReadOnly(new[] { "Luma", "Red", "Green", "Blue" });
    public const int PointCount = 5;

    public static IReadOnlyList<EffectParameterDescriptor> Parameters { get; } = Array.AsReadOnly(
        Channels.SelectMany(channel => Enumerable.Range(0, PointCount).Select(point =>
            new EffectParameterDescriptor(Key(channel, point), $"{channel} · {point * 25}% input", point / 4d))).ToArray());

    public static string Key(string channel, int point) => $"{channel.ToLowerInvariant()}{point}";

    public static bool HasAdjustments(EffectDefinition effect) =>
        Parameters.Any(parameter => effect.Parameter(parameter.Key) != parameter.Default);
}
