using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyMidiControls(Dictionary<string,object> checks,string directory)
    {
        void Check(bool ok,string name,string? detail=null) { if (!ok) throw new IOException($"MIDI control test failed: {name} {detail}"); checks[name] = true; }
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        static Button ButtonIn(Control control,string label) => control.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == label);
        async Task Capture(Window window,string filename)
        {
            await Task.Delay(100);
            using var bitmap = new RenderTargetBitmap(new PixelSize((int)window.Bounds.Width,(int)window.Bounds.Height),new Vector(96,96));
            bitmap.Render(window); bitmap.Save(Path.Combine(directory,filename),PngBitmapEncoderOptions.Default);
        }
        var demo = new MixerEngine(); demo.SeedDemo(); _engine.Load(demo.Project); _inspector.SelectedIndex = MidiTab;
        var layer = _engine.Project.Layers[0]; _engine.Execute(new(ControlAction.PauseLayer,layer.Id)); _engine.Execute(new(ControlAction.MasterOpacity),.6);
        _midiPickupEnabled.IsChecked = true;
        Check(_engine.Project.MidiPickupEnabled,"Pickup checkbox enables shared MIDI mode");
        var before = await _preview.ProbeAsync(); var fullOutputBefore = await _outputSurface!.ProbeBrightnessAsync();
        var message = new MidiMessage("APC mini mk2",MidiMessageKind.ControlChange,0,56,0);
        _dirty = false; var revision = _revision; HandleMidi(message);
        Check(!_dirty && _revision == revision && _engine.Project.MasterOpacity == .6 && _midiFeedback.Text!.Contains("Pickup: move ↑"),
            "APC fader waits with direction feedback without dirtying the session");
        Check((await _preview.ProbeAsync()).Fingerprint == before.Fingerprint,"Waiting MIDI pickup preserves paused GPU pixels");
        HandleMidi(message with { Value = 127 });
        Check(_engine.Project.MasterOpacity == 1 && (await _preview.ProbeAsync()).Fingerprint != before.Fingerprint &&
            await _outputSurface.ProbeBrightnessAsync() > fullOutputBefore*1.5,"Acquired APC fader changes both GPU outputs");
        _master.Value = .4; HandleMidi(message with { Value = 0 });
        Check(_engine.Project.MasterOpacity == .4 && _engine.LastMidiFeedback?.State == MidiInputState.Waiting,"Mouse fader change rearms MIDI pickup in actual UI");

        // A double-click delivers a normal press and release before the second press.
        using (var mouse = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true))
        {
            Point At(double x) => _master.TranslatePoint(new Point(x, _master.Bounds.Height / 2), this)!.Value;
            void PressBar(Point point, int clicks) => _master.RaiseEvent(new PointerPressedEventArgs(_master, mouse, this, point, 0,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed), KeyModifiers.None, clicks));
            void ReleaseBar(Point point) => _master.RaiseEvent(new PointerReleasedEventArgs(_master, mouse, this, point, 0,
                new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased), KeyModifiers.None, MouseButton.Left));
            TextBox? Editor() => OpenedPopups.SelectMany(popup => popup.Child?.GetVisualDescendants().OfType<TextBox>() ?? []).FirstOrDefault();
            async Task<TextBox> WaitForEntry()
            {
                for (var attempt = 0; attempt < 120 && Editor() is null; attempt++) await Task.Delay(20);
                return Editor() ?? throw new IOException("Master value entry did not open.");
            }

            var number = At(_master.Bounds.Width - 14);
            var beforeEntry = _revision;
            PressBar(number, 1);
            ReleaseBar(number);
            Check(_revision == beforeEntry && mouse.Captured is null, "The first click on the number leaves the live fader alone and releases the pointer");
            PressBar(number, 2);
            var entry = await WaitForEntry();
            Check(entry.Text == _master.Format(.4), "Exact entry starts with the original master value");
            entry.Text = "90";
            SmokeKey(entry, Key.Escape);
            for (var attempt = 0; attempt < 120 && Editor() is not null; attempt++) await Task.Delay(20);
            Check(Editor() is null && _revision == beforeEntry && _engine.Project.MasterOpacity == .4, "Escape discards the number without a live edit");
            SmokeKey(_master, Key.Enter);
            entry = await WaitForEntry();
            entry.Text = "25";
            SmokeKey(entry, Key.Enter);
            Check(Math.Abs(_engine.Project.MasterOpacity - .25) < .001, "Enter opens and commits an exact value by keyboard");
            var middle = At(_master.Bounds.Width / 2);
            PressBar(number, 1);
            _master.RaiseEvent(new PointerEventArgs(PointerMovedEvent, _master, mouse, this, middle, 0,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.Other), KeyModifiers.None));
            ReleaseBar(middle);
            Check(Math.Abs(_engine.Project.MasterOpacity - .5) < .01, "Dragging from the number still moves the master fader");
            _master.Value = .4;
        }

        var knob = new MidiMessage("LPD8 MK2",MidiMessageKind.ControlChange,0,7,0);
        var opacity = new ControlTarget(ControlAction.LayerOpacity,layer.Id); var masterTarget = new ControlTarget(ControlAction.MasterOpacity);
        SmokeKey(this,Key.M,modifiers:KeyModifiers.Control); await Task.Delay(150);
        Check(IsMapping && _mapButton.IsChecked == true && new[] { opacity,masterTarget,new(ControlAction.LaunchClip,layer.Id,2),new(ControlAction.LaunchColumn,Slot:3),new(ControlAction.Tempo),
            new(ControlAction.Blackout),new(ControlAction.MuteLayer,layer.Id) }.All(_mapping!.Targets.Contains),"Ctrl+M marks every control that can be mapped",string.Join(", ",_mapping!.Targets.Select(t => t.Action).Distinct()));
        Check(_mapping.AreaOf(opacity) is { } field && field.Contains(_rowViews[layer.Id].Container.GetVisualDescendants().OfType<ValueBar>().Single().TranslatePoint(new Point(20,8),this)!.Value),
            "The field lies over its control");
        PickMapping(opacity); HandleMidi(knob); _mapping.Refresh();
        Check(_learnTarget is null && _engine.Project.MidiBindings.Any(b => b.Number == 7 && b.Target.LayerId == layer.Id) && layer.Opacity == 1 && _mapping.LabelOf(opacity) == "CC 7",
            "Mapping a fader shows its name without executing the learned movement",_mapping.LabelOf(opacity));
        PickMapping(new(ControlAction.Blackout)); SmokeKey(this,Key.B,PhysicalKey.B); SmokeKey(this,Key.B,PhysicalKey.B,down:false); _mapping.Refresh();
        Check(!_engine.Project.Blackout && _mapping.LabelOf(new(ControlAction.Blackout)) == "B","A key is mapped in the same way",_mapping.LabelOf(new(ControlAction.Blackout)));
        HandleMidi(knob with { Value = 5 });
        Check(layer.Opacity == 1 && _mapping.Chosen == opacity,"A mapped knob only shows its control while mapping");
        await Capture(this,"mapping-mode.png"); checks["Mapping mode screenshot"] = "mapping-mode.png";
        ClearMapping(new(ControlAction.Blackout));
        Check(_engine.Project.MidiBindings.All(b => b.Target.Action != ControlAction.Blackout) && _mapping.LabelOf(new(ControlAction.Blackout)) == "","A mapping can be removed at its control");
        SmokeKey(this,Key.Escape);
        Check(!IsMapping && !_mappingLayer.IsVisible && _mapButton.IsChecked == false && !_engine.Project.Blackout,"Esc ends mapping");
        _engine.ResetMidiInput(); _engine.ClearHistory();
        for (var i = 0; i < 10; i++) _engine.Bind(new("Demo pads",MidiMessageKind.Note,0,20+i,127),new(ControlAction.LaunchColumn,Slot:i%8));
        var effect = _engine.AddEffect(new(EffectScope.Master),EffectKind.ChromaticAberration)!;
        _engine.Bind(new("LPD8 MK2",MidiMessageKind.ControlChange,0,8,0),new(ControlAction.EffectParameter,EffectId:effect.Id));
        Click(ButtonIn(this,"Mappings…")); await Task.Delay(150);
        var window = _midiMappingsWindow!;
        window.Width = 1100; window.Height = 720;
        await Task.Delay(80);
        var list = window.GetVisualDescendants().OfType<ListBox>().Single();
        var listScroll = list.GetVisualDescendants().OfType<ScrollViewer>().First();
        var listViewport = InspectorViewport(listScroll);
        Check(window.Bounds is { Width: 1100, Height: 720 } && list.Items.Count == 12 &&
            list.Items.Cast<ListBoxItem>().Take(10).All(row => FitsIn(row, listViewport)),
            "The list holds every mapping and shows ten of them at 1100 by 720");
        var search = window.GetVisualDescendants().OfType<TextBox>().Single(t => t.PlaceholderText == "Search device, control or target…");
        search.Text = "Chromatic"; await Task.Delay(80); var targetSearch = list.Items.Count == 1;
        search.Text = "LPD8"; await Task.Delay(80); Check(targetSearch && list.Items.Count == 2,"Mapping search filters device and target labels");
        var row = list.Items.Cast<ListBoxItem>().Single(r => ((MidiBinding)r.Tag!).Number == 7); list.SelectedItem = row;
        await Task.Delay(50);
        var dialogActions = new[] { "Undo", "Redo", "Close" }.Select(label => ButtonIn(window, label)).ToArray();
        var editors = new Control[] { window.From, window.To, window.Reversed, window.Knob, ButtonIn(window, "Remove") };
        Check(dialogActions.All(button => button.Bounds.Height >= 44 && FitsIn(button, window)) && editors.All(control => FitsIn(control, window)) &&
            window.From.TranslatePoint(default, window)!.Value.X >= list.Bounds.Width + 20,
            "The range, the kind of knob and all actions fit beside the results list");
        window.From.Value = .2; window.To.Value = .8; window.Reversed.IsChecked = true; window.Commit();
        var edited = _engine.Project.MidiBindings.Single(b => b.Device == knob.Device && b.Number == 7);
        Check(edited.Minimum == .2 && edited.Maximum == .8 && edited.Inverted && layer.Opacity == 1,"Mapping editor commits range and inversion without changing live values");
        HandleMidi(knob); Check(_engine.LastMidiFeedback?.State == MidiInputState.OutsideRange && layer.Opacity == 1,
            "Out-of-range pickup reports a reason instead of jumping the value");
        Click(ButtonIn(window,"Remove")); Check(!_engine.Project.MidiBindings.Contains(edited),"Mapping manager removes selected binding");
        Click(ButtonIn(window,"Undo")); Check(_engine.Project.MidiBindings.Contains(edited) && layer.Opacity == 1,"Mapping removal undo restores binding without changing live values");
        search.Text = ""; await Task.Delay(80); list.SelectedItem = list.Items.Cast<ListBoxItem>().FirstOrDefault(r => ((MidiBinding)r.Tag!).Number == 7);
        await Capture(window,"midi-mappings-1100.png");
        window.Width = 720; window.Height = 480;
        await Task.Delay(70);
        list.ScrollIntoView(list.ItemCount - 1);
        await Task.Delay(70);
        Check(FitsIn((ListBoxItem)list.Items[^1]!, listViewport) && dialogActions.All(button => FitsIn(button, window)),
            "At the MIDI dialog minimum size the last row scrolls into view while all actions stay reachable");
        window.Width = 860; window.Height = 640;
        list.ScrollIntoView(0);
        await Capture(window,"midi-mappings.png"); Click(ButtonIn(window,"Close"));

        var windowState = WindowState; var width = Width; var height = Height;
        WindowState = WindowState.Normal; Width = 1100; Height = 720;
        await Task.Delay(100);
        _engine.AddClipBank(); _engine.SetSlotBank(0); _selectedSlot = 0;
        Learn(new(ControlAction.NextBank));
        var bankPad = new MidiMessage("LPD8 MK2", MidiMessageKind.Note, 0, 44, 127);
        HandleMidi(bankPad); HandleMidi(bankPad);
        Check(_engine.Project.SlotBank == 1 && layer.Paused && layer.ActiveClip is not null,"Learned MIDI bank switch updates matrix without restarting playback");
        _engine.SetSlotBank(0); _engine.ResetMidiInput(); RefreshMidiFeedback(); HandleMidi(message with { Value = 0 });
        Check(_engine.LastMidiFeedback?.State == MidiInputState.Waiting,"Resetting MIDI input clears stale pickup capture");
        var path = Path.Combine(directory,"midi.mix.json"); await ProjectStorage.SaveAsync(path,_engine.Project); _engine.Load(await ProjectStorage.LoadAsync(path,_engine.Limits));
        Check(_midiPickupEnabled.IsChecked == true && _engine.LastMidiFeedback is null && _engine.Project.MidiBindings.Contains(edited),
            "Session roundtrip restores MIDI controls and clears physical position state");
        HandleMidi(message with { Value = 0 });
        var controls = new Control[] { _mapButton, ButtonIn(this, "Mappings…"), _midiCommands, _midiPickupEnabled };
        var knownPosition = _midiPickupEnabled.TranslatePoint(default, _inspector);
        var midiStatus = _midiStatus.Text;
        _midiStatus.Text = "APC mini mk2 · LPD8 MK2 · MIDI interface port 1 · MIDI interface port 2 · Additional input";
        Learn(new(ControlAction.Tempo));
        UpdateLayout();
        Check(Bounds is { Width: 1100, Height: 720 } && controls.All(control => control.Bounds.Height >= 40 && FitsIn(control, _inspector)) &&
            _midiPickupEnabled.TranslatePoint(default, _inspector) == knownPosition && Equals(ToolTip.GetTip(_midiStatus), _midiStatus.Text),
            "Compact MIDI keeps mapping, mappings, commands and pickup visible with a long device status");
        var feedbackViewport = InspectorViewport(_midiFeedback.GetVisualAncestors().OfType<ScrollViewer>().First());
        Check(_midiFeedback.Text!.StartsWith("Pickup: move ↑") && FitsIn(_midiFeedback, feedbackViewport),
            "Compact MIDI feedback shows pickup direction, target and incoming control below the fixed actions");
        await Capture(this, "midi-tab-compact.png");
        var mappings = _engine.Project.MidiBindings.Count;
        SmokeKey(this, Key.Escape);
        Check(_learnTarget is null && _learnStatus.Text == "Learning cancelled." && _engine.Project.MidiBindings.Count == mappings,
            "Esc clears the pending target without saving a binding");
        _midiStatus.Text = midiStatus;
        Width = width; Height = height; WindowState = windowState;
        await Capture(this,"midi-pickup.png");
        var beforeGuide = (_revision, _dirty, _engine.UndoCount, _engine.Project.SlotBank, _engine.LastMidiFeedback);
        Click(ButtonIn(this, "Controller profiles…"));
        var guide = _controllerProfiles!;
        await AwaitGroupLayout(() => guide.IsVisible && guide.Bounds.Width > 0, "the controller reference");
        var models = guide.GetVisualDescendants().OfType<ListBox>().Single();
        var filter = guide.GetVisualDescendants().OfType<TextBox>().Single();
        Check(models.Items.Count == Fluxelier.Midi.ControllerProfile.All.Count, "All built-in controller profiles have a guide");
        filter.Text = "Akai master 62";
        guide.UpdateLayout();
        Check(models.Items.Count == 1 && guide.GetVisualDescendants().OfType<TextBlock>().Any(label => label.Text == "Akai · MIDImix"),
            "A master fader CC finds the MIDImix layout");
        filter.Text = "Twister solo";
        guide.UpdateLayout();
        Check(models.Items.Count == 1 && guide.GetVisualDescendants().OfType<TextBlock>().Any(label => label.Text == "DJ TechTools · Midi Fighter Twister") &&
            guide.GetVisualDescendants().OfType<TextBlock>().Any(label => label.Text?.Contains("channel 2") == true),
            "The Twister guide separates the encoder and push channels");
        filter.Text = "Korg macro";
        guide.UpdateLayout();
        Check(models.Items.Count == 1 && guide.GetVisualDescendants().OfType<TextBlock>().Any(label => label.Text == "Input only"),
            "Search matches manufacturer and action across different parts of a profile");
        SmokeKey(filter, Key.Escape);
        Check(filter.Text == "" && guide.IsVisible, "Escape clears the controller filter before closing");
        await Capture(guide, "controller-profiles.png");
        checks["Controller profile guide"] = "controller-profiles.png";
        guide.Width = 650;
        guide.Height = 400;
        filter.Text = "programmer standalone";
        guide.UpdateLayout();
        Check(models.Items.Count == 1 && FitsIn(ButtonIn(guide, "Close"), guide) &&
            guide.GetVisualDescendants().OfType<TextBlock>().Any(label => label.Text == "Novation · Launchpad Pro MK1"),
            "A compact controller guide locates the standalone Launchpad Pro port");
        filter.Text = "no such hardware";
        Check(models.Items.Count == 0 && models.SelectedItem is null, "An empty search never leaves the previous controller selected");
        Click(ButtonIn(guide, "Clear"));
        SmokeKey(filter, Key.Escape);
        Check(_controllerProfiles is null && beforeGuide == (_revision, _dirty, _engine.UndoCount, _engine.Project.SlotBank, _engine.LastMidiFeedback),
            "Browsing offline controller profiles preserves the set, controller bank and last input");
        Check(_preview.RenderError is null && _outputSurface.RenderError is null,"MIDI editing leaves both GPU surfaces healthy");
        checks["MIDI mappings screenshot"] = "midi-mappings.png"; checks["MIDI pickup screenshot"] = "midi-pickup.png";
        checks["MIDI mapping dialog at 1100 by 720 screenshot"] = "midi-mappings-1100.png";
        checks["Compact MIDI screenshot"] = "midi-tab-compact.png";
    }
}
