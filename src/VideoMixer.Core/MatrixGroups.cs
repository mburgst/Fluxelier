using System.Collections.Immutable;

namespace VideoMixer.Core;

public interface IMatrixGroup
{
    Guid Id { get; }
    string Name { get; }
    string Color { get; }
}

internal static class MatrixGroupValidation
{
    internal static string? NormalizeHeader(Guid id, string? name, string? color, HashSet<Guid> ids,
        out string normalizedName, out string normalizedColor)
    {
        normalizedName = name?.Trim() ?? "";
        normalizedColor = "";
        if (id == Guid.Empty || !ids.Add(id)) return "Invalid or duplicate matrix group ID.";
        if (name is null || normalizedName.Length is < 1 or > MatrixColumnGroup.MaximumNameLength || name.Any(char.IsControl))
            return $"Enter a matrix group name of 1–{MatrixColumnGroup.MaximumNameLength} characters.";
        if (color is not { Length: 7 } || color[0] != '#' || !color.Skip(1).All(char.IsAsciiHexDigit))
            return "Enter a matrix group color in #RRGGBB format.";
        normalizedColor = color.ToUpperInvariant();
        return null;
    }
}

public sealed partial class MixerEngine
{
    /// <summary>Applies the entire area group draft as one set edit. Returns an error message when rejected.</summary>
    public string? ApplyMatrixAreaGroups(MixerProject expectedProject, ImmutableArray<MatrixAreaGroup> expected,
        ImmutableArray<MatrixAreaGroup> value, long expectedLockRevision)
    {
        if (PerformanceLocked) return PerformanceLockMessage;
        if (!ReferenceEquals(Project, expectedProject) || Project.MatrixAreaGroups != expected || PerformanceLockRevision != expectedLockRevision)
            return "The set or its matrix area groups changed. Open the matrix group editor again.";
        if (MatrixAreaGroup.Normalize(value, Project.Layers.Count, SlotCount, out var updated) is { } error) return error;
        if (expected.SequenceEqual(updated)) return null;

        void Apply(ImmutableArray<MatrixAreaGroup> groups)
        {
            expectedProject.MatrixAreaGroups = groups;
            Changed?.Invoke(ChangeKind.MatrixGroups);
        }

        Apply(updated);
        RecordEdit("Matrix area groups", () => Apply(expected), () => Apply(updated));
        return null;
    }

    /// <summary>Applies the entire clip group draft as one set edit. Returns an error message when rejected.</summary>
    public string? ApplyMatrixClipGroups(MixerProject expectedProject, ImmutableArray<MatrixClipGroup> expected,
        ImmutableArray<MatrixClipGroup> value, long expectedLockRevision)
    {
        if (PerformanceLocked) return PerformanceLockMessage;
        if (!ReferenceEquals(Project, expectedProject) || Project.MatrixClipGroups != expected || PerformanceLockRevision != expectedLockRevision)
            return "The set or its matrix clip groups changed. Open the matrix group editor again.";
        if (MatrixClipGroup.Normalize(value, PlacedClipIds(), out var updated) is { } error) return error;
        if (MatrixClipGroup.Equivalent(expected, updated)) return null;

        void Apply(ImmutableArray<MatrixClipGroup> groups)
        {
            expectedProject.MatrixClipGroups = groups;
            Changed?.Invoke(ChangeKind.MatrixGroups);
        }

        Apply(updated);
        RecordEdit("Matrix clip groups", () => Apply(expected), () => Apply(updated));
        return null;
    }

    private HashSet<Guid> PlacedClipIds() => Project.Layers.SelectMany(layer => layer.Clips.OfType<ClipDefinition>())
        .Select(clip => clip.Id).ToHashSet();

    private void PruneMatrixClipGroups()
    {
        if (Project.MatrixClipGroups.IsEmpty) return;
        var placed = PlacedClipIds();
        var updated = ImmutableArray.CreateBuilder<MatrixClipGroup>();
        foreach (var group in Project.MatrixClipGroups)
        {
            if (group.ClipIds.All(placed.Contains))
            {
                updated.Add(group);
                continue;
            }
            var remaining = group.ClipIds.Where(placed.Contains).ToImmutableArray();
            if (!remaining.IsEmpty) updated.Add(group with { ClipIds = remaining });
        }
        if (!Project.MatrixClipGroups.SequenceEqual(updated)) Project.MatrixClipGroups = updated.ToImmutable();
    }

    private void TrimMatrixAreas()
    {
        if (Project.MatrixAreaGroups.IsEmpty) return;
        var lastRow = Project.Layers.Count - 1;
        var lastSlot = SlotCount - 1;
        if (Project.MatrixAreaGroups.All(group => group.LastRow <= lastRow && group.LastSlot <= lastSlot)) return;
        Project.MatrixAreaGroups = Project.MatrixAreaGroups.Where(group => group.FirstRow <= lastRow && group.FirstSlot <= lastSlot)
            .Select(group => group with { LastRow = Math.Min(group.LastRow, lastRow), LastSlot = Math.Min(group.LastSlot, lastSlot) })
            .ToImmutableArray();
    }
}
