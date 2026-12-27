using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyMidiControls(Dictionary<string,object> checks,string directory)
    {
        void Check(bool ok,string name) { if (!ok) throw new IOException("MIDI control test failed: "+name); checks[name] = true; }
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

        var knob = new MidiMessage("LPD8 MK2",MidiMessageKind.ControlChange,0,7,0);
        _selectedLayer = layer.Id; Click(ButtonIn(this,"Learn fader")); HandleMidi(knob);
        Check(_learnTarget is null && _engine.Project.MidiBindings.Any(b => b.Number == 7 && b.Target.LayerId == layer.Id) && layer.Opacity == 1,
            "Learn fader creates mapping without executing the learned movement");
        for (var i = 0; i < 10; i++) _engine.Bind(new("Demo pads",MidiMessageKind.Note,0,20+i,127),new(ControlAction.LaunchColumn,Slot:i%8));
        var effect = _engine.AddEffect(new(EffectScope.Master),EffectKind.ChromaticAberration)!;
        _engine.Bind(new("LPD8 MK2",MidiMessageKind.ControlChange,0,8,0),new(ControlAction.EffectParameter,EffectId:effect.Id));
        Click(ButtonIn(this,"Manage mappings…")); await Task.Delay(150);
        var window = _midiMappingsWindow!;
        window.Width = 1100; window.Height = 720;
        await Task.Delay(80);
        var list = window.GetVisualDescendants().OfType<ListBox>().Single();
        var listScroll = list.GetVisualDescendants().OfType<ScrollViewer>().First();
        var listViewport = InspectorViewport(listScroll);
        Check(window.Bounds is { Width: 1100, Height: 720 } && list.Items.Count == 8 &&
            list.Items.Cast<ListBoxItem>().All(row => FitsIn(row, listViewport)),
            "All eight mappings on the first page are fully visible at 1100 by 720");
        Click(ButtonIn(window,"›")); Check(list.Items.Count == 4,"Mapping manager next page shows remaining mappings");
        var search = window.GetVisualDescendants().OfType<TextBox>().Single(t => t.PlaceholderText == "Search device, control or target…");
        search.Text = "Chromatic"; await Task.Delay(80); var targetSearch = list.Items.Count == 1;
        search.Text = "LPD8"; await Task.Delay(80); Check(targetSearch && list.Items.Count == 2,"Mapping search filters device and target labels");
        var row = list.Items.Cast<ListBoxItem>().Single(r => ((MidiBinding)r.Tag!).Number == 7); list.SelectedItem = row;
        var range = window.GetVisualDescendants().OfType<NumericUpDown>().ToArray(); range[0].Value = 20; range[1].Value = 80;
        var invert = window.GetVisualDescendants().OfType<CheckBox>().Single(); invert.IsChecked = true;
        await Task.Delay(50);
        var dialogActions = new[] { "Apply range", "Remove selected", "Undo", "Redo", "Close" }.Select(label => ButtonIn(window, label)).ToArray();
        Check(dialogActions.All(button => button.Bounds.Height >= 44 && FitsIn(button, window)) &&
            range.All(field => field.Bounds is { Width: >= 128, Height: >= 40 } && FitsIn(field, window)) && FitsIn(invert, window) &&
            range[0].TranslatePoint(default, window)!.Value.X >= list.Bounds.Width + 20,
            "Mapping range fields and full-height actions fit beside the results list");
        Click(ButtonIn(window,"Apply range"));
        var edited = _engine.Project.MidiBindings.Single(b => b.Device == knob.Device && b.Number == 7);
        Check(edited.Minimum == .2 && edited.Maximum == .8 && edited.Inverted && layer.Opacity == 1,"Mapping editor commits range and inversion without changing live values");
        HandleMidi(knob); Check(_engine.LastMidiFeedback?.State == MidiInputState.OutsideRange && layer.Opacity == 1,
            "Out-of-range pickup reports a reason instead of jumping the value");
        Click(ButtonIn(window,"Remove selected")); Check(!_engine.Project.MidiBindings.Contains(edited),"Mapping manager removes selected binding");
        Click(ButtonIn(window,"Undo")); Check(_engine.Project.MidiBindings.Contains(edited) && layer.Opacity == 1,"Mapping removal undo restores binding without changing live values");
        search.Text = ""; await Task.Delay(80); list.SelectedItem = list.Items.Cast<ListBoxItem>().FirstOrDefault(r => ((MidiBinding)r.Tag!).Number == 7);
        await Capture(window,"midi-mappings-1100.png");
        window.Width = 760; window.Height = 560;
        await Task.Delay(70);
        list.ScrollIntoView(7);
        await Task.Delay(70);
        Check(FitsIn((ListBoxItem)list.Items[7]!, listViewport) && dialogActions.All(button => FitsIn(button, window)),
            "At the MIDI dialog minimum size the last row scrolls into view while all actions stay reachable");
        window.Width = 840; window.Height = 660;
        list.ScrollIntoView(0);
        await Capture(window,"midi-mappings.png"); Click(ButtonIn(window,"Close"));

        var windowState = WindowState; var width = Width; var height = Height;
        WindowState = WindowState.Normal; Width = 1100; Height = 720;
        await Task.Delay(100);
        var learnControls = ButtonIn(this, "Learn controls…");
        var targets = (MenuFlyout)learnControls.Flyout!;
        targets.ShowAt(learnControls);
        await Task.Delay(70);
        var targetItems = targets.Items.OfType<MenuItem>().ToArray();
        Check(targets.IsOpen && targetItems.Length == 12 && targetItems.All(item =>
                item.GetVisualParent() is Control parent && item.Bounds.Height >= 40 && FitsIn(item, parent)),
            "Compact MIDI target menu keeps all transport, autopilot, layer, column and bank actions reachable");

        _engine.AddClipBank(); _engine.SetSlotBank(0); _selectedSlot = 0;
        targetItems.Single(item => Equals(item.Header, "Learn bank ›"))
            .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        targets.Hide();
        var bankPad = new MidiMessage("LPD8 MK2", MidiMessageKind.Note, 0, 44, 127);
        HandleMidi(bankPad); HandleMidi(bankPad);
        Check(_engine.Project.SlotBank == 1 && layer.Paused && layer.ActiveClip is not null,"Learned MIDI bank switch updates matrix without restarting playback");
        _engine.SetSlotBank(0); _engine.ResetMidiInput(); RefreshMidiFeedback(); HandleMidi(message with { Value = 0 });
        Check(_engine.LastMidiFeedback?.State == MidiInputState.Waiting,"Resetting MIDI input clears stale pickup capture");
        var path = Path.Combine(directory,"midi.mix.json"); await ProjectStorage.SaveAsync(path,_engine.Project); _engine.Load(await ProjectStorage.LoadAsync(path,_engine.Limits));
        Check(_midiPickupEnabled.IsChecked == true && _engine.LastMidiFeedback is null && _engine.Project.MidiBindings.Contains(edited),
            "Session roundtrip restores MIDI controls and clears physical position state");
        HandleMidi(message with { Value = 0 });
        var manage = ButtonIn(this, "Manage mappings…");
        var cancel = ButtonIn(this, "Cancel learn");
        var controls = new Control[] { ButtonIn(this, "Refresh"), manage, _midiPickupEnabled, cancel, ButtonIn(this, "Learn fader"), learnControls };
        var knownPosition = cancel.TranslatePoint(default, _inspector);
        var midiStatus = _midiStatus.Text;
        _midiStatus.Text = "APC mini mk2 · LPD8 MK2 · MIDI interface port 1 · MIDI interface port 2 · Additional input";
        Learn(new(ControlAction.Tempo));
        UpdateLayout();
        Check(Bounds is { Width: 1100, Height: 720 } && controls.All(control => control.Bounds.Height >= 40 && FitsIn(control, _inspector)) &&
            cancel.TranslatePoint(default, _inspector) == knownPosition && Equals(ToolTip.GetTip(_midiStatus), _midiStatus.Text),
            "Compact MIDI keeps refresh, mappings, pickup, learn and cancel visible with a long device status");
        var feedbackViewport = InspectorViewport(_midiFeedback.GetVisualAncestors().OfType<ScrollViewer>().First());
        Check(_midiFeedback.Text!.StartsWith("Pickup: move ↑") && FitsIn(_midiFeedback, feedbackViewport),
            "Compact MIDI feedback shows pickup direction, target and incoming control below the fixed actions");
        await Capture(this, "midi-tab-compact.png");
        var mappings = _engine.Project.MidiBindings.Count;
        Click(cancel);
        Check(_learnTarget is null && _learnStatus.Text == "Learning cancelled." && _engine.Project.MidiBindings.Count == mappings,
            "Visible MIDI cancel clears the pending target without saving a binding");
        _midiStatus.Text = midiStatus;
        Width = width; Height = height; WindowState = windowState;
        await Capture(this,"midi-pickup.png");
        Check(_preview.RenderError is null && _outputSurface.RenderError is null,"MIDI editing leaves both GPU surfaces healthy");
        checks["MIDI mappings screenshot"] = "midi-mappings.png"; checks["MIDI pickup screenshot"] = "midi-pickup.png";
        checks["MIDI mapping dialog at 1100 by 720 screenshot"] = "midi-mappings-1100.png";
        checks["Compact MIDI screenshot"] = "midi-tab-compact.png";
    }
}
