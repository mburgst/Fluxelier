using System.Text.Json.Nodes;
using Fluxelier.Core;
using Xunit;

namespace Fluxelier.Tests;

public sealed class BlendTests
{
    [Theory]
    [InlineData(BlendMode.AlphaMatte, 24, "Alpha matte")]
    [InlineData(BlendMode.LumaMatte, 25, "Luma matte")]
    public void MattesUseSeparateClipAndGroupControls(BlendMode mode, int code, string name)
    {
        Assert.Equal(23, (int)BlendMode.Luminosity);
        Assert.Equal(code, (int)mode);
        Assert.True(BlendCatalog.IsMatte(mode));
        Assert.False(BlendCatalog.IsMatte(BlendMode.Luminosity));
        Assert.Equal(name, BlendCatalog.Get(mode).Name);
        var engine = new MixerEngine();
        var layer = engine.Project.Layers[0];
        var group = engine.CreateLayerGroup("Cutout", firstLayer: layer.Id)!;
        engine.SetClip(layer.Id, 0, new() { Kind = SourceKind.Generator, Source = "Grid" });
        var clip = layer.Clips[0]!;
        engine.Execute(new(ControlAction.LaunchClip, layer.Id));
        var revision = layer.PlaybackRevision;
        Assert.True(engine.SetClipBlend(layer.Id, clip.Id, mode));
        Assert.Equal(BlendMode.Normal, group.Blend);
        Assert.True(engine.SetLayerGroupBlend(group.Id, mode));
        var restored = ProjectStorage.CreateSnapshot(engine.Project);
        ProjectStorage.Validate(restored, new());
        Assert.Equal(mode, restored.LayerGroups.Single().Blend);
        Assert.Equal(mode, restored.Layers[0].Clips[0]!.Blend);
        Assert.True(engine.Undo());
        Assert.Equal(BlendMode.Normal, group.Blend);
        Assert.Equal(mode, clip.Blend);
        Assert.True(engine.Undo());
        Assert.Equal(BlendMode.Normal, clip.Blend);
        Assert.Equal(revision, layer.PlaybackRevision);
        Assert.Same(clip, layer.ActiveClip);
    }

    [Fact]
    public void ClipModesAreIndependentAndEditsPreservePlaybackAndOtherLiveValues()
    {
        var engine = new MixerEngine(); engine.SeedDemo();
        var layer = engine.Project.Layers[0]; var first = layer.Clips[0]!; var second = MixerEngine.CopyClip(first);
        engine.SetClip(layer.Id, 1, second); engine.ClearHistory();
        var revision = layer.PlaybackRevision;
        Assert.True(engine.SetClipBlend(layer.Id, first.Id, BlendMode.Screen));
        Assert.Equal(BlendMode.Normal, second.Blend); // Same underlying resource, independent placement.
        Assert.Same(first, layer.ActiveClip); Assert.Equal(revision, layer.PlaybackRevision);
        engine.Execute(new(ControlAction.LaunchClip, layer.Id, 1));
        engine.SetClipBlend(layer.Id, second.Id, BlendMode.Difference);
        engine.Execute(new(ControlAction.LayerOpacity, layer.Id), .37);
        engine.Execute(new(ControlAction.MasterOpacity), .61); engine.Execute(new(ControlAction.Blackout));
        Assert.True(engine.Undo()); Assert.Equal(BlendMode.Normal, second.Blend); Assert.Equal(BlendMode.Screen, first.Blend);
        Assert.Same(second, layer.ActiveClip); Assert.Equal(.37, layer.Opacity); Assert.Equal(.61, engine.Project.MasterOpacity); Assert.True(engine.Project.Blackout);
        engine.StopAll(); Assert.True(engine.Redo()); Assert.Null(layer.ActiveClip); Assert.Equal(BlendMode.Difference, second.Blend);
        var count = engine.UndoCount; var changes = 0; engine.Changed += _ => changes++;
        Assert.True(engine.SetClipBlend(layer.Id, second.Id, BlendMode.Difference));
        Assert.False(engine.SetClipBlend(layer.Id, first.Id, (BlendMode)1000));
        Assert.False(engine.SetClipBlend(layer.Id, Guid.NewGuid(), BlendMode.Add));
        Assert.Equal(count, engine.UndoCount); Assert.Equal(0, changes);
    }

    [Fact]
    public void CopiesAndMovesCarryModeWithoutSharingMutableSettings()
    {
        var engine = new MixerEngine(); engine.SeedDemo();
        var source = engine.Project.Layers[0]; var destination = engine.Project.Layers[1]; var clip = source.Clips[0]!;
        engine.SetClipBlend(source.Id, clip.Id, BlendMode.ColorBurn);
        var copy = MixerEngine.CopyClip(clip); Assert.Equal(BlendMode.ColorBurn, copy.Blend);
        engine.SetClip(destination.Id, 0, copy); engine.SetClipBlend(destination.Id, copy.Id, BlendMode.Screen);
        Assert.Equal(BlendMode.ColorBurn, clip.Blend);
        var revision = source.PlaybackRevision;
        Assert.True(engine.MoveClips(source.Id, [clip.Id], source.Id, 7).Success);
        Assert.Same(clip, source.ActiveClip); Assert.Equal(revision, source.PlaybackRevision);
        Assert.True(engine.MoveClips(source.Id, [clip.Id], destination.Id, 1).Success);
        Assert.Null(source.ActiveClip); Assert.Equal(BlendMode.ColorBurn, destination.Clips[1]!.Blend);
        Assert.True(engine.Undo()); Assert.Null(source.ActiveClip); Assert.Equal(BlendMode.ColorBurn, clip.Blend);
        Assert.Equal(BlendMode.Normal, new ClipDefinition().Blend);
    }

    [Theory]
    [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)] [InlineData(5)] [InlineData(6)]
    public void LegacyLayerBlendsMigrateToEveryPlacementOnce(int version)
    {
        var engine = new MixerEngine(); engine.SeedDemo();
        var layer = engine.Project.Layers[0];
        var ids = layer.Clips.Select(c => c?.Id).ToArray();
        var resources = engine.Project.Resources.Select(r => r.Id).ToArray();
        var json = JsonNode.Parse(ProjectStorage.Serialize(engine.Project))!;
        json["Version"] = version;
        json["Layers"]![0]!["Blend"] = "Multiply";
        foreach (var item in json["Layers"]!.AsArray())
            foreach (var clip in item!["Clips"]!.AsArray()) clip?.AsObject().Remove("Blend");
        var project = ProjectStorage.Deserialize(System.Text.Encoding.UTF8.GetBytes(json.ToJsonString()));
        ProjectStorage.Validate(project, engine.Limits);
        Assert.Equal(MixerProject.CurrentVersion, project.Version);
        Assert.Equal(ids, project.Layers[0].Clips.Select(c => c?.Id));
        Assert.All(project.Layers[0].Clips.OfType<ClipDefinition>(), c => Assert.Equal(BlendMode.Multiply, c.Blend));
        Assert.Equal(BlendMode.Normal, project.Layers[0].Blend);
        if (version >= 4) Assert.Equal(resources, project.Resources.Select(r => r.Id));
        project.Layers[0].Clips[0]!.Blend = BlendMode.Hue;
        ProjectStorage.Validate(project, engine.Limits);
        Assert.Equal(BlendMode.Hue, project.Layers[0].Clips[0]!.Blend);
        Assert.Equal(BlendMode.Multiply, project.Layers[0].Clips[1]!.Blend);
    }

    [Fact]
    public async Task EveryModeSurvivesSaveLoadAndUnknownModesAreRejected()
    {
        var engine = new MixerEngine(); var layer = engine.Project.Layers[0];
        var clips = BlendCatalog.All.Select(d => new ClipDefinition { Name = d.Name, Kind = SourceKind.Generator, Source = "Aurora", Blend = d.Mode }).ToArray();
        Assert.True(engine.InsertClips(layer.Id, 0, clips).Success);
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid()+".mix.json");
        try
        {
            await ProjectStorage.SaveAsync(path, engine.Project);
            var loaded = await ProjectStorage.LoadAsync(path, engine.Limits);
            Assert.Equal(clips.Select(c => c.Blend), loaded.Layers[0].Clips.OfType<ClipDefinition>().Select(c => c.Blend));
            Assert.Equal(clips.Select(c => c.Id), loaded.Layers[0].Clips.OfType<ClipDefinition>().Select(c => c.Id));
            loaded.Layers[0].Clips[0]!.Blend = (BlendMode)999;
            Assert.Throws<InvalidDataException>(() => ProjectStorage.Validate(loaded, engine.Limits));
            Assert.Equal(Enum.GetValues<BlendMode>().Order(), BlendCatalog.All.Select(d => d.Mode).Order());
        }
        finally { File.Delete(path); }
    }
}
