using System.Collections.Immutable;

namespace Fluxelier.Core;

public enum PatchNodeKind { Input, Effect, Mix, Output }

public sealed record PatchPin(Guid? From = null, double Level = 1);

// A located wiring issue points to an inlet, or to the outlet when InputIndex is null.
public sealed record PatchIssue(string Message, Guid? NodeId = null, int? InputIndex = null);

public sealed record PatchNode(PatchNodeKind Kind, double X, double Y)
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid? ResourceId { get; init; }
    public string? Generator { get; init; }
    public EffectPresetStage? Effect { get; init; }
    public BlendMode Blend { get; init; }
    public ImmutableArray<PatchPin> Inputs { get; init; } = [];
}

public sealed record NodePatch(ImmutableArray<PatchNode> Nodes, int Shortcut = 0)
{
    public const int MaximumInputs = 8;
    public const int MaximumNodes = 32;
    public const int MaximumTargets = 10;

    public bool HasSameContent(NodePatch other) => Shortcut == other.Shortcut && MatchesNodes(other, comparePositions: true);

    public bool HasSameSignal(NodePatch other) => MatchesNodes(other, comparePositions: false);

    private bool MatchesNodes(NodePatch other, bool comparePositions)
    {
        if (Nodes.Length != other.Nodes.Length) return false;
        for (var i = 0; i < Nodes.Length; i++)
        {
            var node = Nodes[i];
            var next = other.Nodes[i];
            if (ReferenceEquals(node, next)) continue;
            if (comparePositions && (node.X != next.X || node.Y != next.Y) ||
                node with { X = next.X, Y = next.Y, Inputs = next.Inputs, Effect = next.Effect } != next ||
                !node.Inputs.AsSpan().SequenceEqual(next.Inputs.AsSpan()) || !SameEffect(node.Effect, next.Effect))
                return false;
        }
        return true;
    }

    private static bool SameEffect(EffectPresetStage? left, EffectPresetStage? right)
    {
        if (left == right) return true;
        if (left is null || right is null ||
            left with { Parameters = right.Parameters, CustomPalette = right.CustomPalette } != right) return false;
        if (left.CustomPalette != right.CustomPalette &&
            (left.CustomPalette is not { } a || right.CustomPalette is not { } b ||
             a.Name != b.Name || !a.Colors.AsSpan().SequenceEqual(b.Colors.AsSpan()))) return false;

        // A knob returned to its catalog default may now have an explicit value in the draft.
        static bool MatchesValues(EffectPresetStage stage, EffectPresetStage other) =>
            stage.Parameters.All(pair => other.Parameters.TryGetValue(pair.Key, out var value)
                ? value == pair.Value : EffectParameters.Get(stage.Kind, pair.Key)?.Default == pair.Value);
        return left.Parameters == right.Parameters || MatchesValues(left, right) && MatchesValues(right, left);
    }

    public static bool SupportsSource(SourceKind kind) =>
        kind is SourceKind.Image or SourceKind.Video or SourceKind.Gif or SourceKind.Generator;

    public static bool SupportsResource(MediaResource resource) => SupportsSource(resource.Kind) &&
        (resource.Kind != SourceKind.Generator || GeneratorCatalog.Names.Contains(resource.Source) && !GeneratorCatalog.HasSettings(resource.Source));

    public static bool SupportsEffect(EffectKind kind) => Enum.IsDefined(kind) &&
        !TemporalEffects.Supports(kind) && !ModelDepthEffects.Supports(kind) && kind is not (
            EffectKind.HandCutout or EffectKind.ImageMask or EffectKind.CubeLut or EffectKind.IsfFilter or EffectKind.Displacement);

    public NodePatch Duplicate()
    {
        var ids = Nodes.ToDictionary(node => node.Id, _ => Guid.NewGuid());
        return new(Nodes.Select(node => node with
        {
            Id = ids[node.Id],
            Inputs = node.Inputs.Select(pin => pin with { From = pin.From is { } from ? ids[from] : null }).ToImmutableArray()
        }).ToImmutableArray());
    }

    public static EffectDefinition CreateEffect(PatchNode node)
    {
        var stage = node.Effect!;
        return new()
        {
            Id = node.Id, Kind = stage.Kind, Amount = stage.Amount, Mix = stage.Mix, MixBlend = stage.MixBlend, Enabled = stage.Enabled,
            Parameters = stage.Parameters, CustomPalette = stage.CustomPalette
        };
    }

    public PatchPlan Compile(IReadOnlyDictionary<Guid, MediaResource> resources)
    {
        if (BuildPlan(resources, out var plan) is { } issue) throw new InvalidDataException(issue.Message);
        return plan!;
    }

    internal PatchIssue? BuildPlan(IReadOnlyDictionary<Guid, MediaResource> resources, out PatchPlan? plan)
    {
        plan = null;
        if (Nodes.IsDefaultOrEmpty || Nodes.Length > MaximumNodes || Shortcut is < 0 or > 8)
            return new($"A patch needs 2–{MaximumNodes} nodes and an optional shortcut from 1 to 8.");
        var byId = new Dictionary<Guid, PatchNode>();
        PatchNode? output = null;
        var inputCount = 0;
        foreach (var node in Nodes)
        {
            if (node is null || node.Id == Guid.Empty || !byId.TryAdd(node.Id, node) ||
                !double.IsFinite(node.X) || !double.IsFinite(node.Y) ||
                node.X is < 0 or > 8000 || node.Y is < 0 or > 8000 || node.Inputs.IsDefault ||
                !Enum.IsDefined(node.Blend) || node.Kind != PatchNodeKind.Mix && node.Blend != BlendMode.Normal ||
                node.Kind != PatchNodeKind.Input && (node.ResourceId is not null || node.Generator is not null) ||
                node.Kind != PatchNodeKind.Effect && node.Effect is not null)
                return new("Invalid patch node.");
            switch (node.Kind)
            {
                case PatchNodeKind.Input when node.Inputs.IsEmpty:
                    if (node.ResourceId is { } resourceId
                        ? node.Generator is not null || !resources.TryGetValue(resourceId, out var resource) || !SupportsResource(resource)
                        : node.Generator is not { } generator || !GeneratorCatalog.Names.Contains(generator) || GeneratorCatalog.HasSettings(generator))
                        return new("Choose a supported media source for each input.");
                    inputCount++;
                    break;
                case PatchNodeKind.Effect when node.Inputs.Length == 1 && node.Effect is { } effect && SupportsEffect(effect.Kind):
                    if (effect.ImageMask is not null || effect.Lut is not null || effect.Isf is not null || effect.DisplacementMap is not null)
                        return new("This effect resource is unavailable inside a patch.");
                    try { EffectPresetStorage.ValidateEffects([CreateEffect(node)]); }
                    catch (InvalidDataException error) { return new(error.Message); }
                    break;
                case PatchNodeKind.Mix when node.Inputs.Length is >= 2 and <= MaximumInputs:
                    break;
                case PatchNodeKind.Output when node.Inputs.Length == 1 && output is null:
                    output = node;
                    break;
                default:
                    return new("Invalid patch node or port count. Use a single Layer Output.");
            }
        }
        if (output is null || inputCount > MaximumInputs)
            return new($"Connect 1–{MaximumInputs} media inputs to one Layer Output.");
        var remaining = Nodes.ToDictionary(node => node.Id, _ => 0);
        foreach (var node in Nodes)
        {
            var wires = 0;
            foreach (var pin in node.Inputs)
            {
                if (pin is null || !double.IsFinite(pin.Level) || pin.Level is < 0 or > 1 ||
                    node.Kind != PatchNodeKind.Mix && pin.Level != 1)
                    return new("Invalid patch input level.");
                if (pin.From is not { } from) continue;
                if (!byId.TryGetValue(from, out var source) || source.Kind == PatchNodeKind.Output)
                    return new("A cable references a missing or invalid output.");
                remaining[from]++;
                wires++;
            }
            if (node.Kind != PatchNodeKind.Input && wires < (node.Kind == PatchNodeKind.Mix ? 2 : 1))
            {
                var open = Enumerable.Range(0, node.Inputs.Length).First(i => node.Inputs[i].From is null);
                var message = node.Kind == PatchNodeKind.Mix
                    ? wires == 0 ? "Connect two mix inputs." : "Connect a second mix input."
                    : "Connect a source to this input.";
                return new(message, node.Id, open);
            }
        }
        var order = new List<PatchNode>();
        var visiting = new HashSet<Guid>();
        var done = new HashSet<Guid>();
        bool Visit(PatchNode node)
        {
            if (done.Contains(node.Id)) return true;
            if (!visiting.Add(node.Id)) return false;
            foreach (var pin in node.Inputs)
                if (pin.From is { } from && !Visit(byId[from])) return false;
            visiting.Remove(node.Id);
            done.Add(node.Id);
            order.Add(node);
            return true;
        }
        if (!Visit(output)) return new("A cable creates a loop.");
        if (order.Count != Nodes.Length)
        {
            // Reconnecting the last node of a detached branch restores all its upstream connections.
            var end = Nodes.FirstOrDefault(node => !done.Contains(node.Id) && remaining[node.Id] == 0);
            return end is null ? new("A detached branch contains a loop.")
                : new("Reconnect this branch to the output path or remove it.", end.Id);
        }

        var steps = ImmutableArray.CreateBuilder<PatchStep>(order.Count);
        var targets = new Dictionary<Guid, int>();
        var free = new SortedSet<int>();
        var targetCount = 0;
        for (var index = 0; index < order.Count; index++)
        {
            var node = order[index];
            var inputs = ImmutableArray.CreateBuilder<PatchStepInput>();
            foreach (var pin in node.Inputs)
            {
                if (pin.From is not { } from) continue;
                var target = targets[from];
                inputs.Add(new(target, pin.Level));
                if (--remaining[from] == 0 && target != PatchPlan.WorkingImage) free.Add(target);
            }
            var destination = PatchPlan.WorkingImage;
            if (node.Kind != PatchNodeKind.Output)
            {
                // Only an immediate, single-input consumer can keep using the current working image.
                // A mix needs every contributing image available while it composites in socket order.
                var next = order[index + 1];
                var passesDirectly = remaining[node.Id] == 1 && next.Kind is PatchNodeKind.Effect or PatchNodeKind.Output &&
                    next.Inputs[0].From == node.Id;
                if (!passesDirectly)
                {
                    if (free.Count == 0) destination = targetCount++;
                    else { destination = free.Min; free.Remove(destination); }
                }
                targets.Add(node.Id, destination);
            }
            steps.Add(new(node, destination, inputs.ToImmutable(), node.Effect is null ? [] : [CreateEffect(node)]));
        }
        if (targetCount > MaximumTargets) return new("This layout keeps too many image branches open. Combine branches earlier.");
        plan = new(steps.MoveToImmutable(), targetCount);
        return null;
    }
}

public sealed record PatchStepInput(int Target, double Level);
public sealed record PatchStep(PatchNode Node, int Target, ImmutableArray<PatchStepInput> Inputs, ImmutableArray<EffectDefinition> Effects);
public sealed record PatchPlan(ImmutableArray<PatchStep> Steps, int TargetCount)
{
    public const int WorkingImage = -1;
}

public sealed partial class MixerEngine
{
    public static string? CheckPatchName(string? name) =>
        name is not null && ValidName(name) ? null : "Enter a patch name of 1–128 characters.";

    public ClipPlacementResult InsertPatch(Guid layerId, int slot, string name, NodePatch patch, BlendMode blend = BlendMode.Normal)
    {
        if (CheckPatchName(name) is { } error) return ClipPlacementResult.Failed(error);
        return InsertClips(layerId, slot, [new()
        {
            Name = name.Trim(), Kind = SourceKind.Patch, Source = "patch", Patch = patch, PadColor = 57, Blend = blend
        }]);
    }

    public string? CheckPatch(NodePatch patch, Guid? except = null) => InspectPatch(patch, except)?.Message;

    public PatchIssue? InspectPatch(NodePatch patch, Guid? except = null)
    {
        if (Project.Mode != SetMode.Vj) return new("Patches are available in VJ sets.");
        if (patch.BuildPlan(Project.Resources.ToDictionary(resource => resource.Id), out _) is { } issue) return issue;
        if (CheckPatchShortcut(patch.Shortcut, except) is { } conflict) return new(conflict);
        var ids = patch.Nodes.Select(node => node.Id).ToHashSet();
        if (OtherPatches(except).SelectMany(other => other.Nodes).Any(node => ids.Contains(node.Id)))
            return new("These nodes are already part of another patch.");
        return null;
    }

    private IEnumerable<NodePatch> OtherPatches(Guid? except) => Project.Layers.SelectMany(layer => layer.Clips)
        .Where(clip => clip?.Id != except).Select(clip => clip?.Patch).OfType<NodePatch>();

    public string? CheckPatchShortcut(int shortcut, Guid? except = null) =>
        shortcut != 0 && OtherPatches(except).Any(other => other.Shortcut == shortcut)
            ? $"Alt+{shortcut} is already assigned to another patch." : null;

    public string? EditPatch(Guid layerId, ClipDefinition clip, NodePatch expected, string name, NodePatch patch)
    {
        if (PerformanceLocked) return PerformanceLockMessage;
        if (Find(layerId)?.Clips.Any(candidate => ReferenceEquals(candidate, clip)) != true || !ReferenceEquals(clip.Patch, expected))
            return "This patch changed. Open the editor again.";
        if (CheckPatchName(name) is { } nameError) return nameError;
        if (CheckPatch(patch, clip.Id) is { } error) return error;
        if (clip.Name == name.Trim() && expected.HasSameContent(patch))
            return null;
        var previousName = clip.Name;
        void Apply(string value, NodePatch graph)
        {
            clip.Name = value;
            clip.Patch = graph;
            Changed?.Invoke(ChangeKind.Structure);
        }
        Apply(name.Trim(), patch);
        RecordEdit("Edit node patch", () => Apply(previousName, expected), () => Apply(name.Trim(), patch));
        return null;
    }
}
