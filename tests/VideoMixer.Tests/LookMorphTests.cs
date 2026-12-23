using VideoMixer.Core;
using VideoMixer.Media;
using Xunit;

namespace VideoMixer.Tests;

public sealed class LookMorphTests
{
    private sealed class Clock : TimeProvider
    {
        public double Seconds { get; set; }
        public override long TimestampFrequency => 1_000_000;
        public override long GetTimestamp() => (long)(Seconds * TimestampFrequency);
    }

    private static readonly ControlTarget Master = new(ControlAction.MasterOpacity);
    private static readonly ControlTarget Crossfade = new(ControlAction.Crossfade);
    private static readonly ControlTarget Morph = new(ControlAction.LookMorph);
    private static readonly ControlTarget StartMorph = new(ControlAction.StartLookMorph);
    private static readonly MidiMessage Fader = new("Morph fixture", MidiMessageKind.ControlChange, 0, 4, 0);
    private static readonly MidiMessage StartPad = new("Morph fixture", MidiMessageKind.Note, 0, 7, 37);

    [Fact]
    public void FaderBlendsSharedTargetsAndUsesTheNormalMacroAndDriverPaths()
    {
        var engine = new MixerEngine();
        var layer = engine.Project.Layers[0];
        var opacity = new ControlTarget(ControlAction.LayerOpacity, layer.Id);
        var macroId = engine.Project.Performance.Macros[0].Id;
        var macro = new ControlTarget(ControlAction.MacroValue, MacroId: macroId);
        Assert.True(engine.AssignDriver(opacity, macroId));
        var effect = engine.AddEffect(new(EffectScope.Master), EffectKind.Transform)!;
        var x = new ControlTarget(ControlAction.EffectParameter, EffectId: effect.Id, ParameterKey: "x");
        Assert.True(engine.AssignDriver(x, lfo: new(x, From: .8, To: .8)));
        engine.Execute(x, .2);
        var start = engine.CaptureLook("A", [macro, x, Master])!;
        engine.Execute(macro, 1);
        engine.Execute(x, .6);
        var end = engine.CaptureLook("B", [macro, x, Crossfade])!;
        engine.ResumeDriver(x);
        engine.Execute(Master, .33);
        engine.Execute(Crossfade, .7);
        engine.ClearHistory();
        Assert.Equal(LookMorphArmResult.Armed, engine.ArmLookMorph(start.Id, end.Id));
        Assert.Equal(new LookMorphSelection(start.Id, end.Id), engine.Project.Performance.LookMorphPair);
        Assert.False(engine.IsManual(x));
        Assert.Equal(.6, EffectParameters.Read(effect, "x"));
        Assert.Equal(2, engine.CurrentLookMorph!.Value.SharedTargets);
        Assert.True(engine.SetLookMorphPosition(.5));
        Assert.Equal(.4, EffectParameters.Read(effect, "x"), 8);
        Assert.True(engine.IsManual(x));
        Assert.Equal(.5, engine.SamplePerformance().Read(opacity, layer.Opacity));
        Assert.Equal(.33, engine.Project.MasterOpacity);
        Assert.Equal(.7, engine.Project.Show.Crossfade);
        Assert.True(engine.SetLookMorphPosition(1));
        Assert.Equal(.6, EffectParameters.Read(effect, "x"));
        Assert.True(engine.SetLookMorphPosition(0));
        Assert.Equal(.2, EffectParameters.Read(effect, "x"));
        Assert.Equal(1, engine.UndoCount);
    }

    [Fact]
    public void AutoMorphCountsFourElapsedBeatsAcrossTempoAndPhaseChangesAndUndoesAsOneEdit()
    {
        var time = new Clock();
        var engine = new MixerEngine(timeProvider: time);
        var (start, end) = CaptureMasterPair(engine);
        engine.Execute(Master, .35);
        engine.ArmLookMorph(start.Id, end.Id);
        engine.ClearHistory();
        time.Seconds = .25;
        Assert.True(engine.StartLookMorph());
        Assert.Equal(.2, engine.Project.MasterOpacity);
        time.Seconds = .75;
        engine.SamplePerformance();
        Assert.Equal(.2, engine.Project.MasterOpacity);
        engine.AdvancePerformance();
        Assert.Equal(.35, engine.Project.MasterOpacity, 8);
        Assert.Equal(0, engine.UndoCount);
        engine.SetTempo(60);
        engine.SynchronizeBeat();
        engine.TapTempo();
        time.Seconds = 1.75;
        engine.AdvancePerformance();
        Assert.Equal(.5, engine.Project.MasterOpacity, 8);
        Assert.True(engine.CurrentLookMorph!.Value.IsRunning);
        engine.Execute(Crossfade, .63);
        time.Seconds = 3.75;
        engine.AdvancePerformance();
        Assert.Equal(.8, engine.Project.MasterOpacity);
        Assert.False(engine.CurrentLookMorph!.Value.IsRunning);
        Assert.Equal(1, engine.UndoCount);
        Assert.True(engine.Undo());
        Assert.Equal(.35, engine.Project.MasterOpacity);
        Assert.Equal(.63, engine.Project.Show.Crossfade);
        Assert.True(engine.Redo());
        Assert.Equal(.8, engine.Project.MasterOpacity);
        Assert.False(engine.CurrentLookMorph!.Value.IsRunning);
    }

    [Fact]
    public void MidiPickupAndRangeUseTheMorphPositionAndCanTakeOverAutomation()
    {
        var time = new Clock();
        var engine = new MixerEngine(timeProvider: time);
        var (start, end) = CaptureMasterPair(engine);
        Assert.False(engine.Bind(Fader with { Kind = MidiMessageKind.Note }, Morph));
        Assert.False(engine.Bind(Fader, Morph with { Slot = 1 }));
        Assert.True(engine.Bind(Fader, Morph));
        engine.SetMidiPickup(true);
        engine.ApplyMidi(Fader);
        Assert.Equal(MidiInputState.Unavailable, engine.LastMidiFeedback!.State);
        engine.ArmLookMorph(start.Id, end.Id);
        engine.ApplyMidi(Fader);
        Assert.Equal(MidiInputState.Waiting, engine.LastMidiFeedback!.State);
        Assert.Equal(.8, engine.Project.MasterOpacity);
        engine.ApplyMidi(Fader with { Value = 127 });
        Assert.Equal(MidiInputState.Applied, engine.LastMidiFeedback!.State);
        engine.ApplyMidi(Fader);
        Assert.Equal(.2, engine.Project.MasterOpacity);
        engine.ApplyMidi(Fader with { Value = 64 });
        Assert.Equal(.2 + .6 * 64 / 127, engine.Project.MasterOpacity, 8);

        engine.StartLookMorph();
        time.Seconds = .9;
        engine.AdvancePerformance();
        engine.ApplyMidi(Fader with { Value = 40 });
        Assert.Equal(MidiInputState.Waiting, engine.LastMidiFeedback!.State);
        Assert.True(engine.CurrentLookMorph!.Value.IsRunning);
        time.Seconds = 1;
        engine.AdvancePerformance();
        engine.ApplyMidi(Fader with { Value = 70 });
        Assert.Equal(MidiInputState.Applied, engine.LastMidiFeedback!.State);
        Assert.False(engine.CurrentLookMorph!.Value.IsRunning);
        time.Seconds = 3;
        engine.AdvancePerformance();
        Assert.Equal(.2 + .6 * 70 / 127, engine.Project.MasterOpacity, 8);

        var binding = Assert.Single(engine.Project.MidiBindings);
        Assert.True(engine.EditMidiBinding(binding, .25, .75, inverted: true));
        engine.SetMidiPickup(false);
        engine.ApplyMidi(Fader);
        Assert.Equal(.75, engine.CurrentLookMorph!.Value.Position);
        var persisted = ProjectStorage.CreateSnapshot(engine.Project);
        engine.Load(persisted);
        Assert.Equal(.75, engine.CurrentLookMorph!.Value.Position, 8);
        Assert.Equal(Morph, Assert.Single(engine.Project.MidiBindings).Target);
        engine.ApplyMidi(Fader with { Value = 127 });
        Assert.Equal(MidiInputState.Applied, engine.LastMidiFeedback!.State);
        Assert.Equal(.25, engine.CurrentLookMorph!.Value.Position);
    }

    [Fact]
    public void InvalidPairsAreAtomicAndRemovedTargetsAndLooksNeverRearmThroughUndo()
    {
        var time = new Clock();
        var engine = new MixerEngine(timeProvider: time);
        var address = new EffectAddress(EffectScope.Master);
        var effect = engine.AddEffect(address, EffectKind.Brightness)!;
        var target = new ControlTarget(ControlAction.EffectParameter, EffectId: effect.Id);
        var start = engine.CaptureLook("A", [target])!;
        engine.Execute(target, .9);
        var end = engine.CaptureLook("B", [target])!;
        var unrelated = engine.CaptureLook("C", [Master])!;
        Assert.Equal(LookMorphArmResult.Armed, engine.ArmLookMorph(start.Id, end.Id));
        Assert.Equal(LookMorphArmResult.NoSharedTargets, engine.ArmLookMorph(start.Id, unrelated.Id));
        Assert.Equal(LookMorphArmResult.ChooseDifferentLooks, engine.ArmLookMorph(start.Id, start.Id));
        Assert.Equal(end.Id, engine.CurrentLookMorph!.Value.EndId);
        Assert.True(engine.StartLookMorph());
        engine.RemoveEffect(address, effect.Id);
        Assert.Equal(LookMorphArmResult.MissingTarget, engine.ArmLookMorph(start.Id, end.Id));
        Assert.Null(engine.CurrentLookMorph);
        var unavailable = new MixerEngine();
        unavailable.Load(ProjectStorage.CreateSnapshot(engine.Project));
        Assert.NotNull(unavailable.Project.Performance.LookMorphPair);
        Assert.Null(unavailable.CurrentLookMorph);
        Assert.True(engine.Undo());
        time.Seconds = 4;
        engine.AdvancePerformance();
        Assert.Equal(.5, effect.Amount);
        Assert.Null(engine.CurrentLookMorph);
        engine.ArmLookMorph(start.Id, end.Id);
        engine.RemoveLook(start.Id);
        Assert.Null(engine.CurrentLookMorph);
        Assert.Null(engine.Project.Performance.LookMorphPair);
        ProjectStorage.Validate(ProjectStorage.CreateSnapshot(engine.Project), engine.Limits);
        Assert.True(engine.Undo());
        Assert.Null(engine.CurrentLookMorph);
        Assert.Equal(new LookMorphSelection(start.Id, end.Id), engine.Project.Performance.LookMorphPair);
    }

    [Fact]
    public void StoppingAndDirectTakeoverHoldTheLastValuesAndStopAllClearsThePair()
    {
        var time = new Clock();
        var engine = new MixerEngine(timeProvider: time);
        var (start, end) = CaptureMasterPair(engine);
        engine.ArmLookMorph(start.Id, end.Id);
        engine.ClearHistory();
        engine.StartLookMorph();
        time.Seconds = 1;
        engine.AdvancePerformance();
        Assert.True(engine.StopLookMorph());
        Assert.Equal(1, engine.UndoCount);
        time.Seconds = 4;
        engine.AdvancePerformance();
        Assert.Equal(.5, engine.Project.MasterOpacity, 8);

        engine.StartLookMorph();
        engine.Execute(Master, .77);
        time.Seconds = 8;
        engine.AdvancePerformance();
        Assert.Equal(.77, engine.Project.MasterOpacity);
        Assert.False(engine.CurrentLookMorph!.Value.IsRunning);
        engine.StartLookMorph();
        engine.StopAll();
        Assert.Null(engine.CurrentLookMorph);
        Assert.Equal(new LookMorphSelection(start.Id, end.Id), engine.Project.Performance.LookMorphPair);
        time.Seconds = 12;
        engine.AdvancePerformance();
        Assert.Equal(.2, engine.Project.MasterOpacity);
    }

    [Fact]
    public void EffectResetInterruptsAutomationAndRecordingProtectsTheMacroFromMorphInput()
    {
        var time = new Clock();
        var engine = new MixerEngine(timeProvider: time);
        var effect = engine.AddEffect(new(EffectScope.Master), EffectKind.Brightness)!;
        var target = new ControlTarget(ControlAction.EffectParameter, EffectId: effect.Id);
        engine.Execute(target, .2);
        var start = engine.CaptureLook("A", [target])!;
        engine.Execute(target, .8);
        var end = engine.CaptureLook("B", [target])!;
        engine.ArmLookMorph(start.Id, end.Id);
        Assert.True(engine.StartLookMorph());
        Assert.True(engine.ResetEffect(effect.Id));
        time.Seconds = 4;
        engine.AdvancePerformance();
        Assert.Equal(EffectCatalog.Get(effect.Kind).Default, effect.Amount);
        Assert.False(engine.CurrentLookMorph!.Value.IsRunning);

        var macroId = engine.Project.Performance.Macros[0].Id;
        var macro = new ControlTarget(ControlAction.MacroValue, MacroId: macroId);
        var macroStart = engine.CaptureLook("Macro A", [macro])!;
        engine.Execute(macro, 1);
        var macroEnd = engine.CaptureLook("Macro B", [macro])!;
        engine.ArmLookMorph(macroStart.Id, macroEnd.Id);
        Assert.True(engine.StartLookMorph());
        Assert.True(engine.StartGestureRecording(macroId, 4));
        Assert.False(engine.CurrentLookMorph!.Value.IsRunning);
        Assert.False(engine.SetLookMorphPosition(.5));
        Assert.False(engine.StartLookMorph());
        Assert.Equal(0, engine.Project.Performance.Macros[0].Value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReopeningASavedPairRestoresItsPickupPositionAndLeavesAutomationStopped(bool portable)
    {
        var time = new Clock();
        var engine = new MixerEngine(timeProvider: time);
        var (start, end) = CaptureMasterPair(engine);
        Assert.True(engine.Bind(Fader, Morph));
        Assert.True(engine.Bind(StartPad, StartMorph));
        engine.SetMidiPickup(true);
        engine.ArmLookMorph(start.Id, end.Id);
        engine.StartLookMorph();
        time.Seconds = 1;
        engine.AdvancePerformance();
        Assert.True(engine.CurrentLookMorph!.Value.IsRunning);
        engine.Execute(Crossfade, .61);

        var directory = Directory.CreateTempSubdirectory();
        try
        {
            MixerProject restored;
            if (portable)
            {
                var path = Path.Combine(directory.FullName, "pair.mixpack");
                await SessionPackage.ExportAsync(path, engine.Project, engine.Limits);
                restored = (await SessionPackage.ImportAsync(path, Path.Combine(directory.FullName, "cache"), engine.Limits)).Project;
            }
            else
            {
                var path = Path.Combine(directory.FullName, "pair.mix.json");
                await ProjectStorage.SaveAsync(path, engine.Project);
                restored = await ProjectStorage.LoadAsync(path, engine.Limits);
            }

            var before = ProjectStorage.Serialize(restored);
            engine.Load(restored);
            Assert.Equal(before, ProjectStorage.Serialize(engine.Project));
            Assert.Equal(0, engine.UndoCount);
            Assert.Equal(new LookMorphSelection(start.Id, end.Id), engine.Project.Performance.LookMorphPair);
            Assert.Equal(.5, engine.CurrentLookMorph!.Value.Position, 8);
            Assert.False(engine.CurrentLookMorph!.Value.IsRunning);
            time.Seconds = 4;
            engine.AdvancePerformance();
            Assert.Equal(.5, engine.Project.MasterOpacity, 8);
            engine.ApplyMidi(Fader);
            Assert.Equal(MidiInputState.Waiting, engine.LastMidiFeedback!.State);
            Assert.Equal(.5, engine.Project.MasterOpacity, 8);
            engine.ApplyMidi(Fader with { Value = 64 });
            engine.ApplyMidi(Fader with { Value = 127 });
            Assert.Equal(.8, engine.Project.MasterOpacity);
            Assert.Equal(.61, engine.Project.Show.Crossfade);
            engine.ApplyMidi(StartPad);
            Assert.Equal(MidiInputState.Applied, engine.LastMidiFeedback!.State);
            Assert.True(engine.CurrentLookMorph!.Value.IsRunning);
            Assert.Equal(.2, engine.Project.MasterOpacity);
        }
        finally { directory.Delete(recursive: true); }
    }

    [Theory]
    [InlineData(MidiMessageKind.Note, 37, 0)]
    [InlineData(MidiMessageKind.ControlChange, 64, 63)]
    public void StartButtonIgnoresLearningAndHeldInputAndRunsForFourBeats(MidiMessageKind kind, int press, int release)
    {
        var time = new Clock();
        var engine = new MixerEngine(timeProvider: time);
        var (start, end) = CaptureMasterPair(engine);
        engine.ArmLookMorph(start.Id, end.Id);
        var down = StartPad with { Kind = kind, Value = press };
        var up = down with { Value = release };
        Assert.True(engine.Bind(down, StartMorph));
        engine.SetPerformanceLocked(true);

        engine.ApplyMidi(down);
        Assert.False(engine.CurrentLookMorph!.Value.IsRunning);
        Assert.Equal(.8, engine.Project.MasterOpacity);
        engine.ApplyMidi(up);
        engine.ApplyMidi(down);
        Assert.Equal(MidiInputState.Applied, engine.LastMidiFeedback!.State);
        Assert.Equal(.2, engine.Project.MasterOpacity);
        time.Seconds = 1;
        engine.AdvancePerformance();
        engine.ApplyMidi(down);
        Assert.Equal(.5, engine.Project.MasterOpacity, 8);
        engine.ApplyMidi(up);
        engine.ApplyMidi(down);
        Assert.Equal(MidiInputState.Unavailable, engine.LastMidiFeedback!.State);
        Assert.Equal(.5, engine.Project.MasterOpacity, 8);
        time.Seconds = 2;
        engine.AdvancePerformance();
        engine.ApplyMidi(down);
        Assert.Equal(.8, engine.Project.MasterOpacity);
        Assert.False(engine.CurrentLookMorph!.Value.IsRunning);
        engine.ApplyMidi(up);
        engine.ApplyMidi(down);
        Assert.True(engine.CurrentLookMorph!.Value.IsRunning);
    }

    [Fact]
    public void MidiStartRequiresAnAvailableSavedPairAndIsBlockedDuringGestureRecording()
    {
        var engine = new MixerEngine();
        var up = StartPad with { Value = 0 };
        var address = new EffectAddress(EffectScope.Master);
        var effect = engine.AddEffect(address, EffectKind.Brightness)!;
        var target = new ControlTarget(ControlAction.EffectParameter, EffectId: effect.Id);
        var start = engine.CaptureLook("A", [target])!;
        engine.Execute(target, .9);
        var end = engine.CaptureLook("B", [target])!;
        Assert.False(engine.Bind(StartPad, StartMorph with { Slot = 1 }));
        Assert.True(engine.Bind(StartPad, StartMorph));
        engine.ApplyMidi(up);
        engine.ApplyMidi(StartPad);
        Assert.Equal(MidiInputState.Unavailable, engine.LastMidiFeedback!.State);
        Assert.Null(engine.CurrentLookMorph);

        engine.ArmLookMorph(start.Id, end.Id);
        Assert.True(engine.StartGestureRecording(engine.Project.Performance.Macros[0].Id, 4));
        engine.ApplyMidi(up);
        engine.ApplyMidi(StartPad);
        Assert.Equal(MidiInputState.Unavailable, engine.LastMidiFeedback!.State);
        Assert.False(engine.CurrentLookMorph!.Value.IsRunning);
        Assert.Equal(.9, effect.Amount);
        engine.StopGesture();

        engine.RemoveEffect(address, effect.Id);
        engine.ApplyMidi(StartPad);
        Assert.Equal(MidiInputState.Unavailable, engine.LastMidiFeedback!.State);
        Assert.NotNull(engine.Project.Performance.LookMorphPair);
        Assert.Null(engine.CurrentLookMorph);
        Assert.True(engine.Undo());
        Assert.Null(engine.CurrentLookMorph);
        engine.ApplyMidi(up);
        engine.ApplyMidi(StartPad);
        Assert.Equal(MidiInputState.Applied, engine.LastMidiFeedback!.State);
        Assert.True(engine.CurrentLookMorph!.Value.IsRunning);
        Assert.Equal(.5, effect.Amount);
    }

    [Fact]
    public void UndoAndPerformanceLockRespectTheSavedPair()
    {
        var engine = new MixerEngine();
        var (start, end) = CaptureMasterPair(engine);
        engine.ArmLookMorph(start.Id, end.Id);
        engine.StartLookMorph();
        Assert.True(engine.RemoveLookMorphPair());
        Assert.Null(engine.Project.Performance.LookMorphPair);
        Assert.True(engine.Undo());
        Assert.Equal(new LookMorphSelection(start.Id, end.Id), engine.Project.Performance.LookMorphPair);
        Assert.False(engine.CurrentLookMorph!.Value.IsRunning);
        Assert.True(engine.Redo());
        Assert.Null(engine.CurrentLookMorph);
        Assert.True(engine.Undo());
        engine.SetPerformanceLocked(true);
        Assert.False(engine.RemoveLookMorphPair());
        Assert.Equal(LookMorphArmResult.Locked, engine.ArmLookMorph(end.Id, start.Id));
        Assert.True(engine.SetLookMorphPosition(.5));
    }

    [Fact]
    public void LegacySetsHaveNoImplicitPairAndMalformedCurrentPairsAreRejected()
    {
        var engine = new MixerEngine();
        var (start, end) = CaptureMasterPair(engine);
        var unrelated = engine.CaptureLook("Unrelated", [Crossfade])!;
        Assert.True(engine.Bind(Fader, Morph));
        var legacy = ProjectStorage.CreateSnapshot(engine.Project);
        legacy.Version = 24;
        engine.Load(legacy);
        Assert.Equal(MixerProject.CurrentVersion, engine.Project.Version);
        Assert.Equal(3, engine.Project.Performance.Looks.Length);
        Assert.Null(engine.CurrentLookMorph);
        Assert.Single(engine.Project.MidiBindings);
        foreach (var invalid in new LookMorphSelection[] { new(start.Id, start.Id), new(start.Id, Guid.Empty), new(end.Id, unrelated.Id) })
        {
            var invalidProject = ProjectStorage.CreateSnapshot(engine.Project);
            invalidProject.Performance.LookMorphPair = invalid;
            Assert.Throws<InvalidDataException>(() => engine.Load(invalidProject));
            Assert.Same(legacy, engine.Project);
        }
    }

    private static (LookSnapshot Start, LookSnapshot End) CaptureMasterPair(MixerEngine engine)
    {
        engine.Execute(Master, .2);
        var start = engine.CaptureLook("A", [Master])!;
        engine.Execute(Master, .8);
        return (start, engine.CaptureLook("B", [Master])!);
    }
}
