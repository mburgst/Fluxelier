using System.Collections.Immutable;
using Fluxelier.Core;
using Fluxelier.Media;
using Xunit;

namespace Fluxelier.Tests;

public sealed class NodePatchTests
{
    private static NodePatch Patch(int count, int shortcut = 0, Guid? media = null)
    {
        var inputs = Enumerable.Range(0, count).Select(index => new PatchNode(PatchNodeKind.Input, 20, index * 100)
        {
            ResourceId = media, Generator = media is null ? "Rings" : null
        }).ToArray();
        var mix = new PatchNode(PatchNodeKind.Mix, 250, 80)
        {
            Inputs = inputs.Select(node => new PatchPin(node.Id)).ToImmutableArray()
        };
        var output = new PatchNode(PatchNodeKind.Output, 500, 80) { Inputs = [new(mix.Id)] };
        return new([output, mix, .. inputs], shortcut);
    }

    [Fact]
    public void CompilesEightPortsAndReusesDeadTexturesAcrossFanOut()
    {
        var source = new PatchNode(PatchNodeKind.Input, 0, 0) { Generator = "Grid" };
        var invert = new PatchNode(PatchNodeKind.Effect, 250, 0) { Inputs = [new(source.Id)], Effect = new(EffectKind.Invert, 1) };
        var mix = new PatchNode(PatchNodeKind.Mix, 500, 0) { Inputs = [new(invert.Id), new(source.Id, .5)] };
        var output = new PatchNode(PatchNodeKind.Output, 750, 0) { Inputs = [new(mix.Id)] };
        var plan = new NodePatch([output, mix, source, invert]).Compile(new Dictionary<Guid, MediaResource>());
        Assert.Equal([source.Id, invert.Id, mix.Id, output.Id], plan.Steps.Select(step => step.Node.Id));
        Assert.Equal(2, plan.TargetCount);
        Assert.NotEqual(plan.Steps[0].Target, plan.Steps[1].Target);
        Assert.Equal(plan.Steps[0].Target, plan.Steps[2].Inputs[1].Target);
        Assert.Contains(Patch(8).Compile(new Dictionary<Guid, MediaResource>()).Steps, step => step.Inputs.Length == 8);
        Assert.Throws<InvalidDataException>(() => Patch(9).Compile(new Dictionary<Guid, MediaResource>()));
        Assert.Throws<InvalidDataException>(() => new NodePatch([source, output, mix with
        {
            Inputs = [new(source.Id), new(mix.Id)]
        }]).Compile(new Dictionary<Guid, MediaResource>()));
    }

    [Fact]
    public void WiringIssuesIdentifyRequiredSocketsAndSkipOptionalMixInputs()
    {
        var engine = new MixerEngine();
        var resources = new Dictionary<Guid, MediaResource>();
        var source = new PatchNode(PatchNodeKind.Input, 0, 0) { Generator = "Grid" };
        var output = new PatchNode(PatchNodeKind.Output, 0, 0) { Inputs = [new()] };
        var mix = new PatchNode(PatchNodeKind.Mix, 0, 0) { Inputs = [new(source.Id, 0), new(null, .25), new()] };

        void CheckInlet(NodePatch patch, Guid nodeId, int slot)
        {
            var issue = Assert.IsType<PatchIssue>(engine.InspectPatch(patch));
            Assert.Equal(nodeId, issue.NodeId);
            Assert.Equal(slot, issue.InputIndex);
            Assert.Equal(issue.Message, Assert.Throws<InvalidDataException>(() => patch.Compile(resources)).Message);
        }
        CheckInlet(new([output]), output.Id, 0);
        CheckInlet(new([source, output]), output.Id, 0);
        output = output with { Inputs = [new(mix.Id)] };
        CheckInlet(new([source, mix, output]), mix.Id, 1);
        mix = mix with { Inputs = mix.Inputs.SetItem(2, new(source.Id)) };
        Assert.Null(engine.InspectPatch(new([source, mix, output])));
    }

    [Fact]
    public void ADetachedBranchIsLocatedAtItsUnusedOutletEvenWhenItsInputIsShared()
    {
        var engine = new MixerEngine();
        var source = new PatchNode(PatchNodeKind.Input, 0, 0) { Generator = "Grid" };
        var first = new PatchNode(PatchNodeKind.Effect, 0, 0) { Effect = new(EffectKind.Invert, 1), Inputs = [new(source.Id)] };
        var end = first with { Id = Guid.NewGuid(), Inputs = [new(first.Id)] };
        var mix = new PatchNode(PatchNodeKind.Mix, 0, 0) { Inputs = [new(source.Id), new(source.Id, .5)] };
        var output = new PatchNode(PatchNodeKind.Output, 0, 0) { Inputs = [new(mix.Id)] };
        var graph = new NodePatch([source, first, end, mix, output]);
        var issue = Assert.IsType<PatchIssue>(engine.InspectPatch(graph));
        Assert.Equal(end.Id, issue.NodeId);
        Assert.Null(issue.InputIndex);
        Assert.Equal(issue.Message, Assert.Throws<InvalidDataException>(() => graph.Compile(new Dictionary<Guid, MediaResource>())).Message);
        var repaired = mix with { Inputs = mix.Inputs.SetItem(1, new(end.Id, .5)) };
        Assert.Null(engine.InspectPatch(graph with { Nodes = graph.Nodes.Replace(mix, repaired) }));
    }

    [Fact]
    public void LinearStagesUseTheWorkingImageAndRepeatedMixPinsRetainTheirSource()
    {
        var source = new PatchNode(PatchNodeKind.Input, 0, 0) { Generator = "Grid" };
        var invert = new PatchNode(PatchNodeKind.Effect, 0, 0) { Inputs = [new(source.Id)], Effect = new(EffectKind.Invert, 1) };
        var dry = new PatchNode(PatchNodeKind.Effect, 0, 0) { Inputs = [new(invert.Id)], Effect = new(EffectKind.Bloom, 1, Mix: 0) };
        var output = new PatchNode(PatchNodeKind.Output, 0, 0) { Inputs = [new(dry.Id)] };
        var resources = new Dictionary<Guid, MediaResource>();
        var linear = new NodePatch([output, dry, source, invert]).Compile(resources);
        Assert.Equal(0, linear.TargetCount);
        Assert.All(linear.Steps, step => Assert.Equal(PatchPlan.WorkingImage, step.Target));
        Assert.All(linear.Steps.SelectMany(step => step.Inputs), pin => Assert.Equal(PatchPlan.WorkingImage, pin.Target));

        var mix = new PatchNode(PatchNodeKind.Mix, 0, 0) { Inputs = [new(dry.Id), new(source.Id, .6), new(source.Id, .2)] };
        var fork = new NodePatch([output with { Inputs = [new(mix.Id)] }, mix, source, dry, invert]).Compile(resources);
        Assert.Equal(2, fork.TargetCount);
        var sourceSlot = fork.Steps[0].Target;
        var mixStep = fork.Steps.Single(step => step.Node.Id == mix.Id);
        Assert.True(sourceSlot >= 0);
        Assert.NotEqual(sourceSlot, mixStep.Inputs[0].Target);
        Assert.Equal(new(sourceSlot, .6), mixStep.Inputs[1]);
        Assert.Equal(new(sourceSlot, .2), mixStep.Inputs[2]);
        Assert.Equal(PatchPlan.WorkingImage, mixStep.Target);
    }

    [Fact]
    public void RestoringPatchValuesByHandKeepsThePlayingGraphAndSessionHistory()
    {
        var engine = new MixerEngine();
        var layer = engine.Project.Layers[0];
        var source = new PatchNode(PatchNodeKind.Input, 20, 20) { Generator = "Grid" };
        var stage = new EffectPresetStage(EffectKind.RetroPalette, .8)
        {
            CustomPalette = new("Signal", [0x111111, 0xFFA400]),
            Parameters = ImmutableDictionary<string, double>.Empty.Add("ditherStrength", .25)
        };
        var effect = new PatchNode(PatchNodeKind.Effect, 220, 20) { Effect = stage, Inputs = [new(source.Id)] };
        var mix = new PatchNode(PatchNodeKind.Mix, 440, 20) { Inputs = [new(source.Id), new(effect.Id, .5)] };
        var output = new PatchNode(PatchNodeKind.Output, 660, 20) { Inputs = [new(mix.Id)] };
        var saved = new NodePatch([source, effect, mix, output], 1);
        Assert.True(engine.InsertPatch(layer.Id, 0, "Saved", saved).Success);
        var clip = layer.Clips[0]!;
        engine.Execute(new(ControlAction.LaunchClip, layer.Id));
        var revision = layer.PlaybackRevision;
        var history = engine.UndoCount;

        var restored = stage with
        {
            CustomPalette = new("Signal", [0x111111, 0xFFA400]),
            Parameters = ImmutableDictionary<string, double>.Empty.Add("ditherStrength", .25)
                .Add("ditherMethod", EffectParameters.Get(stage.Kind, "ditherMethod")!.Default)
        };
        var draft = saved with { Nodes = [source, effect with { Effect = restored, Inputs = [new(source.Id)] },
            mix with { Inputs = [new(source.Id), new(effect.Id, .5)] }, output] };
        Assert.Null(engine.EditPatch(layer.Id, clip, saved, " Saved ", draft));
        Assert.Same(saved, clip.Patch);
        Assert.Same(clip, layer.ActiveClip);
        Assert.Equal(history, engine.UndoCount);
        Assert.Equal(revision, layer.PlaybackRevision);

        foreach (var layout in new[] { draft with { Shortcut = 2 }, draft with { Nodes = draft.Nodes.Replace(source, source with { X = 22 }) } })
        {
            Assert.False(saved.HasSameContent(layout));
            Assert.True(saved.HasSameSignal(layout));
        }
        foreach (var changed in new[] { source with { Generator = "Rings" },
            mix with { Inputs = [new(effect.Id, .5), new(source.Id)] }, mix with { Inputs = [new(source.Id), new(effect.Id, .6)] },
            effect with { Effect = restored with { Parameters = restored.Parameters.SetItem("ditherStrength", .1) } },
            effect with { Effect = restored with { CustomPalette = new("Signal", [0xFFA400, 0x111111]) } } })
        {
            var before = draft.Nodes.Single(node => node.Id == changed.Id);
            var edited = draft with { Nodes = draft.Nodes.Replace(before, changed) };
            Assert.False(saved.HasSameContent(edited));
            Assert.False(saved.HasSameSignal(edited));
        }
    }

    [Fact]
    public void EditingAndUndoPreserveTheActivePlacementWhileCopiesGetIndependentGraphs()
    {
        var engine = new MixerEngine();
        var layer = engine.Project.Layers[0];
        var initial = Patch(2, 1);
        Assert.True(engine.InsertPatch(layer.Id, 0, "Original", initial).Success);
        var clip = layer.Clips[0]!;
        engine.Execute(new(ControlAction.LaunchClip, layer.Id));
        var revision = layer.PlaybackRevision;
        var history = engine.UndoCount;
        Assert.Null(engine.EditPatch(layer.Id, clip, initial, " Original ", new([.. initial.Nodes], initial.Shortcut)));
        Assert.Equal(history, engine.UndoCount);
        Assert.Same(initial, clip.Patch);
        var revised = initial with { Shortcut = 2 };
        Assert.Null(engine.EditPatch(layer.Id, clip, initial, "Edited", revised));
        Assert.NotNull(engine.EditPatch(layer.Id, clip, initial, "Stale", initial));
        Assert.True(engine.Undo());
        Assert.Same(initial, clip.Patch);
        Assert.True(engine.Redo());
        Assert.Same(clip, layer.ActiveClip);
        Assert.Equal(revision, layer.PlaybackRevision);
        Assert.False(engine.InsertPatch(layer.Id, 1, "Conflicting", Patch(2, 2)).Success);
        var copy = MixerEngine.CopyClip(clip);
        Assert.Equal(0, copy.Patch!.Shortcut);
        Assert.Empty(copy.Patch.Nodes.Select(node => node.Id).Intersect(revised.Nodes.Select(node => node.Id)));
        Assert.True(engine.InsertClips(layer.Id, 1, [copy]).Success);
        Assert.True(engine.MoveClips(layer.Id, [clip.Id], layer.Id, 4).Success);
        Assert.Same(clip, layer.ActiveClip);
        Assert.Equal(revision, layer.PlaybackRevision);
    }

    [Fact]
    public async Task PreflightCountsDistinctFileInputsForEachPatchLaunchedByAColumn()
    {
        var engine = new MixerEngine();
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var ids = engine.AddResources(Enumerable.Range(0, 5).Select(i => new ClipDefinition
        {
            Name = $"File {i}", Kind = SourceKind.Image, Source = Path.Combine(root, $"{i}.png")
        }).ToArray()).ResourceIds;
        var (a, b, normal, protectedLayer) = (engine.Project.Layers[0], engine.Project.Layers[1],
            engine.Project.Layers[2], engine.Project.Layers[3]);
        NodePatch WithInputs(params Guid[] resources)
        {
            var patch = Patch(resources.Length + 1);
            var index = 0;
            return patch with { Nodes = patch.Nodes.Select(node => node.Kind == PatchNodeKind.Input && index < resources.Length
                ? node with { Generator = null, ResourceId = resources[index++] } : node).ToImmutableArray() };
        }
        Assert.True(engine.InsertPatch(a.Id, 0, "Five files", WithInputs(ids[0], ids[1], ids[2], ids[3], ids[4], ids[4])).Success);
        Assert.True(engine.InsertPatch(b.Id, 0, "Four files", WithInputs(ids[0], ids[1], ids[2], ids[3])).Success);
        Assert.True(engine.PlaceResources([ids[0]], normal.Id, 0).Success);
        Assert.True(engine.InsertPatch(protectedLayer.Id, 0, "Manual launch", Patch(2, media: ids[0])).Success);
        Assert.True(engine.SetIgnoreColumnLaunch(protectedLayer.Id, true));
        Assert.True(engine.InsertPatch(a.Id, 1, "Four A", WithInputs(ids[0], ids[1], ids[2], ids[3])).Success);
        Assert.True(engine.InsertPatch(b.Id, 1, "Four B", WithInputs(ids[0], ids[1], ids[2], ids[3])).Success);

        Task<ShowCheckReport> Check() => ShowPreflight.CheckAsync(ProjectStorage.CreateSnapshot(engine.Project), null, null);
        var report = await Check();
        Assert.Equal(6, report.Placements);
        var issue = Assert.Single(report.Items, i => i.Subject.StartsWith("Column "));
        Assert.Equal(CheckSeverity.Error, issue.Severity);
        Assert.Equal("Column 01 · node patches", issue.Subject);
        Assert.Contains("9 file decoders for 2 patches", issue.Detail);
        Assert.Equal(new[] { a, b }.Select(layer => new ShowCheckAction(ShowCheckActionKind.RevealClip,
            LayerId: layer.Id, ClipId: layer.Clips[0]!.Id)), issue.Actions);
        var missing = Assert.Single(report.Items, i => i.Subject == "File 4 · 1 node patch");
        Assert.Equal(CheckSeverity.Error, missing.Severity);
        Assert.Contains(new ShowCheckAction(ShowCheckActionKind.RelinkResource, ResourceId: ids[4]), missing.Actions);
        Assert.Equal(issue.Actions[0], Assert.Single(missing.Actions, action => action.Kind == ShowCheckActionKind.RevealClip));
        Assert.Contains(report.Items, i => i.Subject == "File 0 · 1 clip · 5 node patches");
        Assert.Contains("Five files", engine.RemoveResources([ids[4]]).Error);
        Assert.True(engine.SetClipColumnProtection(b.Id, [b.Clips[0]!.Id], true));
        Assert.DoesNotContain((await Check()).Items, i => i.Subject.StartsWith("Column "));
        engine.Undo();
        Assert.Contains((await Check()).Items, i => i.Subject.StartsWith("Column "));
        Assert.True(engine.SetIgnoreColumnLaunch(b.Id, true));
        Assert.DoesNotContain((await Check()).Items, i => i.Subject.StartsWith("Column "));
    }

    [Fact]
    public async Task RelinkCountsAPatchOnceAndMovedSessionResolvesItsNewLocalFiles()
    {
        var root = Directory.CreateTempSubdirectory("fluxelier-relinked-patch-");
        try
        {
            var origin = root.CreateSubdirectory("original");
            var engine = new MixerEngine();
            var ids = engine.AddResources(new[] { "one", "two" }.Select(name => new ClipDefinition
            {
                Kind = SourceKind.Video, Source = Path.Combine(origin.FullName, name + ".mkv"), Name = name
            }).ToArray()).ResourceIds;
            var layer = engine.Project.Layers[0];
            var graph = Patch(3, media: ids[0]);
            graph = graph with { Nodes = graph.Nodes.SetItem(2, graph.Nodes[2] with { ResourceId = ids[1] }) };
            Assert.True(engine.InsertPatch(layer.Id, 0, "Tour look", graph).Success);
            Assert.True(engine.PlaceResources([ids[0]], layer.Id, 1).Success);
            engine.Execute(new(ControlAction.LaunchClip, layer.Id));
            var revision = layer.PlaybackRevision;
            var replacements = ids.ToDictionary(id => id, id => Path.Combine(origin.FullName, id + ".mkv"));
            foreach (var file in replacements.Values) await File.WriteAllBytesAsync(file, [1]);
            var result = engine.RelinkResources(replacements);
            Assert.True(result.Success);
            Assert.Equal((2, 1, 1), (result.Resources, result.Clips, result.Patches));
            Assert.True(engine.Undo());
            Assert.EndsWith("one.mkv", layer.Clips[1]!.Source);
            Assert.True(engine.Redo());
            Assert.Equal(replacements[ids[0]], layer.Clips[1]!.Source);
            Assert.Equal(revision, layer.PlaybackRevision);
            Assert.Same(graph, layer.ActiveClip!.Patch);

            const string setFile = "show.json";
            await ProjectStorage.SaveAsync(Path.Combine(origin.FullName, setFile), engine.Project);
            var moved = Path.Combine(root.FullName, "relocated");
            Directory.Move(origin.FullName, moved);
            var loaded = await ProjectStorage.LoadAsync(Path.Combine(moved, setFile), engine.Limits);
            Assert.Null(loaded.Layers[0].ActiveClip);
            var reopened = loaded.Layers[0].Clips[0]!.Patch!;
            Assert.Equal(graph.Nodes.Select(n => (n.Id, n.ResourceId)), reopened.Nodes.Select(n => (n.Id, n.ResourceId)));
            Assert.Equal(graph.Nodes.SelectMany(n => n.Inputs), reopened.Nodes.SelectMany(n => n.Inputs));
            Assert.All(loaded.Resources, resource =>
            {
                Assert.Equal(Path.Combine(moved, Path.GetFileName(replacements[resource.Id])), resource.Source);
                Assert.True(File.Exists(resource.Source));
            });
        }
        finally { root.Delete(recursive: true); }
    }

    [Fact]
    public async Task PackagedPatchResolvesLibraryMediaAndOpensStopped()
    {
        var folder = Directory.CreateTempSubdirectory("fluxelier-patch-");
        try
        {
            var engine = new MixerEngine();
            var media = Path.Combine(folder.FullName, "fixture.png");
            await File.WriteAllBytesAsync(media, [1, 2, 3, 4]);
            var resource = Assert.Single(engine.AddResources([new() { Source = media, Kind = SourceKind.Image }]).ResourceIds);
            var layer = engine.Project.Layers[0];
            var graph = Patch(2, 8, resource);
            Assert.True(engine.InsertPatch(layer.Id, 0, "Portable patch", graph).Success);
            Assert.False(engine.RemoveResources([resource]).Success);
            engine.Execute(new(ControlAction.LaunchClip, layer.Id));
            var path = Path.Combine(folder.FullName, "patch.mixpack");
            await SessionPackage.ExportAsync(path, engine.Project, engine.Limits);
            File.Delete(media);
            var imported = await SessionPackage.ImportAsync(path, Path.Combine(folder.FullName, "cache"), engine.Limits);
            Assert.Null(imported.Project.Layers[0].ActiveClip);
            var restored = imported.Project.Layers[0].Clips[0]!.Patch!;
            Assert.Equal(8, restored.Shortcut);
            Assert.Equal(graph.Nodes.Select(node => node.Id), restored.Nodes.Select(node => node.Id));
            Assert.All(restored.Nodes.Where(node => node.Kind == PatchNodeKind.Input), node => Assert.Equal(resource, node.ResourceId));
            Assert.True(File.Exists(Assert.Single(imported.Project.Resources).Source));
        }
        finally { folder.Delete(recursive: true); }
    }
}
