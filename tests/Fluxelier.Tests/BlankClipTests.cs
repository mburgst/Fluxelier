using Fluxelier.Core;
using Xunit;

namespace Fluxelier.Tests;

public sealed class BlankClipTests
{
    private static ClipDefinition Blank() => new()
    {
        Name = "Reveal backdrop", Source = GeneratorCatalog.Blank, Kind = SourceKind.Generator
    };

    [Fact]
    public void BlankIsALaunchableToolWithItsOwnSourceAndStableCueTarget()
    {
        var engine = new MixerEngine();
        var layer = engine.Project.Layers[0];
        var blank = Blank();
        Assert.Contains(blank.Source, GeneratorCatalog.Names);
        Assert.DoesNotContain(blank.Source, GeneratorCatalog.StarterNames);
        Assert.DoesNotContain(blank.Source, DisplacementMap.Generators);
        Assert.False(GeneratorCatalog.IsPicture(blank.Source));
        Assert.False(GeneratorLook.CanCapture(blank));
        Assert.Equal("BLANK", ClipPresentation.TypeLabel(blank));

        engine.SetClip(layer.Id, 0, new() { Kind = SourceKind.Generator, Source = "Prism" });
        engine.SetClip(layer.Id, 1, blank);
        var cue = new ShowCue(Guid.NewGuid(), "Reveal", "", [new(layer.Id, blank.Id)]);
        Assert.True(engine.SaveCue(cue));
        Assert.True(engine.MoveClips(layer.Id, [blank.Id], layer.Id, 4).Success);
        Assert.True(engine.SetLayerTransition(layer.Id, 1));
        var copy = ProjectStorage.CreateSnapshot(engine.Project);
        ProjectStorage.Validate(copy, engine.Limits);
        engine.Load(copy);
        var restored = engine.Project.Layers[0];
        engine.Execute(new(ControlAction.LaunchClip, restored.Id, 0));
        Assert.True(engine.PrepareCue(cue.Id));
        Assert.True(engine.GoCue());
        Assert.Equal(blank.Id, restored.ActiveClip?.Id);
        Assert.True(GeneratorCatalog.IsBlank(restored.ActiveClip!));
        Assert.Same(restored.Clips[0], restored.Transition?.Clip);
        Assert.False(restored.Muted);
        Assert.Equal(1, restored.Opacity);
    }

    [Fact]
    public void EmptyAndProtectedSlotsKeepPlayingUntilAColumnActuallyTargetsBlank()
    {
        var engine = new MixerEngine();
        var layer = engine.Project.Layers[0];
        var blank = Blank();
        engine.SetClip(layer.Id, 0, new() { Kind = SourceKind.Generator, Source = "Prism" });
        engine.SetClip(layer.Id, 1, blank);
        engine.LaunchColumn(0);
        engine.LaunchColumn(2);
        Assert.Same(layer.Clips[0], layer.ActiveClip);
        Assert.True(engine.SetClipColumnProtection(layer.Id, [blank.Id], true));
        engine.LaunchColumn(1);
        Assert.Same(layer.Clips[0], layer.ActiveClip);
        Assert.True(engine.SetClipColumnProtection(layer.Id, [blank.Id], false));
        engine.LaunchColumn(1);
        Assert.Same(layer.Clips[1], layer.ActiveClip);
    }
}
