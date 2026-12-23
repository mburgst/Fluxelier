using System.Text.Json;
using VideoMixer.Core;
using VideoMixer.Media;
using Xunit;

namespace VideoMixer.Tests;

public class ResourceTests
{
    private static ClipDefinition Source(string name) => new() { Name = name, Kind = SourceKind.Video, Source = Path.GetFullPath(name+".mp4") };
    [Fact]
    public void DemoAndDirectImportsShareResourcesButPlacementsHaveIndependentState()
    {
        var e = new MixerEngine(); e.SeedDemo();
        Assert.Equal(8,e.Project.Resources.Count);
        var first = e.Project.Layers[0].Clips[0]!;
        var address = new EffectAddress(EffectScope.Clip,e.Project.Layers[0].Id,first.Id);
        e.AddEffect(address,EffectKind.Invert);
        var layer = e.Project.Layers[3];
        var result = e.PlaceResources([first.ResourceId!.Value],layer.Id,0);
        Assert.True(result.Success); Assert.Equal(8,e.Project.Resources.Count);
        Assert.NotEqual(first.Id,layer.Clips[0]!.Id); Assert.Empty(layer.Clips[0]!.Effects); Assert.Null(layer.ActiveClip);
        e.SetClip(layer.Id,1,Source("sample")); e.SetClip(layer.Id,2,Source("sample"));
        Assert.Equal(layer.Clips[1]!.ResourceId,layer.Clips[2]!.ResourceId); Assert.Equal(9,e.Project.Resources.Count);
        ProjectStorage.Validate(e.Project,e.Limits);
    }
    [Fact]
    public void LibraryImportIsDeduplicatedUndoableAndDoesNotChangePlayback()
    {
        var e = new MixerEngine(); e.SeedDemo(); var layer = e.Project.Layers[0]; var active = layer.ActiveClip;
        var import = e.AddResources([Source("a"),Source("b"),Source("a")]);
        Assert.True(import.Success); Assert.Equal(2,import.Added); Assert.Equal(2,import.ResourceIds.Count);
        var ids = e.Project.Resources.Select(r => r.Id).ToArray(); Assert.Equal(1,e.UndoCount);
        Assert.Same(active,layer.ActiveClip); e.Undo(); Assert.Equal(8,e.Project.Resources.Count); Assert.Same(active,layer.ActiveClip);
        e.Redo(); Assert.Equal(ids,e.Project.Resources.Select(r => r.Id));
        var count = e.UndoCount; var repeated = e.AddResources([Source("a")]); Assert.Equal(0,repeated.Added); Assert.Equal(count,e.UndoCount);
    }
    [Fact]
    public void ResourcePlacementIsAtomicAtCapacityAndNeverSpills()
    {
        var e = new MixerEngine(); var l = e.Project.Layers[0];
        var resources = e.AddResources(Enumerable.Range(0,65).Select(i => Source("clip"+i))).ResourceIds;
        e.ClearHistory();
        Assert.False(e.PlaceResources(resources,l.Id,0).Success); Assert.Equal(0,e.UndoCount);
        Assert.True(e.PlaceResources(resources.Take(64),l.Id,0,preview:true).Success); Assert.Equal(8,e.SlotCount);
        Assert.True(e.PlaceResources(resources.Take(64),l.Id,0).Success); Assert.Equal(64,e.SlotCount);
        var before = l.Clips.ToArray(); var count = e.UndoCount;
        Assert.False(e.PlaceResources([resources.Last()],l.Id,20).Success);
        Assert.Equal(before,l.Clips); Assert.Equal(count,e.UndoCount);
        Assert.All(e.Project.Layers.Skip(1),layer => Assert.All(layer.Clips,clip => Assert.Null(clip)));
        e.Undo(); Assert.All(l.Clips,clip => Assert.Null(clip)); Assert.Equal(65,e.Project.Resources.Count);
    }
    [Fact]
    public void RemovingReferencedResourcesFailsAtomicallyAndUnusedRemovalCanBeUndone()
    {
        var e = new MixerEngine(); var l = e.Project.Layers[0];
        var resources = e.AddResources([Source("used"),Source("unused")]).ResourceIds;
        e.PlaceResources([resources[0]],l.Id,0);
        Assert.False(e.RemoveResources(resources).Success); Assert.Equal(2,e.Project.Resources.Count);
        Assert.True(e.RemoveResources([resources[1]]).Success); Assert.Single(e.Project.Resources);
        e.Undo(); Assert.Equal(resources,e.Project.Resources.Select(r => r.Id));
        e.DeleteClips(l.Id,[l.Clips[0]!.Id]); Assert.True(e.RemoveResources(resources).Success);
        Assert.Empty(e.Project.Resources); e.Undo(); e.Undo();
        Assert.NotNull(l.Clips[0]); Assert.Null(l.ActiveClip); ProjectStorage.Validate(e.Project,e.Limits);
    }
    [Fact]
    public void LibraryLimitRejectsWholeImportsAndClipInsertsWithoutPartialRegistration()
    {
        var e = new MixerEngine();
        Assert.True(e.AddResources(Enumerable.Range(0,ResourceCatalog.Maximum).Select(i => Source("resource"+i))).Success);
        e.ClearHistory();
        Assert.False(e.AddResources([Source("resource0"),Source("one-more")]).Success);
        Assert.False(e.InsertClips(e.Project.Layers[0].Id,0,[Source("one-more")]).Success);
        Assert.Equal(ResourceCatalog.Maximum,e.Project.Resources.Count); Assert.Equal(0,e.UndoCount);
        Assert.All(e.Project.Layers[0].Clips,c => Assert.Null(c));
    }
    [Fact]
    public async Task ResourceSessionsRoundtripUnplacedMediaRelativePathsAndStableIds()
    {
        var e = new MixerEngine(); var root = Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString()); Directory.CreateDirectory(root);
        var path = Path.Combine(root,"session.mix.json");
        try
        {
            var ids = e.AddResources([Source("placed") with { Source = Path.Combine(root,"placed.mp4"), OriginUrl = "https://example.org/video", Attribution = "Author" },
                Source("unused") with { Source = Path.Combine(root,"unused.mp4") }]).ResourceIds;
            e.PlaceResources([ids[0]],e.Project.Layers[0].Id,0);
            await ProjectStorage.SaveAsync(path,e.Project); var text = await File.ReadAllTextAsync(path);
            Assert.Contains("\"Source\": \"placed.mp4\"",text); Assert.Contains("\"Source\": \"unused.mp4\"",text);
            var loaded = await ProjectStorage.LoadAsync(path,e.Limits);
            Assert.Equal(MixerProject.CurrentVersion,loaded.Version); Assert.Equal(ids,loaded.Resources.Select(r => r.Id));
            Assert.Equal(ids[0],loaded.Layers[0].Clips[0]!.ResourceId); Assert.Equal("Author",loaded.Resources[0].Attribution);
            Assert.Equal(Path.Combine(root,"unused.mp4"),loaded.Resources[1].Source);
        }
        finally { File.Delete(path); Directory.Delete(root); }
    }
    [Fact]
    public async Task LegacySessionMigrationDeduplicatesRelativeAliasesWithoutChangingClipIds()
    {
        var e = new MixerEngine(); var l = e.Project.Layers[0]; e.Project.Version = 3;
        l.Clips[0] = Source("original") with { Source = "movie.mp4" };
        l.Clips[1] = Source("alias") with { Source = "nested/../movie.mp4" };
        var clipIds = l.Clips.Take(2).Select(c => c!.Id).ToArray();
        var path = Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".mix.json");
        try
        {
            await File.WriteAllTextAsync(path,JsonSerializer.Serialize(e.Project,new JsonSerializerOptions { IgnoreReadOnlyProperties = true }));
            var loaded = await ProjectStorage.LoadAsync(path,e.Limits);
            Assert.Single(loaded.Resources); Assert.Equal(clipIds,loaded.Layers[0].Clips.Take(2).Select(c => c!.Id));
            Assert.Equal(loaded.Layers[0].Clips[0]!.ResourceId,loaded.Layers[0].Clips[1]!.ResourceId);
            Assert.Equal(MixerProject.CurrentVersion,loaded.Version);
        }
        finally { File.Delete(path); }
    }
    [Fact]
    public void MissingMismatchedAndCollidingResourceIdsAreRejected()
    {
        var e = new MixerEngine(); e.SeedDemo(); var clip = e.Project.Layers[0].Clips[0]!; var id = clip.ResourceId;
        clip.ResourceId = Guid.NewGuid(); Assert.Throws<InvalidDataException>(() => ProjectStorage.Validate(e.Project,e.Limits));
        clip.ResourceId = e.Project.Resources[1].Id; Assert.Throws<InvalidDataException>(() => ProjectStorage.Validate(e.Project,e.Limits));
        clip.ResourceId = id; var first = e.Project.Resources[0];
        e.Project.Resources[0] = first with { Id = clip.Id }; Assert.Throws<InvalidDataException>(() => ProjectStorage.Validate(e.Project,e.Limits));
        e.Project.Resources[0] = first; ProjectStorage.Validate(e.Project,e.Limits);
    }
    [Fact]
    public void BatchCancellationAndProgressDoNotReturnPartialResults()
    {
        var path = Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".png"); File.WriteAllText(path,"fixture");
        try
        {
            using var stop = new CancellationTokenSource(); var reported = new List<MediaImport.Progress>();
            var progress = new ImmediateProgress(p => { reported.Add(p); stop.Cancel(); });
            Assert.Throws<OperationCanceledException>(() => MediaImport.PrepareBatch(Enumerable.Repeat(path,40),stop.Token,progress));
            Assert.Equal(1,Assert.Single(reported).Processed); Assert.Equal(40,reported[0].Total);
            reported.Clear(); var batch = MediaImport.PrepareBatch([path,path],progress:new ImmediateProgress(reported.Add));
            Assert.Equal(2,batch.Clips.Count); Assert.Equal(2,reported.Last().Processed);
        }
        finally { File.Delete(path); }
    }
    private sealed class ImmediateProgress(Action<MediaImport.Progress> action) : IProgress<MediaImport.Progress>
    { public void Report(MediaImport.Progress value) => action(value); }
}
