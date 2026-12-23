using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace VideoMixer.Core;

/// <summary>A portable snapshot of one named palette. RGB values have no alpha channel.</summary>
public sealed record RetroPaletteData
{
    public const int MaxColors = 32;
    public const int MaxNameLength = 128;
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public string Name { get; }
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public ImmutableArray<uint> Colors { get; }

    public RetroPaletteData(string name, ImmutableArray<uint> colors)
    {
        name = name?.Trim() ?? "";
        if (name.Length is 0 or > MaxNameLength || name.Any(char.IsControl))
            throw new InvalidDataException($"Use a palette name with 1 to {MaxNameLength} characters on one line.");
        if (colors.IsDefaultOrEmpty || colors.Length > MaxColors || colors.Any(color => color > 0xFFFFFFu))
            throw new InvalidDataException($"A palette needs 1 to {MaxColors} RGB colors.");
        Name = name;
        Colors = colors.Distinct().ToImmutableArray();
    }

    public override string ToString() => Name;
}
