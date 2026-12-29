using Fluxelier.Core;
using Fluxelier.Media;
using Xunit;

namespace Fluxelier.Tests;

public sealed class MediaFolderTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("fluxelier-browser-").FullName;
    public void Dispose() => Directory.Delete(_root, recursive: true);

    private void Add(params string[] files)
    {
        foreach (var file in files)
        {
            var path = Path.Combine(_root, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "x");
        }
    }

    [Fact]
    public void AFolderListsItsFoldersFirstAndOnlyFilesThatCanBecomeClips()
    {
        Add("Loop 10.mp4", "loop 2.MOV", "notes.txt", "Logo.png", "spin.gif", "wave.glsl", "Beats/kick.mp4", "Archive/old.avi");
        var page = MediaFolder.Read(_root);
        Assert.Equal(["Archive", "Beats", "Logo", "loop 2", "Loop 10", "spin", "wave"], page.Entries.Select(entry => entry.Name));
        Assert.Equal([null, null, SourceKind.Image, SourceKind.Video, SourceKind.Video, SourceKind.Gif, SourceKind.Shader], page.Entries.Select(entry => entry.Kind));
        Assert.True(page.Complete);
        Assert.Equal(Path.GetDirectoryName(_root), page.Parent);
        Assert.Equal(Path.Combine(_root, "Beats"), page.Entries[1].Path);
    }

    [Fact]
    public void ASearchFindsAllWordsInTheFoldersBelow()
    {
        Add("blue tunnel.mp4", "Set A/Tunnel red.mp4", "Set A/Deep/red tunnel 2.webm", "Set B/tunnel.txt", "Red things/cube.mp4");
        Assert.Equal(["Tunnel red", "red tunnel 2"], MediaFolder.Search(_root, "red tunnel").Entries.Select(entry => entry.Name));
        Assert.Equal(["Red things", "Tunnel red", "red tunnel 2"], MediaFolder.Search(_root, " RED ").Entries.Select(entry => entry.Name));
    }

    [Fact]
    public void AMissingFolderIsAnErrorAndACancelledOneStops()
    {
        Assert.ThrowsAny<IOException>(() => MediaFolder.Read(Path.Combine(_root, "gone")));
        Assert.ThrowsAny<IOException>(() => MediaFolder.Search(Path.Combine(_root, "gone"), "a"));
        Add("a.mp4");
        Assert.Throws<OperationCanceledException>(() => MediaFolder.Read(_root, new CancellationToken(canceled: true)));
    }

    [Theory]
    [InlineData("Loop 2", "Loop 10")]
    [InlineData("a", "b")]
    [InlineData("loop", "Loop 1")]
    [InlineData("take 007", "take 8")]
    [InlineData("2 x 9", "2 x 10")]
    public void NamesSortTheWayPeopleNumberThem(string first, string second)
    {
        Assert.True(MediaFolder.CompareNames(first, second) < 0);
        Assert.True(MediaFolder.CompareNames(second, first) > 0);
        Assert.Equal(0, MediaFolder.CompareNames(first, first));
    }

    [Fact]
    public void TheKindFollowsTheEndingOfAFile()
    {
        Assert.All(MediaImport.Extensions, ending => Assert.NotNull(MediaImport.KindOf("clip" + ending.ToUpperInvariant())));
        Assert.Null(MediaImport.KindOf("clip.txt"));
    }

    [Theory]
    [InlineData("[info]   Stream #0:0[0x1](und): Video: h264 (High) (avc1 / 0x31637661), yuv420p(tv, bt709, progressive), 1920x1080 [SAR 1:1 DAR 16:9], 4993 kb/s, 29.97 fps, 30 tbr, 15360 tbn (default)", "h264", "1920 × 1080 · 29.97 fps · H.264")]
    [InlineData("  Stream #0:0[0x1]: Video: hap (Hap1 / 0x31706148), rgb0(progressive), 3840x2160, 45950 kb/s, SAR 1:1 DAR 16:9, 60 fps, 60 tbr, 15360 tbn (default)", "hap", "3840 × 2160 · 60 fps · Hap")]
    [InlineData("  Stream #0:0: Video: png, rgba(pc, gbr/unknown/unknown), 1254x700, 25 fps, 25 tbr, 25 tbn", "png", "1254 × 700 · PNG")]
    [InlineData("  Stream #0:1(eng): Audio: aac (LC) (mp4a / 0x6134706D), 48000 Hz, stereo, fltp, 128 kb/s (default)", null, null)]
    public void TheDecoderLogDescribesAFile(string line, string? codec, string? details)
    {
        var found = ThumbnailExtractor.Describe(line);
        Assert.Equal(codec, found?.Codec);
        Assert.Equal(details, found?.Details);
    }
}
