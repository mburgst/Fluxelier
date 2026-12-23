using System.Collections.Immutable;
using System.Text.Json;
using VideoMixer.Core;
using VideoMixer.Media;
using Xunit;

namespace VideoMixer.Tests;

public sealed class YoutubeTests
{
    private const string Id = "aqz-KE-bpKQ";
    private const string Url = "https://www.youtube.com/watch?v="+Id;
    [Theory]
    [InlineData(Url)]
    [InlineData("http://www.youtube.com/watch?list=playlist&v=aqz-KE-bpKQ&t=15")]
    [InlineData("https://youtu.be/aqz-KE-bpKQ?si=tracking")]
    [InlineData("https://m.youtube.com/shorts/aqz-KE-bpKQ")]
    [InlineData("https://youtube.com/embed/aqz-KE-bpKQ")]
    [InlineData("https://music.youtube.com/watch?v=aqz-KE-bpKQ")]
    public void LinksAreNormalizedToExactlyOneVideo(string input) => Assert.Equal(Url,YoutubeLink.Parse(input).Url);
    [Theory]
    [InlineData("https://youtube.com.evil.test/watch?v=aqz-KE-bpKQ")]
    [InlineData("https://youtube.com@evil.test/watch?v=aqz-KE-bpKQ")]
    [InlineData("https://user@youtube.com/watch?v=aqz-KE-bpKQ")]
    [InlineData("https://youtube.com:999/watch?v=aqz-KE-bpKQ")]
    [InlineData("https://youtube.com/playlist?list=abc")]
    [InlineData("https://youtube.com/@channel")]
    [InlineData("https://youtube.com/watch?v=short")]
    [InlineData("https://youtube.com/watch?v=aqz-KE-bpKQ&v=aqz-KE-bpKQ")]
    [InlineData("file:///C:/video.mp4")]
    [InlineData("--exec calc.exe")]
    public void OtherHostsOptionsPlaylistsAndMalformedLinksAreRejected(string input) => Assert.Throws<FormatException>(() => YoutubeLink.Parse(input));

    [Fact]
    public void MetadataAndProgressRejectLiveDrmUnknownDurationsAndUntrustedIds()
    {
        var good = new Dictionary<string,object> { ["id"] = Id, ["title"] = "Test", ["duration"] = 1.0, ["uploader"] = "Author", ["license"] = "CC BY" };
        var link = YoutubeLink.Parse(Url);
        Assert.Equal("Author",YoutubeVideo.Parse(JsonSerializer.Serialize(good),link).Uploader);
        foreach (var length in new[] { 1801, 3600, 3601, 3630, 3660 })
        { good["duration"] = length; Assert.Equal(length,YoutubeVideo.Parse(JsonSerializer.Serialize(good),link).Duration); }
        foreach (var (key,value) in new (string,object)[] { ("id","other"),("_type","playlist"),("is_live",true),("is_upcoming",true),("has_drm",true),("duration",0),("duration",3661),("duration","unknown") })
        { var invalid = new Dictionary<string,object>(good) { [key] = value }; Assert.Throws<InvalidDataException>(() => YoutubeVideo.Parse(JsonSerializer.Serialize(invalid),link)); }
        Assert.Equal(.5,YtdlpSource.TryProgress("VM_PROGRESS:{\"downloaded_bytes\":50,\"total_bytes\":100}"));
        Assert.Equal(1,YtdlpSource.TryProgress("VM_PROGRESS:{\"downloaded_bytes\":120,\"total_bytes\":null,\"total_bytes_estimate\":100}"));
        Assert.Null(YtdlpSource.TryProgress("VM_PROGRESS:{\"downloaded_bytes\":5}")); Assert.Null(YtdlpSource.TryProgress("VM_PROGRESS:broken"));
    }

    [Fact]
    public void OptionalChaptersAreBoundedOrderedAndFittedToTheConfirmedDuration()
    {
        var link = YoutubeLink.Parse(Url);
        string Metadata(string chapters) => $$"""{"id":"{{Id}}","title":"Hour","duration":3630,"chapters":{{chapters}}}""";
        var video = YoutubeVideo.Parse(Metadata("""
            [{"start_time":0,"end_time":17,"title":""},{"start_time":17,"end_time":300,"title":"Scene\u0001 2"},
             {"start_time":3600,"end_time":3630,"title":"Last scene"}]
            """),link);
        Assert.Collection(video.Chapters,
            chapter => Assert.Equal(new YoutubeChapter(0,17,"Chapter 1"),chapter),
            chapter => Assert.Equal(new YoutubeChapter(17,300,"Scene 2"),chapter),
            chapter => Assert.Equal(new YoutubeChapter(3600,3630,"Last scene"),chapter));
        Assert.Equal(3629.5,video.ChaptersForDuration(3629.5)[^1].OutSeconds);
        Assert.Empty(video.ChaptersForDuration(3627));

        foreach (var malformed in new[] { "{}", "[null]", """[{"start_time":"17","end_time":20}]""",
            """[{"start_time":0,"end_time":3},{"start_time":2,"end_time":5}]""", """[{"start_time":0,"end_time":1e999}]""",
            """[{"start_time":0,"end_time":3700}]""",
            JsonSerializer.Serialize(Enumerable.Range(0,257).Select(i => new { start_time = i, end_time = i+1 })) })
            Assert.Empty(YoutubeVideo.Parse(Metadata(malformed),link).Chapters);
    }

    [Fact]
    public async Task HourLongImportPreservesTheTailForSceneDetectionAndCacheReuse()
    {
        using var files = new TestMediaFolder();
        var ffmpeg = FfmpegLocator.Find()!; var probe = FfmpegLocator.FindProbe()!;
        var input = Path.Combine(files.Root,"one-hour.mkv");
        const string scenes = "color=black:s=64x36:r=1:d=1200[a];color=white:s=64x36:r=1:d=1200[b];" +
            "color=black:s=64x36:r=1:d=1200[c];color=white:s=64x36:r=1:d=30[d];[a][b][c][d]concat=n=4:v=1:a=0";
        await ExternalProcess.RunAsync(ffmpeg,["-hide_banner","-loglevel","error","-f","lavfi","-i",scenes,
            "-c:v","ffv1","-threads","1",input],null,TimeSpan.FromSeconds(15));
        var source = new FixtureSource(input,3630) { Chapters = [new(0,1200,"First scene"),new(1200,3600,"Middle"),new(3600,3630,"Last scene")] };
        var cache = Path.Combine(files.Root,"cache");
        var importer = new YoutubeImporter(source,ffmpeg,probe,cache);

        var result = await importer.ImportAsync(Url,720);
        Assert.False(result.Reused);
        var info = await MediaProbe.ReadAsync(SourceKind.Video,result.Clip.Source,probe);
        Assert.Equal(30,info.FrameRate);
        Assert.InRange(info.DurationSeconds!.Value,3629.9,3630.1);
        var detected = await SceneDetector.DetectAsync(result.Clip.Source,ffmpeg,info.DurationSeconds.Value);
        Assert.Collection(detected,
            scene => { Assert.Equal(0,scene.InSeconds); Assert.InRange(scene.OutSeconds,1199.9,1200.1); },
            scene => Assert.InRange(scene.OutSeconds,2399.9,2400.1),
            scene => { Assert.InRange(scene.InSeconds,2399.9,2400.1); Assert.InRange(scene.OutSeconds,3599.9,3600.1); },
            scene => { Assert.InRange(scene.InSeconds,3599.9,3600.1); Assert.InRange(scene.OutSeconds,3629.9,3630.1); });

        var repeated = await importer.ImportAsync(Url,720);
        Assert.True(repeated.Reused); Assert.Equal(result.Clip.Source,repeated.Clip.Source);
        var chapters = await YoutubeImporter.ReadCachedChaptersAsync(repeated.Clip.Source,Url,info.DurationSeconds.Value);
        Assert.NotNull(chapters); Assert.Equal(source.Chapters.ToArray(),chapters.Value.ToArray());
        Assert.Equal(1,source.Inspections); Assert.Equal(1,source.Downloads);
        Assert.Empty(Directory.GetDirectories(cache,".partial-*"));
    }

    [Fact]
    public async Task CachedChapterLookupRequiresCompletedSourceIdentityAndSupportsLegacyManifest()
    {
        using var files = new TestMediaFolder();
        var folder = Path.Combine(files.Root,$"v1-{Id}-1080-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        var media = Path.Combine(folder,"clip.mp4");
        await File.WriteAllTextAsync(media,"local version");
        var stamp = new FileInfo(media);
        var video = new YoutubeVideo(Id,"Hour",3630,"Author","MIT");
        var manifestPath = Path.Combine(folder,"source.json");
        var manifest = new { Version = 1, Height = 1080, Video = video, Bytes = stamp.Length, Modified = stamp.LastWriteTimeUtc.Ticks };
        await File.WriteAllTextAsync(manifestPath,JsonSerializer.Serialize(manifest));
        var legacy = await YoutubeImporter.ReadCachedChaptersAsync(media,Url,3630);
        Assert.NotNull(legacy); Assert.Empty(legacy.Value);

        var malformedOptional = JsonSerializer.Serialize(manifest)[..^1] + ",\"Chapters\":{\"invalid\":true}}";
        await File.WriteAllTextAsync(manifestPath,malformedOptional);
        var optional = await YoutubeImporter.ReadCachedChaptersAsync(media,Url,3630);
        Assert.NotNull(optional); Assert.Empty(optional.Value);

        Assert.Null(await YoutubeImporter.ReadCachedChaptersAsync(media,"https://youtu.be/L9PhVLtuyNk",3630));
        Assert.Null(await YoutubeImporter.ReadCachedChaptersAsync(media,Url,3627));
        await File.AppendAllTextAsync(media," changed");
        Assert.Null(await YoutubeImporter.ReadCachedChaptersAsync(media,Url,3630));
        await File.WriteAllTextAsync(manifestPath,new string(' ',64*1024+1));
        Assert.Null(await YoutubeImporter.ReadCachedChaptersAsync(media,Url,3630));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            YoutubeImporter.ReadCachedChaptersAsync(media,Url,3630,new CancellationToken(true)));
    }

    [Fact]
    public async Task TruncatedLongImportIsRejectedAndDoesNotPublishMedia()
    {
        using var files = new TestMediaFolder();
        var ffmpeg = FfmpegLocator.Find()!; var probe = FfmpegLocator.FindProbe()!;
        var input = Path.Combine(files.Root,"missing-tail.mkv");
        await ExternalProcess.RunAsync(ffmpeg,["-hide_banner","-loglevel","error","-f","lavfi","-i","color=black:s=64x36:r=1:d=3590",
            "-c:v","ffv1","-threads","1",input],null,TimeSpan.FromSeconds(15));
        var cache = Path.Combine(files.Root,"cache");
        var importer = new YoutubeImporter(new FixtureSource(input,3600),ffmpeg,probe,cache);

        await Assert.ThrowsAsync<InvalidDataException>(() => importer.ImportAsync(Url,720));
        Assert.Empty(Directory.GetFileSystemEntries(cache));
        Assert.True(File.Exists(input));
    }

    [Fact]
    public void CapacityPreflightNeverMutatesClipsResourcesHistoryOrCaller()
    {
        var engine = new MixerEngine(); var layer = engine.Project.Layers[0]; var clip = new ClipDefinition { Name = "YT",Kind = SourceKind.Video,Source = Path.GetFullPath("pending.mp4"),OriginUrl = Url };
        Assert.True(engine.InsertClips(layer.Id,0,[clip],preview:true).Success);
        Assert.Empty(engine.Project.Resources); Assert.Null(clip.ResourceId); Assert.Equal(0,engine.UndoCount); Assert.All(layer.Clips,c => Assert.Null(c));
        engine.InsertClips(layer.Id,0,Enumerable.Range(0,64).Select(_ => MixerEngine.CopyClip(clip)).ToArray()); engine.ClearHistory();
        Assert.False(engine.InsertClips(layer.Id,0,[clip],preview:true).Success); Assert.Equal(0,engine.UndoCount); Assert.Null(clip.ResourceId);
    }

    [Fact]
    public async Task FullOfflinePipelineConvertsWithoutAudioPersistsOriginReusesAndRecoversCache()
    {
        using var files = new TestMediaFolder(); var ffmpeg = FfmpegLocator.Find()!; var probe = FfmpegLocator.FindProbe()!;
        var input = Path.Combine(files.Root,"with-audio.mp4");
        await ExternalProcess.RunAsync(ffmpeg,["-hide_banner","-loglevel","error","-f","lavfi","-i","testsrc2=size=160x90:rate=60","-f","lavfi","-i","sine=frequency=440","-t","1","-c:v","mpeg4","-c:a","aac","-y",input],null,TimeSpan.FromSeconds(10));
        var source = new FixtureSource(input); var cache = Path.Combine(files.Root,"cache"); var importer = new YoutubeImporter(source,ffmpeg,probe,cache);
        var result = await importer.ImportAsync(Url,720);
        Assert.False(result.Reused); Assert.Equal(Url,result.Clip.OriginUrl); Assert.Equal("YOUTUBE",ClipPresentation.TypeLabel(result.Clip)); Assert.Contains("Author",result.Clip.Attribution);
        var info = await MediaProbe.ReadAsync(SourceKind.Video,result.Clip.Source,probe);
        Assert.Equal("mpeg4",info.Codec); Assert.Equal(30,info.FrameRate); Assert.Equal(160,info.Width);
        var audio = await ExternalProcess.RunAsync(probe,["-v","error","-select_streams","a","-show_entries","stream=codec_name","-of","json",result.Clip.Source],null,TimeSpan.FromSeconds(10));
        using (var json = JsonDocument.Parse(audio)) Assert.Empty(json.RootElement.GetProperty("streams").EnumerateArray());
        var repeated = await importer.ImportAsync(Url,720);
        Assert.True(repeated.Reused); Assert.Equal(result.Clip.Source,repeated.Clip.Source); Assert.Equal(1,source.Downloads); Assert.Equal(1,source.Inspections);
        File.WriteAllText(result.Clip.Source,"damaged");
        var repaired = await importer.ImportAsync(Url,720); Assert.False(repaired.Reused); Assert.NotEqual(result.Clip.Source,repaired.Clip.Source);
        Assert.Equal("damaged",File.ReadAllText(result.Clip.Source)); Assert.Equal(2,source.Downloads); // Old references are never overwritten/deleted.
        var engine = new MixerEngine(); engine.InsertClips(engine.Project.Layers[0].Id,0,[repaired.Clip]);
        var session = Path.Combine(files.Root,"youtube.mix.json"); await ProjectStorage.SaveAsync(session,engine.Project);
        var loaded = await ProjectStorage.LoadAsync(session,engine.Limits); Assert.Equal(Url,Assert.Single(loaded.Resources).OriginUrl);
        engine.Undo(); Assert.Empty(engine.Project.Resources); Assert.True(File.Exists(repaired.Clip.Source)); engine.Redo();
        Assert.Equal("YOUTUBE",ClipPresentation.TypeLabel(engine.Project.Layers[0].Clips[0]!));
    }

    [Fact]
    public async Task CancelledOrFailedDownloadRemovesOnlyItsOwnStagingDirectory()
    {
        using var files = new TestMediaFolder(); var input = files.Write("input.mp4","fixture");
        var cache = Path.Combine(files.Root,"cache"); Directory.CreateDirectory(cache);
        var untouched = Path.Combine(cache,"keep.txt"); await File.WriteAllTextAsync(untouched,"keep");
        var source = new FixtureSource(input) { Hold = true };
        var importer = new YoutubeImporter(source,FfmpegLocator.Find()!,FfmpegLocator.FindProbe()!,cache);
        using var stop = new CancellationTokenSource(); var running = importer.ImportAsync(Url,720,stop.Token);
        await source.Started.Task.WaitAsync(TimeSpan.FromSeconds(5)); stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);
        Assert.Empty(Directory.GetDirectories(cache)); Assert.Equal("keep",await File.ReadAllTextAsync(untouched));
        source.Hold = false;
        await Assert.ThrowsAsync<IOException>(() => importer.ImportAsync(Url,720));
        Assert.Empty(Directory.GetDirectories(cache)); Assert.True(File.Exists(input)); Assert.True(File.Exists(untouched));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WindowsPublishRetriesTemporaryLocksAndHonorsCancellation(bool cancel)
    {
        if (!OperatingSystem.IsWindows()) return;
        using var files = new TestMediaFolder();
        var input = DemoLibrary.Load(DemoLibrary.FindDirectory()!).First(c => c.Kind == SourceKind.Video).Source;
        var source = new FixtureSource(input,4); var cache = Path.Combine(files.Root,"cache");
        var importer = new YoutubeImporter(source,FfmpegLocator.Find()!,FfmpegLocator.FindProbe()!,cache);
        using var stop = new CancellationTokenSource();
        FileStream? held = null; Task release = Task.CompletedTask; var blocked = false;
        var progress = new InlineProgress(p => {
            if (p.Stage != "Finalizing local media") return;
            var stage = Assert.Single(Directory.GetDirectories(cache,".partial-*"));
            held = File.Open(Path.Combine(stage,"source.json"),FileMode.Open,FileAccess.Read,FileShare.Read);
            var error = Record.Exception(() => Directory.Move(stage,Path.Combine(cache,"blocked")));
            Assert.True(error is IOException or UnauthorizedAccessException); Assert.True(Directory.Exists(stage)); blocked = true;
            release = Task.Run(async () => { await Task.Delay(50); if (cancel) stop.Cancel(); await Task.Delay(200); held.Dispose(); });
        });
        try
        {
            if (cancel)
            {
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => importer.ImportAsync(Url,720,stop.Token,progress));
                Assert.Empty(Directory.GetDirectories(cache));
            }
            else
            {
                var result = await importer.ImportAsync(Url,720,stop.Token,progress);
                Assert.False(result.Reused); Assert.True(File.Exists(result.Clip.Source));
            }
            Assert.True(blocked); Assert.Equal(1,source.Downloads); Assert.Empty(Directory.GetDirectories(cache,".partial-*"));
        }
        finally { await release; held?.Dispose(); }
    }

    [Fact]
    public async Task RunningExternalProcessStopsOnCancellationAndTimeout()
    {
        string[] args = ["-hide_banner","-loglevel","error","-re","-f","lavfi","-i","color=size=16x16:rate=1","-t","60","-f","null","-"];
        using var stop = new CancellationTokenSource(TimeSpan.FromMilliseconds(150));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ExternalProcess.RunAsync(FfmpegLocator.Find()!,args,null,TimeSpan.FromSeconds(10),stop.Token).WaitAsync(TimeSpan.FromSeconds(5)));
        await Assert.ThrowsAsync<TimeoutException>(() => ExternalProcess.RunAsync(FfmpegLocator.Find()!,args,null,TimeSpan.FromMilliseconds(150)).WaitAsync(TimeSpan.FromSeconds(5)));
    }
    private sealed class InlineProgress(Action<YoutubeProgress> report) : IProgress<YoutubeProgress>
    { public void Report(YoutubeProgress value) => report(value); }
    private sealed class FixtureSource(string path,double duration = 1) : IYoutubeSource
    {
        public int Inspections, Downloads; public bool Hold;
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ImmutableArray<YoutubeChapter> Chapters { get; init; } = [];
        public Task<YoutubeVideo> InspectAsync(YoutubeLink link,CancellationToken cancellation) { Inspections++; return Task.FromResult(new YoutubeVideo(link.Id,"Fixture",duration,"Author","MIT") { Chapters = Chapters }); }
        public async Task<string> DownloadAsync(YoutubeLink link,int height,string directory,IProgress<YoutubeProgress>? progress,CancellationToken cancellation)
        {
            Downloads++; var target = Path.Combine(directory,"source.mp4"); File.Copy(path,target); Started.TrySetResult();
            if (Hold) await Task.Delay(Timeout.InfiniteTimeSpan,cancellation);
            return target;
        }
    }
}
