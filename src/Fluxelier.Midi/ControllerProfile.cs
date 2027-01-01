using Fluxelier.Core;

namespace Fluxelier.Midi;

/// <param name="IsControl">The light listens to a controller change instead of a note.</param>
public readonly record struct PadLed(int Note, int Channel, int Color, bool IsControl = false);

/// <summary>
/// What a known controller does without any mapping, and how its lights show the set. Fixed mappings follow public hardware
/// manuals. Configurable devices use the layouts in the guide. All channels here are zero-based. A learned mapping always comes first.
/// </summary>
public abstract class ControllerProfile
{
    public static ApcMiniProfile ApcMini { get; } = new();
    public static IReadOnlyList<ControllerProfile> All { get; } =
        [ApcMini, new ApcMiniFirstProfile(), new Apc40Profile(), new LaunchpadProfile("Launchpad Mini MK3", "LPMiniMK3", 0x0D),
            new LaunchpadProfile("Launchpad X", "LPX", 0x0C), new LaunchpadProfile("Launchpad Pro MK3", "LPProMK3", 0x0E),
            new LegacyLaunchpadProfile(LaunchpadModel.Original), new LegacyLaunchpadProfile(LaunchpadModel.S),
            new LegacyLaunchpadProfile(LaunchpadModel.Mk2), new LegacyLaunchpadProfile(LaunchpadModel.Pro),
            new NanoKontrolProfile(), new MidiMixProfile(), new TwisterProfile()];

    public static ControllerProfile? For(string device) => All.FirstOrDefault(profile => profile.IsDevice(device));
    public static ControlTarget? ResolveAny(MidiMessage message, MixerProject project) => For(message.Device)?.Resolve(message, project);

    public abstract string Name { get; }
    public abstract bool IsDevice(string device);
    public virtual bool SendsFeedback => true;

    // Match a whole model name with an optional numeric device ID. Similar models can use other layouts.
    protected static bool NamedPort(string device, string name)
    {
        if (!device.StartsWith(name, StringComparison.OrdinalIgnoreCase)) return false;
        var tail = device.AsSpan(name.Length);
        return tail.IsEmpty || tail is [' ', >= '1' and <= '9'] or [' ', '1', >= '0' and <= '6'];
    }
    /// <summary>System exclusive data without its first byte F0, sent after connecting.</summary>
    public virtual IReadOnlyList<byte[]> Greeting => [];
    /// <summary>Sent before the program lets go of the controller.</summary>
    public virtual IReadOnlyList<byte[]> Farewell => [];
    public abstract ControlTarget? Resolve(MidiMessage message, MixerProject project);
    public abstract IEnumerable<PadLed> Leds(MixerProject project, IReadOnlyList<QueuedLaunch>? queued = null);

    /// <summary>A controller with several ports has its pads and lights on the last one.</summary>
    public virtual bool Prefers(string device, IReadOnlyCollection<string> others) => true;

    protected enum PadState { Empty, Loaded, Active, Queued }

    protected static (PadState State, int Color) Pad(MixerProject project, int layerIndex, int slot, IReadOnlyList<QueuedLaunch>? queued)
    {
        var layer = layerIndex < project.Layers.Count ? project.Layers[layerIndex] : null;
        var absolute = project.SlotBank * MixerProject.SlotsPerBank + slot;
        if (layer is null || absolute >= layer.Clips.Count || layer.Clips[absolute] is not { } clip) return (PadState.Empty, 0);
        var color = clip.PadColor;
        if (queued?.Any(launch => launch.LayerId == layer.Id && launch.ClipId == clip.Id) == true) return (PadState.Queued, color);
        return (layer.ActiveSlot == absolute && !project.Hides(layer) && !project.Blackout ? PadState.Active : PadState.Loaded, color);
    }

    protected static ControlTarget? Launch(MixerProject project, int layerIndex, int slot)
    {
        var absolute = project.SlotBank * MixerProject.SlotsPerBank + slot;
        return layerIndex < project.Layers.Count && absolute < project.Layers[layerIndex].Clips.Count
            ? new(ControlAction.LaunchClip, project.Layers[layerIndex].Id, absolute) : null;
    }

    protected static ControlTarget? OfLayer(MixerProject project, ControlAction action, int layerIndex) =>
        layerIndex >= 0 && layerIndex < project.Layers.Count ? new(action, project.Layers[layerIndex].Id) : null;

    // Akai and Novation use the same palette: each hue has a full color with two darker ones behind it.
    protected const int QueuedColor = 9;
    protected static int Dim(int color) => color is >= 5 and <= 58 && color % 4 == 1 ? color + 2 : color;
}

/// <summary>Akai APC mini mk2 Communications Protocol v1.0. Hardware columns are layers, the top hardware row is clip slot 1.</summary>
public sealed class ApcMiniProfile : ControllerProfile
{
    public override string Name => "APC mini mk2";

    public override bool IsDevice(string device) => device.Contains("APC", StringComparison.OrdinalIgnoreCase)
        && device.Contains("mini", StringComparison.OrdinalIgnoreCase)
        && (device.Contains("mk2", StringComparison.OrdinalIgnoreCase) || device.Contains("mkII", StringComparison.OrdinalIgnoreCase));

    // Official introduction handshake, app version 0.1.0.
    public override IReadOnlyList<byte[]> Greeting { get; } = [[0x47, 0x7F, 0x4F, 0x60, 0x00, 0x04, 0x00, 0x00, 0x01, 0x00, 0xF7]];

    public static int NoteFor(int layer, int slot)
    {
        if (layer is < 0 or > 7 || slot is < 0 or > 7) throw new ArgumentOutOfRangeException();
        return (7 - slot) * 8 + layer;
    }

    public override ControlTarget? Resolve(MidiMessage message, MixerProject project)
    {
        if (!IsDevice(message.Device) || message.Channel != 0) return null;
        if (message.Kind == MidiMessageKind.ControlChange)
            return message.Number == 56 ? new(ControlAction.MasterOpacity) : message.Number is >= 48 and < 56 ? OfLayer(project, ControlAction.LayerOpacity, message.Number - 48) : null;
        if (message.Value == 0) return null;
        return message.Number is >= 0 and < 64 ? Launch(project, message.Number % 8, 7 - message.Number / 8)
            : message.Number is >= 100 and < 108 ? OfLayer(project, ControlAction.StopLayer, message.Number - 100) : null;
    }

    public override IEnumerable<PadLed> Leds(MixerProject project, IReadOnlyList<QueuedLaunch>? queued = null)
    {
        for (var column = 0; column < 8; column++)
            for (var slot = 0; slot < 8; slot++)
            {
                // The channel sets the brightness: 0 is the darkest, 6 the full one.
                var (state, color) = Pad(project, column, slot, queued);
                yield return new(NoteFor(column, slot), state is PadState.Active or PadState.Queued ? 6 : 0, state == PadState.Queued ? QueuedColor : color);
            }
    }
}

/// <summary>Akai APCmini Communications Protocol. The first model has green, red and yellow lights and the same grid.</summary>
public sealed class ApcMiniFirstProfile : ControllerProfile
{
    private const int Off = 0, Green = 1, GreenBlinking = 2, Yellow = 5;
    public override string Name => "APC mini";

    public override bool IsDevice(string device) => device.Contains("APC", StringComparison.OrdinalIgnoreCase)
        && device.Contains("mini", StringComparison.OrdinalIgnoreCase) && !ApcMini.IsDevice(device);

    public override ControlTarget? Resolve(MidiMessage message, MixerProject project)
    {
        if (!IsDevice(message.Device) || message.Channel != 0) return null;
        if (message.Kind == MidiMessageKind.ControlChange)
            return message.Number == 56 ? new(ControlAction.MasterOpacity) : message.Number is >= 48 and < 56 ? OfLayer(project, ControlAction.LayerOpacity, message.Number - 48) : null;
        if (message.Value == 0) return null;
        return message.Number is >= 0 and < 64 ? Launch(project, message.Number % 8, 7 - message.Number / 8)
            : message.Number is >= 64 and < 72 ? OfLayer(project, ControlAction.StopLayer, message.Number - 64) : null;
    }

    public override IEnumerable<PadLed> Leds(MixerProject project, IReadOnlyList<QueuedLaunch>? queued = null)
    {
        for (var column = 0; column < 8; column++)
            for (var slot = 0; slot < 8; slot++)
                yield return new(ApcMiniProfile.NoteFor(column, slot), 0, Pad(project, column, slot, queued).State switch
                {
                    PadState.Active => Green, PadState.Queued => GreenBlinking, PadState.Loaded => Yellow, _ => Off
                });
    }
}

/// <summary>
/// Akai APC40 Mk2 Communications Protocol v1.2. Tracks are layers and the five rows are the first five slots of the bank, so the
/// faders lie below the clips that they mix. Mode 2 leaves all lights to the program.
/// </summary>
public sealed class Apc40Profile : ControllerProfile
{
    private const int Rows = 5, ClipStop = 0x34, Solid = 0, Pulsing = 9, Blinking = 14;
    public override string Name => "APC40 mkII";
    public override bool IsDevice(string device) => device.Contains("APC40", StringComparison.OrdinalIgnoreCase) &&
        (device.Contains("mkII", StringComparison.OrdinalIgnoreCase) || device.Contains("mk2", StringComparison.OrdinalIgnoreCase));
    public override IReadOnlyList<byte[]> Greeting { get; } = [[0x47, 0x7F, 0x29, 0x60, 0x00, 0x04, 0x42, 0x00, 0x01, 0x00, 0xF7]];
    public override IReadOnlyList<byte[]> Farewell { get; } = [[0x47, 0x7F, 0x29, 0x60, 0x00, 0x04, 0x40, 0x00, 0x01, 0x00, 0xF7]];

    public static int NoteFor(int layer, int slot) => (Rows - 1 - slot) * 8 + layer;

    public override ControlTarget? Resolve(MidiMessage message, MixerProject project)
    {
        if (!IsDevice(message.Device)) return null;
        if (message.Kind == MidiMessageKind.ControlChange) return message.Number switch
        {
            0x07 => OfLayer(project, ControlAction.LayerOpacity, message.Channel),
            0x0E => new(ControlAction.MasterOpacity),
            0x0F => new(ControlAction.Crossfade),
            >= 0x30 and < 0x38 => new(ControlAction.MacroValue, MacroId: project.Performance.Macros[message.Number - 0x30].Id),
            _ => null
        };
        if (message.Value == 0) return null;
        return message.Number switch
        {
            >= 0 and < Rows * 8 => Launch(project, message.Number % 8, Rows - 1 - message.Number / 8),
            ClipStop => OfLayer(project, ControlAction.StopLayer, message.Channel),
            0x51 => new(ControlAction.StopAll),
            >= 0x52 and < 0x52 + Rows => new(ControlAction.LaunchColumn, Slot: project.SlotBank * MixerProject.SlotsPerBank + message.Number - 0x52),
            0x3C => new(ControlAction.PreviousBank),
            0x3D => new(ControlAction.NextBank),
            _ => null
        };
    }

    public override IEnumerable<PadLed> Leds(MixerProject project, IReadOnlyList<QueuedLaunch>? queued = null)
    {
        for (var column = 0; column < 8; column++)
            for (var slot = 0; slot < Rows; slot++)
            {
                var (state, color) = Pad(project, column, slot, queued);
                yield return new(NoteFor(column, slot), state switch { PadState.Active => Pulsing, PadState.Queued => Blinking, _ => Solid },
                    state switch { PadState.Loaded => Dim(color), PadState.Queued => QueuedColor, _ => color });
            }
    }
}

/// <summary>
/// Novation Launchpads of the third generation in Programmer mode, after their Programmer's Reference Manuals. The pads look like the
/// matrix on the screen: rows are layers, columns are slots. The buttons on the right stop their layer.
/// </summary>
public sealed class LaunchpadProfile(string name, string port, byte model) : ControllerProfile
{
    private const int Solid = 0, Flashing = 1, Pulsing = 2, StopColor = 7;
    public override string Name => name;
    public override bool IsDevice(string device) => device.Contains(port, StringComparison.OrdinalIgnoreCase);
    public override IReadOnlyList<byte[]> Greeting { get; } = [[0x00, 0x20, 0x29, 0x02, model, 0x0E, 0x01, 0xF7]];
    public override IReadOnlyList<byte[]> Farewell { get; } = [[0x00, 0x20, 0x29, 0x02, model, 0x0E, 0x00, 0xF7]];

    // Windows numbers the second port. The first one belongs to audio workstations.
    public override bool Prefers(string device, IReadOnlyCollection<string> others) =>
        IsSecond(device) || !others.Any(other => IsDevice(other) && IsSecond(other));
    private static bool IsSecond(string device) => device.StartsWith("MIDIIN2", StringComparison.OrdinalIgnoreCase) ||
        device.StartsWith("MIDIOUT2", StringComparison.OrdinalIgnoreCase);

    public static int NoteFor(int layer, int slot) => (8 - layer) * 10 + slot + 1;

    public override ControlTarget? Resolve(MidiMessage message, MixerProject project)
    {
        // Release CC buttons through ApplyMidi so the next press can fire.
        if (!IsDevice(message.Device) || message.Channel != 0 || message is { Kind: MidiMessageKind.Note, Value: 0 }) return null;
        var (row, column) = (message.Number / 10, message.Number % 10);
        if (message.Kind == MidiMessageKind.Note) return row is >= 1 and <= 8 && column is >= 1 and <= 8 ? Launch(project, 8 - row, column - 1) : null;
        return message.Number switch
        {
            93 => new(ControlAction.PreviousBank),
            94 => new(ControlAction.NextBank),
            _ when column == 9 && row is >= 1 and <= 8 => OfLayer(project, ControlAction.StopLayer, 8 - row),
            _ => null
        };
    }

    public override IEnumerable<PadLed> Leds(MixerProject project, IReadOnlyList<QueuedLaunch>? queued = null)
    {
        for (var layer = 0; layer < 8; layer++)
        {
            for (var slot = 0; slot < 8; slot++)
            {
                var (state, color) = Pad(project, layer, slot, queued);
                yield return new(NoteFor(layer, slot), state switch { PadState.Active => Pulsing, PadState.Queued => Flashing, _ => Solid },
                    state switch { PadState.Loaded => Dim(color), PadState.Queued => QueuedColor, _ => color });
            }
            yield return new((8 - layer) * 10 + 9, Solid, layer < project.Layers.Count && project.Layers[layer].ActiveClip is not null ? StopColor : 0, IsControl: true);
        }
        foreach (var arrow in new[] { 93, 94 }) yield return new(arrow, Solid, project.Layers.Any(layer => layer.Clips.Count > MixerProject.SlotsPerBank) ? 1 : 0, IsControl: true);
    }
}
