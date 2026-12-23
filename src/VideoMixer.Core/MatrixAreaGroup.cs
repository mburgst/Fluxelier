using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace VideoMixer.Core;

/// <summary>A named rectangle of zero-based, inclusive row and column indices.</summary>
public sealed record MatrixAreaGroup(
    [property: JsonRequired] Guid Id,
    [property: JsonRequired] string Name,
    [property: JsonRequired] int FirstRow,
    [property: JsonRequired] int LastRow,
    [property: JsonRequired] int FirstSlot,
    [property: JsonRequired] int LastSlot,
    [property: JsonRequired] string Color) : IMatrixGroup
{
    internal static string? Normalize(ImmutableArray<MatrixAreaGroup> groups, int layerCount, int slotCount,
        out ImmutableArray<MatrixAreaGroup> normalized)
    {
        normalized = [];
        if (groups.IsDefault || groups.Length > MatrixColumnGroup.MaximumGroups)
            return $"Expected at most {MatrixColumnGroup.MaximumGroups} matrix area groups.";
        if (groups.IsEmpty) return null;

        var ids = new HashSet<Guid>();
        var result = ImmutableArray.CreateBuilder<MatrixAreaGroup>(groups.Length);
        foreach (var group in groups)
        {
            if (group is null) return "Invalid matrix area group.";
            if (MatrixGroupValidation.NormalizeHeader(group.Id, group.Name, group.Color, ids, out var name, out var color) is { } error)
                return error;
            if (group.FirstRow < 0 || group.LastRow < group.FirstRow || group.LastRow >= layerCount ||
                group.FirstSlot < 0 || group.LastSlot < group.FirstSlot || group.LastSlot >= slotCount)
                return $"Choose an inclusive rectangle within rows 1–{layerCount} and columns 1–{slotCount}.";
            if (result.Any(other => group.FirstRow <= other.LastRow && other.FirstRow <= group.LastRow &&
                group.FirstSlot <= other.LastSlot && other.FirstSlot <= group.LastSlot))
                return "Matrix area groups cannot overlap each other.";

            result.Add(group with { Name = name, Color = color });
        }
        result.Sort(static (a, b) => a.FirstRow != b.FirstRow ? a.FirstRow.CompareTo(b.FirstRow) : a.FirstSlot.CompareTo(b.FirstSlot));
        var ordered = result.MoveToImmutable();
        normalized = groups.SequenceEqual(ordered) ? groups : ordered;
        return null;
    }
}
