using Fluxelier.Core;

namespace Fluxelier.Midi;

public readonly record struct PadLed(int Note, int Channel, int Color);

/// <summary>Akai APC mini mk2 Communications Protocol v1.0. All channels here are zero-based.</summary>
public static class ApcMiniProfile
{
    public static bool IsDevice(string name) => name.Contains("APC", StringComparison.OrdinalIgnoreCase)
        && name.Contains("mini", StringComparison.OrdinalIgnoreCase)
        && (name.Contains("mk2", StringComparison.OrdinalIgnoreCase) || name.Contains("mkII", StringComparison.OrdinalIgnoreCase));

    // Hardware columns are layers. Top hardware row is clip slot 1.
    public static int NoteFor(int layer, int slot)
    {
        if (layer is < 0 or > 7 || slot is < 0 or > 7) throw new ArgumentOutOfRangeException();
        return (7 - slot) * 8 + layer;
    }

    public static ControlTarget? Resolve(MidiMessage message, MixerProject project)
    {
        if (!IsDevice(message.Device) || message.Channel != 0) return null;
        if (message.Kind == MidiMessageKind.ControlChange)
        {
            if (message.Number == 56) return new(ControlAction.MasterOpacity);
            var index = message.Number - 48;
            if (index >= 0 && index < Math.Min(8, project.Layers.Count)) return new(ControlAction.LayerOpacity, project.Layers[index].Id);
        }
        else if (message.Value > 0)
        {
            if (message.Number is >= 0 and < 64)
            {
                var layerIndex = message.Number % 8;
                var slot = project.SlotBank*MixerProject.SlotsPerBank + 7 - message.Number / 8;
                if (layerIndex < project.Layers.Count && slot < project.Layers[layerIndex].Clips.Count)
                    return new(ControlAction.LaunchClip, project.Layers[layerIndex].Id, slot);
            }
            var stopIndex = message.Number - 100;
            if (stopIndex >= 0 && stopIndex < Math.Min(8, project.Layers.Count)) return new(ControlAction.StopLayer, project.Layers[stopIndex].Id);
        }
        return null;
    }

    public static IEnumerable<PadLed> Leds(MixerProject project, IReadOnlyList<QueuedLaunch>? queued = null)
    {
        for (var column = 0; column < 8; column++)
            for (var slot = 0; slot < 8; slot++)
            {
                var layer = column < project.Layers.Count ? project.Layers[column] : null;
                var absoluteSlot = project.SlotBank*MixerProject.SlotsPerBank + slot;
                var clip = layer is not null && absoluteSlot < layer.Clips.Count ? layer.Clips[absoluteSlot] : null;
                var active = layer?.ActiveSlot == absoluteSlot && !project.Hides(layer) && !project.Blackout;
                var pending = clip is not null && queued?.Any(q => q.LayerId == layer!.Id && q.ClipId == clip.Id) == true;
                yield return new(NoteFor(column, slot), pending || active ? 6 : 0, pending ? 9 : clip?.PadColor ?? 0);
            }
    }
}
