using System.Diagnostics;
using Fluxelier.Core;
using Fluxelier.Media;
using Xunit;

namespace Fluxelier.Tests;

public sealed class ClipPlaybackMediaTests
{
    private sealed class Clock : TimeProvider
    {
        public long Tick { get; set; }
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => Tick;
    }

    [Fact]
    public void BeatLoopClockIntegratesTempoAndKeepsPhaseAcrossPause()
    {
        var time = new Clock();
        var clock = new BeatLoopClock(120, 4, paused: true, time);
        time.Tick = 1000;
        Assert.Equal(0, clock.Read().Passes);
        clock.SetPaused(false);
        time.Tick += 750;
        Assert.Equal(.375, clock.Read().Passes);
        clock.SetTempo(60);
        time.Tick += 500;
        Assert.Equal(.5, clock.Read().Passes);
        clock.SetPaused(true);
        clock.SetTempo(90);
        time.Tick += 4000;
        Assert.Equal(.5, clock.Read().Passes);
        clock.SetPaused(false);
        time.Tick += 2000;
        Assert.Equal(1.25, clock.Read().Passes);
    }

    [Fact]
    public void BeatLengthRetimesTheRemainingFractionWithoutSkippingAPass()
    {
        var time = new Clock();
        var clock = new BeatLoopClock(120, 4, paused: false, time);
        time.Tick = 1500;
        clock.SetLoopBeats(8);
        Assert.Equal((.75, .25), clock.Read());
        time.Tick += 999;
        Assert.True(clock.Read().Passes < 1);
        time.Tick++;
        Assert.Equal(1, clock.Read().Passes);

        time.Tick += 1000;
        clock.SetPaused(true);
        clock.SetLoopBeats(4);
        time.Tick += 2000;
        Assert.Equal((1.25, .5), clock.Read());
        clock.SetPaused(false);
        time.Tick += 1500;
        Assert.Equal(2, clock.Read().Passes);
        time.Tick += 2000;
        Assert.Equal(3, clock.Read().Passes);
    }

    [Fact]
    public async Task ManualSpeedChangesCadenceWithoutReseekingOrUnpausing()
    {
        using var fixture = await Fixture.Create();
        var range = new ClipPlayback(0, 1, ClipPlayMode.OnceHold);
        using var slow = new FfmpegFrameSource(fixture.Clip(range with { Speed = .5 }), fixture.Ffmpeg, new(96, 54), paused: true);
        using var fast = new FfmpegFrameSource(fixture.Clip(range with { Speed = 2 }), fixture.Ffmpeg, new(96, 54), paused: true);
        await Wait(() => slow.Frame.Version == 1 && fast.Frame.Version == 1);
        slow.SetPaused(false);
        fast.SetPaused(false);
        await fast.Completion.WaitAsync(TimeSpan.FromSeconds(6));
        Assert.True(fast.Ended);
        Assert.False(slow.Ended);

        slow.SetPaused(true);
        await Task.Delay(150);
        var frame = slow.Frame;
        var version = frame.Version;
        var sameRun = slow.Completion;
        slow.SetPlayback(range with { Speed = 4 });
        await Task.Delay(120);
        Assert.Same(sameRun, slow.Completion);
        Assert.Equal(version, frame.Version);
        slow.SetPaused(false);
        await slow.Completion.WaitAsync(TimeSpan.FromSeconds(6));
        Assert.True(slow.Ended);
        Assert.Null(slow.Error);
        Assert.Same(frame, slow.Frame);
        AssertColor(frame, 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BeatLengthChangesKeepTheNativeRunAndTheCurrentSourcePosition(bool dedicatedReader)
    {
        using var fixture = await Fixture.Create();
        var range = new ClipPlayback(0, 3, LoopBeats: 8);
        var settings = new DecodeSettings(96, 54) with { UseDedicatedFrameReader = dedicatedReader };
        using var source = new FfmpegFrameSource(fixture.Clip(range), fixture.Ffmpeg, settings, paused: true);
        await Wait(() => source.Frame.Version > 0);
        source.SetPaused(false);
        await Wait(() => source.PositionSeconds >= 1.1);
        var frame = source.Frame;
        var run = source.Completion;
        var position = source.PositionSeconds;
        AssertColor(frame, 1);

        source.SetPlayback(range with { LoopBeats = 4 });
        Assert.Same(run, source.Completion);
        Assert.True(source.PositionSeconds >= position);
        await Wait(() => source.PositionSeconds >= position + .1);
        AssertColor(frame, 1);

        source.SetPaused(true);
        await Task.Delay(80);
        var pausedVersion = frame.Version;
        position = source.PositionSeconds;
        source.SetPlayback(range);
        await Task.Delay(100);
        Assert.Same(run, source.Completion);
        Assert.Equal(position, source.PositionSeconds);
        Assert.Equal(pausedVersion, frame.Version);
        AssertColor(frame, 1);
        source.SetPaused(false);
        await Wait(() => source.PositionSeconds >= position + .1);
        AssertColor(frame, 1);
        source.Dispose();
        await source.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Null(source.Error);
    }

    [Theory]
    [InlineData(4, 1)]
    [InlineData(8, 2)]
    public async Task BeatLoopTransfersItsPreparedHeadOnSuccessivePeriods(double beats, double seconds)
    {
        using var fixture = await Fixture.Create();
        var engine = new MixerEngine();
        var layer = engine.Project.Layers[0];
        engine.SetTempo(240);
        engine.SetClip(layer.Id, 0, fixture.Clip(new(.7, 1.9, LoopBeats: beats)));
        engine.Execute(new(ControlAction.LaunchClip, layer.Id));
        var revision = layer.PlaybackRevision;
        await using var pool = new MediaPool();
        var time = Stopwatch.StartNew();
        pool.Synchronize(engine.Project);
        var previous = pool.FrameFor(layer.Id);
        for (var lap = 1; lap <= 2; lap++)
        {
            await Wait(() =>
            {
                pool.CompletePlayback(engine);
                Assert.InRange(pool.ExtraDecoderCount, 0, 1);
                Assert.Null(pool.ErrorFor(layer.Id));
                return pool.LoopCount(layer.Id) == lap;
            });
            Assert.InRange(time.Elapsed.TotalSeconds, lap * seconds - .1, lap * seconds + .45);
            Assert.Equal(revision, layer.PlaybackRevision);
            var current = pool.FrameFor(layer.Id);
            Assert.NotSame(previous, current);
            AssertColor(current!, 0);
            previous = current;
        }
    }

    [Fact]
    public async Task BeatLengthChangeKeepsThePreparedHeadForTheNextBoundary()
    {
        using var fixture = await Fixture.Create();
        var engine = new MixerEngine();
        var layer = engine.Project.Layers[0];
        var clip = fixture.Clip(new(.7, 1.9, LoopBeats: 8));
        engine.SetTempo(240);
        engine.SetClip(layer.Id, 0, clip);
        engine.Execute(new(ControlAction.LaunchClip, layer.Id));
        await using var pool = new MediaPool();
        pool.Synchronize(engine.Project);
        var frame = pool.FrameFor(layer.Id)!;
        await Wait(() =>
        {
            pool.CompletePlayback(engine);
            return Color(frame, 1) && pool.LoopStatus(layer.Id) == "Loop head ready";
        });

        Assert.True(engine.SetClipPlayback(layer.Id, clip.Id, clip.Playback with { LoopBeats = 4 }));
        pool.Synchronize(engine.Project);
        Assert.Same(frame, pool.FrameFor(layer.Id));
        Assert.Equal("Loop head ready", pool.LoopStatus(layer.Id));
        Assert.Equal(1, pool.ExtraDecoderCount);
        Assert.Equal(0, pool.LoopCount(layer.Id));
        await Wait(() =>
        {
            pool.CompletePlayback(engine);
            Assert.InRange(pool.ExtraDecoderCount, 0, 1);
            Assert.Null(pool.ErrorFor(layer.Id));
            return pool.LoopCount(layer.Id) == 1;
        });
        Assert.NotSame(frame, pool.FrameFor(layer.Id));
        AssertColor(pool.FrameFor(layer.Id)!, 0);
    }

    [Fact]
    public async Task BeatLoopKeepsRepeatingWhenCuePrepareUsesTheExtraDecoder()
    {
        using var fixture = await Fixture.Create();
        var engine = new MixerEngine();
        var layer = engine.Project.Layers[0];
        var cueClip = fixture.Clip(new(2, 2.4, ClipPlayMode.OnceHold));
        engine.SetTempo(120);
        engine.SetClip(layer.Id, 0, fixture.Clip(new(.7, 1.9, LoopBeats: 4)));
        engine.SetClip(layer.Id, 1, cueClip);
        engine.Execute(new(ControlAction.LaunchClip, layer.Id));
        await using var pool = new MediaPool();
        pool.Synchronize(engine.Project);
        await Wait(() =>
        {
            pool.CompletePlayback(engine);
            return pool.LoopStatus(layer.Id) == "Loop head ready";
        });
        var frame = pool.FrameFor(layer.Id)!;
        Assert.True(pool.Prepare(engine.Project, [new(engine.Project, layer, cueClip)]));
        await WatchColor(1);
        var clip = layer.ActiveClip!;
        var prepared = pool.PreparedFrame(layer.Id);
        Assert.True(engine.SetClipPlayback(layer.Id, clip.Id, clip.Playback with { LoopBeats = 8 }));
        pool.Synchronize(engine.Project);
        Assert.Same(prepared, pool.PreparedFrame(layer.Id));
        await WatchColor(0);
        Assert.Equal(0, pool.LoopCount(layer.Id));
        Assert.NotNull(pool.PreparedFrame(layer.Id));

        Task WatchColor(int channel) => Wait(() =>
        {
            pool.CompletePlayback(engine);
            Assert.Same(frame, pool.FrameFor(layer.Id));
            Assert.InRange(pool.ExtraDecoderCount, 0, 1);
            Assert.Null(pool.ErrorFor(layer.Id));
            return Color(frame, channel);
        });
    }

    [Fact]
    public async Task LiveAndPosterSeekingBeforeInterframeCutDoNotLeakTheFollowingScene()
    {
        using var fixture=await Fixture.Create(true); var clip=fixture.Clip(new(.94,1,ClipPlayMode.OnceHold));
        using var source=new FfmpegFrameSource(clip,fixture.Ffmpeg,new(96,54));
        await Watch(source,() => source.Ended,0); Assert.InRange(source.Frame.Version,1,3);
        var poster=await ThumbnailExtractor.ExtractAsync(clip,fixture.Ffmpeg); var i=(poster.Height/2*poster.Width+poster.Width/2)*4;
        Assert.True(poster.Rgba[i]>240 && poster.Rgba[i+1]<10,"Poster crossed the exclusive Out point into green.");
        Assert.InRange(poster.Seconds!.Value,2.9,3.1); // The whole file, not the trimmed part.
    }
    [Theory]
    [InlineData(1)] [InlineData(14)]
    public async Task MomentsShowAVideoFromStartToEnd(int slower)
    {
        using var fixture=await Fixture.Create(true); var path=fixture.Path;
        if(slower>1)
        {
            // More than half a minute, with key frames.
            path+=".long.mp4";
            await Fixture.Run(fixture.Ffmpeg,["-i",fixture.Path,"-vf",$"setpts={slower}*PTS","-r","10","-c:v","mpeg4","-g","10","-y",path]);
        }
        try
        {
            var moments=await ThumbnailExtractor.ExtractMomentsAsync(path,3*slower,fixture.Ffmpeg);
            Assert.Equal((ThumbnailExtractor.Width,ThumbnailExtractor.Height*ThumbnailExtractor.Moments),(moments.Width,moments.Height));
            var seen=Enumerable.Range(0,ThumbnailExtractor.Moments).Select(moment =>
            {
                var at=((moment*ThumbnailExtractor.Height+45)*moments.Width+80)*4;
                return Array.FindIndex(moments.Rgba[at..(at+3)],value => value>200);
            });
            Assert.Equal([0,0,0,1,1,2,2,2],seen);
        }
        finally { if(slower>1) TestFiles.Delete(path); }
        await Assert.ThrowsAsync<IOException>(() => ThumbnailExtractor.ExtractMomentsAsync(path+".gone",3,fixture.Ffmpeg));
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task TimelineReadsRequestedFrameFromWholeSourceWithoutPosterAveraging(bool interframe)
    {
        using var fixture=await Fixture.Create(interframe);
        var clip=fixture.Clip(new(2,3,ClipPlayMode.OnceHold));
        foreach(var (time,channel) in new[] { (.2,0),(.95,0),(1.2,1),(PreviewSeek.Sample(3,3,30),2) })
        {
            var pixels=await ThumbnailExtractor.ExtractFrameAsync(clip,fixture.Ffmpeg,time);
            Assert.Equal(ScrubPreview.Width,pixels.Width); Assert.Equal(ScrubPreview.Height,pixels.Height);
            var offset=(pixels.Height/2*pixels.Width+pixels.Width/2)*4;
            Assert.True(pixels.Rgba[offset+channel]>240 && pixels.Rgba[offset+(channel+1)%3]<10,
                $"Time {time}, expected channel {channel}, RGB {pixels.Rgba[offset]}/{pixels.Rgba[offset+1]}/{pixels.Rgba[offset+2]}");
        }
        Assert.Equal(new(2,3,ClipPlayMode.OnceHold),clip.Playback);
        using var stop=new CancellationTokenSource(); stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ThumbnailExtractor.ExtractFrameAsync(clip,fixture.Ffmpeg,0,stop.Token));
        await Assert.ThrowsAsync<IOException>(() => ThumbnailExtractor.ExtractFrameAsync(clip,fixture.Ffmpeg,5));
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OneShotDecodesOnlyItsRangeAndHoldsLastFrame(bool interframe)
    {
        using var fixture = await Fixture.Create(interframe);
        using var source = new FfmpegFrameSource(fixture.Clip(new(1,2,ClipPlayMode.OnceHold)),fixture.Ffmpeg,new(96,54));
        await Watch(source,() => source.Ended,1);
        await source.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Null(source.Error); Assert.InRange(source.Frame.Version,29,31); AssertColor(source.Frame,1);
        var version = source.Frame.Version; await Task.Delay(100); Assert.Equal(version,source.Frame.Version);
    }

    [Fact]
    public async Task DedicatedReaderPreservesPreparedAndFinalVideoFrames()
    {
        using var fixture = await Fixture.Create(true);
        var clip = fixture.Clip(new(.8, 1.2, ClipPlayMode.OnceHold));
        var settings = new DecodeSettings(640, 360);
        using var shared = new FfmpegFrameSource(clip, fixture.Ffmpeg, settings, paused: true);
        using var dedicated = new FfmpegFrameSource(clip, fixture.Ffmpeg, settings with { UseDedicatedFrameReader = true }, paused: true);

        await Wait(() => (shared.Frame.Version > 0 || shared.Error is not null) &&
            (dedicated.Frame.Version > 0 || dedicated.Error is not null));
        await Task.Delay(60);
        Assert.Null(shared.Error);
        Assert.Null(dedicated.Error);
        Assert.Equal(1, shared.Frame.Version);
        Assert.Equal(1, dedicated.Frame.Version);
        AssertColor(dedicated.Frame, 0);
        Assert.True(shared.Frame.Pixels.AsSpan().SequenceEqual(dedicated.Frame.Pixels));

        shared.SetPaused(false);
        dedicated.SetPaused(false);
        await Task.WhenAll(shared.Completion, dedicated.Completion).WaitAsync(TimeSpan.FromSeconds(8));
        Assert.Null(shared.Error);
        Assert.Null(dedicated.Error);
        Assert.True(shared.Ended && dedicated.Ended);
        Assert.Equal(shared.Frame.Version, dedicated.Frame.Version);
        AssertColor(dedicated.Frame, 1);
        Assert.True(shared.Frame.Pixels.AsSpan().SequenceEqual(dedicated.Frame.Pixels));
    }

    [Fact]
    public async Task TrimmedLoopRepeatsAndPausedRangeEditKeepsTheFrameOwner()
    {
        using var fixture = await Fixture.Create();
        using var source = new FfmpegFrameSource(fixture.Clip(new(1.1,1.3)),fixture.Ffmpeg,new(96,54));
        await Watch(source,() => source.Frame.Version >= 15,1); Assert.False(source.Ended);
        source.SetPaused(true); await Task.Delay(100); var version = source.Frame.Version; var frame = source.Frame;
        await Task.Delay(100); Assert.Equal(version,frame.Version);
        source.SetPlayback(new(2,2.2,ClipPlayMode.OnceHold));
        await Wait(() => frame.Version > version || source.Error is not null); Assert.Null(source.Error); Assert.Same(frame,source.Frame); AssertColor(frame,2);
        version = frame.Version; await Task.Delay(120); Assert.Equal(version,frame.Version); Assert.False(source.Ended);
        source.SetPaused(false); await Watch(source,() => source.Ended,2);
    }
    [Theory]
    [InlineData(ClipDirection.Forward, false)]
    [InlineData(ClipDirection.Forward, true)]
    [InlineData(ClipDirection.Reverse, true)]
    [InlineData(ClipDirection.PingPong, true)]
    public async Task RepeatedRangesPrepareTheNextPassAndCloseItWithTheSource(ClipDirection direction, bool dedicatedReader)
    {
        using var fixture = await Fixture.Create();
        var settings = new DecodeSettings(96, 54) with { UseDedicatedFrameReader = dedicatedReader };
        using var source = new FfmpegFrameSource(fixture.Clip(new(1.1, 1.6) { Direction = direction }), fixture.Ffmpeg, settings);
        await Watch(source, () => source.LoopPass >= 3, 1);
        // Every boundary after the first image can use a process that was started beforehand.
        Assert.True(source.PreparedPasses >= source.LoopPass - 1, $"{source.PreparedPasses} of {source.LoopPass} passes were prepared.");
        source.Dispose();
        await source.Completion.WaitAsync(TimeSpan.FromSeconds(8));
        Assert.Null(source.Error);
    }

    [Fact]
    public async Task ALoopWithoutOutPointPreparesPassesOnceItsLengthIsKnown()
    {
        using var fixture = await Fixture.Create();
        using var source = new FfmpegFrameSource(fixture.Clip(new(2.4)), fixture.Ffmpeg, new(96, 54));
        await Watch(source, () => source.LoopPass >= 3, 2);
        Assert.True(source.PreparedPasses >= 1);
    }

    [Fact]
    public async Task TwoPlacementsDecodeIndependentlyAndUndoRetainsDecoderIdentity()
    {
        using var fixture = await Fixture.Create(); var engine = new MixerEngine(); engine.SeedDemo(); engine.StopAll();
        var a = engine.Project.Layers[0]; var b = engine.Project.Layers[1];
        engine.SetClip(a.Id,0,fixture.Clip(new(0,1,ClipPlayMode.OnceHold))); engine.SetClip(b.Id,0,fixture.Clip(new(2,3,ClipPlayMode.OnceHold)));
        engine.Execute(new(ControlAction.LaunchClip,a.Id)); engine.Execute(new(ControlAction.LaunchClip,b.Id));
        using var pool = new MediaPool(); pool.Synchronize(engine.Project);
        await Wait(() => pool.FrameFor(a.Id)!.Version > 0 && pool.FrameFor(b.Id)!.Version > 0);
        var first = pool.FrameFor(a.Id)!; var second = pool.FrameFor(b.Id)!; AssertColor(first,0); AssertColor(second,2);
        engine.Execute(new(ControlAction.PauseLayer,a.Id)); pool.Synchronize(engine.Project); await Task.Delay(100);
        engine.SetClipPlayback(a.Id,a.ActiveClip!.Id,new(1,2,ClipPlayMode.OnceHold)); pool.Synchronize(engine.Project);
        await Wait(() => Color(first,1)); Assert.Same(first,pool.FrameFor(a.Id)); Assert.Same(second,pool.FrameFor(b.Id));
        engine.Undo(); pool.Synchronize(engine.Project); await Wait(() => Color(first,0)); Assert.Same(first,pool.FrameFor(a.Id)); Assert.True(a.Paused);
        engine.StopAll(); pool.Synchronize(engine.Project); engine.Redo(); pool.Synchronize(engine.Project); Assert.Null(pool.FrameFor(a.Id));
    }

    [Fact]
    public async Task MatrixGroupEditsAndUndoRetainTheSamePausedDecoder()
    {
        using var fixture = await Fixture.Create();
        var engine = new MixerEngine();
        var project = engine.Project;
        var layer = project.Layers[0];
        engine.SetClip(layer.Id, 0, fixture.Clip(new(0, 1, ClipPlayMode.OnceHold)));
        engine.Execute(new(ControlAction.LaunchClip, layer.Id));
        using var pool = new MediaPool();
        pool.Synchronize(project);
        await Wait(() => pool.FrameFor(layer.Id)?.Version > 0);
        engine.Execute(new(ControlAction.PauseLayer, layer.Id));
        pool.Synchronize(project);
        var frame = pool.FrameFor(layer.Id)!;
        var revision = layer.PlaybackRevision;
        AssertColor(frame, 0);

        var group = new MatrixColumnGroup(Guid.NewGuid(), "Intro", 0, 2, "#785B91");
        Assert.Null(engine.ApplyMatrixGroups(project, project.MatrixGroups, [group], engine.PerformanceLockRevision));
        pool.Synchronize(project);
        Assert.Same(frame, pool.FrameFor(layer.Id));
        var area = new MatrixAreaGroup(Guid.NewGuid(), "Marked area", 0, 1, 0, 2, "#CC9560");
        Assert.Null(engine.ApplyMatrixAreaGroups(project, project.MatrixAreaGroups, [area], engine.PerformanceLockRevision));
        pool.Synchronize(project);
        Assert.Same(frame, pool.FrameFor(layer.Id));
        var clips = new MatrixClipGroup(Guid.NewGuid(), "Selected media", [layer.ActiveClip!.Id], "#7996B5");
        Assert.Null(engine.ApplyMatrixClipGroups(project, project.MatrixClipGroups, [clips], engine.PerformanceLockRevision));
        pool.Synchronize(project);
        Assert.Same(frame, pool.FrameFor(layer.Id));
        for (var edit = 0; edit < 3; edit++)
        {
            Assert.True(engine.Undo());
            pool.Synchronize(project);
            Assert.Same(frame, pool.FrameFor(layer.Id));
        }
        Assert.True(layer.Paused);
        Assert.Equal(revision, layer.PlaybackRevision);
        AssertColor(frame, 0);
    }

    [Fact]
    public async Task TrimmedPostersStayInsideRangeAndEmptyRangeReportsFailure()
    {
        using var fixture = await Fixture.Create();
        foreach (var channel in new[] { 0,1,2 })
        {
            var poster = await ThumbnailExtractor.ExtractAsync(fixture.Clip(new(channel,channel+.1)),fixture.Ffmpeg);
            var offset = ((poster.Height/2)*poster.Width+poster.Width/2)*4;
            Assert.True(poster.Rgba[offset+channel] > 240);
            Assert.True(poster.Rgba[offset+(channel+1)%3] < 10);
        }
        using var invalid = new FfmpegFrameSource(fixture.Clip(new(5,6,ClipPlayMode.OnceClear)),fixture.Ffmpeg,new(96,54));
        await invalid.Completion.WaitAsync(TimeSpan.FromSeconds(5)); Assert.NotNull(invalid.Error); Assert.False(invalid.Ended);
    }
    [Fact]
    public async Task GifOneShotIgnoresEmbeddedLoopInstructions()
    {
        using var fixture = await Fixture.Create(); var path = fixture.Path+".gif";
        await Fixture.Run(fixture.Ffmpeg,["-i",fixture.Path,"-t","0.6","-loop","0","-y",path]);
        try
        {
            var still=await ThumbnailExtractor.ExtractFrameAsync(new() { Kind=SourceKind.Gif,Source=path },fixture.Ffmpeg,.3);
            var center=(still.Height/2*still.Width+still.Width/2)*4;
            Assert.Equal(ScrubPreview.Width,still.Width); Assert.True(still.Rgba[center]>200 && still.Rgba[center+1]<10 && still.Rgba[center+2]<10,
                $"Palette GIF preview RGB {still.Rgba[center]}/{still.Rgba[center+1]}/{still.Rgba[center+2]}");
            using var source = new FfmpegFrameSource(new() { Kind = SourceKind.Gif,Source = path,Playback = new(.1,.4,ClipPlayMode.OnceHold) },fixture.Ffmpeg,new(96,54));
            await source.Completion.WaitAsync(TimeSpan.FromSeconds(5)); Assert.Null(source.Error); Assert.True(source.Ended); Assert.InRange(source.Frame.Version,8,10);
        }
        finally { File.Delete(path); }
    }
    private static async Task Watch(FfmpegFrameSource source,Func<bool> done,int channel)
    {
        var watch = Stopwatch.StartNew();
        while (!done() && watch.Elapsed.TotalSeconds < 8)
        { Assert.Null(source.Error); if (source.Frame.Version > 0) AssertColor(source.Frame,channel); await Task.Delay(5); }
        Assert.Null(source.Error); Assert.True(done()); AssertColor(source.Frame,channel);
    }
    private static bool Color(VideoFrame frame,int channel)
    { lock(frame.SyncRoot) { var i = ((frame.Height/2)*frame.Width+frame.Width/2)*4; return frame.Pixels[i+channel] > 240 && frame.Pixels[i+(channel+1)%3] < 10; } }
    private static void AssertColor(VideoFrame frame,int channel) => Assert.True(Color(frame,channel),"A frame outside the chosen color segment was displayed.");
    private static async Task Wait(Func<bool> ready)
    { var watch = Stopwatch.StartNew(); while (!ready() && watch.Elapsed.TotalSeconds < 8) await Task.Delay(10); Assert.True(ready()); }
    private sealed class Fixture(string path,string ffmpeg) : IDisposable
    {
        public string Path { get; } = path;
        public string Ffmpeg { get; } = ffmpeg;
        public ClipDefinition Clip(ClipPlayback playback) => new() { Kind = SourceKind.Video,Source = Path,Playback = playback };
        public static async Task<Fixture> Create(bool interframe = false)
        {
            var ffmpeg = FfmpegLocator.Find()!; Assert.NotNull(ffmpeg);
            var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(),"Fluxelier-range-"+Guid.NewGuid()+(interframe ? ".mp4" : ".mkv"));
            string[] codec = interframe ? ["-c:v","mpeg4","-g","90","-bf","2","-q:v","2"] : ["-c:v","ffv1"];
            await Run(ffmpeg,["-f","lavfi","-i","color=red:s=96x54:r=30:d=1[r];color=lime:s=96x54:r=30:d=1[g];color=blue:s=96x54:r=30:d=1[b];[r][g][b]concat=n=3:v=1:a=0",..codec,"-y",path]);
            return new(path,ffmpeg);
        }
        public static async Task Run(string ffmpeg,string[] args)
        {
            var start = new ProcessStartInfo(ffmpeg) { UseShellExecute = false,CreateNoWindow = true,RedirectStandardError = true };
            foreach (var arg in new[] { "-hide_banner","-loglevel","error","-nostdin" }.Concat(args)) start.ArgumentList.Add(arg);
            using var process = Process.Start(start)!; var errors = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync(); Assert.True(process.ExitCode == 0,await errors);
        }
        // A disposed source ends its FFmpeg processes in the background.
        public void Dispose() => TestFiles.Delete(Path);
    }
}
