using System.Diagnostics;
using Fluxelier.Core;
using Fluxelier.Media;
using Xunit;

namespace Fluxelier.Tests;

public sealed class ProgramRecorderTests
{
    [Fact]
    public async Task RecordsUprightFramesInRealTimeAndClosesAPlayableFile()
    {
        var ffmpeg = FfmpegLocator.Find()!;
        Assert.NotNull(ffmpeg);
        var folder = Directory.CreateTempSubdirectory("Fluxelier-recording-").FullName;
        try
        {
            var path = RecordingFiles.Next(folder, DateTime.Now, ".mp4");
            var encoder = await RecordingEncoder.FindAsync(ffmpeg, 720, 30, CancellationToken.None);
            var recorder = new ProgramRecorder(ffmpeg, encoder, path, 720, 30);
            var clock = Stopwatch.StartNew();
            var captured = 0;
            // One second of regular frames, then a pause that the recorder has to fill itself.
            while (clock.ElapsedMilliseconds < 1000)
            {
                var now = Stopwatch.GetTimestamp();
                if (recorder.IsDue(now) && recorder.TryRent(out var pixels))
                {
                    captured++;
                    // OpenGL rows start at the bottom: red lower half, blue upper half.
                    for (var i = 0; i < pixels.Length; i += 4)
                    {
                        var lower = i < pixels.Length / 2;
                        (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = ((byte)(lower ? 255 : 0), 0, (byte)(lower ? 0 : 255), 0);
                    }
                    recorder.Submit(pixels, now);
                }
                await Task.Delay(4);
            }
            await Task.Delay(1000);
            await recorder.StopAsync();
            Assert.Null(recorder.Error);
            Assert.False(recorder.IsRunning);
            Assert.InRange(captured, 5, 32);

            var metadata = await MediaProbe.ReadAsync(SourceKind.Video, path, FfmpegLocator.FindProbe());
            Assert.Equal((1280, 720), (metadata.Width, metadata.Height));
            Assert.Equal(30, metadata.FrameRate!.Value, 2);
            Assert.InRange(metadata.DurationSeconds!.Value, 1.7, 3.5);
            Assert.Equal(recorder.Duration.TotalSeconds, metadata.DurationSeconds.Value, 1);

            var frame = Array.Empty<byte>();
            await ExternalProcess.ReadFramesAsync(ffmpeg, ["-hide_banner", "-loglevel", "error", "-ss", "0.5", "-i", path,
                "-frames:v", "1", "-vf", "scale=16:16:flags=area", "-f", "rawvideo", "-pix_fmt", "rgb24", "pipe:1"],
                16 * 16 * 3, TimeSpan.FromSeconds(20), CancellationToken.None, pixels => frame = pixels.ToArray(), _ => { });
            Assert.True(frame[2] > 180 && frame[0] < 80, "The upper half must stay blue.");
            Assert.True(frame[^3] > 180 && frame[^1] < 80, "The lower half must stay red.");
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public async Task ReportsAnUnwritableFileAndReleasesTheEncoder()
    {
        var ffmpeg = FfmpegLocator.Find()!;
        Assert.NotNull(ffmpeg);
        var encoder = new RecordingEncoder("mpeg4", "MPEG-4", "+faststart");
        var path = Path.Combine(Path.GetTempPath(), "Fluxelier-missing-" + Guid.NewGuid(), "recording.mp4");
        var recorder = new ProgramRecorder(ffmpeg, encoder, path, 720, 30);
        var clock = Stopwatch.StartNew();
        while (recorder.IsRunning && clock.Elapsed < TimeSpan.FromSeconds(15))
        {
            if (recorder.IsDue(Stopwatch.GetTimestamp()) && recorder.TryRent(out var pixels)) recorder.Submit(pixels, Stopwatch.GetTimestamp());
            await Task.Delay(5);
        }
        await recorder.Completion.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.NotNull(recorder.Error);
        Assert.False(recorder.TryRent(out _));
        await recorder.StopAsync();
    }

    [Fact]
    public async Task ALongStandstillIsFilledWithoutABacklog()
    {
        var ffmpeg = FfmpegLocator.Find()!;
        Assert.NotNull(ffmpeg);
        var folder = Directory.CreateTempSubdirectory("Fluxelier-standstill-").FullName;
        try
        {
            var encoder = new RecordingEncoder("mpeg4", "MPEG-4", "+faststart");
            var recorder = new ProgramRecorder(ffmpeg, encoder, Path.Combine(folder, "still.mp4"), 720, 30);
            Assert.True(recorder.IsDue(Stopwatch.GetTimestamp()));
            Assert.True(recorder.TryRent(out var pixels));
            Array.Clear(pixels);
            var started = Stopwatch.GetTimestamp();
            recorder.Submit(pixels, started);
            await Task.Delay(3500);
            // The repeats keep up by themselves. Nothing waits for the next image or for the end.
            Assert.InRange(recorder.Duration.TotalSeconds, 2.2, 3.8);
            await recorder.StopAsync();
            Assert.Null(recorder.Error);
            Assert.Equal((0, TimeSpan.Zero), (recorder.MissedFrames, recorder.SkippedTime));
            Assert.InRange(recorder.Duration.TotalSeconds, 3.3, Stopwatch.GetElapsedTime(started).TotalSeconds + .1);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void RecordingNamesNeverReplaceAnExistingFile()
    {
        var folder = Directory.CreateTempSubdirectory("Fluxelier-names-").FullName;
        try
        {
            var time = new DateTime(2026, 12, 25, 23, 31, 5, DateTimeKind.Local);
            var first = RecordingFiles.Next(folder, time, ".mp4");
            Assert.Equal("Fluxelier 2026-12-25 23-31-05.mp4", Path.GetFileName(first));
            File.WriteAllText(first, "");
            Assert.Equal("Fluxelier 2026-12-25 23-31-05 (2).mp4", Path.GetFileName(RecordingFiles.Next(folder, time, ".mp4")));
            Assert.Equal("Fluxelier 2026-12-25 23-31-05.png", Path.GetFileName(RecordingFiles.Next(folder, time, ".png")));
        }
        finally { Directory.Delete(folder, true); }
    }
}
