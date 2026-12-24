using System.Diagnostics;
using Fluxelier.Core;
using Fluxelier.Media;
using Xunit;

namespace Fluxelier.Tests;

public sealed class SharedMediaDecodeTests
{
    private sealed class Clock : TimeProvider { public double Seconds; public override long TimestampFrequency=>1000000; public override long GetTimestamp()=>(long)(Volatile.Read(ref Seconds)*1000000); }
    [Theory] [InlineData(false)] [InlineData(true)]
    public async Task MediaClockHoldsDropsAndDetachesOnTheSamePreparedFrame(bool gif)
    {
        using var file=await Fixture.Create(gif); var clock=new Clock(); var time=new MediaTimeline(0,clock);
        using var source=new FfmpegFrameSource(new() { Kind=gif ? SourceKind.Gif : SourceKind.Video,Source=file.Path },file.Executable,new(96,54),paused:true);
        await Wait(()=>source.Frame.Version==1); var frame=source.Frame;
        var firstPipeWait = source.LastPipeWaitMilliseconds;
        source.SetMediaTime(time); source.SetPaused(false);
        // The next raw frame can be read while the shared clock still holds the published frame.
        await Wait(() => source.LastPipeWaitMilliseconds != firstPipeWait);
        Assert.Equal(1,frame.Version);
        clock.Seconds=1.4; await Wait(()=>source.MediaPositionSeconds>=1.37); Assert.True(source.FramesDiscarded>20); Assert.Same(frame,source.Frame); AssertColor(frame,1);
        var held=frame.Version; await Task.Delay(100); Assert.Equal(held,frame.Version);
        source.ReleaseMediaTime(time); await Wait(()=>frame.Version>held+2); Assert.Null(source.SharedMediaTime); Assert.Same(frame,source.Frame);
        source.Dispose(); await source.Completion.WaitAsync(TimeSpan.FromSeconds(5)); Assert.Null(source.Error);
    }
    [Theory] [InlineData(ClipPlayMode.OnceHold)] [InlineData(ClipPlayMode.OnceClear)]
    public async Task LateOneShotStillPublishesFinalSourceFrameBeforeCompletion(ClipPlayMode mode)
    {
        using var file=await Fixture.Create(false); var clock=new Clock(); var time=new MediaTimeline(0,clock);
        using var source=new FfmpegFrameSource(new() { Kind=SourceKind.Video,Source=file.Path,Playback=new(0,3,mode) },file.Executable,new(96,54),paused:true);
        await Wait(()=>source.Frame.Version==1); source.SetMediaTime(time); clock.Seconds=4; source.SetPaused(false);
        await source.Completion.WaitAsync(TimeSpan.FromSeconds(6)); Assert.Null(source.Error); Assert.True(source.Ended); AssertColor(source.Frame,2);
        Assert.InRange(source.MediaPositionSeconds,2.9,3); Assert.True(source.FramesDiscarded>70);
    }
    [Fact] public async Task TrimmedLoopKeepsContinuousMediaPositionAndRangeEditReleasesDriver()
    {
        using var file=await Fixture.Create(false); var clock=new Clock(); var time=new MediaTimeline(0,clock);
        using var source=new FfmpegFrameSource(new() { Kind=SourceKind.Video,Source=file.Path,Playback=new(1,1.5) },file.Executable,new(96,54),paused:true);
        await Wait(()=>source.Frame.Version==1); var frame=source.Frame; source.SetMediaTime(time); source.SetPaused(false); clock.Seconds=1.2;
        await Wait(()=>source.MediaPositionSeconds>=1.17); AssertColor(frame,1); Assert.Same(frame,source.Frame);
        source.SetPaused(true); source.SetPlayback(new(2,2.5,ClipPlayMode.OnceHold)); Assert.Null(source.SharedMediaTime);
        await Wait(()=>source.FramesPublished==1 && Color(frame,2)); var version=frame.Version; await Task.Delay(80); Assert.Equal(version,frame.Version);
        source.Dispose(); await source.Completion.WaitAsync(TimeSpan.FromSeconds(5)); Assert.Null(source.Error);
    }
    [Fact] public async Task ManualRateMapsSharedElapsedTimeToTheSameSourcePosition()
    {
        using var file = await Fixture.Create(false);
        var clock = new Clock();
        var time = new MediaTimeline(0, clock);
        using var source = new FfmpegFrameSource(new()
        {
            Kind = SourceKind.Video, Source = file.Path, Playback = new(0, 3, ClipPlayMode.OnceHold, Speed: 2)
        }, file.Executable, new(96, 54), paused: true);
        await Wait(() => source.Frame.Version == 1);
        source.SetMediaTime(time);
        source.SetPaused(false);
        clock.Seconds = .65;
        await Wait(() => source.MediaPositionSeconds >= 1.26);
        Assert.InRange(source.MediaPositionSeconds, 1.26, 1.31);
        AssertColor(source.Frame, 1);
        source.Dispose();
        await source.Completion.WaitAsync(TimeSpan.FromSeconds(5));
    }
    [Theory] [InlineData(false)] [InlineData(true)]
    public async Task DisposingADecoderBehindALauncherAlsoEndsItsFfmpeg(bool dedicatedReader)
    {
        if (!OperatingSystem.IsWindows()) return;
        using var file = await Fixture.Create(false);
        var launcher = Path.ChangeExtension(file.Path, ".cmd");
        await File.WriteAllTextAsync(launcher, $"@\"{file.Executable}\" %*");
        try
        {
            using var source = new FfmpegFrameSource(new() { Kind = SourceKind.Video, Source = file.Path }, launcher,
                new(96, 54) { UseDedicatedFrameReader = dedicatedReader });
            await Wait(() => source.Frame.Version > 2);
            source.Dispose();
            // Completion waits for the end of the error pipe, which the inner FFmpeg shares with its launcher.
            await source.Completion.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Null(source.Error);
        }
        finally { File.Delete(launcher); }
    }
    private static bool Color(VideoFrame frame,int channel) { lock(frame.SyncRoot) { var i=((frame.Height/2)*frame.Width+frame.Width/2)*4; return frame.Pixels[i+channel]>230 && frame.Pixels[i+(channel+1)%3]<15; } }
    private static void AssertColor(VideoFrame frame,int channel)=>Assert.True(Color(frame,channel));
    private static async Task Wait(Func<bool> ready) { var timer=Stopwatch.StartNew(); while(!ready() && timer.Elapsed.TotalSeconds<8)await Task.Delay(10); Assert.True(ready()); }
    private sealed class Fixture(string path,string executable) : IDisposable
    {
        public string Path=>path; public string Executable=>executable;
        public static async Task<Fixture> Create(bool gif) {
            var exe=FfmpegLocator.Find(); Assert.NotNull(exe); var path=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"Fluxelier-clock-"+Guid.NewGuid()+(gif ? ".gif" : ".mkv"));
            var start=new ProcessStartInfo(exe) { UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true };
            string[] codec=gif ? [] : ["-c:v","ffv1"];
            foreach(var arg in new[] { "-hide_banner","-loglevel","error","-nostdin","-f","lavfi","-i","color=red:s=96x54:r=30:d=1[r];color=lime:s=96x54:r=30:d=1[g];color=blue:s=96x54:r=30:d=1[b];[r][g][b]concat=n=3:v=1:a=0" }.Concat(codec).Concat(["-y",path]))start.ArgumentList.Add(arg);
            using var process=Process.Start(start)!; var errors=process.StandardError.ReadToEndAsync(); await process.WaitForExitAsync();
            Assert.True(process.ExitCode==0,await errors); return new(path,exe);
        }
        public void Dispose()=>File.Delete(path);
    }
}
