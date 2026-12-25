using System.Diagnostics;
using Fluxelier.Media;
using Silk.NET.OpenGL;

namespace Fluxelier.Desktop.Rendering;

// The recorder reads through pixel buffers: the copy runs on the graphics card, and a later callback collects it.
// A direct ReadPixels would make the output wait for every recorded frame.
public sealed partial class MixerSurface
{
    internal const int StillWidth = 1920, StillHeight = 1080;
    private const int RecordingReadbacks = 3;
    // A still can be the first full-size frame. Trails and feedback need some frames to build up again.
    private const int StillWarmupFrames = 24;
    private readonly uint[] _recordingBuffers = new uint[RecordingReadbacks];
    private readonly nint[] _recordingFences = new nint[RecordingReadbacks];
    private readonly long[] _recordingTimes = new long[RecordingReadbacks];
    private int _oldestReadback, _pendingReadbacks;
    private ProgramRecorder? _recordingOwner;
    private StillRequest? _stillRequest;

    internal ProgramRecorder? ProgramRecorder { get; set; }

    private sealed class StillRequest
    {
        public int RemainingFrames = StillWarmupFrames;
        public TaskCompletionSource<byte[]> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    /// <summary>Returns Program as bottom-up RGBA rows in 1920 × 1080.</summary>
    internal async Task<byte[]> CaptureStillAsync(CancellationToken cancellation)
    {
        var request = new StillRequest();
        if (Interlocked.CompareExchange(ref _stillRequest, request, null) is not null)
            throw new InvalidOperationException("Another still image is being saved.");
        try
        {
            RequestLiveFrame();
            return await request.Completion.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellation);
        }
        catch (TimeoutException) { throw new InvalidOperationException("Program is not being drawn. Restore the main window and try again."); }
        finally { Interlocked.CompareExchange(ref _stillRequest, null, request); }
    }

    private void CompleteStill(StillRequest request, uint canvas, int exportWidth, int exportHeight)
    {
        if (--request.RemainingFrames > 0) return;
        var pixels = GC.AllocateUninitializedArray<byte>(StillWidth * StillHeight * 4);
        ReadProgramFrame(canvas, StillWidth, StillHeight, exportWidth, exportHeight, pixels);
        request.Completion.TrySetResult(pixels);
    }

    private unsafe void RecordProgram(ProgramRecorder recorder, uint canvas, int exportWidth, int exportHeight)
    {
        var gl = _gl!;
        var bytes = (nuint)(recorder.Width * recorder.Height * 4);
        if (!ReferenceEquals(_recordingOwner, recorder))
        {
            ReleaseRecordingReadbacks();
            _recordingOwner = recorder;
            for (var index = 0; index < RecordingReadbacks; index++)
            {
                _recordingBuffers[index] = gl.GenBuffer();
                gl.BindBuffer(BufferTargetARB.PixelPackBuffer, _recordingBuffers[index]);
                gl.BufferData(BufferTargetARB.PixelPackBuffer, bytes, null, BufferUsageARB.StreamRead);
            }
        }
        try
        {
            CollectReadbacks(recorder, bytes);
            var now = Stopwatch.GetTimestamp();
            if (!recorder.IsDue(now)) return;
            if (_pendingReadbacks == RecordingReadbacks)
            {
                recorder.CountMissed();
                return;
            }
            DrawProgramExport(canvas, recorder.Width, recorder.Height, exportWidth, exportHeight);
            var slot = (_oldestReadback + _pendingReadbacks) % RecordingReadbacks;
            gl.BindBuffer(BufferTargetARB.PixelPackBuffer, _recordingBuffers[slot]);
            gl.ReadPixels(0, 0, (uint)recorder.Width, (uint)recorder.Height, PixelFormat.Rgba, PixelType.UnsignedByte, null);
            _recordingFences[slot] = gl.FenceSync(SyncCondition.SyncGpuCommandsComplete, SyncBehaviorFlags.None);
            _recordingTimes[slot] = now;
            _pendingReadbacks++;
        }
        finally { gl.BindBuffer(BufferTargetARB.PixelPackBuffer, 0); }
    }

    private unsafe void CollectReadbacks(ProgramRecorder recorder, nuint bytes)
    {
        var gl = _gl!;
        while (_pendingReadbacks > 0)
        {
            var slot = _oldestReadback;
            if (gl.ClientWaitSync(_recordingFences[slot], SyncObjectMask.Bit, 0) == GLEnum.TimeoutExpired) return;
            gl.DeleteSync(_recordingFences[slot]);
            _recordingFences[slot] = 0;
            _oldestReadback = (slot + 1) % RecordingReadbacks;
            _pendingReadbacks--;
            if (!recorder.TryRent(out var pixels)) continue;
            gl.BindBuffer(BufferTargetARB.PixelPackBuffer, _recordingBuffers[slot]);
            var data = gl.MapBufferRange(BufferTargetARB.PixelPackBuffer, 0, bytes, MapBufferAccessMask.ReadBit);
            if (data is null)
            {
                recorder.Return(pixels);
                recorder.CountMissed();
                continue;
            }
            new ReadOnlySpan<byte>(data, pixels.Length).CopyTo(pixels);
            gl.UnmapBuffer(BufferTargetARB.PixelPackBuffer);
            recorder.Submit(pixels, _recordingTimes[slot]);
        }
    }

    private void ReleaseRecordingReadbacks()
    {
        if (_recordingOwner is null) return;
        if (_gl is { } gl)
        {
            foreach (var fence in _recordingFences) if (fence != 0) gl.DeleteSync(fence);
            foreach (var buffer in _recordingBuffers) if (buffer != 0) gl.DeleteBuffer(buffer);
        }
        Array.Clear(_recordingFences);
        Array.Clear(_recordingBuffers);
        _oldestReadback = _pendingReadbacks = 0;
        _recordingOwner = null;
    }
}
