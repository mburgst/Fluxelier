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
    public sealed record Sample(AudioBands Levels, double Peak, long Timestamp, ImmutableArray<double> Bands)
    {
        /// <summary>A short pulse for a fresh rise in the spectrum, independent of tempo lock.</summary>
        public double Onset { get; init; }
    }

    private readonly InputSpectrum _spectrum = new();
    private readonly float[] _window = new float[InputSpectrum.WindowSize];
    private float[] _mono = [];
    private int _pending;
    private double _peak;
    private readonly double[] _range = [.. Enumerable.Repeat(QuietRange, SoundLevels.Count)];
    private readonly double[] _previous = new double[SoundLevels.Count];
    private double _onsetRange = QuietRange, _previousRise;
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
            _mono[frame] = (Finite(stereo[2 * frame]) + Finite(stereo[2 * frame + 1])) / 2;
        var end = Seconds(timestamp) + frames / (double)SampleRate;
        Beat.Process(_mono.AsSpan(0, frames), end);

        // Half-overlapping windows, so a drum hit reaches the macros within about 20 ms.
        for (ReadOnlySpan<float> rest = _mono.AsSpan(0, frames); !rest.IsEmpty;)
        {
            var count = Math.Min(rest.Length, LevelInterval - _pending);
            // Charge a peak to the window it belongs to, even for capture blocks larger than one hop.
            foreach (var value in stereo.Slice((frames - rest.Length) * 2, count * 2))
                _peak = Math.Max(_peak, Math.Abs(Finite(value)));
            rest[..count].CopyTo(_window.AsSpan(_window.Length - LevelInterval + _pending));
            rest = rest[count..];
            _pending += count;
            if (_pending < LevelInterval) break;
            var bands = MeasureBands(out var onset);
            Volatile.Write(ref _latest, new(InputSpectrum.Wide(bands.AsSpan()), Math.Min(1, _peak),
                (long)((end - rest.Length / (double)SampleRate) * Stopwatch.Frequency), bands) { Onset = onset });
            _window.AsSpan(LevelInterval).CopyTo(_window);
            _pending = 0;
            _peak = 0;
        }
    }

    private static float Finite(float value) => float.IsFinite(value) ? value : 0;

    private ImmutableArray<double> MeasureBands(out double onset)
    {
        Span<double> levels = stackalloc double[SoundLevels.Count];
        _spectrum.Measure(_window, SampleRate, levels);

        // Compare the seven adjacent FFT bands before automatic gain. A fresh treble attack can
        // then stand out above a held bass. Ignore small fluctuations and the low noise floor.
        var rise = 0d;
        for (var band = (int)SoundBand.Sub; band <= (int)SoundBand.Air; band++)
        {
            rise = Math.Max(rise, levels[band] - 1.15 * _previous[band] - .003);
            _previous[band] = levels[band];
        }
        var pulse = Normalize(rise, ref _onsetRange);
        // Keep the rise for two hops (43 ms) so the control owner can sample brief transients.
        onset = Math.Max(pulse, _previousRise);
        _previousRise = pulse;
        for (var band = 0; band < levels.Length; band++)
            levels[band] = Normalize(levels[band], ref _range[band]);
        return [.. levels];
    }

    private static double Normalize(double level, ref double range)
    {
        range = Math.Max(QuietRange, level > range ? range + (level - range) * .3 : range * RangeDecay);
        return Math.Min(1, level / range);
    }
}
