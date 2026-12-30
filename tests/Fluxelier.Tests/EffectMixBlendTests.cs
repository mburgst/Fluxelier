using System.Text.Json.Nodes;
using Fluxelier.Core;
using Fluxelier.Media;
using Xunit;

namespace Fluxelier.Tests;

public sealed class EffectMixBlendTests
{
    [Fact]
    public void EffectPickerOffersEveryColorModeAndNoMattes()
    {
        Assert.Equal(Enumerable.Range(0, 24), BlendCatalog.EffectModes.Select(item => (int)item.Mode).Order());
        foreach (var descriptor in BlendCatalog.EffectModes)
        {
            Assert.True(BlendCatalog.ValidEffectMode(EffectKind.Invert, descriptor.Mode));
            Assert.Equal(descriptor.Mode == BlendMode.Normal,
                BlendCatalog.ValidEffectMode(EffectKind.HandCutout, descriptor.Mode));
        }
    }

    [Theory]
    [InlineData(EffectKind.Blur, BlendMode.AlphaMatte)]
    [InlineData(EffectKind.Blur, BlendMode.LumaMatte)]
    [InlineData(EffectKind.Invert, (BlendMode)127)]
    [InlineData(EffectKind.HandCutout, BlendMode.Screen)]
    public void InvalidModesAreRejectedByEditsProjectsAndPresets(EffectKind kind, BlendMode mode)
    {
        var engine = new MixerEngine();
        var effect = engine.AddEffect(new(EffectScope.Master), kind)!;
        engine.ClearHistory();
        Assert.False(BlendCatalog.ValidEffectMode(kind, mode));
        Assert.False(engine.SetEffectMixBlend(effect.Id, mode));
        Assert.Equal(BlendMode.Normal, effect.MixBlend);
        Assert.Equal(0, engine.UndoCount);

        effect.MixBlend = mode;
        Assert.Throws<InvalidDataException>(() => ProjectStorage.Validate(engine.Project, engine.Limits));
        var preset = new EffectPreset("Invalid", [new(kind, .5) { MixBlend = mode }], Version: 3);
        Assert.Throws<InvalidDataException>(() => EffectPresetStorage.Validate(preset));
    }

    [Fact]
    public void UndoChangesOnlyTheBlendAndPreservesLiveControlsAndPlayback()
    {
        var engine = new MixerEngine();
        var layer = engine.Project.Layers[0];
        engine.SetClip(layer.Id, 0, new() { Kind = SourceKind.Generator, Source = "Grid", Blend = BlendMode.Multiply });
        var clip = layer.Clips[0]!;
        engine.Execute(new(ControlAction.LaunchClip, layer.Id));
        var revision = layer.PlaybackRevision;
        var effect = engine.AddEffect(new(EffectScope.Clip, layer.Id, clip.Id), EffectKind.Invert)!;
        engine.ClearHistory();
        Assert.False(engine.SetEffectMixBlend(Guid.NewGuid(), BlendMode.Screen));
        engine.SetPerformanceLocked(true);
        Assert.False(engine.SetEffectMixBlend(effect.Id, BlendMode.Screen));
        engine.SetPerformanceLocked(false);
        Assert.Equal(BlendMode.Normal, effect.MixBlend);
        Assert.True(engine.SetEffectMixBlend(effect.Id, BlendMode.Screen));
        engine.SetEffectMixBlend(effect.Id, BlendMode.Screen);
        Assert.Equal(1, engine.UndoCount);

        engine.Execute(new(ControlAction.EffectMix, EffectId: effect.Id), .37);
        engine.Execute(new(ControlAction.EffectParameter, EffectId: effect.Id), .26);
        engine.Execute(new(ControlAction.EffectEnabled, EffectId: effect.Id));
        Assert.True(engine.Undo());
        Assert.Equal(BlendMode.Normal, effect.MixBlend);
        Assert.Equal(.37, effect.Mix);
        Assert.Equal(.26, effect.Amount);
        Assert.False(effect.Enabled);
        Assert.Same(clip, layer.ActiveClip);
        Assert.Equal(revision, layer.PlaybackRevision);
        engine.StopAll();
        Assert.True(engine.Redo());
        Assert.Null(layer.ActiveClip);
        Assert.Same(effect, engine.FindEffect(effect.Id));
        Assert.Equal(BlendMode.Screen, effect.MixBlend);
        Assert.Equal(BlendMode.Multiply, clip.Blend);
        Assert.Equal(.37, effect.Mix);
    }

    [Fact]
    public void ResetWorksEvenWhenOnlyTheModeChangedAndLeavesCopiesAlone()
    {
        var engine = new MixerEngine();
        var address = new EffectAddress(EffectScope.Master);
        var effect = engine.AddEffect(address, EffectKind.Invert)!;
        Assert.True(engine.SetEffectMixBlend(effect.Id, BlendMode.Difference));
        engine.DuplicateEffect(address, effect.Id);
        var duplicate = engine.Project.MasterEffects[1];
        var layer = engine.Project.Layers[0];
        engine.ReplaceEffects(new(EffectScope.Layer, layer.Id), [effect]);
        var pasted = Assert.Single(layer.Effects);
        Assert.NotEqual(effect.Id, duplicate.Id);
        Assert.NotEqual(effect.Id, pasted.Id);
        engine.ClearHistory();
        Assert.True(engine.ResetEffect(effect.Id));
        Assert.Equal(BlendMode.Normal, effect.MixBlend);
        Assert.Equal(BlendMode.Difference, duplicate.MixBlend);
        Assert.Equal(BlendMode.Difference, pasted.MixBlend);
        Assert.Equal(1, engine.UndoCount);
        Assert.True(engine.Undo());
        Assert.Equal(BlendMode.Difference, effect.MixBlend);
        Assert.True(engine.Redo());
        Assert.Equal(BlendMode.Normal, effect.MixBlend);
    }

    [Fact]
    public async Task OnlyNonNormalChainsRequireVersionThreeAndEarlierVersionsRejectThem()
    {
        var engine = new MixerEngine();
        var address = new EffectAddress(EffectScope.Master);
        var first = engine.AddEffect(address, EffectKind.Blur)!;
        var second = engine.AddEffect(address, EffectKind.Invert)!;
        EffectPreset Capture() => EffectPreset.Capture("Chain", [first, second], true);
        Assert.Equal(2, Capture().Version);
        Assert.True(engine.SetEffectMixBlend(second.Id, BlendMode.Screen));
        var snapshot = PresetLibraryStore.Snapshot(Capture());
        Assert.Equal(3, snapshot.Version);
        Assert.True(engine.ResetEffect(second.Id));
        Assert.Equal(2, Capture().Version);
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".vfx.json");
        try
        {
            await EffectPresetStorage.SaveAsync(path, snapshot);
            var loaded = await EffectPresetStorage.LoadAsync(path);
            Assert.True(engine.ApplyEffectPreset(address, loaded));
            Assert.Equal(BlendMode.Normal, engine.Project.MasterEffects[0].MixBlend);
            Assert.Equal(BlendMode.Screen, engine.Project.MasterEffects[1].MixBlend);
            Assert.NotEqual(second.Id, engine.Project.MasterEffects[1].Id);
            var data = JsonNode.Parse(await File.ReadAllTextAsync(path))!;
            foreach (var version in new[] { 1, 2 })
            {
                data["Version"] = version;
                await File.WriteAllTextAsync(path, data.ToJsonString());
                await Assert.ThrowsAsync<InvalidDataException>(() => EffectPresetStorage.LoadAsync(path));
            }
        }
        finally { File.Delete(path); }
    }

    private static NodePatch Patch(BlendMode mode)
    {
        var source = new PatchNode(PatchNodeKind.Input, 20, 20) { Generator = "Grid" };
        var effect = new PatchNode(PatchNodeKind.Effect, 220, 20)
        {
            Inputs = [new(source.Id)], Effect = new(EffectKind.Invert, .8) { MixBlend = mode }
        };
        var output = new PatchNode(PatchNodeKind.Output, 420, 20) { Inputs = [new(effect.Id)] };
        return new([source, effect, output]);
    }

    [Fact]
    public void CompiledAndCopiedPatchesCarryOnlyValidColorModes()
    {
        var resources = new Dictionary<Guid, MediaResource>();
        var graph = Patch(BlendMode.ColorBurn);
        var copy = graph.Duplicate();
        var rendered = Assert.Single(copy.Compile(resources).Steps.SelectMany(step => step.Effects));
        Assert.Equal(BlendMode.ColorBurn, rendered.MixBlend);
        Assert.NotEqual(graph.Nodes[1].Id, rendered.Id);
        Assert.Throws<InvalidDataException>(() => Patch(BlendMode.LumaMatte).Compile(resources));
    }

    [Fact]
    public async Task SessionsAndPackagesKeepTheModeOnEachChainAndSchema50ResetsOnlyTheNewField()
    {
        var engine = new MixerEngine();
        var layer = engine.Project.Layers[0];
        var group = engine.CreateLayerGroup("Front", firstLayer: layer.Id)!;
        Assert.True(engine.InsertPatch(layer.Id, 0, "Stage", Patch(BlendMode.Hue)).Success);
        var clip = layer.Clips[0]!;
        Assert.True(engine.SetClipBlend(layer.Id, clip.Id, BlendMode.Multiply));
        EffectAddress[] addresses = [
            new(EffectScope.Master), new(EffectScope.Layer, layer.Id), new(EffectScope.Clip, layer.Id, clip.Id),
            new(EffectScope.Group, GroupId: group.Id), new(EffectScope.Group, GroupId: engine.Project.Show.A.Id),
            new(EffectScope.Group, GroupId: engine.Project.Show.B.Id)
        ];
        BlendMode[] modes = [BlendMode.Add, BlendMode.Screen, BlendMode.ColorBurn, BlendMode.Difference,
            BlendMode.Luminosity, BlendMode.Multiply];
        for (var i = 0; i < addresses.Length; i++)
        {
            var effect = engine.AddEffect(addresses[i], EffectKind.Invert)!;
            Assert.True(engine.SetEffectMixBlend(effect.Id, modes[i]));
        }

        void Check(MixerProject project, bool migrated)
        {
            Assert.Equal(MixerProject.CurrentVersion, project.Version);
            var row = project.Layers[0];
            var restored = row.Clips[0]!;
            Assert.Equal(BlendMode.Multiply, restored.Blend);
            var stage = restored.Patch!.Nodes[1].Effect!;
            Assert.Equal(.8, stage.Amount);
            Assert.Equal(migrated ? BlendMode.Normal : BlendMode.Hue, stage.MixBlend);
            BlendMode[] actual = [project.MasterEffects[0].MixBlend, row.Effects[0].MixBlend,
                restored.Effects[0].MixBlend, project.LayerGroupFor(group.Id)!.Effects[0].MixBlend,
                project.Show.A.Effects[0].MixBlend, project.Show.B.Effects[0].MixBlend];
            if (migrated) Assert.All(actual, mode => Assert.Equal(BlendMode.Normal, mode));
            else Assert.Equal(modes, actual);
        }

        var legacy = ProjectStorage.CreateSnapshot(engine.Project);
        legacy.Version = 50;
        ProjectStorage.Validate(legacy, engine.Limits);
        Check(legacy, migrated: true);
        var folder = Directory.CreateTempSubdirectory("fluxelier-effect-blend-");
        try
        {
            var session = Path.Combine(folder.FullName, "stage.mix.json");
            var package = Path.Combine(folder.FullName, "stage.mixpack");
            await ProjectStorage.SaveAsync(session, engine.Project);
            Check(await ProjectStorage.LoadAsync(session, engine.Limits), migrated: false);
            await SessionPackage.ExportAsync(package, engine.Project, engine.Limits);
            var imported = await SessionPackage.ImportAsync(package, Path.Combine(folder.FullName, "media"), engine.Limits);
            Check(imported.Project, migrated: false);
        }
        finally { folder.Delete(recursive: true); }
    }
}
