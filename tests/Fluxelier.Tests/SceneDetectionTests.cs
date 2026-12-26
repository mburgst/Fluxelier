using Fluxelier.Media;
using Xunit;

namespace Fluxelier.Tests;

public sealed class SceneDetectionTests
{
    private const string EqualHistogramDissolve =
        "nullsrc=s=160x90:r=20:d=4,geq=lum='if(lt(X,W/2),48,208)':cb=128:cr=128,format=yuv444p[a];" +
        "nullsrc=s=160x90:r=20:d=4,geq=lum='if(lt(Y,H/2),48,208)':cb=128:cr=128,format=yuv444p[b];" +
        "[a][b]xfade=transition=fade:duration=1:offset=2.5";

    [Fact]
    public async Task HardCutsUseSourceRelativeTimeAndReportProgress()
    {
        using var video = await Fixture.Create(
            "color=black:s=160x90:r=10:d=1[a];color=white:s=160x90:r=10:d=1[b];" +
            "color=black:s=160x90:r=10:d=1[c];[a][b][c]concat=n=3:v=1:a=0",
            timestampOffset: "17");
        var progress = new List<double>();

        // Some containers report their absolute end time instead of their span.
        var scenes = await SceneDetector.DetectAsync(video.Path, video.Ffmpeg, 20,
            minimumSeconds: .5, progress: new CallbackProgress(progress.Add), includeDissolves: false);

        Assert.Equal(new SceneRange[] { new(0, 1), new(1, 2), new(2, 3) }, scenes);
        Assert.Equal(0, progress[0]);
        Assert.Equal(1, progress[^1]);
        Assert.Equal(progress.Order(), progress);
    }

    [Fact]
    public async Task DissolveSampleGridDoesNotExtendTheActualVideoEnd()
    {
        using var video = await Fixture.Create("color=white:s=160x90:r=30,trim=end_frame=31", timestampOffset: "17");

        var withDissolves = await SceneDetector.DetectAsync(video.Path, video.Ffmpeg, 20);
        var hardOnly = await SceneDetector.DetectAsync(video.Path, video.Ffmpeg, 20, includeDissolves: false);

        Assert.Equal(hardOnly, withDissolves);
        Assert.Equal(31 / 30.0, Assert.Single(withDissolves).OutSeconds, precision: 5);
    }

    [Fact]
    public async Task CrossDissolveExcludesTheMixFromBothLoopRanges()
    {
        using var video = await Fixture.Create(EqualHistogramDissolve);

        var scenes = await SceneDetector.DetectAsync(video.Path, video.Ffmpeg, 6.5);
        var hardCutsOnly = await SceneDetector.DetectAsync(video.Path, video.Ffmpeg, 6.5, includeDissolves: false);

        Assert.Equal(new SceneRange(0, 6.5), Assert.Single(hardCutsOnly));
        Assert.Equal(2, scenes.Count);
        Assert.Equal(0, scenes[0].InSeconds);
        Assert.InRange(scenes[0].OutSeconds, 2, 2.625);
        Assert.InRange(scenes[1].InSeconds, 3.375, 4);
        Assert.Equal(6.5, scenes[1].OutSeconds, precision: 3);
    }

    [Fact]
    public async Task ShortDissolveWinsOverHardCutMarkedInsideTheMix()
    {
        using var video = await Fixture.Create(EqualHistogramDissolve
            .Replace("48,208", "16,235").Replace("duration=1:", "duration=0.5:"));

        var hardOnly = await SceneDetector.DetectAsync(video.Path, video.Ffmpeg, 6.5, sensitivity: 1, includeDissolves: false);
        var scenes = await SceneDetector.DetectAsync(video.Path, video.Ffmpeg, 6.5, sensitivity: 1);

        Assert.Equal(2, hardOnly.Count);
        Assert.InRange(hardOnly[0].OutSeconds, 2.5, 2.99);
        Assert.Equal(2, scenes.Count);
        Assert.InRange(scenes[0].OutSeconds, 1.75, 2.5);
        Assert.InRange(scenes[1].InSeconds, 3, 3.75);
    }

    [Fact]
    public async Task SustainedDissolveDoesNotTrimOnlyItsMiddle()
    {
        using var video = await Fixture.Create(
            "nullsrc=s=160x90:r=20:d=10,geq=lum='if(lt(X,W/2),48,208)':cb=128:cr=128,format=yuv444p[a];" +
            "nullsrc=s=160x90:r=20:d=10,geq=lum='if(lt(Y,H/2),48,208)':cb=128:cr=128,format=yuv444p[b];" +
            "[a][b]xfade=transition=fade:duration=4:offset=4");

        var scenes = await SceneDetector.DetectAsync(video.Path, video.Ffmpeg, 14);

        Assert.Equal(2, scenes.Count);
        Assert.InRange(scenes[0].OutSeconds, 3, 4);
        Assert.InRange(scenes[1].InSeconds, 8, 9);
        Assert.Equal(14, scenes[1].OutSeconds);
    }

    [Fact]
    public async Task DissolveLoopsTrimOpeningAndClosingBlackFades()
    {
        using var video = await Fixture.Create(EqualHistogramDissolve +
            ",fade=t=in:d=1,fade=t=out:st=5.5:d=1,tpad=stop_mode=add:stop_duration=1:color=black");

        var scenes = await SceneDetector.DetectAsync(video.Path, video.Ffmpeg, 7.5);

        Assert.Equal(2, scenes.Count);
        Assert.InRange(scenes[0].InSeconds, .875, 1.25);
        Assert.InRange(scenes[0].OutSeconds, 2, 2.625);
        Assert.InRange(scenes[1].InSeconds, 3.375, 4);
        Assert.InRange(scenes[1].OutSeconds, 5.375, 5.75);
    }

    [Fact]
    public async Task DissolveTrimsKeepAnIndependentHardCutAtItsOriginalTimestamp()
    {
        using var video = await Fixture.Create(EqualHistogramDissolve + "[fade];" +
            "color=white:s=160x90:r=20:d=2,format=yuv444p[c];[fade][c]concat=n=2:v=1:a=0");

        var scenes = await SceneDetector.DetectAsync(video.Path, video.Ffmpeg, 8.5);

        Assert.Equal(3, scenes.Count);
        Assert.InRange(scenes[0].OutSeconds, 2, 2.625);
        Assert.InRange(scenes[1].InSeconds, 3.375, 4);
        Assert.Equal(6.5, scenes[1].OutSeconds, precision: 3);
        Assert.Equal(6.5, scenes[2].InSeconds, precision: 3);
        Assert.Equal(8.5, scenes[2].OutSeconds, precision: 3);
    }

    [Fact]
    public async Task ContinuousPanDoesNotProduceDissolveRanges()
    {
        using var video = await Fixture.Create(
            "nullsrc=s=160x90:r=20:d=6,geq=lum='126+37*sin((X-23*T)/7)+34*cos((Y-10*T)/8)+20*sin((X+Y-33*T)/5)':cb=128:cr=128");

        var scenes = await SceneDetector.DetectAsync(video.Path, video.Ffmpeg, 6);

        Assert.Equal(new SceneRange(0, 6), Assert.Single(scenes));
    }

    [Fact]
    public async Task MinimumLengthMergesShortFinalScene()
    {
        using var video = await Fixture.Create(
            "color=black:s=160x90:r=10:d=1[a];color=white:s=160x90:r=10:d=1[b];" +
            "color=black:s=160x90:r=10:d=0.2[c];[a][b][c]concat=n=3:v=1:a=0");

        var scenes = await SceneDetector.DetectAsync(video.Path, video.Ffmpeg, 2.2, minimumSeconds: .5);

        Assert.Equal(new SceneRange[] { new(0, 1), new(1, 2.2) }, scenes);
    }

    [Fact]
    public async Task ContinuousFadeKeepsOneRangeAndCancellationStopsTheScan()
    {
        using var video = await Fixture.Create(
            "nullsrc=s=160x90:r=10:d=3,geq=lum='16+219*clip((T-.5)/2,0,1)':cb=128:cr=128");

        var scenes = await SceneDetector.DetectAsync(video.Path, video.Ffmpeg, 3);
        Assert.Equal(new SceneRange(0, 3), Assert.Single(scenes));

        using var stop = new CancellationTokenSource();
        var progress = new CallbackProgress(fraction => { if (fraction > 0) stop.Cancel(); });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => SceneDetector.DetectAsync(
            video.Path, video.Ffmpeg, 3, progress: progress, cancellation: stop.Token));
    }

    [Fact]
    public async Task VeryDenseCutsFailExplicitlyAtTheProposalLimit()
    {
        using var video = await Fixture.Create(
            "nullsrc=s=64x36:r=10:d=53,geq=lum='if(mod(floor(N/2),2),235,16)':cb=128:cr=128");

        var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
            SceneDetector.DetectAsync(video.Path, video.Ffmpeg, 53, minimumSeconds: .1));

        Assert.Contains($"More than {SceneDetector.MaximumScenes} scenes", error.Message);
    }

    private sealed class CallbackProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }

    private sealed class Fixture(string path, string ffmpeg) : IDisposable
    {
        public string Path { get; } = path;
        public string Ffmpeg { get; } = ffmpeg;

        public static async Task<Fixture> Create(string video, string timestampOffset = "0")
        {
            var ffmpeg = FfmpegLocator.Find();
            Assert.NotNull(ffmpeg);
            var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"Fluxelier-scenes-{Guid.NewGuid():N}.mkv");
            try
            {
                await ExternalProcess.RunAsync(ffmpeg,
                    ["-hide_banner", "-loglevel", "error", "-nostdin", "-filter_threads", "1", "-f", "lavfi",
                        "-i", video, "-c:v", "ffv1", "-threads", "1", "-output_ts_offset", timestampOffset, path],
                    null, TimeSpan.FromSeconds(15));
                return new(path, ffmpeg);
            }
            catch
            {
                File.Delete(path);
                throw;
            }
        }

        public void Dispose() => TestFiles.Delete(Path);
    }
}
