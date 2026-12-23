namespace VideoMixer.Core;

public sealed record ClipPlacementResult(bool Success, string? Error, IReadOnlyList<Guid> ClipIds)
{
    public static ClipPlacementResult Failed(string reason) => new(false, reason, []);
}

public sealed partial class MixerEngine
{
    public int SlotCount => Project.Layers.Select(l => l.Clips.Count).DefaultIfEmpty(Limits.SlotsPerLayer).Max();
    public int BankCount => (SlotCount + MixerProject.SlotsPerBank - 1)/MixerProject.SlotsPerBank;

    public void SetSlotBank(int bank)
    {
        bank = Math.Clamp(bank, 0, BankCount-1);
        if (Project.SlotBank == bank) return;
        Project.SlotBank = bank;
        Changed?.Invoke(ChangeKind.Bank);
    }

    public bool AddClipBank() => AddClipBank(selectNewBank: true);

    public bool AddClipBank(bool selectNewBank)
    {
        if (PerformanceLocked || SlotCount >= Limits.MaxSlotsPerLayer) return false;
        using var edit = ArrangementEdit("Add clip bank");
        GrowSlots(Math.Min(Limits.MaxSlotsPerLayer, (BankCount+1)*MixerProject.SlotsPerBank));
        if (selectNewBank) Project.SlotBank = BankCount-1;
        Changed?.Invoke(ChangeKind.Structure);
        return true;
    }

    public ClipPlacementResult MoveClips(Guid sourceLayerId, IEnumerable<Guid> clipIds, Guid targetLayerId, int targetSlot, bool preview = false)
    {
        if (PerformanceLocked) return ClipPlacementResult.Failed(PerformanceLockMessage);
        var source = Find(sourceLayerId); var target = Find(targetLayerId);
        var ids = clipIds.ToHashSet();
        if (source is null || target is null || ids.Count == 0) return ClipPlacementResult.Failed("Select clips in one layer first.");
        var clips = source.Clips.OfType<ClipDefinition>().Where(c => ids.Contains(c.Id)).ToArray();
        if (clips.Length != ids.Count) return ClipPlacementResult.Failed("The dragged clips have changed; select them again.");
        var destination = target.Clips.Select(c => source == target && c is not null && ids.Contains(c.Id) ? null : c).ToList();
        var error = InsertInto(destination, targetSlot, clips);
        if (error is not null) return ClipPlacementResult.Failed(error);
        if (preview) return new(true, null, clips.Select(c => c.Id).ToArray());

        using var edit = ArrangementEdit("Move clips");
        var previousLocations = ClipLocations();
        var sourceActive = source.ActiveClip?.Id;
        var targetActive = target.ActiveClip?.Id;
        if (source != target)
            for (var i = 0; i < source.Clips.Count; i++)
                if (source.Clips[i] is { } clip && ids.Contains(clip.Id)) source.Clips[i] = null;
        target.Clips = destination;
        GrowSlots(destination.Count);
        RestoreActiveSlot(source, sourceActive);
        if (source != target) RestoreActiveSlot(target, targetActive);
        RemapClipBindings(previousLocations);
        Changed?.Invoke(ChangeKind.Structure);
        return new(true, null, clips.Select(c => c.Id).ToArray());
    }

    public ClipPlacementResult InsertClips(Guid layerId, int targetSlot, IReadOnlyList<ClipDefinition> clips, bool preview = false)
    {
        if (PerformanceLocked) return ClipPlacementResult.Failed(PerformanceLockMessage);
        if (Find(layerId) is not { } layer || clips.Count == 0) return ClipPlacementResult.Failed("No clips to insert.");
        var existing = Project.Layers.SelectMany(l => l.Clips).OfType<ClipDefinition>().Select(c => c.Id).ToHashSet();
        if (clips.Any(c => c is null || c.Id == Guid.Empty || existing.Contains(c.Id)) || clips.Select(c => c.Id).Distinct().Count() != clips.Count)
            return ClipPlacementResult.Failed("Clips must have unique IDs. Use Move for clips already in this session.");
        var patches = clips.Where(clip => clip.Kind == SourceKind.Patch).ToArray();
        if (patches.Length > 0)
        {
            var nodes = new HashSet<Guid>();
            var shortcuts = new HashSet<int>();
            foreach (var clip in patches)
            {
                if (clip.ResourceId is not null || clip.Source != "patch" || clip.Patch is not { } patch || !ValidName(clip.Name))
                    return ClipPlacementResult.Failed("Invalid patch placement.");
                if (CheckPatch(patch) is { } reason) return ClipPlacementResult.Failed(reason);
                if (patch.Shortcut != 0 && !shortcuts.Add(patch.Shortcut) || patch.Nodes.Any(node => !nodes.Add(node.Id)))
                    return ClipPlacementResult.Failed("Patch nodes and shortcuts must be unique.");
            }
        }
        var destination = layer.Clips.ToList();
        var error = InsertInto(destination, targetSlot, clips);
        if (error is not null) return ClipPlacementResult.Failed(error);
        var resources = PlanResources(clips, allowPatches: true);
        if (resources is null) return ClipPlacementResult.Failed("Media library limit reached or invalid source. Nothing changed.");
        if (preview) return new(true,null,clips.Select(c => c.Id).ToArray());
        using var edit = ArrangementEdit("Insert clips");
        AdoptResources(resources);
        var previousLocations = ClipLocations(); var active = layer.ActiveClip?.Id;
        layer.Clips = destination; GrowSlots(destination.Count);
        RestoreActiveSlot(layer, active);
        RemapClipBindings(previousLocations);
        Changed?.Invoke(ChangeKind.Structure);
        return new(true, null, clips.Select(c => c.Id).ToArray());
    }

    // Work on a private list: capacity errors leave both layers, playback and MIDI untouched.
    private string? InsertInto(List<ClipDefinition?> destination, int start, IReadOnlyList<ClipDefinition> clips)
    {
        if (start < 0 || start >= Limits.MaxSlotsPerLayer || clips.Count > Limits.MaxSlotsPerLayer-start)
            return $"Not enough room from this slot. Maximum {Limits.MaxSlotsPerLayer} slots per layer.";
        while (destination.Count < start + clips.Count) destination.Add(null);
        for (var i = 0; i < clips.Count; i++)
        {
            var at = start+i;
            var free = destination.FindIndex(at, c => c is null);
            if (free < 0)
            {
                if (destination.Count >= Limits.MaxSlotsPerLayer) return $"No room to insert here: existing clips would pass slot {Limits.MaxSlotsPerLayer}. Nothing was changed.";
                free = destination.Count; destination.Add(null);
            }
            for (var index = free; index > at; index--) destination[index] = destination[index-1];
            destination[at] = clips[i];
        }
        return null;
    }

    private void GrowSlots(int required)
    {
        var count = Math.Min(Limits.MaxSlotsPerLayer, Math.Max(SlotCount, ((required+7)/8)*8));
        foreach (var layer in Project.Layers)
            while (layer.Clips.Count < count) layer.Clips.Add(null);
    }

    private static void RestoreActiveSlot(LayerState layer, Guid? active)
    {
        var index = active is { } id ? layer.Clips.FindIndex(c => c?.Id == id) : -1;
        layer.ActiveSlot = index >= 0 ? index : null;
        // No clock/revision change: an active clip staying in this layer keeps its decoder and pause.
    }

    private Dictionary<(Guid Layer, int Slot), Guid> ClipLocations() => Project.Layers
        .SelectMany(l => l.Clips.Select((clip, slot) => (l.Id, slot, clip)))
        .Where(x => x.clip is not null).ToDictionary(x => (x.Id, x.slot), x => x.clip!.Id);

    private void RemapClipBindings(Dictionary<(Guid Layer, int Slot), Guid> previous)
    {
        var current = ClipLocations().ToDictionary(kv => kv.Value, kv => kv.Key);
        var effectOwners = Project.Layers.SelectMany(l => l.Clips.OfType<ClipDefinition>()
            .SelectMany(c => c.Effects.Select(e => (e.Id, Layer: l.Id)))).ToDictionary(x => x.Id, x => x.Layer);
        for (var i = 0; i < Project.MidiBindings.Count; i++)
        {
            var binding = Project.MidiBindings[i]; var target = binding.Target;
            if (target.Action == ControlAction.LaunchClip && target.LayerId is { } layer &&
                previous.TryGetValue((layer, target.Slot), out var clip) && current.TryGetValue(clip, out var location))
                target = target with { LayerId = location.Layer, Slot = location.Slot };
            else if (target.EffectId is { } effect && effectOwners.TryGetValue(effect, out var owner))
                target = target with { LayerId = owner };
            Project.MidiBindings[i] = binding with { Target = target };
        }
    }
}
