using System.Diagnostics;
using Fluxelier.Core;
using Fluxelier.Media;
using Xunit;
using Xunit.Abstractions;

namespace Fluxelier.Tests;

public sealed class VideoDecodingTests(ITestOutputHelper log)
{
    [Theory]
    [InlineData("h264", "yuv420p", "nv12")]
    [InlineData("hevc", "yuv420p", "nv12")]
    [InlineData("hevc", "yuv420p10le", "p010le")]
    [InlineData("av1", "yuv420p10le", "p010le")]
    [InlineData("av1", "yuv420p", "nv12")]
    public void AccelerationRequiresAnActualHardwareFrame(string codec, string pixels, string surface)
    {
        var request = PlaybackDecoder.Choose(new(codec, 640, 360, 30, null, pixels, 123), true);
        Assert.Equal("Opening", request.Name);
        var process = new ProcessStartInfo();
        request.ConfigureInput(process);
        Assert.Equal(["-xerror", "-hwaccel", "d3d11va", "-hwaccel_output_format", "d3d11"], process.ArgumentList.ToArray());
        Assert.Equal($"hwdownload,format={surface},", request.TransferFilter);
        Assert.Equal("D3D11", request.Confirmed().Name);
    }

    [Theory]
    [InlineData("hap", "yuv420p", true)]
    [InlineData("mpeg4", "yuv420p", true)]
    [InlineData("h264", "yuvj420p", true)]
    [InlineData("hevc", "yuva420p", true)]
    [InlineData("hevc", "yuv422p10le", true)]
    [InlineData("av1", "yuv444p", true)]
    [InlineData("av1", null, true)]
    [InlineData("h264", "yuv420p", false)]
    public void KeepSoftwareForOtherInputs(string codec, string? pixels, bool windows)
    {
        var path = PlaybackDecoder.Choose(new(codec, 640, 360, 30, 2, pixels, 123), windows);
        Assert.Equal("CPU", path.Name);
        Assert.NotNull(path.Note);
        var process = new ProcessStartInfo();
        path.ConfigureInput(process);
        Assert.Empty(process.ArgumentList);
        Assert.Empty(path.TransferFilter);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AFailedAttemptCannotSelectHardwareAgain(bool timeout)
    {
        var path = PlaybackDecoder.Fallback(timeout);
        Assert.Equal("CPU fallback", path.Name);
        Assert.Null(path.TransferFormat);
        Assert.Empty(path.TransferFilter);
        Assert.Equal(timeout, path.Note!.Contains("too long", StringComparison.Ordinal));
    }

    [Fact]
    public void PreferenceBelongsOnlyToThisComputerAndDefaultsOff()
    {
        var folder = Directory.CreateTempSubdirectory("fluxelier-preference-");
        try
        {
            var path = Path.Combine(folder.FullName, "settings.json");
            var user = UserSettings.Load(path);
            Assert.False(user.PreferHardwareDecoding);
            user.PreferHardwareDecoding = true;
            Assert.True(user.Save());
            Assert.True(UserSettings.Load(path).PreferHardwareDecoding);
            Assert.False(UserSettings.Load(null).PreferHardwareDecoding);
            Assert.False(new DecodeSettings(320, 180).PreferHardwareDecoding);
        }
        finally { folder.Delete(true); }
    }

    [Theory]
    [InlineData("libopenh264", "h264")]
    [InlineData("libaom-av1", "av1")]
    [InlineData("mpeg4", "mpeg4")]
    public async Task PlaybackShowsActualPathAndKeepsThePlayingFrameOnPreferenceChange(string encoder, string codec)
    {
        var directory = Directory.CreateTempSubdirectory("fluxelier-decode-");
        try
        {
            await using var pool = new MediaPool { PreferHardwareDecoding = true };
            Assert.NotNull(pool.FfmpegPath);
            var file = Path.Combine(directory.FullName, "sample.mp4");
            await ExternalProcess.RunAsync(pool.FfmpegPath, ["-hide_banner", "-loglevel", "error", "-nostdin",
                "-f", "lavfi", "-i", "color=c=red:s=320x180:r=30:duration=0.4", "-pix_fmt", "yuv420p",
                "-threads", "2", "-c:v", encoder, file], null, TimeSpan.FromSeconds(30));
            var engine = new MixerEngine();
            var layer = engine.Project.Layers[0];
            engine.SetClip(layer.Id, 0, MediaImport.FromFile(file));
            engine.Execute(new(ControlAction.LaunchClip, layer.Id));
            pool.Synchronize(engine.Project);
            var frame = pool.FrameFor(layer.Id)!;
            var timer = Stopwatch.StartNew();
            while (frame.Version < 15 && pool.ErrorFor(layer.Id) is null && timer.Elapsed < TimeSpan.FromSeconds(25))
                await Task.Delay(20);

            var diagnostic = Assert.Single(pool.Diagnostics());
            log.WriteLine($"{codec} · {diagnostic.Decoder} · {diagnostic.DecodeNote}");
            Assert.Null(diagnostic.Error);
            Assert.True(frame.Version >= 15, "Expected playback across the twelve-frame file boundary.");
            if (!OperatingSystem.IsWindows() || codec == "mpeg4") Assert.Equal("CPU", diagnostic.Decoder);
            else Assert.Contains(diagnostic.Decoder, new[] { "D3D11", "CPU fallback" });
            lock (frame.SyncRoot)
            {
                Assert.True(frame.Pixels[0] > 200 && frame.Pixels[1] < 40 && frame.Pixels[2] < 40);
                Assert.Equal(255, frame.Pixels[3]);
            }
            pool.PreferHardwareDecoding = false;
            pool.Synchronize(engine.Project);
            Assert.Same(frame, pool.FrameFor(layer.Id));
            Assert.Equal(diagnostic.Decoder, Assert.Single(pool.Diagnostics()).Decoder);
            engine.Execute(new(ControlAction.LaunchClip, layer.Id));
            pool.Synchronize(engine.Project);
            Assert.NotSame(frame, pool.FrameFor(layer.Id));
            Assert.Equal("CPU", Assert.Single(pool.Diagnostics()).Decoder);
            engine.StopAll();
            pool.Synchronize(engine.Project);
            Assert.Empty(pool.Diagnostics());
        }
        finally { directory.Delete(true); }
    }
}
