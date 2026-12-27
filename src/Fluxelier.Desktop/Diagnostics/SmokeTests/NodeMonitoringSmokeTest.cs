using System.Diagnostics;
using System.Net;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Fluxelier.Core;
using Fluxelier.Desktop.Rendering;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyNodeMonitoring(Dictionary<string,object> checks,string directory)
    {
        void Check(bool ok,string name) { if(!ok)throw new IOException("Node monitoring: "+name); checks[name]=true; }
        async Task Wait(Func<bool> done) { for(var i=0;i<400 && !done();i++)await Task.Delay(25); if(!done())throw new IOException("Node monitoring wait expired."); }
        void Click(Window w,string text)=>w.GetVisualDescendants().OfType<Button>().Single(b=>b.Content as string==text).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        async Task Capture(Window w,string name) { await Task.Delay(100); using var bitmap=new RenderTargetBitmap(new PixelSize((int)w.Bounds.Width,(int)w.Bounds.Height),new Vector(96,96)); bitmap.Render(w); bitmap.Save(Path.Combine(directory,name),PngBitmapEncoderOptions.Default); checks[name]=name; }
        static (byte R,byte G,byte B) Pixel(OutputMonitorPixels pixels,double x=.5,double y=.5) {
            var i=(Math.Clamp((int)(pixels.Height*y),0,pixels.Height-1)*pixels.Width+Math.Clamp((int)(pixels.Width*x),0,pixels.Width-1))*3;
            return(pixels.Rgb[i],pixels.Rgb[i+1],pixels.Rgb[i+2]);
        }
        // Isolated spatial fixture: capture the same mapped/composited texture as the actual output.
        var gradient=Path.Combine(directory,"monitor-gradient.frag"); await File.WriteAllTextAsync(gradient,"void mainImage(out vec4 c,in vec2 p){vec2 uv=p/iResolution.xy;c=vec4(uv.x,1.-uv.y,0.,1.);}");
        var isolated=new MixerEngine(); var l=isolated.Project.Layers[0]; isolated.SetClip(l.Id,0,MediaImport.FromFile(gradient)); isolated.Execute(new(ControlAction.LaunchClip,l.Id));
        var profile=new OutputProfile { Width=320,Height=180,Slices=[new() { Source=new(.5,0,.5,1) }] };
        var config=new OutputConfiguration { Enabled=true,CanvasWidth=640,CanvasHeight=360,Profiles=[profile] }; isolated.ApplyOutputs(isolated.Project,isolated.Project.Outputs,config);
        await using(var media=new MediaPool()) {
            var surface=new MixerSurface(isolated,media,Stopwatch.StartNew()) { OutputProfileId=profile.Id };
            var window=new Window { Width=640,Height=360,Content=surface }; window.Show(this);
            try {
                await surface.ProbeAsync(); var pixels=await surface.CaptureOutputAsync(320,180,CancellationToken.None); var center=Pixel(pixels);
                Check(Math.Abs(center.R-191)<6 && Math.Abs(center.G-128)<6,"Monitor capture includes the selected output crop and preserves top-left orientation");
                Check(Pixel(pixels,.5,.25).G<Pixel(pixels,.5,.75).G,"Output monitor RGB rows are vertically upright");
                isolated.Execute(new(ControlAction.MasterOpacity),.5); var dim=Pixel(await surface.CaptureOutputAsync(160,90,CancellationToken.None));
                Check(Math.Abs(dim.R-96)<6 && Math.Abs(dim.G-64)<6,"Output monitor includes final master opacity at bounded low resolution");
                isolated.Execute(new(ControlAction.Blackout)); Check(Pixel(await surface.CaptureOutputAsync(160,90,CancellationToken.None))==(0,0,0),"Output monitor respects final blackout");
                isolated.Execute(new(ControlAction.Blackout)); isolated.Execute(new(ControlAction.MasterOpacity),1);
                var effect=isolated.AddEffect(new(EffectScope.Master),EffectKind.Invert)!;
                var inverted=Pixel(await surface.CaptureOutputAsync(320,180,CancellationToken.None));
                Check(Math.Abs(inverted.R-64)<6 && inverted.B>248,"Output monitor includes master effects before mapping"); isolated.RemoveEffect(new(EffectScope.Master),effect.Id);
                config=config with { Profiles=[profile with { Calibration=new() { Left=.4,Red=.5,Gamma=2 } }] };
                isolated.ApplyOutputs(isolated.Project,isolated.Project.Outputs,config);
                var matched=Pixel(await surface.CaptureOutputAsync(320,180,CancellationToken.None),.2,.5);
                Check(Math.Abs(matched.R-Math.Sqrt(.6*.5)*.5*255)<7 && Math.Abs(matched.G-Math.Sqrt(.5)*.5*255)<7,"Node preview contains final profile color correction and soft edge");
                using(var cancelled=new CancellationTokenSource()) { cancelled.Cancel(); try { await surface.CaptureOutputAsync(160,90,cancelled.Token); Check(false,"Cancelled capture rejected"); } catch(OperationCanceledException) { checks["Cancelled capture does not publish a late image"]=true; } }
                await Wait(()=>!surface.HasMonitorTargets); Check(!surface.HasMonitorTargets,"Idle monitor GL scratch texture and framebuffer are released");
            } finally { window.Close(); }
        }
        var fixture=new MixerEngine(); var layer=fixture.Project.Layers[0];
        fixture.SetClip(layer.Id,0,new() { Name="Monitoring green",Kind=SourceKind.Video,Source=Path.Combine(directory,"clip-ranges.mkv"),Playback=new(1,1.8) });
        fixture.Project.Name="Monitoring fixture"; _engine.Load(fixture.Project); Select(layer.Id,0,true); _engine.Execute(new(ControlAction.PauseLayer,layer.Id));
        OpenOutput(); await Wait(()=>_media.FrameFor(layer.Id)?.Version>0); var live=_media.FrameFor(layer.Id); var revision=layer.PlaybackRevision; _engine.ClearHistory();
        StartNodeHost("Monitor loopback",0,IPAddress.Loopback,false); OpenNodes(); var nodes=_nodesWindow!;
        try {
            var tabs=nodes.GetVisualDescendants().OfType<TabControl>().Single(); tabs.SelectedIndex=1; await Task.Delay(50);
            var allow=nodes.GetVisualDescendants().OfType<CheckBox>().Single(c=>c.Name=="AllowNodeMonitor");
            Check(allow.IsChecked!=true && !AllowNodeMonitor,"Host starts with preview image permission off"); allow.IsChecked=true;
            tabs.SelectedIndex=0; await Task.Delay(50);
            var card=await PairNode(nodes); var image=card.GetVisualDescendants().OfType<Image>().Single(i=>i.Name=="NodeMonitorImage");
            await Wait(()=>image.Source is Bitmap bitmap && bitmap.PixelSize==new PixelSize(320,180));
            Check(true,"The picture of a node comes by itself as soon as the host allows it, over the pinned monitor channel");
            Check(ReferenceEquals(live,_media.FrameFor(layer.Id)) && layer.PlaybackRevision==revision && layer.Paused && _engine.UndoCount==0,"Node monitoring preserves paused native decoder identity and session history");
            var original=image.Source; SmokeClick(SmokeCommand(card.Commands(),"Small picture"));
            await Wait(()=>image.Source is Bitmap bitmap && bitmap.PixelSize==new PixelSize(160,90));
            Check(!ReferenceEquals(original,image.Source),"The small picture replaces the large one without a new decoder");
            card.SmallPicture=false; card.ShowsDetails=true; await Wait(()=>image.Source is Bitmap bitmap && bitmap.PixelSize==new PixelSize(320,180));
            Check(card.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text?.Contains("Monitoring green: paused")==true),"The details name the decoder of the running clip");
            await Capture(nodes,"node-monitoring.png"); nodes.Width=820; nodes.Height=600; await Task.Delay(100); await Capture(nodes,"node-monitoring-compact.png");
            Check(FitsIn(image,nodes) && FitsIn(SmokeButton(card,"Play"),nodes) && FitsIn(SmokeButton(nodes,"Blackout"),nodes),"The picture, the controls of a card and the group stay in view in the smallest window");
            card.ShowsDetails=false; tabs.SelectedIndex=1; await Task.Delay(3500);
            Check(image.Source is not null && image.Opacity<.5,"Pausing hidden preview polling visibly marks the retained image stale");
            original=image.Source; tabs.SelectedIndex=0; await Wait(()=>image.Source is not null && !ReferenceEquals(image.Source,original));
            original=image.Source; Click(nodes,"Blackout"); await Wait(()=>_engine.Project.Blackout && image.Source is not null && !ReferenceEquals(image.Source,original));
            Check((await _outputSurface!.ProbeAsync()).Brightness<2,"Live control remains available while node previews are polling");
            await Wait(()=>SmokeButton(nodes,"Blackout").Classes.Contains("active")); Click(nodes,"Blackout"); await Wait(()=>!_engine.Project.Blackout);
            allow.IsChecked=false; await Wait(()=>image.Source is null);
            Check(ReferenceEquals(live,_media.FrameFor(layer.Id)) && layer.Paused,"Revoking host permission clears remote images and keeps native playback");
            allow.IsChecked=true; await Wait(()=>image.Source is not null); Check(true,"The picture returns when the host allows it again");
            SmokeClick(SmokeCommand(card.Commands(),"Show its picture")); Check(image.Source is null && !card.ShowsPicture,"The picture can be turned off on the card"); await Task.Delay(1200); Check(image.Source is null,"It stays off");
            card.ShowsPicture=true; await Wait(()=>image.Source is not null);
            _outputWindow!.Close(); await Wait(()=>image.Source is null || image.Opacity<.5);
            await Wait(()=>card.GetVisualDescendants().OfType<TextBlock>().Count(t=>t.Text=="No output open" && t.IsEffectivelyVisible)>1);
            Check(card.Client.Connected,"Status monitoring distinguishes closed output from a healthy control connection");
            // The next status report lists the new output. On a busy computer it can take more than a second.
            OpenOutput(); await Wait(()=>image.Source is not null && image.Opacity==1);
            Check(true,"The picture follows an output that is opened again");
            SmokeClick(SmokeCommand(card.Commands(),"Disconnect")); await Wait(()=>!_nodeServer!.ControllerConnected);
            Check(ReferenceEquals(live,_media.FrameFor(layer.Id)) && layer.PlaybackRevision==revision,"Disconnect releases monitor resources without stopping local video");
        } finally { nodes.Close(); await StopNodeHost(); _engine.StopAll(); }
        checks["Node monitoring limits"]="Generated fixtures and pinned loopback; bounded reduced-resolution presentation preview, not physical display capture or measured GPU/display latency. No physical LAN or 4K load claim.";
    }
}
