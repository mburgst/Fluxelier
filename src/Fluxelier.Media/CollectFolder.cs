using System.Collections.Immutable;
using System.Security.Cryptography;
using Fluxelier.Core;

namespace Fluxelier.Media;

public static partial class SessionPackage
{
    internal sealed record FolderFile(string Name, string Source, string Relative, long Bytes, long Modified, bool Used, string? Issue)
    {
        internal void CheckVersion()
        {
            var info = new FileInfo(Source);
            if (!info.Exists || info.Length != Bytes || info.LastWriteTimeUtc.Ticks != Modified)
                throw new IOException($"The original for {Name} changed. Review the folder again.");
        }
    }

    /// <summary>A frozen, self-contained selection. Only the inspection step sees the original project.</summary>
    internal sealed class FolderContents
    {
        private readonly byte[] _session;
        internal ImmutableArray<FolderFile> Originals { get; }
        internal int Resources { get; }
        internal int Devices { get; }
        internal int Problems { get; }
        internal long MediaBytes { get; }
        internal long RequiredBytes => checked(MediaBytes + _session.Length);

        internal FolderContents(MixerProject snapshot, ImmutableArray<FolderFile> originals)
        {
            _session = ProjectStorage.Serialize(snapshot);
            Originals = originals;
            Resources = snapshot.Resources.Count;
            Devices = snapshot.Resources.Count(r => r.Kind.IsLiveInput());
            Problems = originals.Count(file => file.Issue is not null);
            MediaBytes = originals.Sum(file => file.Bytes);
        }

        internal bool Fits(long? free) => Problems == 0 && (free is null || free >= RequiredBytes);

        internal Task<string> PublishAsync(string destination, CancellationToken token = default,
            IProgress<PackageProgress>? progress = null) =>
            Task.Run(() => PublishCoreAsync(destination, token, progress), token);

        private async Task<string> PublishCoreAsync(string destination, CancellationToken token, IProgress<PackageProgress>? progress)
        {
            if (Problems != 0) throw new InvalidDataException("Relink unavailable originals before collecting.");
            var parent = Path.GetDirectoryName(destination) ?? throw new IOException("Choose a destination folder.");
            if (!Directory.Exists(parent) || Path.Exists(destination))
                throw new IOException("The destination changed. Review the folder again.");
            if (!Fits(StorageSpace.Available(parent))) throw new IOException("Too little space for this copy.");
            var stage = Path.Combine(parent, ".collect-" + Guid.NewGuid().ToString("N"));
            var media = Path.Combine(stage, "media");
            var owned = new List<string>();
            var meter = new ProgressMeter(progress, MediaBytes, Originals.Length);
            var published = false;
            token.ThrowIfCancellationRequested();
            Directory.CreateDirectory(stage);
            try
            {
                if (Originals.Length != 0) Directory.CreateDirectory(media);
                foreach (var file in Originals)
                {
                    token.ThrowIfCancellationRequested();
                    file.CheckVersion();
                    var path = Path.Combine(stage, file.Relative);
                    string digest;
                    await using (var input = Read(file.Source))
                    await using (var output = Create(path))
                        digest = await CopyAsync(input, output, file.Bytes, token, meter);
                    await using (var check = Read(path))
                    {
                        if (check.Length != file.Bytes || Convert.ToHexString(await SHA256.HashDataAsync(check, token)) != digest)
                            throw new IOException($"Copy verification failed for {file.Name}.");
                    }
                    meter.FileFinished();
                }
                var session = Path.Combine(stage, SessionName);
                await using (var output = Create(session)) await output.WriteAsync(_session, token);
                await using (var check = Read(session))
                {
                    if (check.Length != _session.Length || Convert.ToHexString(await SHA256.HashDataAsync(check, token)) != Hash(_session))
                        throw new IOException("The copied set could not be verified.");
                }
                // A long copy can outlive a change to an earlier file on a network drive.
                foreach (var file in Originals)
                {
                    token.ThrowIfCancellationRequested();
                    file.CheckVersion();
                }
                await MediaCacheFiles.RetryAsync(() => Directory.Move(stage, destination), token);
                published = true;
                return Path.Combine(destination, SessionName);
            }
            finally
            {
                if (!published)
                {
                    // Delete only the files we successfully created. Never walk or replace another export.
                    foreach (var path in owned)
                        await MediaCacheFiles.RetryAsync(() => File.Delete(path), CancellationToken.None);
                    if (Directory.Exists(media)) await MediaCacheFiles.RetryAsync(() => Directory.Delete(media), CancellationToken.None);
                    await MediaCacheFiles.RetryAsync(() => Directory.Delete(stage), CancellationToken.None);
                }
            }

            static FileStream Read(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.Read, 131072,
                FileOptions.Asynchronous | FileOptions.SequentialScan);

            FileStream Create(string path)
            {
                var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, true);
                owned.Add(path);
                return stream;
            }
        }
    }

    internal sealed record FolderPlan(string Destination, long? Free, FolderContents Library, FolderContents Used);

    internal static Task<FolderPlan> ReviewFolderAsync(string parent, MixerProject project, MixerLimits limits,
        CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var snapshot = ProjectStorage.CreateSnapshot(project);
        return Task.Run(() => Review(parent, snapshot, limits, token), token);
    }

    private static FolderPlan Review(string parent, MixerProject snapshot, MixerLimits limits, CancellationToken token)
    {
        ProjectStorage.Validate(snapshot, limits);
        parent = Path.GetFullPath(parent);
        if (!Directory.Exists(parent)) throw new DirectoryNotFoundException("Choose an existing folder.");
        var title = string.Join("_", (snapshot.Name ?? string.Empty).Split(Path.GetInvalidFileNameChars()));
        if (title.Length > 60) title = title[..(char.IsHighSurrogate(title[59]) ? 59 : 60)];
        title = title.Trim().TrimEnd('.', ' ');
        var stem = title.Length == 0 ? "Fluxelier set" : "Fluxelier - " + title;
        var destination = Path.Combine(parent, stem);
        for (var index = 2; Path.Exists(destination); index++)
        {
            token.ThrowIfCancellationRequested();
            if (index > 999) throw new IOException("Choose a different destination folder.");
            destination = Path.Combine(parent, $"{stem} ({index})");
        }
        foreach (var layer in snapshot.Layers) layer.ActiveSlot = null;
        var used = ResourceCatalog.EnumerateUses(snapshot).Select(use => use.ResourceId).ToHashSet();
        var records = new List<FolderFile>();
        var paths = new Dictionary<Guid, string>();
        foreach (var resource in snapshot.Resources.Where(r => r.Kind.IsFileBacked()))
        {
            token.ThrowIfCancellationRequested();
            var relative = MediaPath(resource);
            paths.Add(resource.Id, relative);
            var info = new FileInfo(resource.Source);
            var placed = used.Contains(resource.Id);
            try
            {
                var size = info.Length;
                records.Add(new(resource.Name, info.FullName, relative, size, info.LastWriteTimeUtc.Ticks, placed,
                    size == 0 ? "Empty file" : null));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                records.Add(new(resource.Name, info.FullName, relative, 0, 0, placed, "Unavailable"));
            }
        }
        snapshot.Resources = [.. snapshot.Resources.Select(r => r with { Proxy = null })];
        RewriteSources(snapshot, paths);
        var sorted = records.OrderByDescending(file => file.Issue is not null).ThenByDescending(file => file.Bytes).ToImmutableArray();
        var library = new FolderContents(snapshot, sorted);
        snapshot.Resources.RemoveAll(resource => !used.Contains(resource.Id));
        var devices = snapshot.Resources.Where(r => r.Kind == SourceKind.LiveCapture).Select(r => r.Source).ToHashSet();
        snapshot.LiveInputCorrections = snapshot.LiveInputCorrections.RemoveRange(snapshot.LiveInputCorrections.Keys.Where(k => !devices.Contains(k)));
        var selected = new FolderContents(snapshot, [.. sorted.Where(file => file.Used)]);
        token.ThrowIfCancellationRequested();
        return new(destination, StorageSpace.Available(parent), library, selected);
    }
}
