using System.Collections.Immutable;
using VideoMixer.Core;
using Xunit;

namespace VideoMixer.Tests;

public sealed class MatrixAreaAndClipGroupTests
{
    [Fact]
    public void RectangleStaysInPlaceWhileGappedClipMembershipFollowsMovesAcrossLayers()
    {
        var engine = new MixerEngine(new(4));
        var source = engine.Project.Layers[0];
        var target = engine.Project.Layers[2];
        var far = engine.Project.Layers[3];
        var first = Place(engine, source, 1, "First");
        var between = Place(engine, source, 3, "Between");
        var last = Place(engine, far, 6, "Last");
        var sameLayerMate = Place(engine, source, 5, "Same layer mate");
        var area = new MatrixAreaGroup(Guid.NewGuid(), "A fixed rectangle", 0, 1, 1, 4, "#546372");
        var group = NewClipGroup(first, sameLayerMate, last);
        Assert.Null(ApplyAreas(engine, [area]));
        Assert.Null(ApplyClips(engine, [group]));
        engine.ClearHistory();

        engine.Execute(new(ControlAction.LaunchClip, source.Id, 1));
        engine.Execute(new(ControlAction.PauseLayer, source.Id));
        var revision = source.PlaybackRevision;
        Assert.True(engine.MoveClips(source.Id, [first.Id], source.Id, 7).Success);
        Assert.Same(first, source.Clips[7]);
        Assert.Same(first, source.ActiveClip);
        Assert.True(source.Paused);
        Assert.Equal(revision, source.PlaybackRevision);
        Assert.Equal(area, Assert.Single(engine.Project.MatrixAreaGroups));
        AssertMembers(engine, group, first, sameLayerMate, last);

        Assert.True(engine.MoveClips(source.Id, [first.Id], target.Id, 5).Success);
        Assert.Same(first, target.Clips[5]);
        Assert.Null(source.ActiveClip);
        Assert.Null(target.ActiveClip);
        Assert.Same(between, source.Clips[3]);
        Assert.Equal(area, Assert.Single(engine.Project.MatrixAreaGroups));
        AssertMembers(engine, group, first, sameLayerMate, last);

        Assert.True(engine.Undo());
        Assert.Same(first, source.Clips[7]);
        Assert.Null(source.ActiveClip);
        Assert.True(engine.Undo());
        Assert.Same(first, source.Clips[1]);
        AssertMembers(engine, group, first, sameLayerMate, last);
        Assert.True(engine.Redo());
        Assert.True(engine.Redo());
        Assert.Same(first, target.Clips[5]);
        Assert.Equal(area, Assert.Single(engine.Project.MatrixAreaGroups));
        AssertMembers(engine, group, first, sameLayerMate, last);
    }

    [Fact]
    public void DeletingAndReplacingGroupMembersAreUndoableAndCopiesHaveIndependentIds()
    {
        var engine = new MixerEngine(new(2));
        var source = engine.Project.Layers[0];
        var target = engine.Project.Layers[1];
        var first = Place(engine, source, 0, "First");
        var last = Place(engine, target, 3, "Last");
        var group = NewClipGroup(first, last);
        Assert.Null(ApplyClips(engine, [group]));
        engine.ClearHistory();
        var copy = Assert.Single(engine.CopyClips(target.Id, [last.Id]));
        Assert.NotEqual(last.Id, copy.Id);
        Assert.True(engine.InsertClips(target.Id, 6, [copy]).Success);
        AssertMembers(engine, group, first, last);

        var observed = new List<Guid[]>();
        engine.Changed += change =>
        {
            if (change == ChangeKind.Structure)
                observed.Add(engine.Project.MatrixClipGroups.SelectMany(item => item.ClipIds).ToArray());
        };
        Assert.True(engine.DeleteClips(source.Id, [first.Id]));
        AssertMembers(engine, group, last);
        Assert.Equal(new[] { last.Id }, Assert.Single(observed));
        var replacement = Place(engine, target, 3, "Replacement");
        Assert.Empty(engine.Project.MatrixClipGroups);
        Assert.Empty(observed[^1]);
        ProjectStorage.Validate(ProjectStorage.CreateSnapshot(engine.Project), engine.Limits);

        Assert.True(engine.Undo());
        Assert.Same(last, target.Clips[3]);
        AssertMembers(engine, group, last);
        Assert.True(engine.Undo());
        Assert.Same(first, source.Clips[0]);
        AssertMembers(engine, group, first, last);
        Assert.True(engine.Redo());
        Assert.True(engine.Redo());
        Assert.Empty(engine.Project.MatrixClipGroups);
        Assert.Same(replacement, target.Clips[3]);
        Assert.Same(copy, target.Clips[6]);
    }

    [Fact]
    public void RemovingRowsTrimsAbsoluteRectanglesAndPrunesClipMembershipInTheSameUndoStep()
    {
        var engine = new MixerEngine(new(4));
        var originalRows = engine.Project.Layers.ToArray();
        var removed = Place(engine, originalRows[0], 2, "Removed row");
        var retained = Place(engine, originalRows[3], 5, "Retained row");
        var group = NewClipGroup(removed, retained);
        var fixedArea = new MatrixAreaGroup(Guid.NewGuid(), "Fixed", 0, 1, 1, 2, "#37787B");
        var trimmedArea = new MatrixAreaGroup(Guid.NewGuid(), "Trimmed", 2, 3, 2, 4, "#6B8DAF");
        var droppedArea = new MatrixAreaGroup(Guid.NewGuid(), "Outside", 3, 3, 6, 7, "#956B70");
        Assert.Null(ApplyAreas(engine, [fixedArea, trimmedArea, droppedArea]));
        Assert.Null(ApplyClips(engine, [group]));
        engine.ClearHistory();

        Assert.True(engine.RemoveLayer(originalRows[0].Id));
        Assert.Equal(1, engine.UndoCount);
        Assert.Equal(originalRows.Skip(1), engine.Project.Layers);
        Assert.Equal(fixedArea, engine.Project.MatrixAreaGroups.Single(area => area.Id == fixedArea.Id));
        Assert.Equal(trimmedArea with { LastRow = 2 }, engine.Project.MatrixAreaGroups.Single(area => area.Id == trimmedArea.Id));
        Assert.DoesNotContain(engine.Project.MatrixAreaGroups, area => area.Id == droppedArea.Id);
        AssertMembers(engine, group, retained);
        ProjectStorage.Validate(ProjectStorage.CreateSnapshot(engine.Project), engine.Limits);

        Assert.True(engine.Undo());
        Assert.Equal(originalRows, engine.Project.Layers);
        Assert.Contains(droppedArea, engine.Project.MatrixAreaGroups);
        Assert.Contains(trimmedArea, engine.Project.MatrixAreaGroups);
        AssertMembers(engine, group, removed, retained);
        Assert.True(engine.Redo());
        AssertMembers(engine, group, retained);
    }

    [Theory]
    [InlineData("intersectsAtCorner")]
    [InlineData("duplicateId")]
    [InlineData("unallocatedRow")]
    [InlineData("unallocatedColumn")]
    [InlineData("reversedRows")]
    [InlineData("invalidName")]
    [InlineData("invalidColor")]
    public void InvalidRectanglesRejectTheWholeEditAndPersistedSet(string scenario)
    {
        var engine = new MixerEngine(new(4));
        var existing = new MatrixAreaGroup(Guid.NewGuid(), "Existing", 0, 1, 0, 1, "#5E8D88");
        var valid = new MatrixAreaGroup(Guid.NewGuid(), "Other", 1, 2, 2, 4, "#9F7965");
        var invalid = scenario switch
        {
            "intersectsAtCorner" => valid with { FirstSlot = 1 },
            "duplicateId" => valid with { Id = existing.Id },
            "unallocatedRow" => valid with { LastRow = engine.Project.Layers.Count },
            "unallocatedColumn" => valid with { LastSlot = engine.SlotCount },
            "reversedRows" => valid with { FirstRow = 3, LastRow = 2 },
            "invalidName" => valid with { Name = "Bad\tname" },
            _ => valid with { Color = "#00334455" }
        };
        Assert.Null(ApplyAreas(engine, [existing, valid]));
        engine.ClearHistory();
        var changes = new List<ChangeKind>();
        engine.Changed += changes.Add;

        Assert.NotNull(ApplyAreas(engine, [existing, invalid]));
        Assert.Equal(new[] { existing, valid }, engine.Project.MatrixAreaGroups);
        Assert.Empty(changes);
        Assert.Equal(0, engine.UndoCount);
        var loaded = ProjectStorage.CreateSnapshot(engine.Project);
        loaded.MatrixAreaGroups = [existing, invalid];
        Assert.Throws<InvalidDataException>(() => ProjectStorage.Validate(loaded, engine.Limits));
    }

    [Theory]
    [InlineData("sameMember")]
    [InlineData("memberInBothGroups")]
    [InlineData("missingClip")]
    [InlineData("noMembers")]
    [InlineData("duplicateId")]
    [InlineData("invalidColor")]
    public void InvalidClipMembershipRejectsTheWholeEditAndPersistedSet(string scenario)
    {
        var engine = new MixerEngine(new(2));
        var first = Place(engine, engine.Project.Layers[0], 2, "First");
        var second = Place(engine, engine.Project.Layers[1], 5, "Second");
        var existing = NewClipGroup(first);
        var valid = NewClipGroup(second) with { Name = "Second group" };
        var invalid = scenario switch
        {
            "sameMember" => valid with { ClipIds = [second.Id, second.Id] },
            "memberInBothGroups" => valid with { ClipIds = [first.Id, second.Id] },
            "missingClip" => valid with { ClipIds = [Guid.NewGuid()] },
            "noMembers" => valid with { ClipIds = [] },
            "duplicateId" => valid with { Id = existing.Id },
            _ => valid with { Color = "#6GG711" }
        };
        Assert.Null(ApplyClips(engine, [existing]));
        engine.ClearHistory();
        var changes = new List<ChangeKind>();
        engine.Changed += changes.Add;

        Assert.NotNull(ApplyClips(engine, [existing, invalid]));
        AssertMembers(engine, existing, first);
        Assert.Empty(changes);
        Assert.Equal(0, engine.UndoCount);
        var loaded = ProjectStorage.CreateSnapshot(engine.Project);
        loaded.MatrixClipGroups = [existing, invalid];
        Assert.Throws<InvalidDataException>(() => ProjectStorage.Validate(loaded, engine.Limits));
    }

    [Fact]
    public void MetadataEditsAreLockAndDraftScopedAndPreserveLiveAndQueuedState()
    {
        var engine = new MixerEngine(new(2));
        var project = engine.Project;
        var layer = project.Layers[0];
        var live = Place(engine, layer, 0, "Playing");
        var next = Place(engine, layer, 3, "Up next");
        engine.Execute(new(ControlAction.LaunchClip, layer.Id, 0));
        engine.Execute(new(ControlAction.PauseLayer, layer.Id));
        engine.SetLaunchQuantization(LaunchQuantization.Beat);
        engine.Execute(new(ControlAction.LaunchClip, layer.Id, 3));
        var revision = layer.PlaybackRevision;
        var queued = engine.QueuedFor(layer.Id);
        Assert.NotNull(queued);
        var area = new MatrixAreaGroup(Guid.NewGuid(), "  Marked area ", 0, 1, 0, 3, "#d2a869");
        var group = NewClipGroup(live, next) with { Name = "  Named clips ", Color = "#689f8c" };
        var expectedAreas = project.MatrixAreaGroups;
        var expectedClips = project.MatrixClipGroups;
        var lockRevision = engine.PerformanceLockRevision;
        engine.ClearHistory();

        engine.SetPerformanceLocked(true);
        Assert.NotNull(ApplyAreas(engine, [area]));
        Assert.NotNull(ApplyClips(engine, [group]));
        engine.SetPerformanceLocked(false);
        Assert.NotNull(engine.ApplyMatrixAreaGroups(project, expectedAreas, [area], lockRevision));
        Assert.NotNull(engine.ApplyMatrixClipGroups(project, expectedClips, [group], lockRevision));
        Assert.Equal(0, engine.UndoCount);

        var changes = new List<ChangeKind>();
        engine.Changed += changes.Add;
        Assert.Null(ApplyAreas(engine, [area]));
        Assert.Null(ApplyClips(engine, [group]));
        Assert.Equal(2, engine.UndoCount);
        Assert.Equal(new[] { ChangeKind.MatrixGroups, ChangeKind.MatrixGroups }, changes);
        Assert.NotNull(engine.ApplyMatrixAreaGroups(project, expectedAreas, [], engine.PerformanceLockRevision));
        Assert.NotNull(engine.ApplyMatrixClipGroups(project, expectedClips, [], engine.PerformanceLockRevision));
        Assert.Equal(area with { Name = "Marked area", Color = "#D2A869" }, Assert.Single(project.MatrixAreaGroups));
        AssertMembers(engine, group with { Name = "Named clips", Color = "#689F8C" }, live, next);
        var savedGroup = Assert.Single(project.MatrixClipGroups);
        var reordered = savedGroup with { ClipIds = [.. savedGroup.ClipIds.Reverse()] };
        Assert.Null(ApplyClips(engine, [reordered]));
        Assert.Equal(savedGroup.ClipIds.ToArray(), Assert.Single(project.MatrixClipGroups).ClipIds.ToArray());
        Assert.Equal(2, engine.UndoCount);
        Assert.Equal(new[] { ChangeKind.MatrixGroups, ChangeKind.MatrixGroups }, changes);

        engine.Execute(new(ControlAction.LayerOpacity, layer.Id), .4);
        engine.Execute(new(ControlAction.MasterOpacity), .65);
        engine.Execute(new(ControlAction.Blackout));
        Assert.True(engine.Undo());
        Assert.Empty(project.MatrixClipGroups);
        Assert.True(engine.Undo());
        Assert.Empty(project.MatrixAreaGroups);
        Assert.True(engine.Redo());
        Assert.True(engine.Redo());
        Assert.Same(live, layer.ActiveClip);
        Assert.Same(queued, engine.QueuedFor(layer.Id));
        Assert.Equal(revision, layer.PlaybackRevision);
        Assert.True(layer.Paused);
        Assert.Equal(.4, layer.Opacity);
        Assert.Equal(.65, project.MasterOpacity);
        Assert.True(project.Blackout);
    }

    private static ClipDefinition Place(MixerEngine engine, LayerState layer, int slot, string name)
    {
        var clip = new ClipDefinition { Name = name, Kind = SourceKind.Generator, Source = "Aurora" };
        engine.SetClip(layer.Id, slot, clip);
        return clip;
    }

    private static MatrixClipGroup NewClipGroup(params ClipDefinition[] clips) =>
        new(Guid.NewGuid(), "Selected clips", [.. clips.Select(clip => clip.Id)], "#A87991");

    private static void AssertMembers(MixerEngine engine, MatrixClipGroup group, params ClipDefinition[] clips)
    {
        var current = Assert.Single(engine.Project.MatrixClipGroups);
        Assert.Equal(group.Id, current.Id);
        Assert.Equal(group.Name, current.Name);
        Assert.Equal(group.Color, current.Color);
        Assert.Equal(clips.Select(clip => clip.Id).Order(), current.ClipIds.Order());
    }

    private static string? ApplyAreas(MixerEngine engine, ImmutableArray<MatrixAreaGroup> groups) =>
        engine.ApplyMatrixAreaGroups(engine.Project, engine.Project.MatrixAreaGroups, groups, engine.PerformanceLockRevision);

    private static string? ApplyClips(MixerEngine engine, ImmutableArray<MatrixClipGroup> groups) =>
        engine.ApplyMatrixClipGroups(engine.Project, engine.Project.MatrixClipGroups, groups, engine.PerformanceLockRevision);
}
