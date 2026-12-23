using System.Text.Json;
using VideoMixer.Core;
using Xunit;

namespace VideoMixer.Tests;

public sealed class CameraProfilePackageTests : IDisposable
{
    private const string SourceA = "@device_sw_{fixture}\\first";
    private const string SourceB = "@device_sw_{fixture}\\FIRST";
    private const string TargetA = "@device_sw_{target}\\one";
    private const string TargetB = "@device_sw_{target}\\two";
    private static readonly LiveInputCorrection Grade = new(25, -12, .75, -4);
    private static readonly LiveInputCorrection Night = new(-10, 5, -.8, -9);
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "Fluxelier-camera-package-" + Guid.NewGuid().ToString("N"));
    private string PackagePath => Path.Combine(_directory, "fixture" + CameraProfileStore.PackageExtension);
    private string LibraryPath(string instance) => Path.Combine(_directory, instance, "library.json");

    [Fact]
    public async Task SelectedProfilesRoundTripAsSeparateSourceGroupsToExplicitLocalInputs()
    {
        var source = await Open("source");
        var first = await source.SaveAsync("Studio", SourceA, "Camera 🎥", Grade);
        var second = await source.SaveAsync("Night", SourceA, "Camera 🎥", Night);
        var third = await source.SaveAsync("Studio", SourceB, "Camera 🎥", default);
        await source.SaveAsync("Keep here", SourceB, "Camera 🎥", Grade);
        var sourceBytes = await File.ReadAllBytesAsync(LibraryPath("source"));
        await source.ExportPackageAsync(PackagePath, [first, second, third]);

        var packageBytes = await File.ReadAllBytesAsync(PackagePath);
        var package = await CameraProfileStore.ReadPackageAsync(PackagePath);
        Assert.Equal(2, package.Version);
        Assert.Equal(2, package.Inputs.Length);
        Assert.Equal(new[] { "Studio", "Night" }, package.Inputs[0].Profiles.Select(profile => profile.Name));
        Assert.Equal("Studio", Assert.Single(package.Inputs[1].Profiles).Name);
        Assert.Equal(package.Inputs[0].CameraName, package.Inputs[1].CameraName);
        using var document = JsonDocument.Parse(packageBytes);
        var exportedInput = document.RootElement.GetProperty("Inputs")[0];
        Assert.Equal(new[] { "CameraName", "Profiles", "SourceKey" }, exportedInput.EnumerateObject().Select(property => property.Name));
        Assert.Equal(new[] { "BlackPoint", "ExposureEv", "Name", "Temperature", "Tint" },
            exportedInput.GetProperty("Profiles")[0].EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));

        var destination = await Open("target");
        var copies = await destination.ImportPackageAsync(package, [new(0, TargetB, "Local B"), new(1, TargetA, "Local A")]);
        Assert.Equal(new[] { TargetB, TargetB, TargetA }, copies.Select(profile => profile.DeviceId));
        Assert.Equal(new[] { "Local B", "Local B", "Local A" }, copies.Select(profile => profile.CameraName));
        Assert.Equal(new[] { Grade, Night, default }, copies.Select(profile => profile.Correction));
        Assert.DoesNotContain(copies, profile => profile.Id == first.Id || profile.Id == second.Id || profile.Id == third.Id);
        Assert.Equal(copies.ToArray(), (await Open("target")).Profiles.ToArray());
        Assert.Equal(sourceBytes, await File.ReadAllBytesAsync(LibraryPath("source")));
        Assert.Equal(packageBytes, await File.ReadAllBytesAsync(PackagePath));
    }

    [Fact]
    public async Task SavedAssignmentsFollowSourcesAcrossReorderedExportsAndLibraryMigration()
    {
        var first = new CameraProfile(Guid.NewGuid(), "Studio", SourceA, "Same camera name", Grade);
        var second = new CameraProfile(Guid.NewGuid(), "Studio", SourceB, "Same camera name", Night);
        var sourcePath = LibraryPath("source");
        Directory.CreateDirectory(Path.GetDirectoryName(sourcePath)!);
        await File.WriteAllTextAsync(sourcePath, JsonSerializer.Serialize(new { Version = 1, Profiles = new[] { first, second } }));
        var source = await Open("source");
        var legacyLibraryBytes = await File.ReadAllBytesAsync(sourcePath);
        await source.ExportPackageAsync(PackagePath, [first, second]);
        Assert.Equal(legacyLibraryBytes, await File.ReadAllBytesAsync(sourcePath));
        var package = await CameraProfileStore.ReadPackageAsync(PackagePath);
        Assert.NotEqual(package.Inputs[0].SourceKey, package.Inputs[1].SourceKey);

        var target = await Open("target");
        await target.ImportPackageAsync(package, [new(0, TargetA, "A"), new(1, TargetB, "B")], rememberAssignments: true);
        var alternative = await source.SaveAsync("Daylight", SourceA, "Renamed camera", default);
        source = await Open("source");
        await source.ExportPackageAsync(PackagePath, [second, alternative]);
        var reordered = await CameraProfileStore.ReadPackageAsync(PackagePath);
        Assert.Equal(package.Inputs[0].SourceKey, reordered.Inputs[1].SourceKey);
        Assert.Equal(package.Inputs[1].SourceKey, reordered.Inputs[0].SourceKey);
        target = await Open("target");
        var suggestions = target.FindRememberedAssignments(reordered);
        Assert.Equal(TargetB, suggestions[0]);
        Assert.Equal(TargetA, suggestions[1]);

        var otherComputer = await Open("other-source");
        var identicallyNamed = await otherComputer.SaveAsync("Studio", SourceA, first.CameraName, first.Correction);
        await otherComputer.ExportPackageAsync(PackagePath, [identicallyNamed]);
        var otherPackage = await CameraProfileStore.ReadPackageAsync(PackagePath);
        Assert.NotEqual(package.Inputs[0].SourceKey, otherPackage.Inputs[0].SourceKey);
        Assert.Empty(target.FindRememberedAssignments(otherPackage));
    }

    [Fact]
    public async Task LegacyChoicesAreScopedToThePackageAndOnlyChangeWhenRemembering()
    {
        var package = Package();
        var destination = await Open("target");
        await destination.ImportPackageAsync(package, [new(0, TargetA, "A"), new(1, TargetB, "B")], rememberAssignments: true);
        await File.WriteAllTextAsync(PackagePath, JsonSerializer.Serialize(package));
        var reread = await CameraProfileStore.ReadPackageAsync(PackagePath);
        destination = await Open("target");
        Assert.Equal(TargetA, destination.FindRememberedAssignments(reread)[0]);
        Assert.Equal(TargetB, destination.FindRememberedAssignments(reread)[1]);
        Assert.Empty(destination.FindRememberedAssignments(package with { Inputs = package.Inputs.RemoveAt(2) }));

        await destination.ImportPackageAsync(reread, [new(0, TargetB, "B")]);
        Assert.Equal(TargetA, destination.FindRememberedAssignments(reread)[0]);
        Assert.Equal(TargetB, destination.FindRememberedAssignments(reread)[1]);
        await destination.ImportPackageAsync(reread, [new(0, TargetB, "B")], rememberAssignments: true);
        destination = await Open("target");
        var saved = Assert.Single(destination.FindRememberedAssignments(reread));
        Assert.Equal(KeyValuePair.Create(0, TargetB), saved);
    }

    [Fact]
    public async Task UnassignedGroupsAreSkippedAndNamesAreResolvedWithinTheWholeBatch()
    {
        var destination = await Open("target");
        var existing = await destination.SaveAsync("studio", TargetA, "Local A", default);
        var package = Package();
        var copies = await destination.ImportPackageAsync(package, [new(0, TargetA, "Local A"), new(1, TargetA, "Local A")]);
        Assert.Equal(new[] { "Studio (2)", "Studio (3)" }, copies.Select(profile => profile.Name));
        Assert.Equal(existing, destination.Profiles[0]);
        Assert.DoesNotContain(destination.Profiles, profile => profile.Name == "Skip me");
        Assert.True(copies[0].Id != copies[1].Id);
    }

    [Fact]
    public async Task MalformedUnsupportedAndOversizedPackagesAreRejected()
    {
        Directory.CreateDirectory(_directory);
        await File.WriteAllTextAsync(PackagePath, JsonSerializer.Serialize(Package() with { Version = 3 }));
        await Assert.ThrowsAsync<InvalidDataException>(() => CameraProfileStore.ReadPackageAsync(PackagePath));
        var duplicatedKeys = Package() with { Version = 2, Inputs = [.. Package().Inputs.Select(input => input with { SourceKey = new string('A', 64) })] };
        await File.WriteAllTextAsync(PackagePath, JsonSerializer.Serialize(duplicatedKeys));
        await Assert.ThrowsAsync<InvalidDataException>(() => CameraProfileStore.ReadPackageAsync(PackagePath));
        await File.WriteAllTextAsync(PackagePath, """
            {"Version":1,"Inputs":[{"CameraName":"Studio","Profiles":[{"Name":"Missing tint","Temperature":1,"ExposureEv":0,"BlackPoint":0}]}]}
            """);
        await Assert.ThrowsAsync<JsonException>(() => CameraProfileStore.ReadPackageAsync(PackagePath));
        var bad = new CameraProfilePackage(1, [new("Camera", [new("Too warm", 101, 0, 0, 0)])]);
        await File.WriteAllTextAsync(PackagePath, JsonSerializer.Serialize(bad));
        await Assert.ThrowsAsync<InvalidDataException>(() => CameraProfileStore.ReadPackageAsync(PackagePath));
        await File.WriteAllBytesAsync(PackagePath, new byte[CameraProfileStore.MaxPackageBytes + 1]);
        await Assert.ThrowsAsync<InvalidDataException>(() => CameraProfileStore.ReadPackageAsync(PackagePath));
    }

    [Fact]
    public async Task InvalidAssignmentsAndInsufficientCapacityLeaveEveryProfileUntouched()
    {
        var path = LibraryPath("target");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var existing = Enumerable.Range(1, CameraProfileStore.MaxProfiles - 1)
            .Select(index => new CameraProfile(Guid.NewGuid(), $"Stored {index}", TargetA, "Local A", Grade)).ToArray();
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(new { Version = 1, Profiles = existing }));
        var bytes = await File.ReadAllBytesAsync(path);
        var destination = await Open("target");
        var package = Package();
        await Assert.ThrowsAsync<InvalidDataException>(() => destination.ImportPackageAsync(package, []));
        await Assert.ThrowsAsync<InvalidDataException>(() => destination.ImportPackageAsync(package, [new(0, TargetA, "A"), new(0, TargetB, "B")]));
        await Assert.ThrowsAsync<InvalidDataException>(() => destination.ImportPackageAsync(package, [new(0, TargetA, "A"), new(1, "Invalid", "B")]));
        await Assert.ThrowsAsync<InvalidDataException>(() => destination.ImportPackageAsync(package, [new(0, TargetA, "A"), new(1, TargetB, "B")],
            rememberAssignments: true));
        Assert.Equal(existing, destination.Profiles.ToArray());
        Assert.Equal(bytes, await File.ReadAllBytesAsync(path));
        Assert.Empty(destination.FindRememberedAssignments(package));
        var last = Assert.Single(await destination.ImportPackageAsync(package, [new(0, TargetA, "A")]));
        Assert.Equal(last, destination.Profiles[^1]);
        Assert.Equal(CameraProfileStore.MaxProfiles, destination.Profiles.Length);
    }

    [Fact]
    public async Task CancellationAndStaleWritersPreserveTheLastCompletedBatch()
    {
        var destination = await Open("target");
        var stale = await Open("target");
        var package = Package();
        CameraProfilePackageAssignment[] assignments = [new(0, TargetA, "Local A"), new(1, TargetB, "Local B")];
        var copies = await destination.ImportPackageAsync(package, assignments, rememberAssignments: true);
        await destination.ExportPackageAsync(PackagePath, copies);
        var libraryBytes = await File.ReadAllBytesAsync(LibraryPath("target"));
        var packageBytes = await File.ReadAllBytesAsync(PackagePath);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        CameraProfilePackageAssignment[] replacements = [new(0, TargetB, "B"), new(1, TargetA, "A")];
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => destination.ImportPackageAsync(package, replacements,
            rememberAssignments: true, cancelled.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => destination.ExportPackageAsync(PackagePath, [copies[0]], cancelled.Token));
        await Assert.ThrowsAsync<IOException>(() => stale.ImportPackageAsync(package, replacements, rememberAssignments: true));
        Assert.Empty(stale.Profiles);
        Assert.Empty(stale.FindRememberedAssignments(package));
        Assert.Equal(TargetA, destination.FindRememberedAssignments(package)[0]);
        Assert.Equal(copies.ToArray(), destination.Profiles.ToArray());
        Assert.Equal(libraryBytes, await File.ReadAllBytesAsync(LibraryPath("target")));
        Assert.Equal(packageBytes, await File.ReadAllBytesAsync(PackagePath));
        Assert.Empty(Directory.GetFiles(_directory, "*.tmp", SearchOption.AllDirectories));
    }

    private static CameraProfilePackage Package() => new(1,
        [new("Camera A", [new("Studio", 25, -12, .75, -4)]), new("Camera B", [new("Studio", -10, 5, -.8, -9)]),
            new("Camera C", [new("Skip me", 0, 0, 0, 0)])]);

    private async Task<CameraProfileStore> Open(string instance)
    {
        Directory.CreateDirectory(_directory);
        var store = new CameraProfileStore(LibraryPath(instance));
        await store.LoadAsync();
        return store;
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }
}
