using System.Diagnostics;
using Avalonia.Controls;
using VideoMixer.Core;
using VideoMixer.Desktop.Rendering;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private sealed class BeatTestClock : TimeProvider
    {
        public double Seconds;
        public override long TimestampFrequency => 1_000_000;
        public override long GetTimestamp() => (long)(Seconds*TimestampFrequency);
    }
    private async Task VerifyBeatEffects(Dictionary<string,object> checks,string directory)
    {
        void Check(bool ok,string name) { if(!ok) throw new IOException("Beat effects: "+name); checks[name]=true; }
        var time=new BeatTestClock(); var e=new MixerEngine(new(2,1),time); using var media=new MediaPool();
        var a=new MixerSurface(e,media,Stopwatch.StartNew()) { Width=320,Height=180 };
        var b=new MixerSurface(e,media,Stopwatch.StartNew()) { Width=640,Height=360 };
        var window=new Window { Width=1000,Height=400,Content=Ui.Row(a,b) };
        var back=e.Project.Layers[0]; var front=e.Project.Layers[1];
        async Task<ClipDefinition> Shader(string name,string body) {
            var path=Path.Combine(directory,name+".frag"); await File.WriteAllTextAsync(path,"void mainImage(out vec4 c,in vec2 p) { "+body+" }");
            return new() { Kind=SourceKind.Shader,Name=name,Source=path };
        }
        e.SetClip(back.Id,0,await Shader("beat-blue","c=vec4(0,0,1,1);"));
        e.SetClip(front.Id,0,await Shader("beat-red","c=vec4(1,0,0,.5);"));
        e.Execute(new(ControlAction.LaunchClip,back.Id)); e.Execute(new(ControlAction.LaunchClip,front.Id));
        async Task Color(double r,double g,double blue,string name,int passes) {
            foreach(var (s,label) in new[] { (a,"small"),(b,"large") }) {
                var p=await s.ProbeAsync(); Check(s.RenderError is null && Math.Abs(p.Red-r*255)<3 && Math.Abs(p.Green-g*255)<3 && Math.Abs(p.Blue-blue*255)<3,name+" · "+label);
                Check(s.LastEffectPasses==passes,name+" passes · "+label);
            }
        }
        window.Show(this);
        try {
            foreach(var scope in new[] { EffectScope.Clip,EffectScope.Layer,EffectScope.Master }) {
                var at=new EffectAddress(scope,front.Id,front.ActiveClip!.Id); var fx=e.AddEffect(at,EffectKind.BeatPulse)!; fx.Amount=1;
                time.Seconds=0; await Color(.5,0,.5,"Beat peak "+scope,1);
                time.Seconds=.25; await Color(0,0,scope==EffectScope.Master ? 0 : .5,"Brightness trough preserves source alpha "+scope,1);
                EffectParameters.Set(fx,"target",1); await Color(0,0,scope==EffectScope.Master ? 0 : 1,"Opacity trough reveals lower layers "+scope,1);
                fx.Mix=.5; await Color(.25,0,scope==EffectScope.Master ? .25 : .75,"Beat wet/dry "+scope,1);
                fx.Mix=1; fx.Amount=0; await Color(.5,0,.5,"Beat zero depth skips render pass "+scope,0);
                fx.Amount=1; fx.Enabled=false; await Color(.5,0,.5,"Beat bypass "+scope,0);
                e.RemoveEffect(at,fx.Id);
            }
            var address=new EffectAddress(EffectScope.Clip,front.Id,front.ActiveClip!.Id);
            var pulse=e.AddEffect(address,EffectKind.BeatPulse)!; pulse.Amount=1;
            EffectParameters.Set(pulse,"shape",1); EffectParameters.Set(pulse,"duty",0);
            time.Seconds=.02; await Color(.5,0,.5,"Narrow beat gate on",1);
            time.Seconds=.03; await Color(0,0,.5,"Narrow beat gate off",1);
            EffectParameters.Set(pulse,"shape",.5); time.Seconds=.125; await Color(.25,0,.5,"Triangle half cycle",1);
            e.Execute(new(ControlAction.PauseLayer,front.Id)); time.Seconds=.25; await Color(0,0,.5,"Paused source keeps beat animation",1);
            e.AddEffect(address,EffectKind.Invert); await Color(.5,.5,1,"Beat before invert",2);
            e.MoveEffect(address,pulse.Id,1); await Color(0,0,.5,"Beat after invert",2);
            e.Project.Blackout=true; await Color(0,0,0,"Blackout remains final after beat effects",2); e.Project.Blackout=false;
            e.ReplaceEffects(address,[]);
            e.SetClip(front.Id,0,await Shader("beat-gradient","vec2 uv=p/iResolution.xy; c=vec4(uv,.2,.5);")); e.Execute(new(ControlAction.LaunchClip,front.Id));
            address=new(EffectScope.Clip,front.Id,front.ActiveClip!.Id);
            var motion=e.AddEffect(address,EffectKind.BeatMotion)!; motion.Amount=.4;
            time.Seconds=.25; var neutralA=await a.ProbeAsync(); var neutralB=await b.ProbeAsync();
            time.Seconds=0; Check((await a.ProbeAsync()).Fingerprint!=neutralA.Fingerprint && (await b.ProbeAsync()).Fingerprint!=neutralB.Fingerprint,"Beat zoom moves gradient on both output sizes");
            EffectParameters.Set(motion,"motion",2d/3); await Color(.15,.25,.6,"Beat horizontal pan independent reference",1);
            EffectParameters.Set(motion,"motion",1); await Color(.25,.15,.6,"Beat vertical pan independent reference",1);
            EffectParameters.Set(motion,"motion",1d/3); var rotated=await a.ProbeAsync();
            motion.Amount=0; Check((await a.ProbeAsync()).Fingerprint!=rotated.Fingerprint && a.LastEffectPasses==0,"Beat rotation is spatial and zero travel is neutral");
            Check(a.RenderError is null && b.RenderError is null,"Beat effects compile in independent GL contexts");
        } finally { window.Close(); e.StopAll(); }
    }
}
