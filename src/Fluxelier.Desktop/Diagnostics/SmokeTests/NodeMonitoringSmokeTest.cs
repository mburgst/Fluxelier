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
        async Task ShowMonitor(Control target) {
            await Task.Delay(100);
            var scroll=target.GetVisualAncestors().OfType<ScrollViewer>().First();
            var position=target.TranslatePoint(default,(Visual)scroll.Content!);
            scroll.Offset=new Vector(0,Math.Max(0,(position?.Y??0)-50)); await Task.Delay(50);
        }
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
            nodes.GetVisualDescendants().OfType<TextBox>().Single(t=>t.PlaceholderText?.StartsWith("Paste a vmix://")==true).Text=_nodeServer!.Invitation("127.0.0.1").ToString(); Click(nodes,"Connect");
            await Wait(()=>nodes.GetVisualDescendants().OfType<CheckBox>().Any(c=>c.Name=="NodeMonitorImages" && c.IsEnabled));
            var toggle=nodes.GetVisualDescendants().OfType<CheckBox>().Single(c=>c.Name=="NodeMonitorImages"); var image=nodes.GetVisualDescendants().OfType<Image>().Single(i=>i.Name=="NodeMonitorImage");
            toggle.IsChecked=true; await Wait(()=>image.Source is Bitmap);
            Check(((Bitmap)image.Source!).PixelSize==new PixelSize(160,90),"Real UI receives a bounded low quality image over the pinned monitor channel");
            Check(ReferenceEquals(live,_media.FrameFor(layer.Id)) && layer.PlaybackRevision==revision && layer.Paused && _engine.UndoCount==0,"Node monitoring preserves paused native decoder identity and session history");
            var original=image.Source; nodes.GetVisualDescendants().OfType<ComboBox>().Single(c=>c.Name=="NodeMonitorQuality").SelectedIndex=1;
            await Wait(()=>image.Source is Bitmap bitmap && bitmap.PixelSize==new PixelSize(320,180));
            Check(!ReferenceEquals(original,image.Source),"Preview quality changes replace owned UI bitmaps without a new decoder");
            await ShowMonitor(toggle); await Capture(nodes,"node-monitoring.png"); nodes.Width=820; nodes.Height=600; await ShowMonitor(toggle); await Capture(nodes,"node-monitoring-compact.png");
            var quality=nodes.GetVisualDescendants().OfType<ComboBox>().Single(c=>c.Name=="NodeMonitorQuality"); var pos=quality.TranslatePoint(default,nodes);
            Check(pos is { } point && point.X>=0 && point.X+quality.Bounds.Width<=nodes.Bounds.Width,"Node monitoring controls fit compact window with reserved scrollbar space");
            var picture=image.TranslatePoint(default,nodes);
            Check(picture is { } p && p.Y>=0 && p.Y+image.Bounds.Height<=nodes.Bounds.Height,"Compact node card keeps preview image fully visible");
            tabs.SelectedIndex=1; await Task.Delay(3500);
            Check(image.Source is not null && image.Opacity<.5,"Pausing hidden preview polling visibly marks the retained image stale");
            original=image.Source; tabs.SelectedIndex=0; await Wait(()=>image.Source is not null && !ReferenceEquals(image.Source,original));
            original=image.Source; Click(nodes,"Blackout"); await Wait(()=>_engine.Project.Blackout && image.Source is not null && !ReferenceEquals(image.Source,original));
            Check((await _outputSurface!.ProbeAsync()).Brightness<2,"Live control remains available while node previews are polling"); Click(nodes,"Show"); await Wait(()=>!_engine.Project.Blackout);
            allow.IsChecked=false; await Wait(()=>image.Source is null && !toggle.IsEnabled);
            Check(ReferenceEquals(live,_media.FrameFor(layer.Id)) && layer.Paused,"Revoking host permission clears remote images and keeps native playback");
            allow.IsChecked=true; await Wait(()=>toggle.IsEnabled); Check(toggle.IsChecked!=true,"Restoring host permission does not silently re-enable images");
            toggle.IsChecked=true; await Wait(()=>image.Source is not null);
            _outputWindow!.Close(); await Wait(()=>image.Source is null);
            await Wait(()=>nodes.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text=="Output closed"));
            Check(nodes.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text=="Output closed"),"Status monitoring distinguishes closed output from a healthy control connection");
            var select=nodes.GetVisualDescendants().OfType<ComboBox>().Single(c=>c.Name=="NodeMonitorOutput");
            // The next status report lists the new output. On a busy computer it can take more than a second.
            OpenOutput(); await Wait(()=>select.ItemCount==1); await Task.Delay(1200);
            Check(select.SelectedIndex<0 && image.Source is null,"Reopened output is not silently substituted for the closed instance");
            select.SelectedIndex=0; await Wait(()=>image.Source is not null);
            Click(nodes,"Disconnect"); await Wait(()=>!_nodeServer.ControllerConnected);
            Check(ReferenceEquals(live,_media.FrameFor(layer.Id)) && layer.PlaybackRevision==revision,"Disconnect releases monitor resources without stopping local video");
        } finally { nodes.Close(); await StopNodeHost(); _engine.StopAll(); }
        checks["Node monitoring limits"]="Generated fixtures and pinned loopback; bounded reduced-resolution presentation preview, not physical display capture or measured GPU/display latency. No physical LAN or 4K load claim.";
    }
}
