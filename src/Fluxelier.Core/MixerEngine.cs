namespace Fluxelier.Core;

/// <summary>Single-owner state. The host serializes commands onto its UI/control thread.</summary>
public sealed partial class MixerEngine
{
    public MixerLimits Limits { get; }
    public MixerProject Project { get; private set; } = new();
    public event Action<ChangeKind>? Changed;
    private readonly Dictionary<(string Device, MidiMessageKind Kind, int Channel, int Number), bool> _midiGates = [];
    private readonly TimeProvider _time;

    public MixerEngine(MixerLimits? limits = null, TimeProvider? timeProvider = null)
    {
        _time = timeProvider ?? TimeProvider.System;
        Transport = new(_time);
        Changed += PruneQueuedLaunches;
        Changed += MaintainMidiState;
        Changed += RefreshPerformanceBindings;
        Changed += MaintainShowState;
        Changed += MaintainPlaylists;
        Limits = limits ?? new();
        if (Limits.MaxLayers < 1 || Limits.SlotsPerLayer < 1 || Limits.MaxSlotsPerLayer < Limits.SlotsPerLayer) throw new ArgumentOutOfRangeException(nameof(limits));
        for (var i = 0; i < Limits.MaxLayers; i++) AddLayer();
        _historyReady = true;
    }

    public LayerState? AddLayer()
    {
        if (PerformanceLocked || Project.Layers.Count >= Limits.MaxLayers) return null;
        using var edit = ArrangementEdit("Add layer");
        var number = 1;
        while (Project.Layers.Any(l => l.Name == $"Layer {number}")) number++;
        var layer = new LayerState { Name = $"Layer {number}", Clips = Enumerable.Repeat<ClipDefinition?>(null, SlotCount).ToList() };
        Project.Layers.Add(layer);
        Changed?.Invoke(ChangeKind.Structure);
        return layer;
    }

    /// <summary>Moves a layer up or down in the mix. Its clips, effects, mappings and playback go with it.</summary>
    public bool MoveLayer(Guid id, int target)
    {
        var index = Project.Layers.FindIndex(l => l.Id == id);
        if (PerformanceLocked || index < 0 || target < 0 || target >= Project.Layers.Count || target == index) return false;
        using var edit = ArrangementEdit("Move layer");
        var layer = Project.Layers[index];
        Project.Layers.RemoveAt(index);
        Project.Layers.Insert(target, layer);
        Changed?.Invoke(ChangeKind.Structure);
        return true;
    }

    /// <summary>Removes the clips of a layer from the matrix in one step.</summary>
    public bool ClearLayer(Guid id) => Find(id) is { } layer && layer.Clips.OfType<ClipDefinition>().Select(clip => clip.Id).ToArray() is { Length: > 0 } clips &&
        DeleteClips(id, clips);

    public bool RemoveLayer(Guid id)
    {
        if (PerformanceLocked || Project.Layers.Count <= 1) return false;
        using var edit = ArrangementEdit("Remove layer");
        var removed = Project.Layers.RemoveAll(l => l.Id == id) > 0;
        if (removed)
        {
            Project.MidiBindings.RemoveAll(b => b.Target.LayerId == id);
            PruneEffectBindings();
            TrimMatrixAreas();
            PruneMatrixClipGroups();
            Changed?.Invoke(ChangeKind.Structure);
        }
        return removed;
    }

    // Renderers and the media pool look layers up several times per frame.
    public LayerState? Find(Guid id)
    {
        foreach (var layer in Project.Layers)
            if (layer.Id == id) return layer;
        return null;
    }

    public void SetClip(Guid layerId, int slot, ClipDefinition? clip)
    {
        if (PerformanceLocked) return;
        var layer = Find(layerId);
        if (layer is null || slot < 0 || slot >= layer.Clips.Count) return;
        var previous = layer.Clips[slot];
        if (ReferenceEquals(previous, clip)) return;
        if (clip is not null && (clip.Id == Guid.Empty || clip.Id != previous?.Id &&
            Project.Layers.Any(row => row.Clips.Any(existing => existing?.Id == clip.Id))))
            throw new InvalidOperationException("Clips must have unique IDs. Use Move for clips already in this session.");
        var resources = clip is null ? null : PlanResources([clip]) ?? throw new InvalidOperationException("Media library limit reached or invalid clip.");
        using var edit = ArrangementEdit(clip is null ? "Clear clip" : "Place clip");
        if (resources is not null) AdoptResources(resources);
        layer.Clips[slot] = clip;
        PruneEffectBindings();
        if (previous is not null && previous.Id != clip?.Id) PruneMatrixClipGroups();
        if (layer.ActiveSlot == slot) layer.ActiveSlot = null;
        Changed?.Invoke(ChangeKind.Structure);
    }

    public void Execute(ControlTarget target, double value = 1)
    {
        if (!double.IsFinite(value)) return;
        if (target.ParameterKey is not null && target.Action != ControlAction.EffectParameter) return;
        if(target.MacroId is not null && target.Action!=ControlAction.MacroValue)return;
        value = Math.Clamp(value, 0, 1);
        var layer = target.LayerId is { } id ? Find(id) : null;
        switch (target.Action)
        {
            case ControlAction.LaunchClip when layer is not null:
                if (target.Slot < 0 || target.Slot >= layer.Clips.Count || layer.Clips[target.Slot] is not { } clip) return;
                if (value <= 0) ReleaseClip(layer, clip);
                else if (Project.Mode == SetMode.Presentation) StartPlaylist(layer.Id, clip.Id);
                else PressClip(layer, clip);
                return;
            case ControlAction.MuteLayer when layer is not null && value > 0: ToggleMute(layer.Id); return;
            case ControlAction.SoloLayer when layer is not null && value > 0: ToggleSolo(layer.Id); return;
            case ControlAction.StopLayer when layer is not null && value > 0:
                if (Project.Mode == SetMode.Presentation) { StopPlaylist(layer); return; }
                CancelCue(); _queued.Remove(layer.Id); layer.ActiveSlot = null; layer.Transition=null; SuspendAutopilot(layer); break;
            case ControlAction.Crossfade: _crossfade = null; TakeManual(target); Project.Show.Crossfade=value; break;
            case ControlAction.CrossfadeAuto when value > 0: FadeCrossfader(); return;
            case ControlAction.StopAll when value > 0: StopAll(); return;
            case ControlAction.SelectedClipCuePoint when value > 0: JumpToSelectedCuePoint(target.Slot); return;
            case ControlAction.LookMorph when target == LookMorphMidiTarget: SetLookMorphPosition(value); return;
            case ControlAction.StartLookMorph when value > 0 && IsGlobalMidiTarget(target): StartLookMorph(); return;
            case ControlAction.CueGo when value>0: GoCue(); return;
            case ControlAction.CueNext when value>0: StepCue(1); return;
            case ControlAction.CuePrevious when value>0: StepCue(-1); return;
            case ControlAction.SelectedClipFourBeats or ControlAction.SelectedClipEightBeats:
                TryRequestSelectedClipBeatLength(target, value);
                return;
            case ControlAction.Tempo: SetTempo(BeatClock.MinimumBpm+value*(BeatClock.MaximumBpm-BeatClock.MinimumBpm)); return;
            case ControlAction.TapTempo when value > 0: TapTempo(); return;
            case ControlAction.SyncBeat when value > 0: SynchronizeBeat(); return;
            case ControlAction.LaunchColumn when value > 0: LaunchColumn(target.Slot); return;
            case ControlAction.CancelQueued when value > 0: CancelQueuedLaunches(); return;
            case ControlAction.Autopilot when value > 0: SetAutopilotRunning(!AutopilotRunning); return;
            case ControlAction.AutopilotNext when value > 0: AdvanceAutopilotNow(); return;
            case ControlAction.PreviousBank when value > 0: SetSlotBank(Project.SlotBank-1); return;
            case ControlAction.NextBank when value > 0: SetSlotBank(Project.SlotBank+1); return;
            case ControlAction.LayerOpacity when layer is not null: TakeManual(target); layer.Opacity = value; break;
            case ControlAction.MacroValue when target.MacroId is { } macroId && FindMacro(macroId) is { } macro: TakeManual(target); macro.Value=value; break;
            case ControlAction.EffectAmount when layer is not null:
                var legacy = layer.Effects.FirstOrDefault(e => e.Kind == EffectKind.Desaturate);
                if (legacy is null)
                {
                    if (PerformanceLocked || layer.Effects.Count >= EffectCatalog.MaxPerChain) return;
                    legacy = EffectCatalog.Create(EffectKind.Desaturate); layer.Effects.Add(legacy);
                }
                legacy.Amount = value;
                TakeManual(new(ControlAction.EffectParameter,EffectId:legacy.Id));
                Changed?.Invoke(ChangeKind.Effects);
                return;
            case ControlAction.EffectParameter when target.EffectId is { } parameterId:
                if (FindEffect(parameterId) is not { } amountEffect) return;
                if (!EffectParameters.Set(amountEffect,target.ParameterKey,value)) return; TakeManual(target); break;
            case ControlAction.EffectMix when target.EffectId is { } mixId:
                if (FindEffect(mixId) is not { } mixEffect) return;
                TakeManual(target); mixEffect.Mix = value; break;
            case ControlAction.EffectEnabled when target.EffectId is { } enabledId && value > 0:
                if (FindEffect(enabledId) is not { } enabledEffect) return;
                enabledEffect.Enabled = !enabledEffect.Enabled; break;
            case ControlAction.PauseLayer when layer is not null && layer.ActiveClip is not null && value > 0:
                if (Project.Mode == SetMode.Presentation) { TogglePlaylistPause(layer); return; }
                if(FollowActive)CancelCue();
                layer.TogglePause();
                Changed?.Invoke(ChangeKind.Playback);
                return;
            case ControlAction.MasterOpacity: TakeManual(target); Project.MasterOpacity = value; break;
            case ControlAction.Blackout when value > 0: Project.Blackout = !Project.Blackout; break;
            default: return;
        }
        Changed?.Invoke(target.Action == ControlAction.StopLayer ? ChangeKind.Playback : ChangeKind.Parameter);
    }

    public bool SetClipBlend(Guid layerId, Guid clipId, BlendMode blend)
    {
        if (PerformanceLocked || !Enum.IsDefined(blend) || Find(layerId)?.Clips.FirstOrDefault(c => c?.Id == clipId) is not { } clip) return false;
        var before = clip.Blend;
        if (before == blend) return true;
        void Apply(BlendMode value) { clip.Blend = value; Changed?.Invoke(ChangeKind.Parameter); }
        Apply(blend);
        RecordEdit("Clip blend mode", () => Apply(before), () => Apply(blend));
        return true;
    }

    public void SetClipColor(Guid id, int slot, int color)
    {
        if (PerformanceLocked) return;
        if (Find(id) is not { } layer || slot < 0 || slot >= layer.Clips.Count || layer.Clips[slot] is not { } clip) return;
        var before = clip.PadColor; var after = Math.Clamp(color, 0, 127);
        if (before == after) return;
        void Apply(int value) { clip.PadColor = value; Changed?.Invoke(ChangeKind.Parameter); }
        Apply(after); RecordEdit("Clip pad color", () => Apply(before), () => Apply(after));
    }

    public void ToggleMute(Guid id)
    {
        if (Find(id) is not { } layer) return;
        layer.Muted = !layer.Muted;
        Changed?.Invoke(ChangeKind.Parameter);
    }

    /// <summary>Several layers can be on solo. All others disappear from the mix and keep playing.</summary>
    public void ToggleSolo(Guid id)
    {
        if (Find(id) is not { } layer) return;
        layer.Solo = !layer.Solo;
        Changed?.Invoke(ChangeKind.Parameter);
    }

    /// <summary>Count solo switches, including a group whose last member was moved away.</summary>
    public int SoloCount => Project.Mode == SetMode.Vj
        ? Project.Layers.Count(layer => layer.Solo) + Project.LayerGroups.Count(group => group.Solo)
        : 0;

    /// <summary>Release all VJ solos in a single live update, keeping mutes and playback intact.</summary>
    public int ClearAllSolos()
    {
        var count = SoloCount;
        if (count == 0) return 0;
        foreach (var layer in Project.Layers) layer.Solo = false;
        foreach (var group in Project.LayerGroups) group.Solo = false;
        Changed?.Invoke(ChangeKind.Parameter);
        return count;
    }

    public void StopAll()
    {
        ClearPlayback();
        Changed?.Invoke(ChangeKind.Preparation);
        Changed?.Invoke(Project.Mode == SetMode.Presentation ? ChangeKind.PlaybackCompleted : ChangeKind.Playback);
    }

    private void ClearPlayback()
    {
        ClearLookMorph();
        StopGesture();
        ResetShow();
        _queued.Clear();
        ResetAutopilot();
        _playlists.Clear();
        foreach (var layer in Project.Layers)
        {
            layer.HoldPlaylistFrame(false);
            layer.ActiveSlot = null;
        }
    }

    public bool Bind(MidiMessage message, ControlTarget target)
    {
        if (PerformanceLocked || !IsValidMidiMessage(message) || !IsValidMidiTarget(target)) return false;
        if (target.Action == ControlAction.LookMorph && message.Kind != MidiMessageKind.ControlChange) return false;
        if (Project.MidiBindings.Count >= 4096 && !Project.MidiBindings.Any(b => Matches(b,message))) return false;
        var before = Project.MidiBindings.ToArray();
        _midiGates.Remove((message.Device, message.Kind, message.Channel, message.Number));
        Project.MidiBindings.RemoveAll(b => Matches(b, message));
        Project.MidiBindings.Add(new(message.Device, message.Kind, message.Channel, message.Number, target));
        var after = Project.MidiBindings.ToArray();
        void Restore(MidiBinding[] bindings) { Project.MidiBindings = bindings.ToList(); _midiGates.Clear(); Changed?.Invoke(ChangeKind.Mapping); }
        if (!before.SequenceEqual(after)) RecordEdit("MIDI mapping", () => Restore(before), () => Restore(after));
        Changed?.Invoke(ChangeKind.Mapping);
        // A button press used for learning must be released before it can fire.
        var startMorph = target.Action == ControlAction.StartLookMorph;
        if (message is { Kind: MidiMessageKind.ControlChange, Value: >= 64 } && (startMorph || IsSelectedClipBeatPreset(target.Action)) ||
            message is { Kind: MidiMessageKind.Note, Value: > 0 } && startMorph)
            _midiGates[(message.Device, message.Kind, message.Channel, message.Number)] = true;
        WatchLearnedKnob(message, target);
        return true;
    }

    public bool ApplyMappedMidi(MidiMessage message) => ApplyMidi(message);

    /// <summary>Custom mappings take precedence over the host's device profile. Both use the same pickup/gate path.</summary>
    public bool ApplyMidi(MidiMessage message, ControlTarget? profileTarget = null)
    {
        if (!IsValidMidiMessage(message)) return false;
        var binding = Project.MidiBindings.FirstOrDefault(b => Matches(b, message));
        if (binding is null && profileTarget is not null) binding = new(message.Device,message.Kind,message.Channel,message.Number,profileTarget);
        var startMorph = binding?.Target.Action == ControlAction.StartLookMorph;
        if (message is { Kind: MidiMessageKind.Note, Value: 0 } && _heldClips.Remove(MidiControlKey.From(message), out var held)) Execute(held, 0);
        if (message is { Kind: MidiMessageKind.Note, Value: 0 } && !startMorph) return binding is not null;
        if (binding is null) { LastMidiFeedback = new(message,null,MidiInputState.Unmapped); return false; }
        if (!IsValidMidiTarget(binding.Target)) { LastMidiFeedback = new(message,binding.Target,MidiInputState.Unmapped); return true; }
        if (binding.Target.Action == ControlAction.LookMorph &&
            (message.Kind != MidiMessageKind.ControlChange || _lookMorph is null || IsRecordingGesture))
        {
            LastMidiFeedback = new(message, binding.Target, MidiInputState.Unavailable);
            return true;
        }
        if (IsStillLearningKnob(message, ref binding)) return true;
        if (binding.Encoding != MidiEncoding.Absolute && message.Kind == MidiMessageKind.ControlChange && IsContinuousMidiAction(binding.Target.Action))
            return TurnEndlessKnob(message, binding);
        var normalized = Math.Clamp(message.Value / 127.0, 0, 1);
        if (binding.Inverted) normalized = 1 - normalized;
        var value = binding.Minimum + normalized * (binding.Maximum - binding.Minimum);
        var beatPreset = IsSelectedClipBeatPreset(binding.Target.Action);
        if (startMorph || message.Kind == MidiMessageKind.ControlChange && !IsContinuousMidiAction(binding.Target.Action))
        {
            // Button mappings fire once per press. Note velocity is independent of the CC threshold.
            var key = (message.Device, message.Kind, message.Channel, message.Number);
            var high = message.Kind == MidiMessageKind.Note ? message.Value > 0 : value >= .5;
            var wasHigh = _midiGates.GetValueOrDefault(key);
            _midiGates[key] = high;
            if (!high && _heldClips.Remove(MidiControlKey.From(message), out held)) Execute(held, 0);
            if (!high || wasHigh) return true;
            value = 1;
        }
        if (Project.MidiPickupEnabled && message.Kind == MidiMessageKind.ControlChange && IsContinuousMidiAction(binding.Target.Action) &&
            !TryPickup(message,binding,value)) return true;
        if (beatPreset || startMorph || binding.Target.Action == ControlAction.SelectedClipCuePoint)
        {
            var applied = startMorph ? StartLookMorph() : beatPreset ? TryRequestSelectedClipBeatLength(binding.Target, value) : JumpToSelectedCuePoint(binding.Target.Slot);
            LastMidiFeedback = new(message, binding.Target, applied ? MidiInputState.Applied : MidiInputState.Unavailable);
            return true;
        }
        Execute(binding.Target, value);
        if (binding.Target is { Action: ControlAction.LaunchClip, LayerId: { } layerId } launch &&
            Find(layerId)?.Clips.ElementAtOrDefault(launch.Slot)?.Trigger == ClipTrigger.Hold)
            _heldClips[MidiControlKey.From(message)] = launch;
        if (_midiPickup.TryGetValue(MidiControlKey.From(message),out var pickup)) pickup.Observed = ReadMidiValue(binding.Target);
        LastMidiFeedback = new(message,binding.Target,MidiInputState.Applied);
        return true;
    }

    private static bool Matches(MidiBinding binding, MidiMessage message) =>
        binding.Device == message.Device && binding.Kind == message.Kind && binding.Channel == message.Channel && binding.Number == message.Number;

    public void Load(MixerProject project, Guid? assignedPlaylistFeed = null)
    {
        if (PerformanceLocked) return;
        ProjectStorage.Validate(project, Limits);
        if (assignedPlaylistFeed is { } feed && (project.Mode != SetMode.Presentation ||
            !project.Layers.Any(l => l.Id == feed && l.Clips.Any(c => c is not null && PlaylistSettings.Supports(c.Kind)))))
            throw new ArgumentException("The assigned playlist feed is unavailable.", nameof(assignedPlaylistFeed));
        ProjectStorage.ClearVolatilePlayback(project);
        foreach (var layer in project.Layers) layer.RestartPlayback();
        _midiGates.Clear();
        ClearLookMorph();
        Project = project;
        AssignedPlaylistFeed = assignedPlaylistFeed;
        _playlists.Clear();
        ResetShow();
        StopGesture();
        ResetMidiInput();
        ResetTransport();
        ResetAutopilot();
        RestoreLookMorphPair();
        ClearHistory();
        Changed?.Invoke(ChangeKind.Structure);
    }

    public void SeedDemo()
    {
        if (PerformanceLocked || Project.Mode != SetMode.Vj) return;
        ClearLookMorph();
        ResetMidiInput();
        ResetTransport();
        var sources = GeneratorCatalog.StarterNames;
        for (var slot = 0; slot < sources.Count && slot < Limits.SlotsPerLayer; slot++)
            Project.Layers[0].Clips[slot] = new() { Name = sources[slot], Kind = SourceKind.Generator,
                Source = sources[slot], PadColor = PadColors.Choices[slot % PadColors.Choices.Count].Midi };
        Project.Layers[0].ActiveSlot = 0;
        ResourceCatalog.Migrate(Project);
        PruneMatrixClipGroups();
        ClearHistory();
        Changed?.Invoke(ChangeKind.Structure);
    }
}
