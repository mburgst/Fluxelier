using Fluxelier.Core;
using Fluxelier.Media;
using Xunit;

namespace Fluxelier.Tests;

public sealed class MediaProbeTests
{
    [Fact]
    public void ApngDurationUsesAllFrameDelaysOrStaysUnknown()
    {
        static double? Duration(IEnumerable<string> packets) => MediaProbe.Parse(
            """{"streams":[{"codec_name":"apng","width":4,"height":3}],"packets":[""" +
            string.Join(",", packets) + "]}", SourceKind.Gif, 1234).DurationSeconds;
        const string shortDelay = """{"duration_time":"0.125000"}""";
        Assert.Equal(.625, Duration([shortDelay, """{"duration_time":"0.500000"}"""]));
        Assert.Null(Duration([shortDelay, "{}"]));
        Assert.Null(Duration([]));
        Assert.Equal(64, Duration(Enumerable.Repeat(shortDelay, 512)));
        Assert.Null(Duration(Enumerable.Repeat(shortDelay, 513)));
    }

    [Fact]
    public void ParserHandlesRationalFpsFormatDurationFallbackAndNonFiniteValues()
    {
        var metadata = MediaProbe.Parse("""{"streams":[{"codec_name":"h264","width":1920,"height":1080,"avg_frame_rate":"30000/1001","duration":"N/A","pix_fmt":"yuv420p"}],"format":{"duration":"12.5"}}""",SourceKind.Video,4321);
        Assert.Equal(1920,metadata.Width); Assert.Equal(1080,metadata.Height); Assert.InRange(metadata.FrameRate!.Value,29.97,29.98);
        Assert.Equal(12.5,metadata.DurationSeconds); Assert.Equal(4321,metadata.Bytes); Assert.Equal("yuv420p",metadata.PixelFormat);
        var unknown = MediaProbe.Parse("""{"streams":[{"width":1,"height":1,"avg_frame_rate":"0/0","r_frame_rate":"Infinity","duration":"NaN"}]}""",SourceKind.Video,0);
        Assert.Null(unknown.FrameRate); Assert.Null(unknown.DurationSeconds);
        Assert.Throws<InvalidDataException>(() => MediaProbe.Parse("""{"streams":[]}""",SourceKind.Video,0));
        Assert.Throws<InvalidDataException>(() => MediaProbe.Parse("""{"streams":[{"width":0,"height":10}]}""",SourceKind.Video,0));
    }

    [Theory]
    [InlineData(SourceKind.Video)]
    [InlineData(SourceKind.Image)]
    [InlineData(SourceKind.Gif)]
    [InlineData(SourceKind.Shader)]
    public async Task RealDemoSourcesCanBeInspectedAndSuccessfulResultsAreCached(SourceKind kind)
    {
        var source = DemoLibrary.Load(DemoLibrary.FindDirectory()!).First(c => c.Kind == kind);
        var probes = new MediaProbeCache(FfmpegLocator.FindProbe());
        var info = await probes.ReadAsync(kind,source.Source);
        Assert.NotEmpty(info.Codec); Assert.True(info.Bytes > 0); Assert.Same(info,probes.GetCached(kind,source.Source));
        Assert.Same(info,await probes.ReadAsync(kind,source.Source));
        if (kind != SourceKind.Shader) { Assert.True(info.Width > 0); Assert.True(info.Height > 0); }
        if (kind == SourceKind.Image) { Assert.Null(info.FrameRate); Assert.Null(info.DurationSeconds); }
        if (kind == SourceKind.Video) { Assert.True(info.FrameRate > 0); Assert.True(info.DurationSeconds > 0); }
    }

    [Fact]
    public async Task ProbeErrorsCancellationAndChangedFileInvalidateCache()
    {
        using var files = new TestMediaFolder(); var probes = new MediaProbeCache(null);
        var path = files.Write("source.frag","void mainImage(out vec4 c, in vec2 p) { c=vec4(1.0); }");
        var first = await probes.ReadAsync(SourceKind.Shader,path);
        File.AppendAllText(path,"\n// changed"); Assert.Null(probes.GetCached(SourceKind.Shader,path));
        Assert.NotSame(first,await probes.ReadAsync(SourceKind.Shader,path));
        File.WriteAllText(path,"invalid shader");
        await Assert.ThrowsAsync<InvalidDataException>(() => probes.ReadAsync(SourceKind.Shader,path));
        Assert.Null(probes.GetCached(SourceKind.Shader,path));
        File.WriteAllText(path,new string('x',128*1024+1));
        await Assert.ThrowsAsync<InvalidDataException>(() => probes.ReadAsync(SourceKind.Shader,path));
        await Assert.ThrowsAsync<FileNotFoundException>(() => probes.ReadAsync(SourceKind.Video,Path.Combine(files.Root,"missing.mp4")));
        var video = files.Write("video.mp4","");
        await Assert.ThrowsAsync<FileNotFoundException>(() => probes.ReadAsync(SourceKind.Video,video));
        using var stop = new CancellationTokenSource(); stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => probes.ReadAsync(SourceKind.Video,video,stop.Token));
        Assert.Equal("GPU generator",(await probes.ReadAsync(SourceKind.Generator,"Aurora")).Codec);
    }
}
