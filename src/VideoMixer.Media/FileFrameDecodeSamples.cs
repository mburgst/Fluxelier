namespace VideoMixer.Media;

public readonly record struct FileFrameDecodeSample(long Version, long PacingStarted, long ReadStarted, long ReadCompleted,
    long PublishStarted, long Published, int ReadCalls);

public readonly record struct FileDecoderLifecycle(long Requested, long WorkerStarted, long LaunchStarted, long ProcessStarted,
    long FirstFrame, long StopStarted, long StopReturned);

/// <summary>Bounded, opt-in timeline from the file decoder. All times use Stopwatch ticks.</summary>
public sealed class FileFrameDecodeSamples
{
    private readonly FileFrameDecodeSample[] _samples = new FileFrameDecodeSample[2048];
    private int _count;
    internal long Requested, WorkerStarted, LaunchStarted, ProcessStarted, StopStarted, StopReturned;

    public ReadOnlySpan<FileFrameDecodeSample> Frames => _samples.AsSpan(0, Volatile.Read(ref _count));

    public FileDecoderLifecycle ReadLifecycle()
    {
        var frames = Frames;
        return new(Requested, Volatile.Read(ref WorkerStarted), Volatile.Read(ref LaunchStarted), Volatile.Read(ref ProcessStarted),
            frames.IsEmpty ? 0 : frames[0].Published, Volatile.Read(ref StopStarted), Volatile.Read(ref StopReturned));
    }

    internal void Record(FileFrameDecodeSample sample)
    {
        var index = _count;
        if (index == _samples.Length) return;
        _samples[index] = sample;
        Volatile.Write(ref _count, index + 1);
    }
}
