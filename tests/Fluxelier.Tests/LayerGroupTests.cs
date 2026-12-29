using System.Text.Json;
using Fluxelier.Core;
using Xunit;

namespace Fluxelier.Tests;

public sealed class LayerGroupTests
{
    [Fact]
    public void WholeBranchIsSavedWithoutRewritingTheBusOrClip()
    {
        var engine = new MixerEngine();
        var layer = engine.Project.Layers[0];
        var root = engine.CreateLayerGroup("Stage")!;
        var child = engine.CreateLayerGroup("Type", root.Id, layer.Id)!;
        Assert.True(engine.SetLayerGroup(layer.Id, engine.Project.Show.B.Id));
        Assert.True(engine.SetLayerGroupBlend(child.Id, BlendMode.Screen));
        Assert.True(engine.MixLayerGroup(root.Id, opacity: .35, muted: true));
        var copy = ProjectStorage.CreateSnapshot(engine.Project);
        ProjectStorage.Validate(copy, new());
        var member = copy.Layers[0];
        Assert.Equal(copy.Show.B.Id, member.GroupId);
        Assert.Equal(child.Id, member.LayerGroupId);
        Assert.Equal(root.Id, copy.BranchOf(member, null)?.Id);
        Assert.Equal(BlendMode.Screen, copy.BranchOf(member, root.Id)?.Blend);
        Assert.Equal(.35, copy.LayerGroupFor(root.Id)?.Opacity);
        Assert.True(copy.Hides(member));
        Assert.NotSame(root, copy.LayerGroupFor(root.Id));
        copy.Mode = SetMode.Presentation;
        Assert.False(copy.Hides(member));
    }

    [Fact]
    public void CycleDepthNamesAndOrphansAreRejectedBeforeMutation()
    {
        var engine = new MixerEngine();
        var parent = engine.CreateLayerGroup("A")!;
        var child = engine.CreateLayerGroup("B", parent.Id)!;
        var third = engine.CreateLayerGroup("C", child.Id)!;
        var other = engine.CreateLayerGroup("Other")!;
        var count = engine.UndoCount;
        Assert.Null(engine.CreateLayerGroup("Too deep", third.Id));
        Assert.False(engine.NestLayerGroup(parent.Id, child.Id));
        Assert.False(engine.NestLayerGroup(parent.Id, other.Id));
        Assert.False(engine.NestLayerGroup(other.Id, other.Id));
        Assert.False(engine.NestLayerGroup(child.Id, Guid.NewGuid()));
        Assert.False(engine.RenameLayerGroup(parent.Id, " b "));
        Assert.False(engine.MixLayerGroup(parent.Id, double.NaN));
        Assert.False(engine.AssignLayerGroup(engine.Project.Layers[0].Id, Guid.NewGuid()));
        Assert.Equal(count, engine.UndoCount);
        ProjectStorage.Validate(engine.Project, new());
        var invalid = ProjectStorage.CreateSnapshot(engine.Project);
        invalid.Layers[0].LayerGroupId = Guid.NewGuid();
        Assert.Throws<InvalidDataException>(() => ProjectStorage.Validate(invalid, new()));
        var json = JsonSerializer.SerializeToNode(engine.Project)!;
        json["LayerGroups"]![0]!["ParentId"] = third.Id;
        var loop = json.Deserialize<MixerProject>()!;
        Assert.Throws<InvalidDataException>(() => ProjectStorage.Validate(loop, new()));
    }

    [Fact]
    public void DissolveAndUndoKeepTheLiveControlsAndDoNotResurrectPlayback()
    {
        var e = new MixerEngine();
        var first = e.Project.Layers[0];
        var second = e.Project.Layers[1];
        e.SetClip(first.Id, 0, new() { Kind = SourceKind.Generator, Source = "Rings" });
        e.Execute(new(ControlAction.LaunchClip, first.Id));
        var parent = e.CreateLayerGroup("Parent", firstLayer: first.Id)!;
        var child = e.CreateLayerGroup("Child", parent.Id, second.Id)!;
        var active = first.ActiveClip;
        var revision = first.PlaybackRevision;
        Assert.True(e.DissolveLayerGroup(parent.Id));
        Assert.Null(first.LayerGroupId);
        Assert.Null(child.ParentId);
        Assert.Equal(child.Id, second.LayerGroupId);
        Assert.Same(active, first.ActiveClip);
        Assert.Equal(revision, first.PlaybackRevision);
        e.MixLayerGroup(child.Id, opacity: .25);
        e.Execute(new(ControlAction.MasterOpacity), .48);
        e.StopAll();
        Assert.True(e.Undo());
        Assert.Equal(parent.Id, child.ParentId);
        Assert.Equal(parent.Id, first.LayerGroupId);
        Assert.Null(first.ActiveClip);
        Assert.Equal(.25, child.Opacity);
        Assert.Equal(.48, e.Project.MasterOpacity);
        Assert.True(e.Redo());
        Assert.Null(child.ParentId);
        Assert.Null(first.ActiveClip);
    }

    [Fact]
    public void LiveMixWorksUnderLockAndMutedAncestorsWinOverSolo()
    {
        var e = new MixerEngine();
        var rows = e.Project.Layers;
        var group = e.CreateLayerGroup("Group")!;
        var child = e.CreateLayerGroup("Child", group.Id, rows[1].Id)!;
        e.SetPerformanceLocked(true);
        var before = e.UndoCount;
        Assert.False(e.AssignLayerGroup(rows[0].Id, group.Id));
        Assert.False(e.DissolveLayerGroup(group.Id));
        Assert.False(e.NestLayerGroup(child.Id, null));
        Assert.True(e.MixLayerGroup(child.Id, solo: true));
        Assert.True(e.Project.Hides(rows[0]));
        Assert.False(e.Project.Hides(rows[1]));
        e.ToggleSolo(rows[0].Id);
        Assert.False(e.Project.Hides(rows[0]));
        Assert.True(e.MixLayerGroup(group.Id, muted: true));
        Assert.True(e.Project.Hides(rows[1]));
        Assert.Equal(before, e.UndoCount);
    }

    [Fact]
    public void Schema47DropsAllNewGroupAndPassSettings()
    {
        var e = new MixerEngine();
        var layer = e.Project.Layers[0];
        e.CreateLayerGroup("One", firstLayer: layer.Id);
        var plan = new AutopilotPlan(AutopilotOrder.Forward, AutopilotClock.Passes, 3);
        e.SetAutopilot(new(plan));
        e.SetLayerAutopilot(layer.Id, plan);
        e.Project.Version = 47;
        ProjectStorage.Validate(e.Project, new());
        Assert.Equal(MixerProject.CurrentVersion, e.Project.Version);
        Assert.Empty(e.Project.LayerGroups);
        Assert.Null(layer.LayerGroupId);
        Assert.Null(layer.Autopilot);
        Assert.Equal(AutopilotSettings.Default, e.Project.Autopilot);
    }
}
