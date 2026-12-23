using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using VideoMixer.Core;
using VideoMixer.Desktop.Rendering;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyLoopAndFollow(Dictionary<string,object> checks,string directory, bool uploadCheckOnly = false)
    {
        void Check(bool ok,string name) { if(!ok)throw new IOException("Loop / follow: "+name); checks[name]=true; }
        async Task Wait(Func<bool> ready) { for(var i=0;i<500 && !ready();i++)await Task.Delay(20); if(!ready())throw new IOException("Loop / follow timed out."); }
        void Click(Button b)=>b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        async Task Capture(Window w,string name) {
            await Task.Delay(90); using var bitmap=new RenderTargetBitmap(new PixelSize((int)w.Bounds.Width,(int)w.Bounds.Height),new Vector(96,96));
            bitmap.Render(w); bitmap.Save(Path.Combine(directory,name),PngBitmapEncoderOptions.Default); checks[name]=name;
        }
        var path=Path.Combine(directory,"loop-alpha.mkv");
        var start=new ProcessStartInfo(_media.FfmpegPath!) { UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true };
        foreach(var arg in new[] { "-hide_banner","-loglevel","error","-nostdin","-f","lavfi","-i",
            "color=red@0.25:s=96x54:r=30:d=1,format=rgba[r];color=blue@0.75:s=96x54:r=30:d=1,format=rgba[b];[r][b]concat=n=2:v=1:a=0","-c:v","ffv1","-pix_fmt","bgra","-y",path })start.ArgumentList.Add(arg);
        using(var process=Process.Start(start)!) { var error=process.StandardError.ReadToEndAsync(); await process.WaitForExitAsync(); Check(process.ExitCode==0,"Generated original alpha loop fixture · "+await error); }
        var engine=new MixerEngine(); var layer=engine.Project.Layers[0];
        var clip=new ClipDefinition { Name="Alpha loop",Kind=SourceKind.Video,Source=path,Playback=new(0,2,LoopFadeSeconds:.5) };
        engine.SetClip(layer.Id,0,clip); engine.Execute(new(ControlAction.LaunchClip,layer.Id));
        await using var media=new MediaPool(); media.Synchronize(engine.Project);
        var sharing = uploadCheckOnly ? new D3d11MediaSharing() : null;
        var first=new MixerSurface(engine,media,Stopwatch.StartNew()) { Width=320,Height=180,MediaSharing=sharing };
        var second=new MixerSurface(engine,media,Stopwatch.StartNew()) { Width=640,Height=360,MediaSharing=sharing };
        var output=new Window { Width=1000,Height=410,Content=Ui.Row(first,second) }; output.Show(this);
        bool Pump(Func<bool> condition) { media.CompletePlayback(engine); return condition(); }
        async Task Color(double red,double green,double blue,string name) {
            foreach(var (surface,label) in new[] {(first,"preview"),(second,"output")}) {
                var p=await surface.ProbeAsync(); Check(surface.RenderError is null && Math.Abs(p.Red-red*255)<4 && Math.Abs(p.Green-green*255)<4 && Math.Abs(p.Blue-blue*255)<4,name+" · "+label);
            }
        }
        try {
            await Wait(()=>Pump(()=>media.LoopFor(layer.Id) is { Amount:>.3 and <.7 }));
            engine.Execute(new(ControlAction.PauseLayer,layer.Id)); media.Synchronize(engine.Project); media.CompletePlayback(engine); await Task.Delay(90);
            var loop=media.LoopFor(layer.Id)!; var amount=loop.Amount; var head=loop.Frame; var tail=media.FrameFor(layer.Id)!;
            static double Alpha(VideoFrame frame) { lock(frame.SyncRoot)return frame.Pixels[(frame.Height/2*frame.Width+frame.Width/2)*4+3]/255d; }
            var headAlpha=Alpha(head); var tailAlpha=Alpha(tail);
            Check(headAlpha is >.2 and <.3 && tailAlpha is >.7 and <.8,"Loop fixture retains two distinct source alpha values");
            var red=headAlpha*amount; var blue=tailAlpha*(1-amount); var alpha=red+blue;
            await Color(red,0,blue,"Loop overlap blends premultiplied head and tail without black boundary");
            var revision=layer.PlaybackRevision; Check(first.ResidentShowTargets==0 && second.ResidentShowTargets==0,"Loop dissolve uses existing source scratch targets");
            if (sharing?.ReadDiagnostics() is { ActiveContexts: 2 } shared)
                Check(shared is { ResidentTextures: 2, CrossContextReads: > 0 } &&
                    first.ResidentMediaTextures == 0 && second.ResidentMediaTextures == 0,
                    "Both renderers share only the two loop media textures");
            else Check(first.ResidentMediaTextures==2 && second.ResidentMediaTextures==2,"Each GL context owns exactly two loop media textures");
            engine.AddEffect(new(EffectScope.Clip,layer.Id,clip.Id),EffectKind.Invert);
            await Color(alpha-red,alpha,alpha-blue,"Clip effects run once after loop source blending");
            engine.Execute(new(ControlAction.LayerOpacity,layer.Id),.5);
            await Color((alpha-red)*.5,alpha*.5,(alpha-blue)*.5,"Layer opacity preserves loop alpha");
            engine.Execute(new(ControlAction.MasterOpacity),.5);
            await Color((alpha-red)*.25,alpha*.25,(alpha-blue)*.25,"Master gain follows loop and layer processing");
            engine.Execute(new(ControlAction.Blackout)); await Color(0,0,0,"Blackout remains final over a paused loop blend"); engine.Execute(new(ControlAction.Blackout));
            engine.Execute(new(ControlAction.PauseLayer,layer.Id)); media.Synchronize(engine.Project);
            await Wait(()=>Pump(()=>media.LoopCount(layer.Id)>=1)); Check(ReferenceEquals(head,media.FrameFor(layer.Id)) && layer.PlaybackRevision==revision,"GPU loop adopts the prepared frame without retriggering the layer");
            await Wait(()=>Pump(()=>media.LoopCount(layer.Id)>=2));
            engine.StopAll(); media.Synchronize(engine.Project); await Color(0,0,0,"Stop releases looping output");
            Check(first.ResidentMediaTextures==0 && second.ResidentMediaTextures==0,"Stopped loop textures are released in both GL contexts");
            if (sharing is not null)
                await Wait(() => sharing.ReadDiagnostics() is { ResidentTextures: 0, ResidentStagingSlots: 0 });
        } finally { engine.StopAll(); output.Close(); }
        if (uploadCheckOnly) return;

        var fixture=new MixerEngine(); var row=fixture.Project.Layers[0]; var rgbPath=Path.Combine(directory,"clip-ranges.mkv");
        fixture.SetClip(row.Id,0,new() { Name="Red cue",Kind=SourceKind.Video,Source=rgbPath,Playback=new(0,1) });
        fixture.SetClip(row.Id,1,new() { Name="Blue follow",Kind=SourceKind.Video,Source=rgbPath,Playback=new(2,3) });
        _engine.Load(fixture.Project); OpenShow(); var window=_showWindow!;
        window.SetDraft("Opening → blue",new CueClip(row.Id,row.Clips[0]!.Id)); window.FollowMode.SelectedIndex=1; window.FollowDelay.Value=4;
        await Task.Delay(100); // The scroll content template is attached by the next layout pass.
        var expander=window.GetVisualDescendants().OfType<Expander>().Single(x=>x.Header as string=="Automatic follow · after this cue starts"); expander.IsExpanded=true;
        await Task.Delay(100); window.FollowMode.BringIntoView(); await Capture(window,"show-follow-editor.png");
        window.Width=1000; window.Height=700; await Task.Delay(100); window.FollowMode.BringIntoView(); await Capture(window,"show-follow-compact.png");
        Check(window.SaveCueButton.TranslatePoint(new Point(0,window.SaveCueButton.Bounds.Height),window)!.Value.Y<window.GoButton.TranslatePoint(new Point(0,0),window)!.Value.Y,
            "Expanded follow editor keeps Save and Go separated at compact size");
        Click(window.SaveCueButton); var opening=_engine.Project.Show.Cues.Single();
        Check(opening.Follow is { Mode:CueFollowMode.Next,Delay:4 },"Show UI saves follow settings on the cue");
        window.SetDraft("Blue arrival",new CueClip(row.Id,row.Clips[1]!.Id)); Click(window.SaveCueButton); var next=_engine.Project.Show.Cues.Last();
        _engine.SelectCue(opening.Id); Click(window.PrepareButton); await Wait(()=>_engine.PreparedCue is { } plan && _media.IsReady(plan)); Click(window.GoButton); _engine.ClearHistory();
        await Wait(()=>_engine.FollowActive && _engine.PreparedCue?.Cue.Id==next.Id && _media.IsReady(_engine.PreparedCue));
        await Capture(window,"show-follow-running.png");
        await Wait(()=>_engine.CurrentCueId==next.Id);
        Check(!_engine.FollowActive && _engine.UndoCount==0,"Automatic follow starts once and does not add history");
        var p=await _preview.ProbeAsync(); var o=await _outputSurface!.ProbeAsync();
        Check(p.Blue>240 && p.Red<5 && o.Blue>240 && o.Red<5,"Automatic cue follow reaches blue on both real outputs"); window.Close();

        Select(row.Id,0,true); await Wait(()=>_media.FrameFor(row.Id)?.Version>0); _engine.Execute(new(ControlAction.PauseLayer,row.Id)); await Task.Delay(80);
        var live=_media.FrameFor(row.Id); var original=row.Clips[0]!.Playback; _engine.ClearHistory();
        var editing=EditClipPlayback(); var dialog=OwnedWindows.OfType<ClipPlaybackWindow>().Single(); await Wait(()=>dialog.ApplyButton.IsEnabled);
        dialog.ToEnd.IsChecked=true; dialog.LoopFade.Value=.5m; await Wait(()=>dialog.PreviewPixels is not null); await Capture(dialog,"clip-loop-fade.png");
        Click(dialog.ApplyButton); await editing;
        Check(row.Clips[0]!.Playback is { OutSeconds:3,LoopFadeSeconds:.5 } && _engine.UndoCount==1,"Loop editor resolves source end and saves overlap in one undo step");
        Check(ReferenceEquals(live,_media.FrameFor(row.Id)) && row.Paused,"Loop fade edit preserves the paused live frame owner");
        _engine.Undo(); Check(row.Clips[0]!.Playback==original && ReferenceEquals(live,_media.FrameFor(row.Id)),"Loop fade undo restores settings without replacing live decoder");
        _engine.StopAll();
    }
}
