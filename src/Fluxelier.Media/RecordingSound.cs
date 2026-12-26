using System.Diagnostics;

namespace Fluxelier.Media;

/// <summary>
/// Keeps the last seconds of a stereo input on the time line of the computer. The capture thread writes,
/// the recorder reads. Gaps become silence, and small clock differences of the sound device are evened out.
/// </summary>
internal sealed class RecordingSound
{
    internal const int SampleRate = 48000, Channels = 2;
    private const int Capacity = 4 * SampleRate, Jump = SampleRate / 20, Tolerance = SampleRate / 500;
    private readonly object _sync = new();
    private readonly float[] _samples = new float[Capacity * Channels];
    private readonly long _origin = Stopwatch.GetTimestamp();
    /// <summary>Position after the newest sample, and the position from which the ring holds valid samples.</summary>
    private long _end, _start;
    private double _drift;
    private bool _filled;
    private float[] _stretched = [];

    internal long Position(long timestamp) => (long)Math.Round((timestamp - _origin) * (double)SampleRate / Stopwatch.Frequency);

    /// <summary>Adds interleaved stereo samples. The timestamp belongs to the first one.</summary>
    internal void Write(ReadOnlySpan<float> stereo, long timestamp)
    {
        var frames = stereo.Length / Channels;
        if (frames == 0) return;
        var measured = Position(timestamp);
        lock (_sync)
        {
            if (!_filled)
            {
                _start = _end = measured;
                _filled = true;
            }
            var difference = measured - _end;
            if (Math.Abs(difference) > Jump)
            {
                _drift = 0;
                if (difference > 0) Silence(measured);
                else
                {
                    // An overlap after a device change. The samples that are already there win.
                    if (-difference >= frames) return;
                    stereo = stereo[(int)(-difference * Channels)..];
                    frames = stereo.Length / Channels;
                }
            }
            else
            {
                // The device has its own clock. One sample per block more or less cannot be heard and keeps image and sound together.
                _drift += (difference - _drift) * .05;
                if (Math.Abs(_drift) > Tolerance && frames > 64)
                {
                    var correction = Math.Sign(_drift);
                    stereo = Stretch(stereo, frames, frames + correction);
                    frames += correction;
                }
            }
            if (frames > Capacity)
            {
                _end += frames - Capacity;
                stereo = stereo[((frames - Capacity) * Channels)..];
                frames = Capacity;
            }
            Copy(stereo, _end);
            _end += frames;
            _start = Math.Max(_start, _end - Capacity);
        }
    }

    /// <summary>Copies the samples from a position on. Everything that is not available is silent.</summary>
    internal void Read(long position, Span<short> stereo)
    {
        lock (_sync)
        {
            for (var frame = 0; frame < stereo.Length / Channels; frame++, position++)
            {
                var available = _filled && position >= _start && position < _end;
                var slot = Slot(position);
                for (var channel = 0; channel < Channels; channel++)
                    stereo[frame * Channels + channel] = available
                        ? (short)Math.Clamp(_samples[slot + channel] * 32767f, short.MinValue, short.MaxValue) : (short)0;
            }
        }
    }

    private void Silence(long until)
    {
        if (until - _end >= Capacity)
        {
            Array.Clear(_samples);
            _start = _end = until;
            return;
        }
        for (; _end < until; _end++) _samples.AsSpan(Slot(_end), Channels).Clear();
        _start = Math.Max(_start, _end - Capacity);
    }

    private void Copy(ReadOnlySpan<float> stereo, long position)
    {
        var slot = Slot(position);
        var first = Math.Min(stereo.Length, _samples.Length - slot);
        stereo[..first].CopyTo(_samples.AsSpan(slot));
        stereo[first..].CopyTo(_samples);
    }

    private static int Slot(long position) => (int)((position % Capacity + Capacity) % Capacity) * Channels;

    private ReadOnlySpan<float> Stretch(ReadOnlySpan<float> stereo, int from, int to)
    {
        if (_stretched.Length < to * Channels) _stretched = new float[to * Channels];
        for (var frame = 0; frame < to; frame++)
        {
            var position = frame * (from - 1d) / (to - 1);
            var index = Math.Min((int)position, from - 2);
            var fraction = (float)(position - index);
            for (var channel = 0; channel < Channels; channel++)
                _stretched[frame * Channels + channel] = stereo[index * Channels + channel] * (1 - fraction)
                    + stereo[(index + 1) * Channels + channel] * fraction;
        }
        return _stretched.AsSpan(0, to * Channels);
    }
}
