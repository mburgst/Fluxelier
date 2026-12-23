using System.Diagnostics;
using System.Runtime.InteropServices;
using VideoMixer.Media;

namespace VideoMixer.Desktop.Rendering;

/// <summary>Reusable CPU-write staging textures owned by one ANGLE immediate context.</summary>
internal sealed class D3d11UploadPool(ID3d11StagingContext device) : IDisposable
{
    internal const int MaxSlots = 8;
    private static readonly TimeSpan IdleTime = TimeSpan.FromSeconds(1);
    private readonly Slot?[] _slots = new Slot?[MaxSlots];
    private int _next;
    private bool _unavailable;

    private sealed class Slot(nint texture, uint width, uint height, long now)
    {
        internal nint Texture { get; } = texture;
        internal uint Width { get; } = width;
        internal uint Height { get; } = height;
        internal long LastUse = now;
        internal ulong Attempt;
        internal ulong CopiedInSubmission;
    }

    internal int ResidentSlots { get; private set; }
    internal int PeakSlots { get; private set; }
    internal bool Unavailable => _unavailable;

    internal nint Stage(uint width, uint height, ReadOnlySpan<byte> pixels, ulong submission, ulong completed, long now,
        out bool busy, BenchmarkRenderSamples? samples = null)
    {
        var source = new UploadInput { Pixels = pixels };
        return StageCore(width, height, ref source, submission, completed, now, out busy, samples);
    }

    internal nint StageLatest(uint width, uint height, VideoFrame frame, long minimum, bool packed, ulong submission, ulong completed,
        long now, out long version, out long copyTicks)
    {
        var source = new UploadInput { Frame = frame, Minimum = minimum, Packed = packed };
        var staged = StageCore(width, height, ref source, submission, completed, now, out _, samples: null);
        version = source.Version;
        copyTicks = source.CopyTicks;
        return staged;
    }

    private ref struct UploadInput
    {
        internal ReadOnlySpan<byte> Pixels;
        internal VideoFrame? Frame;
        internal bool Packed;
        internal long Minimum, Version, CopyTicks;
    }

    private nint StageCore(uint width, uint height, ref UploadInput source, ulong submission, ulong completed, long now,
        out bool busy, BenchmarkRenderSamples? samples)
    {
        busy = false;
        if (_unavailable) return 0;
        try
        {
            var empty = -1;
            for (var offset = 0; offset < _slots.Length; offset++)
            {
                var index = (_next + offset) % _slots.Length;
                if (_slots[index] is not { } slot)
                {
                    if (empty < 0) empty = index;
                    continue;
                }
                if (slot.Width != width || slot.Height != height) continue;
                // A fence past the copy makes this slot eligible for Map. The driver's
                // nonblocking Map is still the fallback check for other in-flight work.
                if (slot.CopiedInSubmission <= completed && slot.Attempt != submission &&
                    TryWrite(slot, index, ref source, submission, now, samples) != 0) return slot.Texture;
                if (source.Version != 0) return 0;
                busy = true;
            }
            if (empty < 0) return 0;
            var created = new Slot(device.CreateUploadStaging(width, height), width, height, now);
            _slots[empty] = created;
            ResidentSlots++;
            PeakSlots = Math.Max(PeakSlots, ResidentSlots);
            var staged = TryWrite(created, empty, ref source, submission, now, samples);
            busy = staged == 0;
            return staged;
        }
        catch (Exception error) when (error is COMException or InvalidOperationException)
        {
            _unavailable = true;
            busy = false;
            Dispose();
            AppLog.Write("D3D11 mapped staging is unavailable; using direct uploads. " + error.Message);
            return 0;
        }
    }

    private nint TryWrite(Slot slot, int index, ref UploadInput source, ulong submission, long now, BenchmarkRenderSamples? samples)
    {
        slot.Attempt = submission;
        var written = source.Frame is { } frame && device is D3d11Interop.TransferContext transfer
            ? transfer.TryWriteLatest(slot.Texture, slot.Width, slot.Height, frame, source.Minimum, source.Packed, out source.Version, out source.CopyTicks)
            : device.TryWriteStaging(slot.Texture, slot.Width, slot.Height, source.Pixels, samples);
        if (!written) return 0;
        _next = (index + 1) % _slots.Length;
        slot.LastUse = now;
        slot.CopiedInSubmission = submission;
        return slot.Texture;
    }

    internal void Trim(long now, ulong completed)
    {
        for (var i = 0; i < _slots.Length; i++)
            if (_slots[i] is { } slot && slot.CopiedInSubmission <= completed && Stopwatch.GetElapsedTime(slot.LastUse, now) >= IdleTime)
                Release(i, slot);
    }

    internal void RetryUnsubmittedMaps(ulong submission)
    {
        foreach (var slot in _slots)
            if (slot is not null && slot.Attempt == submission && slot.CopiedInSubmission != submission)
                slot.Attempt = 0;
    }

    public void Dispose()
    {
        for (var i = 0; i < _slots.Length; i++)
            if (_slots[i] is { } slot) Release(i, slot);
    }

    private void Release(int index, Slot slot)
    {
        _slots[index] = null;
        ResidentSlots--;
        D3d11Interop.Release(slot.Texture);
    }
}
