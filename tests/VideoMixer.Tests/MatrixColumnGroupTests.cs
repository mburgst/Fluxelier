using System.Collections.Immutable;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using VideoMixer.Core;
using VideoMixer.Media;
using Xunit;

namespace VideoMixer.Tests;

public sealed class MatrixColumnGroupTests
{
    [Fact]
    public void ColumnGroupsAreOneUndoableEditAndRetainLiveAndQueuedClips()
    {
        var engine = new MixerEngine();
        engine.SeedDemo();
        var project = engine.Project;
        var layer = project.Layers[0];
        engine.Execute(new(ControlAction.LaunchClip, layer.Id, 0));
        engine.Execute(new(ControlAction.PauseLayer, layer.Id));
        engine.SetLaunchQuantization(LaunchQuantization.Beat);
        engine.Execute(new(ControlAction.LaunchClip, layer.Id, 1));
        var live = layer.ActiveClip;
        var pending = engine.QueuedFor(layer.Id);
        var playbackRevision = layer.PlaybackRevision;
        Assert.NotNull(live);
        Assert.NotNull(pending);
        engine.ClearHistory();

        var opening = new MatrixColumnGroup(Guid.NewGuid(), "  Intro ", 0, 1, "#a293c4");
        var finale = new MatrixColumnGroup(Guid.NewGuid(), "Finale", 2, 7, "#166C52");
        var changes = new List<ChangeKind>();
        engine.Changed += changes.Add;
        Assert.Null(Apply(engine, [finale, opening]));
        Assert.Equal(new[] { opening with { Name = "Intro", Color = "#A293C4" }, finale }, project.MatrixGroups);
        Assert.Equal(1, engine.UndoCount);
        Assert.Equal(1, engine.BankCount);

        engine.Execute(new(ControlAction.MasterOpacity), .35);
        engine.Execute(new(ControlAction.LayerOpacity, layer.Id), .52);
        engine.Execute(new(ControlAction.Blackout));
        changes.Clear();
        Assert.True(engine.Undo());
        Assert.Empty(project.MatrixGroups);
        Assert.True(engine.Redo());
        Assert.Equal(opening.Id, project.MatrixGroups[0].Id);
        Assert.Equal(new[] { ChangeKind.MatrixGroups, ChangeKind.MatrixGroups }, changes);
        Assert.Same(project, engine.Project);
        Assert.Same(layer, project.Layers[0]);
        Assert.Same(live, layer.ActiveClip);
        Assert.Same(pending, engine.QueuedFor(layer.Id));
        Assert.Equal(playbackRevision, layer.PlaybackRevision);
        Assert.True(layer.Paused);
        Assert.True(project.Blackout);
        Assert.Equal(.35, project.MasterOpacity);
        Assert.Equal(.52, layer.Opacity);
    }

    [Theory]
    [InlineData("overlap")]
    [InlineData("duplicateId")]
    [InlineData("emptyId")]
    [InlineData("unallocated")]
    [InlineData("negative")]
    [InlineData("reversed")]
    [InlineData("emptyName")]
    [InlineData("longName")]
    [InlineData("control")]
    [InlineData("invalidColor")]
    [InlineData("transparentColor")]
    public void InvalidGroupsRejectTheWholeEditAndPersistedSet(string fault)
    {
        var engine = new MixerEngine();
        var intro = new MatrixColumnGroup(Guid.NewGuid(), "Intro", 0, 1, "#76895B");
        Assert.Null(Apply(engine, [intro]));
        engine.ClearHistory();
        var finale = new MatrixColumnGroup(Guid.NewGuid(), "Finale", 2, 7, "#C17866");
        var invalid = fault switch
        {
            "overlap" => finale with { FirstSlot = 1 },
            "duplicateId" => finale with { Id = intro.Id },
            "emptyId" => finale with { Id = Guid.Empty },
            "unallocated" => finale with { LastSlot = engine.SlotCount },
            "negative" => finale with { FirstSlot = -1 },
            "reversed" => finale with { FirstSlot = 5, LastSlot = 4 },
            "emptyName" => finale with { Name = "   " },
            "longName" => finale with { Name = new string('x', MatrixColumnGroup.MaximumNameLength + 1) },
            "control" => finale with { Name = "Fi\tnale" },
            "transparentColor" => finale with { Color = "#00C17866" },
            _ => finale with { Color = "#C17G66" }
        };
        var changes = new List<ChangeKind>();
        engine.Changed += changes.Add;
        var before = engine.Project.MatrixGroups;
        ImmutableArray<MatrixColumnGroup> replacement = [intro, invalid];

        Assert.NotNull(Apply(engine, replacement));
        Assert.Equal(before, engine.Project.MatrixGroups);
        Assert.Equal(0, engine.UndoCount);
        Assert.Empty(changes);

        var fileSnapshot = ProjectStorage.CreateSnapshot(engine.Project);
        fileSnapshot.MatrixGroups = replacement;
        Assert.Throws<InvalidDataException>(() => ProjectStorage.Validate(fileSnapshot, engine.Limits));
    }

    [Fact]
    public void StaleGroupDraftsAndLockCyclesCannotOverwriteCurrentGroups()
    {
        var engine = new MixerEngine();
        var project = engine.Project;
        var before = project.MatrixGroups;
        var revision = engine.PerformanceLockRevision;
        var intro = new MatrixColumnGroup(Guid.NewGuid(), "Intro", 0, 0, "#76895B");
        Assert.Null(Apply(engine, [intro]));
        var edited = intro with { Name = "Revised" };
        var current = project.MatrixGroups;

        Assert.NotNull(engine.ApplyMatrixGroups(project, before, [edited], revision));
        engine.SetPerformanceLocked(true);
        Assert.NotNull(Apply(engine, [edited]));
        engine.SetPerformanceLocked(false);
        Assert.NotNull(engine.ApplyMatrixGroups(project, current, [edited], revision));
        Assert.Equal(intro, Assert.Single(project.MatrixGroups));
        Assert.Equal(1, engine.UndoCount);

        engine.Load(new MixerEngine().Project);
        Assert.NotNull(engine.ApplyMatrixGroups(project, current, [edited], engine.PerformanceLockRevision));
        Assert.Empty(engine.Project.MatrixGroups);
        Assert.Equal(0, engine.UndoCount);
    }

    [Fact]
    public void ColumnGroupsStayAtTheirColumnsWhenClipsMoveAcrossBanks()
    {
        var engine = new MixerEngine();
        engine.SeedDemo();
        Assert.True(engine.AddClipBank(selectNewBank: false));
        var layer = engine.Project.Layers[0];
        var clip = layer.Clips[0]!;
        var group = new MatrixColumnGroup(Guid.NewGuid(), "Across bank boundary", 6, 10, "#D29B70");
        Assert.Null(Apply(engine, [group]));
        Assert.True(engine.MoveClips(layer.Id, [clip.Id], layer.Id, 10).Success);
        Assert.Equal(group, Assert.Single(engine.Project.MatrixGroups));
        Assert.Same(clip, layer.Clips[10]);

        Assert.True(engine.Undo());
        Assert.Same(clip, layer.Clips[0]);
        Assert.Equal(group, Assert.Single(engine.Project.MatrixGroups));
        Assert.True(engine.Undo());
        Assert.Empty(engine.Project.MatrixGroups);
        Assert.True(engine.Undo());
        Assert.Equal(8, engine.SlotCount);
        Assert.True(engine.Redo());
        Assert.Equal(16, engine.SlotCount);
        Assert.True(engine.Redo());
        Assert.Equal(group, Assert.Single(engine.Project.MatrixGroups));
    }

    [Fact]
    public async Task SessionAndPortablePackageKeepNamesColorsRangesAndStableGroupIds()
    {
        var engine = new MixerEngine();
        engine.SeedDemo();
        while (engine.AddClipBank(selectNewBank: false)) { }
        var first = new MatrixColumnGroup(Guid.NewGuid(), "Intro", 0, 0, "#76895B");
        var last = new MatrixColumnGroup(Guid.NewGuid(), "Schlussbild", 60, 63, "#C17866");
        var area = new MatrixAreaGroup(Guid.NewGuid(), "Across rows", 2, 5, 60, 63, "#7996B5");
        var placed = new ClipDefinition { Name = "In the marked area", Kind = SourceKind.Generator, Source = "Aurora" };
        engine.SetClip(engine.Project.Layers[3].Id, 62, placed);
        var clipGroup = new MatrixClipGroup(Guid.NewGuid(), "Gapped clips", [engine.Project.Layers[0].Clips[1]!.Id, placed.Id], "#A293C4");
        Assert.Null(Apply(engine, [first, last]));
        Assert.Null(engine.ApplyMatrixAreaGroups(engine.Project, engine.Project.MatrixAreaGroups, [area], engine.PerformanceLockRevision));
        Assert.Null(engine.ApplyMatrixClipGroups(engine.Project, engine.Project.MatrixClipGroups, [clipGroup], engine.PerformanceLockRevision));
        var directory = Directory.CreateTempSubdirectory("Fluxelier-matrix-groups-");
        try
        {
            var session = Path.Combine(directory.FullName, "grouped.mix.json");
            await ProjectStorage.SaveAsync(session, engine.Project);
            var saved = await ProjectStorage.LoadAsync(session, engine.Limits);
            Assert.Equal(MixerProject.CurrentVersion, saved.Version);
            Assert.Equal(new[] { first, last }, saved.MatrixGroups);
            Assert.Equal(area, Assert.Single(saved.MatrixAreaGroups));
            AssertClipGroup(saved);
            Assert.Equal(64, saved.Layers[0].Clips.Count);

            var package = Path.Combine(directory.FullName, "grouped.mixpack");
            await SessionPackage.ExportAsync(package, engine.Project, engine.Limits);
            var imported = await SessionPackage.ImportAsync(package, Path.Combine(directory.FullName, "cache"), engine.Limits);
            Assert.Equal(saved.MatrixGroups, imported.Project.MatrixGroups.ToArray());
            Assert.Equal(area, Assert.Single(imported.Project.MatrixAreaGroups));
            AssertClipGroup(imported.Project);
            Assert.Equal(saved.Version, imported.Project.Version);
            Assert.All(imported.Project.Layers, layer => Assert.Null(layer.ActiveSlot));
            Assert.Equal(0, imported.Files);

            var legacy = JsonNode.Parse(ProjectStorage.Serialize(saved))!.AsObject();
            legacy["Version"] = 17;
            legacy.Remove("MatrixAreaGroups");
            legacy.Remove("MatrixClipGroups");
            await File.WriteAllTextAsync(session, legacy.ToJsonString(), Encoding.UTF8);
            var schema17 = await ProjectStorage.LoadAsync(session, engine.Limits);
            Assert.Equal(MixerProject.CurrentVersion, schema17.Version);
            Assert.Equal(new[] { first, last }, schema17.MatrixGroups);
            Assert.Empty(schema17.MatrixAreaGroups);
            Assert.Empty(schema17.MatrixClipGroups);

            RewritePackage(package, packagedSession =>
            {
                packagedSession["Version"] = 17;
                packagedSession.Remove("MatrixAreaGroups");
                packagedSession.Remove("MatrixClipGroups");
            });
            var schema17Package = await SessionPackage.ImportAsync(package, Path.Combine(directory.FullName, "schema17"), engine.Limits);
            Assert.Equal(MixerProject.CurrentVersion, schema17Package.Project.Version);
            Assert.Equal(new[] { first, last }, schema17Package.Project.MatrixGroups);
            Assert.Empty(schema17Package.Project.MatrixAreaGroups);
            Assert.Empty(schema17Package.Project.MatrixClipGroups);

            legacy["Version"] = 16;
            legacy.Remove("MatrixGroups");
            await File.WriteAllTextAsync(session, legacy.ToJsonString(), Encoding.UTF8);
            var migrated = await ProjectStorage.LoadAsync(session, engine.Limits);
            Assert.Equal(MixerProject.CurrentVersion, migrated.Version);
            Assert.Empty(migrated.MatrixGroups);
            Assert.Equal(saved.Layers.Select(layer => layer.Id), migrated.Layers.Select(layer => layer.Id));
            Assert.Equal(saved.Layers.SelectMany(layer => layer.Clips).Select(clip => clip?.Id),
                migrated.Layers.SelectMany(layer => layer.Clips).Select(clip => clip?.Id));

            RewritePackage(package, packagedSession =>
            {
                packagedSession["Version"] = 16;
                packagedSession.Remove("MatrixGroups");
            });
            var legacyPackage = await SessionPackage.ImportAsync(package, Path.Combine(directory.FullName, "legacy"), engine.Limits);
            Assert.Equal(MixerProject.CurrentVersion, legacyPackage.Project.Version);
            Assert.Empty(legacyPackage.Project.MatrixGroups);
            Assert.Equal(saved.Resources.Select(resource => resource.Id), legacyPackage.Project.Resources.Select(resource => resource.Id));
        }
        finally
        {
            directory.Delete(recursive: true);
        }

        void AssertClipGroup(MixerProject project)
        {
            var restored = Assert.Single(project.MatrixClipGroups);
            Assert.Equal(clipGroup.Id, restored.Id);
            Assert.Equal(clipGroup.Name, restored.Name);
            Assert.Equal(clipGroup.Color, restored.Color);
            Assert.Equal(clipGroup.ClipIds.ToArray(), restored.ClipIds.ToArray());
            Assert.Equal(placed.Id, project.Layers[3].Clips[62]!.Id);
        }
    }

    private static string? Apply(MixerEngine engine, ImmutableArray<MatrixColumnGroup> groups) =>
        engine.ApplyMatrixGroups(engine.Project, engine.Project.MatrixGroups, groups, engine.PerformanceLockRevision);

    private static void RewritePackage(string path, Action<JsonObject> edit)
    {
        using var archive = ZipFile.Open(path, ZipArchiveMode.Update);
        var session = ReadJson(archive, "session.mix.json");
        edit(session);
        var bytes = Encoding.UTF8.GetBytes(session.ToJsonString());
        Replace(archive, "session.mix.json", bytes);
        var manifest = ReadJson(archive, "manifest.json");
        manifest["SessionLength"] = bytes.Length;
        manifest["SessionSha256"] = Convert.ToHexString(SHA256.HashData(bytes));
        Replace(archive, "manifest.json", Encoding.UTF8.GetBytes(manifest.ToJsonString()));
    }

    private static JsonObject ReadJson(ZipArchive archive, string name)
    {
        using var entry = archive.GetEntry(name)!.Open();
        return JsonNode.Parse(entry)!.AsObject();
    }

    private static void Replace(ZipArchive archive, string name, byte[] bytes)
    {
        archive.GetEntry(name)!.Delete();
        using var entry = archive.CreateEntry(name).Open();
        entry.Write(bytes);
    }
}
