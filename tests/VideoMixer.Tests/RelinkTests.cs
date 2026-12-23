using VideoMixer.Core;
using VideoMixer.Media;
using Xunit;

namespace VideoMixer.Tests;

public sealed class RelinkTests
{
    private static ClipDefinition Source(string name) => new() { Name = name, Source = Path.GetFullPath(name+".mp4"), Kind = SourceKind.Video, Attribution = "Original author" };

    [Fact]
    public void RelinkingAllPlacementsPreservesObjectsLiveValuesMappingsAndUndoCommands()
    {
        var e = new MixerEngine(); var layer = e.Project.Layers[0]; var other = e.Project.Layers[1];
        e.SetClip(layer.Id,0,Source("old")); var clip = layer.Clips[0]!; var resource = clip.ResourceId!.Value;
        e.PlaceResources([resource],other.Id,0); var otherClip = other.Clips[0]!;
        var fx = e.AddEffect(new(EffectScope.Clip,layer.Id,clip.Id),EffectKind.Invert)!;
        e.Bind(new("Knob",MidiMessageKind.ControlChange,0,1,127),new(ControlAction.EffectMix,layer.Id,EffectId:fx.Id));
        var binding = Assert.Single(e.Project.MidiBindings);
        e.Execute(new(ControlAction.LaunchClip,layer.Id)); e.Execute(new(ControlAction.PauseLayer,layer.Id));
        e.ClearHistory(); e.RenameClip(layer.Id,clip.Id,"Custom name");
        var revision = layer.PlaybackRevision; var time = layer.TimeSeconds; var target = Path.GetFullPath("moved.mp4");
        var result = e.RelinkResources(new Dictionary<Guid,string> { [resource] = target });
        Assert.True(result.Success); Assert.Equal(1,result.Resources); Assert.Equal(2,result.Clips); Assert.Equal(2,e.UndoCount);
        Assert.Same(clip,layer.ActiveClip); Assert.Same(otherClip,other.Clips[0]); Assert.Same(fx,clip.Effects[0]);
        Assert.Equal(target,clip.Source); Assert.Equal(target,otherClip.Source); Assert.Equal("Custom name",clip.Name);
        e.Execute(new(ControlAction.EffectMix,layer.Id,EffectId:fx.Id),.23); e.Execute(new(ControlAction.LayerOpacity,layer.Id),.4);
        clip.EffectsEnabled = false; clip.PadColor = 53; e.Project.Blackout = true;
        Assert.True(e.Undo()); Assert.Equal(Source("old").Source,clip.Source); Assert.Equal(clip.Source,otherClip.Source);
        Assert.Equal(.23,fx.Mix); Assert.Equal(.4,layer.Opacity); Assert.False(clip.EffectsEnabled); Assert.Equal(53,clip.PadColor);
        Assert.True(e.Project.Blackout); Assert.Equal(revision,layer.PlaybackRevision); Assert.Equal(time,layer.TimeSeconds); Assert.True(layer.Paused);
        Assert.Same(binding,Assert.Single(e.Project.MidiBindings)); Assert.Equal("Original author",clip.Attribution);
        Assert.True(e.Undo()); Assert.Equal("old",clip.Name); Assert.True(e.Redo()); Assert.Equal("Custom name",clip.Name);
        Assert.True(e.Redo()); Assert.Equal(target,clip.Source); Assert.Same(clip,layer.ActiveClip);
        e.StopAll(); e.Undo(); e.Redo(); Assert.Null(layer.ActiveClip); Assert.Null(other.ActiveClip);
        ProjectStorage.Validate(e.Project,e.Limits);
    }

    [Fact]
    public void RelinkingRejectsWholeDuplicateOrStaleBatchesAndAllowsSourceSwaps()
    {
        var e = new MixerEngine(); var ids = e.AddResources([Source("a"),Source("b")]).ResourceIds;
        var before = e.Project.Resources.ToArray(); e.ClearHistory();
        Assert.False(e.RelinkResources(new Dictionary<Guid,string> { [ids[0]] = before[1].Source }).Success);
        Assert.False(e.RelinkResources(new Dictionary<Guid,string> { [ids[0]] = Source("new").Source, [Guid.NewGuid()] = Source("x").Source }).Success);
        Assert.False(e.RelinkResources(new Dictionary<Guid,string> { [ids[0]] = "relative.mp4" }).Success);
        Assert.Equal(before,e.Project.Resources); Assert.Equal(0,e.UndoCount);
        Assert.True(e.RelinkResources(new Dictionary<Guid,string> { [ids[0]] = before[0].Source }).Success); Assert.Equal(0,e.UndoCount);
        Assert.True(e.RelinkResources(new Dictionary<Guid,string> { [ids[0]] = before[1].Source, [ids[1]] = before[0].Source }).Success);
        Assert.Equal(before.Reverse().Select(r => r.Source),e.Project.Resources.Select(r => r.Source));
        e.Undo(); Assert.Equal(before,e.Project.Resources); e.Redo(); ProjectStorage.Validate(e.Project,e.Limits);
        e.SeedDemo(); Assert.False(e.RelinkResources(new Dictionary<Guid,string> { [e.Project.Resources[0].Id] = Source("x").Source }).Success);
    }

    [Fact]
    public void SearchDistinguishesUniqueAbsentAmbiguousAndConflictingNamesWithoutChangingSources()
    {
        using var files = new TestMediaFolder();
        var unique = files.Write("nested/unique.mp4","fixture"); files.Write("a/duplicate.mp4",""); files.Write("b/duplicate.mp4","");
        var shared = files.Write("shared.mp4",""); var existing = files.Write("existing.mp4","");
        var missing = new[] { "unique", "absent", "duplicate", "shared", "existing" }.Select(n => MediaResource.FromClip(Source("missing/"+n))).ToList();
        missing.Add(MediaResource.FromClip(Source("another/shared")));
        var all = missing.Append(MediaResource.FromClip(Source("exists") with { Source = existing })).ToArray();
        var plan = RelinkPlanner.Search(files.Root,missing,all);
        Assert.Equal(5,plan.FilesScanned); Assert.Equal(unique,plan.Candidates[0].Replacement); Assert.Empty(plan.Candidates[1].Matches);
        Assert.Equal(2,plan.Candidates[2].Matches.Count); Assert.Null(plan.Candidates[2].Replacement);
        Assert.All(plan.Candidates.Skip(3),c => { Assert.Null(c.Replacement); Assert.Contains("Conflict",c.Status); });
        Assert.All(missing,r => Assert.False(File.Exists(r.Source))); Assert.True(File.Exists(shared));
        using var stop = new CancellationTokenSource(); stop.Cancel();
        Assert.Throws<OperationCanceledException>(() => RelinkPlanner.Search(files.Root,missing,all,stop.Token));
    }

    [Fact]
    public async Task ReplacementValidationIsCancellableAndRejectsTypeChangesAndCorruptMedia()
    {
        using var files = new TestMediaFolder(); var probes = new MediaProbeCache(FfmpegLocator.FindProbe());
        var resource = MediaResource.FromClip(Source("old"));
        var wrong = files.Write("wrong.png","bad"); var corrupt = files.Write("corrupt.mp4","not a video");
        await Assert.ThrowsAsync<InvalidDataException>(() => RelinkValidation.PrepareAsync([new(resource,[wrong],wrong,"")],probes));
        await Assert.ThrowsAsync<InvalidDataException>(() => RelinkValidation.PrepareAsync([new(resource,[corrupt],corrupt,"")],probes));
        using var stop = new CancellationTokenSource(); stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => RelinkValidation.PrepareAsync([new(resource,[corrupt],corrupt,"")],probes,stop.Token));
        Assert.Null(probes.GetCached(SourceKind.Video,corrupt)); Assert.Equal(Source("old").Source,resource.Source);
    }

    [Fact]
    public async Task RelinkingRestartsOnlyAffectedDecoderAndPreservesPausedFirstFrame()
    {
        using var files = new TestMediaFolder();
        var demo = DemoLibrary.Load(DemoLibrary.FindDirectory()!).First(c => c.Kind == SourceKind.Image);
        var replacement = files.Copy(demo.Source,"moved.png");
        var e = new MixerEngine(); var a = e.Project.Layers[0]; var b = e.Project.Layers[1];
        e.SetClip(a.Id,0,demo); var other = DemoLibrary.Load(DemoLibrary.FindDirectory()!).First(c => c.Kind == SourceKind.Image && c.Source != demo.Source);
        e.SetClip(b.Id,0,other); e.Execute(new(ControlAction.LaunchClip,a.Id)); e.Execute(new(ControlAction.LaunchClip,b.Id));
        e.Execute(new(ControlAction.PauseLayer,a.Id)); using var pool = new MediaPool(); pool.Synchronize(e.Project);
        var original = pool.FrameFor(a.Id); var untouched = pool.FrameFor(b.Id); var clip = a.ActiveClip!;
        Assert.True(e.RelinkResources(new Dictionary<Guid,string> { [clip.ResourceId!.Value] = replacement }).Success); pool.Synchronize(e.Project);
        var changed = pool.FrameFor(a.Id)!;
        Assert.NotSame(original,changed); Assert.Same(untouched,pool.FrameFor(b.Id)); Assert.Same(clip,a.ActiveClip); Assert.True(a.Paused);
        for (var i = 0; i < 150 && changed.Version == 0 && pool.ErrorFor(a.Id) is null; i++) await Task.Delay(30);
        Assert.Null(pool.ErrorFor(a.Id)); Assert.True(changed.Version > 0);
        var version = changed.Version; await Task.Delay(80); Assert.Equal(version,changed.Version);
        e.Undo(); pool.Synchronize(e.Project); Assert.NotSame(changed,pool.FrameFor(a.Id)); Assert.Same(untouched,pool.FrameFor(b.Id));
        e.StopAll(); e.Redo(); pool.Synchronize(e.Project); Assert.Null(pool.FrameFor(a.Id));
    }
}

internal sealed class TestMediaFolder : IDisposable
{
    public string Root { get; } = Path.Combine(Path.GetTempPath(),"VideoMixer-test-"+Guid.NewGuid());
    public TestMediaFolder() => Directory.CreateDirectory(Root);
    public string Write(string relative,string text) { var path = Path.GetFullPath(Path.Combine(Root,relative)); Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllText(path,text); return path; }
    public string Copy(string source,string name) { var target = Path.Combine(Root,name); File.Copy(source,target); return target; }
    public void Dispose()
    {
        var absolute = Path.GetFullPath(Root);
        if (!absolute.StartsWith(Path.GetFullPath(Path.GetTempPath()),StringComparison.OrdinalIgnoreCase) || !Path.GetFileName(absolute).StartsWith("VideoMixer-test-"))
            throw new InvalidOperationException("Unexpected test cleanup path.");
        Directory.Delete(absolute,true);
    }
}
