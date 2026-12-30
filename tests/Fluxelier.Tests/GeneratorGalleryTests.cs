using Fluxelier.Core;
using Xunit;

namespace Fluxelier.Tests;

public sealed class GeneratorGalleryTests
{
    [Fact]
    public void AdditionalVisualsAreAvailableWithoutChangingTheStarterBank()
    {
        var engine = new MixerEngine();
        engine.SeedDemo();
        Assert.Equal(6, GeneratorCatalog.GalleryNames.Count);
        Assert.Equal(GeneratorCatalog.Names.Count, GeneratorCatalog.Names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(GeneratorCatalog.StarterNames, engine.Project.Layers[0].Clips.OfType<ClipDefinition>().Select(c => c.Source));
        foreach (var name in GeneratorCatalog.GalleryNames)
        {
            Assert.Contains(name, GeneratorCatalog.Names);
            Assert.DoesNotContain(name, GeneratorCatalog.StarterNames);
            Assert.True(GeneratorCatalog.IsPicture(name));
            Assert.False(GeneratorCatalog.HasSettings(name));
        }
    }

    [Fact]
    public void VisualsAndTheirDisplacementMapsRoundTripBySourceName()
    {
        var engine = new MixerEngine();
        var layer = engine.Project.Layers[0];
        for (var slot = 0; slot < GeneratorCatalog.GalleryNames.Count; ++slot)
        {
            var name = GeneratorCatalog.GalleryNames[slot];
            var clip = new ClipDefinition { Name = name + " instance", Source = name, Kind = SourceKind.Generator };
            engine.SetClip(layer.Id, slot, clip);
            var address = new EffectAddress(EffectScope.Clip, layer.Id, clip.Id);
            var effect = engine.AddEffect(address, EffectKind.Displacement)!;
            Assert.True(engine.SetEffectDisplacementMap(address, effect, null, new(null, name)));
        }
        var copy = ProjectStorage.CreateSnapshot(engine.Project);
        ProjectStorage.Validate(copy, engine.Limits);
        Assert.Equal(GeneratorCatalog.GalleryNames.Count, copy.Resources.Count);
        var restored = copy.Layers[0].Clips.OfType<ClipDefinition>().ToArray();
        Assert.Equal(GeneratorCatalog.GalleryNames, restored.Select(clip => clip.Source));
        foreach (var clip in restored)
        {
            Assert.Equal(SourceKind.Generator, clip.Kind);
            Assert.Contains(clip.Source, GeneratorCatalog.GalleryNames);
            Assert.Equal(clip.Source, Assert.Single(clip.Effects).DisplacementMap?.Generator);
        }
    }

    [Fact]
    public void PatchesCanReferenceTheVisualsWithoutAFile()
    {
        foreach (var name in GeneratorCatalog.GalleryNames)
        {
            var input = new PatchNode(PatchNodeKind.Input, 20, 20) { Generator = name };
            var output = new PatchNode(PatchNodeKind.Output, 360, 20) { Inputs = [new(input.Id)] };
            var plan = new NodePatch([input, output]).Compile(new Dictionary<Guid, MediaResource>());
            Assert.Equal(name, plan.Steps[0].Node.Generator);
        }
    }
}
