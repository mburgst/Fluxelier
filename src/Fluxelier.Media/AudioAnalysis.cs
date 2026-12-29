using System.Collections.Immutable;
using System.Diagnostics;
using Fluxelier.Core;

namespace Fluxelier.Media;

/// <summary>Levels and beat of one running input. The capture thread feeds it, the control owner reads it.</summary>
public sealed class AudioAnalysis
{
    public const int SampleRate = 48000;
    private const int LevelInterval = InputSpectrum.WindowSize / 2;
    // Noise below this level never fills a meter. A loud moment counts for about half a minute.
    private const double QuietRange = .02, RangeSeconds = 30;
    private static readonly double RangeDecay = Math.Exp(-LevelInterval / (RangeSeconds * SampleRate));

    /// <param name="Levels">Each band compared with its own loudest recent moment. Highs carry far less energy than bass, and inputs differ in volume.</param>
    /// <param name="Peak">Highest sample since the previous measurement, from 0 to 1.</param>
    /// <param name="Timestamp">Stopwatch time of the last sample.</param>
    /// <param name="Bands">All bands in the order of SoundBand, compared in the same way.</param>
    public sealed record Sample(AudioBands Levels, double Peak, long Timestamp, ImmutableArray<double> Bands);

    private readonly InputSpectrum _spectrum = new();
    private readonly float[] _window = new float[InputSpectrum.WindowSize];
    private float[] _mono = [];
    private int _pending;
    private double _peak;
    private readonly double[] _range = [.. Enumerable.Repeat(QuietRange, SoundLevels.Count)];
    private Sample? _latest;

    public AudioBeatTracker Beat { get; } = new(SampleRate);
    public Sample? Latest => Volatile.Read(ref _latest);
    public static double Seconds(long timestamp) => timestamp / (double)Stopwatch.Frequency;

    /// <summary>Adds interleaved stereo samples. The timestamp belongs to the first one.</summary>
    public void Process(ReadOnlySpan<float> stereo, long timestamp)
    {
        var frames = stereo.Length / 2;
        if (_mono.Length < frames) _mono = new float[frames];
        for (var frame = 0; frame < frames; frame++)
        {
            var (left, right) = (stereo[2 * frame], stereo[2 * frame + 1]);
            _mono[frame] = (left + right) / 2;
            _peak = Math.Max(_peak, Math.Max(Math.Abs(left), Math.Abs(right)));
        }
        var end = Seconds(timestamp) + frames / (double)SampleRate;
        Beat.Process(_mono.AsSpan(0, frames), end);

        // Half-overlapping windows, so a drum hit reaches the macros within about 20 ms.
        for (ReadOnlySpan<float> rest = _mono.AsSpan(0, frames); !rest.IsEmpty;)
        {
            var count = Math.Min(rest.Length, LevelInterval - _pending);
            rest[..count].CopyTo(_window.AsSpan(_window.Length - LevelInterval + _pending));
            rest = rest[count..];
            _pending += count;
            if (_pending < LevelInterval) break;
            var bands = MeasureBands();
            Volatile.Write(ref _latest, new(InputSpectrum.Wide(bands.AsSpan()), Math.Min(1, _peak),
                (long)((end - rest.Length / (double)SampleRate) * Stopwatch.Frequency), bands));
            _window.AsSpan(LevelInterval).CopyTo(_window);
            _pending = 0;
            _peak = 0;
        }
    }

    private ImmutableArray<double> MeasureBands()
    {
        var levels = new double[SoundLevels.Count];
        _spectrum.Measure(_window, SampleRate, levels);
        for (var band = 0; band < levels.Length; band++)
        {
            var (range, level) = (_range[band], levels[band]);
            _range[band] = range = Math.Max(QuietRange, level > range ? range + (level - range) * .3 : range * RangeDecay);
            levels[band] = Math.Min(1, level / range);
        }
        return [.. levels];
    }
}
