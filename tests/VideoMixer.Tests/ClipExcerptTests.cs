using VideoMixer.Core;
using Xunit;

namespace VideoMixer.Tests;

public class ClipExcerptTests
{
    private static (MixerEngine Engine,LayerState Layer,ClipDefinition Anchor) Fixture()
    {
        var engine=new MixerEngine(new(2,4,8)); var layer=engine.Project.Layers[0];
        var clip=new ClipDefinition { Name="Film",Kind=SourceKind.Video,Source=Path.GetFullPath("excerpt-fixture.mp4"),
            OriginUrl="https://example.test/video",Attribution="Fixture · MIT",Playback=new(1,3),Blend=BlendMode.Screen,PadColor=45 };
        engine.SetClip(layer.Id,0,clip); engine.SetClip(layer.Id,1,new() { Name="Neighbor",Kind=SourceKind.Generator,Source="Grid" });
        engine.AddEffect(new(EffectScope.Clip,layer.Id,clip.Id),EffectKind.Bloom);
        engine.SetChainEnabled(new(EffectScope.Clip,layer.Id,clip.Id),false);
        engine.ClearHistory(); return (engine,layer,clip);
    }
    private static ClipExcerpt[] Ranges => [new("Opening",new(0,1)),new("Break",new(5,7,ClipPlayMode.OnceHold)),new("Ending",new(10,null,ClipPlayMode.OnceClear))];

    [Fact]
    public void BatchCreatesIndependentClipsInOrderAndSharesSourceResource()
    {
        var (e,l,anchor)=Fixture(); var neighbor=l.Clips[1]; var resources=e.Project.Resources.Count;
        var draft=e.BeginClipExcerpts(l.Id,anchor.Id)!;
        // The inherited look is captured when opening the editor, independently of later live edits.
        anchor.Effects[0].Amount=.91; anchor.Blend=BlendMode.Multiply;
        var result=draft.Insert(Ranges); Assert.True(result.Success); Assert.Equal(3,result.ClipIds.Count);
        Assert.Equal(1,e.UndoCount); Assert.Same(anchor,l.Clips[0]); Assert.Same(neighbor,l.Clips[4]);
        Assert.Equal(resources,e.Project.Resources.Count); Assert.All(e.Project.Layers[1].Clips,Assert.Null);
        var copies=l.Clips.Skip(1).Take(3).Cast<ClipDefinition>().ToArray();
        Assert.Equal(Ranges.Select(r => r.Name),copies.Select(c => c.Name)); Assert.Equal(Ranges.Select(r => r.Playback),copies.Select(c => c.Playback));
        foreach(var copy in copies)
        {
            Assert.Equal(anchor.ResourceId,copy.ResourceId); Assert.Equal(anchor.Source,copy.Source);
            Assert.Equal(anchor.OriginUrl,copy.OriginUrl); Assert.Equal(anchor.Attribution,copy.Attribution);
            Assert.Equal(45,copy.PadColor); Assert.Equal(BlendMode.Screen,copy.Blend); Assert.False(copy.EffectsEnabled);
            Assert.NotEqual(anchor.Effects[0].Id,copy.Effects[0].Id); Assert.NotEqual(.91,copy.Effects[0].Amount);
        }
        Assert.Equal(3,copies.Select(c => c.Id).Distinct().Count()); Assert.Equal(3,copies.Select(c => c.Effects[0].Id).Distinct().Count());
        copies[0].Effects[0].Amount=.01; Assert.NotEqual(.01,copies[1].Effects[0].Amount);
        Assert.Equal(new ClipPlayback(1,3),anchor.Playback);
    }
    [Fact]
    public void InsertAndUndoPreservePlaybackIdentityMappingsAndUnrelatedLiveValues()
    {
        var (e,l,anchor)=Fixture(); var neighbor=l.Clips[1]!;
        e.Execute(new(ControlAction.LaunchClip,l.Id,1)); e.Execute(new(ControlAction.PauseLayer,l.Id));
        e.Bind(new("Pad",MidiMessageKind.Note,0,4,127),new(ControlAction.LaunchClip,l.Id,1));
        var revision=l.PlaybackRevision; var time=l.TimeSeconds; e.ClearHistory();
        var result=e.BeginClipExcerpts(l.Id,anchor.Id)!.Insert(Ranges); Assert.True(result.Success);
        Assert.Same(neighbor,l.ActiveClip); Assert.Equal(4,l.ActiveSlot); Assert.True(l.Paused); Assert.Equal(revision,l.PlaybackRevision); Assert.Equal(time,l.TimeSeconds);
        Assert.Equal(4,Assert.Single(e.Project.MidiBindings).Target.Slot);
        e.Execute(new(ControlAction.LayerOpacity,l.Id),.42); e.Execute(new(ControlAction.Blackout),1);
        Assert.True(e.Undo()); Assert.Same(neighbor,l.ActiveClip); Assert.Equal(1,l.ActiveSlot); Assert.True(l.Paused);
        Assert.Equal(.42,l.Opacity); Assert.True(e.Project.Blackout); Assert.Equal(1,Assert.Single(e.Project.MidiBindings).Target.Slot);
        Assert.True(e.Redo()); Assert.Equal(result.ClipIds,l.Clips.Skip(1).Take(3).Select(c => c!.Id)); Assert.Same(neighbor,l.ActiveClip);
        e.StopAll(); e.Undo(); e.Redo(); Assert.Null(l.ActiveClip);
    }
    [Fact]
    public void CapacityCountsOnlyRightwardSpaceAndFailsWithoutPartialChanges()
    {
        var (e,l,anchor)=Fixture(); e.MoveClips(l.Id,[anchor.Id],l.Id,6); e.SetClip(l.Id,7,new() { Kind=SourceKind.Generator,Source="Prism" }); e.ClearHistory();
        var draft=e.BeginClipExcerpts(l.Id,anchor.Id)!; var before=ProjectStorage.Serialize(e.Project);
        Assert.Equal(0,draft.AvailableSlots); Assert.False(draft.Insert(Ranges).Success); Assert.Equal(before,ProjectStorage.Serialize(e.Project)); Assert.Equal(0,e.UndoCount);
        e.SetClip(l.Id,7,null); Assert.Equal(1,draft.AvailableSlots);
        Assert.False(draft.Insert(Ranges).Success); Assert.True(draft.Insert([Ranges[0]]).Success);
        Assert.All(e.Project.Layers[1].Clips,Assert.Null); Assert.Equal(8,e.SlotCount);
    }
    [Fact]
    public void PreviewAndInvalidBatchNeverMutateStateOrHistory()
    {
        var (e,l,anchor)=Fixture(); var draft=e.BeginClipExcerpts(l.Id,anchor.Id)!; var before=ProjectStorage.Serialize(e.Project);
        Assert.True(draft.Insert(Ranges,preview:true).Success);
        IReadOnlyList<ClipExcerpt>[] invalid=[[],[new(" ",new())],[new("bad\nname",new())],[new(new string('a',129),new())],
            [new("invalid",new(2,1))],[Ranges[0],new("invalid",new(double.NaN))],[null!],Enumerable.Repeat(Ranges[0],65).ToArray()];
        foreach(var batch in invalid) Assert.False(draft.Insert(batch).Success);
        Assert.Equal(before,ProjectStorage.Serialize(e.Project)); Assert.Equal(0,e.UndoCount);
    }
    [Fact]
    public void SameLayerMovesFollowAnchorButCrossLayerMovesInvalidateDraft()
    {
        var (e,l,anchor)=Fixture(); var draft=e.BeginClipExcerpts(l.Id,anchor.Id)!;
        e.MoveClips(l.Id,[anchor.Id],l.Id,3); Assert.True(draft.IsCurrent);
        Assert.True(draft.Insert([Ranges[0]]).Success); Assert.Equal("Opening",l.Clips[4]!.Name);
        e.MoveClips(l.Id,[anchor.Id],e.Project.Layers[1].Id,0); e.ClearHistory();
        Assert.False(draft.IsCurrent); Assert.False(draft.Insert(Ranges).Success); Assert.Equal(0,e.UndoCount);
    }
    [Fact]
    public void StaleProjectReplacedAnchorAndRelinkedSourceCannotCommit()
    {
        foreach(var change in new Action<MixerEngine,LayerState,ClipDefinition>[] {
            (e,l,c) => e.Load(ProjectStorage.CreateSnapshot(e.Project)),
            (e,l,c) => e.SetClip(l.Id,0,c with { }),
            (e,l,c) => c.Source=Path.GetFullPath("other.mp4"),
            (e,l,c) => c.ResourceId=Guid.NewGuid(),
            (e,l,c) => e.SetClip(l.Id,0,null) })
        {
            var (e,l,anchor)=Fixture(); var draft=e.BeginClipExcerpts(l.Id,anchor.Id)!; change(e,l,anchor); e.ClearHistory();
            var before=ProjectStorage.Serialize(e.Project); Assert.False(draft.IsCurrent); Assert.Equal(0,draft.AvailableSlots);
            Assert.False(draft.Insert(Ranges).Success); Assert.Equal(before,ProjectStorage.Serialize(e.Project)); Assert.Equal(0,e.UndoCount);
        }
    }
    [Fact]
    public void OnlyTemporalSourcesAreSupportedAndChangedOriginalRangeDoesNotAlterDraft()
    {
        var (e,l,anchor)=Fixture(); Assert.Null(e.BeginClipExcerpts(l.Id,l.Clips[1]!.Id)); Assert.Null(e.BeginClipExcerpts(Guid.NewGuid(),anchor.Id));
        var draft=e.BeginClipExcerpts(l.Id,anchor.Id)!; e.SetClipPlayback(l.Id,anchor.Id,new(20,30));
        Assert.True(draft.Insert(Ranges).Success); Assert.Equal(new ClipPlayback(20,30),anchor.Playback);
        e.SetClip(l.Id,0,new() { Kind=SourceKind.Gif,Source=Path.GetFullPath("fixture.gif") }); Assert.NotNull(e.BeginClipExcerpts(l.Id,l.Clips[0]!.Id));
    }
    [Fact]
    public async Task ExcerptsRoundtripWithoutNewSchemaOrDuplicateLibrarySources()
    {
        var (e,l,anchor)=Fixture(); Assert.True(e.BeginClipExcerpts(l.Id,anchor.Id)!.Insert(Ranges).Success);
        var path=Path.Combine(Path.GetTempPath(),"Fluxelier-excerpts-"+Guid.NewGuid().ToString("N")+".json");
        try
        {
            await ProjectStorage.SaveAsync(path,e.Project); var loaded=await ProjectStorage.LoadAsync(path,e.Limits);
            Assert.Equal(MixerProject.CurrentVersion,loaded.Version); Assert.Equal(e.Project.Resources.Count,loaded.Resources.Count);
            Assert.Equal(Ranges.Select(r => r.Playback),loaded.Layers[0].Clips.Skip(1).Take(3).Select(c => c!.Playback));
            Assert.Equal(anchor.ResourceId,loaded.Layers[0].Clips[2]!.ResourceId); Assert.Equal(anchor.Source,loaded.Layers[0].Clips[2]!.Source);
        }
        finally { if(File.Exists(path)) File.Delete(path); }
    }
}
