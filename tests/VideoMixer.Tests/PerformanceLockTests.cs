using VideoMixer.Core;
using Xunit;

namespace VideoMixer.Tests;

public sealed class PerformanceLockTests
{
    [Fact]
    public void LockedEditsLeaveTheSetPlaybackAndBothHistoryStacksIntact()
    {
        var engine = new MixerEngine();
        var project = engine.Project;
        var layer = project.Layers[0];
        var clip = new ClipDefinition { Kind = SourceKind.Video, Source = Path.GetFullPath("lock-fixture.mp4"), Name = "Source" };
        engine.SetClip(layer.Id, 0, clip);
        var masterEffects = new EffectAddress(EffectScope.Master);
        var effect = engine.AddEffect(masterEffects, EffectKind.Brightness)!;
        var fader = new MidiMessage("Fixture", MidiMessageKind.ControlChange, 0, 1, 0);
        var opacity = new ControlTarget(ControlAction.LayerOpacity, layer.Id);
        Assert.True(engine.Bind(fader, opacity));
        var binding = Assert.Single(project.MidiBindings);
        var cue = new ShowCue(Guid.NewGuid(), "Original cue", "", [new(layer.Id, clip.Id)]);
        Assert.True(engine.SaveCue(cue));
        engine.ClearHistory();
        Assert.True(engine.RenameClip(layer.Id, clip.Id, "Rehearsed"));
        Assert.True(engine.RenameLayer(layer.Id, "Rehearsal"));
        Assert.True(engine.Undo());
        engine.Execute(new(ControlAction.LaunchClip, layer.Id, 0));
        engine.Execute(new(ControlAction.PauseLayer, layer.Id));
        var playbackRevision = layer.PlaybackRevision;
        var before = ProjectStorage.Serialize(project);
        var changed = 0;
        var lockChanges = 0;
        engine.Changed += _ => changed++;
        engine.PerformanceLockChanged += () => lockChanges++;

        engine.SetPerformanceLocked(true);
        engine.SetPerformanceLocked(true);
        Assert.Equal(1, lockChanges);

        var copy = MixerEngine.CopyClip(clip);
        Assert.Equal(MixerEngine.PerformanceLockMessage, engine.InsertClips(layer.Id, 1, [copy]).Error);
        Assert.Equal(MixerEngine.PerformanceLockMessage, engine.MoveClips(layer.Id, [clip.Id], layer.Id, 1, preview: true).Error);
        Assert.False(engine.MoveClips(layer.Id, [clip.Id], layer.Id, 1).Success);
        Assert.False(engine.PlaceResources([clip.ResourceId!.Value], layer.Id, 1).Success);
        Assert.False(engine.AddResources([copy]).Success);
        Assert.False(engine.RelinkResources(new Dictionary<Guid, string> { [clip.ResourceId.Value] = Path.GetFullPath("replacement.mp4") }).Success);
        Assert.False(engine.DeleteClips(layer.Id, [clip.Id]));
        engine.SetClip(layer.Id, 0, null);
        Assert.False(engine.SetClipPlayback(layer.Id, clip.Id, new(1, 2)));
        Assert.False(engine.SetClipBlend(layer.Id, clip.Id, BlendMode.Screen));
        Assert.False(engine.AddClipBank());
        Assert.False(engine.RemoveLayer(layer.Id));
        Assert.False(engine.RenameClip(layer.Id, clip.Id, "Locked edit"));
        Assert.False(engine.RenameLayer(layer.Id, "Locked edit"));
        Assert.False(engine.Bind(fader, new(ControlAction.MasterOpacity)));
        Assert.False(engine.EditMidiBinding(binding, .1, .9, false));
        Assert.False(engine.RemoveMidiBinding(binding));
        engine.SetMidiPickup(true);
        Assert.Null(engine.AddEffect(masterEffects, EffectKind.Invert));
        engine.RemoveEffect(masterEffects, effect.Id);
        engine.EditEffect(new(ControlAction.EffectParameter, EffectId: effect.Id), .9);
        engine.SetChainEnabled(masterEffects, false);
        engine.SetResolution(MediaResolution.FullHD1080);
        Assert.False(engine.ApplyOutputs(project, project.Outputs, OutputConfiguration.OverlappingPair()));
        Assert.False(engine.SaveCue(cue with { Name = "Locked cue" }));
        Assert.False(engine.RemoveCue(cue.Id));
        Assert.False(engine.Undo());
        Assert.False(engine.Redo());
        engine.ClearHistory();
        engine.Load(new MixerEngine().Project);
        engine.SeedDemo();

        Assert.Equal(0, changed);
        Assert.Same(project, engine.Project);
        Assert.Equal(before, ProjectStorage.Serialize(project));
        Assert.Same(clip, layer.ActiveClip);
        Assert.True(layer.Paused);
        Assert.Equal(playbackRevision, layer.PlaybackRevision);
        Assert.Equal(1, engine.UndoCount);
        Assert.Equal("Rename layer", engine.RedoLabel);
        engine.SetPerformanceLocked(false);
        Assert.Equal(2, lockChanges);
        Assert.True(engine.Redo());
        Assert.Equal("Rehearsal", layer.Name);
    }

    [Fact]
    public void PreparedCuesAndExistingMidiAndLiveControlsWorkWhileLocked()
    {
        var engine = new MixerEngine();
        engine.SeedDemo();
        var project = engine.Project;
        var layer = project.Layers[0];
        var second = layer.Clips[1]!;
        var cueTarget = new ControlTarget(ControlAction.MasterOpacity);
        engine.Execute(cueTarget, .6);
        var look = engine.CaptureLook("Cue look", [cueTarget])!;
        engine.Execute(cueTarget, .5);
        var cue = new ShowCue(Guid.NewGuid(), "Second", "", [new(layer.Id, second.Id)], look.Id);
        Assert.True(engine.SaveCue(cue));
        Assert.True(engine.PrepareCue(cue.Id));
        var plan = engine.PreparedCue;
        var fader = new MidiMessage("Fixture", MidiMessageKind.ControlChange, 0, 1, 0);
        Assert.True(engine.Bind(fader, new(ControlAction.LayerOpacity, layer.Id)));
        var legacy = new ControlTarget(ControlAction.EffectAmount, layer.Id);
        engine.ClearHistory();

        engine.SetPerformanceLocked(true);
        Assert.Same(plan, engine.PreparedCue);
        engine.Execute(legacy, .4);
        Assert.Empty(layer.Effects);
        Assert.True(engine.ApplyMappedMidi(fader with { Value = 70 }));
        Assert.Equal(70 / 127d, layer.Opacity);
        Assert.True(engine.GoCue());
        Assert.Same(second, layer.ActiveClip);
        Assert.Equal(.6, project.MasterOpacity);
        Assert.True(engine.EditPerformanceValue(new(ControlAction.Crossfade), .25));
        Assert.Equal(.25, project.Show.Crossfade);
        engine.Execute(cueTarget, .8);
        Assert.True(engine.RecallLook(look.Id));
        Assert.Equal(.6, project.MasterOpacity);
        engine.Execute(new(ControlAction.Blackout));
        Assert.True(project.Blackout);
        engine.StopAll();
        Assert.Null(layer.ActiveClip);
        Assert.Equal(0, engine.UndoCount);
        Assert.True(engine.PerformanceLocked);
        var loaded = new MixerEngine();
        loaded.Load(ProjectStorage.CreateSnapshot(project));
        Assert.False(loaded.PerformanceLocked);
    }

    [Fact]
    public void LiveBeatPresetsUnderLockChangeOnlyTheLengthOfAnExistingBeatLoop()
    {
        var engine = new MixerEngine();
        var layer = engine.Project.Layers[0];
        var range = new ClipPlayback(.5, 3, Speed: 1.5, LoopBeats: 8);
        var source = Path.GetFullPath("locked-beat-fixture.mp4");
        var beat = new ClipDefinition { Kind = SourceKind.Video, Source = source, Playback = range };
        var manualRange = new ClipPlayback(.5, 3, LoopFadeSeconds: .2);
        var manual = new ClipDefinition { Kind = SourceKind.Video, Source = source, Playback = manualRange };
        engine.SetClip(layer.Id, 0, beat);
        engine.SetClip(layer.Id, 1, manual);
        engine.Execute(new(ControlAction.LaunchClip, layer.Id));
        engine.Execute(new(ControlAction.PauseLayer, layer.Id));
        var revision = layer.PlaybackRevision;
        var history = engine.UndoCount;

        engine.SetPerformanceLocked(true);
        Assert.False(engine.SetClipPlayback(layer.Id, beat.Id, range with { LoopBeats = 4 }));
        Assert.False(engine.SetLiveClipBeatLength(layer.Id, manual.Id, 4));
        Assert.False(engine.SetLiveClipBeatLength(layer.Id, beat.Id, 16));
        Assert.True(engine.SetLiveClipBeatLength(layer.Id, beat.Id, 4));
        Assert.Equal(range with { LoopBeats = 4 }, beat.Playback);
        Assert.True(engine.SetLiveClipBeatLength(layer.Id, beat.Id, 8));
        Assert.Equal(range, beat.Playback);
        Assert.Equal(manualRange, manual.Playback);
        Assert.Same(beat, layer.ActiveClip);
        Assert.True(layer.Paused);
        Assert.Equal(revision, layer.PlaybackRevision);
        Assert.Equal(history, engine.UndoCount);
        Assert.True(engine.PerformanceLocked);
    }

    [Fact]
    public void CrossingLockBoundaryInvalidatesAuthoringDraftsAndUnfinishedRecording()
    {
        var engine = new MixerEngine();
        var layer = engine.Project.Layers[0];
        var clip = new ClipDefinition { Kind = SourceKind.Video, Source = Path.GetFullPath("draft-fixture.mp4"), Name = "Draft source" };
        engine.SetClip(layer.Id, 0, clip);
        var excerpt = engine.BeginClipExcerpts(layer.Id, clip.Id)!;
        var poster = new ClipPosterDraft(engine, layer, clip);
        var target = new ControlTarget(ControlAction.MasterOpacity);
        var driver = engine.BeginDriverEdit(target)!;
        var control = engine.BeginControlGesture([target])!;
        Assert.True(control.Update(new LookValue(target, .9)));
        var macro = engine.Project.Performance.Macros[0];
        Assert.True(engine.StartGestureRecording(macro.Id, 4));
        engine.ClearHistory();

        engine.SetPerformanceLocked(true);
        Assert.False(engine.IsRecordingGesture);
        Assert.False(engine.StartGestureRecording(macro.Id, 4));
        Assert.Null(engine.BeginClipExcerpts(layer.Id, clip.Id));
        Assert.Null(engine.BeginDriverEdit(target));
        Assert.True(control.Update(new LookValue(target, .5)));
        engine.SetPerformanceLocked(false);

        Assert.True(control.Commit());
        Assert.Equal(.5, engine.Project.MasterOpacity);
        Assert.Equal(0, engine.UndoCount);
        Assert.False(excerpt.Insert([new("Scene", new(0, 1))]).Success);
        Assert.False(poster.Apply(.25));
        Assert.False(driver.Apply(macro.Id, null, 0, 1));
        Assert.True(engine.BeginClipExcerpts(layer.Id, clip.Id)!.Insert([new("Scene", new(0, 1))]).Success);
    }
}
