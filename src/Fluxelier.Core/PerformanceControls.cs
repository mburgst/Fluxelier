using System.Collections.Immutable;

namespace Fluxelier.Core;

public sealed partial class MixerEngine
{
    private ImmutableHashSet<ControlTarget> _availablePerformanceTargets=[];
    // The layer whose running clip moves a driver with the clip clock.
    private ImmutableDictionary<ControlTarget,LayerState> _clipDrivers=ImmutableDictionary<ControlTarget,LayerState>.Empty;
    /// <summary>The host reads how far the running clip of a layer is, from 0 to 1. Null without a known length.</summary>
    public Func<LayerState,double?>? ReadClipPlace { get; set; }
    private volatile SoundLevels? _sound;
    /// <summary>Levels of the sound input, or null while nothing is heard. Drivers then leave the manual value in place.</summary>
    public void SetSoundLevels(SoundLevels? levels)=>_sound=levels;
    public bool HearsSound=>_sound is not null;
    private void RefreshPerformanceBindings(ChangeKind kind)
    {
        if(kind is not (ChangeKind.Structure or ChangeKind.Effects or ChangeKind.Performance))return;
        // Build on the control owner; render callbacks only read this immutable lookup.
        _availablePerformanceTargets=Project.Performance.Macros.SelectMany(m=>m.Bindings.Select(b=>b.Target)).Concat(Project.Performance.Drivers.Select(d=>d.Target))
            .Where(t=>PerformanceTargets.Available(Project,t)).ToImmutableHashSet();
        _clipDrivers=Project.Performance.Drivers.Where(d=>d.Clock==ModulationClock.Clip).Select(d=>(d.Target,Layer:LayerOf(d.Target)))
            .Where(entry=>entry.Layer is not null).ToImmutableDictionary(entry=>entry.Target,entry=>entry.Layer!);
        ValidateLookMorph();
    }
    /// <summary>The layer that a parameter belongs to. Master and the A/B groups have none.</summary>
    public LayerState? LayerOf(ControlTarget target)=>target.Action==ControlAction.LayerOpacity ? Find(target.LayerId ?? Guid.Empty) :
        target.EffectId is { } id ? Project.Layers.FirstOrDefault(layer=>layer.Effects.Any(e=>e.Id==id) || layer.Clips.Any(clip=>clip?.Effects.Any(e=>e.Id==id)==true)) : null;
    public bool IsBoundTargetAvailable(ControlTarget target)=>_availablePerformanceTargets.Contains(PerformanceTargets.Canonical(target));
    public PerformanceMacro? FindMacro(Guid id)=>Project.Performance.Macros.FirstOrDefault(m=>m.Id==id);
    public bool IsManual(ControlTarget target)=>Project.Performance.ManualOverrides.Contains(PerformanceTargets.Canonical(target));
    public ControlTarget ResolveMidiTarget(ControlTarget target)=>target.Action==ControlAction.EffectAmount &&
        Find(target.LayerId ?? Guid.Empty)?.Effects.FirstOrDefault(e=>e.Kind==EffectKind.Desaturate) is { } effect
        ? new(ControlAction.EffectParameter,EffectId:effect.Id) : PerformanceTargets.Canonical(target);
    public bool IsDriven(ControlTarget target)
    {
        target=ResolveMidiTarget(target); if(IsManual(target))return false;
        return target.Action==ControlAction.MacroValue ? target.MacroId is { } macro && _macroInputs.ContainsKey(macro) ||
            _gesturePlaying && Project.Performance.Gesture?.MacroId==target.MacroId :
            Project.Performance.Macros.Any(m=>m.Enabled && m.Bindings.Any(b=>b.Target==target)) || Project.Performance.Drivers.Any(d=>d.Enabled && d.Target==target);
    }
    private bool HasDriver(ControlTarget target)=>Project.Performance.Drivers.Any(d=>d.Target==target) || Project.Performance.Macros.Any(m=>m.Bindings.Any(b=>b.Target==target));
    internal void SetManualFlag(ControlTarget target,bool manual)
    {
        InterruptLookMorph(target);
        SetDriverOverride(target, manual);
    }
    private void SetDriverOverride(ControlTarget target,bool manual)
    {
        target=PerformanceTargets.Canonical(target); var p=Project.Performance;
        p.ManualOverrides=manual && HasDriver(target) ? p.ManualOverrides.Add(target) : p.ManualOverrides.Remove(target);
    }
    private void TakeManual(ControlTarget target)
    {
        SetManualFlag(target,true);
        StopPlayingMacro(target);
    }
    private void StopPlayingMacro(ControlTarget target)
    {
        if(target.Action==ControlAction.MacroValue && Project.Performance.Gesture?.MacroId==target.MacroId) _gesturePlaying=false;
    }
    public bool ResumeDriver(ControlTarget target)
    {
        target=PerformanceTargets.Canonical(target); if(!IsManual(target))return false;
        void Apply(bool manual) { SetManualFlag(target,manual); ResetMidiInput(); Changed?.Invoke(ChangeKind.Performance); }
        Apply(false); RecordEdit("Resume driver",()=>Apply(true),()=>Apply(false)); return true;
    }
    public string DriverStatus(ControlTarget target)
    {
        target=PerformanceTargets.Canonical(target);
        if(!PerformanceTargets.Available(Project,target,true))return "Missing target";
        if(target.Action==ControlAction.MacroValue)return _gesturePlaying && Project.Performance.Gesture?.MacroId==target.MacroId ? "Gesture loop" :
            target.MacroId is { } input && _macroInputs.ContainsKey(input) ? "Audio input" : "Manual";
        var macro=Project.Performance.Macros.FirstOrDefault(m=>m.Bindings.Any(b=>b.Target==target));
        var lfo=Project.Performance.Drivers.FirstOrDefault(d=>d.Target==target);
        var owner=macro?.Name ?? (lfo is null ? null : lfo.Clock switch {
            ModulationClock.Sound=>"Sound · "+lfo.Band, ModulationClock.Clip=>"Clip position · "+lfo.Wave, _=>"LFO · "+lfo.Wave });
        return owner is null ? "Manual" : IsManual(target) ? "Manual takeover · "+owner : macro?.Enabled==false || lfo?.Enabled==false ? "Driver off · "+owner : owner;
    }
    public bool ConfigureMacro(Guid id,string name,bool enabled)
    {
        if (PerformanceLocked) return false;
        if(FindMacro(id) is not { } macro || string.IsNullOrWhiteSpace(name) || name.Trim().Length>64)return false;
        var before=(macro.Name,macro.Enabled); var after=(name.Trim(),enabled); if(before==after)return true;
        void Apply((string Name,bool Enabled) value) { macro.Name=value.Name; macro.Enabled=value.Enabled; Changed?.Invoke(ChangeKind.Performance); }
        Apply(after); RecordEdit("Configure macro",()=>Apply(before),()=>Apply(after)); return true;
    }
    internal sealed record DriverChoice(Guid? MacroId,MacroBinding? Binding,ParameterDriver? Lfo,bool Manual);
    public DriverDraft? BeginDriverEdit(ControlTarget target)
    {
        target=PerformanceTargets.Canonical(target);
        return !PerformanceLocked && PerformanceTargets.Available(Project,target) ? new(this,target,DriverFor(target)) : null;
    }
    public sealed class DriverDraft
    {
        private readonly MixerEngine _engine; private readonly MixerProject _project; private readonly object? _identity; private readonly DriverChoice _original;
        private readonly long _lockRevision;
        public ControlTarget Target { get; }
        public Guid? MacroId=>_original.MacroId;
        public MacroBinding? Binding=>_original.Binding;
        public ParameterDriver? Lfo=>_original.Lfo;
        internal DriverDraft(MixerEngine engine,ControlTarget target,DriverChoice original)
        {
            _engine=engine; _project=engine.Project; Target=target; _identity=PerformanceTargets.Identity(_project,target);
            _original=original; _lockRevision=engine.PerformanceLockRevision;
        }
        public bool IsCurrent=>_lockRevision==_engine.PerformanceLockRevision && ReferenceEquals(_engine.Project,_project) &&
            ReferenceEquals(PerformanceTargets.Identity(_project,Target),_identity) && _engine.DriverFor(Target)==_original;
        public bool Apply(Guid? macroId,ParameterDriver? lfo,double from,double to)=>IsCurrent && _engine.AssignDriver(Target,macroId,lfo,from,to);
    }
    /// <summary>What moves a parameter now: a macro with its range, a driver of its own or nothing.</summary>
    public (Guid? MacroId,MacroBinding? Binding,ParameterDriver? Driver) ReadDriver(ControlTarget target)
    { var choice=DriverFor(PerformanceTargets.Canonical(target)); return(choice.MacroId,choice.Binding,choice.Lfo); }
    private DriverChoice DriverFor(ControlTarget t)
    {
        var macro=Project.Performance.Macros.FirstOrDefault(m=>m.Bindings.Any(b=>b.Target==t));
        return new(macro?.Id,macro?.Bindings.First(b=>b.Target==t),Project.Performance.Drivers.FirstOrDefault(d=>d.Target==t),IsManual(t));
    }
    private void ApplyDriver(ControlTarget t,DriverChoice choice)
    {
        var p=Project.Performance;
        foreach(var m in p.Macros) { m.Bindings=m.Bindings.Where(b=>b.Target!=t).ToImmutableArray(); if(m.Id==choice.MacroId && choice.Binding is { } b)m.Bindings=m.Bindings.Add(b); }
        p.Drivers=p.Drivers.Where(d=>d.Target!=t).ToImmutableArray(); if(choice.Lfo is { } lfo)p.Drivers=p.Drivers.Add(lfo);
        SetManualFlag(t,choice.Manual); ResetMidiInput(); Changed?.Invoke(ChangeKind.Performance);
    }
    /// <param name="mergeKey">Edits with the same key that follow each other quickly become one undo step.</param>
    public bool AssignDriver(ControlTarget target,Guid? macroId=null,ParameterDriver? lfo=null,double from=0,double to=1,string? mergeKey=null)
    {
        if (PerformanceLocked) return false;
        target=PerformanceTargets.Canonical(target);
        if(!PerformanceTargets.Available(Project,target) || !PerformanceTargets.Unit(from) || !PerformanceTargets.Unit(to) || macroId is not null && lfo is not null)return false;
        var p=Project.Performance;
        if(macroId is { } id && (FindMacro(id) is not { } macro || macro.Bindings.Count(b=>b.Target!=target)>=PerformanceState.MaxBindings))return false;
        if(lfo is not null && (!PerformanceTargets.ValidDriver(lfo) || lfo.Target!=target || p.Drivers.Count(d=>d.Target!=target)>=PerformanceState.MaxDrivers))return false;
        var before=DriverFor(target); var after=new DriverChoice(macroId,macroId is not null ? new(target,from,to) : null,lfo,false);
        if(before==after)return true;
        ApplyDriver(target,after); RecordEdit("Assign parameter driver",()=>ApplyDriver(target,before),()=>ApplyDriver(target,after),mergeKey); return true;
    }
    public bool RemoveDriver(ControlTarget target)
    {
        if (PerformanceLocked) return false;
        target=PerformanceTargets.Canonical(target); if(!HasDriver(target))return false; var before=DriverFor(target); var after=new DriverChoice(null,null,null,false);
        ApplyDriver(target,after); RecordEdit("Remove parameter driver",()=>ApplyDriver(target,before),()=>ApplyDriver(target,after)); return true;
    }
    public bool SetXyMacros(Guid x,Guid y)
    {
        if (PerformanceLocked) return false;
        if(x==y || FindMacro(x) is null || FindMacro(y) is null)return false;
        var p=Project.Performance; var before=(p.XMacroId,p.YMacroId); var after=(x,y); if(before==after)return true;
        void Apply((Guid X,Guid Y) pair) { p.XMacroId=pair.X; p.YMacroId=pair.Y; Changed?.Invoke(ChangeKind.Performance); }
        Apply(after); RecordEdit("XY macro pair",()=>Apply(before),()=>Apply(after)); return true;
    }
    public IEnumerable<(ControlTarget Target,string Label)> PerformanceTargetsForUi(bool includeMacros=false)
    {
        if(includeMacros)foreach(var m in Project.Performance.Macros)yield return(new(ControlAction.MacroValue,MacroId:m.Id),"Macro · "+m.Name);
        yield return(new(ControlAction.MasterOpacity),"Master · opacity");
        yield return(new(ControlAction.Crossfade),"Show · A/B crossfader");
        IEnumerable<(ControlTarget,string)> Effects(IEnumerable<EffectDefinition> effects,string owner) {
            foreach(var e in effects) {
                var prefix=owner+" / "+EffectCatalog.Get(e.Kind).Name+" ["+e.Id.ToString("N")[..4]+"] · ";
                yield return(new(ControlAction.EffectParameter,EffectId:e.Id),prefix+EffectCatalog.Get(e.Kind).Parameter);
                yield return(new(ControlAction.EffectMix,EffectId:e.Id),prefix+"Wet/dry");
                foreach(var d in EffectParameters.For(e).Where(d=>d.Type==EffectParameterType.Number))yield return(new(ControlAction.EffectParameter,EffectId:e.Id,ParameterKey:d.Key),prefix+d.Label);
            }
        }
        foreach(var item in Effects(Project.MasterEffects,"Master"))yield return item;
        foreach (var item in Effects(Project.Show.A.Effects, $"A group ({Project.Show.A.Name})")) yield return item;
        foreach (var item in Effects(Project.Show.B.Effects, $"B group ({Project.Show.B.Name})")) yield return item;
        foreach (var group in Project.LayerGroups)
            foreach (var item in Effects(group.Effects, $"Layer group ({group.Name})")) yield return item;
        foreach(var l in Project.Layers) {
            yield return(new(ControlAction.LayerOpacity,l.Id),l.Name+" · opacity");
            foreach(var item in Effects(l.Effects,l.Name))yield return item;
            for(var i=0;i<l.Clips.Count;i++)if(l.Clips[i] is { } c)foreach(var item in Effects(c.Effects,$"{l.Name} / {i+1:00} {c.Name}"))yield return item;
        }
    }
    private volatile IReadOnlyDictionary<Guid,double> _macroInputs=ImmutableDictionary<Guid,double>.Empty;
    /// <summary>
    /// Values from outside the set, for example the levels of a sound input. They replace the values of their macros while they
    /// are present, without changing the set, its history or the stored macro values. A playing gesture has priority.
    /// </summary>
    public void SetMacroInputs(IReadOnlyDictionary<Guid,double>? values)=>_macroInputs=values ?? ImmutableDictionary<Guid,double>.Empty;
    public PerformanceFrame SamplePerformance()
    {
        var (beat,seconds)=Transport.ReadTime();
        if (!_gesturePlaying && _macroInputs.Count==0 && _availablePerformanceTargets.IsEmpty)
            return new(beat, ImmutableDictionary<ControlTarget, double>.Empty);
        var p=Project.Performance; var values=new Dictionary<ControlTarget,double>();
        foreach(var macro in p.Macros) {
            var value=macro.Value;
            if(_macroInputs.TryGetValue(macro.Id,out var input) && !(_gesturePlaying && p.Gesture?.MacroId==macro.Id))
                values[new(ControlAction.MacroValue,MacroId:macro.Id)]=value=Math.Clamp(input,0,1);
            if(_gesturePlaying && p.Gesture is { } g && g.MacroId==macro.Id && beat>=_gestureStart) {
                var phase=(beat-_gestureStart)/g.Beats; phase-=Math.Floor(phase); var index=phase*g.Values.Length;
                var left=(int)Math.Floor(index); var right=(left+1)%g.Values.Length; value=g.Values[left]+(g.Values[right]-g.Values[left])*(index-left);
            }
            if(_gesturePlaying && p.Gesture?.MacroId==macro.Id)values[new(ControlAction.MacroValue,MacroId:macro.Id)]=value;
            if(!macro.Enabled)continue;
            foreach(var b in macro.Bindings)if(!p.ManualOverrides.Contains(b.Target) && _availablePerformanceTargets.Contains(b.Target))values[b.Target]=b.From+(b.To-b.From)*value;
        }
        var sound=_sound;
        foreach(var d in p.Drivers) {
            if(!d.Enabled || p.ManualOverrides.Contains(d.Target) || !_availablePerformanceTargets.Contains(d.Target))continue;
            // A silent input or a clip without a length leaves the manual value.
            if(d.Clock==ModulationClock.Sound) { if(sound is not null)values[d.Target]=d.From+(d.To-d.From)*Math.Clamp(sound.At(d.Band),0,1); }
            else if(d.Clock==ModulationClock.Clip) {
                if(_clipDrivers.TryGetValue(d.Target,out var layer) && ReadClipPlace?.Invoke(layer) is { } place)values[d.Target]=d.From+(d.To-d.From)*PerformanceTargets.ClipLevel(d,place);
            }
            else values[d.Target]=PerformanceTargets.Wave(d,beat,seconds);
        }
        return new(beat,values);
    }
    private void WritePerformanceValue(ControlTarget t,double value,object? identity=null)
    {
        switch(t.Action) {
            case ControlAction.MacroValue: ((PerformanceMacro?)identity ?? FindMacro(t.MacroId!.Value)!).Value=value; break;
            case ControlAction.MasterOpacity: Project.MasterOpacity=value; break;
            case ControlAction.Crossfade: _crossfade=null; Project.Show.Crossfade=value; break;
            case ControlAction.LayerOpacity: ((LayerState?)identity ?? Find(t.LayerId!.Value)!).Opacity=value; break;
            case ControlAction.EffectMix: ((EffectDefinition?)identity ?? FindEffect(t.EffectId!.Value)!).Mix=value; break;
            default: EffectParameters.Set((EffectDefinition?)identity ?? FindEffect(t.EffectId!.Value)!,t.ParameterKey,value); break;
        }
    }
    internal sealed record ValueState(ControlTarget Target,double Value,bool Manual,object Identity);
    public ControlGesture? BeginControlGesture(IEnumerable<ControlTarget> targets)
    {
        var selected=targets.Select(PerformanceTargets.Canonical).Distinct().Take(PerformanceState.MaxLookValues+1).ToArray();
        if(selected.Length is 0 or >PerformanceState.MaxLookValues || selected.Any(t=>!PerformanceTargets.Available(Project,t,true)))return null;
        return new(this,selected.Select(t=>new ValueState(t,PerformanceTargets.Read(Project,t)!.Value,IsManual(t),PerformanceTargets.Identity(Project,t)!)).ToArray());
    }
    public sealed class ControlGesture
    {
        private readonly MixerEngine _engine; private readonly MixerProject _project; private readonly ValueState[] _before; private bool _finished;
        private readonly long _lockRevision;
        internal ControlGesture(MixerEngine engine,ValueState[] before)
        {
            _engine=engine; _project=engine.Project; _before=before; _lockRevision=engine.PerformanceLockRevision;
        }
        private bool Current=>!_finished && ReferenceEquals(_engine.Project,_project) && _before.All(v=>ReferenceEquals(PerformanceTargets.Identity(_project,v.Target),v.Identity));
        public bool Update(params LookValue[] values)
        {
            if(!Current || values.Any(v=>!PerformanceTargets.Unit(v.Value) || !_before.Any(b=>b.Target==PerformanceTargets.Canonical(v.Target))))return false;
            foreach(var v in values) { var t=PerformanceTargets.Canonical(v.Target); _engine.TakeManual(t); _engine.WritePerformanceValue(t,v.Value); }
            _engine.Changed?.Invoke(ChangeKind.Parameter); return true;
        }
        public bool Commit(string label="Adjust performance control")
        {
            if(!Current) { _finished=true; return false; } _finished=true;
            // Live controls continue moving across a lock change without creating an Undo across that boundary.
            if (_engine.PerformanceLocked || _engine.PerformanceLockRevision!=_lockRevision) return true;
            var after=_before.Select(b=>b with { Value=PerformanceTargets.Read(_project,b.Target)!.Value,Manual=_engine.IsManual(b.Target) }).ToArray();
            if(_before.SequenceEqual(after))return true;
            // Recording stores only its resulting curve as one edit; live knob movement remains live.
            if(_before.All(b=>b.Target.Action==ControlAction.MacroValue && _engine._gestureRecording?.Macro.Id==b.Target.MacroId))return true;
            void Apply(ValueState[] values) {
                foreach(var v in values) { _engine.WritePerformanceValue(v.Target,v.Value); _engine.SetManualFlag(v.Target,v.Manual);
                    if(v.Target.Action==ControlAction.MacroValue && _project.Performance.Gesture?.MacroId==v.Target.MacroId)_engine._gesturePlaying=false; }
                _engine.Changed?.Invoke(ChangeKind.Parameter);
            }
            _engine.RecordEdit(label,()=>Apply(_before),()=>Apply(after)); return true;
        }
    }
    public bool EditPerformanceValue(ControlTarget target,double value)
    { var edit=BeginControlGesture([target]); return edit is not null && edit.Update(new LookValue(target,value)) && edit.Commit(); }
    public LookSnapshot? CaptureLook(string name,IEnumerable<ControlTarget> targets)
    {
        if (PerformanceLocked) return null;
        var p=Project.Performance; var selected=targets.Select(PerformanceTargets.Canonical).Distinct().Take(129).ToArray();
        if(string.IsNullOrWhiteSpace(name) || name.Trim().Length>64 || p.Looks.Length>=PerformanceState.MaxLooks || selected.Length is 0 or >128 || selected.Any(t=>!PerformanceTargets.Available(Project,t,true)))return null;
        var frame=SamplePerformance(); var look=new LookSnapshot(Guid.NewGuid(),name.Trim(),selected.Select(t=>new LookValue(t,frame.Read(t,PerformanceTargets.Read(Project,t)!.Value))).ToImmutableArray());
        var before=p.Looks; var after=before.Add(look); void Apply(ImmutableArray<LookSnapshot> values) { p.Looks=values; Changed?.Invoke(ChangeKind.Performance); }
        Apply(after); RecordEdit("Capture selective look",()=>Apply(before),()=>Apply(after)); return look;
    }
    public bool RecallLook(Guid id)
    {
        if(_gestureRecording is not null || Project.Performance.Looks.FirstOrDefault(l=>l.Id==id) is not { } look)return false;
        var edit=BeginControlGesture(look.Values.Select(v=>v.Target)); return edit is not null && edit.Update(look.Values.ToArray()) && edit.Commit("Recall "+look.Name);
    }
    public bool RemoveLook(Guid id)
    {
        if (PerformanceLocked) return false;
        var p=Project.Performance; var before=p.Looks; var after=before.Where(l=>l.Id!=id).ToImmutableArray(); if(before.Length==after.Length)return false;
        var pair = p.LookMorphPair;
        var removesPair = pair is not null && (pair.StartId == id || pair.EndId == id);
        void Apply(ImmutableArray<LookSnapshot> values, LookMorphSelection? selection)
        {
            p.Looks = values;
            if (removesPair) p.LookMorphPair = selection;
            Changed?.Invoke(ChangeKind.Performance);
        }
        Apply(after, null); RecordEdit("Remove look",()=>Apply(before, pair),()=>Apply(after, null)); return true;
    }
    private sealed class GestureRecording(MixerProject project,PerformanceMacro macro,GestureLoop? original,int beats,double start)
    { public MixerProject Project=project; public PerformanceMacro Macro=macro; public GestureLoop? Original=original; public int Beats=beats; public double Start=start; public List<double> Values=[]; }
    private GestureRecording? _gestureRecording;
    private bool _gesturePlaying;
    private double _gestureStart;
    public string GestureStatus=>_gestureRecording is { } r ? Transport.Position<r.Start ? "Armed · next bar" : $"Recording · {r.Values.Count}/{r.Beats*32}" : _gesturePlaying ? Transport.Position<_gestureStart ? "Playback armed · next bar" : "Loop playing" : "Stopped";
    public bool IsRecordingGesture=>_gestureRecording is not null;
    public bool StartGestureRecording(Guid macroId,int beats)
    {
        if (PerformanceLocked) return false;
        if(_gestureRecording is not null || FindMacro(macroId) is not { } macro || beats is not (4 or 8 or 16))return false;
        _automaticLookMorph = null;
        _gesturePlaying=false; _gestureRecording=new(Project,macro,Project.Performance.Gesture,beats,Transport.NextBoundary(LaunchQuantization.Bar)); return true;
    }
    public bool PlayGesture()
    {
        if(_gestureRecording is not null || Project.Performance.Gesture is not { } g || FindMacro(g.MacroId) is null)return false;
        InterruptLookMorph(new(ControlAction.MacroValue, MacroId: g.MacroId));
        _gestureStart=Transport.NextBoundary(LaunchQuantization.Bar); _gesturePlaying=true; ResetMidiInput(); return true;
    }
    public void StopGesture() { _gestureRecording=null; _gesturePlaying=false; ResetMidiInput(); }
    public void AdvancePerformance()
    {
        AdvanceLookMorph();
        if(_gestureRecording is not { } r)return;
        if(!ReferenceEquals(r.Project,Project) || !ReferenceEquals(FindMacro(r.Macro.Id),r.Macro) || !ReferenceEquals(Project.Performance.Gesture,r.Original)) { StopGesture(); return; }
        var beat=Transport.Position; if(beat<r.Start)return;
        var count=(int)Math.Clamp(Math.Floor((beat-r.Start)*32)+1,0,r.Beats*32);
        while(r.Values.Count<count)r.Values.Add(r.Macro.Value);
        if(beat<r.Start+r.Beats)return;
        var p=Project.Performance; var before=p.Gesture; var after=new GestureLoop(r.Macro.Id,r.Beats,r.Values.ToImmutableArray()); _gestureRecording=null;
        void Apply(GestureLoop? g) { StopGesture(); p.Gesture=g; Changed?.Invoke(ChangeKind.Performance); }
        Apply(after); RecordEdit("Record macro gesture",()=>Apply(before),()=>Apply(after));
    }
    public void ClearGesture()
    {
        if (PerformanceLocked) return;
        var p=Project.Performance; var before=p.Gesture; if(before is null)return;
        void Apply(GestureLoop? g) { StopGesture(); p.Gesture=g; Changed?.Invoke(ChangeKind.Performance); }
        Apply(null); RecordEdit("Remove macro gesture",()=>Apply(before),()=>Apply(null));
    }
}
