namespace VideoMixer.Core;

public sealed record ResourceRelinkResult(bool Success, string? Error, int Resources, int Clips)
{
    public int Patches { get; init; }
}

public sealed partial class MixerEngine
{
    /// <summary>Host validates candidate files first. This command changes references only, in one undo step.</summary>
    public ResourceRelinkResult RelinkResources(IReadOnlyDictionary<Guid,string> replacements)
    {
        if (PerformanceLocked) return new(false,PerformanceLockMessage,0,0);
        var current = Project.Resources.ToDictionary(r => r.Id);
        foreach (var (id,path) in replacements)
            if (!current.TryGetValue(id,out var resource) || !resource.Kind.IsFileBacked() ||
                string.IsNullOrWhiteSpace(path) || path.Length > 32768 || !Path.IsPathFullyQualified(path))
                return new(false,"Select existing file resources and absolute replacement paths. Nothing changed.",0,0);
        List<MediaResource> planned;
        try { planned = Project.Resources.Select(r => replacements.TryGetValue(r.Id,out var path) ? r with { Source = Path.GetFullPath(path) } : r).ToList(); }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or IOException)
        { return new(false,"Invalid replacement path. Nothing changed.",0,0); }
        if (planned.Select(r => ResourceCatalog.Key(r.Kind,r.Source)).Distinct().Count() != planned.Count)
            return new(false,"A replacement is already used by another library resource. Resolve the duplicate before relinking; nothing changed.",0,0);
        var changed = planned.Where(r => r.Source != current[r.Id].Source).ToDictionary(r => r.Id);
        if (changed.Count == 0) return new(true,null,0,0);
        var affected = ResourceCatalog.EnumerateUses(Project).Where(use => changed.ContainsKey(use.ResourceId))
            .Select(use => use.Clip).DistinctBy(clip => clip.Id).ToArray();
        var before = changed.Keys.ToDictionary(id => id,id => current[id]);
        var after = changed.ToDictionary(pair => pair.Key,pair => pair.Value with { Proxy = null });
        void Apply(IReadOnlyDictionary<Guid,MediaResource> replacements)
        {
            // Keep actual clip/effect objects: live values and existing edit commands still refer to them.
            Project.Resources = Project.Resources.Select(r => replacements.TryGetValue(r.Id,out var resource) ? resource : r).ToList();
            foreach (var clip in Project.Layers.SelectMany(l => l.Clips).OfType<ClipDefinition>())
                if (clip.ResourceId is { } id && replacements.TryGetValue(id,out var resource)) clip.Source = resource.Source;
            Changed?.Invoke(ChangeKind.Structure);
        }
        Apply(after);
        RecordEdit("Relink media sources",() => Apply(before),() => Apply(after));
        var patches = affected.Count(clip => clip.Kind == SourceKind.Patch);
        return new(true,null,changed.Count,affected.Length - patches) { Patches = patches };
    }
}
