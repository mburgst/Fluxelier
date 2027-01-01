using System.Collections.Immutable;

namespace Fluxelier.Core;

public enum ColumnCell { Target, Empty, ProtectedLayer, ProtectedClip }
public enum ColumnQueueChange { None, Keep, Remove, Replace }

public sealed record ColumnReviewRow(Guid LayerId, string Layer, ColumnCell Cell, string? Current, bool Paused,
    string? Candidate, Guid? Target, bool MatrixOnly, CueChange Action, string? HiddenBy,
    string? Queued, ColumnQueueChange QueueChange)
{
    public bool Changes => Target.HasValue || QueueChange == ColumnQueueChange.Remove;
}

/// <summary>What a local column command would do now. No decoder or device is consulted.</summary>
public sealed record ColumnReview(int Slot, ImmutableArray<ColumnReviewRow> Rows, bool CancelsCue)
{
    private MixerProject? Owner { get; init; }
    private long LockRevision { get; init; }
    public bool CanDraft => Rows.Count(r => r.Target.HasValue) is > 0 and <= ShowState.MaxCueLayers && !Rows.Any(r => r.MatrixOnly);

    public static ColumnReview? Read(MixerEngine engine, int slot)
    {
        var project = engine.Project;
        if (project.Mode != SetMode.Vj || slot < 0 || slot >= engine.SlotCount) return null;
        var launches = project.Layers.Any(l => l.CanLaunchByColumn(slot));
        var rows = ImmutableArray.CreateBuilder<ColumnReviewRow>(project.Layers.Count);
        foreach (var layer in project.Layers)
        {
            var cell = layer.CellForColumn(slot);
            var active = layer.ActiveClip;
            var candidate = layer.Clips.ElementAtOrDefault(slot);
            var target = cell == ColumnCell.Target ? candidate : null;
            var queue = engine.QueuedFor(layer.Id);
            var change = queue is null ? ColumnQueueChange.None
                : !launches || cell is ColumnCell.ProtectedLayer or ColumnCell.ProtectedClip ? ColumnQueueChange.Keep
                : cell == ColumnCell.Empty || project.LaunchQuantization == LaunchQuantization.Immediate
                    ? ColumnQueueChange.Remove : ColumnQueueChange.Replace;
            rows.Add(new(layer.Id, layer.Name, cell,
                active is null ? null : $"{layer.ActiveSlot + 1:00} · {active.Name}", active is not null && layer.Paused,
                candidate?.Name, target?.Id, target is not null && (target.Kind.IsLiveInput() || target.Kind == SourceKind.Patch),
                target is null ? CueChange.Keep : active is null ? CueChange.Start :
                    active.Id == target.Id ? CueChange.Restart : CueChange.Switch,
                CueReview.Visibility(project, layer),
                queue is null ? null : layer.Clips.FirstOrDefault(c => c?.Id == queue.ClipId)?.Name, change));
        }
        return new(slot, rows.MoveToImmutable(), launches && (engine.CueQueued || engine.FollowActive))
            { Owner = project, LockRevision = engine.PerformanceLockRevision };
    }

    /// <summary>A cue is a snapshot of launchable placements. It does not imitate the column's queue side effects.</summary>
    public CueClip[]? DraftTargets(MixerEngine engine)
    {
        if (!ReferenceEquals(engine.Project, Owner) || engine.PerformanceLockRevision != LockRevision ||
            engine.PerformanceLocked || !CanDraft || Read(engine, Slot) is not { } current ||
            !current.CanDraft || !Rows.Select(r => (r.LayerId, r.Target)).SequenceEqual(current.Rows.Select(r => (r.LayerId, r.Target))))
            return null;
        return [.. Rows.Where(row => row.Target.HasValue).Select(row => new CueClip(row.LayerId, row.Target!.Value))];
    }
}
