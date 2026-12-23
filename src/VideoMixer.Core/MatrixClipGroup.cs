using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace VideoMixer.Core;

/// <summary>A named group of placed clip IDs that follows its clips through moves.</summary>
public sealed record MatrixClipGroup(
    [property: JsonRequired] Guid Id,
    [property: JsonRequired] string Name,
    [property: JsonRequired] ImmutableArray<Guid> ClipIds,
    [property: JsonRequired] string Color) : IMatrixGroup
{
    internal static string? Normalize(ImmutableArray<MatrixClipGroup> groups, IReadOnlySet<Guid> placedClipIds,
        out ImmutableArray<MatrixClipGroup> normalized)
    {
        normalized = [];
        if (groups.IsDefault || groups.Length > MatrixColumnGroup.MaximumGroups)
            return $"Expected at most {MatrixColumnGroup.MaximumGroups} matrix clip groups.";
        if (groups.IsEmpty) return null;

        var ids = new HashSet<Guid>();
        var members = new HashSet<Guid>();
        var result = ImmutableArray.CreateBuilder<MatrixClipGroup>(groups.Length);
        foreach (var group in groups)
        {
            if (group is null) return "Invalid matrix clip group.";
            if (MatrixGroupValidation.NormalizeHeader(group.Id, group.Name, group.Color, ids, out var name, out var color) is { } error)
                return error;
            if (group.ClipIds.IsDefaultOrEmpty || group.ClipIds.Length > placedClipIds.Count)
                return "Choose at least one clip that is still in the matrix.";
            foreach (var id in group.ClipIds)
            {
                if (id == Guid.Empty || !placedClipIds.Contains(id)) return "A matrix clip group references a missing clip.";
                if (!members.Add(id)) return "A clip can appear only once across all matrix clip groups.";
            }
            result.Add(group with { Name = name, Color = color });
        }
        var ordered = result.MoveToImmutable();
        normalized = groups.SequenceEqual(ordered) ? groups : ordered;
        return null;
    }

    internal static bool Equivalent(ImmutableArray<MatrixClipGroup> left, ImmutableArray<MatrixClipGroup> right) =>
        left == right || left.Length == right.Length && left.Zip(right).All(pair =>
            pair.First.Id == pair.Second.Id && pair.First.Name == pair.Second.Name && pair.First.Color == pair.Second.Color &&
            (pair.First.ClipIds.SequenceEqual(pair.Second.ClipIds) || pair.First.ClipIds.ToHashSet().SetEquals(pair.Second.ClipIds)));
}
