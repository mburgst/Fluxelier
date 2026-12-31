using Fluxelier.Core;
using Fluxelier.Media;
using Xunit;

namespace Fluxelier.Tests;

public sealed class CollectFolderTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("Fluxelier-collection-").FullName;
    private readonly MixerEngine _engine = new();

    private ClipDefinition Original(string file, byte marker = 4)
    {
        var path = Path.Combine(_root, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, [marker, 2, 3]);
        return new() { Name = file, Kind = SourceKind.Video, Source = path };
    }

    private Task<SessionPackage.FolderPlan> Review() =>
        SessionPackage.ReviewFolderAsync(_root, _engine.Project, _engine.Limits);

    [Fact]
    public async Task UsedSelectionTravelsWithPatchInputsAndOneCopyPerOriginal()
    {
        var files = new[] { Original("a/intro.mov"), Original("b/intro.mov", 9), Original("unused.mov") };
        var ids = _engine.AddResources(files).ResourceIds;
        var project = _engine.Project;
        var layer = project.Layers[0];
        Assert.True(_engine.PlaceResources([ids[0]], layer.Id, 0).Success);
        Assert.True(_engine.PlaceResources([ids[0]], project.Layers[1].Id, 0).Success);
        var input = new PatchNode(PatchNodeKind.Input, 20, 20) { ResourceId = ids[1] };
        var output = new PatchNode(PatchNodeKind.Output, 360, 20) { Inputs = [new(input.Id)] };
        Assert.True(_engine.InsertPatch(layer.Id, 1, "Split", new([input, output])).Success);
        project.Resources[0] = project.Resources[0] with { Proxy = new(Path.Combine(_root, "local.mp4"), 3, 5, 6, 9) };
        _engine.Execute(new(ControlAction.LaunchClip, layer.Id));
        project.MidiBindings.Add(new("Keys", MidiMessageKind.ControlChange, 0, 17, new(ControlAction.LayerOpacity, layer.Id)));
        var live = layer.ActiveClip;
        var history = _engine.UndoCount;
        var plan = await Review();
        Assert.Equal(9, plan.Library.MediaBytes);
        Assert.Equal(6, plan.Used.MediaBytes);
        Assert.Equal(2, plan.Used.Originals.Length);
        Assert.True(plan.Used.Fits(plan.Used.RequiredBytes));
        Assert.False(plan.Used.Fits(plan.Used.RequiredBytes - 1));
        var json = await plan.Used.PublishAsync(plan.Destination);
        Assert.Same(live, layer.ActiveClip);
        Assert.Equal(history, _engine.UndoCount);
        Assert.NotNull(project.Resources[0].Proxy);
        Assert.Equal(3, project.Resources.Count);
        var saved = ProjectStorage.Deserialize(await File.ReadAllBytesAsync(json));
        Assert.All(saved.Resources, r => { Assert.False(Path.IsPathRooted(r.Source)); Assert.Null(r.Proxy); });
        Assert.All(saved.Layers, row => Assert.Null(row.ActiveClip));
        foreach (var clip in files) File.Delete(clip.Source);
        var moved = Path.Combine(_root, "Other computer");
        Directory.Move(plan.Destination, moved);
        var opened = await ProjectStorage.LoadAsync(Path.Combine(moved, Path.GetFileName(json)), _engine.Limits);
        Assert.Equal(project.MidiBindings, opened.MidiBindings);
        Assert.Equal(ids.Take(2), opened.Resources.Select(r => r.Id));
        Assert.Equal(4, File.ReadAllBytes(opened.Resources[0].Source)[0]);
        Assert.Equal(9, File.ReadAllBytes(opened.Resources[1].Source)[0]);
        Assert.Equal(opened.Resources[0].Source, opened.Layers[0].Clips[0]!.Source);
        Assert.Contains(ResourceCatalog.EnumerateUses(opened), use => use.ResourceId == ids[1] && use.Clip.Patch is not null);
    }

    [Fact]
    public async Task AllIncludesUnplacedFilesAndFreezesEditsBeforeWorkerStarts()
    {
        _engine.AddResources([Original("backup.mp4")]);
        _engine.Project.Name = "Show";
        _engine.Project.MasterOpacity = .7;
        var review = Review();
        _engine.Project.Resources.Clear();
        _engine.Project.MasterOpacity = .2;
        var plan = await review;
        var path = await plan.Library.PublishAsync(plan.Destination);
        var opened = await ProjectStorage.LoadAsync(path, _engine.Limits);
        Assert.Single(opened.Resources);
        Assert.True(File.Exists(opened.Resources[0].Source));
        Assert.Equal(.7, opened.MasterOpacity);
        Assert.Empty(plan.Used.Originals);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MissingOrEmptyOriginalBlocksOnlyTheAffectedScope(bool missing)
    {
        var clip = Original("unused.mp4");
        _engine.AddResources([clip]);
        if (missing) File.Delete(clip.Source);
        else File.WriteAllBytes(clip.Source, []);
        var plan = await Review();
        Assert.False(plan.Library.Fits(null));
        Assert.Equal(1, plan.Library.Problems);
        await Assert.ThrowsAsync<InvalidDataException>(() => plan.Library.PublishAsync(plan.Destination));
        Assert.True(plan.Used.Fits(null));
        var path = await plan.Used.PublishAsync(plan.Destination);
        Assert.True(File.Exists(path));
        Assert.Empty((await ProjectStorage.LoadAsync(path, _engine.Limits)).Resources);
    }

    [Fact]
    public async Task NoOverwriteEvenWhenTheNameIsTakenAfterReview()
    {
        _engine.Project.Name = "../Tour";
        var first = await Review();
        Assert.Equal(_root, Path.GetDirectoryName(first.Destination));
        Directory.CreateDirectory(first.Destination);
        var other = Path.Combine(first.Destination, "session.mix.json");
        await File.WriteAllTextAsync(other, "keep");
        await Assert.ThrowsAsync<IOException>(() => first.Used.PublishAsync(first.Destination));
        var second = await Review();
        Assert.NotEqual(first.Destination, second.Destination);
        Assert.True(File.Exists(await second.Used.PublishAsync(second.Destination)));
        Assert.Equal("keep", await File.ReadAllTextAsync(other));
    }

    [Fact]
    public async Task SourceVersionIsCheckedAgainAfterTheReview()
    {
        var file = Original("test.mp4");
        _engine.AddResources([file]);
        var plan = await Review();
        File.SetLastWriteTimeUtc(file.Source, File.GetLastWriteTimeUtc(file.Source).AddMinutes(-5));
        await Assert.ThrowsAsync<IOException>(() => plan.Library.PublishAsync(plan.Destination));
        Assert.Empty(Directory.GetDirectories(_root));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CancellationAndSourceChangesNeverPublishAPartialFolder(bool cancel)
    {
        var clip = Original("clip.mp4");
        _engine.AddResources([clip]);
        var plan = await Review();
        using var stop = new CancellationTokenSource();
        var report = new Report(value =>
        {
            if (value.Files != 1) return;
            if (cancel) stop.Cancel();
            else File.AppendAllText(clip.Source, "late change");
        });
        var result = plan.Library.PublishAsync(plan.Destination, stop.Token, report);
        if (cancel) await Assert.ThrowsAnyAsync<OperationCanceledException>(() => result);
        else await Assert.ThrowsAsync<IOException>(() => result);
        Assert.Empty(Directory.GetDirectories(_root));
        Assert.True(File.Exists(clip.Source));
    }

    private sealed class Report(Action<PackageProgress> report) : IProgress<PackageProgress>
    {
        void IProgress<PackageProgress>.Report(PackageProgress value) => report(value);
    }

    public void Dispose() => Directory.Delete(_root, true);
}
