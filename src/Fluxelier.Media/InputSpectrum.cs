using Fluxelier.Core;

namespace Fluxelier.Media;

public readonly record struct AudioBands(double Bass, double Mid, double High)
{
    public double At(int index) => index switch { 0 => Bass, 1 => Mid, 2 => High, _ => 0 };

    public AudioBands Smooth(AudioBands target, double elapsed, double attack, double release)
    {
        double Move(double from, double to) => to+(from-to)*Math.Exp(-elapsed/(to>from ? attack : release));
        return new(Move(Bass,target.Bass), Move(Mid,target.Mid), Move(High,target.High));
    }
}

/// <summary>Measures the level of frequency ranges in one block of mono samples.</summary>
public sealed class InputSpectrum
{
    public const int WindowSize = 2048;
    /// <summary>Limits in hertz, in the order of SoundBand.</summary>
    private static readonly (double Low, double High)[] Limits =
    [
        (40, 12000), (40, 240), (240, 2600), (2600, 12000),
        (20, 60), (60, 120), (120, 350), (350, 1200), (1200, 3000), (3000, 6500), (6500, 16000)
    ];
    private readonly PowerSpectrum _spectrum = new(WindowSize);

    public AudioBands Measure(ReadOnlySpan<float> samples, int sampleRate)
    {
        Span<double> levels = stackalloc double[Limits.Length];
        Measure(samples, sampleRate, levels);
        return Wide(levels);
    }

    public void Measure(ReadOnlySpan<float> samples, int sampleRate, Span<double> levels)
    {
        if (samples.Length != WindowSize || sampleRate < 8000 || levels.Length != Limits.Length) throw new ArgumentOutOfRangeException(nameof(samples));
        _spectrum.Transform(samples);
        levels.Clear();
        for (var bin = 1; bin < WindowSize / 2; bin++)
        {
            var hz = bin * sampleRate / (double)WindowSize;
            for (var band = 0; band < Limits.Length; band++)
                if (hz >= Limits[band].Low && hz < Limits[band].High) levels[band] += _spectrum[bin];
        }
        foreach (ref var level in levels) level = Math.Clamp(Math.Sqrt(level) * 3.266 / WindowSize, 0, 1);
    }

    internal static AudioBands Wide(ReadOnlySpan<double> levels) =>
        new(levels[(int)SoundBand.Bass], levels[(int)SoundBand.Mids], levels[(int)SoundBand.Highs]);
}
