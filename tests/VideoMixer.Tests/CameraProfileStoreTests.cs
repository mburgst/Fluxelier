using System.Text.Json;
using VideoMixer.Core;
using Xunit;

namespace VideoMixer.Tests;

public sealed class CameraProfileStoreTests : IDisposable
{
    private const string Camera = "@device_sw_{fixture}\\first";
    private static readonly LiveInputCorrection Grade = new(22.5, -12, .75, -4);
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "Fluxelier-camera-profile-" + Guid.NewGuid().ToString("N"));
    private string LibraryFile => Path.Combine(_directory, "library.json");

    [Fact]
    public async Task NamedSnapshotsSurviveReopeningAndStayIndependentOfSetCorrections()
    {
        var store = await Open();
        Assert.False(Directory.Exists(_directory));
        var profile = await store.SaveAsync(" Studio light ", Camera, "Fixture camera", Grade);
        Assert.Equal("Studio light", profile.Name);
        var other = await store.SaveAsync("Studio light", Camera.Replace("first", "FIRST", StringComparison.Ordinal), "Fixture camera", default);
        Assert.NotEqual(profile.Id, other.Id);

        var engine = new MixerEngine();
        var previousSet = engine.Project;
        Assert.True(engine.ApplyLiveInputCorrection(previousSet, Camera, default, new(1, 2, 3, 4)));
        engine.Load(new MixerEngine().Project);
        store = await Open();
        Assert.Equal(new[] { profile, other }, store.Profiles);
        Assert.True(engine.ApplyLiveInputCorrection(engine.Project, Camera, default, store.Profiles[0].Correction));
        Assert.Equal(Grade, engine.Project.LiveInputCorrections[Camera]);
        Assert.True(engine.Undo());
        Assert.Empty(engine.Project.LiveInputCorrections);
        Assert.Equal(new LiveInputCorrection(1, 2, 3, 4), previousSet.LiveInputCorrections[Camera]);
        Assert.Equal(profile, (await Open()).Profiles[0]);
    }

    [Fact]
    public async Task DuplicateNamesOnOneExactDeviceAndInvalidValuesLeaveTheLibraryIntact()
    {
        var store = await Open();
        var original = await store.SaveAsync("Studio light", Camera, "Fixture camera", Grade);
        var bytes = await File.ReadAllBytesAsync(LibraryFile);
        await Assert.ThrowsAsync<InvalidDataException>(() => store.SaveAsync("studio LIGHT ", Camera, "Fixture camera", default));
        await Assert.ThrowsAsync<InvalidDataException>(() => store.SaveAsync("", Camera, "Fixture camera", default));
        await Assert.ThrowsAsync<InvalidDataException>(() => store.SaveAsync("Two\nlines", Camera, "Fixture camera", default));
        await Assert.ThrowsAsync<InvalidDataException>(() => store.SaveAsync("Too much tint", Camera, "Fixture camera", Grade with { Tint = double.NaN }));
        await Assert.ThrowsAsync<InvalidDataException>(() => store.SaveAsync("Invalid input", "Fixture camera", "Fixture camera", Grade));
        Assert.Equal(original, Assert.Single(store.Profiles));
        Assert.Equal(bytes, await File.ReadAllBytesAsync(LibraryFile));
    }

    [Fact]
    public async Task StaleWritersAndCancellationKeepTheCommittedSnapshots()
    {
        var a = await Open();
        var b = await Open();
        var profile = await a.SaveAsync("Studio", Camera, "Fixture camera", Grade);
        var bytes = await File.ReadAllBytesAsync(LibraryFile);
        await Assert.ThrowsAsync<IOException>(() => b.SaveAsync("Daylight", Camera, "Fixture camera", default));
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => a.SaveAsync("Cancelled", Camera, "Fixture camera", Grade, stop.Token));
        Assert.Equal(bytes, await File.ReadAllBytesAsync(LibraryFile));
        Assert.Empty(b.Profiles);
        await b.LoadAsync();
        var next = await b.SaveAsync("Daylight", Camera, "Fixture camera", default);
        Assert.Equal(new[] { profile, next }, (await Open()).Profiles);
        Assert.Empty(Directory.GetFiles(_directory, "*.tmp"));
    }

    [Fact]
    public async Task UnsupportedAndIncompleteFilesBlockWritesUntilReload()
    {
        var store = await Open();
        await store.SaveAsync("Studio", Camera, "Fixture camera", Grade);
        var validJson = await File.ReadAllTextAsync(LibraryFile);
        var unsupportedVersion = validJson.Replace("\"Version\": 2", "\"Version\": 3", StringComparison.Ordinal);
        await File.WriteAllTextAsync(LibraryFile, unsupportedVersion);
        await Assert.ThrowsAsync<InvalidDataException>(() => store.LoadAsync());
        Assert.False(store.Loaded);
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.SaveAsync("Invalid", Camera, "Fixture camera", Grade));
        Assert.Equal(unsupportedVersion, await File.ReadAllTextAsync(LibraryFile));

        var missingCorrection = validJson.Replace("\"Correction\"", "\"MissingCorrection\"", StringComparison.Ordinal);
        await File.WriteAllTextAsync(LibraryFile, missingCorrection);
        await Assert.ThrowsAsync<JsonException>(() => store.LoadAsync());
        Assert.Equal(missingCorrection, await File.ReadAllTextAsync(LibraryFile));
        await File.WriteAllTextAsync(LibraryFile, validJson);
        await store.LoadAsync();
        Assert.True(store.Loaded);
        Assert.Equal(Grade, Assert.Single(store.Profiles).Correction);
    }

    private async Task<CameraProfileStore> Open()
    {
        var store = new CameraProfileStore(LibraryFile);
        await store.LoadAsync();
        return store;
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, true);
    }
}
