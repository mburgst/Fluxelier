using System.Diagnostics;
using Fluxelier.Media;
using Silk.NET.OpenGL;

namespace Fluxelier.Desktop.Rendering;

// Recorder and lamps read through pixel buffers: the copy runs on the graphics card, and a later callback collects it.
// A direct ReadPixels would make the output wait for every frame.
public sealed partial class MixerSurface
{
    internal const int StillWidth = 1920, StillHeight = 1080;
    // A still can be the first full-size frame. Trails and feedback need some frames to build up again.
    private const int StillWarmupFrames = 24;
    private readonly PixelReadbacks _recordingReadbacks = new(), _ledReadbacks = new();
    private StillRequest? _stillRequest;

    internal ProgramRecorder? ProgramRecorder { get; set; }
    internal LedOutput? ProgramLeds { get; set; }

    private sealed class PixelReadbacks
    {
        public const int Count = 3;
        public uint[] Buffers { get; } = new uint[Count];
        public nint[] Fences { get; } = new nint[Count];
        public long[] Times { get; } = new long[Count];
        public IProgramReader? Owner { get; set; }
        public int Oldest { get; set; }
        public int Pending { get; set; }
    }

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

    private unsafe void ReadProgram(PixelReadbacks readbacks, IProgramReader reader, uint canvas, int targetWidth, int targetHeight)
    {
        var gl = _gl!;
        var bytes = (nuint)(reader.Width * reader.Height * 4);
        if (!ReferenceEquals(readbacks.Owner, reader))
        {
            ReleaseReadbacks(readbacks);
            readbacks.Owner = reader;
            for (var index = 0; index < PixelReadbacks.Count; index++)
            {
                readbacks.Buffers[index] = gl.GenBuffer();
                gl.BindBuffer(BufferTargetARB.PixelPackBuffer, readbacks.Buffers[index]);
                gl.BufferData(BufferTargetARB.PixelPackBuffer, bytes, null, BufferUsageARB.StreamRead);
            }
        }
        try
        {
            CollectReadbacks(readbacks, reader, bytes);
            var now = Stopwatch.GetTimestamp();
            if (!reader.IsDue(now)) return;
            if (readbacks.Pending == PixelReadbacks.Count)
            {
                reader.CountMissed();
                return;
            }
            DrawProgramExport(canvas, reader.Width, reader.Height, targetWidth, targetHeight, reader is ProgramRecorder { PreserveAlpha: true });
            var slot = (readbacks.Oldest + readbacks.Pending) % PixelReadbacks.Count;
            gl.BindBuffer(BufferTargetARB.PixelPackBuffer, readbacks.Buffers[slot]);
            gl.ReadPixels(0, 0, (uint)reader.Width, (uint)reader.Height, PixelFormat.Rgba, PixelType.UnsignedByte, null);
            readbacks.Fences[slot] = gl.FenceSync(SyncCondition.SyncGpuCommandsComplete, SyncBehaviorFlags.None);
            readbacks.Times[slot] = now;
            readbacks.Pending++;
        }
        finally { gl.BindBuffer(BufferTargetARB.PixelPackBuffer, 0); }
    }

    private unsafe void CollectReadbacks(PixelReadbacks readbacks, IProgramReader reader, nuint bytes)
    {
        var gl = _gl!;
        while (readbacks.Pending > 0)
        {
            var slot = readbacks.Oldest;
            if (gl.ClientWaitSync(readbacks.Fences[slot], SyncObjectMask.Bit, 0) == GLEnum.TimeoutExpired) return;
            gl.DeleteSync(readbacks.Fences[slot]);
            readbacks.Fences[slot] = 0;
            readbacks.Oldest = (slot + 1) % PixelReadbacks.Count;
            readbacks.Pending--;
            if (!reader.TryRent(out var pixels)) continue;
            gl.BindBuffer(BufferTargetARB.PixelPackBuffer, readbacks.Buffers[slot]);
            var data = gl.MapBufferRange(BufferTargetARB.PixelPackBuffer, 0, bytes, MapBufferAccessMask.ReadBit);
            if (data is null)
            {
                reader.Return(pixels);
                reader.CountMissed();
                continue;
            }
            new ReadOnlySpan<byte>(data, pixels.Length).CopyTo(pixels);
            gl.UnmapBuffer(BufferTargetARB.PixelPackBuffer);
            reader.Submit(pixels, readbacks.Times[slot]);
        }
    }

    private void ReleaseReadbacks(PixelReadbacks readbacks)
    {
        if (readbacks.Owner is null) return;
        if (_gl is { } gl)
        {
            foreach (var fence in readbacks.Fences) if (fence != 0) gl.DeleteSync(fence);
            foreach (var buffer in readbacks.Buffers) if (buffer != 0) gl.DeleteBuffer(buffer);
        }
        Array.Clear(readbacks.Fences);
        Array.Clear(readbacks.Buffers);
        readbacks.Oldest = readbacks.Pending = 0;
        readbacks.Owner = null;
    }
}
