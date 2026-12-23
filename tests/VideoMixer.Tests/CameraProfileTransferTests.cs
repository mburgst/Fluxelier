using System.Text.Json;
using VideoMixer.Core;
using Xunit;

namespace VideoMixer.Tests;

public sealed class CameraProfileTransferTests : IDisposable
{
    private const string SourceCamera = "@device_sw_{fixture}\\source";
    private const string TargetCamera = "@device_pnp_{target}\\different-capture-card";
    private const string ValidFile = """
        {"Version":1,"Name":"Studio","Temperature":25,"Tint":-12,"ExposureEv":0.75,"BlackPoint":-4}
        """;
    private static readonly LiveInputCorrection Grade = new(25, -12, .75, -4);
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "Fluxelier-camera-transfer-" + Guid.NewGuid().ToString("N"));
    private string ProfilePath => Path.Combine(_directory, "fixture" + CameraProfileStore.FileExtension);
    private string LibraryPath(string instance) => Path.Combine(_directory, instance, "library.json");

    [Fact]
    public async Task ExportContainsOnlyTheNamedCorrectionAndImportsForTheChosenLocalCamera()
    {
        var source = await Open("source");
        var original = await source.SaveAsync("Bühne 📷", SourceCamera, "Source-only camera name", Grade);
        var libraryBytes = await File.ReadAllBytesAsync(LibraryPath("source"));
        await source.ExportAsync(ProfilePath, original);
        var portableBytes = await File.ReadAllBytesAsync(ProfilePath);
        using var document = JsonDocument.Parse(portableBytes);
        Assert.Equal(new[] { "BlackPoint", "ExposureEv", "Name", "Temperature", "Tint", "Version" },
            document.RootElement.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));
        Assert.Equal(1, document.RootElement.GetProperty("Version").GetInt32());

        var target = await Open("target");
        var copy = await target.ImportAsync(ProfilePath, TargetCamera, "Local camera");
        Assert.Equal(original.Name, copy.Name);
        Assert.Equal(original.Correction, copy.Correction);
        Assert.Equal(TargetCamera, copy.DeviceId);
        Assert.Equal("Local camera", copy.CameraName);
        Assert.NotEqual(original.Id, copy.Id);
        Assert.Equal(copy, Assert.Single((await Open("target")).Profiles));
        Assert.Equal(libraryBytes, await File.ReadAllBytesAsync(LibraryPath("source")));
        Assert.Equal(portableBytes, await File.ReadAllBytesAsync(ProfilePath));
    }

    [Fact]
    public async Task RepeatedImportsFindUnusedNamesOnTheReceivingCamera()
    {
        var target = await Open("target");
        await File.WriteAllTextAsync(ProfilePath, ValidFile);
        var existing = await target.SaveAsync("sTuDio", TargetCamera, "Local camera", default);
        var copies = await Task.WhenAll(target.ImportAsync(ProfilePath, TargetCamera, "Local camera"),
            target.ImportAsync(ProfilePath, TargetCamera, "Local camera"));
        Assert.Equal(new[] { "Studio (2)", "Studio (3)" }, copies.Select(copy => copy.Name).Order(StringComparer.Ordinal));
        Assert.All(copies, copy => Assert.Equal(Grade, copy.Correction));
        Assert.Equal(existing, target.Profiles[0]);
        Assert.Equal("Studio", (await target.ImportAsync(ProfilePath, SourceCamera, "Other camera")).Name);

        var longName = new string('x', 123) + "📷123";
        var longProfile = await target.SaveAsync(longName, TargetCamera, "Local camera", Grade);
        await target.ExportAsync(ProfilePath, longProfile);
        Assert.Equal(new string('x', 123) + " (2)", (await target.ImportAsync(ProfilePath, TargetCamera, "Local camera")).Name);
    }

    [Fact]
    public async Task InvalidAndOversizedProfileFilesAreRejectedBeforeAnyLibraryWrite()
    {
        var target = await Open("target");
        var original = await target.SaveAsync("Existing", TargetCamera, "Local camera", Grade);
        var bytes = await File.ReadAllBytesAsync(LibraryPath("target"));
        await File.WriteAllTextAsync(ProfilePath, ValidFile.Replace("\"Version\":1", "\"Version\":2", StringComparison.Ordinal));
        await Assert.ThrowsAsync<InvalidDataException>(() => target.ImportAsync(ProfilePath, TargetCamera, "Local camera"));
        await File.WriteAllTextAsync(ProfilePath, ValidFile.Replace("\"Tint\"", "\"MissingTint\"", StringComparison.Ordinal));
        await Assert.ThrowsAsync<JsonException>(() => target.ImportAsync(ProfilePath, TargetCamera, "Local camera"));
        await File.WriteAllTextAsync(ProfilePath, ValidFile.Replace("-12", "201", StringComparison.Ordinal));
        await Assert.ThrowsAsync<InvalidDataException>(() => target.ImportAsync(ProfilePath, TargetCamera, "Local camera"));
        await File.WriteAllBytesAsync(ProfilePath, new byte[CameraProfileStore.MaxFileBytes + 1]);
        await Assert.ThrowsAsync<InvalidDataException>(() => target.ImportAsync(ProfilePath, TargetCamera, "Local camera"));
        Assert.Equal(original, Assert.Single(target.Profiles));
        Assert.Equal(bytes, await File.ReadAllBytesAsync(LibraryPath("target")));
    }

    [Fact]
    public async Task CancellationAndWriterConflictsPreserveBothCompletedFiles()
    {
        var source = await Open("source");
        var original = await source.SaveAsync("Studio", SourceCamera, "Camera", Grade);
        await source.ExportAsync(ProfilePath, original);
        var fileBytes = await File.ReadAllBytesAsync(ProfilePath);
        var target = await Open("target");
        var stale = await Open("target");
        var copy = await target.ImportAsync(ProfilePath, TargetCamera, "Local camera");
        var libraryBytes = await File.ReadAllBytesAsync(LibraryPath("target"));
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => source.ExportAsync(ProfilePath, original with { Name = "Cancelled" }, stop.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => target.ImportAsync(ProfilePath, TargetCamera, "Local camera", stop.Token));
        await Assert.ThrowsAsync<IOException>(() => stale.ImportAsync(ProfilePath, TargetCamera, "Local camera"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => target.ExportAsync(LibraryPath("target"), copy));
        Assert.Equal(fileBytes, await File.ReadAllBytesAsync(ProfilePath));
        Assert.Equal(libraryBytes, await File.ReadAllBytesAsync(LibraryPath("target")));
        Assert.Empty(stale.Profiles);
        Assert.Equal(copy, Assert.Single(target.Profiles));
        Assert.Empty(Directory.GetFiles(_directory, "*.tmp", SearchOption.AllDirectories));
    }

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
