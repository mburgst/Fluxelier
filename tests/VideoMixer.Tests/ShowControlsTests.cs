using System.Collections.Immutable;
using VideoMixer.Core;
using Xunit;

namespace VideoMixer.Tests;

public sealed class ShowControlsTests
{
    private sealed class Clock : TimeProvider { public double Seconds; public override long TimestampFrequency=>1_000_000; public override long GetTimestamp()=>(long)(Seconds*TimestampFrequency); }
    private static (MixerEngine Engine,Clock Time,LayerState Layer) Fixture()
    {
        var time=new Clock(); var e=new MixerEngine(timeProvider:time); e.SeedDemo(); e.StopAll();
        var layer=e.Project.Layers[0]; e.Execute(new(ControlAction.LaunchClip,layer.Id)); e.ClearHistory(); return(e,time,layer);
    }
    private static ShowCue Cue(MixerEngine e,params CueClip[] clips)=>new(Guid.NewGuid(),"Next","Operator note",clips.ToImmutableArray());
    [Fact] public void FadeStartsAtLaunchHasOneOutgoingAndStopsWithoutUndoResurrection()
    {
        var (e,time,l)=Fixture(); var old=l.ActiveClip; e.SetLayerTransition(l.Id,2); e.Execute(new(ControlAction.LaunchClip,l.Id,1));
        var fade=l.Transition!; Assert.Same(old,fade.Clip); Assert.Equal(0,fade.Progress(0)); time.Seconds=1; Assert.Equal(.5,fade.Progress(time.Seconds));
        e.Execute(new(ControlAction.LaunchClip,l.Id,2)); Assert.NotSame(fade,l.Transition); Assert.Same(l.Clips[1],l.Transition!.Clip);
        e.Execute(new(ControlAction.StopLayer,l.Id)); Assert.Null(l.Transition); e.Undo(); Assert.Null(l.Transition); Assert.Null(l.ActiveClip);
    }
    [Fact] public void FadeWaitsForIncomingMediaAndDoesNotDirtyHistoryAtCompletion()
    {
        var (e,time,l)=Fixture(); e.SetClip(l.Id,1,new() { Kind=SourceKind.Video,Source="fixture.mp4" }); e.SetLayerTransition(l.Id,1);
        e.Execute(new(ControlAction.LaunchClip,l.Id,1)); var t=l.Transition!; Assert.Null(t.Started); time.Seconds=40; e.AdvanceShow(); Assert.Same(t,l.Transition);
        e.MarkTransitionReady(l.Id,l.PlaybackRevision-1); Assert.Null(t.Started); e.MarkTransitionReady(l.Id,l.PlaybackRevision);
        Assert.Equal(40,t.Started); var history=e.UndoCount; var bytes=ProjectStorage.Serialize(e.Project); time.Seconds=41; e.AdvanceShow();
        Assert.Null(l.Transition); Assert.Equal(history,e.UndoCount); Assert.Equal(bytes,ProjectStorage.Serialize(e.Project));
    }
    [Fact] public void RoutingUndoKeepsLiveCrossfadeFadersAndPlayback()
    {
        var (e,_,l)=Fixture(); var revision=l.PlaybackRevision; e.SetLayerGroup(l.Id,e.Project.Show.A.Id); e.SetLayerTransition(l.Id,1);
        e.Execute(new(ControlAction.Crossfade),.7); e.Execute(new(ControlAction.MasterOpacity),.3); e.Undo(); e.Undo();
        Assert.Null(l.GroupId); Assert.Equal(0,l.TransitionSeconds); Assert.Equal(.7,e.Project.Show.Crossfade); Assert.Equal(.3,e.Project.MasterOpacity); Assert.Equal(revision,l.PlaybackRevision);
    }
    [Fact] public void CrossfaderUsesCommonDriverLookAndMidiPickupPaths()
    {
        var (e,_,_)=Fixture(); var t=new ControlTarget(ControlAction.Crossfade); var macro=e.Project.Performance.Macros[0];
        e.AssignDriver(t,macro.Id); e.Execute(new(ControlAction.MacroValue,MacroId:macro.Id),.6);
        Assert.Equal(.6,e.SamplePerformance().Read(t,0)); e.Bind(new("knob",MidiMessageKind.ControlChange,0,1,0),t); e.SetMidiPickup(true);
        e.ApplyMappedMidi(new("knob",MidiMessageKind.ControlChange,0,1,0)); Assert.False(e.IsManual(t)); Assert.Equal(0,e.Project.Show.Crossfade);
        e.ApplyMappedMidi(new("knob",MidiMessageKind.ControlChange,0,1,100)); Assert.True(e.IsManual(t));
        var look=e.CaptureLook("AB",[t])!; e.Execute(t,0); e.RecallLook(look.Id); Assert.Equal(100/127d,e.Project.Show.Crossfade,8);
    }

    [Fact]
    public void GroupChainsUseStableAddressesAndUndoWithoutTouchingPlaybackOrOtherControls()
    {
        var (engine, _, layer) = Fixture();
        var a = new EffectAddress(EffectScope.Group, GroupId: engine.Project.Show.A.Id);
        var b = new EffectAddress(EffectScope.Group, GroupId: engine.Project.Show.B.Id);
        Assert.Null(engine.AddEffect(new(EffectScope.Group, GroupId: layer.Id), EffectKind.Invert));
        var threshold = engine.AddEffect(a, EffectKind.Threshold)!;
        var preset = EffectPreset.Capture("Group color", [threshold], true);
        Assert.True(engine.ApplyEffectPreset(b, preset, append: false));
        var copied = Assert.Single(engine.Project.Show.B.Effects);
        Assert.NotEqual(threshold.Id, copied.Id);
        var playing = layer.ActiveClip;
        var revision = layer.PlaybackRevision;
        engine.ClearHistory();

        Assert.True(engine.RenameGroup(a.GroupId!.Value, "Cameras"));
        Assert.Same(threshold, engine.EffectsAt(a)!.Single());
        engine.SetChainEnabled(a, false);
        engine.Execute(new(ControlAction.Crossfade), .62);
        engine.Execute(new(ControlAction.EffectMix, EffectId: copied.Id), .31);
        Assert.True(engine.Undo());
        Assert.True(engine.ChainEnabled(a));
        Assert.True(engine.Undo());
        Assert.Same(threshold, engine.EffectsAt(a)!.Single());
        Assert.Same(playing, layer.ActiveClip);
        Assert.Equal(revision, layer.PlaybackRevision);
        Assert.Equal(.62, engine.Project.Show.Crossfade);
        Assert.Equal(.31, copied.Mix);
    }

    [Fact]
    public void Schema23KeepsGroupRoutingAndMigratesToEmptyEnabledChains()
    {
        var (engine, _, layer) = Fixture();
        var group = engine.Project.Show.B.Id;
        engine.SetLayerGroup(layer.Id, group);
        engine.RenameGroup(group, "Camera wall");
        engine.SetCrossfadeEnabled(true);
        engine.Execute(new(ControlAction.Crossfade), .3);
        var legacy = ProjectStorage.CreateSnapshot(engine.Project);
        legacy.Version = 23;
        ProjectStorage.Validate(legacy, engine.Limits);
        Assert.Equal(MixerProject.CurrentVersion, legacy.Version);
        Assert.Equal(group, legacy.Layers[0].GroupId);
        Assert.Equal("Camera wall", legacy.Show.B.Name);
        Assert.True(legacy.Show.CrossfadeEnabled);
        Assert.Equal(.3, legacy.Show.Crossfade);
        Assert.Empty(legacy.Show.A.Effects);
        Assert.Empty(legacy.Show.B.Effects);
        Assert.True(legacy.Show.A.EffectsEnabled && legacy.Show.B.EffectsEnabled);
    }
    [Fact] public void CueGoIsAtomicAndLeavesUnselectedLayerAndFadersAlone()
    {
        var (e,_,l)=Fixture(); var other=e.Project.Layers[1]; e.SetClip(other.Id,0,new() { Kind=SourceKind.Generator,Source="Plasma" });
        e.Execute(new(ControlAction.LaunchClip,other.Id)); e.Execute(new(ControlAction.PauseLayer,other.Id)); var revision=other.PlaybackRevision;
        var cue=Cue(e,new CueClip(l.Id,l.Clips[1]!.Id)); Assert.True(e.SaveCue(cue)); e.ClearHistory(); var events=0; e.Changed+=k=> { if(k==ChangeKind.Playback)events++; };
        e.Execute(new(ControlAction.MasterOpacity),.4); Assert.True(e.PrepareCue(cue.Id)); e.CueReady=_=>false;
        Assert.False(e.GoCue()); Assert.Same(l.Clips[0],l.ActiveClip); e.CueReady=_=>true; Assert.True(e.GoCue());
        Assert.Same(l.Clips[1],l.ActiveClip); Assert.Equal(1,events); Assert.Equal(0,e.UndoCount); Assert.True(other.Paused); Assert.Equal(revision,other.PlaybackRevision); Assert.Equal(.4,e.Project.MasterOpacity);
    }
    [Fact] public void CueLookOnlyAppliesOnDueBeatWithAllClipsInOnePlaybackEvent()
    {
        var (e,time,l)=Fixture(); var other=e.Project.Layers[1]; e.SetClip(other.Id,0,new() { Kind=SourceKind.Generator,Source="Grid" });
        var target=new ControlTarget(ControlAction.MasterOpacity); e.Execute(target,.3); var look=e.CaptureLook("dim",[target])!; e.Execute(target,.9);
        var cue=Cue(e,new CueClip(l.Id,l.Clips[1]!.Id),new CueClip(other.Id,other.Clips[0]!.Id)) with { LookId=look.Id }; e.SaveCue(cue);
        e.SetLaunchQuantization(LaunchQuantization.Bar); e.PrepareCue(cue.Id); e.GoCue(); Assert.Equal(.9,e.Project.MasterOpacity); Assert.Null(other.ActiveClip);
        time.Seconds=1.99; e.AdvanceShow(); Assert.True(e.CueQueued); time.Seconds=2; e.AdvanceShow();
        Assert.Equal(.3,e.Project.MasterOpacity); Assert.Same(l.Clips[1],l.ActiveClip); Assert.Same(other.Clips[0],other.ActiveClip); Assert.False(e.CueQueued);
        var revision=l.PlaybackRevision; time.Seconds=20; e.AdvanceShow(); Assert.Equal(revision,l.PlaybackRevision);
    }
    [Fact] public void SameLayerMovePreservesPreparedCueButCrossLayerMoveCancelsPermanently()
    {
        var (e,_,l)=Fixture(); var clip=l.Clips[1]!; var cue=Cue(e,new CueClip(l.Id,clip.Id)); e.SaveCue(cue); e.PrepareCue(cue.Id);
        var prepared=e.PreparedCue; e.MoveClips(l.Id,[clip.Id],l.Id,5); Assert.Same(prepared,e.PreparedCue); Assert.True(prepared!.IsCurrent(e));
        e.MoveClips(l.Id,[clip.Id],e.Project.Layers[1].Id,0); Assert.Null(e.PreparedCue); e.Undo(); Assert.Null(e.PreparedCue); Assert.False(e.GoCue());
    }
    [Fact] public void CueEditsDeletionStopAndProjectReplacementCancelPendingWork()
    {
        var (e,time,l)=Fixture(); var cue=Cue(e,new CueClip(l.Id,l.Clips[1]!.Id)); e.SaveCue(cue); e.SetLaunchQuantization(LaunchQuantization.Bar); e.PrepareCue(cue.Id); e.GoCue();
        e.SaveCue(cue with { Name="changed" }); Assert.False(e.CueQueued); Assert.Null(e.PreparedCue); e.Undo(); Assert.Null(e.PreparedCue);
        e.PrepareCue(cue.Id); e.GoCue(); e.StopAll(); time.Seconds=100; e.AdvanceShow(); Assert.Null(l.ActiveClip);
        e.PrepareCue(cue.Id); e.Load(ProjectStorage.CreateSnapshot(e.Project)); Assert.Null(e.PreparedCue); Assert.Null(e.SelectedCueId);
    }
    [Fact] public void CueReadinessLossAtBoundaryRejectsWholeStartAndLook()
    {
        var (e,time,l)=Fixture(); var other=e.Project.Layers[1]; e.SetClip(other.Id,0,new() { Kind=SourceKind.Generator,Source="Grid" });
        var cue=Cue(e,new CueClip(l.Id,l.Clips[1]!.Id),new CueClip(other.Id,other.Clips[0]!.Id)); e.SaveCue(cue); e.SetLaunchQuantization(LaunchQuantization.Beat);
        var ready=true; e.CueReady=_=>ready; e.PrepareCue(cue.Id); e.GoCue(); ready=false; time.Seconds=1; e.AdvanceShow();
        Assert.Same(l.Clips[0],l.ActiveClip); Assert.Null(other.ActiveClip); Assert.Null(e.PreparedCue); Assert.False(e.CueQueued);
    }
    [Fact] public void CueMissingReferencesStayVisibleAndNeverBindByName()
    {
        var (e,_,l)=Fixture(); var clip=l.Clips[1]!; var cue=Cue(e,new CueClip(l.Id,clip.Id)); e.SaveCue(cue); e.SetClip(l.Id,1,null);
        e.SetClip(l.Id,1,new() { Name=clip.Name,Kind=clip.Kind,Source=clip.Source }); Assert.False(e.PrepareCue(cue.Id)); Assert.Single(e.Project.Show.Cues);
        var copy=ProjectStorage.CreateSnapshot(e.Project); ProjectStorage.Validate(copy,e.Limits); Assert.Equal(clip.Id,copy.Show.Cues[0].Clips[0].ClipId);
    }
    [Fact] public void CueListReorderIsUndoableAndDoesNotReplayLiveCommands()
    {
        var (e,_,l)=Fixture(); var a=Cue(e,new CueClip(l.Id,l.Clips[0]!.Id)); var b=Cue(e,new CueClip(l.Id,l.Clips[1]!.Id)); e.SaveCue(a); e.SaveCue(b);
        e.MoveCue(b.Id,-1); Assert.Equal(b.Id,e.Project.Show.Cues[0].Id); e.Execute(new(ControlAction.StopLayer,l.Id)); e.Undo(); Assert.Equal(a.Id,e.Project.Show.Cues[0].Id); Assert.Null(l.ActiveClip);
        e.SelectCue(a.Id); e.Execute(new(ControlAction.CueNext)); Assert.Equal(b.Id,e.SelectedCueId); e.Execute(new(ControlAction.CuePrevious)); Assert.Equal(a.Id,e.SelectedCueId);
    }
    [Fact] public void Session12RoundTripsShowAndMigrates11WithoutRuntimeState()
    {
        var (e,_,l)=Fixture(); e.SetLayerGroup(l.Id,e.Project.Show.B.Id); e.SetLayerTransition(l.Id,2); e.SetCrossfadeEnabled(true); e.Execute(new(ControlAction.Crossfade),.4);
        var cue=Cue(e,new CueClip(l.Id,l.Clips[1]!.Id)); e.SaveCue(cue); e.PrepareCue(cue.Id); e.Execute(new(ControlAction.LaunchClip,l.Id,1));
        var copy=ProjectStorage.CreateSnapshot(e.Project); ProjectStorage.Validate(copy,e.Limits); Assert.Equal(MixerProject.CurrentVersion,copy.Version); Assert.Null(copy.Layers[0].Transition);
        Assert.Equal(e.Project.Show.B.Id,copy.Layers[0].GroupId); Assert.Equal(.4,copy.Show.Crossfade); Assert.Equal(cue.Id,copy.Show.Cues[0].Id);
        copy.Version=11; ProjectStorage.Validate(copy,e.Limits); Assert.False(copy.Show.CrossfadeEnabled); Assert.Empty(copy.Show.Cues); Assert.All(copy.Layers,layer=> { Assert.Null(layer.GroupId); Assert.Equal(0,layer.TransitionSeconds); });
    }
    [Theory] [InlineData(-.1)] [InlineData(10.1)] [InlineData(double.NaN)]
    public void InvalidFadeAndInvalidShowSchemaAreRejected(double duration)
    {
        var (e,_,l)=Fixture(); Assert.False(e.SetLayerTransition(l.Id,duration)); l.TransitionSeconds=duration;
        Assert.Throws<InvalidDataException>(()=>ProjectStorage.Validate(e.Project,e.Limits));
    }
    [Fact] public void CueBoundsAndDuplicateLayerTargetsAreAtomic()
    {
        var (e,_,l)=Fixture(); var invalid=Cue(e,new CueClip(l.Id,l.Clips[0]!.Id),new CueClip(l.Id,l.Clips[1]!.Id)); Assert.False(e.SaveCue(invalid)); Assert.Empty(e.Project.Show.Cues);
        for(var i=0;i<64;i++)Assert.True(e.SaveCue(Cue(e,new CueClip(l.Id,l.Clips[0]!.Id))));
        var before=ProjectStorage.Serialize(e.Project); Assert.False(e.SaveCue(Cue(e,new CueClip(l.Id,l.Clips[0]!.Id)))); Assert.Equal(before,ProjectStorage.Serialize(e.Project));
    }
    [Fact] public void FailedNewPreparationCannotLeaveAnOlderCueArmed()
    {
        var (e,_,l)=Fixture(); var valid=Cue(e,new CueClip(l.Id,l.Clips[1]!.Id)); var missing=Cue(e,new CueClip(l.Id,Guid.NewGuid()));
        e.SaveCue(valid); e.SaveCue(missing); e.PrepareCue(valid.Id); Assert.NotNull(e.PreparedCue);
        Assert.False(e.PrepareCue(missing.Id)); Assert.Null(e.PreparedCue); Assert.False(e.GoCue()); Assert.Same(l.Clips[0],l.ActiveClip);
    }
    [Fact] public void IncomingRangeEditAndQualityChangeCancelTransientFades()
    {
        var (e,_,l)=Fixture(); e.SetClip(l.Id,1,new() { Kind=SourceKind.Video,Source="fixture.mp4" }); e.SetLayerTransition(l.Id,2);
        e.Execute(new(ControlAction.LaunchClip,l.Id,1)); Assert.NotNull(l.Transition); var revision=l.PlaybackRevision;
        e.SetClipPlayback(l.Id,l.ActiveClip!.Id,new(1,2)); Assert.Null(l.Transition); Assert.Equal(revision,l.PlaybackRevision);
        e.Undo(); Assert.Null(l.Transition);
        e.Execute(new(ControlAction.LaunchClip,l.Id)); Assert.NotNull(l.Transition); e.SetResolution(MediaResolution.HD720); Assert.Null(l.Transition);
    }
    [Theory] [InlineData("null")] [InlineData("groups")] [InlineData("range")] [InlineData("cues")] [InlineData("routing")]
    [InlineData("group FX capacity")] [InlineData("effect ID across scopes")]
    public void MalformedShowStateFailsValidation(string corruption)
    {
        var (e,_,l)=Fixture(); var s=e.Project.Show;
        switch(corruption) {
            case "null": e.Project.Show=null!; break;
            case "groups": s.B=s.A; break;
            case "range": s.Crossfade=double.NaN; break;
            case "cues": s.Cues=default; break;
            case "routing": l.GroupId=Guid.NewGuid(); break;
            case "group FX capacity": s.A.Effects.AddRange(Enumerable.Range(0, EffectCatalog.MaxPerChain + 1).Select(_ => EffectCatalog.Create(EffectKind.Invert))); break;
            case "effect ID across scopes":
                var effect = EffectCatalog.Create(EffectKind.Invert);
                e.Project.MasterEffects.Add(effect);
                s.B.Effects.Add(effect);
                break;
        }
        Assert.Throws<InvalidDataException>(()=>ProjectStorage.Validate(e.Project,e.Limits));
    }
    [Fact] public async Task PortablePackageRetainsGroupsCuesLookAndMidiButNoRuntimePreparation()
    {
        var dir=Path.Combine(Path.GetTempPath(),"Fluxelier-show-package-"+Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
        try {
            var (e,_,l)=Fixture(); e.SetLayerGroup(l.Id,e.Project.Show.A.Id); e.SetLayerTransition(l.Id,.6); e.SetCrossfadeEnabled(true); e.Execute(new(ControlAction.Crossfade),.4);
            var look=e.CaptureLook("AB",[new(ControlAction.Crossfade)])!; var cue=Cue(e,new CueClip(l.Id,l.Clips[1]!.Id)) with { LookId=look.Id }; e.SaveCue(cue); e.PrepareCue(cue.Id);
            e.Bind(new("Test",MidiMessageKind.ControlChange,0,1,0),new(ControlAction.Crossfade)); e.Bind(new("Test",MidiMessageKind.Note,0,2,0),new(ControlAction.CueGo));
            var groupA = new EffectAddress(EffectScope.Group, GroupId: e.Project.Show.A.Id);
            var groupB = new EffectAddress(EffectScope.Group, GroupId: e.Project.Show.B.Id);
            var mask = e.AddEffect(groupA, EffectKind.DepthMask)!;
            e.AddEffect(groupB, EffectKind.Brightness);
            e.SetChainEnabled(groupB, false);
            var cutoff = new ControlTarget(ControlAction.EffectParameter, EffectId: mask.Id, ParameterKey: "cutoff");
            e.EditEffect(cutoff, .28);
            e.Bind(new("Test", MidiMessageKind.ControlChange, 0, 3, 0), cutoff);
            var macro = e.Project.Performance.Macros[0];
            Assert.True(e.AssignDriver(cutoff, macro.Id));
            var path=Path.Combine(dir,"show.mixpack"); await VideoMixer.Media.SessionPackage.ExportAsync(path,e.Project,e.Limits);
            var result=await VideoMixer.Media.SessionPackage.ImportAsync(path,Path.Combine(dir,"cache"),e.Limits); var loaded=new MixerEngine(); loaded.Load(result.Project);
            Assert.Equal(MixerProject.CurrentVersion,loaded.Project.Version); Assert.Equal(e.Project.Show.A.Id,loaded.Project.Layers[0].GroupId); Assert.Equal(.6,loaded.Project.Layers[0].TransitionSeconds);
            Assert.Equal(look.Id,loaded.Project.Show.Cues.Single().LookId); Assert.Equal(cue.Clips[0],loaded.Project.Show.Cues.Single().Clips[0]);
            Assert.Equal(.4,loaded.Project.Show.Crossfade); Assert.True(loaded.Project.Show.CrossfadeEnabled); Assert.Null(loaded.PreparedCue); Assert.Null(loaded.CurrentCueId);
            Assert.All(loaded.Project.Layers,layer=> { Assert.Null(layer.ActiveClip); Assert.Null(layer.Transition); }); Assert.Equal(3,loaded.Project.MidiBindings.Count);
            Assert.Equal(.28, Assert.Single(loaded.Project.Show.A.Effects).Parameter("cutoff"));
            Assert.Equal(EffectKind.Brightness, Assert.Single(loaded.Project.Show.B.Effects).Kind);
            Assert.False(loaded.ChainEnabled(groupB));
            Assert.Contains(loaded.Project.MidiBindings, binding => binding.Target == cutoff);
            Assert.Contains(loaded.PerformanceTargetsForUi(), target => target.Target == cutoff);
            loaded.Execute(new(ControlAction.MacroValue, MacroId: macro.Id), .7);
            Assert.Equal(.7, loaded.SamplePerformance().Read(cutoff, 0));
        } finally { Directory.Delete(dir,true); }
    }
}

