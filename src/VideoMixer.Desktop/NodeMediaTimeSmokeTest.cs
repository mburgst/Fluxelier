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
    private async Task VerifyNodeMediaTime(Dictionary<string,object> checks,string directory)
    {
        void Check(bool ok,string name) { if(!ok)throw new IOException("Shared media time: "+name); checks[name]=true; }
        async Task Wait(Func<bool> done) { for(var i=0;i<600 && !done();i++)await Task.Delay(25); if(!done())throw new IOException("Shared media-time wait expired."); }
        void Click(Window w,string text)=>w.GetVisualDescendants().OfType<Button>().Single(b=>b.Content as string==text).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        async Task Capture(Window w,string name) { await Task.Delay(100); using var bitmap=new RenderTargetBitmap(new PixelSize((int)w.Bounds.Width,(int)w.Bounds.Height),new Vector(96,96)); bitmap.Render(w); bitmap.Save(Path.Combine(directory,name),PngBitmapEncoderOptions.Default); checks[name]=name; }
        var fixture=new MixerEngine(); var video=fixture.Project.Layers[0]; var shader=fixture.Project.Layers[1];
        var path=Path.Combine(directory,"shared-clock.frag");
        await File.WriteAllTextAsync(path,"void mainImage(out vec4 c,in vec2 p){c=vec4(clamp(iTime/20.,0.,1.),.2,0.,1.);}");
        fixture.SetClip(video.Id,0,new() { Name="Shared green loop",Kind=SourceKind.Video,Source=Path.Combine(directory,"clip-ranges.mkv"),Playback=new(1,1.8) });
        fixture.SetClip(shader.Id,0,new() { Name="Shared shader time",Kind=SourceKind.Shader,Source=path });
        fixture.SaveCue(new(Guid.NewGuid(),"Shared media clock","",[new(video.Id,video.Clips[0]!.Id),new(shader.Id,shader.Clips[0]!.Id)]));
        fixture.Project.Name="Shared media-time fixture"; _engine.Load(fixture.Project); _engine.StopAll(); _engine.ClearHistory();
        StartNodeHost("Media clock loopback",0,IPAddress.Loopback,false); OpenNodes(); var nodes=_nodesWindow!;
        try {
            nodes.GetVisualDescendants().OfType<TextBox>().Single(t=>t.PlaceholderText?.StartsWith("Paste a vmix://")==true).Text=_nodeServer!.Invitation("127.0.0.1").ToString(); Click(nodes,"Connect");
            await Wait(()=>nodes.GetVisualDescendants().OfType<Button>().Any(b=>b.Content as string=="Disconnect"));
            nodes.GetVisualDescendants().OfType<CheckBox>().Single(c=>c.Name=="SharedNodeMediaTime").IsChecked=true;
            await nodes.PrepareNodeCues(); await Wait(()=>nodes.CueGroup?.Ready==true); var prepared=_media.PreparedFrame(video.Id);
            await nodes.ScheduleNodeCues(); var group=nodes.CueGroup!; await Wait(()=>group.Finished);
            Check(group.SharedMediaTimeRequested && group.Participants.Single().Result==NodeCueResult.Started,"UI starts an explicitly shared media timeline through acknowledged timed cue");
            Check(ReferenceEquals(prepared,_media.FrameFor(video.Id)) && ReferenceEquals(video.SharedMediaTime,shader.SharedMediaTime),"Video and shader share one runtime timeline and retain the prepared frame");
            var clock=video.SharedMediaTime!; var revision=video.PlaybackRevision; var before=clock.Seconds;
            Check(clock.Correct(before+.15),"Synthetic phase error accepts a bounded continuous rate adjustment");
            await Wait(()=>clock.Corrections>=4);
            Check(clock.Rate is >=.98 and <=1.02 && video.PlaybackRevision==revision && _engine.UndoCount==0,"Ongoing authenticated measurements correct media time without playback restart or undo entries");
            var media=_nodeSession!.Snapshot().MediaTime!.Run!;
            checks["Shared media loopback phase error ms"]=media.PhaseErrorSeconds*1000;
            if (media.FrameErrorSeconds is { } measuredGap) checks["Shared media decoded frame gap ms"] = measuredGap * 1000;
            checks["Shared media decoder at the phase check"] = new
            {
                Phase = media.Phase.ToString(),
                TimelineSeconds = media.Seconds,
                PublishedMediaSeconds = media.Seconds - media.FrameErrorSeconds,
                FrameVersion = prepared?.Version,
                SourceSeconds = _media.SourceSeconds(video.Id),
                Decoder = _media.Diagnostics().SingleOrDefault(decoder => decoder.Layer == video.Name)
            };
            Check(media.Phase==NodeMediaTimePhase.Tracking && Math.Abs(media.PhaseErrorSeconds)<.1 &&
                media.FrameErrorSeconds is { } gap && Math.Abs(gap)<.2,"Shared timeline and generated native decoder remain within synthetic phase/frame checks");
            var preview=await _preview.ProbeAsync(); var output=await _outputSurface!.ProbeAsync(); var expected=clock.Seconds/20*255;
            Check(Math.Abs(preview.Red-expected)<12 && Math.Abs(output.Red-expected)<12 && preview.Green is >45 and <60,"Shader iTime reaches GL preview and output from the shared media clock");
            _engine.Execute(new(ControlAction.LayerOpacity,shader.Id),0); await Task.Delay(100);
            preview=await _preview.ProbeAsync(); output=await _outputSurface.ProbeAsync();
            Check(preview.Green>230 && output.Green>230 && preview.Red<5 && ReferenceEquals(video.SharedMediaTime,clock),"Shared trimmed video keeps expected pixels while live faders preserve clock ownership");
            var status=nodes.GetVisualDescendants().OfType<TextBlock>().Single(t=>t.Text?.StartsWith("Media time · Tracking")==true);
            status.BringIntoView(); await Capture(nodes,"node-media-time-status.png");
            nodes.Width=820; nodes.Height=600; var release=nodes.GetVisualDescendants().OfType<Button>().Single(b=>b.Content as string=="Release shared time");
            release.BringIntoView(); await Capture(nodes,"node-media-time-compact.png"); var pos=release.TranslatePoint(default,nodes);
            Check(pos is { } p && p.X>=0 && p.X+release.Bounds.Width<=nodes.Bounds.Width,"Shared-time controls fit compact node window with scrollbar clearance");
            var frame=_media.FrameFor(video.Id)!; var version=frame.Version; var time=video.TimeSeconds;
            await nodes.ReleaseNodeMediaTime(); await Wait(()=>frame.Version>version+2);
            Check(video.SharedMediaTime is null && ReferenceEquals(frame,_media.FrameFor(video.Id)) && video.PlaybackRevision==revision && video.TimeSeconds>=time,"Explicit release keeps the running decoder and local media time moving");
            await nodes.PrepareNodeCues(); await Wait(()=>nodes.CueGroup?.Ready==true); await nodes.ScheduleNodeCues(); await Wait(()=>nodes.CueGroup!.Finished);
            Check(video.SharedMediaTime is not null,"A new explicit prepared cue may start a new shared run");
            frame=_media.FrameFor(video.Id)!; version=frame.Version; revision=video.PlaybackRevision;
            Click(nodes,"Disconnect"); await Wait(()=>!_nodeServer.ControllerConnected && video.SharedMediaTime is null); await Wait(()=>frame.Version>version+2);
            Check(ReferenceEquals(frame,_media.FrameFor(video.Id)) && video.PlaybackRevision==revision,"Shared-time disconnect releases tracking and preserves native playback");
        } finally { nodes.Close(); await StopNodeHost(); _engine.StopAll(); }
        checks["Shared media-time limits"]="Synthetic clock skew, loopback TLS, generated video/GIF and GL shader checks; no physical LAN, genlock, display-latency guarantee, shared global beat, follow or loop-crossfade claim.";
    }
}
