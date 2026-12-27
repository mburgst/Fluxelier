using System.Collections.Immutable;
using Fluxelier.Core;
using Fluxelier.Media;
using Xunit;

namespace Fluxelier.Tests;

public sealed class PerformanceControlsTests
{
    private sealed class Clock : TimeProvider { public double Seconds; public override long TimestampFrequency=>1_000_000; public override long GetTimestamp()=>(long)(Seconds*TimestampFrequency); }
    private static (MixerEngine Engine,Clock Time,ControlTarget Target,EffectDefinition Effect) Fixture()
    {
        var clock=new Clock(); var e=new MixerEngine(timeProvider:clock); e.SeedDemo(); var fx=e.AddEffect(new(EffectScope.Master),EffectKind.Brightness)!; e.ClearHistory();
        return(e,clock,new(ControlAction.EffectParameter,EffectId:fx.Id),fx);
    }
    [Fact] public void MacroHasFixedTargetsIndependentRangesAndSeparateBaseValues()
    {
        var (e,_,target,fx)=Fixture(); var p=e.Project.Performance; var macro=p.Macros[0]; var layer=e.Project.Layers[0]; var opacity=new ControlTarget(ControlAction.LayerOpacity,layer.Id);
        Assert.True(e.AssignDriver(target,macro.Id,from:.2,to:.8)); Assert.True(e.AssignDriver(opacity,macro.Id,from:1,to:0));
        e.Execute(new(ControlAction.MacroValue,MacroId:macro.Id),.25); var before=ProjectStorage.Serialize(e.Project); var frame=e.SamplePerformance();
        Assert.Equal(.35,frame.Resolve(fx).Amount,8); Assert.Equal(.75,frame.Read(opacity,1),8); Assert.Equal(.5,fx.Amount); Assert.Equal(1,layer.Opacity);
        for(var i=0;i<500;i++)e.SamplePerformance().Resolve(fx); Assert.Equal(before,ProjectStorage.Serialize(e.Project));
        var live=layer.ActiveClip; var revision=layer.PlaybackRevision; e.MoveClips(layer.Id,[live!.Id],layer.Id,4);
        Assert.Equal(.35,e.SamplePerformance().Resolve(fx).Amount,8); Assert.Same(live,layer.ActiveClip); Assert.Equal(revision,layer.PlaybackRevision);
        e.ConfigureMacro(macro.Id,"Energy",false); Assert.Equal(.5,e.SamplePerformance().Resolve(fx).Amount); e.Undo(); Assert.Equal(.35,e.SamplePerformance().Resolve(fx).Amount,8);
    }
    [Fact] public void DriverReplacementAndUndoDoNotRollBackOtherMacroValues()
    {
        var (e,_,target,fx)=Fixture(); var m=e.Project.Performance.Macros[0]; e.AssignDriver(target,m.Id); e.ClearHistory();
        var lfo=new ParameterDriver(target,.3,.6); Assert.True(e.AssignDriver(target,lfo:lfo)); Assert.Empty(m.Bindings);
        e.Execute(new(ControlAction.MacroValue,MacroId:m.Id),.8); e.Execute(new(ControlAction.MasterOpacity),.7); e.Undo();
        Assert.Single(m.Bindings); Assert.Empty(e.Project.Performance.Drivers); Assert.Equal(.8,m.Value); Assert.Equal(.7,e.Project.MasterOpacity);
        Assert.Equal(.8,e.SamplePerformance().Resolve(fx).Amount); e.Redo(); Assert.Empty(m.Bindings); Assert.Single(e.Project.Performance.Drivers);
    }
    [Theory] [InlineData(ModulationWave.Sine,.5)] [InlineData(ModulationWave.Triangle,.5)] [InlineData(ModulationWave.Saw,.25)] [InlineData(ModulationWave.Square,1)]
    public void LfoWavesArePurePeriodicAndSupportReversedRanges(ModulationWave wave,double quarter)
    {
        var t=new ControlTarget(ControlAction.MasterOpacity); var d=new ParameterDriver(t,Wave:wave,Period:4);
        Assert.Equal(quarter,PerformanceTargets.Wave(d,1,10),8); Assert.Equal(quarter,PerformanceTargets.Wave(d,4000000001,10),6);
        Assert.Equal(1-quarter,PerformanceTargets.Wave(d with { From=1,To=0 },1,10),8);
        Assert.Equal(quarter,PerformanceTargets.Wave(d with { Clock=ModulationClock.Seconds },50,1),8);
    }
    [Fact] public void TempoPreservesBeatPhaseAndSecondsLfoIsTempoIndependent()
    {
        var (e,time,t,fx)=Fixture(); e.AssignDriver(t,lfo:new(t,Period:4)); time.Seconds=.5;
        Assert.Equal(.5,e.SamplePerformance().Resolve(fx).Amount,8); e.SetTempo(60); Assert.Equal(.5,e.SamplePerformance().Resolve(fx).Amount,8);
        time.Seconds=1.5; Assert.Equal(1,e.SamplePerformance().Resolve(fx).Amount,8);
        e.AssignDriver(t,lfo:new(t,Clock:ModulationClock.Seconds,Period:4)); Assert.Equal((1-Math.Cos(1.5/4*2*Math.PI))/2,e.SamplePerformance().Resolve(fx).Amount,8);
    }
    [Fact] public void ManualTakeoverUndoAndResumePreserveAuthoredBaseAndOtherControls()
    {
        var (e,time,t,fx)=Fixture(); e.AssignDriver(t,lfo:new(t)); e.ClearHistory(); time.Seconds=1;
        Assert.Equal(1,e.SamplePerformance().Resolve(fx).Amount); e.EditEffect(t,.5); Assert.True(e.IsManual(t)); Assert.Equal(1,e.UndoCount);
        Assert.Equal(.5,e.SamplePerformance().Resolve(fx).Amount); e.Execute(new(ControlAction.MasterOpacity),.4); e.Undo();
        Assert.False(e.IsManual(t)); Assert.Equal(1,e.SamplePerformance().Resolve(fx).Amount); Assert.Equal(.4,e.Project.MasterOpacity);
        e.Redo(); e.ResumeDriver(t); Assert.False(e.IsManual(t)); e.Undo(); Assert.True(e.IsManual(t));
        var restored=ProjectStorage.CreateSnapshot(e.Project); ProjectStorage.Validate(restored,e.Limits); Assert.Contains(t,restored.Performance.ManualOverrides);
    }
    [Fact] public void MidiMacroPickupWaitsWithoutTakingOverAndRearamsAfterExternalEdits()
    {
        var (e,_,target,fx)=Fixture(); var macro=e.Project.Performance.Macros[0]; var control=new ControlTarget(ControlAction.MacroValue,MacroId:macro.Id);
        e.AssignDriver(target,macro.Id); e.Execute(control,.7); e.SetMidiPickup(true); var cc=new MidiMessage("LPD test",MidiMessageKind.ControlChange,0,10,0); Assert.True(e.Bind(cc,control)); e.ClearHistory();
        var bytes=ProjectStorage.Serialize(e.Project); e.ApplyMappedMidi(cc); Assert.Equal(MidiInputState.Waiting,e.LastMidiFeedback!.State); Assert.Equal(bytes,ProjectStorage.Serialize(e.Project));
        e.ApplyMappedMidi(cc with { Value=90 }); Assert.Equal(90/127d,macro.Value); Assert.Equal(macro.Value,e.SamplePerformance().Resolve(fx).Amount);
        e.EditPerformanceValue(control,.2); e.ApplyMappedMidi(cc with { Value=91 }); Assert.Equal(MidiInputState.Waiting,e.LastMidiFeedback!.State); Assert.Equal(.2,macro.Value);
        e.ResetMidiInput(); e.ApplyMappedMidi(cc with { Value=91 }); Assert.Equal(MidiInputState.Waiting,e.LastMidiFeedback!.State);
    }
    [Fact] public void MidiTargetPickupFollowsEffectiveValueButWaitingNeverDisablesLfo()
    {
        var (e,time,t,fx)=Fixture(); e.AssignDriver(t,lfo:new(t,From:.4,To:.6)); time.Seconds=.5; e.SetMidiPickup(true);
        var cc=new MidiMessage("fixture",MidiMessageKind.ControlChange,0,1,0); e.Bind(cc,t); var before=ProjectStorage.Serialize(e.Project);
        e.ApplyMappedMidi(cc); Assert.False(e.IsManual(t)); Assert.Equal(before,ProjectStorage.Serialize(e.Project));
        e.ApplyMappedMidi(cc with { Value=64 }); Assert.True(e.IsManual(t)); Assert.Equal(64/127d,fx.Amount);
    }
    [Fact] public void LegacyEffectAmountPickupUsesTheEffectiveDesaturateTarget()
    {
        var (e,_,_,_)=Fixture(); var layer=e.Project.Layers[0]; var legacy=new ControlTarget(ControlAction.EffectAmount,layer.Id); e.Execute(legacy,.2);
        var fx=layer.Effects.Single(); var target=new ControlTarget(ControlAction.EffectParameter,EffectId:fx.Id); e.AssignDriver(target,lfo:new(target,From:.7,To:.7));
        e.SetMidiPickup(true); var cc=new MidiMessage("Legacy fixture",MidiMessageKind.ControlChange,0,2,0); e.Bind(cc,legacy); e.ApplyMappedMidi(cc);
        Assert.Equal(MidiInputState.Waiting,e.LastMidiFeedback!.State); Assert.False(e.IsManual(target)); Assert.Equal(.2,fx.Amount);
        e.ApplyMappedMidi(cc with { Value=89 }); Assert.True(e.IsManual(target)); Assert.Equal(89/127d,fx.Amount);
    }
    [Fact] public void XYGestureHasSingleUndoPreservesLiveValuesAndRejectsChangedProject()
    {
        var (e,_,_,_)=Fixture(); var a=e.Project.Performance.Macros[0]; var b=e.Project.Performance.Macros[1]; var x=new ControlTarget(ControlAction.MacroValue,MacroId:a.Id); var y=new ControlTarget(ControlAction.MacroValue,MacroId:b.Id);
        var gesture=e.BeginControlGesture([x,y])!;
        for(var i=0;i<=20;i++)Assert.True(gesture.Update(new LookValue(x,i/20d),new LookValue(y,i/40d)));
        Assert.Equal(0,e.UndoCount); gesture.Commit("XY"); Assert.Equal(1,e.UndoCount);
        e.Execute(new(ControlAction.MasterOpacity),.3); e.Undo(); Assert.Equal(0,a.Value); Assert.Equal(0,b.Value); Assert.Equal(.3,e.Project.MasterOpacity); e.Redo(); Assert.Equal(1,a.Value); Assert.Equal(.5,b.Value);
        var stale=e.BeginControlGesture([x])!; e.Load(ProjectStorage.CreateSnapshot(e.Project)); Assert.False(stale.Update(new LookValue(x,.1))); Assert.False(stale.Commit()); Assert.Equal(1,e.Project.Performance.Macros[0].Value);
    }
    [Fact] public void LooksCaptureEffectiveValuesRecallAtomicallyAndNeverRestartPlayback()
    {
        var (e,time,t,fx)=Fixture(); var l=e.Project.Layers[0]; e.Execute(new(ControlAction.PauseLayer,l.Id)); var revision=l.PlaybackRevision; var live=l.ActiveClip;
        e.AssignDriver(t,lfo:new(t,From:.1,To:.9)); time.Seconds=1; var look=e.CaptureLook("Bright",[t])!; Assert.Equal(.9,look.Values[0].Value,8);
        e.EditEffect(t,.2); e.ClearHistory(); Assert.True(e.RecallLook(look.Id)); Assert.Equal(.9,fx.Amount,8); Assert.True(e.IsManual(t)); Assert.Equal(1,e.UndoCount);
        e.Execute(new(ControlAction.MasterOpacity),.2); e.Undo(); Assert.Equal(.2,fx.Amount); Assert.Equal(.2,e.Project.MasterOpacity); Assert.Same(live,l.ActiveClip); Assert.True(l.Paused); Assert.Equal(revision,l.PlaybackRevision);
        var other=e.AddEffect(new(EffectScope.Master),EffectKind.Invert)!; var mixed=e.CaptureLook("Both",[t,new(ControlAction.EffectMix,EffectId:other.Id)])!;
        e.RemoveEffect(new(EffectScope.Master),other.Id); fx.Amount=.1; Assert.False(e.RecallLook(mixed.Id)); Assert.Equal(.1,fx.Amount);
    }
    [Fact] public void MissingTargetsRemainVisibleAndNeverBindReplacementEffectByName()
    {
        var (e,_,t,fx)=Fixture(); var m=e.Project.Performance.Macros[0]; e.AssignDriver(t,m.Id); e.CaptureLook("Original",[t]); e.RemoveEffect(new(EffectScope.Master),fx.Id);
        var replacement=e.AddEffect(new(EffectScope.Master),EffectKind.Brightness)!; e.Execute(new(ControlAction.MacroValue,MacroId:m.Id),.9);
        Assert.Equal("Missing target",e.DriverStatus(t)); Assert.Equal(.5,e.SamplePerformance().Resolve(replacement).Amount); var copy=ProjectStorage.CreateSnapshot(e.Project); ProjectStorage.Validate(copy,e.Limits);
        Assert.Single(copy.Performance.Macros[0].Bindings); Assert.Single(copy.Performance.Looks); Assert.True(e.RemoveDriver(t)); e.Undo(); Assert.Single(m.Bindings);
    }
    [Fact] public void DriverDraftRejectsChangedDriverEffectAndProject()
    {
        var (e,_,t,fx)=Fixture(); var draft=e.BeginDriverEdit(t)!; e.AssignDriver(t,lfo:new(t)); Assert.False(draft.Apply(null,new(t,Period:8),0,1));
        draft=e.BeginDriverEdit(t)!; e.RemoveEffect(new(EffectScope.Master),fx.Id); Assert.False(draft.Apply(null,null,0,1)); e.Undo();
        draft=e.BeginDriverEdit(t)!; e.Load(ProjectStorage.CreateSnapshot(e.Project)); Assert.False(draft.Apply(null,null,0,1));
    }
    [Fact] public void GestureRecordsOneBoundedEditPlaysByBeatAndDoesNotPersistPlayback()
    {
        var (e,time,t,fx)=Fixture(); var macro=e.Project.Performance.Macros[0]; var mt=new ControlTarget(ControlAction.MacroValue,MacroId:macro.Id); e.AssignDriver(t,macro.Id); e.ClearHistory();
        Assert.True(e.StartGestureRecording(macro.Id,4)); Assert.Contains("Armed",e.GestureStatus);
        time.Seconds=2; e.AdvancePerformance(); e.EditPerformanceValue(mt,.8); time.Seconds=3; e.AdvancePerformance(); time.Seconds=4; e.AdvancePerformance();
        Assert.Equal(1,e.UndoCount); var g=e.Project.Performance.Gesture!; Assert.Equal(128,g.Values.Length); Assert.Equal(0,g.Values[0]); Assert.Equal(.8,g.Values[^1]);
        Assert.True(e.PlayGesture()); time.Seconds=6; Assert.Equal(0,e.SamplePerformance().Resolve(fx).Amount); time.Seconds=7; Assert.Equal(.8,e.SamplePerformance().Resolve(fx).Amount);
        var before=ProjectStorage.Serialize(e.Project); for(var i=0;i<50;i++)e.SamplePerformance(); Assert.Equal(before,ProjectStorage.Serialize(e.Project));
        e.Execute(mt,.3); Assert.Equal("Stopped",e.GestureStatus); Assert.Equal(.3,e.SamplePerformance().Resolve(fx).Amount);
        e.PlayGesture(); e.Load(ProjectStorage.CreateSnapshot(e.Project)); Assert.Equal("Stopped",e.GestureStatus); Assert.NotNull(e.Project.Performance.Gesture);
    }
    [Fact] public void GestureCancelUndoStopAndLargeTimeJumpsNeverAutoplayOrExceedBudget()
    {
        var (e,time,_,_)=Fixture(); var m=e.Project.Performance.Macros[0]; e.StartGestureRecording(m.Id,16); time.Seconds=1000000000; e.AdvancePerformance();
        Assert.Equal(512,e.Project.Performance.Gesture!.Values.Length); e.PlayGesture(); e.Undo(); Assert.Null(e.Project.Performance.Gesture); Assert.Equal("Stopped",e.GestureStatus);
        e.Redo(); Assert.NotNull(e.Project.Performance.Gesture); Assert.Equal("Stopped",e.GestureStatus); var original=e.Project.Performance.Gesture;
        e.StartGestureRecording(m.Id,4); e.StopGesture(); Assert.Same(original,e.Project.Performance.Gesture);
        e.PlayGesture(); e.StopAll(); Assert.Equal("Stopped",e.GestureStatus); Assert.Same(original,e.Project.Performance.Gesture);
    }
    [Fact] public void StorageMigrates10AndRejectsCyclesChoicesDuplicateOwnersAndInvalidRanges()
    {
        var (e,_,t,fx)=Fixture(); var p=e.Project.Performance; var m=p.Macros[0]; e.AssignDriver(t,m.Id); e.CaptureLook("Look",[t]);
        var copy=ProjectStorage.CreateSnapshot(e.Project); ProjectStorage.Validate(copy,e.Limits); Assert.Equal(MixerProject.CurrentVersion,copy.Version); Assert.Equal(m.Id,copy.Performance.Macros[0].Id);
        copy.Performance.Macros[0].Value=.9; Assert.Equal(0,m.Value); copy.Version=10; ProjectStorage.Validate(copy,e.Limits); Assert.All(copy.Performance.Macros,c=>Assert.Empty(c.Bindings)); Assert.Empty(copy.Performance.Looks);
        p.Drivers=[new(t)]; Assert.Throws<InvalidDataException>(()=>ProjectStorage.Validate(e.Project,e.Limits)); p.Drivers=[];
        m.Bindings=[new(new(ControlAction.MacroValue,MacroId:m.Id))]; Assert.Throws<InvalidDataException>(()=>ProjectStorage.Validate(e.Project,e.Limits));
        m.Bindings=[new(t,double.NaN,1)]; Assert.Throws<InvalidDataException>(()=>ProjectStorage.Validate(e.Project,e.Limits)); m.Bindings=[];
        var beat=e.AddEffect(new(EffectScope.Master),EffectKind.BeatPulse)!; var choice=new ControlTarget(ControlAction.EffectParameter,EffectId:beat.Id,ParameterKey:"rate");
        Assert.False(e.AssignDriver(choice,m.Id)); p.Drivers=[new(choice)]; Assert.Throws<InvalidDataException>(()=>ProjectStorage.Validate(e.Project,e.Limits));
    }
    [Fact] public void AuditionFreezesEffectiveLookWithoutSharingPerformanceDrivers()
    {
        var (e,time,_,_)=Fixture(); var layer=e.Project.Layers[0]; var clip=layer.ActiveClip!; var fx=e.AddEffect(new(EffectScope.Clip,layer.Id,clip.Id),EffectKind.Invert)!;
        var t=new ControlTarget(ControlAction.EffectParameter,EffectId:fx.Id); e.AssignDriver(t,lfo:new(t,From:.2,To:.8)); time.Seconds=1;
        var audition=ClipAudition.Capture(e,layer.Id,clip.Id)!.CreateEngine(); Assert.Equal(.8,audition.Project.Layers[0].Clips[0]!.Effects[0].Amount,8);
        Assert.Empty(audition.Project.Performance.Drivers); time.Seconds=2; Assert.Equal(.8,audition.Project.Layers[0].Clips[0]!.Effects[0].Amount,8);
    }
    [Fact] public void ColorAndResetTakeOverOnlyTheirTargetsAndUndoRestoresDrivers()
    {
        var (e,_,_,_)=Fixture(); var fx=e.AddEffect(new(EffectScope.Master),EffectKind.ChromaKey)!;
        var red=new ControlTarget(ControlAction.EffectParameter,EffectId:fx.Id,ParameterKey:"red"); var softness=red with { ParameterKey="softness" };
        e.AssignDriver(red,lfo:new(red)); e.AssignDriver(softness,lfo:new(softness)); e.ClearHistory();
        e.SetEffectColor(fx.Id,EffectColors.For(fx)[0],new(255,0,0)); Assert.True(e.IsManual(red)); Assert.False(e.IsManual(softness)); Assert.Equal(1,e.UndoCount);
        e.Undo(); Assert.False(e.IsManual(red)); Assert.False(e.IsManual(softness)); e.ResetEffect(fx.Id);
        Assert.True(e.IsManual(red)); Assert.True(e.IsManual(softness)); e.Undo(); Assert.False(e.IsManual(red)); Assert.False(e.IsManual(softness));
    }
    [Fact] public void ImmutableAvailabilityRefreshesAfterRemoveUndoAndLoad()
    {
        var (e,_,target,fx)=Fixture(); e.AssignDriver(target,lfo:new(target,From:.7,To:.7)); Assert.True(e.IsBoundTargetAvailable(target));
        e.RemoveEffect(new(EffectScope.Master),fx.Id); Assert.False(e.IsBoundTargetAvailable(target)); e.Undo(); Assert.True(e.IsBoundTargetAvailable(target)); Assert.Equal(.7,e.SamplePerformance().Resolve(fx).Amount);
        var copy=ProjectStorage.CreateSnapshot(e.Project); e.Load(copy); Assert.True(e.IsBoundTargetAvailable(target)); Assert.Equal(.7,e.SamplePerformance().Resolve(copy.MasterEffects[0]).Amount);
    }
    [Fact] public void DriverAndLookLimitsFailWithoutPartialReplacement()
    {
        var (e,_,target,_)=Fixture(); var macro=e.Project.Performance.Macros[0];
        for(var i=0;i<16;i++) { var fx=i==0 ? e.FindEffect(target.EffectId!.Value)! : e.AddEffect(new(EffectScope.Master),EffectKind.Brightness)!; Assert.True(e.AssignDriver(new(ControlAction.EffectMix,EffectId:fx.Id),macro.Id)); }
        e.AssignDriver(target,lfo:new(target)); var bytes=ProjectStorage.Serialize(e.Project); Assert.False(e.AssignDriver(target,macro.Id)); Assert.Equal(bytes,ProjectStorage.Serialize(e.Project));
        for(var i=0;i<32;i++)Assert.NotNull(e.CaptureLook("Look "+i,[target])); bytes=ProjectStorage.Serialize(e.Project); Assert.Null(e.CaptureLook("Overflow",[target])); Assert.Equal(bytes,ProjectStorage.Serialize(e.Project));
        Assert.False(e.AssignDriver(new(ControlAction.LaunchClip,e.Project.Layers[0].Id),macro.Id)); Assert.False(e.AssignDriver(new(ControlAction.MacroValue,MacroId:macro.Id),macro.Id));
    }
    [Fact] public async Task PortablePackageRetainsMacroMidiLooksOverridesAndCurveButNeverLoopPlayback()
    {
        var directory=Path.Combine(Path.GetTempPath(),"Fluxelier-performance-"+Guid.NewGuid().ToString("N")); Directory.CreateDirectory(directory);
        try {
            var (e,_,target,_)=Fixture(); var macro=e.Project.Performance.Macros[0]; var mt=new ControlTarget(ControlAction.MacroValue,MacroId:macro.Id);
            e.AssignDriver(target,macro.Id,from:.2,to:.8); e.Execute(mt,.7); e.EditEffect(target,.4); e.CaptureLook("Look",[target,mt]);
            e.Project.Performance.Gesture=new(macro.Id,4,[0,.5,1,.5]); e.PlayGesture();
            e.Bind(new("Fixture",MidiMessageKind.ControlChange,1,7,0),mt); var path=Path.Combine(directory,"set.mixpack");
            await SessionPackage.ExportAsync(path,e.Project,e.Limits); var result=await SessionPackage.ImportAsync(path,Path.Combine(directory,"cache"),e.Limits);
            Assert.Equal(MixerProject.CurrentVersion,result.Project.Version); var loaded=new MixerEngine(); loaded.Load(result.Project);
            Assert.Equal(macro.Id,loaded.Project.Performance.Macros[0].Id); Assert.True(loaded.IsManual(target)); Assert.Single(loaded.Project.Performance.Looks);
            Assert.Equal(new double[] {0,.5,1,.5},loaded.Project.Performance.Gesture!.Values); Assert.Equal("Stopped",loaded.GestureStatus);
            Assert.Contains(loaded.Project.MidiBindings,b=>b.Target==mt); Assert.All(loaded.Project.Layers,l=>Assert.Null(l.ActiveClip));
        } finally { Directory.Delete(directory,true); }
    }
    [Theory] [InlineData("null")] [InlineData("xy")] [InlineData("period")] [InlineData("samples")]
    public void MalformedPerformanceStateFailsValidation(string corruption)
    {
        var (e,_,target,_)=Fixture(); var p=e.Project.Performance;
        switch(corruption) {
            case "null": e.Project.Performance=null!; break;
            case "xy": p.YMacroId=p.XMacroId; break;
            case "period": p.Drivers=[new(target,Period:0)]; break;
            case "samples": p.Gesture=new(p.Macros[0].Id,4,[double.NaN,0]); break;
        }
        Assert.Throws<InvalidDataException>(()=>ProjectStorage.Validate(e.Project,e.Limits));
    }

    [Fact]
    public void ADrawnShapeRunsAsACurveOrInSteps()
    {
        var target = new ControlTarget(ControlAction.MasterOpacity);
        var points = Enumerable.Range(0, ParameterDriver.ShapePoints).Select(point => point % 2 == 0 ? .25 : .75).ToImmutableArray();
        var curve = new ParameterDriver(target, Wave: ModulationWave.Curve, Period: 15, Shape: points);
        Assert.Equal(.25, PerformanceTargets.Wave(curve, 0, 0), 9);
        Assert.Equal(.75, PerformanceTargets.Wave(curve, 1, 0), 9);
        Assert.Equal(.5, PerformanceTargets.Wave(curve, 2.5, 0), 9);
        Assert.Equal(.25, PerformanceTargets.Wave(curve, 15, 0), 9);
        var steps = curve with { Wave = ModulationWave.Steps, Period = 16 };
        Assert.Equal((.25, .25, .75), (PerformanceTargets.Wave(steps, 0, 0), PerformanceTargets.Wave(steps, .99, 0), PerformanceTargets.Wave(steps, 1.01, 0)));

        var engine = new MixerEngine();
        Assert.True(engine.AssignDriver(target, lfo: steps));
        Assert.False(engine.AssignDriver(target, lfo: steps with { Shape = null }));
        Assert.False(engine.AssignDriver(target, lfo: steps with { Shape = [.5, 2] }));
        var copy = ProjectStorage.CreateSnapshot(engine.Project);
        Assert.True(copy.Performance.Drivers.Single().Shape!.Value.SequenceEqual(points));
        Assert.Equal(ModulationWave.Steps, copy.Performance.Drivers.Single().Wave);
    }

    [Fact]
    public void SoundMovesAParameterOnlyWhileItIsHeard()
    {
        var engine = new MixerEngine();
        var target = new ControlTarget(ControlAction.MasterOpacity);
        engine.Execute(target, .9);
        Assert.True(engine.AssignDriver(target, lfo: new(target, .2, .6, Clock: ModulationClock.Sound, Band: SoundBand.Kick)));
        Assert.Equal(.9, engine.SamplePerformance().ReadMasterOpacity(engine.Project));
        Assert.StartsWith("Sound · Kick", engine.DriverStatus(target));
        var levels = new double[SoundLevels.Count];
        levels[(int)SoundBand.Kick] = .5;
        levels[(int)SoundBand.Bass] = 1;
        engine.SetSoundLevels(new([.. levels]));
        Assert.True(engine.HearsSound);
        Assert.Equal(.4, engine.SamplePerformance().ReadMasterOpacity(engine.Project), 9);
        engine.EditPerformanceValue(target, .3);
        Assert.Equal(.3, engine.SamplePerformance().ReadMasterOpacity(engine.Project));
        engine.ResumeDriver(target);
        engine.SetSoundLevels(null);
        Assert.Equal(.3, engine.SamplePerformance().ReadMasterOpacity(engine.Project));
        Assert.Equal(SoundBand.Kick, ProjectStorage.CreateSnapshot(engine.Project).Performance.Drivers.Single().Band);
    }

    [Fact]
    public void TheClipPositionMovesParametersOfItsOwnLayer()
    {
        var engine = new MixerEngine();
        var (first, second) = (engine.Project.Layers[0], engine.Project.Layers[1]);
        var clip = new ClipDefinition { Name = "Clip", Kind = SourceKind.Video, Source = "clip.mp4" };
        engine.SetClip(second.Id, 0, clip);
        var onLayer = engine.AddEffect(new(EffectScope.Layer, first.Id), EffectKind.Blur)!;
        var onClip = engine.AddEffect(new(EffectScope.Clip, second.Id, clip.Id), EffectKind.Blur)!;
        ControlTarget Target(EffectDefinition effect) => new(ControlAction.EffectParameter, EffectId: effect.Id);
        ParameterDriver Driver(EffectDefinition effect, double period = 1) => new(Target(effect), 0, 1, ModulationWave.Saw, ModulationClock.Clip, period);
        Assert.True(engine.AssignDriver(Target(onLayer), lfo: Driver(onLayer)));
        Assert.True(engine.AssignDriver(Target(onClip), lfo: Driver(onClip, .5)));
        var places = new Dictionary<Guid, double?> { [first.Id] = null, [second.Id] = .3 };
        double Read(EffectDefinition effect) => engine.SamplePerformance().Resolve(effect).Amount;
        Assert.Equal(onClip.Amount, Read(onClip));
        engine.ReadClipPlace = layer => places[layer.Id];
        Assert.Equal((onLayer.Amount, .6), (Read(onLayer), Math.Round(Read(onClip), 9)));
        places[first.Id] = 1;
        places[second.Id] = 1;
        // The last picture of a clip still belongs to its last cycle.
        Assert.Equal((1, 1), (Math.Round(Read(onLayer), 6), Math.Round(Read(onClip), 6)));
        Assert.Null(engine.LayerOf(new(ControlAction.MasterOpacity)));
        engine.MoveLayer(second.Id, 0);
        places[second.Id] = .1;
        Assert.Equal(.2, Read(onClip), 9);
    }

    [Theory]
    [InlineData(2, 8, false, .75)]
    [InlineData(2, 8, true, .25)]
    [InlineData(0, 8, false, 1)]
    [InlineData(1, 0, false, 0)]
    public void ThePassOfAClipKnowsItsPlace(double remaining, double length, bool backwards, double place) =>
        Assert.Equal(place, new ClipPassTime(remaining, length, backwards).Place, 9);
}
