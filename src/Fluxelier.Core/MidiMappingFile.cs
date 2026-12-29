using System.Text.Json;
using System.Text.Json.Serialization;

namespace Fluxelier.Core;

/// <summary>Where a target is, not which one it is. So the mapping of a controller also fits another set with the same arrangement.</summary>
/// <param name="Layer">Row of the layer. For a group effect 0 is A, 1 is B and 2 onwards follow the layer group list.</param>
/// <param name="Effect">Place in its chain.</param>
public sealed record PortableTarget(ControlAction Action, int? Layer = null, int Slot = 0, EffectScope? Scope = null, int? Effect = null,
    EffectKind? Kind = null, string? Parameter = null, int? Macro = null);

public sealed record PortableBinding(string Device, MidiMessageKind Kind, int Channel, int Number, PortableTarget Target,
    double Minimum = 0, double Maximum = 1, bool Inverted = false, MidiEncoding Encoding = MidiEncoding.Absolute);

/// <summary>The MIDI and key mappings of a set, without its identities.</summary>
public sealed record MidiMappingFile(int Version, IReadOnlyList<PortableBinding> Bindings)
{
    public const int CurrentVersion = 1, MaximumBindings = 4096, MaximumBytes = 4 * 1024 * 1024;
    public const string Extension = ".midimap.json";
    private static readonly JsonSerializerOptions Options = new()
    { WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault, Converters = { new JsonStringEnumConverter() } };

    public static MidiMappingFile From(MixerProject project) => new(CurrentVersion, project.MidiBindings.Select(binding =>
        Describe(project, binding.Target) is { } target
            ? new PortableBinding(binding.Device, binding.Kind, binding.Channel, binding.Number, target, binding.Minimum, binding.Maximum, binding.Inverted, binding.Encoding) : null)
        .OfType<PortableBinding>().ToArray());

    private static PortableTarget? Describe(MixerProject project, ControlTarget target)
    {
        if (target.EffectId is { } id)
        {
            foreach (var (scope, layer, slot, chain) in Chains(project))
                if (chain.FindIndex(effect => effect.Id == id) is var place and >= 0)
                    return new(target.Action, layer, slot, scope, place, chain[place].Kind, target.ParameterKey);
            return null;
        }
        int? row = null, macro = null;
        if (target.LayerId is { } layerId && (row = Index(project.Layers.FindIndex(layer => layer.Id == layerId))) is null) return null;
        if (target.MacroId is { } macroId && (macro = Index(project.Performance.Macros.FindIndex(entry => entry.Id == macroId))) is null) return null;
        return new(target.Action, row, target.Slot, Macro: macro);
        static int? Index(int found) => found < 0 ? null : found;
    }

    private static IEnumerable<(EffectScope Scope, int? Layer, int Slot, List<EffectDefinition> Chain)> Chains(MixerProject project)
    {
        yield return (EffectScope.Master, null, 0, project.MasterEffects);
        yield return (EffectScope.Group, 0, 0, project.Show.A.Effects);
        yield return (EffectScope.Group, 1, 0, project.Show.B.Effects);
        for (var index = 0; index < project.LayerGroups.Count; ++index)
            yield return (EffectScope.Group, index + 2, 0, project.LayerGroups[index].Effects);
        for (var row = 0; row < project.Layers.Count; row++)
        {
            yield return (EffectScope.Layer, row, 0, project.Layers[row].Effects);
            for (var slot = 0; slot < project.Layers[row].Clips.Count; slot++)
                if (project.Layers[row].Clips[slot] is { } clip) yield return (EffectScope.Clip, row, slot, clip.Effects);
        }
    }

    /// <summary>Finds the target in another set. An effect that moved within its chain is found by its kind.</summary>
    internal static ControlTarget? Find(MixerProject project, PortableTarget target)
    {
        if (target.Effect is { } place)
        {
            var chain = Chains(project).FirstOrDefault(entry => entry.Scope == target.Scope && entry.Layer == target.Layer && entry.Slot == target.Slot).Chain;
            var effect = chain?.ElementAtOrDefault(place) is { } same && same.Kind == target.Kind ? same : chain?.FirstOrDefault(entry => entry.Kind == target.Kind);
            if (effect is null) return null;
            // The layer is part of an effect target only for old bindings, so it stays out here.
            return new(target.Action, EffectId: effect.Id, ParameterKey: target.Parameter);
        }
        var layer = target.Layer is { } row ? project.Layers.ElementAtOrDefault(row)?.Id : null;
        var macro = target.Macro is { } index ? project.Performance.Macros.ElementAtOrDefault(index)?.Id : null;
        return target.Layer is not null && layer is null || target.Macro is not null && macro is null ? null : new(target.Action, layer, target.Slot, MacroId: macro);
    }

    public static async Task<MidiMappingFile> LoadAsync(string path, CancellationToken cancellation = default)
    {
        var bytes = await AtomicFile.ReadBoundedAsync(path, MaximumBytes, "The mapping file is too large.", cancellation);
        MidiMappingFile? file;
        try { file = JsonSerializer.Deserialize<MidiMappingFile>(bytes, Options); }
        catch (Exception error) when (error is JsonException or NotSupportedException) { throw new InvalidDataException("This is not a mapping file.", error); }
        if (file is not { Version: CurrentVersion, Bindings: { Count: <= MaximumBindings } bindings } || bindings.Any(binding => binding?.Target is null))
            throw new InvalidDataException("This is not a mapping file.");
        return file;
    }

    public Task SaveAsync(string path, CancellationToken cancellation = default) =>
        AtomicFile.ReplaceAsync(Path.GetFullPath(path), JsonSerializer.SerializeToUtf8Bytes(this, Options), cancellation);
}

public sealed partial class MixerEngine
{
    /// <summary>Adds the mappings of a file. A control that already has a mapping gets the new one.</summary>
    /// <returns>How many mappings found their target and how many did not, or null if the set cannot be edited.</returns>
    public (int Added, int Missing)? ImportMidiMappings(MidiMappingFile file)
    {
        if (PerformanceLocked) return null;
        var before = Project.MidiBindings.ToArray();
        var result = before.ToDictionary(MidiControlKey.From);
        var (added, missing) = (0, 0);
        foreach (var entry in file.Bindings)
        {
            var message = new MidiMessage(entry.Device, entry.Kind, entry.Channel, entry.Number, 0);
            var valid = entry is { Minimum: >= 0, Maximum: <= 1 } && entry.Minimum <= entry.Maximum && Enum.IsDefined(entry.Encoding) && IsValidMidiMessage(message);
            if (!valid || MidiMappingFile.Find(Project, entry.Target) is not { } target || !IsValidMidiTarget(target) ||
                target.Action == ControlAction.LookMorph && entry.Kind != MidiMessageKind.ControlChange ||
                result.Count >= MidiMappingFile.MaximumBindings && !result.ContainsKey(MidiControlKey.From(message))) { missing++; continue; }
            result[MidiControlKey.From(message)] = new(entry.Device, entry.Kind, entry.Channel, entry.Number, target, entry.Minimum, entry.Maximum, entry.Inverted, entry.Encoding);
            added++;
        }
        if (added == 0) return (0, missing);
        Project.MidiBindings = [.. result.Values];
        RecordMidiEdit("Import MIDI mappings", before);
        return (added, missing);
    }
}
