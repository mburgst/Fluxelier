using Fluxelier.Core;
using Fluxelier.Midi;
using Xunit;

namespace Fluxelier.Tests;

public sealed class StudioControllerTests
{
    [Theory]
    [InlineData("Launchpad", "Launchpad MK1")]
    [InlineData("Launchpad S 1", "Launchpad S")]
    [InlineData("Launchpad MK2 16", "Launchpad MK2")]
    [InlineData("MIDIIN2 (Launchpad Pro)", "Launchpad Pro MK1")]
    [InlineData("MIDIOUT2 (Launchpad Pro 2)", "Launchpad Pro MK1")]
    [InlineData("nanokontrol2 SLIDER/KNOB", "nanoKONTROL2")]
    [InlineData("KORG nanoKONTROL2", "nanoKONTROL2")]
    [InlineData("MIDI Mix 2", "MIDImix")]
    [InlineData("Akai Professional MIDIMIX", "MIDImix")]
    [InlineData("MidiFighter Twister 1", "Midi Fighter Twister")]
    [InlineData("MIDI Fighter Twister", "Midi Fighter Twister")]
    [InlineData("MIDI Mixer", null)]
    [InlineData("MIDIIN2 (MIDImix)", null)]
    [InlineData("Midi Fighter Twister 17", null)]
    [InlineData("Midi Fighter 3D", null)]
    [InlineData("MIDIIN3 (Launchpad Pro)", null)]
    [InlineData("MIDIOUT3 (Launchpad Pro)", null)]
    [InlineData("Launchpad Pro", null)]
    [InlineData("MIDIIN2 (Launchpad Pro MK3)", null)]
    [InlineData("Launchpad Mini", null)]
    [InlineData("Launchpad S clone", null)]
    [InlineData("Launchpad MK2 17", null)]
    [InlineData("nanoKONTROL2 Studio", null)]
    [InlineData("nanoKONTROL", null)]
    public void PortRecognitionDoesNotClaimOtherModelsOrTheMidiThroughPort(string device, string? name) =>
        Assert.Equal(name, ControllerProfile.For(device)?.Name);

    [Theory]
    [InlineData("Launchpad", 0, 119, 8, MidiMessageKind.Note)]
    [InlineData("Launchpad S", 0, 119, 8, MidiMessageKind.Note)]
    [InlineData("Launchpad MK2", 81, 18, 89, MidiMessageKind.Note)]
    [InlineData("MIDIIN2 (Launchpad Pro)", 81, 18, 89, MidiMessageKind.ControlChange)]
    public void GridAndSideButtonsFollowTheSelectedBankAndLayerCount(string device, int first, int last, int stop, MidiMessageKind side)
    {
        var engine = new MixerEngine();
        Assert.True(engine.AddClipBank());
        var project = engine.Project;
        var profile = Assert.IsType<LegacyLaunchpadProfile>(ControllerProfile.For(device));
        ControlTarget? Press(int number, MidiMessageKind kind = MidiMessageKind.Note, int value = 127, int channel = 0) =>
            profile.Resolve(new(device, kind, channel, number, value), project);
        Assert.Equal(new(ControlAction.LaunchClip, project.Layers[0].Id, 8), Press(first));
        Assert.Equal(new(ControlAction.LaunchClip, project.Layers[7].Id, 15), Press(last));
        Assert.Equal(new(ControlAction.StopLayer, project.Layers[0].Id), Press(stop, side));
        Assert.Null(Press(stop, side == MidiMessageKind.Note ? MidiMessageKind.ControlChange : MidiMessageKind.Note));
        Assert.Null(Press(first, value: 0));
        Assert.Null(Press(first, channel: 1));
        var all = profile.Leds(project).ToArray();
        Assert.Equal(74, all.Select(led => (led.Note, led.IsControl)).Distinct().Count());
        var targets = all.Select(led => Press(led.Note, led.IsControl ? MidiMessageKind.ControlChange : MidiMessageKind.Note)).ToArray();
        Assert.Equal(64, targets.Where(t => t?.Action == ControlAction.LaunchClip).Distinct().Count());
        Assert.Equal(8, targets.Where(t => t?.Action == ControlAction.StopLayer).Distinct().Count());
        var layer = project.Layers[0];
        engine.SetClip(layer.Id, 8, new() { Name = "Pulse", Kind = SourceKind.Generator, Source = "Rings", PadColor = 13 });
        PadLed Led(params QueuedLaunch[] queued) => profile.Leds(project, queued).Single(led => led.Note == first && !led.IsControl);
        var loaded = Led();
        var pending = Led(new QueuedLaunch(layer.Id, layer.Clips[8]!.Id, 1));
        Assert.NotEqual(loaded, pending);
        engine.Execute(Press(first)!);
        Assert.NotEqual(loaded, Led());
        Assert.NotEqual(pending, Led());
        engine.ToggleMute(layer.Id);
        Assert.Equal(loaded, Led());
        engine.RemoveLayer(project.Layers[7].Id);
        Assert.Null(Press(last));
        Assert.Equal(0, profile.Leds(project).Single(led => led.Note == last && !led.IsControl).Color);
    }

    [Theory]
    [InlineData("Launchpad S", 107)]
    [InlineData("Launchpad MK2", 107)]
    [InlineData("MIDIIN2 (Launchpad Pro)", 94)]
    [InlineData("MIDIIN2 (LPMiniMK3 MIDI)", 94)]
    [InlineData("LPX MIDI", 94)]
    [InlineData("MIDIOUT2 (LPProMK3 MIDI)", 94)]
    [InlineData("nanoKONTROL2", 59)]
    public void BankButtonsFireOnceAndRearmOnRelease(string device, int next)
    {
        var engine = new MixerEngine();
        Assert.True(engine.AddClipBank(false));
        Assert.True(engine.AddClipBank(false));
        void Send(int value)
        {
            var message = new MidiMessage(device, MidiMessageKind.ControlChange, 0, next, value);
            Assert.True(engine.ApplyMidi(message, ControllerProfile.ResolveAny(message, engine.Project)));
        }
        Send(127);
        Send(127);
        Assert.Equal(1, engine.Project.SlotBank);
        Send(0);
        Send(127);
        Assert.Equal(2, engine.Project.SlotBank);
    }

    [Fact]
    public void MidiMixSeparatesNotesFromFadersAndFollowsTheAvailableLayers()
    {
        var engine = new MixerEngine();
        var project = engine.Project;
        var profile = Assert.IsType<MidiMixProfile>(ControllerProfile.For("MIDImix"));
        ControlTarget? Cc(int cc, int channel = 0) => profile.Resolve(new(profile.Name, MidiMessageKind.ControlChange, channel, cc, 0), project);
        ControlTarget? Note(int number, int value = 127) => profile.Resolve(new(profile.Name, MidiMessageKind.Note, 0, number, value), project);
        int[] faders = [19, 23, 27, 31, 49, 53, 57, 61];
        for (var index = 0; index < 8; index++)
        {
            var id = project.Layers[index].Id;
            Assert.Equal(new(ControlAction.LayerOpacity, id), Cc(faders[index]));
            Assert.Equal(new(ControlAction.MacroValue, MacroId: project.Performance.Macros[index].Id), Cc(faders[index] - 3));
            Assert.Equal(new(ControlAction.MuteLayer, id), Note(index * 3 + 1));
            Assert.Equal(new(ControlAction.SoloLayer, id), Note(index * 3 + 2));
            Assert.Null(Note(index * 3 + 3));
            Assert.Null(Cc(faders[index] - 1));
            Assert.Null(Cc(faders[index] - 2));
        }
        Assert.Equal(new(ControlAction.MasterOpacity), Cc(62));
        Assert.Equal(new(ControlAction.PreviousBank), Note(25));
        Assert.Equal(new(ControlAction.NextBank), Note(26, 1));
        Assert.Null(Note(26, 0));
        Assert.Null(Cc(62, 1));
        engine.RemoveLayer(project.Layers[0].Id);
        Assert.Equal(new(ControlAction.LayerOpacity, project.Layers[0].Id), Cc(19));
        Assert.Null(Cc(61));
        Assert.Null(Note(23));
    }

    [Fact]
    public void TwisterSharesNumbersWithoutConfusingTurnsAndPushes()
    {
        var engine = new MixerEngine();
        var project = engine.Project;
        var profile = Assert.IsType<TwisterProfile>(ControllerProfile.For("Midi Fighter Twister"));
        ControlTarget? Control(int number, int channel = 0) => profile.Resolve(new(profile.Name, MidiMessageKind.ControlChange, channel, number, 0), project);
        for (var index = 0; index < 8; index++)
        {
            var id = project.Layers[index].Id;
            Assert.Equal(new(ControlAction.MacroValue, MacroId: project.Performance.Macros[index].Id), Control(index));
            Assert.Equal(new(ControlAction.LayerOpacity, id), Control(index + 8));
            Assert.Equal(new(ControlAction.SoloLayer, id), Control(index, 1));
            Assert.Equal(new(ControlAction.MuteLayer, id), Control(index + 8, 1));
        }
        Assert.Null(Control(0, 2));
        Assert.Null(Control(16));
        Assert.Null(profile.Resolve(new(profile.Name, MidiMessageKind.Note, 1, 0, 127), project));
        var button = new MidiMessage(profile.Name, MidiMessageKind.ControlChange, 1, 8, 127);
        void Send(int value) => Assert.True(engine.ApplyMidi(button with { Value = value }, Control(8, 1)));
        Send(127);
        Send(127);
        Assert.True(project.Layers[0].Muted);
        Send(0);
        Send(127);
        Assert.False(project.Layers[0].Muted);
    }

    [Theory]
    [InlineData("MIDImix", 19)]
    [InlineData("Midi Fighter Twister", 8)]
    public void ProgrammableLayoutsLeaveTheOutputClosedAndRespectPickupAndOverrides(string device, int number)
    {
        var engine = new MixerEngine();
        var profile = ControllerProfile.For(device)!;
        Assert.False(profile.SendsFeedback);
        Assert.Empty(profile.Leds(engine.Project));
        var fader = new MidiMessage(device, MidiMessageKind.ControlChange, 0, number, 0);
        void Send(int value)
        {
            var message = fader with { Value = value };
            Assert.True(engine.ApplyMidi(message, ControllerProfile.ResolveAny(message, engine.Project)));
        }
        engine.SetMidiPickup(true);
        var history = engine.UndoCount;
        Send(0);
        Assert.Equal(MidiInputState.Waiting, engine.LastMidiFeedback!.State);
        Assert.Equal(history, engine.UndoCount);
        Send(127);
        Send(64);
        Assert.Equal(64 / 127d, engine.Project.Layers[0].Opacity, 8);
        Assert.True(engine.Bind(fader, new(ControlAction.MasterOpacity)));
        Send(127);
        Send(90);
        Assert.Equal(90 / 127d, engine.Project.MasterOpacity, 8);
        Assert.Equal(64 / 127d, engine.Project.Layers[0].Opacity, 8);
    }

    [Fact]
    public void KorgIsInputOnlyAndSharesPickupAndLearnedOverrides()
    {
        var engine = new MixerEngine();
        var layer = engine.Project.Layers[0];
        var profile = Assert.IsType<NanoKontrolProfile>(ControllerProfile.For("nanoKONTROL2"));
        Assert.False(profile.SendsFeedback);
        Assert.Empty(profile.Leds(engine.Project));
        var fader = new MidiMessage(profile.Name, MidiMessageKind.ControlChange, 0, 0, 0);
        ControlTarget? Resolve(MidiMessage m) => ControllerProfile.ResolveAny(m, engine.Project);
        void Send(int number, int value)
        {
            var m = fader with { Number = number, Value = value };
            Assert.True(engine.ApplyMidi(m, Resolve(m)));
        }
        Assert.Null(Resolve(fader with { Channel = 1 }));
        Assert.Null(Resolve(fader with { Kind = MidiMessageKind.Note }));
        Assert.Null(Resolve(fader with { Number = 64 }));
        Assert.Equal(engine.Project.Performance.Macros[7].Id, Resolve(fader with { Number = 23 })!.MacroId);
        engine.SetMidiPickup(true);
        var history = engine.UndoCount;
        Send(0, 0);
        Assert.Equal(MidiInputState.Waiting, engine.LastMidiFeedback!.State);
        Assert.Equal(1, layer.Opacity);
        Assert.Equal(history, engine.UndoCount);
        Send(0, 127);
        Send(0, 68);
        Assert.Equal(68 / 127d, layer.Opacity, 8);
        engine.ResetMidiInput();
        Send(0, 0);
        Assert.Equal(MidiInputState.Waiting, engine.LastMidiFeedback!.State);
        Send(32, 127);
        Send(32, 127);
        Assert.True(layer.Solo);
        Send(32, 0);
        Send(32, 127);
        Assert.False(layer.Solo);
        Send(48, 127);
        Assert.True(layer.Muted);
        Assert.True(engine.Bind(fader, new(ControlAction.MasterOpacity)));
        Send(0, 127);
        Send(0, 80);
        Assert.Equal(80 / 127d, engine.Project.MasterOpacity, 8);
        Assert.Equal(68 / 127d, layer.Opacity, 8);
    }
}
