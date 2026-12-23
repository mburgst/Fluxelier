using System.Diagnostics;
using Avalonia.Controls;
using VideoMixer.Core;
using VideoMixer.Desktop.Rendering;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyOutputCalibration(Dictionary<string,object> checks,string directory)
    {
        void Check(bool ok,string name) { if(!ok)throw new IOException("Output calibration: "+name); checks[name]=true; }
        var path=Path.Combine(directory,"calibration-white.frag");
        await File.WriteAllTextAsync(path,"void mainImage(out vec4 c,in vec2 p) { c=vec4(1.); }");
        var e=new MixerEngine(); var l=e.Project.Layers[0]; e.SetClip(l.Id,0,MediaImport.FromFile(path)); e.Execute(new(ControlAction.LaunchClip,l.Id));
        await using var media=new MediaPool();
        var template=OutputConfiguration.OverlappingPair();
        var p=template.Profiles[0] with { Width=320,Height=180 }; var q=template.Profiles[1] with { Width=320,Height=180 };
        var config=template with { CanvasWidth=576,CanvasHeight=180,Profiles=[p,q] }; e.ApplyOutputs(e.Project,e.Project.Outputs,config);
        var a=new MixerSurface(e,media,Stopwatch.StartNew()) { Width=320,Height=180,OutputProfileId=p.Id };
        var b=new MixerSurface(e,media,Stopwatch.StartNew()) { Width=320,Height=180,OutputProfileId=q.Id };
        var window=new Window { Width=700,Height=240,Content=Ui.Row(a,b) }; window.Show(this);
        void Profiles(OutputProfile first,OutputProfile second) {
            config=config with { Profiles=[p=first,q=second] };
            Check(e.ApplyOutputs(e.Project,e.Project.Outputs,config),"Calibration configuration applies atomically");
        }
        async Task Pixel(MixerSurface surface,double x,double y,double r,double g,double blue,string name) {
            var sample=await surface.ProbeAtAsync(x,y);
            Check(surface.RenderError is null && Math.Abs(sample.Red-r*255)<6 && Math.Abs(sample.Green-g*255)<6 && Math.Abs(sample.Blue-blue*255)<6,name);
        }
        try {
            await Pixel(a,.5,.5,1,1,1,"Soft edge leaves nonoverlapping output unchanged");
            await Pixel(a,.9,.5,.5,.5,.5,"Right output edge has half intensity at midpoint");
            await Pixel(b,.1,.5,.5,.5,.5,"Left output edge is complementary in a separate GL context");
            foreach(var t in new[] { .1,.3,.5,.7,.9 }) {
                var left=await a.ProbeAtAsync(.8+.2*t,.5); var right=await b.ProbeAtAsync(.2*t,.5);
                Check(Math.Abs(left.Red+right.Red-255)<7,"Overlapping digital weights add to white at "+t);
            }
            Profiles(p with { Calibration=p.Calibration with { BlendGamma=2 } },q with { Calibration=q.Calibration with { BlendGamma=2 } });
            await Pixel(a,.9,.5,Math.Sqrt(.5),Math.Sqrt(.5),Math.Sqrt(.5),"Blend gamma modifies the edge independently of source color");
            Profiles(p with { Calibration=new() { Top=.2,Bottom=.2 } },q with { Calibration=new() });
            await Pixel(a,.5,.1,.5,.5,.5,"Top edge uses upright profile coordinates");
            await Pixel(a,.5,.9,.5,.5,.5,"Bottom edge uses upright profile coordinates");
            Profiles(p with { Calibration=new() { Left=.2,Top=.2 } },q);
            await Pixel(a,.1,.1,.25,.25,.25,"Perpendicular soft edges multiply at corners");
            Profiles(p with { Calibration=new() { Red=.5,Green=.25,Gamma=2 } },q);
            await Pixel(a,.5,.5,Math.Sqrt(.5),.5,1,"Output RGB gains precede output color gamma");
            await Pixel(b,.5,.5,1,1,1,"Color matching remains isolated to its profile");
            e.Execute(new(ControlAction.MasterOpacity),.4);
            await Pixel(a,.5,.5,Math.Sqrt(.5)*.4,.2,.4,"Master opacity remains after color gamma");
            e.Execute(new(ControlAction.Blackout)); a.TestPattern=OutputTestPattern.SafeArea;
            await Pixel(a,.5,.5,0,0,0,"Blackout remains final over safe area and color correction");
            e.Execute(new(ControlAction.Blackout)); e.Execute(new(ControlAction.MasterOpacity),1); a.TestPattern=OutputTestPattern.Off;
            var invert=e.AddEffect(new(EffectScope.Master),EffectKind.Invert)!;
            await Pixel(a,.5,.5,0,0,0,"Output correction follows master effects and does not lift black"); e.RemoveEffect(new(EffectScope.Master),invert.Id);
            // Square source crop in a 16:9 profile: Fit has pillarboxes; Fill crops top/bottom.
            var gradient=Path.Combine(directory,"calibration-gradient.frag");
            await File.WriteAllTextAsync(gradient,"void mainImage(out vec4 c,in vec2 p) { vec2 uv=p/iResolution.xy; c=vec4(uv.x,1.-uv.y,0.,1.); }");
            e.SetClip(l.Id,1,MediaImport.FromFile(gradient)); e.Execute(new(ControlAction.LaunchClip,l.Id,1));
            Profiles(p with { Calibration=new(),Slices=[new() { Source=new(0,0,180d/576,1),Fit=OutputFit.Fit }] },q);
            await Pixel(a,.1,.5,0,0,0,"Fit keeps black margins outside the complete source");
            await Pixel(a,.5,.25,90d/576,.25,0,"Fit preserves the complete source aspect");
            Profiles(p with { Slices=[p.Slices[0] with { Fit=OutputFit.Fill }] },q);
            await Pixel(a,.5,.25,90d/576,.5-.25*9/16,0,"Fill centrally crops the tall source");
            Profiles(p with { Slices=[p.Slices[0] with { Fit=OutputFit.Stretch }] },q);
            await Pixel(a,.1,.25,18d/576,.25,0,"Stretch keeps the legacy full-slice mapping");
            Profiles(p with { Slices=[new() { Fit=OutputFit.Fit,QuarterTurns=1 }] },q);
            await Pixel(a,.1,.5,0,0,0,"Rotated source aspect is considered before Fit");
            // A narrow source extent makes white border calibration unambiguous for guide pixels.
            Profiles(p with { Slices=[new()] },q); a.TestPattern=OutputTestPattern.SafeArea;
            await Pixel(a,.3,.3,.12,.12,.12,"Safe area has a neutral background");
            // The ordinary probe averages a 16x16 region; read an individual guide pixel instead.
            var guides=await a.CaptureOutputAsync(320,180,CancellationToken.None); var guide=(54*320+160)*3;
            Check(Math.Abs(guides.Rgb[guide]-.7*255)<3 && Math.Abs(guides.Rgb[guide+1]-.7*255)<3 && Math.Abs(guides.Rgb[guide+2]-.7*255)<3,"Safe area center guide is in profile space");
            a.TestPattern=OutputTestPattern.Off;
            var revision=l.PlaybackRevision; var history=e.UndoCount;
            await a.ProbeAsync(); await b.ProbeAsync();
            Check(revision==l.PlaybackRevision && history==e.UndoCount,"Calibration rendering never mutates playback or edit history");
        } finally { e.StopAll(); window.Close(); }
        checks["Output calibration limits"]="Synthetic complementary output pixels; no physical projector alignment, colorimeter, black-level compensation, HDR or display synchronization measurement.";
    }
}
