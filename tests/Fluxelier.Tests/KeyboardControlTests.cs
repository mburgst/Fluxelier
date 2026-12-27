using Fluxelier.Core;
using Xunit;

namespace Fluxelier.Tests;

public sealed class KeyboardControlTests
{
    [Fact]
    public void AKeyIsLearnedLikeAPadAndKeepsItsModifiersApart()
    {
        var engine = new MixerEngine();
        var layer = engine.Project.Layers[0];
        for (var slot = 0; slot < 2; slot++) engine.SetClip(layer.Id, slot, new() { Name = "Clip " + slot, Source = "Aurora", Kind = SourceKind.Generator });
        var plain = KeyboardControl.Message(44, shift: false, control: false, alt: false, pressed: true);
        var shifted = KeyboardControl.Message(44, shift: true, control: false, alt: false, pressed: true);
        Assert.True(engine.Bind(plain, new(ControlAction.LaunchClip, layer.Id, 0)));
        Assert.True(engine.Bind(shifted, new(ControlAction.LaunchClip, layer.Id, 1)));
        Assert.Equal(2, engine.Project.MidiBindings.Count);

        engine.SetClipTrigger(layer.Id, [layer.Clips[1]!.Id], ClipTrigger.Hold);
        engine.ApplyMappedMidi(plain);
        Assert.Equal(0, layer.ActiveSlot);
        engine.ApplyMappedMidi(shifted);
        Assert.Equal(1, layer.ActiveSlot);
        engine.ApplyMappedMidi(shifted with { Value = 0 });
        Assert.Null(layer.ActiveClip);
        Assert.Equal("Ctrl+Alt+Shift+K", KeyboardControl.Describe(KeyboardControl.Message(54, true, true, true, true).Channel, "K"));
    }
}
