using System.Threading.Channels;
using VideoMixer.Core;
using VideoMixer.Media;
using Xunit;

namespace VideoMixer.Tests;

public sealed class LiveCaptureMediaTests
{
    private const string Device = "@device_pnp_camera-1";

    [Fact]
    public void DirectShowListsVideoByExactAlternativeId()
    {
        var devices = DirectShowCaptureBackend.ParseDevices("""
            [dshow @ 000001] "USB capture" (video)
            [dshow @ 000001]   Alternative name "@device_pnp_camera-1"
            [dshow @ 000001] "USB capture" (video, audio)
            [dshow @ 000001]   Alternative name "@device_pnp_camera-2"
            [in#0 @ 000001] "OBS Virtual Camera" (video)
            [in#0 @ 000001]   Alternative name "@device_sw_obs-camera"
            [dshow @ 000001] "Microphone" (audio)
            [dshow @ 000001]   Alternative name "@device_cm_mic"
            [dshow @ 000001] "Duplicate enumeration" (video)
            [dshow @ 000001]   Alternative name "@device_pnp_camera-1"
            [dshow @ 000001] "Invalid identifier" (video)
            [dshow @ 000001]   Alternative name "@device_pnp_invalid:audio=Microphone"
            """);

        Assert.Equal(new[]
        {
            new LiveCaptureDevice(Device, "USB capture"),
            new LiveCaptureDevice("@device_pnp_camera-2", "USB capture"),
            new LiveCaptureDevice("@device_sw_obs-camera", "OBS Virtual Camera")
        }, devices);
    }

    [Fact]
    public async Task PreviewAndTwoPlacementsShareCaptureAndPauseHoldsOneFrame()
    {
        var backend = new FakeBackend();
        await using var pool = new MediaPool(backend);
        var engine = NewProject();
        var first = engine.Project.Layers[0];
        var second = engine.Project.Layers[1];
        pool.Synchronize(engine.Project);
        Assert.Equal(Device, Assert.Single(await pool.ListLiveDevicesAsync()).Id);
        Assert.Equal(0, backend.OpenCount);

        await using var preview = pool.PreviewLiveCapture(Device);
        var capture = await backend.NextOpen();
        capture.Paint(12);
        Assert.True(preview.IsReady);
        engine.Execute(new(ControlAction.LaunchClip, first.Id));
        engine.Execute(new(ControlAction.LaunchClip, second.Id));
        pool.Synchronize(engine.Project);
        Assert.Same(preview.Frame, pool.FrameFor(first.Id));
        Assert.Same(preview.Frame, pool.FrameFor(second.Id));
        await preview.DisposeAsync();
        Assert.Equal(1, backend.OpenCount);

        engine.Execute(new(ControlAction.PauseLayer, first.Id));
        pool.Synchronize(engine.Project);
        capture.Paint(200);
        Assert.Equal((byte)12, pool.FrameFor(first.Id)!.Pixels[0]);
        Assert.Equal((byte)200, pool.FrameFor(second.Id)!.Pixels[0]);
        Assert.Contains("Paused", pool.LiveCaptureStatus(first.Id));
        engine.Execute(new(ControlAction.StopLayer, first.Id));
        pool.Synchronize(engine.Project);
        Assert.Equal(1, pool.ActiveDecoderCount);

        engine.Execute(new(ControlAction.StopLayer, second.Id));
        pool.Synchronize(engine.Project);
        await capture.Cancelled.Task.WaitAsync(TimeSpan.FromSeconds(4));
        Assert.Equal(0, pool.ActiveDecoderCount);
        Assert.Null(pool.FrameFor(first.Id));
        Assert.Null(pool.FrameFor(second.Id));
    }

    [Fact]
    public async Task DisconnectNeverRetriesUntilExplicitLaunchAndKeepsOldPixelsHidden()
    {
        var backend = new FakeBackend();
        await using var pool = new MediaPool(backend);
        var engine = NewProject();
        var layer = engine.Project.Layers[0];
        engine.Execute(new(ControlAction.LaunchClip, layer.Id));
        pool.Synchronize(engine.Project);
        var capture = await backend.NextOpen();
        capture.Paint(21);
        Assert.NotNull(pool.FrameFor(layer.Id));
        capture.Disconnected.TrySetResult();
        await Until(() => pool.ErrorFor(layer.Id) is not null);

        for (var i = 0; i < 3; i++) pool.Synchronize(engine.Project);
        Assert.Equal(1, backend.OpenCount);
        Assert.Null(pool.FrameFor(layer.Id));
        Assert.Contains("signal stopped", pool.ErrorFor(layer.Id));

        engine.Execute(new(ControlAction.LaunchClip, layer.Id));
        pool.Synchronize(engine.Project);
        var next = await backend.NextOpen();
        next.Paint(50);
        Assert.Equal(2, backend.OpenCount);
        Assert.Equal((byte)50, pool.FrameFor(layer.Id)!.Pixels[0]);
    }

    [Fact]
    public async Task ReplacementWaitsForNativeRetirementAndCancelledReplacementsDoNotOpen()
    {
        var backend = new FakeBackend(holdCleanup: true);
        await using var pool = new MediaPool(backend);
        var first = pool.PreviewLiveCapture(Device);
        var prior = await backend.NextOpen();
        first.Dispose();
        await prior.Cancelled.Task.WaitAsync(TimeSpan.FromSeconds(4));
        try
        {
            for (var i = 0; i < 64; i++) pool.PreviewLiveCapture(Device).Dispose();
            await using var replacement = pool.PreviewLiveCapture(Device);
            Assert.Equal(1, backend.OpenCount);
            Assert.False(replacement.IsReady);
            prior.Cleanup.TrySetResult();
            var next = await backend.NextOpen();
            next.Cleanup.TrySetResult();
            next.Paint(123);
            Assert.Equal(2, backend.OpenCount);
            Assert.Equal((byte)123, replacement.Frame!.Pixels[0]);
        }
        finally { prior.Cleanup.TrySetResult(); }
    }

    private static MixerEngine NewProject()
    {
        var engine = new MixerEngine();
        foreach (var layer in engine.Project.Layers.Take(2))
            engine.SetClip(layer.Id, 0, new() { Kind = SourceKind.LiveCapture, Source = Device, Name = "USB capture" });
        return engine;
    }

    private static async Task Until(Func<bool> ready)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        while (!ready()) await Task.Delay(20, timeout.Token);
    }

    private sealed class FakeBackend(bool holdCleanup = false) : ILiveCaptureBackend
    {
        private int _openCount;
        private readonly Channel<CaptureAttempt> _opened = Channel.CreateUnbounded<CaptureAttempt>();
        public int OpenCount => Volatile.Read(ref _openCount);
        public Task<IReadOnlyList<LiveCaptureDevice>> ListDevicesAsync(CancellationToken cancellation) =>
            Task.FromResult<IReadOnlyList<LiveCaptureDevice>>([new(Device, "USB capture")]);

        public async Task CaptureAsync(string deviceId, Func<Memory<byte>> nextFrame, Action publish, CancellationToken cancellation)
        {
            Assert.Equal(Device, deviceId);
            cancellation.ThrowIfCancellationRequested();
            Interlocked.Increment(ref _openCount);
            var attempt = new CaptureAttempt(nextFrame, publish);
            _opened.Writer.TryWrite(attempt);
            try { await attempt.Disconnected.Task.WaitAsync(cancellation); }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                attempt.Cancelled.TrySetResult();
                if (holdCleanup) await attempt.Cleanup.Task.WaitAsync(TimeSpan.FromSeconds(4));
                throw;
            }
        }

        public async Task<CaptureAttempt> NextOpen()
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            return await _opened.Reader.ReadAsync(timeout.Token);
        }
    }

    private sealed class CaptureAttempt(Func<Memory<byte>> nextFrame, Action publish)
    {
        public TaskCompletionSource Cancelled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Cleanup { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Disconnected { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Paint(byte color)
        {
            nextFrame().Span.Fill(color);
            publish();
        }
    }
}
