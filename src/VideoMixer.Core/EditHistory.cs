using System.Collections.Immutable;

namespace VideoMixer.Core;

public sealed partial class MixerEngine
{
    public const int HistoryLimit = 100;
    private sealed record Edit(string Name, Action Undo, Action Redo, string? MergeKey, long Group, DateTime Updated);
    private readonly List<Edit> _undo = [], _redo = [];
    private bool _historyReady, _restoringEdit;
    private long _editGroup;
    public event Action? HistoryChanged;
    public string? UndoLabel => _undo.LastOrDefault()?.Name;
    public string? RedoLabel => _redo.LastOrDefault()?.Name;
    public int UndoCount => _undo.Count;
    public void EndEditGroup() => _editGroup++;

    public void ClearHistory()
    {
        if (PerformanceLocked) return;
        _undo.Clear(); _redo.Clear(); EndEditGroup(); HistoryChanged?.Invoke();
    }
    private void RecordEdit(string name, Action undo, Action redo, string? mergeKey = null)
    {
        if (PerformanceLocked || !_historyReady || _restoringEdit) return;
        var now = DateTime.UtcNow;
        if (mergeKey is not null && _undo.LastOrDefault() is { } previous && previous.MergeKey == mergeKey &&
            previous.Group == _editGroup && now-previous.Updated < TimeSpan.FromSeconds(1))
            _undo[^1] = previous with { Redo = redo, Updated = now };
        else
        {
            if (mergeKey is null) EndEditGroup();
            _undo.Add(new(name, undo, redo, mergeKey, _editGroup, now));
            if (_undo.Count > HistoryLimit) _undo.RemoveAt(0);
        }
        _redo.Clear(); HistoryChanged?.Invoke();
    }
    public bool Undo() => RestoreEdit(_undo, _redo, undo: true);
    public bool Redo() => RestoreEdit(_redo, _undo, undo: false);
    private bool RestoreEdit(List<Edit> from, List<Edit> to, bool undo)
    {
        if (PerformanceLocked || from.Count == 0 || _restoringEdit) return false;
        _automaticLookMorph = null;
        var edit = from[^1];
        _restoringEdit = true;
        try { if (undo) edit.Undo(); else edit.Redo(); }
        finally { _restoringEdit = false; }
        from.RemoveAt(from.Count-1); to.Add(edit); EndEditGroup(); HistoryChanged?.Invoke(); return true;
    }

    // Retain the actual instances: later live parameter changes and decoder identities survive undo.
    // Capture slot lists separately because LayerState itself remains mutable.
    private sealed record Arrangement(LayerState[] Layers, ClipDefinition?[][] Slots, MidiBinding[] Bindings, MediaResource[] Resources,
        ImmutableArray<MatrixAreaGroup> MatrixAreas, ImmutableArray<MatrixClipGroup> MatrixClips);
    private Arrangement CaptureArrangement() => new(Project.Layers.ToArray(), Project.Layers.Select(l => l.Clips.ToArray()).ToArray(),
        Project.MidiBindings.ToArray(), Project.Resources.ToArray(), Project.MatrixAreaGroups, Project.MatrixClipGroups);
    private IDisposable ArrangementEdit(string name)
    {
        var before = CaptureArrangement();
        return new OnDispose(() =>
        {
            var after = CaptureArrangement();
            if (before.Layers.SequenceEqual(after.Layers) && before.Slots.Zip(after.Slots).All(x => x.First.SequenceEqual(x.Second)) &&
                before.Bindings.SequenceEqual(after.Bindings) && before.Resources.SequenceEqual(after.Resources) &&
                before.MatrixAreas == after.MatrixAreas && before.MatrixClips == after.MatrixClips) return;
            RecordEdit(name, () => RestoreArrangement(before), () => RestoreArrangement(after));
        });
    }
    private void RestoreArrangement(Arrangement state)
    {
        var active = Project.Layers.ToDictionary(l => l.Id, l => l.ActiveClip?.Id);
        Project.Layers = state.Layers.ToList();
        for (var i = 0; i < state.Layers.Length; i++)
        {
            var layer = state.Layers[i]; layer.Clips = state.Slots[i].ToList();
            // Never resurrect playback stopped by removal or an intervening live command.
            RestoreActiveSlot(layer, active.GetValueOrDefault(layer.Id));
        }
        Project.MidiBindings = state.Bindings.ToList(); _midiGates.Clear();
        Project.Resources = state.Resources.ToList();
        Project.MatrixAreaGroups = state.MatrixAreas;
        Project.MatrixClipGroups = state.MatrixClips;
        Project.SlotBank = Math.Clamp(Project.SlotBank, 0, BankCount-1);
        Changed?.Invoke(ChangeKind.Structure);
    }

    private IDisposable EffectsEdit(EffectAddress address, string name)
    {
        var before = EffectsAt(address)?.ToArray(); var enabled = ChainEnabled(address); var bindings = Project.MidiBindings.ToArray();
        return new OnDispose(() =>
        {
            var after = EffectsAt(address)?.ToArray(); var afterEnabled = ChainEnabled(address); var afterBindings = Project.MidiBindings.ToArray();
            if (before is null || after is null || before.SequenceEqual(after) && enabled == afterEnabled && bindings.SequenceEqual(afterBindings)) return;
            void Restore(EffectDefinition[] effects, bool on, MidiBinding[] map)
            {
                if (EffectsAt(address) is not { } chain) return;
                chain.Clear(); chain.AddRange(effects); SetChainFlag(address, on);
                Project.MidiBindings = map.ToList(); _midiGates.Clear(); Changed?.Invoke(ChangeKind.Effects);
            }
            RecordEdit(name, () => Restore(before, enabled, bindings), () => Restore(after, afterEnabled, afterBindings));
        });
    }

    /// <summary>Manual FX editing is undoable; Execute remains the unrecorded live/MIDI path.</summary>
    public void EditEffect(ControlTarget target, double value = 1)
    {
        if (PerformanceLocked) return;
        if (target.EffectId is not { } id || FindEffect(id) is not { } effect || !double.IsFinite(value) || !EffectParameters.ValidTarget(effect,target)) return;
        double Read() => target.Action switch {
            ControlAction.EffectParameter => EffectParameters.Read(effect,target.ParameterKey), ControlAction.EffectMix => effect.Mix,
            ControlAction.EffectEnabled => effect.Enabled ? 1 : 0, _ => double.NaN };
        var before = Read(); if (!double.IsFinite(before)) return;
        var beforeManual=IsManual(target);
        Execute(target, value); var after = Read(); var afterManual=IsManual(target); if (before == after && beforeManual==afterManual) return;
        void Restore(double v,bool manual)
        {
            SetManualFlag(target,manual);
            if (target.Action == ControlAction.EffectParameter) EffectParameters.Set(effect,target.ParameterKey,v);
            else if (target.Action == ControlAction.EffectMix) effect.Mix = v;
            else effect.Enabled = v > 0;
            Changed?.Invoke(ChangeKind.Parameter);
        }
        RecordEdit("Adjust "+EffectCatalog.Get(effect.Kind).Name, () => Restore(before,beforeManual), () => Restore(after,afterManual),
            target.Action == ControlAction.EffectEnabled ? null : id+":"+target.Action+":"+target.ParameterKey);
    }

    private sealed class OnDispose(Action action) : IDisposable
    {
        private Action? _action = action;
        public void Dispose() { var apply = _action; _action = null; apply?.Invoke(); }
    }
}
