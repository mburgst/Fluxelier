using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Fluxelier.Core;

namespace Fluxelier.Media;

public sealed record PackageProgress(long Bytes, long TotalBytes, int Files, int TotalFiles);
public sealed record PackageResult(MixerProject Project, string SessionPath, int Files, long Bytes);
public sealed record PackageLimits(long FileBytes = 8L * 1024 * 1024 * 1024, long TotalBytes = 32L * 1024 * 1024 * 1024);

/// <summary>Offline session transfer. Never mutates an engine, executes tools or fetches URLs.</summary>
public static partial class SessionPackage
{
    private const string SessionName = "session.mix.json", ManifestName = "manifest.json";
    private const int ManifestMaximum = 1024 * 1024, MaximumFiles = 2048;
    private sealed record FileRecord(Guid ResourceId, string Path, long Length, string Sha256);
    private sealed record Manifest(int Version, long SessionLength, string SessionSha256, FileRecord[] Files);
    private static readonly JsonSerializerOptions ManifestOptions = new()
    { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, AllowDuplicateProperties = false, MaxDepth = 8 };

    public static Task ExportAsync(string path, MixerProject project, MixerLimits mixerLimits,
        CancellationToken cancellation = default, IProgress<PackageProgress>? progress = null,
        bool overwrite = false, PackageLimits? limits = null)
    {
        // Freeze IDs, effects and live parameters synchronously on the UI/control owner.
        var snapshot = ProjectStorage.CreateSnapshot(project);
        return Task.Run(() => ExportSnapshotAsync(path, snapshot, mixerLimits, cancellation, progress, overwrite, limits ?? new()), cancellation);
    }

    private static async Task ExportSnapshotAsync(string path, MixerProject snapshot, MixerLimits mixerLimits,
        CancellationToken cancellation, IProgress<PackageProgress>? progress, bool overwrite, PackageLimits limits)
    {
        CheckLimits(limits);
        path = Path.GetFullPath(path);
        if (!Path.GetExtension(path).Equals(".mixpack", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Choose a .mixpack file for the portable session.");
        ProjectStorage.Validate(snapshot, mixerLimits);
        foreach (var layer in snapshot.Layers) layer.ActiveSlot = null;
        snapshot.Resources = snapshot.Resources.Select(resource => resource.Proxy is null ? resource : resource with { Proxy = null }).ToList();
        var resources = snapshot.Resources.Where(r => r.Kind.IsFileBacked()).ToArray();
        var records = resources.Select(r => new FileRecord(r.Id, MediaPath(r), new FileInfo(r.Source).Length, "")).ToArray();
        var total = CheckSizes(records, limits);
        var paths = records.ToDictionary(f => f.ResourceId, f => f.Path);
        RewriteSources(snapshot, paths);
        var session = ProjectStorage.Serialize(snapshot);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".partial";
        var created = false;
        try
        {
            cancellation.ThrowIfCancellationRequested();
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, true))
            {
                created = true;
                using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
                {
                    await WriteEntryAsync(zip, SessionName, session, cancellation);
                    var meter = new ProgressMeter(progress, total, records.Length);
                    for (var i = 0; i < records.Length; i++)
                    {
                        cancellation.ThrowIfCancellationRequested();
                        await using var input = new FileStream(resources[i].Source, FileMode.Open, FileAccess.Read, FileShare.Read, 131072, true);
                        if (input.Length != records[i].Length) throw new IOException("Media changed while preparing the package. Export again.");
                        await using var entry = zip.CreateEntry(records[i].Path, CompressionLevel.NoCompression).Open();
                        var hash = await CopyAsync(input, entry, records[i].Length, cancellation, meter);
                        records[i] = records[i] with { Sha256 = hash };
                        meter.FileFinished();
                    }
                    var manifest = new Manifest(1, session.Length, Hash(session), records);
                    await WriteEntryAsync(zip, ManifestName, JsonSerializer.SerializeToUtf8Bytes(manifest), cancellation);
                }
                await output.FlushAsync(cancellation);
            }
            cancellation.ThrowIfCancellationRequested();
            await MediaCacheFiles.RetryAsync(() => File.Move(temporary, path, overwrite), cancellation);
        }
        finally { if (created && File.Exists(temporary)) await MediaCacheFiles.RetryAsync(() => File.Delete(temporary), CancellationToken.None); }
    }

    public static Task<PackageResult> ImportAsync(string path, string cacheDirectory, MixerLimits mixerLimits,
        CancellationToken cancellation = default, IProgress<PackageProgress>? progress = null, PackageLimits? limits = null) =>
        Task.Run(() => ImportCoreAsync(path, cacheDirectory, mixerLimits, cancellation, progress, limits ?? new()), cancellation);

    private static async Task<PackageResult> ImportCoreAsync(string path, string cacheDirectory, MixerLimits mixerLimits,
        CancellationToken cancellation, IProgress<PackageProgress>? progress, PackageLimits limits)
    {
        CheckLimits(limits);
        cancellation.ThrowIfCancellationRequested();
        await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 131072, true);
        if (input.Length > limits.TotalBytes + ProjectStorage.MaximumBytes + ManifestMaximum + 16L * 1024 * 1024)
            throw new InvalidDataException("Package exceeds the archive size limit.");
        CheckDirectoryBounds(input); // Bound metadata before ZipArchive allocates its entry collection.
        using var zip = new ZipArchive(input, ZipArchiveMode.Read);
        if (zip.Entries.Count is < 2 or > MaximumFiles + 2) throw new InvalidDataException("Invalid package entry count.");
        var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.Ordinal);
        foreach (var entry in zip.Entries)
        {
            var unixType = (entry.ExternalAttributes >> 16) & 0xf000;
            if (!entries.TryAdd(entry.FullName, entry) || unixType is not (0 or 0x8000) ||
                (entry.ExternalAttributes & (int)(FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
                throw new InvalidDataException("Duplicate or non-regular package entry.");
        }
        var manifestBytes = await ReadEntryAsync(Find(entries, ManifestName), ManifestMaximum, cancellation);
        Manifest manifest;
        try { manifest = JsonSerializer.Deserialize<Manifest>(manifestBytes, ManifestOptions) ?? throw new InvalidDataException("Empty package manifest."); }
        catch (JsonException error) { throw new InvalidDataException("Invalid package manifest.", error); }
        if (manifest.Version != 1 || manifest.Files is null || manifest.Files.Length > MaximumFiles ||
            manifest.Files.Any(f => f is null || f.ResourceId == Guid.Empty || !ValidHash(f.Sha256)) || !ValidHash(manifest.SessionSha256))
            throw new InvalidDataException("Unsupported or invalid package manifest.");
        var total = CheckSizes(manifest.Files, limits);
        var session = await ReadEntryAsync(Find(entries, SessionName), ProjectStorage.MaximumBytes, cancellation);
        if (session.Length != manifest.SessionLength || Hash(session) != manifest.SessionSha256)
            throw new InvalidDataException("Session checksum mismatch.");
        var project = ProjectStorage.Deserialize(session);
        // Portable packages first shipped with schema 6; migrate those alongside current sessions.
        if (project.Version is < 6 or > MixerProject.CurrentVersion) throw new InvalidDataException("Unsupported packaged session version. Open and export it with a compatible Fluxelier version.");
        ProjectStorage.Validate(project, mixerLimits);
        if (project.Resources.Any(resource => resource.Proxy is not null))
            throw new InvalidDataException("A portable package may not refer to a local proxy path.");
        var resources = project.Resources.Where(r => r.Kind.IsFileBacked()).ToDictionary(r => r.Id);
        var paths = new Dictionary<Guid, string>();
        var expected = new HashSet<string>(StringComparer.Ordinal) { SessionName, ManifestName };
        foreach (var file in manifest.Files)
        {
            if (!resources.TryGetValue(file.ResourceId, out var resource) || file.Path != MediaPath(resource) || resource.Source != file.Path ||
                !paths.TryAdd(file.ResourceId, file.Path) || !expected.Add(file.Path) || Find(entries, file.Path).Length != file.Length)
                throw new InvalidDataException("Invalid package media reference.");
        }
        // Exact canonical paths only; no ZIP path ever controls an extraction destination.
        if (paths.Count != resources.Count || !expected.SetEquals(entries.Keys)) throw new InvalidDataException("Missing or unexpected package files.");
        foreach (var layer in project.Layers) layer.ActiveSlot = null;
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(cacheDirectory));
        Directory.CreateDirectory(root);
        var id = Guid.NewGuid().ToString("N");
        var stage = Path.Combine(root, ".partial-" + id);
        var destination = Path.Combine(root, "set-" + id);
        Directory.CreateDirectory(stage);
        try
        {
            Directory.CreateDirectory(Path.Combine(stage, "media"));
            var meter = new ProgressMeter(progress, total, paths.Count);
            foreach (var file in manifest.Files)
            {
                cancellation.ThrowIfCancellationRequested();
                await using var source = Find(entries, file.Path).Open();
                await using var target = new FileStream(Path.Combine(stage, file.Path), FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, true);
                if (await CopyAsync(source, target, file.Length, cancellation, meter) != file.Sha256)
                    throw new InvalidDataException("Media checksum mismatch. Copy or export the package again.");
                meter.FileFinished();
            }
            await File.WriteAllBytesAsync(Path.Combine(stage, SessionName), ProjectStorage.Serialize(project), cancellation);
            // Prepare final references before publication; completed cache folders are immutable and retained.
            RewriteSources(project, paths.ToDictionary(p => p.Key, p => Path.GetFullPath(p.Value, destination)));
            ProjectStorage.Validate(project, mixerLimits);
            cancellation.ThrowIfCancellationRequested();
            await MediaCacheFiles.RetryAsync(() => Directory.Move(stage, destination), cancellation);
            return new(project, Path.Combine(destination, SessionName), paths.Count, total);
        }
        finally
        {
            if (Directory.Exists(stage))
            {
                if (Path.GetDirectoryName(Path.GetFullPath(stage)) != root || Path.GetFileName(stage) != ".partial-" + id)
                    throw new IOException("Invalid staging cleanup path.");
                await MediaCacheFiles.RetryAsync(() => Directory.Delete(stage, true), CancellationToken.None);
            }
        }
    }

    private static string MediaPath(MediaResource resource)
    {
        var extension = Path.GetExtension(resource.Source).ToLowerInvariant();
        var kind = extension switch
        {
            ".png" or ".jpg" or ".jpeg" or ".bmp" or ".webp" => SourceKind.Image,
            ".gif" or ".apng" => SourceKind.Gif,
            ".glsl" or ".frag" or ".vmshader" => SourceKind.Shader,
            ".mp4" or ".mov" or ".mkv" or ".webm" or ".avi" => SourceKind.Video,
            _ => throw new InvalidDataException("Unsupported package media extension: " + extension)
        };
        if (kind != resource.Kind) throw new InvalidDataException("Package media type does not match its extension.");
        return $"media/{resource.Id:N}{extension}";
    }

    private static void RewriteSources(MixerProject project, IReadOnlyDictionary<Guid, string> paths)
    {
        for (var i = 0; i < project.Resources.Count; i++)
            if (project.Resources[i] is { } r && r.Kind.IsFileBacked() && paths.TryGetValue(r.Id, out var source))
                project.Resources[i] = r with { Source = source };
        foreach (var layer in project.Layers)
            foreach (var clip in layer.Clips)
                if (clip is { ResourceId: { } id } && clip.Kind.IsFileBacked() && paths.TryGetValue(id, out var source))
                    clip.Source = source;
    }

    private static void CheckLimits(PackageLimits limits)
    {
        if (limits.FileBytes < 1 || limits.TotalBytes < 1 || limits.FileBytes > 8L * 1024 * 1024 * 1024 || limits.TotalBytes > 32L * 1024 * 1024 * 1024)
            throw new ArgumentOutOfRangeException(nameof(limits));
    }

    private static long CheckSizes(IEnumerable<FileRecord> files, PackageLimits limits)
    {
        long total = 0;
        foreach (var file in files)
        {
            if (file.Length < 1 || file.Length > limits.FileBytes || file.Length > limits.TotalBytes - total)
                throw new InvalidDataException("Package media exceeds its size limit (8 GiB per file, 32 GiB total) or is empty.");
            total += file.Length;
        }
        return total;
    }

    private static ZipArchiveEntry Find(Dictionary<string, ZipArchiveEntry> entries, string name) =>
        entries.TryGetValue(name, out var entry) ? entry : throw new InvalidDataException("Missing package entry.");
    private static bool ValidHash(string? hash) => hash is { Length: 64 } && hash.All(c => c is >= '0' and <= '9' or >= 'A' and <= 'F');
    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
    private static async Task WriteEntryAsync(ZipArchive zip, string name, byte[] bytes, CancellationToken token)
    {
        await using var stream = zip.CreateEntry(name, CompressionLevel.Fastest).Open();
        await stream.WriteAsync(bytes, token);
    }
    private static async Task<byte[]> ReadEntryAsync(ZipArchiveEntry entry, int maximum, CancellationToken token)
    {
        if (entry.Length < 1 || entry.Length > maximum) throw new InvalidDataException("Package metadata exceeds its size limit or is empty.");
        await using var stream = entry.Open();
        using var output = new MemoryStream((int)entry.Length);
        await CopyAsync(stream, output, entry.Length, token, null);
        return output.ToArray();
    }
    private static async Task<string> CopyAsync(Stream source, Stream target, long length, CancellationToken token, ProgressMeter? meter)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[131072]; long copied = 0;
        int read;
        while ((read = await source.ReadAsync(buffer, token)) > 0)
        {
            if (read > length - copied) throw new InvalidDataException("Package entry expanded beyond its declared length.");
            hash.AppendData(buffer, 0, read);
            await target.WriteAsync(buffer.AsMemory(0, read), token);
            copied += read; meter?.Advance(read);
        }
        if (copied != length) throw new InvalidDataException("Truncated package media.");
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private sealed class ProgressMeter(IProgress<PackageProgress>? progress, long total, int files)
    {
        private long _bytes; private int _files;
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        public void Advance(int bytes) { _bytes += bytes; if (_clock.ElapsedMilliseconds >= 100) Report(); }
        public void FileFinished() { _files++; Report(); }
        private void Report() { progress?.Report(new(_bytes, total, _files, files)); _clock.Restart(); }
    }

    // ZIP/ZIP64 end records expose central-directory size/count without allocating every entry.
    // Only single-disk archives are accepted. Bound these before opening any compressed content.
    private static void CheckDirectoryBounds(FileStream stream)
    {
        var tail = new byte[(int)Math.Min(stream.Length, 65557)];
        stream.Position = stream.Length - tail.Length; stream.ReadExactly(tail);
        var offset = -1;
        for (var i = tail.Length - 22; i >= 0; i--)
            if (U32(tail, i) == 0x06054b50 && i + 22 + U16(tail, i + 20) == tail.Length) { offset = i; break; }
        if (offset < 0 || U16(tail, offset + 4) != 0 || U16(tail, offset + 6) != 0)
            throw new InvalidDataException("Invalid or multi-disk package.");
        ulong count = U16(tail, offset + 10), size = U32(tail, offset + 12), start = U32(tail, offset + 16);
        var endPosition = stream.Length - tail.Length + offset;
        if (count == ushort.MaxValue || size == uint.MaxValue || start == uint.MaxValue)
        {
            if (endPosition < 76) throw new InvalidDataException("Missing ZIP64 directory.");
            stream.Position = endPosition - 20;
            var locator = new byte[20]; stream.ReadExactly(locator);
            var recordOffset = U64(locator, 8);
            if (U32(locator, 0) != 0x07064b50 || U32(locator, 4) != 0 || U32(locator, 16) != 1 || recordOffset > (ulong)(endPosition - 76))
                throw new InvalidDataException("Invalid ZIP64 directory.");
            stream.Position = (long)recordOffset;
            var record = new byte[56]; stream.ReadExactly(record);
            if (U32(record, 0) != 0x06064b50 || U64(record, 4) < 44 || U32(record, 16) != 0 || U32(record, 20) != 0 || U64(record, 24) != U64(record, 32))
                throw new InvalidDataException("Invalid ZIP64 directory.");
            count = U64(record, 32); size = U64(record, 40); start = U64(record, 48);
        }
        else if (U16(tail, offset + 8) != count) throw new InvalidDataException("Invalid ZIP directory count.");
        if (count is < 2 or > MaximumFiles + 2 || size > 1024 * 1024 || start > (ulong)stream.Length || size > (ulong)stream.Length - start)
            throw new InvalidDataException("Package directory exceeds its size/count limit.");
        stream.Position = (long)start;
        var directory = new byte[(int)size]; stream.ReadExactly(directory);
        var cursor = 0;
        for (ulong i = 0; i < count; i++)
        {
            if (cursor > directory.Length - 46 || U32(directory, cursor) != 0x02014b50)
                throw new InvalidDataException("Invalid package directory entry.");
            cursor += 46 + U16(directory, cursor + 28) + U16(directory, cursor + 30) + U16(directory, cursor + 32);
        }
        if (cursor != directory.Length) throw new InvalidDataException("Invalid package directory length.");
        stream.Position = 0;
    }
    private static ushort U16(byte[] b, int i) => BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(i, 2));
    private static uint U32(byte[] b, int i) => BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(i, 4));
    private static ulong U64(byte[] b, int i) => BinaryPrimitives.ReadUInt64LittleEndian(b.AsSpan(i, 8));
}
