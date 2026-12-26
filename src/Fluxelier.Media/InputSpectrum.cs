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

/// <summary>Measures the level of three frequency ranges in one block of mono samples.</summary>
public sealed class InputSpectrum
{
    public const int WindowSize = 2048;
    private readonly PowerSpectrum _spectrum = new(WindowSize);

    public AudioBands Measure(ReadOnlySpan<float> samples, int sampleRate)
    {
        if (samples.Length != WindowSize || sampleRate < 8000) throw new ArgumentOutOfRangeException(nameof(samples));
        _spectrum.Transform(samples);
        double bass = 0, mid = 0, highBand = 0;
        for (var bin = 1; bin < WindowSize / 2; bin++)
        {
            var hz = bin * sampleRate / (double)WindowSize;
            if (hz is < 40 or > 12000) continue;
            var energy = _spectrum[bin];
            if (hz < 240) bass += energy;
            else if (hz < 2600) mid += energy;
            else highBand += energy;
        }
        static double Level(double sum) => Math.Clamp(Math.Sqrt(sum) * 3.266 / WindowSize, 0, 1);
        return new(Level(bass), Level(mid), Level(highBand));
    }
}
