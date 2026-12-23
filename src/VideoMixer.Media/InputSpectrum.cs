namespace VideoMixer.Media;

public readonly record struct AudioBands(double Bass, double Mid, double High)
{
    public double At(int index) => index switch { 0 => Bass, 1 => Mid, 2 => High, _ => 0 };

    public AudioBands Smooth(AudioBands target, double elapsed, double attack, double release)
    {
        double Move(double from, double to) => to+(from-to)*Math.Exp(-elapsed/(to>from ? attack : release));
        return new(Move(Bass,target.Bass), Move(Mid,target.Mid), Move(High,target.High));
    }
}

public sealed class InputSpectrum
{
    public const int WindowSize = 2048;
    private readonly double[] _real = new double[WindowSize], _imaginary = new double[WindowSize];
    private readonly double[] _window = Enumerable.Range(0, WindowSize)
        .Select(index => .5-.5*Math.Cos(2*Math.PI*index/(WindowSize-1))).ToArray();

    public AudioBands Measure(ReadOnlySpan<short> pcm, int sampleRate)
    {
        if (pcm.Length != WindowSize || sampleRate < 8000) throw new ArgumentOutOfRangeException(nameof(pcm));
        var reversed = 0;
        for (var index = 0; index < WindowSize; index++)
        {
            _real[reversed] = pcm[index]/32768d*_window[index];
            _imaginary[reversed] = 0;
            var bit = WindowSize/2;
            while (bit > 0 && (reversed&bit) != 0) { reversed ^= bit; bit >>= 1; }
            reversed ^= bit;
        }
        for (var size = 2; size <= WindowSize; size *= 2)
        {
            var angle = -2*Math.PI/size;
            for (var offset = 0; offset < size/2; offset++)
            {
                var cosine = Math.Cos(angle*offset);
                var sine = Math.Sin(angle*offset);
                for (var low = offset; low < WindowSize; low += size)
                {
                    var high = low+size/2;
                    var r = _real[high]*cosine-_imaginary[high]*sine;
                    var i = _real[high]*sine+_imaginary[high]*cosine;
                    _real[high] = _real[low]-r; _imaginary[high] = _imaginary[low]-i;
                    _real[low] += r; _imaginary[low] += i;
                }
            }
        }
        double bass = 0, mid = 0, highBand = 0;
        for (var bin = 1; bin < WindowSize/2; bin++)
        {
            var hz = bin * sampleRate/(double)WindowSize;
            if (hz is < 40 or > 12000) continue;
            var energy = _real[bin]*_real[bin]+_imaginary[bin]*_imaginary[bin];
            if (hz < 240) bass += energy;
            else if (hz < 2600) mid += energy;
            else highBand += energy;
        }
        double Level(double sum) => Math.Clamp(Math.Sqrt(sum)*3.266/WindowSize, 0, 1);
        return new(Level(bass), Level(mid), Level(highBand));
    }
}
