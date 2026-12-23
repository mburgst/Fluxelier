using VideoMixer.Core;
using VideoMixer.Media;
using Xunit;

namespace VideoMixer.Tests;

public sealed class CameraMatchingTests
{
    private static readonly byte[] Tones = [34, 57, 78, 101, 124, 149, 174, 194];

    [Theory]
    [InlineData(42, 28, .62, 8, false)]
    [InlineData(-34, -42, -.75, -9, true)]
    public void FitsColorExposureAndBlackPointFromComparableChartTones(double temperature, double tint, double exposure,
        double blackPoint, bool applyOnReference)
    {
        var known = new LiveInputCorrection(temperature, tint, exposure, blackPoint);
        var expected = CameraColorTransform.From(known).CreatePreviewLookup();
        var reference = Chart(applyOnReference ? null : expected, transparentRows: 20);
        var target = Chart();
        var result = CameraMatching.Estimate(reference, applyOnReference ? known : default, target);
        Assert.NotNull(result);
        Assert.True(result.Value.IsValid);
        Assert.InRange(result.Value.Temperature, temperature - 6, temperature + 6);
        Assert.InRange(result.Value.Tint, tint - 8, tint + 8);
        Assert.InRange(result.Value.ExposureEv, exposure - .15, exposure + .15);
        Assert.InRange(result.Value.BlackPoint, blackPoint - 2, blackPoint + 2);
        var measured = CameraColorTransform.From(result.Value).CreatePreviewLookup();
        foreach (var tone in Tones)
            for (var channel = 0; channel < 3; channel++)
                Assert.InRange(Math.Abs(measured[channel * 256 + tone] - expected[channel * 256 + tone]), 0, 3);
    }

    [Fact]
    public void IdenticalInputsAndTransparentPaddingHaveANeutralCorrection()
    {
        Assert.Equal(default(LiveInputCorrection), CameraMatching.Estimate(Chart(transparentRows: 20), default, Chart()));
    }

    [Fact]
    public void MissingAndClippedSignalsDoNotGenerateACorrection()
    {
        var reference = Chart();
        var flat = new CameraMatchSample();
        var pixels = new byte[CameraMatchSample.Width * CameraMatchSample.Height * 4];
        for (var pixel = 0; pixel < pixels.Length; pixel += 4)
        {
            pixels[pixel] = 255;
            pixels[pixel + 3] = 255;
        }
        flat.AddFrame(pixels);
        Assert.Null(CameraMatching.Estimate(reference, default, new CameraMatchSample()));
        Assert.Null(CameraMatching.Estimate(reference, default, flat));
        Assert.Null(CameraMatching.Estimate(flat, default, reference));
    }

    private static CameraMatchSample Chart(byte[]? lookup = null, int transparentRows = 0)
    {
        var sample = new CameraMatchSample();
        var pixels = new byte[CameraMatchSample.Width * CameraMatchSample.Height * 4];
        for (var y = transparentRows; y < CameraMatchSample.Height - transparentRows; y++)
        for (var x = 0; x < CameraMatchSample.Width; x++)
        {
            var offset = (y * CameraMatchSample.Width + x) * 4;
            var tone = Tones[x * Tones.Length / CameraMatchSample.Width];
            pixels[offset] = lookup?[tone] ?? tone;
            pixels[offset + 1] = lookup?[256 + tone] ?? tone;
            pixels[offset + 2] = lookup?[512 + tone] ?? tone;
            pixels[offset + 3] = 255;
        }
        sample.AddFrame(pixels);
        return sample;
    }
}
