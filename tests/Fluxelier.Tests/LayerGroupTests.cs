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
    public void ClearAllSolosPublishesOnceAndKeepsPlaybackMutesAndQueuedLaunches()
    {
        var engine = new MixerEngine();
        var rows = engine.Project.Layers;
        var root = engine.CreateLayerGroup("Stage", firstLayer: rows[0].Id)!;
        var child = engine.CreateLayerGroup("Type", root.Id, rows[1].Id)!;
        engine.MixLayerGroup(root.Id, opacity: .6, muted: true, solo: true);
        engine.MixLayerGroup(child.Id, solo: true);
        engine.ToggleSolo(rows[2].Id);
        engine.ToggleMute(rows[3].Id);
        engine.SetClip(rows[4].Id, 0, new() { Name = "Pulse", Source = "Prism", Kind = SourceKind.Generator });
        engine.SetClip(rows[4].Id, 1, new() { Name = "Next", Source = "Rings", Kind = SourceKind.Generator });
        engine.Execute(new(ControlAction.LaunchClip, rows[4].Id));
        engine.Execute(new(ControlAction.LayerOpacity, rows[4].Id), .45);
        engine.Execute(new(ControlAction.PauseLayer, rows[4].Id));
        engine.SetLaunchQuantization(LaunchQuantization.FourBars);
        engine.LaunchColumn(1);
        var pending = engine.QueuedFor(rows[4].Id);
        Assert.NotNull(pending);
        Assert.True(engine.Project.Hides(rows[4]));
        engine.SetPerformanceLocked(true);
        var before = (rows[4].PlaybackRevision, rows[4].ActiveClip, engine.UndoCount);
        var changes = new List<ChangeKind>();
        engine.Changed += changes.Add;
        Assert.Equal(3, engine.SoloCount);
        Assert.Equal(3, engine.ClearAllSolos());
        Assert.Equal(0, engine.SoloCount);
        Assert.Equal(0, engine.ClearAllSolos());
        Assert.Equal(ChangeKind.Parameter, Assert.Single(changes));
        Assert.False(root.Solo || child.Solo || rows[2].Solo);
        Assert.True(root.Muted && rows[3].Muted && engine.Project.Hides(rows[1]));
        Assert.False(engine.Project.Hides(rows[4]));
        Assert.Equal(.6, root.Opacity);
        Assert.Equal(.45, rows[4].Opacity);
        Assert.True(rows[4].Paused);
        Assert.Same(pending, engine.QueuedFor(rows[4].Id));
        Assert.Equal(before, (rows[4].PlaybackRevision, rows[4].ActiveClip, engine.UndoCount));
    }

    [Fact]
    public void EmptyGroupSwitchCanBeClearedButPresentationLeavesVjSolosAlone()
    {
        var engine = new MixerEngine();
        var group = engine.CreateLayerGroup("Empty")!;
        engine.MixLayerGroup(group.Id, solo: true);
        Assert.False(engine.Project.Hides(engine.Project.Layers[0]));
        Assert.Equal(1, engine.SoloCount);
        engine.Project.Mode = SetMode.Presentation;
        Assert.Equal(0, engine.SoloCount);
        Assert.Equal(0, engine.ClearAllSolos());
        Assert.True(group.Solo);
        engine.Project.Mode = SetMode.Vj;
        Assert.Equal(1, engine.ClearAllSolos());
        Assert.False(group.Solo);
    }

    [Fact]
    public void RouteBranchPublishesOneEditAndUndoRestoresEachBusWithoutTouchingTheShow()
    {
        var engine = new MixerEngine();
        var project = engine.Project;
        var rows = project.Layers;
        var show = project.Show;
        var root = engine.CreateLayerGroup("Stage", firstLayer: rows[0].Id)!;
        var parent = engine.CreateLayerGroup("Text", root.Id, rows[1].Id)!;
        var child = engine.CreateLayerGroup("Names", parent.Id, rows[2].Id)!;
        engine.SetLayerGroup(rows[0].Id, show.A.Id);
        engine.SetLayerGroup(rows[1].Id, show.B.Id);
        engine.SetLayerGroup(rows[3].Id, show.B.Id);
        engine.SetClip(rows[1].Id, 0, new() { Kind = SourceKind.Generator, Source = "Rings" });
        engine.Execute(new(ControlAction.LaunchClip, rows[1].Id));
        engine.Execute(new(ControlAction.PauseLayer, rows[1].Id));
        var active = rows[1].ActiveClip;
        var revision = rows[1].PlaybackRevision;
        var before = engine.UndoCount;
        var routes = new List<Guid?[]>();
        engine.Changed += change =>
        {
            if (change == ChangeKind.ShowConfiguration) routes.Add(rows.Take(4).Select(row => row.GroupId).ToArray());
        };

        Assert.True(engine.RouteLayerGroup(root.Id, show.A.Id));
        Assert.False(show.CrossfadeEnabled);
        Assert.Equal(new Guid?[] { show.A.Id, show.A.Id, show.A.Id, show.B.Id }, Assert.Single(routes));
        Assert.True(engine.RouteLayerGroup(root.Id, show.A.Id));
        Assert.Single(routes);
        Assert.Equal(before + 1, engine.UndoCount);
        Assert.Same(active, rows[1].ActiveClip);
        Assert.Equal(revision, rows[1].PlaybackRevision);
        Assert.Equal(child.Id, rows[2].LayerGroupId);

        engine.MixLayerGroup(parent.Id, opacity: .35);
        engine.Execute(new(ControlAction.MasterOpacity), .72);
        Assert.True(engine.Undo());
        Assert.Equal(new Guid?[] { show.A.Id, show.B.Id, null, show.B.Id }, routes[1]);
        Assert.Same(active, rows[1].ActiveClip);
        Assert.Equal(revision, rows[1].PlaybackRevision);
        Assert.Equal(.35, parent.Opacity);
        Assert.Equal(.72, project.MasterOpacity);
        engine.StopAll();
        Assert.True(engine.Redo());
        Assert.Null(rows[1].ActiveClip);
        Assert.Equal(routes[0], routes[2]);
        Assert.True(engine.RouteLayerGroup(parent.Id, null));
        Assert.Equal(new Guid?[] { show.A.Id, null, null, show.B.Id }, routes[3]);
        Assert.True(engine.AssignLayerGroup(rows[3].Id, child.Id));
        Assert.Equal(show.B.Id, rows[3].GroupId);
    }

    [Fact]
    public void GroupRoutingRejectsEmptyUnknownLockedAndPresentationTargets()
    {
        var engine = new MixerEngine();
        var project = engine.Project;
        var layer = project.Layers[0];
        var empty = engine.CreateLayerGroup("Empty")!;
        var group = engine.CreateLayerGroup("Stage", firstLayer: layer.Id)!;
        var before = engine.UndoCount;
        Assert.False(engine.RouteLayerGroup(empty.Id, project.Show.A.Id));
        Assert.False(engine.RouteLayerGroup(Guid.NewGuid(), project.Show.A.Id));
        Assert.False(engine.RouteLayerGroup(group.Id, group.Id));
        engine.SetPerformanceLocked(true);
        Assert.False(engine.RouteLayerGroup(group.Id, project.Show.B.Id));
        engine.SetPerformanceLocked(false);
        project.Mode = SetMode.Presentation;
        Assert.False(engine.RouteLayerGroup(group.Id, project.Show.A.Id));
        Assert.Null(layer.GroupId);
        Assert.Equal(before, engine.UndoCount);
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
