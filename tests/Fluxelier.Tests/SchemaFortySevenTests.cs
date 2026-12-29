using System.Collections.Immutable;
using Fluxelier.Core;
using Xunit;

namespace Fluxelier.Tests;

public sealed class SchemaFortySevenTests
{
    private static MixerProject SetWithEverythingNew()
    {
        var engine = new MixerEngine();
        var layer = engine.Project.Layers[0];
        engine.SetClip(layer.Id, 0, new() { Name = "Text", Kind = SourceKind.Generator, Source = GeneratorCatalog.Text,
            TitleGraphic = new("One line") { Font = "Arial", Light = true, Look = TitleLook.Outline, Motion = TitleMotion.Wave, Size = 2, X = .2, Y = -.1, Speed = .8 } });
        engine.SetClip(layer.Id, 1, new() { Name = "Color", Kind = SourceKind.Generator, Source = GeneratorCatalog.Color, Fill = new(0x2040C0, 0x101010, FillShape.Round) });
        var video = MediaResource.FromClip(new() { Name = "Video", Kind = SourceKind.Video, Source = "video.mp4" }) with { Proxy = new("copy.mov", 10, 10, 10, 10, FullSize: true) };
        engine.Project.Resources.Add(video);
        engine.PlaceResources([video.Id], layer.Id, 2);
        layer.Clips[2]!.Playback = new(0, 20);
        layer.Clips[2]!.CuePoints = new(1, 2, 3, 4, 5, 6, 7, 8);
        layer.TransitionStyle = TransitionStyle.Burn;
        Assert.True(engine.SetCrossfadeSettings(new(TransitionStyle.Mosaic, CrossfadeCurve.Cut, 2)));
        var effect = engine.AddEffect(new(EffectScope.Layer, layer.Id), EffectKind.Blur)!;
        var (mix, opacity) = (new ControlTarget(ControlAction.EffectMix, EffectId: effect.Id), new ControlTarget(ControlAction.LayerOpacity, layer.Id));
        Assert.True(engine.AssignDriver(mix, lfo: new(mix, Clock: ModulationClock.Sound, Band: SoundBand.Kick)));
        Assert.True(engine.AssignDriver(opacity, lfo: new(opacity, Band: SoundBand.Kick, Shape: ParameterDriver.Ramp)));
        engine.Project.MidiBindings.Add(new("Knobs", MidiMessageKind.ControlChange, 0, 7, new(ControlAction.MasterOpacity), Encoding: MidiEncoding.EndlessCentered));
        return ProjectStorage.CreateSnapshot(engine.Project);
    }

    [Fact]
    public void NewSettingsSurviveASavedSet()
    {
        var project = SetWithEverythingNew();
        ProjectStorage.Validate(project, new());
        var layer = project.Layers[0];
        Assert.Equal((TitleMotion.Wave, TitleLook.Outline, "Arial", 2d), (layer.Clips[0]!.TitleGraphic!.Motion, layer.Clips[0]!.TitleGraphic!.Look, layer.Clips[0]!.TitleGraphic!.Font, layer.Clips[0]!.TitleGraphic!.Size));
        Assert.Equal(FillShape.Round, layer.Clips[1]!.Fill!.Shape);
        Assert.Equal(8, layer.Clips[2]!.CuePoints!.Eight);
        Assert.Equal((TransitionStyle.Burn, new CrossfadeSettings(TransitionStyle.Mosaic, CrossfadeCurve.Cut, 2)), (layer.TransitionStyle, project.Show.Mix));
        Assert.Contains(project.Performance.Drivers, driver => driver is { Clock: ModulationClock.Sound, Band: SoundBand.Kick });
        Assert.Contains(project.Performance.Drivers, driver => driver.Shape is { Length: ParameterDriver.ShapePoints });
        Assert.Equal(MidiEncoding.EndlessCentered, project.MidiBindings.Single().Encoding);
        Assert.True(project.Resources.Single(resource => resource.Name == "Video").Proxy!.FullSize);
    }

    [Fact]
    public void OlderSetsCannotBringThem()
    {
        var project = SetWithEverythingNew();
        project.Version = 46;
        ProjectStorage.Validate(project, new());
        Assert.Equal(MixerProject.CurrentVersion, project.Version);
        var layer = project.Layers[0];
        Assert.Equal(new TitleGraphic("One line"), layer.Clips[0]!.TitleGraphic);
        Assert.Null(layer.Clips[1]!.Fill);
        Assert.Equal(new ClipCuePoints(1, 2, 3, 4), layer.Clips[2]!.CuePoints);
        Assert.Equal((TransitionStyle.Dissolve, CrossfadeSettings.Default), (layer.TransitionStyle, project.Show.Mix));
        var driver = Assert.Single(project.Performance.Drivers);
        Assert.Equal((ControlAction.LayerOpacity, SoundBand.Bass, (ImmutableArray<double>?)null), (driver.Target.Action, driver.Band, driver.Shape));
        Assert.Equal(MidiEncoding.Absolute, project.MidiBindings.Single().Encoding);
        Assert.False(project.Resources.Single(resource => resource.Name == "Video").Proxy!.FullSize);
    }
}
