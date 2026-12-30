using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private readonly CheckBox _midiPickupEnabled = new() { Content = "Pick up faders / knobs", MinHeight = 40 };
    private readonly TextBlock _midiFeedback = Ui.Text("No MIDI input yet",11,StudioColors.Muted);
    private MidiMappingsWindow? _midiMappingsWindow;
    private Button _midiCommands = null!;
    private Control BuildMidiPanel()
    {
        _midiStatus.Bind(ToolTip.TipProperty, _midiStatus.GetObservable(TextBlock.TextProperty));
        _learnStatus.Bind(ToolTip.TipProperty, _learnStatus.GetObservable(TextBlock.TextProperty));
        _learnStatus.TextWrapping = _midiFeedback.TextWrapping = TextWrapping.Wrap;
        _learnStatus.MaxLines = 2;
        _learnStatus.Bind(IsVisibleProperty, _learnStatus.GetObservable(TextBlock.TextProperty, text => !string.IsNullOrEmpty(text)));
        _midiFeedback.TextTrimming = TextTrimming.None;
        _midiPickupEnabled.IsCheckedChanged += (_,_) => { if (!_updating) _engine.SetMidiPickup(_midiPickupEnabled.IsChecked == true); };
        ToolTip.SetTip(_midiPickupEnabled,"Avoid jumps: move absolute CC controls to the current software value before taking control. Applies to learned controls and built-in profiles. Off = direct response.");
        var manage = Ui.Button("Mappings…", () => OpenMidiMappings());
        ToolTip.SetTip(manage, "All mappings of this set with their range and direction");
        var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedRight, Items = {
            EditOnly(Ui.MenuAction("Load mappings…", () => _ = ImportMidiMappings())), Ui.MenuAction("Save mappings…", () => _ = ExportMidiMappings()), new Separator(),
            Ui.MenuAction("Reconnect devices", RefreshMidi), Ui.MenuAction("OSC…", OpenOscControl) } };
        _midiCommands = Ui.WithIcon(new Button { Content = "MIDI commands", Flyout = menu, Classes = { "quiet" } }, IconKind.More, IconRoom.IconOnly);
        EditOnly(_mapButton);
        _mapButton.Classes.Remove("quiet");
        _mapButton.Classes.Add("booth");
        _mapButton.MinHeight = manage.MinHeight = _midiCommands.MinHeight = 40;
        var header = Ui.Stack(Ui.Columns("*,Auto,Auto", _mapButton, manage, _midiCommands), _midiStatus, EditOnly(_midiPickupEnabled), _learnStatus);
        header.Spacing = 4;

        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 6 };
        Ui.Place(layout, Ui.Card(header, 8), 0);
        var profiles = Ui.Button("Controller profiles…", OpenControllerProfiles);
        profiles.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
        profiles.MinHeight = 40;
        ToolTip.SetTip(profiles, "Check detected devices, built-in controls and setup instructions");
        var details = Ui.Stack(Ui.Card(_midiFeedback, 8), profiles, Ui.Card(BuildMidiClockPanel(), 8));
        details.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top;
        Ui.Place(layout, Ui.InspectorScroll(details), 0, 1);
        return layout;
    }
    private void OpenMidiMappings(ControlTarget? target = null)
    {
        if (_midiMappingsWindow is not null)
        {
            _midiMappingsWindow.ShowMappings(target);
            _midiMappingsWindow.Activate();
            return;
        }
        var map = Ui.WithIcon(Ui.Button("Map controls", () => { SetMapping(true); Activate(); }), IconKind.Keys);
        ToolTip.SetTip(map, "Click a control in the main window, then move a knob or press a pad or key");
        var load = Ui.Button("Load…", () => _ = ImportMidiMappings()); var save = Ui.Button("Save…", () => _ = ExportMidiMappings());
        ToolTip.SetTip(load, "Adds the mappings of a file to this set");
        ToolTip.SetTip(save, "Saves these mappings for another set");
        _midiMappingsWindow = new(_engine, RestoreEdit, map, load, save);
        _midiMappingsWindow.Closed += (_, _) => _midiMappingsWindow = null;
        _midiMappingsWindow.ShowMappings(target);
        _midiMappingsWindow.ShowTool(this, undo: true);
    }

    private void CancelMidiLearn()
    {
        if (_learnTarget is null) return;
        _learnTarget = null;
        _learnStatus.Text = "Learning cancelled.";
        SetStatus(_learnStatus.Text);
    }

    private void RefreshMidiFeedback()
    {
        _midiPickupEnabled.IsChecked = _engine.Project.MidiPickupEnabled;
        if (_engine.LastMidiFeedback is not { } feedback)
        {
            _midiFeedback.Text = "No MIDI input yet";
            _midiFeedback.Foreground = Ui.Brush(StudioColors.Muted);
            return;
        }
        var source = MidiMappingsWindow.InputLabel(MidiControlKey.From(feedback.Message));
        var target = feedback.Target is null ? "No mapping" : _engine.DescribeMidiTarget(feedback.Target);
        var state = feedback.State switch
        {
            MidiInputState.Waiting => $"Pickup: move {(feedback.Message.Value/127d < feedback.TargetPosition ? "↑" : "↓")} toward {feedback.TargetPosition:P0}",
            MidiInputState.OutsideRange => "Pickup: target outside range · adjust range or use direct mode",
            MidiInputState.Unavailable when feedback.Target?.Action is ControlAction.StartLookMorph or ControlAction.LookMorph =>
                _engine.IsRecordingGesture ? "Finish the gesture recording to use Look Morph."
                : _engine.CurrentLookMorph?.IsRunning == true ? "Look Morph is already running."
                : "Select an available look pair in Perform → Morph.",
            MidiInputState.Unavailable => _engine.PerformanceLocked ? "Select a loop using Set tempo" : "Select an editable video, GIF or APNG loop",
            MidiInputState.Applied when feedback.Target?.Action == ControlAction.StartLookMorph => "Four-beat Look Morph started.",
            MidiInputState.Applied => "Control applied", _ => "Unassigned input"
        };
        _midiFeedback.Text = $"{state}\n{target}\n{source}";
        _midiFeedback.Foreground = Ui.Brush(feedback.State is MidiInputState.Waiting or MidiInputState.OutsideRange or MidiInputState.Unavailable ? StudioColors.Pending : StudioColors.Muted);
    }
}
