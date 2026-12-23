using VideoMixer.Media;
using Xunit;

namespace VideoMixer.Tests;

public sealed class AudioAnalysisTests
{
    [Theory]
    [InlineData(120,0)]
    [InlineData(950,1)]
    [InlineData(6000,2)]
    public void SyntheticTonesDriveTheirOwnBands(int frequency, int band)
    {
        const int rate = 48000;
        var pcm = Enumerable.Range(0,InputSpectrum.WindowSize)
            .Select(index => (short)(16384*Math.Sin(2*Math.PI*frequency*index/rate))).ToArray();
        var levels = new InputSpectrum().Measure(pcm,rate);
        Assert.InRange(levels.At(band), .45, .55);
        for (var index = 0; index < 3; index++)
            if (index != band) Assert.InRange(levels.At(index),0,.025);
    }

    [Fact]
    public void AttackAndReleaseUseTheirOwnTimeConstants()
    {
        var source = new AudioBands(1,0,0);
        var target = new AudioBands(0,1,0);
        var result = source.Smooth(target,.05,.025,.5);
        Assert.InRange(result.Bass,.89,.92);
        Assert.InRange(result.Mid,.85,.88);
        Assert.Equal(0,result.High);
    }
}
