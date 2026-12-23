using VideoMixer.Core;

namespace VideoMixer.Media;

public sealed record RelinkCandidate(MediaResource Resource, IReadOnlyList<string> Matches, string? Replacement, string Status);
public sealed record RelinkPlan(IReadOnlyList<RelinkCandidate> Candidates, int FilesScanned);
public sealed record RelinkProgress(int Processed, int Total, string Name);

public static class RelinkPlanner
{
    public const int MaximumFiles = 20_000;
    /// <summary>Read-only suggestions by exact filename. The host presents the results before applying them.</summary>
    public static RelinkPlan Search(string directory, IReadOnlyList<MediaResource> missing, IReadOnlyList<MediaResource> all,
        CancellationToken cancellation = default, IProgress<RelinkProgress>? progress = null)
    {
        cancellation.ThrowIfCancellationRequested();
        if (!Directory.Exists(directory)) throw new DirectoryNotFoundException("Search folder is unavailable.");
        var comparison = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var names = missing.Where(r => r.Kind.IsFileBacked()).Select(r => Path.GetFileName(r.Source)).ToHashSet(comparison);
        var found = new Dictionary<string,List<string>>(comparison);
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint, MaxRecursionDepth = 64 };
        var count = 0;
        foreach (var path in Directory.EnumerateFiles(directory,"*",options))
        {
            cancellation.ThrowIfCancellationRequested();
            if (++count > MaximumFiles) throw new InvalidDataException($"Search exceeds {MaximumFiles:N0} files. Choose a smaller folder; no files were relinked.");
            var name = Path.GetFileName(path);
            if (names.Contains(name)) { if (!found.TryGetValue(name,out var list)) found[name] = list = []; list.Add(Path.GetFullPath(path)); }
            if (count % 128 == 0) progress?.Report(new(count,0,name));
        }
        cancellation.ThrowIfCancellationRequested();
        var rows = missing.Where(r => r.Kind.IsFileBacked()).Select(r =>
        {
            var matches = found.GetValueOrDefault(Path.GetFileName(r.Source))?.Order(comparison).ToArray() ?? [];
            return new RelinkCandidate(r,matches,matches.Length == 1 ? matches[0] : null,
                matches.Length == 0 ? "No match" : matches.Length == 1 ? "Review replacement" : $"Ambiguous · {matches.Length} matches");
        }).ToArray();
        var repeated = rows.Where(r => r.Replacement is not null).GroupBy(r => ResourceCatalog.Key(r.Resource.Kind,r.Replacement!))
            .Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        var existing = all.ToDictionary(r => ResourceCatalog.Key(r.Kind,r.Source),r => r.Id);
        for (var i = 0; i < rows.Length; i++)
            if (rows[i].Replacement is { } path)
            {
                var key = ResourceCatalog.Key(rows[i].Resource.Kind,path);
                if (repeated.Contains(key) || existing.TryGetValue(key,out var id) && id != rows[i].Resource.Id)
                    rows[i] = rows[i] with { Replacement = null, Status = "Conflict · file belongs to another source" };
            }
        return new(rows,count);
    }
}

/// <summary>Preflight every selected replacement, without changing any project or file.</summary>
public static class RelinkValidation
{
    public static async Task<IReadOnlyDictionary<Guid,string>> PrepareAsync(IReadOnlyList<RelinkCandidate> candidates,
        MediaProbeCache probes, CancellationToken cancellation = default, IProgress<RelinkProgress>? progress = null)
    {
        var result = new Dictionary<Guid,string>();
        for (var i = 0; i < candidates.Count; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            var candidate = candidates[i];
            if (candidate.Replacement is not { } path) throw new InvalidDataException("Resolve ambiguous or conflicting replacements first.");
            var replacement = MediaImport.FromFile(path);
            if (replacement.Kind != candidate.Resource.Kind) throw new InvalidDataException($"{candidate.Resource.Name}: replacement must have the same media type.");
            progress?.Report(new(i+1,candidates.Count,candidate.Resource.Name));
            await probes.ReadAsync(replacement.Kind,replacement.Source,cancellation);
            result.Add(candidate.Resource.Id,replacement.Source);
        }
        cancellation.ThrowIfCancellationRequested();
        // Catch changes to an earlier file while later files were inspected.
        if (candidates.Any(c => probes.GetCached(c.Resource.Kind,result[c.Resource.Id]) is null))
            throw new IOException("A replacement changed during inspection. Please retry; nothing changed.");
        return result;
    }
}
