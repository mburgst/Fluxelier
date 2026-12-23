using System.IO.Compression;
using VideoMixer.Core;
using VideoMixer.Media;
using Xunit;

namespace VideoMixer.Tests;

public sealed class SpoutDepthTests
{
    [Fact]
    public async Task PackagedSpoutBindingIsLocalMediaWithStoppedPlaybackAndModelParameters()
    {
        var root = Directory.CreateTempSubdirectory("Fluxelier-spout-");
        try
        {
            const string sender = "Floor Camera Spout";
            var engine = new MixerEngine();
            var layer = engine.Project.Layers[0];
            var clip = new ClipDefinition { Name = sender, Source = sender, Kind = SourceKind.Spout };
            Assert.True(engine.InsertClips(layer.Id, 0, [clip]).Success);
            Assert.True(engine.InsertClips(layer.Id, 1, [new ClipDefinition { Name = sender, Source = sender, Kind = SourceKind.Spout }]).Success);
            Assert.Single(engine.Project.Resources);
            Assert.False(engine.InsertClips(layer.Id, 2, [clip with { Id = Guid.NewGuid(), Source = @"Global\Foreign" }]).Success);
            var address = new EffectAddress(EffectScope.Clip, layer.Id, clip.Id);
            var fog = engine.AddEffect(address, EffectKind.DepthFog)!;
            engine.EditEffect(new(ControlAction.EffectParameter, EffectId: fog.Id, ParameterKey: "start"), .42);
            var mask = engine.AddEffect(address, EffectKind.DepthMask)!;
            engine.EditEffect(new(ControlAction.EffectParameter, EffectId: mask.Id, ParameterKey: "cutoff"), .64);
            engine.EditEffect(new(ControlAction.EffectParameter, EffectId: mask.Id, ParameterKey: "softness"), .22);
            engine.EditEffect(new(ControlAction.EffectParameter, EffectId: mask.Id, ParameterKey: "keep"), 1);
            engine.LaunchColumn(0);
            Assert.Same(clip, layer.ActiveClip);
            Assert.Null(ClipAudition.Capture(engine, layer.Id, clip.Id));
            var file = Path.Combine(root.FullName, "spout.mixpack");
            await SessionPackage.ExportAsync(file, engine.Project, engine.Limits);
            using (var zip = ZipFile.OpenRead(file))
                Assert.DoesNotContain(zip.Entries, entry => entry.FullName.StartsWith("media/", StringComparison.Ordinal));
            var unpacked = await SessionPackage.ImportAsync(file, Path.Combine(root.FullName, "cache"), engine.Limits);
            Assert.Equal(0, unpacked.Files);
            Assert.Null(unpacked.Project.Layers[0].ActiveClip);
            var restored = unpacked.Project.Layers[0].Clips[0]!;
            Assert.Equal(sender, restored.Source);
            Assert.Equal(.42, Assert.Single(restored.Effects, effect => effect.Kind == EffectKind.DepthFog).Parameter("start"));
            var restoredMask = Assert.Single(restored.Effects, effect => effect.Kind == EffectKind.DepthMask);
            Assert.Equal(.64, restoredMask.Parameter("cutoff"));
            Assert.Equal(.22, restoredMask.Parameter("softness"));
            Assert.Equal(1, restoredMask.Parameter("keep"));
            Assert.Equal(MixerProject.CurrentVersion, unpacked.Project.Version);
        }
        finally { root.Delete(recursive: true); }
    }

    [Fact]
    public void DepthAnythingProducesVaryingRelativeDepthFromTheBundledModel()
    {
        using var model = new ModelDepthDetector();
        var (width, height) = ModelDepthDetector.InputSize(1920, 1080);
        Assert.Equal((224, 126), (width, height));
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            var offset = (y * width + x) * 4;
            var square = Math.Abs(x - width / 2) < 30 && Math.Abs(y - height / 2) < 25;
            pixels[offset] = square ? (byte)220 : (byte)20;
            pixels[offset + 1] = (byte)(y + 60);
            pixels[offset + 2] = square ? (byte)25 : (byte)210;
            pixels[offset + 3] = 255;
        }
        var depth = Assert.IsType<ModelDepthMap>(model.Estimate(pixels, width, height, CancellationToken.None));
        Assert.Equal(width * height, depth.Nearness.Length);
        Assert.True(depth.Nearness.Distinct().Count() >= 32);
    }
}
