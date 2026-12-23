using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace VideoMixer.Core;

public sealed record CameraProfile(Guid Id, string Name, string DeviceId, string CameraName, LiveInputCorrection Correction);

/// <summary>Snapshot library for per-input corrections, independent of sessions and effect presets.</summary>
public sealed partial class CameraProfileStore(string path)
{
    public const int MaxProfiles = 256;
    public const int MaxNameLength = 128;
    public const int MaxBytes = 4 * 1024 * 1024;
    public const string FileExtension = ".camera.json";
    public const int MaxFileBytes = 16 * 1024;
    private sealed record AssignmentLabels(string? SourceName, string? TargetName);
    private sealed record Library(int Version, ImmutableArray<CameraProfile> Profiles, Guid SourceLibraryId = default,
        ImmutableDictionary<string, string>? RememberedAssignments = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ImmutableDictionary<string, AssignmentLabels>? AssignmentNames = null);
    private sealed record ProfileFile(int Version, string Name, double Temperature, double Tint, double ExposureEv, double BlackPoint)
    {
        public LiveInputCorrection Correction => new(Temperature, Tint, ExposureEv, BlackPoint);
    }
    private const int LibraryVersion = 2;
    private const int FileVersion = 1;
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        MaxDepth = 8,
        IgnoreReadOnlyProperties = true,
        RespectRequiredConstructorParameters = true
    };

    private readonly BoundedLibraryFile _file = new(path, MaxBytes, "Camera profile library", "4 MiB");
    private readonly SemaphoreSlim _gate = new(1, 1);
    private string? _fingerprint;
    private Guid _sourceLibraryId;
    private ImmutableDictionary<string, CameraProfileRememberedAssignment> _rememberedAssignments =
        ImmutableDictionary<string, CameraProfileRememberedAssignment>.Empty;
    public bool Loaded { get; private set; }
    public ImmutableArray<CameraProfile> Profiles { get; private set; } = [];
    public static string DefaultPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "VideoMixer", "camera-profiles", "library.json");

    public async Task LoadAsync(CancellationToken cancellation = default)
    {
        await _gate.WaitAsync(cancellation);
        try
        {
            Loaded = false;
            var bytes = await _file.ReadAsync(cancellation);
            var library = bytes is null ? new Library(1, []) :
                JsonSerializer.Deserialize<Library>(bytes, Options) ?? throw new InvalidDataException("Empty camera profile library.");
            Validate(library);
            cancellation.ThrowIfCancellationRequested();
            Profiles = library.Profiles;
            // Version 1 appended profiles in order. Seed its origin from the first saved profile until an edit persists it.
            _sourceLibraryId = library.Version == LibraryVersion ? library.SourceLibraryId : Profiles.FirstOrDefault()?.Id ?? Guid.NewGuid();
            _rememberedAssignments = library.Version == LibraryVersion ? ReadAssignments(library) :
                ImmutableDictionary<string, CameraProfileRememberedAssignment>.Empty;
            _fingerprint = BoundedLibraryFile.Fingerprint(bytes);
            Loaded = true;
        }
        finally { _gate.Release(); }
    }

    public Task<CameraProfile> SaveAsync(string name, string deviceId, string cameraName, LiveInputCorrection correction,
        CancellationToken cancellation = default) =>
        AddAsync(name.Trim(), deviceId, cameraName, correction, renameOnConflict: false, cancellation);

    public async Task<CameraProfile> ImportAsync(string path, string deviceId, string cameraName, CancellationToken cancellation = default)
    {
        var bytes = await AtomicFile.ReadBoundedAsync(path, MaxFileBytes, "Camera profile file exceeds 16 KiB.", cancellation);
        var file = JsonSerializer.Deserialize<ProfileFile>(bytes, Options) ?? throw new InvalidDataException("Empty camera profile file.");
        if (file.Version != FileVersion) throw new InvalidDataException("Unsupported camera profile file version.");
        var correction = file.Correction;
        if (!IsLabel(file.Name) || !correction.IsValid) throw new InvalidDataException("Invalid camera profile name or correction values.");
        return await AddAsync(file.Name, deviceId, cameraName, correction, renameOnConflict: true, cancellation);
    }

    public Task ExportAsync(string path, CameraProfile profile, CancellationToken cancellation = default)
    {
        if (!IsValid(profile)) throw new InvalidDataException("Invalid camera profile.");
        var correction = profile.Correction;
        var file = new ProfileFile(FileVersion, profile.Name, correction.Temperature, correction.Tint, correction.ExposureEv, correction.BlackPoint);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(file, Options);
        return AtomicFile.ReplaceAsync(ExportPath(path), bytes, cancellation);
    }

    private string ExportPath(string path)
    {
        var fullPath = Path.GetFullPath(path);
        if (string.Equals(fullPath, _file.FilePath, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            throw new InvalidOperationException("Choose a separate export file for camera profiles.");
        return fullPath;
    }

    private static CameraProfile NewProfile(string name, string deviceId, string cameraName, LiveInputCorrection correction)
    {
        if (!IsLabel(name)) throw new InvalidDataException($"Use a profile name with 1 to {MaxNameLength} characters on one line.");
        var profile = new CameraProfile(Guid.NewGuid(), name, deviceId, NormalizeCameraLabel(cameraName) ?? "Video input", correction);
        if (!IsValid(profile)) throw new InvalidDataException("Invalid camera or correction values.");
        return profile;
    }

    private static string? NormalizeCameraLabel(string? name)
    {
        if (name is null) return null;
        var normalized = new string(name.Where(character => !char.IsControl(character)).Take(MaxNameLength).ToArray()).Trim();
        if (normalized.Length > 0 && char.IsHighSurrogate(normalized[^1])) normalized = normalized[..^1].TrimEnd();
        return normalized.Length == 0 ? null : normalized;
    }

    private async Task<CameraProfile> AddAsync(string name, string deviceId, string cameraName, LiveInputCorrection correction,
        bool renameOnConflict, CancellationToken cancellation)
    {
        var profile = NewProfile(name, deviceId, cameraName, correction);
        var added = await AddProfilesAsync([profile], renameOnConflict, cancellation);
        return added[0];
    }

    private async Task<ImmutableArray<CameraProfile>> AddProfilesAsync(IReadOnlyList<CameraProfile> profiles,
        bool renameOnConflict, CancellationToken cancellation, IReadOnlyDictionary<string, CameraProfileRememberedAssignment?>? assignmentChanges = null)
    {
        await _gate.WaitAsync(cancellation);
        try
        {
            if (!Loaded) throw new InvalidOperationException("Reload the camera profiles before saving.");
            if (profiles.Count > MaxProfiles - Profiles.Length)
                throw new InvalidDataException($"The library holds up to {MaxProfiles} camera profiles.");
            var namesByDevice = Profiles.GroupBy(profile => profile.DeviceId, StringComparer.Ordinal).ToDictionary(group => group.Key,
                group => group.Select(profile => profile.Name).ToHashSet(StringComparer.OrdinalIgnoreCase), StringComparer.Ordinal);
            var copies = ImmutableArray.CreateBuilder<CameraProfile>(profiles.Count);
            foreach (var profile in profiles)
            {
                if (!namesByDevice.TryGetValue(profile.DeviceId, out var names))
                    namesByDevice[profile.DeviceId] = names = new(StringComparer.OrdinalIgnoreCase);
                if (names.Add(profile.Name))
                {
                    copies.Add(profile);
                    continue;
                }
                if (!renameOnConflict) throw new InvalidDataException("This camera already has a profile with that name.");
                var name = FindCopyName(profile.Name, names);
                names.Add(name);
                copies.Add(profile with { Name = name });
            }
            var added = copies.MoveToImmutable();
            var assignments = _rememberedAssignments;
            if (assignmentChanges is not null)
                foreach (var (source, assignment) in assignmentChanges)
                {
                    var sourceName = assignments.GetValueOrDefault(source)?.SourceName;
                    assignments = assignment is null ? assignments.Remove(source) :
                        assignments.SetItem(source, assignment with { SourceName = sourceName ?? assignment.SourceName });
                }
            await WriteLibraryAsync(Profiles.AddRange(added), assignments, cancellation);
            return added;
        }
        finally { _gate.Release(); }
    }

    private async Task WriteLibraryAsync(ImmutableArray<CameraProfile> profiles,
        ImmutableDictionary<string, CameraProfileRememberedAssignment> assignments, CancellationToken cancellation)
    {
        if (assignments.Count > MaxProfiles) throw new InvalidDataException($"The library holds up to {MaxProfiles} saved camera assignments.");
        var devices = assignments.ToImmutableDictionary(pair => pair.Key, pair => pair.Value.DeviceId, StringComparer.Ordinal);
        var names = assignments.Values.Where(assignment => assignment.SourceName is not null || assignment.TargetName is not null)
            .ToImmutableDictionary(assignment => assignment.SourceKey, assignment => new AssignmentLabels(assignment.SourceName, assignment.TargetName),
                StringComparer.Ordinal);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new Library(LibraryVersion, profiles, _sourceLibraryId, devices,
            names.IsEmpty ? null : names), Options);
        await _file.WriteAsync(bytes, _fingerprint, cancellation);
        Profiles = profiles;
        _rememberedAssignments = assignments;
        _fingerprint = BoundedLibraryFile.Fingerprint(bytes);
    }

    private static ImmutableDictionary<string, CameraProfileRememberedAssignment> ReadAssignments(Library library) =>
        library.RememberedAssignments!.ToImmutableDictionary(pair => pair.Key, pair =>
        {
            var names = library.AssignmentNames?.GetValueOrDefault(pair.Key);
            return new CameraProfileRememberedAssignment(pair.Key, names?.SourceName, pair.Value, names?.TargetName);
        }, StringComparer.Ordinal);

    private static string FindCopyName(string name, HashSet<string> names)
    {
        for (var number = 2; ; number++)
        {
            var suffix = FormattableString.Invariant($" ({number})");
            var length = Math.Min(name.Length, MaxNameLength - suffix.Length);
            if (char.IsHighSurrogate(name[length - 1])) length--;
            var candidate = name[..length].TrimEnd() + suffix;
            if (!names.Contains(candidate)) return candidate;
        }
    }

    private static void Validate(Library library)
    {
        if (library.Version is < 1 or > LibraryVersion || library.Profiles.IsDefault || library.Profiles.Length > MaxProfiles)
            throw new InvalidDataException("Unsupported or oversized camera profile library.");
        if (library.Version == LibraryVersion)
        {
            var assignments = library.RememberedAssignments;
            if (library.SourceLibraryId == Guid.Empty || assignments is null || assignments.Count > MaxProfiles || assignments.Any(assignment =>
                !IsSourceKey(assignment.Key) || !LiveCaptureDeviceId.IsValid(assignment.Value)))
                throw new InvalidDataException("Invalid saved camera assignments.");
            if (library.AssignmentNames is { } namesBySource && (namesBySource.Count > assignments.Count ||
                namesBySource.Any(pair => !assignments.ContainsKey(pair.Key) || pair.Value is not { } labels ||
                    labels.SourceName is not null && !IsLabel(labels.SourceName) || labels.TargetName is not null && !IsLabel(labels.TargetName))))
                throw new InvalidDataException("Invalid saved camera assignment names.");
        }
        var ids = new HashSet<Guid>();
        var names = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var profile in library.Profiles)
        {
            if (profile is null || !IsValid(profile) || !ids.Add(profile.Id)) throw new InvalidDataException("Invalid camera profile.");
            if (!names.TryGetValue(profile.DeviceId, out var cameraNames))
                names[profile.DeviceId] = cameraNames = new(StringComparer.OrdinalIgnoreCase);
            if (!cameraNames.Add(profile.Name)) throw new InvalidDataException("Duplicate camera profile name.");
        }
    }

    private static bool IsValid(CameraProfile profile) => profile.Id != Guid.Empty && LiveCaptureDeviceId.IsValid(profile.DeviceId) &&
        IsLabel(profile.Name) && IsLabel(profile.CameraName) && profile.Correction.IsValid;

    private static bool IsLabel(string? name) => name is { Length: > 0 and <= MaxNameLength } && name == name.Trim() && !name.Any(char.IsControl);
}
