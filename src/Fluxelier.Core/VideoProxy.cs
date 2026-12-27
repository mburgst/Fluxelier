using System.Text.Json.Serialization;

namespace Fluxelier.Core;

/// <param name="FullSize">The copy is as large as its original, so sets in every resolution can use it.</param>
public sealed record VideoProxy(string Path, long OriginalBytes, long OriginalTicks, long ProxyBytes, long ProxyTicks,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool FullSize = false)
{
    public bool IsValidFor(MediaResource resource) =>
        resource.Kind == SourceKind.Video && ResourceCatalog.ValidSource(SourceKind.Video,Path) &&
        ResourceCatalog.Key(SourceKind.Video,Path) != ResourceCatalog.Key(SourceKind.Video,resource.Source) &&
        OriginalBytes > 0 && ProxyBytes > 0 && OriginalTicks > 0 && ProxyTicks > 0;
}

public sealed partial class MixerEngine
{
    public bool SetVideoProxy(MediaResource original, VideoProxy? proxy) => SetVideoProxies([(original, proxy)]);

    public bool SetVideoProxies(IReadOnlyList<(MediaResource Original, VideoProxy? Proxy)> entries)
    {
        if (PerformanceLocked) return false;
        var project = Project;
        var current = project.Resources.ToDictionary(resource => resource.Id);
        var seen = new HashSet<Guid>();
        var before = new Dictionary<Guid, VideoProxy?>();
        var after = new Dictionary<Guid, VideoProxy?>();
        foreach (var (original, proxy) in entries)
        {
            if (original.Kind != SourceKind.Video || !seen.Add(original.Id) ||
                !ReferenceEquals(current.GetValueOrDefault(original.Id), original) ||
                proxy is not null && !proxy.IsValidFor(original)) return false;
            if (original.Proxy == proxy) continue;
            before.Add(original.Id, original.Proxy);
            after.Add(original.Id, proxy);
        }
        if (after.Count == 0) return true;

        void Set(IReadOnlyDictionary<Guid, VideoProxy?> values)
        {
            for (var index = 0; index < project.Resources.Count; index++)
            {
                var resource = project.Resources[index];
                if (values.TryGetValue(resource.Id, out var value))
                    project.Resources[index] = resource with { Proxy = value };
            }
            if (PreparedCue?.Clips.Any(target => target.Resource is { } id && values.ContainsKey(id)) == true) CancelCue();
            Changed?.Invoke(ChangeKind.Library);
        }

        Set(after);
        RecordEdit(after.Count == 1 ? "Video proxy" : "Video proxies", () => Set(before), () => Set(after));
        return true;
    }
}
