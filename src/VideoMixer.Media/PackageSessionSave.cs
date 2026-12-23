using VideoMixer.Core;

namespace VideoMixer.Media;

public static partial class SessionPackage
{
    private sealed record CachedSessionMedia(Guid ResourceId, string Source, string Destination);

    public static bool HasCachedMedia(MixerProject project, string cacheDirectory)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(cacheDirectory));
        return project.Resources.Any(resource => CachedPackageFolder(resource, root) is not null);
    }

    public static Task SaveSessionAsync(string path, MixerProject project, string cacheDirectory,
        CancellationToken cancellation = default, IProgress<PackageProgress>? progress = null)
    {
        var snapshot = ProjectStorage.CreateSnapshot(project);
        return Task.Run(() => SaveSessionSnapshotAsync(path, snapshot, cacheDirectory, cancellation, progress), cancellation);
    }

    private static async Task SaveSessionSnapshotAsync(string path, MixerProject snapshot, string cacheDirectory,
        CancellationToken token, IProgress<PackageProgress>? progress)
    {
        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath)!;
        var cacheRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(cacheDirectory));
        var name = Path.GetFileName(fullPath);
        var stem = name.EndsWith(".mix.json", StringComparison.OrdinalIgnoreCase)
            ? name[..^".mix.json".Length] : name;
        var mediaRoot = Path.Combine(directory, stem + ".media");
        var copies = new List<CachedSessionMedia>();
        foreach (var resource in snapshot.Resources)
        {
            if (CachedPackageFolder(resource, cacheRoot) is not { } packageFolder) continue;
            var destination = Path.Combine(mediaRoot, packageFolder, Path.GetFileName(resource.Source));
            copies.Add(new(resource.Id, resource.Source, destination));
        }

        // Imported cache folders are immutable. Keep their generation in the companion path
        // so a later save can reuse a complete copy without consulting the original cache.
        var pending = copies.Where(copy => !HasSavedMedia(copy.Source, copy.Destination))
            .Select(copy => (Copy: copy, Length: new FileInfo(copy.Source).Length)).ToArray();
        var meter = new ProgressMeter(progress, pending.Sum(item => item.Length), pending.Length);
        var stage = Path.Combine(directory, ".partial-save-media-" + Guid.NewGuid().ToString("N"));
        var staged = new List<(string Temporary, string Destination)>();
        var ownsStage = false;
        try
        {
            foreach (var (copy, length) in pending)
            {
                token.ThrowIfCancellationRequested();
                if (!ownsStage)
                {
                    Directory.CreateDirectory(stage);
                    ownsStage = true;
                }
                var temporary = Path.Combine(stage, copy.ResourceId.ToString("N"));
                await using (var target = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, true))
                {
                    staged.Add((temporary, copy.Destination));
                    await using var source = new FileStream(copy.Source, FileMode.Open, FileAccess.Read, FileShare.Read, 131072, true);
                    await CopyAsync(source, target, length, token, meter);
                }
                meter.FileFinished();
            }
            foreach (var (temporary, destination) in staged)
            {
                token.ThrowIfCancellationRequested();
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                await MediaCacheFiles.RetryAsync(() => PublishSavedMedia(temporary, destination), token);
            }
            RewriteSources(snapshot, copies.ToDictionary(copy => copy.ResourceId, copy => copy.Destination));
            token.ThrowIfCancellationRequested();
            await ProjectStorage.SaveAsync(fullPath, snapshot);
        }
        finally
        {
            foreach (var (temporary, _) in staged)
                await MediaCacheFiles.RetryAsync(() => File.Delete(temporary), CancellationToken.None);
            if (ownsStage)
                await MediaCacheFiles.RetryAsync(() => Directory.Delete(stage), CancellationToken.None);
        }
    }

    private static void PublishSavedMedia(string temporary, string destination)
    {
        try { File.Move(temporary, destination); }
        catch (IOException)
        {
            // A concurrent save published the same package generation.
            if (!HasSavedMedia(temporary, destination)) throw;
        }
    }

    private static bool HasSavedMedia(string sourcePath, string destinationPath)
    {
        var destination = new FileInfo(destinationPath);
        if (!destination.Exists) return false;
        var source = new FileInfo(sourcePath);
        if (destination.Length == 0 || (destination.Attributes & FileAttributes.ReparsePoint) != 0 ||
            (source.Exists && destination.Length != source.Length))
            throw new IOException("A companion media file conflicts with the package copy. Save to a new session path.");
        return true;
    }

    private static string? CachedPackageFolder(MediaResource resource, string cacheRoot)
    {
        if (!resource.Kind.IsFileBacked()) return null;
        var source = Path.GetFullPath(resource.Source);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var mediaFolder = Path.GetDirectoryName(source);
        if (mediaFolder is null || !Path.GetFileName(mediaFolder).Equals("media", comparison))
            return null;
        var packageFolder = Path.GetDirectoryName(mediaFolder);
        if (packageFolder is null || !string.Equals(Path.GetDirectoryName(packageFolder), cacheRoot, comparison))
            return null;
        var folder = Path.GetFileName(packageFolder);
        return folder.StartsWith("set-", comparison) && Guid.TryParseExact(folder.AsSpan(4), "N", out _) &&
            Path.GetFileNameWithoutExtension(source).Equals(resource.Id.ToString("N"), comparison) ? folder : null;
    }
}
