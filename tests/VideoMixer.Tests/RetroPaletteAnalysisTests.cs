using VideoMixer.Core;
using VideoMixer.Media;
using Xunit;

namespace VideoMixer.Tests;

public sealed class RetroPaletteAnalysisTests
{
    [Fact]
    public void ExtractionUsesVisibleColorsAndUnpremultipliesPixels()
    {
        var image = new ThumbnailPixels(4, 1, [255, 0, 0, 255, 0, 0, 128, 128, 0, 0, 0, 0, 0, 7, 0, 7], true);
        var source = RetroPaletteAnalysis.Analyze(image);
        Assert.Equal<uint>([0xFF0000, 0x0000FF], source.Extract(8));
        Assert.Equal<uint>([0xFF0000], source.Extract(1));
    }

    [Fact]
    public void ExtractionFindsBothDominantColorsWithAFewOutliers()
    {
        var image = Image(Enumerable.Repeat(0xE14918u, 70)
            .Concat(Enumerable.Repeat(0x1C903Bu, 45)).Append(0x001AFFu));
        var source = RetroPaletteAnalysis.Analyze(image);
        Assert.Equal<uint>([0xE14918, 0x1C903B], source.Extract(2));
        Assert.Equal<uint>([0xE14918, 0x1C903B, 0x001AFF], source.Extract(3));
    }

    [Fact]
    public void TheFullColorCountIsDeterministicAndUsesColorsPresentInTheImage()
    {
        var gradient = Enumerable.Range(0, 64).Select(i => new RgbColor((byte)(i * 4), (byte)(i * 2), (byte)(255 - i * 3)).Packed)
            .ToArray();
        var first = RetroPaletteAnalysis.Analyze(Image(gradient));
        var reversed = RetroPaletteAnalysis.Analyze(Image(gradient.Reverse()));
        var result = first.Extract(RetroPaletteData.MaxColors);
        Assert.Equal(RetroPaletteData.MaxColors, result.Distinct().Count());
        Assert.All(result, color => Assert.Contains(color, gradient));
        Assert.Equal<uint>(result, reversed.Extract(RetroPaletteData.MaxColors));
        Assert.Equal(5, first.Extract(5).Length);
        Assert.Equal<uint>(result, first.Extract(RetroPaletteData.MaxColors));
    }

    [Fact]
    public void EmptyAndMalformedSnapshotsAreRejected()
    {
        Assert.Throws<InvalidDataException>(() => RetroPaletteAnalysis.Analyze(new(2, 1, [255, 255, 255, 0, 0, 127, 255, 0], false)));
        Assert.Throws<InvalidDataException>(() => RetroPaletteAnalysis.Analyze(new(2, 1, [255, 255, 255, 255], false)));
        var side = ColorSampling.MaximumSnapshotSide + 1;
        Assert.Throws<InvalidDataException>(() => RetroPaletteAnalysis.Analyze(new(1, side, new byte[4 * side], true)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(RetroPaletteData.MaxColors + 1)]
    public void ColorCountMustFitARetroPalette(int count)
    {
        var source = RetroPaletteAnalysis.Analyze(Image([0x4C3910]));
        Assert.Throws<ArgumentOutOfRangeException>(() => source.Extract(count));
    }

    [Fact]
    public void CancelledAnalysisAndExtractionNeverPublishColors()
    {
        var image = Image([0x422C20, 0xF5E5D6]);
        var source = RetroPaletteAnalysis.Analyze(image);
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        Assert.Throws<OperationCanceledException>(() => RetroPaletteAnalysis.Analyze(image, stop.Token));
        Assert.Throws<OperationCanceledException>(() => source.Extract(2, stop.Token));
    }

    private static ThumbnailPixels Image(IEnumerable<uint> colors)
    {
        var rgba = colors.Select(RgbColor.FromPacked).SelectMany(color => new byte[] { color.Red, color.Green, color.Blue, 255 }).ToArray();
        return new(rgba.Length / 4, 1, rgba, false);
    }
}
