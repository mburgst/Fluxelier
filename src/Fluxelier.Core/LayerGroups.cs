using System.Text.Json.Serialization;

namespace Fluxelier.Core;

/// <summary>An isolated stack of layers. A/B routing remains on each layer.</summary>
public sealed class LayerGroup
{
    public const int Limit = 8, MaxDepth = 3;
    public Guid Id { get; init; } = Guid.NewGuid();
    [JsonInclude] public string Name { get; internal set; } = "Group";
    [JsonInclude] public Guid? ParentId { get; internal set; }
    [JsonInclude] public BlendMode Blend { get; internal set; }
    [JsonInclude] public double Opacity { get; internal set; } = 1;
    [JsonInclude] public bool Muted { get; internal set; }
    [JsonInclude] public bool Solo { get; internal set; }
    [JsonInclude] public List<EffectDefinition> Effects { get; internal set; } = [];
    [JsonInclude] public bool EffectsEnabled { get; internal set; } = true;

    public static bool ValidName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && name.Length <= 40 && !name.Any(char.IsControl);
}

public sealed partial class MixerProject
{
    public LayerGroup? LayerGroupFor(Guid? id)
    {
        if (id is not null) foreach (var group in LayerGroups) if (group.Id == id) return group;
        return null;
    }

    /// <summary>The direct child of parent that contains this layer, or null for a direct member.</summary>
    public LayerGroup? BranchOf(LayerState layer, Guid? parent)
    {
        var current = LayerGroupFor(layer.LayerGroupId);
        while (current is not null && current.ParentId != parent) current = LayerGroupFor(current.ParentId);
        return current;
    }

    public bool CanNest(Guid? groupId, Guid? parentId)
    {
        if (parentId is not null && LayerGroupFor(parentId) is null) return false;
        int Depth(Guid? id)
        {
            var depth = 0;
            while (id is not null)
            {
                if (++depth > LayerGroup.MaxDepth || LayerGroupFor(id) is not { } group) return int.MaxValue;
                id = id == groupId ? parentId : group.ParentId;
            }
            return depth;
        }
        if (groupId is null) return Depth(parentId) < LayerGroup.MaxDepth;
        return LayerGroupFor(groupId) is not null && LayerGroups.All(group => Depth(group.Id) <= LayerGroup.MaxDepth);
    }

    internal void ValidateLayerGroups()
    {
        if (LayerGroups is null || LayerGroups.Count > LayerGroup.Limit ||
            LayerGroups.Any(group => group is null || group.Id == Guid.Empty || group.Id == Show.A.Id || group.Id == Show.B.Id ||
                !LayerGroup.ValidName(group.Name) || !Enum.IsDefined(group.Blend) ||
                !double.IsFinite(group.Opacity) || group.Opacity is < 0 or > 1) ||
            LayerGroups.Select(group => group.Id).Distinct().Count() != LayerGroups.Count ||
            LayerGroups.Select(group => group.Name.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() != LayerGroups.Count ||
            LayerGroups.Any(group => !CanNest(group.Id, group.ParentId)) ||
            Layers.Any(layer => layer.LayerGroupId is { } id && LayerGroupFor(id) is null))
            throw new InvalidDataException("Invalid layer groups, membership or nesting depth.");
    }
}

public sealed partial class MixerEngine
{
    private bool CanEditLayerGroups => !PerformanceLocked && Project.Mode == SetMode.Vj;

    private bool AvailableGroupName(string name, LayerGroup? except = null) =>
        LayerGroup.ValidName(name) && !Project.LayerGroups.Any(group => group != except &&
            string.Equals(group.Name.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase));

    public LayerGroup? CreateLayerGroup(string name, Guid? parentId = null, Guid? firstLayer = null)
    {
        if (!CanEditLayerGroups || Project.LayerGroups.Count >= LayerGroup.Limit ||
            !AvailableGroupName(name) || !Project.CanNest(null, parentId)) return null;
        var layer = firstLayer is { } id ? Find(id) : null;
        if (firstLayer is not null && layer is null) return null;
        var before = layer?.LayerGroupId;
        var group = new LayerGroup { Name = name.Trim(), ParentId = parentId };
        void Apply(bool create)
        {
            if (create) Project.LayerGroups.Add(group);
            else Project.LayerGroups.Remove(group);
            if (layer is not null) layer.LayerGroupId = create ? group.Id : before;
            Changed?.Invoke(ChangeKind.ShowConfiguration);
        }
        Apply(true);
        RecordEdit("Create layer group", () => Apply(false), () => Apply(true));
        return group;
    }

    public bool AssignLayerGroup(Guid layerId, Guid? groupId)
    {
        if (!CanEditLayerGroups || Find(layerId) is not { } layer ||
            groupId is not null && Project.LayerGroupFor(groupId) is null) return false;
        return ChangeLayerGroup("Assign layer group", layer.LayerGroupId, groupId, id => layer.LayerGroupId = id);
    }

    /// <summary>Assign the current branch once. Later members retain their own A/B routing.</summary>
    public bool RouteLayerGroup(Guid groupId, Guid? busId)
    {
        if (!CanEditLayerGroups || Project.LayerGroupFor(groupId) is not { } group ||
            busId is not null && Project.Show.FindGroup(busId) is null) return false;

        var members = Project.Layers.Where(layer => Project.BranchOf(layer, group.ParentId) == group).ToArray();
        if (members.Length == 0) return false;
        var changes = members.Where(layer => layer.GroupId != busId)
            .Select(layer => (Layer: layer, Before: layer.GroupId)).ToArray();
        if (changes.Length == 0) return true;

        // Publish only the finished assignment. Undo restores mixed routes individually.
        void Apply(bool assign)
        {
            foreach (var (layer, before) in changes) layer.GroupId = assign ? busId : before;
            Changed?.Invoke(ChangeKind.ShowConfiguration);
        }
        Apply(true);
        RecordEdit("Route layer group", () => Apply(false), () => Apply(true));
        return true;
    }

    public bool NestLayerGroup(Guid groupId, Guid? parentId)
    {
        if (!CanEditLayerGroups || Project.LayerGroupFor(groupId) is not { } group ||
            !Project.CanNest(groupId, parentId)) return false;
        return ChangeLayerGroup("Nest layer group", group.ParentId, parentId, id => group.ParentId = id);
    }

    public bool RenameLayerGroup(Guid id, string name)
    {
        if (!CanEditLayerGroups || Project.LayerGroupFor(id) is not { } group || !AvailableGroupName(name, group)) return false;
        return ChangeLayerGroup("Rename layer group", group.Name, name.Trim(), value => group.Name = value);
    }

    public bool SetLayerGroupBlend(Guid id, BlendMode blend)
    {
        if (!CanEditLayerGroups || Project.LayerGroupFor(id) is not { } group || !Enum.IsDefined(blend)) return false;
        return ChangeLayerGroup("Layer group blend", group.Blend, blend, value => group.Blend = value);
    }

    private bool ChangeLayerGroup<T>(string label, T before, T after, Action<T> set)
    {
        if (EqualityComparer<T>.Default.Equals(before, after)) return true;
        void Apply(T value) { set(value); Changed?.Invoke(ChangeKind.ShowConfiguration); }
        Apply(after);
        RecordEdit(label, () => Apply(before), () => Apply(after));
        return true;
    }

    /// <summary>Lift the immediate members one level. Keep their live controls and playback intact.</summary>
    public bool DissolveLayerGroup(Guid id)
    {
        if (!CanEditLayerGroups || Project.LayerGroupFor(id) is not { } group) return false;
        var index = Project.LayerGroups.IndexOf(group);
        var bindings = Project.MidiBindings.ToArray();
        var children = Project.LayerGroups.Where(child => child.ParentId == id).ToArray();
        var members = Project.Layers.Where(layer => layer.LayerGroupId == id).ToArray();
        void Apply(bool remove)
        {
            if (remove) Project.LayerGroups.RemoveAt(index);
            else Project.LayerGroups.Insert(index, group);
            var parent = remove ? group.ParentId : id;
            foreach (var child in children) child.ParentId = parent;
            foreach (var member in members) member.LayerGroupId = parent;
            if (group.Effects.Count > 0)
            {
                if (remove) PruneEffectBindings();
                else Project.MidiBindings = [.. bindings];
                _midiGates.Clear();
                Changed?.Invoke(ChangeKind.Effects);
            }
            Changed?.Invoke(ChangeKind.ShowConfiguration);
        }
        Apply(true);
        RecordEdit("Dissolve layer group", () => Apply(false), () => Apply(true));
        return true;
    }

    // Live, just like individual layer faders. Undoing a structural edit must not reset them.
    public bool MixLayerGroup(Guid id, double? opacity = null, bool? muted = null, bool? solo = null)
    {
        if (Project.Mode != SetMode.Vj || Project.LayerGroupFor(id) is not { } group ||
            opacity is { } value && (!double.IsFinite(value) || value is < 0 or > 1)) return false;
        group.Opacity = opacity ?? group.Opacity;
        group.Muted = muted ?? group.Muted;
        group.Solo = solo ?? group.Solo;
        Changed?.Invoke(ChangeKind.Parameter);
        return true;
    }
}
