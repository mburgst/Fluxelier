using System.Collections.Immutable;

namespace VideoMixer.Core;

public sealed partial class MixerEngine
{
    public static ClipDefinition CopyClip(ClipDefinition clip)
    {
        var effects = clip.Effects.Select(effect => effect.Duplicate()).ToList();
        var map = clip.Effects.Zip(effects).ToDictionary(pair => pair.First.Id,pair => pair.Second.Id);
        var tracks = clip.Automation?.Tracks.Where(track => track.EffectId is null || map.ContainsKey(track.EffectId.Value))
            .Select(track => track.EffectId is { } id ? track with { EffectId = map[id] } : track).ToImmutableArray();
        return clip with { Id = Guid.NewGuid(), Effects = effects, Patch = clip.Patch?.Duplicate(),
            Automation = tracks is { IsEmpty: false } value ? new(value) : null };
    }
    public IReadOnlyList<ClipDefinition> CopyClips(Guid layerId, IEnumerable<Guid> clipIds)
    {
        var ids = clipIds.ToHashSet();
        var clips = Find(layerId)?.Clips.OfType<ClipDefinition>().Where(c => ids.Contains(c.Id)).ToArray() ?? [];
        return clips.Length == ids.Count ? clips.Select(CopyClip).ToArray() : [];
    }
    public bool DeleteClips(Guid layerId, IEnumerable<Guid> clipIds)
    {
        if (PerformanceLocked) return false;
        var ids = clipIds.ToHashSet();
        if (Find(layerId) is not { } layer || ids.Count == 0 || layer.Clips.Count(c => c is not null && ids.Contains(c.Id)) != ids.Count) return false;
        using var edit = ArrangementEdit("Delete clips");
        var active = layer.ActiveClip?.Id;
        for (var i = 0; i < layer.Clips.Count; i++)
            if (layer.Clips[i] is { } clip && ids.Contains(clip.Id)) layer.Clips[i] = null;
        RestoreActiveSlot(layer, active);
        PruneEffectBindings();
        PruneMatrixClipGroups();
        Changed?.Invoke(ChangeKind.Structure);
        return true;
    }
    public bool RenameClip(Guid layerId, Guid clipId, string name)
    {
        if (PerformanceLocked) return false;
        if (Find(layerId)?.Clips.FirstOrDefault(c => c?.Id == clipId) is not { } clip || !ValidName(name)) return false;
        name = name.Trim(); var before = clip.Name; if (before == name) return true;
        void Apply(string value) { clip.Name = value; Changed?.Invoke(ChangeKind.Parameter); }
        Apply(name); RecordEdit("Rename clip", () => Apply(before), () => Apply(name)); return true;
    }
    public bool RenameLayer(Guid layerId, string name)
    {
        if (PerformanceLocked) return false;
        if (Find(layerId) is not { } layer || !ValidName(name)) return false;
        name = name.Trim(); var before = layer.Name; if (before == name) return true;
        void Apply(string value) { layer.Name = value; Changed?.Invoke(ChangeKind.Structure); }
        Apply(name); RecordEdit("Rename layer", () => Apply(before), () => Apply(name)); return true;
    }
    private static bool ValidName(string name) => !string.IsNullOrWhiteSpace(name) && name.Trim().Length <= 128 && !name.Any(char.IsControl);
}
