using System.Text.Json.Serialization;

namespace VideoMixer.Core;

/// <summary>A reusable source. Placement-specific effects, colors and playback belong to ClipDefinition.</summary>
public sealed record MediaResource
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Name { get; init; } = "Media";
    public SourceKind Kind { get; init; }
    public string Source { get; init; } = "";
    public string? OriginUrl { get; init; }
    public string? Attribution { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public VideoProxy? Proxy { get; init; }
    public ClipDefinition CreateClip() => new() { ResourceId = Id, Name = Name, Kind = Kind, Source = Source,
        OriginUrl = OriginUrl, Attribution = Attribution,
        PadColor = Kind switch { SourceKind.Image => 29, SourceKind.Gif => 53, SourceKind.Shader or SourceKind.Generator => 49, _ => 37 } };
    public static MediaResource FromClip(ClipDefinition clip) => new() { Name = clip.Name, Kind = clip.Kind, Source = clip.Source,
        OriginUrl = clip.OriginUrl, Attribution = clip.Attribution };
}

public sealed record ResourceImportResult(bool Success, string? Error, IReadOnlyList<Guid> ResourceIds, int Added);
public readonly record struct MediaResourceUse(Guid ResourceId, LayerState Layer, int Slot, ClipDefinition Clip);

public static class ResourceCatalog
{
    public const int Maximum = 2048;

    // One use per library resource and grid placement, even when several patch inputs share it.
    public static IEnumerable<MediaResourceUse> EnumerateUses(MixerProject project)
    {
        foreach (var layer in project.Layers)
        {
            for (var slot = 0; slot < layer.Clips.Count; slot++)
            {
                if (layer.Clips[slot] is not { } clip) continue;
                if (clip.ResourceId is { } direct)
                    yield return new(direct, layer, slot, clip);
                else if (clip.Patch is { } patch)
                {
                    var seen = new HashSet<Guid>();
                    foreach (var node in patch.Nodes)
                        if (node.Kind == PatchNodeKind.Input && node.ResourceId is { } input && seen.Add(input))
                            yield return new(input, layer, slot, clip);
                }
            }
        }
    }
    // Resolve paths on import/load, never relative to a different working directory during comparison.
    public static string Key(SourceKind kind, string source) => kind+":"+
        (kind.IsFileBacked() && OperatingSystem.IsWindows() ? source.Replace('/', '\\').ToUpperInvariant() : source);

    internal static bool ValidSource(SourceKind kind, string? source) =>
        Enum.IsDefined(kind) && !string.IsNullOrWhiteSpace(source) && source.Length <= 32768 &&
        (kind != SourceKind.LiveCapture || LiveCaptureDeviceId.IsValid(source)) &&
        (kind != SourceKind.Spout || SpoutSenderName.IsValid(source));

    internal static void Migrate(MixerProject project)
    {
        project.Resources = [];
        var known = new Dictionary<string,MediaResource>();
        foreach (var clip in project.Layers.SelectMany(l => l.Clips).OfType<ClipDefinition>())
        {
            var key = Key(clip.Kind,clip.Source);
            if (!known.TryGetValue(key,out var resource))
            { resource = MediaResource.FromClip(clip); known.Add(key,resource); project.Resources.Add(resource); }
            clip.ResourceId = resource.Id;
        }
    }
    internal static void Validate(MixerProject project)
    {
        if (project.Resources is null || project.Resources.Count > Maximum) throw new InvalidDataException($"Expected at most {Maximum} library resources.");
        var ids = new Dictionary<Guid,MediaResource>(); var keys = new HashSet<string>();
        var clipIds = project.Layers.SelectMany(l => l.Clips).OfType<ClipDefinition>().Select(c => c.Id).ToHashSet();
        foreach (var resource in project.Resources)
        {
            if (resource is null || resource.Kind == SourceKind.Patch || resource.Id == Guid.Empty || clipIds.Contains(resource.Id) ||
                string.IsNullOrWhiteSpace(resource.Name) || resource.Name.Length > 512 || !ValidSource(resource.Kind, resource.Source) ||
                resource.Proxy is { } proxy && !proxy.IsValidFor(resource) ||
                !ids.TryAdd(resource.Id,resource) || !keys.Add(Key(resource.Kind,resource.Source)))
                throw new InvalidDataException("Invalid or duplicate media resource.");
        }
        var hotkeys = new HashSet<int>();
        var nodeIds = new HashSet<Guid>();
        foreach (var clip in project.Layers.SelectMany(l => l.Clips).OfType<ClipDefinition>())
        {
            if (clip.Kind == SourceKind.Patch)
            {
                if (clip.ResourceId is not null || clip.Source != "patch" || clip.Patch is not { } patch)
                    throw new InvalidDataException("Invalid patch placement.");
                patch.Compile(ids);
                if (patch.Shortcut != 0 && !hotkeys.Add(patch.Shortcut) || patch.Nodes.Any(node => !nodeIds.Add(node.Id)))
                    throw new InvalidDataException("Duplicate patch shortcut or node identity.");
            }
            else if (clip.Patch is not null || clip.ResourceId is not { } id || !ids.TryGetValue(id,out var resource) ||
                Key(clip.Kind,clip.Source) != Key(resource.Kind,resource.Source))
                throw new InvalidDataException("Clip references a missing or mismatched library resource.");
        }
    }
}

public sealed partial class MixerEngine
{
    /// <summary>Opt-in insertion for demo packs: skip sources already anywhere in the matrix, keeping ordinary placement/copy unrestricted.</summary>
    public ClipPlacementResult InsertMissingSources(Guid layerId,int slot,IReadOnlyList<ClipDefinition> candidates)
    {
        if (PerformanceLocked) return ClipPlacementResult.Failed(PerformanceLockMessage);
        if (Find(layerId) is null || slot < 0 || slot >= Limits.MaxSlotsPerLayer || candidates.Any(c => c is null))
            return ClipPlacementResult.Failed("Invalid demo destination or source.");
        var known = Project.Layers.SelectMany(l => l.Clips).OfType<ClipDefinition>().Select(c => ResourceCatalog.Key(c.Kind,c.Source)).ToHashSet();
        var missing = candidates.Where(c => known.Add(ResourceCatalog.Key(c.Kind,c.Source))).ToArray();
        return missing.Length == 0 ? new(true,null,[]) : InsertClips(layerId,slot,missing);
    }
    private sealed record ResourcePlan(List<MediaResource> Added, List<(ClipDefinition Clip, Guid Resource)> Assignments);
    private ResourcePlan? PlanResources(IEnumerable<ClipDefinition> clips, bool allowPatches = false)
    {
        var known = Project.Resources.ToDictionary(r => ResourceCatalog.Key(r.Kind,r.Source));
        var added = new List<MediaResource>(); var assignments = new List<(ClipDefinition,Guid)>();
        foreach (var clip in clips)
        {
            if (clip.Kind == SourceKind.Patch && allowPatches) continue;
            if (clip.Kind == SourceKind.Patch || clip.Patch is not null) return null;
            if (!ResourceCatalog.ValidSource(clip.Kind, clip.Source) || string.IsNullOrWhiteSpace(clip.Name) || clip.Name.Length > 512) return null;
            if (clip.Kind.IsLiveInput() && (clip.Playback != new ClipPlayback() || clip.PosterSeconds is not null)) return null;
            var key = ResourceCatalog.Key(clip.Kind,clip.Source);
            if (!known.TryGetValue(key,out var resource))
            {
                if (known.Count >= ResourceCatalog.Maximum) return null;
                resource = MediaResource.FromClip(clip); known.Add(key,resource); added.Add(resource);
            }
            assignments.Add((clip,resource.Id));
        }
        return new(added,assignments);
    }
    private void AdoptResources(ResourcePlan plan)
    {
        Project.Resources.AddRange(plan.Added);
        foreach (var (clip,resource) in plan.Assignments) clip.ResourceId = resource;
    }
    public ResourceImportResult AddResources(IEnumerable<ClipDefinition> sources)
    {
        if (PerformanceLocked) return new(false,PerformanceLockMessage,[],0);
        var plan = PlanResources(sources);
        if (plan is null) return new(false,$"Invalid source or library limit reached ({ResourceCatalog.Maximum}). Nothing changed.",[],0);
        if (plan.Added.Count > 0)
        {
            using var edit = ArrangementEdit("Import library resources");
            // No mutation of caller-owned clips when only registering reusable sources.
            Project.Resources.AddRange(plan.Added); Changed?.Invoke(ChangeKind.Library);
        }
        return new(true,null,plan.Assignments.Select(a => a.Resource).Distinct().ToArray(),plan.Added.Count);
    }
    public ClipPlacementResult PlaceResources(IEnumerable<Guid> resourceIds, Guid layerId, int slot, bool preview = false)
    {
        if (PerformanceLocked) return ClipPlacementResult.Failed(PerformanceLockMessage);
        var ids = resourceIds.Distinct().ToArray();
        if (ids.Length == 0 || ids.Length > Limits.MaxSlotsPerLayer) return ClipPlacementResult.Failed($"Select 1–{Limits.MaxSlotsPerLayer} resources for this layer.");
        var known = Project.Resources.ToDictionary(r => r.Id);
        if (ids.Any(id => !known.ContainsKey(id)) || Find(layerId) is not { } layer) return ClipPlacementResult.Failed("The library selection or destination changed.");
        var clips = ids.Select(id => known[id].CreateClip()).ToArray();
        if (!preview) return InsertClips(layerId,slot,clips);
        var error = InsertInto(layer.Clips.ToList(),slot,clips);
        return error is null ? new(true,null,[]) : ClipPlacementResult.Failed(error);
    }
    public ResourceImportResult RemoveResources(IEnumerable<Guid> resourceIds)
    {
        if (PerformanceLocked) return new(false,PerformanceLockMessage,[],0);
        var ids = resourceIds.ToHashSet();
        if (ids.Count == 0 || ids.Any(id => !Project.Resources.Any(r => r.Id == id))) return new(false,"Select existing library resources.",[],0);
        foreach (var use in ResourceCatalog.EnumerateUses(Project))
            if (ids.Contains(use.ResourceId))
                return new(false, $"Source in use by {use.Layer.Name} / {use.Clip.Name} (slot {use.Slot + 1:00}).", [], 0);
        using var edit = ArrangementEdit("Remove library resources");
        Project.Resources.RemoveAll(r => ids.Contains(r.Id)); Changed?.Invoke(ChangeKind.Library);
        return new(true,null,ids.ToArray(),0);
    }
}
