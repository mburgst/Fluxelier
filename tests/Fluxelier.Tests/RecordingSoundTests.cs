using System.Diagnostics;
using Fluxelier.Core;
using Fluxelier.Media;
using Xunit;

namespace Fluxelier.Tests;

public sealed class RecordingSoundTests
{
    private const int Rate = RecordingSound.SampleRate, Block = 480;

    [Theory]
    [InlineData(1)]
    [InlineData(1.0005)]
    [InlineData(.9995)]
    public void SoundStaysOnTimeWithAnotherDeviceClock(double deviceSpeed)
    {
        var sound = new RecordingSound();
        var start = Stopwatch.GetTimestamp();
        var random = new Random(5);
        var worst = 0d;
        var clicks = 0;
        // Two minutes with one click per second of real time, delivered in blocks of a device that runs too fast or too slow.
        for (var block = 0; block < 120 * Rate / Block; block++)
        {
            var samples = new float[Block * 2];
            double Time(double sample) => sample / (Rate * deviceSpeed);
            var first = Time(block * (double)Block);
            for (var frame = 0; frame < Block; frame++)
                if (Math.Floor(Time(block * (double)Block + frame)) != Math.Floor(Time(block * (double)Block + frame - 1)))
                    samples[frame * 2] = samples[frame * 2 + 1] = 1;
            sound.Write(samples, start + (long)((first + random.NextDouble() * .001) * Stopwatch.Frequency));
            if (block % 50 != 49) continue;
            var second = Math.Floor(first);
            if (second < 5 || first - second > .5) continue;
            var target = new short[Rate / 5 * 2];
            var expected = sound.Position(start + (long)(second * Stopwatch.Frequency));
            sound.Read(expected - Rate / 10, target);
            var loudest = Enumerable.Range(0, target.Length / 2).MaxBy(frame => (int)target[frame * 2]);
            Assert.True(target[loudest * 2] > 10000, $"Click of second {second} is missing.");
            worst = Math.Max(worst, Math.Abs(loudest - Rate / 10) / (double)Rate);
            clicks++;
        }
        Assert.InRange(clicks, 100, 120);
        Assert.InRange(worst, 0, .006);
    }

    [Fact]
    public void GapsAndMissingTimesAreSilent()
    {
        var sound = new RecordingSound();
        var start = Stopwatch.GetTimestamp();
        long At(double seconds) => start + (long)(seconds * Stopwatch.Frequency);
        var loud = Enumerable.Repeat(.5f, Block * 2).ToArray();
        var target = new short[Rate * 2];
        sound.Read(sound.Position(start), target);
        Assert.All(target, sample => Assert.Equal(0, sample));
        for (var block = 0; block < 50; block++) sound.Write(loud, At(block * .01));
        for (var block = 0; block < 50; block++) sound.Write(loud, At(.8 + block * .01));
        sound.Read(sound.Position(start), target);
        bool Loud(double seconds) => target[(int)(seconds * Rate) * 2] > 10000;
        Assert.True(Loud(.1) && Loud(.45) && Loud(.85) && !Loud(.55) && !Loud(.75));
        // Ten seconds later the ring only holds the new samples.
        sound.Write(loud, At(10));
        sound.Read(sound.Position(At(.9)), target);
        Assert.All(target, sample => Assert.Equal(0, sample));
        sound.Read(sound.Position(At(10)) - 100, target.AsSpan(0, 400));
        Assert.True(target[0] == 0 && target[300] > 10000);
        // Blocks before the newest sample are ignored.
        sound.Write(new float[Block * 2], At(9.95));
        sound.Read(sound.Position(At(10)) + 5, target.AsSpan(0, 2));
        Assert.True(target[0] > 10000);
    }

    [Fact]
    public async Task ARecordingHoldsSoundAndImageOfTheSameMoment()
    {
        var ffmpeg = FfmpegLocator.Find()!;
        Assert.NotNull(ffmpeg);
        var folder = Directory.CreateTempSubdirectory("Fluxelier-sound-").FullName;
        try
        {
            var path = Path.Combine(folder, "sound.mp4");
            var encoder = await RecordingEncoder.FindAsync(ffmpeg, 720, 30, CancellationToken.None);
            var sound = new RecordingSound();
            var begin = Stopwatch.GetTimestamp();
            // A flash and a tone share the first 100 ms of every second. The sound arrives in blocks and 60 ms late.
            static bool Active(double seconds) => seconds - Math.Floor(seconds) < .1;
            using var stop = new CancellationTokenSource();
            var capture = Task.Factory.StartNew(() =>
            {
                for (var block = 0L; !stop.IsCancellationRequested; block++)
                {
                    var time = block * Block / (double)Rate;
                    while (Stopwatch.GetElapsedTime(begin).TotalSeconds < time + .07) Thread.Sleep(1);
                    var samples = new float[Block * 2];
                    for (var frame = 0; frame < Block; frame++)
                        if (Active(time + frame / (double)Rate)) samples[frame * 2] = samples[frame * 2 + 1] = (float)Math.Sin(frame * Math.PI / 24) * .8f;
                    sound.Write(samples, begin + (long)(time * Stopwatch.Frequency));
                }
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            var recorder = new ProgramRecorder(ffmpeg, encoder, path, 720, 30, sound);
            while (Stopwatch.GetElapsedTime(begin).TotalSeconds < 4.6)
            {
                var now = Stopwatch.GetTimestamp();
                if (recorder.IsDue(now) && recorder.TryRent(out var pixels))
                {
                    pixels.AsSpan().Fill((byte)(Active(Stopwatch.GetElapsedTime(begin, now).TotalSeconds) ? 255 : 0));
                    recorder.Submit(pixels, now);
                }
                await Task.Delay(3);
            }
            await recorder.StopAsync();
            await stop.CancelAsync();
            await capture;
            Assert.Null(recorder.Error);

            var levels = new List<double>();
            await ExternalProcess.ReadFramesAsync(ffmpeg, ["-hide_banner", "-loglevel", "error", "-i", path, "-vf", "scale=2:2:flags=area",
                "-f", "rawvideo", "-pix_fmt", "gray", "pipe:1"], 4, TimeSpan.FromSeconds(30), CancellationToken.None, frame => levels.Add(frame[0]), _ => { });
            var tones = new List<double>();
            await ExternalProcess.ReadFramesAsync(ffmpeg, ["-hide_banner", "-loglevel", "error", "-i", path, "-vn", "-af", "aresample=48000,asetnsamples=n=480", "-ac", "1",
                "-f", "s16le", "pipe:1"], 960, TimeSpan.FromSeconds(30), CancellationToken.None, block =>
                {
                    var peak = 0;
                    for (var index = 0; index < 960; index += 2) peak = Math.Max(peak, Math.Abs((int)BitConverter.ToInt16(block, index)));
                    tones.Add(peak);
                }, _ => { });
            static double[] Starts(List<double> values, double threshold, double step) => Enumerable.Range(1, values.Count - 1)
                .Where(index => values[index] > threshold && values[index - 1] <= threshold).Select(index => index * step).ToArray();
            var flashes = Starts(levels, 120, 1 / 30d);
            var sounds = Starts(tones, 8000, .01);
            Assert.InRange(flashes.Length, 3, 5);
            Assert.InRange(tones.Count / 100d - levels.Count / 30d, -.06, .06);
            Assert.All(flashes, flash => Assert.True(sounds.Any(start => Math.Abs(start - flash) < .065),
                $"flash {flash:0.000}, tones {string.Join(' ', sounds.Select(start => start.ToString("0.000")))}"));
        }
        finally { Directory.Delete(folder, true); }
    }
}
