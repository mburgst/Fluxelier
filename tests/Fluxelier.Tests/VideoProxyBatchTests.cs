using Fluxelier.Core;
using Fluxelier.Media;
using Xunit;

namespace Fluxelier.Tests;

public sealed class VideoProxyBatchTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("fluxelier-copies-").FullName;
    private readonly string _ffmpeg = FfmpegLocator.Find()!, _ffprobe = FfmpegLocator.FindProbe()!;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private async Task<MediaResource> Video(string name, params string[] arguments)
    {
        var path = Path.Combine(_root, name);
        await HapCodecTests.Run(_ffmpeg, ["-f", "lavfi", "-i", .. arguments, "-y", path]);
        return new() { Name = name, Kind = SourceKind.Video, Source = path };
    }

    private async Task<(MediaResource Original, VideoProxy? Proxy)[]> Copy(VideoCopyKind kind, params MediaResource[] videos)
    {
        await using var batch = new VideoProxyBatch(_ffmpeg, _ffprobe, Path.Combine(_root, "copies"));
        var links = await batch.PrepareAsync(videos, kind, null, default);
        batch.KeepFiles();
        Assert.Equal(videos.Length, links.Count + batch.AlreadyHap);
        return [.. links];
    }

    [Theory]
    [InlineData(VideoCopyKind.Hap, FrameFormat.Dxt1)] [InlineData(VideoCopyKind.HapQ, FrameFormat.YCoCg)]
    public async Task HapCopiesKeepSizeRateAndLength(VideoCopyKind kind, FrameFormat format)
    {
        var video = await Video("wide.mp4", "testsrc2=size=322x182:rate=30000/1001:duration=1", "-c:v", "mpeg4", "-pix_fmt", "yuv420p");
        var clear = await Video("clear.mkv", "color=red@0.4:size=64x120:rate=25:duration=1,format=bgra", "-c:v", "ffv1");
        var links = await Copy(kind, video, clear);
        Assert.All(links, link => Assert.True(link.Proxy!.FullSize && VideoProxyInspector.IsCurrent(link.Original, link.Proxy) && link.Proxy.IsValidFor(link.Original)));
        using (var movie = HapMovie.Open(links[0].Proxy!.Path)!)
        {
            Assert.Equal((format, 320, 180), (movie.Format, movie.Width, movie.Height));
            Assert.Equal(30000 / 1001d, movie.FrameRate, 2);
            Assert.InRange(movie.Frames, 29, 31);
        }
        using (var movie = HapMovie.Open(links[1].Proxy!.Path)!)
        {
            Assert.Equal((FrameFormat.Dxt5, 64, 120), (movie.Format, movie.Width, movie.Height));
            var (texture, pixels) = (new byte[movie.TextureBytes], new byte[64 * 120 * 4]);
            movie.Read(3, texture);
            HapCodec.ToRgba(movie.Format, texture, 64, 120, pixels);
            Assert.InRange(pixels[3], 98, 106);
        }

        // Nothing is made twice, but another kind is another copy.
        var linked = links.Select(link => link.Original with { Proxy = link.Proxy }).ToArray();
        await using var again = new VideoProxyBatch(_ffmpeg, _ffprobe, Path.Combine(_root, "copies"));
        Assert.Empty(await again.PrepareAsync(linked, kind, null, default));
        Assert.Single(await again.PrepareAsync(linked, kind == VideoCopyKind.Hap ? VideoCopyKind.HapQ : VideoCopyKind.Hap, null, default));
    }

    [Fact]
    public async Task HapVideosNeedNoCopyAndSmallCopiesStaySmall()
    {
        var hap = await Video("ready.mov", "testsrc2=size=64x32:rate=25:duration=1", "-c:v", "hap");
        await using (var batch = new VideoProxyBatch(_ffmpeg, _ffprobe, Path.Combine(_root, "copies")))
        {
            Assert.Empty(await batch.PrepareAsync([hap], VideoCopyKind.Hap, null, default));
            Assert.Equal(1, batch.AlreadyHap);
        }
        var small = Assert.Single(await Copy(VideoCopyKind.Small, await Video("big.mp4", "testsrc2=size=1440x810:rate=25:duration=1", "-c:v", "mpeg4", "-pix_fmt", "yuv420p")));
        Assert.False(small.Proxy!.FullSize);
        Assert.EndsWith(".mp4", small.Proxy.Path);

        var copies = Path.Combine(_root, "copies");
        var (files, bytes) = VideoProxyBatch.Measure(copies);
        Assert.Equal((1, small.Proxy.ProxyBytes), (files, bytes));
        Assert.Equal(0, VideoProxyBatch.DeleteAll(copies));
        Assert.Equal((0, 0L), VideoProxyBatch.Measure(copies));
        Assert.False(VideoProxyInspector.IsCurrent(small.Original, small.Proxy));
    }
}
