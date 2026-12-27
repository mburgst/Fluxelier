using System.Diagnostics;
using Avalonia;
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
    private async Task VerifyLookMorph(Dictionary<string, object> checks, string directory)
    {
        void Check(bool success, string name)
        {
            if (!success) throw new IOException("Look morph: " + name);
            checks[name] = true;
        }
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        async Task Wait(Func<bool> ready)
        {
            for (var attempt = 0; attempt < 250 && !ready(); attempt++) await Task.Delay(20);
            if (!ready()) throw new TimeoutException("The look morph did not reach the expected position.");
        }
        async Task Color(double red, string label)
        {
            var surfaces = new[] { (_preview, "preview"), (_outputSurface!, "output") };
            var pixels = await Task.WhenAll(surfaces.Select(item => item.Item1.ProbeAsync()));
            for (var index = 0; index < surfaces.Length; index++)
                Check(surfaces[index].Item1.RenderError is null && Math.Abs(pixels[index].Red - red * 255) < 3,
                    label + " · " + surfaces[index].Item2);
        }

        var source = Path.Combine(directory, "morph-color.frag");
        await File.WriteAllTextAsync(source, "void mainImage(out vec4 c,in vec2 p) { c=vec4(.4,.2,.1,1.); }");
        var fixture = new MixerEngine();
        var layer = fixture.Project.Layers[0];
        fixture.SetClip(layer.Id, 0, new() { Name = "Morph fixture", Kind = SourceKind.Shader, Source = source });
        _engine.Load(fixture.Project);
        Select(layer.Id, 0, true);
        _engine.Execute(new(ControlAction.PauseLayer, layer.Id));
        var revision = layer.PlaybackRevision;
        var clip = layer.ActiveClip;
        var brightness = _engine.AddEffect(new(EffectScope.Master), EffectKind.Brightness)!;
        var target = new ControlTarget(ControlAction.EffectParameter, EffectId: brightness.Id);
        _engine.Execute(target, .25);
        _engine.CaptureLook("Dim", [target]);
        _engine.Execute(target, .75);
        _engine.CaptureLook("Bright", [target]);

        OpenPerformance();
        var window = _performanceWindow!;
        window.Tabs.SelectedIndex = 4;
        await Wait(() => window.ArmMorphButton.IsEnabled && window.MorphStart.Bounds.Width > 0);
        Click(window.ArmMorphButton);
        Check(_engine.CurrentLookMorph?.SharedTargets == 1 && brightness.Amount == .75 && window.MorphFader.IsEnabled,
            "The Perform tab loads a pair without applying it");
        window.MorphFader.Value = .5;
        await Color(.4, "Screen fader renders the midpoint");

        _engine.SetMidiPickup(true);
        var cc = new MidiMessage("Look morph smoke fixture", MidiMessageKind.ControlChange, 0, 7, 0);
        Click(window.LearnMorphButton);
        HandleMidi(cc with { Kind = MidiMessageKind.Note, Value = 127 });
        HandleMidi(cc);
        Check(_engine.Project.MidiBindings.Single().Target.Action == ControlAction.LookMorph, "Learn waits for a MIDI CC fader");
        HandleMidi(cc);
        Check(_engine.LastMidiFeedback?.State == MidiInputState.Waiting && brightness.Amount == .5, "MIDI pickup preserves the live blend until capture");
        HandleMidi(cc with { Value = 64 });
        HandleMidi(cc with { Value = 127 });
        await Color(.6, "MIDI fader reaches look B");

        var startPad = new MidiMessage(cc.Device, MidiMessageKind.Note, 0, 8, 41);
        Click(window.LearnMorphStartButton);
        HandleMidi(cc with { Number = startPad.Number, Value = 63 });
        HandleMidi(startPad with { Value = 0 });
        HandleMidi(startPad);
        Check(_engine.Project.MidiBindings.Count == 2 && _engine.Project.MidiBindings.Any(binding =>
            binding.Target.Action == ControlAction.StartLookMorph && binding.Kind == MidiMessageKind.Note && binding.Number == startPad.Number),
            "Learn MIDI start accepts a button press and skips a low CC or Note Off");
        HandleMidi(startPad);
        Check(_engine.CurrentLookMorph?.IsRunning == false && brightness.Amount == .75, "The teaching press and held pad do not start a morph");
        HandleMidi(startPad with { Value = 0 });

        _engine.ClearHistory();
        _engine.SetTempo(120);
        Click(window.StartMorphButton);
        Check(_engine.CurrentLookMorph?.IsRunning == true && brightness.Amount == .25 && window.StopMorphButton.IsEnabled,
            "Four-beat action starts at look A and offers Stop");
        window.Close();
        await Wait(() => _engine.CurrentLookMorph is { IsRunning: true, Position: > .25 });
        Check(brightness.Amount is > .375 and < .75, "The owner timer blends while the Perform window is closed");
        await Wait(() => _engine.CurrentLookMorph is { IsRunning: false, Position: 1 });
        await Color(.6, "Automatic morph settles at look B");
        Check(_engine.UndoCount == 0 && layer.PlaybackRevision == revision && layer.Paused && ReferenceEquals(layer.ActiveClip, clip),
            "The morph preserves paused playback and skips history when starting and ending at the same value");
        _engine.StopAll();
        Check(_engine.CurrentLookMorph is null && _engine.Project.Performance.LookMorphPair is not null,
            "Stop all releases the active pair while keeping the set selection");

        OpenPerformance();
        window = _performanceWindow!;
        window.Tabs.SelectedIndex = 4;
        window.MorphStart.SelectedIndex = 1;
        window.MorphEnd.SelectedIndex = 0;
        Click(window.ArmMorphButton);
        window.MorphFader.Value = .4;
        Select(layer.Id, 0, true);
        var savedSelection = _engine.Project.Performance.LookMorphPair;
        var sessionPath = Path.Combine(directory, "morph-pair.mix.json");
        _projectPath = sessionPath;
        Check(await SaveProject(), "Save commits the selected pair in the set");

        window.MorphStart.SelectedIndex = 0;
        window.MorphEnd.SelectedIndex = 1;
        Check(await OpenSessionPath(sessionPath, Path.Combine(directory, "session-cache")), "The set reopens through the normal session loader");
        Check(_engine.Project.Performance.LookMorphPair == savedSelection && window.MorphStart.SelectedIndex == 1 &&
            window.MorphEnd.SelectedIndex == 0 && window.MorphFader.IsEnabled && Math.Abs(window.MorphFader.Value - .4) < 1e-8 &&
            _engine.CurrentLookMorph is { IsRunning: false }, "Reopening restores the saved pair, order and pickup position without automation");
        await Color(.44, "The reopened set keeps its saved intermediate image");
        window.MorphStart.SelectedIndex = 0;
        window.MorphEnd.SelectedIndex = 1;
        window.Close();
        HandleMidi(cc);
        Check(_engine.LastMidiFeedback?.State == MidiInputState.Waiting && Math.Abs(_engine.CurrentLookMorph!.Value.Position - .4) < 1e-8,
            "Reopened MIDI pickup waits at the saved mixture with Perform closed");
        HandleMidi(cc with { Value = 51 });
        HandleMidi(cc with { Value = 127 });
        await Color(.2, "The saved MIDI mapping reaches the restored look B without reselecting a pair");

        var reopenedBrightness = _engine.FindEffect(brightness.Id)!;
        HandleMidi(startPad);
        Check(_engine.LastMidiFeedback?.State == MidiInputState.Applied && _engine.CurrentLookMorph is { IsRunning: true, StartName: "Bright" } &&
            reopenedBrightness.Amount == .75, "The saved MIDI start launches from the saved look A with Perform closed");
        await Wait(() => _engine.CurrentLookMorph is { IsRunning: true, Position: > .25 });
        var current = reopenedBrightness.Amount;
        HandleMidi(startPad);
        Check(reopenedBrightness.Amount == current, "A held MIDI pad keeps the current blend running");
        await Wait(() => _engine.CurrentLookMorph is { IsRunning: false, Position: 1 });
        HandleMidi(startPad);
        Check(_engine.CurrentLookMorph?.IsRunning == false, "Holding the pad through completion never launches a second morph");
        await Color(.2, "The MIDI-triggered four-beat morph reaches the saved look B");
        HandleMidi(startPad with { Value = 0 });
        HandleMidi(startPad);
        Check(_engine.CurrentLookMorph?.IsRunning == true, "Releasing and pressing again starts a fresh morph");
        _engine.StopLookMorph();
    }

    private async Task VerifyPerformanceControls(Dictionary<string,object> checks,string directory)
    {
        void Check(bool ok,string name) { if(!ok)throw new IOException("Performance controls: "+name); checks[name]=true; }
        async Task Wait(Func<bool> ready) { for(var i=0;i<300&&!ready();i++)await Task.Delay(20); if(!ready())throw new IOException("Performance UI timed out."); }
        void Click(Button button)=>button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        async Task Capture(Window window,string file) { await Task.Delay(90); using var image=new RenderTargetBitmap(new PixelSize((int)window.Bounds.Width,(int)window.Bounds.Height),new Vector(96,96)); image.Render(window); image.Save(Path.Combine(directory,file),PngBitmapEncoderOptions.Default); checks[file]=file; }
        var time=new BeatTestClock(); var e=new MixerEngine(new(2,1),time); using var media=new MediaPool();
        var a=new MixerSurface(e,media,Stopwatch.StartNew()) { Width=320,Height=180 }; var b=new MixerSurface(e,media,Stopwatch.StartNew()) { Width=640,Height=360 };
        var output=new Window { Width=1000,Height=400,Content=Ui.Row(a,b) }; var layer=e.Project.Layers[0];
        var path=Path.Combine(directory,"performance-color.frag"); await File.WriteAllTextAsync(path,"void mainImage(out vec4 c,in vec2 p) { c=vec4(.2,.4,.6,1.); }");
        e.SetClip(layer.Id,0,new() { Name="Performance fixture",Kind=SourceKind.Shader,Source=path }); e.Execute(new(ControlAction.LaunchClip,layer.Id));
        var macro=e.Project.Performance.Macros[0]; var mt=new ControlTarget(ControlAction.MacroValue,MacroId:macro.Id);
        async Task Color(double red,double green,double blue,string name) {
            foreach(var (surface,label) in new[] {(a,"small"),(b,"large")}) { var p=await surface.ProbeAsync(); Check(surface.RenderError is null && Math.Abs(p.Red-red*255)<3 && Math.Abs(p.Green-green*255)<3 && Math.Abs(p.Blue-blue*255)<3,name+" · "+label); }
        }
        output.Show(this);
        try {
            foreach(var scope in new[] {EffectScope.Clip,EffectScope.Layer,EffectScope.Master}) {
                var address=new EffectAddress(scope,layer.Id,layer.ActiveClip!.Id); var fx=e.AddEffect(address,EffectKind.Brightness)!; var t=new ControlTarget(ControlAction.EffectParameter,EffectId:fx.Id);
                e.AssignDriver(t,macro.Id); e.Execute(mt,.25); await Color(.1,.2,.3,"Macro resolves brightness in "+scope);
                Check(fx.Amount==.5,"Authored amount stays separate in "+scope); e.ClearHistory(); e.EditEffect(t,.75); await Color(.3,.6,.9,"Manual takeover renders in "+scope);
                e.Undo(); await Color(.1,.2,.3,"Undo returns control to macro in "+scope);
                e.AssignDriver(t,lfo:new(t,From:.25,To:.5,Period:4)); time.Seconds=0; await Color(.1,.2,.3,"LFO minimum in "+scope);
                time.Seconds=1; await Color(.2,.4,.6,"LFO peak in "+scope);
                e.Execute(new(ControlAction.PauseLayer,layer.Id)); time.Seconds=0; await Color(.1,.2,.3,"LFO continues with paused source in "+scope); e.Execute(new(ControlAction.PauseLayer,layer.Id));
                e.RemoveDriver(t); e.RemoveEffect(address,fx.Id);
            }
            var opacity=new ControlTarget(ControlAction.LayerOpacity,layer.Id); e.AssignDriver(opacity,macro.Id); e.Execute(mt,.5); await Color(.1,.2,.3,"Macro opacity composites before master");
            var master=new ControlTarget(ControlAction.MasterOpacity); e.AssignDriver(master,lfo:new(master,From:.5,To:.5)); await Color(.05,.1,.15,"Driven master gain stays after composition");
            e.Execute(new(ControlAction.Blackout)); await Color(0,0,0,"Blackout remains last with active drivers"); e.Execute(new(ControlAction.Blackout)); e.RemoveDriver(master); e.RemoveDriver(opacity);
            var transform=e.AddEffect(new(EffectScope.Master),EffectKind.Transform)!; var x=new ControlTarget(ControlAction.EffectParameter,EffectId:transform.Id,ParameterKey:"x");
            e.AssignDriver(x,macro.Id,from:.5,to:.7); e.Execute(mt,.5); var drivenA=await a.ProbeAsync(); var drivenB=await b.ProbeAsync();
            e.RemoveDriver(x); EffectParameters.Set(transform,"x",.6); Check((await a.ProbeAsync()).Fingerprint==drivenA.Fingerprint && (await b.ProbeAsync()).Fingerprint==drivenB.Fingerprint,"Named driven parameter matches its manual GPU reference in both contexts");
            e.RemoveEffect(new(EffectScope.Master),transform.Id);
            var gain=e.AddEffect(new(EffectScope.Master),EffectKind.Brightness)!; var gainTarget=new ControlTarget(ControlAction.EffectParameter,EffectId:gain.Id); e.AssignDriver(gainTarget,macro.Id);
            time.Seconds=0; e.Execute(mt,0); e.StartGestureRecording(macro.Id,4); time.Seconds=2; e.AdvancePerformance(); e.Execute(mt,.5); time.Seconds=3; e.AdvancePerformance(); time.Seconds=4; e.AdvancePerformance(); e.PlayGesture();
            var frozen=ProjectStorage.Serialize(e.Project); time.Seconds=6; await Color(0,0,0,"Gesture first sample drives actual pixels"); time.Seconds=7; await Color(.2,.4,.6,"Gesture later sample drives actual pixels");
            Check(frozen.SequenceEqual(ProjectStorage.Serialize(e.Project)),"Rendering gesture playback never mutates project state");
            e.Execute(mt,.25); await Color(.1,.2,.3,"Manual macro movement stops gesture playback");
        } finally { output.Close(); e.StopAll(); }

        var fixture=new MixerEngine(); var liveLayer=fixture.Project.Layers[0]; fixture.SetClip(liveLayer.Id,0,new() { Name="Live green",Kind=SourceKind.Video,Source=Path.Combine(directory,"clip-ranges.mkv"),Playback=new(1,2) });
        _engine.Load(fixture.Project); Select(liveLayer.Id,0,true); await Wait(()=> (_media.FrameFor(liveLayer.Id)?.Version ?? 0)>0); _engine.Execute(new(ControlAction.PauseLayer,liveLayer.Id)); await Task.Delay(80);
        var liveFrame=_media.FrameFor(liveLayer.Id)!; var frameVersion=liveFrame.Version; var playback=liveLayer.PlaybackRevision; var liveClip=liveLayer.ActiveClip;
        var brightness=_engine.AddEffect(new(EffectScope.Master),EffectKind.Brightness)!; var target=new ControlTarget(ControlAction.EffectParameter,EffectId:brightness.Id);
        OpenPerformance(target); var window=_performanceWindow!; await Task.Delay(100); _engine.ClearHistory();
        var first=_engine.Project.Performance.Macros[0];
        Check(window.SelectedAnimation==target && window.Animation is not null,"Perform opens the editor of the requested parameter");
        Click(window.Animation!.Movers[(int)AnimatePanel.Mover.Macro]); await Task.Delay(60);
        Check(first.Bindings.Single().Target==target && _engine.UndoCount==1,"One click binds an effect parameter to the first free macro in one edit");
        _engine.AssignDriver(target,first.Id); window.MacroSliders[0].Value=.25; var pixel=await _preview.ProbeAsync(); Check(pixel.Green is >120 and <135,"Macro slider drives live GPU output through the common engine");
        _engine.EditEffect(target,.75); Check(_engine.IsManual(target),"Moving the parameter by hand takes it over"); await Task.Delay(60);
        Click(window.Animation!.ResumeButton); Check(!_engine.IsManual(target),"The editor gives the parameter back to its macro");
        window.Tabs.SelectedIndex=0; _engine.ClearHistory(); window.Pad.RaiseEvent(new KeyEventArgs { RoutedEvent=InputElement.KeyDownEvent,Key=Key.Right });
        Check(_engine.UndoCount==1 && first.Value>.25,"XY keyboard gesture updates the macro with one undo entry");
        await Capture(window,"performance-xy.png");
        var viewport=InspectorViewport(window.MacroSliders[0].GetVisualAncestors().OfType<ScrollViewer>().First());
        Check(window.MacroSliders.All(slider=>FitsIn(slider,viewport)),"All eight macro faders fit the performance window's scroll area");
        window.SelectMacro(first.Id); await Capture(window,"performance-animation.png");
        Button? Remove()=>window.GetVisualDescendants().OfType<Button>().FirstOrDefault(button=>button.IsEffectivelyVisible && Avalonia.Automation.AutomationProperties.GetName(button)?.StartsWith("Stop moving ",StringComparison.Ordinal)==true);
        Check(window.Tabs.SelectedIndex==1 && window.SelectedAnimation==target && Remove() is not null,"A macro shows what it moves");
        _engine.ClearHistory(); Click(Remove()!); await Task.Delay(60);
        Check(first.Bindings.IsEmpty && Remove() is null && _engine.UndoCount==1,"Target list removes a binding through the undoable engine path");
        _engine.Undo(); await Task.Delay(60);
        Check(first.Bindings.Single().Target==target && Remove() is not null,"Undo restores the target binding and refreshes the target list");
        window.SelectTarget(target); Click(window.Animation!.Movers[(int)AnimatePanel.Mover.Wave]); await Task.Delay(60);
        Check(_engine.Project.Performance.Drivers.Single() is { Clock: ModulationClock.Beats } && first.Bindings.IsEmpty,"A wave replaces the macro as the only driver");
        _engine.AssignDriver(target,lfo:new(target,From:.2,To:.8,Period:8)); await Task.Delay(60);
        Check(window.Animation!.Length==8,"The editor follows changes from elsewhere"); await Capture(window,"performance-wave.png");
        _engine.RemoveDriver(target); _engine.EditEffect(target,.6); window.Tabs.SelectedIndex=2; window.ChooseLookTargets("Green stage",target); Click(window.CaptureLookButton);
        _engine.EditEffect(target,.2); _engine.Execute(new(ControlAction.MasterOpacity),.4); _engine.ClearHistory(); Click(window.RecallLookButton);
        Check(brightness.Amount==.6 && _engine.Project.MasterOpacity==.4 && _engine.UndoCount==1,"Look UI recalls only checked values as a single edit"); await Capture(window,"performance-looks.png");
        Check(window.CaptureLookButton.TranslatePoint(new Point(0,window.CaptureLookButton.Bounds.Height),window)!.Value.Y<window.Bounds.Height-60,"Look capture footer remains visible without scrolling");
        window.Tabs.SelectedIndex=3; Click(window.RecordGestureButton); Check(_engine.IsRecordingGesture,"Gesture UI arms recording without starting a clip"); _engine.StopGesture(); await Capture(window,"performance-gesture.png");
        window.Width=960; window.Height=660; window.Tabs.SelectedIndex=0; await Capture(window,"performance-compact.png");
        Check(window.Pad.Bounds.Width>=300 && window.MacroSliders.All(s=>s.Bounds.Height>=36),"Compact performance window retains usable XY and macro faders");
        Check(ReferenceEquals(liveFrame,_media.FrameFor(liveLayer.Id)) && liveFrame.Version==frameVersion && liveLayer.PlaybackRevision==playback && liveLayer.Paused && ReferenceEquals(liveClip,liveLayer.ActiveClip),"Performance controls and looks preserve the live paused decoder identity");
        var replacement=ProjectStorage.CreateSnapshot(_engine.Project); _engine.Load(replacement); window.MacroSliders[1].Value=.4;
        Check(_engine.Project.Performance.Macros[1].Value==.4 && fixture.Project.Performance.Macros[1].Value==0,"Performance window rebinds after project replacement without editing the old project");
        window.Close();
    }
}
