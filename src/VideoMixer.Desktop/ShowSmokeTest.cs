using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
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
    private async Task VerifyShowControls(Dictionary<string,object> checks,string directory)
    {
        void Check(bool ok,string name) { if(!ok)throw new IOException("Show controls: "+name); checks[name]=true; }
        async Task Wait(Func<bool> ready) { for(var i=0;i<400 && !ready();i++)await Task.Delay(20); if(!ready())throw new IOException("Show controls timed out."); }
        void Click(Button button)=>button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        async Task Capture(Window window,string name) { await Task.Delay(100); using var bitmap=new RenderTargetBitmap(new PixelSize((int)window.Bounds.Width,(int)window.Bounds.Height),new Vector(96,96)); bitmap.Render(window); bitmap.Save(Path.Combine(directory,name),PngBitmapEncoderOptions.Default); checks[name]=name; }
        async Task<ClipDefinition> Shader(string name,string rgba) {
            var path=Path.Combine(directory,"show-"+name+".frag"); await File.WriteAllTextAsync(path,"void mainImage(out vec4 c,in vec2 p) { c=vec4("+rgba+"); }");
            return new() { Name=name,Kind=SourceKind.Shader,Source=path };
        }
        var time=new BeatTestClock(); var e=new MixerEngine(new(8,8),time); await using var media=new MediaPool();
        e.Changed+=kind=> { if(kind is ChangeKind.Playback or ChangeKind.Structure or ChangeKind.PlaybackCompleted)media.Synchronize(e.Project); };
        var a=new MixerSurface(e,media,Stopwatch.StartNew()) { Width=320,Height=180 }; var b=new MixerSurface(e,media,Stopwatch.StartNew()) { Width=640,Height=360 };
        var output=new Window { Width=1000,Height=410,Content=Ui.Row(a,b) }; output.Show(this);
        async Task Color(double r,double g,double blue,string label) {
            foreach(var (surface,name) in new[] {(a,"preview"),(b,"output")}) { var p=await surface.ProbeAsync(); Check(surface.RenderError is null && Math.Abs(p.Red-r*255)<3 && Math.Abs(p.Green-g*255)<3 && Math.Abs(p.Blue-blue*255)<3,
                label+" · "+name); }
        }
        try {
            var l=e.Project.Layers[0]; e.SetClip(l.Id,0,await Shader("red","1.,0.,0.,1.")); e.SetClip(l.Id,1,await Shader("blue","0.,0.,1.,1."));
            e.Execute(new(ControlAction.LaunchClip,l.Id)); await Color(1,0,0,"Default Cut keeps existing pixel behavior");
            e.SetLayerTransition(l.Id,2); e.Execute(new(ControlAction.LaunchClip,l.Id,1)); await Color(1,0,0,"Fade begins at the outgoing image");
            time.Seconds=1; await Color(.5,0,.5,"Fade midpoint is a linear premultiplied blend");
            var allocations=a.ShowTargetAllocationCount; await a.ProbeAsync(); Check(a.ShowTargetAllocationCount==allocations && a.ResidentShowTargets==3 && b.ResidentShowTargets==3,"Show scratch targets are context local and reused");
            time.Seconds=2; e.AdvanceShow(); await Color(0,0,1,"Fade ends at the incoming image"); Check(a.ResidentShowTargets==0 && b.ResidentShowTargets==0,"Inactive fade scratch targets are released");
            e.Execute(new(ControlAction.LaunchClip,l.Id,0)); time.Seconds=2.5; e.Execute(new(ControlAction.LaunchClip,l.Id,1)); await Color(1,0,0,"Interrupted fade retains only the most recently launched outgoing clip");
            e.StopAll(); Check(l.Transition is null,"Stop cancels outgoing transition state"); await Color(0,0,0,"Stop clears both transition surfaces");
            e.SetLayerTransition(l.Id,0); var second=e.Project.Layers[1]; var overlay=e.Project.Layers[2];
            e.SetClip(second.Id,0,await Shader("B","0.,0.,1.,1.")); e.SetLayerGroup(l.Id,e.Project.Show.A.Id); e.SetLayerGroup(second.Id,e.Project.Show.B.Id);
            e.Execute(new(ControlAction.LaunchClip,l.Id)); e.Execute(new(ControlAction.LaunchClip,second.Id)); e.SetCrossfadeEnabled(true);
            e.Execute(new(ControlAction.Crossfade),0); await Color(1,0,0,"A group endpoint");
            e.Execute(new(ControlAction.Crossfade),.5); await Color(.5,0,.5,"A/B midpoint composites whole groups");
            e.Execute(new(ControlAction.Crossfade),1); await Color(0,0,1,"B group endpoint");
            e.SetClip(overlay.Id,0,await Shader("overlay","0.,1.,0.,.5")); e.Execute(new(ControlAction.LaunchClip,overlay.Id)); e.Execute(new(ControlAction.Crossfade),.5);
            await Color(.25,.5,.25,"Outside alpha layer remains above the A/B mix");
            var fx=e.AddEffect(new(EffectScope.Master),EffectKind.Brightness)!; fx.Amount=.25; await Color(.125,.25,.125,"Master effects apply after A/B and outside layers");
            e.Execute(new(ControlAction.MasterOpacity),.5); await Color(.0625,.125,.0625,"Master gain remains final");
            e.Execute(new(ControlAction.Blackout)); await Color(0,0,0,"Blackout remains final during A/B"); e.Execute(new(ControlAction.Blackout));
            e.RemoveEffect(new(EffectScope.Master),fx.Id); e.Execute(new(ControlAction.MasterOpacity),1);

            var groupA = new EffectAddress(EffectScope.Group, GroupId: e.Project.Show.A.Id);
            var groupB = new EffectAddress(EffectScope.Group, GroupId: e.Project.Show.B.Id);
            e.SetLayerGroup(overlay.Id, groupA.GroupId);
            e.AddEffect(groupA, EffectKind.Threshold)!.Amount = .4;
            e.AddEffect(groupB, EffectKind.Brightness)!.Amount = .25;
            e.Execute(new(ControlAction.Crossfade), 0);
            await Color(1, 1, 1, "Group A Threshold sees the red and green layers already composited");
            e.Execute(new(ControlAction.Crossfade), 1);
            await Color(0, 0, .5, "Group B applies its own Brightness independently");
            e.Execute(new(ControlAction.Crossfade), .5);
            await Color(.5, .5, .75, "Crossfader mixes the two processed groups");
            e.SetChainEnabled(groupA, false);
            await Color(.25, .25, .25, "Bypassing Group A leaves the B chain and the crossfader active");
            e.SetChainEnabled(groupA, true);
            var outside = e.Project.Layers[3];
            e.SetClip(outside.Id, 0, await Shader("group-fx-outside", "0.,1.,0.,.5"));
            e.Execute(new(ControlAction.LaunchClip, outside.Id));
            await Color(.25, .75, .375, "Outside layer mixes above both processed groups");
            var master = e.AddEffect(new(EffectScope.Master), EffectKind.Brightness)!;
            master.Amount = .25;
            await Color(.125, .375, .1875, "Master effects process the group mix and Outside layer together");
            e.Execute(new(ControlAction.Blackout));
            await Color(0, 0, 0, "Blackout overrides all group effects");
            e.Execute(new(ControlAction.Blackout));
            e.RemoveEffect(new(EffectScope.Master), master.Id);
            e.Execute(new(ControlAction.StopLayer, outside.Id));
            Check(a.ResidentShowTargets == 3 && b.ResidentShowTargets == 3, "A/B chains reuse the three existing show targets on both surfaces");

            e.ReplaceEffects(groupA, [EffectCatalog.Create(EffectKind.Freeze)]);
            e.Execute(new(ControlAction.Crossfade), 0);
            await Color(.5, .5, 0, "Group Freeze holds the first composite");
            e.Execute(new(ControlAction.LayerOpacity, overlay.Id), .5);
            await Color(.5, .5, 0, "Moving a live member fader preserves the held group frame");
            e.SetLayerGroup(overlay.Id, groupB.GroupId);
            await Color(1, 0, 0, "Group routing changes reset group history on both surfaces");
            e.Execute(new(ControlAction.StopLayer, l.Id));
            await Color(0, 0, 0, "An empty group releases the held frame and outputs transparency");
            Check(a.ResidentTemporalTargets == 0 && b.ResidentTemporalTargets == 0, "Empty group retires both group histories");
            e.Execute(new(ControlAction.LaunchClip, l.Id));
            e.Execute(new(ControlAction.LayerOpacity, overlay.Id), 1);
            e.SetCrossfadeEnabled(false);
            await Color(0, .5, .5, "Disabling A/B reroutes all layers directly and bypasses group effects");
            Check(a.ResidentShowTargets == 0 && b.ResidentShowTargets == 0, "Disabling A/B releases the existing show targets");
            e.ReplaceEffects(groupA, []);
            e.ReplaceEffects(groupB, []);
            e.StopAll();
            // Different per-clip blends must retain the old endpoint and the new endpoint over the same backdrop.
            e.SetClip(l.Id,0,await Shader("backdrop","0.,.4,0.,1.")); e.SetClip(second.Id,0,await Shader("half-red","1.,0.,0.,.5"));
            e.SetClip(second.Id,1,await Shader("half-blue","0.,0.,1.,.5")); e.SetClipBlend(second.Id,second.Clips[1]!.Id,BlendMode.Add);
            e.Execute(new(ControlAction.LayerOpacity,second.Id),.5); e.Execute(new(ControlAction.LaunchClip,l.Id)); e.Execute(new(ControlAction.LaunchClip,second.Id));
            e.SetLayerTransition(second.Id,2); e.Execute(new(ControlAction.LaunchClip,second.Id,1)); await Color(.25,.3,0,"Fade retains outgoing alpha and Normal blend");
            time.Seconds=3.5; await Color(.125,.35,.125,"Fade mixes distinct blend modes over unchanged backdrop");
            time.Seconds=4.5; e.AdvanceShow(); await Color(0,.4,.25,"Fade reaches incoming Add blend");
            e.StopAll(); var red=await Shader("eight-red","1.,0.,0.,1."); var next=await Shader("eight-blue","0.,0.,1.,1.");
            foreach(var row in e.Project.Layers) {
                e.SetClip(row.Id,0,red with { Id=Guid.NewGuid() }); e.SetClip(row.Id,1,next with { Id=Guid.NewGuid() });
                e.SetLayerTransition(row.Id,2); e.Execute(new(ControlAction.LayerOpacity,row.Id),1);
            }
            e.LaunchColumn(0); e.LaunchColumn(1); time.Seconds=5.5; await Color(.5,0,.5,"Eight simultaneous fades share bounded scratch targets on both surfaces");
            Check(a.ResidentShowTargets==3 && b.ResidentShowTargets==3,"Eight layer fades need only three additional targets per context");
            time.Seconds=6.5; e.AdvanceShow(); await Color(0,0,1,"Eight simultaneous fades finish without stale outgoing pixels");

            e.StopAll();
            e.SetResolution(MediaResolution.Preview360);
            e.ApplyOutputs(e.Project, e.Project.Outputs, new OutputConfiguration { Enabled = true, CanvasWidth = 640, CanvasHeight = 360 });
            var ranges = Path.Combine(directory, "clip-ranges.mkv");
            e.SetLayerGroup(l.Id, null);
            e.SetLayerGroup(second.Id, null);
            e.SetClip(second.Id, 0, new() { Name = "Green fade input", Kind = SourceKind.Video, Source = ranges, Playback = new(1, 2, ClipPlayMode.OnceHold) });
            e.SetClip(second.Id, 1, new() { Name = "Blue fade input", Kind = SourceKind.Video, Source = ranges, Playback = new(2, 3, ClipPlayMode.OnceHold) });
            e.Execute(new(ControlAction.LayerOpacity, second.Id), .85);
            e.AddEffect(new(EffectScope.Layer, second.Id), EffectKind.Saturation)!.Amount = .7;
            e.Execute(new(ControlAction.LaunchClip, l.Id));
            e.Execute(new(ControlAction.LaunchClip, second.Id));
            await Wait(() => media.FrameFor(second.Id)?.Version > 0);
            await Task.WhenAll(a.ProbeAsync(), b.ProbeAsync());
            e.Execute(new(ControlAction.LaunchClip, second.Id, 1));
            await Wait(() => media.FrameFor(second.Id)?.Version > 0);
            media.CompletePlayback(e);
            time.Seconds += 1;
            var fastFade = await Task.WhenAll(a.CaptureOutputAsync(160, 90, default), b.CaptureOutputAsync(160, 90, default));
            Check(a.ResidentShowTargets == 0 && b.ResidentShowTargets == 0 && a.LastEffectPasses == 2 && b.LastEffectPasses == 2,
                "File-video fade runs both color stages in existing targets on both surfaces");
            e.SetCrossfadeEnabled(true); // Both inputs are Outside, so the general fade is the same reference composition.
            var generalFade = await Task.WhenAll(a.CaptureOutputAsync(160, 90, default), b.CaptureOutputAsync(160, 90, default));
            Check(fastFade.Zip(generalFade).All(pair => pair.First.Rgb.Zip(pair.Second.Rgb, (x, y) => Math.Abs(x - y)).Max() <= 2),
                "File-video dissolve matches the general blend over the same backdrop on both surfaces");
        } finally { e.StopAll(); output.Close(); }

        var fixture=new MixerEngine(); var layer=fixture.Project.Layers[0]; var path=Path.Combine(directory,"clip-ranges.mkv");
        fixture.SetClip(layer.Id,0,new() { Name="Held green",Kind=SourceKind.Video,Source=path,Playback=new(1,2) });
        fixture.SetClip(layer.Id,1,new() { Name="Next blue",Kind=SourceKind.Video,Source=path,Playback=new(2,3) });
        var alternate = new ShowCue(Guid.NewGuid(), "Alternate", "Check that selection cannot fire another armed cue.", [new(layer.Id, layer.Clips[0]!.Id)]);
        fixture.SaveCue(alternate);
        var skipped = fixture.Project.Layers[1];
        var skipPath = Path.Combine(directory, "show-skip-right.frag");
        await File.WriteAllTextAsync(skipPath, "void mainImage(out vec4 c,in vec2 p) { c=p.x>iResolution.x*.7 ? vec4(0.,.6,0.,1.) : vec4(0.); }");
        fixture.SetClip(skipped.Id, 0, new() { Name = "Keep running", Kind = SourceKind.Shader, Source = skipPath });
        fixture.Execute(new(ControlAction.LaunchClip, skipped.Id));
        fixture.AddEffect(new(EffectScope.Group, GroupId: fixture.Project.Show.A.Id), EffectKind.Threshold);
        fixture.AddEffect(new(EffectScope.Group, GroupId: fixture.Project.Show.B.Id), EffectKind.Brightness);
        _engine.Load(fixture.Project); Select(layer.Id,0,true); await Wait(()=>_media.FrameFor(layer.Id)?.Version>0);
        OpenEffectInspector(EffectScope.Clip);
        var scope = _effectRack.GetVisualDescendants().OfType<ComboBox>().Single(box => AutomationProperties.GetName(box) == "Effect chain scope");
        var chainOn = _effectRack.GetVisualDescendants().OfType<CheckBox>().Single(box => Equals(box.Content, "Chain on"));
        bool ShowsEffect(string name) => _effectRack.GetVisualDescendants().OfType<CheckBox>()
            .Any(box => AutomationProperties.GetName(box) == $"Enable {name}");
        scope.SelectedItem = "Group A";
        await Wait(() => ShowsEffect("Threshold"));
        Check(chainOn.IsChecked == true, "Effects inspector shows Group A's chain");
        chainOn.IsChecked = false;
        scope.SelectedItem = "Group B";
        await Wait(() => ShowsEffect("Brightness"));
        Check(chainOn.IsChecked == true &&
            !_engine.Project.Show.A.EffectsEnabled, "Effects inspector selects and bypasses the two group chains independently");
        scope.SelectedItem = "Clip";
        _engine.Execute(new(ControlAction.PauseLayer,layer.Id)); await Task.Delay(80);
        _engine.SetLayerTransition(layer.Id,.4); var frame=_media.FrameFor(layer.Id)!; var version=frame.Version; var revision=layer.PlaybackRevision;
        OpenShow(); var window=_showWindow!; window.SetDraft("Blue entrance",new CueClip(layer.Id,layer.Clips[1]!.Id)); await Capture(window,"show-cue-editor.png"); _engine.ClearHistory(); Click(window.SaveCueButton);
        Check(_engine.Project.Show.Cues.Length==2 && _engine.UndoCount==1,"Show UI saves a cue with one undo entry"); Click(window.PrepareButton);
        await Wait(()=>_engine.PreparedCue is { } plan && _media.IsReady(plan)); var prepared=_media.PreparedFrame(layer.Id);
        Check(ReferenceEquals(frame,_media.FrameFor(layer.Id)) && frame.Version==version && layer.PlaybackRevision==revision && layer.Paused,"Cue Prepare leaves the paused live decoder untouched");
        var cue=_engine.PreparedCue!;
        var history = _engine.UndoCount;
        var liveCount = _media.ActiveDecoderCount;
        var extraCount = _media.ExtraDecoderCount;
        var skipRevision = skipped.PlaybackRevision;
        await Wait(() => window.PreviewCueButton.IsEnabled && window.VisiblePosters.Any(c => c.Id == cue.Clips[0].Clip.Id && _thumbnails.Get(c.Id) is not null));
        await Capture(window,"show-prepared.png");
        Click(window.PreviewCueButton);
        var still = window.CuePreview ?? throw new IOException("Show controls: prepared cue still did not open.");
        var stillBlue = await still.Surface.ProbeAsync();
        var stillSkip = await still.Surface.ProbeAtAsync(.82, .5);
        Check(stillBlue.Blue > 240 && stillBlue.Green < 5 && stillSkip.Green > 140 && stillSkip.Blue < 5,
            "Cue still composites the held target frame and the skipped layer");
        Check(ReferenceEquals(cue, _engine.PreparedCue) && ReferenceEquals(prepared, _media.PreparedFrame(layer.Id)) &&
            ReferenceEquals(frame, _media.FrameFor(layer.Id)) && frame.Version == version && layer.PlaybackRevision == revision &&
            skipped.PlaybackRevision == skipRevision && _media.ActiveDecoderCount == liveCount && _media.ExtraDecoderCount == extraCount && _engine.UndoCount == history,
            "Cue still preserves both decoder identities, playback revisions, budgets and undo history");
        _engine.SelectCue(alternate.Id);
        Check(window.CuePreview is null && !window.PreviewCueButton.IsEnabled && !window.GoButton.IsEnabled,
            "Selecting another cue closes the stale still and disables preview and Go");
        Click(window.GoButton); Click(window.PreviewCueButton);
        Check(ReferenceEquals(cue, _engine.PreparedCue) && layer.PlaybackRevision == revision && window.CuePreview is null,
            "A direct click cannot preview or fire a different armed cue");
        _engine.SelectCue(cue.Cue.Id);
        Check(window.GoButton.IsEnabled && window.PreviewCueButton.IsEnabled, "Returning to the armed cue restores its controls");
        Click(window.GoButton);
        Check(ReferenceEquals(prepared,_media.FrameFor(layer.Id)) && ReferenceEquals(frame,_media.OutgoingFrameFor(layer.Id)),"Cue Go transfers the prepared decoder and retains the outgoing decoder");
        await Wait(()=>layer.Transition is null); var blue=await _preview.ProbeAsync(); var blueOutput=await _outputSurface!.ProbeAsync();
        Check(blue.Blue>240 && blue.Red<5 && blue.Green<5 && blueOutput.Blue>240,"Prepared cue reaches blue on both actual GPU surfaces");
        Check(_media.ExtraDecoderCount==0 && _engine.CurrentCueId==cue.Cue.Id,"Finished cue releases outgoing decoder and updates Now");
        window.Crossfader.Value=.4; Check(_engine.Project.Show.Crossfade==.4,"Show crossfader uses the common edit path");
        window.Width=1000; window.Height=700; await Capture(window,"show-compact.png");
        Check(window.GoButton.TranslatePoint(new Point(0,window.GoButton.Bounds.Height),window)!.Value.Y<window.Bounds.Height-30,"Compact Show window keeps Go above the fixed footer");
        var inactive=_engine.Project.Layers[1]; var future=new ClipDefinition { Name="Future",Kind=SourceKind.Generator,Source="Grid" }; _engine.SetClip(inactive.Id,0,future);
        window.SetDraft("Missing later",new CueClip(inactive.Id,future.Id)); Click(window.SaveCueButton); var missingCue=_engine.Project.Show.Cues.Last();
        _engine.SetClip(inactive.Id,0,null); window.CueName.Text="Keep reference"; Click(window.SaveCueButton);
        Check(_engine.Project.Show.Cues.Last().Clips.Single().ClipId==future.Id,"Cue editor retains missing clip references during a rename");
        Click(window.PrepareButton); Check(_engine.PreparedCue is null && layer.ActiveClip?.Id==cue.Clips[0].Clip.Id,"Missing cue preparation never replaces current playback");
        _engine.StopAll(); window.Close();
    }
}
