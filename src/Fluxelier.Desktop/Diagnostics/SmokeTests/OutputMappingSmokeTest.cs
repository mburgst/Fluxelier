using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Fluxelier.Core;
using Fluxelier.Desktop.Rendering;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyOutputMapping(Dictionary<string,object> checks,string directory,bool verifyEditor=true)
    {
        void Check(bool ok,string name,string? detail=null) {
            if(!ok)throw new IOException("Output mapping: "+name+(detail is null ? "" : " ("+detail+")"));
            checks[name]=true;
        }
        void Click(Button b)=>b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        async Task Capture(Window w,string name) {
            await Task.Delay(100); using var bitmap=new RenderTargetBitmap(new PixelSize((int)w.Bounds.Width,(int)w.Bounds.Height),new Vector(96,96));
            bitmap.Render(w); bitmap.Save(Path.Combine(directory,name),PngBitmapEncoderOptions.Default); checks[name]=name;
        }
        var path=Path.Combine(directory,"output-gradient.frag");
        await File.WriteAllTextAsync(path,"void mainImage(out vec4 c,in vec2 p) { vec2 uv=p/iResolution.xy; c=vec4(uv.x,1.-uv.y,0.,1.); }");
        var e=new MixerEngine(); var l=e.Project.Layers[0]; e.SetClip(l.Id,0,MediaImport.FromFile(path)); e.Execute(new(ControlAction.LaunchClip,l.Id));
        await using var media=new MediaPool();
        var p=new OutputProfile { Width=320,Height=180 }; var q=new OutputProfile { Name="Right",Width=320,Height=180 };
        var config=new OutputConfiguration { Enabled=true,CanvasWidth=640,CanvasHeight=360,Profiles=[p,q] };
        e.ApplyOutputs(e.Project,e.Project.Outputs,config);
        var a=new MixerSurface(e,media,Stopwatch.StartNew()) { Width=320,Height=180,OutputProfileId=p.Id };
        var b=new MixerSurface(e,media,Stopwatch.StartNew()) { Width=640,Height=360,OutputProfileId=q.Id };
        var window=new Window { Width=1000,Height=410,Content=Ui.Row(a,b) }; window.Show(this);
        async Task Pixel(MixerSurface surface,double x,double y,double r,double g,double blue,string name) {
            var sample=ReferenceEquals(surface,_preview) ? await ProbeProgramPicture(surface,x,y) : await surface.ProbeAtAsync(x,y);
            Check(surface.RenderError is null && Math.Abs(sample.Red-r*255)<5 && Math.Abs(sample.Green-g*255)<5 && Math.Abs(sample.Blue-blue*255)<5,name);
        }
        void Profile(OutputProfile profile) { config=config with { Profiles=config.Profiles.SetItem(profile.Id==p.Id ? 0 : 1,profile) }; Check(e.ApplyOutputs(e.Project,e.Project.Outputs,config),"Output profile applies atomically"); }
        try {
            await Pixel(a,.25,.25,.25,.25,0,"Mapped canvas keeps top-left source orientation");
            await Pixel(b,.75,.75,.75,.75,0,"Independent GL contexts sample the same logical canvas");
            Check(a.CompositionPixels==(640,360) && b.CompositionPixels==(640,360),"Output composition resolution is independent of window size");
            var identity = await a.CaptureOutputAsync(160, 90, CancellationToken.None);
            Profile(p=p with { Slices=[p.Slices[0], new()] });
            var mappedIdentity = await a.CaptureOutputAsync(160, 90, CancellationToken.None);
            Check(identity.Rgb.Zip(mappedIdentity.Rgb).All(pair => Math.Abs(pair.First - pair.Second) <= 1),
                "The unwarped fast path and general mapping produce the same presentation pixels");
            Profile(p=p with { Slices=[p.Slices[0]] });
            Profile(p=p with { Slices=[p.Slices[0] with { Source=new(.5,.25,.5,.5) }] });
            await Pixel(a,.5,.5,.75,.5,0,"Source crop maps the requested canvas region"); await Pixel(b,.5,.5,.5,.5,0,"Changing one profile leaves the other output geometry unchanged");
            Profile(p=p with { Slices=[p.Slices[0] with { Source=new(),QuarterTurns=1 }] });
            await Pixel(a,.25,.75,.75,.75,0,"Slice rotation is clockwise in top-left coordinates");
            Profile(p=p with { Slices=[p.Slices[0] with { QuarterTurns=0,FlipX=true,FlipY=true }] });
            await Pixel(a,.25,.75,.75,.25,0,"Slice flips preserve vertical source orientation");
            var trapezoid=new OutputQuad { TopLeft=new(.4,0),TopRight=new(.6,0) };
            Profile(p=p with { Slices=[p.Slices[0] with { FlipX=false,FlipY=false,Destination=trapezoid }] });
            await Pixel(a,.5,1d/6,.5,.5,0,"Projective warp matches independently derived perspective midpoint");
            await Pixel(a,.1,.1,0,0,0,"Pixels outside a warped slice are black");
            var inset=new OutputQuad { TopLeft=new(.25,.25),TopRight=new(.75,.25),BottomRight=new(.75,.75),BottomLeft=new(.25,.75) };
            Profile(p=p with { Slices=[new() { Source=new(0,0,.2,.2) },new() { Source=new(.8,.8,.2,.2),Destination=inset }] });
            await Pixel(a,.5,.5,.9,.9,0,"Later slices cover earlier slices in declared order");
            var offCenter = inset with { TopLeft=new(.25,.08), TopRight=new(.75,.08), BottomRight=new(.75,.47), BottomLeft=new(.25,.47) };
            Profile(p=p with { Slices=[p.Slices[0],p.Slices[1] with { Destination=offCenter }] });
            await Pixel(a,.5,.275,.9,.9,0,"An off-center slice is clipped in upright profile coordinates");
            await Pixel(a,.5,.75,.1,.15,0,"Scissoring keeps the previous slice outside the off-center quad");
            Profile(p=p with { Slices=[p.Slices[1],p.Slices[0]] });
            await Pixel(a,.5,.275,.1,.055,0,"A following full-width slice is not clipped by the previous slice");
            Profile(p=p with { Slices=[p.Slices[1],p.Slices[0]] });
            Profile(p=p with { Slices=[p.Slices[1] with { Enabled=false },p.Slices[0]] });
            await Pixel(a,.5,.5,.1,.1,0,"Disabled slices are skipped");
            Profile(p=p with { Slices=[new()] });
            var fx=e.AddEffect(new(EffectScope.Master),EffectKind.Invert)!;
            await Pixel(a,.25,.25,.75,.75,1,"Master effect runs before output mapping"); e.RemoveEffect(new(EffectScope.Master),fx.Id);
            var bluePath=Path.Combine(directory,"output-blue.frag"); await File.WriteAllTextAsync(bluePath,"void mainImage(out vec4 c,in vec2 p) { c=vec4(0.,0.,1.,1.); }");
            var top=e.Project.Layers[1]; e.SetClip(top.Id,0,MediaImport.FromFile(bluePath)); e.Execute(new(ControlAction.LaunchClip,top.Id));
            Profile(p=p with { UseSelectedLayers=true,LayerIds=[l.Id] }); Profile(q=q with { UseSelectedLayers=true,LayerIds=[top.Id] });
            await Pixel(a,.5,.5,.5,.5,0,"First profile selects stable lower layer ID"); await Pixel(b,.5,.5,0,0,1,"Second profile selects independent upper layer content");
            OutputSlice Band(double left, double right, OutputSliceSource input, Guid? id = null) => new()
            {
                Input = input, InputId = id,
                Destination = new() { TopLeft = new(left, 0), BottomLeft = new(left, 1), TopRight = new(right, 0), BottomRight = new(right, 1) }
            };
            var lower = Band(0, 1, OutputSliceSource.Layer, l.Id);
            var program = Band(.25, 1, OutputSliceSource.Program);
            var insetLower = Band(.5, .75, OutputSliceSource.Layer, l.Id);
            var mapped = p with { Slices = [lower, program, insetLower] };
            Profile(mapped);
            await Pixel(a, .125, .25, .125, .25, 0, "A slice can select a single layer");
            await Pixel(a, .375, .25, 0, 0, 1, "Program overrides the profile selection in the middle pass");
            await Pixel(a, .625, .25, .5, .25, 0, "Repeating a source above another preserves overlap order");
            var monitor = await a.CaptureOutputAsync(160, 90, CancellationToken.None);
            int Channel(int x, int channel) => monitor.Rgb[(22 * 160 + x) * 3 + channel];
            Check(Channel(20, 1) is > 55 and < 75 && Channel(60, 2) > 250 &&
                Channel(100, 0) is > 115 and < 140 && Channel(140, 2) > 250,
                "The monitor samples all passes once with upright orientation");
            e.Execute(new(ControlAction.MasterOpacity), .5);
            await Pixel(a, .375, .25, 0, 0, .5, "Split projection applies master exactly once");
            e.Execute(new(ControlAction.Blackout));
            await Pixel(a, .625, .25, 0, 0, 0, "Blackout covers every slice input");
            e.Execute(new(ControlAction.Blackout));
            e.Execute(new(ControlAction.MasterOpacity), 1);
            var stage = e.CreateLayerGroup("Stage")!;
            var nested = e.CreateLayerGroup("Backdrop", stage.Id, top.Id)!;
            var group = Band(.5, 1, OutputSliceSource.Group, stage.Id);
            Profile(p with { Slices = [Band(0, .5, OutputSliceSource.Profile), group] });
            var freeze = e.AddEffect(new(EffectScope.Master), EffectKind.Freeze)!;
            await Pixel(a, .25, .25, .5, .25, 0, "The profile input keeps its selected layer with master history");
            await Pixel(a, .75, .25, 0, 0, 1, "Group input includes nested members under independent master history");
            Check(a.ResidentTemporalTargets == 2, "Two slice inputs have independent Freeze targets");
            e.RemoveEffect(new(EffectScope.Master), freeze.Id);
            e.AssignLayerGroup(top.Id, null);
            await Pixel(a, .75, .25, 0, 0, 0, "Removing a member updates the corresponding slice immediately");
            Check(a.ResidentTemporalTargets == 0, "Unused routed histories retire together");
            e.AssignLayerGroup(l.Id, nested.Id);
            await Pixel(a, .75, .25, .5, .25, 0, "Group input follows new nested members without remapping");
            e.DissolveLayerGroup(stage.Id);
            var invert = e.AddEffect(new(EffectScope.Master), EffectKind.Invert)!;
            await Pixel(a, .75, .25, 0, 0, 0, "Missing group stays black under master Invert");
            e.RemoveEffect(new(EffectScope.Master), invert.Id);
            Profile(p with { Slices = [lower with { InputId = top.Id }] });
            await Pixel(a, .5, .5, 0, 0, 1, "A full-screen slice can override a selected profile");
            Profile(p=p with { LayerIds=[Guid.NewGuid()] }); await Pixel(a,.5,.5,0,0,0,"Missing layer IDs never fall back to another layer");
            a.TestPattern=OutputTestPattern.ColorBars; await Pixel(a,.42,.5,0,1,0,"Calibration bars are evaluated in canvas coordinates");
            e.Execute(new(ControlAction.MasterOpacity),.5); await Pixel(a,.42,.5,0,.5,0,"Calibration respects master opacity");
            e.Execute(new(ControlAction.Blackout)); await Pixel(a,.42,.5,0,0,0,"Blackout is final over calibration"); await Pixel(b,.5,.5,0,0,0,"Blackout affects all local profiles"); e.Execute(new(ControlAction.Blackout));
            a.OutputProfileId=Guid.NewGuid(); Check((await a.ProbeAsync()).Brightness<.1 && a.RenderError?.Contains("missing")==true,"Deleted profile stays black with explicit error"); a.OutputProfileId=p.Id;
            a.TestPattern=OutputTestPattern.Off; a.RenderPixelLimit=160*90; await a.ProbeAsync(); Check(a.CompositionPixels==(160,90) && b.CompositionPixels==(640,360),"Bounded preview resolution does not resize another context");
        } finally { e.StopAll(); window.Close(); }

        if (!verifyEditor) return;
        // Exercise the real editor and output lifecycle against a paused native decoder.
        var fixture=new MixerEngine(); var row=fixture.Project.Layers[0]; fixture.SetClip(row.Id,0,new() { Name="Held green",Kind=SourceKind.Video,Source=Path.Combine(directory,"clip-ranges.mkv"),Playback=new(1,2) });
        _engine.Load(fixture.Project); Select(row.Id,0,true);
        for(var i=0;i<300 && (_media.FrameFor(row.Id)?.Version ?? 0)==0;i++)await Task.Delay(20);
        _engine.Execute(new(ControlAction.PauseLayer,row.Id)); await Task.Delay(80); var frame=_media.FrameFor(row.Id); var revision=row.PlaybackRevision;
        var opacity = new ControlTarget(ControlAction.LayerOpacity,row.Id);
        _engine.Execute(opacity,.6);
        await Pixel(_preview,.5,.5,0,.6,0,"First video layer composites directly over black at partial opacity");
        _engine.Execute(opacity,1);

        var clipEffects = new EffectAddress(EffectScope.Clip,row.Id,row.ActiveClip!.Id);
        var vignette = _engine.AddEffect(clipEffects,EffectKind.Vignette)!;
        vignette.Amount = 1;
        foreach (var (key,value) in new[] { ("centerX",.25),("centerY",.7),("radius",.12),("feather",.2) })
            _engine.EditEffect(new(ControlAction.EffectParameter,EffectId:vignette.Id,ParameterKey:key),value);
        await Pixel(_preview,.25,.7,0,1,0,"Vignette preserves the shifted center within its radius in the fused video pass");
        await Pixel(_preview,.75,.3,0,0,0,"Vignette darkens the opposite side of the shifted center");
        var feathered = await ProbeProgramPicture(_preview,.47,.7);
        Check(feathered.Green is > 105 and < 145,"Vignette feathers across the transition from center to edge",
            $"green at transition: {feathered.Green:F1}");
        var extra = _engine.AddEffect(clipEffects,EffectKind.Brightness)!;
        extra.Amount = .5;
        await Pixel(_preview,.47,.7,0,feathered.Green/255,0,"Fused and general render paths agree on Vignette parameters");
        _engine.RemoveEffect(clipEffects,extra.Id);
        _engine.RemoveEffect(clipEffects,vignette.Id);
        _engine.ClearHistory();
        OpenOutputMapping(); var editor=_outputEditor!; var draft=OutputConfiguration.ThreeScreens() with { CanvasWidth=640,CanvasHeight=360 };
        editor.SetDraft(draft); Check(editor.Warp.MoveCorner(0,new(.12,.08)),"Warp pad accepts valid corner drag");
        Check((await editor.Preview.ProbeAsync()).Brightness>1,"Mapping editor renders its actual bounded GL preview");
        Check(!editor.Warp.MoveCorner(0,new(.99,.99)),"Warp pad rejects a folded corner drag");
        Check(!_engine.Project.Outputs.Enabled && ReferenceEquals(frame,_media.FrameFor(row.Id)),"Draft preview leaves session and live decoder untouched");
        await VerifyCompactOutputMappingLayout(editor, checks, directory);
        await Capture(editor,"output-mapping-editor.png"); editor.Width=1000; editor.Height=720; await Capture(editor,"output-mapping-compact.png");
        Check(editor.ApplyButton.TranslatePoint(new Point(0,editor.ApplyButton.Bounds.Height),editor)!.Value.Y<editor.Bounds.Height-10,"Compact output editor keeps Apply in its fixed footer");
        editor.Tabs.SelectedIndex=1; await Capture(editor,"output-mapping-layers.png"); editor.Tabs.SelectedIndex=2; await Capture(editor,"output-mapping-displays.png");
        editor.Tabs.SelectedIndex=3; editor.EdgeWidths[1].Value=20; editor.ColorGains[0].Value=80; editor.BlendGamma.Value=2.2m; editor.ColorGamma.Value=1.1m;
        editor.SliceFit.SelectedIndex=(int)OutputFit.Fit;
        Check(editor.Draft.Profiles[0].Calibration.Right==.2 && editor.Draft.Profiles[0].Calibration.Red==.8 && editor.Draft.Profiles[0].Slices[0].Fit==OutputFit.Fit,"Screen matching controls edit the selected profile draft");
        Check(!_engine.Project.Outputs.Enabled && ReferenceEquals(frame,_media.FrameFor(row.Id)),"Screen matching draft preserves paused native playback");
        editor.Width=1180; editor.Height=900; await Capture(editor,"output-screen-matching.png");
        editor.Width=1000; editor.Height=720; await Capture(editor,"output-screen-matching-compact.png");
        var calibrationScroll=((TabItem)editor.Tabs.Items[3]!).Content as ScrollViewer;
        calibrationScroll!.Offset=new Vector(0,10000); await Capture(editor,"output-screen-matching-color.png");
        Click(editor.ApplyButton); Check(_engine.Project.Outputs.Enabled && _engine.UndoCount==1,"Editor applies canvas profiles and warp with one undo step");
        Check(ReferenceEquals(frame,_media.FrameFor(row.Id)) && row.Paused && row.PlaybackRevision==revision,"Output edits preserve paused native decoder identity");
        Check(_engine.Project.Outputs.Profiles[0].Calibration.BlendGamma==2.2 && _engine.Project.Outputs.Profiles[0].Slices[0].Fit==OutputFit.Fit,"Applied matching and framing settings are stored with the profile");
        _engine.Undo(); Check(!_engine.Project.Outputs.Enabled && ReferenceEquals(frame,_media.FrameFor(row.Id)) && !editor.ApplyButton.IsEnabled,"Output undo preserves playback and rejects stale editor draft");
        editor.Close(); _engine.Redo(); OpenOutputMapping(); editor=_outputEditor!;
        Check(ReferenceEquals(editor.Draft,_engine.Project.Outputs),"Displaying fractional canvas thirds is not a new draft edit");
        for(var i=0;i<3;i++)Check(ShowProfileOutput(draft.Profiles[i].Id,0,false).Contains("on display"),"Open local profile "+i);
        Check(_additionalOutputs.Count==2,"Three profiles have independent output windows");
        Check(ReferenceEquals(_outputSurface!.MediaSharing,_outputMediaSharing) &&
            _additionalOutputs.Values.All(output=>ReferenceEquals(output.Surface.MediaSharing,_outputMediaSharing)) &&
            _preview.MediaSharing is null,"Regular output windows use one sharing group and Program owns its own upload path");
        var firstId=draft.Profiles[0].Id; SetOutputPattern(firstId,OutputTestPattern.Grid);
        Check(_outputSurface!.TestPattern==OutputTestPattern.Grid,"Calibration is scoped to its open profile");
        // Trigger the UI action so closing the editor owns the test-pattern cleanup.
        editor.Tabs.SelectedIndex=2; await Task.Delay(100);
        Click(editor.GetVisualDescendants().OfType<Button>().Single(x=>x.Content as string=="Grid on output")); editor.Close();
        Check(_outputSurface.TestPattern==OutputTestPattern.Off,"Closing mapping editor turns off its calibration pattern");
        var primarySurface=_outputSurface;
        var secondarySurface=_additionalOutputs[draft.Profiles[1].Id].Surface;
        await Pixel(secondarySurface,.5,.5,0,1,0,"Mapped output shows the paused video before the primary closes");
        _outputWindow!.Close();
        await Pixel(secondarySurface,.5,.5,0,1,0,"Mapped output keeps rendering when the primary closes");
        Check(ShowProfileOutput(firstId,0,false).Contains("on display") && _outputSurface is { } reopened &&
            !ReferenceEquals(primarySurface,reopened) && ReferenceEquals(reopened.MediaSharing,_outputMediaSharing) &&
            ReferenceEquals(_media.FrameFor(row.Id),frame) && row.PlaybackRevision==revision,
            "Reopening the primary joins the existing output group and preserves the paused decoder");
        await Pixel(_outputSurface!,.5,.5,0,1,0,"Reopened primary shows the current paused video");
        var fourth=new OutputProfile { Name="Fourth" }; var fifth=new OutputProfile { Name="Fifth" };
        var expanded=_engine.Project.Outputs with { Profiles=_engine.Project.Outputs.Profiles.Add(fourth).Add(fifth) };
        _engine.ApplyOutputs(_engine.Project,_engine.Project.Outputs,expanded);
        Check(ShowProfileOutput(fourth.Id,0,false).Contains("on display") && _additionalOutputs.Count==3,"Fourth local profile opens within the window budget");
        Check(ShowProfileOutput(fifth.Id,0,false).Contains("At most four") && _additionalOutputs.Count==3,"Fifth output is rejected without disturbing existing windows");
        OpenOutputMapping(); editor=_outputEditor!; editor.SetDraft(editor.Draft with { CanvasWidth=800 }); editor.Close();
        Check(_engine.Project.Outputs.CanvasWidth==640,"Closing discards unapplied output draft");
        OpenOutputMapping(); editor=_outputEditor!; await Task.Delay(100);
        Click(editor.GetVisualDescendants().OfType<Button>().Single(x=>x.Content as string=="Copy"));
        var copied=editor.Draft.Profiles.Last();
        Check(copied.Id!=expanded.Profiles[0].Id && copied.Slices[0].Id!=expanded.Profiles[0].Slices[0].Id && copied.Slices[0].Destination==expanded.Profiles[0].Slices[0].Destination,"Profile copy keeps geometry with independent profile and slice IDs");
        _engine.Load(new MixerEngine().Project);
        Check(_additionalOutputs.Count==0 && _outputSurface.OutputProfileId is null && !editor.ApplyButton.IsEnabled && !editor.Preview.IsVisible,"Project replacement clears local assignments and invalidates draft"); editor.Close();
        await VerifyLayerGroupRouting(checks, directory);
        checks["Output mapping limitations"]="Generated fixtures on one GPU; no physical multiscreen alignment, projector calibration, cross-node synchronization or 4K throughput claim.";
    }

    private async Task VerifyLayerGroupRouting(Dictionary<string,object> checks, string directory)
    {
        void Check(bool success, string name)
        {
            if (!success) throw new IOException("Layer routing: " + name);
            checks[name] = true;
        }

        var project = _engine.Project;
        var original = project.Outputs;
        var first = project.Layers[0].Id;
        var third = project.Layers[2].Id;
        var stage = _engine.CreateLayerGroup("Stage", firstLayer: first)!;
        var titles = _engine.CreateLayerGroup("Titles", stage.Id, third)!;
        _engine.CreateLayerGroup("Empty");
        OpenOutputMapping();
        var editor = _outputEditor!;
        try
        {
            editor.Width = 1100;
            editor.Height = 720;
            var pair = OutputConfiguration.OverlappingPair();
            var screen = pair.Profiles[0] with { Slices = pair.Profiles[0].Slices.Add(new OutputSlice()) };
            editor.SetDraft(pair with { Profiles = pair.Profiles.SetItem(0, screen) });
            editor.Tabs.SelectedIndex = 1;
            ComboBox? Picker() => editor.GetVisualDescendants().OfType<ComboBox>()
                .SingleOrDefault(control => AutomationProperties.GetName(control) == "Layer group for routing");
            await AwaitGroupLayout(() => editor.Bounds is { Width: 1100, Height: 720 } && Picker() is { Bounds.Height: >= 40 },
                "the compact routing tab");
            var picker = Picker()!;
            var copy = SmokeButton(editor, "Use group layers");
            var before = editor.Draft;
            Check(picker.Focus(NavigationMethod.Tab) && !copy.IsEnabled, "Routing waits for an explicit group choice");
            picker.SelectedIndex = 0;
            Check(copy.IsEnabled && copy.Focus(NavigationMethod.Tab) && FitsIn(copy, editor) && FitsIn(editor.ApplyButton, editor) &&
                ReferenceEquals(before, editor.Draft), "Keyboard group selection keeps the draft intact and Apply in reach at 1100 by 720");
            SmokeClick(copy);
            var routed = editor.Draft;
            var profile = routed.Profiles[0];
            Check(profile.UseSelectedLayers && profile.LayerIds.SequenceEqual(new[] { first, third }) &&
                profile.Slices.SequenceEqual(screen.Slices) && routed.Profiles[1] == before.Profiles[1] &&
                ReferenceEquals(project.Outputs, original), "Group routing copies nested layers to one profile draft and retains both slices");
            await SmokeCapture(editor, Path.Combine(directory, "output-group-routing-1100.png"));
            checks["output-group-routing-1100.png"] = "output-group-routing-1100.png";
            picker.SelectedIndex = 2;
            SmokeClick(copy);
            Check(!copy.IsEnabled && ReferenceEquals(editor.Draft, routed), "An empty group cannot broaden a route to all layers");
            picker.SelectedIndex = 1;
            Check(_engine.DissolveLayerGroup(titles.Id), "The selected group can be dissolved outside the mapping editor");
            SmokeClick(copy);
            Check(!copy.IsEnabled && ReferenceEquals(editor.Draft, routed), "A stale group leaves the copied layer IDs intact");
            Check(_engine.AssignLayerGroup(third, null), "The source group membership changes independently");
            var edits = _engine.UndoCount;
            SmokeClick(editor.ApplyButton);
            Check(project.Outputs.Profiles[0].LayerIds.SequenceEqual(new[] { first, third }) && _engine.UndoCount == edits + 1,
                "Applying routing stores the copied IDs as one edit without following later membership changes");
            _engine.Undo();
            Check(ReferenceEquals(project.Outputs, original), "Undo restores the original output routing");
        }
        finally
        {
            editor.Close();
            _engine.Load(new MixerEngine().Project);
        }
    }
}
