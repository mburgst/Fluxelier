using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Fluxelier.Core;
using Fluxelier.Desktop.Rendering;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    /// <summary>A feed for an upright screen: decoder size, preview, and the turned picture of its output window.</summary>
    private async Task VerifyUprightFeeds(Dictionary<string, object> checks, string directory)
    {
        void Check(bool passed, string label, object? detail = null)
        {
            if (!passed) throw new IOException($"Upright feed: {label} {detail}");
            checks[label] = true;
        }
        async Task Wait(Func<bool> condition, string state)
        {
            for (var clock = Stopwatch.StartNew(); clock.ElapsedMilliseconds < 20000; await Task.Delay(20)) if (condition()) return;
            throw new IOException("Upright feed timed out: " + state);
        }

        // Red | green
        // blue | white
        const string quarters = "color=red:s=270x480:r=30:d=2[a];color=lime:s=270x480:r=30:d=2[b];color=blue:s=270x480:r=30:d=2[c];" +
            "color=white:s=270x480:r=30:d=2[d];[a][b]hstack[top];[c][d]hstack[bottom];[top][bottom]vstack";
        var still = Path.Combine(directory, "upright.png");
        var video = Path.Combine(directory, "upright.mkv");
        await ExternalProcess.RunAsync(_media.FfmpegPath!, ["-loglevel", "error", "-y", "-f", "lavfi", "-i", quarters, "-frames:v", "1", still], null, TimeSpan.FromSeconds(30));
        await ExternalProcess.RunAsync(_media.FfmpegPath!, ["-loglevel", "error", "-y", "-f", "lavfi", "-i", quarters, "-c:v", "ffv1", video], null, TimeSpan.FromSeconds(30));
        static string Name(FrameProbe probe) => (probe.Red > 200, probe.Green > 200, probe.Blue > 200) switch
        {
            (true, true, true) => "white", (true, false, false) => "red", (false, true, false) => "green", (false, false, true) => "blue",
            _ => probe.Brightness < 25 ? "black" : probe.ToString()
        };
        // Reads the middle of each quarter from the top left to the bottom right.
        async Task<string> Quarters(MixerSurface surface, double width, double height)
        {
            var names = new List<string>();
            foreach (var y in new[] { .5 - height / 4, .5 + height / 4 })
                foreach (var x in new[] { .5 - width / 4, .5 + width / 4 }) names.Add(Name(await surface.ProbeAtAsync(x, y)));
            return string.Join(' ', names);
        }
        async Task Shows(MixerSurface surface, double width, double height, string expected, string label)
        {
            var found = "";
            for (var clock = Stopwatch.StartNew(); clock.ElapsedMilliseconds < 10000; await Task.Delay(50))
                if ((found = await Quarters(surface, width, height)) == expected) break;
            Check(found == expected, label, found);
        }

        var fixture = new MixerEngine();
        var feed = fixture.Project.Layers[0];
        feed.Name = "Menu board";
        fixture.SetClip(feed.Id, 0, MediaImport.FromFile(still));
        fixture.SetClip(feed.Id, 1, MediaImport.FromFile(video));
        fixture.SetProjectMode(SetMode.Presentation);
        fixture.SetPlaylistDefaults(feed.Id, new(StillSeconds: 600, TransitionStyle.Cut));
        CloseOutputs();
        _engine.Load(fixture.Project);
        feed = _engine.Find(feed.Id)!;
        Select(feed.Id, 0, false);
        _preview.PlaylistFeedId = feed.Id;
        _engine.StartPlaylist(feed.Id);
        await Wait(() => _media.FrameFor(feed.Id) is { Version: > 0, Width: 640, Height: 360 }, "the landscape picture");

        OpenPlaylists(feed.Clips[0]!.Id);
        var playlists = _playlistsWindow!;
        await Task.Delay(300);
        async Task Choose(FeedScreen screen)
        {
            playlists.GetVisualDescendants().OfType<ComboBox>().Single(box => box.Name == "FeedScreen").SelectedIndex = (int)screen;
            SmokeClick(SmokeButton(playlists, "Apply feed defaults"));
            await Wait(() => _media.FrameFor(feed.Id) is { Version: > 0, Width: 360, Height: 640 }, "the upright picture");
        }
        await Choose(FeedScreen.Portrait);
        Check(feed.Playlist.Screen == FeedScreen.Portrait && _engine.Project.FramingCanvas(feed) == (1080, 1920), "The playlist window sets an upright screen");
        ShowPlaylistOutput(feed.Id);
        await Task.Delay(300);
        var preview = _preview.Bounds.Height * 9 / 16 / _preview.Bounds.Width;
        const string seen = "red green blue white";
        await Shows(_preview, preview, 1, seen, "The preview shows the feed upright");
        Check(Name(await _preview.ProbeAtAsync(.04, .5)) == "black", "The preview leaves the sides black");
        await Shows(_outputSurface!, 1, 1, seen, "The window for an upright screen is filled");
        _engine.StartPlaylist(feed.Id, feed.Clips[1]!.Id);
        await Wait(() => feed.ActiveSlot == 1 && _media.FrameFor(feed.Id) is { Version: > 2, Width: 360, Height: 640 }, "the upright video");
        await Shows(_outputSurface!, 1, 1, seen, "A video is upright as well");
        await SmokeCapture(playlists, Path.Combine(directory, "upright-feed.png"));
        checks["Upright feed screenshot"] = "upright-feed.png";
        CloseOutputs();
        _engine.StartPlaylist(feed.Id, feed.Clips[0]!.Id);

        // The top of the picture goes to the edge of the landscape window that is on top when the screen hangs.
        foreach (var (screen, sent) in new[] { (FeedScreen.PortraitTurnedRight, "green white red blue"), (FeedScreen.PortraitTurnedLeft, "blue red white green") })
        {
            await Choose(screen);
            ShowPlaylistOutput(feed.Id);
            await Task.Delay(300);
            await Shows(_outputSurface!, 1, 1, sent, screen + " turns the output");
            await Shows(_preview, preview, 1, seen, screen + " keeps the preview upright");
            CloseOutputs();
        }

        var outputs = _engine.Project.Outputs;
        _engine.ApplyOutputs(_engine.Project, outputs, outputs with { Enabled = true });
        await Wait(() => _media.FrameFor(feed.Id) is { Version: > 0, Width: 640, Height: 360 }, "the landscape picture for output mapping");
        Check(!playlists.GetVisualDescendants().OfType<ComboBox>().Single(box => box.Name == "FeedScreen").IsEnabled, "Output mapping decides the format while it is on");
        _engine.Undo();
        await Wait(() => _media.FrameFor(feed.Id) is { Version: > 0, Width: 360, Height: 640 }, "the upright picture after Undo");
        playlists.Close();
        _engine.StopAll();
        _dirty = false;
    }
}
