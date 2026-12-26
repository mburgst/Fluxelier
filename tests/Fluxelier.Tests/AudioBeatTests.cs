using Fluxelier.Core;
using Fluxelier.Media;
using Xunit;

namespace Fluxelier.Tests;

public sealed class AudioBeatTests
{
    private const int Rate = 48000;
    private const string Techno = "x...x...x...x...|....x.......x...|x.xxx.xxx.xxx.xx|..x...x...x...x.";
    private const string House = "x...x...x...x...|....x.......x...|x.x.x.x.x.x.x.x.|x..x..x...x..x..";
    private const string Breaks = "x..x......x.....|....x..x.x..x...|x.x.x.x.x.x.x.x.|x..x......x..x..";
    private const string DrumAndBass = "x.........x.....|....x.......x...|x.x.x.x.x.x.x.x.|x.....x...x.....";

    /// <summary>One bar pattern per line: kick, snare, hi-hat, bass, in sixteenths.</summary>
    private static float[] Music(string pattern, double bpm, double seconds, double offset, Func<double, bool>? drums = null)
    {
        var random = new Random(9);
        var output = new float[(int)(seconds * Rate)];
        var lines = pattern.Split('|');
        for (var step = 0; ; step++)
        {
            var time = offset + step * 15 / bpm;
            if (time >= seconds) break;
            if (drums is not null && !drums(time)) continue;
            for (var line = 0; line < lines.Length; line++)
            {
                if (lines[line][step % 16] != 'x') continue;
                var first = (int)(time * Rate);
                double phase = 0;
                for (var index = 0; index < Rate / 4 && first + index < output.Length; index++)
                {
                    var t = index / (double)Rate;
                    phase += 2 * Math.PI * (line == 0 ? 48 + 110 * Math.Exp(-t / .03) : 55) / Rate;
                    var noise = random.NextDouble() * 2 - 1;
                    output[first + index] += (float)(line switch
                    {
                        0 => .8 * Math.Sin(phase) * Math.Exp(-t / .09),
                        1 => .35 * noise * Math.Exp(-t / .05),
                        2 => .12 * noise * Math.Exp(-t / .02),
                        _ => .2 * (Math.Sin(phase) + Math.Sin(3 * phase) / 3) * Math.Exp(-t / .12)
                    });
                }
            }
        }
        for (var index = 0; index < output.Length; index++)
            output[index] = (float)Math.Tanh(output[index] + .05 * Math.Sin(2 * Math.PI * 220 * index / Rate) + .01 * (random.NextDouble() - .5));
        return output;
    }

    /// <summary>Feeds blocks of changing length with late and early time stamps, like a sound driver.</summary>
    private static void Play(AudioBeatTracker tracker, float[] music, Action<double>? each = null, double start = 0)
    {
        var random = new Random(3);
        for (var position = 0; position < music.Length;)
        {
            var count = Math.Min(music.Length - position, random.Next(200, 1500));
            position += count;
            var time = start + position / (double)Rate;
            tracker.Process(music.AsSpan(position - count, count), time + random.NextDouble() * .004);
            each?.Invoke(time);
        }
    }

    [Theory]
    [InlineData(Techno, 132)]
    [InlineData(Techno, 145.5)]
    [InlineData(House, 122.4)]
    [InlineData(Breaks, 130)]
    [InlineData(DrumAndBass, 174)]
    public void FindsTempoAndBeat(string pattern, double bpm)
    {
        const double offset = .37;
        var tracker = new AudioBeatTracker();
        var errors = new List<double>();
        double? found = null;
        Play(tracker, Music(pattern, bpm, 24, offset), time =>
        {
            var reading = tracker.Read(time);
            if (reading.Receiving) found ??= time;
            if (time < 12) return;
            Assert.True(reading is { Receiving: true, BeatKnown: true, Playing: false, Bpm: not null });
            // Half the tempo is a valid way to count drum and bass.
            var share = Math.Round(reading.Bpm!.Value / bpm * 2) / 2;
            Assert.Contains(share, new[] { .5, 1 });
            Assert.Equal(bpm * share, reading.Bpm.Value, bpm * share * .003);
            var beats = (time - offset) * bpm * share / 60;
            errors.Add(Math.IEEERemainder(reading.Beat - beats, share == 1 ? 1 : .5) * 60 / (bpm * share));
        });
        Assert.InRange(found ?? 99, 4, 8);
        Assert.InRange(errors.Max(Math.Abs), 0, .025);
        Assert.InRange(tracker.Confidence, .3, 1);
    }

    [Fact]
    public void ABreakWithoutDrumsKeepsTheBeatRunning()
    {
        const double bpm = 128, offset = .2;
        var tracker = new AudioBeatTracker();
        Play(tracker, Music(Techno, bpm, 26, offset, time => time is < 14 or > 19), time =>
        {
            if (time < 12) return;
            var reading = tracker.Read(time);
            Assert.True(reading.Receiving, $"Lost at {time:0.0} s.");
            Assert.Equal(bpm, reading.Bpm!.Value, .6);
            Assert.InRange(Math.Abs(Math.IEEERemainder(reading.Beat - (time - offset) * bpm / 60, 1)), 0, .12);
        });
    }

    [Fact]
    public void SilenceNoiseAndSteadyTonesHaveNoTempo()
    {
        var random = new Random(4);
        foreach (var signal in new Func<int, float>[] { _ => 0, _ => (float)(random.NextDouble() - .5), index => (float)(.4 * Math.Sin(2 * Math.PI * 440 * index / Rate)) })
        {
            var tracker = new AudioBeatTracker();
            Play(tracker, Enumerable.Range(0, 15 * Rate).Select(signal).ToArray(), time => Assert.False(tracker.Read(time).Receiving));
        }
    }

    [Fact]
    public void AnotherSongReplacesTheTempoAndAStoppedInputReleasesIt()
    {
        var tracker = new AudioBeatTracker();
        Play(tracker, Music(House, 124, 15, .1));
        Assert.Equal(124, tracker.Read(15).Bpm!.Value, .4);
        Play(tracker, Music(Techno, 145, 20, .3), start: 15);
        Assert.Equal(145, tracker.Read(35).Bpm!.Value, .5);
        Assert.False(tracker.Read(36).Receiving);
        tracker.Reset();
        Assert.False(tracker.Read(35).Receiving);
    }

    [Fact]
    public void TheUserCanDoubleTheTempoAndMoveTheBeat()
    {
        const double bpm = 87, offset = .25;
        var tracker = new AudioBeatTracker();
        var music = Music(DrumAndBass, 2 * bpm, 30, offset);
        Play(tracker, music[..(15 * Rate)]);
        if (tracker.Read(15).Bpm < 100) tracker.Scale(2);
        var start = 15d;
        Assert.Equal(2 * bpm, tracker.Read(start).Bpm!.Value, 1);
        // The off-beat is chosen on purpose and stays, although the drums are louder on the beat.
        var half = offset + (Math.Ceiling((start - offset) * 2 * bpm / 60) + .5) * 30 / bpm;
        tracker.PlaceBeat(half);
        Play(tracker, music[(15 * Rate)..], start: 15);
        Assert.Equal(2 * bpm, tracker.Read(30).Bpm!.Value, 1);
        Assert.InRange(Math.Abs(Math.IEEERemainder(tracker.Read(30).Beat - (30 - offset) * 2 * bpm / 60 - .5, 1)), 0, .15);
    }

    [Fact]
    public void TheSessionFollowsBeatsAndKeepsTheBarOfTheUser()
    {
        var time = new ManualTime();
        var engine = new MixerEngine(timeProvider: time);
        double Beat() => (time.Seconds - .1) * 2 + 7;
        void Run(double seconds)
        {
            for (var end = time.Seconds + seconds; time.Seconds < end; time.Seconds += .016)
                engine.FollowClock(new(true, false, 120, Beat(), BeatKnown: true));
        }
        Run(2);
        Assert.True(engine.FollowsExternalClock);
        Assert.InRange(Math.Abs(Math.IEEERemainder(engine.Transport.Position - Beat(), 1)), 0, .02);
        var synchronized = 0;
        engine.BeatSynchronized += () => synchronized++;
        // Sync 1 slightly beside the beat chooses the bar. The beat itself still comes from the music.
        while (Math.Abs(Math.IEEERemainder(Beat() - 2.06, 4)) > .02) Run(.001);
        engine.SynchronizeBeat();
        var bar = Math.Round(Beat());
        Run(3);
        Assert.Equal(1, synchronized);
        Assert.InRange(Math.Abs(Math.IEEERemainder(engine.Transport.Position - (Beat() - bar), 4)), 0, .02);
    }

    private sealed class ManualTime : TimeProvider
    {
        public double Seconds { get; set; }
        public override long TimestampFrequency => 1_000_000;
        public override long GetTimestamp() => (long)Math.Round(Seconds * TimestampFrequency);
    }
}
