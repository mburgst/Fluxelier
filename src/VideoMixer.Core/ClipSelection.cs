namespace VideoMixer.Core;

public enum ClipSelectionMode { Replace, Toggle, Range, AddRange }

/// <summary>Selection is confined to one layer, identified by clip IDs rather than slot indexes.</summary>
public sealed class ClipSelection
{
    private readonly HashSet<Guid> _ids = [];
    public Guid? LayerId { get; private set; }
    public IReadOnlySet<Guid> Ids => _ids;
    public int Anchor { get; private set; }
    public void Select(LayerState layer, int slot, ClipSelectionMode mode)
    {
        if (slot < 0 || slot >= layer.Clips.Count) return;
        if (LayerId != layer.Id) { _ids.Clear(); LayerId = layer.Id; Anchor = slot; }
        if (mode is ClipSelectionMode.Range or ClipSelectionMode.AddRange)
        {
            if (mode == ClipSelectionMode.Range) _ids.Clear();
            for (var i = Math.Min(Anchor, slot); i <= Math.Max(Anchor, slot); i++)
                if (layer.Clips[i] is { } clip) _ids.Add(clip.Id);
        }
        else
        {
            if (mode == ClipSelectionMode.Replace) _ids.Clear();
            if (layer.Clips[slot] is { } clip && !_ids.Add(clip.Id)) _ids.Remove(clip.Id);
            Anchor = slot;
        }
    }
    public void Set(LayerState layer, IEnumerable<Guid> ids, int anchor)
    {
        LayerId = layer.Id; Anchor = Math.Clamp(anchor, 0, layer.Clips.Count-1);
        _ids.Clear(); _ids.UnionWith(ids);
        Reconcile(layer);
    }
    public void Reconcile(LayerState? layer)
    {
        if (layer is null || layer.Id != LayerId) { _ids.Clear(); LayerId = null; return; }
        var remaining = layer.Clips.OfType<ClipDefinition>().Select(c => c.Id).ToHashSet();
        _ids.IntersectWith(remaining); Anchor = Math.Clamp(Anchor, 0, layer.Clips.Count-1);
    }
}
