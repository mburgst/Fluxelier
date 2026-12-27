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
    private Control BuildMidiPanel()
    {
        _midiStatus.Bind(ToolTip.TipProperty, _midiStatus.GetObservable(TextBlock.TextProperty));
        _learnStatus.Bind(ToolTip.TipProperty, _learnStatus.GetObservable(TextBlock.TextProperty));
        _learnStatus.TextWrapping = _midiFeedback.TextWrapping = TextWrapping.Wrap;
        _learnStatus.MaxLines = 2;
        _midiFeedback.TextTrimming = TextTrimming.None;
        _midiPickupEnabled.IsCheckedChanged += (_,_) => { if (!_updating) _engine.SetMidiPickup(_midiPickupEnabled.IsChecked == true); };
        ToolTip.SetTip(_midiPickupEnabled,"Avoid jumps: move absolute CC controls to the current software value before taking control. Applies to learned controls and APC faders. Off = direct response.");
        var refresh = Ui.Button("Refresh", RefreshMidi);
        ToolTip.SetTip(refresh, "Reconnect MIDI devices and reset hardware pickup positions.");
        var manage = Ui.Button("Manage mappings…", () => OpenMidiMappings());
        var cancel = EditOnly(Ui.Button("Cancel learn", CancelMidiLearn, "small"));
        cancel.MinHeight = 40;
        var pickup = Ui.Columns("*,Auto", EditOnly(_midiPickupEnabled), cancel);

        MenuItem LearnItem(string label, Func<ControlTarget> target) => EditOnly(Ui.MenuAction(label, () => Learn(target())));
        var column = LearnItem("Learn column", () => new(ControlAction.LaunchColumn, Slot: _selectedSlot));
        ToolTip.SetTip(column, "Learn the absolute column of the selected slot.");
        var previousBank = LearnItem("Learn bank ‹", () => new(ControlAction.PreviousBank));
        var nextBank = LearnItem("Learn bank ›", () => new(ControlAction.NextBank));
        ToolTip.SetTip(previousBank, "Learn a control to go to the previous eight-slot APC bank.");
        ToolTip.SetTip(nextBank, "Learn a control to go to the next eight-slot APC bank.");
        var targets = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedRight, Items = {
            LearnItem("Learn tap", () => new(ControlAction.TapTempo)), LearnItem("Learn BPM", () => new(ControlAction.Tempo)),
            LearnItem("Learn sync 1", () => new(ControlAction.SyncBeat)),
            LearnItem("Learn autopilot on / off", () => new(ControlAction.Autopilot)), LearnItem("Learn next autopilot change", () => new(ControlAction.AutopilotNext)),
            new Separator(),
            LearnItem("Learn mute layer", () => new(ControlAction.MuteLayer, _selectedLayer)), LearnItem("Learn solo layer", () => new(ControlAction.SoloLayer, _selectedLayer)),
            LearnItem("Learn stop layer", () => new(ControlAction.StopLayer, _selectedLayer)), new Separator(),
            column, LearnItem("Learn cancel queued", () => new(ControlAction.CancelQueued)),
            previousBank, nextBank } };
        var learnControls = EditOnly(new Button { Content = "Learn controls…", Flyout = targets });
        var learnFader = EditOnly(Ui.Button("Learn fader", () => Learn(new(ControlAction.LayerOpacity, _selectedLayer))));
        var osc = Ui.Button("OSC…", OpenOscControl, "small");
        refresh.MinHeight = manage.MinHeight = osc.MinHeight = 40;
        var header = Ui.Stack(Ui.Columns("Auto,*,Auto", refresh, manage, osc), _midiStatus, pickup,
            InspectorButtons(learnFader, learnControls), _learnStatus);
        header.Spacing = 4;

        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 6 };
        Ui.Place(layout, Ui.Card(header, 8), 0);
        var details = Ui.Stack(Ui.Card(_midiFeedback, 8), Ui.Card(BuildMidiClockPanel(), 8));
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
        _midiMappingsWindow = new(_engine, RestoreEdit);
        AttachBlackoutShortcut(_midiMappingsWindow);
        _midiMappingsWindow.Closed += (_, _) => _midiMappingsWindow = null;
        _midiMappingsWindow.ShowMappings(target);
        _midiMappingsWindow.ShowTool(this);
    }

    private void CancelMidiLearn()
    {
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
            MidiInputState.Unavailable => _engine.PerformanceLocked ? "Select a loop using Set tempo" : "Select an editable video or GIF loop",
            MidiInputState.Applied when feedback.Target?.Action == ControlAction.StartLookMorph => "Four-beat Look Morph started.",
            MidiInputState.Applied => "Control applied", _ => "Unassigned input"
        };
        _midiFeedback.Text = $"{state}\n{target}\n{source}";
        _midiFeedback.Foreground = Ui.Brush(feedback.State is MidiInputState.Waiting or MidiInputState.OutsideRange or MidiInputState.Unavailable ? StudioColors.Pending : StudioColors.Muted);
    }
}
