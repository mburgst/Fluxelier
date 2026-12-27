using System.Diagnostics;
using System.Net;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Fluxelier.Core;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyNodeDeployment(Dictionary<string,object> checks,string directory)
    {
        void Check(bool ok,string label) { if(!ok)throw new IOException("Deployment UI: "+label); checks[label]=true; }
        async Task Wait(Func<bool> done) { for(var i=0;i<400 && !done();i++)await Task.Delay(25); if(!done())throw new IOException("Deployment UI wait timed out."); }
        void Click(Window w,string text)=>w.GetVisualDescendants().OfType<Button>().Single(b=>b.Content as string==text).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        async Task Capture(Window w,string name) {
            await Task.Delay(100); using var bitmap=new RenderTargetBitmap(new PixelSize((int)w.Bounds.Width,(int)w.Bounds.Height),new Vector(96,96)); bitmap.Render(w); bitmap.Save(Path.Combine(directory,name),PngBitmapEncoderOptions.Default); checks[name]=name;
        }
        var fixture=new MixerEngine(); var row=fixture.Project.Layers[0]; fixture.Project.Name="Stage D media set";
        fixture.SetClip(row.Id,0,new() { Name="Green excerpt",Kind=SourceKind.Video,Source=Path.Combine(directory,"clip-ranges.mkv"),Playback=new(1,2) });
        var (still,moving,gradient)=(Path.Combine(directory,"node-still.png"),Path.Combine(directory,"node-moving.gif"),Path.Combine(directory,"node-gradient.frag"));
        foreach(var (path,input) in new[] { (still,"color=orange:s=96x54:d=0.04"),(moving,"testsrc=s=96x54:r=5:d=1") }) {
            using var ffmpeg=Process.Start(new ProcessStartInfo(_media.FfmpegPath!,["-loglevel","error","-nostdin","-f","lavfi","-i",input,"-y",path]) { UseShellExecute=false,CreateNoWindow=true })!;
            await ffmpeg.WaitForExitAsync(); Check(ffmpeg.ExitCode==0,"Generated media for the set: "+Path.GetFileName(path));
        }
        await File.WriteAllTextAsync(gradient,"void mainImage(out vec4 c,in vec2 p) { vec2 uv=p/iResolution.xy; c=vec4(uv.x,1.-uv.y,0.,1.); }");
        fixture.SetClip(row.Id,1,MediaImport.FromFile(still)); fixture.SetClip(row.Id,2,MediaImport.FromFile(moving)); fixture.SetClip(row.Id,3,MediaImport.FromFile(gradient));
        var deploymentOutputs=OutputConfiguration.ThreeScreens() with { CanvasWidth=640,CanvasHeight=360 };
        deploymentOutputs=deploymentOutputs with { Profiles=deploymentOutputs.Profiles.SetItem(1,deploymentOutputs.Profiles[1] with { Calibration=new() { Green=.5,Left=.2 } }) };
        fixture.ApplyOutputs(fixture.Project,fixture.Project.Outputs,deploymentOutputs);
        _engine.Load(fixture.Project); Select(row.Id,0,true); await Wait(()=>_media.FrameFor(row.Id)?.Version>0);
        _engine.Execute(new(ControlAction.PauseLayer,row.Id)); await Task.Delay(100);
        var frame=_media.FrameFor(row.Id); var revision=row.PlaybackRevision; var original=_engine.Project; _engine.ClearHistory();
        var oldCache=NodeDeploymentCache; NodeDeploymentCache=Path.Combine(directory,"node-deployment");
        StartNodeHost("Deployment loopback",0,IPAddress.Loopback,false); OpenNodes(); var nodes=_nodesWindow!;
        try {
            var tabs=nodes.GetVisualDescendants().OfType<TabControl>().Single(); tabs.SelectedIndex=1; await Task.Delay(100);
            var permit=nodes.GetVisualDescendants().OfType<CheckBox>().Single(c=>c.Name=="AllowNodeDeployment");
            Check(!permit.IsChecked.GetValueOrDefault(),"Node deployment requires explicit host opt-in"); permit.IsChecked=true; Check(AllowNodeDeployment,"Host UI enables deployment capability");
            await Capture(nodes,"node-deployment-host.png"); tabs.SelectedIndex=0; await Task.Delay(100);
            var card=await PairNode(nodes); nodes.Open(NodesPage.SendSet); await Task.Delay(50);
            await nodes.SendSet(); Check(nodes.ReadySets==1,"Actual controller UI stages a full session and four media types over TLS");
            Check(ReferenceEquals(original,_engine.Project) && ReferenceEquals(frame,_media.FrameFor(row.Id)) && row.Paused && row.PlaybackRevision==revision && _engine.UndoCount==0,"Transfer and verification preserve paused native decoder and edit history");
            var green=await _preview.ProbeAsync(); Check(green.Green>230 && green.Red<5,"Old video stays visible throughout deployment preparation");
            var activate=nodes.GetVisualDescendants().OfType<Button>().Single(b=>b.Content as string=="Open on this node"); activate.BringIntoView(); await Capture(nodes,"node-deployment-ready.png");
            nodes.Width=820; nodes.Height=600; await Task.Delay(100); activate.BringIntoView(); await Capture(nodes,"node-deployment-compact.png");
            var pos=activate.TranslatePoint(default,nodes)!.Value; Check(pos.X>=0 && pos.X+activate.Bounds.Width<=nodes.Bounds.Width && pos.Y+activate.Bounds.Height<=nodes.Bounds.Height,"Compact deployment card keeps activation inside its scroll viewport");
            var profiles=nodes.GetVisualDescendants().OfType<ComboBox>().Single(c=>c.Name=="DeploymentProfile"); profiles.SelectedIndex=2;
            var center=original.Outputs.Profiles[1].Id; Click(nodes,"Open on this node"); await Wait(()=>!ReferenceEquals(original,_engine.Project)); await Wait(()=>nodes.ReadySets==0);
            Check(_engine.Project.Layers.All(l=>l.ActiveClip is null) && !_dirty && _projectPath is null,"Activation opens stopped with a new Save As destination");
            Check(_outputSurface!.OutputProfileId==center && _engine.Project.Outputs.Profiles[1].Id==center,"Activation selects the transferred output profile by stable ID on the existing local output");
            Check(_engine.Project.Version==MixerProject.CurrentVersion && _engine.Project.Outputs.Profiles[1].Calibration==deploymentOutputs.Profiles[1].Calibration,"Deployment retains output matching in the current session schema");
            Check(LastDeploymentBackup is { } backup && File.Exists(backup),"Activation writes a prior-set backup before replacement");
            var restored=await ProjectStorage.LoadAsync(LastDeploymentBackup!,_engine.Limits);
            Check(restored.Name==original.Name && restored.Layers.All(l=>l.ActiveSlot is null) && restored.Resources.All(r=>r.Kind==SourceKind.Generator || File.Exists(r.Source)),"Prior-set backup is readable, stopped and retains original source references");
            Check(_engine.Project.Resources.Count==4 && _engine.Project.Resources.All(r=>r.Source.StartsWith(Path.Combine(NodeDeploymentCache,"Packages"),StringComparison.OrdinalIgnoreCase) && File.Exists(r.Source)),"All deployed media references resolve to validated node-owned cache files");
            nodes.Open(NodesPage.Play); SmokeClick(SmokeButton(card,"Play")); await Wait(()=>_media.FrameFor(row.Id)?.Version>0);
            var preview=await _preview.ProbeAsync(); var output=await _outputSurface.ProbeAsync();
            Check(preview.Green>230 && Math.Abs(output.Green-128)<8 && preview.Red<5 && output.Red<5,"Deployed video preserves full program preview and calibrated mapped output");
            nodes.Open(NodesPage.SendSet); _engine.Execute(new(ControlAction.PauseLayer,row.Id)); await Task.Delay(80); var nowFrame=_media.FrameFor(row.Id); var nowProject=_engine.Project;
            var packages=Path.Combine(NodeDeploymentCache,"Packages"); var before=Directory.GetDirectories(packages).ToHashSet(); await nodes.SendSet(); Check(nodes.ReadySets==1,"A subsequent deployment can be staged after activation");
            var staged=Directory.GetDirectories(packages).Single(d=>!before.Contains(d));
            var changed=Directory.GetFiles(staged,"*.frag",SearchOption.AllDirectories).Single(); await File.AppendAllTextAsync(changed,"\n// changed after readiness");
            Click(nodes,"Open on this node"); await Wait(()=>nodes.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text?.Contains("changed on this node")==true));
            Check(ReferenceEquals(nowProject,_engine.Project) && ReferenceEquals(nowFrame,_media.FrameFor(row.Id)),"Changed staged source rejects activation without disturbing live decoder");
            Click(nodes,"Discard"); await Wait(()=>nodes.ReadySets==0); Check(Directory.Exists(staged),"Discard retains completed immutable cache files for references and inspection");
            await nodes.SendSet(); Check(nodes.ReadySets==1,"Discarded transfer releases its connection slot");
            var cache=NodeDeploymentCache; var blocked=Path.Combine(directory,"deployment-backup-blocked"); Directory.CreateDirectory(blocked);
            await File.WriteAllTextAsync(Path.Combine(blocked,"Backups"),"Owned fixture blocks directory creation.");
            try {
                NodeDeploymentCache=blocked; Click(nodes,"Open on this node"); await Wait(()=>nodes.ReadySets==0);
                Check(ReferenceEquals(nowProject,_engine.Project) && ReferenceEquals(nowFrame,_media.FrameFor(row.Id)),"Backup storage failure aborts activation and preserves current playback");
            } finally { NodeDeploymentCache=cache; }
            SmokeClick(SmokeCommand(card.Commands(),"Disconnect")); await Wait(()=>!_nodeServer!.ControllerConnected);
            Check(ReferenceEquals(nowFrame,_media.FrameFor(row.Id)),"Disconnect after deployment never stops current playback");
        } finally { nodes.Close(); await StopNodeHost(); NodeDeploymentCache=oldCache; _engine.StopAll(); }
        checks["Deployment limitations"]="Loopback TLS and generated media only. No physical LAN throughput, remote frame synchronization, automatic replay/resume, delta transfer or shader/media full-decode readiness claim.";
    }
}
