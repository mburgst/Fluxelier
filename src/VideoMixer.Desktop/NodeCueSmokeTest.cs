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
    private async Task VerifyNodeCues(Dictionary<string,object> checks,string directory)
    {
        void Check(bool ok,string label) { if(!ok)throw new IOException("Node cues: "+label); checks[label]=true; }
        async Task Wait(Func<bool> done) { for(var i=0;i<500 && !done();i++)await Task.Delay(25); if(!done())throw new IOException("Node cue wait timed out."); }
        void Click(Window w,string text)=>w.GetVisualDescendants().OfType<Button>().Single(b=>b.Content as string==text).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        async Task Capture(Window w,string name) { await Task.Delay(100); using var bitmap=new RenderTargetBitmap(new PixelSize((int)w.Bounds.Width,(int)w.Bounds.Height),new Vector(96,96)); bitmap.Render(w); bitmap.Save(Path.Combine(directory,name),PngBitmapEncoderOptions.Default); checks[name]=name; }
        var fixture=new MixerEngine(); var layer=fixture.Project.Layers[0]; var source=Path.Combine(directory,"clip-ranges.mkv");
        fixture.SetClip(layer.Id,0,new() { Name="Red live",Kind=SourceKind.Video,Source=source,Playback=new(0,.8) });
        fixture.SetClip(layer.Id,1,new() { Name="Green incoming",Kind=SourceKind.Video,Source=source,Playback=new(1,1.8) });
        fixture.SetClip(layer.Id,2,new() { Name="Blue incoming",Kind=SourceKind.Video,Source=source,Playback=new(2,2.8) });
        var cue=new ShowCue(Guid.NewGuid(),"Green screen","",[new(layer.Id,layer.Clips[1]!.Id)]);
        fixture.SaveCue(cue); fixture.Project.Name="Prepared node cue fixture";
        _engine.Load(fixture.Project); Select(layer.Id,0,true); _engine.Execute(new(ControlAction.PauseLayer,layer.Id));
        await Wait(()=>_media.FrameFor(layer.Id)?.Version>0); var original=_media.FrameFor(layer.Id); var revision=layer.PlaybackRevision;
        _engine.SetLaunchQuantization(LaunchQuantization.Bar); _engine.ClearHistory();
        StartNodeHost("Prepared cue loopback",0,IPAddress.Loopback,false); OpenNodes(); var nodes=_nodesWindow!;
        try {
            nodes.GetVisualDescendants().OfType<TextBox>().Single(t=>t.PlaceholderText?.StartsWith("Paste a vmix://")==true).Text=_nodeServer!.Invitation("127.0.0.1").ToString(); Click(nodes,"Connect");
            await Wait(()=>nodes.GetVisualDescendants().OfType<Button>().Any(b=>b.Content as string=="Disconnect"));
            Check(nodes.GetVisualDescendants().OfType<ComboBox>().Single(c=>c.Name=="NodeCueChoice").SelectedIndex==0,"Single remote cue is selected by stable ID from authenticated catalog");
            await nodes.PrepareNodeCues(); await Wait(()=>nodes.CueGroup?.Ready==true);
            var prepared=_media.PreparedFrame(layer.Id);
            Check(prepared?.Version>0 && ReferenceEquals(original,_media.FrameFor(layer.Id)) && layer.Paused && layer.PlaybackRevision==revision,"Remote preparation holds first native frame without disturbing paused live decoder");
            var red=await _preview.ProbeAsync(); Check(red.Red>230 && red.Green<5,"Prepared green cue leaves live red pixels unchanged");
            var go=nodes.GetVisualDescendants().OfType<Button>().Single(b=>b.Content as string=="Go prepared cues"); go.BringIntoView(); await Capture(nodes,"node-cues-ready.png");
            nodes.Width=820; nodes.Height=600; await Task.Delay(100); go.BringIntoView(); await Capture(nodes,"node-cues-compact.png");
            var pos=go.TranslatePoint(default,nodes); Check(pos is { } point && point.X>=0 && point.Y>=0 && point.X+go.Bounds.Width<=nodes.Bounds.Width,"Prepared Go stays inside compact touch-friendly node window");
            nodes.GetVisualDescendants().OfType<ComboBox>().Single(c=>c.Name=="NodeCueChoice").BringIntoView(); await Capture(nodes,"node-cues-participant.png");
            await nodes.GoNodeCues();
            Check(nodes.CueGroup!.Participants.Single().Result==NodeCueResult.Started && ReferenceEquals(prepared,_media.FrameFor(layer.Id)),"Remote Go transfers prepared native decoder ownership without restarting it");
            Check(!_engine.CueQueued && layer.ActiveSlot==1 && _engine.UndoCount==0,"Prepared remote Go bypasses local bar quantization and never creates history");
            var green=await _preview.ProbeAsync(); var output=await _outputSurface!.ProbeAsync(); Check(green.Green>230 && output.Green>230 && green.Red<5,"Prepared remote cue renders green on preview and real output");
            _engine.Execute(new(ControlAction.PauseLayer,layer.Id)); var live=_media.FrameFor(layer.Id);
            await nodes.PrepareNodeCues(); await Wait(()=>nodes.CueGroup?.Ready==true); await nodes.CancelNodeCues();
            Check(_engine.PreparedCue is null && _media.PreparedFrame(layer.Id) is null && ReferenceEquals(live,_media.FrameFor(layer.Id)) && layer.Paused,"Group cancellation releases only prepared native work and preserves paused output");
            await nodes.PrepareNodeCues(); await Wait(()=>nodes.CueGroup?.Ready==true);
            _engine.SaveCue(cue with { Clips=[new(layer.Id,layer.Clips[2]!.Id)] }); _engine.Undo();
            await nodes.GoNodeCues(); Check(nodes.CueGroup!.Finished && layer.ActiveSlot==1 && ReferenceEquals(live,_media.FrameFor(layer.Id)),"Edited and undone remote cue cannot resurrect the old group ticket");
            await nodes.PrepareNodeCues(); await Wait(()=>nodes.CueGroup?.Ready==true); Click(nodes,"Disconnect"); await Wait(()=>!_nodeServer.ControllerConnected);
            Check(_engine.PreparedCue is null && _media.PreparedFrame(layer.Id) is null && ReferenceEquals(live,_media.FrameFor(layer.Id)),"Actual node disconnect releases prepared decoder without stopping live media");
        } finally { nodes.Close(); await StopNodeHost(); _engine.StopAll(); }
        checks["Prepared node cue limits"]="Loopback TLS / generated media; no physical LAN timing, cross-node frame sync, atomic distributed commit or precompiled shader guarantee. Follow actions run locally after acknowledged Go.";
    }
}
