using VideoMixer.Media;
using Xunit;

namespace VideoMixer.Tests;

public sealed class ScrubPreviewTests
{
    private static ThumbnailPixels Pixel(byte value=1) => new(1,1,[value,0,0,255],false);
    [Fact]
    public async Task SupersededReadsNeverOverlapAndDoNotPublishLateResults()
    {
        var started=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls=new List<double>(); var active=0; var maximum=0;
        await using var preview=new ScrubPreview(async (time,_) => {
            calls.Add(time); maximum=Math.Max(maximum,Interlocked.Increment(ref active));
            try { if(time==1) { started.TrySetResult(); await release.Task; } return Pixel((byte)time); }
            finally { Interlocked.Decrement(ref active); }
        });
        var first=preview.ReadAsync(1); await started.Task;
        var skipped=preview.ReadAsync(2); var latest=preview.ReadAsync(3);
        Assert.Equal(new[] {1d},calls); release.SetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => skipped);
        Assert.Equal(3,(await latest).Rgba[0]); Assert.Equal(new[] {1d,3d},calls); Assert.Equal(1,maximum);
        await preview.ReadAsync(1); Assert.Equal(3,calls.Count); // Cancelled data was not cached.
    }
    [Fact]
    public async Task CacheIsBoundedUsesLruAndReusesFramesWithoutDecoding()
    {
        var calls=0;
        await using var preview=new ScrubPreview((time,_) => { calls++; return Task.FromResult(Pixel((byte)time)); });
        var first=await preview.ReadAsync(0);
        for(var i=1;i<ScrubPreview.CacheCapacity;i++) await preview.ReadAsync(i);
        Assert.Same(first,await preview.ReadAsync(0)); Assert.Equal(8,calls);
        await preview.ReadAsync(8); Assert.Same(first,await preview.ReadAsync(0));
        await preview.ReadAsync(1); Assert.Equal(10,calls);
    }
    [Fact]
    public async Task DisposalCancelsAndDrainsDecoderBeforeReturning()
    {
        var started=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); var stopped=false;
        var preview=new ScrubPreview(async (_,token) => {
            started.SetResult(); try { await Task.Delay(Timeout.Infinite,token); return Pixel(); }
            finally { stopped=true; }
        });
        var read=preview.ReadAsync(1); await started.Task; await preview.DisposeAsync();
        Assert.True(stopped); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => preview.ReadAsync(0)); await preview.DisposeAsync();
    }
    [Fact]
    public async Task CancelPendingWaitsForRetirementAndKeepsExistingCache()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finishCleanup = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var preview = new ScrubPreview(async (time, token) =>
        {
            if (time != 1)
                return Pixel((byte)time);
            started.SetResult();
            try { await Task.Delay(Timeout.Infinite, token); }
            finally { await finishCleanup.Task; }
            return Pixel();
        });
        var cached = await preview.ReadAsync(0);
        var read = preview.ReadAsync(1);
        await started.Task;

        var retirement = preview.CancelPendingAsync();
        var retiredBeforeCleanup = retirement.IsCompleted;
        finishCleanup.SetResult();

        Assert.False(retiredBeforeCleanup);
        await retirement;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read);
        Assert.Same(cached, await preview.ReadAsync(0));
        Assert.Equal(2, (await preview.ReadAsync(2)).Rgba[0]);
    }
    [Fact]
    public async Task FailedOversizedAndCancelledRequestsLeaveTheReaderUsable()
    {
        var calls=0;
        await using var preview=new ScrubPreview((time,_) => {
            calls++; if(time==1) throw new IOException("fixture");
            return Task.FromResult(time==2 ? new ThumbnailPixels(513,1,new byte[513*4],false) : Pixel());
        });
        await Assert.ThrowsAsync<IOException>(() => preview.ReadAsync(1));
        await Assert.ThrowsAsync<InvalidDataException>(() => preview.ReadAsync(2));
        using var cancelled=new CancellationTokenSource(); cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => preview.ReadAsync(3,cancelled.Token));
        await preview.ReadAsync(3); Assert.Equal(3,calls);
    }
    [Theory]
    [InlineData(-1)] [InlineData(double.NaN)] [InlineData(double.PositiveInfinity)] [InlineData(604801)]
    public async Task InvalidSourceTimesDoNotInvokeDecoder(double seconds)
    {
        await using var preview=new ScrubPreview((_,_) => throw new IOException("Must not decode"));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => preview.ReadAsync(seconds));
    }
    [Theory]
    [InlineData(3,3,30,2.966)] [InlineData(4,3,25,2.96)] [InlineData(3,3,0,2.966)]
    [InlineData(-1,3,30,0)] [InlineData(0.2,3,30,.2)] [InlineData(1,0.01,30,0)]
    public void EndPreviewSeeksBeforeEofWithoutRoundingForward(double position,double duration,double fps,double expected)
        => Assert.Equal(expected,PreviewSeek.Sample(position,duration,fps),6);
}
