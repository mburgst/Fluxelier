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
