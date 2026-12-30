using Fluxelier.Core;

namespace Fluxelier.Midi;

public enum LaunchpadModel { Original, S, Mk2, Pro }

/// <summary>Novation X-Y, Session and standalone Programmer layouts. The user selects the layout on the device.</summary>
public sealed class LegacyLaunchpadProfile(LaunchpadModel model) : ControllerProfile
{
    public LaunchpadModel Model => model;
    private bool Classic => Model is LaunchpadModel.Original or LaunchpadModel.S;
    private bool Pro => Model == LaunchpadModel.Pro;
    private int Left => Pro ? 93 : 106;

    public override string Name => Model switch
    {
        LaunchpadModel.Original => "Launchpad MK1",
        LaunchpadModel.S => "Launchpad S",
        LaunchpadModel.Mk2 => "Launchpad MK2",
        LaunchpadModel.Pro => "Launchpad Pro MK1",
        _ => throw new ArgumentOutOfRangeException(nameof(Model))
    };

    public override bool IsDevice(string device)
    {
        if (Model == LaunchpadModel.Original)
            return device.Equals("Launchpad", StringComparison.OrdinalIgnoreCase) || NamedPort(device, Name);
        if (!Pro) return NamedPort(device, Name);
        // Port 1 is for the DAW. Port 3 is a MIDI interface to unrelated equipment.
        if (!device.EndsWith(')')) return false;
        int offset;
        if (device.StartsWith("MIDIIN2 (", StringComparison.OrdinalIgnoreCase)) offset = 9;
        else if (device.StartsWith("MIDIOUT2 (", StringComparison.OrdinalIgnoreCase)) offset = 10;
        else return false;
        var inner = device[offset..^1];
        return NamedPort(inner, "Launchpad Pro") || NamedPort(inner, Name);
    }

    private int Note(int row, int column) => Classic ? 16 * row + column : LaunchpadProfile.NoteFor(row, column);

    public override ControlTarget? Resolve(MidiMessage message, MixerProject project)
    {
        if (!IsDevice(message.Device) || message.Channel != 0 || message.Number is < 0 or > 127) return null;
        if (message.Kind == MidiMessageKind.ControlChange)
        {
            // Keep the release so ApplyMidi can rearm its one-press gate.
            if (message.Number == Left) return new(ControlAction.PreviousBank);
            if (message.Number == Left + 1) return new(ControlAction.NextBank);
        }
        else if (message.Kind != MidiMessageKind.Note || message.Value == 0) return null;

        var row = Classic ? message.Number / 16 : 8 - message.Number / 10;
        var column = Classic ? message.Number % 16 : message.Number % 10 - 1;
        if (row is < 0 or >= 8) return null;
        if (column == 8 && (message.Kind == MidiMessageKind.ControlChange) == Pro)
            return OfLayer(project, ControlAction.StopLayer, row);
        return message.Kind == MidiMessageKind.Note && column is >= 0 and < 8 ? Launch(project, row, column) : null;
    }

    public override IEnumerable<PadLed> Leds(MixerProject project, IReadOnlyList<QueuedLaunch>? queued = null)
    {
        for (var row = 0; row < 8; row++)
        {
            for (var column = 0; column < 8; column++)
            {
                var (state, color) = Pad(project, row, column, queued);
                // Only MK2 uses alternate MIDI channels for flash and pulse.
                var channel = Model != LaunchpadModel.Mk2 ? 0 : state switch
                {
                    PadState.Active => 2, PadState.Queued => 1, _ => 0
                };
                var light = Classic ? state switch
                {
                    PadState.Active => 60, PadState.Queued => 15, PadState.Loaded => 63, _ => 0
                } : state switch
                {
                    PadState.Active when Pro => 21,
                    PadState.Queued => QueuedColor,
                    PadState.Loaded => Dim(color),
                    _ => color
                };
                yield return new(Note(row, column), channel, light);
            }
            var running = row < project.Layers.Count && project.Layers[row].ActiveClip is not null;
            yield return new(Note(row, 8), 0, running ? Classic ? 15 : 7 : 0, Pro);
        }
        var arrow = Classic ? 60 : 21;
        yield return new(Left, 0, project.SlotBank > 0 ? arrow : 0, true);
        var next = (project.SlotBank + 1) * MixerProject.SlotsPerBank;
        yield return new(Left + 1, 0, project.Layers.Any(l => l.Clips.Count > next) ? arrow : 0, true);
    }
}

/// <summary>Fluxelier's CC layout for the Korg nanoKONTROL2. Leave its output port and button lamps to the device.</summary>
public sealed class NanoKontrolProfile : ControllerProfile
{
    public override string Name => "nanoKONTROL2";
    public override bool SendsFeedback => false;
    public override bool IsDevice(string device) => NamedPort(device, Name) ||
        NamedPort(device, "nanoKONTROL2 SLIDER/KNOB") || NamedPort(device, "KORG nanoKONTROL2");

    public override ControlTarget? Resolve(MidiMessage message, MixerProject project)
    {
        if (!IsDevice(message.Device) || message.Kind != MidiMessageKind.ControlChange || message.Channel != 0) return null;
        return message.Number switch
        {
            >= 0 and < 8 => OfLayer(project, ControlAction.LayerOpacity, message.Number),
            >= 16 and < 24 => new(ControlAction.MacroValue, MacroId: project.Performance.Macros[message.Number - 16].Id),
            >= 32 and < 40 => OfLayer(project, ControlAction.SoloLayer, message.Number - 32),
            >= 48 and < 56 => OfLayer(project, ControlAction.MuteLayer, message.Number - 48),
            58 => new(ControlAction.PreviousBank),
            59 => new(ControlAction.NextBank),
            _ => null
        };
    }

    public override IEnumerable<PadLed> Leds(MixerProject project, IReadOnlyList<QueuedLaunch>? queued = null) => [];
}
