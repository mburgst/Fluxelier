using VideoMixer.Core;
using Xunit;

namespace VideoMixer.Tests;

public sealed class PlaylistTests
{
    private sealed class Clock : TimeProvider
    {
        public double Seconds { get; set; }
        public override long TimestampFrequency => 1_000_000;
        public override long GetTimestamp() => (long)(Seconds * TimestampFrequency);
    }

    private static ClipDefinition Media(string name, SourceKind kind = SourceKind.Image) => new()
    {
        Kind = kind, Name = name, Source = Path.GetFullPath(name + (kind == SourceKind.Image ? ".png" : ".mp4"))
    };

    private static void Tick(MixerEngine engine, Func<PreparedClipTarget, PlaylistPreparation>? readiness = null, Guid? ended = null)
    {
        engine.AdvanceShow();
        var targets = engine.PlaylistPreparations();
        engine.AdvancePlaylists(t => targets.Contains(t) ? (readiness?.Invoke(t) ?? new(true)) : default, id => id == ended, _ => null);
    }

    [Fact]
    public void FeedsAdvanceIndependentlyAtTimeOrEndAndWrapAcrossGaps()
    {
        var clock = new Clock();
        var engine = new MixerEngine(timeProvider: clock);
        var timed = engine.Project.Layers[0];
        var byEnd = engine.Project.Layers[7];
        var poster = Media("Menu");
        var video = Media("Offer", SourceKind.Video) with { Playback = new(1, 5, LoopFadeSeconds:1) };
        var firstVideo = Media("Schedule animation", SourceKind.Video);
        var finalStill = Media("Schedule");
        engine.SetClip(timed.Id, 1, poster);
        engine.SetClip(timed.Id, 6, video);
        engine.SetClip(byEnd.Id, 0, firstVideo);
        engine.SetClip(byEnd.Id, 4, finalStill);
        engine.SetProjectMode(SetMode.Presentation);
        engine.SetPlaylistDefaults(timed.Id, new(2, PlaylistTransition.Cut));
        engine.SetPlaylistDefaults(byEnd.Id, new(5, PlaylistTransition.Cut));
        engine.SetPlaylistItem(timed.Id, video.Id, new(PlaylistAdvance.Timed, 3));
        engine.SetLaunchQuantization(LaunchQuantization.Bar);
        engine.ClearHistory();
        engine.StartPlaylist(timed.Id);
        engine.StartPlaylist(byEnd.Id);
        Tick(engine);
        Assert.Same(poster, timed.ActiveClip);
        Assert.Same(firstVideo, byEnd.ActiveClip);
        Assert.Empty(engine.QueuedLaunches);

        clock.Seconds = 2;
        Tick(engine);
        Assert.Same(video, timed.ActiveClip);
        Assert.Same(firstVideo, byEnd.ActiveClip);
        var effective = PlaylistSettings.PlaybackFor(engine.Project.Mode, video);
        Assert.Equal(new ClipPlayback(1, 5, ClipPlayMode.OnceHold), effective);
        Assert.Equal(1, video.Playback.LoopFadeSeconds);

        clock.Seconds = 3;
        Tick(engine, ended:timed.Id);
        Assert.Same(video, timed.ActiveClip); // Early EOF holds for the rest of its configured duration.
        Tick(engine, ended:byEnd.Id);
        Assert.Same(finalStill, byEnd.ActiveClip);
        clock.Seconds = 5;
        Tick(engine);
        Assert.Same(poster, timed.ActiveClip);
        Assert.Same(finalStill, byEnd.ActiveClip);
        clock.Seconds = 8;
        Tick(engine);
        Assert.Same(firstVideo, byEnd.ActiveClip);
        Assert.Equal(0, engine.UndoCount);
    }

    [Fact]
    public void WaitingHoldsLastFrameAndFailureOrStopRequiresAnExplicitStart()
    {
        var clock = new Clock();
        var engine = new MixerEngine(timeProvider: clock);
        var row = engine.Project.Layers[0];
        var first = Media("First");
        var next = Media("Next");
        engine.SetClip(row.Id, 0, first);
        engine.SetClip(row.Id, 1, next);
        engine.SetProjectMode(SetMode.Presentation);
        engine.SetPlaylistDefaults(row.Id, new(1, PlaylistTransition.Cut));
        engine.StartPlaylist(row.Id);
        Tick(engine);
        var revision = row.PlaybackRevision;

        clock.Seconds = 1;
        Tick(engine, _ => default);
        Assert.Equal(PlaylistPhase.Waiting, engine.ReadPlaylist(row.Id).Phase);
        Assert.True(row.HoldsFrame);
        Assert.Same(first, row.ActiveClip);
        clock.Seconds = 16;
        Tick(engine, _ => default);
        Assert.Equal(PlaylistPhase.Blocked, engine.ReadPlaylist(row.Id).Phase);
        Assert.Empty(engine.PlaylistPreparations());
        Tick(engine);
        Assert.Equal(revision, row.PlaybackRevision);

        engine.StartPlaylist(row.Id, next.Id);
        Tick(engine);
        Assert.False(row.HoldsFrame);
        Assert.Same(next, row.ActiveClip);
        engine.Execute(new(ControlAction.StopLayer, row.Id));
        clock.Seconds = 50;
        Tick(engine);
        Assert.Null(row.ActiveClip);
        Assert.Empty(engine.PlaylistPreparations());
    }

    [Fact]
    public void SameLayerReorderKeepsTheCurrentSlideAndPauseExcludesElapsedTime()
    {
        var clock = new Clock();
        var engine = new MixerEngine(timeProvider: clock);
        var row = engine.Project.Layers[0];
        var first = Media("First");
        var second = Media("Second");
        var third = Media("Third");
        engine.SetClip(row.Id, 0, first);
        engine.SetClip(row.Id, 2, second);
        engine.SetClip(row.Id, 4, third);
        engine.SetProjectMode(SetMode.Presentation);
        engine.SetPlaylistDefaults(row.Id, new(1, PlaylistTransition.Cut));
        engine.StartPlaylist(row.Id);
        Tick(engine);
        Assert.Same(second, Assert.Single(engine.PlaylistPreparations()).Clip);
        var revision = row.PlaybackRevision;
        Assert.True(engine.MoveClips(row.Id, [third.Id], row.Id, 1).Success);
        Assert.Equal(revision, row.PlaybackRevision);
        Assert.Same(first, row.ActiveClip);
        Assert.Same(third, Assert.Single(engine.PlaylistPreparations()).Clip);

        clock.Seconds = .5;
        engine.Execute(new(ControlAction.PauseLayer, row.Id));
        clock.Seconds = 100;
        Tick(engine);
        Assert.Equal(PlaylistPhase.Paused, engine.ReadPlaylist(row.Id).Phase);
        engine.Execute(new(ControlAction.PauseLayer, row.Id));
        clock.Seconds = 100.5;
        Tick(engine);
        Assert.Same(third, row.ActiveClip);
    }

    [Fact]
    public void ModeAndOverridesRoundTripStoppedAndOlderSetsKeepTheirVjSettings()
    {
        var engine = new MixerEngine();
        var row = engine.Project.Layers[0];
        var video = Media("Show", SourceKind.Video);
        engine.SetClip(row.Id, 0, video);
        engine.Execute(new(ControlAction.LaunchClip, row.Id));
        Assert.True(engine.SetProjectMode(SetMode.Presentation));
        Assert.Null(row.ActiveClip);
        Assert.True(engine.SetPlaylistDefaults(row.Id, new(4, PlaylistTransition.Wipe, .5)));
        var settings = new PlaylistItemSettings(PlaylistAdvance.Timed, 2, PlaylistTransition.Push, 1);
        Assert.True(engine.SetPlaylistItem(row.Id, video.Id, settings));
        engine.StartPlaylist(row.Id);
        Tick(engine);

        var copy = ProjectStorage.Deserialize(ProjectStorage.Serialize(engine.Project));
        var receiver = new MixerEngine();
        receiver.Load(copy);
        Assert.Equal(SetMode.Presentation, copy.Mode);
        Assert.Equal(row.Playlist, copy.Layers[0].Playlist);
        Assert.Equal(settings, copy.Layers[0].Clips[0]!.Slide);
        Assert.Null(copy.Layers[0].ActiveClip);
        Assert.Empty(receiver.PlaylistPreparations());

        var old = ProjectStorage.CreateSnapshot(engine.Project);
        old.Version = 18;
        receiver.Load(old);
        Assert.Equal(SetMode.Vj, old.Mode);
        Assert.Equal(PlaylistSettings.Default, old.Layers[0].Playlist);
        Assert.Null(old.Layers[0].Clips[0]!.Slide);
        Assert.Equal(video.Playback, old.Layers[0].Clips[0]!.Playback);

        engine.SetProjectMode(SetMode.Vj);
        Assert.True(engine.Undo());
        Assert.Equal(SetMode.Presentation, engine.Project.Mode);
        Assert.Null(row.ActiveClip);
        Assert.Equal(settings, video.Slide);
    }
}
