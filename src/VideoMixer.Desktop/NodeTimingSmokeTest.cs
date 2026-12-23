using System.Net;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using VideoMixer.Core;
using VideoMixer.Network;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyNodeTiming(Dictionary<string,object> checks,string directory)
    {
        void Check(bool ok,string name) { if(!ok)throw new IOException("Timed nodes: "+name); checks[name]=true; }
        async Task Wait(Func<bool> done) { for(var i=0;i<600 && !done();i++)await Task.Delay(25); if(!done())throw new IOException("Timed node wait expired."); }
        void Click(Window w,string text)=>w.GetVisualDescendants().OfType<Button>().Single(b=>b.Content as string==text).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        async Task Capture(Window w,string name) { await Task.Delay(100); using var bitmap=new RenderTargetBitmap(new PixelSize((int)w.Bounds.Width,(int)w.Bounds.Height),new Vector(96,96)); bitmap.Render(w); bitmap.Save(Path.Combine(directory,name),PngBitmapEncoderOptions.Default); checks[name]=name; }
        var fixture=new MixerEngine(); var layer=fixture.Project.Layers[0]; var source=Path.Combine(directory,"clip-ranges.mkv");
        fixture.SetClip(layer.Id,0,new() { Name="Held red",Kind=SourceKind.Video,Source=source,Playback=new(0,.8) });
        fixture.SetClip(layer.Id,1,new() { Name="Timed green",Kind=SourceKind.Video,Source=source,Playback=new(1,1.8) });
        fixture.SaveCue(new(Guid.NewGuid(),"Green at shared deadline","",[new(layer.Id,layer.Clips[1]!.Id)])); fixture.Project.Name="Timed cue fixture";
        _engine.Load(fixture.Project); Select(layer.Id,0,true); _engine.Execute(new(ControlAction.PauseLayer,layer.Id));
        await Wait(()=>_media.FrameFor(layer.Id)?.Version>0); var original=_media.FrameFor(layer.Id); var revision=layer.PlaybackRevision;
        _engine.SetLaunchQuantization(LaunchQuantization.Bar); _engine.ClearHistory();
        StartNodeHost("Timed loopback",0,IPAddress.Loopback,false); OpenNodes(); var nodes=_nodesWindow!;
        try {
            nodes.GetVisualDescendants().OfType<TextBox>().Single(t=>t.PlaceholderText?.StartsWith("Paste a vmix://")==true).Text=_nodeServer!.Invitation("127.0.0.1").ToString(); Click(nodes,"Connect");
            await Wait(()=>nodes.GetVisualDescendants().OfType<Button>().Any(b=>b.Content as string=="Disconnect"));
            await nodes.PrepareNodeCues(); await Wait(()=>nodes.CueGroup?.Ready==true); var prepared=_media.PreparedFrame(layer.Id);
            await nodes.ScheduleNodeCues(); var group=nodes.CueGroup!;
            Check(!group.Finished && group.Participants.Single().Result==NodeCueResult.Scheduled,"Actual UI measures clocks and commits a future node cue");
            Check(group.Participants.Single().ClockEstimate is { } estimate && estimate.UncertaintyMs<=25,"Actual pinned loopback clock exchange meets uncertainty budget");
            Check(ReferenceEquals(original,_media.FrameFor(layer.Id)) && layer.Paused && layer.PlaybackRevision==revision,"Scheduled deadline keeps previous paused native decoder live before start");
            var timed=nodes.GetVisualDescendants().OfType<Button>().Single(b=>b.Content as string=="Timed Go"); timed.BringIntoView(); await Capture(nodes,"node-timing-scheduled.png");
            nodes.Width=820; nodes.Height=600; await Task.Delay(50); timed.BringIntoView(); await Capture(nodes,"node-timing-compact.png");
            var pos=timed.TranslatePoint(default,nodes); Check(pos is { } point && point.X>=0 && point.X+timed.Bounds.Width<=nodes.Bounds.Width,"Timed node actions fit compact window with reserved scrollbar space");
            await Wait(()=>group.Finished);
            var participant=group.Participants.Single(); Check(participant.Result==NodeCueResult.Started,"Scheduled node confirms actual owner start: "+participant.Detail);
            var timing=participant.TimingResult!; var lateness=timing.ActualStartMs-timing.StartAtMs;
            Check(lateness is >=0 and <=NodeTiming.MaximumLatenessMs,"Actual owner deadline deviation stays within accepted start budget");
            checks["Timed node owner lateness ms (loopback, not display latency)"]=lateness!.Value;
            Check(ReferenceEquals(prepared,_media.FrameFor(layer.Id)) && layer.ActiveSlot==1 && !_engine.CueQueued && _engine.UndoCount==0,"Timed deadline transfers the prepared decoder once without local bar quantization or history");
            var preview=await _preview.ProbeAsync(); var output=await _outputSurface!.ProbeAsync(); Check(preview.Green>230 && output.Green>230 && preview.Red<5,"Timed cue shows expected generated video pixels on preview and output");
            _engine.Execute(new(ControlAction.PauseLayer,layer.Id)); var active=_media.FrameFor(layer.Id); var startedRevision=layer.PlaybackRevision;
            nodes.GetVisualDescendants().OfType<TextBlock>().Single(t=>t.Text?.StartsWith("Clock measured")==true).BringIntoView(); await Capture(nodes,"node-timing-result.png");
            await nodes.PrepareNodeCues(); await Wait(()=>nodes.CueGroup?.Ready==true); await nodes.ScheduleNodeCues(); var cancelled=nodes.CueGroup!;
            Check(cancelled.Participants.Single().Result==NodeCueResult.Scheduled,"Second timed cue can be explicitly scheduled after completion");
            Click(nodes,"Cancel queued"); await Wait(()=>_engine.PreparedCue is null);
            await nodes.CancelNodeCues(); await Task.Delay((int)cancelled.RemainingMs+150);
            Check(_engine.PreparedCue is null && _media.PreparedFrame(layer.Id) is null && ReferenceEquals(active,_media.FrameFor(layer.Id)) && startedRevision==layer.PlaybackRevision,"Cancelling a committed future cue prevents late launch and preserves current native playback");
            await nodes.PrepareNodeCues(); await Wait(()=>nodes.CueGroup?.Ready==true); await nodes.ScheduleNodeCues(); var disconnected=nodes.CueGroup!;
            Click(nodes,"Disconnect"); await Wait(()=>!_nodeServer.ControllerConnected); await Task.Delay((int)disconnected.RemainingMs+150);
            Check(_engine.PreparedCue is null && ReferenceEquals(active,_media.FrameFor(layer.Id)) && startedRevision==layer.PlaybackRevision,"Disconnect before deadline cancels pending start without stopping live video");
        } finally { nodes.Close(); await StopNodeHost(); _engine.StopAll(); }
        checks["Timed node limitations"]="Monotonic owner scheduling tested on loopback/generated media. No physical LAN, frame lock or display-latency bound. Shared media time has a separate opt-in suite.";
    }
}
