using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Fluxelier.Core;

public sealed record MacroBinding(ControlTarget Target,double From=0,double To=1);
public sealed class PerformanceMacro
{
    public Guid Id { get; init; }=Guid.NewGuid();
    public string Name { get; set; }="Macro";
    public double Value { get; set; }
    public bool Enabled { get; set; }=true;
    public ImmutableArray<MacroBinding> Bindings { get; set; }=[];
}
/// <summary>Curve and Steps use the drawn shape of the driver.</summary>
public enum ModulationWave { Sine, Triangle, Saw, Square, Random, Drift, Curve, Steps }
/// <summary>What moves a driver: the beat, the time, the place in the running clip or the level of a sound.</summary>
public enum ModulationClock { Beats, Seconds, Clip, Sound }
/// <summary>Level is the whole sound. The narrow bands lie between the three wide ones.</summary>
public enum SoundBand { Level, Bass, Mids, Highs, Sub, Kick, LowMids, Voice, HighMids, Presence, Air }
/// <param name="Period">Length of one cycle in beats or seconds. In a clip, the share of the clip that one cycle takes.</param>
/// <param name="Shape">The drawn shape, from the start to the end of a cycle.</param>
public sealed record ParameterDriver(ControlTarget Target,double From=0,double To=1,ModulationWave Wave=ModulationWave.Sine,
    ModulationClock Clock=ModulationClock.Beats,double Period=4,double Phase=0,bool Enabled=true,SoundBand Band=SoundBand.Bass,
    [property: JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] ImmutableArray<double>? Shape=null)
{
    public const int ShapePoints=16;
    public static ImmutableArray<double> Ramp { get; }=Enumerable.Range(0,ShapePoints).Select(point=>point/(ShapePoints-1d)).ToImmutableArray();
}
/// <summary>Levels of the sound input from 0 to 1, in the order of SoundBand.</summary>
public sealed record SoundLevels(ImmutableArray<double> Values)
{
    public static int Count { get; }=Enum.GetValues<SoundBand>().Length;
    public double At(SoundBand band)=>Values[(int)band];
}
public sealed record LookValue(ControlTarget Target,double Value);
public sealed record LookSnapshot(Guid Id,string Name,ImmutableArray<LookValue> Values);
public sealed record LookMorphSelection(Guid StartId, Guid EndId);
public sealed record GestureLoop(Guid MacroId,int Beats,ImmutableArray<double> Values);
public sealed class PerformanceState
{
    public const int MacroCount=8, MaxBindings=16, MaxDrivers=64, MaxLooks=32, MaxLookValues=128, MaxGestureSamples=512;
    public List<PerformanceMacro> Macros { get; set; }=Enumerable.Range(1,MacroCount).Select(i=>new PerformanceMacro { Name="Macro "+i }).ToList();
    public ImmutableArray<ParameterDriver> Drivers { get; set; }=[];
    public ImmutableHashSet<ControlTarget> ManualOverrides { get; set; }=[];
    public ImmutableArray<LookSnapshot> Looks { get; set; }=[];
    public LookMorphSelection? LookMorphPair { get; set; }
    public GestureLoop? Gesture { get; set; }
    public Guid XMacroId { get; set; }
    public Guid YMacroId { get; set; }
    public PerformanceState() { XMacroId=Macros[0].Id; YMacroId=Macros[1].Id; }
}

public static class PerformanceTargets
{
    public static ControlTarget Canonical(ControlTarget t)=>t.Action switch {
        ControlAction.MasterOpacity or ControlAction.Crossfade=>new(t.Action), ControlAction.LayerOpacity=>new(t.Action,t.LayerId),
        ControlAction.EffectParameter=>new(t.Action,EffectId:t.EffectId,ParameterKey:t.ParameterKey),
        ControlAction.EffectMix=>new(t.Action,EffectId:t.EffectId), ControlAction.MacroValue=>new(t.Action,MacroId:t.MacroId), _=>t };
    public static bool ValidShape(ControlTarget? t,bool macro=false) => t is not null && t==Canonical(t) && (t.Action switch {
        ControlAction.MasterOpacity or ControlAction.Crossfade=>true, ControlAction.LayerOpacity=>t.LayerId is { } layer && layer!=Guid.Empty,
        ControlAction.EffectParameter or ControlAction.EffectMix=>t.EffectId is { } effect && effect!=Guid.Empty && (t.ParameterKey is null || t.ParameterKey.Length is >0 and <=64),
        ControlAction.MacroValue=>macro && t.MacroId is { } id && id!=Guid.Empty, _=>false });
    public static EffectDefinition? Effect(MixerProject project,Guid? id)=>project.EnumerateEffects().FirstOrDefault(e=>e.Id==id);
    public static bool Available(MixerProject project,ControlTarget target,bool macro=false)
    {
        var t=Canonical(target); if(!ValidShape(t,macro))return false;
        return t.Action switch {
            ControlAction.MasterOpacity or ControlAction.Crossfade=>true, ControlAction.LayerOpacity=>project.Layers.Any(l=>l.Id==t.LayerId),
            ControlAction.MacroValue=>project.Performance.Macros.Any(m=>m.Id==t.MacroId),
            _=>Effect(project,t.EffectId) is { } e && (t.ParameterKey is null || EffectParameters.Get(e,t.ParameterKey)?.Type==EffectParameterType.Number) };
    }
    public static double? Read(MixerProject project,ControlTarget target)
    {
        var t=Canonical(target); if(!Available(project,t,true))return null;
        return t.Action switch {
            ControlAction.MasterOpacity=>project.MasterOpacity, ControlAction.LayerOpacity=>project.Layers.First(l=>l.Id==t.LayerId).Opacity,
            ControlAction.Crossfade=>project.Show.Crossfade,
            ControlAction.MacroValue=>project.Performance.Macros.First(m=>m.Id==t.MacroId).Value,
            ControlAction.EffectMix=>Effect(project,t.EffectId)!.Mix, _=>EffectParameters.Read(Effect(project,t.EffectId)!,t.ParameterKey) };
    }
    public static object? Identity(MixerProject project,ControlTarget t)=>t.Action switch {
        ControlAction.MasterOpacity or ControlAction.Crossfade=>project, ControlAction.LayerOpacity=>project.Layers.FirstOrDefault(l=>l.Id==t.LayerId),
        ControlAction.MacroValue=>project.Performance.Macros.FirstOrDefault(m=>m.Id==t.MacroId), _=>Effect(project,t.EffectId) };
    public static bool Unit(double n)=>double.IsFinite(n) && n is >=0 and <=1;
    public static bool ValidDriver(ParameterDriver d)=>ValidShape(d.Target) && Unit(d.From) && Unit(d.To) && Enum.IsDefined(d.Wave) && Enum.IsDefined(d.Clock)
        && double.IsFinite(d.Period) && d.Period is >=.0625 and <=128 && Unit(d.Phase) && Enum.IsDefined(d.Band)
        && (d.Shape is { } shape ? !shape.IsDefault && shape.Length==ParameterDriver.ShapePoints && shape.All(Unit) : d.Wave is not (ModulationWave.Curve or ModulationWave.Steps));
    public static double Wave(ParameterDriver d,double beat,double seconds)=>
        d.From+(d.To-d.From)*Level(d,(d.Clock==ModulationClock.Beats ? beat : seconds)/d.Period);
    /// <summary>The end of a clip belongs to its last cycle. Otherwise a rising shape would fall back for one picture.</summary>
    internal static double ClipLevel(ParameterDriver d,double place)=>Level(d,Math.Clamp(place,0,1-1e-9)/d.Period);
    /// <param name="turns">Cycles since the start.</param>
    private static double Level(ParameterDriver d,double turns)
    {
        turns+=d.Phase; var phase=turns-Math.Floor(turns);
        var step=(long)Math.Floor(turns);
        return d.Wave switch {
            ModulationWave.Curve when d.Shape is { } shape=>Drawn(shape,phase*(shape.Length-1)),
            ModulationWave.Steps when d.Shape is { } steps=>steps[Math.Min(steps.Length-1,(int)(phase*steps.Length))], ModulationWave.Sine=>(1-Math.Cos(phase*2*Math.PI))/2, ModulationWave.Triangle=>1-Math.Abs(2*phase-1), ModulationWave.Saw=>phase,
            ModulationWave.Random=>RandomStep(d.Target,step),
            ModulationWave.Drift=>double.Lerp(RandomStep(d.Target,step),RandomStep(d.Target,step+1),phase*phase*(3-2*phase)), _=>phase<.5 ? 1d : 0d };
    }
    private static double Drawn(ImmutableArray<double> shape,double place)
    {
        var left=Math.Min(shape.Length-2,(int)place);
        return double.Lerp(shape[left],shape[left+1],Math.Clamp(place-left,0,1));
    }
    /// <summary>The same step always has the same value, so the preview and every output agree. Each target has its own sequence.</summary>
    private static double RandomStep(ControlTarget target,long step)
    {
        Span<byte> id=stackalloc byte[16];
        (target.EffectId ?? target.LayerId ?? target.MacroId ?? Guid.Empty).TryWriteBytes(id);
        var hash=14695981039346656037UL ^ (ulong)target.Action;
        foreach(var part in id)hash=(hash ^ part)*1099511628211UL;
        foreach(var letter in target.ParameterKey ?? "")hash=(hash ^ letter)*1099511628211UL;
        hash+=(ulong)step*0x9E3779B97F4A7C15UL;
        hash=(hash ^ hash>>30)*0xBF58476D1CE4E5B9UL;
        hash=(hash ^ hash>>27)*0x94D049BB133111EBUL;
        return (hash ^ hash>>31)/(double)ulong.MaxValue;
    }
    public static void Validate(MixerProject project)
    {
        var p=project.Performance; if(p is null || p.Macros is null || p.Macros.Count!=8 || p.Macros.Any(m=>m is null || m.Id==Guid.Empty) || p.Macros.Select(m=>m.Id).Distinct().Count()!=8)
            throw new InvalidDataException("Expected eight independently identified macros.");
        if(!p.Macros.Any(m=>m.Id==p.XMacroId) || !p.Macros.Any(m=>m.Id==p.YMacroId) || p.XMacroId==p.YMacroId)throw new InvalidDataException("Invalid XY macro pair.");
        var owners=new HashSet<ControlTarget>();
        void Target(ControlTarget t,bool macro=false) {
            if(!ValidShape(t,macro))throw new InvalidDataException("Invalid performance target.");
            // Missing IDs remain visible for repair; present effects must have valid numeric keys.
            if(t.EffectId is not null && Effect(project,t.EffectId) is not null && !Available(project,t,macro))throw new InvalidDataException("Performance target is not a numeric parameter.");
        }
        foreach(var m in p.Macros) {
            if(string.IsNullOrWhiteSpace(m.Name) || m.Name.Length>64 || !Unit(m.Value) || m.Bindings.IsDefault || m.Bindings.Length>PerformanceState.MaxBindings)throw new InvalidDataException("Invalid macro.");
            foreach(var b in m.Bindings) { if(b is null)throw new InvalidDataException("Invalid macro binding."); Target(b.Target);
                if(!Unit(b.From) || !Unit(b.To) || !owners.Add(b.Target))throw new InvalidDataException("Duplicate driver or invalid macro range."); }
        }
        if(p.Drivers.IsDefault || p.Drivers.Length>PerformanceState.MaxDrivers)throw new InvalidDataException("Too many modulators.");
        foreach(var d in p.Drivers) { if(d is null || !ValidDriver(d))throw new InvalidDataException("Invalid modulator."); Target(d.Target); if(!owners.Add(d.Target))throw new InvalidDataException("A parameter may only have one driver."); }
        if(p.ManualOverrides is null || p.ManualOverrides.Count>owners.Count || p.ManualOverrides.Any(t=>!owners.Contains(t)))throw new InvalidDataException("Invalid manual overrides.");
        if(p.Looks.IsDefault || p.Looks.Length>PerformanceState.MaxLooks || p.Looks.Any(l=>l is null || l.Id==Guid.Empty) || p.Looks.Select(l=>l.Id).Distinct().Count()!=p.Looks.Length)throw new InvalidDataException("Invalid looks.");
        foreach(var l in p.Looks) {
            if(string.IsNullOrWhiteSpace(l.Name) || l.Name.Length>64 || l.Values.IsDefaultOrEmpty || l.Values.Length>PerformanceState.MaxLookValues || l.Values.Select(v=>v?.Target).Distinct().Count()!=l.Values.Length)throw new InvalidDataException("Invalid look values.");
            foreach(var v in l.Values) { if(v is null || !Unit(v.Value))throw new InvalidDataException("Invalid look value."); Target(v.Target,true); }
        }
        if (p.LookMorphPair is { } pair)
        {
            var start = p.Looks.FirstOrDefault(look => look.Id == pair.StartId);
            var end = p.Looks.FirstOrDefault(look => look.Id == pair.EndId);
            if (start is null || end is null || pair.StartId == pair.EndId ||
                !start.Values.Select(value => value.Target).Intersect(end.Values.Select(value => value.Target)).Any())
                throw new InvalidDataException("Invalid look morph pair.");
        }
        if(p.Gesture is { } g && (!p.Macros.Any(m=>m.Id==g.MacroId) || g.Beats is not (4 or 8 or 16) || g.Values.IsDefault || g.Values.Length is <2 or >PerformanceState.MaxGestureSamples || g.Values.Any(v=>!Unit(v))))throw new InvalidDataException("Invalid gesture loop.");
    }
}

public sealed class PerformanceFrame(double beat,IReadOnlyDictionary<ControlTarget,double> values)
{
    // Every effect of every chain asks for its overrides once per frame. The array avoids a boxed enumerator per effect.
    private readonly KeyValuePair<ControlTarget,double>[] _effectValues =
        values.Count==0 ? [] : values.Where(static pair=>pair.Key.EffectId is not null).ToArray();
    public double Beat { get; }=beat;
    public bool HasOverrides => values.Count != 0;
    public double Read(ControlTarget target,double fallback)=>values.Count==0 ? fallback :
        values.GetValueOrDefault(PerformanceTargets.Canonical(target),fallback);
    public double ReadOpacity(LayerState layer)=>values.Count==0 ? layer.Opacity :
        values.GetValueOrDefault(new(ControlAction.LayerOpacity,layer.Id),layer.Opacity);
    public double ReadMasterOpacity(MixerProject project)=>values.Count==0 ? project.MasterOpacity :
        values.GetValueOrDefault(new(ControlAction.MasterOpacity),project.MasterOpacity);
    public EffectDefinition Resolve(EffectDefinition effect)
    {
        EffectDefinition? copy=null;
        foreach(var pair in _effectValues) {
            if(pair.Key.EffectId!=effect.Id)continue;
            copy ??=effect with { };
            if(pair.Key.Action==ControlAction.EffectMix)copy.Mix=pair.Value;
            else EffectParameters.Set(copy,pair.Key.ParameterKey,pair.Value);
        }
        return copy ?? effect;
    }
}
