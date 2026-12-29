using System.Buffers.Binary;
using System.Diagnostics;
using Fluxelier.Core;
using Fluxelier.Media;
using Xunit;

namespace Fluxelier.Tests;

public sealed class HapCodecTests
{
    [Fact]
    public void SnappyRepeatsPatternsAndRefusesDamagedData()
    {
        // abcabcabcabcX: three letters, a copy of nine bytes from three bytes back, one letter.
        byte[] packed = [13, 2 << 2, (byte)'a', (byte)'b', (byte)'c', (byte)(5 << 2 | 1), 3, 0 << 2, (byte)'X'];
        var target = new byte[20];
        Assert.Equal(13, SnappyBlock.Unpack(packed, target));
        Assert.Equal("abcabcabcabcX", System.Text.Encoding.ASCII.GetString(target, 0, 13));
        foreach (var damaged in new byte[][] { [], [13], [13, 2 << 2, 1], [4, 0, 1, 1, 9], [200, 0, 1], [5, 0, 1], [0x80, 0x80, 0x80, 0x80, 0x80, 1] })
            Assert.Throws<InvalidDataException>(() => SnappyBlock.Unpack(damaged, new byte[20]));

        // Whatever a damaged file holds, nothing may be written behind the picture.
        var random = new Random(41);
        for (var round = 0; round < 20_000; round++)
        {
            var noise = new byte[random.Next(1, 60)];
            random.NextBytes(noise);
            noise[0] = (byte)random.Next(1, 100);
            var memory = new byte[140];
            Array.Fill(memory, (byte)0xEE, 100, 40);
            try { SnappyBlock.Unpack(noise, memory.AsSpan(0, 100)); }
            catch (InvalidDataException) { }
            Assert.True(memory.AsSpan(100).IndexOfAnyExcept((byte)0xEE) < 0, $"Round {round} wrote too far.");
        }
    }

    [Fact]
    public void FramesInOnePieceAndInChunksUnpackToTheSameTexture()
    {
        byte[] texture = [.. Enumerable.Range(0, 16).Select(value => (byte)value)];
        byte[] Section(int type, params byte[] content) => [(byte)content.Length, 0, 0, (byte)type, .. content];
        byte[] Packed(params byte[] bytes) => [(byte)bytes.Length, (byte)(bytes.Length - 1 << 2), .. bytes];
        void Same(byte[] frame)
        {
            var target = new byte[16];
            HapCodec.Decode(frame, FrameFormat.Dxt1, target);
            Assert.Equal(texture, target);
        }
        Same(Section(0xAB, texture));
        Same(Section(0xBB, Packed(texture)));
        Same([0, 0, 0, 0xAB, 16, 0, 0, 0, .. texture]);
        var first = Packed(texture[..8]);
        Same(Section(0xCB, [.. Section(0x01, [.. Section(0x02, 0x0B, 0x0A), .. Section(0x03, (byte)first.Length, 0, 0, 0, 8, 0, 0, 0)]), .. first, .. texture[8..]]));
        // The second chunk lies before the first one.
        Same(Section(0xCB, [.. Section(0x01, [.. Section(0x02, 0x0B, 0x0A), .. Section(0x03, (byte)first.Length, 0, 0, 0, 8, 0, 0, 0), .. Section(0x04, 8, 0, 0, 0, 0, 0, 0, 0)]), .. texture[8..], .. first]));
        foreach (var damaged in new[] { Section(0xAB, texture[..8]), Section(0xAE, texture), Section(0xEB, texture), Section(0xCB, texture), [16, 0, 0, 0xAB], [1, 2] })
            Assert.Throws<InvalidDataException>(() => HapCodec.Decode(damaged, FrameFormat.Dxt1, new byte[16]));
    }

    [Fact]
    public void AStillCopyFitsATextureIntoItsCanvas()
    {
        var frame = new VideoFrame(320, 180);
        Assert.Null(frame.Freeze(160, 160));
        // One red block, 8 by 8 pixels: the canvas is wider, so both sides stay free.
        byte[] red = [0x00, 0xF8, 0x00, 0xF8, 0, 0, 0, 0];
        frame.PublishFileFrame([.. red, .. red, .. red, .. red], 8, 8, FrameFormat.Dxt1, default);
        var copy = frame.Freeze(160, 160)!;
        Assert.Equal((160, 90, FrameFormat.Rgba, (320, 180)), (copy.Width, copy.Height, copy.Format, copy.OriginalSize!.Value));
        byte[] At(int x, int y) => copy.Pixels[((y * 160 + x) * 4)..((y * 160 + x) * 4 + 4)];
        Assert.Equal([255, 0, 0, 255], At(80, 45));
        Assert.Equal([255, 0, 0, 255], At(36, 89));
        Assert.Equal([0, 0, 0, 0], At(34, 45));
        Assert.Equal([0, 0, 0, 0], At(126, 0));

        // Ordinary pixels of the same size stay as they are.
        byte[] pixels = [.. Enumerable.Range(0, 32).Select(value => (byte)value)];
        var plain = new VideoFrame(4, 2);
        plain.Publish([.. pixels]);
        Assert.Equal(pixels, plain.Freeze(640, 360)!.Pixels);
    }

    [Theory]
    [InlineData("hap", FrameFormat.Dxt1, 1, "")] [InlineData("hap_alpha", FrameFormat.Dxt5, 1, "+faststart")] [InlineData("hap_q", FrameFormat.YCoCg, 4, "")]
    public async Task ARealMovieGivesThePicturesOfTheOrdinaryDecoder(string format, FrameFormat expected, int chunks, string flags)
    {
        const int width = 64, height = 48;
        var ffmpeg = FfmpegLocator.Find()!;
        var path = Path.Combine(Path.GetTempPath(), $"fluxelier-{format}-{Guid.NewGuid():N}.mov");
        try
        {
            // The sound between the pictures makes sure that their places come from the index of the file.
            await Run(ffmpeg, "-f", "lavfi", "-i", $"testsrc2=size={width}x{height}:rate=30000/1001:duration=2", "-f", "lavfi", "-i", "sine=duration=2", "-map", "1:a", "-map", "0:v",
                "-vf", "format=rgba,colorchannelmixer=aa=0.7", "-c:v", "hap", "-format", format, "-chunks", $"{chunks}", "-c:a", "pcm_s16le", "-movflags", flags.Length > 0 ? flags : "+write_colr", "-y", path);
            var decoded = await Run(ffmpeg, "-i", path, "-map", "0:v:0", "-f", "rawvideo", "-pix_fmt", "rgba", "pipe:1");
            using (var movie = HapMovie.Open(path)!)
            {
                Assert.Equal((expected, width, height), (movie.Format, movie.Width, movie.Height));
                Assert.Equal(30000 / 1001d, movie.FrameRate, 3);
                Assert.Equal(decoded.Length / (width * height * 4), movie.Frames);
                Assert.Equal((0, 1, 30, movie.Frames), (movie.FrameAt(0), movie.FrameAt(1 / movie.FrameRate), movie.FrameAt(1), movie.FrameAt(99)));
                var (texture, picture) = (new byte[movie.TextureBytes], new byte[width * height * 4]);
                foreach (var frame in new[] { movie.Frames - 1, 0, 17, 16 })
                {
                    movie.Read(frame, texture);
                    HapCodec.ToRgba(expected, texture, width, height, picture);
                    var reference = decoded.AsSpan(frame * picture.Length, picture.Length);
                    for (var index = 0; index < picture.Length; index++) Assert.InRange(picture[index] - reference[index], -3, 3);
                }
            }

            // A file that was cut off while it was copied must neither crash nor show a wrong picture.
            var bytes = await File.ReadAllBytesAsync(path);
            foreach (var length in new[] { 0, 7, 12, bytes.Length / 2 })
            {
                await File.WriteAllBytesAsync(path, bytes[..length]);
                Assert.Null(HapMovie.Open(path));
            }
        }
        finally { TestFiles.Delete(path); }
    }

    [Theory]
    [InlineData("-c:v mpeg4")] [InlineData("-c:v hap -vf setpts='if(lt(N,5),N,N*2)/(30*TB)' -fps_mode passthrough -enc_time_base 1/600")]
    public async Task OtherMoviesGoThroughTheOrdinaryDecoder(string encoding)
    {
        var path = Path.Combine(Path.GetTempPath(), $"fluxelier-other-{Guid.NewGuid():N}.mov");
        try
        {
            await Run(FfmpegLocator.Find()!, ["-f", "lavfi", "-i", "testsrc2=size=64x48:rate=30:duration=1", .. encoding.Split(' '), "-y", path]);
            Assert.Null(HapMovie.Open(path));
            Assert.Null(HapMovie.Open(Path.ChangeExtension(path, ".mp4")));
        }
        finally { TestFiles.Delete(path); }
    }

    [Fact]
    public async Task TransformedAndOversizedHapTracksGoThroughTheOrdinaryDecoder()
    {
        var path = Path.Combine(Path.GetTempPath(), $"fluxelier-transform-{Guid.NewGuid():N}.mov");
        try
        {
            await Run(FfmpegLocator.Find()!, "-f", "lavfi", "-i", "testsrc2=size=64x48:rate=30:duration=1", "-c:v", "hap", "-movflags", "+faststart", "-y", path);
            using (var original = HapMovie.Open(path)) Assert.NotNull(original);
            var bytes = await File.ReadAllBytesAsync(path);
            // The fixture has one video track and its index precedes the picture data.
            var header = bytes.AsSpan().IndexOf("tkhd"u8);
            var format = bytes.AsSpan().IndexOf("Hap1"u8);
            Assert.True(header > 0 && format > header);
            var matrix = header + 4 + (bytes[header + 4] == 1 ? 52 : 40);
            foreach (var (x, y) in new[] { (-1, -1), (-1, 1), (1, -1) })
            {
                var transformed = bytes.ToArray();
                BinaryPrimitives.WriteInt32BigEndian(transformed.AsSpan(matrix), x << 16);
                BinaryPrimitives.WriteInt32BigEndian(transformed.AsSpan(matrix + 16), y << 16);
                await File.WriteAllBytesAsync(path, transformed);
                using var movie = HapMovie.Open(path);
                Assert.Null(movie);
            }

            // Each edge fits on its own, but the complete picture exceeds the native frame budget.
            BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(format + 28), 8192);
            BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(format + 30), 4324);
            await File.WriteAllBytesAsync(path, bytes);
            using var oversized = HapMovie.Open(path);
            Assert.Null(oversized);
        }
        finally { TestFiles.Delete(path); }
    }

    /// <summary>Thirty pictures in one second. The red of each one tells its number.</summary>
    private sealed class NumberedMovie : IDisposable
    {
        private readonly List<(int Number, FrameFormat Format, int Width)> _seen = [];
        internal string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"fluxelier-numbers-{Guid.NewGuid():N}.mov");
        internal FfmpegFrameSource Source { get; private set; } = null!;
        internal (int Number, FrameFormat Format, int Width)[] Seen { get { lock (_seen) return [.. _seen]; } }

        internal static async Task<NumberedMovie> Play(ClipPlayback playback, bool textures = true)
        {
            var movie = new NumberedMovie();
            await Run(FfmpegLocator.Find()!, "-f", "lavfi", "-i", "nullsrc=size=64x32:rate=30:duration=1,format=rgba,geq=r='N*8+4':g='255-N*8':b=0:a=255", "-c:v", "hap", "-y", movie.Path);
            var clip = MediaImport.FromFile(movie.Path) with { Playback = playback };
            movie.Source = new(clip, FfmpegLocator.Find()!, new(320, 180) { TakesTextures = textures }, true, null, false);
            void Look()
            {
                var frame = movie.Source.Frame;
                lock (frame.SyncRoot)
                {
                    var pixels = new byte[frame.Width * frame.Height * 4];
                    frame.CopyRgba(pixels);
                    lock (movie._seen) movie._seen.Add((pixels[(frame.Height / 2 * frame.Width + frame.Width / 2) * 4] / 8, frame.Format, frame.Width));
                }
            }
            // A paused clip waits with its first picture, which can be there before anyone listens.
            await movie.Until(() => movie.Source.Frame.Version > 0);
            Look();
            movie.Source.Frame.FileFramePublished += Look;
            movie.Source.SetPaused(false);
            return movie;
        }

        internal async Task Until(Func<bool> done)
        {
            for (var clock = Stopwatch.StartNew(); !done(); await Task.Delay(5))
                if (clock.Elapsed.TotalSeconds > 15) throw new TimeoutException($"{Source.Error} {string.Join(' ', Seen.Select(frame => frame.Number))}");
        }

        public void Dispose()
        {
            Source.Dispose();
            Source.Completion.Wait();
            TestFiles.Delete(Path);
        }
    }

    [Fact]
    public async Task AMoviePlaysItsOwnPicturesAndHoldsTheLastOne()
    {
        using var movie = await NumberedMovie.Play(new() { Mode = ClipPlayMode.OnceHold, Speed = 2 });
        await movie.Until(() => movie.Source.Ended);
        var numbers = movie.Seen.Select(frame => frame.Number).ToArray();
        Assert.Equal((0, 29), (numbers[0], numbers[^1]));
        // A busy machine may pass over a picture, but it never shows one twice or in the wrong order.
        Assert.True(numbers.Zip(numbers.Skip(1)).All(pair => pair.First < pair.Second) && numbers.Length > 15, string.Join(' ', numbers));
        Assert.All(movie.Seen, frame => Assert.Equal((FrameFormat.Dxt1, 64), (frame.Format, frame.Width)));
        Assert.Equal((320, 180), movie.Source.Frame.Canvas);
        Assert.True(movie.Source.GivesTextures);
        Assert.Equal(29 / 30d, movie.Source.SourceSeconds, 3);
        Assert.Equal(1, movie.Source.ReadPassTime()!.Value.Length * 2, 3);
    }

    [Theory]
    [InlineData(ClipDirection.Reverse)] [InlineData(ClipDirection.PingPong)]
    public async Task AMovieRunsBackwardsWithoutADecoder(ClipDirection direction)
    {
        using var movie = await NumberedMovie.Play(new() { InSeconds = .2, OutSeconds = .5, Direction = direction, Mode = ClipPlayMode.Loop });
        await movie.Until(() => movie.Seen.Length > 24);
        var numbers = movie.Seen.Select(frame => frame.Number).ToArray();
        Assert.Equal((direction == ClipDirection.Reverse ? 14 : 6, 6, 14), (numbers[0], numbers.Min(), numbers.Max()));
        for (var index = 1; index < numbers.Length; index++)
        {
            var step = numbers[index] - numbers[index - 1];
            if (direction == ClipDirection.Reverse) Assert.True(step < 0 || step == 8, string.Join(' ', numbers));
            else Assert.True(step != 0 && Math.Abs(step) < 5, string.Join(' ', numbers));
        }
    }

    [Fact]
    public async Task AMovieJumpsAndGivesPixelsWhenAnEffectNeedsThem()
    {
        using var movie = await NumberedMovie.Play(new() { InSeconds = .1, OutSeconds = 1, Speed = .25 });
        Assert.True(movie.Source.JumpTo(.5));
        await movie.Until(() => movie.Seen.Any(frame => frame.Number >= 15));
        Assert.Equal(15, movie.Seen.First(frame => frame.Number >= 15).Number);
        movie.Source.GivePixels();
        await movie.Until(() => movie.Seen.Any(frame => frame.Format == FrameFormat.Rgba));
        var (number, _, width) = movie.Seen.First(frame => frame.Format == FrameFormat.Rgba);
        Assert.Equal(320, width);
        Assert.InRange(number, 14, 20);
        Assert.False(movie.Source.GivesTextures);
    }

    [Fact]
    public async Task WithoutARendererForTexturesNothingChanges()
    {
        using var movie = await NumberedMovie.Play(new() { Speed = 4 }, textures: false);
        await movie.Until(() => movie.Seen.Length > 5);
        Assert.All(movie.Seen, frame => Assert.Equal((FrameFormat.Rgba, 320), (frame.Format, frame.Width)));
    }

    internal static async Task<byte[]> Run(string ffmpeg, params string[] arguments)
    {
        var start = new ProcessStartInfo(ffmpeg) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in (string[])["-hide_banner", "-loglevel", "error", "-nostdin", .. arguments]) start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        var errors = process.StandardError.ReadToEndAsync();
        using var output = new MemoryStream();
        await process.StandardOutput.BaseStream.CopyToAsync(output);
        await process.WaitForExitAsync();
        Assert.True(process.ExitCode == 0, await errors);
        return output.ToArray();
    }
}
