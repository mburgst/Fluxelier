namespace Fluxelier.Core;

public sealed partial class MixerEngine
{
    public List<EffectDefinition>? EffectsAt(EffectAddress address) => address.Scope switch
    {
        EffectScope.Master => Project.MasterEffects,
        EffectScope.Group => Project.Show.FindGroup(address.GroupId)?.Effects ?? Project.LayerGroupFor(address.GroupId)?.Effects,
        EffectScope.Layer => address.LayerId is { } id ? Find(id)?.Effects : null,
        EffectScope.Clip => address.LayerId is { } id ? Find(id)?.Clips.FirstOrDefault(c => c?.Id == address.ClipId)?.Effects : null,
        _ => null
    };

    public IEnumerable<EffectDefinition> AllEffects() => Project.EnumerateEffects();
    public EffectDefinition? FindEffect(Guid id) => AllEffects().FirstOrDefault(e => e.Id == id);

    public bool SetEffectMixBlend(Guid id, BlendMode mode)
    {
        if (PerformanceLocked || FindEffect(id) is not { } effect || !BlendCatalog.ValidEffectMode(effect.Kind, mode)) return false;
        var before = effect.MixBlend;
        if (before == mode) return true;
        void Apply(BlendMode value)
        {
            effect.MixBlend = value;
            Changed?.Invoke(ChangeKind.Parameter);
        }
        Apply(mode);
        RecordEdit("Change effect blend", () => Apply(before), () => Apply(mode));
        return true;
    }

    public EffectDefinition? AddEffect(EffectAddress address, EffectKind kind, IsfFilter? isf = null)
    {
        if (PerformanceLocked) return null;
        var chain = EffectsAt(address);
        if (chain is null || chain.Count >= EffectCatalog.MaxPerChain || !Enum.IsDefined(kind) ||
            isf is not null && kind != EffectKind.IsfFilter) return null;
        using var edit = EffectsEdit(address, "Add effect");
        var effect = EffectCatalog.Create(kind) with { Isf = isf };
        chain.Add(effect); Changed?.Invoke(ChangeKind.Effects); return effect;
    }
    public void RemoveEffect(EffectAddress address, Guid effectId)
    {
        if (PerformanceLocked) return;
        using var edit = EffectsEdit(address, "Remove effect");
        if (EffectsAt(address)?.RemoveAll(e => e.Id == effectId) > 0)
        { PruneEffectBindings(); Changed?.Invoke(ChangeKind.Effects); }
    }
    public void MoveEffect(EffectAddress address, Guid effectId, int delta)
    {
        if (PerformanceLocked) return;
        var chain = EffectsAt(address);
        if (chain is null) return;
        var from = chain.FindIndex(e => e.Id == effectId);
        if (from < 0) return;
        var to = Math.Clamp(from + delta, 0, chain.Count - 1);
        if (from == to) return;
        using var edit = EffectsEdit(address, "Reorder effects");
        var effect = chain[from]; chain.RemoveAt(from); chain.Insert(to, effect);
        Changed?.Invoke(ChangeKind.Effects);
    }
    public void DuplicateEffect(EffectAddress address, Guid effectId)
    {
        if (PerformanceLocked) return;
        var chain = EffectsAt(address);
        if (chain is null || chain.Count >= EffectCatalog.MaxPerChain) return;
        var index = chain.FindIndex(e => e.Id == effectId);
        if (index < 0) return;
        using var edit = EffectsEdit(address, "Duplicate effect");
        chain.Insert(index + 1, chain[index].Duplicate()); Changed?.Invoke(ChangeKind.Effects);
    }

    public bool SetEffectImageMask(EffectAddress address, EffectDefinition expected, ImageMaskData? previous, ImageMaskData? image)
    {
        if (PerformanceLocked || !EffectParameters.SupportsImageMask(expected.Kind) || !ReferenceEquals(expected.ImageMask, previous) ||
            EffectsAt(address)?.Any(effect => ReferenceEquals(effect, expected)) != true) return false;
        if (previous == image) return true;
        void Apply(ImageMaskData? value) { expected.ImageMask = value; Changed?.Invoke(ChangeKind.Parameter); }
        Apply(image);
        RecordEdit(image is null ? "Clear image mask" : "Set image mask", () => Apply(previous), () => Apply(image));
        return true;
    }

    public bool SetEffectDisplacementMap(EffectAddress address, EffectDefinition expected, DisplacementMap? previous, DisplacementMap? map)
    {
        if (PerformanceLocked || expected.Kind != EffectKind.Displacement || !ReferenceEquals(expected.DisplacementMap, previous) ||
            EffectsAt(address)?.Any(effect => ReferenceEquals(effect, expected)) != true) return false;
        if (previous == map) return true;
        void Apply(DisplacementMap? value) { expected.DisplacementMap = value; Changed?.Invoke(ChangeKind.Parameter); }
        Apply(map);
        RecordEdit(map is null ? "Clear displacement map" : "Set displacement map", () => Apply(previous), () => Apply(map));
        return true;
    }

    public bool SetEffectLut(EffectAddress address, EffectDefinition expected, CubeLutData? previous, CubeLutData? lut)
    {
        if (PerformanceLocked || expected.Kind != EffectKind.CubeLut || !ReferenceEquals(expected.Lut, previous) ||
            EffectsAt(address)?.Any(effect => ReferenceEquals(effect, expected)) != true) return false;
        if (ReferenceEquals(previous, lut)) return true;
        void Apply(CubeLutData? value) { expected.Lut = value; Changed?.Invoke(ChangeKind.Parameter); }
        Apply(lut);
        RecordEdit(lut is null ? "Clear 3D LUT" : "Set 3D LUT", () => Apply(previous), () => Apply(lut));
        return true;
    }

    public bool SetEffectRetroPalette(EffectAddress address, EffectDefinition expected, RetroPaletteData? previous, RetroPaletteData? palette,
        double? ditherMethod = null, double? ditherStrength = null, double? ditherSize = null)
    {
        if (PerformanceLocked || expected.Kind != EffectKind.RetroPalette || !ReferenceEquals(expected.CustomPalette, previous) ||
            EffectsAt(address)?.Any(effect => ReferenceEquals(effect, expected)) != true) return false;
        if (ditherStrength is not (null or >= 0 and <= 1) || ditherSize is not (null or >= 0 and <= 1) ||
            ditherMethod is { } method && (!(method is >= 0 and <= 1) ||
                EffectParameters.Get(EffectKind.RetroPalette, "ditherMethod")!.Normalize(method) != method)) return false;

        var samePalette = previous == palette || previous is not null && palette is not null &&
            previous.Name == palette.Name && previous.Colors.AsSpan().SequenceEqual(palette.Colors.AsSpan());
        var changes = new List<(ControlTarget Target, double? Before, double After, bool WasManual, bool IsManual)>(3);
        void Collect(string key, double? value)
        {
            if (value is not { } next) return;
            var target = new ControlTarget(ControlAction.EffectParameter, EffectId: expected.Id, ParameterKey: key);
            var wasManual = IsManual(target);
            var isManual = HasDriver(target);
            if (expected.Parameter(key) == next && wasManual == isManual) return;
            double? before = expected.Parameters.TryGetValue(key, out var authored) ? authored : null;
            changes.Add((target, before, next, wasManual, isManual));
        }
        Collect("ditherMethod", ditherMethod);
        Collect("ditherStrength", ditherStrength);
        Collect("ditherSize", ditherSize);
        if (samePalette && changes.Count == 0) return true;

        void Apply(bool undo)
        {
            if (!samePalette) expected.CustomPalette = undo ? previous : palette;
            foreach (var change in changes)
            {
                var key = change.Target.ParameterKey!;
                var value = undo ? change.Before : change.After;
                if (value is { } authored) EffectParameters.Set(expected, key, authored);
                else expected.Parameters = expected.Parameters.Remove(key);
                SetManualFlag(change.Target, undo ? change.WasManual : change.IsManual);
            }
            Changed?.Invoke(ChangeKind.Parameter);
        }
        Apply(undo: false);
        RecordEdit(palette is null ? "Use system palette" : "Apply retro palette",
            () => Apply(undo: true), () => Apply(undo: false));
        return true;
    }
    public void ReplaceEffects(EffectAddress address, IEnumerable<EffectDefinition> effects)
    {
        if (PerformanceLocked) return;
        var chain = EffectsAt(address);
        if (chain is null) return;
        var copies = effects.Select(e => e.Duplicate()).ToList();
        if (copies.Count > EffectCatalog.MaxPerChain) throw new InvalidOperationException($"Maximum {EffectCatalog.MaxPerChain} effects per chain.");
        EffectPresetStorage.ValidateEffects(copies);
        using var edit = EffectsEdit(address, "Replace effect chain");
        chain.Clear(); chain.AddRange(copies); PruneEffectBindings(); Changed?.Invoke(ChangeKind.Effects);
    }
    public bool ChainEnabled(EffectAddress address) => address.Scope switch
    {
        EffectScope.Master => Project.MasterEffectsEnabled,
        EffectScope.Group => Project.Show.FindGroup(address.GroupId)?.EffectsEnabled ?? Project.LayerGroupFor(address.GroupId)?.EffectsEnabled ?? false,
        EffectScope.Layer => address.LayerId is { } id && Find(id)?.EffectsEnabled == true,
        EffectScope.Clip => address.LayerId is { } id && Find(id)?.Clips.FirstOrDefault(c => c?.Id == address.ClipId)?.EffectsEnabled == true,
        _ => false
    };
    public void SetChainEnabled(EffectAddress address, bool enabled)
    {
        if (PerformanceLocked) return;
        if (EffectsAt(address) is null || ChainEnabled(address) == enabled) return;
        using var edit = EffectsEdit(address, "Bypass effect chain");
        SetChainFlag(address, enabled);
        Changed?.Invoke(ChangeKind.Parameter);
    }
    private void SetChainFlag(EffectAddress address, bool enabled)
    {
        if (address.Scope == EffectScope.Master) Project.MasterEffectsEnabled = enabled;
        else if (address.Scope == EffectScope.Group)
        {
            if (Project.Show.FindGroup(address.GroupId) is { } group) group.EffectsEnabled = enabled;
            else if (Project.LayerGroupFor(address.GroupId) is { } nested) nested.EffectsEnabled = enabled;
        }
        else if (address.LayerId is { } id && Find(id) is { } layer)
        {
            if (address.Scope == EffectScope.Layer) layer.EffectsEnabled = enabled;
            else if (layer.Clips.FirstOrDefault(c => c?.Id == address.ClipId) is { } clip) clip.EffectsEnabled = enabled;
        }
    }
    public void SetResolution(MediaResolution resolution)
    {
        if (PerformanceLocked) return;
        if (!Enum.IsDefined(resolution) || Project.Resolution == resolution) return;
        Project.Resolution = resolution;
        CancelCue();
        foreach(var item in Project.Layers)item.Transition=null;
        foreach (var layer in Project.Layers.Where(l => l.ActiveClip is { Framing: null } clip && ClipFraming.Supports(clip.Kind)))
        {
            var paused = layer.Paused;
            layer.RestartPlayback();
            if (paused) layer.TogglePause();
            if (Project.Mode == SetMode.Presentation) RestartPlaylistTiming(layer);
        }
        Changed?.Invoke(ChangeKind.Playback);
    }
    private void PruneEffectBindings()
    {
        var ids = AllEffects().Select(e => e.Id).ToHashSet();
        Project.MidiBindings.RemoveAll(b => b.Target.EffectId is { } id && !ids.Contains(id));
    }
}
