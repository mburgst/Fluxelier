using VideoMixer.Core;
using Xunit;

namespace VideoMixer.Tests;

public sealed class ClipPlaybackTests
{
    [Theory]
    [InlineData("12.5",12.5)] [InlineData("12,5",12.5)] [InlineData("01:02.125",62.125)]
    [InlineData("01:02:03.456",3723.456)] [InlineData("168:00:00",604800)]
    public void TimeInputAcceptsSecondsAndTimecodes(string input,double expected)
    { Assert.True(ClipTime.TryParse(input,out var actual)); Assert.Equal(expected,actual,6); Assert.True(ClipTime.TryParse(ClipTime.Format(actual),out var roundtrip)); Assert.Equal(actual,roundtrip,6); }

    [Theory]
    [InlineData("")] [InlineData("NaN")] [InlineData("-1")] [InlineData("1:60")]
    [InlineData("0.1:00")] [InlineData("169:00:00")] [InlineData("1:2:3:4")]
    public void InvalidTimeInputIsRejected(string input) => Assert.False(ClipTime.TryParse(input,out _));

    [Fact]
    public void SharedVideoPlacementsKeepIndependentRangesThroughCopyMoveAndUndo()
    {
        var engine = new MixerEngine(); engine.SeedDemo(); var layer = engine.Project.Layers[1];
        var first = new ClipDefinition { Name = "First",Kind = SourceKind.Video,Source = "sample.mp4" };
        engine.SetClip(layer.Id,0,first); engine.SetClip(layer.Id,1,MixerEngine.CopyClip(first));
        var second = layer.Clips[1]!; Assert.Equal(first.ResourceId,second.ResourceId);
        engine.Execute(new(ControlAction.LaunchClip,layer.Id)); engine.Execute(new(ControlAction.PauseLayer,layer.Id));
        var revision = layer.PlaybackRevision; engine.ClearHistory();
        Assert.True(engine.SetClipPlayback(layer.Id,first.Id,new(10,20,ClipPlayMode.OnceHold)));
        Assert.Equal(new(),second.Playback); Assert.Same(first,layer.ActiveClip); Assert.Equal(revision,layer.PlaybackRevision); Assert.True(layer.Paused);
        var copy = MixerEngine.CopyClip(first); Assert.Equal(first.Playback,copy.Playback);
        engine.Execute(new(ControlAction.MasterOpacity),.3); engine.Undo(); Assert.Equal(new(),first.Playback); Assert.Equal(.3,engine.Project.MasterOpacity);
        engine.Redo(); Assert.Equal(new(10,20,ClipPlayMode.OnceHold),first.Playback);
        engine.MoveClips(layer.Id,[first.Id],layer.Id,3); Assert.Same(first,layer.ActiveClip); Assert.Equal(revision,layer.PlaybackRevision);
        engine.Execute(new(ControlAction.StopLayer,layer.Id)); engine.Undo(); engine.Undo();
        Assert.Null(layer.ActiveClip); Assert.Equal(new(),first.Playback); Assert.Equal(new(10,20,ClipPlayMode.OnceHold),copy.Playback);
    }

    [Fact]
    public void InvalidAndNoOpEditsDoNotRecordHistory()
    {
        var engine = new MixerEngine(); engine.SeedDemo(); var layer = engine.Project.Layers[0];
        Assert.False(engine.SetClipPlayback(layer.Id,layer.Clips[0]!.Id,new(1,2)));
        var clip = new ClipDefinition { Kind = SourceKind.Video,Source = "test.mp4" }; engine.SetClip(layer.Id,0,clip); engine.ClearHistory();
        var changes = 0; engine.Changed += _ => changes++;
        foreach (var bad in new[] { new ClipPlayback(-1,2),new(1,1),new(2,1),new(double.NaN),new(0,double.PositiveInfinity),new(0,null,(ClipPlayMode)77),
                     new(Speed: 0), new(Speed: 5), new(Speed: double.NaN), new(LoopBeats: 4), new(0, 3, LoopBeats: .5),
                     new(0, 3, ClipPlayMode.OnceHold, LoopBeats: 4), new(0, 3, LoopFadeSeconds: .5, LoopBeats: 4) })
            Assert.False(engine.SetClipPlayback(layer.Id,clip.Id,bad));
        Assert.True(engine.SetClipPlayback(layer.Id,clip.Id,new())); Assert.Equal(0,engine.UndoCount); Assert.Equal(0,changes);
    }

    [Theory]
    [InlineData(4, 1.5)]
    [InlineData(8, .75)]
    public void BeatLengthFitsTheRangeAndSchemaTwentyMigratesToManualOneX(double beats, double rate)
    {
        var engine = new MixerEngine();
        var layer = engine.Project.Layers[0];
        var settings = new ClipPlayback(1, 4, Speed: .5, LoopBeats: beats);
        var clip = new ClipDefinition { Kind = SourceKind.Video, Source = "clip.mp4", Playback = settings };
        engine.SetClip(layer.Id, 0, clip);
        Assert.True(settings.IsValid);
        Assert.Equal(rate, settings.SpeedAtTempo(120));
        Assert.Equal(rate / 2, settings.SpeedAtTempo(60));
        Assert.Equal(settings with { Mode = ClipPlayMode.OnceHold, LoopBeats = null }, PlaylistSettings.PlaybackFor(SetMode.Presentation, clip));

        var snapshot = ProjectStorage.CreateSnapshot(engine.Project);
        Assert.Equal(settings, snapshot.Layers[0].Clips[0]!.Playback);
        snapshot.Version = 20;
        ProjectStorage.Validate(snapshot, engine.Limits);
        Assert.Equal(MixerProject.CurrentVersion, snapshot.Version);
        Assert.Equal(new ClipPlayback(1, 4), snapshot.Layers[0].Clips[0]!.Playback);
    }

    [Theory]
    [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)] [InlineData(5)] [InlineData(6)] [InlineData(7)]
    public void LegacySessionsUseFullSourceLoop(int version)
    {
        var engine = new MixerEngine(); engine.SeedDemo();
        var project = ProjectStorage.CreateSnapshot(engine.Project); project.Version = version;
        ProjectStorage.Validate(project,engine.Limits);
        Assert.Equal(MixerProject.CurrentVersion,project.Version); Assert.All(project.Layers.SelectMany(l => l.Clips).OfType<ClipDefinition>(),c => Assert.Equal(new(),c.Playback));
    }

    [Fact]
    public void SchemaEightRoundtripAndValidationKeepRangeWithThePlacement()
    {
        var engine = new MixerEngine(); engine.SeedDemo(); var layer = engine.Project.Layers[1];
        var clip = new ClipDefinition { Kind = SourceKind.Video,Source = "clip.mp4",Playback = new(72.125,98.75,ClipPlayMode.OnceClear) };
        engine.SetClip(layer.Id,0,clip);
        var restored = ProjectStorage.CreateSnapshot(engine.Project); ProjectStorage.Validate(restored,engine.Limits);
        Assert.Equal(clip.Playback,restored.Layers[1].Clips[0]!.Playback);
        Assert.Equal(clip.ResourceId,restored.Layers[1].Clips[0]!.ResourceId);
        restored.Layers[1].Clips[0]!.Playback = new(3,2);
        Assert.Throws<InvalidDataException>(() => ProjectStorage.Validate(restored,engine.Limits));
    }

    [Fact]
    public void NaturalEndRejectsStaleCompletionsKeepsQueuedStartsAndDoesNotAddHistory()
    {
        var engine = new MixerEngine(); engine.SeedDemo(); var layer = engine.Project.Layers[1];
        var clip = new ClipDefinition { Kind = SourceKind.Video,Source = "clip.mp4",Playback = new(0,.2,ClipPlayMode.OnceClear) };
        engine.SetClip(layer.Id,0,clip); engine.SetClip(layer.Id,1,MixerEngine.CopyClip(clip));
        engine.Execute(new(ControlAction.LaunchClip,layer.Id)); var old = layer.PlaybackRevision;
        engine.Execute(new(ControlAction.LaunchClip,layer.Id));
        Assert.False(engine.CompleteClipPlayback(layer.Id,clip.Id,old));
        engine.SetLaunchQuantization(LaunchQuantization.Bar); engine.Execute(new(ControlAction.LaunchClip,layer.Id,1));
        var history = engine.UndoCount;
        Assert.True(engine.CompleteClipPlayback(layer.Id,clip.Id,layer.PlaybackRevision));
        Assert.Null(layer.ActiveClip); Assert.Single(engine.QueuedLaunches); Assert.Equal(history,engine.UndoCount);
    }
}
