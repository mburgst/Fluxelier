using System.Collections.Immutable;
using VideoMixer.Core;

namespace VideoMixer.Media;

/// <summary>Extracts representative RGB colors from a bounded image or frozen frame.</summary>
public sealed class RetroPaletteAnalysis
{
    private readonly Sample[] _samples;

    private readonly record struct Sample(uint Rgb, int Weight)
    {
        public int Channel(int shift) => (int)((Rgb >> shift) & 255);
    }

    private readonly record struct Group(int Start, int Length, int Shift, long Weight, double Priority);

    private RetroPaletteAnalysis(Sample[] samples) => _samples = samples;

    public static RetroPaletteAnalysis Analyze(ThumbnailPixels pixels, CancellationToken cancellation = default)
    {
        if (pixels.Width is < 1 or > ColorSampling.MaximumSnapshotSide || pixels.Height is < 1 or > ColorSampling.MaximumSnapshotSide ||
            pixels.Rgba.Length != pixels.Width * pixels.Height * 4)
            throw new InvalidDataException("A palette preview requires an RGBA image up to 512 pixels on each side.");
        var histogram = new Dictionary<uint, int>();
        for (var y = 0; y < pixels.Height; y++)
        {
            cancellation.ThrowIfCancellationRequested();
            for (var x = 0; x < pixels.Width; x++)
            {
                if (!ColorSampling.TryRead(pixels, x, y, out var color)) continue;
                var weight = pixels.Rgba[(y * pixels.Width + x) * 4 + 3];
                histogram[color.Packed] = histogram.GetValueOrDefault(color.Packed) + weight;
            }
        }
        if (histogram.Count == 0) throw new InvalidDataException("The source has no visible colors to sample.");
        return new(histogram.OrderBy(pair => pair.Key).Select(pair => new Sample(pair.Key, pair.Value)).ToArray());
    }

    public ImmutableArray<uint> Extract(int count, CancellationToken cancellation = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, RetroPaletteData.MaxColors);
        cancellation.ThrowIfCancellationRequested();
        if (_samples.Length <= count)
            return _samples.OrderByDescending(sample => sample.Weight).ThenBy(sample => sample.Rgb)
                .Select(sample => sample.Rgb).ToImmutableArray();

        var colors = (Sample[])_samples.Clone();
        var groups = new List<Group>(count) { Describe(colors, 0, colors.Length) };
        while (groups.Count < count)
        {
            cancellation.ThrowIfCancellationRequested();
            var groupIndex = 0;
            for (var i = 1; i < groups.Count; i++)
                if (groups[i].Priority > groups[groupIndex].Priority) groupIndex = i;
            var group = groups[groupIndex];
            Array.Sort(colors, group.Start, group.Length, Comparer<Sample>.Create((left, right) =>
            {
                var order = left.Channel(group.Shift).CompareTo(right.Channel(group.Shift));
                return order != 0 ? order : left.Rgb.CompareTo(right.Rgb);
            }));

            var split = 1;
            long weight = colors[group.Start].Weight;
            while (split < group.Length - 1 && weight * 2 < group.Weight)
            {
                weight += colors[group.Start + split].Weight;
                split++;
            }
            groups[groupIndex] = Describe(colors, group.Start, split);
            groups.Add(Describe(colors, group.Start + split, group.Length - split));
        }
        cancellation.ThrowIfCancellationRequested();
        return groups.Select(group => (group.Weight, Color: Representative(colors.AsSpan(group.Start, group.Length), group.Weight)))
            .OrderByDescending(entry => entry.Weight).ThenBy(entry => entry.Color).Select(entry => entry.Color).ToImmutableArray();
    }

    private static Group Describe(Sample[] colors, int start, int length)
    {
        long weight = 0;
        int minR = 255, minG = 255, minB = 255, maxR = 0, maxG = 0, maxB = 0;
        foreach (var color in colors.AsSpan(start, length))
        {
            var r = color.Channel(16);
            var g = color.Channel(8);
            var b = color.Channel(0);
            minR = Math.Min(minR, r); maxR = Math.Max(maxR, r);
            minG = Math.Min(minG, g); maxG = Math.Max(maxG, g);
            minB = Math.Min(minB, b); maxB = Math.Max(maxB, b);
            weight += color.Weight;
        }
        // The channel weights agree with Retro Palette's nearest-color shader.
        var red = .30 * Square(maxR - minR);
        var green = .59 * Square(maxG - minG);
        var blue = .11 * Square(maxB - minB);
        var largest = Math.Max(red, Math.Max(green, blue));
        var shift = largest == red ? 16 : largest == green ? 8 : 0;
        return new(start, length, shift, weight, weight * largest);
    }

    private static uint Representative(ReadOnlySpan<Sample> samples, long weight)
    {
        long sumR = 0, sumG = 0, sumB = 0;
        foreach (var sample in samples)
        {
            sumR += (long)sample.Channel(16) * sample.Weight;
            sumG += (long)sample.Channel(8) * sample.Weight;
            sumB += (long)sample.Channel(0) * sample.Weight;
        }
        var r = (double)sumR / weight;
        var g = (double)sumG / weight;
        var b = (double)sumB / weight;
        var best = samples[0];
        var bestDistance = double.PositiveInfinity;
        foreach (var sample in samples)
        {
            var distance = .30 * Square(sample.Channel(16) - r) + .59 * Square(sample.Channel(8) - g) +
                .11 * Square(sample.Channel(0) - b);
            if (distance < bestDistance || distance == bestDistance && sample.Rgb < best.Rgb)
            {
                best = sample;
                bestDistance = distance;
            }
        }
        return best.Rgb;
    }

    private static double Square(double value) => value * value;
}
