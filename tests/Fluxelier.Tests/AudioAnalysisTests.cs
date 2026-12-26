using System.Diagnostics;
using Fluxelier.Core;
using Fluxelier.Media;
using Xunit;

namespace Fluxelier.Tests;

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
            .Select(index => (float)(.5*Math.Sin(2*Math.PI*frequency*index/rate))).ToArray();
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

    [Theory]
    [InlineData(1)]
    [InlineData(.1)]
    public void QuietAndLoudInputsUseTheWholeRange(double volume)
    {
        var analysis = new AudioAnalysis();
        var start = Stopwatch.GetTimestamp();
        var loud = 0d;
        var pause = 1d;
        // A bass note of 200 ms every half second, in blocks of 10 ms like a Windows device.
        for (var block = 0; block < 600; block++)
        {
            var samples = new float[960];
            for (var frame = 0; frame < 480; frame++)
            {
                var time = block * .01 + frame / 48000d;
                samples[2 * frame] = samples[2 * frame + 1] = time % .5 < .2 ? (float)(.5 * volume * Math.Sin(2 * Math.PI * 100 * time)) : 0;
            }
            analysis.Process(samples, start + (long)(block * .01 * Stopwatch.Frequency));
            if (block < 300 || analysis.Latest is not { } latest) continue;
            loud = Math.Max(loud, latest.Levels.Bass);
            pause = Math.Min(pause, latest.Levels.Bass);
            Assert.InRange(latest.Levels.High, 0, volume == 1 ? .3 : .05);
        }
        Assert.InRange(loud, .95, 1);
        Assert.InRange(pause, 0, .05);
        Assert.InRange(analysis.Latest!.Timestamp - start, 5.95 * Stopwatch.Frequency, 6 * Stopwatch.Frequency);
    }

    [Fact]
    public void SilenceStaysSilent()
    {
        var analysis = new AudioAnalysis();
        analysis.Process(new float[96000], Stopwatch.GetTimestamp());
        Assert.Equal((default, 0), (analysis.Latest!.Levels, analysis.Latest.Peak));
    }

    [Fact]
    public void InputsDriveMacrosWithoutChangingTheSet()
    {
        var engine = new MixerEngine();
        var (bass, high) = (engine.Project.Performance.Macros[0], engine.Project.Performance.Macros[1]);
        var opacity = new ControlTarget(ControlAction.LayerOpacity, engine.Project.Layers[0].Id);
        Assert.True(engine.BeginDriverEdit(opacity)!.Apply(bass.Id, null, 0, .5));
        engine.Execute(new(ControlAction.MacroValue, MacroId: bass.Id), .2);
        var undo = engine.UndoCount;

        engine.SetMacroInputs(new Dictionary<Guid, double> { [bass.Id] = .8, [high.Id] = 3 });
        var frame = engine.SamplePerformance();
        Assert.Equal((.8, .4, 1), (frame.Read(new(ControlAction.MacroValue, MacroId: bass.Id), .2), frame.Read(opacity, 1),
            frame.Read(new(ControlAction.MacroValue, MacroId: high.Id), 0)));
        Assert.Equal((.2, undo), (bass.Value, engine.UndoCount));
        Assert.Equal("Audio input", engine.DriverStatus(new(ControlAction.MacroValue, MacroId: bass.Id)));

        // The hand on a fader wins over the input, like over every other driver.
        engine.Execute(opacity, .9);
        Assert.Equal(.9, engine.SamplePerformance().Read(opacity, .9));
        Assert.True(engine.ResumeDriver(opacity));

        engine.SetMacroInputs(null);
        Assert.Equal(.1, engine.SamplePerformance().Read(opacity, 1), 6);
        Assert.Equal("Manual", engine.DriverStatus(new(ControlAction.MacroValue, MacroId: bass.Id)));
    }
}
