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

    [Theory]
    [InlineData(46.875, SoundBand.Sub)]
    [InlineData(93.75, SoundBand.Kick)]
    [InlineData(234.375, SoundBand.LowMids)]
    [InlineData(750, SoundBand.Voice)]
    [InlineData(1875, SoundBand.HighMids)]
    [InlineData(4500, SoundBand.Presence)]
    [InlineData(9000, SoundBand.Air)]
    public void DetailedRangesSelectTheirOwnTone(double frequency, SoundBand expected)
    {
        var samples = Enumerable.Range(0, InputSpectrum.WindowSize)
            .Select(i => (float)(.5 * Math.Sin(2 * Math.PI * frequency * i / AudioAnalysis.SampleRate))).ToArray();
        var levels = new double[SoundLevels.Count];
        new InputSpectrum().Measure(samples, AudioAnalysis.SampleRate, levels);
        var strongest = Enum.GetValues<SoundBand>().Where(band => (int)band >= (int)SoundBand.Sub)
            .MaxBy(band => levels[(int)band]);
        Assert.Equal(expected, strongest);
        Assert.InRange(levels[(int)expected], .4, .55);
    }

    [Fact]
    public void NewTrebleAttackIsVisibleAboveHeldBassWithoutTempoLock()
    {
        var input = new AudioAnalysis();
        const int frames = InputSpectrum.WindowSize / 2;
        long cursor = 0;
        double Feed(bool treble)
        {
            var stereo = new float[frames * 2];
            for (var index = 0; index < frames; index++)
            {
                var t = (cursor + index) / (double)AudioAnalysis.SampleRate;
                stereo[index * 2] = stereo[index * 2 + 1] = (float)(.55 * Math.Sin(2 * Math.PI * 93.75 * t)
                    + (treble ? .16 * Math.Sin(2 * Math.PI * 9000 * t) : 0));
            }
            input.Process(stereo, cursor * Stopwatch.Frequency / AudioAnalysis.SampleRate);
            cursor += frames;
            return input.Latest!.Onset;
        }

        Assert.InRange(Feed(false), .8, 1);
        for (var i = 0; i < 10; i++) Feed(false);
        Assert.InRange(Feed(false), 0, .01);
        Assert.InRange(Feed(true), .3, 1);
        Assert.InRange(Feed(true), .3, 1);
        for (var i = 0; i < 10; i++) Feed(true);
        Assert.InRange(Feed(true), 0, .01);
        Assert.Equal(0, input.Beat.Confidence);
    }

    [Fact]
    public void BlockBoundariesPreserveTheLatestPeakAndPulse()
    {
        var data = new float[InputSpectrum.WindowSize * 2];
        data[4] = float.NaN;
        data[5] = float.PositiveInfinity;
        data[6] = .9f;
        data[^2] = .25f;
        var split = new AudioAnalysis();
        split.Process(data.AsSpan(0, 1300), 0);
        split.Process(data.AsSpan(1300), 650L * Stopwatch.Frequency / AudioAnalysis.SampleRate);
        var joined = new AudioAnalysis();
        joined.Process(data, 0);
        Assert.Equal(.25, joined.Latest!.Peak);
        Assert.Equal(split.Latest!.Peak, joined.Latest.Peak);
        Assert.Equal(split.Latest.Onset, joined.Latest.Onset);
        Assert.All(joined.Latest.Bands, value => Assert.InRange(value, 0, 1));
    }

    [Fact]
    public void DetailedAssignmentsRemainLocalAndPreserveOlderChoices()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, """{"Audio":{"Macros":[1,0,8]}}""");
            var settings = UserSettings.Load(path);
            Assert.Equal([1, 0, 8], settings.Audio.Macros);
            Assert.All(settings.Audio.AdditionalMacros, number => Assert.Equal(0, number));
            settings.Audio.SetMacro(4, 3);
            settings.Audio.SetMacro(11, 6);
            Assert.True(settings.Save());
            var restored = UserSettings.Load(path).Audio;
            Assert.Equal([1, 0, 8], restored.Macros);
            Assert.Equal(3, restored.MacroFor(4));
            Assert.Equal(6, restored.MacroFor(11));
            Assert.Throws<ArgumentOutOfRangeException>(() => restored.SetMacro(4, 9));
            File.WriteAllText(path, """{"Audio":{"Macros":[1,0,8],"AdditionalMacros":[-1,3,9]}}""");
            Assert.Equal([0, 3, 0, 0, 0, 0, 0, 0, 0], UserSettings.Load(path).Audio.AdditionalMacros);
        }
        finally { File.Delete(path); }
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
        Assert.Equal(0, analysis.Latest.Onset);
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
