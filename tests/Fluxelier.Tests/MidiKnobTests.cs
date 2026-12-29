using Fluxelier.Core;
using Fluxelier.Midi;
using Xunit;

namespace Fluxelier.Tests;

public sealed class MidiKnobTests
{
    private static MidiMessage Knob(int value, int number = 21) => new("Controller", MidiMessageKind.ControlChange, 0, number, value);

    [Theory]
    [InlineData(MidiEncoding.Endless, 1, 1)]
    [InlineData(MidiEncoding.Endless, 127, -1)]
    [InlineData(MidiEncoding.Endless, 65, -1)]
    [InlineData(MidiEncoding.Endless, 3, 3)]
    [InlineData(MidiEncoding.Endless, 64, 0)]
    [InlineData(MidiEncoding.EndlessCentered, 65, 1)]
    [InlineData(MidiEncoding.EndlessCentered, 62, -2)]
    [InlineData(MidiEncoding.EndlessCentered, 64, 0)]
    [InlineData(MidiEncoding.EndlessCentered, 1, 1)]
    [InlineData(MidiEncoding.EndlessCentered, 127, -1)]
    public void AnEndlessKnobSendsSteps(MidiEncoding encoding, int value, int steps) => Assert.Equal(steps, MidiSteps.Read(encoding, value));

    [Theory]
    [InlineData(new[] { 1, 1, 1, 2, 1 }, MidiEncoding.Endless)]
    [InlineData(new[] { 127, 127, 126, 127, 127 }, MidiEncoding.Endless)]
    [InlineData(new[] { 1, 1, 65, 65, 65 }, MidiEncoding.Endless)]
    [InlineData(new[] { 65, 65, 65, 63, 63 }, MidiEncoding.EndlessCentered)]
    [InlineData(new[] { 63, 63, 63, 63, 63 }, MidiEncoding.EndlessCentered)]
    [InlineData(new[] { 1, 2, 3, 4, 5 }, MidiEncoding.Absolute)]
    [InlineData(new[] { 66, 65, 64 }, MidiEncoding.Absolute)]
    [InlineData(new[] { 40 }, MidiEncoding.Absolute)]
    public void TheFirstValuesTellWhatKindOfKnobItIs(int[] values, MidiEncoding expected)
    {
        var detector = new EndlessKnobDetector();
        for (var index = 0; index < values.Length - 1; index++) Assert.Null(detector.Add(values[index]));
        Assert.Equal(expected, detector.Add(values[^1]));
    }

    [Fact]
    public void ALearnedEndlessKnobMovesItsTargetWithoutAJump()
    {
        var engine = new MixerEngine();
        var target = new ControlTarget(ControlAction.MasterOpacity);
        engine.Execute(target, .5);
        engine.SetMidiPickup(true);
        Assert.True(engine.Bind(Knob(1), target));
        for (var turn = 0; turn < 3; turn++)
        {
            Assert.True(engine.ApplyMappedMidi(Knob(1)));
            Assert.Equal(.5, engine.Project.MasterOpacity);
        }
        engine.ApplyMappedMidi(Knob(1));
        Assert.Equal(MidiEncoding.Endless, engine.Project.MidiBindings.Single().Encoding);
        Assert.Equal(.5 + 1 / 128d, engine.Project.MasterOpacity, 9);
        engine.ApplyMappedMidi(Knob(127));
        engine.ApplyMappedMidi(Knob(124));
        Assert.Equal(.5 - 4 / 128d, engine.Project.MasterOpacity, 9);
        Assert.Equal(MidiInputState.Applied, engine.LastMidiFeedback!.State);

        // A range and a turned direction also work with steps.
        Assert.True(engine.EditMidiBinding(engine.Project.MidiBindings.Single(), .4, .6, true));
        for (var turn = 0; turn < 40; turn++) engine.ApplyMappedMidi(Knob(1));
        Assert.Equal(.4, engine.Project.MasterOpacity, 9);
        Assert.Equal(MidiEncoding.Endless, ProjectStorage.CreateSnapshot(engine.Project).MidiBindings.Single().Encoding);
        Assert.False(engine.EditMidiBinding(engine.Project.MidiBindings.Single(), 0, 1, false, (MidiEncoding)9));
    }

    [Fact]
    public void ChoosingAnEncodingEndsPendingKnobDetection()
    {
        var engine = new MixerEngine();
        var target = new ControlTarget(ControlAction.MasterOpacity);
        engine.Execute(target, .5);
        Assert.True(engine.Bind(Knob(1), target));
        Assert.True(engine.ApplyMappedMidi(Knob(1)));
        Assert.Equal(.5, engine.Project.MasterOpacity);

        Assert.True(engine.EditMidiBinding(Assert.Single(engine.Project.MidiBindings), 0, 1, false, MidiEncoding.EndlessCentered));
        // 65 means up in the chosen mode and down if the original detection continues.
        Assert.True(engine.ApplyMappedMidi(Knob(65)));
        Assert.Equal(.5 + 1 / 128d, engine.Project.MasterOpacity, 9);
        Assert.True(engine.ApplyMappedMidi(Knob(65)));
        Assert.True(engine.ApplyMappedMidi(Knob(65)));
        Assert.Equal(MidiEncoding.EndlessCentered, Assert.Single(engine.Project.MidiBindings).Encoding);
        Assert.Equal(.5 + 3 / 128d, engine.Project.MasterOpacity, 9);
    }

    [Fact]
    public void ANormalKnobWorksFromItsSecondValue()
    {
        var engine = new MixerEngine();
        var target = new ControlTarget(ControlAction.MasterOpacity);
        Assert.True(engine.Bind(Knob(90), target));
        engine.ApplyMappedMidi(Knob(91));
        Assert.Equal(91 / 127d, engine.Project.MasterOpacity, 9);
        Assert.Equal(MidiEncoding.Absolute, engine.Project.MidiBindings.Single().Encoding);
    }

    [Fact]
    public async Task MappingsMoveToAnotherSetByTheirPlace()
    {
        var first = new MixerEngine();
        var clip = new ClipDefinition { Name = "Clip", Kind = SourceKind.Generator, Source = "Rings" };
        first.SetClip(first.Project.Layers[2].Id, 1, clip);
        var onClip = first.AddEffect(new(EffectScope.Clip, first.Project.Layers[2].Id, clip.Id), EffectKind.Bloom)!;
        var onMaster = first.AddEffect(new(EffectScope.Master), EffectKind.Blur)!;
        var onGroup = first.AddEffect(new(EffectScope.Group, GroupId: first.Project.Show.B.Id), EffectKind.Invert)!;
        var targets = new ControlTarget[]
        {
            new(ControlAction.LayerOpacity, first.Project.Layers[3].Id), new(ControlAction.LaunchClip, first.Project.Layers[2].Id, 1),
            new(ControlAction.EffectParameter, EffectId: onClip.Id, ParameterKey: "radius"), new(ControlAction.EffectMix, EffectId: onMaster.Id),
            new(ControlAction.EffectEnabled, EffectId: onGroup.Id), new(ControlAction.MacroValue, MacroId: first.Project.Performance.Macros[4].Id),
            new(ControlAction.LaunchColumn, Slot: 5), new(ControlAction.SelectedClipCuePoint, Slot: 6)
        };
        for (var index = 0; index < targets.Length; index++) Assert.True(first.Bind(Knob(1, index), targets[index]));
        Assert.True(first.EditMidiBinding(first.Project.MidiBindings[0], .25, .75, true, MidiEncoding.EndlessCentered));

        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + MidiMappingFile.Extension);
        try
        {
            await MidiMappingFile.From(first.Project).SaveAsync(path);
            var second = new MixerEngine();
            second.SetClip(second.Project.Layers[2].Id, 1, clip with { Id = Guid.NewGuid() });
            // The same effect stands at another place of its chain here, and the one of the group is missing.
            second.AddEffect(new(EffectScope.Master), EffectKind.Invert);
            var blur = second.AddEffect(new(EffectScope.Master), EffectKind.Blur)!;
            second.Bind(Knob(1, 0), new(ControlAction.MasterOpacity));
            second.ClearHistory();
            Assert.Equal((7, 1), second.ImportMidiMappings(await MidiMappingFile.LoadAsync(path)));
            Assert.Equal(1, second.UndoCount);
            var bindings = second.Project.MidiBindings.ToDictionary(binding => binding.Number);
            Assert.Equal(new("Controller", MidiMessageKind.ControlChange, 0, 0, new(ControlAction.LayerOpacity, second.Project.Layers[3].Id), .25, .75, true, MidiEncoding.EndlessCentered), bindings[0]);
            Assert.Equal((second.Project.Layers[2].Id, 1), (bindings[1].Target.LayerId!.Value, bindings[1].Target.Slot));
            Assert.Equal(new(ControlAction.EffectParameter, EffectId: second.Project.Layers[2].Clips[1]!.Effects.Single().Id, ParameterKey: "radius"), bindings[2].Target);
            Assert.Equal(blur.Id, bindings[3].Target.EffectId);
            Assert.Equal(second.Project.Performance.Macros[4].Id, bindings[5].Target.MacroId);
            Assert.False(bindings.ContainsKey(4));
            ProjectStorage.Validate(ProjectStorage.CreateSnapshot(second.Project), second.Limits);
            Assert.True(second.Undo());
            Assert.Equal(ControlAction.MasterOpacity, second.Project.MidiBindings.Single().Target.Action);
            second.SetPerformanceLocked(true);
            Assert.Null(second.ImportMidiMappings(await MidiMappingFile.LoadAsync(path)));
            await File.WriteAllTextAsync(path, "{\"Version\":1}");
            await Assert.ThrowsAsync<InvalidDataException>(() => MidiMappingFile.LoadAsync(path));
        }
        finally { File.Delete(path); }
    }
}

public sealed class ControllerProfileTests
{
    [Theory]
    [InlineData("APC mini mk2", "APC mini mk2")]
    [InlineData("APC MINI", "APC mini")]
    [InlineData("APC40 mkII", "APC40 mkII")]
    [InlineData("MIDIIN2 (LPMiniMK3 MIDI)", "Launchpad Mini MK3")]
    [InlineData("LPX MIDI", "Launchpad X")]
    [InlineData("MIDIOUT2 (LPProMK3 MIDI)", "Launchpad Pro MK3")]
    [InlineData("LPD8", null)]
    public void DevicesAreKnownByTheirPortName(string port, string? expected) => Assert.Equal(expected, ControllerProfile.For(port)?.Name);

    [Fact]
    public void EveryPadOfEachControllerLaunchesTheClipThatItsLightShows()
    {
        var engine = new MixerEngine();
        foreach (var layer in engine.Project.Layers)
            for (var slot = 0; slot < 8; slot++)
                engine.SetClip(layer.Id, slot, new() { Name = $"{slot}", Kind = SourceKind.Generator, Source = "Rings", PadColor = PadColors.Choices[slot % PadColors.Choices.Count].Midi });
        foreach (var (port, columns, rows) in new[] { ("APC mini mk2", 8, 8), ("APC MINI", 8, 8), ("APC40 mkII", 8, 5), ("MIDIIN2 (LPX MIDI)", 8, 8) })
        {
            var profile = ControllerProfile.For(port)!;
            var seen = new HashSet<ControlTarget>();
            foreach (var note in profile.Leds(engine.Project).Where(led => !led.IsControl).Select(led => led.Note))
            {
                var target = profile.Resolve(new(port, MidiMessageKind.Note, 0, note, 100), engine.Project)!;
                Assert.Equal(ControlAction.LaunchClip, target.Action);
                Assert.True(seen.Add(target));
                engine.StopAll();
                var quiet = profile.Leds(engine.Project).Single(led => led.Note == note && !led.IsControl);
                engine.Execute(target);
                Assert.NotEqual(quiet, profile.Leds(engine.Project).Single(led => led.Note == note && !led.IsControl));
            }
            Assert.Equal(columns * rows, seen.Count);
            Assert.All(profile.Leds(engine.Project), led => Assert.True(led.Note is >= 0 and <= 127 && led.Color is >= 0 and <= 127 && led.Channel is >= 0 and <= 15));
            Assert.All(profile.Greeting.Concat(profile.Farewell), data => Assert.True(data[^1] == 0xF7 && data[..^1].All(part => part < 0x80)));
            Assert.Null(profile.Resolve(new(port, MidiMessageKind.Note, 0, profile.Leds(engine.Project).First().Note, 0), engine.Project));
        }
    }

    [Fact]
    public void TheLaunchpadShowsTheMatrixAsOnTheScreen()
    {
        var engine = new MixerEngine();
        var profile = ControllerProfile.For("MIDIIN2 (LPMiniMK3 MIDI)")!;
        var layers = engine.Project.Layers;
        engine.SetClip(layers[0].Id, 0, new() { Name = "First", Kind = SourceKind.Generator, Source = "Rings", PadColor = 13 });
        MidiMessage Press(int note, MidiMessageKind kind = MidiMessageKind.Note) => new("MIDIIN2 (LPMiniMK3 MIDI)", kind, 0, note, 127);
        Assert.Equal(new(ControlAction.LaunchClip, layers[0].Id, 0), profile.Resolve(Press(81), engine.Project));
        Assert.Equal(new(ControlAction.StopLayer, layers[0].Id), profile.Resolve(Press(89, MidiMessageKind.ControlChange), engine.Project));
        Assert.Equal(new(ControlAction.StopLayer, layers[7].Id), profile.Resolve(Press(19, MidiMessageKind.ControlChange), engine.Project));
        Assert.Equal(new(ControlAction.NextBank), profile.Resolve(Press(94, MidiMessageKind.ControlChange), engine.Project));
        Assert.Null(profile.Resolve(Press(95, MidiMessageKind.ControlChange), engine.Project));
        PadLed Light(int note, bool control = false) => profile.Leds(engine.Project).Single(led => led.Note == note && led.IsControl == control);
        Assert.Equal((0, 15), (Light(81).Channel, Light(81).Color));
        engine.Execute(new(ControlAction.LaunchClip, layers[0].Id));
        Assert.Equal((2, 13), (Light(81).Channel, Light(81).Color));
        Assert.NotEqual(0, Light(89, control: true).Color);
        engine.ToggleMute(layers[0].Id);
        Assert.Equal(0, Light(81).Channel);
        // Windows shows two ports. Only the second one reaches the pads.
        string[] ports = ["LPMiniMK3 MIDI", "MIDIOUT2 (LPMiniMK3 MIDI)"];
        Assert.False(profile.Prefers(ports[0], ports));
        Assert.True(profile.Prefers(ports[1], ports));
        Assert.True(profile.Prefers("LPMiniMK3 MIDI", ["LPMiniMK3 MIDI"]));
    }

    [Fact]
    public void TheFadersOfTheApc40MixLayersMasterAndGroups()
    {
        var engine = new MixerEngine();
        var profile = ControllerProfile.For("APC40 mkII")!;
        ControlTarget? Move(int number, int channel = 0) => profile.Resolve(new("APC40 mkII", MidiMessageKind.ControlChange, channel, number, 64), engine.Project);
        Assert.Equal(new(ControlAction.LayerOpacity, engine.Project.Layers[3].Id), Move(7, 3));
        Assert.Equal(new(ControlAction.MasterOpacity), Move(14));
        Assert.Equal(new(ControlAction.Crossfade), Move(15));
        Assert.Equal(engine.Project.Performance.Macros[2].Id, Move(50)!.MacroId);
        Assert.Null(Move(13));
        Assert.Equal(new(ControlAction.LaunchColumn, Slot: 2), profile.Resolve(new("APC40 mkII", MidiMessageKind.Note, 0, 0x54, 127), engine.Project));
        Assert.Equal(new(ControlAction.StopLayer, engine.Project.Layers[5].Id), profile.Resolve(new("APC40 mkII", MidiMessageKind.Note, 5, 0x34, 127), engine.Project));
    }
}
