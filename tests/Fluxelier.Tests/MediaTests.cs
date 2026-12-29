using System.Diagnostics;
using System.Runtime.Intrinsics.X86;
using Fluxelier.Core;
using Fluxelier.Media;
using Xunit;

namespace Fluxelier.Tests;

public class MediaTests
{
    [Theory]
    [InlineData(".png", SourceKind.Image)]
    [InlineData(".gif", SourceKind.Gif)]
    [InlineData(".apng", SourceKind.Gif)]
    public async Task ImageAndGifYieldFrames(string extension, SourceKind kind)
    {
        var ffmpeg = FfmpegLocator.Find();
        Assert.NotNull(ffmpeg);
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + extension);
        try
        {
            var start = new ProcessStartInfo(ffmpeg) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
            foreach (var arg in new[] { "-hide_banner", "-loglevel", "error", "-f", "lavfi", "-i", "testsrc=size=80x80:rate=10", "-t", "0.5" }) start.ArgumentList.Add(arg);
            if (kind == SourceKind.Image) { start.ArgumentList.Add("-frames:v"); start.ArgumentList.Add("1"); }
            start.ArgumentList.Add("-y"); start.ArgumentList.Add(path);
            using var process = Process.Start(start)!;
            var errors = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            Assert.True(process.ExitCode == 0, await errors);
            var imported = MediaImport.FromFile(path);
            Assert.Equal(kind, imported.Kind);
            using var source = new FfmpegFrameSource(imported, ffmpeg);
            var watch = Stopwatch.StartNew();
            while (source.Frame.Version < 1 && source.Error is null && watch.Elapsed < TimeSpan.FromSeconds(10)) await Task.Delay(50);
            Assert.Null(source.Error);
            Assert.True(source.Frame.Version > 0);
            var poster = await ThumbnailExtractor.ExtractAsync(MediaImport.FromFile(path), ffmpeg);
            const int width = ThumbnailExtractor.Width, height = ThumbnailExtractor.Height;
            Assert.Equal((width, height, width * height * 4), (poster.Width, poster.Height, poster.Rgba.Length));
            Assert.Equal(0, poster.Rgba[3]); Assert.Equal(255,poster.Rgba[(height / 2 * width + width / 2) * 4 + 3]);
            lock (source.Frame.SyncRoot)
            {
                Assert.Equal(0, source.Frame.Pixels[3]); // Square fixture: side padding remains transparent.
                Assert.Equal(255, source.Frame.Pixels[(180*640+320)*4+3]);
            }
            using (var native = new FfmpegFrameSource(MediaImport.FromFile(path), ffmpeg, new DecodeSettings(640, 360) { NativeSize = true }, paused: true))
            {
                watch.Restart();
                while (native.Frame.Version == 0 && native.Error is null && watch.Elapsed < TimeSpan.FromSeconds(10)) await Task.Delay(25);
                Assert.Null(native.Error);
                Assert.True(native.Frame.Version > 0);
                Assert.Equal((80, 80), (native.Frame.Width, native.Frame.Height));
                Assert.Equal(255, native.Frame.Pixels[3]);
                native.Dispose(); await native.Completion.WaitAsync(TimeSpan.FromSeconds(5));
            }
            if (kind == SourceKind.Image)
            {
                var engine = new MixerEngine(); var layer = engine.Project.Layers[0];
                engine.SetClip(layer.Id, 0, MediaImport.FromFile(path));
                engine.Execute(new(ControlAction.LaunchClip, layer.Id));
                using var pool = new MediaPool(); pool.Synchronize(engine.Project);
                var original = pool.FrameFor(layer.Id);
                engine.Execute(new(ControlAction.LayerOpacity, layer.Id), .4); pool.Synchronize(engine.Project);
                Assert.Same(original, pool.FrameFor(layer.Id));
                var movingId = layer.ActiveClip!.Id;
                engine.MoveClips(layer.Id, [movingId], layer.Id, 4); pool.Synchronize(engine.Project);
                Assert.Same(original, pool.FrameFor(layer.Id)); Assert.Equal(4, layer.ActiveSlot);
                engine.Undo(); pool.Synchronize(engine.Project);
                Assert.Same(original, pool.FrameFor(layer.Id)); Assert.Equal(0,layer.ActiveSlot);
                engine.Redo(); pool.Synchronize(engine.Project);
                Assert.Same(original, pool.FrameFor(layer.Id)); Assert.Equal(4,layer.ActiveSlot);
                engine.MoveClips(layer.Id, [movingId], layer.Id, 0); pool.Synchronize(engine.Project);
                Assert.Same(original, pool.FrameFor(layer.Id));
                engine.Execute(new(ControlAction.LaunchClip, layer.Id)); pool.Synchronize(engine.Project);
                Assert.NotSame(original, pool.FrameFor(layer.Id));
                engine.Execute(new(ControlAction.PauseLayer, layer.Id));
                foreach (var resolution in new[] { MediaResolution.HD720, MediaResolution.FullHD1080 })
                {
                    engine.SetResolution(resolution); pool.Synchronize(engine.Project);
                    var frame = pool.FrameFor(layer.Id)!;
                    watch.Restart();
                    while (frame.Version < 1 && pool.ErrorFor(layer.Id) is null && watch.Elapsed < TimeSpan.FromSeconds(10)) await Task.Delay(30);
                    Assert.Null(pool.ErrorFor(layer.Id)); Assert.True(frame.Version > 0);
                    Assert.True(layer.Paused);
                    Assert.Equal(DecodeSettings.For(resolution).Width, frame.Width);
                    Assert.Equal(DecodeSettings.For(resolution).Height, frame.Height);
                    Assert.Equal(frame.Width*frame.Height*4, frame.Pixels.Length);
                }
                engine.StopAll(); pool.Synchronize(engine.Project);
                Assert.Null(pool.FrameFor(layer.Id));
            }
            source.Dispose(); await source.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Fact]
    public async Task OriginalSizeUsesDisplayOrientationOfCameraPhotos()
    {
        var ffmpeg = FfmpegLocator.Find();
        Assert.NotNull(ffmpeg);
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".jpg");
        try
        {
            await ExternalProcess.RunAsync(ffmpeg, ["-loglevel", "error", "-f", "lavfi", "-i", "testsrc=size=90x40", "-frames:v", "1", path],
                null, TimeSpan.FromSeconds(10));
            var jpeg = await File.ReadAllBytesAsync(path);
            // JPEG APP1 with a little-endian EXIF orientation of 6 (rotate 90 degrees).
            var exif = Convert.FromHexString("FFE1002245786966000049492A0008000000010012010300010000000600000000000000");
            await File.WriteAllBytesAsync(path, [.. jpeg[..2], .. exif, .. jpeg[2..]]);
            using var source = new FfmpegFrameSource(MediaImport.FromFile(path), ffmpeg, new DecodeSettings(640, 360) { NativeSize = true });
            await source.Completion.WaitAsync(TimeSpan.FromSeconds(15));
            Assert.Null(source.Error);
            Assert.True(source.Frame.Version > 0);
            Assert.Equal((40, 90), (source.Frame.Width, source.Frame.Height));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task MissingMediaProducesActionableErrorAndExits()
    {
        using var source = new FfmpegFrameSource(new() { Kind = SourceKind.Video, Source = "Z:/definitely-missing-video.mp4" }, "unused");
        await source.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Contains("missing", source.Error!, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, source.Frame.Version);
    }

    [Fact]
    public void NativeStillPublishesDecodedPixelsAndDimensionsTogether()
    {
        var frame = new VideoFrame(1, 1);
        var placeholder = frame.Pixels;
        var pixels = new byte[128 * 320 * 4];
        Assert.Same(placeholder, frame.Publish(pixels, 128, 320));
        Assert.Equal(4, placeholder.Length);
        Assert.Same(pixels, frame.Pixels);
        Assert.Equal((128, 320), (frame.Width, frame.Height));
        Assert.Equal(1, frame.Version);
    }

    [Fact]
    public void FramePublicationReusesBuffers()
    {
        var frame = new VideoFrame(2, 2); var original = frame.Pixels;
        var next = new byte[16]; next[0] = 127;
        Assert.Same(original, frame.Publish(next));
        Assert.Same(next, frame.Pixels); Assert.Equal(1, frame.Version);
    }

    [Fact]
    public void FileFramePackingPreservesVersionsAlphaAndReusesBoundedBuffers()
    {
        var frame = new VideoFrame(12, 1); // Covers both vector widths, including the final four-pixel group.
        byte[] Rgba(byte bias) => Enumerable.Range(0, 48).Select(i => i % 4 == 3 ? (byte)255 : (byte)(i + bias)).ToArray();
        void CheckPixels(byte[] rgba, byte[] rgb) => Assert.Equal(rgba.Where((_, i) => i % 4 != 3), rgb);
        var first = Rgba(1);
        var initial = frame.Pixels;
        Assert.Same(initial, frame.PublishFileFrame(first));
        var firstPublication = frame.FilePublicationTimestamp(frame.Version);
        Assert.True(firstPublication > 0);
        byte[] firstPacked;
        lock (frame.SyncRoot)
        {
            if (!Ssse3.IsSupported)
            {
                Assert.False(frame.TryGetOpaqueRgb24(out _));
                return;
            }
            Assert.True(frame.TryGetOpaqueRgb24(out firstPacked));
            CheckPixels(first, firstPacked);
            Assert.True(frame.TryGetOpaqueRgb24(out var repeated));
            Assert.Same(firstPacked, repeated);
        }
        var second = Rgba(8);
        Assert.Same(first, frame.PublishFileFrame(second));
        Assert.Equal(0, frame.FilePublicationTimestamp(1));
        Assert.True(frame.FilePublicationTimestamp(2) >= firstPublication);
        byte[] secondPacked;
        lock (frame.SyncRoot)
        {
            Assert.True(frame.TryGetOpaqueRgb24(out secondPacked));
            Assert.NotSame(firstPacked, secondPacked);
            CheckPixels(second, secondPacked);
        }
        var transparent = Rgba(15);
        transparent[^1] = 254;
        Assert.Same(second, frame.PublishFileFrame(transparent));
        lock (frame.SyncRoot)
        {
            Assert.False(frame.TryGetOpaqueRgb24(out _));
            Assert.Same(transparent, frame.Pixels);
        }
        var opaque = Rgba(20);
        Assert.Same(transparent, frame.PublishFileFrame(opaque));
        lock (frame.SyncRoot)
        {
            Assert.True(frame.TryGetOpaqueRgb24(out var rotated));
            Assert.Same(firstPacked, rotated);
            CheckPixels(opaque, rotated);
        }
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => frame.PublishFileFrame(Rgba(30), cancelled.Token));
        Assert.Same(opaque, frame.Pixels);
        Assert.Equal(4, frame.Version);

        for (var i = 0; i < 16; i++) frame.PublishFileFrame(Rgba(40));
        lock (frame.SyncRoot)
        {
            Assert.True(frame.TryGetOpaqueRgb24(out var afterIdle));
            Assert.NotSame(firstPacked, afterIdle);
            Assert.NotSame(secondPacked, afterIdle);
            CheckPixels(frame.Pixels, afterIdle);
        }
        frame.Publish(Rgba(50));
        Assert.Equal(0, frame.FilePublicationTimestamp(frame.Version));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RealFfmpegDecodesAndLoopsVideoAndStopsOnDispose(bool readAhead)
    {
        var ffmpeg = FfmpegLocator.Find();
        Assert.True(ffmpeg is not null, "Run scripts/Install-Ffmpeg.ps1 before the integration test.");
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".mp4");
        try
        {
            var start = new ProcessStartInfo(ffmpeg) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
            foreach (var arg in new[] { "-hide_banner", "-loglevel", "error", "-f", "lavfi", "-i", "color=c=red:s=160x90:r=30", "-t", "0.3", "-c:v", "mpeg4", "-y", path }) start.ArgumentList.Add(arg);
            using var process = Process.Start(start)!;
            var errors = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            Assert.True(process.ExitCode == 0, await errors);
            var settings = new DecodeSettings(640, 360)
            {
                ReadAheadOneFrame = readAhead,
                UseDedicatedFrameReader = readAhead && OperatingSystem.IsWindows()
            };
            using var source = new FfmpegFrameSource(MediaImport.FromFile(path), ffmpeg, settings, paused: readAhead);
            var watch = Stopwatch.StartNew();
            if (readAhead)
            {
                while (source.Frame.Version == 0 && source.Error is null && watch.Elapsed < TimeSpan.FromSeconds(10)) await Task.Delay(20);
                await Task.Delay(100);
                Assert.Null(source.Error);
                Assert.Equal(1, source.Frame.Version);
                source.SetPaused(false);
                watch.Restart();
            }
            while (source.Frame.Version < 15 && source.Error is null && watch.Elapsed < TimeSpan.FromSeconds(10)) await Task.Delay(50);
            Assert.Null(source.Error);
            Assert.True(source.Frame.Version >= 15, "Expected frames beyond the 9-frame clip's first loop.");
            var poster = await ThumbnailExtractor.ExtractAsync(MediaImport.FromFile(path), ffmpeg);
            Assert.True(poster.Rgba[0] > 200); Assert.True(poster.Rgba[1] < 30);
            lock (source.Frame.SyncRoot) { Assert.True(source.Frame.Pixels[0] > 200); Assert.True(source.Frame.Pixels[1] < 30); }
            source.SetPaused(true);
            await Task.Delay(100);
            var pausedVersion = source.Frame.Version;
            await Task.Delay(200);
            Assert.Equal(pausedVersion, source.Frame.Version);
            source.SetPaused(false);
            watch.Restart();
            while (source.Frame.Version == pausedVersion && watch.Elapsed < TimeSpan.FromSeconds(3)) await Task.Delay(20);
            Assert.True(source.Frame.Version > pausedVersion, "Resume must publish new frames.");
            source.Dispose();
            await source.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }
}
