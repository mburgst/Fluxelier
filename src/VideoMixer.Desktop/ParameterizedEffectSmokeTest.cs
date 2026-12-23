using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using VideoMixer.Core;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyParameterizedEffects(Dictionary<string,object> checks,string directory)
    {
        void Check(bool ok,string name) { if (!ok) throw new IOException("Parameterized FX: "+name); checks[name] = true; }
        async Task<ClipDefinition> Shader(string name,string body)
        {
            var file = Path.Combine(directory,"key-"+name+".frag");
            await File.WriteAllTextAsync(file,"void mainImage(out vec4 c,in vec2 p) { "+body+" }");
            return new() { Name = name,Kind = SourceKind.Shader,Source = file };
        }
        async Task Color(double r,double g,double b,string name)
        {
            foreach (var (surface,label) in new[] { (_preview,"preview"),(_outputSurface!,"output") })
            {
                var pixel = await surface.ProbeAsync();
                Check(surface.RenderError is null && Math.Abs(pixel.Red-r*255)<3 && Math.Abs(pixel.Green-g*255)<3 && Math.Abs(pixel.Blue-b*255)<3,
                    name+" · "+label);
            }
        }
        var fixture = new MixerEngine(); fixture.StopAll();
        fixture.SetClip(fixture.Project.Layers[0].Id,0,await Shader("Background","c=vec4(.1,.2,.8,1.0);"));
        fixture.SetClip(fixture.Project.Layers[1].Id,0,await Shader("Green screen","c=vec4(0,1,0,1);"));
        fixture.SetClip(fixture.Project.Layers[1].Id,1,await Shader("Soft green","c=vec4(0,.5,0,1);"));
        fixture.SetClip(fixture.Project.Layers[1].Id,2,await Shader("Spill","c=vec4(.4,.6,.4,.5);"));
        fixture.SetClip(fixture.Project.Layers[1].Id,3,await Shader("Luminance","c=vec4(.5,.5,.5,.5);"));
        fixture.SetClip(fixture.Project.Layers[1].Id,4,await Shader("Position","c=vec4(p/iResolution.xy,1,1);"));
        _engine.Load(fixture.Project); var back = _engine.Project.Layers[0]; var front = _engine.Project.Layers[1];
        _engine.Execute(new(ControlAction.LaunchClip,back.Id)); Select(front.Id,0,true);
        var address = new EffectAddress(EffectScope.Layer,front.Id);
        void Set(EffectDefinition effect,string? key,double value) => _engine.Execute(new(ControlAction.EffectParameter,EffectId:effect.Id,ParameterKey:key),value);
        foreach (var scope in new[] { EffectScope.Clip,EffectScope.Layer,EffectScope.Master })
        {
            var at = new EffectAddress(scope,front.Id,front.ActiveClip!.Id); var key = _engine.AddEffect(at,EffectKind.ChromaKey)!;
            if (scope == EffectScope.Master) await Color(0,0,0,"Master key removes the composed green image");
            else await Color(.1,.2,.8,"Green screen reveals lower layer at "+scope);
            // Master key removes the already-composed image, so the backdrop is black.
            _engine.RemoveEffect(at,key.Id);
        }
        var chroma = _engine.AddEffect(address,EffectKind.ChromaKey)!;
        Set(chroma,"invert",1); await Color(0,1,0,"Inverted chroma keeps selected color"); Set(chroma,"invert",0);
        _engine.Execute(new(ControlAction.EffectMix,EffectId:chroma.Id),.5);
        await Color(.05,.6,.4,"Chroma wet dry blends premultiplied alpha"); _engine.Execute(new(ControlAction.EffectMix,EffectId:chroma.Id),1);
        Select(front.Id,1,true); Set(chroma,null,.2); Set(chroma,"softness",.2);
        var t = (Math.Sqrt(.25)/Math.Sqrt(3)-.2)/.2; var keep = t*t*(3-2*t);
        await Color(.1*(1-keep),.5*keep+.2*(1-keep),.8*(1-keep),"Chroma softness matches reference edge coverage");
        Select(front.Id,2,true); Set(chroma,null,0); Set(chroma,"softness",0); Set(chroma,"spill",1);
        await Color(.25,.3,.6,"Spill suppression preserves half-transparent alpha");
        _engine.ReplaceEffects(address,[]); Select(front.Id,3,true); var luma = _engine.AddEffect(address,EffectKind.LumaKey)!;
        Set(luma,null,.4); Set(luma,"softness",.4);
        var alpha = .5*.84375;
        await Color(.5*alpha+.1*(1-alpha),.5*alpha+.2*(1-alpha),.5*alpha+.8*(1-alpha),"Luma soft edge multiplies source alpha");
        Set(luma,"invert",1); alpha = .5*(1-.84375);
        await Color(.5*alpha+.1*(1-alpha),.5*alpha+.2*(1-alpha),.5*alpha+.8*(1-alpha),"Inverted luma reveals underlying layer");
        Set(luma,"softness",0); Set(luma,"invert",0); Set(luma,null,.9); await Color(.1,.2,.8,"Hard luma key is finite and transparent");
        _engine.ReplaceEffects(address,[]); Select(front.Id,4,true); var transform = _engine.AddEffect(address,EffectKind.Transform)!;
        await Color(.5,.5,1,"Transform defaults are neutral"); var original = await _preview.ProbeAsync();
        Set(transform,"x",.9); await Color(.1,.2,.8,"Transform position creates transparent outer area"); Set(transform,"x",.5);
        Set(transform,"scaleX",0); await Color(.1,.2,.8,"Zero transform width safely hides source"); Set(transform,"scaleX",.5);
        Set(transform,"rotation",.625); Check((await _preview.ProbeAsync()).Fingerprint != original.Fingerprint,"Transform rotation changes spatial pixels");
        Set(transform,"rotation",.5); Set(transform,"pivotX",0); Set(transform,"pivotY",0); Set(transform,null,0);
        await Color(.1,.2,.8,"Transform scale uses the selected corner pivot");
        _engine.Execute(new(ControlAction.EffectMix,EffectId:transform.Id),0); await Color(.5,.5,1,"Transform wet zero restores original");

        _engine.ReplaceEffects(address,[]); Select(front.Id,0,true); chroma = _engine.AddEffect(address,EffectKind.ChromaKey)!;
        _inspector.SelectedIndex = 1; _effectRack.SelectScope(EffectScope.Layer); await Task.Delay(80);
        _effectRack.GetVisualDescendants().OfType<Expander>().Single(e => (e.Header as string)?.StartsWith("Parameters") == true).IsExpanded = true;
        await Task.Delay(30);
        var slider = _effectRack.GetVisualDescendants().OfType<Slider>().Single(s => AutomationProperties.GetName(s)=="Chroma key / Softness");
        var revision = front.PlaybackRevision; _dirty = false; slider.Value = .23;
        Check(chroma.Parameter("softness")==.23 && _dirty && front.PlaybackRevision == revision,"Named effect slider edits selected stage without retrigger");
        _engine.Undo(); Check(chroma.Parameter("softness")==.08,"Named effect UI edit supports Undo");
        // Learn is routed through the real button and existing pickup path.
        var learn = slider.GetVisualParent()!.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Learn");
        learn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(_learnTarget?.ParameterKey=="softness" && _learnTarget.EffectId==chroma.Id,"Named parameter Learn carries stable effect and parameter IDs");
        _learnTarget = null;
        SetStatus("Chroma key · RGB color, tolerance and soft edges");
        slider.BringIntoView();
        await Task.Delay(80);
        using (var image = new RenderTargetBitmap(new PixelSize((int)Bounds.Width, (int)Bounds.Height), new Vector(96, 96)))
        {
            image.Render(this);
            image.Save(Path.Combine(directory, "effects-keying.png"), PngBitmapEncoderOptions.Default);
        }
        var target = new ControlTarget(ControlAction.EffectParameter, front.Id, EffectId: chroma.Id, ParameterKey: "softness");
        var otherChroma = _engine.AddEffect(new EffectAddress(EffectScope.Layer, back.Id), EffectKind.ChromaKey)!;
        var knob = new MidiMessage("Softness knob", MidiMessageKind.ControlChange, 0, 7, 0);
        var restricted = knob with { Device = "Restricted knob", Number = 8 };
        _engine.Bind(knob, target);
        _engine.Bind(restricted, target with { LayerId = null });
        _engine.Bind(knob with { Number = 9 }, target with { LayerId = back.Id, EffectId = otherChroma.Id });
        _engine.Bind(knob with { Number = 10 }, target with { ParameterKey = null });
        var mapping = _engine.Project.MidiBindings.Single(b => b.Device == restricted.Device);
        _engine.EditMidiBinding(mapping, 0, .05, false);
        _engine.SetMidiPickup(true);
        _effectRack.RefreshPerformance();
        var openMappings = _effectRack.GetVisualDescendants().OfType<Button>().Single(b =>
            AutomationProperties.GetName(b) == "Show MIDI mappings for Chroma key / Softness");
        Check(openMappings.IsVisible, "A learned numeric effect parameter offers its MIDI mappings");
        OpenMidiMappings();
        var mappings = _midiMappingsWindow!;
        var search = mappings.GetVisualDescendants().OfType<TextBox>().Single(t => t.PlaceholderText == "Search device, control or target…");
        search.Text = "Softness knob";
        var list = mappings.GetVisualDescendants().OfType<ListBox>().Single();
        var history = _engine.UndoCount;
        _engine.SetPerformanceLocked(true);
        openMappings.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(ReferenceEquals(mappings, _midiMappingsWindow) && search.Text == "", "The effect shortcut reuses the MIDI window and clears the search");
        Check(list.Items.Count == 2 && list.Items.Cast<ListBoxItem>().All(row => ((MidiBinding)row.Tag!).Target.EffectId == chroma.Id) &&
            list.SelectedItem is ListBoxItem, "The MIDI window filters by effect ID and parameter and selects the first mapping");
        Check(_engine.UndoCount == history && front.PlaybackRevision == revision,
            "Opening the parameter mappings preserves playback and Undo history");
        Button MappingAction(string label) => mappings.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == label);
        string? StatusFor(MidiMessage message) => ((StackPanel)list.Items.Cast<ListBoxItem>().Single(row =>
            ((MidiBinding)row.Tag!).Number == message.Number).Content!).Children.OfType<TextBlock>().Last().Text;
        Check(!MappingAction("Apply range").IsEnabled && !MappingAction("Remove selected").IsEnabled &&
            StatusFor(knob) == "MIDI waiting for pickup" && StatusFor(restricted) == "MIDI outside range",
            "The filtered list displays independent pickup states and honours the edit lock");
        HandleMidi(knob with { Value = 10 });
        mappings.RefreshPickup();
        Check(StatusFor(knob) == "MIDI picked up" && StatusFor(restricted) == "MIDI outside range" &&
            front.PlaybackRevision == revision && _engine.UndoCount == history,
            "Pickup refresh updates the acquired control without resetting the other mapping or restarting the clip");
        void BlackoutFromMappings() => mappings.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyUpEvent, Key = Key.F12 });
        var wasBlack = _engine.Project.Blackout;
        BlackoutFromMappings();
        Check(_engine.Project.Blackout != wasBlack, "F12 still toggles Blackout from the focused MIDI mappings window");
        BlackoutFromMappings();
        await Task.Delay(80);
        using (var mappingImage = new RenderTargetBitmap(new PixelSize((int)mappings.Bounds.Width, (int)mappings.Bounds.Height), new Vector(96, 96)))
        {
            mappingImage.Render(mappings);
            mappingImage.Save(Path.Combine(directory, "midi-effect-mappings.png"), PngBitmapEncoderOptions.Default);
        }
        MappingAction("Show all mappings").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(list.Items.Count == 4, "Show all mappings restores the unfiltered mapping list");
        openMappings.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        _engine.SetPerformanceLocked(false);
        _engine.Load(ProjectStorage.CreateSnapshot(_engine.Project));
        Check(list.Items.Count == 4 && list.SelectedItem is null, "Replacing a set clears parameter focus even when stable effect IDs match");
        mappings.Close();
        checks["Parameterized effect editor screenshot"] = "effects-keying.png";
        checks["Filtered effect mappings screenshot"] = "midi-effect-mappings.png";
    }
}
