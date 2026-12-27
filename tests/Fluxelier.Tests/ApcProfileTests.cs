using Fluxelier.Core;
using Fluxelier.Midi;
using Xunit;

namespace Fluxelier.Tests;

public class ApcProfileTests
{
    [Theory]
    [InlineData(0, 0, 56)]
    [InlineData(7, 0, 63)]
    [InlineData(0, 7, 0)]
    [InlineData(7, 7, 7)]
    public void PadCoordinatesMatchHardware(int layer, int slot, int note)
    {
        Assert.Equal(note, ApcMiniProfile.NoteFor(layer, slot));
        var engine = new MixerEngine();
        var target = ControllerProfile.ApcMini.Resolve(new("APC mini mk2", MidiMessageKind.Note, 0, note, 127), engine.Project);
        Assert.Equal(new(ControlAction.LaunchClip, engine.Project.Layers[layer].Id, slot), target);
    }

    [Fact]
    public void AllEightFadersAndMasterResolveSeparately()
    {
        var engine = new MixerEngine();
        for (var i = 0; i < 8; i++)
            Assert.Equal(new(ControlAction.LayerOpacity, engine.Project.Layers[i].Id),
                ControllerProfile.ApcMini.Resolve(new("APC mini mk2", MidiMessageKind.ControlChange, 0, 48+i, 50), engine.Project));
        Assert.Equal(new(ControlAction.MasterOpacity), ControllerProfile.ApcMini.Resolve(new("APC mini mk2", MidiMessageKind.ControlChange, 0, 56, 50), engine.Project));
    }

    [Fact]
    public void LedStateUsesClipColorAndBrightnessAndClearsRemovedLayers()
    {
        var engine = new MixerEngine(); engine.SeedDemo();
        var first = ControllerProfile.ApcMini.Leds(engine.Project).Single(l => l.Note == 56);
        Assert.Equal(6, first.Channel);
        Assert.Equal(engine.Project.Layers[0].Clips[0]!.PadColor, first.Color);
        engine.Execute(new(ControlAction.Blackout));
        Assert.Equal(0, ControllerProfile.ApcMini.Leds(engine.Project).Single(l => l.Note == 56).Channel);
        engine.RemoveLayer(engine.Project.Layers[7].Id);
        Assert.All(ControllerProfile.ApcMini.Leds(engine.Project).Where(l => l.Note % 8 == 7), l => Assert.Equal(0, l.Color));
    }

    [Fact]
    public void OtherControllersAndNoteOffDoNotTriggerApcProfile()
    {
        var engine = new MixerEngine();
        Assert.Null(ControllerProfile.ApcMini.Resolve(new("LPD8 MK2", MidiMessageKind.Note, 0, 56, 127), engine.Project));
        Assert.Null(ControllerProfile.ApcMini.Resolve(new("APC mini mk2", MidiMessageKind.Note, 0, 56, 0), engine.Project));
        Assert.Null(ControllerProfile.ApcMini.Resolve(new("APC mini mk2", MidiMessageKind.ControlChange, 9, 48, 80), engine.Project));
    }
}
