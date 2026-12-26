namespace Fluxelier.Media;

/// <summary>Hann window and radix-2 transform of one block of samples. An instance belongs to one thread.</summary>
internal sealed class PowerSpectrum
{
    private readonly double[] _real, _imaginary, _window, _cosine, _sine;
    private readonly int[] _reversed;

    internal PowerSpectrum(int size)
    {
        if (size < 2 || (size & (size - 1)) != 0) throw new ArgumentOutOfRangeException(nameof(size));
        Size = size;
        _real = new double[size];
        _imaginary = new double[size];
        _window = new double[size];
        _reversed = new int[size];
        _cosine = new double[size / 2];
        _sine = new double[size / 2];
        for (int index = 0, reversed = 0; index < size; index++)
        {
            _window[index] = .5 - .5 * Math.Cos(2 * Math.PI * index / (size - 1));
            _reversed[index] = reversed;
            var bit = size / 2;
            while (bit > 0 && (reversed & bit) != 0) { reversed ^= bit; bit >>= 1; }
            reversed ^= bit;
        }
        for (var index = 0; index < size / 2; index++) (_sine[index], _cosine[index]) = Math.SinCos(-2 * Math.PI * index / size);
    }

    internal int Size { get; }

    /// <summary>Power of one frequency bin after <see cref="Transform"/>.</summary>
    internal double this[int bin] => _real[bin] * _real[bin] + _imaginary[bin] * _imaginary[bin];

    internal void Transform(ReadOnlySpan<float> samples)
    {
        if (samples.Length != Size) throw new ArgumentOutOfRangeException(nameof(samples));
        for (var index = 0; index < Size; index++)
        {
            _real[_reversed[index]] = samples[index] * _window[index];
            _imaginary[index] = 0;
        }
        for (var half = 1; half < Size; half *= 2)
        {
            var step = Size / (2 * half);
            for (var offset = 0; offset < half; offset++)
            {
                var (cosine, sine) = (_cosine[offset * step], _sine[offset * step]);
                for (var low = offset; low < Size; low += 2 * half)
                {
                    var high = low + half;
                    var real = _real[high] * cosine - _imaginary[high] * sine;
                    var imaginary = _real[high] * sine + _imaginary[high] * cosine;
                    _real[high] = _real[low] - real;
                    _imaginary[high] = _imaginary[low] - imaginary;
                    _real[low] += real;
                    _imaginary[low] += imaginary;
                }
            }
        }
    }
}
