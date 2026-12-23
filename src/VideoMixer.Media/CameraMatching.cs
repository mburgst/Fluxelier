using VideoMixer.Core;

namespace VideoMixer.Media;

/// <summary>Bounded RGB statistics and a review image from one live camera.</summary>
public sealed class CameraMatchSample
{
    public const int Width = 160;
    public const int Height = 90;
    internal static ReadOnlySpan<int> Percentiles => [5, 15, 30, 50, 70, 85, 95];
    private readonly int[] _histogram = new int[3 * 256];
    private int _pixelCount;
    public ReadOnlyMemory<byte> PreviewRgba { get; private set; }
    internal bool IsUsable => _pixelCount >= Width * Height / 8;

    internal void AddFrame(byte[] rgba)
    {
        PreviewRgba = rgba;
        for (var pixel = 0; pixel < rgba.Length; pixel += 4)
        {
            // DirectShow previews may contain transparent letterbox padding.
            if (rgba[pixel + 3] != 255) continue;
            _histogram[rgba[pixel]]++;
            _histogram[256 + rgba[pixel + 1]]++;
            _histogram[512 + rgba[pixel + 2]]++;
            _pixelCount++;
        }
    }

    internal void ReadTones(LiveInputCorrection correction, Span<float> tones)
    {
        var lookup = correction == default ? null : CameraColorTransform.From(correction).CreatePreviewLookup();
        var percentiles = Percentiles;
        for (var channel = 0; channel < 3; channel++)
        {
            var start = channel * 256;
            var level = 0;
            var cumulative = _histogram[start];
            for (var index = 0; index < percentiles.Length; index++)
            {
                var rank = (_pixelCount * percentiles[index] + 99) / 100;
                while (cumulative < rank) cumulative += _histogram[start + ++level];
                // This per-channel curve is monotone, so quantiles can be graded after sampling.
                tones[channel * percentiles.Length + index] = (lookup is null ? level : lookup[start + level]) / 255f;
            }
        }
    }
}

public static class CameraMatching
{
    public static LiveInputCorrection? Estimate(CameraMatchSample reference, LiveInputCorrection referenceCorrection,
        CameraMatchSample target)
    {
        if (!reference.IsUsable || !target.IsUsable) return null;
        var levels = CameraMatchSample.Percentiles.Length;
        Span<float> source = stackalloc float[3 * levels];
        Span<float> desired = stackalloc float[3 * levels];
        Span<float> sourceLinear = stackalloc float[3 * levels];
        target.ReadTones(default, source);
        reference.ReadTones(referenceCorrection, desired);
        for (var index = 0; index < source.Length; index++) sourceLinear[index] = CameraColorTransform.ToLinear(source[index]);
        for (var channel = 0; channel < 3; channel++)
        {
            var start = channel * levels;
            if (!HasToneRange(source.Slice(start, levels), desired.Slice(start, levels))) return null;
        }

        LiveInputCorrection best = default;
        var bestError = float.PositiveInfinity;
        // Search the shared black point and solve the three gains for each candidate.
        Span<float> channelStops = stackalloc float[3];
        for (var black = -20; black <= 20; black++)
        {
            var curve = CameraColorTransform.From(new(0, 0, 0, black));
            for (var channel = 0; channel < 3; channel++)
            {
                var start = channel * levels;
                channelStops[channel] = MedianStops(source.Slice(start, levels), sourceLinear.Slice(start, levels),
                    desired.Slice(start, levels), curve);
            }
            if (!float.IsFinite(channelStops[0] + channelStops[1] + channelStops[2])) continue;
            var candidate = CameraColorTransform.FromChannelStops(channelStops[0], channelStops[1], channelStops[2], black);
            var transform = CameraColorTransform.From(candidate);
            var error = 0f;
            for (var index = 0; index < source.Length; index++)
                error += MathF.Abs(transform.Apply(sourceLinear[index], transform.Gain[index / levels]) - desired[index]);
            error = error / source.Length + Math.Abs(black) * .00005f;
            if (error >= bestError) continue;
            bestError = error;
            best = candidate;
        }
        return bestError <= .055f ? best : null;
    }

    private static bool HasToneRange(ReadOnlySpan<float> source, ReadOnlySpan<float> desired)
    {
        var first = -1;
        var last = -1;
        var count = 0;
        for (var index = 0; index < source.Length; index++)
        {
            if (!CanCompare(source[index], desired[index])) continue;
            if (first < 0) first = index;
            last = index;
            count++;
        }
        return count >= 3 && source[last] - source[first] >= .08f && desired[last] - desired[first] >= .08f;
    }

    private static float MedianStops(ReadOnlySpan<float> source, ReadOnlySpan<float> linear, ReadOnlySpan<float> desired,
        CameraColorTransform curve)
    {
        Span<float> stops = stackalloc float[source.Length];
        var count = 0;
        for (var index = 0; index < source.Length; index++)
        {
            if (!CanCompare(source[index], desired[index])) continue;
            var ungraded = (desired[index] - curve.BlackOffset) / curve.BlackScale;
            if (ungraded <= .01f || ungraded >= 1f) continue;
            stops[count++] = MathF.Log2(CameraColorTransform.ToLinear(ungraded) / linear[index]);
        }
        if (count < 2) return float.NaN;
        stops[..count].Sort();
        return (stops[(count - 1) / 2] + stops[count / 2]) / 2;
    }

    private static bool CanCompare(float source, float reference) => source is > .02f and < .98f && reference is > .02f and < .98f;
}

public sealed partial class MediaPool
{
    /// <summary>Reads three distinct recent frames after an explicit local measurement request.</summary>
    public async Task<CameraMatchSample> MeasureLiveCameraAsync(string deviceId, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
        var sample = new CameraMatchSample();
        try
        {
            await using var lease = PreviewLiveCapture(deviceId);
            var version = 0L;
            for (var measured = 0; measured < 3;)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(100), deadline.Token).ConfigureAwait(false);
                if (lease.Error is { } error) throw new IOException(error);
                if (lease.Frame is not { } frame) continue;
                byte[] preview;
                lock (frame.SyncRoot)
                {
                    if (frame.Version == version) continue;
                    version = frame.Version;
                    preview = CopyCameraSample(frame);
                }
                sample.AddFrame(preview);
                measured++;
            }
            deadline.Token.ThrowIfCancellationRequested();
            return sample;
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            throw new TimeoutException("Timed out waiting for three fresh video frames.");
        }
    }

    private static byte[] CopyCameraSample(VideoFrame frame)
    {
        var width = CameraMatchSample.Width;
        var height = CameraMatchSample.Height;
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            var row = (2 * y + 1) * frame.Height / (2 * height) * frame.Width;
            for (var x = 0; x < width; x++)
            {
                var column = (2 * x + 1) * frame.Width / (2 * width);
                frame.Pixels.AsSpan((row + column) * 4, 4).CopyTo(pixels.AsSpan((y * width + x) * 4, 4));
            }
        }
        return pixels;
    }
}
