using System.Diagnostics;
using Fluxelier.Core;
using Fluxelier.Media;
using Xunit;

namespace Fluxelier.Tests;

public sealed class FeedScreenTests
{
    private static MixerEngine Presentation(out LayerState feed)
    {
        var engine = new MixerEngine();
        feed = engine.Project.Layers[0];
        Assert.True(engine.SetProjectMode(SetMode.Presentation));
        return engine;
    }

    [Theory]
    [InlineData(FeedScreen.Portrait)]
    [InlineData(FeedScreen.PortraitTurnedRight)]
    [InlineData(FeedScreen.PortraitTurnedLeft)]
    public void UprightScreenHasAnUprightCanvasUnlessOutputMappingDecides(FeedScreen screen)
    {
        var engine = Presentation(out var feed);
        Assert.Equal((1920, 1080), engine.Project.FramingCanvas(feed));
        Assert.True(engine.SetPlaylistDefaults(feed.Id, new(Screen: screen)));
        Assert.True(engine.Project.IsPortrait(feed));
        Assert.Equal((1080, 1920), engine.Project.FramingCanvas(feed));
        Assert.False(engine.Project.IsPortrait(engine.Project.Layers[1]));

        var outputs = engine.Project.Outputs;
        Assert.True(engine.ApplyOutputs(engine.Project, outputs, outputs with { Enabled = true, CanvasWidth = 3840, CanvasHeight = 1080 }));
        Assert.False(engine.Project.IsPortrait(feed));
        Assert.Equal((3840, 1080), engine.Project.FramingCanvas(feed));
        Assert.True(engine.Undo());
        Assert.True(engine.Undo());
        Assert.Equal(FeedScreen.Landscape, feed.Playlist.Screen);
    }

    [Fact]
    public void EveryUprightCanvasIsAValidOutputConfiguration()
    {
        Assert.Null(OutputConfiguration.ForScreen(FeedScreen.Landscape));
        foreach (var screen in Enum.GetValues<FeedScreen>().Where(screen => screen != FeedScreen.Landscape))
        {
            var canvas = OutputConfiguration.ForScreen(screen)!;
            Assert.True(OutputConfiguration.IsValid(canvas));
            Assert.Same(canvas, OutputConfiguration.ForScreen(screen));
            var profile = Assert.Single(canvas.Profiles);
            // Windows shows a turned screen as landscape.
            Assert.Equal(screen == FeedScreen.Portrait, profile.Height > profile.Width);
            Assert.Equal(screen != FeedScreen.Portrait, profile.Slices[0].QuarterTurns % 2 == 1);
        }
    }

    [Fact]
    public void ScreenIsSavedOnlyWhenItIsNotLandscapeAndOlderSetsHaveNone()
    {
        var engine = Presentation(out var feed);
        string Saved() => System.Text.Encoding.UTF8.GetString(ProjectStorage.Serialize(engine.Project));
        Assert.DoesNotContain("\"Screen\"", Saved(), StringComparison.OrdinalIgnoreCase);
        engine.SetPlaylistDefaults(feed.Id, new(Screen: FeedScreen.PortraitTurnedLeft));
        Assert.Contains("\"PortraitTurnedLeft\"", Saved());
        var copy = ProjectStorage.Deserialize(ProjectStorage.Serialize(engine.Project));
        ProjectStorage.Validate(copy, new());
        Assert.Equal(FeedScreen.PortraitTurnedLeft, copy.Layers[0].Playlist.Screen);
        copy.Version = 45;
        ProjectStorage.Validate(copy, new());
        Assert.Equal(FeedScreen.Landscape, copy.Layers[0].Playlist.Screen);
        copy.Layers[0].Playlist = new(Screen: (FeedScreen)9);
        Assert.Throws<InvalidDataException>(() => ProjectStorage.Validate(copy, new()));
    }

    [Fact]
    public void PreparedSlideOfTheOtherFormatIsNotUsed()
    {
        var engine = Presentation(out var feed);
        engine.SetClip(feed.Id, 0, new() { Name = "Menu", Kind = SourceKind.Image, Source = "menu.png" });
        var target = new PreparedClipTarget(engine.Project, feed, feed.Clips[0]!);
        Assert.True(target.IsCurrent(engine.Project));
        engine.SetPlaylistDefaults(feed.Id, new(Screen: FeedScreen.Portrait));
        Assert.False(target.IsCurrent(engine.Project));
        Assert.True(new PreparedClipTarget(engine.Project, feed, feed.Clips[0]!).IsCurrent(engine.Project));
    }

    [Fact]
    public async Task DecodersFollowTheScreenOfTheirFeed()
    {
        var picture = Path.Combine(Path.GetTempPath(), "Fluxelier-upright-" + Guid.NewGuid() + ".png");
        try
        {
            await ExternalProcess.RunAsync(FfmpegLocator.Find()!, ["-loglevel", "error", "-f", "lavfi", "-i", "color=red:s=90x160", "-frames:v", "1", picture],
                null, TimeSpan.FromSeconds(20));
            var engine = Presentation(out var feed);
            var other = engine.Project.Layers[1];
            foreach (var layer in new[] { feed, other })
            {
                engine.SetClip(layer.Id, 0, new() { Name = "Menu", Kind = SourceKind.Image, Source = picture });
                engine.SetPlaylistDefaults(layer.Id, new(StillSeconds: 600));
                Assert.True(engine.StartPlaylist(layer.Id));
            }
            await using var pool = new MediaPool();
            async Task Shows(LayerState layer, int width, int height)
            {
                bool Ready() => pool.FrameFor(layer.Id) is { Version: > 0 } frame && (frame.Width, frame.Height) == (width, height);
                for (var clock = Stopwatch.StartNew(); clock.Elapsed.TotalSeconds < 10 && !Ready(); await Task.Delay(10))
                {
                    pool.CompletePlayback(engine);
                    pool.Synchronize(engine.Project);
                }
                Assert.True(Ready(), $"{width} × {height}: {pool.FrameFor(layer.Id)?.Width} × {pool.FrameFor(layer.Id)?.Height} {pool.ErrorFor(layer.Id)}");
            }
            bool Covered(LayerState layer, double x, double y)
            {
                var frame = pool.FrameFor(layer.Id)!;
                lock (frame.SyncRoot) return frame.Pixels[((int)(y * frame.Height) * frame.Width + (int)(x * frame.Width)) * 4 + 3] == 255;
            }

            await Shows(feed, 640, 360);
            await Shows(other, 640, 360);
            Assert.False(Covered(feed, .05, .5));
            var untouched = pool.FrameFor(other.Id);

            engine.SetPlaylistDefaults(feed.Id, feed.Playlist with { Screen = FeedScreen.PortraitTurnedRight });
            await Shows(feed, 360, 640);
            Assert.True(Covered(feed, .05, .5) && Covered(feed, .5, .02));
            Assert.Same(untouched, pool.FrameFor(other.Id));

            var outputs = engine.Project.Outputs;
            engine.ApplyOutputs(engine.Project, outputs, outputs with { Enabled = true });
            await Shows(feed, 640, 360);
        }
        finally { File.Delete(picture); }
    }
}
