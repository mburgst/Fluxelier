using System.Diagnostics;
using System.Text.Json;
using Fluxelier.Core;
using Fluxelier.Media;
using Xunit;

namespace Fluxelier.Tests;

public sealed class ProgramRecorderTests
{
    [Fact]
    public async Task RecordingFormatDefaultsToMp4AndSurvivesRestartOnThisComputer()
    {
        var folder = Directory.CreateTempSubdirectory("Fluxelier-recording-settings-").FullName;
        try
        {
            var path = Path.Combine(folder, "settings.json");
            await File.WriteAllTextAsync(path, """{"RecordingHeight":720,"RecordingFramesPerSecond":60}""");
            var settings = UserSettings.Load(path);
            Assert.False(settings.RecordProRes);
            Assert.False(settings.RecordProResAlpha);
            settings.RecordProRes = true;
            settings.RecordProResAlpha = true;
            Assert.True(await settings.SaveAsync());
            var loaded = UserSettings.Load(path);
            Assert.True(loaded.RecordProRes);
            Assert.True(loaded.RecordProResAlpha);
            Assert.Equal(720, loaded.RecordingHeight);
            Assert.Equal(60, loaded.RecordingFramesPerSecond);
        }
        finally { Directory.Delete(folder, true); }
    }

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

    [Theory]
    [InlineData(720, 30, 4.5, 29.4)]
    [InlineData(720, 60, 6.75, 58.8)]
    [InlineData(1080, 30, 8.1, 66.15)]
    [InlineData(1080, 60, 12.15, 132.3)]
    public void StorageEstimatesFollowTheChosenFormat(int height, int rate, double mp4, double mov)
    {
        var compact = new RecordingFormat(height, rate, false);
        var editing = compact with { ProRes = true };
        Assert.Equal(".mp4", compact.Extension);
        Assert.Equal(".mov", editing.Extension);
        Assert.Equal(mp4, compact.GigabytesPerHour, 2);
        Assert.Equal(mov, editing.GigabytesPerHour, 2);
    }

    [Fact]
    public async Task ProResRecordsOneStandard422VideoStreamAndRejectsAudio()
    {
        var ffmpeg = FfmpegLocator.Find()!;
        var format = new RecordingFormat(720, 60, true);
        var encoder = await RecordingEncoder.FindAsync(ffmpeg, format, CancellationToken.None);
        Assert.Equal("prores_ks", encoder.Name);
        var folder = Directory.CreateTempSubdirectory("Fluxelier-prores-").FullName;
        try
        {
            var path = RecordingFiles.Next(folder, DateTime.Now, format.Extension);
            Assert.Throws<ArgumentException>("sound", () => new ProgramRecorder(ffmpeg, encoder, path,
                format.Height, format.Rate, new RecordingSound()));
            Assert.False(File.Exists(path));
            var recorder = new ProgramRecorder(ffmpeg, encoder, path, format.Height, format.Rate);
            try
            {
                var start = Stopwatch.GetTimestamp();
                for (var index = 0; index < 3; index++)
                {
                    Assert.True(recorder.TryRent(out var pixels));
                    Array.Fill(pixels, (byte)(index * 100));
                    recorder.Submit(pixels, start + index * Stopwatch.Frequency / format.Rate);
                }
            }
            finally { await recorder.StopAsync(); }
            Assert.Null(recorder.Error);
            Assert.False(recorder.HasSound);
            var metadata = await ExternalProcess.RunAsync(FfmpegLocator.FindProbe()!, ["-v", "error", "-show_entries",
                "stream=codec_name,codec_tag_string,profile,pix_fmt,color_space,color_range,width,height,r_frame_rate", "-of", "json", path],
                null, TimeSpan.FromSeconds(20));
            using var json = JsonDocument.Parse(metadata);
            var stream = Assert.Single(json.RootElement.GetProperty("streams").EnumerateArray());
            Assert.Equal("prores", stream.GetProperty("codec_name").GetString());
            Assert.Equal("apcn", stream.GetProperty("codec_tag_string").GetString());
            Assert.Equal("Standard", stream.GetProperty("profile").GetString());
            Assert.Equal("yuv422p10le", stream.GetProperty("pix_fmt").GetString());
            Assert.Equal("bt709", stream.GetProperty("color_space").GetString());
            Assert.Equal("tv", stream.GetProperty("color_range").GetString());
            Assert.Equal(1280, stream.GetProperty("width").GetInt32());
            Assert.Equal(720, stream.GetProperty("height").GetInt32());
            Assert.Equal("60/1", stream.GetProperty("r_frame_rate").GetString());
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public async Task ProRes4444RetainsTheAlphaChannelAndRejectsAudio()
    {
        var ffmpeg = FfmpegLocator.Find()!;
        var format = new RecordingFormat(720, 30, true, true);
        Assert.Equal(".mov", format.Extension);
        Assert.Equal(66, format.GigabytesPerHour, 2);
        Assert.NotEqual(format, format with { Alpha = false });
        var encoder = await RecordingEncoder.FindAsync(ffmpeg, format, CancellationToken.None);
        Assert.Equal("yuva444p10le", encoder.PixelFormat);
        var folder = Directory.CreateTempSubdirectory("Fluxelier-4444-").FullName;
        try
        {
            var path = RecordingFiles.Next(folder, DateTime.Now, format.Extension);
            Assert.Throws<ArgumentException>("sound", () => new ProgramRecorder(ffmpeg, encoder, path,
                format.Height, format.Rate, new RecordingSound()));
            var recorder = new ProgramRecorder(ffmpeg, encoder, path, format.Height, format.Rate);
            try
            {
                Assert.True(recorder.TryRent(out var pixels));
                for (var index = 0; index < pixels.Length; index += 4)
                {
                    var x = index / 4 % recorder.Width;
                    (pixels[index], pixels[index + 1], pixels[index + 2]) = (0, 224, 0);
                    pixels[index + 3] = (byte)(x < 400 ? 0 : x < 800 ? 128 : 255);
                }
                recorder.Submit(pixels, Stopwatch.GetTimestamp());
            }
            finally { await recorder.StopAsync(); }
            Assert.Null(recorder.Error);
            var metadata = await ExternalProcess.RunAsync(FfmpegLocator.FindProbe()!, ["-v", "error", "-show_entries",
                "stream=codec_name,codec_tag_string,profile,pix_fmt", "-of", "json", path], null, TimeSpan.FromSeconds(20));
            using var json = JsonDocument.Parse(metadata);
            var stream = Assert.Single(json.RootElement.GetProperty("streams").EnumerateArray());
            Assert.Equal("prores", stream.GetProperty("codec_name").GetString());
            Assert.Equal("ap4h", stream.GetProperty("codec_tag_string").GetString());
            Assert.Equal("4444", stream.GetProperty("profile").GetString());
            Assert.StartsWith("yuva444p", stream.GetProperty("pix_fmt").GetString());
            var frame = Array.Empty<byte>();
            await ExternalProcess.ReadFramesAsync(ffmpeg, ["-hide_banner", "-loglevel", "error", "-i", path, "-frames:v", "1",
                "-f", "rawvideo", "-pix_fmt", "rgba", "pipe:1"], 1280 * 720 * 4, TimeSpan.FromSeconds(30),
                CancellationToken.None, pixels => frame = pixels.ToArray(), _ => { });
            Assert.InRange((int)frame[100 * 4 + 3], 0, 4);
            Assert.InRange((int)frame[600 * 4 + 3], 124, 132);
            Assert.InRange((int)frame[600 * 4 + 1], 215, 234);
            Assert.InRange((int)frame[1000 * 4 + 3], 251, 255);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public async Task RejectsAlphaForMp4BeforeProbingAnyEncoder()
    {
        var invalid = new RecordingFormat(720, 30, false, true);
        await Assert.ThrowsAsync<ArgumentException>("format", () => RecordingEncoder.FindAsync("unused", invalid, CancellationToken.None));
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
