namespace Fluxelier.Core;

public readonly record struct MidiControlKey(string Device,MidiMessageKind Kind,int Channel,int Number)
{
    public static MidiControlKey From(MidiMessage message) => new(message.Device,message.Kind,message.Channel,message.Number);
    public static MidiControlKey From(MidiBinding binding) => new(binding.Device,binding.Kind,binding.Channel,binding.Number);
}
public enum MidiInputState { Unmapped, Waiting, Applied, OutsideRange, Unavailable }
public sealed record MidiInputFeedback(MidiMessage Message,ControlTarget? Target,MidiInputState State,double? TargetPosition = null);

public sealed partial class MixerEngine
{
    private sealed class PickupState(MidiBinding binding)
    {
        public MidiBinding Binding { get; } = binding;
        public double? Previous, Observed;
        public bool Captured;
    }
    private readonly Dictionary<MidiControlKey,PickupState> _midiPickup = [];
    public MidiInputFeedback? LastMidiFeedback { get; private set; }
    /// <summary>The control owner resolves the current UI selection when a preset is requested.</summary>
    public Func<int, bool>? SelectedClipBeatLengthRequested { get; set; }
    /// <summary>The control owner jumps to a cue point of the clip that is selected in the interface.</summary>
    public Func<int, bool>? SelectedClipCuePointRequested { get; set; }

    public static bool IsValidMidiMessage(MidiMessage message) => !string.IsNullOrWhiteSpace(message.Device) &&
        Enum.IsDefined(message.Kind) && message.Channel is >= 0 and <= 15 && message.Number is >= 0 and <= 127 && message.Value is >= 0 and <= 127;
    public static bool IsContinuousMidiAction(ControlAction action) => action is ControlAction.LayerOpacity or ControlAction.MasterOpacity or
        ControlAction.EffectAmount or ControlAction.EffectParameter or ControlAction.EffectMix or ControlAction.Tempo or ControlAction.MacroValue or ControlAction.Crossfade or ControlAction.LookMorph;
    public static bool IsSelectedClipBeatPreset(ControlAction action) =>
        action is ControlAction.SelectedClipFourBeats or ControlAction.SelectedClipEightBeats;
    internal static bool IsGlobalMidiTarget(ControlTarget target) =>
        target is { LayerId: null, Slot: 0, EffectId: null, ParameterKey: null, MacroId: null };
    internal static bool IsSelectedClipBeatTarget(ControlTarget target) => IsSelectedClipBeatPreset(target.Action) && IsGlobalMidiTarget(target);
    private bool TryRequestSelectedClipBeatLength(ControlTarget target, double value) =>
        value > 0 && Project.Mode == SetMode.Vj && IsSelectedClipBeatTarget(target) &&
        SelectedClipBeatLengthRequested?.Invoke(target.Action == ControlAction.SelectedClipFourBeats ? 4 : 8) == true;

    public bool IsValidMidiTarget(ControlTarget target) => (target.ParameterKey is null || target.Action == ControlAction.EffectParameter) &&
        (target.MacroId is null || target.Action==ControlAction.MacroValue) &&
        (target.LayerId is null || Find(target.LayerId.Value) is not null) && (target.Action switch
    {
        ControlAction.LaunchClip => Find(target.LayerId ?? Guid.Empty) is { } layer && target.Slot >= 0 && target.Slot < layer.Clips.Count,
        ControlAction.LaunchColumn => target.Slot >= 0 && target.Slot < SlotCount,
        ControlAction.MacroValue => target.MacroId is { } macro && FindMacro(macro) is not null,
        ControlAction.LayerOpacity or ControlAction.StopLayer or ControlAction.PauseLayer or ControlAction.MuteLayer or ControlAction.SoloLayer or
            ControlAction.EffectAmount => Find(target.LayerId ?? Guid.Empty) is not null,
        ControlAction.EffectParameter or ControlAction.EffectMix or ControlAction.EffectEnabled => target.EffectId is { } id && FindEffect(id) is { } effect && EffectParameters.ValidTarget(effect,target),
        ControlAction.SelectedClipFourBeats or ControlAction.SelectedClipEightBeats => IsSelectedClipBeatTarget(target),
        ControlAction.SelectedClipCuePoint => target is { LayerId: null, EffectId: null, MacroId: null, Slot: >= 0 and < ClipCuePoints.Count },
        ControlAction.LookMorph or ControlAction.StartLookMorph => IsGlobalMidiTarget(target),
        _ => Enum.IsDefined(target.Action)
    });
    private double? ReadMidiValue(ControlTarget target)
    {
        var value=ReadMidiBase(target);
        target=ResolveMidiTarget(target);
        return value is { } n && PerformanceTargets.Available(Project,target,true) ? SamplePerformance().Read(target,n) : value;
    }
    private double? ReadMidiBase(ControlTarget target) => target.Action switch
    {
        ControlAction.MasterOpacity => Project.MasterOpacity,
        ControlAction.Crossfade => Project.Show.Crossfade,
        ControlAction.LookMorph => IsRecordingGesture ? null : _lookMorph?.Position,
        ControlAction.MacroValue => FindMacro(target.MacroId ?? Guid.Empty)?.Value,
        ControlAction.LayerOpacity => Find(target.LayerId ?? Guid.Empty)?.Opacity,
        ControlAction.EffectAmount => Find(target.LayerId ?? Guid.Empty)?.Effects.FirstOrDefault(e => e.Kind == EffectKind.Desaturate)?.Amount ?? 0,
        ControlAction.EffectParameter => FindEffect(target.EffectId ?? Guid.Empty) is { } effect ? EffectParameters.Read(effect,target.ParameterKey) : null,
        ControlAction.EffectMix => FindEffect(target.EffectId ?? Guid.Empty)?.Mix,
        ControlAction.Tempo => (Project.TempoBpm-BeatClock.MinimumBpm)/(BeatClock.MaximumBpm-BeatClock.MinimumBpm),
        _ => null
    };
    public void SetMidiPickup(bool enabled)
    {
        if (PerformanceLocked) return;
        if (Project.MidiPickupEnabled == enabled) return;
        Project.MidiPickupEnabled = enabled; ResetMidiInput(); Changed?.Invoke(ChangeKind.Parameter);
    }
    /// <summary>After a reconnect or mapping change, discard the previous input's positions, buttons and unfinished knob detection.</summary>
    public void ResetMidiInput()
    {
        _knobWatch = null;
        ReleaseHeldClips();
        _midiPickup.Clear();
        _midiGates.Clear();
        LastMidiFeedback = null;
    }

    public MidiInputState? MidiPickupState(MidiBinding binding, double effectiveValue)
    {
        if (!Project.MidiPickupEnabled || binding.Kind != MidiMessageKind.ControlChange || binding.Encoding != MidiEncoding.Absolute ||
            !IsContinuousMidiAction(binding.Target.Action)) return null;
        if (effectiveValue < Math.Min(binding.Minimum, binding.Maximum)-1e-9 ||
            effectiveValue > Math.Max(binding.Minimum, binding.Maximum)+1e-9)
            return MidiInputState.OutsideRange;
        return _midiPickup.TryGetValue(MidiControlKey.From(binding), out var current) && current.Binding == binding &&
            current.Captured && (TracksMovingMidiTarget(binding.Target) ||
                current.Observed is { } observed && Math.Abs(observed-effectiveValue) <= 1e-9)
            ? MidiInputState.Applied : MidiInputState.Waiting;
    }
    private void MaintainMidiState(ChangeKind kind)
    {
        if (kind == ChangeKind.Mapping) { ResetMidiInput(); return; }
        if (kind is not (ChangeKind.Structure or ChangeKind.Effects)) return;
        foreach (var item in _midiPickup.ToArray())
            if (!IsValidMidiTarget(item.Value.Binding.Target)) _midiPickup.Remove(item.Key);
        if (LastMidiFeedback?.Target is { } target && !IsValidMidiTarget(target)) LastMidiFeedback = null;
    }
    private bool TryPickup(MidiMessage message,MidiBinding binding,double mapped)
    {
        var current = ReadMidiValue(binding.Target);
        if (current is null) return false;
        var key = MidiControlKey.From(message);
        if (!_midiPickup.TryGetValue(key,out var state) || state.Binding != binding)
        {
            // Bound runtime memory even for hosts supplying arbitrary device-profile names.
            if (_midiPickup.Count >= 4096) _midiPickup.Clear();
            _midiPickup[key] = state = new(binding);
        }
        if (state.Observed is { } observed && Math.Abs(observed-current.Value) > 1e-9 && !TracksMovingMidiTarget(binding.Target))
        { state.Captured = false; state.Previous = null; } // Mouse, other controller, undo or preset changed the target.
        state.Observed = current;
        var span = binding.Maximum-binding.Minimum;
        var rawTarget = Math.Abs(span) < 1e-12 ? 0 : (current.Value-binding.Minimum)/span;
        var unreachable = current < Math.Min(binding.Minimum,binding.Maximum)-1e-9 || current > Math.Max(binding.Minimum,binding.Maximum)+1e-9;
        if (binding.Inverted) rawTarget = 1-rawTarget;
        var raw = message.Value/127d;
        if (unreachable)
        {
            state.Captured = false; state.Previous = null;
            LastMidiFeedback = new(message,binding.Target,MidiInputState.OutsideRange); return false;
        }
        if (!state.Captured)
        {
            var near = Math.Abs(mapped-current.Value) <= Math.Abs(span)/127+1e-9;
            var crossed = state.Previous is { } previous && (previous-rawTarget)*(raw-rawTarget) <= 0;
            state.Captured = near || crossed;
        }
        state.Previous = raw;
        if (state.Captured) return true;
        LastMidiFeedback = new(message,binding.Target,MidiInputState.Waiting,Math.Clamp(rawTarget,0,1)); return false;
    }

    // Runtime only: the knob that was learned last and the values that tell what kind it is.
    private (MidiControlKey Key, EndlessKnobDetector Detector)? _knobWatch;

    private void WatchLearnedKnob(MidiMessage message, ControlTarget target)
    {
        var detector = new EndlessKnobDetector();
        _knobWatch = message.Kind == MidiMessageKind.ControlChange && IsContinuousMidiAction(target.Action) && detector.Add(message.Value) is null
            ? (MidiControlKey.From(message), detector) : null;
    }

    /// <summary>The first few values after learning only show whether the knob is endless. They must not move the target.</summary>
    private bool IsStillLearningKnob(MidiMessage message, ref MidiBinding binding)
    {
        if (_knobWatch is not { } watch || watch.Key != MidiControlKey.From(message)) return false;
        if (watch.Detector.Add(message.Value) is not { } encoding) return true;
        _knobWatch = null;
        if (encoding != MidiEncoding.Absolute) SetMidiEncoding(binding, encoding, out binding);
        return false;
    }

    private bool TurnEndlessKnob(MidiMessage message, MidiBinding binding)
    {
        if (ReadMidiValue(binding.Target) is not { } current)
        {
            LastMidiFeedback = new(message, binding.Target, MidiInputState.Unavailable);
            return true;
        }
        var steps = MidiSteps.Read(binding.Encoding, message.Value) * (binding.Inverted ? -1 : 1);
        if (steps != 0) Execute(binding.Target, Math.Clamp(current + steps * MidiSteps.Size, binding.Minimum, binding.Maximum));
        LastMidiFeedback = new(message, binding.Target, MidiInputState.Applied);
        return true;
    }

    private bool SetMidiEncoding(MidiBinding expected, MidiEncoding encoding, out MidiBinding result)
    {
        result = expected with { Encoding = encoding };
        var index = Project.MidiBindings.IndexOf(expected);
        if (index < 0) { result = expected; return false; }
        Project.MidiBindings[index] = result;
        Changed?.Invoke(ChangeKind.Mapping);
        return true;
    }

    private bool TracksMovingMidiTarget(ControlTarget target) =>
        target.Action == ControlAction.LookMorph ? _automaticLookMorph is not null : IsDriven(target);

    public bool RemoveMidiBinding(MidiBinding expected)
    {
        if (PerformanceLocked) return false;
        var index = Project.MidiBindings.IndexOf(expected); if (index < 0) return false;
        var before = Project.MidiBindings.ToArray(); Project.MidiBindings.RemoveAt(index);
        RecordMidiEdit("Remove MIDI mapping",before); return true;
    }
    /// <summary>Removes everything that moves a target, as one edit.</summary>
    public int RemoveMidiBindings(ControlTarget target)
    {
        if (PerformanceLocked) return 0;
        target = ResolveMidiTarget(target);
        var before = Project.MidiBindings.ToArray();
        var removed = Project.MidiBindings.RemoveAll(binding => ResolveMidiTarget(binding.Target) == target);
        if (removed > 0) RecordMidiEdit("Remove MIDI mapping", before);
        return removed;
    }
    public bool EditMidiBinding(MidiBinding expected,double minimum,double maximum,bool inverted,MidiEncoding? encoding=null)
    {
        if (PerformanceLocked) return false;
        var index = Project.MidiBindings.IndexOf(expected);
        if (index < 0 || !double.IsFinite(minimum) || !double.IsFinite(maximum) || minimum < 0 || maximum > 1 || minimum > maximum) return false;
        if (encoding is { } kind && !Enum.IsDefined(kind)) return false;
        var replacement = expected with { Minimum = minimum, Maximum = maximum, Inverted = inverted, Encoding = encoding ?? expected.Encoding };
        if (replacement == expected) return true;
        var before = Project.MidiBindings.ToArray(); Project.MidiBindings[index] = replacement;
        RecordMidiEdit("Edit MIDI range",before); return true;
    }
    private void RecordMidiEdit(string name,MidiBinding[] before)
    {
        var after = Project.MidiBindings.ToArray();
        void Restore(MidiBinding[] bindings) { Project.MidiBindings = bindings.ToList(); Changed?.Invoke(ChangeKind.Mapping); }
        RecordEdit(name,() => Restore(before),() => Restore(after)); Changed?.Invoke(ChangeKind.Mapping);
    }
    public string DescribeMidiTarget(ControlTarget target)
    {
        if(target.Action==ControlAction.Crossfade)return "Show · A/B crossfader";
        if(target.Action==ControlAction.LookMorph)return "Perform · Look morph fader";
        if(target.Action==ControlAction.StartLookMorph)return "Perform · Start look morph (4 beats)";
        if(target.Action==ControlAction.MacroValue)return "Macro · "+(FindMacro(target.MacroId ?? Guid.Empty)?.Name ?? "Missing macro");
        var layer = Find(target.LayerId ?? Guid.Empty);
        if (target.Action == ControlAction.LaunchClip) return $"{layer?.Name ?? "Missing layer"} · slot {target.Slot+1:00} · {layer?.Clips.ElementAtOrDefault(target.Slot)?.Name ?? "Empty"}";
        if (target.Action == ControlAction.LaunchColumn) return $"Column {target.Slot+1:00} · launch";
        if (target.EffectId is { } id)
        {
            var effect = FindEffect(id); var owner = "Master";
            foreach (var candidate in Project.Layers)
            {
                if (candidate.Effects.Any(e => e.Id == id)) owner = candidate.Name;
                var clip = candidate.Clips.FirstOrDefault(c => c?.Effects.Any(e => e.Id == id) == true);
                if (clip is not null) owner = $"{candidate.Name} / {clip.Name}";
            }
            var descriptor = effect is null ? null : EffectCatalog.Get(effect.Kind);
            var parameter = target.ParameterKey is { } key && effect is not null
                ? EffectParameters.Get(effect, key)?.Label ?? key
                : descriptor?.Parameter ?? "Amount";
            return $"{owner} · {descriptor?.Name ?? "Missing effect"} · {target.Action switch { ControlAction.EffectMix => "Wet/dry", ControlAction.EffectEnabled => "On/off", _ => parameter }}";
        }
        return target.Action switch
        {
            ControlAction.LayerOpacity => $"{layer?.Name} · opacity", ControlAction.MasterOpacity => "Master · opacity",
            ControlAction.StopLayer => $"{layer?.Name} · stop", ControlAction.PauseLayer => $"{layer?.Name} · pause",
            ControlAction.Tempo => "Tempo · 30–300 BPM", ControlAction.TapTempo => "Tap tempo", ControlAction.SyncBeat => "Sync beat 1",
            ControlAction.NextBank => "Next clip bank", ControlAction.PreviousBank => "Previous clip bank",
            ControlAction.SelectedClipCuePoint => $"Selected clip · cue point {target.Slot + 1}",
            ControlAction.SelectedClipFourBeats => "Selected loop · 4 beats",
            ControlAction.SelectedClipEightBeats => "Selected loop · 8 beats",
            ControlAction.MuteLayer => $"{layer?.Name} · mute", ControlAction.SoloLayer => $"{layer?.Name} · solo",
            ControlAction.Autopilot => "Autopilot on/off", ControlAction.AutopilotNext => "Autopilot · next now",
            ControlAction.CancelQueued => "Cancel queued starts", ControlAction.CrossfadeAuto => "Show · A/B fade by itself", ControlAction.StopAll => "Stop all",
            ControlAction.CueGo => "Show · Go", ControlAction.CueNext => "Show · next cue", ControlAction.CuePrevious => "Show · previous cue",
            _ => target.Action.ToString()
        };
    }
}
