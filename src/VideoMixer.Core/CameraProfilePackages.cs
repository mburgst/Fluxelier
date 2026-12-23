using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace VideoMixer.Core;

public sealed record CameraProfilePackage(int Version, ImmutableArray<CameraProfilePackageInput> Inputs);
public sealed record CameraProfilePackageInput(string CameraName, ImmutableArray<CameraProfilePackageEntry> Profiles,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? SourceKey = null);
public sealed record CameraProfilePackageEntry(string Name, double Temperature, double Tint, double ExposureEv, double BlackPoint)
{
    public LiveInputCorrection Correction => new(Temperature, Tint, ExposureEv, BlackPoint);

    internal static CameraProfilePackageEntry FromProfile(CameraProfile profile) => new(profile.Name, profile.Correction.Temperature,
        profile.Correction.Tint, profile.Correction.ExposureEv, profile.Correction.BlackPoint);
}

/// <summary>Maps a package-local input index to an input on the receiving computer.</summary>
public sealed record CameraProfilePackageAssignment(int InputIndex, string DeviceId, string CameraName);

public sealed partial class CameraProfileStore
{
    public const string PackageExtension = ".camerapack.json";
    public const int MaxPackageBytes = 1024 * 1024;
    private const int PackageVersion = 2;
    private const string PackageSizeError = "Camera profile package exceeds 1 MiB.";

    public Task ExportPackageAsync(string path, IReadOnlyList<CameraProfile> profiles, CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        if (profiles.Count is < 1 or > MaxProfiles || profiles.Any(profile => profile is null || !IsValid(profile)) ||
            profiles.Select(profile => profile.Id).Distinct().Count() != profiles.Count)
            throw new InvalidDataException("Choose a valid selection of camera profiles for export.");

        var sourceLibraryId = _sourceLibraryId == Guid.Empty ? profiles[0].Id : _sourceLibraryId;
        var inputs = profiles.GroupBy(profile => profile.DeviceId, StringComparer.Ordinal)
            .Select(group => new CameraProfilePackageInput(group.First().CameraName,
                group.Select(CameraProfilePackageEntry.FromProfile).ToImmutableArray(),
                HashSource(FormattableString.Invariant($"Fluxelier camera source\n{sourceLibraryId:N}\n{group.Key}")))).ToImmutableArray();
        var package = new CameraProfilePackage(PackageVersion, inputs);
        ValidatePackage(package);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(package, Options);
        if (bytes.Length > MaxPackageBytes) throw new InvalidDataException(PackageSizeError);
        return AtomicFile.ReplaceAsync(ExportPath(path), bytes, cancellation);
    }

    public static async Task<CameraProfilePackage> ReadPackageAsync(string path, CancellationToken cancellation = default)
    {
        var bytes = await AtomicFile.ReadBoundedAsync(path, MaxPackageBytes, PackageSizeError, cancellation);
        var package = JsonSerializer.Deserialize<CameraProfilePackage>(bytes, Options) ??
            throw new InvalidDataException("Empty camera profile package.");
        ValidatePackage(package);
        cancellation.ThrowIfCancellationRequested();
        return package;
    }

    public Task<ImmutableArray<CameraProfile>> ImportPackageAsync(CameraProfilePackage package,
        IReadOnlyList<CameraProfilePackageAssignment> assignments, CancellationToken cancellation = default) =>
        ImportPackageAsync(package, assignments, rememberAssignments: false, cancellation);

    public Task<ImmutableArray<CameraProfile>> ImportPackageAsync(CameraProfilePackage package,
        IReadOnlyList<CameraProfilePackageAssignment> assignments, bool rememberAssignments, CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        ValidatePackage(package);
        if (assignments.Count == 0 || assignments.Count > package.Inputs.Length)
            throw new InvalidDataException("Assign at least one group to a local video input.");
        var seen = new HashSet<int>();
        var profiles = new List<CameraProfile>();
        var sourceKeys = rememberAssignments ? PackageSourceKeys(package) : [];
        // A missing assignment represents an explicit skip in the import dialog.
        var changes = sourceKeys.ToDictionary(source => source, _ => (CameraProfileRememberedAssignment?)null, StringComparer.Ordinal);
        foreach (var assignment in assignments)
        {
            if (assignment is null || assignment.InputIndex < 0 || assignment.InputIndex >= package.Inputs.Length ||
                !seen.Add(assignment.InputIndex) || !LiveCaptureDeviceId.IsValid(assignment.DeviceId) || assignment.CameraName is null)
                throw new InvalidDataException("Invalid camera profile package assignment.");
            foreach (var profile in package.Inputs[assignment.InputIndex].Profiles)
                profiles.Add(NewProfile(profile.Name, assignment.DeviceId, assignment.CameraName, profile.Correction));
            if (rememberAssignments)
            {
                var source = sourceKeys[assignment.InputIndex];
                changes[source] = new(source, package.Inputs[assignment.InputIndex].CameraName, assignment.DeviceId,
                    NormalizeCameraLabel(assignment.CameraName));
            }
        }
        return AddProfilesAsync(profiles, renameOnConflict: true, cancellation, rememberAssignments ? changes : null);
    }

    public IReadOnlyDictionary<int, string> FindRememberedAssignments(CameraProfilePackage package)
    {
        ValidatePackage(package);
        var assignments = _rememberedAssignments;
        var matches = new Dictionary<int, string>();
        if (assignments.IsEmpty) return matches;
        var keys = PackageSourceKeys(package);
        for (var index = 0; index < keys.Length; index++)
            if (assignments.TryGetValue(keys[index], out var assignment)) matches.Add(index, assignment.DeviceId);
        return matches;
    }

    private static string[] PackageSourceKeys(CameraProfilePackage package)
    {
        if (package.Version == PackageVersion) return package.Inputs.Select(input => input.SourceKey!).ToArray();
        // Legacy packages have only display names and order. Reuse choices for the same package content.
        var fingerprint = BoundedLibraryFile.Fingerprint(JsonSerializer.SerializeToUtf8Bytes(package, Options));
        return Enumerable.Range(0, package.Inputs.Length)
            .Select(index => HashSource(FormattableString.Invariant($"Fluxelier legacy camera source\n{fingerprint}\n{index}"))).ToArray();
    }

    private static string HashSource(string source) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source)));

    private static bool IsSourceKey(string? key) => key is { Length: 64 } && key.All(character => character is >= '0' and <= '9' or >= 'A' and <= 'F');

    private static void ValidatePackage(CameraProfilePackage package)
    {
        if (package is null || package.Version is < 1 or > PackageVersion || package.Inputs.IsDefaultOrEmpty || package.Inputs.Length > MaxProfiles)
            throw new InvalidDataException("Unsupported or empty camera profile package.");
        var count = 0;
        var sources = new HashSet<string>(StringComparer.Ordinal);
        foreach (var input in package.Inputs)
        {
            if (input is null || !IsLabel(input.CameraName) || input.Profiles.IsDefaultOrEmpty || input.Profiles.Length > MaxProfiles - count)
                throw new InvalidDataException("Invalid or oversized camera profile package group.");
            if (package.Version == PackageVersion && (!IsSourceKey(input.SourceKey) || !sources.Add(input.SourceKey!)) ||
                package.Version == 1 && input.SourceKey is not null)
                throw new InvalidDataException("Invalid or duplicate source key in the camera profile package.");
            count += input.Profiles.Length;
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var profile in input.Profiles)
            {
                if (profile is null || !IsLabel(profile.Name) || !profile.Correction.IsValid || !names.Add(profile.Name))
                    throw new InvalidDataException("Invalid or duplicate camera profile in a package group.");
            }
        }
    }
}
