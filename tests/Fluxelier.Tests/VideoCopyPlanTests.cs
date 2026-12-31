using Fluxelier.Core;
using Fluxelier.Media;
using Xunit;

namespace Fluxelier.Tests;

public sealed class VideoCopyPlanTests
{
    private static readonly MediaMetadata Hd = new("h264", 1920, 1080, 25, 30, "yuv420p", 8_000_000);
    private static MediaResource Video(string name) => new() { Name = name, Source = name, Kind = SourceKind.Video };

    [Theory]
    [InlineData(1920, 1080, "yuv420p", VideoCopyKind.Hap, "Hap", 777_600_000L)]
    [InlineData(1920, 1080, "yuv420p", VideoCopyKind.HapQ, "Hap Q", 1_555_200_000L)]
    [InlineData(1080, 1920, "bgra", VideoCopyKind.Hap, "Hap Alpha", 1_555_200_000L)]
    [InlineData(4320, 7680, "rgba", VideoCopyKind.HapQ, "Hap Alpha", 6_220_800_000L)]
    [InlineData(640, 480, "yuv420p", VideoCopyKind.Hap, "Hap", 115_200_000L)]
    public void BudgetUsesFrameCountAlphaAndRotatedLimits(int width, int height, string pixels, VideoCopyKind kind,
        string expectedFormat, long expectedBytes)
    {
        var (label, amount) = VideoProxyBatch.Estimate(Hd with { Width = width, Height = height, PixelFormat = pixels }, kind);
        Assert.Equal(expectedFormat, label);
        Assert.Equal(expectedBytes, amount);
    }

    [Fact]
    public void TheWholeBatchMustFitAndOnlyNewOutputsCount()
    {
        var (format, size) = VideoProxyBatch.Estimate(Hd, VideoCopyKind.Hap);
        VideoCopyItem Work(string name) => new(Video(name), (Hd.Bytes, 1), CopyAction.Encode, format, Hd, size);
        var required = size!.Value * 2;
        var plan = new VideoCopyPlan("cache", VideoCopyKind.Hap,
            [Work("A"), Work("B"), new(Video("C"), (10, 1), CopyAction.AlreadyHap, "Already Hap"),
             new(Video("D"), (5, 1), CopyAction.UseExisting, "Existing copy")], VideoCopyPlan.Reserve + required - 1);
        Assert.Equal((2, 1, 1), (plan.NewCount, plan.Existing, plan.AlreadyHap));
        Assert.Equal(60d, plan.Seconds);
        Assert.Equal(16_000_000d, plan.InputBytes);
        Assert.Equal(required, plan.Estimate);
        Assert.True(plan.ShortOnSpace);
        Assert.False(plan.NeedsSpace(VideoCopyPlan.Reserve + required, plan.Estimate));
        Assert.False(plan.NeedsSpace(null, plan.Estimate));
        Assert.True(plan.NeedsSpace(VideoCopyPlan.Reserve, size));
    }

    [Theory]
    [InlineData("yuv420p", "MPEG-4")]
    [InlineData("bgra", "FFV1")]
    public void VariableOutputNeverPresentsAnInventedFileSize(string pixels, string expected)
    {
        var info = Hd with { PixelFormat = pixels };
        var (label, size) = VideoProxyBatch.Estimate(info, VideoCopyKind.Small);
        Assert.Equal(expected, label);
        Assert.Null(size);
        var plan = new VideoCopyPlan("cache", VideoCopyKind.Small,
            [new(Video("A"), (info.Bytes, 1), CopyAction.Encode, label, info, size),
             new(Video("B"), (info.Bytes, 1), CopyAction.Encode, label, info, size)], VideoCopyPlan.Reserve);
        Assert.Null(plan.Estimate);
        Assert.True(plan.ShortOnSpace);
        Assert.False(plan.NeedsSpace(VideoCopyPlan.Reserve + 1, plan.Estimate));
    }

    [Fact]
    public async Task ReusedFilesAreInspectedWithoutWritingAndMustStillMatchAfterReview()
    {
        var folder = Directory.CreateTempSubdirectory("Fluxelier-review-").FullName;
        try
        {
            var path = Path.Combine(folder, "clip.mp4");
            var copy = Path.Combine(folder, "copy.mp4");
            var cache = Path.Combine(folder, "never-created");
            await File.WriteAllBytesAsync(path, new byte[128]);
            await File.WriteAllBytesAsync(copy, new byte[32]);
            var before = VideoProxyInspector.Snapshot(path);
            var linked = VideoProxyInspector.Snapshot(copy);
            var video = Video(path) with { Proxy = new(copy, before.Size, before.Ticks, linked.Size, linked.Ticks) };
            await using var batch = new VideoProxyBatch("not-started", "not-started", cache);
            var plan = await batch.InspectAsync([video], VideoCopyKind.Small, null, default);
            Assert.Equal(1, plan.Existing);
            Assert.Equal(0L, plan.Estimate);
            Assert.False(plan.NeedsSpace(0, 0));
            Assert.False(Directory.Exists(cache));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                batch.PrepareReviewedAsync(plan, null, new CancellationToken(true)));
            await File.AppendAllTextAsync(copy, "changed");
            await Assert.ThrowsAsync<IOException>(() => batch.PrepareReviewedAsync(plan, null, default));
            Assert.False(Directory.Exists(cache));
        }
        finally { Directory.Delete(folder, recursive: true); }
    }
}
