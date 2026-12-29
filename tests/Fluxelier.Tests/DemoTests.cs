using System.Security.Cryptography;
using System.Text.Json;
using Fluxelier.Core;
using Fluxelier.Media;
using Xunit;

namespace Fluxelier.Tests;

public sealed class DemoTests
{
    private static string Pack => DemoLibrary.FindDirectory() ?? throw new IOException("Demo pack missing.");
    [Fact]
    public void CoreDemoContainsEachGeneratorOnceAndKeepsOtherLayersEmpty()
    {
        var engine = new MixerEngine(); engine.SeedDemo();
        var clips = engine.Project.Layers.SelectMany(l => l.Clips).OfType<ClipDefinition>().ToArray();
        Assert.Equal(GeneratorCatalog.StarterNames,clips.Select(c => c.Source)); Assert.Equal(8,clips.Select(c => c.Id).Distinct().Count());
        Assert.Contains(GeneratorCatalog.HudScanner, GeneratorCatalog.Names);
        Assert.Equal(8,engine.Project.Resources.Count); Assert.Equal(0,engine.Project.Layers[0].ActiveSlot);
        Assert.All(engine.Project.Layers.Skip(1),l => { Assert.All(l.Clips,Assert.Null); Assert.Null(l.ActiveClip); });
        Assert.Equal(0,engine.UndoCount);
    }
    [Fact]
    public void StarterLayoutHasThirtyTwoUniqueSourcesNamesAndPlacementsInFourRows()
    {
        var project = DemoLibrary.CreateStarterProject(Pack); var clips = project.Layers.SelectMany(l => l.Clips).OfType<ClipDefinition>().ToArray();
        Assert.Equal(32,clips.Length); Assert.Equal(32,clips.Select(c => c.Id).Distinct().Count());
        Assert.Equal(32,clips.Select(c => c.ResourceId).Distinct().Count()); Assert.Equal(32,clips.Select(c => c.Name).Distinct().Count());
        Assert.Equal(32,clips.Select(c => ResourceCatalog.Key(c.Kind,c.Source)).Distinct().Count());
        Assert.Equal(new[] { "Generators","Motion","Stills","Shaders" },project.Layers.Take(4).Select(l => l.Name));
        Assert.All(project.Layers.Take(4),l => Assert.Equal(8,l.Clips.OfType<ClipDefinition>().Count()));
        Assert.All(project.Layers.Skip(4),l => Assert.All(l.Clips,Assert.Null));
        Assert.Single(project.Layers,l => l.ActiveClip is not null); Assert.Equal(SourceKind.Generator,project.Layers[0].ActiveClip!.Kind);
        Assert.Equal(5,clips.Count(c => c.Kind == SourceKind.Video)); Assert.Equal(3,clips.Count(c => c.Kind == SourceKind.Gif));
        Assert.Equal(8,clips.Count(c => c.Kind == SourceKind.Image)); Assert.Equal(8,clips.Count(c => c.Kind == SourceKind.Shader));
        ProjectStorage.Validate(project,new());
    }
    [Fact]
    public void MissingDemoInsertionSkipsOtherLayersAndInputDuplicatesButAllowsExplicitCopies()
    {
        var engine = new MixerEngine(); engine.SeedDemo(); var demos = DemoLibrary.Load(Pack); var target = engine.Project.Layers[1];
        engine.SetClip(engine.Project.Layers[2].Id,0,demos[0]); engine.AddResources([demos[1]]); engine.ClearHistory();
        var original = engine.Project.Layers[0].ActiveClip; var revision = engine.Project.Layers[0].PlaybackRevision;
        var result = engine.InsertMissingSources(target.Id,0,demos.Concat([MixerEngine.CopyClip(demos[1])]).ToArray());
        Assert.True(result.Success); Assert.Equal(23,result.ClipIds.Count); Assert.Equal(1,engine.UndoCount);
        Assert.Equal(demos.Skip(1).Select(c => c.Source),target.Clips.OfType<ClipDefinition>().Select(c => c.Source));
        var repeat = engine.InsertMissingSources(engine.Project.Layers[3].Id,0,DemoLibrary.Load(Pack));
        Assert.True(repeat.Success); Assert.Empty(repeat.ClipIds); Assert.Equal(1,engine.UndoCount);
        Assert.Same(original,engine.Project.Layers[0].ActiveClip); Assert.Equal(revision,engine.Project.Layers[0].PlaybackRevision);
        engine.Undo(); Assert.All(target.Clips,Assert.Null); Assert.NotNull(engine.Project.Layers[2].Clips[0]);
        Assert.Contains(engine.Project.Resources,r => r.Source == demos[1].Source); engine.Redo(); Assert.Equal(23,target.Clips.OfType<ClipDefinition>().Count());
        Assert.True(engine.PlaceResources([demos[0].ResourceId!.Value],engine.Project.Layers[3].Id,0).Success);
        Assert.Equal(2,engine.Project.Layers.SelectMany(l => l.Clips).OfType<ClipDefinition>().Count(c => c.Source == demos[0].Source));
    }
    [Fact]
    public void DemoInsertionAtCapacityIsAtomicAndNeverSpills()
    {
        var engine = new MixerEngine(); var target = engine.Project.Layers[0]; var demos = DemoLibrary.Load(Pack);
        var occupied = Enumerable.Range(0,60).Select(i => new ClipDefinition { Name = "Occupied "+i,Kind = SourceKind.Generator,Source = "Aurora" }).ToArray();
        engine.InsertClips(target.Id,0,occupied); engine.ClearHistory(); var resources = engine.Project.Resources.Count;
        var result = engine.InsertMissingSources(target.Id,0,demos);
        Assert.False(result.Success); Assert.Equal(occupied,target.Clips.OfType<ClipDefinition>()); Assert.Equal(0,engine.UndoCount);
        Assert.Equal(resources,engine.Project.Resources.Count); Assert.All(engine.Project.Layers.Skip(1),l => Assert.All(l.Clips,Assert.Null));
    }
    [Fact]
    public void DeletingOneDemoMakesOnlyThatSourceEligibleAgainAndRedoKeepsIdentity()
    {
        var engine = new MixerEngine(); engine.Load(DemoLibrary.CreateStarterProject(Pack)); var layer = engine.Project.Layers[2]; var removed = layer.Clips[0]!;
        engine.DeleteClips(layer.Id,[removed.Id]); engine.ClearHistory();
        var restored = engine.InsertMissingSources(engine.Project.Layers[6].Id,0,DemoLibrary.Load(Pack));
        Assert.True(restored.Success); Assert.Single(restored.ClipIds); Assert.Equal(removed.ResourceId,engine.Project.Layers[6].Clips[0]!.ResourceId);
        Assert.NotEqual(removed.Id,engine.Project.Layers[6].Clips[0]!.Id); Assert.Null(engine.Project.Layers[6].ActiveClip);
        Assert.All(layer.Clips.Take(1),Assert.Null); engine.Undo(); Assert.Null(engine.Project.Layers[6].Clips[0]); engine.Redo();
        Assert.Equal(restored.ClipIds[0],engine.Project.Layers[6].Clips[0]!.Id);
    }
    [Fact]
    public void PackFilesHaveDistinctContentsAndCoverSevenFileFormats()
    {
        var demos = DemoLibrary.Load(Pack); Assert.Equal(24,demos.Count);
        Assert.Equal(24,demos.Select(c => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(c.Source)))).Distinct().Count());
        Assert.Equal(new[] { ".bmp",".frag",".gif",".jpg",".mp4",".png",".webp" },demos.Select(c => Path.GetExtension(c.Source)).Distinct().Order());
        Assert.All(demos,c => Assert.Contains("MIT",c.Attribution!));
    }
    [Fact]
    public async Task PackMediaHasValidDimensionsAndNewImageFormatsPreservePixelsAndAlpha()
    {
        var demos = DemoLibrary.Load(Pack); var probe = new MediaProbeCache(FfmpegLocator.FindProbe());
        foreach (var clip in demos.Where(c => c.Kind != SourceKind.Shader))
        {
            var info = await probe.ReadAsync(clip.Kind,clip.Source);
            Assert.True(info.Width > 0 && info.Height > 0 && info.Bytes > 0);
            if (clip.Kind is SourceKind.Video or SourceKind.Gif) Assert.InRange(info.DurationSeconds!.Value,3.9,4.1);
        }
        foreach (var name in new[] { "Cyan blueprint","Petal glass","Paper cut" })
        {
            var poster = await ThumbnailExtractor.ExtractAsync(demos.Single(c => c.Name == name),FfmpegLocator.Find()!);
            Assert.Equal(ThumbnailExtractor.Width*ThumbnailExtractor.Height*4,poster.Rgba.Length); Assert.True(poster.Rgba.Where((_,i) => i%4 != 3).Max() > 80);
            var alpha = poster.Rgba.Where((_,i) => i%4 == 3).ToArray();
            if (name != "Cyan blueprint") { Assert.Contains(alpha,a => a < 10); Assert.Contains(alpha,a => a > 100); }
        }
    }
    [Fact]
    public void ManifestRejectsRepeatedPathsNamesAndEscapingEntries()
    {
        using var folder = new TestMediaFolder(); folder.Write("sample.frag","void mainImage(out vec4 c,in vec2 p){c=vec4(1.0);}");
        var manifest = Path.Combine(folder.Root,"manifest.json");
        void Write(params DemoLibrary.DemoEntry[] entries) => File.WriteAllText(manifest,JsonSerializer.Serialize(entries));
        Write(new("sample.frag","One"),new("./sample.frag","Two")); Assert.Throws<InvalidDataException>(() => DemoLibrary.Load(folder.Root));
        Write(new("sample.frag","One"),new("sample.frag","one")); Assert.Throws<InvalidDataException>(() => DemoLibrary.Load(folder.Root));
        Write(new DemoLibrary.DemoEntry("../outside.frag","Outside")); Assert.Throws<InvalidDataException>(() => DemoLibrary.Load(folder.Root));
    }
}
