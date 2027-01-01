using System.Collections.Immutable;

namespace Fluxelier.Core;

public enum CueChange { Start, Switch, Restart, Keep, Missing, Unsupported }

public sealed record CueReviewRow(Guid LayerId, int LayerNumber, string Layer, CueChange Change,
    string? Current, string? Target, bool Paused, string? HiddenBy, string? Queued)
{
    public bool IsTarget => Change != CueChange.Keep;
}

/// <summary>What the selected cue would do to local placements. No preparation, disk reads or playback.</summary>
public sealed record CueReview(ShowCue Cue, ImmutableArray<CueReviewRow> Rows, string? Look, string? Follow)
{
    public bool MissingLook => Cue.LookId is not null && Look is null;

    public static CueReview? Read(MixerEngine engine)
    {
        var project = engine.Project;
        var cues = project.Show.Cues;
        if (project.Mode != SetMode.Vj || cues.FirstOrDefault(c => c.Id == engine.SelectedCueId) is not { } cue)
            return null;

        var rows = ImmutableArray.CreateBuilder<CueReviewRow>();
        for (var index = 0; index < project.Layers.Count; index++)
        {
            var layer = project.Layers[index];
            var request = cue.Clips.FirstOrDefault(c => c.LayerId == layer.Id);
            var active = layer.ActiveClip;
            var queue = engine.QueuedFor(layer.Id);
            if (request is null && active is null && queue is null) continue;
            var current = active is null ? null : $"{layer.ActiveSlot + 1} · {active.Name}";
            var slot = request is null ? -1 : layer.Clips.FindIndex(c => c?.Id == request.ClipId);
            var target = slot < 0 ? null : layer.Clips[slot];
            var change = request is null ? CueChange.Keep
                : target is null ? CueChange.Missing
                : target.Kind.IsLiveInput() || target.Kind == SourceKind.Patch ? CueChange.Unsupported
                : active is null ? CueChange.Start
                : active.Id == target.Id ? CueChange.Restart : CueChange.Switch;
            rows.Add(new(layer.Id, index + 1, layer.Name, change, current,
                target is null ? null : $"{slot + 1} · {target.Name}", active is not null && layer.Paused,
                Visibility(project, layer),
                queue is null ? null : layer.Clips.FirstOrDefault(c => c?.Id == queue.ClipId)?.Name));
        }
        foreach (var request in cue.Clips)
            if (engine.Find(request.LayerId) is null)
                rows.Add(new(request.LayerId, 0, "Missing layer", CueChange.Missing, null, null, false, null, null));

        var look = cue.LookId is { } id ? project.Performance.Looks.FirstOrDefault(l => l.Id == id)?.Name : null;
        string? follow = null;
        if (cue.Follow is { Mode: not CueFollowMode.Off } action)
        {
            var next = action.Mode == CueFollowMode.Next ? cues.ElementAtOrDefault(cues.IndexOf(cue) + 1)
                : cues.FirstOrDefault(c => c.Id == action.TargetId);
            follow = next is null ? "No follow target" :
                $"{next.Name} after {action.Delay:0.##} {(action.Clock == CueFollowClock.Beats ? "beats" : "s")}";
        }
        return new(cue, rows.ToImmutable(), look, follow);
    }

    // Explain the current switches only. A look, automation or a fader can change the eventual picture.
    internal static string? Visibility(MixerProject project, LayerState layer)
    {
        if (!project.Hides(layer)) return layer.Opacity <= 0 ? "Layer at 0%" : null;
        if (layer.Muted) return "Muted";
        for (var group = project.LayerGroupFor(layer.LayerGroupId); group is not null; group = project.LayerGroupFor(group.ParentId))
        {
            if (group.Muted) return $"{group.Name} muted";
            if (group.Opacity <= 0) return $"{group.Name} at 0%";
        }
        return "Hidden by solo";
    }
}
