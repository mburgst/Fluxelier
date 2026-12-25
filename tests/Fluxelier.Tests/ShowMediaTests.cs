using System.Collections.Immutable;
using System.Diagnostics;
using Fluxelier.Core;
using Fluxelier.Media;
using Xunit;

namespace Fluxelier.Tests;

public sealed class ShowMediaTests
{
    private sealed class Clock : TimeProvider { public double Seconds; public override long TimestampFrequency=>1_000_000; public override long GetTimestamp()=>(long)(Seconds*TimestampFrequency); }
    private static async Task Wait(Func<bool> ready)
    { var watch=Stopwatch.StartNew(); while(!ready() && watch.Elapsed.TotalSeconds<8)await Task.Delay(10); Assert.True(ready()); }
    private sealed class Fixture(string path) : IDisposable
    {
        public string Path=>path;
        public ClipDefinition Clip(double from)=>new() { Kind=SourceKind.Video,Source=path,Playback=new(from,from+1) };
        public static async Task<Fixture> Create()
        {
            var ffmpeg=FfmpegLocator.Find(); Assert.NotNull(ffmpeg); var path=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"Fluxelier-show-"+Guid.NewGuid()+".mkv");
            var start=new ProcessStartInfo(ffmpeg) { UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true };
            foreach(var arg in new[] { "-hide_banner","-loglevel","error","-nostdin","-f","lavfi","-i","color=red:s=96x54:r=30:d=1[r];color=blue:s=96x54:r=30:d=1[b];[r][b]concat=n=2:v=1:a=0","-c:v","ffv1","-y",path })start.ArgumentList.Add(arg);
            using var p=Process.Start(start)!; var errors=p.StandardError.ReadToEndAsync(); await p.WaitForExitAsync(); Assert.True(p.ExitCode==0,await errors); return new(path);
        }
        public void Dispose()=>File.Delete(path);
    }
    private static ShowCue Cue(LayerState layer,ClipDefinition clip)=>new(Guid.NewGuid(),"Next","",[new(layer.Id,clip.Id)]);

    [Fact]
    public async Task PresentationPreparesOneFeedPerTickAndStopsDeferredSlides()
    {
        using var file = await Fixture.Create();
        var engine = new MixerEngine();
        var feeds = engine.Project.Layers.Take(3).ToArray();
        Assert.True(engine.SetProjectMode(SetMode.Presentation));
        foreach (var feed in feeds)
        {
            engine.SetClip(feed.Id, 0, file.Clip(0));
            Assert.True(engine.StartPlaylist(feed.Id));
        }
        await using var pool = new MediaPool();
        pool.Synchronize(engine.Project);
        pool.CompletePlayback(engine);
        Assert.Single(feeds, feed => pool.PreparedFrame(feed.Id) is not null);

        engine.StopAll();
        pool.Synchronize(engine.Project);
        pool.CompletePlayback(engine);
        Assert.Empty(engine.PlaylistPreparations());
        Assert.All(feeds, feed => Assert.Null(pool.PreparedFrame(feed.Id)));

        var last = feeds[^1];
        Assert.True(engine.StartPlaylist(last.Id));
        await Wait(() =>
        {
            pool.CompletePlayback(engine);
            pool.Synchronize(engine.Project);
            return pool.FrameFor(last.Id)?.Version > 0;
        });
        Assert.Equal(1, pool.ActiveDecoderCount);
        Assert.All(feeds[..^1], feed => Assert.Null(feed.ActiveClip));
    }

    [Fact] public async Task LoopCrossfadePromotesPreparedFrameRepeatsAndPreservesPlaybackIdentity()
    {
        using var file=await Fixture.Create(); var e=new MixerEngine(); var l=e.Project.Layers[0];
        var clip=file.Clip(0); clip.Playback=new(0,2,LoopFadeSeconds:.5); e.SetClip(l.Id,0,clip); e.Execute(new(ControlAction.LaunchClip,l.Id));
        await using var pool=new MediaPool(); pool.Synchronize(e.Project); var revision=l.PlaybackRevision; var saved=ProjectStorage.Serialize(e.Project); e.ClearHistory();
        bool Pump(Func<bool> condition) { pool.CompletePlayback(e); Assert.InRange(pool.ExtraDecoderCount,0,1); return condition(); }
        await Wait(()=>Pump(()=>pool.LoopFor(l.Id) is { Amount:>.2 and <.8 }));
        var head=pool.LoopFor(l.Id)!.Frame; var tail=pool.FrameFor(l.Id)!;
        Assert.NotSame(head,tail); lock(head.SyncRoot)Assert.True(head.Pixels[(head.Height/2*head.Width+head.Width/2)*4]>200);
        e.Execute(new(ControlAction.PauseLayer,l.Id)); pool.Synchronize(e.Project); pool.CompletePlayback(e); await Task.Delay(80);
        var held=pool.LoopFor(l.Id)!.Amount; var version=head.Version; await Task.Delay(100); pool.CompletePlayback(e);
        Assert.Equal(held,pool.LoopFor(l.Id)!.Amount); Assert.Equal(version,head.Version);
        e.Execute(new(ControlAction.PauseLayer,l.Id)); pool.Synchronize(e.Project);
        await Wait(()=>Pump(()=>pool.LoopCount(l.Id)>=1)); Assert.Same(head,pool.FrameFor(l.Id));
        await Wait(()=>Pump(()=>pool.LoopCount(l.Id)>=3)); Assert.Equal(revision,l.PlaybackRevision); Assert.Equal(saved,ProjectStorage.Serialize(e.Project)); Assert.Equal(0,e.UndoCount);
        e.StopAll(); pool.Synchronize(e.Project); await pool.DisposeAsync(); Assert.Equal(0,pool.RetiringCount); Assert.Equal(0,pool.ExtraDecoderCount);
    }
    [Fact] public async Task CuePreparationUsesTheSharedExtraSlotWithoutSeekingLiveLoopAndCancelResumesCrossfades()
    {
        using var file=await Fixture.Create(); var e=new MixerEngine(); var l=e.Project.Layers[0];
        var clip=file.Clip(0); clip.Playback=new(0,2,LoopFadeSeconds:.5); e.SetClip(l.Id,0,clip); e.SetClip(l.Id,1,file.Clip(1)); e.Execute(new(ControlAction.LaunchClip,l.Id));
        await using var pool=new MediaPool(); pool.Synchronize(e.Project);
        await Wait(()=> { pool.CompletePlayback(e); return pool.LoopStatus(l.Id)=="Loop head ready"; });
        var frame=pool.FrameFor(l.Id); var revision=l.PlaybackRevision; var target=new PreparedClipTarget(e.Project,l,l.Clips[1]!);
        Assert.True(pool.Prepare(e.Project,[target])); Assert.Same(frame,pool.FrameFor(l.Id)); Assert.Equal(revision,l.PlaybackRevision); Assert.Equal(1,pool.ExtraDecoderCount);
        Assert.Contains("suspended",pool.LoopStatus(l.Id)); var firstVersion=frame!.Version;
        await Task.Delay(2300); pool.CompletePlayback(e); Assert.True(frame.Version>firstVersion+20); Assert.Same(frame,pool.FrameFor(l.Id)); Assert.Equal(0,pool.LoopCount(l.Id));
        pool.ClearPrepared(); await Wait(()=> { pool.CompletePlayback(e); return pool.LoopCount(l.Id)>0; }); Assert.Equal(revision,l.PlaybackRevision);
    }
    [Fact] public async Task ActiveLoopBlendRejectsPreparationAtomicallyAndRangeUndoKeepsFrameOwner()
    {
        using var file=await Fixture.Create(); var e=new MixerEngine(); var l=e.Project.Layers[0];
        var clip=file.Clip(0); clip.Playback=new(0,1,LoopFadeSeconds:.4); e.SetClip(l.Id,0,clip); e.SetClip(l.Id,1,file.Clip(1)); e.Execute(new(ControlAction.LaunchClip,l.Id));
        await using var pool=new MediaPool(); pool.Synchronize(e.Project);
        await Wait(()=> { pool.CompletePlayback(e); return pool.LoopFor(l.Id) is not null; });
        var head=pool.LoopFor(l.Id)!.Frame; Assert.False(pool.Prepare(e.Project,[new(e.Project,l,l.Clips[1]!)])); Assert.Same(head,pool.LoopFor(l.Id)!.Frame);
        e.Execute(new(ControlAction.PauseLayer,l.Id)); pool.Synchronize(e.Project); pool.CompletePlayback(e); var frame=pool.FrameFor(l.Id); var revision=l.PlaybackRevision;
        e.SetClipPlayback(l.Id,clip.Id,new(1,2)); pool.Synchronize(e.Project); Assert.Null(pool.LoopFor(l.Id)); Assert.Equal(0,pool.ExtraDecoderCount); Assert.Same(frame,pool.FrameFor(l.Id));
        e.Undo(); pool.Synchronize(e.Project); pool.CompletePlayback(e); Assert.Same(frame,pool.FrameFor(l.Id)); Assert.True(l.Paused); Assert.Equal(revision,l.PlaybackRevision);
    }
    [Fact] public async Task EightLoopHeadsStayBoundedAndStopDrainsAllNativeWork()
    {
        using var file=await Fixture.Create(); var e=new MixerEngine();
        foreach(var layer in e.Project.Layers) { var clip=file.Clip(0); clip.Playback=new(0,1,LoopFadeSeconds:.3); e.SetClip(layer.Id,0,clip); }
        e.LaunchColumn(0); await using var pool=new MediaPool(); pool.Synchronize(e.Project);
        await Wait(()=> { pool.CompletePlayback(e); Assert.InRange(pool.ActiveDecoderCount,0,8); Assert.InRange(pool.ExtraDecoderCount,0,8); return e.Project.Layers.All(l=>pool.LoopCount(l.Id)>=2); });
        e.StopAll(); pool.Synchronize(e.Project); await pool.DisposeAsync(); Assert.Equal(0,pool.ActiveDecoderCount); Assert.Equal(0,pool.ExtraDecoderCount); Assert.Equal(0,pool.RetiringCount);
    }
    [Fact] public async Task ChangedLoopFileInvalidatesHeadAndNeverBlendsDifferentFileVersions()
    {
        using var file=await Fixture.Create(); var e=new MixerEngine(); var l=e.Project.Layers[0]; var clip=file.Clip(0); clip.Playback=new(0,2,LoopFadeSeconds:.5);
        e.SetClip(l.Id,0,clip); e.Execute(new(ControlAction.LaunchClip,l.Id)); await using var pool=new MediaPool(); pool.Synchronize(e.Project);
        await Wait(()=> { pool.CompletePlayback(e); return pool.LoopStatus(l.Id)=="Loop head ready"; });
        File.SetLastWriteTimeUtc(file.Path,File.GetLastWriteTimeUtc(file.Path).AddSeconds(2));
        await Wait(()=> { pool.CompletePlayback(e); return pool.ExtraDecoderCount==0; });
        Assert.Null(pool.LoopFor(l.Id)); Assert.Equal(0,pool.ExtraDecoderCount); Assert.Contains("source changed",pool.LoopStatus(l.Id));
    }
    [Fact] public async Task GifOverlapAndPortableSettingsRemainIndependentAndLoadStopped()
    {
        using var file=await Fixture.Create(); var dir=Path.Combine(Path.GetTempPath(),"Fluxelier-loop-package-"+Guid.NewGuid()); Directory.CreateDirectory(dir);
        try {
            var gif=Path.Combine(dir,"colors.gif"); var start=new ProcessStartInfo(FfmpegLocator.Find()!) { UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true };
            foreach(var arg in new[] { "-hide_banner","-loglevel","error","-nostdin","-i",file.Path,"-vf","fps=15","-y",gif })start.ArgumentList.Add(arg);
            using(var p=Process.Start(start)!) { var errors=p.StandardError.ReadToEndAsync(); await p.WaitForExitAsync(); Assert.True(p.ExitCode==0,await errors); }
            var e=new MixerEngine(); var l=e.Project.Layers[0]; var clip=new ClipDefinition { Kind=SourceKind.Gif,Source=gif,Playback=new(0,2,LoopFadeSeconds:.4) };
            e.SetClip(l.Id,0,clip); e.SetClip(l.Id,1,MixerEngine.CopyClip(clip)); var cue=Cue(l,clip); cue=cue with { Follow=new(CueFollowMode.Jump,2,TargetId:cue.Id) }; e.SaveCue(cue);
            e.Execute(new(ControlAction.LaunchClip,l.Id));
            await using(var pool=new MediaPool()) { pool.Synchronize(e.Project); await Wait(()=> { pool.CompletePlayback(e); return pool.LoopCount(l.Id)>=2; }); }
            var package=Path.Combine(dir,"loops.mixpack"); await SessionPackage.ExportAsync(package,e.Project,e.Limits);
            var result=await SessionPackage.ImportAsync(package,Path.Combine(dir,"cache"),e.Limits); var loaded=new MixerEngine(); loaded.Load(result.Project);
            Assert.Equal(.4,loaded.Project.Layers[0].Clips[0]!.Playback.LoopFadeSeconds); Assert.Equal(cue.Follow,loaded.Project.Show.Cues.Single().Follow);
            Assert.False(loaded.FollowActive); Assert.Null(loaded.PreparedCue); Assert.Null(loaded.Project.Layers[0].ActiveClip);
            e.SetClipPlayback(l.Id,clip.Id,new(0,1,LoopFadeSeconds:.2)); Assert.Equal(.4,l.Clips[1]!.Playback.LoopFadeSeconds);
        } finally { Directory.Delete(dir,true); }
    }
    [Fact] public async Task EightLiveLayersPrepareAndFadeTogetherWithOneExtraDecoderEach()
    {
        using var file=await Fixture.Create(); var time=new Clock(); var e=new MixerEngine(timeProvider:time);
        foreach(var layer in e.Project.Layers) { e.SetClip(layer.Id,0,file.Clip(0)); e.SetClip(layer.Id,1,file.Clip(1)); e.SetLayerTransition(layer.Id,.5); }
        e.LaunchColumn(0); await using var pool=new MediaPool(); pool.Synchronize(e.Project);
        await Wait(()=>e.Project.Layers.All(l=>pool.FrameFor(l.Id)?.Version>0));
        var cue=new ShowCue(Guid.NewGuid(),"Eight","",e.Project.Layers.Select(l=>new CueClip(l.Id,l.Clips[1]!.Id)).ToImmutableArray());
        e.SaveCue(cue); e.PrepareCue(cue.Id); var plan=e.PreparedCue!; Assert.True(pool.Prepare(e.Project,plan.Clips)); e.CueReady=pool.IsReady;
        await Wait(()=>pool.IsReady(plan)); Assert.Equal(8,pool.ActiveDecoderCount); Assert.Equal(8,pool.ExtraDecoderCount);
        var prepared=e.Project.Layers.ToDictionary(l=>l.Id,l=>pool.PreparedFrame(l.Id)); Assert.True(e.GoCue()); pool.Synchronize(e.Project); pool.CompletePlayback(e);
        Assert.Equal(8,pool.ActiveDecoderCount); Assert.Equal(8,pool.ExtraDecoderCount);
        foreach(var layer in e.Project.Layers) { Assert.Same(prepared[layer.Id],pool.FrameFor(layer.Id)); Assert.NotNull(pool.OutgoingFrameFor(layer.Id)); }
        time.Seconds=1; e.AdvanceShow(); pool.Synchronize(e.Project); Assert.Equal(8,pool.ActiveDecoderCount); Assert.Equal(0,pool.ExtraDecoderCount);
        e.StopAll(); pool.Synchronize(e.Project); await pool.DisposeAsync(); Assert.Equal(0,pool.RetiringCount);
    }
    [Fact] public async Task PreparedDecoderHoldsFirstFrameAndTransfersOwnershipWithoutRestart()
    {
        using var file=await Fixture.Create(); var time=new Clock(); var e=new MixerEngine(timeProvider:time); var layer=e.Project.Layers[0];
        e.SetClip(layer.Id,0,file.Clip(0)); e.SetClip(layer.Id,1,file.Clip(1)); e.Execute(new(ControlAction.LaunchClip,layer.Id));
        await using var pool=new MediaPool(); pool.Synchronize(e.Project); await Wait(()=>pool.FrameFor(layer.Id)!.Version>0);
        e.Execute(new(ControlAction.PauseLayer,layer.Id)); pool.Synchronize(e.Project); await Task.Delay(70);
        var live=pool.FrameFor(layer.Id)!; var liveVersion=live.Version; var revision=layer.PlaybackRevision; e.SetLayerTransition(layer.Id,1);
        var cue=Cue(layer,layer.Clips[1]!); e.SaveCue(cue); e.ClearHistory(); e.PrepareCue(cue.Id); var plan=e.PreparedCue!;
        var snapshot=ProjectStorage.Serialize(e.Project); Assert.True(pool.Prepare(e.Project,plan.Clips)); e.CueReady=pool.IsReady;
        await Wait(()=>pool.IsReady(plan)); var prepared=pool.PreparedFrame(layer.Id)!; var firstVersion=prepared.Version; await Task.Delay(100);
        Assert.Equal(firstVersion,prepared.Version); Assert.Same(live,pool.FrameFor(layer.Id)); Assert.Equal(liveVersion,live.Version); Assert.Equal(revision,layer.PlaybackRevision);
        Assert.Equal(snapshot,ProjectStorage.Serialize(e.Project)); Assert.Equal(0,e.UndoCount);
        Assert.True(e.GoCue()); pool.Synchronize(e.Project); Assert.Same(prepared,pool.FrameFor(layer.Id)); Assert.Same(live,pool.OutgoingFrameFor(layer.Id));
        Assert.Equal(1,pool.ActiveDecoderCount); Assert.Equal(1,pool.ExtraDecoderCount); pool.CompletePlayback(e); Assert.NotNull(layer.Transition!.Started);
        await Wait(()=>prepared.Version>firstVersion); time.Seconds=2; e.AdvanceShow(); pool.Synchronize(e.Project);
        Assert.Null(pool.OutgoingFrameFor(layer.Id)); Assert.Equal(0,pool.ExtraDecoderCount); Assert.Same(prepared,pool.FrameFor(layer.Id));
    }
    [Fact] public async Task PreparedRangeAndFileChangesInvalidateReadyState()
    {
        using var file=await Fixture.Create(); var e=new MixerEngine(); var l=e.Project.Layers[0]; var clip=file.Clip(0); e.SetClip(l.Id,0,clip);
        var cue=Cue(l,clip); e.SaveCue(cue); e.PrepareCue(cue.Id); await using var pool=new MediaPool(); e.CueReady=pool.IsReady;
        var plan=e.PreparedCue!; pool.Prepare(e.Project,plan.Clips); await Wait(()=>pool.IsReady(plan)); var frame=pool.PreparedFrame(l.Id);
        File.SetLastWriteTimeUtc(file.Path,File.GetLastWriteTimeUtc(file.Path).AddSeconds(2)); Assert.False(pool.IsReady(plan)); Assert.False(e.GoCue());
        pool.Prepare(e.Project,plan.Clips); await Wait(()=>pool.IsReady(plan)); Assert.NotSame(frame,pool.PreparedFrame(l.Id));
        e.SetClipPlayback(l.Id,clip.Id,new(1,2)); Assert.Null(e.PreparedCue); pool.Synchronize(e.Project); Assert.Equal(0,pool.ExtraDecoderCount); Assert.Null(l.ActiveClip);
    }
    [Fact] public async Task RapidStartsAndStopKeepDecoderResourcesBoundedAndDrain()
    {
        using var file=await Fixture.Create(); var e=new MixerEngine(); var l=e.Project.Layers[0]; e.SetClip(l.Id,0,file.Clip(0)); e.SetClip(l.Id,1,file.Clip(1)); e.SetLayerTransition(l.Id,1);
        await using var pool=new MediaPool();
        for(var i=0;i<100;i++) {
            e.Execute(new(ControlAction.LaunchClip,l.Id,i%2)); pool.Synchronize(e.Project);
            Assert.InRange(pool.ActiveDecoderCount,0,1); Assert.InRange(pool.ExtraDecoderCount,0,1);
            Assert.InRange(pool.ActiveDecoderCount+pool.ExtraDecoderCount+pool.RetiringCount,0,32);
        }
        await Wait(()=> { pool.CompletePlayback(e); return pool.FrameFor(l.Id)?.Version>0; });
        Assert.Equal(l.Clips[1],l.ActiveClip); e.StopAll(); pool.Synchronize(e.Project); await pool.DisposeAsync();
        Assert.Equal(0,pool.ActiveDecoderCount); Assert.Equal(0,pool.ExtraDecoderCount); Assert.Equal(0,pool.RetiringCount);
    }
    [Fact] public async Task PreparationDuringFadeFailsWithoutReplacingExistingPreparation()
    {
        using var file=await Fixture.Create(); var e=new MixerEngine(); var l=e.Project.Layers[0]; var second=e.Project.Layers[1];
        e.SetClip(l.Id,0,file.Clip(0)); e.SetClip(l.Id,1,file.Clip(1)); e.SetClip(second.Id,0,file.Clip(1));
        await using var pool=new MediaPool(); var target=new PreparedClipTarget(e.Project,second,second.Clips[0]!);
        Assert.True(pool.Prepare(e.Project,[target])); await Wait(()=>pool.PreparedFrame(second.Id)?.Version>0); var prepared=pool.PreparedFrame(second.Id);
        e.Execute(new(ControlAction.LaunchClip,l.Id)); pool.Synchronize(e.Project); await Wait(()=>pool.FrameFor(l.Id)?.Version>0);
        e.SetLayerTransition(l.Id,2); e.Execute(new(ControlAction.LaunchClip,l.Id,1)); pool.Synchronize(e.Project);
        Assert.False(pool.Prepare(e.Project,[new(e.Project,l,l.Clips[0]!)])); Assert.Same(prepared,pool.PreparedFrame(second.Id));
    }
    [Fact] public async Task FailedMediaNeverMakesPartiallyReadyCueLaunchable()
    {
        using var file=await Fixture.Create(); var bad=file.Path+".bad"; await File.WriteAllTextAsync(bad,"not media");
        try {
            var e=new MixerEngine(); var a=e.Project.Layers[0]; var b=e.Project.Layers[1]; e.SetClip(a.Id,0,file.Clip(0)); e.SetClip(b.Id,0,new() { Kind=SourceKind.Video,Source=bad });
            var cue=new ShowCue(Guid.NewGuid(),"Invalid","",[new(a.Id,a.Clips[0]!.Id),new(b.Id,b.Clips[0]!.Id)]); e.SaveCue(cue); e.PrepareCue(cue.Id);
            await using var pool=new MediaPool(); var plan=e.PreparedCue!; pool.Prepare(e.Project,plan.Clips); e.CueReady=pool.IsReady;
            await Wait(()=>pool.PreparationStatus(plan.Clips[1]).StartsWith("Error")); Assert.False(e.GoCue()); Assert.Null(a.ActiveClip); Assert.Null(b.ActiveClip);
        } finally { File.Delete(bad); }
    }
}
