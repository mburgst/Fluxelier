using Fluxelier.Core;
using Fluxelier.Media;
using Xunit;

namespace Fluxelier.Tests;

public sealed class EffectColorMaskTests
{
    [Theory]
    [InlineData("#0f8","#00FF88")]
    [InlineData(" A1b2C3 ","#A1B2C3")]
    [InlineData("000","#000000")]
    public void ColorParsingUsesOpaqueRgb(string input,string expected)
    { Assert.True(RgbColor.TryParse(input,out var color)); Assert.Equal(expected,color.Hex); }
    [Theory]
    [InlineData("")] [InlineData("#1234")] [InlineData("#11223344")] [InlineData("#zzzzzz")] [InlineData("00 000")]
    public void BadColorTextIsRejected(string input) => Assert.False(RgbColor.TryParse(input,out _));

    [Fact]
    public void HueSaturationAndBrightnessReturnTheSameColor()
    {
        for (var red = 0; red < 256; red += 15)
            for (var green = 0; green < 256; green += 17)
                for (var blue = 0; blue < 256; blue += 51)
                {
                    var color = new RgbColor((byte)red, (byte)green, (byte)blue);
                    var (hue, saturation, brightness) = color.ToHsv();
                    Assert.Equal(color, RgbColor.FromHsv(hue, saturation, brightness));
                }
        Assert.Equal(new RgbColor(255, 0, 0), RgbColor.FromHsv(1, 1, 1));
    }

    [Fact]
    public void EveryColorFieldNamesThreeParametersOfItsEffect()
    {
        foreach (var kind in Enum.GetValues<EffectKind>().Where(kind => kind != EffectKind.IsfFilter))
        {
            var effect = EffectCatalog.Create(kind);
            var keys = EffectParameters.For(effect).Select(parameter => parameter.Key).ToHashSet();
            Assert.All(EffectColors.For(effect), field => Assert.All([field.Red, field.Green, field.Blue], key => Assert.Contains(key, keys)));
            // A color without its field would only offer three separate sliders.
            Assert.Equal(keys.Count(key => key == "red" || key.EndsWith("Red", StringComparison.Ordinal) && key != "monoRed"), EffectColors.For(effect).Count);
        }
    }

    [Fact]
    public void ColorEditIsAtomicAndUndoPreservesOtherLiveValues()
    {
        var e = new MixerEngine(); e.SeedDemo(); var layer = e.Project.Layers[0];
        e.Execute(new(ControlAction.LaunchClip,layer.Id)); e.Execute(new(ControlAction.PauseLayer,layer.Id)); var revision = layer.PlaybackRevision;
        var fx = e.AddEffect(new(EffectScope.Layer,layer.Id),EffectKind.ChromaKey)!;
        var binding = new ControlTarget(ControlAction.EffectParameter,EffectId:fx.Id,ParameterKey:"red");
        e.Bind(new("Fixture",MidiMessageKind.ControlChange,0,1,0),binding); e.SetMidiPickup(true);
        e.ClearHistory(); var events = 0; e.Changed += _ => events++;
        var key = Assert.Single(EffectColors.For(fx));
        Assert.True(e.SetEffectColor(fx.Id,key,new(100,120,140))); Assert.Equal(1,e.UndoCount); Assert.Equal(1,events);
        e.Execute(new(ControlAction.EffectParameter,EffectId:fx.Id,ParameterKey:"softness"),.8);
        e.Execute(new(ControlAction.MasterOpacity),.4);
        e.Undo(); Assert.Equal(new(0,255,0),RgbColor.FromEffect(fx,key)); Assert.Equal(.8,fx.Parameter("softness")); Assert.Equal(.4,e.Project.MasterOpacity);
        Assert.Equal(revision,layer.PlaybackRevision); Assert.True(layer.Paused);
        e.StopAll(); e.Redo(); Assert.Null(layer.ActiveClip); Assert.Equal(new(100,120,140),RgbColor.FromEffect(fx,key));
        e.ClearHistory(); events = 0; Assert.True(e.SetEffectColor(fx.Id,key,new(100,120,140))); Assert.Equal(0,events); Assert.Equal(0,e.UndoCount);
        e.ApplyMappedMidi(new("Fixture",MidiMessageKind.ControlChange,0,1,0)); Assert.Equal(MidiInputState.Waiting,e.LastMidiFeedback!.State);
        Assert.Equal(100/255d,fx.Parameter("red"));
        Assert.False(e.SetEffectColor(Guid.NewGuid(),key,new()));
    }

    [Fact]
    public async Task ColorReplaceColorsAreIndependentAndPersistWithNamedParameters()
    {
        var engine = new MixerEngine();
        var effect = engine.AddEffect(new(EffectScope.Master), EffectKind.ColorReplace)!;
        var picked = new RgbColor(34, 128, 222);
        var replacement = new RgbColor(244, 80, 14);
        var (source, target) = (EffectColors.For(effect)[0], EffectColors.For(effect)[1]);
        Assert.False(engine.SetEffectColor(effect.Id, source with { Red = "softness" }, picked));
        Assert.True(engine.SetEffectColor(effect.Id, target, replacement));
        engine.ClearHistory();

        Assert.True(engine.SetEffectColor(effect.Id, source, picked));
        Assert.Equal(1, engine.UndoCount);
        engine.Execute(new(ControlAction.EffectParameter, EffectId: effect.Id, ParameterKey: "replacementGreen"), 120 / 255d);
        engine.Execute(new(ControlAction.EffectParameter, EffectId: effect.Id, ParameterKey: "softness"), .35);
        engine.Execute(new(ControlAction.EffectParameter, EffectId: effect.Id), .25);
        Assert.True(engine.Undo());
        Assert.Equal(new RgbColor(0, 255, 0), RgbColor.FromEffect(effect, source));
        Assert.Equal(replacement with { Green = 120 }, RgbColor.FromEffect(effect, target));
        Assert.Equal(.35, effect.Parameter("softness"));
        Assert.Equal(.25, effect.Amount);
        Assert.True(engine.Redo());

        var restored = ProjectStorage.CreateSnapshot(engine.Project);
        ProjectStorage.Validate(restored, engine.Limits);
        var restoredEffect = Assert.Single(restored.MasterEffects);
        Assert.Equal(picked, RgbColor.FromEffect(restoredEffect, source));
        Assert.Equal(replacement with { Green = 120 }, RgbColor.FromEffect(restoredEffect, target));

        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".vfx.json");
        try
        {
            await EffectPresetStorage.SaveAsync(path, EffectPreset.Capture("Selected color", [effect], true));
            var copy = Assert.Single((await EffectPresetStorage.LoadAsync(path)).Instantiate());
            Assert.NotEqual(effect.Id, copy.Id);
            Assert.Equal(effect.Parameters, copy.Parameters);
            Assert.Equal(.25, copy.Amount);
        }
        finally { File.Delete(path); }
    }
    [Fact]
    public void ResetIsOneEditKeepsBypassAndMappingsAndCanBeUndone()
    {
        var e = new MixerEngine(); e.SeedDemo(); var fx = e.AddEffect(new(EffectScope.Master),EffectKind.ShapeMask)!;
        e.Execute(new(ControlAction.EffectParameter,EffectId:fx.Id,ParameterKey:"width"),.3);
        e.Execute(new(ControlAction.EffectMix,EffectId:fx.Id),.4); e.Execute(new(ControlAction.EffectEnabled,EffectId:fx.Id));
        var target = new ControlTarget(ControlAction.EffectParameter,EffectId:fx.Id,ParameterKey:"width");
        e.Bind(new("Fixture",MidiMessageKind.ControlChange,0,1,0),target); e.ClearHistory();
        Assert.True(e.ResetEffect(fx.Id)); Assert.Equal(1,e.UndoCount); Assert.False(fx.Enabled); Assert.Equal(.8,fx.Parameter("width")); Assert.Equal(1,fx.Mix);
        e.Execute(new(ControlAction.MasterOpacity),.2); e.Undo(); Assert.Equal(.3,fx.Parameter("width")); Assert.Equal(.4,fx.Mix); Assert.Equal(.2,e.Project.MasterOpacity);
        Assert.Equal(target,e.Project.MidiBindings.Single().Target); e.Redo(); e.ClearHistory(); e.ResetEffect(fx.Id); Assert.Equal(0,e.UndoCount);
    }
    [Fact]
    public void SamplingUnpremultipliesAndRejectsTransparentOrOutOfBoundsPixels()
    {
        var pixels = new ThumbnailPixels(2,1,[64,32,16,128,0,0,0,0],true);
        Assert.True(ColorSampling.TryRead(pixels,0,0,out var color)); Assert.Equal(new(128,64,32),color);
        Assert.False(ColorSampling.TryRead(pixels,1,0,out _)); Assert.False(ColorSampling.TryRead(pixels,-1,0,out _));
        Assert.False(ColorSampling.TryRead(pixels,0,1,out _)); Assert.False(ColorSampling.TryRead(new(2,1,[1,2],true),0,0,out _));
        Assert.True(ColorSampling.TryRead(pixels with { Premultiplied = false },0,0,out color)); Assert.Equal(new(64,32,16),color);
    }
    [Fact]
    public async Task ShapeMaskRoundtripsThroughSessionPresetAndIndependentCopies()
    {
        var e = new MixerEngine(); e.SeedDemo(); var address = new EffectAddress(EffectScope.Master); var fx = e.AddEffect(address,EffectKind.ShapeMask)!;
        e.EditEffect(new(ControlAction.EffectParameter,EffectId:fx.Id,ParameterKey:"shape"),1);
        e.EditEffect(new(ControlAction.EffectParameter,EffectId:fx.Id,ParameterKey:"softness"),.15);
        var path = Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".json");
        try
        {
            await ProjectStorage.SaveAsync(path,e.Project); var loaded = await ProjectStorage.LoadAsync(path,e.Limits);
            Assert.Equal(EffectKind.ShapeMask,loaded.MasterEffects.Single().Kind); Assert.Equal(.15,loaded.MasterEffects[0].Parameter("softness"));
            var preset = EffectPreset.Capture("Ellipse",[fx],true); await EffectPresetStorage.SaveAsync(path,preset);
            var fromFile = (await EffectPresetStorage.LoadAsync(path)).Instantiate().Single(); Assert.Equal(1,fromFile.Parameter("shape"));
            e.DuplicateEffect(address,fx.Id); var duplicate = e.Project.MasterEffects[1];
            e.Execute(new(ControlAction.EffectParameter,EffectId:fx.Id,ParameterKey:"softness"),.7);
            Assert.Equal(.15,duplicate.Parameter("softness")); Assert.Equal(.15,fromFile.Parameter("softness"));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task ImageMaskRoundtripsWithoutAFileAndPreservesLiveEditsOnUndo()
    {
        var engine = new MixerEngine();
        engine.SeedDemo();
        var layer = engine.Project.Layers[0];
        var activeClip = layer.ActiveClip;
        var revision = layer.PlaybackRevision;
        var address = new EffectAddress(EffectScope.Layer, layer.Id);
        var effect = engine.AddEffect(address, EffectKind.ImageMask)!;
        var data = ImageMaskData.Encode("cutout.png", 2, 1, [255, 0, 128, 128])!;
        engine.ClearHistory();

        Assert.True(engine.SetEffectImageMask(address, effect, null, data));
        Assert.Equal(1, engine.UndoCount);
        Assert.False(engine.SetEffectImageMask(address, effect, null, null));
        engine.Execute(new(ControlAction.EffectParameter, EffectId: effect.Id, ParameterKey: "softness"), .77);
        engine.Execute(new(ControlAction.MasterOpacity), .61);
        engine.Undo();
        Assert.Null(effect.ImageMask);
        Assert.Equal(.77, effect.Parameter("softness"));
        Assert.Equal(.61, engine.Project.MasterOpacity);
        Assert.Same(activeClip, layer.ActiveClip);
        Assert.Equal(revision, layer.PlaybackRevision);
        engine.Redo();
        Assert.Equal(data, effect.ImageMask);

        var directory = Directory.CreateTempSubdirectory("fluxelier-mask-");
        try
        {
            var session = Path.Combine(directory.FullName, "mask.mix.json");
            var preset = Path.Combine(directory.FullName, "mask.vfx.json");
            var package = Path.Combine(directory.FullName, "mask.mixpack");
            await ProjectStorage.SaveAsync(session, engine.Project);
            await EffectPresetStorage.SaveAsync(preset, EffectPreset.Capture("Cutout", [effect], true));
            await SessionPackage.ExportAsync(package, engine.Project, engine.Limits);
            var loaded = await ProjectStorage.LoadAsync(session, engine.Limits);
            var packaged = await SessionPackage.ImportAsync(package, directory.FullName, engine.Limits);
            var recreated = (await EffectPresetStorage.LoadAsync(preset)).Instantiate().Single();
            Assert.Equal(data, loaded.Layers[0].Effects.Single().ImageMask);
            Assert.Equal(data, packaged.Project.Layers[0].Effects.Single().ImageMask);
            Assert.Equal(0, packaged.Files);
            Assert.Equal(data, recreated.ImageMask);
            Assert.Equal(new byte[] { 255, 0, 128, 128 }, recreated.ImageMask!.ReadPixels());

            engine.DuplicateEffect(address, effect.Id);
            var duplicate = layer.Effects.Last();
            Assert.NotEqual(effect.Id, duplicate.Id);
            Assert.True(engine.SetEffectImageMask(address, effect, data, null));
            Assert.Equal(data, duplicate.ImageMask);
            Assert.Equal(data, recreated.ImageMask);
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public void MaskCoverageRejectsMalformedBoundsAndUnrelatedKinds()
    {
        var data = ImageMaskData.Encode("mask.png", 1, 1, [255, 64])!;
        Assert.Throws<InvalidDataException>(() => new ImageMaskData(data.Name, 0, 1, data.Coverage));
        Assert.Throws<InvalidDataException>(() => new ImageMaskData(data.Name, 1, 1, "bad!"));
        var oversized = ImageMaskData.Encode(data.Name, 2, 1, [1, 2, 3, 4])!;
        Assert.Throws<InvalidDataException>(() => new ImageMaskData(data.Name, 1, 1, oversized.Coverage));
        var wrongKind = EffectCatalog.Create(EffectKind.Invert) with { ImageMask = data };
        Assert.Throws<InvalidDataException>(() => EffectPresetStorage.ValidateEffects([wrongKind]));
    }
}
