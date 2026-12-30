using Fluxelier.Core;
using Fluxelier.Media;
using Xunit;

namespace Fluxelier.Tests;

public sealed class SliceRoutingTests
{
    [Fact]
    public async Task ReadinessWarnsForAffectedVjSlicesAndLinksToTheirStableIds()
    {
        var engine = new MixerEngine();
        var project = engine.Project;
        var group = engine.CreateLayerGroup("Empty")!;
        var missing = new OutputSlice { Input = OutputSliceSource.Layer, InputId = Guid.NewGuid() };
        var empty = new OutputSlice { Input = OutputSliceSource.Group, InputId = group.Id };
        var inherited = new OutputSlice();
        var profile = new OutputProfile
        {
            UseSelectedLayers = true, LayerIds = [Guid.NewGuid()],
            Slices = [missing, empty, inherited, new() { Input = OutputSliceSource.Program },
                missing with { Id = Guid.NewGuid(), Enabled = false }]
        };
        project.Outputs = new() { Enabled = true, Profiles = [profile] };
        var report = await ShowPreflight.CheckAsync(project, null, null);
        var warnings = report.Items.Where(item => item.Severity == CheckSeverity.Warning)
            .SelectMany(item => item.Actions).Where(action => action.Kind == ShowCheckActionKind.RevealSlice);
        Assert.Equal(new Guid?[] { missing.Id, empty.Id, inherited.Id }, warnings.Select(action => action.SliceId));
        Assert.True(engine.AssignLayerGroup(project.Layers[0].Id, group.Id));
        Assert.Equal(2, project.Outputs.InputWarnings(project).Count());
        Assert.Empty((project.Outputs with { Enabled = false }).InputWarnings(project));
        project.Mode = SetMode.Presentation;
        Assert.Empty(project.Outputs.InputWarnings(project));
    }

    [Fact]
    public void OnlyTheDefaultInputFollowsTheProfileFilter()
    {
        var engine = new MixerEngine();
        var project = engine.Project;
        var selected = project.Layers[0];
        var other = project.Layers[1];
        var profile = new OutputProfile { UseSelectedLayers = true, LayerIds = [selected.Id] };
        var inherited = new OutputSlice();
        var program = new OutputSlice { Input = OutputSliceSource.Program };
        var layer = new OutputSlice { Input = OutputSliceSource.Layer, InputId = other.Id };

        Assert.Equal(OutputSliceSource.Profile, inherited.Input);
        Assert.Null(inherited.InputId);
        Assert.True(inherited.HasSource(project));
        Assert.True(inherited.Includes(project, profile, selected));
        Assert.False(inherited.Includes(project, profile, other));
        Assert.True(inherited.Includes(project, profile with { UseSelectedLayers = false }, other));
        Assert.True(program.HasSource(project));
        Assert.All(project.Layers, row => Assert.True(program.Includes(project, profile, row)));
        Assert.True(layer.HasSource(project));
        Assert.False(layer.Includes(project, profile, selected));
        Assert.True(layer.Includes(project, profile, other));
    }

    [Fact]
    public void GroupFollowsNestedMembershipAcrossBusAssignmentsAndUndo()
    {
        var engine = new MixerEngine();
        var project = engine.Project;
        var rows = project.Layers;
        var root = engine.CreateLayerGroup("Stage", firstLayer: rows[0].Id)!;
        var child = engine.CreateLayerGroup("Titles", root.Id, rows[1].Id)!;
        var leaf = engine.CreateLayerGroup("Logos", child.Id, rows[2].Id)!;
        Assert.True(engine.SetLayerGroup(rows[2].Id, project.Show.B.Id));
        var profile = new OutputProfile { UseSelectedLayers = true, LayerIds = [rows[3].Id] };
        var slice = new OutputSlice { Input = OutputSliceSource.Group, InputId = root.Id };
        IEnumerable<Guid> Members() => rows.Where(row => slice.Includes(project, profile, row)).Select(row => row.Id);

        Assert.True(slice.HasSource(project));
        Assert.Equal(new[] { rows[0].Id, rows[1].Id, rows[2].Id }, Members());
        Assert.True(engine.NestLayerGroup(child.Id, null));
        Assert.Equal(rows[0].Id, Assert.Single(Members()));
        Assert.True(engine.Undo());
        Assert.True(engine.AssignLayerGroup(rows[3].Id, leaf.Id));
        Assert.Equal(rows.Take(4).Select(row => row.Id), Members());
    }

    [Fact]
    public void MissingInputsStayUnresolvedEvenWhenTheirNamesAreReused()
    {
        var engine = new MixerEngine();
        var project = engine.Project;
        var row = project.Layers[0];
        var group = engine.CreateLayerGroup("Backdrop", firstLayer: row.Id)!;
        var layerInput = new OutputSlice { Input = OutputSliceSource.Layer, InputId = row.Id };
        var groupInput = new OutputSlice { Input = OutputSliceSource.Group, InputId = group.Id };
        var profile = new OutputProfile { Slices = [layerInput, groupInput] };
        var outputs = new OutputConfiguration { Enabled = true, Profiles = [profile] };
        Assert.True(engine.ApplyOutputs(project, project.Outputs, outputs));

        Assert.True(engine.RemoveLayer(row.Id));
        Assert.False(layerInput.HasSource(project));
        Assert.True(groupInput.HasSource(project));
        Assert.DoesNotContain(project.Layers, layer => groupInput.Includes(project, profile, layer));
        Assert.True(engine.DissolveLayerGroup(group.Id));
        var replacement = engine.AddLayer()!;
        Assert.Equal(row.Name, replacement.Name);
        Assert.NotNull(engine.CreateLayerGroup(group.Name, firstLayer: replacement.Id));
        ProjectStorage.Validate(project, engine.Limits);
        Assert.All(project.Outputs.Profiles[0].Slices, slice =>
        {
            Assert.False(slice.HasSource(project));
            Assert.DoesNotContain(project.Layers, layer => slice.Includes(project, profile, layer));
        });
    }

    [Fact]
    public void InvalidInputAndIdPairsRejectTheEntireEdit()
    {
        var engine = new MixerEngine();
        var before = engine.Project.Outputs;
        var id = engine.Project.Layers[0].Id;
        (OutputSliceSource Input, Guid? Id)[] invalid =
        [
            (OutputSliceSource.Profile, id), (OutputSliceSource.Program, id),
            (OutputSliceSource.Layer, null), (OutputSliceSource.Layer, Guid.Empty),
            (OutputSliceSource.Group, null), (OutputSliceSource.Group, Guid.Empty),
            ((OutputSliceSource)99, null)
        ];
        foreach (var (input, inputId) in invalid)
        {
            var bad = new OutputSlice { Input = input, InputId = inputId };
            var draft = before with { Enabled = true, Profiles = [new() { Slices = [new(), bad] }] };
            Assert.False(OutputConfiguration.IsValid(draft));
            Assert.False(engine.ApplyOutputs(engine.Project, before, draft));
            Assert.Same(before, engine.Project.Outputs);
            Assert.Equal(0, engine.UndoCount);
        }
    }

    [Theory]
    [InlineData(14)]
    [InlineData(45)]
    [InlineData(48)]
    [InlineData(49)]
    public void EarlierSchemasKeepGeometryAndProfileSelectionButDropSliceOverrides(int version)
    {
        var engine = new MixerEngine();
        var project = engine.Project;
        var selected = project.Layers[0];
        var profile = new OutputProfile
        {
            UseSelectedLayers = true,
            LayerIds = [selected.Id],
            Slices =
            [
                new() { Input = OutputSliceSource.Program, FlipX = true },
                new() { Input = OutputSliceSource.Layer, InputId = project.Layers[1].Id, QuarterTurns = 2 },
                new() { Input = OutputSliceSource.Group, InputId = Guid.NewGuid(), Source = new(0, 0, .5, 1) }
            ]
        };
        project.Outputs = new() { Enabled = true, Profiles = [profile] };
        project.Version = version;
        ProjectStorage.Validate(project, engine.Limits);

        Assert.Equal(MixerProject.CurrentVersion, project.Version);
        var migrated = Assert.Single(project.Outputs.Profiles);
        Assert.True(migrated.UseSelectedLayers);
        Assert.Equal(selected.Id, Assert.Single(migrated.LayerIds));
        Assert.Equal(profile.Slices.Select(slice => slice with { Input = OutputSliceSource.Profile, InputId = null }),
            migrated.Slices.AsEnumerable());
    }

    [Fact]
    public async Task SetAndPortablePackageRetainOrderedInputsAndStableReferences()
    {
        var engine = new MixerEngine();
        var project = engine.Project;
        var group = engine.CreateLayerGroup("Type", firstLayer: project.Layers[1].Id)!;
        var profile = new OutputProfile
        {
            UseSelectedLayers = true,
            LayerIds = [project.Layers[0].Id],
            Slices =
            [
                new(),
                new() { Input = OutputSliceSource.Group, InputId = group.Id },
                new() { Input = OutputSliceSource.Program },
                new() { Input = OutputSliceSource.Layer, InputId = project.Layers[2].Id },
                new() { Input = OutputSliceSource.Layer, InputId = Guid.NewGuid() }
            ]
        };
        Assert.True(engine.ApplyOutputs(project, project.Outputs, new() { Enabled = true, Profiles = [profile] }));
        var directory = Directory.CreateTempSubdirectory("Fluxelier-slice-");
        try
        {
            var set = Path.Combine(directory.FullName, "stage.mix");
            var pack = Path.Combine(directory.FullName, "stage.mixpack");
            await ProjectStorage.SaveAsync(set, project);
            await SessionPackage.ExportAsync(pack, project, engine.Limits);
            var loaded = await ProjectStorage.LoadAsync(set, engine.Limits);
            var imported = await SessionPackage.ImportAsync(pack, Path.Combine(directory.FullName, "cache"), engine.Limits);
            foreach (var copy in new[] { loaded, imported.Project })
            {
                var restored = Assert.Single(copy.Outputs.Profiles);
                Assert.Equal(profile.Slices.AsEnumerable(), restored.Slices.AsEnumerable());
                Assert.True(restored.Slices[1].Includes(copy, restored, copy.Layers[1]));
                Assert.True(restored.Slices[3].Includes(copy, restored, copy.Layers[2]));
                Assert.False(restored.Slices[4].HasSource(copy));
            }
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public void EditingSeveralInputsIsOneUndoStepThatPreservesLiveState()
    {
        var engine = new MixerEngine();
        var project = engine.Project;
        var row = project.Layers[0];
        engine.SetClip(row.Id, 0, new() { Kind = SourceKind.Generator, Source = "Rings" });
        engine.Execute(new(ControlAction.LaunchClip, row.Id));
        engine.Execute(new(ControlAction.PauseLayer, row.Id));
        var clip = row.ActiveClip;
        var revision = row.PlaybackRevision;
        var before = project.Outputs;
        var profile = before.Profiles[0] with
        {
            Slices = [new() { Input = OutputSliceSource.Layer, InputId = row.Id }, new() { Input = OutputSliceSource.Program }]
        };
        var draft = before with { Enabled = true, Profiles = [profile] };
        engine.ClearHistory();
        Assert.True(engine.ApplyOutputs(project, before, draft));
        Assert.Equal(1, engine.UndoCount);
        engine.Execute(new(ControlAction.LayerOpacity, row.Id), .4);
        engine.Execute(new(ControlAction.MasterOpacity), .65);
        engine.Execute(new(ControlAction.Blackout));

        Assert.True(engine.Undo());
        Assert.Same(before, project.Outputs);
        Assert.Same(clip, row.ActiveClip);
        Assert.Equal(revision, row.PlaybackRevision);
        Assert.True(row.Paused);
        Assert.Equal(.4, row.Opacity);
        Assert.Equal(.65, project.MasterOpacity);
        Assert.True(project.Blackout);
        engine.StopAll();
        Assert.True(engine.Redo());
        Assert.Same(draft, project.Outputs);
        Assert.Null(row.ActiveClip);
    }
}
