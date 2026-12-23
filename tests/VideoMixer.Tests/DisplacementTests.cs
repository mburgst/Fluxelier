using VideoMixer.Core;
using VideoMixer.Media;
using Xunit;

namespace VideoMixer.Tests;

public sealed class DisplacementTests
{
    [Fact]
    public async Task MapsSurviveSessionPresetAndPackageWithoutTheImageFile()
    {
        var engine = new MixerEngine();
        var address = new EffectAddress(EffectScope.Master);
        var first = engine.AddEffect(address, EffectKind.Displacement)!;
        var second = engine.AddEffect(address, EffectKind.Displacement)!;
        byte[] vectors = [255, 128, 128, 0];
        var image = DisplacementImage.Encode("map.png", 2, 1, vectors)!;
        Assert.True(engine.SetEffectDisplacementMap(address, first, null, new(image, null)));
        Assert.True(engine.SetEffectDisplacementMap(address, second, null, new(null, "Plasma")));
        engine.Execute(new(ControlAction.EffectParameter, EffectId: first.Id), .63);

        using var directory = new TestDirectory();
        var preset = Path.Combine(directory.Path, "displacement.vfx.json");
        var session = Path.Combine(directory.Path, "displacement.mix.json");
        var package = Path.Combine(directory.Path, "displacement.mixpack");
        await EffectPresetStorage.SaveAsync(preset, EffectPreset.Capture("Map pair", [first, second], true));
        await ProjectStorage.SaveAsync(session, engine.Project);
        await SessionPackage.ExportAsync(package, engine.Project, engine.Limits);
        var copies = (await EffectPresetStorage.LoadAsync(preset)).Instantiate();
        var loaded = await ProjectStorage.LoadAsync(session, engine.Limits);
        var portable = await SessionPackage.ImportAsync(package, directory.Path, engine.Limits);
        Assert.Equal(0, portable.Files);
        Assert.NotEqual(first.Id, copies[0].Id);
        foreach (var chain in new[] { copies, loaded.MasterEffects, portable.Project.MasterEffects })
        {
            Assert.Equal(vectors, chain[0].DisplacementMap!.Image!.ReadPixels());
            Assert.Equal(.63, chain[0].Amount);
            Assert.Equal("Plasma", chain[1].DisplacementMap!.Generator);
        }
    }

    [Fact]
    public void MapEditRejectsStaleSourcesAndUndoKeepsTheLiveStrength()
    {
        var engine = new MixerEngine();
        var address = new EffectAddress(EffectScope.Master);
        var effect = engine.AddEffect(address, EffectKind.Displacement)!;
        var first = new DisplacementMap(null, "Rings");
        var second = new DisplacementMap(null, "Grid");
        Assert.True(engine.SetEffectDisplacementMap(address, effect, null, first));
        engine.ClearHistory();

        Assert.False(engine.SetEffectDisplacementMap(address, effect, null, second));
        Assert.True(engine.SetEffectDisplacementMap(address, effect, first, second));
        Assert.Equal(1, engine.UndoCount);
        engine.Execute(new(ControlAction.EffectParameter, EffectId: effect.Id), .7);
        Assert.True(engine.Undo());
        Assert.Same(first, effect.DisplacementMap);
        Assert.Equal(.7, effect.Amount);
        Assert.True(engine.Redo());
        Assert.Same(second, effect.DisplacementMap);
    }

    [Fact]
    public void MapsRejectInvalidGeneratorsAndImages()
    {
        var image = DisplacementImage.Encode("map.png", 1, 1, [128, 128])!;
        Assert.Throws<InvalidDataException>(() => new DisplacementMap(image, "Grid"));
        Assert.Throws<InvalidDataException>(() => new DisplacementMap(null, "file.frag"));
        Assert.Throws<InvalidDataException>(() => new DisplacementMap(null, null));
        Assert.Throws<InvalidDataException>(() => new DisplacementImage("map.png", 513, 1, image.Offsets));
        Assert.Throws<InvalidDataException>(() => new DisplacementImage("map.png", 1, 2, image.Offsets));
        var invalid = EffectCatalog.Create(EffectKind.Invert) with { DisplacementMap = new(image, null) };
        Assert.Throws<InvalidDataException>(() => EffectPresetStorage.ValidateEffects([invalid]));
    }

    private sealed class TestDirectory : IDisposable
    {
        private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("fluxelier-displacement-");
        public string Path => _directory.FullName;
        public void Dispose() => _directory.Delete(recursive: true);
    }
}
