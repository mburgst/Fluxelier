using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace VideoMixer.Core;

/// <summary>A named, inclusive range of absolute, zero-based matrix columns.</summary>
public sealed record MatrixColumnGroup(
    [property: JsonRequired] Guid Id,
    [property: JsonRequired] string Name,
    [property: JsonRequired] int FirstSlot,
    [property: JsonRequired] int LastSlot,
    [property: JsonRequired] string Color) : IMatrixGroup
{
    public const int MaximumNameLength = 64;
    public const int MaximumGroups = 64;

    internal static string? Normalize(ImmutableArray<MatrixColumnGroup> groups, int slotCount,
        out ImmutableArray<MatrixColumnGroup> normalized)
    {
        normalized = [];
        if (groups.IsDefault || groups.Length > MaximumGroups)
            return $"Expected at most {MaximumGroups} matrix color groups.";
        if (groups.IsEmpty) return null;

        var ids = new HashSet<Guid>();
        var result = ImmutableArray.CreateBuilder<MatrixColumnGroup>(groups.Length);
        foreach (var group in groups)
        {
            if (group is null) return "Invalid matrix group.";
            if (MatrixGroupValidation.NormalizeHeader(group.Id, group.Name, group.Color, ids, out var name, out var color) is { } error)
                return error;
            if (group.FirstSlot < 0 || group.LastSlot < group.FirstSlot || group.LastSlot >= slotCount)
                return $"Choose an inclusive matrix group range within columns 1–{slotCount}.";
            result.Add(group with { Name = name, Color = color });
        }

        result.Sort(static (a, b) => a.FirstSlot.CompareTo(b.FirstSlot));
        for (var i = 1; i < result.Count; i++)
            if (result[i].FirstSlot <= result[i - 1].LastSlot)
                return "Matrix color groups cannot overlap.";

        var ordered = result.MoveToImmutable();
        normalized = groups.SequenceEqual(ordered) ? groups : ordered;
        return null;
    }
}

public sealed partial class MixerEngine
{
    /// <summary>Applies the entire color group draft as one set edit. Returns an error message when rejected.</summary>
    public string? ApplyMatrixGroups(MixerProject expectedProject, ImmutableArray<MatrixColumnGroup> expected,
        ImmutableArray<MatrixColumnGroup> value, long expectedLockRevision)
    {
        if (PerformanceLocked) return PerformanceLockMessage;
        if (!ReferenceEquals(Project, expectedProject) || Project.MatrixGroups != expected || PerformanceLockRevision != expectedLockRevision)
            return "The set or its matrix groups changed. Open the matrix group editor again.";
        if (MatrixColumnGroup.Normalize(value, SlotCount, out var updated) is { } error) return error;
        if (expected.SequenceEqual(updated)) return null;

        void Apply(ImmutableArray<MatrixColumnGroup> groups)
        {
            expectedProject.MatrixGroups = groups;
            Changed?.Invoke(ChangeKind.MatrixGroups);
        }

        Apply(updated);
        RecordEdit("Matrix color groups", () => Apply(expected), () => Apply(updated));
        return null;
    }
}
