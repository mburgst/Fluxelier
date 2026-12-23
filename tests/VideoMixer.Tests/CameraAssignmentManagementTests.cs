using System.Text.Json;
using VideoMixer.Core;
using Xunit;

namespace VideoMixer.Tests;

public sealed class CameraAssignmentManagementTests : IDisposable
{
    private const string First = "@device_sw_{target}\\one";
    private const string Second = "@device_sw_{target}\\two";
    private static readonly string SourceA = new('A', 64);
    private static readonly string SourceB = new('B', 64);
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "Fluxelier-assignment-test-" + Guid.NewGuid().ToString("N"));
    private string LibraryFile => Path.Combine(_directory, "library.json");

    [Fact]
    public async Task LegacyAssignmentsCanBeLabeledRetargetedAndDeletedIndependentlyOfProfiles()
    {
        Directory.CreateDirectory(_directory);
        var profile = new CameraProfile(Guid.NewGuid(), "Stored profile", First, "Local input one", new(10, -5, .5, 0));
        var origin = Guid.NewGuid();
        await File.WriteAllTextAsync(LibraryFile, JsonSerializer.Serialize(new
        {
            Version = 2, Profiles = new[] { profile }, SourceLibraryId = origin,
            RememberedAssignments = new Dictionary<string, string> { [SourceA] = First, [SourceB] = Second }
        }));
        var store = await Open();
        var old = store.SavedAssignments.Single(assignment => assignment.SourceKey == SourceA);
        Assert.Null(old.SourceName);
        Assert.Null(old.TargetName);
        await store.UpdateRememberedAssignmentAsync(old, "  Stage left  ", Second, "Local input two");
        store = await Open();
        Assert.Equal(profile, Assert.Single(store.Profiles));
        var changed = store.SavedAssignments.Single(assignment => assignment.SourceKey == SourceA);
        Assert.Equal(new CameraProfileRememberedAssignment(SourceA, "Stage left", Second, "Local input two"), changed);
        Assert.Equal(Second, store.FindRememberedAssignments(Package())[0]);

        await store.DeleteRememberedAssignmentAsync(changed);
        store = await Open();
        Assert.Equal(SourceB, Assert.Single(store.SavedAssignments).SourceKey);
        Assert.Equal(profile, Assert.Single(store.Profiles));
        Assert.Equal(KeyValuePair.Create(1, Second), Assert.Single(store.FindRememberedAssignments(Package())));
        using var persisted = JsonDocument.Parse(await File.ReadAllBytesAsync(LibraryFile));
        Assert.Equal(origin, persisted.RootElement.GetProperty("SourceLibraryId").GetGuid());
        Assert.Equal(2, persisted.RootElement.GetProperty("Version").GetInt32());
    }

    [Fact]
    public async Task ImportStoresNamesAndPreservesManagedLabelsOnReassignment()
    {
        var store = await Open();
        var package = Package();
        await store.ImportPackageAsync(package, [new(0, First, "Local input one"), new(1, Second, "Local input two")], rememberAssignments: true);
        var first = store.SavedAssignments.Single(assignment => assignment.SourceKey == SourceA);
        Assert.Equal(new CameraProfileRememberedAssignment(SourceA, "Fixture camera", First, "Local input one"), first);
        await store.UpdateRememberedAssignmentAsync(first, "Managed source", First, "Local input one");
        await store.ImportPackageAsync(package, [new(0, Second, "New local label"), new(1, Second, "Local input two")], rememberAssignments: true);
        store = await Open();
        var updated = store.SavedAssignments.Single(assignment => assignment.SourceKey == SourceA);
        Assert.Equal(new CameraProfileRememberedAssignment(SourceA, "Managed source", Second, "New local label"), updated);
        Assert.Equal(Second, store.FindRememberedAssignments(package)[0]);
    }

    [Fact]
    public async Task StaleAndCancelledManagementActionsPreserveCommittedChanges()
    {
        var store = await Open();
        await store.ImportPackageAsync(Package(), [new(0, First, "Local input one")], rememberAssignments: true);
        var old = Assert.Single(store.SavedAssignments);
        var stale = await Open();
        await store.UpdateRememberedAssignmentAsync(old, "Current", Second, "Local input two");
        var committed = await File.ReadAllBytesAsync(LibraryFile);
        var current = Assert.Single(store.SavedAssignments);
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.DeleteRememberedAssignmentAsync(old));
        await Assert.ThrowsAsync<IOException>(() => stale.DeleteRememberedAssignmentAsync(Assert.Single(stale.SavedAssignments)));
        await Assert.ThrowsAsync<InvalidDataException>(() => store.UpdateRememberedAssignmentAsync(current, "Name", "Invalid input", null));
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.DeleteRememberedAssignmentAsync(current, stop.Token));
        Assert.Equal(committed, await File.ReadAllBytesAsync(LibraryFile));
        Assert.Equal(current, Assert.Single((await Open()).SavedAssignments));
    }

    private static CameraProfilePackage Package() => new(2,
        [new("Fixture camera", [new("Look A", 12, 0, .3, 0)], SourceA), new("Fixture camera", [new("Look B", -5, 0, 0, 0)], SourceB)]);

    private async Task<CameraProfileStore> Open()
    {
        var store = new CameraProfileStore(LibraryFile);
        await store.LoadAsync();
        return store;
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }
}
